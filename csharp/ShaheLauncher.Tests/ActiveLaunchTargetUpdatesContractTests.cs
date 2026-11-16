using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShaheLauncher.App;
using ShaheLauncher.Core.Sandboxie;
using ShaheLauncher.Core.Scheduling;

namespace ShaheLauncher.Tests
{
    [TestClass, TestCategory("Application"), TestCategory("Scheduling")]
    public sealed class ActiveLaunchTargetUpdatesContractTests
    {
        [DataTestMethod]
        [DataRow("direct", true, "rename")]
        [DataRow("direct", true, "delete")]
        [DataRow("direct", true, "all-delete")]
        [DataRow("direct", true, "cancel")]
        [DataRow("direct", false, "rename")]
        [DataRow("direct", false, "delete")]
        [DataRow("direct", false, "all-delete")]
        [DataRow("direct", false, "cancel")]
        [DataRow("selected", false, "rename")]
        [DataRow("group", false, "rename")]
        [DataRow("scheduled", false, "rename")]
        public void PendingBatchesUseMainWindowTargetUpdates(string entry, bool beforeFirstBatch, string change)
        {
            MigrationRuntimeTestHelpers.WithForm((root, form) =>
            {
                form.InitializeUi();
                string[] users = { "用户A", "用户B", "用户C" };
                string app = PrepareLaunch(root, form, users);
                var starts = new ConcurrentQueue<string>();
                var speech = new ConcurrentQueue<string>();
                using (var paused = new ManualResetEventSlim())
                using (var resume = new ManualResetEventSlim())
                using (var posted = new BlockingCollection<Action>())
                {
                    int gateTaken = 0;
                    int gateTimedOut = 0;
                    Action pause = () =>
                    {
                        if (Interlocked.CompareExchange(ref gateTaken, 1, 0) != 0) return;
                        paused.Set();
                        if (!resume.Wait(5000)) Interlocked.Exchange(ref gateTimedOut, 1);
                    };
                    form.LaunchCallbacks.Log = text =>
                    {
                        if (beforeFirstBatch && text.StartsWith("启动线程开始:", StringComparison.Ordinal)) pause();
                    };
                    form.LaunchCallbacks.DelayMilliseconds = milliseconds =>
                    {
                        if (!beforeFirstBatch) pause();
                    };
                    form.LaunchCallbacks.PostToUi = action => posted.Add(action);
                    form.LaunchCallbacks.StartAppInSandbox = (name, path, directory) =>
                    {
                        starts.Enqueue(name);
                        return true;
                    };
                    form.LaunchCallbacks.Speak = (text, key) => speech.Enqueue(text);

                    try
                    {
                        if (entry == "selected")
                        {
                            form.LaunchSelectedCallback();
                            Action start;
                            Assert.IsTrue(posted.TryTake(out start, 5000), "Launch preparation was not posted");
                            start();
                        }
                        else if (entry == "group")
                            form.LaunchGroupCallback(users);
                        else if (entry == "scheduled")
                            form.LaunchCallbacks.LaunchSelectedSandboxes(users,
                                new[] { new LaunchAppTarget { Path = app, Directory = root } });
                        else
                            MigrationRuntimeTestHelpers.Invoke(form, "StartLaunch", users,
                                new[] { new LaunchAppTarget { Path = app, Directory = root } });

                        Assert.IsTrue(paused.Wait(5000), "Worker did not reach the requested batch boundary");
                        CollectionAssert.AreEqual(beforeFirstBatch ? new string[0] : new[] { "用户A" }, starts.ToArray());
                        Assert.AreSame(form.LaunchState.ActiveLaunchTargets, form.ActiveLaunchTargets);
                        if (change == "rename")
                            Assert.IsTrue(form.RenameSandboxRefsInActiveLaunchByDisplay(
                                new Dictionary<string, string> { { "用户B", "用户B-新" } }));
                        else if (change == "cancel")
                            Assert.IsTrue(form.CancelActiveLaunch());
                        else
                            Assert.IsTrue(form.DeleteSandboxRefsInActiveLaunchByDisplay(
                                change == "all-delete" ? users : new[] { "用户B" }));
                    }
                    finally
                    {
                        resume.Set();
                        if (form.LaunchState.IsLaunching)
                        {
                            Action complete;
                            Assert.IsTrue(posted.TryTake(out complete, 5000), "Worker did not finish after release");
                            complete();
                        }
                    }

                    Assert.AreEqual(0, Volatile.Read(ref gateTimedOut), "A timed-out gate is not valid evidence");
                    string[] expected = change == "rename" ? new[] { "用户A", "用户B-新", "用户C" }
                        : change == "delete" ? new[] { "用户A", "用户C" }
                        : beforeFirstBatch ? new string[0] : new[] { "用户A" };
                    string[] actual = starts.ToArray();
                    CollectionAssert.AreEqual(expected, actual,
                        "Expected starts: [" + string.Join(",", expected) + "]; actual: [" + string.Join(",", actual) + "]");
                    Assert.IsFalse(form.IsLaunching);
                    Assert.IsFalse(form.LaunchState.IsLaunching);
                    Assert.IsNull(form.LaunchState.ActiveLaunchTargets);
                    Assert.AreEqual(0, form.ActiveLaunchTargets.Count);
                    Assert.IsTrue(form.LaunchButton.Enabled);
                    Assert.AreEqual(LaunchScheduler.LaunchButtonIdleText, form.LaunchButton.Text);
                    CollectionAssert.AreEqual(change == "cancel" || change == "all-delete" ? new string[0]
                        : new[] { "已启动" + expected.Length + "个用户" }, speech.ToArray());
                }
            });
        }

        private static string PrepareLaunch(string root, MainForm form, string[] users)
        {
            string sandboxie = Path.Combine(root, "sandboxie");
            Directory.CreateDirectory(sandboxie);
            File.WriteAllText(Path.Combine(sandboxie, "Start.exe"), string.Empty);
            form.SandboxieClient.SandboxiePath = sandboxie;
            string app = Path.Combine(root, "application.exe");
            File.WriteAllText(app, string.Empty);
            form.AppPathList.BeginProgrammaticUpdate();
            form.AppPathList.ReplaceItems(new[] { app }, new[] { app }, new[] { 0 }, 0);
            form.AppPathList.EndProgrammaticUpdate();
            form.SandboxList.SetSandboxRoot(Path.Combine(root, "empty-sandboxes"));
            foreach (string user in users) form.SandboxList.Items.Add(new ListViewItem(user) { Checked = true });
            form.SandboxList.SandboxDisplayNameScanner = () =>
            {
                var maps = new SandboxieDisplayMaps();
                foreach (string user in users)
                {
                    maps.NameToDisplay[user] = user;
                    maps.DisplayToName[user] = user;
                }
                typeof(MainForm).GetField("_sandboxDisplayMaps", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, maps);
                typeof(MainForm).GetField("_sandboxDisplayMapsInitialized", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                return users;
            };
            form.LaunchState.LaunchInterval = 1;
            form.LaunchState.LaunchConcurrencyLimit = 1;
            form.LaunchState.SkipRunningSandboxOnLaunch = false;
            form.LaunchState.RememberVolume = false;
            form.LaunchCallbacks.RunBackground = action => action();
            form.LaunchCallbacks.AddHistory = path => { };
            form.LaunchCallbacks.GetSandboxPids = name => new int[0];
            form.LaunchCallbacks.SetLaunchStatusIfActive = (id, text) => { };
            form.LaunchCallbacks.RefreshVisibleSandboxStates = () => { };
            form.LaunchCallbacks.ScheduleDelayed = (delay, action) => null;
            return app;
        }
    }
}
