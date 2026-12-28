using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.Copilot;

namespace CopilotApiProbe;

internal static class SafeSummary
{
    private static readonly HashSet<string> SensitivePropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Text",
        "Code",
        "Content",
        "Data",
        "Bytes",
        "Value",
        "Arguments",
        "Description",
        "Title",
        "Message",
        "Reasoning",
        "EncryptedContent",
        "Url",
        "Path",
        "Guidance",
        "AdditionalResultContext",
        "SystemMessages",
        "StopReason",
        "Payload",
        "Context",
        "Metadata",
        "Result",
        "NewContent",
        "Request",
        "Response",
    };

    public static string? Hash(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToString(bytes, 0, 8).Replace("-", "").ToLowerInvariant();
    }

    public static string? HashGuid(Guid guid)
    {
        return guid == Guid.Empty ? null : Hash(guid.ToString("D"));
    }

    public static string? HashGuidObject(object? value)
    {
        return value switch
        {
            null => null,
            Guid guid => HashGuid(guid),
            _ => Hash(value.ToString()),
        };
    }

    public static Dictionary<string, object?> Text(string? value)
    {
        if (value is null)
        {
            return new Dictionary<string, object?> { ["isNull"] = true };
        }

        return new Dictionary<string, object?>
        {
            ["length"] = value.Length,
            ["sha256"] = Hash(value),
        };
    }

    public static Dictionary<string, object?> Interaction(CopilotInteraction interaction)
    {
        var data = new Dictionary<string, object?>
        {
            ["kind"] = interaction switch
            {
                CopilotRequest => "request",
                CopilotResponse => "response",
                _ => interaction.GetType().Name,
            },
            ["messageId"] = HashGuid(interaction.MessageId.Guid),
            ["correlationId"] = HashGuid(interaction.CorrelationId.Guid),
            ["contentCount"] = interaction.Content?.Count ?? 0,
            ["content"] = interaction.Content?.Select(Part).ToList(),
            ["contextCount"] = interaction.Context?.Count ?? 0,
            ["metadataKeys"] = interaction.Metadata?.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>(),
            ["eventMessage"] = Unknown(interaction.EventMessage),
        };

        if (interaction is CopilotRequest request)
        {
            data["responseFormat"] = request.ResponseFormat?.ToString();
            data["directedResponderCount"] = request.DirectedResponders?.Count ?? 0;
            data["functionCount"] = request.Functions?.Count ?? 0;
            data["guidance"] = Text(request.Guidance);
        }
        else if (interaction is CopilotResponse response)
        {
            data["status"] = response.Status.ToString();
            data["sessionId"] = HashGuid(response.SessionId.Guid);
            data["interactionId"] = Hash(response.InteractionId.ToString());
            data["author"] = Participant(response.Author);
            data["model"] = Unknown(response.Model);
            data["canRetry"] = response.CanRetry;
            data["followUpCount"] = response.FollowUps?.Count ?? 0;
            data["quotas"] = response.Quotas?.Select(Quota).ToList();
        }

        return data;
    }

    public static Dictionary<string, object?> Part(CopilotContentPart part)
    {
        var data = new Dictionary<string, object?>
        {
            ["type"] = part.GetType().Name,
            ["id"] = Hash(part.Id?.ToString()),
            ["visibility"] = part.Visibility.ToString(),
        };

        switch (part)
        {
            case CopilotContentFunctionPart function:
                data["functionName"] = function.Function?.Name;
                data["functionId"] = Hash(function.Function?.Id.Id);
                data["status"] = function.Status.ToString();
                data["state"] = Text(function.State);
                data["description"] = Text(function.Description);
                data["confirmationRequirement"] = function.ConfirmationRequirement.ToString();
                data["isInitializing"] = function.IsInitializing;
                data["callGroupIdentifier"] = HashGuidObject(function.CallGroupIdentifier);
                data["confirmation"] = function.Confirmation is null ? null : Confirmation(function.Confirmation);
                data["resultType"] = function.Result?.GetType().Name;
                data["notificationCount"] = function.Notifications?.Count ?? 0;
                data["additionalResultContextCount"] = function.AdditionalResultContext?.Count ?? 0;
                data["argumentShape"] = ArgumentShape(function.Function?.Arguments);
                break;

            case CopilotContentConfirmationPart confirmation:
                data["confirmation"] = confirmation.Confirmation is null ? null : Confirmation(confirmation.Confirmation);
                break;

            case CopilotContentInlineRequestPart inline:
                data["isBlocking"] = inline.IsBlocking;
                data["isPermanent"] = inline.IsPermanent;
                data["isCompleted"] = inline.IsCompleted;
                data["isRejected"] = inline.IsRejected;
                data["status"] = inline.Status.ToString();
                data["state"] = Text(inline.State);
                data["requestType"] = inline.Request?.GetType().Name;
                break;

            case CopilotContentProgressPart progress:
                data["status"] = progress.Status.ToString();
                data["state"] = Text(progress.State);
                data["description"] = Text(progress.Description);
                break;

            default:
                AddKnownPartDetails(part, data);
                data["properties"] = PropertyShape(part);
                break;
        }

        return data;
    }

    public static Dictionary<string, object?> SessionInfo(CopilotSessionInfo info)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = HashGuid(info.Id.Guid),
            ["name"] = Text(info.Name),
            ["timeCreated"] = info.TimeCreated.ToString("O"),
            ["user"] = Participant(info.User),
            ["metadataKeys"] = info.Metadata?.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>(),
            ["parentSessionId"] = info.ParentSessionId is { } parent ? HashGuid(parent.Guid) : null,
            ["clientId"] = Hash(info.ClientId.ToString()),
        };
    }

    public static Dictionary<string, object?> SessionData(CopilotSessionData data)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = HashGuid(data.Id.Guid),
            ["title"] = Text(data.Title),
            ["featureId"] = data.FeatureId?.ToString(),
            ["metadataKeys"] = data.Metadata?.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>(),
        };
    }

    public static Dictionary<string, object?> ToolInfo(CopilotToolInfo info)
    {
        return new Dictionary<string, object?>
        {
            ["name"] = info.Name,
            ["toolCallId"] = Hash(info.ToolCallId.Id),
            ["description"] = Text(info.Description),
            ["argumentShape"] = ArgumentShape(info.Arguments),
        };
    }

    public static Dictionary<string, object?> Quota(CopilotQuota quota)
    {
        return new Dictionary<string, object?>
        {
            ["type"] = quota.Type.ToString(),
            ["planType"] = Text(quota.PlanType),
            ["timestamp"] = quota.Timestamp.ToString("O"),
            ["usage"] = quota.Usage,
            ["limit"] = quota.Limit,
            ["unlimited"] = quota.Unlimited,
            ["usagePercentage"] = quota.UsagePercentage,
            ["overageAllowed"] = quota.OverageAllowed,
            ["overageCount"] = quota.OverageCount,
            ["creditsUsed"] = quota.CreditsUsed,
            ["isTokenBasedBilling"] = quota.IsTokenBasedBilling,
            ["canUpgradePlan"] = quota.CanUpgradePlan,
            ["resetTime"] = quota.ResetTime?.ToString("O"),
        };
    }

    public static Dictionary<string, object?>? Unknown(object? value)
    {
        if (value is null)
        {
            return null;
        }

        return new Dictionary<string, object?>
        {
            ["type"] = value.GetType().Name,
            ["properties"] = PropertyShape(value),
        };
    }

    public static Dictionary<string, object?> ArgumentShape(CopilotFunctionArguments? arguments)
    {
        if (arguments is null)
        {
            return new Dictionary<string, object?> { ["isNull"] = true };
        }

        string json;
        try
        {
            json = arguments.ToJson();
        }
        catch (Exception ex)
        {
            return new Dictionary<string, object?> { ["error"] = ex.GetType().Name };
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, object?> { ["empty"] = true };
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return JsonShape(document.RootElement, 0);
        }
        catch
        {
            return new Dictionary<string, object?>
            {
                ["invalidJson"] = true,
                ["length"] = json.Length,
            };
        }
    }

    private static Dictionary<string, object?> Confirmation(CopilotConfirmation confirmation)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = Hash(confirmation.Id.Id),
            ["title"] = Text(confirmation.Title),
            ["description"] = Text(confirmation.Description),
            ["status"] = confirmation.Status.ToString(),
            ["toolName"] = confirmation.ToolName,
            ["permissionScope"] = confirmation.PermissionScope,
            ["isSilent"] = confirmation.IsSilent,
            ["hasAdditionalData"] = confirmation.AdditionalData is not null,
            ["fileAccessType"] = confirmation.FileAccess?.GetType().Name,
        };
    }

    private static Dictionary<string, object?> Participant(CopilotSessionParticipant? participant)
    {
        if (participant is null)
        {
            return new Dictionary<string, object?> { ["isNull"] = true };
        }

        return new Dictionary<string, object?>
        {
            ["name"] = Text(participant.Name),
            ["service"] = participant.Service?.Name,
        };
    }

    private static void AddKnownPartDetails(CopilotContentPart part, Dictionary<string, object?> data)
    {
        var typeName = part.GetType().Name;
        switch (typeName)
        {
            case "CopilotContentTextPart":
            case "CopilotContentMarkdownPart":
            case "CopilotContentFollowUpPart":
                data["text"] = Text(GetString(part, "Text"));
                break;

            case "CopilotContentCodePart":
                data["text"] = Text(GetString(part, "Text") ?? GetString(part, "Code"));
                data["language"] = GetString(part, "Language");
                break;

            case "CopilotContentReasoningPart":
                data["reasoning"] = Text(GetString(part, "Reasoning"));
                data["tokenCount"] = GetInt(part, "TokenCount");
                break;

            case "CopilotContentImagePart":
                data["mimeType"] = GetString(part, "MimeType");
                data["width"] = GetInt(part, "Width");
                data["height"] = GetInt(part, "Height");
                break;

            case "CopilotContentFilePart":
            case "CopilotContentFileListPart":
                data["fileCount"] = GetEnumerableCount(part, "Files");
                break;

            case "CopilotContentNotificationPart":
            case "CopilotContentSystemDiagnosticPart":
                data["severity"] = GetString(part, "Severity");
                data["code"] = GetString(part, "Code");
                data["source"] = GetString(part, "Source");
                data["message"] = Text(GetString(part, "Message"));
                break;
        }
    }

    private static List<Dictionary<string, object?>> PropertyShape(object value)
    {
        return value.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0)
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new Dictionary<string, object?>
            {
                ["name"] = p.Name,
                ["type"] = p.PropertyType.Name,
                ["value"] = SafePrimitive(p, value),
            })
            .ToList();
    }

    private static object? SafePrimitive(PropertyInfo property, object instance)
    {
        if (SensitivePropertyNames.Contains(property.Name))
        {
            return "<redacted>";
        }

        object? value;
        try
        {
            value = property.GetValue(instance);
        }
        catch (Exception ex)
        {
            return $"<error:{ex.GetType().Name}>";
        }

        return value switch
        {
            null => null,
            string text => Text(text),
            bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
            Guid guid => HashGuid(guid),
            DateTime dateTime => dateTime.ToString("O"),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O"),
            Enum enumValue => enumValue.ToString(),
            System.Collections.IEnumerable enumerable => CountEnumerable(enumerable),
            _ => value.GetType().Name,
        };
    }

    private static int CountEnumerable(System.Collections.IEnumerable enumerable)
    {
        var count = 0;
        foreach (var _ in enumerable)
        {
            count++;
            if (count >= 1000)
            {
                break;
            }
        }

        return count;
    }

    private static string? GetString(object instance, string propertyName)
    {
        try
        {
            return instance.GetType().GetProperty(propertyName)?.GetValue(instance) as string;
        }
        catch
        {
            return null;
        }
    }

    private static int? GetInt(object instance, string propertyName)
    {
        try
        {
            var value = instance.GetType().GetProperty(propertyName)?.GetValue(instance);
            return value is null ? null : Convert.ToInt32(value);
        }
        catch
        {
            return null;
        }
    }

    private static int? GetEnumerableCount(object instance, string propertyName)
    {
        try
        {
            var value = instance.GetType().GetProperty(propertyName)?.GetValue(instance);
            return value is System.Collections.IEnumerable enumerable ? CountEnumerable(enumerable) : null;
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<string, object?> JsonShape(JsonElement element, int depth)
    {
        var data = new Dictionary<string, object?>
        {
            ["kind"] = element.ValueKind.ToString(),
        };

        if (depth >= 4)
        {
            return data;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                data["properties"] = element.EnumerateObject()
                    .Select(p => new Dictionary<string, object?>
                    {
                        ["name"] = p.Name,
                        ["shape"] = JsonShape(p.Value, depth + 1),
                    })
                    .ToList();
                break;

            case JsonValueKind.Array:
                data["length"] = element.GetArrayLength();
                data["items"] = element.EnumerateArray()
                    .Take(5)
                    .Select(item => JsonShape(item, depth + 1))
                    .ToList();
                break;

            case JsonValueKind.String:
                data["length"] = element.GetString()?.Length ?? 0;
                break;

            case JsonValueKind.Number:
                data["value"] = element.TryGetInt64(out var integer) ? integer : element.GetDouble();
                break;

            case JsonValueKind.True:
            case JsonValueKind.False:
                data["value"] = element.GetBoolean();
                break;
        }

        return data;
    }
}