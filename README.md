# TimeFlow

电脑灵动岛

Windows 桌面时间感知组件，现有实现为 WPF + .NET 10 + SQLite。接手项目先读 [HANDOFF.md](HANDOFF.md)。

## 运行环境

- 当前已验证主机：Windows 11 x64（历史记录版本 10.0.26100）；Windows PowerShell 5.1 / PowerShell 7 可用。
- 项目本地 SDK：.tools/dotnet/dotnet.exe，版本 10.0.404，global.json 允许同补丁线滚动；历史配套桌面运行时 10.0.15。没有依赖系统 PATH 中的旧 dotnet。
- .tools 不提交 Git。当前机器 SDK 已存在；新机器须准备相应 Windows x64 SDK 到上述目录，项目没有一键安装脚本。历史安装来源/校验见 [M1 环境记录](docs/acceptance/M1.md)。
- EF Core SQLite 10.0.15、NAudio.Wasapi 2.2.1；依赖和 packages.lock.json 以各 csproj / 锁文件为准，NuGet.Config 指定包源。

## 常用命令

在项目根目录 D:\16289\Documents\ai项目\桌面使用时长监控 中执行：

```powershell
.\scripts\dev.ps1 build
.\scripts\dev.ps1 test
.\scripts\dev.ps1 run
```

脚本自动设置 DOTNET_ROOT、CLI home、NuGet 包/HTTP/插件缓存、TEMP/TMP 到项目 .tools / .nuget，且固定当前目录。脚本为 ASCII，勿直接添加无 BOM 中文。

正常运行会记录真实行为。需要独立演示数据时：

```powershell
.\scripts\dev.ps1 run -DataDirectory .tools\manual-acceptance-data
```

该命令仍是真实采集，只是使用另一数据库。不要把它当合成测试。默认同数据目录单实例；已有窗口从托盘“显示”打开。托盘“退出”或菜单“退出程序”正常保存退出。窗口当前没有标准关闭按钮，也没有产品“关闭即隐藏”设置。

当前没有发布包、安装程序、桌面快捷方式或开机自启。直接双击构建产物可能缺 DOTNET_ROOT 或改变数据目录，不作为支持的启动方式。

## 运行中构建

应用运行时可能锁住常规 App/bin 文件，不强制终止。先在本终端执行 test（配置好项目环境），再构建到独立路径：

```powershell
.\scripts\dev.ps1 test
.\.tools\dotnet\dotnet.exe build TimeFlow.sln -c Debug --artifacts-path .tools\handoff-audit\build
```

本轮已实际执行上述测试/独立构建，结果见 [交接核查](docs/acceptance/HANDOFF_AUDIT.md)。常规 build 在窗口正常退出后使用。

## 数据与验证

验证前核对实例实际使用的数据目录。隔离验证通过 DataDirectory 指向项目 .tools 下的专用目录。迁移失败时停止该次验证，保留原数据目录和备份，记录命令与错误，再用临时库复现。通过「三点菜单 → 偏好设置 → 备份本地数据」创建已校验的 SQLite 快照。选择新的 .db 文件名后保存。备份包含生成时已提交的计时历史和设置，也会保留库中已有的标题和待办内容。正式表结构已通过[隔离备份恢复演练](docs/acceptance/BACKUP_RESTORE_20261209.md)，真实库恢复及应用内操作仍待验证。结果按日期和实际覆盖范围归入 [验收索引](docs/README.md)。

默认 data/timeflow.db，运行时可能有 -wal / -shm；旧位置备份 data/previous-location-backup。不要只复制活动主库当备份，不要删真实 data。表结构/迁移见 [架构](ARCHITECTURE.md)。

test 包含真实临时 SQLite 和原生只读探测；故障子进程只测试自己的临时库。ui-smoke 为开发工具，使用合成采集器和唯一临时库；默认分支会移动真实鼠标，不在日常工作中随意运行。分支说明见 [验证入口](docs/acceptance/HANDOFF_AUDIT.md)。

[产品决定](PRD.md) · [任务状态](ROADMAP.md) · [代码索引](ARCHITECTURE.md)

