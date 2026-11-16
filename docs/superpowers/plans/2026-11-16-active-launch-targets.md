# 活动启动目标与后台批次同步修复计划

**目标**

修复活动启动目标与后台批次副本脱节的问题：活动会话中修改尚未派发的目标后，后续批次使用更新后的名称；已删除的目标不再启动。通过真实主窗口启动接线和后台启动回调验证结果。

**边界**

以 `D:\mycodex\git` 当前工作树为基线，保留全部已有修改和未跟踪文件，复用定时任务目标更新、启动历史保存失败反馈、全部用户进程快照复用、辅助朗读锁范围调整四项已有修复。保持现有界面、中文文案、快捷键、焦点、无障碍属性、配置键、版本号、并发设置及结果反馈。

本轮只完成本地修复和验证，不自动暂存、提交、发布或推送。不停止用户程序、读屏或 Sandboxie 服务，不修改正式配置。已进入外部启动调用的任务无法撤回；本轮保证尚未派发批次读取更新目标，不将此扩大为所有运行中竞争均已解决。

**涉及文件**

| 文件 | 用途 |
|---|---|
| `csharp/ShaheLauncher.App/MainForm.cs` | 修正主窗口向后台传递活动目标的接线 |
| `csharp/ShaheLauncher.Core/Scheduling/LaunchScheduler.cs` | 消除整轮目标快照与活动目标脱节，保留每批派发边界及独立调用兼容性 |
| `csharp/ShaheLauncher.App/MainForm.Lifecycle.cs` | 核对改名、删除和取消；仅在共享列表读取需要同步时做必要的小范围调整 |
| `csharp/ShaheLauncher.Tests/ActiveLaunchTargetUpdatesContractTests.cs` | 新增活动目标更新的回归测试，复用现有隔离主窗口夹具 |
| `PROJECT_STRUCTURE.md` | 更新唯一活动计划入口、当前摘要，并逐轮追加验证记录 |
| `docs/superpowers/plans/2026-11-16-active-launch-targets.md` | 保存确认后的本计划 |
| `artifacts/runs/active_launch_targets_20261116/` | 分类保存基线、验证脚本、Python 对照、日志和隔离构建 |

其余四项修复的源码和测试作为回归对象，不重新实现。确需调整相关测试夹具时，只适配目标传递方式，保留业务断言。

**执行步骤**

1. **保存工作树基线。**
   记录分支、HEAD、暂存状态、完整已有差异和未跟踪清单；备份拟修改文件，并记录非任务已有文件的内容哈希。更新项目结构文档的当前计划入口，旧发布计划与历史验证记录保留。

2. **先补测试并取得有效 RED。**
   使用现有 `MigrationRuntimeTestHelpers.WithForm`，通过生产 `StartLaunch`、真实活动目标修改方法及后台调度链测试；仅替换外部启动等副作用回调。使用同步事件控制时序，避免依赖随机等待。

   覆盖以下场景：
   - 后台开始读取目标前改名，实际启动使用新名称。
   - 第一批执行后、下一批派发前改名，后续批次不再使用旧名称。
   - 批次间删除部分目标，被删除者不启动，其他目标仍正常执行。
   - 清空活动目标或取消会话后，后续批次停止。
   - 普通、分组、定时入口继续通过共享启动链；结果清理及按钮恢复保持正常。

   断言实际启动回调收到的名称，不能只断言 `ActiveLaunchTargets`。每次测试结束立即将返回码、通过／失败／跳过数和日志位置写入项目结构文档；测试夹具错误不得算作有效 RED。

3. **实施最小修复并取得 GREEN。**
   让主窗口与后台使用同一会话的活动目标来源，移除造成整轮脱节的复制；每一批派发时读取当前目标。保持删除时原位置空的语义，避免索引移动导致漏启动或重复启动。核对 UI 修改与后台读取的并发边界，任何必要同步只覆盖目标读取／修改，不包住外部启动、等待或 UI 回调。

   保留会话取消、直接调用调度器、跳过已运行用户、启动计数、音量恢复和辅助朗读行为。运行新增测试及启动链定向回归，取得与 RED 对应的 GREEN 后立即记录。

4. **运行受影响回归和 C# 全量。**
   覆盖启动预检、生命周期、批次调度、分组、定时目标、启动反馈，以及上述四项已有修复。随后运行一次 C# 全量。出现失败时保留原始证据，先区分产品问题、测试夹具问题与既有间歇性问题；不通过删除或放宽断言取得通过。

5. **完成 Python 对照、源码编译和隔离 Release 构建。**
   对照 Python 活动目标原位修改和逐批读取行为，使用假后端运行隔离探针；不改 Python 正式源码。执行 Python 现有测试、生产源码编译和 Release x64 构建。全部 C# 测试和构建使用本轮绝对隔离 `BaseOutputPath`。

6. **逐项核对并交付本地结果。**
   重新读取本计划，检查每个 RED 的 GREEN、受影响回归、全量、Python 对照、编译、构建和差异检查。对照初始基线确认无关改动保持原样，审查本轮新增差异。报告修复范围、实际验证结果、构建位置及剩余风险；不把单项修复完成写成整个软件完成。

**验证命令**

本轮复用上一轮 `run-tests.ps1` 的日志和 TRX 记录方式，复制到本轮目录；脚本使用：

```text
BaseOutputPath=D:\mycodex\git\artifacts\runs\active_launch_targets_20261116\test-bin\
```

新增测试 RED 与 GREEN：

```powershell
pwsh -NoProfile -File artifacts/runs/active_launch_targets_20261116/run-tests.ps1 -Stage red -Filter "FullyQualifiedName~ActiveLaunchTargetUpdatesContractTests"
pwsh -NoProfile -File artifacts/runs/active_launch_targets_20261116/run-tests.ps1 -Stage green -Filter "FullyQualifiedName~ActiveLaunchTargetUpdatesContractTests"
```

受影响回归：

```powershell
pwsh -NoProfile -File artifacts/runs/active_launch_targets_20261116/run-tests.ps1 -Stage affected -Filter "FullyQualifiedName~ActiveLaunchTargetUpdatesContractTests|FullyQualifiedName~LaunchSchedulerContractTests|FullyQualifiedName~LaunchEntryPreflightRuntimeContractTests|FullyQualifiedName~MainFormLifecycleContractTests|FullyQualifiedName~MainFormApplicationContractTests|FullyQualifiedName~GroupSelectionLaunchContractTests|FullyQualifiedName~ScheduledTargetUpdatesContractTests|FullyQualifiedName~LaunchAssistResultsContractTests|FullyQualifiedName~SettingsSaveEntryPointsRuntimeTests|FullyQualifiedName~AllProcessSnapshotRuntimeTests|FullyQualifiedName~AllProcessTargetsContractTests|FullyQualifiedName~ProcessActionServiceContractTests|FullyQualifiedName~SandboxieClientContractTests|FullyQualifiedName~CloseProcessFeedbackRuntimeContractTests|FullyQualifiedName~AssistSpeechQueueContractTests|FullyQualifiedName~SpeechServiceContractTests|FullyQualifiedName~SpeechSelectionRuntimeContractTests|FullyQualifiedName~AssistSpeechMenuRuntimeContractTests"
```

C# 全量、Python 对照和编译：

```powershell
pwsh -NoProfile -File artifacts/runs/active_launch_targets_20261116/run-tests.ps1 -Stage full
python -m unittest discover -s tests -p test_*.py -v
python artifacts/runs/active_launch_targets_20261116/probes/python-active-targets.py
python tests/probes/launch_done_no_sync_menu_probe.py
$env:PYTHONPYCACHEPREFIX = 'D:\mycodex\git\artifacts\runs\active_launch_targets_20261116\python-cache'
python -m compileall -q shahe_bulk_launcher 沙河批量打开器.py tests
```

隔离 Release 构建和差异检查：

```powershell
dotnet build csharp\ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64 --property:BaseOutputPath=D:\mycodex\git\artifacts\runs\active_launch_targets_20261116\test-bin\
git diff --check
```

每条验证命令分别保存实际命令、输出和返回码；测试保存通过、失败、跳过数，构建保存警告与错误数。每轮结果同步后再开始下一项，精确结果以 `PROJECT_STRUCTURE.md` 的新增验证记录为权威。

**完成标准与未完成风险**

新增失败测试能够捕获实际旧目标启动，修复后通过；受影响回归、C# 全量、Python 对照／编译、隔离 Release 构建和差异检查均有实际证据。已有未提交改动保留，四项已有修复无回退，验证记录同步完成。

既有 WinForms 原生审计间歇性风险继续保留；隔离回调测试不能替代真实 Sandboxie 外部启动和完整读屏验收。C# 已有历史主窗口启动、退出证据，本轮仍需验证修改后的源码；整体软件验收与迁移完成状态不在本次修复中关闭。
