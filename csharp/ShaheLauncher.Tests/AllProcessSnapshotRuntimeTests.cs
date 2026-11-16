using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShaheLauncher.App;
using ShaheLauncher.Core.Processes;
using ShaheLauncher.Core.Sandboxie;

namespace ShaheLauncher.Tests
{
    [TestClass, TestCategory("ProcessActions")]
    public sealed class AllProcessSnapshotRuntimeTests
    {
        [TestMethod]
        public void MainWindowAllTargetsCaptureOneFreshSnapshotForEachCollection()
        {
            MigrationRuntimeTestHelpers.WithForm((root, form) =>
            {
                ConfigureIsolatedQueries(root, form);
                int operation = 1;
                int snapshotCalls = 0;
                int legacyAllCalls = 0;
                int legacyUserCalls = 0;
                form.ProcessCallbacks.GetSandboxProcessMap = () =>
                {
                    snapshotCalls++;
                    return Snapshot(operation);
                };
                form.ProcessCallbacks.GetAllSandboxPids = () =>
                {
                    legacyAllCalls++;
                    return new[] { operation * 100 + 1 };
                };
                form.ProcessCallbacks.GetSandboxPids = name =>
                {
                    legacyUserCalls++;
                    return new[] { operation * 100 + (name == "用户甲" ? 1 : 2) };
                };

                CollectionAssert.AreEqual(new[] { 101, 102 }, CollectAll(form));
                operation = 2;
                CollectionAssert.AreEqual(new[] { 201, 202 }, CollectAll(form),
                    "A later collection must observe its own process snapshot.");
                Assert.AreEqual(2, snapshotCalls, "Each collection must enumerate the process map exactly once.");
                Assert.AreEqual(0, legacyAllCalls, "The existing snapshot already supplies the fast PID set.");
                Assert.AreEqual(0, legacyUserCalls, "Per-user completion must not enumerate the process map again.");
            });
        }

        [TestMethod]
        public void MainWindowAllVolumeMemoryReusesTheTargetCollectionSnapshot()
        {
            MigrationRuntimeTestHelpers.WithForm((root, form) =>
            {
                ConfigureIsolatedQueries(root, form);
                int snapshotCalls = 0;
                int legacyAllCalls = 0;
                int legacyUserCalls = 0;
                int saves = 0;
                form.ProcessCallbacks.GetSandboxProcessMap = () =>
                {
                    snapshotCalls++;
                    return Snapshot(1);
                };
                form.ProcessCallbacks.GetAllSandboxPids = () =>
                {
                    legacyAllCalls++;
                    return new[] { 101 };
                };
                form.ProcessCallbacks.GetSandboxPids = name =>
                {
                    legacyUserCalls++;
                    return new[] { name == "用户甲" ? 101 : 102 };
                };
                var first = new ProcessAudioSession { Pid = 101, HasVolume = true, MasterVolume = 0.5 };
                var second = new ProcessAudioSession { Pid = 102, HasVolume = true, MasterVolume = 0.5 };
                form.ProcessCallbacks.GetAudioSessions = () => new[] { first, second };
                form.ProcessCallbacks.SaveSettings = () => saves++;
                form.ProcessState.RememberVolume = true;

                using (var done = new ManualResetEventSlim(false))
                {
                    string finalStatus = null;
                    form.ProcessCallbacks.SetStatus = text =>
                    {
                        if (!text.StartsWith("正在", StringComparison.Ordinal))
                        {
                            finalStatus = text;
                            done.Set();
                        }
                    };
                    Assert.IsTrue(form.ProcessActionService.OnAdjustVolumeAllSandboxes(
                        5, form.ProcessState, form.ProcessCallbacks));
                    Assert.IsTrue(done.Wait(5000), "The isolated volume operation did not finish.");
                    Assert.IsTrue(finalStatus.StartsWith("已将全部打开进程音量", StringComparison.Ordinal), finalStatus);
                }

                Assert.AreEqual(0.55, first.MasterVolume, 0.0001);
                Assert.AreEqual(0.55, second.MasterVolume, 0.0001);
                Assert.AreEqual(55, form.ProcessState.SandboxVolumeMemory["用户甲"]);
                Assert.AreEqual(55, form.ProcessState.SandboxVolumeMemory["用户乙"]);
                Assert.AreEqual(1, saves);
                Assert.AreEqual(1, snapshotCalls, "Volume memory must reuse the operation's process snapshot.");
                Assert.AreEqual(0, legacyAllCalls);
                Assert.AreEqual(0, legacyUserCalls, "Remembering volume must not re-enumerate all processes for each user.");
            });
        }

        [DataTestMethod]
        [DataRow("partial")]
        [DataRow("null")]
        [DataRow("throws")]
        public void SnapshotCompletionKeepsMissingUsersDeduplicationAndFailureIsolation(string mode)
        {
            using (var service = new ProcessActionService())
            {
                var client = new SandboxieClient();
                var names = new[] { "BoxA", "BoxB", "BoxC", "BoxD" };
                var maps = client.BuildDisplayMaps(names, new Dictionary<string, string>());
                IDictionary<string, IList<int>> snapshot = mode == "partial"
                    ? new Dictionary<string, IList<int>>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "boxa", new[] { 111, 111, 0 } },
                        { "boxb", new int[0] },
                        { "unlisted", new[] { 555, 555, -1 } }
                    }
                    : null;
                int snapshotCalls = 0;
                int legacyCalls = 0;
                var snapshotsUsed = new List<IDictionary<string, IList<int>>>();
                var fallbackNames = new List<string>();
                var callbacks = new ProcessActionCallbacks
                {
                    ScanSandboxNames = () => names,
                    GetSandboxProcessMap = () =>
                    {
                        snapshotCalls++;
                        if (mode == "throws") throw new IOException("isolated snapshot failure");
                        return snapshot;
                    },
                    GetAllSandboxPids = () => { legacyCalls++; return new[] { 111 }; },
                    GetSandboxPids = name => { legacyCalls++; return new int[0]; },
                    GetSandboxPidsFromSnapshot = (name, captured) =>
                    {
                        snapshotsUsed.Add(captured);
                        return client.GetSandboxPids(name, maps, names, captured, missingName =>
                        {
                            fallbackNames.Add(missingName);
                            if (missingName == "BoxC") throw new IOException("isolated user query failure");
                            int pid = missingName == "BoxA" ? 111 : missingName == "BoxB" ? 222 : 444;
                            return new[] { pid, pid, 0, -1 };
                        });
                    }
                };

                CollectionAssert.AreEqual(mode == "partial"
                    ? new[] { 111, 222, 444, 555 } : new[] { 111, 222, 444 }, CollectAll(service, callbacks));
                Assert.AreEqual(1, snapshotCalls);
                Assert.AreEqual(0, legacyCalls, "Snapshot failure must not cause repeated full-process scans.");
                Assert.AreEqual(4, snapshotsUsed.Count);
                Assert.IsTrue(snapshotsUsed.All(captured => ReferenceEquals(snapshot, captured)),
                    "All per-user lookups must receive the same captured snapshot, including null.");
                CollectionAssert.AreEqual(mode == "partial"
                    ? new[] { "BoxB", "BoxC", "BoxD" } : names, fallbackNames.ToArray(),
                    "Empty and missing entries require fallback; one user failure must not stop later users.");
            }
        }

        [TestMethod]
        public void CloseAllObservesANewSnapshotAfterPidTermination()
        {
            using (var service = new ProcessActionService())
            using (var done = new ManualResetEventSlim(false))
            {
                const int targetPid = 900001;
                bool alive = true;
                int legacyCalls = 0;
                int terminationCommands = 0;
                var snapshotsBeforeTermination = new List<bool>();
                var client = new SandboxieClient();
                string finalStatus = null;
                var callbacks = new ProcessActionCallbacks
                {
                    ScanSandboxNames = () => new string[0],
                    GetSandboxProcessMap = () =>
                    {
                        snapshotsBeforeTermination.Add(alive);
                        return new Dictionary<string, IList<int>>(StringComparer.OrdinalIgnoreCase)
                        {
                            { "boxa", alive ? new[] { targetPid } : new int[0] }
                        };
                    },
                    GetAllSandboxPids = () =>
                    {
                        legacyCalls++;
                        return alive ? new[] { targetPid } : new int[0];
                    },
                    GetSandboxPidsFromSnapshot = (name, captured) => client.GetSandboxPids(
                        name, new SandboxieDisplayMaps(), new string[0], captured, box => new int[0]),
                    GetSandboxieStartExecutable = () => string.Empty,
                    PidExists = pid => pid == targetPid && alive,
                    RunProcessCommand = arguments =>
                    {
                        for (int index = 0; index + 1 < arguments.Count; index++)
                        {
                            if (arguments[index] == "/PID" && arguments[index + 1] == targetPid.ToString())
                            {
                                terminationCommands++;
                                alive = false;
                            }
                        }
                    },
                    PostToUi = action => action(),
                    SetStatus = text =>
                    {
                        if (!text.StartsWith("正在", StringComparison.Ordinal))
                        {
                            finalStatus = text;
                            done.Set();
                        }
                    }
                };

                Assert.IsTrue(service.OnCloseAllSandboxes(callbacks));
                Assert.IsTrue(done.Wait(5000), "The isolated close operation did not finish.");
                Assert.AreEqual("已关闭全部打开进程", finalStatus);
                Assert.IsFalse(alive);
                Assert.IsTrue(terminationCommands > 0);
                CollectionAssert.AreEqual(new[] { true, true, false }, snapshotsBeforeTermination.ToArray(),
                    "The final remaining-process check must not reuse the pre-termination snapshot.");
                Assert.AreEqual(0, legacyCalls);
            }
        }

        private static int[] CollectAll(MainForm form)
        {
            return CollectAll(form.ProcessActionService, form.ProcessCallbacks);
        }

        private static int[] CollectAll(ProcessActionService service, ProcessActionCallbacks callbacks)
        {
            MethodInfo method = typeof(ProcessActionService).GetMethod("GetAllPids",
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(ProcessActionCallbacks) }, null);
            Assert.IsNotNull(method);
            return ((IEnumerable<int>)method.Invoke(service,
                new object[] { callbacks })).ToArray();
        }

        private static IDictionary<string, IList<int>> Snapshot(int operation)
        {
            return new Dictionary<string, IList<int>>(StringComparer.OrdinalIgnoreCase)
            {
                { "boxa", new[] { operation * 100 + 1, operation * 100 + 1, 0 } },
                { "boxb", new[] { operation * 100 + 2 } }
            };
        }

        private static void ConfigureIsolatedQueries(string root, MainForm form)
        {
            form.SandboxieClient.SandboxiePath = Path.Combine(root, "missing-sandboxie");
            var names = new[] { "BoxA", "BoxB" };
            var maps = form.SandboxieClient.BuildDisplayMaps(names,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "BoxA", "用户甲" }, { "BoxB", "用户乙" } });
            Assert.AreEqual("BoxA", form.SandboxieClient.NormalizeSandboxName("用户甲", maps));
            Assert.AreEqual("BoxB", form.SandboxieClient.NormalizeSandboxName("用户乙", maps));
            typeof(MainForm).GetField("_sandboxDisplayMaps", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(form, maps);
            typeof(MainForm).GetField("_officialSandboxNames", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(form, names.ToList());
            typeof(MainForm).GetField("_sandboxDisplayMapsInitialized", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(form, true);
            form.ProcessCallbacks.ScanSandboxNames = () => new[] { "用户甲", "用户乙" };
            form.ProcessCallbacks.GetOfficialSandboxNames = () => names;
            form.ProcessCallbacks.RunSandboxieStart = arguments =>
                throw new InvalidOperationException("The complete isolated snapshot must not require Start.exe.");
            form.ProcessCallbacks.Speak = (text, eventName) => { };
            form.ProcessCallbacks.Log = text => { };
            form.ProcessCallbacks.PostToUi = action => action();
            form.ProcessCallbacks.IsWindowClosing = () => false;
            form.ProcessCallbacks.RefreshProcessUi = refresh => { };
            form.ProcessCallbacks.RefreshVisibleStates = () => true;
        }
    }
}
