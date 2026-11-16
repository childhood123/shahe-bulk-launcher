using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using ShaheLauncher.Core.Common;
using ShaheLauncher.Core.Configuration;
using ShaheLauncher.Core.Constants;
using ShaheLauncher.Core.Settings;
using ShaheLauncher.Core.Updates;

namespace ShaheLauncher.Core.Runtime
{
    public sealed class LauncherRuntime
    {
        private readonly bool _isPackaged;
        private readonly string _entryExecutablePath;
        private readonly string _commandLineExecutablePath;
        private readonly Func<DateTime> _now;

        public LauncherRuntime(
            bool isPackaged,
            string entryExecutablePath,
            string commandLineExecutablePath,
            Func<DateTime> now)
        {
            _isPackaged = isPackaged;
            _entryExecutablePath = GetFullPathSafely(entryExecutablePath);
            _commandLineExecutablePath = GetFullPathSafely(commandLineExecutablePath);
            _now = now ?? (() => DateTime.Now);
        }

        private volatile string _logOutputMode = LauncherConstants.LogOutputOff;

        public string LogOutputMode
        {
            get { return _logOutputMode; }
            set { _logOutputMode = LauncherConstants.NormalizeLogOutputMode(value); }
        }

        public void LoadLoggingPreference()
        {
            string directory = Path.Combine(GetAppDirectory(), "Configurations");
            var store = new ConfigStore(Path.Combine(directory, "shahe_config.ini"), Environment.UserName,
                () => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var settings = new LauncherSettingsService(store, string.Empty, directory).LoadSettings();
            LogOutputMode = Convert.ToString(settings["log_output_mode"]);
        }

        public bool IsPackagedApp()
        {
            return _isPackaged;
        }

        public string GetCurrentExecutablePath()
        {
            if (_isPackaged && _commandLineExecutablePath.Length > 0)
            {
                string executableDirectory = Path.GetDirectoryName(_commandLineExecutablePath) ?? string.Empty;
                if (string.Equals(Path.GetFileName(executableDirectory), "internal", StringComparison.OrdinalIgnoreCase))
                {
                    string parentDirectory = Path.GetDirectoryName(executableDirectory) ?? string.Empty;
                    string publicExecutable = Path.Combine(parentDirectory, Path.GetFileName(_commandLineExecutablePath));
                    if (File.Exists(publicExecutable))
                    {
                        return publicExecutable;
                    }
                }

                return _commandLineExecutablePath;
            }

            return _entryExecutablePath;
        }

        public string GetAppDirectory()
        {
            if (_isPackaged && _commandLineExecutablePath.Length > 0)
            {
                string executableDirectory = Path.GetDirectoryName(_commandLineExecutablePath) ?? string.Empty;
                if (string.Equals(Path.GetFileName(executableDirectory), "internal", StringComparison.OrdinalIgnoreCase))
                {
                    return Path.GetDirectoryName(executableDirectory) ?? executableDirectory;
                }
            }

            return Path.GetDirectoryName(GetCurrentExecutablePath()) ?? string.Empty;
        }

        public string GetResourcePath(string relativePath)
        {
            return Path.Combine(GetAppDirectory(), relativePath ?? string.Empty);
        }

        public bool CleanupLegacyReleaseArtifacts()
        {
            bool retry = false;
            string appDirectory = GetAppDirectory();
            if (!_isPackaged || !Directory.Exists(appDirectory) || IsLink(appDirectory))
            {
                return false;
            }

            try
            {
                string internalDirectory = Path.Combine(appDirectory, "internal");
                if (Directory.Exists(internalDirectory) && !IsLink(internalDirectory))
                {
                    foreach (string name in new[] { "沙河批量打开器.exe", "updater.exe" })
                        retry |= DeleteObsoleteFile(Path.Combine(internalDirectory, name));
                }

                string core = Path.Combine(appDirectory, "Core.dll");
                if (typeof(LauncherRuntime).Assembly.GetName().Name == "Core" && File.Exists(core) && !IsLink(core))
                {
                    retry |= DeleteObsoleteFile(Path.Combine(appDirectory, "ShaheLauncher.Core.dll"));
                    retry |= DeleteObsoleteFile(Path.Combine(appDirectory, "沙河批量打开器.exe.config"));
                }

                string temporary = CommonUtilities.GetUpdateTempDirectory(appDirectory);
                if (Directory.Exists(temporary) && !IsLink(temporary))
                {
                    foreach (string request in Directory.GetFiles(temporary, "update_request_*.json"))
                        retry |= CleanupFinishedUpdater(request, temporary);
                }
            }
            catch (Exception error)
            {
                AppendDailyLog("清理更新残留失败: " + error.Message);
                retry = true;
            }
            return retry;
        }

        private bool DeleteObsoleteFile(string path)
        {
            if (!File.Exists(path) || IsLink(path)) return false;
            try
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Delete)) File.Delete(path);
                AppendDailyLog("清理旧版程序文件完成: " + path);
                return false;
            }
            catch (Exception error)
            {
                AppendDailyLog("暂缓清理旧版程序文件: " + path + "，" + error.Message);
                return true;
            }
        }

        private bool CleanupFinishedUpdater(string requestPath, string temporary)
        {
            Match name = Regex.Match(Path.GetFileName(requestPath), @"\Aupdate_request_([1-9][0-9]*)_([1-9][0-9]*)\.json\z");
            int parentPid;
            long timestamp;
            if (!name.Success || !int.TryParse(name.Groups[1].Value, out parentPid)
                || !long.TryParse(name.Groups[2].Value, out timestamp) || IsLink(requestPath)) return false;
            string helper = Path.GetFullPath(Path.Combine(temporary, "updater_helper_" + parentPid + "_" + timestamp));
            if (!helper.StartsWith(Path.GetFullPath(temporary) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                // Hold the request and all helper files before deleting any of them.
                using (var requestLock = File.Open(requestPath, FileMode.Open, FileAccess.Read, FileShare.Delete))
                {
                    JObject request;
                    using (var reader = new StreamReader(requestLock, Encoding.UTF8, true, 1024, true))
                        request = JObject.Parse(reader.ReadToEnd());
                    Version target;
                    long size;
                    Uri url;
                    if (!Version.TryParse((string)request["target_version"], out target)
                        || CommonUtilities.CompareVersions(target.ToString(), LauncherConstants.AppVersion) > 0
                        || !long.TryParse((string)request["size"], out size) || size <= 0
                        || !Regex.IsMatch((string)request["sha256"] ?? string.Empty, @"\A[0-9a-fA-F]{64}\z")
                        || !Uri.TryCreate((string)request["url"], UriKind.Absolute, out url))
                    {
                        AppendDailyLog("保留未完成或无法识别的更新请求: " + requestPath);
                        return false;
                    }

                    if (IsProcessRunning(parentPid))
                    {
                        AppendDailyLog("暂缓清理更新辅助文件: 原进程仍在运行，" + helper);
                        return true;
                    }
                    var files = new List<string>();
                    var directories = new List<string>();
                    if (Directory.Exists(helper))
                    {
                        if (!CollectHelperFiles(helper, helper, files, directories))
                        {
                            AppendDailyLog("保留包含未知文件或链接的更新辅助目录: " + helper);
                            return false;
                        }
                        if (IsHelperRunning(helper, files))
                        {
                            AppendDailyLog("暂缓清理更新辅助文件: 辅助进程仍在运行，" + helper);
                            return true;
                        }
                        string workingDirectory = Path.GetFullPath(Environment.CurrentDirectory);
                        if (workingDirectory.Equals(helper, StringComparison.OrdinalIgnoreCase)
                            || workingDirectory.StartsWith(helper + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        {
                            // A restarted app can inherit the updater's directory and keep it locked.
                            Directory.SetCurrentDirectory(GetAppDirectory());
                            AppendDailyLog("清理更新辅助文件前恢复工作目录: " + workingDirectory + " -> " + GetAppDirectory());
                        }
                        var locks = new List<FileStream>();
                        try
                        {
                            foreach (string file in files) locks.Add(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Delete));
                            foreach (string file in files) File.Delete(file);
                        }
                        finally
                        {
                            foreach (FileStream stream in locks) stream.Dispose();
                        }
                        foreach (string directory in directories.OrderByDescending(path => path.Length))
                            Directory.Delete(directory, false);
                    }
                    File.Delete(requestPath);
                    AppendDailyLog("清理更新辅助文件完成: " + helper + "，" + requestPath);
                }
                return false;
            }
            catch (Newtonsoft.Json.JsonException error)
            {
                AppendDailyLog("保留无法解析的更新请求: " + requestPath + "，" + error.Message);
                return false;
            }
            catch (Exception error)
            {
                AppendDailyLog("暂缓清理更新辅助文件: " + helper + "，" + error.Message);
                return true;
            }
        }

        private bool CollectHelperFiles(string root, string directory, ICollection<string> files, ICollection<string> directories)
        {
            if (IsLink(directory)) return false;
            string originalDirectory = directory == root ? GetAppDirectory()
                : Path.Combine(GetAppDirectory(), directory.Substring(root.Length + 1));
            if (!Directory.Exists(originalDirectory) || IsLink(originalDirectory)) return false;
            directories.Add(directory);
            foreach (string file in Directory.GetFiles(directory))
            {
                if (IsLink(file)) return false;
                string name = Path.GetFileName(file);
                string executable = Path.GetFileName(GetCurrentExecutablePath());
                if (directory == root && !name.Equals(executable, StringComparison.OrdinalIgnoreCase)
                    && !name.Equals(executable + ".config", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase)) return false;
                string original = Path.Combine(originalDirectory, name);
                if (directory == root && Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase)
                    && !File.Exists(original) && !name.Equals("ShaheLauncher.Core.dll", StringComparison.OrdinalIgnoreCase)) return false;
                if (directory != root && (!File.Exists(original) || IsLink(original)
                    || new FileInfo(original).Length != new FileInfo(file).Length
                    || UpdateInstaller.ComputeSha256(original) != UpdateInstaller.ComputeSha256(file))) return false;
                files.Add(file);
            }
            foreach (string child in Directory.GetDirectories(directory))
            {
                if (directory == root && !Path.GetFileName(child).Equals("internal", StringComparison.OrdinalIgnoreCase)) return false;
                if (!CollectHelperFiles(root, child, files, directories)) return false;
            }
            return true;
        }

        private static bool IsLink(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        private static bool IsProcessRunning(int pid)
        {
            try { using (Process process = Process.GetProcessById(pid)) return !process.HasExited; }
            catch (ArgumentException) { return false; }
        }

        private static bool IsHelperRunning(string directory, IEnumerable<string> files)
        {
            foreach (string name in files.Where(path => Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Process[] processes = Process.GetProcessesByName(name);
                try
                {
                    foreach (Process process in processes)
                    {
                        try
                        {
                            if (!process.HasExited && process.MainModule.FileName.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
                        }
                        catch (InvalidOperationException) { return true; }
                    }
                }
                finally { foreach (Process process in processes) process.Dispose(); }
            }
            return false;
        }

        public void AppendDailyLog(string message)
        {
            if (_logOutputMode != LauncherConstants.LogOutputDetailed) return;
            string text = (message ?? string.Empty).Trim();
            if (text.Length == 0) return;

            try
            {
                // ponytail: one OS mutex serializes all installations; use per-path names if contention matters.
                using (var mutex = new Mutex(false, @"Local\ShaheLauncherDailyLog"))
                {
                    bool acquired = false;
                    try
                    {
                        try { acquired = mutex.WaitOne(2000); }
                        catch (AbandonedMutexException) { acquired = true; }
                        if (!acquired || _logOutputMode != LauncherConstants.LogOutputDetailed) return;
                        string directory = Path.Combine(GetAppDirectory(), "logs");
                        Directory.CreateDirectory(directory);
                        DateTime timestamp = _now();
                        string path = Path.Combine(directory, timestamp.ToString("yyyy-MM-dd") + ".log");
                        string line = "[" + timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "] " + text + Environment.NewLine;
                        File.AppendAllText(path, line, new UTF8Encoding(false));
                    }
                    finally { if (acquired) mutex.ReleaseMutex(); }
                }
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.WriteLine("写入诊断日志失败: " + error.Message);
            }
        }

        private static string GetFullPathSafely(string path)
        {
            string value = (path ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(value);
            }
            catch
            {
                return value;
            }
        }
    }
}
