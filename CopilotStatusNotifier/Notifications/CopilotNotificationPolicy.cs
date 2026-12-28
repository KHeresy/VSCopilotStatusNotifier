namespace CopilotStatusNotifier;

internal readonly struct CopilotNotificationRow
{
    public CopilotNotificationRow(string state, bool overlay, bool flash, bool toast)
    {
        State = state;
        Overlay = overlay;
        Flash = flash;
        Toast = toast;
    }

    public string State { get; }
    public bool Overlay { get; }
    public bool Flash { get; }
    public bool Toast { get; }
}

internal sealed class CopilotNotificationSettings
{
    private static readonly int TableSize = Enum.GetValues(typeof(CopilotActivity)).Length;

    private readonly ChannelSettings[] _foreground;
    private readonly ChannelSettings[] _background;

    private CopilotNotificationSettings(ChannelSettings[] foreground, ChannelSettings[] background)
    {
        _foreground = foreground;
        _background = background;
    }

    public static CopilotNotificationSettings Default { get; } = CreateDefault();

    public static bool TryCreate(
        IEnumerable<CopilotNotificationRow> foregroundRows,
        IEnumerable<CopilotNotificationRow> backgroundRows,
        out CopilotNotificationSettings settings,
        out string error)
    {
        if (!TryMigrateTables(
            foregroundRows, backgroundRows,
            out var normalizedForeground, out var normalizedBackground,
            out _, out _, out error))
        {
            settings = null;
            return false;
        }

        settings = new CopilotNotificationSettings(
            ReadTable(normalizedForeground), ReadTable(normalizedBackground));
        error = null;
        return true;
    }

    public static bool TryMigrateTables(
        IEnumerable<CopilotNotificationRow> foregroundRows,
        IEnumerable<CopilotNotificationRow> backgroundRows,
        out CopilotNotificationRow[] migratedForeground,
        out CopilotNotificationRow[] migratedBackground,
        out bool foregroundChanged,
        out bool backgroundChanged,
        out string error)
    {
        migratedForeground = null;
        migratedBackground = null;
        foregroundChanged = false;
        backgroundChanged = false;

        if (!TryMigrateRows(foregroundRows, true, out var foreground, out var changedForeground, out error) ||
            !TryMigrateRows(backgroundRows, false, out var background, out var changedBackground, out error))
        {
            return false;
        }

        migratedForeground = foreground;
        migratedBackground = background;
        foregroundChanged = changedForeground;
        backgroundChanged = changedBackground;
        error = null;
        return true;
    }

    private static bool TryMigrateRows(
        IEnumerable<CopilotNotificationRow> rows,
        bool isForeground,
        out CopilotNotificationRow[] migrated,
        out bool changed,
        out string error)
    {
        migrated = null;
        changed = false;
        var tableName = isForeground ? "foreground" : "background";
        if (rows == null)
        {
            error = $"The {tableName} notification settings are missing.";
            return false;
        }

        var originalRows = rows.ToArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stateKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in originalRows)
        {
            if (!seen.Add(row.State))
            {
                error = $"Copilot state '{row.State}' appears more than once in the {tableName} notification settings.";
                return false;
            }

            if (string.Equals(row.State, CopilotNotificationStateDefinitions.IdleKey, StringComparison.Ordinal))
            {
                continue;
            }

            if (!CopilotNotificationStateDefinitions.All.Any(definition => definition.Key == row.State))
            {
                error = $"Unrecognized Copilot state '{row.State}' in the {tableName} notification settings.";
                return false;
            }

            stateKeys.Add(row.State);
        }

        var definitions = CopilotNotificationStateDefinitions.All;
        var supportedVersion = CopilotNotificationStateDefinitions.SupportedSchemaVersions.Any(version =>
        {
            var expected = definitions.Where(definition => definition.IntroducedVersion <= version).ToArray();
            return expected.Length == stateKeys.Count && expected.All(definition => stateKeys.Contains(definition.Key));
        });
        if (!supportedVersion)
        {
            error = $"The {tableName} notification settings do not match a supported complete set of Copilot states.";
            return false;
        }

        var migratedRows = originalRows
            .Where(row => !string.Equals(row.State, CopilotNotificationStateDefinitions.IdleKey, StringComparison.Ordinal))
            .ToList();
        changed = migratedRows.Count != originalRows.Length;
        for (var i = 0; i < definitions.Count; i++)
        {
            var definition = definitions[i];
            if (stateKeys.Contains(definition.Key))
            {
                continue;
            }

            var laterKeys = new HashSet<string>(definitions.Skip(i + 1).Select(item => item.Key), StringComparer.Ordinal);
            var insertionIndex = migratedRows.FindIndex(row => laterKeys.Contains(row.State));
            if (insertionIndex < 0)
            {
                insertionIndex = migratedRows.Count;
            }

            migratedRows.Insert(insertionIndex, definition.DefaultRow(isForeground));
            changed = true;
        }

        migrated = migratedRows.ToArray();
        error = null;
        return true;
    }

    public bool IsOverlayEnabled(CopilotActivity activity, bool isForeground)
        => Get(activity, isForeground).Overlay;

    public bool IsFlashEnabled(CopilotActivity activity, bool isForeground)
        => Get(activity, isForeground).Flash;

    public bool IsToastEnabled(CopilotActivity activity, bool isForeground)
        => Get(activity, isForeground).Toast;

    public string Describe()
        => $"foreground=[{Describe(_foreground)}]; background=[{Describe(_background)}]";

    private ChannelSettings Get(CopilotActivity activity, bool isForeground)
    {
        var index = (int)activity;
        var table = isForeground ? _foreground : _background;
        return index >= 0 && index < table.Length ? table[index] : default;
    }

    private static ChannelSettings[] ReadTable(IEnumerable<CopilotNotificationRow> rows)
    {
        var table = new ChannelSettings[TableSize];
        foreach (var row in rows)
        {
            var definition = CopilotNotificationStateDefinitions.All.First(item => item.Key == row.State);
            table[(int)definition.Activity] = new ChannelSettings(row.Overlay, row.Flash, row.Toast);
        }

        return table;
    }

    private static string Describe(ChannelSettings[] table)
    {
        var parts = new List<string>(TableSize);
        foreach (CopilotActivity activity in Enum.GetValues(typeof(CopilotActivity)))
        {
            parts.Add($"{activity}:{table[(int)activity].Describe()}");
        }

        return string.Join(", ", parts);
    }

    private static CopilotNotificationSettings CreateDefault()
    {
        return new CopilotNotificationSettings(
            ReadTable(CopilotNotificationStateDefinitions.DefaultRows(true)),
            ReadTable(CopilotNotificationStateDefinitions.DefaultRows(false)));
    }

    private readonly struct ChannelSettings
    {
        public ChannelSettings(bool overlay, bool flash, bool toast)
        {
            Overlay = overlay;
            Flash = flash;
            Toast = toast;
        }

        public bool Overlay { get; }
        public bool Flash { get; }
        public bool Toast { get; }

        public string Describe()
            => $"{(Overlay ? "O" : "-")}{(Flash ? "F" : "-")}{(Toast ? "T" : "-")}";
    }
}

internal sealed class CopilotNotificationPolicy
{
    private readonly CopilotToastCoordinator _toastCoordinator;
    private CopilotActivity? _flashSuppressedActivity;

    public CopilotNotificationPolicy(CopilotToastCoordinator toastCoordinator = null)
    {
        _toastCoordinator = toastCoordinator ?? new CopilotToastCoordinator();
    }

    public CopilotNotificationPlan CreatePlan(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings)
    {
        if (!isForeground || _flashSuppressedActivity != activity)
        {
            _flashSuppressedActivity = null;
        }

        var overlayActivity = settings.IsOverlayEnabled(activity, isForeground)
            ? activity
            : CopilotActivity.Idle;
        var flashEnabled = settings.IsFlashEnabled(activity, isForeground)
            && _flashSuppressedActivity != activity;
        var toastDecision = _toastCoordinator.Evaluate(activity, isForeground, settings);
        return new CopilotNotificationPlan(activity, overlayActivity, flashEnabled, toastDecision);
    }

    public void OnReturnedToForeground(CopilotActivity currentActivity)
        => _flashSuppressedActivity = currentActivity == CopilotActivity.Idle
            ? null
            : currentActivity;

    public CopilotToastDecision EvaluateTerminal(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings)
        => activity != CopilotActivity.Idle && ShouldNotify(activity, isForeground, settings)
            ? CopilotToastDecision.Notify
            : CopilotToastDecision.Disabled;

    public void ApplySettings(CopilotActivity currentActivity)
        => _toastCoordinator.ApplySettings(currentActivity);

    public void Reset()
    {
        _flashSuppressedActivity = null;
        _toastCoordinator.Reset();
    }

    public static bool ShouldNotify(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings)
        => settings.IsToastEnabled(activity, isForeground);

    public static CopilotActivity ToActivity(CopilotTerminalOutcome outcome)
        => outcome switch
        {
            CopilotTerminalOutcome.Succeeded => CopilotActivity.Succeeded,
            CopilotTerminalOutcome.Cancelled => CopilotActivity.Cancelled,
            CopilotTerminalOutcome.Failed => CopilotActivity.Failed,
            _ => CopilotActivity.Idle,
        };
}
