# 🎧 AirPods 小助手 AirPodsBuddy

<div align="center">
  <img src="logo.png" alt="AirPodsBuddy" width="200">
</div>

<div align="center">
  <img src="https://img.shields.io/badge/Platform-Windows-blue?style=for-the-badge" alt="Platform">
  <img src="https://img.shields.io/badge/License-MIT-green?style=for-the-badge" alt="MIT License">
  <img src="https://img.shields.io/badge/Version-1.9.77-brightgreen?style=for-the-badge" alt="Version">
  <img src="https://img.shields.io/badge/%E5%8D%95%E6%96%87%E4%BB%B6-59.3MB-orange?style=for-the-badge" alt="Portable ZIP 59.3 MB">
</div>

<p align="center">
<strong>给 Windows 的一口甜：点一下，AirPods 就连上。</strong><br>
<sub>🏠 <a href=https://lyzbcy.github.io/airpods-buddy.html>产品介绍页</a> · 📦 <a href=https://github.com/lyzbcy/AirPods-Windows/releases/latest>下载</a></sub><br>
奶油黄白 Apple 风 · 常驻托盘 · 优先级连接 · 无遥测 · 主动反馈可附日志<br>
<sub>Mac 版开发中（核心：防自动跳走看门狗）→ <a href="mac/AirPodsBuddyMac/README.md">mac/AirPodsBuddyMac/README.md</a></sub>
</p>

---

> v1.9.20 已接受偶发 Windows 蓝牙/音频路由失效作为[已知问题](RELEASE_NOTES_v1.9.20.md)公开披露；严格五轮真机验收没有通过。下载请以 [Release 页面](https://github.com/lyzbcy/AirPods-Windows/releases/latest)为准，验收证据见[开发清单](docs/07-审计修复清单.md)。

> **1.9.77**：修复重复历史配对节点的精确目标匹配，更新 V4 小精灵追逐、转身、确认后戴上和摘下；默认反馈服务已上线，用户无需配置密钥，支持主动附脱敏日志。签名 USB/IP 驱动已内嵌，普通连接无需安装驱动；高级降噪/通透和高音质耳机麦仍为后续研究。详见 [版本说明](RELEASE_NOTES_v1.9.77.md) 与 [roadmap](docs/roadmap.md)。

> 此前本机开发版 **1.9.50** 尚未公开（小精灵快速取消/重连动作连续；回连状态如实提示、阶段时钟修正；合盒品牌 Logo 与图形化连接入口、开盒展示详情；盒盖拖动、右下手柄等比缩放；状态分层卡片、长文本安全换行、原生美化托盘菜单；独立实验室 beta.3 改为双栏主题界面，无驱动则保持控制禁用）：整窗开盒、米白品牌、托盘悬浮及快捷菜单，「遇到问题反馈」是一级入口；1.9.36 起的 HFP 引导冷连接在真实 AirPods 上已成功多次且用户实际听到声音，三个默认麦克风角色不变。1.9.41 已在本机安装，严格五轮复测前两轮通过、第 3 轮延迟断开观察失败（链路自行回升），恢复后用户确认可正常听音；更多型号尚未验收。降噪 / 通透切换需要内核驱动通道，目前没有，功能页用五站式一图流说明卡点，包含可展开的详细说明，详见[竞品对标](docs/14-竞品对标与高级能力路线.md)。进度与待办见 [roadmap](docs/roadmap.md)。

> 合并候选 **1.9.59**（未构建、未安装）：三条并行开发进度已合并。充电盒改为真实转轴开合，开盒、关盒、落盖回弹和窗口裁剪跟随都做了逐帧检查；通话麦克风只有一个入口，并带一键安装向导。产品方向已调整为直接使用微软签名的 usbip-win2 驱动，不依赖 WPods，见 [roadmap](docs/roadmap.md)。见[四种状态](reference/design/case-states-1959.png)、[开合逐帧](reference/design/case-motion-1959-frames.png)和[通话麦克风一图流](reference/design/mic-flow-1959.png)。

> 本机开发版 **1.9.57**：充电盒跟随 3D 转轴开合。Win11 已连接设备可从状态卡直达通话麦克风选择器；使用 WPods 时，按官方下载页完成安装，返回后自动检测服务，点「启用并重连」。见[配置一图流](reference/design/mic-flow-1957.png)和[开合分帧](reference/design/case-motion-1957-frames.png)。

> 开发候选 **1.9.54** 细化获批开盒动效。盒盖转轴可从当前角度连续反向，关盒详情退场并恢复品牌入口， [动画预览](reference/design/case-motion-1954-preview.webp)。

> 开发候选 **1.9.53** 已按获批整窗开盒设计简化功能层级，已连接时断开和重连共享一个操作区，播放重试收进诊断。

> 开发候选 **1.9.52** 新增「重新连接」：耳机详情中一键先断开再连接，适用于显示已连接但无声时手动恢复。34 套 692 项离线通过，尚未安装和真机听音验收；公开下载仍为 1.9.24。

## 🤔 为什么需要它？（和系统设置比一比）

在 iPhone 上连 AirPods：开盖，弹窗，点一下。
在 Windows 上连 AirPods：**没有弹窗**——Windows 不支持 Apple 的私有协议，
每次都要：

| | Windows 原生 | AirPods 小助手 |
|---|---|---|
| 连接步骤 | 设置 → 蓝牙和其他设备 → 找到设备 → 点连接（4~5 步） | **单击托盘图标 / 点一下大圆钮（1 步）** |
| 耳机好几个 | 每次都要自己找哪个是哪个 | **按你的优先级自动挑**（支持 ▲▼ 排序） |
| 断开 | 再进设置点断开 | 右键托盘 → 一键断开全部 |
| 音质 | 容易连成低音质通话模式（HFP） | 默认保留系统麦克风；独立 USB/IP 路线的高音质耳机麦仍是实验（正式版尚无） |
| 常驻 | 无 | 托盘常驻 + 开机自启，不占任务栏 |

> 类似需求的知名开源项目还有
> [AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop)、
> [PodBridge](https://github.com/bhemsen/PodBridge)、
> [MagicPods](https://apps.microsoft.com/detail/9p6skkfkshkm)——
> 它们证明了一件事：**Windows 用户苦"连 AirPods 繁琐"久矣**。
> 我们的差异点：**3.4MB 单文件、零依赖零后台服务、纯本地零遥测、优先级连接、界面是和星星布丁一起调出来的米白可爱风** 💕

## ✨ 功能

- 🚀 **一键连接/断开**：大圆钮一点即连；**左键单击托盘图标直接切换**（右键才弹菜单）
- 🧚 **星星布丁小宠物**：点托盘后她从右下角弹出来陪你等连接——等待张望→
  连上开心跳跃撒💕→断开挥手拜拜，全帧动画+桌面级透明（素材取自
  Codex 版星星布丁宠物精灵图）
- 🥇 **设备优先级**：列表 ▲▼ 调整顺序，"一键连接"永远先连你最想要的那个；
  苹果设备（AirPods / Beats）默认排前面，其他耳机标"其他"不捣乱
- 🔵 **三态托盘图标**：未连接=可爱脸 / 已连接=心动脸+绿环 / 连接中=加油脸+旋转弧
- 🎨 **Apple 风界面**：奶油黄白底+蜂蜜金主按钮，macOS 级克制质感，长名字优雅截断
- 🖱️ **无边框窗口可拖动**：按住顶栏/标题区即可移动
- ℹ️ 降噪/通透：Windows 用户态无法访问 Apple 控制通道（需内核驱动，见
  [MagicPods](https://github.com/steam3d/MagicPods-Windows) 路线），菜单内已
  诚实说明并指路；Mac 版不存在此限制
- 🖥️ **托盘常驻**：关窗=缩托盘，开机自启，随时唤出
- 🔒 **纯本地**：连接诊断主要在本地完成；网络仅用于更新及用户主动提交的反馈（可勾选日志）
- 🔄 **自动更新**：有新版弹窗一键升级
- 📋 **日志排查**：出错不弹窗吓人，全记在本地日志里

## 📥 下载使用（三步）

1. 到 [Releases](https://github.com/lyzbcy/AirPods-Windows/releases/latest) 下载 `AirPodsBuddy-Windows.zip`
2. 解压，双击 `AirPodsBuddy.exe`（无需安装；建议放到固定位置）
3. 耳机先在 Windows 蓝牙设置里配对过一次，之后就只用点它了

> ⚠️ 个别安全软件可能误报/拦截 AHK 编译的程序（毕竟它会操作蓝牙），
> 请加入信任列表。程序纯本地运行，可自行审计源码。
>
> 💡 极少数精简版系统缺少微软 WebView2 组件（首次运行会自动引导安装，
> 约 2MB 官方包；断网时也会自动借用本机 Edge 内核，无需手动处理）。
> 注意：**单独安装 Edge 浏览器解决不了这个问题**——程序用的是独立的
> WebView2 Runtime。

## 📈 Release 下载趋势

![AirPodsBuddy Release 附件累计下载趋势](assets/release-downloads.svg)

统计所有公开 Release 附件的累计下载次数，**包含版本更新和重复下载，不代表独立用户数**。图中只画真实采集快照，缺少逐日记录的区间用虚线连接。每天自动更新；[原始数据](assets/release-downloads.json) · [统计口径与维护说明](docs/12-Release下载趋势.md)。

## ❓ 常见问题

**AirPods 5 等新耳机如何配对？连上却没有声音怎么办？**

AirPods 5 可以作为蓝牙耳机与非 Apple 设备配对；本程序目前只验证了已配对设备的经典蓝牙音频端点，**尚无 AirPods 5 真机日志或听音验收**，不能保证每台 Windows 电脑都能连接。AirPods 5 / AirPods 4 / AirPods Pro 3 的配对方式：耳机放在充电盒内、打开盒盖，轻点盒体正面两下，直到指示灯闪白，再在 Windows「设置 → 蓝牙和设备 → 添加设备」中选择耳机。见 [Apple 配对说明](https://support.apple.com/en-ge/guide/airpods/dev499c9718b/web)。Apple 的 [AirPods 5 技术规格](https://support.apple.com/en-euro/148759)列出 Bluetooth 5.3，并未说明其支持 LE Audio；不能凭 Windows 的 LE Audio 更新推断这就是故障根因。

连接异常时，请按影响范围由小到大手动检查：

1. 在 Windows 声音设置确认**实际默认播放设备**是耳机，并试听；「蓝牙已连接」不等于音频端点已就绪。
2. 如果 Windows 自带「连接」也失败，先手动关闭再开启**电脑蓝牙**，然后重试；这会短暂影响本机所有蓝牙设备，程序不会代做。
3. 仍失败时，仅遗忘这副耳机并按上面的白灯步骤重新配对；这会重建这副耳机与本机的配对。
4. 最后再重启电脑。上述顺序来自本机用户恢复经验，不是已证实的通用根因或自动修复。

仍未恢复时，在程序底部点「问题反馈（可附日志）」，选相符问题并保留日志勾选，填写 Windows 版本、耳机在 Windows 显示的**准确名称**、失败发生在发现/配对/连接/播放哪一步。只有口头「AirPods 5 不支持」反馈，尚无法做型号专属真机结论。

## 🛠 开发者

遇到问题也可以请自己的 Agent 排查、修复，并在你同意后用你的 GitHub 账号代交 PR，参与项目贡献。操作入口与验证、隐私、PR 说明见 [AI_NATIVE.md](AI_NATIVE.md)。v1.9.24 正式版已加入反馈与 Agent 并排窗口、同步提示词和复制入口。精确发布源码请检出 tag v1.9.24；此工作树仍含未来候选。PR 合并由维护者审核。

- 技术栈：AutoHotkey v2 + WebView2（系统自带 Edge 内核），编译为单文件 exe
- 完整文档从 [`docs/agent.md`](docs/agent.md) 进入（初心 / 原理 / 技术方案 / 进度 / 踩坑记录）
- 构建：改 `webui/index.html` → `webui/build_ui.ps1` → Ahk2Exe 编译（详见[架构与原理](docs/02-架构与原理.md)）

## 🙏 致谢

- 蓝牙核心逻辑复用自 [ChromuSx/BluetoothDeviceConnector](https://github.com/ChromuSx/BluetoothDeviceConnector)（MIT）
- WebView2 承载使用 [thqby 的 WebView2-AHK 库](https://github.com/thqby/ahk2_lib)
- 降噪/通透切换基于 [librepods](https://github.com/librepods-org/librepods) 项目逆向发现的
  Apple AAP 协议规范（L2CAP 服务 `74ec2172-...` + 0x0D 监听模式指令）独立实现，
  感谢他们的开创性逆向工作 🙏（协议规范以事实引用，实现为本项目独立编写）
- 用爱发电 · 捞鱼 & 星星布丁 💕

## 📄 License

MIT

## 维护与验收

源码与本机版本以[当前进度](docs/roadmap.md)为准；正式版与资产以 [GitHub Release](https://github.com/lyzbcy/AirPods-Windows/releases/latest) 为准。开发入口为 [SKILL.md](SKILL.md)，参见[审计清单](docs/07-审计修复清单.md)。Windows 与 Mac 应用各有独立 CI，不把 Stream Deck helper 的构建当主应用验收。


