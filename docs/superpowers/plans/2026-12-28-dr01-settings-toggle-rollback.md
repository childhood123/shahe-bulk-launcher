# 2026-12-28 DR-01 设置切换写入失败回滚

目标：修复 `MainForm.ToggleBooleanSetting` 在 `SaveSettings()` 写入失败后仍保留新运行态的问题，确保内存状态、`Settings` 和磁盘配置保持旧值一致。

边界：只处理 DR-01；DR-02 的 `afterApply` 异常处理另开下一项。只修改 `MainForm.cs`、新增或扩展定向测试、追加 `PROJECT_STRUCTURE.md` 验证记录；不操作真实沙盒、正式配置、服务或发布目录。

步骤：

1. 在隔离 worktree 中新增失败测试，破坏配置文件并触发 `toggle_remember_volume`，断言写入失败后运行态和 `Settings` 保持旧值。
2. 运行定向 RED 并保存 TRX、日志和返回码。
3. 以最小回滚修复恢复 setter、`Settings` 和 `_settingsState.Settings`，保留现有错误分派。
4. 运行定向 GREEN、受影响回归、C# 全量、Release x64 隔离构建和差异检查。
5. 每项验证后立即追加 `PROJECT_STRUCTURE.md`，完成独立只读代码审查，再提交并推送 PR。

完成标准：RED 可复现；GREEN 通过；受影响回归、C# 全量和 Release x64 构建无失败；磁盘旧值、运行态和内存设置一致；不把 DR-02 或整体软件完成写成已解决。
