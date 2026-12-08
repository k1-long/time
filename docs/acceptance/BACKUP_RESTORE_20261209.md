# SQLite 一致性备份与隔离恢复 · 2026-12-09

[BackupRestoreChecks](../../tests/TimeFlow.Infrastructure.Tests/BackupRestoreChecks.cs) 使用集成测试为本次运行创建的唯一临时目录。源库通过 TimeFlow 正式迁移初始化，保持活动 WAL，使用 SQLite BackupDatabase 生成独立快照。检查快照后，将其只读打开并恢复到新库，再通过同一套 TimeFlow Store 读取和写入。

- 快照和恢复副本均通过完整性及外键检查。
- 恢复副本保留计时区间、缺口和幂等检查点、标题隐私选项、提醒设置、待办和音乐播放区间。
- 备份后的源库变更不进入恢复副本，恢复副本写入也不影响源库。
- 执行 .\scripts\dev.ps1 test，退出 0，69 项集成检查和 58 项核心测试通过，其中 8 项为本次新增检查。
- 演练只操作临时库，未替换真实库。应用内备份、恢复、删除入口和保留策略仍待设计。