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

> **当前正式 Windows 版：1.9.77（2026-11-30，北京时间）。** [下载 ZIP（59.3 MB）](https://github.com/lyzbcy/AirPods-Windows/releases/download/v1.9.77/AirPodsBuddy-Windows.zip) · [本版说明与已知问题](https://github.com/lyzbcy/AirPods-Windows/releases/tag/v1.9.77)
>
> 整窗充电盒开合、精确匹配已配对设备、已连接时可手动重连、V4 小精灵追逐耳机、默认反馈服务。普通连接不需要额外蓝牙驱动；ZIP 内含可选实验组件，但降噪 / 通透 / 自适应及高品质耳机麦仍未完成真机控制和听音验收。
>
> 少数 Windows 蓝牙环境仍可能出现偶发连接/断开较慢或已连接但无声。历史五轮严格验收失败已保留，1.9.77 未重新完成五轮或人工听音，更多型号尚待验证。遇到问题先确认 Windows 输出并试听；可主动反馈。

<details>
<summary>研发状态（不是当前下载版）</summary>

最新本地候选 **1.9.85** 未安装、未正式发布；继承更新线路、USB 录音隔离、控制关闭及小精灵计时修复，增加电量和佩戴报告年龄、控制会话启动门控。独立实验室 **1.10.0-beta.10** 已完成合成协议、模式与左右耳/盒电量及主副耳佩戴报告处理；真实硬件通道、电量/佩戴、双向通话及姿态仍未验收。

进度见 [roadmap](docs/roadmap.md)，历史描述见 [CHANGELOG](CHANGELOG.md)。功能树三态的[新设计候选](reference/design/case-feature-tree-v1-brief.md)尚待所有者审核，并未接入客户端。请勿将开发分支的候选功能视为正式版已支持。

</details>


## 🤔 为什么需要它？（和系统设置比一比）

在 iPhone 上连 AirPods：开盖，弹窗，点一下。
在 Windows 原生蓝牙设置中连接已配对的耳机，通常需要自己选择设备，
例如：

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
> 我们的差异点：**便携单文件、普通连接不安装额外驱动、无遥测、优先级连接，以及星星布丁一起调出来的米白可爱风** 💕

## ✨ 功能

- 🚀 **一键连接/断开**：大圆钮一点即连；**左键单击托盘图标直接切换**（右键才弹菜单）
- 🧚 **星星布丁小宠物**：在桌面追逐耳机，连接确认后抓住戴上；断开时努力摘下，确认断开才完成动作。失败或取消不播放成功演出。
- 🥇 **设备优先级**：列表 ▲▼ 调整顺序，"一键连接"永远先连你最想要的那个；
  苹果设备（AirPods / Beats）默认排前面，其他耳机标"其他"不捣乱
- 🔵 **三态托盘图标**：未连接=可爱脸 / 已连接=心动脸+绿环 / 连接中=加油脸+旋转弧
- 🎨 **Apple 风界面**：奶油黄白底+蜂蜜金主按钮，macOS 级克制质感，长名字优雅截断
- 🖱️ **无边框窗口可拖动**：按住顶栏/标题区即可移动
- ℹ️ **降噪/通透/自适应（实验）**：应用中可查看兼容性与安全说明，普通连接不受影响。可选 USB/IP 组件不是控制成功凭据；目前无法承诺实机切换或保持立体声的耳机麦通话。
- 🖥️ **托盘常驻**：关窗=缩托盘，开机自启，随时唤出
- 🔒 **纯本地**：连接诊断主要在本地完成；网络仅用于更新及用户主动提交的反馈（可勾选日志）
- 🔄 **自动更新**：有新版弹窗一键升级
- 📋 **日志排查**：出错不弹窗吓人，全记在本地日志里

## 📥 下载使用（三步）

1. 到 [Releases](https://github.com/lyzbcy/AirPods-Windows/releases/latest) 下载 `AirPodsBuddy-Windows.zip`
2. 解压，双击 `AirPodsBuddy.exe`（无需安装；建议放到固定位置）
3. 耳机先在 Windows 蓝牙设置里配对过一次，之后就只用点它了

> 1.9.77 官方 ZIP SHA256：`86bc2d9567f3448242409ad9058fb9acb77d2348d2962791ce5fc1f884906aec`
>
> 如果安全软件拦截，请暂停安装并核对官方 Release、文件摘要与来源。不要为了使用小助手关闭安全防护或自行替换蓝牙驱动。
>
> 界面需要 Microsoft Edge WebView2 Runtime。若系统缺少运行时，请从 [微软官方网站](https://developer.microsoft.com/microsoft-edge/webview2/) 获取，不必更换默认浏览器。
>
> 若 1.9.77 内自动更新因网络超时而失败，可关闭旧程序，再从正式 Release 手动下载并解压。不要将未发布的开发分支当作正式下载入口。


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

遇到问题也可以请自己的 Agent 排查、修复，并在你同意后用你的 GitHub 账号代交 PR，参与项目贡献。操作入口与验证、隐私、PR 说明见 [AI_NATIVE.md](AI_NATIVE.md)。正式版已加入反馈与 Agent 并排窗口、同步提示词和复制入口。精确发布源码请检出与用户安装版本一致的 tag，例如 [v1.9.77](https://github.com/lyzbcy/AirPods-Windows/tree/v1.9.77)；开发分支可能含未来候选。PR 合并由维护者审核。

- 技术栈：AutoHotkey v2 + WebView2（系统自带 Edge 内核），编译为单文件 exe
- 完整文档从 [`docs/agent.md`](docs/agent.md) 进入（初心 / 原理 / 技术方案 / 进度 / 踩坑记录）
- 构建：改 `webui/index.html` → `webui/build_ui.ps1` → Ahk2Exe 编译（详见[架构与原理](docs/02-架构与原理.md)）

## 🙏 致谢

- 蓝牙核心逻辑复用自 [ChromuSx/BluetoothDeviceConnector](https://github.com/ChromuSx/BluetoothDeviceConnector)（MIT）
- WebView2 承载使用 [thqby 的 WebView2-AHK 库](https://github.com/thqby/ahk2_lib)
- 降噪/通透切换基于 [librepods](https://github.com/librepods-org/librepods) 项目逆向发现的
  Apple AAP 协议规范（L2CAP 服务 `74ec2172-...` + 0x0D 监听模式指令）独立实现，
  感谢他们的开创性逆向工作 🙏（协议规范以事实引用，实现为本项目独立编写）
- 可选 USB/IP 驱动使用 [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) 原始签名安装器（BSD-2-Clause）；原版权、许可和 .NET 运行时通知均随包提供，详见 [THIRD_PARTY_NOTICES](THIRD_PARTY_NOTICES.md)。高级能力的自研逻辑未合并竞品 GPL 源码。
- 用爱发电 · 捞鱼 & 星星布丁 💕

## 📄 License

MIT

## 维护与验收

源码与本机版本以[当前进度](docs/roadmap.md)为准；正式版与资产以 [GitHub Release](https://github.com/lyzbcy/AirPods-Windows/releases/latest) 为准。开发入口为 [SKILL.md](SKILL.md)，参见[审计清单](docs/07-审计修复清单.md)。Windows 与 Mac 应用各有独立 CI，不把 Stream Deck helper 的构建当主应用验收。


