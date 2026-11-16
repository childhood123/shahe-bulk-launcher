# 更新残留清理修复计划

目标：更新后自动清理已结束的更新辅助程序、请求文件，以及已废弃的旧 Core DLL 和主程序 config。

实现：
- 由新版主程序在取得单实例资格后启动后台清理，支持旧版更新器安装新版后的首次启动。
- 仅识别本安装目录 tenp 下命名匹配、请求有效且目标版本已安装的更新辅助目录和请求文件。
- 辅助进程仍在运行、文件被占用或无法确认归属时保留；后台有限重试，后续启动可再次清理。
- 路径必须位于本安装目录，拒绝通过目录链接或文件链接越界删除。
- 确认当前使用 Core.dll 后，仅清理根目录 ShaheLauncher.Core.dll 和沙河批量打开器.exe.config。
- 使用现有日志开关记录清理成功、暂缓和失败，保持默认不落盘。

保护范围：
- Configurations、logs、tenp 中的还原文件、未知文件及安装失败恢复备份保留。
- 保留现有下载包校验、替换、回滚和重启流程。
- 本轮交付本地修复及隔离验证包；不修改线上清单或混入用户上下文菜单调整。

文件：
- csharp/ShaheLauncher.Core/Runtime/LauncherRuntime.cs：清理实现。
- csharp/ShaheLauncher.App/Program.cs：后台清理接线。
- csharp/ShaheLauncher.Tests/UpdateCleanupContractTests.cs：新增清理及保护边界测试。
- 必要时更新 BootstrapContractTests.cs 和 MainFormApplicationContractTests.cs 的启动接线断言。
- PROJECT_STRUCTURE.md：当前入口、每轮实际结果及遗留风险。
- artifacts/runs/update_cleanup_fix_20261114/：隔离输出、探针和日志。

步骤：
- [x] 保存相关文件基线，建立正常残留、运行中辅助程序、占用文件、无效请求、路径链接和用户文件保护的失败测试。
- [x] 最小实现并取得对应通过证据；每轮验证结束立即记录。
- [x] 运行更新/启动相关回归、一次 C# 全量和 Release x64 构建。更新相关验证、构建及最新完整测试通过，所测主程序/Core与已验证候选包一致；既有批量创建审计的历史间歇性失败保留为风险，精确结果见项目结构文档。
- [x] 复用上一轮升级探针，用原始旧版更新器安装本地修复候选包，验证新版启动后残留消失、配置和日志保留；明确记录为本地候选升级。
- [x] 检查失败备份保留、所属进程清理、自启动项恢复、文档编码及差异；逐项核对计划。

命令：
- 定向：dotnet test csharp/ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64 --filter "FullyQualifiedName~UpdateCleanupContractTests"
- 受影响：同命令使用更新、Bootstrap、主程序启动相关测试筛选。
- 全量：移除筛选，运行一次。
- 构建：dotnet build csharp/ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64
- 所有命令附加本轮隔离 BaseOutputPath 和独立日志/TRX 路径。

完成标准：
每个失败测试有对应通过证据；真实旧版安装候选后辅助目录、请求文件和指定旧文件得到清理；保护文件及失败备份完整；回归、全量和构建通过。

风险：
持续占用或权限不足时保留文件并记录，后续启动重试；本地修复尚未发布时，线上版本仍有残留问题。真实菜单、按键和读屏的既有未验收项继续保留。

既有批量创建编号格式原生输入审计曾间歇失败，后续带诊断的单项、同组及完整测试通过，但未确认回退根因，不能宣称该历史问题已修复。

执行记录：真实升级发现继承helper工作目录导致目录占用，已加入修复与对应回归；全量执行还定位到既有配置并发测试的等待/收尾问题，仅修正ConfigSaveReliabilityContractTests.cs验证夹具，负载和数据断言保留。所有失败及后续证据按轮次保存在PROJECT_STRUCTURE.md，不因本清理修复通过而关闭全量遗留项。

继续诊断记录：在既有批量创建审计测试中加入编号格式选择事件调用栈；单项及所属测试组均未复现此前全量失败。没有更改应用选择行为或审计器实现，根因尚未确认，全量验证项继续保持未勾选。精确结果和证据以项目结构文档对应记录为准。

后续验收记录：用户要求开始验收后，保留诊断按完整顺序执行的最新全量通过，产物一致性检查通过；据实际证据勾选本地验证步骤，旧失败记录和间歇性风险保留。原真实升级、Release构建及Python对照沿用已有证据，不冒充本轮重跑。当前计划的本地交付范围已验收，不包含远端发布或整个软件真实交互验收。
