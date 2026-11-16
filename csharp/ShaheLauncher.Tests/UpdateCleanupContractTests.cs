using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using ShaheLauncher.Core.Constants;
using ShaheLauncher.Core.Runtime;
using ShaheLauncher.Core.Updates;

namespace ShaheLauncher.Tests
{
    [TestClass]
    [TestCategory("Updates")]
    public sealed class UpdateCleanupContractTests
    {
        [TestMethod]
        public void RemovesCompletedHelperRequestAndObsoleteFilesWhileKeepingUserData()
        {
            using (var fixture = new Fixture())
            {
                string[] keep = { "Configurations/user.ini", "logs/existing.log", "tenp/restore_temp/backup.dat",
                    "tenp/unknown.txt", "extra.dll", "Core.dll", "沙河批量打开器.exe" };
                foreach (string relative in keep) fixture.Write(relative, relative);
                string backup = Path.Combine(fixture.Root, "failed-update-backup", "old.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                File.WriteAllText(backup, "recovery");

                string originalWorkingDirectory = Environment.CurrentDirectory;
                fixture.Runtime.CleanupLegacyReleaseArtifacts();

                Assert.AreEqual(originalWorkingDirectory, Environment.CurrentDirectory, "Ordinary startup working directory must not change.");
                Assert.IsFalse(Directory.Exists(fixture.Helper), "Completed updater copy must be removed.");
                Assert.IsFalse(File.Exists(fixture.Request), "Completed request must be removed.");
                Assert.IsFalse(File.Exists(Path.Combine(fixture.App, "ShaheLauncher.Core.dll")));
                Assert.IsFalse(File.Exists(fixture.Executable + ".config"));
                foreach (string relative in keep) Assert.AreEqual(relative, File.ReadAllText(Path.Combine(fixture.App, relative)));
                Assert.AreEqual("recovery", File.ReadAllText(backup));
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsTrue(Directory.Exists(Path.Combine(fixture.App, "tenp", "restore_temp")));
            }
        }

        [TestMethod]
        public void RemovesCompletedRequestWhenHelperWasAlreadyRemoved()
        {
            using (var fixture = new Fixture())
            {
                Directory.Delete(fixture.Helper, true);
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsFalse(File.Exists(fixture.Request));
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        [DoNotParallelize]
        public void ReleasesWorkingDirectoryInheritedFromFinishedUpdater(bool nested)
        {
            string previous = Environment.CurrentDirectory;
            using (var fixture = new Fixture())
            {
                try
                {
                    string working = fixture.Helper;
                    if (nested)
                    {
                        working = Path.Combine(fixture.Helper, "internal");
                        Directory.CreateDirectory(working);
                        Directory.CreateDirectory(Path.Combine(fixture.App, "internal"));
                    }
                    Environment.CurrentDirectory = working;
                    fixture.Runtime.CleanupLegacyReleaseArtifacts();
                    Assert.IsFalse(Directory.Exists(fixture.Helper), "The restarted application must release the inherited updater directory.");
                    Assert.IsFalse(File.Exists(fixture.Request));
                    Assert.AreEqual(fixture.App, Environment.CurrentDirectory);
                }
                finally { Environment.CurrentDirectory = previous; }
            }
        }

        [TestMethod]
        public void KeepsPreparedUpdateWhileOriginalParentIsStillRunning()
        {
            using (var fixture = new Fixture(Process.GetCurrentProcess().Id))
            {
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsTrue(Directory.Exists(fixture.Helper));
                Assert.IsTrue(File.Exists(fixture.Request));
            }
        }

        [TestMethod]
        public void KeepsRunningHelperUntilItsProcessExits()
        {
            using (var fixture = new Fixture())
            {
                string helperExe = Path.Combine(fixture.Helper, Path.GetFileName(fixture.Executable));
                File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), helperExe, true);
                File.Delete(helperExe + ".config");
                using (var helper = Process.Start(new ProcessStartInfo(helperExe, "/d /q /c pause")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                }))
                {
                    try
                    {
                        Assert.IsFalse(helper.WaitForExit(250), "Owned helper must be running before cleanup.");
                        fixture.Runtime.CleanupLegacyReleaseArtifacts();
                        Assert.IsTrue(File.Exists(helperExe));
                        Assert.IsTrue(File.Exists(Path.Combine(fixture.Helper, "Core.dll")), "Do not partially remove a live helper.");
                        Assert.IsTrue(File.Exists(fixture.Request));
                    }
                    finally
                    {
                        if (!helper.HasExited) { helper.StandardInput.WriteLine(); helper.StandardInput.Close(); }
                        if (!helper.WaitForExit(3000)) { helper.Kill(); Assert.IsTrue(helper.WaitForExit(3000)); }
                    }
                }
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsFalse(Directory.Exists(fixture.Helper));
                Assert.IsFalse(File.Exists(fixture.Request));
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void DefersLockedFilesWithoutPartiallyRemovingHelper(bool lockRequest)
        {
            using (var fixture = new Fixture())
            {
                string locked = lockRequest ? fixture.Request : Path.Combine(fixture.Helper, "Core.dll");
                using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fixture.Runtime.CleanupLegacyReleaseArtifacts();
                    Assert.IsTrue(File.Exists(Path.Combine(fixture.Helper, "Core.dll")));
                    Assert.IsTrue(File.Exists(Path.Combine(fixture.Helper, Path.GetFileName(fixture.Executable))));
                    Assert.IsTrue(File.Exists(fixture.Request));
                }
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsFalse(Directory.Exists(fixture.Helper));
                Assert.IsFalse(File.Exists(fixture.Request));
            }
        }

        [DataTestMethod]
        [DataRow("invalid-json")]
        [DataRow("null")]
        [DataRow("{}")]
        public void PreservesUnrecognizedRequests(string content)
        {
            using (var fixture = new Fixture())
            {
                File.WriteAllText(fixture.Request, content);
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.AreEqual(content, File.ReadAllText(fixture.Request));
                Assert.IsTrue(Directory.Exists(fixture.Helper));
            }
        }

        [TestMethod]
        public void PreservesUpdateWhoseTargetHasNotBeenInstalled()
        {
            using (var fixture = new Fixture())
            {
                JObject request = JObject.Parse(File.ReadAllText(fixture.Request));
                request["target_version"] = "9999.0.0";
                File.WriteAllText(fixture.Request, request.ToString());
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsTrue(File.Exists(fixture.Request));
                Assert.IsTrue(Directory.Exists(fixture.Helper));
            }
        }

        [DataTestMethod]
        [DataRow("my-note.txt")]
        [DataRow("internal/my-note.txt")]
        [DataRow("internal/recovery/backup.dat")]
        [DataRow("orphan.dll")]
        public void PreservesUnknownFilesAndUnmatchedNames(string relative)
        {
            using (var fixture = new Fixture())
            {
                string note = Path.Combine(fixture.Helper, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(note));
                File.WriteAllText(note, "keep");
                string other = fixture.Write("tenp/update_request_invalid.json", File.ReadAllText(fixture.Request));
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsTrue(File.Exists(note), "Unknown helper content must remain: " + relative);
                Assert.AreEqual("keep", File.ReadAllText(note));
                Assert.IsTrue(File.Exists(fixture.Request));
                Assert.IsTrue(File.Exists(other));
            }
        }

        [TestMethod]
        public void RemovesUnchangedInternalCopiesAndKeepsOriginalResources()
        {
            using (var fixture = new Fixture())
            {
                string original = fixture.Write("internal/resources/runtime.dat", "copied-resource");
                string copy = Path.Combine(fixture.Helper, "internal", "resources", "runtime.dat");
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(original, copy);
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsFalse(Directory.Exists(fixture.Helper));
                Assert.IsFalse(File.Exists(fixture.Request));
                Assert.AreEqual("copied-resource", File.ReadAllText(original));
            }
        }

        [TestMethod]
        public void DevelopmentRuntimeDoesNotRemoveReleaseArtifacts()
        {
            using (var fixture = new Fixture())
            {
                var runtime = new LauncherRuntime(false, fixture.Executable, fixture.Executable, () => DateTime.Now);
                runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsTrue(Directory.Exists(fixture.Helper));
                Assert.IsTrue(File.Exists(fixture.Request));
                Assert.IsTrue(File.Exists(Path.Combine(fixture.App, "ShaheLauncher.Core.dll")));
                Assert.IsTrue(File.Exists(fixture.Executable + ".config"));
            }
        }

        [TestMethod]
        public void KeepsOldRootArtifactsUntilNewCoreLayoutIsPresent()
        {
            using (var fixture = new Fixture())
            {
                File.Delete(Path.Combine(fixture.App, "Core.dll"));
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                Assert.IsTrue(File.Exists(Path.Combine(fixture.App, "ShaheLauncher.Core.dll")));
                Assert.IsTrue(File.Exists(fixture.Executable + ".config"));
            }
        }

        [DataTestMethod]
        [DataRow("tenp")]
        [DataRow("child")]
        [DataRow("request")]
        public void DoesNotFollowLinksOutsideInstallation(string kind)
        {
            using (var fixture = new Fixture())
            {
                string outside = Path.Combine(fixture.Root, "outside");
                Directory.CreateDirectory(outside);
                string sentinel = Path.Combine(outside, "keep.txt");
                File.WriteAllText(sentinel, "outside");
                string link;
                string target;
                bool isDirectory = kind != "request";
                if (kind == "tenp")
                {
                    link = Path.Combine(fixture.App, "tenp");
                    target = Path.Combine(outside, "tenp");
                    Directory.Move(link, target);
                }
                else if (kind == "request")
                {
                    link = fixture.Request;
                    target = Path.Combine(outside, "request.json");
                    File.Move(link, target);
                }
                else
                {
                    link = Path.Combine(fixture.Helper, "internal");
                    target = outside;
                }
                Assert.IsTrue(CreateSymbolicLink(link, target, isDirectory ? 1 : 0), "Create owned symbolic link: " + Marshal.GetLastWin32Error());
                try
                {
                    fixture.Runtime.CleanupLegacyReleaseArtifacts();
                    Assert.AreEqual("outside", File.ReadAllText(sentinel));
                    Assert.IsTrue(File.Exists(fixture.Request));
                    Assert.IsTrue(Directory.Exists(fixture.Helper));
                    Assert.IsTrue((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0);
                }
                finally
                {
                    if (isDirectory) Directory.Delete(link); else File.Delete(link);
                }
            }
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void CleanupUsesExistingLoggingPreference(bool enabled)
        {
            using (var fixture = new Fixture())
            {
                fixture.Runtime.LogOutputMode = enabled ? LauncherConstants.LogOutputDetailed : LauncherConstants.LogOutputOff;
                fixture.Runtime.CleanupLegacyReleaseArtifacts();
                string logs = Path.Combine(fixture.App, "logs");
                if (enabled)
                {
                    Assert.IsTrue(Directory.Exists(logs), "Enabled cleanup must produce its operation log.");
                    string text = string.Join("\n", Directory.GetFiles(logs, "*.log").Select(File.ReadAllText));
                    StringAssert.Contains(text, "清理更新辅助文件完成");
                }
                else Assert.IsFalse(Directory.Exists(logs));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool CreateSymbolicLink(string link, string target, int flags);

        private sealed class Fixture : IDisposable
        {
            public readonly string Root, App, Executable, Helper, Request;
            public readonly LauncherRuntime Runtime;

            public Fixture(int parentPid = int.MaxValue)
            {
                Root = Path.Combine(Path.GetTempPath(), "shahe-update-cleanup-" + Guid.NewGuid().ToString("N"));
                App = Path.Combine(Root, "app");
                Directory.CreateDirectory(App);
                Executable = Write("沙河批量打开器.exe", "main");
                Write("Core.dll", "new-core");
                Write("ShaheLauncher.Core.dll", "old-core");
                Write("沙河批量打开器.exe.config", "old-config");
                using (var service = new UpdateService(App, true, Executable, null, new UpdateServiceCallbacks
                { GetProcessId = () => parentPid, GetUnixTimeSeconds = () => 1000 }))
                {
                    UpdateCommandPreparation command = service.PrepareUpdaterCommand(new UpdatePackageInfo
                    { Url = "https://example.invalid/package.zip", Sha256 = new string('A', 64), Size = 1 }, LauncherConstants.AppVersion);
                    Assert.AreEqual(string.Empty, command.Error);
                    Helper = Path.GetDirectoryName(command.Command[0]);
                    Request = command.Command.Last();
                }
                Runtime = new LauncherRuntime(true, Executable, Executable, () => DateTime.Now);
            }

            public string Write(string relative, string content)
            {
                string path = Path.Combine(App, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, content);
                return path;
            }

            public void Dispose()
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
            }
        }
    }
}
