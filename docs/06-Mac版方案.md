# 06 · Mac 版方案

现状：实验端，未做真机验收 ｜ 负责人：项目维护者 ｜ 最后更新时间：2026-12-02

> 读这份文档的时机：要开发/构建/调试 Mac 版时。Windows 版不用读。

## 背景

用户原话：Mac 上"明明选择了 AirPods、手机没在放音频、电脑还在播放，
结果音频直接切换走了"。这是 Apple 多设备自动切换（AAP）+ macOS 输出
设备漂移的典型症状。Mac 版的核心使命 = **连接后不许自己跳走**。

## 架构决策（已定）

**一个仓库 + 共享 Web UI + 两个原生轻宿主**（README 的"为什么"表格）。
- Windows：AHK v2 + WebView2（现有，2.6MB）
- Mac：Swift AppKit 菜单栏应用（`mac/AirPodsBuddyMac/`），复用上游
  `macos-helper` 的 IOBluetooth 核心，**不依赖 blueutil/brew**
- Phase 2 才做 Mac 端 Web UI（WKWebView + host.js 桥适配层）

## 防跳走看门狗（核心机制）

```
用户左键"连接" → openConnection + arm 看门狗
每 2s：
  耳机没连？→ 自动重连（对抗 iPhone 抢走）
  连着但 CoreAudio 默认输出不是耳机？→ 改回去（对抗输出漂移）
用户左键"断开" → disarm 看门狗 + closeConnection（此后不再拉回）
```
- 关键文件：`Watchdog.swift`（重连+锁输出）、`AudioRouter.swift`
  （CoreAudio 默认输出 get/set/按名匹配）、`BluetoothService.swift`
  （IOBluetooth 连接，移植自上游 main.swift + 文件日志）
- 偏好：UserDefaults（目标耳机、🎧/💤 表情、看门狗开关）

## 交互（对应用户要求）

- 左键单击 = 切换连接/断开；右键 = 菜单（选耳机/看门狗开关/日志/退出）
- 状态表情图标（🎧/💤，EmojiIcon.swift 渲染成 NSImage，template=false）

## 构建状态与坑（重要）

- ✅ **2026-08-19 已在 Mac 上编译通过**（`swift build -c release`，
  macOS arm64）+ 冒烟测试通过（启动正常、日志写入、零弹窗）。
- 修复记录（给后来人）：
  1. `AudioRouter.swift` `CFString("")` 不能直接构造 → 改
     `var name: CFString = "" as CFString`。仍有一个
     `UnsafeMutableRawPointer` 编译警告（CoreAudio 取设备名的通行写法，
     运行时无害，暂不处理）
  2. `Watchdog.tick()` 原是 `private`，StatusBarController 启动要对齐
     状态 → 改 `internal`
  3. `kAudioObjectPropertyElementMain` 在 macOS 13+ 直接可用，没踩坑
- 其余风险点（真机验证时留意）：
  1. `popUpMenu()` 的 `performClick` 弹菜单 hack——如左键失灵，改用
     `menu.popUp(positioning:at:in:)` 直弹
  2. IOBluetooth 无沙盒要求，但 macOS 可能把 app 识别为无签名，
     首次连接可能要求蓝牙权限确认
- 测试清单：连接/断开/切换目标/看门狗抗抢（连上后拿 iPhone 靠近播放）/
  输出锁定（连着时手动把输出切到扬声器，2s 内应被改回）——**待真机做**

## Windows 侧未做（Mac 教训反哺的候选项）

- Windows 输出设备锁定（对应 AudioRouter）：等用户确认 Windows 也需要
- AHK 侧"看门狗"等价物：轮询 + BluetoothSetServiceState 重连

## 2026-12-02 独立耳机姿态实验

新增独立 Mac 观察工具源码和 app bundle 构建入口（最低 macOS 14.0；原菜单栏产品 macOS 13 不受影响），主动启动、权限检查、回调断流自动停止、15 秒上限，仅输出脱敏姿态统计。Windows 上已完成 37 项姿态意图合成回归、plist 解析及 POSIX shell 语法检查。Mac Swift 编译、实际耳机姿态、充电盒及 Windows 数据源仍待确认。详见 [实验入口](../mac/experiments/README.md)。

已补充 [姿态意图离线预览](../reference/design/motion-intent-preview.html)：合成轨迹来自 Python 意图层，浏览器可拖动时间轴核对光标及单次滚动，没有外部请求及输入注入。该证据不替代 Mac API 编译或姿态源确认。
