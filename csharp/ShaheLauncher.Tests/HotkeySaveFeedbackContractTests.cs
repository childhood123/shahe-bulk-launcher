using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ShaheLauncher.Tests
{
    [TestClass, TestCategory("SettingsService")]
    public sealed class HotkeySaveFeedbackContractTests
    {
        [TestMethod]
        public void MainFormDefaultMessagePathUsesDialogMessageService()
        {
            string root = FindRepositoryRoot();
            string source = File.ReadAllText(Path.Combine(
                root, "csharp", "ShaheLauncher.App", "MainForm.cs"));
            int start = source.IndexOf("private void ShowMessage(", StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, "MainForm.ShowMessage must remain a local feedback boundary.");
            int end = source.IndexOf("private void DisposeApplicationServices(", start, StringComparison.Ordinal);

            Assert.IsTrue(end > start, "MainForm.ShowMessage must end before application service disposal.");
            string method = source.Substring(start, end - start);
            StringAssert.Contains(method, "DialogMessageService.Show(this, text, title, icon);");
            Assert.IsFalse(method.Contains("MessageBox.Show("),
                "default feedback must pass through DialogMessageService so test and desktop handlers agree");
        }

        private static string FindRepositoryRoot()
        {
            foreach (string start in new[] { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory })
            {
                DirectoryInfo directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "PROJECT_STRUCTURE.md")))
                    {
                        return directory.FullName;
                    }
                    directory = directory.Parent;
                }
            }
            Assert.Fail("Repository root not found");
            return string.Empty;
        }
    }
}
