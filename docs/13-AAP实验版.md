# AAP 控制实验版

现状：独立实验室开发 1.10.0-beta.8，尚无兼容硬件通道、未部署 beta.8，AAP 真机未验收 ｜ 负责人：项目维护者 ｜ 最后更新时间：2026-12-02
> 读这份文档的时机：动 `beta/`、评估降噪控制可行性之前。2026-11-25 的调研定论在文末「Winsock L2CAP 定论」一节。

## 目标与边界

### USB/IP 内嵌打包实验

`scripts/bundle-usbip-experiment.py` 可把 [usbip-win2 0.9.8.1 x64 官方原包](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) 与 [BSD 2-Clause 许可原文](https://raw.githubusercontent.com/vadimgrn/usbip-win2/v.0.9.8.1/LICENSE.txt) 内嵌到已构建的小助手 EXE。构建接收这两份本地输入，固定核对 SHA-256，写入资源后再读回核对，并生成独立回执和随包许可文件。

```powershell
python -I scripts/bundle-usbip-experiment.py --build-dir <带构建清单的目录> --installer <官方x64原包> --license <许可原文> --output-dir <尚未创建的输出目录>
```

本地候选可把同次开发构建的 x64 工作进程一并内置。用 .NET 8 SDK 发布，然后把发布所用 `Microsoft.NETCore.App.Runtime.win-x64` 包中的 `LICENSE.TXT` 和 `THIRD-PARTY-NOTICES.TXT` 原样复制进输出目录，文件名分别用 `dotnet-LICENSE.txt`、`dotnet-THIRD-PARTY-NOTICES.txt`。实际包版本可在 `advanced/DriverTool/obj/project.assets.json` 的 `downloadDependencies` 中核对。

```powershell
dotnet publish advanced/DriverTool -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o <工作进程输出目录>
scripts/build-deploy.ps1 -UsbIpInstaller <官方x64原包> -UsbIpLicense <许可原文> -RadioWorkerDirectory <工作进程输出目录>
```

工作进程与 .NET 许可原文会读回核对哈希。`Export-UsbIpRadioWorker` 可从受信任的候选 EXE 提取并校验，要求目标目录已经存在，且其中没有同名文件。提取器只写文件。后续的提权启动器必须使用管理员保护的目录，并将 .NET 的原生库解包目录放在同一信任边界内。

实验产物名为 `AirPodsBuddy-USBIP-experiment.exe`，用于确认单文件能携带驱动包。1.9.58 基础 EXE 为 8.6 MiB，内嵌后为 33.5 MiB。1.9.61 已接通高级页的内置驱动安装入口，安装后按服务存在性核对。适配器接管与回退、AAP 模式读回及高音质音频服务仍需实现并验收。

历史 2026-10-19 beta.1 设计背景：用户提出 Pro 3、多应用麦克风争用、希望支持入耳检测和通透 / 降噪控制。本增量只建立独立 AAP 控制实验室，不改主程序连接 / 切麦后端，不把经典蓝牙 HFP 音质限制与 AAP 控制混为一谈。主程序 APP_VERSION 保留 1.9.23 候选；Beta 自有 csproj 版本 1.10.0-beta.1，独立 exe 与配置目录。

结构：`beta/AirPodsBuddy.Beta/Protocol.cs` 纯协议；`Session.cs` 可注入 IChannel 的会话；`Driver.cs` SetupAPI 只读枚举与异步句柄；`Program.cs` WinForms 与诊断；`beta/tests` 无 NuGet 测试控制台。遵守根 SKILL / AGENTS 的发布、桌面测试和配对红线。

## 协议与来源

1. [librepods AAP Definitions](https://github.com/kavishdevar/librepods/blob/main/docs/AAP%20Definitions.md)：公开抓包协议事实。文档样本为 Pro 2 USB-C / FW 7A305；**不是 Pro 3 验证**。
2. [MagicAAP 官方帮助](https://help.magicpods.app/fun-magicaap/)：Windows 高级功能依赖额外内核驱动。实验包不含、不安装该驱动，不自动改变系统设置。
3. [AirPodsWindows MagicAAPClient](https://github.com/YimingZhanshen/AirPodsWindows/tree/main/Source/Core)：兼容性 ABI 线索，不作为真机成功证明。该实现列出的首选 GUID 存在混淆，**未直接采用**。
4. 官方 `https://magicpods.app/utils/magicaap.zip` 仅在内存中检查 INF 和 GUID 引用，未安装或运行。ZIP SHA256 应与验证目录收据及官方说明核对。INF 中 `74ec2172-0bad-4d01-8f77-997b2be0722a` 是 BTHENUM 服务 UUID；官方 sys 中实际 WDF 注册引用 `9eec98bb-3c54-45d4-a843-7900c4635e08`（偏移 12080，注册调用引用）才用于当前 SetupAPI 枚举。该版本 ABI 的读写及 Pro 3 兼容仍待真机验证。

没有复制第三方实现代码或捆绑驱动；根据协议事实独立编写。第三方参考项目有 GPL 许可，后续若引入实现代码必须先评估许可，不将“公开可见”当作任意再许可。

消息：L2CAP PSM 0x1001（由已有驱动负责传输），16 字节 handshake，10 字节 subscribe。噪声控制 / 上报为 **11 字节** `04 00 04 00 09 00 0D <1..4> 00 00 00`，不是旧 noise_mode.ps1 的 12 字节；旧托盘原型本次未改、未宣称能用。入耳消息 8 字节，主副各 00 入耳 / 01 未入耳 / 02 在盒内；主副不等于左右，主耳角色会变化。H2 能力包仅用户勾选时发送，行为影响需要实测。

解析器按驱动 ReadFile 返回的 SDU / 包批次处理，有界 4096 字节。支持连续的已知入耳、模式及有界电池记录；未知包、不完整包、非法结构不产生状态，也不从未知 payload 中扫描“伪状态”。**跨两次 ReadFile 拆包不重组**，当前假设驱动保留 SDU 边界；必须在真机确认。若兼容驱动分片，先补有长度定义的 framing，不靠盲扫敏感 metadata。

## 会话与成功语义

用户明确选目标才 CreateFile，重新枚举拒绝已消失的路径。只使用读写及 overlapped 标志，不获取音频设备、不播放、不采集麦克风。握手 / 订阅写入限时 4 秒；单接收循环；模式命令串行。模式完成写入之后才布置等待槽，因此写前缓存匹配报告不能通过；响应极快可能保守地被漏判成超时，不反向假报成功。协议没有事务 ID，匹配表示“观察到目标状态”而非本次命令 ACK。

回读不一致单独显示；超时 / 失败关闭会话并取消未完成 IO，不自动重试。关闭或 EOF 清状态、清等待槽，旧 session 事件不更新新 UI。入耳只观察、不接媒体键；无报文不自动认定摘耳或断开。UI 显示每类上报年龄，不把旧值冒充实时。

型号只按 OS 名称推测并保留来源，默认无硬件认证；手动覆盖可纠正名称。未知型号不开放模式，H2 自适应另外要求用户显式勾选。策略表只是试验门控，不能把用户填写型号当硬件证明。

## 真机矩阵（均待执行）

| 项目 | 输入 / 操作 | 通过依据 |
|---|---|---|
| Pro 3 识别 | 普通名、自定义名、手动改回 | 不误认硬件认证；每设备覆盖隔离 |
| 控制通道 | 已有兼容驱动 + 明确目标 | 打开 / 订阅成功，实际收到报告，音频未中断 |
| 入耳 | 双入耳→单取下→双取下→入盒，各重复5轮 | 设备报告与实际一致，记录主副变化；不冒认左右 |
| ANC / 通透 / 关闭 | 各5轮，软件→耳柄→软件 | 新回读一致 + 人工实听；失败原样保留 |
| H2 自适应 | 显式启用，重复5轮 | Pro 3 上报与实听，确认能力包副作用 |
| 自适应强度 | 在设备上报 Adaptive 后应用 0、50、100，再切到非 Adaptive；记录型号和固件 | 各档位有新的同值设备回读并核对听感；退出 Adaptive 后滑杆禁用；写入成功、旧值回显或无回读不得判通过 |
| 争用与清理 | 其他控制软件 / 拔除耳机 / 超时 / 退出中操作 | 提示准确、无假成功、无句柄遗留、无自动重连 |
| 原反馈回归 | 微信语音 + 第二音频应用 | Beta 开关前后比较；正常音乐、麦克风、结束后恢复分别实听 |

本机只读探测目前0接口，未进入硬件执行项。下一步是验证可用的 Windows AAP 后端，再用 Pro 3 实测矩阵；不通过关闭系统保护或替换正式版来“凑成功”。面向粉丝公开 Beta 前需版本发布授权、驱动安装体验方案和真实设备回执。首版没有自动摘耳暂停 / 入耳续播，后续需精确媒体会话、去抖及用户操作优先策略，不发送全局媒体键抢控制。

## 复用交接提示

```text
从根 SKILL.md、AGENTS.md 和 docs/13-AAP实验版.md 接手 beta/。
保持正式版与 Beta 隔离；先重跑 beta/tests 与 tests/run_suite.py。
先取得真实兼容 AAP 接口、Pro 3 通道/入耳/模式报告，再执行本页真机矩阵。
保留失败、超时、回读不一致；不要将离线测试、WriteFile 成功或型号手选当硬件通过。
不自动装驱动、改系统保护、配对、整机蓝牙或音频路由；发布需针对版本另行确认。
```


## 2026-11-25 beta.2

- Apple 官方确认自适应环境声滑杆；公开协议事实支持属性 0x2E 值 0–100，仅 Adaptive 生效。独立实现范围校验、严格 11 字节报告、与模式报告区分、单会话串行、写后新回读、回读不一致与超时关闭；无已观察 Adaptive 不发命令。UI 仅在已打开通道、明确支持策略型号、H2 实验启用及实际 Adaptive 上报后开放滑杆；更改滑杆只更新草稿，点击应用才发送。
- .NET SDK 8.0.428 从微软官方元数据下载并校验 SHA512；beta/tests **3115 项**通过，独立自包含发布，本机实际 exe 版本 1.10.0-beta.2，SHA256 d86185096f93937d02be41b9f37e2f3286d907d2203a8ec986dee8cb0255a8f4。只读 probe interfaces=0/opened=false/settingsChanged=false；UI smoke 无硬件打开，模式和滑杆全部禁用。主程序托盘高级入口实际启动该安装，未自动打开控制通道。
- 当前只有一个常用 USB 适配器；所有者明确选择先完成安全实验室及功能验证，保留高级硬件路线。不开启 Test Mode、不关闭系统保护，不接管适配器。旧未验证 Winsock 原型不再内嵌或从主程序调用。独立 AAP 真机、实际降噪/通透/自适应强度及高音质麦仍未通过；见[竞品对标](14-竞品对标与高级能力路线.md)。
- 接管复核从主程序配置的本机安装路径运行 `--probe`：退出码 0，版本和 EXE SHA256 与上述回执一致，仍为 0 接口，未打开设备或更改设置。这排除了“旧回执未反映已经可用的本机控制接口”，不代表耳机本身不支持对应能力。

## 2026-11-25 晚：Winsock L2CAP 定论

完整证据与来源在 [14 · 第 2 节](14-竞品对标与高级能力路线.md)。

- `tools/noise_mode.ps1` 那条 Winsock 原型从原理上走不通：微软蓝牙栈的用户态 Winsock 只支持 `BTHPROTO_RFCOMM`，L2CAP 只能由内核 profile 驱动通过 BRB 提交。实测现象是 `socket()` 成功、`connect()` 报 `WSAENETDOWN (10050)`，与适配器品牌无关，Windows 11 24H2 也一样。[官方文档] [issue 用户报告]
- 本机补测（2026-11-25 晚，只读、未向耳机寻呼）：32 位和 64 位进程里 `socket(AF_BTH, SOCK_STREAM, BTHPROTO_L2CAP)` 与 `BTHPROTO_RFCOMM` 都返回 `WSAEAFNOSUPPORT (10047)`，而 `netsh winsock show catalog` 里列着 `MSAFD L2CAP [Bluetooth]` 和 `MSAFD RfComm [Bluetooth]`，蓝牙适配器在线且可连接。也就是说这台机器上用户态蓝牙套接字整体不可用，调研里建议的「WinSock 探测」在本机用不了。原因未查，可能与通用适配器的微软通用驱动有关。[推测]
- 因此本机「0 个 AAP 接口」不是这台机器的特殊情况：不装内核驱动，任何 Windows 机器都是 0 个。换适配器、换厂商驱动、改注册表、换 Windows 版本都没有用。
- 所有做成的竞品都靠内核驱动：MagicAAP、NTPodsAAP、SoundStage 是 KMDF profile 驱动（测试签名，需 Test Mode）；WPods 靠 WinUSB 接管适配器加 usbip-win2。
- MagicAAP 官方驱动未签名；社区签名版自 2026 年 4 月安全更新后默认不被信任。本项目不引导用户去关驱动策略或开 Test Mode。
- 实验包保持现状：没有可信、已签名的控制通道就不发任何命令，界面如实说明原因。`beta/` 里已独立实现的协议编解码、会话串行、回读与超时逻辑是将来接上签名驱动后可以直接复用的部分。
- 唯一可以考虑的无前提增强：用户已经自己装好并正常运行 MagicAAP 时复用它的设备接口。接口无文档、通道独占，只能做成默认关闭的实验性选项，并且不随包分发该驱动。

## 1.10.0-beta.3 视觉与能力边界

双栏独立工具自绘主题控制，先展示已实现的是 AAP 协议编码、会话状态机与已有兼容驱动接口适配；本机仍无兼容驱动，不能真正控制降噪、通透或自适应。首屏说明正规微软签名涉及企业主体、EV 证书及审核，不降低系统保护、不安装驱动。协议与会话代码未改，3115 项离线通过，真实本机只读探测 0 接口、所有控制禁用，隐藏窗口布局校验通过。已独立安装，beta.2 EXE 备份保留。


## 2026-11-30 · beta.4

命令截止时间覆盖排队，尚未发送的通透请求超时不关闭前一命令的通道。3129 项离线测试通过（原 3127）；真机控制不变，未验证。研究记录：[高级研究](../reference/maintenance/maintenance-20261130-advanced-study.md)。

## 2026-11-30 · 入耳状态 beta.5

会话 `ReadEarState` 返回通道状态、最近有效主副耳上报及真实接收时间；仅通道打开不等于佩戴状态已知，非法报文不能刷新状态，通道关闭即无法通过快照读到旧值。界面使用该时间而不是 UI 排队到达时间，明确主副耳不是左右。状态不自动触发媒体，未实现真实佩戴识别。实验室版本标题和 probe/smoke 回执来自程序集版本，纠正此前写死 beta.3。当前 SDK 编译无警告错误、Beta 3135 项离线通过；真实 `--probe` 返回 beta.5、接口 0、未打开通道或更改设置。本机无法完成实机佩戴矩阵，未发布。

## 2026-12-02 · 三组件电量与自适应周期 beta.6

- 依据 [公开 AAP 电量字段](https://github.com/librepods-org/librepods/blob/main/docs/AAP%20Definitions.md#battery) 独立编写解析器。公开文档的示例说明中左右文字与组件表存在互换，采用组件表枚举（02 右、04 左、08 盒），真机逐耳对照仍必需。最多三个五字节组件，校验结构及重复 ID，合法状态下 0–100 为电量；断开、未知、越界一律无百分比，未出现在最新报告的组件保持未知，不沿用上一报告。
- 会话返回报告与实际接收时刻，关闭后清空；UI 以最近上报时间显示电量和模式。自适应强度操作期间若已离开该模式，则无论后来是否返回都视为未确认并关闭有歧义的会话。迟到强度不会重新填充非 Adaptive 状态。
- 离线回放覆盖完整、缺项、断开、零电量、非法结构、连续报告、关闭、模式反转和延迟写入；新增真实 WinForms 隐藏窗口测试 `dotnet run --project beta/ui-tests -c Release`，覆盖全部组件有值、部件缺项、强度清除，以及有内容时的几何边界。3176 项协议/会话和 7 项界面回放通过，独立 UI smoke 通过（接口 0）；编译候选未安装或公开。
- 真机矩阵补充：对支持型号逐一开盒、取出左耳、取出右耳、单耳入盒、双耳入盒后关闭盒盖，分别与手机显示交叉核对三项百分比、部件缺失与最近上报时间。记录型号/固件、顺序、有效/未知变化，重连后确认旧会话数值清空。

## 2026-12-02 · 1.9.78 主程序观测接入

本机控制管道新增只读 `status extended`，会话在同一锁中返回模式、强度、电量、主副耳和报告时刻，日期采用 Unix 秒；旧 `status` 保持原格式。旧工作进程明确返回 invalid-command 时宿主退回原查询。AHK 只接受固定字段及范围，原生菜单从有效报告更新，WebView 的 `radiosessioninfo` 仅对匹配的精确目标返回该会话观测；控制菜单请求也校验目标。结束及关闭会话撤销观测；不记录原始报文、设备地址或电量数据到日志。250 项传输和真实本机管道测试含数据回放；未实际接管蓝牙或连接耳机。

## 2026-12-02 · beta.7

共享 AAP 会话补齐采集 START 早到帧、失败写入、排队隔离及后续音频间隔测试。独立高级耳机麦诊断增加解码输出中断和 EOF 检测，详见 [docs/11](11-通话音频与麦克风.md)。3183 项协议/会话、7 项 WinForms 回放及 251 项传输通过。1.9.78 候选未重打；真实控制通道和耳机麦仍待验。

## 2026-12-02 · 1.9.79 兼容驱动前置检查

选定耳机的精确 PnP 父链映射到健康物理 BTHUSB 后，使用 Windows SetupAPI 的兼容驱动列表（SPDIT_COMPATDRIVER），限制到系统自带 winusb.inf，要求唯一通用 WINUSB 节；检查前后原始驱动快照一致。无匹配返回 NoCompatibleWinUsb，查询异常或不唯一返回 WinUsbCompatibilityUnavailable，两者在桌面会话选择阶段结束且不进入接管。事务开始前及真正绑定前重新核对，恢复原驱动不依赖 WinUSB 匹配。没有修改类、安装驱动或降低系统保护的诊断操作。

本机只读实测唯一 AirPods 与唯一 USB 蓝牙适配器，返回 NoCompatibleWinUsb，前后 BTHUSB 已启动、问题码 0、驱动快照一致。依据 [微软 WinUSB 设备匹配说明](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/automatic-installation-of-winusb) 和 [兼容驱动列表 API](https://learn.microsoft.com/en-us/windows/win32/api/setupapi/nf-setupapi-setupdibuilddriverinfolist)。此前 Ready 仅代表父链和 BTHUSB 健康，新版 Ready 还要求已确认当前原样驱动的兼容匹配，真实接管、耳机控制和双工仍待验。

## 2026-12-02 · beta.8 与 1.9.82 控制接口关闭生命周期

- 原实现若底层接口关闭抛错，读循环结束通知未到达，所有者可能继续等待；合成接口 EOF 后注入 IOException，在修复前等待超时（已复现）。
- 读循环、调用者主动退出及命令超时共用同一关闭任务，真实关闭未返回时两位调用者都等待；失败仍通知一次结束、清空显示并显式保留关闭异常，不把通道结束当蓝牙驱动恢复。
- 实验室手动断开进入忙状态、完成后解锁；关闭未确认时清除观测并显示结果，不在同一次连接操作中打开另一个会话。无兼容接口时仍不得发送任何硬件命令。
- 3188 项协议/会话与 8 项合成真实 WinForms 窗口回放通过。Windows 主程序 1.9.82 候选复用同一会话层，未安装或发版，尚无实际硬件关闭失败、模式切换或双工听音证据。
