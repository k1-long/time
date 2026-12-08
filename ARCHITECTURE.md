# TimeFlow 实际架构与代码索引

核对：2026-11-23。候选C#/.NET/WPF/EF Core/SQLite/Win32已在当前机器构建运行；这不等于跨平台/多屏长期验收完成。

## 结构与依赖

```text
src/
  TimeFlow.App/             WPF宿主、组件、菜单、提醒/排行窗口
  TimeFlow.Core/            纯计时、日期拆分、提醒节点规则
  TimeFlow.Infrastructure/  Win32、音频会话、SQLite
tests/
  TimeFlow.Core.Tests/     xUnit
  TimeFlow.Infrastructure.Tests/  可执行集成检查程序
scripts/dev.ps1            本地环境与统一入口
docs/acceptance/           各版本验证事实
docs/design/               历史设计、真实合成窗口截图、方案图
```

App引用Core和Infrastructure；Infrastructure引用Core；Core不依赖平台库。UI目前为ProbeWindow多个partial类、代码构造控件，并未完成MVVM/ViewModel拆分或依赖注入。UI通过后台服务/Task.Run读写，实际边界以源代码为准；不为交接重写结构。

## 功能入口到代码

| 能力 / 使用入口 | 主要代码 |
| --- | --- |
| 启动、数据目录、同目录互斥 | [App.xaml.cs](src/TimeFlow.App/App.xaml.cs)、[dev.ps1](scripts/dev.ps1) |
| 窗口宿主、250ms渲染、托盘、退出保存、系统事件 | [ProbeWindow.cs](src/TimeFlow.App/ProbeWindow.cs) |
| 胶囊/时间轴/拖动/边缘/菜单/历史日期/偏好/统计 | [Surface](src/TimeFlow.App/ProbeWindow.Surface.cs) |
| 明暗按钮与统一资源 | [ThemePalette](src/TimeFlow.App/ThemePalette.cs)、[TimeFlow.xaml](src/TimeFlow.App/Resources/TimeFlow.xaml) |
| 面板待办 | [Todos UI](src/TimeFlow.App/ProbeWindow.Todos.cs)、[TodoStore](src/TimeFlow.Infrastructure/Persistence/TodoStore.cs) |
| 三点→时间提醒→开关/立即预览；独立待办浮窗 | [Reminders UI](src/TimeFlow.App/ProbeWindow.Reminders.cs)、[节点规则](src/TimeFlow.Core/TimeReminderSchedule.cs)、[偏好存储](src/TimeFlow.Infrastructure/Persistence/ReminderPreferencesStore.cs) |
| 三点→时间统计→软件使用排行；日期/口径选择 | [Ranking UI](src/TimeFlow.App/ProbeWindow.Ranking.cs) |
| 每日已保存统计与时间轴数据 | [PanelReader](src/TimeFlow.Infrastructure/Persistence/PanelReader.cs) |
| 前台/标题/最近输入；名称映射 | [WindowsForegroundSampler](src/TimeFlow.Infrastructure/Windows/WindowsForegroundSampler.cs)、[ApplicationNames](src/TimeFlow.Infrastructure/Windows/ApplicationNames.cs) |
| 计时状态机、缺口、跨日 | [UsageTracker](src/TimeFlow.Core/Tracking/UsageTracker.cs)、[DailyIntervalSplitter](src/TimeFlow.Core/Tracking/DailyIntervalSplitter.cs)、[模型接口](src/TimeFlow.Core/Tracking/TrackingModels.cs) |
| 后台采集队列、五秒保存、失败重试/退出 | [TrackingSession](src/TimeFlow.Core/Tracking/TrackingSession.cs)、[TrackingStore](src/TimeFlow.Infrastructure/Persistence/TrackingStore.cs) |
| 锁屏/不可用桌面复核 | [WindowsDesktopAvailability](src/TimeFlow.Infrastructure/Windows/WindowsDesktopAvailability.cs) |
| 网易云后台检测与累计区间 | [MusicPlaybackMonitor](src/TimeFlow.Infrastructure/Windows/MusicPlaybackMonitor.cs)、[MusicPlaybackStore](src/TimeFlow.Infrastructure/Persistence/MusicPlaybackStore.cs) |
| 开发用GUI检查（非产品功能） | [InteractionSmoke](src/TimeFlow.App/ProbeWindow.InteractionSmoke.cs) |
| SQLite在线备份技术探针（非产品备份功能） | [SqliteProbe](src/TimeFlow.Infrastructure/Persistence/SqliteProbe.cs) |

## 关键数据路径

按功能查 [验证入口](#验证入口)。

TrackingSession使用容量64单读命令队列，一秒采样；待保存片段上限4096，约五秒及边界写入。时长取单调时钟，连续UTC按单调差投影；墙钟差异超过两秒新建ClockEpoch。RunId/批次序号/摘要使原批次重试幂等，不能把失败后新数据拼入旧批次。

PanelReader按指定时区裁切自然日；当前组件约五秒后台刷新，查看历史时另读今天全局活跃。统计页的日期标题和三项总量跟随同一次约五秒的后台查询更新。排行窗口仍按打开、日期或口径切换时的查询结果显示。

网易云每两秒后台枚举所有活动输出设备音频会话，只识别cloudmusic活跃流；多设备/进程归并布尔值。同段唯一ID累计覆盖保存，排行按区间并集去重；超过五秒采样间隔或两秒墙钟偏差不补计。音频流活跃不是“听到歌曲”的充分证明；静音、暂停残留流、设备切换需要实机验证。退出不额外补最后未采样的零头。

提醒每次渲染观察墙钟节点，仅正向相邻不超过五秒的观察才触发；锁屏/休眠后不追发。同节点去重只在进程内，非数据库全局去重。UI阻塞超过五秒可能漏提醒，详见待办风险记录。

## SQLite、迁移与设置

默认工作目录data/timeflow.db；脚本保证cwd为项目根。同目录单实例互斥不是跨目录全局单实例。

| 迁移 | 作用 |
| --- | --- |
| [20261119000100_InitialTracking](src/TimeFlow.Infrastructure/Persistence/Migrations/InitialTracking.cs) | Applications、UsageSegments、MonitoringGaps、RunCheckpoints |
| [20261119000200_AddSettings](src/TimeFlow.Infrastructure/Persistence/Migrations/AddSettings.cs) | AppSettings |
| [20261121000100_AddTodos](src/TimeFlow.Infrastructure/Persistence/Migrations/AddTodos.cs) | Todos |
| [20261123000100_AddMusicPlayback](src/TimeFlow.Infrastructure/Persistence/Migrations/AddMusicPlayback.cs) | MusicPlayback |

TrackingStore.Initialize检查未知迁移后自动Migrate并启用WAL。Todos/MusicPlayback是手写SQL迁移+独立参数化Store，每操作独立连接，不是EF DbSet。[DbContext](src/TimeFlow.Infrastructure/Persistence/TimeFlowDbContext.cs)保留冻结InitialTrackingSchema；ModelSnapshot在InitialTracking.cs内。不要为“补齐模型”改旧迁移。

AppSettings中SaveTitles缺省true；TimeReminder保存JSON偏好。主题和位置尚未持久化。旧库迁移不会产生过去未知的后台音乐记录。当前用户真实库的迁移列表本轮未直接查询，不能把源码迁移清单当作该库已应用的证明。


## 验证入口

| 功能 | 测试与证据 |
| --- | --- |
| 名称与网易云区间并集 | [MusicChecks](tests/TimeFlow.Infrastructure.Tests/MusicChecks.cs)，真实播放、暂停及设备切换仍待验收 |
| 锁屏、休眠与跨日 | [会话测试](tests/TimeFlow.Core.Tests/UsageTrackerSessionTests.cs)和[跨日测试](tests/TimeFlow.Core.Tests/DailyIntervalSplitterTests.cs)，真实系统事件待验收 |
| 窗口边缘、提醒和排行 | [界面探针](src/TimeFlow.App/ProbeWindow.InteractionSmoke.cs)和[历史结果](docs/acceptance/evidence/handoff-20261123/ui-smoke.json)，混合 DPI 和多屏待验收 |
