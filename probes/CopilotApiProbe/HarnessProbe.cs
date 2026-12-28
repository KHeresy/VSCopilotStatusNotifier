using DynamicData;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Copilot;
using Microsoft.VisualStudio.Copilot.Harness;
using Microsoft.VisualStudio.Shell;

namespace CopilotApiProbe;

internal sealed class HarnessProbe : IDisposable
{
    private readonly AsyncPackage _package;
    private readonly ProbeLog _log;
    private readonly ProbeJournal _journal;
    private readonly object _gate = new();
    private readonly List<IDisposable> _subscriptions = new();
    private readonly Dictionary<string, SessionTap> _sessions = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _tappedEntries = new();
    private bool _disposed;

    public HarnessProbe(AsyncPackage package, ProbeLog log, ProbeJournal journal)
    {
        _package = package;
        _log = log;
        _journal = journal;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            var componentModel = await _package.GetServiceAsync(typeof(SComponentModel)) as IComponentModel;
            if (componentModel is null)
            {
                _journal.Write("harness.componentModel.missing");
                _log.WriteLine("Harness probe: IComponentModelService is unavailable.");
                return;
            }

            _journal.Write("harness.starting", new Dictionary<string, object?>
            {
                ["version"] = ProbeVersion.Current,
            });

            var backends = componentModel.GetExtensions<ICopilotBackend>().ToList();
            _journal.Write("harness.backends", new Dictionary<string, object?> { ["count"] = backends.Count });
            foreach (var backend in backends)
            {
                Try("harness.backend", () => ObserveBackend(backend));
            }

            var sources = componentModel.GetExtensions<ISessionSource>().ToList();
            _journal.Write("harness.sessionSources", new Dictionary<string, object?> { ["count"] = sources.Count });
            foreach (var source in sources)
            {
                Try("harness.sessionSource", () => ObserveSessionSource(source));
            }

            var services = componentModel.GetExtensions<ICopilotBackendService>().ToList();
            _journal.Write("harness.backendServices", new Dictionary<string, object?> { ["count"] = services.Count });

            _log.WriteLine($"Harness probe started. Probe v{ProbeVersion.Current}. Backends={backends.Count}, SessionSources={sources.Count}, BackendServices={services.Count}.");
        }
        catch (Exception ex)
        {
            _journal.Write("harness.start.failed", Error(ex));
            _log.WriteLine($"Harness probe start failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ObserveBackend(ICopilotBackend backend)
    {
        var identity = backend.Identity;
        var name = identity?.Name ?? "(null)";
        var service = identity?.Service?.ToString() ?? "(null)";
        _journal.Write("harness.backend", new Dictionary<string, object?>
        {
            ["name"] = name,
            ["service"] = service,
            ["sessionCount"] = backend.Sessions.Count,
        });

        Subscribe(backend.SessionsReady, ready => _journal.Write("harness.backend.sessionsReady", new Dictionary<string, object?>
        {
            ["name"] = name,
            ["ready"] = ready,
        }));

        Subscribe(backend.Sessions.Connect(_ => true, false), changes =>
        {
            foreach (var change in changes)
            {
                HandleSessionChange($"backend:{name}", change);
            }
        });
    }

    private void ObserveSessionSource(ISessionSource source)
    {
        var name = source.GetType().FullName ?? source.GetType().Name;
        _journal.Write("harness.sessionSource", new Dictionary<string, object?>
        {
            ["type"] = name,
            ["sessionCount"] = source.Sessions.Count,
        });

        Subscribe(source.SessionsReady, ready => _journal.Write("harness.sessionSource.sessionsReady", new Dictionary<string, object?>
        {
            ["type"] = name,
            ["ready"] = ready,
        }));

        Subscribe(source.Sessions.Connect(_ => true, false), changes =>
        {
            foreach (var change in changes)
            {
                HandleSessionChange($"source:{name}", change);
            }
        });
    }

    private void HandleSessionChange(string origin, Change<IBackendSession, CopilotSessionId> change)
    {
        try
        {
            if (change.Reason is ChangeReason.Add or ChangeReason.Update or ChangeReason.Refresh)
            {
                AttachSession(origin, change.Current);
            }
            else if (change.Reason == ChangeReason.Remove)
            {
                DetachSession(change.Key);
            }
        }
        catch (Exception ex)
        {
            _journal.Write("harness.session.change.failed", Error(ex));
        }
    }

    private void AttachSession(string origin, IBackendSession session)
    {
        var key = session.SessionId.ToString();
        SessionTap? previous = null;
        lock (_gate)
        {
            if (_sessions.TryGetValue(key, out var existing))
            {
                if (ReferenceEquals(existing.Session, session))
                {
                    return;
                }

                previous = existing;
            }

            _sessions[key] = new SessionTap(this, origin, session);
        }

        previous?.Dispose();

        _journal.Write("harness.session.attached", new Dictionary<string, object?>
        {
            ["origin"] = origin,
            ["key"] = key,
            ["guid"] = session.SessionId.Guid,
            ["sessionType"] = session.GetType().FullName,
            ["replaced"] = previous is not null,
            ["isReadOnly"] = session.IsReadOnly,
            ["isTranscript"] = session.IsTranscript,
            ["createdAt"] = session.CreatedAt,
            ["chatEventCount"] = session.ChatEvents.Count,
        });
    }

    private void DetachSession(CopilotSessionId sessionId)
    {
        var key = sessionId.ToString();
        SessionTap? tap;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(key, out tap))
            {
                return;
            }

            _sessions.Remove(key);
        }

        tap.Dispose();
        _journal.Write("harness.session.detached", new Dictionary<string, object?> { ["key"] = key });
    }

    private void TapEntry(string sessionKey, IBackendChatEntry entry)
    {
        if (_tappedEntries.TryGetValue(entry, out _))
        {
            return;
        }

        _tappedEntries.Add(entry, entry);

        var data = new Dictionary<string, object?>
        {
            ["session"] = sessionKey,
            ["type"] = entry.GetType().FullName,
            ["agentId"] = entry.AgentId,
        };

        switch (entry)
        {
            case IBackendChatUserMessage userMessage:
                data["promptLength"] = userMessage.Prompt?.Length ?? 0;
                data["promptPreview"] = Preview(userMessage.Prompt);
                data["attachmentCount"] = userMessage.Attachments?.Count ?? 0;
                data["delivery"] = userMessage.Delivery.ToString();
                break;

            case IBackendChatMessage message:
                data["interactionId"] = message.InteractionId.ToString();
                Subscribe(message.MarkdownContent, update => _journal.Write("harness.chat.message.content", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["interactionId"] = message.InteractionId.ToString(),
                    ["isReplace"] = update.IsReplace,
                    ["textLength"] = update.Text?.Length ?? 0,
                    ["preview"] = Preview(update.Text),
                }));
                break;

            case IBackendChatSubagentCall subagentCall:
                data["requestedAgentId"] = subagentCall.RequestedAgentId;
                data["agentType"] = subagentCall.AgentType;
                data["description"] = subagentCall.SubagentDescription;
                data["model"] = subagentCall.Model;
                data["isBackground"] = subagentCall.IsBackground;
                Subscribe(subagentCall.Subagent, subagent => _journal.Write("harness.chat.subagentCall.subagent", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["agentId"] = subagent.AgentId,
                    ["chatEventCount"] = subagent.ChatEvents.Count,
                }));
                break;

            case IBackendChatToolCall toolCall:
                data["toolCallId"] = toolCall.ToolCallId;
                data["toolName"] = toolCall.ToolName;
                data["argumentsLength"] = toolCall.ArgumentsJson?.Length ?? 0;
                data["argumentsPreview"] = Preview(toolCall.ArgumentsJson);
                data["isReplayed"] = toolCall.IsReplayed;
                data["hasVisualStudioEditSuggestion"] = toolCall.HasVisualStudioEditSuggestion;
                Subscribe(toolCall.Outcome, outcome => _journal.Write("harness.chat.tool.outcome", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["toolCallId"] = toolCall.ToolCallId,
                    ["toolName"] = toolCall.ToolName,
                    ["outcome"] = outcome.ToString(),
                }));
                Subscribe(toolCall.Progress, progress =>
                {
                    if (progress is null)
                    {
                        return;
                    }

                    _journal.Write("harness.chat.tool.progress", new Dictionary<string, object?>
                    {
                        ["session"] = sessionKey,
                        ["toolCallId"] = toolCall.ToolCallId,
                        ["status"] = progress.Status.ToString(),
                        ["state"] = progress.State,
                        ["description"] = progress.Description,
                    });
                });
                Subscribe(toolCall.ResultContent, update => _journal.Write("harness.chat.tool.result", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["toolCallId"] = toolCall.ToolCallId,
                    ["isReplace"] = update.IsReplace,
                    ["textLength"] = update.Text?.Length ?? 0,
                    ["preview"] = Preview(update.Text),
                }));
                break;

            case IBackendChatResponseSummary summary:
                data["modelId"] = summary.ModelId;
                data["responseCost"] = summary.ResponseCost;
                data["inputTokens"] = summary.InputTokens;
                data["outputTokens"] = summary.OutputTokens;
                data["cachedInputTokens"] = summary.CachedInputTokens;
                break;

            case IBackendChatConfirmation confirmation:
                data["requestId"] = confirmation.RequestId;
                data["toolCallId"] = confirmation.ToolCallId;
                data["title"] = confirmation.Title;
                data["detailLength"] = confirmation.Detail?.Length ?? 0;
                data["detailPreview"] = Preview(confirmation.Detail);
                data["optionCount"] = confirmation.Options?.Count ?? 0;
                data["options"] = confirmation.Options?.Select(o => o.Label).ToArray();
                Subscribe(confirmation.State, state => _journal.Write("harness.chat.confirmation.state", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["requestId"] = confirmation.RequestId,
                    ["state"] = state.ToString(),
                }));
                break;

            case IHarnessInlineRequest inlineRequest:
                data["requestId"] = inlineRequest.RequestId;
                data["interactionId"] = inlineRequest.InteractionId.ToString();
                data["isApprovalRequest"] = inlineRequest.Options?.IsApprovalRequest;
                data["isPreApproved"] = inlineRequest.Options?.IsPreApproved;
                data["itemsPerPage"] = inlineRequest.Options?.ItemsPerPage;
                data["fieldCount"] = inlineRequest.Options?.Fields?.Count ?? 0;
                data["fields"] = inlineRequest.Options?.Fields?.Select(field => new Dictionary<string, object?>
                {
                    ["name"] = field.Key,
                    ["type"] = field.Value?.GetType().Name,
                    ["title"] = field.Value?.Title,
                    ["isRequired"] = field.Value?.IsRequired,
                }).ToArray();
                Subscribe(inlineRequest.State, state => _journal.Write("harness.chat.inlineRequest.state", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["requestId"] = inlineRequest.RequestId,
                    ["state"] = state.ToString(),
                }));
                Subscribe(inlineRequest.Resolution, resolution => _journal.Write("harness.chat.inlineRequest.resolution", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["requestId"] = inlineRequest.RequestId,
                    ["state"] = resolution.State.ToString(),
                    ["confirmationStatus"] = resolution.Result?.ConfirmationStatus.ToString(),
                    ["content"] = resolution.Result?.Content,
                }));
                break;

            case IBackendChatUserInput userInput:
                data["requestId"] = userInput.RequestId;
                data["questionLength"] = userInput.Question?.Length ?? 0;
                data["questionPreview"] = Preview(userInput.Question);
                data["choices"] = userInput.Choices?.ToArray();
                data["allowFreeform"] = userInput.AllowFreeform;
                Subscribe(userInput.State, state => _journal.Write("harness.chat.userInput.state", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["requestId"] = userInput.RequestId,
                    ["state"] = state.ToString(),
                }));
                break;

            case IBackendChatReasoning reasoning:
                Subscribe(reasoning.ReasoningContent, update => _journal.Write("harness.chat.reasoning.content", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["isReplace"] = update.IsReplace,
                    ["textLength"] = update.Text?.Length ?? 0,
                    ["preview"] = Preview(update.Text),
                }));
                Subscribe(reasoning.ThinkingDuration, duration => _journal.Write("harness.chat.reasoning.duration", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["duration"] = duration?.ToString(),
                }));
                break;

            case IBackendChatError error:
                data["errorKind"] = error.Error?.Kind.ToString();
                data["errorMessage"] = error.Error?.Message;
                data["errorCode"] = error.Error?.ErrorCode;
                data["statusCode"] = error.Error?.StatusCode;
                break;

            case IBackendChatException exception:
                data["interactionId"] = exception.InteractionId.ToString();
                data["exceptionType"] = exception.Exception?.GetType().FullName;
                data["exceptionMessage"] = exception.Exception?.Message;
                break;

            case IBackendChatIntent intent:
                data["intent"] = intent.Intent;
                break;

            case IBackendChatSubagent subagent:
                data["subagentAgentId"] = subagent.AgentId;
                data["chatEventCount"] = subagent.ChatEvents.Count;
                Subscribe(subagent.IsActive, active => _journal.Write("harness.chat.subagent.active", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["agentId"] = subagent.AgentId,
                    ["isActive"] = active,
                }));
                Subscribe(subagent.ChatEvents.Connect(_ => true), changes =>
                {
                    foreach (var change in changes)
                    {
                        HandleChatChange($"{sessionKey}:subagent:{subagent.AgentId}", change);
                    }
                });
                break;

            case IBackendChatStreamableEntry streamable:
                data["participant"] = streamable.Participant?.Name;
                Subscribe(streamable.IsStreaming, streaming => _journal.Write("harness.chat.streaming", new Dictionary<string, object?>
                {
                    ["session"] = sessionKey,
                    ["type"] = entry.GetType().Name,
                    ["isStreaming"] = streaming,
                }));
                break;
        }

        _journal.Write("harness.chat.entry", data);
    }

    private void HandleChatChange(string sessionKey, Change<IBackendChatEntry> change)
    {
        try
        {
            if (change.Type == ChangeType.Item)
            {
                if (change.Reason is ListChangeReason.Add or ListChangeReason.Replace or ListChangeReason.Refresh)
                {
                    TapEntry(sessionKey, change.Item.Current);
                }
                else if (change.Reason is ListChangeReason.Remove)
                {
                    _journal.Write("harness.chat.removed", new Dictionary<string, object?>
                    {
                        ["session"] = sessionKey,
                        ["type"] = change.Item.Current?.GetType().FullName,
                    });
                }
            }
            else if (change.Type == ChangeType.Range)
            {
                if (change.Reason is ListChangeReason.Add or ListChangeReason.AddRange or ListChangeReason.Replace or ListChangeReason.Refresh)
                {
                    foreach (var entry in change.Range)
                    {
                        TapEntry(sessionKey, entry);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _journal.Write("harness.chat.change.failed", Error(ex));
        }
    }

    private void Subscribe<T>(IObservable<T>? source, Action<T> onNext)
    {
        if (source is null)
        {
            return;
        }

        try
        {
            var subscription = source.Subscribe(new ActionObserver<T>(_journal, onNext));
            lock (_gate)
            {
                _subscriptions.Add(subscription);
            }
        }
        catch (Exception ex)
        {
            _journal.Write("harness.subscribe.failed", Error(ex));
        }
    }

    private void Try(string operation, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _journal.Write($"{operation}.failed", Error(ex));
            _log.WriteLine($"{operation} failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string? Preview(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var singleLine = value.Replace("\r", " ").Replace("\n", " ");
        return singleLine.Length <= 120 ? singleLine : singleLine.Substring(0, 120) + "...";
    }

    private static Dictionary<string, object?> Error(Exception ex)
    {
        return new Dictionary<string, object?>
        {
            ["type"] = ex.GetType().FullName,
            ["message"] = ex.Message,
            ["stack"] = ex.StackTrace,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        List<SessionTap> sessions;
        List<IDisposable> subscriptions;
        lock (_gate)
        {
            sessions = _sessions.Values.ToList();
            _sessions.Clear();
            subscriptions = _subscriptions.ToList();
            _subscriptions.Clear();
        }

        foreach (var session in sessions)
        {
            session.Dispose();
        }

        foreach (var subscription in subscriptions)
        {
            try
            {
                subscription.Dispose();
            }
            catch
            {
            }
        }
    }

    private sealed class SessionTap : IDisposable
    {
        private readonly HarnessProbe _owner;
        private readonly List<IDisposable> _subscriptions = new();
        private bool _disposed;

        public SessionTap(HarnessProbe owner, string origin, IBackendSession session)
        {
            _owner = owner;
            Session = session;
            var key = session.SessionId.ToString();

            Subscribe(session.Title, title => _owner._journal.Write("harness.session.title", new Dictionary<string, object?>
            {
                ["origin"] = origin,
                ["session"] = key,
                ["title"] = title,
            }));
            Subscribe(session.IsResponding, responding => _owner._journal.Write("harness.session.isResponding", new Dictionary<string, object?>
            {
                ["origin"] = origin,
                ["session"] = key,
                ["isResponding"] = responding,
            }));
            Subscribe(session.LastActivity, activity => _owner._journal.Write("harness.session.lastActivity", new Dictionary<string, object?>
            {
                ["origin"] = origin,
                ["session"] = key,
                ["lastActivity"] = activity,
            }));
            Subscribe(session.ContextUsage, usage => _owner._journal.Write("harness.session.contextUsage", new Dictionary<string, object?>
            {
                ["origin"] = origin,
                ["session"] = key,
                ["contextUsage"] = usage.ContextUsage,
                ["sessionCost"] = usage.SessionCost,
            }));
            Subscribe(session.ChatEvents.Connect(_ => true), changes =>
            {
                foreach (var change in changes)
                {
                    _owner.HandleChatChange(key, change);
                }
            });
        }

        private void Subscribe<T>(IObservable<T>? source, Action<T> onNext)
        {
            if (source is null)
            {
                return;
            }

            try
            {
                _subscriptions.Add(source.Subscribe(new ActionObserver<T>(_owner._journal, onNext)));
            }
            catch (Exception ex)
            {
                _owner._journal.Write("harness.session.subscribe.failed", Error(ex));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var subscription in _subscriptions)
            {
                try
                {
                    subscription.Dispose();
                }
                catch
                {
                }
            }
        }

        public IBackendSession Session { get; }
    }

    private sealed class ActionObserver<T> : IObserver<T>
    {
        private readonly ProbeJournal _journal;
        private readonly Action<T> _onNext;

        public ActionObserver(ProbeJournal journal, Action<T> onNext)
        {
            _journal = journal;
            _onNext = onNext;
        }

        public void OnNext(T value)
        {
            try
            {
                _onNext(value);
            }
            catch (Exception ex)
            {
                _journal.Write("harness.observer.next.failed", Error(ex));
            }
        }

        public void OnError(Exception error)
        {
            _journal.Write("harness.observer.error", Error(error));
        }

        public void OnCompleted()
        {
        }
    }
}