# AirPods 小助手 · 当前交接（2026-12-02）

开工读 [SKILL.md](SKILL.md)、AGENTS.md 与 [文档导航](docs/agent.md)。**现状与待办只看 [roadmap](docs/roadmap.md) 顶部；本页是本次收口快照。** 不从 dist 或旧安装旁置清单推断运行版本。

- 正式及当前进程 **1.9.77**；未发布的 Windows 候选 **1.9.85**、独立实验室 **1.10.0-beta.10**。见 [本轮验收和交接矩阵](reference/maintenance/maintenance-20261202-offline-handoff.md)：有具体 ZIP、源码、工作进程回执和测试成绩。
- 真机优先级：降噪/通透 → 高品质耳机麦通话 → 三组件电量 → 入耳 → 耳机/盒姿态实验。已具备离线实现与安全边界，不代表物理功能已成功，本机无验证通过的兼容控制通道。
- 候选继承 USB/IP 已签名依赖与自研工作进程、会话门禁、恢复事务；不自动安装或绑定驱动。没有确认通道不开放高级控制。高品质通话必须同次真实耳机麦及立体声听音，不能用端点格式替代。
- [三态功能树](reference/design/case-feature-tree-v1-brief.md)待所有者批准。独立[姿态交互回放](reference/design/motion-intent-preview.html)是合成算法证据，不接管输入。原获批开盒形态与 V4 精灵为现行基线。
- `python tests/run_suite.py --output <私有临时目录>`；独立 Beta、传输、UI 及构建工具见 SKILL。先核对真实进程路径、精确 EXE 与日志。未通过严格五轮、未授权安装/发布，不宣称已完成。
- 私人日志、设备名/地址、密钥、原始反馈不入库；公开 Release 需当前版本明确授权，其后同步产品页/软件中心/帮助页并回读链接与哈希。
