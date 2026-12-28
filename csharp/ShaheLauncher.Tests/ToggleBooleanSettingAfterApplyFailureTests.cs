using System;
using System.IO;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShaheLauncher.App;

namespace ShaheLauncher.Tests
{
    [TestClass, TestCategory("Application"), TestCategory("SettingsService"), DoNotParallelize]
    public sealed class ToggleBooleanSettingAfterApplyFailureTests
    {
        [TestMethod]
        public void AfterApplyFailureDoesNotPersistOrReportSuccess()
        {
            MigrationRuntimeTestHelpers.WithForm((root, form) =>
            {
                form.InitializeUi();
                bool current = false;
                form.Settings["test_toggle"] = false;
                MigrationRuntimeTestHelpers.Invoke(form, "SaveSettings");
                byte[] before = File.ReadAllBytes(form.ConfigurationStorePath);

                var error = Assert.ThrowsException<TargetInvocationException>(() =>
                    MigrationRuntimeTestHelpers.Invoke(
                        form,
                        "ToggleBooleanSetting",
                        "test_toggle",
                        new Func<bool>(() => current),
                        new Action<bool>(value => current = value),
                        "已开启测试设置",
                        "已关闭测试设置",
                        new Action<bool>(value => throw new InvalidOperationException("afterApply failed"))));

                Assert.IsInstanceOfType(error.InnerException, typeof(InvalidOperationException));
                Assert.IsFalse(current);
                Assert.IsFalse(Convert.ToBoolean(form.Settings["test_toggle"]));
                CollectionAssert.AreEqual(before, File.ReadAllBytes(form.ConfigurationStorePath));
                Assert.IsFalse(form.StatusLabel.Text.Contains("已开启测试设置")
                    || form.StatusLabel.Text.Contains("已关闭测试设置"));
            });
        }
    }
}
