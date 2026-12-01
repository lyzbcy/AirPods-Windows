# 独立 BLE 公开广播探针（未接入正式版）

此项目只使用 Windows 文档化 WinRT API；不复制第三方实现、不打开 GATT、不解密、不索取密钥、不更改配对、驱动或音频。仅显式执行 `--probe` 时开启一次 8 秒被动观察，首先通过 Windows 已配对经典蓝牙 AssociationEndpoint 确认指定地址。仅完全相同的 Public 广播地址进入汇总，其他地址、随机地址、匿名地址和未知类型在读取广播载荷前即放弃；不打印、存储或上传任何设备标识、原始广播或不相关设备信息。地址比较是一个保守的归属条件，不是密码学认证。

使用 .NET 8 SDK 运行 `dotnet run --project advanced/BleObservation -c Release -- --self-test`，9 项合成地址校验。真实使用必须在本机显式选择已授权设备，把该设备的 12 位十六进制地址传入进程级 `AIRPODS_BUDDY_TARGET` 环境变量，然后运行 `--probe` 或 `--paired-check`。后者仅查询已配对端点，使用 Windows `System.Devices.Aep.ContainerId` 检查是否存在同一容器的唯一已配对 BLE 端点，不开启广播 watcher，也不尝试随机地址解析。

输出只有状态和汇总计数。即使观察到公开地址的厂商数据，也不代表电量、左右/盒归属或入耳状态已经确认；电量/佩戴字段保持未知，直到公开且有归属证据的字段实际验证。本机 2026-11-30 实测 8 秒 watcher 状态 Started，匹配 0；Windows 已配对关联检查找到经典目标和容器，但 0 个同容器已配对 BLE 端点。此结论仅针对当前测试时段/设备，不能证明固件没有任何广播。

依据：[Microsoft BLE 广播](https://learn.microsoft.com/en-us/windows/uwp/devices-sensors/ble-beacon)、[Windows AssociationEndpoint 属性](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/device-information-properties)。WinPods GPL-3.0 README 的免驱动功能声明仅作待验证竞品线索，不复制或移植代码。
