using System;
using System.Threading;
using NUnit.Framework;

namespace AB.Assignment.Tests {
    public class AssignmentTests : AssignmentTestBase {
        // ---- user id ----

        [Test]
        public void FirstRunGeneratesAndPersistsUserId() {
            AssignmentResult first = StartSession(ConfigA());
            Assert.AreEqual(32, first.UserId.Length);
            Assert.AreEqual(first.UserId, Store.Values[AssignmentEngine.UserIdKey]);

            AssignmentResult second = StartSession();
            Assert.AreEqual(first.UserId, second.UserId);
            Assert.AreNotEqual(first.SessionId, second.SessionId);
        }

        [Test]
        public void UserIdIsAvailableWithoutDecidingTheGroup() {
            NewProcess();
            string userId = ABAssignment.UserId;
            Assert.AreEqual(32, userId.Length);
            Assert.IsFalse(ABAssignment.TryGetCurrent(out _));
            Assert.AreEqual(0, Assignments().Count);

            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(), null);
            AssignmentResult result = ABAssignment.Current;
            Assert.AreEqual(userId, result.UserId);
            Assert.AreEqual(AssignmentResult.SourceRemoteThisSession, result.ConfigSource);
        }

        [Test]
        public void NewInstallGetsNewUserIdAndIndependentDraw() {
            AssignmentResult first = StartSession(ConfigA());
            Store = new FakeStore(); // reinstall clears PlayerPrefs
            AssignmentResult reinstalled = StartSession(ConfigA());
            Assert.AreNotEqual(first.UserId, reinstalled.UserId);
            Assert.AreEqual(Bucketing.Bucket(ExperimentA, reinstalled.UserId), reinstalled.Bucket);
        }

        // ---- when the group is decided ----

        [Test]
        public void FirstSessionIsAssignedFromAValueThatArrivesBeforeTheGroupIsNeeded() {
            AssignmentResult result = StartSession(ConfigA());
            Assert.AreEqual(ExperimentA, result.ExperimentId);
            Assert.AreEqual(AssignmentResult.SourceRemoteThisSession, result.ConfigSource);
            Assert.AreEqual(5000, result.MeticaPercentageBasisPoints);
            Assert.IsTrue(result.Enabled);
            Assert.IsTrue(result.IsNewAssignment);

            AssignmentResult next = StartSession();
            Assert.AreEqual(AssignmentResult.SourceCachedRemote, next.ConfigSource);
            Assert.AreEqual(result.Group, next.Group);
            Assert.IsFalse(next.IsNewAssignment);
        }

        [Test]
        public void FirstSessionIsUnassignedWhenTheGroupIsNeededBeforeAnyValue() {
            AssignmentResult result = StartSession();
            Assert.AreEqual(Group.Unassigned, result.Group);
            Assert.AreEqual("unassigned", result.Label);
            Assert.AreEqual(AssignmentResult.SourceUnassignedWaiting, result.ConfigSource);
            Assert.IsFalse(result.RunMetica);
            Assert.AreEqual("", result.ExperimentId);
            Assert.AreEqual(-1, result.Bucket);
            Assert.AreEqual(32, result.UserId.Length);
            Assert.AreEqual("unassigned|AdBreak", ABAssignment.TagPlacement("AdBreak"));

            // The value arrives later in the same session: the group stays fixed; it applies next session.
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(), null);
            Assert.AreSame(result, ABAssignment.Current);
            Assert.AreEqual(Group.Unassigned, ABAssignment.Current.Group);

            AssignmentResult next = StartSession();
            Assert.AreEqual(ExperimentA, next.ExperimentId);
            Assert.AreEqual(AssignmentResult.SourceCachedRemote, next.ConfigSource);
        }

        [Test]
        public void OfflineInstallStaysUnassignedUntilAValueArrivesInTime() {
            NewProcess();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.FetchFailed, null, "offline");
            Assert.AreEqual(AssignmentResult.SourceUnassignedWaiting, ABAssignment.Current.ConfigSource);

            NewProcess();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.FetchFailed, null, "offline");
            Assert.AreEqual(Group.Unassigned, ABAssignment.Current.Group);

            AssignmentResult online = StartSession(ConfigA());
            Assert.AreEqual(AssignmentResult.SourceRemoteThisSession, online.ConfigSource);
            Assert.AreEqual(ExperimentA, online.ExperimentId);
        }

        [Test]
        public void AFreshValueBeforeTheGroupIsNeededWinsOverTheCache() {
            StartSession(ConfigA());
            AssignmentResult result = StartSession(ConfigB());
            Assert.AreEqual(ExperimentB, result.ExperimentId);
            Assert.AreEqual(AssignmentResult.SourceRemoteThisSession, result.ConfigSource);
        }

        [Test]
        public void ReportingTheFetchDoesNotDecideTheGroup() {
            NewProcess();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.FetchFailed, null, "offline");
            Assert.AreEqual(0, Assignments().Count);
            Assert.AreEqual(1, ConfigFetches().Count);
            Assert.IsFalse(ABAssignment.TryGetCurrent(out _));

            ABAssignment.ReportAdsInit(AdsInitStage.Started);
            Assert.IsTrue(ABAssignment.TryGetCurrent(out AssignmentResult decided));
            Assert.AreEqual(AssignmentResult.SourceUnassignedWaiting, decided.ConfigSource);
            Assert.AreEqual(1, Assignments().Count);
        }

        [Test]
        public void TagPlacementDecidesTheGroupOnFirstUse() {
            SetUserId(FindUserId(ExperimentA, 5000, Group.Metica));
            NewProcess();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(), null);
            Assert.AreEqual("metica|MissionComplete", ABAssignment.TagPlacement("MissionComplete"));
            Assert.IsTrue(ABAssignment.TryGetCurrent(out _));
        }

        [Test]
        public void EveryReadReturnsTheSameSession() {
            AssignmentResult first = StartSession(ConfigA());
            Assert.AreSame(first, ABAssignment.Current);
            Assert.AreEqual(1, Assignments().Count);
        }

        [Test]
        public void StorageFailureIsUnassignedWithAnError() {
            Store.ThrowOnKey = AssignmentEngine.UserIdKey;
            AssignmentResult result = StartSession(ConfigA());
            Assert.AreEqual(Group.Unassigned, result.Group);
            Assert.AreEqual(AssignmentResult.SourceUnassignedError, result.ConfigSource);
            Assert.IsNotEmpty(Errors);
        }

        // ---- determinism, cache and experiments ----

        [Test]
        public void GroupIsAPureFunctionOfUserAndExperiment() {
            SetUserId("user-1");
            AssignmentResult first = StartSession(ConfigA());
            Assert.AreEqual(Bucketing.Bucket(ExperimentA, "user-1"), first.Bucket);
            Assert.AreEqual(Bucketing.GroupFor(first.Bucket, 5000), first.Group);
            Assert.AreEqual(first.Group == Group.Metica, first.RunMetica);

            Store.Values.Remove(AssignmentEngine.EnrollmentKey);
            AssignmentResult again = StartSession(ConfigA());
            Assert.AreEqual(first.Group, again.Group);
            Assert.AreEqual(first.Bucket, again.Bucket);
            Assert.IsTrue(again.IsNewAssignment);
        }

        [Test]
        public void ValueReceivedAfterTheGroupIsDecidedAppliesFromTheNextSession() {
            StartSession(ConfigA());
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigB(), null);
            Assert.AreEqual(ExperimentA, ABAssignment.Current.ExperimentId, "no change mid-session");

            AssignmentResult next = StartSession();
            Assert.AreEqual(ExperimentB, next.ExperimentId);
            Assert.AreEqual(AssignmentResult.SourceCachedRemote, next.ConfigSource);
            Assert.AreEqual(9000, next.MeticaPercentageBasisPoints);
            Assert.IsTrue(next.IsNewAssignment);
        }

        [TestCase(RemoteConfigStatus.Success, null)]
        [TestCase(RemoteConfigStatus.FetchFailed, null)]
        [TestCase(RemoteConfigStatus.ActivationFailed, null)]
        [TestCase(RemoteConfigStatus.Success, "{\"experiment_id\":\"studio_mygame-20261021-10\",\"metica_percentage\":20,\"enabled\":true}")]
        [TestCase(RemoteConfigStatus.Success, "not json")]
        public void MissingFailedOrInvalidBeforeTheGroupIsNeededUsesTheCache(RemoteConfigStatus status, string value) {
            CacheConfig(ConfigB());
            NewProcess();
            ABAssignment.ReportRemoteConfig(status, value, "error");
            AssignmentResult result = ABAssignment.Current;
            Assert.AreEqual(ExperimentB, result.ExperimentId);
            Assert.AreEqual(AssignmentResult.SourceCachedRemote, result.ConfigSource);
            Assert.AreEqual(ExperimentB, StartSession().ExperimentId, "the cache is unchanged");
        }

        [Test]
        public void InvalidValueWithoutCacheLeavesTheSessionUnassigned() {
            AssignmentResult result = StartSession("{\"experiment_id\":\"bad\"}");
            Assert.AreEqual(Group.Unassigned, result.Group);
            Assert.AreEqual(AssignmentResult.SourceUnassignedWaiting, result.ConfigSource);
            Assert.AreEqual("invalid", ConfigFetches()[0].Payload["fetch_status"]);
            Assert.IsNotEmpty(Warnings);
        }

        [Test]
        public void UnreadableCacheIsIgnored() {
            Store.Values[AssignmentEngine.ConfigKey] = "{garbage";
            Assert.AreEqual(AssignmentResult.SourceUnassignedWaiting, StartSession().ConfigSource);
            Assert.AreEqual(AssignmentResult.SourceRemoteThisSession, StartSession(ConfigA()).ConfigSource);
        }

        [Test]
        public void CachedValueAppliesNextSessionEvenOffline() {
            string user = FindUserId(ExperimentA, 5000, Group.Metica);
            SetUserId(user);
            AssignmentResult one = StartSession(ConfigA());
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigB(false), null);

            NewProcess();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.FetchFailed, null, "offline");
            AssignmentResult two = ABAssignment.Current;
            Assert.AreEqual(ExperimentB, two.ExperimentId);
            Assert.AreEqual(Bucketing.GroupFor(Bucketing.Bucket(ExperimentB, user), 9000), two.Group);
            Assert.IsTrue(one.RunMetica);
            Assert.IsFalse(two.RunMetica, "kill switch in B");
            Assert.AreEqual(false, Assignments()[1].Payload["metica_route"]);
        }

        [TestCase(Group.Metica, Group.Metica)]
        [TestCase(Group.Baseline, Group.Metica)]
        [TestCase(Group.Baseline, Group.Baseline)]
        public void RampKeepsTheBucketAndMovesOnlyBaselineBelowTheNewShare(Group before, Group after) {
            string user = FindRampUserId(before, after);
            SetUserId(user);
            AssignmentResult a = StartSession(ConfigA());
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, RampConfig(ExperimentB, "90", ExperimentA), null);
            AssignmentResult b = StartSession();

            Assert.AreEqual(before, a.Group);
            Assert.AreEqual(after, b.Group);
            Assert.AreEqual(ExperimentB, b.ExperimentId);
            Assert.AreEqual(9000, b.MeticaPercentageBasisPoints);
            Assert.AreEqual(a.Bucket, b.Bucket);
            Assert.IsTrue(b.IsNewAssignment);
            Assert.AreEqual(ExperimentB, Assignments()[1].Payload["experiment_id"]);
            Assert.AreEqual("cached_remote", Assignments()[1].Payload["config_source"]);
            Assert.AreEqual(ExperimentA, Assignments()[1].Payload["bucketing_experiment_id"]);
            Assert.AreEqual((long)Bucketing.Bucket(ExperimentA, user), Assignments()[1].Payload["bucket"]);
        }

        [Test]
        public void RampWithTheKillSwitchKeepsTheBucketAndGroupButRoutesNoDevice() {
            string user = FindRampUserId(Group.Baseline, Group.Metica);
            SetUserId(user);
            AssignmentResult a = StartSession(ConfigA());
            Assert.AreEqual(Group.Baseline, a.Group);
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success,
                RampConfig(ExperimentB, "90", ExperimentA, enabled: false), null);

            AssignmentResult disabled = StartSession();
            Assert.AreEqual(Group.Metica, disabled.Group, "the ramp moved the device");
            Assert.AreEqual(a.Bucket, disabled.Bucket);
            Assert.IsFalse(disabled.Enabled);
            Assert.IsFalse(disabled.RunMetica, "the kill switch routes no device to Metica");
            SentEvent disabledEvent = Assignments()[Assignments().Count - 1];
            Assert.AreEqual("metica", disabledEvent.Payload["group"]);
            Assert.AreEqual(false, disabledEvent.Payload["metica_route"]);
            Assert.AreEqual(ExperimentA, disabledEvent.Payload["bucketing_experiment_id"]);
            Assert.AreEqual((long)a.Bucket, disabledEvent.Payload["bucket"]);
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, RampConfig(ExperimentB, "90", ExperimentA), null);

            AssignmentResult enabled = StartSession();
            Assert.AreEqual(Group.Metica, enabled.Group);
            Assert.AreEqual(a.Bucket, enabled.Bucket);
            Assert.IsTrue(enabled.RunMetica);
        }

        [TestCase(Group.Baseline, Group.Metica, "metica", Group.Baseline, false)]
        [TestCase(Group.Baseline, Group.Baseline, "baseline", Group.Metica, true)]
        public void RampWithTheDebugOverrideKeepsTheRampedGroupAndChangesOnlyTheRoute(Group before, Group after,
                                                                                    string label, Group forced,
                                                                                    bool runMetica) {
            string user = FindRampUserId(before, after);
            SetUserId(user);
            AssignmentResult a = StartSession(ConfigA());
            Assert.AreEqual(before, a.Group);
            ABAssignment.SetDebugOverride(forced);
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, RampConfig(ExperimentB, "90", ExperimentA), null);

            AssignmentResult b = StartSession();
            Assert.AreEqual(after, b.Group, "the group comes from the kept bucket");
            Assert.AreEqual(a.Bucket, b.Bucket);
            Assert.AreEqual(runMetica, b.RunMetica, "the override decides the route");
            SentEvent assignment = Assignments()[Assignments().Count - 1];
            Assert.AreEqual(label, b.Label);
            Assert.AreEqual(label, assignment.Payload["group"]);
            Assert.AreEqual(runMetica, assignment.Payload["metica_route"]);
            Assert.AreEqual(ExperimentA, assignment.Payload["bucketing_experiment_id"]);
        }

        [Test]
        public void RampNeverMovesAMeticaDeviceToBaseline() {
            for (int i = 0; i < 10000; i++) {
                int bucket = Bucketing.Bucket(ExperimentA, "user-" + i);
                if (Bucketing.GroupFor(bucket, 5000) == Group.Metica) {
                    Assert.AreEqual(Group.Metica, Bucketing.GroupFor(bucket, 9000));
                }
            }
        }

        [Test]
        public void AToBToARestoresTheOriginalGroup() {
            string user = FindUserId(ExperimentA, 5000, Group.Baseline);
            SetUserId(user);
            AssignmentResult a1 = StartSession(ConfigA());
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigB(), null);
            AssignmentResult b = StartSession();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(), null);
            AssignmentResult a2 = StartSession();

            Assert.AreEqual(Group.Baseline, a1.Group);
            Assert.AreEqual(Bucketing.GroupFor(Bucketing.Bucket(ExperimentB, user), 9000), b.Group);
            Assert.AreEqual(a1.Group, a2.Group);
            Assert.AreEqual(a1.Bucket, a2.Bucket);
            Assert.IsFalse(a2.IsNewAssignment);
        }

        [Test]
        public void TwoDevicesWithDifferentCachesReportTheirOwnExperiment() {
            StartSession(ConfigA());
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigB(), null);
            AssignmentResult one = StartSession();

            Store = new FakeStore();
            AssignmentResult two = StartSession(ConfigA());

            Assert.AreEqual(ExperimentB, one.ExperimentId);
            Assert.AreEqual(Bucketing.GroupFor(Bucketing.Bucket(ExperimentB, one.UserId), 9000), one.Group);
            Assert.AreEqual(ExperimentA, two.ExperimentId);
            Assert.AreEqual(Bucketing.GroupFor(Bucketing.Bucket(ExperimentA, two.UserId), 5000), two.Group);
        }

        // ---- kill switch ----

        [Test]
        public void KillSwitchEnableDisableEnableKeepsGroupAndLabel() {
            string user = FindUserId(ExperimentA, 5000, Group.Metica);
            SetUserId(user);

            AssignmentResult enabled = StartSession(ConfigA());
            Assert.IsTrue(enabled.RunMetica);
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(false), null);
            Assert.IsTrue(ABAssignment.Current.RunMetica, "not mid-session");

            AssignmentResult disabled = StartSession();
            Assert.AreEqual(Group.Metica, disabled.Group);
            Assert.AreEqual("metica", disabled.Label);
            Assert.IsFalse(disabled.Enabled);
            Assert.IsFalse(disabled.RunMetica);
            Assert.AreEqual("metica|MissionComplete", ABAssignment.TagPlacement("MissionComplete"));
            SentEvent ping = Assignments()[Assignments().Count - 1];
            Assert.AreEqual("metica", ping.Payload["group"]);
            Assert.AreEqual(false, ping.Payload["metica_route"]);
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(true), null);

            AssignmentResult reenabled = StartSession();
            Assert.AreEqual(Group.Metica, reenabled.Group);
            Assert.IsTrue(reenabled.RunMetica);
            Assert.AreEqual(enabled.Bucket, reenabled.Bucket);
            Assert.AreEqual(true, Assignments()[Assignments().Count - 1].Payload["metica_route"]);
        }

        [Test]
        public void KillSwitchReceivedBeforeTheGroupIsNeededAppliesInTheSameSession() {
            SetUserId(FindUserId(ExperimentA, 5000, Group.Metica));
            StartSession(ConfigA());
            AssignmentResult result = StartSession(ConfigA(false));
            Assert.AreEqual(Group.Metica, result.Group);
            Assert.IsFalse(result.RunMetica);
        }

        [Test]
        public void KillSwitchAppliesInTheSameSessionWhenSavingTheConfigFails() {
            SetUserId(FindUserId(ExperimentA, 5000, Group.Metica));
            CacheConfig(ConfigA());
            Store.ThrowOnWriteKey = AssignmentEngine.ConfigKey;
            AssignmentResult result = StartSession(ConfigA(false));
            Assert.AreEqual(Group.Metica, result.Group);
            Assert.AreEqual(AssignmentResult.SourceRemoteThisSession, result.ConfigSource);
            Assert.IsFalse(result.RunMetica, "the kill switch received this session applies");
            Assert.IsTrue(Errors.Exists(e => e.Contains("Saving the remote config failed")));
            Assert.AreEqual(1, ConfigFetches().Count);
            Assert.AreEqual("success", ConfigFetches()[0].Payload["fetch_status"]);
        }

        [Test]
        public void AFailedSaveAfterTheGroupIsDecidedIsNotLoggedAsCached() {
            AssignmentResult first = StartSessionCached(ConfigA());
            string stored = Store.Values[AssignmentEngine.ConfigKey];
            Store.ThrowOnWriteKey = AssignmentEngine.ConfigKey;
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(false), null);
            Assert.IsTrue(Errors.Exists(e => e.Contains("Saving the remote config failed")));
            Assert.IsFalse(Infos.Exists(m => m.Contains("Cached remote config")), "nothing was cached");
            Assert.AreEqual(stored, Store.Values[AssignmentEngine.ConfigKey]);
            Assert.AreEqual(first.RunMetica, ABAssignment.Current.RunMetica, "the group stays fixed for the session");
        }

        [Test]
        public void KillSwitchWinsOverTheDebugOverride() {
            string user = FindUserId(ExperimentA, 5000, Group.Baseline);
            SetUserId(user);
            StartSession(ConfigA());
            ABAssignment.SetDebugOverride(Group.Metica);

            AssignmentResult disabled = StartSession(ConfigA(false));
            Assert.IsFalse(disabled.Enabled);
            Assert.IsFalse(disabled.RunMetica, "the kill switch wins over the debug override");
            Assert.AreEqual(false, Assignments()[Assignments().Count - 1].Payload["metica_route"]);

            AssignmentResult enabled = StartSession(ConfigA());
            Assert.IsTrue(enabled.RunMetica, "the override still applies when enabled is true");
        }

        [Test]
        public void KillSwitchOverDebugOverrideIsLogged() {
            StartSession(ConfigA());
            ABAssignment.SetDebugOverride(Group.Metica);
            Warnings.Clear();

            StartSession(ConfigA(false));
            Assert.IsTrue(Warnings.Exists(w => w.Contains("Debug override ignored") && w.Contains("kill switch")),
                "QA can see why the override did nothing");
        }

        // ---- debug override, placement tags, threading, custom ids ----

        [Test]
        public void DebugOverrideChangesRouteFromNextSessionButNotGroupOrLabel() {
            string user = FindUserId(ExperimentA, 5000, Group.Baseline);
            SetUserId(user);
            StartSession(ConfigA());
            ABAssignment.SetDebugOverride(Group.Metica);
            Assert.IsFalse(ABAssignment.Current.RunMetica, "not mid-session");

            AssignmentResult overridden = StartSession();
            Assert.IsTrue(overridden.RunMetica);
            Assert.AreEqual(Group.Baseline, overridden.Group);
            Assert.AreEqual("baseline|AdBreak", ABAssignment.TagPlacement("AdBreak"));

            ABAssignment.SetDebugOverride(null);
            Assert.IsFalse(StartSession().RunMetica);
        }

        [Test]
        public void TagPlacementFormats() {
            string user = FindUserId(ExperimentA, 5000, Group.Metica);
            SetUserId(user);
            StartSession(ConfigA());
            Assert.AreEqual("metica|none", ABAssignment.TagPlacement(null));
            Assert.AreEqual("metica|none", ABAssignment.TagPlacement(""));
            Assert.AreEqual("metica|UnlockTruckOnMissionComplete", ABAssignment.TagPlacement("UnlockTruckOnMissionComplete"));
            Assert.AreEqual("metica|banner", ABAssignment.TagPlacement("metica|banner"));
            Assert.AreEqual("baseline|banner", ABAssignment.TagPlacement("baseline|banner"));
            Assert.AreEqual("unassigned|x", ABAssignment.TagPlacement("unassigned|x"));
        }

        [Test]
        public void TagPlacementAndCurrentAreSafeOffTheMainThreadOnceDecided() {
            string user = FindUserId(ExperimentA, 5000, Group.Metica);
            SetUserId(user);
            StartSession(ConfigA());
            string tag = null;
            string userId = null;
            var thread = new Thread(() => {
                tag = ABAssignment.TagPlacement("2XCoins");
                userId = ABAssignment.Current.UserId;
            });
            thread.Start();
            thread.Join();
            Assert.AreEqual("metica|2XCoins", tag);
            Assert.AreEqual(user, userId);
            Assert.IsFalse(Store.AccessedFromOtherThread);
        }

        [Test]
        public void OffThreadUseBeforeTheGroupIsDecidedDoesNotDecideIt() {
            NewProcess();
            Assert.IsNotNull(ABAssignment.UserId); // records the main thread
            string tag = null;
            var thread = new Thread(() => { tag = ABAssignment.TagPlacement("2XCoins"); });
            thread.Start();
            thread.Join();
            Assert.AreEqual("unassigned|2XCoins", tag);
            Assert.IsFalse(ABAssignment.TryGetCurrent(out _));
            Assert.IsFalse(Store.AccessedFromOtherThread);
            Assert.AreEqual(1, Errors.Count);
            StringAssert.Contains("not decided yet", Errors[0], "the group was not decided");
            StringAssert.Contains("Read Current", Errors[0], "the error says what to do");
            StringAssert.Contains("main thread", Errors[0]);
        }

        [Test]
        public void CustomIdsNeverChangeGroupBucketOrUserId() {
            NewProcess();
            ABAssignment.ReportRemoteConfig(RemoteConfigStatus.Success, ConfigA(), null);
            ABAssignment.AddCustomUserId("device_unique_identifier", "before-decision");
            AssignmentResult before = ABAssignment.Current;
            ABAssignment.AddCustomUserId("player", "p-1");
            AssignmentResult next = StartSession();
            Assert.AreEqual(before.UserId, next.UserId);
            Assert.AreEqual(before.Group, next.Group);
            Assert.AreEqual(before.Bucket, next.Bucket);
        }

        [Test]
        public void DatesUseUtc() {
            Clock.UtcNow = new DateTime(2026, 10, 16, 23, 59, 0, DateTimeKind.Utc);
            StartSession(ConfigA());
            Assert.AreEqual("2026-10-16", Assignments()[0].Payload["activity_date_utc"]);
        }
    }
}
