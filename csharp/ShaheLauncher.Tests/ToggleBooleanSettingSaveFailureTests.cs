using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShaheLauncher.App;
using ShaheLauncher.Core.Settings;

namespace ShaheLauncher.Tests
{
    [TestClass, TestCategory("Application"), TestCategory("SettingsService"), DoNotParallelize]
    public sealed class ToggleBooleanSettingSaveFailureTests
    {
        [TestMethod]
        public void RememberVolumeSaveFailureRestoresRuntimeAndSettings()
        {
            MigrationRuntimeTestHelpers.WithForm((root, form) =>
            {
                form.ShowMessageCallback = (text, title, icon) => { };
                form.InitializeUi();
                form.Settings["remember_volume"] = true;
                form.ProcessState.RememberVolume = true;
                form.LaunchState.RememberVolume = true;
                var settingsState = (LauncherSettingsState)typeof(MainForm)
                    .GetField("_settingsState", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(form);
                settingsState.RememberVolume = true;
                MigrationRuntimeTestHelpers.Invoke(form, "SaveSettings");

                File.WriteAllText(form.ConfigurationStorePath, "[broken\r\n");
                byte[] broken = File.ReadAllBytes(form.ConfigurationStorePath);

                var error = Assert.ThrowsException<TargetInvocationException>(() =>
                    MigrationRuntimeTestHelpers.Invoke(form, "ToggleRememberVolume"));
                Assert.IsInstanceOfType(error.InnerException, typeof(SettingsSaveException));

                Assert.IsTrue(Convert.ToBoolean(form.Settings["remember_volume"]));
                Assert.IsTrue(form.ProcessState.RememberVolume);
                Assert.IsTrue(form.LaunchState.RememberVolume);
                Assert.IsTrue(settingsState.RememberVolume);
                CollectionAssert.AreEqual(broken, File.ReadAllBytes(form.ConfigurationStorePath));
                Assert.IsFalse(form.StatusLabel.Text.Contains("已开启") || form.StatusLabel.Text.Contains("已关闭"));
            });
        }
    }
}
