# 2026-11-30 · 高级控制与高音质通话研究（beta.4）

现状：离线实现/测试已推进；未触碰开发机蓝牙、驱动或麦克风。

## 定位

- Windows Classic A2DP 仅播放；开启原生 HFP 麦克风会进入单声道电话音质。Windows 11 即使统一了端点名称，通信类别输出或输入流也可能切换 HFP。混音格式 48 kHz 不证明物理链路仍是立体声。[Microsoft Bluetooth Classic audio](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-classic-audio)
- 部分 Win11 PC/耳机的 LE Audio 通话可立体声，但需同时支持 OS、适配器、耳机及配置；不能把这一能力推给所有 AirPods 或 Windows 10。[Microsoft communications format capabilities](https://learn.microsoft.com/en-us/windows/win32/coreaudio/communications-audio-format-capabilities)
- USB Audio 2.0 设备成功枚举后，Windows 自带 usbaudio2.sys；一项固定时钟需提供 GET CUR/RANGE，流接口须有零带宽 alt 0、有效终端和等时端点，等时数据包偏差受限。[Microsoft USB Audio 2.0](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/usb-2-0-audio-drivers)
- UDE 的 hub 枚举与 PDO 创建是不同检查点。历史 Win10 对 vendor-control/UAC1/UAC2 均取得 hub 描述符但无目标 PDO，不能仅归因于 UAC1 描述符警告。[Microsoft UDE architecture](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/usb-emulated-device--ude--architecture)
- 官方 usbip-win2 当前稳定发布仍 0.9.8.1；上游明确提示回归可能，序列号设置存在已知问题且已在后续提交修复。签名包不等于硬件兼容验收，不切换未签名版本。[upstream releases](https://github.com/vadimgrn/usbip-win2/releases)

## 本轮可验证改进

1. AAC-ELD 解码后，PCM 捕获环形缓存把碎片保留，直到完整 1ms / 48 kHz / 16-bit mono 的 96 字节帧。部分写入不再作为成功的短等时 USB 包；缺完整数据返回 NoData，不伪造音频或成功证明。后续完整数据按原顺序交付。测试新增碎片边界和完整 USB 传输回执。
2. AAP Session 的命令总截止时间覆盖排队、发送、回读。排队中的通透请求若超时，不发送、不关闭正在等待确认的降噪命令；已实际发出的请求超时仍结束会话，避免下次误认迟到报告。仍不把协议无事务 ID 的通知冒充因果 ACK。

验证：beta 基线 3127 -> 3129 assertions，transport 231 -> 237 checks，均退出 0，全部硬件独立。公开 v1.9.77 二进制与 tag 不变；研究版本 1.10.0-beta.4 未打包发布。

## 下一次授权真机试验的顺序

A. 在独立 Windows 10/11 测试机确认原始签名 USB/IP 版本、健康控制器与无残留恢复记录；不在正在使用的电脑重启 USB 或切换无线驱动。先对一个已知正常的实体 USB 设备进行只读识别对照，再用单一隔离测试设备检查端口 attach、描述符、有效地址、PDO、配置四层。若控制对照无 PDO，先解决 USB/IP/UDE 兼容，禁止重复切换蓝牙适配器。

B. 有 PDO 后才做 UAC2 固定时钟/配置/streaming alt 验证；使用合成 PCM 验证捕获客户端实际接收，不录真实用户声音。检查欠载、时间漂移、停止和快速重开；再进入真实耳机授权路径。

C. 降噪/通透：仅精确绑定的耳机报告模式，切换三次并读回确认，失败、超时和退出的恢复记录齐全。没有真实耳机报告不开放产品控制按钮。

D. 高音质通话：真实耳机麦捕获须由用户验证，另外独立核对同一通话进程的输入/输出、实际 2 声道听音与无 HFP/SCO 降级；监听端点混音格式与无 SCO 事件均不单独证明双工。只有这组证据同时成立，才将高音质麦列作可用。
