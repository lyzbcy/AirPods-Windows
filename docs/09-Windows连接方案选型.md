# 09 · Windows 优先：蓝牙连接方案选型

现状：稳定；KS + HFP 引导已有本机成功证据，1.9.41 严格复测两轮通过、第 3 轮失败 ｜ 负责人：项目维护者 ｜ 最后更新时间：2026-11-27
> 读这份文档的时机：连不上、要改连接策略、要判断「请求成功但没连上」时。
>
> 2026-11-25：系统原生及 KS 对照、单次用户授权蓝牙关开、同目标双端点试验详见 [维护记录](../reference/maintenance/maintenance-20261125.md)。恢复后重连仍失败或波动；不确认驱动根因。

## 1.9.74 精确配对节点历史记录

本机读只读 PnP：6 个配对地址各有 Present=true 和 Present=false 两条记录，旧规则全部拒绝。保留精确地址约束，在多条记录且每条 Present 均为布尔值、一条明确存在时，只读取该节点的 ContainerId；其他多匹配继续拒绝。实际读回 6/6 与存在节点容器一致，回滚旧模块 0/6。四项新离线夹具覆盖唯一存在、两存在、两不存在、未知。真实连接与听音尚未验收。

## 1.9.52 显式重新连接

已连接设备详情提供「重新连接」，包括 `ready` 状态：Windows 的已连接与静默播放预检不能证明无线链路实际有声。用户点击后仅对该目标执行既有断开请求；链路读回为 0 且 worker 给出的精确音频端点均非 ACTIVE 后才提交原有连接流程。请求失败、未知或断开期限耗尽即停止，不重置无线电、不清配对。

`StartReconnect` 记录 intent；`DownVerifyTick` 在确认断开后排队 `ContinueReconnect`，保持 down_pending 并省略中间 linkdown 成功事件。延续同时核对设备代次、actionEpoch、intent 和断开凭据；任一新操作撤销旧 intent，重复点击返回 busy。新连接仍走既有播放预检、通话保护和路由核实。progress 保留 connect/disconnect 协议，增加可选 reconnecting 标记供主页面显示意图，未增加被动重连。

离线故障注入覆盖先断后连、端点仍活动、未断开、重复点击、新目标操作撤销和旧回调；真实无头页面检查 ready 时按钮可点、RPC 精确目标和操作中隐藏。当前候选未真机复现离开范围后的无声，也没有用户听音恢复证明。

## 调研佐证（2026-11-25 晚）

同类实现的对照、证据排序和连不上时的自救清单在 [14 · 第 4、5 节](14-竞品对标与高级能力路线.md)。与本页直接相关的三条：

- 本项目发的是 `KSPROPERTY_TYPE_GET`（`Flags=1`），与微软文档和 ToothTray 一致；请求成功只代表驱动尝试过，链路和端点必须另行读回。
- HFP 在前不是我们独有：上游先启用 HFP 再启用 AudioSink，ToothTray 把属性发给容器内所有过滤器，btcom 的社区答案也是 `-s111e` 在 `-s110b` 之前。
- 不加 WinRT / RFCOMM 兜底：它只能到「已连接」而没有音频端点，释放套接字即断，还需要用户同意提示。

KS 后端自 v1.9.20 接入；用户已明确接受披露连接问题后发正式版，验收事实不随发布政策改变。

## 结论

### P0 音频真相与候选边界（2026-09-27，优先于历史段落）

此前旧安装版在 `link=1`、目标 render ACTIVE、三个默认输出角色均指向 AirPods 时，用户确认默认输出清晰提示音「完全没听到」；Windows 原生「测试」答复「完全没听到／系统报错」，后者不能用于判定具体错误码。独立 C# Core Audio 探针对该 AirPods 端点自己返回的 mix format 调用 `IsFormatSupported(shared)` 得 `0x88890008`，Realtek 对照得 `0x00000000`（`verification/2026-09-27-coreaudio-readonly/RESULT.txt`）。这与用户无声一致，但不足以断言驱动、缓存或蓝牙栈根因。

**候选工作树已实现**在切用户默认输出之前，对精确目标 render 做无声 `GetMixFormat → IsFormatSupported → Initialize(shared)`；阴性保持现有默认输出、不标 `ready`/`audiook`、不补 KS 请求，反馈 `playback_unavailable`/`playback_unverified`。阳性只证明当前无声预检，没有播放或听音证明。离线 `OFFLINE_PASS assertions=337 suites=20`、AHK build-only 编译通过；新候选 15:11 已部署、15:12 启动检查通过，但尚未完成用户听音。正式 Release v1.9.20 仍是草稿；main/tag 与 GitHub 草稿资产属旧候选；本地新 ZIP 与新安装 exe 一致，仍须更新远端资产、复验与重新绑定哈希，不能按旧资产发版。本节不声称修复 Windows 端点根因或 AirPods 5 真机兼容。

2026-09-27 发布政策：可在最终安装版听音、反馈入口、离线/CI、发布包一致性独立验证后，以明确的“已知问题”正式发布，不再把五轮失败伪装为通过。用户手动恢复依次检查默认播放、电脑蓝牙关开、仅目标耳机遗忘重配、重启；程序不自动执行全局恢复。AirPods 5 仅有口头反馈，Apple 规格未注明 LE Audio，现有 Classic 枚举/KS 端点方案不能推出 LE-only 兼容或失败根因。

第一优先级是 Windows 用户稳定、可预期、少打扰的体验，而非自研代码量或测试次数。复用已有方案必须看源码、API 语义和已知问题。**v1.9.20 已采用音频驱动 KS 单次连接/断开请求，替代日常路径中反复启停蓝牙服务；硬件稳定性按下方真实结果单独验收。**

当前 1.9.19 保留已通过的默认设备读回、后台截止、回滚、界面刷新等修复。当前重连不稳定仍为 P0；不把单次有声、96 项回归或 GitHub 项目自述当作连续重连通过。

## 2026-09-27 候选复核（最新）

连接策略现在分别读取精确目标蓝牙链路的已连/未连/未知态；仅在链路已连时把 ACTIVE 端点视为无需重连。链路未知不补发 KS，也不作为已断开。录音迁移只由用户明确关麦→开麦触发：若目标 HFP 录音端点缺失，可对精确设备一次性启用 HFP 服务，随后等待端点并核实录音默认角色；日常连接/断开仍不执行驱动安装或移除。此接口会安装对应设备驱动，见[微软 BluetoothSetServiceState 文档](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothsetservicestate)。

离线 211 项/14 套通过；用户授权的一次迁移使 AirPods 麦克风可打开，发声测得峰值 -17.887286 dB；随后默认播放测试音用户确认从 AirPods 发声。Windows 默认输入三角色和常驻设置已恢复，HFP 驱动保留。严格五轮第 1 轮断开超时，之后链路才断；用户随后说明先前没戴、现已戴好，因此该断开不可单独归因。戴好后的连接两次 KS 接受仍 link=0、render/capture=UNPLUGGED；KS 接受只代表驱动尝试，不代表已连接，见[微软 KS reconnect 文档](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect)。已请求 Windows 设置原生连接对照也失败；根因仍未定位，P0 不归因、不发 Release。完整证据见 `verification/2026-09-26-final/VERIFICATION.txt`。

## 2026-09-27 原生蓝牙开关恢复后的对照

用户同意重建目标配对后，Windows 添加仍报设备无响应；用户手动关开电脑蓝牙再添加成功。该恢复动作由用户在 Windows 执行，不属于应用 KS 日常连接流程，也不应在应用内自动化。当前 ASUS/Realtek 适配器驱动与 ASUS 官方推荐的 18.4017.2411.1801 相同，不能把同版重装当作已验证修复。配对恢复后严格五轮前两轮全过，第3轮重连 KS 请求被驱动接受、链路已连，但播放端点/路由到核实期限仍未就绪，`audio_failed`/exit5；稍后只读状态为ACTIVE与三个默认输出角色一致。默认路径提示音用户确认从 AirPods 听到，证明目前可播放，不证明五轮稳定。P0仍待解释蓝牙栈与音频端点迟到就绪的关系，Release 门槛未过。

## 2026-09-27 后续取证与保守修正

一轮有界复现再次出现 KS 被接受、短暂 link=1 但播放未就绪、最终 `audio_failed`，稍后 link=0。采样器有64.425秒空窗，现有单线程观测不能说明空窗内顺序；尝试的HCI ETW未产生可用链路事件。新增独立进程心跳供下轮区分观测器暂停与整机停顿。用户体验上，隐藏窗口的状态监测现在可在 Windows 自行恢复**当前操作**的精确ACTIVE播放端点且三个默认输出角色均指向目标时，将 `audio_failed` 收敛到 `ready`，而不补发KS、不覆盖用户后来选择的输出。此项只是避免陈旧失败状态，未提高物理连接稳定性；五轮与Release门槛不变。

## 2026-09-27 单请求五轮对照：首轮断开失败

用户确认耳机戴好、附近其他设备蓝牙关闭后，隔离诊断 `--single-request --cycles 5 --dwell 15` 先读到目标链路 1、播放端点 ACTIVE、三个默认输出角色均指向耳机。第 1 轮**断开**向同一目标 render/capture 提交两条 KS 请求，两个 HRESULT 均为 `0x00000000`；约 39.48 秒后应用读到链路仍为 1，操作 exit5。`RESULT render=` 是清空的操作字段，不是端点状态；失败点没有同步端点快照。脚本按首错停止，未执行任何重连。因此这次不能验证“取消第二次连接请求”的稳定性，更不能凭前一次单轮成功发布。原始输出：`verification/2026-09-27-single5-console.txt` 与 `verification/2026-09-27-single5/`。延长等待期限不会把这次已观测到的断开失败改写为用户可接受的成功；应把请求耗时、后续链路、端点与音频会话一并取证，再考虑新的有界方案。

后续常驻旧安装版日志从 01:49 起另有链路反复变化，01:53 收到两条 `disconnect` RPC 并执行旧服务后端；01:54 的链路 0、端点非 ACTIVE 不能反算为 01:39 单请求测试通过，也不能把这些 RPC 的发起者归给测试。发布前的五轮必须走未改写的生产候选路径；`--single-request` 只能验证重试假设，不能充当 Release 回执。

独立代码审查另指出：原 KS 预检记录 `FilterId`，发送时却重新查端点拓扑并取首个可激活 `IKsControl`，未核对是否仍为预检的 filter。现已把预检 `FilterId` 传到发送路径；拓扑变化、身份缺失时，在能力查询和断开/重连属性调用前返回失败，故障注入验证不向变化后的 filter 发请求。此改动是防止误打到其他驱动的 fail-closed 加固，**不是本次物理断开失败的已证根因，也没有新增真机通过轮次**。下一次有界测试的失败点会另存只读链路、精确端点及音频会话快照；会话 Active 只能作为音频流代理证据，不能等同 KS pin/链路原因。[Windows 音频会话状态语义](https://learn.microsoft.com/en-us/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol-getstate)。

微软说明 KS 断开请求成功只代表驱动尝试，且 HFP 的底层 REQUESTDISCONNECT 是异步完成；本机请求成功不能替代链路读回。[KS 断开属性](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-disconnect)、[HFP 连接机制](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/hfp-device-connection)。按设备的 `IOCTL_BTH_DISCONNECT_DEVICE` 面向 profile driver，可能切断该设备全部 profile，且没有对应的公开用户态音频重连保证；不把它偷换为日常自动补救。[蓝牙驱动栈](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/using-the-bluetooth-driver-stack)。

## 1. 关键事实：现在操作的不是单纯连接开关

微软明确说明 `BluetoothSetServiceState` 启用服务会安装对应驱动，禁用服务会移除对应驱动；`E_INVALIDARG` 可以表示目标服务已经处于请求状态，而 `ERROR_INVALID_PARAMETER` 表示标志参数无效，两者文档语义不同。

旧 v1.9.19 `scripts/background-worker.ps1` 70–95 行的通用重试把两种错误放在同一分支，并通过相反状态再重试；连接前还先关闭 HFP/A2DP。上游 AHK 也沿用服务切换。这能解释该路线为什么涉及比“连接”更多的系统状态变化，**但不是本机掉线根因已被证明**。

来源：[Microsoft BluetoothSetServiceState](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothsetservicestate)。

## 2. 已核对的开源实现

| 项目 / 固定提交 | 源码位置及做法 | 采纳与保留意见 |
|---|---|---|
| ToothTray / `0d1a7eef82b4c9e69ed6b931ec07e6c760703434` | `BluetoothAudioDevices.cpp` 22–29、39、77–124、136–147：ContainerId 分组；枚举音频端点；沿 DeviceTopology 找 IKsControl；发 KS 请求 | 主要参考连接机制和物理设备分组；该版本只枚举 eRender，不能原样当完整断开方案 |
| BTAudioSysTrayTool / `5d423cfb16c3a59011f52c2ad7b3833c1708e622` | `BluetoothManager.cs` 71–96、117–148、160–208：BASICSUPPORT 探测；端点拓扑；单次 KS 请求 | 参考能力探测和COM资源释放；其62行按清理后的名字合并设备，不适合直接用于同名多耳机 |
| BluetoothDeviceConnector / `907d0ac428600a30f3e450a1fa3c1b78ae048030` | `bluetooth_device_connector.ahk` 159 行依然调用 BluetoothSetServiceState；`audio_endpoint_router.cpp` 使用 ACTIVE 端点与默认输出切换 | 已有默认输出能力继续复用；仅升级这个上游不会自动获得不同的连接机制 |

固定源码链接：
- [ToothTray C++](https://github.com/m2jean/ToothTray/blob/0d1a7eef82b4c9e69ed6b931ec07e6c760703434/ToothTray/BluetoothAudioDevices.cpp)
- [BTAudioSysTrayTool C#](https://github.com/jeremyleff/BTAudioSysTrayTool/blob/5d423cfb16c3a59011f52c2ad7b3833c1708e622/BluetoothManager.cs)
- [上游 AHK](https://github.com/ChromuSx/BluetoothDeviceConnector/blob/907d0ac428600a30f3e450a1fa3c1b78ae048030/bluetooth_device_connector.ahk)

ToothTray 的 [issue #10](https://github.com/m2jean/ToothTray/issues/10) 报告过断开播放后麦克风仍连接。它提示实现必须覆盖同一物理设备的播放/录音端点，而非只照抄单个 render 的处理。BTAudio 项目作者记录过服务切换/RFCOMM 路线失败，这是作者环境观察，不是所有 Windows 驱动的结论。

许可证元数据：ToothTray BSD-2-Clause；BTAudioSysTrayTool、上游 BluetoothDeviceConnector MIT。若后续复制代码，随代码保留原始版权和许可文件；v1.9.20 的 C# 互操作改编保留 MIT 原文与版权，随 THIRD_PARTY_NOTICES.md 内嵌分发；未打包第三方二进制。

## 3. 选定的候选机制及边界

`IMMDevice → IDeviceTopology → 对端连接器/IPart → 驱动拓扑设备 → IKsControl`。

- 先以 `KSPROPERTY_TYPE_BASICSUPPORT` 查询支持情况；实际单次请求为 `KSPROPERTY_TYPE_GET`，值缓冲区为空。
- 连接使用 `KSPROPERTY_ONESHOT_RECONNECT`；断开使用 `KSPROPERTY_ONESHOT_DISCONNECT`。
- 微软同时明确：请求成功仅表示驱动尝试了操作，不等于连接/断开成功。因此现有异步真实状态核实仍应保留。
- 此路径不调用服务安装/移除接口；仍然属于驱动操作，兼容性和实际影响需由隔离候选验证，不能承诺所有 Windows 机器都正常。

官方依据：[连接请求](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect)、[断开请求](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-disconnect)。

## 4. 按 Windows 体验排序的落地步骤

1. **只读探测先行**：绑定 Bluetooth 地址与 ContainerId，枚举 ACTIVE/UNPLUGGED 的目标端点与拓扑；输出能力报告。名称仅显示，不作为唯一身份；不要启用用户手动禁用的端点。
2. **独立候选后端**：沿用现有后台任务/超时架构，接口收地址、动作和明确偏好；每目标只提交有界请求。能力不足或端点缺失时如实给出原因，不偷偷启停服务、无线电、PnP节点或删除配对。
3. **分开处理三件事**：连接目标设备、确认可播放、按用户偏好切默认输出。只有目标 ACTIVE 后才设默认并逐角色读回；设备已就绪时复用现有连接，避免无谓断开重连。
4. **断开完整但不扩大影响**：仅覆盖目标 ContainerId 的实际关联端点，含需要断开的录音端点；不操作其他耳机、蓝牙键鼠或全局服务。保留用户当前麦克风偏好，迁移语义前明确说明。
5. **先离线回归，再集中一次真机验收**：失败/超时/同名设备/不支持KS/半连接/用户变更默认输出先故障注入。然后约定一批真实测试，不在每个猜测后反复要求用户摘戴、关手机蓝牙。
6. **通过再替换、最后才发布**：候选和现安装版分离；记录构建输入与原始备份；通过后才切换。Release 仍走既有用户确认流程。

## 5. 验收门槛

- 正常操作不调用 BluetoothSetServiceState、radio reset、PnP禁用或删配对；不增加管理员弹窗。
- 同名设备、其他耳机、蓝牙键鼠、未授权更改的麦克风/默认角色保持不变。
- 一轮请求结束后 busy 正确释放；界面保持响应并反映真实状态，失效状态及时更新。
- 操作前后记录目标 ContainerId、render/capture端点、请求HRESULT、ACTIVE变化、三角色默认读回、耗时；不上传无关信息。
- 连续5轮连接/断开与应用重启后复连通过；至少一次默认路径听音由用户确认。API成功、CI成功都不单独作为通过标准。
- 候选失败保留原程序和诊断；不为了让单次测试通过而升级到影响整个Windows的恢复动作。

## 6. v1.9.20 实现与实测

已完成：精确地址→ContainerId→端点绑定、能力预检、filter 去重、同目标 render/capture 断开、禁用状态保护、ACTIVE 事务尾部复核、后台任务接入、打包与版权。离线 10 套回归 165 项通过（最终数量以 VERIFICATION.txt 为准）。

真实过程不合并成虚构的通过结果：
- 首次 KS 连接成功：link=1、目标 ACTIVE、三个默认输出角色读回一致。
- 第一批连续测试第 2 轮断开失败：UNPLUGGED 被当作已经断开，requested=0 但 link=1。已修为仍向该目标 filter 发一次断开，修后真实结果 requested=1、link=0。
- 修后重新开始：第 1 轮连接/断开均通过，第 2 轮连接请求已接受，但到核实截止 link=0；停止该批，保留 `five-cycles-verified.json`（文件名不是通过断言）。稍后只读复查仍未连接。
- 同一个 render ID 在本轮测试保持不变；麦克风默认角色与非目标耳机状态保持不变。没有整机重置、PnP 禁用或删除配对。

因此 KS 方案消除了旧服务卸装路径，但五轮稳定性和本候选最终听音尚未闭环。不能用离线通过覆盖硬件失败。证据入口：`verification/2026-09-26-ks/VERIFICATION.txt`。

## 7. 最终候选验收（本段优先于过程记录）

链路/音频共用一次15秒延迟重试、可取消状态和进行中取消后真实断开排队均已实现。最新严格测试第1轮含7秒后复查通过，第2轮在一次音频重试后仍 audio_failed（link=1），exit5。早前15秒间隔的5轮只证明10次瞬时采样通过，其中第3轮开始前已发现上一轮路由失活。

165项离线回归、编译与隔离源副本回滚通过。当前已打包候选，**未替换常驻v1.9.19、未发布Release**。最后只读时端点已恢复ACTIVE和三角色默认值，不据此改写失败或推断根因。后续应对同一时间轴的原生Windows状态/驱动事件/应用状态取证，先解释迟到就绪与失活，不增加全局恢复动作。

## 8. 其他设备蓝牙关闭后的对照

用户确认测试期间暂时关闭附近已配对手机/Mac蓝牙。严格方案要求每轮连接后7秒重新核实链路/ACTIVE/三个默认播放角色，另隔15秒再次只读核实；断开后亦隔15秒核实 link=0 与目标端点UNPLUGGED。第1轮全过，第2轮断开全过，重连经唯一一次延迟KS请求后仍 `link_failed link=0`、exit5，后续轮次停止。由此“只要关闭其他设备蓝牙就稳定”没有成立。本轮没有全局无线电重置、配对删除或驱动卸装。公开发版条件仍不满足。

## 9. 同一时钟的 P0 取证（2026-09-26）

旧严格复测只保存请求次数和最终链路/端点状态，没有每条请求的原始 HRESULT、时间或失败前后连续状态，不能判断是哪一层先变化。候选 `KsBluetooth.cs` 的 `KsTrace` 现在记录 `beforeUtcFiletime,afterUtcFiletime,property,endpointId,HRESULT`（分号分隔多次请求），经 worker 结果进入应用日志；请求异常同样记录 HRESULT 并停止该事务。单次请求策略未变。`python tests/p0_timeline.py --address <12位地址> --seconds 90` 只读采样，同一个 Windows FILETIME 时钟记录链路位、精确播放端点状态、三个默认输出角色，结束时快照目标 PnP 状态和现有 System 蓝牙/音频事件；不存在的事件记0，不启用禁用的通道。显式 `--action connect` 触发一次源码连接；`--action cycle` 执行最多一轮断开→连接，第一步失败则停止。首次3秒只读试跑目标是 link=1、端点 ACTIVE、三个角色一致、目标 PnP OK、System 匹配事件0。紧接的单轮对照在断开步已复现旧窗口假失败：KS 请求 `0x00000000` 于14:56:19.761 UTC返回，端点在14:56:29.098变UNPLUGGED且默认角色回到非耳机，链路在14:56:43.895才down（KS返回后约24.1秒）。旧核实约9秒即报失败；这轮没有执行重连。候选把断开核实延至约30秒，只等待真实链路而不增加请求。连续五轮/听音、麦克风偏好迁移和安装版验收仍是独立的发版前条件。

注意采样盲区：旧窗口复现时两个样本间有17.60秒空窗，因此14:56:29.098只是首次看见UNPLUGGED，不是精确变化时刻。新26次窗口已做一轮真机对照：源码断开和重连均过，重连7秒后路由保持，末态 link=1/目标ACTIVE/三角色目标；但该轮采样存在51.27秒空窗，不能当连续时序证明。候选补了链路未知态及目标端点非ACTIVE核实，采样器补每个读取耗时/最大空窗并传递子操作失败码。181项/12套离线通过，仅一轮真机，不满足五轮、普通听音与micOff迁移门槛。


## 10. 2026-11-25 对照复测

1.9.33 精确目标断开通过；冷重连 KS 两次 HRESULT=0，link=0、render=8，终态失败。Windows 原生一键连接随后约 2 秒恢复 link=1；当日 BTHUSB ID 3 适配器命令超时共 8 次，其中一条在候选超时后 37 秒。此为系统/适配器路径不稳定的强线索，不证明因果或唯一根因。1.9.34 修复终态和外部恢复状态，原生连接后实际播放重试 requested=0、render=1、预检 PASS。冷连接与严格五轮仍不通过。在已恢复声音时不擅自再次断开或重置；后续优先用原生与不同适配器对照。


## 11. 2026-11-25 HFP 引导突破

USB 位置独立变化且同驱动，旧 stereo 路径仍冷连接超时，Windows 原生随后恢复。已知三 exact endpoints（stereo、HFP render、HFP capture）均支持 KS，HFP 两端点同滤波器。用户批准一次 HFP 专项冷链路试验：单次请求后 5 秒 link=1/HFP ACTIVE，10 秒 stereo ACTIVE，至30秒稳定。1.9.36 将同路径限于 AirPods / mic-off / 已确认链路 DOWN / 唯一明确 HFP render+capture 的场景，仅 HFP render 请求；capture ID 仅作会话观察，保持真实 stereo 端点用于输出。mic-on、其它设备或歧义/禁用目标不触发新路径。唯一有界回退保留。1.9.36 实际安装 UI 14:05:22 发起冷连接，14:05:31 hfp-link requested=1，14:05:33 link=1，14:06:00 render=1/capture=1、播放预检通过；所有者听到提示音，三个默认输入角色读回一致。迟到 stereo 在重试等待中变 ACTIVE，因此 1.9.37 将 HFP audio_pending 改为 28.5 秒连续观察；旧路径 13.5 秒不变。后续需独立验收组测延迟、连续五轮及其他型号；不再自行打断使用中的耳机。

## 12. 2026-11-26 · 1.9.41 严格五轮复测

实际安装 1.9.41 源码同源，用户许可断开重连。首测断开成功但系统默认通信麦从目标耳机转移至其他输入，严格检查失败。经授权仅临时变更通信输入角色到原普通默认麦克风，测试结束读回恢复原通信麦。验收工具漏提取 ProbeDeviceRender 与 ReleaseOwnedMicRoute，补齐生产依赖和独立 OwnedCaptureRoute 对象，并加离线闭包断言；实际连接代码未改。

复测基线 link=1/render=1。第 1、2 轮各仅 1 次 KS 连接请求，立即及 15 秒后检查全部通过；第 3 轮断开后立即 link=0/render=8，15 秒后 link=1/render=8，首错停止。常驻安装日志仅观察到链接回升，没有同时间段自身连接 RPC 或 worker 请求记录；不能确定外部触发来源。未生成 gate-pass。独立恢复连接成功，末态三播放角色归目标 ACTIVE，三个输入恢复到测试前原选择；所有者确认恢复后实际正常听音。严格五轮仍失败，不能用恢复结果覆盖。

原始验收证据留在本机 verification，复测 results.json SHA256：C5B616C67700ED40B08A808F9D061F74DB148E309F6FA61B643BBDCA68E6B7C2。见 [本轮维护记录](../reference/maintenance/maintenance-20261126-design.md)。

后续严格验收前只读核实默认输入三角色，若通信角色是目标耳机，应先明确告知断开会触发 Windows 默认回退，经同意后使用独立非目标输入基线，结束恢复；不能把 Windows 角色自然回退直接归因为小助手主动切麦。


## 13. 2026-11-26 · 后续被动观察

真实安装的 1.9.42–1.9.46 日志已看见连接位变化及最后已知操作阶段，其中有界面主动连接后播放预检通过、无需本地请求而出现的断开观察。无用户实听或严格五轮新证据。1.9.49 修正未经过 SetOpState 的阶段时钟，并只对已经成功核实断开的同一操作记录随后链路重新出现的时差、提醒来源未知；不自动重发断开。详见 [诊断](10-诊断日志与隐私.md)，不修改 KS 引导及核实阈值。


### 2026-12-02 · 严格五轮采集与离线复核一致

采集器 `tests/strict_gate.py` 的 inspect 解析要求同一目标链接、唯一精确播放端点、每个默认角色只出现一次，缺失或重复均停止。离线发版预检 `scripts/release-precheck.py` 用该解析器逐项重读原始回执，要求汇总一致且设置关闭自动切麦、未待迁移。只核验已有证据，不发连接命令；真实历史第三周期延迟断开记录仍是失败，正式五轮须所有者在场另行授权执行。
