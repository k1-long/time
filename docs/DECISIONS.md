# TimeFlow 产品决定索引

[PRD](../PRD.md)维护现行规格，本页记录来源、状态和替代关系。历史记录可作为间接来源。未保存的原始确认日期和聊天位置留空，不从实现反推用户授权。

| 编号 | 决定与范围 | 状态 | 来源与替代关系 |
| --- | --- | --- | --- |
| TF-DEC-01 | 默认数据在项目工作目录 data | ACTIVE | [M2 数据目录调整](acceptance/M2.md)记录 2026-11-19 用户要求，替代 C 盘旧位置 |
| TF-DEC-02 | 灰阶双主题，红色点缀，330×68 收起、330×510 展开 | ACTIVE | [当前 PRD](../PRD.md)及[交接前产品记录](history/handoff-20261123/PRD.md)，替代蓝绿主色和 420×60 方案 |
| TF-DEC-03 | 零等待悬停，保留展开和收起动画，移除固定展开 | ACTIVE | [当前 PRD](../PRD.md)及[交接前交接记录](history/handoff-20261123/HANDOFF.md)，替代 300/600ms 延迟和固定展开 |
| TF-DEC-04 | 菜单提供暂停与继续，自动保存 | ACTIVE | [Design System 1.0 验收](acceptance/DESIGN_SYSTEM_1.md)和[当前 PRD](../PRD.md)记录恢复暂停，替代禁止一切手动暂停 |
| TF-DEC-05 | 采用已确认的友好名称，网易云使用时间按前台与播放区间并集 | ACTIVE | [11 月 23 日历史交接](history/handoff-20261123/HANDOFF.md)与[当前 PRD](../PRD.md)记录授权及适用范围 |
| TF-DEC-06 | 旧面板尺寸、延迟、固定展开和无暂停方案 | SUPERSEDED | 对应替代为 TF-DEC-02 至 04 |
| TF-DEC-07 | 历史稿的时钟优先候选布局及 30 分钟进度条刻度 | PROPOSED | [历史设计稿](design/PANEL_DESIGN.md)中的建议，仅用于追溯 |
| TF-DEC-08 | 活动行显示全局今日活跃或当前软件今日活跃 | OPEN | [当前 PRD](../PRD.md)记录需求与实现差异 |
| TF-DEC-09 | 提醒音色、启动与自启方案 | OPEN | [路线图](../ROADMAP.md)记录待选择或待讨论 |
| TF-DEC-10 | 某些早期设计细节的原始确认日期和适用范围 | UNKNOWN | [交接前快照](history/handoff-20261123/README.md)保留历史材料，缺少可直接定位的原始确认 |

明确否决的决定使用 REJECTED。存在后续替代时使用 SUPERSEDED，并记录对应编号。