# 独立耳机姿态实验（Mac 观察工具 0.1.0，未编译、未真机验收）

`HeadphoneMotionSource.swift` 仅使用 Apple [CMHeadphoneMotionManager](https://developer.apple.com/documentation/coremotion/cmheadphonemotionmanager) + CoreMotion 本地回调，不包含全局光标、键盘、抖音控制或网络传输。它没有加入现有 SwiftPM 菜单栏产品，因此不会自动启动。现有菜单栏实验端从裸可执行文件启动，未配置 Motion 使用说明；Apple 要求应用 Info.plist 包含 `NSMotionUsageDescription`，因而准备了独立 bundle。用户明确启动观察时检查可用性、许可和耳机连接，失败、拔除、回调超时或观察结束时停止。后续实际交互宿主必须在失去焦点或退后台时结束控制。

此接口指向支持姿态的已连接耳机，不提供这里需要的稳定物理设备归属凭据；不能把回调直接认作任意指定耳机或充电盒。测试时由用户确认实际耳机与佩戴情形，并核对动作方向和时间域。没有发现 Apple 公开的充电盒姿态 API。Windows 当前未检测到属于目标耳机的 Sensor/HID/LE 节点；不能把电脑传感器或任何其他设备数据冒充耳机姿态。

跨平台独立意图层 `advanced/motion_intent.py` 只输出局部 `Intent`，默认关闭，须提供明确源身份、校准和独立按住开关。没有真实输入适配器或 OS 注入绑定。

## 2026-12-02 离线姿态控制

- `start(source, mode, now=...)` 显式使用同一单调时钟，至少 5 个样本并静止 180 ms 才完成校准。持续移动、高频瞬时回调、异常值、时间倒退或来源变化均不会触发操作。
- 光标按时间积分速度，最大 240 像素/秒，单次最多约 12 像素，回调缺失不会补出长距离移动。松开再按住必须先回中立，避免突然跳动。
- 滚动先在中立保持 80 ms、同向越过 18° 后保持 100 ms（至少 3 个同向样本），只产生一次导航意图；每次须回中立重置，并有 650 ms 冷却。横向转头和直接反向会撤销；持续倾斜不会重复。
- 主机必须在没有回调时也调用 `expire(now, held=...)`，250 ms 无有效样本退出。合成回归 37 项通过，包括 20/50/100 Hz 相同距离、迟到帧限制、断流退出和按住误触保护。真实输入适配仍需要核实源身份、权限、窗口焦点和主动启停。

## Mac 实际姿态观察入口（待 Mac 编译）

Apple 接口最低支持 macOS 14.0，[官方接口](https://developer.apple.com/documentation/coremotion/cmheadphonemotionmanager)和[可用性元数据](https://developer.apple.com/tutorials/data/documentation/coremotion/cmheadphonemotionmanager.json)已核对。现有 macOS 13 菜单栏产品不受影响。新工具使用独立 Info.plist 和本地构建脚本，未编入正式产品。

```sh
cd mac/experiments
sh build-motion-probe.sh "$HOME/Desktop/HeadphoneMotionProbe.app"
"$HOME/Desktop/HeadphoneMotionProbe.app/Contents/MacOS/HeadphoneMotionProbe" --observe
```

当所有者在场并确认目标耳机连接后，主动执行观察命令。开始时检查权限声明、授权状态及接口可用性，回调首包最多等待 10 秒，之后超过 250 ms 无新回调停止，整体限制 15 秒。每次使用新的 manager 实例，旧实例的迟到断开不会停止新实例。记录仅为回调数、最大时间间隔、相对 yaw/pitch 变化范围和结束原因，不输出原始角度列表、硬件地址或网络数据。可先保持中立，再缓慢转头及点头，最后一次主动断开对照；实际动作与物理归属须由操作者确认。未观察到数据时保留真实失败原因。

Windows 本地已确认 plist 格式、14.0 最低版本、构建脚本 LF 和 shell 语法；Swift 编译器及 CoreMotion 框架不可用，尚未编译、签名、启动或取得真实耳机数据。充电盒姿态以及 Windows 耳机姿态仍无已证实的数据接口。

## 跨平台合成回放

[姿态意图离线交互预览](../../reference/design/motion-intent-preview.html) 可直接下载并本地打开。用真实 Python 意图算法重放两组合成轨迹，验证按住开关、释放、回中立、无回调退出及倾斜只触发一次导航，不调用 CoreMotion、不注入输入。Mac Swift 编译与实际耳机、充电盒、Windows 姿态源仍待确认。
