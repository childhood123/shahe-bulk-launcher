# 三项运行时问题修复计划
目标：修复异步启动历史保存失败无提示、全部用户进程补查重复枚举、辅助朗读状态锁被原生调用阻塞。
边界：以当前工作树为基线，保留全部已有未提交改动；不停止正式程序、读屏或 Sandboxie 服务，不修改正式配置；不改迁移要求、不发布。
文件：MainForm.cs、ProcessActionService.cs、SpeechService.cs 及各自必要测试；PROJECT_STRUCTURE.md；artifacts/runs/runtime_review_fixes_20261115/ 下的基线、隔离输出和验证日志。
步骤：依上述顺序逐项复核调用链、添加并运行有效失败测试、记录 RED、最小修复、运行定向回归、立即记录 GREEN；随后运行受影响回归、C# 全量、Python 对照/源码编译、Release x64 构建和差异检查；最终逐项核对计划。
命令：dotnet test csharp/ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64（定向时附 --filter）；dotnet build csharp/ShaheBulkLauncher.sln --configuration Release --no-restore --property:Platform=x64。均使用本轮 artifacts 目录的绝对隔离 BaseOutputPath。Python 对照复用相关既有测试入口，命令与实际结果写入验证记录。
完成标准：三个问题分别有有效 RED/GREEN，缺失用户补查/去重/异常隔离、原生朗读串行化/消息失效检查均保留；对应验证实际结果即时记录，不将未执行或失败写成通过。
风险：既有原生输入审计存在间歇性失败；真实读屏和完整软件验收不由隔离自动化测试替代。计划执行状态与精确验证数字只在 PROJECT_STRUCTURE.md 中维护。
