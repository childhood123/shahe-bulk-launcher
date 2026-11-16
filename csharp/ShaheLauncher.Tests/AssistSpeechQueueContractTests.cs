using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShaheLauncher.Core.Speech;

namespace ShaheLauncher.Tests
{
    [TestClass, TestCategory("Speech"), DoNotParallelize]
    public sealed class AssistSpeechQueueContractTests
    {
        [DataTestMethod]
        [DataRow("pin_current", "用户A已置顶")]
        [DataRow("refresh_users", "已刷新用户列表")]
        [DataRow("refresh_process", "已刷新进程状态")]
        [DataRow("mute_all", "全部进程已静音")]
        [DataRow("volume_all", "全部进程音量调到55%")]
        [DataRow("switch_output_current", "用户A已切换到耳机")]
        [DataRow("switch_output_all", "全部进程已切换到扬声器")]
        [DataRow("close_current", "已关闭用户A进程")]
        [DataRow("close_all", "已关闭全部进程")]
        [DataRow("locate_current", "已定位到用户A进程")]
        [DataRow("launch_done", "已启动2个用户")]
        public void CompletedMenuResultsReachTheSelectedSpeechBackend(string key, string message)
        {
            WithService((service, spoken) =>
            {
                using (var done = new ManualResetEventSlim())
                {
                    service.Callbacks.LoadAssistBackend = path => Backend((text, interrupt) =>
                    {
                        spoken.Add(text);
                        done.Set();
                    });
                    service.SpeakProcessAssist(message, true, key);
                    Assert.IsTrue(done.Wait(3000), "完成结果未到达辅助朗读接口: " + key);
                    WaitForQueue(service);
                    CollectionAssert.AreEqual(new[] { message }, spoken.ToArray());
                }
            });
        }

        [TestMethod]
        public void DisabledMessageDoesNotSuppressTheSameResultAfterEnabling()
        {
            WithService((service, spoken) =>
            {
                using (var done = new ManualResetEventSlim())
                {
                    service.Callbacks.LoadAssistBackend = path => Backend((text, interrupt) =>
                    {
                        spoken.Add(text);
                        done.Set();
                    });
                    service.SaveSpeechAssistHints(Hints(false));
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                    service.SaveSpeechAssistHints(Hints(true));
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                    Assert.IsTrue(done.Wait(3000), "重新启用后，同一结果不应被关闭时的去重记录丢弃");
                    CollectionAssert.AreEqual(new[] { "用户A已静音" }, spoken.ToArray());
                }
            });
        }

        [TestMethod]
        public void RapidVolumeChangesDiscardQueuedOldLevelsAndKeepOtherResultsInOrder()
        {
            WithService((service, spoken) =>
            {
                ObserveQueuedRequests(service, () =>
                {
                    service.SpeakProcessAssist("用户A音量调到55%", true, "volume_current");
                    service.SpeakProcessAssist("用户A音量调到60%", true, "volume_current");
                    service.SpeakProcessAssist("用户A音量调到65%", true, "volume_current");
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                });
                CollectionAssert.AreEqual(new[] { "用户A音量调到65%", "用户A已静音" }, spoken.ToArray());
            });
        }

        [TestMethod]
        public void DisablingThenReenablingDoesNotReviveQueuedOldResults()
        {
            WithService((service, spoken) =>
            {
                ObserveQueuedRequests(service, () =>
                {
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                    service.SaveSpeechAssistHints(Hints(false));
                    service.SaveSpeechAssistHints(Hints(true));
                    service.SpeakProcessAssist("用户B已静音", true, "mute_current");
                });
                CollectionAssert.AreEqual(new[] { "用户B已静音" }, spoken.ToArray());
            });
        }

        [TestMethod]
        public void DisablingBeforeQueuedOutputSuppressesItWithoutLoadingAnInterface()
        {
            WithService((service, spoken) =>
            {
                int loads = 0;
                service.Callbacks.LoadAssistBackend = path =>
                {
                    loads++;
                    return Backend((text, interrupt) => spoken.Add(text));
                };
                ObserveQueuedRequests(service, () =>
                {
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                    service.SaveSpeechAssistHints(Hints(false));
                });
                Assert.AreEqual(0, loads);
                Assert.AreEqual(0, spoken.Count);
            });
        }

        [DataTestMethod]
        [DataRow("disable")]
        [DataRow("toggle")]
        [DataRow("volume")]
        [DataRow("closing")]
        public void AResultInvalidatedWhileTheInterfaceLoadsIsNeverOutput(string change)
        {
            WithService((service, spoken) =>
            {
                int closing = 0;
                using (var loading = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                using (var lastResult = new ManualResetEventSlim())
                {
                    service.Callbacks.IsWindowClosing = () => Volatile.Read(ref closing) != 0;
                    service.Callbacks.LoadAssistBackend = path => new SpeechAssistBackend
                    {
                        Load = () => { loading.Set(); if (!release.Wait(5000)) throw new TimeoutException(); },
                        IsLoaded = () => true,
                        Output = (text, interrupt) => { spoken.Add(text); lastResult.Set(); }
                    };
                    service.SpeakProcessAssist("用户A音量调到55%", true, "volume_current");
                    try
                    {
                        Assert.IsTrue(loading.Wait(3000), "backend load did not start");
                        if (change == "closing") Interlocked.Exchange(ref closing, 1);
                        else if (change == "volume")
                            service.SpeakProcessAssist("用户A音量调到65%", true, "volume_current");
                        else
                        {
                            service.SaveSpeechAssistHints(Hints(false));
                            if (change == "toggle") service.SaveSpeechAssistHints(Hints(true));
                        }
                    }
                    finally { release.Set(); }

                    WaitForQueue(service);
                    if (change == "volume")
                    {
                        Assert.IsTrue(lastResult.Wait(3000));
                        CollectionAssert.AreEqual(new[] { "用户A音量调到65%" }, spoken.ToArray());
                    }
                    else Assert.AreEqual(0, spoken.Count, "Invalidation during native load must suppress the pending result");
                }
            });
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SlowOutputDoesNotBlockEnqueueOrDisablingHints(bool disable)
        {
            WithService((service, spoken) =>
            {
                using (var outputEntered = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                {
                    int outputCalls = 0;
                    int nativeCalls = 0;
                    int overlaps = 0;
                    int backendTimeouts = 0;
                    Task change = null;
                    bool changedWhileBlocked = false;
                    service.Callbacks.LoadAssistBackend = path => new SpeechAssistBackend
                    {
                        Load = () => { },
                        IsLoaded = () => true,
                        Silence = () =>
                        {
                            if (Interlocked.Increment(ref nativeCalls) != 1) Interlocked.Increment(ref overlaps);
                            Interlocked.Decrement(ref nativeCalls);
                        },
                        Output = (text, interrupt) =>
                        {
                            if (Interlocked.Increment(ref nativeCalls) != 1) Interlocked.Increment(ref overlaps);
                            try
                            {
                                spoken.Add(text);
                                if (Interlocked.Increment(ref outputCalls) == 1)
                                {
                                    outputEntered.Set();
                                    if (!release.Wait(10000)) Interlocked.Increment(ref backendTimeouts);
                                }
                            }
                            finally { Interlocked.Decrement(ref nativeCalls); }
                        }
                    };
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                    try
                    {
                        Assert.IsTrue(outputEntered.Wait(3000), "受控 Output 未开始");
                        change = Task.Factory.StartNew(() =>
                        {
                            service.SpeakProcessAssist("用户B已静音", true, "mute_current");
                            if (disable) service.SaveSpeechAssistHints(Hints(false));
                        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                        changedWhileBlocked = change.Wait(3000);
                    }
                    finally
                    {
                        release.Set();
                        if (change != null) Assert.IsTrue(change.Wait(5000), "状态修改任务未收拢");
                        WaitForQueue(service);
                    }
                    Assert.AreEqual(0, backendTimeouts, "受控接口不应自行超时释放");
                    Assert.IsTrue(changedWhileBlocked, "慢 Output 不应阻塞新消息入队或关闭辅助提示");
                    Assert.AreEqual(0, overlaps, "Silence/Output 必须串行执行");
                    CollectionAssert.AreEqual(disable
                        ? new[] { "用户A已静音" }
                        : new[] { "用户A已静音", "用户B已静音" }, spoken.ToArray());
                }
            });
        }

        [DataTestMethod]
        [DataRow("disable")]
        [DataRow("toggle")]
        [DataRow("volume")]
        [DataRow("closing")]
        public void AResultInvalidatedWhileSilenceRunsIsNeverOutput(string changeKind)
        {
            WithService((service, spoken) =>
            {
                using (var silenceEntered = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                {
                    int closing = 0;
                    int silenceCalls = 0;
                    int backendTimeouts = 0;
                    Task change = null;
                    bool changedWhileBlocked = false;
                    service.Callbacks.IsWindowClosing = () => Volatile.Read(ref closing) != 0;
                    service.Callbacks.LoadAssistBackend = path => new SpeechAssistBackend
                    {
                        Load = () => { },
                        IsLoaded = () => true,
                        Silence = () =>
                        {
                            if (Interlocked.Increment(ref silenceCalls) == 1)
                            {
                                silenceEntered.Set();
                                if (!release.Wait(10000)) Interlocked.Increment(ref backendTimeouts);
                            }
                        },
                        Output = (text, interrupt) => spoken.Add(text)
                    };
                    service.SpeakProcessAssist("用户A音量调到55%", true, "volume_current");
                    try
                    {
                        Assert.IsTrue(silenceEntered.Wait(3000), "受控 Silence 未开始");
                        change = Task.Factory.StartNew(() =>
                        {
                            if (changeKind == "closing") Interlocked.Exchange(ref closing, 1);
                            else if (changeKind == "volume")
                                service.SpeakProcessAssist("用户A音量调到65%", true, "volume_current");
                            else
                            {
                                service.SaveSpeechAssistHints(Hints(false));
                                if (changeKind == "toggle") service.SaveSpeechAssistHints(Hints(true));
                            }
                        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                        changedWhileBlocked = change.Wait(3000);
                    }
                    finally
                    {
                        release.Set();
                        if (change != null) Assert.IsTrue(change.Wait(5000), "消息失效任务未收拢");
                        WaitForQueue(service);
                    }
                    Assert.AreEqual(0, backendTimeouts, "受控接口不应自行超时释放");
                    Assert.IsTrue(changedWhileBlocked, "慢 Silence 不应阻塞设置修改或最新音量入队");
                    CollectionAssert.AreEqual(changeKind == "volume"
                        ? new[] { "用户A音量调到65%" }
                        : new string[0], spoken.ToArray(), "Silence 期间失效的消息不得到达 Output");
                }
            });
        }

        [TestMethod]
        public void SlowOutputKeepsShutdownSerializedWithNativeCalls()
        {
            WithService((service, spoken) =>
            {
                using (var outputEntered = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                using (var shutdownStarted = new ManualResetEventSlim())
                {
                    int outputActive = 0;
                    int unloads = 0;
                    int overlaps = 0;
                    int backendTimeouts = 0;
                    Task shutdown = null;
                    bool shutdownFinishedWhileBlocked = false;
                    service.Callbacks.LoadAssistBackend = path => new SpeechAssistBackend
                    {
                        Load = () => { },
                        IsLoaded = () => true,
                        Output = (text, interrupt) =>
                        {
                            Interlocked.Exchange(ref outputActive, 1);
                            try
                            {
                                outputEntered.Set();
                                if (!release.Wait(10000)) Interlocked.Increment(ref backendTimeouts);
                                spoken.Add(text);
                            }
                            finally { Interlocked.Exchange(ref outputActive, 0); }
                        },
                        Unload = () =>
                        {
                            if (Volatile.Read(ref outputActive) != 0) Interlocked.Increment(ref overlaps);
                            Interlocked.Increment(ref unloads);
                        }
                    };
                    service.SpeakProcessAssist("用户A已静音", true, "mute_current");
                    try
                    {
                        Assert.IsTrue(outputEntered.Wait(3000), "受控 Output 未开始");
                        shutdown = Task.Factory.StartNew(() =>
                        {
                            shutdownStarted.Set();
                            service.ShutdownAssistSpeechRuntime();
                        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                        Assert.IsTrue(shutdownStarted.Wait(3000), "Shutdown 任务未开始");
                        shutdownFinishedWhileBlocked = shutdown.Wait(250);
                    }
                    finally
                    {
                        release.Set();
                        if (shutdown != null) Assert.IsTrue(shutdown.Wait(5000), "Shutdown 任务未收拢");
                        WaitForQueue(service);
                    }
                    Assert.AreEqual(0, backendTimeouts, "受控接口不应自行超时释放");
                    Assert.IsFalse(shutdownFinishedWhileBlocked, "不得在 Output 使用接口时完成卸载");
                    Assert.AreEqual(0, overlaps, "Unload 不得与 Output 并发");
                    Assert.AreEqual(1, unloads);
                    CollectionAssert.AreEqual(new[] { "用户A已静音" }, spoken.ToArray());
                }
            });
        }

        private static void ObserveQueuedRequests(SpeechService service, Action enqueue)
        {
            // Hold the existing native-call lock to model an interface which is busy speaking.
            object callLock = typeof(SpeechService).GetField("_assistSpeechCallLock",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(service);
            lock (callLock) enqueue();
            WaitForQueue(service);
        }

        private static void WaitForQueue(SpeechService service)
        {
            var pending = (Task)typeof(SpeechService).GetField("_assistSpeechTask",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(service);
            Assert.IsTrue(pending.Wait(5000), "辅助朗读队列未完成");
        }

        private static IDictionary<string, object> Hints(bool enabled)
        {
            return new Dictionary<string, object> { { "enabled", enabled } };
        }

        private static SpeechAssistBackend Backend(Action<string, bool> output)
        {
            return new SpeechAssistBackend { Load = () => { }, IsLoaded = () => true, Output = output };
        }

        private static void WithService(Action<SpeechService, List<string>> action)
        {
            string root = Path.Combine(Path.GetTempPath(), "shahe-assist-results-" + Guid.NewGuid().ToString("N"));
            string oldPath = Environment.GetEnvironmentVariable("PATH");
            Directory.CreateDirectory(Path.Combine(root, "lib"));
            File.WriteAllText(Path.Combine(root, "lib", "Tolk.dll"), "test backend boundary");
            var spoken = new List<string>();
            try
            {
                using (var service = new SpeechService(root, Path.Combine(root, "Configurations"),
                    new SpeechServiceCallbacks
                    {
                        EnumerateProcessNames = () => new string[0],
                        LoadAssistBackend = path => Backend((text, interrupt) => spoken.Add(text))
                    })) action(service, spoken);
            }
            finally
            {
                Environment.SetEnvironmentVariable("PATH", oldPath);
                Directory.Delete(root, true);
            }
        }
    }
}
