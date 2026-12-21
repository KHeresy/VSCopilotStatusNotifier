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
    private const int ConfigurableStateCount = 7;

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
        if (!TryReadTable(foregroundRows, "foreground", out var foreground, out error) ||
            !TryReadTable(backgroundRows, "background", out var background, out error))
        {
            settings = null;
            return false;
        }

        settings = new CopilotNotificationSettings(foreground, background);
        error = null;
        return true;
    }

    public static CopilotNotificationRow[] MigrateLegacyRows(
        IEnumerable<CopilotNotificationRow> rows,
        bool isForeground,
        out bool changed)
    {
        var originalRows = rows.ToArray();
        var migratedRows = originalRows
            .Where(row => !string.Equals(row.State, "Idle", StringComparison.Ordinal))
            .ToList();
        changed = migratedRows.Count != originalRows.Length;

        if (IsCompleteLegacyTable(migratedRows))
        {
            var userActionRow = new CopilotNotificationRow(
                "Waiting for user action",
                overlay: true,
                flash: true,
                toast: !isForeground);
            var succeededIndex = migratedRows.FindIndex(row => row.State == "Succeeded");
            if (succeededIndex >= 0)
            {
                migratedRows.Insert(succeededIndex, userActionRow);
            }
            else
            {
                migratedRows.Add(userActionRow);
            }

            changed = true;
        }

        return migratedRows.ToArray();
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

    private static bool TryReadTable(
        IEnumerable<CopilotNotificationRow> rows,
        string tableName,
        out ChannelSettings[] table,
        out string error)
    {
        table = new ChannelSettings[TableSize];
        var seen = new bool[TableSize];
        var count = 0;

        foreach (var row in rows)
        {
            var activity = ParseState(row.State);
            if (!activity.HasValue)
            {
                if (string.Equals(row.State, "Idle", StringComparison.Ordinal))
                {
                    // Idle is no longer configurable; ignore rows persisted by older versions.
                    continue;
                }

                error = $"Unrecognized Copilot state '{row.State}' in the {tableName} notification settings.";
                return false;
            }

            var index = (int)activity.Value;
            if (seen[index])
            {
                error = $"Copilot state '{row.State}' appears more than once in the {tableName} notification settings.";
                return false;
            }

            seen[index] = true;
            table[index] = new ChannelSettings(row.Overlay, row.Flash, row.Toast);
            count++;
        }

        if (count == ConfigurableStateCount - 1 &&
            !seen[(int)CopilotActivity.WaitingForAction])
        {
            // Versions before WaitingForAction persisted six rows; retain their choices
            // and supply the new row's normal defaults.
            var defaults = CreateDefault();
            var defaultTable = string.Equals(tableName, "foreground", StringComparison.Ordinal)
                ? defaults._foreground
                : defaults._background;
            var index = (int)CopilotActivity.WaitingForAction;
            table[index] = defaultTable[index];
            seen[index] = true;
            count++;
        }

        if (count != ConfigurableStateCount)
        {
            error = $"Expected settings for {ConfigurableStateCount} Copilot states in the {tableName} notification settings, but received {count}.";
            return false;
        }

        error = null;
        return true;
    }

    private static CopilotActivity? ParseState(string state)
        => state switch
        {
            "Working" => CopilotActivity.Busy,
            "Waiting for an answer" => CopilotActivity.WaitingForAnswer,
            "Waiting for permission" => CopilotActivity.WaitingForPermission,
            "Waiting for user action" => CopilotActivity.WaitingForAction,
            "Succeeded" => CopilotActivity.Succeeded,
            "Cancelled" => CopilotActivity.Cancelled,
            "Failed" => CopilotActivity.Failed,
            _ => null,
        };

    private static bool IsCompleteLegacyTable(IReadOnlyCollection<CopilotNotificationRow> rows)
    {
        if (rows.Count != ConfigurableStateCount - 1)
        {
            return false;
        }

        var seen = new HashSet<CopilotActivity>();
        foreach (var row in rows)
        {
            var activity = ParseState(row.State);
            if (!activity.HasValue ||
                activity == CopilotActivity.WaitingForAction ||
                !seen.Add(activity.Value))
            {
                return false;
            }
        }

        return true;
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
        var foreground = new ChannelSettings[TableSize];
        var background = new ChannelSettings[TableSize];
        foreach (CopilotActivity activity in Enum.GetValues(typeof(CopilotActivity)))
        {
            var overlay = activity != CopilotActivity.Idle;
            var waitingForUser = activity == CopilotActivity.WaitingForAnswer ||
                                 activity == CopilotActivity.WaitingForPermission ||
                                 activity == CopilotActivity.WaitingForAction;
            var failed = activity == CopilotActivity.Failed;
            foreground[(int)activity] = new ChannelSettings(overlay, waitingForUser, failed);
            background[(int)activity] = new ChannelSettings(overlay, waitingForUser || failed, waitingForUser || failed);
        }

        return new CopilotNotificationSettings(foreground, background);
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

    public CopilotNotificationPolicy(CopilotToastCoordinator toastCoordinator = null)
    {
        _toastCoordinator = toastCoordinator ?? new CopilotToastCoordinator();
    }

    public CopilotNotificationPlan CreatePlan(
        CopilotActivity activity,
        bool isForeground,
        CopilotNotificationSettings settings)
    {
        var overlayActivity = settings.IsOverlayEnabled(activity, isForeground)
            ? activity
            : CopilotActivity.Idle;
        var flashEnabled = settings.IsFlashEnabled(activity, isForeground);
        var toastDecision = _toastCoordinator.Evaluate(activity, isForeground, settings);
        return new CopilotNotificationPlan(activity, overlayActivity, flashEnabled, toastDecision);
    }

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
        => _toastCoordinator.Reset();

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
