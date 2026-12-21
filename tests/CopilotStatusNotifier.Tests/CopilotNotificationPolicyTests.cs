using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CopilotStatusNotifier.Tests;

[TestClass]
public sealed class CopilotNotificationPolicyTests
{
    [TestMethod]
    public void DefaultSettings_EnableExpectedToastNotifications()
    {
        var settings = CopilotNotificationSettings.Default;

        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Idle, isForeground: true, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Busy, isForeground: true, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForAnswer, isForeground: true, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForPermission, isForeground: true, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForAction, isForeground: true, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Succeeded, isForeground: true, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Cancelled, isForeground: true, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Failed, isForeground: true, settings));

        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Idle, isForeground: false, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Busy, isForeground: false, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForAnswer, isForeground: false, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForPermission, isForeground: false, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.WaitingForAction, isForeground: false, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Succeeded, isForeground: false, settings));
        Assert.IsFalse(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Cancelled, isForeground: false, settings));
        Assert.IsTrue(CopilotNotificationPolicy.ShouldNotify(CopilotActivity.Failed, isForeground: false, settings));
    }

    [TestMethod]
    public void DefaultSettings_EnableOverlayForNonIdleStates()
    {
        var settings = CopilotNotificationSettings.Default;

        foreach (var isForeground in new[] { true, false })
        {
            Assert.IsFalse(settings.IsOverlayEnabled(CopilotActivity.Idle, isForeground));
            foreach (CopilotActivity activity in Enum.GetValues(typeof(CopilotActivity)))
            {
                if (activity != CopilotActivity.Idle)
                {
                    Assert.IsTrue(settings.IsOverlayEnabled(activity, isForeground), $"Overlay should be enabled for {activity}.");
                }
            }
        }
    }

    [TestMethod]
    public void DefaultSettings_EnableFlashForWaitingStatesInForegroundAndAttentionStatesInBackground()
    {
        var settings = CopilotNotificationSettings.Default;

        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Idle, isForeground: true));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Busy, isForeground: true));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAnswer, isForeground: true));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForPermission, isForeground: true));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAction, isForeground: true));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Succeeded, isForeground: true));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Cancelled, isForeground: true));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Failed, isForeground: true));

        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Idle, isForeground: false));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Busy, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAnswer, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForPermission, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAction, isForeground: false));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Succeeded, isForeground: false));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Cancelled, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.Failed, isForeground: false));
    }

    [TestMethod]
    public void TryCreate_MapsUnifiedSettingsRowsToNotificationPolicy()
    {
        var foregroundRows = CreateRows(activity => activity switch
        {
            CopilotActivity.Busy => (false, false, false),
            CopilotActivity.WaitingForAnswer => (true, false, false),
            CopilotActivity.WaitingForPermission => (false, true, true),
            CopilotActivity.WaitingForAction => (true, true, false),
            CopilotActivity.Succeeded => (true, true, false),
            CopilotActivity.Cancelled => (false, false, true),
            CopilotActivity.Failed => (true, false, true),
            _ => throw new ArgumentOutOfRangeException(nameof(activity)),
        });
        var backgroundRows = CreateRows(activity => activity switch
        {
            CopilotActivity.Busy => (true, true, true),
            CopilotActivity.WaitingForAnswer => (false, true, false),
            CopilotActivity.WaitingForPermission => (true, false, true),
            CopilotActivity.WaitingForAction => (true, true, false),
            CopilotActivity.Succeeded => (false, false, true),
            CopilotActivity.Cancelled => (true, true, false),
            CopilotActivity.Failed => (false, true, true),
            _ => throw new ArgumentOutOfRangeException(nameof(activity)),
        });

        Assert.IsTrue(CopilotNotificationSettings.TryCreate(foregroundRows, backgroundRows, out var settings, out var error), error);

        Assert.IsFalse(settings.IsOverlayEnabled(CopilotActivity.Idle, isForeground: true));
        Assert.IsFalse(settings.IsOverlayEnabled(CopilotActivity.Busy, isForeground: true));
        Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Idle, isForeground: true));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForPermission, isForeground: true));
        Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.Idle, isForeground: true));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.WaitingForPermission, isForeground: true));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAction, isForeground: true));
        Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.WaitingForAction, isForeground: true));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.Cancelled, isForeground: true));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.Failed, isForeground: true));
        Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.Busy, isForeground: true));

        Assert.IsFalse(settings.IsOverlayEnabled(CopilotActivity.Idle, isForeground: false));
        Assert.IsTrue(settings.IsOverlayEnabled(CopilotActivity.Busy, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.Busy, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAnswer, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.Failed, isForeground: false));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.Busy, isForeground: false));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.WaitingForPermission, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAction, isForeground: false));
        Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.WaitingForAction, isForeground: false));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.Succeeded, isForeground: false));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.Failed, isForeground: false));
        Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.Idle, isForeground: false));
    }

    [TestMethod]
    public void TryCreate_RejectsMissingUnknownAndDuplicateRows()
    {
        var validRows = CreateRows(_ => (false, false, false));

        Assert.IsFalse(CopilotNotificationSettings.TryCreate(validRows.Take(5), validRows, out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(validRows, validRows.Take(5), out _, out _));
        var missingFailed = validRows.Where(row => row.State != "Failed").ToArray();
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(missingFailed, validRows, out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(
            validRows.Append(new CopilotNotificationRow("Other", false, false, false)), validRows, out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(
            validRows, validRows.Append(new CopilotNotificationRow("Other", false, false, false)), out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(
            validRows.Append(new CopilotNotificationRow("Working", true, true, true)), validRows, out _, out _));
        Assert.IsFalse(CopilotNotificationSettings.TryCreate(
            validRows, validRows.Append(new CopilotNotificationRow("Working", true, true, true)), out _, out _));
    }

    [TestMethod]
    public void TryCreate_LegacySixRowTables_AddDefaultUserActionWaitRow()
    {
        var legacyRows = CreateRows(_ => (false, false, false))
            .Where(row => row.State != "Waiting for user action")
            .ToArray();

        Assert.IsTrue(CopilotNotificationSettings.TryCreate(
            legacyRows,
            legacyRows,
            out var settings,
            out var error), error);

        Assert.IsTrue(settings.IsOverlayEnabled(CopilotActivity.WaitingForAction, isForeground: true));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAction, isForeground: true));
        Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.WaitingForAction, isForeground: true));
        Assert.IsTrue(settings.IsOverlayEnabled(CopilotActivity.WaitingForAction, isForeground: false));
        Assert.IsTrue(settings.IsFlashEnabled(CopilotActivity.WaitingForAction, isForeground: false));
        Assert.IsTrue(settings.IsToastEnabled(CopilotActivity.WaitingForAction, isForeground: false));
        Assert.IsFalse(settings.IsOverlayEnabled(CopilotActivity.Busy, isForeground: true));
    }

    [TestMethod]
    public void MigrateLegacyRows_PersistsNewStateAndPreservesExistingChoices()
    {
        var legacyRows = CreateRows(activity => (activity != CopilotActivity.Busy, activity == CopilotActivity.Failed, activity == CopilotActivity.Succeeded))
            .Where(row => row.State != "Waiting for user action")
            .Append(new CopilotNotificationRow("Idle", true, true, true))
            .ToArray();

        var migratedRows = CopilotNotificationSettings.MigrateLegacyRows(legacyRows, isForeground: true, out var changed);

        Assert.IsTrue(changed);
        Assert.AreEqual(7, migratedRows.Length);
        Assert.IsFalse(migratedRows.Any(row => row.State == "Idle"));
        var migratedActionIndex = Array.FindIndex(migratedRows, row => row.State == "Waiting for user action");
        var succeededIndex = Array.FindIndex(migratedRows, row => row.State == "Succeeded");
        Assert.IsTrue(migratedActionIndex >= 0 && migratedActionIndex < succeededIndex);
        Assert.IsTrue(migratedRows[migratedActionIndex].Overlay);
        Assert.IsTrue(migratedRows[migratedActionIndex].Flash);
        Assert.IsFalse(migratedRows[migratedActionIndex].Toast);
        Assert.IsFalse(migratedRows.Single(row => row.State == "Working").Overlay);
        Assert.IsTrue(migratedRows.Single(row => row.State == "Failed").Flash);

        var repeatedMigration = CopilotNotificationSettings.MigrateLegacyRows(migratedRows, isForeground: true, out var changedAgain);

        Assert.IsFalse(changedAgain);
        CollectionAssert.AreEqual(migratedRows, repeatedMigration);
    }

    [TestMethod]
    public void MigrateLegacyRows_AddsBackgroundToastAndDoesNotRepairIncompleteTables()
    {
        var legacyRows = CreateRows(_ => (false, false, false))
            .Where(row => row.State != "Waiting for user action")
            .ToArray();

        var migratedRows = CopilotNotificationSettings.MigrateLegacyRows(legacyRows, isForeground: false, out var changed);
        Assert.IsTrue(changed);
        Assert.IsTrue(migratedRows.Single(row => row.State == "Waiting for user action").Toast);

        var incompleteRows = legacyRows.Take(5).ToArray();
        var unchangedRows = CopilotNotificationSettings.MigrateLegacyRows(incompleteRows, isForeground: false, out var incompleteChanged);
        Assert.IsFalse(incompleteChanged);
        Assert.AreEqual(5, unchangedRows.Length);
    }

    [TestMethod]
    public void TryCreate_IgnoresIdleRowsPersistedByOlderVersions()
    {
        var validRows = CreateRows(_ => (false, false, false));

        Assert.IsTrue(CopilotNotificationSettings.TryCreate(
            validRows.Append(new CopilotNotificationRow("Idle", true, true, true)),
            validRows.Append(new CopilotNotificationRow("Idle", true, true, true)),
            out var settings,
            out var error), error);

        foreach (var isForeground in new[] { true, false })
        {
            Assert.IsFalse(settings.IsOverlayEnabled(CopilotActivity.Idle, isForeground));
            Assert.IsFalse(settings.IsFlashEnabled(CopilotActivity.Idle, isForeground));
            Assert.IsFalse(settings.IsToastEnabled(CopilotActivity.Idle, isForeground));
        }
    }

    [TestMethod]
    public void TryCreate_ReportsWhichTableIsInvalid()
    {
        var validRows = CreateRows(_ => (false, false, false));

        Assert.IsFalse(CopilotNotificationSettings.TryCreate(validRows.Take(5), validRows, out _, out var foregroundError));
        StringAssert.Contains(foregroundError, "foreground");

        Assert.IsFalse(CopilotNotificationSettings.TryCreate(validRows, validRows.Take(5), out _, out var backgroundError));
        StringAssert.Contains(backgroundError, "background");
    }

    [TestMethod]
    public void SettingsCanEnableEachActivityIndependently()
    {
        var activities = (CopilotActivity[])Enum.GetValues(typeof(CopilotActivity));
        foreach (var enabledActivity in activities.Where(activity => activity != CopilotActivity.Idle))
        {
            var foregroundRows = CreateRows(activity => (false, false, activity == enabledActivity));
            var backgroundRows = CreateRows(activity => (false, false, activity == enabledActivity));
            Assert.IsTrue(CopilotNotificationSettings.TryCreate(foregroundRows, backgroundRows, out var settings, out var error), error);

            foreach (var activity in activities)
            {
                Assert.AreEqual(
                    activity == enabledActivity,
                    CopilotNotificationPolicy.ShouldNotify(activity, isForeground: true, settings),
                    $"Only {enabledActivity} should be enabled in the foreground.");
                Assert.AreEqual(
                    activity == enabledActivity,
                    CopilotNotificationPolicy.ShouldNotify(activity, isForeground: false, settings),
                    $"Only {enabledActivity} should be enabled in the background.");
            }
        }
    }

    [TestMethod]
    public void ForegroundAndBackgroundTablesAreIndependent()
    {
        var foregroundRows = CreateRows(_ => (false, false, false));
        var backgroundRows = CreateRows(_ => (true, true, true));
        Assert.IsTrue(CopilotNotificationSettings.TryCreate(foregroundRows, backgroundRows, out var settings, out var error), error);

        foreach (CopilotActivity activity in Enum.GetValues(typeof(CopilotActivity)))
        {
            if (activity == CopilotActivity.Idle)
            {
                continue;
            }

            Assert.IsFalse(settings.IsOverlayEnabled(activity, isForeground: true));
            Assert.IsFalse(settings.IsFlashEnabled(activity, isForeground: true));
            Assert.IsFalse(settings.IsToastEnabled(activity, isForeground: true));
            Assert.IsTrue(settings.IsOverlayEnabled(activity, isForeground: false));
            Assert.IsTrue(settings.IsFlashEnabled(activity, isForeground: false));
            Assert.IsTrue(settings.IsToastEnabled(activity, isForeground: false));
        }
    }

    [TestMethod]
    public void Describe_IncludesBothTablesAndChannelFlags()
    {
        var settings = CopilotNotificationSettings.Default;

        var description = settings.Describe();

        StringAssert.Contains(description, "foreground=[");
        StringAssert.Contains(description, "background=[");
        StringAssert.Contains(description, "Idle:---");
        StringAssert.Contains(description, "Failed:O-T");
        StringAssert.Contains(description, "WaitingForAnswer:OFT");
    }

    private static CopilotNotificationRow[] CreateRows(Func<CopilotActivity, (bool Overlay, bool Flash, bool Toast)> selector)
    {
        var rows = new List<CopilotNotificationRow>();
        foreach (CopilotActivity activity in Enum.GetValues(typeof(CopilotActivity)))
        {
            if (activity == CopilotActivity.Idle)
            {
                continue;
            }

            var channels = selector(activity);
            rows.Add(new CopilotNotificationRow(GetStateName(activity), channels.Overlay, channels.Flash, channels.Toast));
        }

        return rows.ToArray();
    }

    private static string GetStateName(CopilotActivity activity)
        => activity switch
        {
            CopilotActivity.Busy => "Working",
            CopilotActivity.WaitingForAnswer => "Waiting for an answer",
            CopilotActivity.WaitingForPermission => "Waiting for permission",
            CopilotActivity.WaitingForAction => "Waiting for user action",
            CopilotActivity.Succeeded => "Succeeded",
            CopilotActivity.Cancelled => "Cancelled",
            CopilotActivity.Failed => "Failed",
            _ => throw new ArgumentOutOfRangeException(nameof(activity)),
        };
}
