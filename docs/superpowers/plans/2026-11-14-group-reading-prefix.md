# 删除分组前置朗读并发布 GitCode

用户已确认本计划，并明确要求删除后推送 GitCode。此要求取代此前本地调整不发布的边界；本轮只处理该修复与交付，原全功能压测未完成项继续保留。

## 目标与边界

- 分组名 sss 的原生无障碍名称为 sss，删除软件附加的前置 [分组] 标签；状态名称同样去掉此前缀，保留勾选状态和末尾类别。
- 用户自己起名中的“分组”二字保留。界面显示、内部身份、配置格式、组成员及空格/回车/启动行为保持。
- 不改 Python，不操作正式沙盒或停止用户程序/读屏。真实听感未实测时明确保留风险。
- 使用当前 Core.dll 布局，公开包不带 exe.config、PDB、测试或 Python，Configurations 与 logs 为空。发布递增版本，先推包并验证匿名下载，再推更新清单。

## 文件与验证命令

- CheckableListCtrl.cs：原生无障碍名称与状态名称；必要的原生支持限定在该控件内。
- UiControlsCSharpContractTests.cs：名称、原生状态、列表刷新/句柄重建和原名包含“分组”的边界；现有 GroupSelectionLaunchContractTests.cs 保护分组动作。
- LauncherConstants.cs、版本断言、发布脚本和清单：递增版本并构建绿色包。
- PROJECT_STRUCTURE.md：唯一当前入口与逐次验证证据；本计划只保存执行状态，精确数字和日志保存在项目记录。
- 隔离输出位于 artifacts/runs/group_reading_prefix_20261114/。
- 定向测试：dotnet test csharp/ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64 --filter "FullyQualifiedName~UiControlsCSharpContractTests|FullyQualifiedName~GroupSelectionLaunchContractTests"，附加隔离 BaseOutputPath 和 TRX 输出。
- 全量：相同命令移除 filter；Release：dotnet build csharp/ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64，附加隔离 BaseOutputPath。
- 发布：dotnet publish 当前 App 项目，随后 ZIP 白名单/空目录检查、原生名称验证、GitCode 命令行推送和匿名下载哈希验证。

## 步骤与完成标准

- [x] 建立原生名称与状态名回归，记录修改前失败证据。
- [x] 最小实现并通过定向测试，分组功能回归通过。
- [x] 更新版本、全量测试和 Release 构建，逐次即时记录结果。
- [x] 构建绿色包并验证内容、包内MainForm隔离宿主启动/正常关闭及外部读取名称；未冒充原始Program入口或真实听感验收。
- [x] 推送 GitCode 包与清单，验证公开下载及旧版检测；记录提交与回退方式。首次403保留，后续原始旧客户端复核成功。
- [x] 复核本计划、差异和遗留风险，更新当前摘要。

整体软件未完成的键盘、托盘、读屏、更新 UI 等验收不因本修复通过而关闭。旧版目录遗留 DLL/config 的清理不在本次范围内。
