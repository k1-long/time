# TimeFlow 交接核查与问题索引

日期：2026-11-23。本记录依据本轮实际源代码、Git命令、历史记录和重新执行的检查；不以聊天中的完成宣称替代代码。功能开发保持暂停。

## 文档分工与证据等级

[HANDOFF](../../HANDOFF.md)为接手入口；[PRD](../../PRD.md)只维护当前产品决定；[ARCHITECTURE](../../ARCHITECTURE.md)提供实现和文件索引；[ROADMAP](../../ROADMAP.md)管理状态/优先级；[README](../../README.md)提供命令；[AGENTS](../../AGENTS.md)提供协作规则。本记录保存修复、验证和遗留问题。

先前六份入口文档已有互相矛盾的追加段落，原样保存到[历史快照](../history/handoff-20261123/README.md)。旧验收文件记录其当时版本，不覆盖今天的PRD。设计方案图、HTML预览不是运行截图；WPF合成控件测试也不等于实机鼠标验收。

## 本轮执行的检查

| 实际操作 | 结果与边界 |
| --- | --- |
| scripts/dev.ps1 test | 退出0；61项集成检查、57项xUnit测试全部通过 |
| dotnet build TimeFlow.sln -c Debug --artifacts-path .tools/handoff-audit/build | 退出0，五个项目，0警告0错误 |
| 独立构建App.dll --ui-smoke；TIMEFLOW_REMINDER_CHECK=1 | 退出0，5项提醒/排行控件检查通过；合成采集、独立临时SQLite、不移动鼠标、Sound=false |
| 原生前台探测 | HasForeground=true、HasInput=true、HasWarning=false |
| 原生音频探测 | 成功，playing=False；没有证明真实网易云正在播放时能正确识别 |
| Git检查 | main尚无提交；全部项目内容未跟踪，详见下节 |
| 源码保护检查 | 开始时保存src/tests/scripts非bin/obj文件SHA256清单，交付前复核；最终结果见文末 |

本轮可随交接保留的原始输出：

- [完整测试输出](evidence/handoff-20261123/test.log)
- [完整构建输出](evidence/handoff-20261123/build.log)
- [本轮WPF探针JSON](evidence/handoff-20261123/ui-smoke.json)

5项控件检查实际含义：提醒设置SQLite重读、半点文案/仅未完成待办、原生WS_EX_NOACTIVATE、排行默认使用时间文案、切换前台口径文案。测试名“ranking loads saved active durations”已过时，断言实际是“当日总使用”；它不验证复杂排名数值或完整播放生命周期。

本轮JSON额外字段必须保留：NativeTopmost=true、ShowActivated=false、ForegroundUnchanged=true、TrayVisible=true、DpiScale=1、PendingIntervals=0；DayLoaded=false（该分支未展开加载主时间轴）；AllTitlesDisabled=false。最后一个不符合“所有行都无标题”的总体指标，不能把整个JSON称为全项通过。启动先按默认保存标题工作，再切关闭标题可能产生旧策略合成段，历史主题记录也曾出现同类现象；本轮没有保留已清理临时库逐行定位，因此原因尚未完全证明。须单独验证“关闭开关后的新增段不保存标题”与“旧段保留”的区别，不能凭这项认定真实隐私功能全通过或全失效。

运行中的真实App保持运行，未强杀/重启，没有使用真实历史做删改、迁移或备份恢复验证。运行进程存在且Responding=true不证明其二进制与今天源码完全相同；独立构建和smoke使用的是本轮源码。

## 历史验证入口

| 记录 | 可采用的事实 | 不能据此推断 |
| --- | --- | --- |
| [M1](M1.md) | 工具链、PS5.1修复、早期10项检查、用户总体认可 | 当前版本全手工项已签收 |
| [M2](M2.md) | 计时/持久化/崩溃恢复演进、自动验证细节 | 真实锁屏和睡眠已经逐项验收 |
| [PANEL](PANEL.md)、[Design System 1](DESIGN_SYSTEM_1.md) | 当时UI构建与交互结果 | 今天仍有固定按钮/旧配色/旧等待时间 |
| [TODOS](TODOS.md) | 待办存储和前四项体验优化、9项控件结果 | 真鼠标全部交互或撤销删除已完成 |
| [GRAY_THEMES](GRAY_THEMES.md) | 明暗主题9项、待办9项合成控件、截图与限制 | 最新提醒/音乐版本全鼠标通过 |

本机忽略目录仍有原始JSON：
- .tools/panel-validation：16项；.tools/ds-validation：21项；.tools/drag-validation：22项，均为历史布局。
- .tools/theme-validation与.todo-validation：各9项；前者AllTitlesDisabled=false，历史记录已说明。
- .tools/reminder-validation与.music-validation：各5项；DayLoaded=false，不是主时间轴验收。
- .tools/validation：旧基础探针，只有1项，不能替代后续测试。

这些目录不会随Git迁移，必要事实已写入本记录；无需上传真实data或浏览器配置。已存[灰阶实际合成窗口截图](../design/gray-themes/theme-dark.png)、[亮色截图](../design/gray-themes/theme-light.png)、[待办截图](../design/todos/todos-refined.png)。proposals中v7等为设计示意，并非真实运行截图。本轮未新拍UI设计截图。

## 重要问题：现象、原因、修复位置

| 问题/现象 | 原因及已采取的方法 | 代码/记录位置 |
| --- | --- | --- |
| PowerShell报引号/括号不完整 | 无BOM中文UTF8在PS5.1按本地编码解码；脚本改为ASCII | [dev.ps1](../../scripts/dev.ps1)、[M1](M1.md) |
| 默认数据曾落C盘 | 默认位置与用户要求不符；App改cwd/data，脚本固定根目录；旧库一致性迁移并留原始副本 | [App.OnStartup](../../src/TimeFlow.App/App.xaml.cs)、data/previous-location-backup；不要重跑.tools/data-move |
| 相邻毫秒区间重叠、写库失败 | 墙钟与开机计数非原子；整数ms、单调差投影，超过2秒新ClockEpoch | [UsageTracker.ReadClock/Settle](../../src/TimeFlow.Core/Tracking/UsageTracker.cs) |
| 写入失败后重试可能重复或混标题策略 | 保留原批次/序号/摘要和旧标题策略，存储幂等；恢复入口重试后继续 | [TrackingSession](../../src/TimeFlow.Core/Tracking/TrackingSession.cs)、[TrackingStore](../../src/TimeFlow.Infrastructure/Persistence/TrackingStore.cs)、Surface的retryButton |
| 暂停后退出最后缺口漏结算 | Stop仍结算缺口但不采样，避免把暂停补为活跃 | [TrackingSession](../../src/TimeFlow.Core/Tracking/TrackingSession.cs)、[会话测试](../../tests/TimeFlow.Core.Tests/TrackingSessionTests.cs) |
| 展开以后拖不动 | 原标题区域隐藏；把拖动挂到surface并排除交互控件，编辑/菜单保护 | [BuildSurface鼠标处理](../../src/TimeFlow.App/ProbeWindow.Surface.cs) |
| 底部向上展开闪烁/误收起 | WPF命中可能滞后一帧；GetCursorPos+reveal.FillContains判断实际轮廓，动画从当前帧反转 | [PointerWithinSurface/SetExpanded/PrepareDirection](../../src/TimeFlow.App/ProbeWindow.Surface.cs) |
| 主题切换画刷被冻结/符号缺字 | 可观察ColorSource绑定画刷Color；太阳月亮用原生矢量 | [ThemePalette](../../src/TimeFlow.App/ThemePalette.cs)、Surface.ThemeIcon、[Resources](../../src/TimeFlow.App/Resources/TimeFlow.xaml) |
| 时间轴切任务后消失、日期概念不直观 | 从概览切换区移出，全天单轴与待办常驻，加小时刻度/4小时标签/悬停 | Surface.BuildSurface/DrawTimeline/SelectLower |
| 看历史时把历史量标“今日” | 查询选中日之外独立读今日全局量，过期异步请求丢弃 | Surface.RefreshDay、[PanelReader](../../src/TimeFlow.Infrastructure/Persistence/PanelReader.cs) |
| 待办连续回车重复、完成跳动 | busy/当前任务串行；持久化成功后180ms完成动画再分组；已完成默认折叠；失败保留输入 | [Todos UI](../../src/TimeFlow.App/ProbeWindow.Todos.cs)、[TodoStore](../../src/TimeFlow.Infrastructure/Persistence/TodoStore.cs) |
| 排行进程名难识别 | 确认清单映射，不猜未知名；Edge简写，Codex用本地产品元数据纠正；不改旧事实身份 | [ApplicationNames.Resolve](../../src/TimeFlow.Infrastructure/Windows/ApplicationNames.cs)、[MusicChecks](../../tests/TimeFlow.Infrastructure.Tests/MusicChecks.cs) |
| 网易云后台播放不算使用 | 原采集只有前台；新增音频会话检测和独立播放区间，排行并集去重 | [MusicPlaybackMonitor](../../src/TimeFlow.Infrastructure/Windows/MusicPlaybackMonitor.cs)、[MusicPlaybackStore](../../src/TimeFlow.Infrastructure/Persistence/MusicPlaybackStore.cs)、[Ranking UI](../../src/TimeFlow.App/ProbeWindow.Ranking.cs) |
| 退出保存失败取消退出后音乐监控不恢复 | 退出先停音乐；取消退出分支调用StartMusicMonitor重建 | [ProbeWindow.OnClosing/StartMusicMonitor](../../src/TimeFlow.App/ProbeWindow.cs) |

上述是已存在修改的核对，不表示本轮又修改了一遍功能。没有Git提交基线，无法提供原始逐行历史diff或证明每次修改的精确提交时刻。

## 现存限制和疑点（未在本轮修复）

- 真实锁屏/唤醒、RDP断连重连未完整验收。SessionChanged在断连时置session锁定，但Core解锁调用仅SessionUnlock；RemoteConnect/ConsoleConnect只清reminderLocked，可能需额外事件才能恢复；需实测并核对。
- 网易云只检查cloudmusic活动输出音频流；静音/暂停仍保留活跃流、其他进程名/封装版、设备切换异常可能导致误计或漏计。每2秒采样有边界误差，退出不补尾部，错误时丢弃未知间隔，无历史回填。
- 不同identity可指向同一软件（路径不同或process降级），友好名并不合并身份；普通排行可能同名多行。网易云“使用时间”例外归并。
- 提醒初始化读设置失败被catch忽略，reminderReady不置true，可能持续无提醒直到用户更改设置；读失败没有可见提示。
- ShowReminder是async void，只有finally没有总catch；创建/定位浮窗等异常存在未处理风险。音效播放错误被忽略，没告警。
- 提醒已有浮窗不在锁屏事件中主动关闭；恢复时的显示状态需实测。浮窗摆放不随胶囊后续拖动实时跟随。
- 节点观察间隔大于5秒跳过，UI卡顿也可能漏提醒；去重集合仅进程内，长期增长未量化。不具备跨进程全局去重。
- 主题背景当前实色，没有玻璃/背景穿透；AllowsTransparency只说明轮廓可透明。当前没有Hide调用和隐藏菜单；托盘只有显示/退出，后台隐藏产品状态不能标完成。
- 明暗主题重启回暗色，窗口位置无持久化。布局有边缘选择/夹紧，混合DPI坐标及负坐标多屏仍需实测。
- ShowStatistics复制打开当时总量；未创建metricLabels，标签跟随历史日的逻辑不代表有完整实时统计绑定。
- 当前窗口标题主要在活动行Tooltip；没有参考图中的独立标题行和真实软件品牌图标。参考图的软件今日累计与当前全局累计差异列于PRD。
- 源码仍有saved/activeProgress/overview/enterTimer等旧视图残留；不一定在可视树中，不可据字段宣称功能可见。本轮不顺手重构。
- 长期CPU/内存/电池、8小时稳定、多屏、极小工作区、500任务/大量历史、受保护软件没有完整实测记录。
- 没有自动备份调度、正式恢复/删除、开机自启、安装/发布包、用户分类编辑、连续软件30分钟提醒、真正专注静默。
- 本轮AllTitlesDisabled=false需专项定位，不能省略；实际关闭标题持久化和旧标题保留需区分。

## 环境、数据与安全

完整命令见[README](../../README.md)。当前本地SDK 10.0.404，WPF/Infrastructure目标net10.0-windows，Core目标net10.0；EF Core SQLite10.0.15、NAudio.Wasapi2.2.1；Nullable和警告即错误开启，包锁文件保留。

默认数据绝对路径：D:\16289\Documents\ai项目\桌面使用时长监控\data\timeflow.db。自定义--data-dir支持独立库；若绕开脚本直接启动，默认cwd可能改变。程序按数据目录哈希互斥，不是全机器唯一实例。

启动后台TrackingStore.Initialize自动应用[架构列出的4个迁移](../../ARCHITECTURE.md)。本轮集成临时库验证迁移和快照；没有直接查询用户真实库__EFMigrationsHistory，也没有在其上手动迁移。标题开关SaveTitles默认true；TimeReminder保存JSON；其他新设置不能假定已落库。

data/previous-location-backup和.tools/data-move为一次旧位置迁移遗留，必须保留，不自动运行。备份技术探针使用BackupDatabase和integrity_check，仅证明临时SQLite技术路径，不是每日备份产品能力。历史数据永久保留；未开发删除入口。迁移/恢复前完整一致性备份、校验、保留原库；不要简单复制活动WAL主文件或删除-wal。测试用唯一临时目录，不触碰真实历史。

## Git、未提交与中断残留

- 本轮git log确认main无首个提交；git status --short全部??：.gitignore、六份根MD、Directory.Build.props、NuGet.Config、TimeFlow.sln、global.json、docs/、scripts/、src/、tests/。没有已跟踪差异可归因，不能称“工作区干净”。
- data、.tools、.nuget、artifacts、bin/obj被忽略；本轮新证据在docs内仍未跟踪。无commit可关联本次测试结果。
- 没有发现src/tests/scripts中的WindowPlacementStore/ConfigurePlacement/SavePlacement/RestorePlacement或Placement命名文件。中断的“记住窗口位置”不算实现；没有可确认已接入的半成品，外部命令是否执行过不能由此完全复原。
- .tools/ui-design含旧HTML验证JS、浏览器profile和截图；只属历史视觉试验。不要批量删除，也不要把浏览器profile提交到仓库。
- .tools/*-validation含各版本独立bin/obj/probe-results，可能过期；不要从旧目录随意启动用户版本。.tools/temp、.nuget为本地缓存/临时文件；不清理未知归属文件。
- 本轮新增.tools/handoff-audit含源文件哈希、构建输出、日志；可重建工具产物不是产品。App源码内InteractionSmoke仍是开发检查入口，环境开关只对--ui-smoke生效。
- 不运行git clean/reset，不创建提交，不回滚用户未跟踪代码，不终止用户当前进程。当前数据和源文件均不应靠无提交Git承担唯一备份。

## 开发用UI验证入口

仅在需要验证对应功能时使用。scripts/dev.ps1 ui-smoke会构建常规App/bin，可能被运行窗口锁住；可使用README独立构建后运行：

```powershell
# 先用dev.ps1 test在本终端设置项目环境，再使用独立构建
$env:TIMEFLOW_REMINDER_CHECK = '1'
try {
    .\.tools\dotnet\dotnet.exe .tools\handoff-audit\build\bin\TimeFlow.App\debug\TimeFlow.App.dll --ui-smoke
} finally {
    Remove-Item Env:TIMEFLOW_REMINDER_CHECK -ErrorAction SilentlyContinue
}
```

每次只设置一个分支，清除其他TIMEFLOW_*_CHECK再运行。REMINDER为5项、THEME为9项、TODO为9项控件检查；VISUAL只拍偏好图；不设置时会执行历史鼠标脚本，当前布局可能不匹配且会移动真实指针。ProbeWindow使用项目TEMP下唯一TimeFlow-UI目录，正常关闭清理；输出在独立bin下probe-results。不要通过改DataDirectory把合成检查指向真实库。

## 新开发者视角检查

本轮按“规则→交接→运行→代码→下一步”的链接路径复核：

1. 能找到当前指令和旧方案作废表，不会恢复固定/300ms等待/旧绿色或贸然开发自启。
2. 能用README测试命令选到项目SDK，重新跑61+57检查；常规App在运行时仍能独立构建成功。
3. 能按隔离入口实际启动当前WPF并跑5项控件检查，正常退出自己的窗口；未重启或关闭用户窗口。
4. 能从架构表定位提醒、排名、音乐、待办、迁移，知道没有独立ViewModel层和正式备份系统。
5. 能从ROADMAP判断下一步先等指令；如果先验收则执行网易云具体步骤，不依旧阶段数字自动开发。
6. 已检查本轮新增/改写入口文档的相对链接和目标文件；最终结果在交付前复核。

仍然缺失的信息：首个Git提交/版本基线、完整当前版本用户实机验收、真实网易云播放生命周期、AllTitlesDisabled=false逐段证据、新音效选择、软件今日/全局今日口径最终确认、打包和自启方案，以及其他设备/新机器环境复现。文档可以让同一工作区的新会话正确接手，但不能凭文档补造这些证据或保证另一台机器直接启动。



## 交付前复核结果

入口和索引9份文档共109个相对链接，目标全部存在；src/tests/scripts共55个非bin/obj文件，与整理前SHA256清单相比0处变化。机器可读结果保留于evidence/handoff-20261123/document-check.json。Git仍全部未跟踪；git diff --check没有输出，但对未跟踪内容不构成差异审查证明。没有创建提交。原用户App进程仍保持运行，未被本次合成窗口替换。
