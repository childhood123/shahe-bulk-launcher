# 4.0.51 本地发布目录布局调整

用户已确认：将应用 Core 程序集从 `ShaheLauncher.Core.dll` 改为 `Core.dll`，本地绿色包不再包含 `沙河批量打开器.exe.config`；随后明确本项不推新版。本轮只修改本地源码和本地绿色包，不改版本号、不推 GitCode、不改在线 `update.json`。

## 目标与边界

- 修改 C# Core 程序集身份和测试基线，使应用、更新流程和测试都使用 `Core.dll`。
- 修改本地绿色包白名单和门禁，删除本地 ZIP 中的 `沙河批量打开器.exe.config`；不删除构建系统生成的配置文件，避免改变 .NET Framework 默认构建行为。
- 不改 Python、UI 文案、快捷键、配置目录、读屏 DLL 目录和第三方 DLL 原名。
- 不推送 GitCode ZIP、不修改在线 `update.json`，公开 4.0.51 保持已经发布的原内容。

## 文件范围

- `csharp/ShaheLauncher.Core/ShaheLauncher.Core.csproj`：程序集输出名改为 `Core`。
- `csharp/ShaheLauncher.Core/Constants/LauncherConstants.cs`：版本保持 4.0.51。
- C# 测试中的程序集加载和更新基线：同步保持 4.0.51，并改用 `Core.dll`。
- 本轮本地发布脚本、包结果和 `PROJECT_STRUCTURE.md`。

## 执行步骤

- [x] 先建立程序集身份 RED，确认旧名称断言失败并记录。有效RED和命令错误均已记录；本轮未修改版本号。
- [x] 修改 Core 程序集名和本地包门禁，更新相关测试。当前构建已输出 `Core.dll`，更新链定向测试通过。
- [ ] 运行受影响测试、C# 全量测试和 Release x64 构建。各命令已运行，定向与构建通过；全量仍有批量创建无障碍测试失败，单项诊断也失败。根因尚未确认，不满足全量通过标准。
- [x] 生成本地 4.0.51 绿色包，验证 `Core.dll` 存在、旧 `ShaheLauncher.Core.dll` 和 `.exe.config` 不存在，配置/日志目录为空，PDB/测试/Python/updater 不进入包。包门禁通过；具体大小、哈希及证据以项目结构文档为准。
- [ ] 对本地绿色包做启动烟雾测试。已观测启动扫描提示，但桌面工具输入及恢复失败，主窗口可用性和正常退出仍未验收；本轮隔离进程已清理，不计正常退出通过。
- [x] 完成静态差异和包条目检查。程序集身份为 `Core`，ZIP只含新名称且不含旧Core/config；本地GitCode克隆状态不作为新一次远端核验。
- [x] 不推送 GitCode ZIP、不修改在线 `update.json`；本轮未执行远端写入。
- [x] 将实际本地结果追加到 `PROJECT_STRUCTURE.md`，不提交或推送本轮未要求的同版本公开发布。源码、测试、计划和本地包结果暂留主工作区，等待后续明确的提交/发布指令。

执行状态和完整命令、返回码、计数、日志均以 `PROJECT_STRUCTURE.md` 的 `PACKAGE-LAYOUT-LOCAL-20261113` 及文末续办记录为权威入口。当前仅本地源码和包布局已调整，尚未达到下述全部完成标准。

## 完成标准与风险

- Core 程序集引用、更新临时副本和运行时加载全部使用 `Core.dll`。
- 4.0.51 本地布局调整的自动化全量、Release 构建和包内容门禁通过；公开 GitCode 包保持原内容，不把本地布局调整写成已发布。
- 真实读屏听感、真实键盘/菜单/托盘、运行中 Sandboxie 外部效果仍沿用前一计划的未验收边界。
- 旧安装目录中的 `ShaheLauncher.Core.dll` 或 `.exe.config` 不会因为本地 ZIP 缺少对应文件而自动删除；如需升级时清理旧文件，另需修改更新器删除策略并增加独立验收。本轮只验证新鲜本地绿色包布局。
