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
    public void TryMigrateTables_MixedVersionsAndCurrentIdleRowsAreIndependentAndIdempotent()
    {
        var current = CreateRows(activity => (activity == CopilotActivity.Failed, true, activity == CopilotActivity.Busy));
        var legacy = current.Where(row => row.State != "Waiting for user action").ToArray();
        var currentWithIdle = current.Append(new CopilotNotificationRow("Idle", true, true, true)).ToArray();

        foreach (var legacyIsForeground in new[] { true, false })
        {
            Assert.IsTrue(CopilotNotificationSettings.TryMigrateTables(
                legacyIsForeground ? legacy : currentWithIdle,
                legacyIsForeground ? currentWithIdle : legacy,
                out var foreground, out var background,
                out var foregroundChanged, out var backgroundChanged, out var error), error);
            Assert.IsTrue(foregroundChanged);
            Assert.IsTrue(backgroundChanged);
            var currentResult = legacyIsForeground ? background : foreground;
            var legacyResult = legacyIsForeground ? foreground : background;
            CollectionAssert.AreEqual(current, currentResult);
            CollectionAssert.AreEqual(legacy, legacyResult.Where(row => row.State != "Waiting for user action").ToArray());
            Assert.AreEqual(!legacyIsForeground, legacyResult.Single(row => row.State == "Waiting for user action").Toast);

            Assert.IsTrue(CopilotNotificationSettings.TryMigrateTables(
                foreground, background, out var repeatedForeground, out var repeatedBackground,
                out foregroundChanged, out backgroundChanged, out error), error);
            Assert.IsFalse(foregroundChanged);
            Assert.IsFalse(backgroundChanged);
            CollectionAssert.AreEqual(foreground, repeatedForeground);
            CollectionAssert.AreEqual(background, repeatedBackground);
        }
    }

    [TestMethod]
    public void TryMigrateTables_NullOrEmptyTableDoesNotMigrateEitherTable()
    {
        var valid = CreateRows(_ => (true, false, true));
        foreach (var invalid in new[] { null, Array.Empty<CopilotNotificationRow>() })
        {
            foreach (var invalidIsForeground in new[] { true, false })
            {
                Assert.IsFalse(CopilotNotificationSettings.TryMigrateTables(
                    invalidIsForeground ? invalid : valid, invalidIsForeground ? valid : invalid,
                    out var foreground, out var background,
                    out var foregroundChanged, out var backgroundChanged, out var error));
                Assert.IsNull(foreground);
                Assert.IsNull(background);
                Assert.IsFalse(foregroundChanged);
                Assert.IsFalse(backgroundChanged);
                StringAssert.Contains(error, invalidIsForeground ? "foreground" : "background");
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

        Assert.IsTrue(CopilotNotificationSettings.TryMigrateTables(
            legacyRows, legacyRows, out var migratedRows, out _, out var changed, out _, out var error), error);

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

        Assert.IsTrue(CopilotNotificationSettings.TryMigrateTables(
            migratedRows, migratedRows, out var repeatedMigration, out _, out var changedAgain, out _, out error), error);

        Assert.IsFalse(changedAgain);
        CollectionAssert.AreEqual(migratedRows, repeatedMigration);
    }

    [TestMethod]
    public void MigrateLegacyRows_AddsBackgroundToastAndDoesNotRepairIncompleteTables()
    {
        var legacyRows = CreateRows(_ => (false, false, false))
            .Where(row => row.State != "Waiting for user action")
            .ToArray();

        Assert.IsTrue(CopilotNotificationSettings.TryMigrateTables(
            legacyRows, legacyRows, out _, out var migratedRows, out _, out var changed, out var error), error);
        Assert.IsTrue(changed);
        Assert.IsTrue(migratedRows.Single(row => row.State == "Waiting for user action").Toast);

        var incompleteRows = legacyRows.Take(5).ToArray();
        Assert.IsFalse(CopilotNotificationSettings.TryMigrateTables(
            legacyRows, incompleteRows, out var foreground, out var background,
            out var foregroundChanged, out var backgroundChanged, out error));
        Assert.IsNull(foreground);
        Assert.IsNull(background);
        Assert.IsFalse(foregroundChanged);
        Assert.IsFalse(backgroundChanged);
        StringAssert.Contains(error, "background");
        Assert.AreEqual(5, incompleteRows.Length);
    }

    [TestMethod]
    public void StateDefinitions_CoverEveryNonIdleActivityWithUniqueKeysAndConsistentDefaults()
    {
        var definitions = CopilotNotificationStateDefinitions.All;
        var activities = ((CopilotActivity[])Enum.GetValues(typeof(CopilotActivity)))
            .Where(activity => activity != CopilotActivity.Idle).ToArray();

        Assert.AreEqual(activities.Length, definitions.Count);
        Assert.AreEqual(definitions.Count, definitions.Select(definition => definition.Activity).Distinct().Count());
        Assert.AreEqual(definitions.Count, definitions.Select(definition => definition.Key).Distinct(StringComparer.Ordinal).Count());
        CollectionAssert.AreEquivalent(activities, definitions.Select(definition => definition.Activity).ToArray());

        foreach (var isForeground in new[] { true, false })
        {
            var rows = CopilotNotificationStateDefinitions.DefaultRows(isForeground);
            Assert.AreEqual(definitions.Count, rows.Length);
            for (var i = 0; i < definitions.Count; i++)
            {
                var definition = definitions[i];
                Assert.AreEqual(definition.Key, rows[i].State);
                Assert.AreEqual(rows[i].Overlay, CopilotNotificationSettings.Default.IsOverlayEnabled(definition.Activity, isForeground));
                Assert.AreEqual(rows[i].Flash, CopilotNotificationSettings.Default.IsFlashEnabled(definition.Activity, isForeground));
                Assert.AreEqual(rows[i].Toast, CopilotNotificationSettings.Default.IsToastEnabled(definition.Activity, isForeground));
            }
        }
    }

    [TestMethod]
    public void TryMigrateTables_PreservesExistingOrderAndBothTablesCustomChoices()
    {
        var legacy = CreateRows(activity => (activity == CopilotActivity.Busy, activity == CopilotActivity.Failed, activity == CopilotActivity.Cancelled))
            .Where(row => row.State != "Waiting for user action")
            .Reverse()
            .Append(new CopilotNotificationRow("Idle", true, true, true))
            .ToArray();
        var existing = legacy.Where(row => row.State != "Idle").ToArray();

        Assert.IsTrue(CopilotNotificationSettings.TryMigrateTables(
            legacy, legacy, out var foreground, out var background,
            out var foregroundChanged, out var backgroundChanged, out var error), error);

        Assert.IsTrue(foregroundChanged);
        Assert.IsTrue(backgroundChanged);
        CollectionAssert.AreEqual(existing, foreground.Where(row => row.State != "Waiting for user action").ToArray());
        CollectionAssert.AreEqual(existing, background.Where(row => row.State != "Waiting for user action").ToArray());
        Assert.IsFalse(foreground.Single(row => row.State == "Waiting for user action").Toast);
        Assert.IsTrue(background.Single(row => row.State == "Waiting for user action").Toast);
    }

    [TestMethod]
    public void TryMigrateTables_InvalidEitherTableNeverProducesPartialMigration()
    {
        var legacy = CreateRows(_ => (false, true, false))
            .Where(row => row.State != "Waiting for user action")
            .Append(new CopilotNotificationRow("Idle", true, true, true))
            .ToArray();
        var invalidTables = new[]
        {
            legacy.Where(row => row.State != "Failed").ToArray(),
            legacy.Append(new CopilotNotificationRow("Unknown", false, false, false)).ToArray(),
            legacy.Append(new CopilotNotificationRow("Working", false, false, false)).ToArray(),
            legacy.Append(new CopilotNotificationRow("Idle", false, false, false)).ToArray(),
            legacy.Append(default(CopilotNotificationRow)).ToArray(),
            legacy.Where(row => row.State != "Failed")
                .Append(new CopilotNotificationRow("Waiting for user action", true, true, true)).ToArray(),
        };

        foreach (var invalid in invalidTables)
        {
            var originalInvalid = invalid.ToArray();
            foreach (var invalidIsForeground in new[] { true, false })
            {
                Assert.IsFalse(CopilotNotificationSettings.TryMigrateTables(
                    invalidIsForeground ? invalid : legacy,
                    invalidIsForeground ? legacy : invalid,
                    out var foreground, out var background,
                    out var foregroundChanged, out var backgroundChanged, out var error));
                Assert.IsNull(foreground);
                Assert.IsNull(background);
                Assert.IsFalse(foregroundChanged);
                Assert.IsFalse(backgroundChanged);
                StringAssert.Contains(error, invalidIsForeground ? "foreground" : "background");
                CollectionAssert.AreEqual(originalInvalid, invalid);
                Assert.IsTrue(legacy.Any(row => row.State == "Idle"));
            }
        }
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
