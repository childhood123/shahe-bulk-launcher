using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShaheLauncher.Core.Processes;

namespace ShaheLauncher.Tests
{
    [TestClass]
    [TestCategory("ProcessActions")]
    public sealed class CloseProcessFeedbackRuntimeContractTests
    {
        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void CloseAllCancelsLaunchBeforeQueryingOrTerminatingProcesses(bool hasTargets)
        {
            using (var service = new ProcessActionService())
            using (var posted = new BlockingCollection<Action>())
            {
                var operations = new ConcurrentQueue<string>();
                var callbacks = new ProcessActionCallbacks
                {
                    CancelActiveLaunch = () => operations.Enqueue("cancel"),
                    GetAllSandboxPids = () =>
                    {
                        operations.Enqueue("query");
                        return hasTargets ? new[] { int.MaxValue } : new int[0];
                    },
                    GetSandboxieStartExecutable = () => @"C:\test-only\Start.exe",
                    RunSandboxieStart = args =>
                    {
                        operations.Enqueue("terminate");
                        return Tuple.Create(0, "");
                    },
                    PidExists = pid => false,
                    RunProcessCommand = args => operations.Enqueue("terminate"),
                    PostToUi = action => posted.Add(action)
                };

                Assert.IsTrue(service.OnCloseAllSandboxes(callbacks));
                Action complete;
                Assert.IsTrue(posted.TryTake(out complete, 5000), "Close worker did not post its result");
                complete();

                string[] observed = operations.ToArray();
                Assert.AreEqual(1, Array.FindAll(observed, operation => operation == "cancel").Length,
                    "Close all must cancel pending launches once, even when no process has started yet.");
                Assert.AreEqual("cancel", observed[0],
                    "Pending launches must be cancelled before discovering or terminating their processes.");
                CollectionAssert.Contains(observed, "query");
                if (hasTargets) CollectionAssert.Contains(observed, "terminate");
            }
        }

        [DataTestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void CloseCompletionPreservesSpeechAndRefreshScope(bool all, bool hasTargets)
        {
            using (var service = new ProcessActionService())
            using (var posted = new BlockingCollection<Action>())
            {
                var events = new List<string>();
                var callbacks = new ProcessActionCallbacks
                {
                    ResolveSandboxNames = name => Tuple.Create("Box1", "用户一"),
                    GetSandboxPids = name => hasTargets ? new[] { int.MaxValue } : new int[0],
                    GetAllSandboxPids = () => hasTargets ? new[] { int.MaxValue } : new int[0],
                    GetSandboxieStartExecutable = () => @"C:\test-only\Start.exe",
                    GetOfficialSandboxNames = () => new[] { "Box1" },
                    RunSandboxieStart = args => Tuple.Create(0, ""),
                    PidExists = pid => false,
                    RunProcessCommand = args => Assert.Fail("No PID fallback should be necessary"),
                    PostToUi = action => posted.Add(action),
                    SetStatus = text => events.Add("status:" + text),
                    Speak = (text, key) => events.Add("speak:" + key + ":" + text),
                    RefreshProcessUi = full => events.Add("refresh:" + full),
                    RefreshVisibleStates = () => { events.Add("states"); return true; }
                };
                Assert.IsTrue(all ? service.OnCloseAllSandboxes(callbacks)
                    : service.OnCloseCurrentSandbox("Box1", callbacks));
                Action complete;
                Assert.IsTrue(posted.TryTake(out complete, 5000), "Close worker did not post its result");
                events.Clear();
                complete();
                string status = all
                    ? (hasTargets ? "已关闭全部打开进程" : "当前没有可关闭的全部打开进程")
                    : (hasTargets ? "已关闭当前打开的进程: 用户一" : "当前用户 用户一 没有可关闭的已开进程");
                var expected = new List<string> { "status:" + status };
                if (hasTargets)
                {
                    expected.Add(all ? "speak:close_all:已关闭全部进程" : "speak:close_current:已关闭用户一进程");
                }
                else
                {
                    expected.Add(all ? "speak:close_all:没有可关闭的进程" : "speak:close_current:用户一没有可关闭的进程");
                }
                expected.Add("refresh:" + hasTargets);
                expected.Add("states");
                CollectionAssert.AreEqual(expected, events);
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void CurrentPartialOrFailedCloseDoesNotAnnounceSuccess(bool closesOne)
        {
            using (var service = new ProcessActionService())
            using (var posted = new BlockingCollection<Action>())
            {
                var alive = new HashSet<int> { int.MaxValue, int.MaxValue - 1 };
                var events = new List<string>();
                var callbacks = new ProcessActionCallbacks
                {
                    ResolveSandboxNames = name => Tuple.Create("Box1", "用户一"),
                    GetSandboxPids = name => new[] { int.MaxValue, int.MaxValue - 1 },
                    GetSandboxieStartExecutable = () => @"C:\test-only\Start.exe",
                    RunSandboxieStart = args => Tuple.Create(1, "isolated failure"),
                    PidExists = pid => alive.Contains(pid),
                    RunProcessCommand = args => { if (closesOne) alive.Remove(int.MaxValue); },
                    PostToUi = action => posted.Add(action),
                    SetStatus = text => events.Add(text),
                    Speak = (text, key) => events.Add("speak:" + key + ":" + text),
                    RefreshProcessUi = full => events.Add("refresh:" + full),
                    RefreshVisibleStates = () => { events.Add("states"); return true; }
                };
                Assert.IsTrue(service.OnCloseCurrentSandbox("Box1", callbacks));
                Action complete;
                Assert.IsTrue(posted.TryTake(out complete, 5000));
                events.Clear();
                complete();
                CollectionAssert.AreEqual(new[] {
                    closesOne ? "已关闭部分进程，仍有进程未关闭: 用户一" : "未关闭任何进程: 用户一",
                    closesOne ? "speak:close_current:用户一部分进程已关闭" : "speak:close_current:关闭用户一进程失败",
                    "refresh:True", "states" }, events);
            }
        }

        [DataTestMethod]
        [DataRow("closed_some", 2, true, "已关闭部分进程")]
        [DataRow("partially_closed", 0, true, "已关闭部分进程")]
        [DataRow("none_closed", 0, false, "关闭全部进程失败")]
        public void CloseAllPartialFeedbackReportsActualOutcome(string status, int closed, bool any, string expectedSpeech)
        {
            using (var service = new ProcessActionService())
            {
                var spoken = new List<string>();
                bool? refresh = null;
                var callbacks = new ProcessActionCallbacks
                {
                    PostToUi = action => action(),
                    Speak = (text, key) => spoken.Add(key + ":" + text),
                    RefreshProcessUi = full => refresh = full
                };
                typeof(ProcessActionService).GetMethod("PostCloseStatus",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(service, new object[] { callbacks, status, closed, any });
                CollectionAssert.AreEqual(new[] { "close_all:" + expectedSpeech }, spoken);
                Assert.AreEqual(true, refresh);
            }
        }
    }
}
