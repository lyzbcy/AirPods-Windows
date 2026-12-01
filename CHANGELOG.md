## 实验室 1.10.0-beta.7 · 2026-12-02（未发布）

- 修复 START 写入完成前首批耳机音频被丢弃的问题，写失败则不交付缓存。
- 独立麦克风诊断检测开流后有效音频包或 PCM 输出停滞、解码器 EOF，触发原有退出清理路径。
- 3183 项协议/会话、251 项传输、7 项真实窗口合成回放通过；公开 AAC-ELD 样本 8192 个 PCM 样本与直接解码一致，末尾 64 字节残片保留至下帧。仍待硬件双工验证。

## 1.9.78 · 2026-12-02（本地候选，未发布）

- 在高级控制页展示同一 AAP 会话的左耳、右耳、充电盒与主副耳最近上报，原生快捷菜单同步展示；无报告时保持未知。
- 当前页面只打开选中目标的菜单并读取该目标的状态。会话关闭即清空，已有其他目标会话时先结束，不允许重复启动；未收到有效模式报告时禁用模式项。
- 40 套 840 项客户端、250 项传输含本机管道与 AHK 集成测试通过；已制作本地候选 ZIP，实际耳机验证及发布待完成。

## 实验室 1.10.0-beta.6 · 2026-12-02（未发布）

- 独立实验室显示左右耳及盒最近有效 AAP 电量报告，缺项、离线或未知显示未知；断开控制通道后清空。
- 自适应强度采用实际接收时间和当前会话快照，离开 Adaptive 清除旧强度；命令执行期间跨越 Adaptive 周期则结束会话并报告未确认。
- 3176 项协议/会话、7 项真实页面合成回放、240 项传输和 40 套 828 项客户端离线回归通过。未部署，正式 Windows 1.9.77 不变。

## 实验室 1.10.0-beta.5 · 2026-11-30（未发布）

- 新增 PCM 缓冲字节闭合诊断；传输 240 项离线通过。公开 Windows 1.9.77 不变。

## 1.9.77 · 2026-11-30

- 修复未附日志的反馈缺少软件名及版本；默认走独立 HTTPS 反馈服务，服务端持有企业微信密钥，客户端不带密钥。文本、附件分别核对回执，未勾选不采集；长摘要按字节预算限制。发送失败可复制或提交 GitHub，不含联系人与日志。

## 1.9.76 · 2026-11-30

- 合并远端 1.9.73 V4 小精灵：追逐、九帧转身、确认后抓戴、用力摘、确认后松手；保留 1.9.75 连接、音频与独立传输修复。

## 1.9.75 · 2026-11-29

- 移除主程序中的历史 WPods 端点匹配与控制入口，只保留旧偏好迁移读取。
- 麦克风切换必须属于当前操作的显式普通麦选择；重试前若已关闭麦克风，不再请求录音端点。

## 1.9.74 · 2026-11-29

- 精确蓝牙地址出现历史离线节点时，仅接受唯一明确存在的节点；多个存在或存在性未知仍拒绝。
- 移除 WPods 安装通道；高音质耳机麦标记为实验，旧偏好保留系统输入，不自动切到免提。
- 小精灵仅在连接或断开获确认后播放佩戴或摘下动作，等待和失败保留对应姿态。

## 1.9.73 · 2026-11-29

- 区分精确配对设备节点缺失与多匹配，保留拒绝歧义目标的行为，新增两项离线验证。

## 1.9.72 · 2026-11-27

- 右键可见的小精灵时可以打开「降噪与高级控制」。有耳机控制会话时，右键直接打开降噪、通透与自适应菜单。

## 1.9.71 · 2026-11-27

- 高级功能页可在拔插后复查蓝牙驱动。确认原驱动及设备启动状态正常后才清除恢复记录。复查不切换驱动或重置蓝牙。

## 1.9.70 · 2026-11-27

- 结束高级控制后，页面显示工作进程核对过的驱动恢复结果。已有会话会先请求正常退出，等驱动恢复记录处理完和工作进程退出后再重新开放控制入口。

## 1.9.69 · 2026-11-27

- 桌面启动的降噪控制就绪后持续到用户结束、退出应用或控制链路断开。高级功能页提供结束按钮，并等待工作进程退出后才允许再次启动。

## 1.9.68 · 2026-11-27

- 内置工作进程的候选版可从高级功能页为选中的已连接 AirPods 启动降噪控制。当前需以管理员身份运行小助手。驱动待恢复时显示预检结果，通道就绪才显示控制菜单。

## 1.9.67 · 2026-11-27

- 本地 USB/IP 候选包可内置自包含的 x64 驱动工作进程和对应的 .NET 许可证文件。提取前校验工作进程 SHA-256。

## 1.9.66 · 2026-11-27

- 高级功能页可读取本机 USB/IP 驱动及恢复记录。耳机控制会话有效时，页面可打开托盘和小精灵共用的降噪菜单，会话关闭后自动撤下入口。

## 1.9.65 · 2026-11-27

- 有可用的高级控制诊断会话时，右键可见小精灵可打开与托盘共用的降噪菜单。

## 1.9.64 · 2026-11-27

- 指定一个已经启动的高级控制诊断会话后，原生托盘菜单可显示降噪、通透、自适应和关闭。状态以耳机回报更新，自适应模式可选五档。

## 1.9.63 · 2026-11-27

- 高级功能弹窗显示 USB/IP 两项驱动组件及上次蓝牙驱动恢复记录的可读状态。在组件未安装或不完整时提供内置安装入口。

## 1.9.62 · 2026-11-27

- 无设备时，“先添加耳机”主按钮可直接打开已有的添加指引与 Windows 蓝牙设置，不再把它当作不可点击的连接按钮。

## 未接入客户端的小精灵演出 · 2026-11-27

- 新增原生桌面路径模块，在当前显示器的工作区内往返并从当前位置减速。隐藏窗口测试通过，移动不抢焦点。

- 已重新生成追逐、抓到戴上、用力摘、成功摘下四套候选，整理为动图和可交互的模拟状态预览；等待态不提前演成功，确认后才收尾，减少动态效果停循环。
- 新增完整人物轮廓裁帧工具，固定单套缩放并保留脚底锚点；真正的画布裁切默认拒绝，显式剔除时记录源帧序号。跑步采用较宽格子，避免甩发和迈步挤小人物。人工动作批准、跨状态与真实桌面移动仍待完成，未安装。

## 未接入客户端的高级功能组件 · 2026-11-27

- 耳机麦诊断观察同一副耳机的 SCO／eSCO 免提链路。发现冲突时停止自己的录音流程，原事件仍交给 Windows。

- 新增限时耳机麦诊断。蓝牙和虚拟 USB 麦分别记录导入身份，录音接口开启后才启动耳机采集。

- H2 控制会话支持显式启停耳机麦、解析 AAC‑ELD 帧，并通过独立队列交给解码器。普通降噪会话不会开启麦克风。

- AAC‑ELD 解码进程可把 PCM 直接送入虚拟麦克风，无需写入录音文件。退出会清空待发样本。

- 新增 AAC‑ELD 录音帧的流式封装。用本机 FFmpeg 和公开样本验证可在流结束前解码，并逐字节比对输出。

- 虚拟麦克风新增固定帧节拍和有界 PCM 缓冲区。积压时保留最近数据，录音接口切换时清除旧数据。

- 新增标准 USB Audio 录音设备后端，支持配置和开启录音接口。关闭接口后丢弃迟到的音频回包。

- USB/IP 传输新增虚拟麦克风所需的等时输入帧和逐包完成状态。当前仅验证合成数据，还没有接入麦克风。

- 新增 AutoHotkey 侧耳机控制通信，非阻塞地读取当前回报，校验工作进程并限制同时发出的命令数。

- 新增独立的桌面侧命令客户端。转发耳机命令前检查管道的实际进程编号与启动器指定的进程一致。

- 降噪诊断会话可通过一次性本地命名管道提供状态和控制命令，限定客户端账户、命令类型和输入长度。

- 降噪会话支持只读查询耳机最近回报。离开自适应时清除档位，断开后清除当前模式。

- 诊断可以在同一 AAP 通道连续切换降噪、通透、关闭和自适应。耳机确认自适应后可单独改档位，每次返回耳机实际回报。

- 诊断自动避开 Windows 已分配的 L2CAP 通道编号和在途信令编号。控制桥等待已部分转发的分片结束后再启用，保留此前 Windows 请求和回报的对应关系。耳机控制写入仍要求加密。

- 增加只读恢复状态检查，分别报告适配器原驱动身份、启动状态和问题代码。

- 自动导入先保存虚拟导出的恢复记录。即使附加命令尚未返回端口，恢复进程也可以从当前清单查找本次导出并清理。

- 限时诊断可调用已安装且校验通过的 USB/IP 客户端，尝试附加本次导出，并在退出时拆除客户端返回的虚拟端口。

- 限时 USB/IP 导出诊断可请求降噪、通透、自适应和关闭，也可在耳机报告自适应后请求档位。分别报告请求和设备回读。

- USB/IP 导入可创建并关闭每次导入专用的 USB 桥。新增限时 WinUSB 导出诊断入口，离线验证导入失败、成功转发和退出释放。

- USB 桥新增 AAP 会话入口，将建连、双向配置、握手、状态回读和断开串成一条路径。模拟 USB 验证通过。

- USB 桥可随 Windows 初始化，从控制器读回的容量建立额度池，并在选中耳机的加密链路就绪后启动 L2CAP 控制建连。

- 新增 USB 请求转发后端，合并普通蓝牙与耳机控制写入、依据完成事件释放额度，并在物理写入结果不明确时结束导入会话。模拟 USB 验证通过。

- 把信令分流接到 ACL 分片路径。普通数据逐分片保留原包，耳机控制回报在独立通道重组后交给 AAP。

- 新增 Windows 与耳机控制的 L2CAP 信令编号映射。可分流同一帧内的两类回报，并在转发前检测 Windows 是否选到了保留的本地通道编号。

- 新增控制器 ACL 发送额度核算。模拟 Windows 音频与 AAP 控制共用连接时，物理控制器容量由两者共享，Windows 只收到属于自己的完成回报。

- 复用已有 AAP 会话接入基本 L2CAP 通道，离线验证握手、订阅、降噪和自适应档位回报。收到的值与请求值不同时保留实际回报。

- 新增 L2CAP 双向配置和断开处理，检查连接编号、信令标识和耳机接收上限。双方配置成功后才会放行应用数据。

- 实现蓝牙控制通道所需的 ACL 分片、L2CAP 重组和动态通道请求编码。分片不会跨耳机重连复用，截断报文不会交给控制层。

- 蓝牙桥新增目标链路观察，按选中的耳机识别已加密的连接，并在链路失效后清除旧控制资格。相关测试覆盖其他设备、断开失败、加密变化以及连接编号重用。

- 新增 WinUSB 描述符读取和 USB/IP 设备清单编码，供 Windows 导入自有蓝牙桥时使用。离线断言增至 55 项，真机枚举待验。

- 新增精确适配器驱动绑定和持久恢复事务：先保存原驱动信息，失败恢复，中断后可恢复；恢复失败保留记录。明确选择通用 WinUSB 驱动模型，拒绝通配符和任意 INF 路径。
- 新增独立管理员恢复守护，真实结束模拟主进程后仍继续运行；恢复核验包含设备已启动与无错误码。补上当前 Driver 登记项缺失时按原记录恢复的分支，53 项独立断言通过；真实系统恢复仍未完成。
- 真实适配器首次 WinUSB 接管并恢复成功；第二次物理接口探测卡在 Windows 设备移除阶段，守护恢复和定点重启仍在等待，当前未恢复。保留恢复记录并请求物理拔插；不继续硬件探测。降噪与高音质耳机麦仍未接通。

## 1.9.61 · 2026-11-27

- 高级功能页按实际包内容显示内置 USB/IP 安装入口。从自身资源提取官方 0.9.8.1 x64 包，验证固定大小、SHA-256 和数字签名，安装前锁定文件并再次校验。
- 由官方安装程序处理 UAC、许可和重启提示；安装结果区分已存在、安装成功、取消、失败和待重启。驱动安装完成仍提示 AAP 控制服务尚待接通。
- 构建支持内置驱动并记录最终 EXE 哈希；BSD 许可随软件内嵌。36 套 750 项离线及实际资源提取通过，本机已升级。驱动安装和高级功能硬件实测尚未执行。

## 1.9.60 · 2026-11-27

- 连接中按钮的加载指示器改为独立圆形，修复旋转胶囊边框扫过文字的斜线。
- 小精灵沿用已对齐的角色精灵表，叠加追逐耳机和抢到后的庆祝演出；隐藏时停止动画，减少动态效果时停用道具演出。

## 1.9.59 · 2026-11-27（合并候选：立体开盒、统一通话麦克风入口、一键安装框架；未构建、未安装、未公开）

- 合并三条并行开发进度（主工作树、Codex 会话 worktree、ZCode 会话 worktree），无内容丢失；另两方合并前的原样各留一个快照提交。
- 整窗充电盒按获批稿重做：盒盖是厚 94px、深 160px 的板，沿铰链从 90° 转到 195°；开 840ms，关 600ms 并在落盖后回弹。原生窗口裁剪逐帧跟随盒盖，圆角与盒盖对齐，窗口按钮随盒盖移动；弹窗出现时始终整窗。
- 合拢态只保留品牌与一枚连接键，左栏两副耳机完整可见；开盒态是状态卡、「断开连接｜重连」和折叠的诊断；故障时帮助、反馈、重试留在第一屏。
- 通话麦克风统一为一个入口：状态卡的「高音质通话」标签、耳机麦通话时的降质提示、诊断区和设置都打开同一个三模式选择器；只在适用系统上显示标签。
- 新增一键安装框架 `scripts/WPodsSetup.psm1`：固定版本与 SHA-256、镜像优先直连兜底、断点续传、慢线换线、提权前二次校验、启动并等待官方安装器、进度经后台作业回传页面，下载阶段可取消。当前固定目标是 WPods 0.4.4 官方安装包。
- 后台作业库支持转发 worker 写的进度文件，只转发固定字段；已取消的作业不再被轮询；`cancelled` 是一种正式结果。
- 35 套 742 项离线通过；无头页面检查 31 项和开合动效 7 项通过。未做真机窗口、听音和 Win11 集成通话验证。
- 所有者同日调整方向：产品直接使用微软签名的 usbip-win2 并自行实现降噪与高音质耳机麦，不依赖 WPods。本版的 WPods 安装路径属于过渡实现，保留框架与测试，目标物待替换。

## 1.9.58 · 2026-11-27（并行会话：WPods 适用系统放宽；已安装在开发机，未公开）

- 按 WPods 官方说明，高音质通话的适用系统从仅 Win11 放宽到 x64 的 Windows 10 2004 及以上（`WPodsHostSupported`）。当前开发机（Win10 19045）已安装 1.9.58；本机没有 WPods 服务，没有组合通话结果。
- 补记：1.9.57 已把 WebView2 背景色改成正确的字节序（`0xE8F7FFFF`）。实测旧值 `0xFFFFF7E8` 会被拒绝，1.9.56 及之前页面加载前的底色一直是默认白色。

## 1.9.57 · 2026-11-27（开盒与通话入口）

- 依据获批稿还原米白盒体、加厚盒盖和立体转轴。窗口跟随开合裁剪，合盒保持单个连接按钮及两副耳机可见。支持连续反转、关盖回弹和减少动态效果。
- Win11 已连接设备在状态卡可直达高音质通话；普通耳机麦进入通话时可从提示回到同一麦克风选择器。四步一图流对应官方下载、安装、检测和启用。
- 第三方安装在 WPods 官方安装程序中完成。返回后检测服务，再由用户启用并重连当前耳机。

## 1.9.56 · 2026-11-27（配置返回体验）

- 从官方下载安装返回小助手时，通话麦克风弹窗只读刷新服务状态，检测就绪后直接显示启用并重连；快速关闭重开不再被旧关窗计时器误关。
- 34 套 704 项离线和实际无头配置流程、开盒几何通过。自动安装仍受执行环境拒绝，未实现，实际安装待授权。

## 1.9.55 · 2026-11-27（统一通话麦克风候选）

- 根据获批设计，将两个麦克风开关合并为一个选择器：电脑/当前麦、AirPods 普通麦、AirPods 高音质麦（Win11 实验）。原偏好兼容映射，统一原子保存两项内部设置；高音质必须核实服务可用，不触发普通 HFP 恢复。
- 一键打开 WPods 0.4.4 官方下载页，诚实显示外部安装等待阶段，检测就绪后一键应用配置，已连接时可明确点击启用并重连当前耳机。可选一图流解释影响与退出路径。自动下载及启动安装器方案被执行环境拒绝，未实现自动安装。
- 34 套 704 项离线、统一选择器与开合几何和动画通过。实际安装及集成通话待验。

## 1.9.54 · 2026-11-27（开合动画候选）

- 以获批三阶段设计稿细化开盒比例与玻璃层次。开合使用同一可中断转轴过渡，从当前角度连续反转，退场内容保留视觉快照并逐步淡出，新内容按层次依序显形，收尾后才裁剪合盒窗口。
- 34 套 692 项离线通过，开合路径边界、反向连续性、窗口裁剪时序、减少动态效果与失败首屏入口均完成无头验证。

## 1.9.53 · 2026-11-27（视觉候选）

- 依据所有者认可的三阶段开盒设计，合盒保留品牌与唯一连接按钮，开盒采用一张设备状态卡、断开和重连组合按钮、折叠诊断。统一米白光影、盒盖接缝与手绘控件。
- 保留独立播放重试、连接阶段、失败提示和同目标重连；34 套 692 项离线通过，真机安装与听音待验。

## 1.9.52 · 2026-11-27（开发候选，未安装、未公开）

- 已连接设备详情新增「重新连接」：针对离开蓝牙范围后系统仍显示连接、耳机无声的恢复需求，一次点击串行断开、核实和连接同一副耳机。入口在 `ready` 状态也显示；仅等待链路为 DOWN 且目标音频端点均非活动后继续，断开失败或未知就停止。
- 复用原有 KS、播放预检与路由核实；代次和新操作序号共同阻止旧回调重连。重连中不显示中间断开成功，重复点击不并发。新增 11 项后端故障注入与前端/真实无头页面检查。
- 34 套 692 项离线通过；离开范围后的实际听音恢复仍待当前候选真机验收，不能据此认定 Windows/耳机故障根因。

## 1.9.51 · 2026-11-26（Win11 开发候选，已编译、未安装、未公开）

- 新增可选「WPods 立体声通话（实验）」。自动切麦与此选项均开启、Win11 正在运行外部 WPods、目标 A2DP 麦克风与当前连接地址精确匹配时才选择它。缺失或歧义保留原麦，不切免提，不触发 HFP 迁移。主程序不安装、不打包第三方驱动。
- 独立 WPods 0.4.4 已在一台 Win11 + Realtek 实机验证同一通话中的 AirPods 麦收音与左右声道，并回读恢复原驱动与六个默认角色。此结果是外部路线验证，不等于 1.9.51 集成版实机验收。候选 34 套 680 项离线通过，设置页无头渲染通过。

## 1.9.50 · 2026-11-26（本机开发版，已安装、未公开）

- 小精灵佩戴中取消、摘下中重连时，从当前显示帧原地反向播放，避免耳机姿势突然跳到动作另一端；正常 49 帧动作、待机循环及减少动态效果保留。四套素材与角色库同源回流已核对。32 套 649 项离线通过。

## 1.9.49 · 2026-11-26（本机开发版，已安装、未公开）

- 所有生产操作阶段切换统一更新阶段时钟；当已核实断开的同一设备再次报告已连接，记录一次匿名间隔并提示来源未确认，清除旧断开确认。无自动断开、重连或额外扫描。
- 31 套 633 项离线通过；本机安装及启动已核实。后续独立发版预检补齐延迟读回失败的证据核验，增加 6 项测试至 639 项；不修改应用构建。真实回连故障尚未复现，不代表严格五轮通过。

## 1.9.48 · 2026-11-26（本机开发版，已安装、未公开）

- 盒盖空白与品牌区域支持拖动，右下角手柄等比缩放 80%–150%，WebView 缩放与物理窗口区域同步；手势使用非阻塞定时器。
- 合盒恢复品牌 Logo，主连接按钮增加蓝牙图标，侧栏设备使用状态点，添加与管理/设置/关于为图形化按钮；保留一级问题反馈文字。

## 1.9.47 · 2026-11-26（本机开发版，已安装、未公开）

- 恢复合盒极简：右侧仅保留居中连接按钮，隐藏品牌标题、状态、详情、进度和提示；开盒恢复完整详情。新增真实渲染状态、无滚动、按钮居中与命中回归。31 套 625 项通过。

## 1.9.46 · 2026-11-26（本机开发版，已安装、未公开）

- 状态卡片增加分层标题、图标与真实状态，进度文字安全换行、加宽内距，内圆角沿外框 40px 曲率递减。
- 美化快捷菜单改为原生主题 GUI，避免第二 WebView 参数异常；本机日志已记录三次成功展示。
- 独立 beta.3 实验室改为双栏、主题化选择器、按钮、开关、滑杆；首屏解释缺少兼容 AAP 驱动和签名代价。未改变控制协议和系统配置。
- 主程序 31 套 / 625 项、Beta 3115 项通过，独立长文字几何测试及 Beta 0 接口隐藏窗口冒烟通过。均本地安装，未发布。

## 1.9.45 · 2026-11-26（本机开发版，已安装、未公开）

- 原生裁剪直接使用 HWND 物理像素和 GDI 区域，留足开盖边界；上盖透视不再横向溢出。
- 最小化和关闭独立于 3D 层，每个 36×36 热区；统一外框和组件 40px 曲率基准，内部内容可滚动。
- 31 套 / 624 项通过，合拢与展开两个状态各两按钮五点命中及轮廓边界通过。安装成功，实际视觉待用户确认。

## 1.9.44 · 2026-11-26（本机开发版，已被 1.9.45 替代）

- 托盘降噪入口先打开一图流；明确点击才进入独立实验室。
- 开盒动画分层、回弹、高光，暖色滚动条；初次原生裁剪存在可见范围与按钮热区缺陷，1.9.45 修正。

## 1.9.43 · 2026-11-26（本机开发版，已安装、未公开）

- 主窗口和快捷美化菜单移除透明色键，使用不透明米白背景，避免 Win10 上实际鼠标穿透。
- 托盘右键直接交给系统原生菜单；美化菜单保留为显式入口，隐藏后 60 秒内复用控制器，超时释放。
- 31 套 / 621 项离线通过；已安装，真实用户断开/连接 RPC 和链路状态变化已观察。未主动进行五轮测试，右键耗时仍待用户确认。

## 1.9.42 · 2026-11-26（本机开发版，已安装、未公开）

- 链路变化日志保留前后状态、最后本地操作和阶段、阶段年龄，明确来源未核实；固定枚举及会话匿名编号，不新增硬件读取或改变蓝牙行为。
- 新增六项离线诊断断言，31 套 / 618 项通过；本机构建与安装健康检查成功，未进行断开重连复测。

## 1.9.41 · 2026-11-26（本机开发版，未公开）

- 按批准的第二版设计还原降噪说明：暖黄米白玻璃、四张原创表情、五站编号、独立红色风险区、绿色正规路径。
- 两类签名方案强调持续性安全代价；正规签名是目标体验而非成功承诺。新增可展开的「查看详细说明」。
- 分享长图显式禁用入场动画，避免无头截图漏卡片；新增详情合成截图，减少动态效果时关闭站点动画。
- 31 套 / 612 项离线通过，已构建并真实安装；修正实机测试宿主漏提取依赖，严格五轮两轮通过、第 3 轮失败。未公开。连接、麦克风、实验室门控和更新器逻辑不变。

## 1.9.40 · 2026-11-26（本机开发版，未公开）

- 「降噪 / 通透」功能页改为一条五站式的一图流说明：为什么必须靠驱动、Windows 只认微软签名、同类软件让用户拆防护的做法与代价、找微软签名的正规路径和大致费用、当前暂缓的状态。不点名任何竞品，不承诺时间。
- 同一套排版可以导出成分享长图（`python scripts/ui_fixture_shots.py --poster`），应用内和分享图共用同一份内容。
- 文案里的相对时间改为绝对年份（2026 年 4 月），防止明年读起来变成错的。
- 新增《视觉与设计规范》（docs/16）和这页说明的接手简报，供有生图能力的模型接手出设计稿。
- 实验室入口和门控不变；补充界面测试断言。未改连接、麦克风或任何蓝牙请求。

## 1.9.39 · 2026-11-25（本机开发版，未公开）

- 「遇到问题反馈」升为一级入口：主窗口左栏常驻按钮、连接失败面板直达、托盘快捷菜单新增一项，打开后都落在原有的问题反馈表单。
- 连接失败和播放失败时给出按微软官方指引整理的自助清单，只在这两类失败出现，不为其他状态编造步骤。
- 设置里如实说明「用耳机麦克风通话会变成电话音质」的原因与对策；实验室弹窗说明降噪控制为什么需要内核驱动。
- 更新器与构建脚本不再堆积旧文件：健康替换后只保留最近几份回退副本（自动更新 2 份、本机部署 3 份），构建只留最新两个；删不掉的跳过，不把更新判为失败。
- 求好评逻辑补 7 项离线测试（第 10 次成功连接才问、关闭后 15 天冷却）。
- 工程整理：开发目录改名为产品名，文档按规范改为 `docs/` 加 `reference/`，清理过时文件与旧构建；三份竞品与社区调研的结论写入 [docs/14](docs/14-竞品对标与高级能力路线.md)。
- 未改变连接策略、麦克风行为或任何蓝牙请求；严格五轮仍未通过。

## 1.9.38 · 2026-11-25（本机开发版，未公开）

- 托盘右键米白快捷弹层、hover 状态卡、手绘关闭/最小化；共享 WebView2 环境，关闭后释放 popup 控制器；左键一键连接/断开及原生故障回退保留。
- 31 套离线回归 / 592 项通过；真实快捷菜单回调、8 个按钮、实验室启动、无激活 hover 与移出关闭通过。

## 1.9.37 · 2026-11-25（本机开发版）

- HFP 引导后连续观察立体声端点（最长 28.5 秒窗口），避免迟到时固定等待 15 秒才再次核验；其他连接策略窗口不变。
- 原创立体耳机/头戴 SVG、分阶段开盖内容显现、通话音质说明；显式高级控制实验室入口，移除历史失败的未核实 Winsock 降噪命令及其内嵌载荷。
- 独立 1.10.0-beta.2 添加自适应强度 0–100 及新回读、超时、型号/会话门控；本机独立安装、探测接口 0、功能禁用。尚未证明实际硬件降噪或高音质耳麦。

## 1.9.36 · 2026-11-25（本机开发版）

- 本机两种 USB 路径均复现立体声单请求冷连接失败；原生 Windows 恢复。独立 HFP 单请求试验 5 秒链路 UP、10 秒 stereo ACTIVE、30 秒稳定；实际产品同策略只提交一次请求，最终默认输出预检通过，所有者确认有声，三默认输入角色保持。
- 在 AirPods、mic-off、link=0、明确唯一可用 HFP render及同滤波器 capture、stereo UNPLUGGED 条件下优先 HFP 引导，麦克风只用于会话观察、不发送 capture 请求、不切输入；其他耳机及 mic-on 保留原策略。仍只允许原有一次有界回退。
- 单次真实冷连接成功不是连续五轮或通话全场景通过。

## 1.9.35 · 2026-11-25（本机开发版，未公开）

- 用户明确选择附诊断日志时，后台附加近 24 小时 BTHUSB Event ID 3 计数（最多 20 条）、最近相对分钟；不发送事件正文、设备标识、原始异常或其他日志。空结果、不可用均明确标识。
- 29 套离线回归 / 563 项通过，本机事务升级及实际 UI 版本/EXE 哈希核实。

## 1.9.34 · 2026-11-25（本机开发版）

- 修复轮询把终态 link_failed/service_failed 覆盖为 disconnected 导致开盖错误收拢的问题；原生恢复后进入音频待确认并显示显式重试入口，音频输出变化也可显式重试。
- 获准 1.9.33 冷重连仍失败；原生连接随后恢复，1.9.34 实机播放重试成功，无须再次断开或重新发 KS。系统 BTHUSB 适配器超时为新增证据，冷链路尚未根治。

## 1.9.33 · 2026-11-25（本机开发版，未公开）

- 按批准稿实现整个窗口充电盒式开盖：透明轮廓、米白上盖、分缝状态灯、左侧设备、中央单一连接按钮；展开后显示真实链路及音频状态、重试播放、断开和诊断。
- 设备选择保持，实际链路才亮绿灯；失败时保留详情，确认断开后合盖。设置、反馈、设备管理仍可从左侧进入。

## 1.9.32 · 2026-11-25（本机开发版）

- 音频核验期间链路丢失时执行原有一次有界重试，防止过期核验覆盖正在恢复的状态；不增加无限重试。恢复后预检通过，尚未证明冷连接稳定。

## 1.9.31 · 2026-11-25（本机开发版）

- 米白玻璃品牌 Logo 和托盘图标统一；四套 7×7 精灵表中心和脚底锚定，等待与待机连续循环。
- 实机完成一次播放预检与用户实际听音。随后冷重连实际失败，保留证据。

## 1.9.30 · 2026-11-25（本机开发版，未公开）

- 反馈通道密钥不再内嵌，使用本机配置；未配置不采集和发送日志。
- 新品牌 Logo 与托盘状态图标同源，保留连接/载入/断开状态。
- 28 套离线回归 546 断言通过，本机事务部署成功；真实连接仍不稳定。

## 1.9.29 · 2026-11-25（本机开发版）

- 蓝牙已连接但音频未确认时，支持不先断开的主动播放连接重试。

## 1.9.28 · 2026-11-25（本机开发版）

- 精确端点状态、分阶段失败提示和 Windows 设置入口；保留音频有界重试。
- 两套 49 帧动画及完整离线回归；实机断开成功，重连失败。

## 1.9.27 · 2026-11-25（本机开发版，未公开）

- 链路确认后直接核验音频，重试遇忙收尾，新增匿名链路阶段证据。
- 奶油黄米白毛玻璃、原创耳机 Logo、49 帧佩戴/摘下耳机动作、宠物隐藏暂停及自动内联。
- 恢复日志隔离测试与本机事务部署。

## 1.9.26 · 2026-10-24（源码候选）

日志有界批写、容量轮转与持久排障开关；自动检查按上海日门控并记录成功日；检查单飞。隔离AHK通过，不替代设备/原生升级验收。

# v1.9.24 已发布 · 2026-10-22

反馈与 Agent 双窗口、主题与 PR 贡献指引；正式版基于v1.9.21。开发工作树保留未发布音频候选为v1.9.25，不能冒充正式资产。

# AI-Native 排障入口 · 2026-10-22（源码候选，未部署、未发布）

- Windows 问题反馈新增可预览、复制的 Agent 排障提示词，携带版本和用户填写的问题；不读取日志、不带联系方式、不发送网络请求。
- 新增 `AI_NATIVE.md`，覆盖只读排障、源码修复、验证与用户同意后由 Agent 代交 PR，说明署名、合并及贡献者展示边界。
- 延续主应用 v1.9.23 未发布候选；独立 Beta 与公开 v1.9.21 状态保持原记录。

# 1.10.0-beta.1 · 独立 AAP 控制实验室（2026-10-19，未部署、未公开发布）

- 新增 Windows x64 .NET 8 独立控制实验包，不替换正式版；主程序源码仍为1.9.23候选。
- 入耳主副状态观察；关闭／降噪／通透控制；H2 自适应显式实验开关。
- 写入后新状态回读，匹配／不一致／超时分开；超时关闭会话、取消 IO；不自动重试或重连。
- 设备名称推测型号，未知不猜；按设备保存手动覆盖。手动型号不代表硬件验证。
- 不占用麦克风或播放流；不自动暂停媒体、安装驱动或更改系统蓝牙设置。
- 本机0兼容 AAP 接口，Pro 3 协议兼容、真实入耳与听感均未验收，不能作为通话音质修复结论。

# v1.9.22（2026-10-02，隐私诊断日志候选；未部署、未发布）

## README 维护 · 2026-10-09

- 新增 Release 附件累计下载趋势图，以真实快照绘制；明确更新和重复下载不等于独立用户数。
- 每日 GitHub Actions 采集公开 Release 附件计数，保留逐附件原始记录；采集失败保留旧图，缺少历史日期不补造数据。
- 本项不改变应用源码版本，不构建、部署或发布软件。

## v1.9.23 候选 · 2026-10-09（未部署／未发布）

- 合并未设置时不自动切麦、关闭后条件恢复的 v1.9.22 候选修复。
- 后台 ready 观察不再定期打开播放流，避免扰动微信／游戏的 A2DP/HFP 迁移。
- 活动／未知录音时推迟显式播放预检，区分麦克风使用中和状态未知，不追加 KS。
- 直接读取精确端点状态，只有明确 E_NOTFOUND 才称缺失，属性读取失败保持未知。
- 离线验证不代替通话听音；安装版／公开版仍 v1.9.21。


## v1.9.22 候选补充 · 2026-10-09（未部署／未发布）

- 未设置自动切麦偏好时保留原麦克风；已保存的明确偏好不覆盖。
- 关闭自动切麦时条件恢复本进程改过的默认录音角色；保留外部新选择，不猜旧版本／重启前原设备，不禁用 HFP。
- 配置被占用时返回保存失败，不中断 RPC／错误撤回。
- 精确 GetDevice/GetState 观察，不从属性枚举跳过推断端点缺失；
- 区分音频端点失活、默认角色改变和查询失败；未知查询不伪报路由已丢失。
- 增加通话／游戏无声说明及离线故障注入；真实 WeChat 通话验收待用户在场，不宣称驱动无声已治愈。


- 设备发现日志增加枚举／筛选数量、原因类别、认证／记忆／连接状态、API 错误码和耗时；同状态去重并保留五分钟心跳。用户勾选附日志时额外比较 authenticated 与较宽 cached Classic 枚举、只读无线电数量及音频端点状态／默认角色，显式保留 Classic-only、radio power 未核实和非根因结论。
- 本地日志和反馈导出统一脱敏：设备／端点／ContainerId 用进程会话编号，自定义名、个人路径、PnP ID 等敏感内容处理；不使用稳定设备哈希、不增加自动遥测。旧日志导出重新脱敏，取消附日志不读取日志或采集诊断；反馈界面说明脱敏范围。修正最近日志摘要先昨日后今日的顺序，附件保留有界近期尾段。
- 本轮只改日志、测试和文档，不改生产设备筛选、连接、默认路由、配对或蓝牙开关；v1.9.21 安装版和公开资产保持原状。验证记录见 `verification/2026-10-02-private-diagnostics/`。

# v1.9.21（2026-09-27，Windows 正式版；官网已同步）

- 连接／断开被接受后，右下角星星布丁在整个实际操作期间持续显示阶段及已等待时间；页面按钮和托盘共用该行为，旧隐藏计时器不再截断新操作，多耳机断开等待全部终态。新直接操作会中止旧批量断开的剩余队列；连接中链路失效和 WebView2 冷启动快速终态均按真实状态处理。终态文字不把播放预检写成真实听音。
- 用原有精灵图改善等待动作衔接和两行状态气泡，减少动态效果设置下停止运动；未新增图片素材。根 Skill 和 AGENTS 瘦身为渐进式披露入口，`docs/agent.md` 给出按需索引。
- 修复主页面 RPC 内同步创建第二个 WebView2 控制器导致的重入：接受操作后延迟创建弹窗、复用主环境、只在控制器完成后展示最新请求。真实安装版断开与 `petready` 通过；单轮重连在 Windows 链路核实阶段失败，未做听音成功声明。
- 最终离线回归 `OFFLINE_PASS assertions=411 suites=24`、编译与安装健康检查、远端 Windows CI 通过。用户对 v1.9.21 候选给出整体实测无问题并要求发版；这不是单独逐字的默认输出听音回执，软件播放预检也不等于实际听音。正式 v1.9.21 Release 已发布为 Latest，唯一 ZIP 与本地包一致；官网 `PAGE_VER=2.2.8` 已经 Pages 部署并从公网核对两处下载链接。历史严格五轮失败和偶发 Windows 蓝牙／无声问题仍在 Release notes 披露，不写成通过。原始记录见 `verification/2026-09-27-v1921-release/`。

# v1.9.20（2026-09-27，Windows 正式版；已知连接问题公开披露）

- 发布读回：16:38 GitHub 正式 Release 已公开且标记 Latest，`main`/tag peeled/target=`e15fb9046056768eec9948883f6d7a633895fdc3`；唯一 ZIP 资产 SHA256 `4E6AC4F14E7ADC8C95248FB4B9FAE2EEEC68974EB70421A24B9E4684EC009AC9` 与本地一致，最终提交 Windows CI `36306464529` 成功。公开说明保留历史五轮失败、手动恢复与 AirPods 5 未真机验证。

- 最终安装验收：16:16 新版确实执行一次真实连接，日志记录 link verified 与共享播放预检通过；用户随后明确确认 Windows 默认输出从 AirPods 听到声音，并要求正式发版。该确认不把历史严格五轮失败改写为通过。Windows CI [36304899963] 在代码提交 `deddcc3` 上通过；发布资产与用户说明按最终预检绑定。

- 连接/断开进度（v1.9.20 最新安装候选，15:49 已部署）：页面新增与原有小宠物、圆形主按钮统一的持续加载动效和分阶段面板，展示真实请求、链路、一次有界重试、播放核实或断开核实状态，以及第 N / M 步、已等待时间和当前阶段观察窗口；观察窗口不是整体完成倒计时或百分比。操作结束后保留结果说明，播放预检通过仍提示用户试听；支持 `prefers-reduced-motion`，连接中可取消，断开核实中禁用重复点击，后端 `busy` 拒绝重复请求。前后端完整离线 `OFFLINE_PASS assertions=364 suites=20`，连接/断开 460×600 截图已视觉检查。用户此前反馈对应先前安装候选；本轮安装 exe SHA256 `59F859CA5A4A9A27E18245FE3785919072A3848BDFA33383E816F7FC99202D3A`、本地 ZIP SHA256 `4E6AC4F14E7ADC8C95248FB4B9FAE2EEEC68974EB70421A24B9E4684EC009AC9` 且内部 exe 一致，15:49 经正常启动并读回页面导航/list RPC；新界面实际连接与最终默认输出听音仍待用户确认。GitHub Release 仍是草稿。

- P0 音频真相（发版阻断）：此前旧安装版在蓝牙 `link=1`、目标播放端点 ACTIVE、三个默认输出角色指向 AirPods 时，清晰的默认输出测试音仍被用户确认「完全没听到」；Windows 原生「测试」也被用户回答「完全没听到／系统报错」（无法据此区分无声与报错）。独立 Core Audio 探针读取同一 AirPods 端点自身 mix format 后，`IsFormatSupported(shared, mix)=0x88890008`，Realtek 对照为 `0x00000000`。根因未定；旧路由读回不能冒充可播放。**当前候选工作树已实现**精确 render 的无声 `GetMixFormat → IsFormatSupported → Initialize(shared)` 预检，阴性不切默认、不标 `ready`/`audiook`、不补 KS，显示 `playback_unavailable`/`playback_unverified`；阳性也不等于用户听音。候选离线 `OFFLINE_PASS assertions=337 suites=20`、AHK build-only 编译通过；15:11 新候选部署成功，15:12 正常启动且 boot/navigation/list RPC 通过；新安装 exe SHA256 `080C6A1CA39D91D18BA444B3F363C8F3F4F4E7CB7306439B87F7719651725BEB`。尚无新候选真实听音。v1.9.20 正式 Release 仍是草稿；main/tag 与 GitHub 草稿资产仍指旧候选；本地新 ZIP 与已安装 exe 一致，仍须更新远端资产并复验，不能沿用旧验收回执发版。

- 2026-09-27 发版决策更新：用户明确选择正式 Release 并在说明中披露偶发连接/路由失效，而非预发布。此为接受已知问题的发布方式变更，不把失败的五轮验收写成通过；发布前仍须最终源码/构建/资产一致、安装版反馈入口及默认输出听音验收、远端 CI 通过。手动恢复顺序为核对实际输出、手动关开电脑蓝牙、仅此耳机遗忘重配、最后重启。程序不自动操作整机蓝牙或其他设备。

- AirPods 5 兼容性表述更正：Apple 技术规格只列 Bluetooth 5.3，不支持旧文档的“已证实支持 LE Audio / 双模及 LE 协商是根因”断言。只有粉丝口头反馈，无准确 Windows 设备名称、原始日志和 AirPods 5 真机。经典蓝牙已配对设备的名称兜底发现可改进，但 LE-only 不在现有枚举/KS 后端范围内；配对指引按 Apple 官方盒体正面双击步骤更新。问题反馈优先附日志，页脚移除独立「提意见」，轻意见仍在「关于捞鱼」内。

- 反馈隐私修正：问题反馈取消「附日志」后，后端不再读取或拼接近期日志摘要，也不创建完整日志附件；默认勾选时保持原行为。离线负向测试覆盖两种分支，不向反馈群发送测试消息。

- AirPods/Beats 的已配对 Classic 设备发现放宽为音频类别或名称匹配，仍须精确 ContainerId 和播放端点能力预检；前端精简页脚、增强空态与添加说明，问题反馈可见日志勾选。最终整套本机离线回归 `OFFLINE_PASS assertions=301 suites=20`、AHK build-only 通过。该离线结果不等于 AirPods 5 真机或连续重连通过。

- 修复真实只读验收脚本的源码函数提取：增加 AirPods/Beats 名称分类依赖，避免 `live_audio.py inspect` 因缺 `IsAudioCandidate` 而退出 2；修复后在已配对但当前未连接的目标上只读 inspect 退出 0，明确读到链路未连及默认输出非耳机。此探针成功不等于已连接或听音通过。

- 2026-09-27 KS 发送前核对实际拓扑 `FilterId` 与预检身份，不一致则在驱动属性调用前失败关闭；离线新增故障注入，尚未证明这就是本机断开失败根因。失败后只读快照、观测器背压修正与发布包防线已并入，本地完整离线261项/17套及远端 Windows CI `36262650402` 通过。build-only exe SHA256 `E2AFE0B8...`，对应 ZIP SHA256 `B034F017...`；真实五轮与安装版验收仍未过，未部署或发布。

- 2026-09-27 新增仅离线的 Windows Release 资产打包命令：从最终 build-only 清单校验全部编译输入、版本及 exe SHA256，写入新的输出目录且 ZIP 仅含根 exe，打包后读回并拒绝源码漂移/旧包覆盖；18 项故障注入接入完整离线回归。此项不代替五轮真机和安装版验收，未发布。

- 同步收紧发布预检：ZIP 必须只有根目录 exe 一个条目，额外文件也拒绝；新增 1 项故障注入。完整离线 261 项/17 套通过。

- 严格门槛源操作失败后补只读链路、端点、默认角色与音频会话快照，不覆盖原退出码；只做离线自测，未重新操作耳机。

- 2026-09-27 发布预检防线：未改写生产路径的严格五轮通过回执绑定运行时源码/设置/逐阶段结果和原始日志哈希，诊断 `--single-request` 结果不可放行；预检核对 31 阶段、连接有界重试预算、最终 ZIP 内 exe 与构建清单/实物 exe 哈希一致，还必须提供安装版哈希、重启复连、用户默认路径听音及 micOn 的独立验收回执与证据。现有旧 ZIP 被拒绝。最新单请求真机对照第 1 轮断开约39.48秒后仍 link=1、exit5，未进入重连；五轮门槛未过，不部署、不发 Release。发布预检离线新增17项，另将只读音频会话工具2项自测接入，完整236项/16套通过。

- Windows CI 的 checkout/setup-python/setup-node 升到 Node24 runtime 对应版本（v5/v6/v5），setup-node 关闭不需要的自动包管理缓存；Windows CI 回归入口统一为 `python tests/run_suite.py`，避免新加的严格门槛解析、同钟采样及麦克风迁移单测只在本机跑而遗漏到发布流水线；构建仍独立执行，不触碰真机。 首次远端运行抓到心跳自测依赖毫秒级睡眠的非确定性，已改为确定性三步停止器并经远端复跑通过；动作版本升级后 Windows CI `36259245852` 全步骤通过。

- 2026-09-27 迟到路由收敛：有界核实报 audio_failed 后，隐藏窗口的独立监测仍会只读检查同一操作、精确ACTIVE播放端点及三个默认输出角色；Windows自行恢复时 UI 状态更新为 ready，不补发KS、不抢用户后来选择的输出。增加5项故障注入，离线216项/14套通过。
- 诊断采样器增加独立进程心跳，用于区分本机采样线程64秒空窗与整机停顿；一次有界单轮又复现 audio_failed，随后链路掉线，HCI ETW 在本机该提供程序未产生可用链路事件。P0仍未闭环，候选只构建未部署。

- 2026-09-27 候选修订：连接前精确读取目标蓝牙链路三态，ACTIVE 端点但链路未连时不再跳过 KS 请求；未知态不盲重试、不冒充断开。
- 旧版关麦造成 HFP 录音端点缺失时，仅用户明确从关麦切到开麦才对这副耳机执行一次目标 HFP 恢复，等待录音端点并核实默认输入；失败回滚麦克风偏好。日常连接仍不安装/移除服务。
- 增加隔离麦克风迁移与五轮严格验收脚本；211 项/14 套离线回归通过。目标耳机麦克风实测语音峰值 -17.887286 dB，默认路径播放由用户确认从 AirPods 发声；严格五轮第 1 轮断开超时，戴好后单次重连仍 link=0，故保持未部署、未发布。

- P0 取证：KS 每次请求新增 UTC FILETIME 起止、目标端点、属性及原始 HRESULT，异常 HRESULT 也记录；不增加请求或全局恢复动作。
- 新增同一 Windows 时钟下的只读链路/音频端点/三个默认输出角色采样器，以及目标 PnP/System 事件快照；故障可按时间轴复盘，现有失败尚不能归因。
- 首次同钟真机记录显示断开 KS 返回成功后，首次在约9.3秒后的样本采到目标UNPLUGGED（该段有17.60秒采样空窗）、链路约24.1秒后才断；旧9秒核实窗口报假失败。候选断开核实延至约30秒，不补发请求；新候选单轮断开/重连通过但离五轮仍远。
- 链路查询改为已连接/已断开/未知三态，API/枚举失败不冒充断开；断开完成还核实同目标已知播放/录音端点全部非ACTIVE。采样器记录读取耗时与空窗，避免把阻塞的查询当连续观测。
- 真机采样器的有界操作若失败，采集证据后向调用方传递该操作退出码；不能把采样完成误当耳机操作通过。
- Windows 连接改用微软 KS 单次请求；不再把蓝牙音频服务卸装作为日常连接开关。复用公开实现的拓扑/互操作思路并保留 MIT 版权。
- 精确绑定 Bluetooth 地址、ContainerId、端点 ID；能力不足明确失败，不操作其他设备或自动升级到全局恢复。
- 断开覆盖目标 render/capture；UNPLUGGED 仍提交一次断开以处理残余控制链路；同驱动 filter 去重。
- 已 ACTIVE 连接不反复重连；麦克风关闭时不改默认录音、不请求录音连接，也不卸载 HFP 驱动。
- KS 请求接受但链路/音频未就绪时，共用最多一次 15 秒延迟重试；用户可取消，旧 timer 与回调不越过新操作。实际重试中取消会排队同目标断开，不仅取消界面提示。
- 三角色读回后再次核实 ACTIVE；失活不报成功，条件恢复本次默认值。
- 每次启动资源目录增加 GUID，避免同版本候选在 PID 重用后误加载旧 KS 模块；旧资源目录清理兼容保留。
- 新增 KS 故障注入及完整离线测试入口（165 项通过）；真实连续测试失败保留，稳定性与听音不由单测替代。

# v1.9.19（2026-09-26，审计修复开发版，未发 Release）

- 文档：明确Windows用户体验优先；新增三项目源码对照与KS连接方案选型，尚未接入、未改变安装版。

- Windows：地址主键、桥接来源与参数校验、虚拟主机页面、后台蓝牙/网络任务、超时进程回收。
- 连接：断开超时才补关 AVRCP，重连恢复控制服务；真机对照发现该遗漏会导致 link=1 但播放端点缺失。稳定性按独立循环记录，不掩盖失败轮次。
- 更新：可信发布元数据及摘要、ZIP验证、原子替换、原始哈希备份、实际UI健康与存活检查、失败回滚和回执轮询。
- 构建部署：先完整构建再停精确目标，复制/启动失败恢复旧版，记录源码/二进制哈希。
- 反馈：移除 opaque 假送达，统一业务回执与截止，附件失败单列；没有向群发送测试消息。
- 修复脚本：默认只读，显式单节点、finally恢复、ACTIVE render验证、所有路径写回执。
- 资源与界面：版本化资源和30秒缺失恢复、无错误MsgBox、固定弹窗标题/按钮、日期与设置失败回滚（含旧启动快捷方式）。
- 验收与诊断：隐藏界面时也监测已确认路由丢失；蓝牙worker记录各服务结果。默认播放用户反馈来自电脑扬声器，单电脑对照后用户确认原生及默认听音通过，但P0重连稳定性仍未通过；不把端点读回当听音证明。
- 前端状态：修复鼠标悬停导致设备状态永久不刷新，以及连接位未变时漏刷音频失效；新增三项Node回归。
- Mac：UID/地址绑定、串行后台连接、有界看门狗、偏好与实际状态一致；新增独立单测/CI。

# v1.9.18（2026-09-26，候选，未部署/未发布）

- 修正 IPolicyConfig COM 调用：移除第 14 槽调用；使用第 13 槽逐角色切换并读回；失败按实际修改角色恢复，不覆盖外部新选择。
- Core Audio 枚举 ACTIVE render/capture；拒绝 HFP-only 播放、歧义目标和 PnP 格式 ID；跳过枚举中消失的端点。
- 每设备操作代次、最新连接路由所有权、链路/默认音频状态分离、断开异步核实；停用自动全局 radio reset。
- 修复 busy/finally、RPC 超时与 pending 清理、优先级持久化、JSON 控制字符、原子配置写入、RunWait 返回值和日期间隔计算。
- 回归含真实 AHK 故障注入、COM 模拟后端和 Node RPC。真实连接默认路由已通过；第一段听音未通过，第二段显式 WASAPI 播放用户已确认听到。单次显式端点听音通过不等于普通应用和重连稳定性通过。
- 完整未完成项见 docs/07-审计修复清单.md；无声修复脚本、更新器、Mac 等尚未全部处理。

# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.9.16] - 2026-09-26

### Changed
- **切换默认播放升级为双保险**（上游 ChromuSx + SoundSwitch 调研定稿）：SetDefaultDevice(vtable 14) 为主 + SetDefaultEndpoint(vtable 13) 对 eConsole/eMultimedia/**eCommunications** 三角色全设为辅（缺通信角色时微信/游戏语音仍走旧设备）；任一成功即 toast 确认，全部失败记 WARN。vtable 布局经本机 ctypes 实测与 SoundSwitch/AudioSwitcher 源码交叉验证。
- **端点匹配避开 Hands-Free**：AirPods 同设备暴露 Stereo 与 HFP 两个播放端点，模糊匹配会选错——render 查询先 NOT LIKE 'Hands-Free' 再兜底（上游打分法 -50 同理）。
- **音频端点等待 10.5s → 12s**：对齐上游 AudioEndpointRouter 的播放端点轮询时长。

## [1.9.15] - 2026-09-26

### Fixed
- **「连上没声音」主链修复（用户现场实测确诊）**：蓝牙与播放端点都在，但 Windows 不自动切默认播放——本机装有 VoiceMeeter/UU 等多虚拟声卡时声音仍走扬声器。ctypes 实测确诊 vtable 序号错误：本机 Win11 的 `IPolicyConfig::SetDefaultDevice` 在 **vtable 14**（项目原用 13 恒返 E_INVALIDARG，09-25 切麦四连败的同因）。新增 `RenderSwitchTo`：连接核实通过后自动把默认输出切到耳机（toast「🔊 声音输出已切到耳机」）；切麦同步改 14。手动 ctypes 切换已当场恢复用户耳机出声。
- **反馈类型选择器**（GPT v1.9.10 遗留）：视觉重做把 chips 类名 `.chip`→`.tchip`，JS 选择器未跟改——用户点选的问题类型被静默丢弃（日志 types='' 铁证）。已修。
- **反馈正文泄露本地日志**：通用 rpc 日志把 sendissue 消息全文写入（违反 v1.9.13 声明的隐私惯例）。现只记长度。
- **'- Find My' 条目假设否证**（PnP 枚举）：重配后 A2DP/AVRCP 服务完好挂同一 MAC，仅设备名变化——连接目标无错，A7 根因收敛至密钥/路由层。

## [1.9.14] - 2026-09-25

### Fixed
- 断开分支在判定服务结果前也初始化 `micWanted`，避免 `UnsetError`。
- 宠物资源被清理后，按需从编译包重新释放 `pet_built.html`。
- 用户显式开启自启动后持久记录选择并复读确认；旧安装在 Run 项仍有效时迁移该选择；下次启动发现 Run 项被删除或仍指向旧路径时重建。修复在启动期间同步执行，不被后续联网更新检查阻塞；toast 延后到页面就绪后派发。`StartupApproved` 的 REG_BINARY 按十六进制文本判读，若系统仍禁用则明确提示而不假报成功。没有启用证据时不自行开启。

### Verification
- 无窗口编译通过；独立编译的无窗口回归程序在本机完成耳机连接→断开（链路核实为 down）、清 Temp 后宠物资源恢复、隔离 Run 键删除/旧路径/StartupApproved 禁用状态回归。候选 exe 已部署用户常驻目录；同一用户上下文删除真实 Run 项后重启，日志确认 `Run entry restored`，进程与 Run 值复读均通过。未发布 Release。
- **未通过音频主链**：用户 22:44 再试，`link verified` 后 22:45 `audio endpoint NOT up`；企微缓存 10:43/11:15/21:34 反馈均指向“蓝牙已连但播放输出缺失/反复失败”。v1.9.14 不应被当成“连接出声”修复版，详见 docs/05 A7。

## [1.9.13] - 2026-09-22

### Added
- **问题反馈可选留联系方式**（2026-09-22 真实用户反馈引出：反馈是单向 webhook 进群，开发者回复用户看不到、也联系不上用户）：反馈弹窗新增「📞 联系方式（选填）」输入框（邮箱/QQ 等，60 字上限，C0 控制字符同规则清洗），内容随反馈消息以「📞 可回复：xxx」行发出；localStorage 记住（apb_iss_contact），下次打开自动回填；本地日志按隐私惯例只记长度不记内容。fetch 主通道与 AHK 兜底通道（含 sendissue 第 4 参数）双路同步支持。

### Changed
- **「使用耳机麦克风」开关升级为真正的稳定模式**（2026-09-22 真实用户病例驱动）：该用户在 v1.9.12 报告"切应用回来声音时有时无、重连恢复、重置耳机无效"——经典 A2DP/HFP 冲突（任何应用开"默认麦克风"→拉起 HFP→掐断 A2DP 放音），而 v1.9.11 起自动切默认麦克风到耳机（默认开）会让所有开默认麦的应用都碰到耳机 HFP，放大了此问题。现在关掉该开关时连接**完全不启用 HFP 服务**（原实现只跳过切默认设备这一步，HFP 服务照启），从源头消除冲突；开启时行为不变（HFP+自动切换）。原计划的独立"稳定模式"开关因此不再单设——两个开关干同一件事是坏设计，并入单开关文案。改动在下次连接生效（连接流程本就先断后连，天然生效点）。

## [1.9.12] - 2026-09-21

### Fixed（用户 v1.9.11 实测 20:34 反馈驱动，两条错误码都有日志实证）
- **麦克风切换 E_INVALIDARG（0x80070057）**：链路/音频核实全过后 `SetDefaultDevice` 拒绝参数。地面真值排查：C#（MMDeviceEnumerator 真枚举 + IPolicyConfig 真调用）与本机 AHK `ComCall(13)` 用同一枚默认录音端点 ID 自设**均返回 S_OK**——API、vtable 索引、`{0.0.1.00000000}.{GUID}` 端点 ID 全部正确；结论=链路刚建立时 HFP 录音端点还在过渡态（引用社区已知行为：对未就绪端点 SetDefaultDevice 报 E_INVALIDARG）。修法：每轮重查端点 + 失败 2 秒重试共 4 次（端点晚几秒出现也兜住），最终失败把**端点 ID 落进日志**供下轮诊断。
- **断开断不开 + 二次断开误报失败（A2DP fail:0x00000490）**：实测病例——第一次断开 HFP+A2DP 服务全关成功，但 fConnected 仍为 1（链路被没关的服务拽着，嫌疑最大 AVRCP：A2DP 连接时 Windows 自动启用）；第二次断开 A2DP 报 1168"找不到元素"（服务记录已删）还被当失败弹 toast。修法三件套：① 1168 在关服务时一律幂等视为 absent（原仅 HFP）；② 断开判成功改为"服务无报错即可"（全 absent=本来就关着）；③ 新增**断开核实链** StartDownVerify：轮询真实链路 ~10s，没断→补关 AVRCP {0000110e} 再等一轮→仍不断→WARN + 气泡如实告知（放盒/手机侧断开），绝不弹窗。

## [1.9.11] - 2026-09-21

### Added
- **蓝牙栈自救（用户实测病例驱动）**：2026-09-21 晚用户四连反馈+完整日志确诊——连续 7 次连接 `BluetoothSetServiceState` 全部返回成功但链路 9s 未建立，与手机蓝牙/耳机放回盒/重启 App 全部无关，重启电脑立即恢复（且是系统开机自动恢复的连接，App 未发起）＝Windows 蓝牙栈卡死（旁证：BTHUSB 事件 18 每次开机必现，适配器存不了链接密钥的廉价 dongle；事发前系统连续运行 22.5h）。非代码 bug，但"只能重启电脑"体验不可接受。落地：同一设备连续 2 次链路失败后，经 WinRT Radio API 自动开关一次蓝牙无线电（等效手动开关蓝牙，无需管理员）并自动重连一次；一轮故障只自救一次防重启循环，期间用户任何新动作作废自救（audioVerifyGen 代数号），被拒/超时/PS 异常全部如实降级为"开关蓝牙或重启电脑"指引并落日志。PS 段全 ASCII 走 -EncodedCommand（B6/B8.9 规矩）。
- **连接后自动切到耳机麦克风（功能补齐）**：同日反馈"耳机连上了但默认麦克风还是电脑的"——排查确认 `OnConnectSuccess` 从未做过端点切换（Windows 新设备接入只自动切播放默认端，不切录音默认端）。落地：音频核实（AudioVerifyTick）通过后，WMI 按 PnP 实例名取该耳机录音端点 ID（`SWD\MMDEVAPI\{0.0.1.…}.{guid}`，0.0.1=录音端点，复用 AudioEndpointAlive 同款查询路数），经 `IPolicyConfig::SetDefaultDevice`（vtable 13，系统声音面板同款未公开接口）设为默认录音设备；a2dp-only 档位无录音端点则 INFO 跳过；失败只落 WARN 不弹窗。
- **设置面板新增两行开关**：「连接后切到耳机麦克风」「连不上时蓝牙自救」（均默认开启，键 auto_mic_switch / bt_rescue），rpc 新增 get/setmicswitch、get/setrescue。
- docs/05 新增 A5：蓝牙栈卡死病例全文（根因链 + 自救设计边界），防未来误诊成代码 bug。

### Fixed
- **两处"网上说行"陷阱被真机实测当场打回并修复**（老田式验收追问的功劳）：
  ① 自救 PS 初版用 `.GetAwaiter().GetResult()` 等 WinRT 异步——本机 PS5.1 实测抛 `__ComObject 不包含 GetAwaiter`（实例语法调不到扩展方法），换成久经考验的 AsTask 泛型反射模式并**真机实测通过**（`radio=蓝牙 state=On setstate(same)=Allowed`，调用链全走通且未改变状态）；② `FindCaptureEndpointId` 初版 SELECT 只投影 PNPDeviceID 却又读 ConfigManagerErrorCode——WMI 投影查询不返回未选列（AHK 真机实测抛 no property，生产代码会永远静默走 WARN 分支），补投影后实测能从真实端点取出 `{0.0.1.00000000}.{GUID}` 格式 ID。
- BtRadioRescue 的 PS 拼接首次编译另踩 B8.8 坑①（`""` 转义编译器不认），换 `` `" `` 后 oracle=0。

### 验证边界（如实标注）
- **已实测**：WinRT Radio API 调用链（枚举+同态设置，AsTask 模式）；音频端点 ID 格式假设（真机全量端点核对，0.0.1=录音/0.0.0=播放）；AHK 侧 IPolicyConfig COM 对象创建；WQL 端点查询（AHK 真机跑通）；设置弹窗三行开关无头截图+CSS 结构复查（复用生产类，dlg 限高内滚）；编译 oracle=0×2；桌面部署 boot v1.9.11×2。
- **待真机**：蓝牙无线电真实开关+自动重连（需栈卡死场景自然触发，设计上失败降级为指引）；SetDefaultDevice 真实切换（耳机当前已断开，端点不在场；COM 创建已验证，调用留待下次连接）。
- 本机环境备忘：录音端点里有 VoiceMeeter/变声虚拟设备全家桶，麦克风自动切换会把默认录音从虚拟设备切到耳机——这正是反馈用户的诉求，且设置里可关。

## [1.9.10] - 2026-09-20

### Fixed
- **问题反馈弹窗视觉重做（用户要求视觉复查；无头截图评审发现两处布局硬伤）**：
  ① 7 个类型 chips 与设备卡片的 `.chip`（40×40 固定尺寸）类名冲突，被压成小方块、文字竖排逐字折行不可读 → 问题反馈改用独立 `.tchip` 类，横排胶囊、可换行；② 1.9.8 声称的"弹窗限高+内部滚动"实为幻影（B8.7 第四例，全文件无 dlg max-height/overflow 规则），副标题四行长文与 chips 挤压重叠 → `.dlg` 全局补 `max-height:min(86vh,540px)+overflow-y:auto`（连带修好同样溢出的关于弹窗），副标题砍成一句，新增「① 什么问题？/② 补充说明」分节标题，选中 chip 加 ✓ 前缀，日志选项升级为卡片（标题+用途说明两行）。验证：Edge headless + chrome.webview mock 截图三态（默认/选中/关于弹窗）全部布局正常，编译 oracle=0，桌面部署运行零错误。

### Added
- **AirPods 5 口头反馈（2026-09-27 更正）**：当时推断“支持 LE Audio / 双模枚举无碍 / LE 音频协商导致故障”均缺少 Apple 规格与真机证据，不能作为兼容结论。Apple 只明确 Bluetooth 5.3 与非 Apple 蓝牙耳机用途；本应用的经典蓝牙枚举和 KS 音频端点路径没有 LE-only 覆盖。保留问题反馈入口以收集准确设备名称、阶段与日志；README 的 LE Audio 开关建议已撤回。
- **合并远端平行线**（origin/main v1.9.0~v1.9.9，27 commits）：代码取本地（远端尚带转义腐蚀伤：`64Utf16` 缺 B、SETTINGS_PATH/GatherLogTail 坏路径；其 0693e58 因 QY 44001 撤掉了文件上传，本地已修复 44001 真因）；吸收远端新贴纸托盘图标、宠物落地影、「找不到耳机」预设、AGENTS 单仓规约与完整版本史。上游 ChromuSx/BluetoothDeviceConnector 评估：fork 后主脚本仅加命令行参数（已有 UI 版），其余更新全在 Stream Deck 插件生态，与主程序无交集，不合并。
- **「提意见」与「问题反馈」原先拆成两个功能**（2026-09-27 改为仅在「关于捞鱼」保留轻意见，页脚主入口为可附日志的问题反馈）：
  - **提意见**（旧版页脚直达，当前移入「关于捞鱼」）：纯文本轻通道，fetch no-cors 直发 → powershell 兜底，不带日志。
  - **问题反馈**（页脚「🐞 问题反馈」直达新弹窗）：① 常见问题类型多选 chips（手机来回抢/连上没声音/连不上/断不开/界面托盘）；② 补充说明（可选，可不选类型直接写）；③ 自动附日志——文本消息带最近 50 行摘要（字节预算 ≤3900B，Node 单测通过）+ **完整日志文件（今天+昨天合并）经企微 upload_media 上传、以 file 消息发到群里可直接下载**（复选框默认勾选，可关）。链路：fetch 主通道发文本 + powershell HttpClient 上传文件；文件被安全软件拦时如实提示「摘要日志已带上，不影响定位」。上传链路端到端实测通过（44001 两根因均已修复：.NET 默认给 boundary 参数加引号企微不认；filename 闭合引号丢失）。
- **二维码灯箱（真正落地；1.9.8 声称过但全 git 历史无 lightbox 代码，同 B8.7 空头支票）**：关于弹窗三个二维码（粉丝群/赞赏码/表情包）点击弹出白底大图子页（最大 300px/56vh，自适应竖版图），带标题+副标题，点击任意处或 Esc 关闭，扫码后回到关于页。图片 src 复用小图的 data URI，built 体积零增长。
- **反馈 fetch 主通道（真正落地）**：前端 `fbSend` 先经 WebView2 引擎 `fetch` no-cors 直发企微 webhook（`text/plain` JSON，协议已联调验证 errcode:0；浏览器引擎联网不被安全软件拦），失败才降级 powershell 兜底（不带日志）。CHANGELOG 1.9.7 声称的三层通道此前同样只有第②③层，第①层从未在前端存在过（全 git 历史无 `no-cors`）。

### Fixed
- **/testpet 模式从未真正工作过**：`PetEnsure` 引用的 `wv2Fallback` 在 /testpet（auto-exec 前段执行）时尚未初始化 → UnsetError → 宠物 webview 创建失败、静默跳过全部演示（QA 路径长期失效无人察觉）。修复：`wv2Fallback := ""` 提前到 boot 日志后初始化。验证：`//testpet` 退出码 0、`pet bg readback=00000000`。附：命令行传 `/xxx` 参数会被 AHK 解释器吞掉，须写 `//xxx`。
- **GatherLogTail 日志路径缺分隔符**：`dir "app-"` 拼出 `...\logsapp-*.log` 永远 miss（v1.9.9 清 BEL 时同族矫枉过正）→ `getfblogs` 恒返回空。补回 `\`。
- **设置持久化从未生效**（用户实测发现）：`SettingWrite`/`SavePriority` 把 `FileDelete` 与 `FileAppend` 放在同一个 try 块——文件不存在时 `FileDelete` 抛 `TargetError` 整块跳过，**首次写入永远失败**。连带后果：connect_count 连接计数永远归零（求好评永远不触发）、自定义 feedback_webhook 存不下来、设备优先级排序首存即丢。改为先 `FileExist` 判断、两步各自 try，已用独立最小脚本双跑验证（修复前 readback=MISSING，修复后 readback=ok123）。
- **SETTINGS_PATH 缺路径分隔符**：v1.9.9 清除 BEL 字符时把 `\a` 连字面反斜杠一起删了，拼出 `...BluetoothDeviceConnectorapp_settings.ini`（无 `\`），设置会写到目录名拼接出的畸形路径。补回 `\app_settings.ini`。
- **index.html 转义实体化污染**（BEL 事故同族）：前端正则 `/[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]/g` 的转义序列被写成**真实控制字节**（NUL/VT/FF 等 7 个），浏览器语义碰巧等价所以功能正常，但源文件被 `file` 判为二进制——grep 静默失效、编辑器/AI 工具链全线翻车（本次实测就被它骗过一轮）。还原为纯 ASCII 转义文本并重建 index_built.html；docs/05 里的同类"实物展品"字节同步替换为 `<BEL>`/`<VT>` 可读标记，仓库源码文件恢复全文本。

## [1.9.9] - 2026-09-20（补录，当时漏更 CHANGELOG；其"chunked 投递"声称与实现不符，见 1.9.10）

> 注：远端 main 存在平行实现（0693e58：反馈预设点选填充 + 50 行日志 text 分块直发，遇企微 44001 后撤掉了文件上传）。2026-09-20 合并时以本地实现为准（类型多选+补充说明分离、摘要单条+完整日志文件上传、44001 真因修复），远端"找不到耳机"预设文案已吸收进问题反馈类型列表。

### Fixed
- 构建时把真实 APP_VERSION 烙进静态 ver 元素（旧占位符一直谎报 v1.6.0）。
- 转义污染清洗第一轮（B64Utf16 名称、settings/log 路径 BEL 字符、PS 路径 VT 字符）+ 反馈日志经 webview no-cors 分块投递。

## [1.9.8] - 2026-09-07

### Added
- **连接来回跳检测**：2 秒看门狗追踪各设备连接状态，120 秒窗口内翻转 ≥3 次 → 气泡+托盘提示「手机和电脑在抢耳机」+ 设备列表标注，5 分钟冷却；只提示不自动动作（自动重连会加剧抢占）。重连成功自动清除标注。
- **关于弹窗二维码点击放大**：灯箱（白底大图 + 标题 + 点击任意处/Esc 关闭）。
- **关于弹窗限高+内部滚动**：提意见展开/失败面板出现时弹窗不再超出屏幕，底部按钮永远可达。

### Fixed
- 横跳检测容器误用 Object（无 Has/__Item）导致后台每 2 秒刷错误（单日 5.9 万行日志）；冷却哨兵传 0 使 DateDiff 首触抛 ValueError —— 两处均改为 Map/空串哨兵（对抗审计发现）。

## [1.9.7] - 2026-09-06

### Added
- **关于捞鱼 v2**：近黑金星的「给项目点个 Star」一键直达卡；「提意见/反馈问题」内联输入框。
- **意见反馈三层通道**：① WebView2 前端 `fetch` no-cors 直发（浏览器引擎不被安全软件拦截，主通道）② 失败自动降级 powershell 后台发送（修复：`-EncodedCommand` 不支持尾随参数导致兜底从未生效，改为值内嵌 + PsStr 转义）③ 双通道全挂时失败面板给具体原因（网络拦截/限流/通道失效/错误码）+ 三条出路（重试 / 复制文字 / 去 GitHub 预填 issue）。
- **设置面板 + 开机自启动开关**（v1.9.5，本次随版发布）：默认关闭；注册表 Run 键实现，任务管理器可见可逆；被禁用时开关置灰并指路。

### Fixed
- 反馈 payload 带 UTF-8 BOM 被企微 API 拒收（HTTP 200 掩盖 errcode 40008）→ 改 UTF-8-RAW + 以响应体 `errcode:0` 判成功，不再被 200 假象欺骗。
- 反馈全文写入本地日志的隐私问题 → 只记长度。
- 发送防抖（飞行中忽略连点）、成功后清空草稿、25 秒前端超时兜底（任何后端异常不再永久转圈）。
- 意见文本超长截断不再切裂 emoji；C0 控制字符全量剥除（富文本粘贴不再被企微拒收误报）。
- 关于弹窗二维码行溢出、双黑按钮打架、字符图标与 SVG 混用等对抗评审修正。

## [1.9.6] - 2026-09-06

### Added
- **关于捞鱼 v2：Star 卡 + 内联意见反馈**。Star 卡（近黑底金星）一键直达仓库；「提意见」展开内联输入框，一键直发开发者企业微信群机器人（webhook 存于 app_settings.ini 的 feedback_webhook，可随时换 key）——零注册零跳转。未配置 webhook 时自动降级为打开预填好的 GitHub issue。字数计数同步、发送 busy 防重、成功态整卡换肤。
- **对抗评审三处修正落地**：二维码行溢出修复（对齐线归位）；发送键金色化（消双黑打架）；★💬→▾ 四处字符图标统一为 SVG 描边语言 + 计数器同步 + 展开态激活感 + 垂直节奏 12/16 网格。

## [1.9.5] - 2026-09-06

### Added
- **设置面板 + 开机自启动开关**（默认关闭）：页脚新增「⚙ 设置」，开关走 HKCU Run 键（任务管理器→启动应用 可见可逆，免管理员）。兼容迁移：旧版启动文件夹快捷方式存在即视为已开启，切换时统一迁移到注册表，避免双开。若被安全软件/任务管理器禁用（StartupApproved 禁用标志），开关置灰并如实提示去哪重新开启——不假装生效。

## [1.9.4] - 2026-09-05

### Added
- **Honest connect v2 (user-discovered tuning)**: connect now disconnects first, waits 400ms, then re-enables services — clearing half-dead links (user empirically confirmed this raises real success rate). After service toggles, the app polls the REAL link state (`fConnected` via fresh enumeration) for ~9s: only then does it report 已连接; timeout = honest 「没能连上」 with likely causes. Kills the "Beats 放得远远的也报成功" lie. New `linkok`/`linkfail` events; star-ask now counts verified connects only.

### Changed
- **UI v2.1 (two adversarial-review rounds, direction: 简约/更黄/典雅动画)**: flat bright-yellow orb (#FFC53D) with dark-ink text (WCAG ~9:1) replacing the pseudo-3D brown ball; halo pulse moved to a compositor-friendly ::after; device cards slimmer (12px radius, neutral chips/tags — yellow now appears ONLY on the orb); ▲▼/delete revealed on hover with spring easing (rest state 30% visible, :focus-within fallback, fixed dead :active rule); orb hint no longer repeats the orb text; duplicate apple/other tag removed; modal buttons flattened (primary = near-black, no more brown gradients/inset highlights); pet window recomposed (bigger character, ground shadow, cream speech bubble top-right with tail).

## [1.9.3] - 2026-09-05

### Changed
- **Sticker refresh (curated from 100+ 弹 5-star rated stickers)**: tray icons now use a consistent girl character across states — 未连接=发呆, 已连接=抱爱心(green ring), 连接中=奋笔疾书+spinner; new modal faces: star-ask=委屈求助, delete=招手; new assets face_plead/face_happy/face_peek reserved for toasts.
- **UI review quick wins** (adversarial review scored usability 6.5 / aesthetics 7): orb has static default content (no more dead empty ball while fetching); badge now states 未连接/已连 N 台 with sage-green active tint; list fetch failure renders an error + retry link; toast duration scales with text length (up to 8s); priority label shows on every row and the orb hint names the exact next device; device name+tags flow inline (no 108px reserved dead space); ▲▼ buttons enlarged to 28px; footer drops the duplicate version; min-button glyph and connected-state text color fixed for contrast; pet bubble gets a tail pointing at the character.

## [1.9.2] - 2026-09-05

### Fixed
- **Updater honesty (360-class AV interception)**: the update swapper's file-replace can be silently blocked by security software (reproduced live: 360安全卫士 denies write/delete on the running exe even from a normal user token). The swapper now runs every step with `-ErrorAction Stop`, writes an `update_result.txt` receipt (ok/fail+reason), and the app verifies the receipt on next boot — success shows a confirmed toast, failure honestly says 「上次自动更新没完成（多半被安全软件拦截），仍在旧版本」 with the trust-folder fix. No more fake "更新成功" followed by a silent old-version restart. The in-app progress text also no longer claims completion before the swap is verified.

## [1.9.1] - 2026-09-05

### Added
- **Audio-grab verification** (honest connect): after a successful Bluetooth connect, the app polls the device's audio endpoint (WMI `Win32_PnPEntity`, class `AudioEndpoint`) for ~9s. Endpoint up → toast 「🎧 音频已切到电脑」; never up → pet fail pose + device row shows 「已连接 · 音频被手机占用」 + tray tip with the fix (pause phone music, click connect again). Kills the "shows 已连接 but audio still on the phone" trap: Windows has no API to arbitrate AirPods' active audio source (Mac-style "follow whoever plays" is impossible), and when the phone holds the A2DP stream the endpoint never comes up on PC — now the app says so instead of pretending. Also observed: if the PC stays silent after grabbing, AirPods multipoint hops back to the phone on its own.

### Fixed
- Latent bug: AHK-side `toast` events (update-check results) were pushed but never handled by the front-end — `window.__event` now routes them.

## [1.9.0] - 2026-08-27

### Added (adopted from the personal component library: 共享/tools/软件开发)
- **Update UX completion** (自适应更新检测 spec): proxy tip for CN users in the update dialog; failure path now shows a one-click "打开发布页" fallback button (new `openrelease` bridge).
- **Star-ask component** (不打扰用户的求好评 spec): after the 10th successful connect (and every 50 after), a gentle card asks for a GitHub star; dismissed = 15-day cooldown, tracked in `app_settings.ini` (`stardone`/`openrepo` bridges).

### Fixed
- **Landing page restored (rollback)**: an accidental push from a diverged local copy had replaced the interactive landing page (v2.x: clickable app-window mock with connect states / priority sorting, pet sprite demo, tray cards) with a simplified static version (-602 lines). Rolled back to the v2.2.0 interactive page and bumped its `PAGE_VER` to 2.2.1 so cached visitors auto-refresh back. Root cause + prevention rules documented in docs/05 B7.
- **v1.9.0 GitHub Release published** — the tag had been pushed without a release, so in-app update checks and the landing version chip still saw v1.8.4 as latest. Initial publish attached a bare `AirPodsBuddy.exe`, breaking the landing-page download link (404) since both it and the in-app updater expect the asset name `AirPodsBuddy-Windows.zip`; the correctly-structured zip (exe + 使用说明.txt, same layout as v1.8.4) was uploaded and verified.


## [1.8.4] - 2026-08-25

### Fixed (WebView2 Runtime 缺失自愈——0x80070002 不再劝退新手)
- **根因**：WebView2 控件**不复用**用户已装的 Edge 浏览器（只认 WebView2 Runtime 或 Edge Beta/Dev/Canary 通道）。精简系统/服务器镜像/被"优化工具"清理过的机器上 Runtime 常缺失 → 启动即 0x80070002"找不到文件"报错退出。旧提示"请安装微软 Edge"是误导——装了也没用（2026-08-25 在一台装着 Edge 151 的机器上实证：Edge 在、Runtime 无、照样报错）。
- **自愈流程**：启动时用官方 API `GetAvailableCoreWebView2BrowserVersionString` 探测 → 缺失则询问并自动下载微软官方 Evergreen Bootstrapper（约 2MB）`/silent /install` 静默安装后自动继续 → 断网/用户拒绝/UAC 被拒时**降级直接借用本机 Edge 目录**当运行时（同一套内核）→ 全失败才弹手动指引（一键打开官方下载页，文案明确说"装 Edge 浏览器是没用的"）。宠物窗口（PetEnsure）同样吃到降级目录。
- **顺手排掉的隐形炸弹**：AHK v2 `DllCall` 输出参数必须传 VarRef（`"ptr*", &info`）；传值（`info := 0`）**不报错但指针永远不回填**——若未测试直接发布，探针会在**有**运行时的机器上误报缺失、每次开机弹修复窗（函数级测试实证：hr=0 成功但指针为空）。已记入 docs/05 C 节。

### Changed
- 构建工具链（便携 AutoHotkey v2 + Ahk2Exe，均在 `tools/`，gitignore）在本副本就位，Ahk2Exe 编译参数与 docs/02 §7 一致（`/silent /compress 0`）。

## [1.8.2] - 2026-08-19

### Fixed (pet popup, all four user reports; subagent with empirical verification)
- **Missing frames**: the spritesheet crop kept only column 0 (192px) of the 8-column atlas — every frame beyond the first rendered blank. Re-cropped full width (1536x1248) and corrected `background-size`; all 35 used frames verified non-empty per alpha count.
- **True transparency, no background**: the white came from the AHK Gui surface + the white card (WebView2 `DefaultBackgroundColor=0x00000000` actually works in HWND mode). White card removed; sprite now floats on the desktop like the original Codex pet, with a small dark translucent status bubble. Full-window magenta color-key was tested and rejected (DirectComposition bypasses LWA_COLORKEY).
- **Size halved**: window 300x420 -> 200x260 logical, sprite 192x208 -> 120x130.
- Latent bug: `/testpet` ran before pet globals were initialized (UnsetError swallowed by OnError broke the ready handshake) — guarded with IsSet().

## [1.8.3] - 2026-08-24

### Changed
- **Repository renamed**: `BluetoothDeviceConnector` → `AirPods-Windows` (a name people can actually find). `UPDATE_API` / `RELEASE_PAGE` now point at the new repo directly instead of relying on GitHub redirects.
- All download/source links updated (README, landing `index.html`, product page `airpods-buddy.html`; download buttons now deep-link the zip asset).
- **First release since v1.1.2**: ships every fix from v1.2.0–v1.8.2. Most importantly for existing users, this kills the boot-time error dialog — *"This value of type String has no property named Result"* roughly 3.5 s after every launch — caused by the leftover `[vp2]` diagnostic probe in v1.1.2 (removed in v1.2.0). Existing installs auto-update; the popup never meant the app was broken.

## [1.8.1] - 2026-08-19

### Fixed
- **Tray left-click dead (finally, evidence-based)**: `A_TrayMenu.Click := 1` is v1 syntax; v2's property is `ClickCount`. Assigning the wrong name silently creates a plain property (no error), leaving the real threshold at double-click. A/B-verified via UIA-simulated real clicks (subagent). One-line fix.
- **noise_mode.ps1 rewritten** (subagent): byte-reversed MAC from AHK normalized, 12-byte payload, AAP handshake packet before the command, two marshaling crashes fixed, PSM 0x1001 + SDP fallback chain, full step-by-step diagnostics to noise_debug.log.

### Known limitation (documented honestly)
- Native noise control is **blocked by Windows itself**: user-mode Winsock L2CAP is non-functional (even bind() fails with 10050; corroborated by MagicPods shipping a kernel driver for exactly this). The menu entry now explains this and points users to MagicPods instead of a misleading generic error.


## [1.8.0] - 2026-08-19

### Changed
- **Apple-style redesign by a clean-context subagent** (per user request): cream/yellow-white palette (#FBF9F4 base, honey #D4A967 accents), macOS-grade cards (16px radius, hairline border, restrained shadows), Big Sur capsule buttons, sage-green connected state; all cutesy decorations (polka dots, clouds, stars, sticker tilt) removed; long device names now truncate with ellipsis while tags stay in a fixed right column.

### Fixed
- **Connection state always read as disconnected (the big one)**: Windows fills the BLUETOOTH_DEVICE_INFO flag fields with bit values (connected reads 32, remembered 16, authenticated 8 — verified against live connected AirPods), but the code compared , so every check failed. Now any nonzero value counts as true. This also explains the seemingly-dead tray left-click: the action fired, but the icon (same detection), the pet popup (off-screen), and the UI all reported nothing — every feedback channel was broken at once.


## [1.7.1] - 2026-08-19

### Fixed
- **Pet popup flew off-screen on 150% DPI**: mixing physical pixels (A_ScreenWidth) with logical Gui.Show coordinates multiplied the offset by the scale factor, leaving only a corner visible. Positioning now uses a pure physical chain (SPI work area -> GetWindowRect -> SetWindowPos), verified fully visible 16px from the screen corner.


## [1.7.0] - 2026-08-19

### Added
- **Native noise-control switching (off / ANC / transparency / adaptive)**: tray right-click → "🎧 降噪/通透模式" now directly switches the mode via Apple's private L2CAP service (`74ec2172-…`, command `0x0D`), implemented from scratch with PowerShell + Winsock (`tools/noise_mode.ps1`, embedded into the exe). Protocol facts from the librepods reverse-engineering docs (credited in README). Falls back to a toast explaining why if the earbuds aren't connected or don't support it. `/testnoise` CLI mode for QA.
- Note: needs the earbuds connected over Bluetooth Classic; verified plumbing end-to-end except the final write (no connected buds on the dev machine at build time).


## [1.6.0] - 2026-08-19

### Fixed
- **Tray left-click dead**: the default menu item name (with full-width parens) failed to match and the swallowed error silently disabled single-click activation; now set via a shared variable with try/catch logging.
- **Pet popup rendered blank**: the pet WebView2 was created on a hidden window — the same IsVisible=false suspension bug as the original main-window white screen (pitfall C in docs/05, now bitten twice). `PetShow` now re-fills bounds and forces `IsVisible := true`; background transparency is verified via a readback log line.

### Added
- **Kawaii restyle** (user request): blush-pink candy design — cream→blush gradient with polka dots, drifting clouds and twinkling stars, sticker cards (white borders, slight tilt), candy orb button with rotating dashed ring and gloss, pink-tinted shadows, hand-drawn squiggle section title, sticker tags. All functionality unchanged.
- **Noise-control menu entry (experimental)**: tray right-click → "🎧 降噪/通透模式…". Windows cannot switch AirPods ANC natively (Apple AAP over BLE); the entry detects installed helpers (MagicPods-Windows / librepods-windows) and launches them, otherwise points to the recommended project.


## [1.5.0] - 2026-08-19

### Added
- **Star Pudding pet popup** (user request, the "moe" upgrade): clicking the tray icon now pops out the 星星布丁 girl from the bottom-right corner — waiting pose + "连接中…" while connecting, jumping + hearts + "连上啦！💕" on success, waving "已断开 💤 拜拜~" on disconnect, deflated "没连上 QAQ" on failure. Transparent always-on-top no-activate WebView2 window with spring pop-in/fade-out.
- Assets pipeline: `webui/build_pet.ps1` inlines the pet spritesheet (cropped 6-row atlas from `~/.codex/pets/xingxing-pudding`, 52KB webp) into `webui/pet_built.html`; frame durations follow the hatch-pet spec.
- `/testpet` CLI mode: cycles all five popup states for QA/screenshots.
- petready handshake so the first state is never lost to page load.


## [1.4.0] - 2026-08-19

### Added
- **Three-state tray icons with curated sticker faces** (Mac parity, user request): disconnected = 可爱 face on cream base, connected = 心动 face on green ring, connecting = 加油 face + 6-frame rotating-arc spinner. Regenerate via `assets/make_tray_icons.ps1`. Supersedes the v-unreleased two-frame blink on Windows (same intent, richer states).
- **Independent tray watchdog (2s)**: tray state no longer depends on the web UI's `statuspoll` — hidden WebView2 windows get throttled timers, which previously stalled icon updates.
- Centralized busy-state: `DoAction` now wraps every path (tray left-click, menu, UI buttons) in `SetTrayLoading(true/false)`.


## [Unreleased]

### Added
- **Connecting busy-state (both platforms)**: headset connect takes a few seconds and users re-clicked because nothing seemed to happen. Mac now shows a braille spinner in the menu bar ("连接中…"), ignores clicks mid-operation, and runs Bluetooth work off the main thread so the UI never freezes (it used to block up to 8s). Windows blinks the tray icon between on/off states with an "操作进行中…" tooltip during `DoAction` (covers both tray clicks and UI buttons). Note: Windows tray left-click toggle already exists since v1.3.1 (`A_TrayMenu.Default` + `Click := 1`); if it doesn't work on the Windows machine, the running exe is stale — rebuild with `compile_autohotkey.ps1` after `git pull`.
- **Dev/test launchers**: double-clickable `mac/AirPodsBuddyMac/run.command` (auto incremental build + launch, keeps window open on failure) and `run.bat` (root, detached-start of `dist/AirPodsBuddy.exe` respecting pitfall B1). These are for daily development; unified packaging (.app/DMG + Windows installer) comes at release time per roadmap.

### Fixed (macOS)
- **Left-click toggle stuck on "connect"** (real-device bug): the toggle branched on `Watchdog.armed` instead of the headset's actual connection state, so with the watchdog pref off the icon stayed 💤 forever and left-click could never disconnect (user's log showed 6 consecutive `toggle → connected`). Toggle and icon now treat `armed || isConnected` as connected.
- **Mac first successful build**: `swift build -c release` passes on a real Mac (arm64). Two scaffold bugs fixed: `CFString("")` is not constructible in Swift (→ `var name: CFString = "" as CFString`), and `Watchdog.tick()` was `private` while `StatusBarController` calls it on startup (→ `internal`). Smoke test passed: app boots, writes to `~/Library/Logs/AirPodsBuddyMac.log`, zero popups. Real-AirPods field testing (connect / anti-hijack / output lock) still pending — see `docs/06`. Also added `mac/AirPodsBuddyMac/.build/` to `.gitignore`.

## [1.3.1] - 2026-08-19

### Fixed
- **Window dragging (take 2)**: the `WM_NCLBUTTONDOWN` bridge was blocked by WebView2's mouse capture; replaced with a manual drag loop (`GetCursorPos` + `SetWindowPos` while LButton held) which works regardless of capture.

### Added
- **Tray left-click toggle**: single left-click on the tray icon now toggles connect/disconnect (menu moved to right-click only) — one step instead of two.
- **Tray status icons**: disconnected = original pudding icon, connected = green-ring pudding (`assets/star_pudding_on.ico`, generated via `make_ico.ps1`); icon and tooltip update on state change.
- **macOS variant started**: `mac/AirPodsBuddyMac` Swift menu-bar app scaffold — left-click toggle, emoji state icons, and an anti-hijack watchdog (reconnects the AirPods and re-locks CoreAudio default output every 2s; only a user-initiated disconnect stops it). Reuses upstream's IOBluetooth core. See `mac/README.md` (not yet compiled — no Mac on the dev machine).

## [1.3.0] - 2026-08-19

### Added
- **Window dragging**: grab the top bar / header to move the borderless window (JS bridge → `WM_NCLBUTTONDOWN`).
- **Device priority system**: reorder devices with ▲▼ per card (persisted to `device_priority.txt`); "one-click connect" (tray & hero orb) now follows this user-defined order; Apple devices (AirPods/Beats) sort ahead of others by default, others get an "其他" tag.
- **Hero orb**: big circular 3D connect button showing the current priority target; tap to connect/disconnect.
- Rounder, more minimal UI: circular 3D action buttons, pill cards (radius 22), squarer window (460×600), Esc closes modals.
- **Proper app icon**: `star_pudding.ico` embedded at compile time — tray/taskbar now show the pudding avatar instead of the default "H".

### Fixed
- `TypeError: Expected a Number but got a String` in device sorting — AHK v2 `<` is numeric-only; use `StrCompare` for name ordering.
- Device JSON was silently truncated (multi-line juxtaposition doesn't continue statements in v2) — single-line concatenation.

## [1.2.0] - 2026-08-19

### Fixed
- **White screen on launch**: WebView2 controller created on a hidden window starts with `IsVisible=false`, suspending rendering while page JS keeps running. Now `SyncWebView()` re-fills bounds and forces visibility on every show/resize.
- **AHK error dialog popups**: a diagnostic timer accessed `.Result` on a Promise-resolved string, causing unhandled rejection dialogs. Diagnostics removed in favor of the new logging system.
- **Device list never rendered**: `Reply()` injected bare JSON so the frontend `JSON.parse()`d already-parsed objects ("[object Object]" errors every 4s). All non-literal payloads are now wrapped with `JsonStr()`.
- **App exited on window close** instead of staying in tray: added `Persistent`.

### Added
- Logging system: daily files under `<exe dir>\logs\`, 7-day retention, three-level write fallback (UTF-8 → CP0 → OutputDebugString) so logging can never crash the app.
- Global `OnError` trap: uncaught errors are logged silently instead of popping dialogs on the user's face.
- Frontend forwards `window.onerror` / `unhandledrejection` to the AHK log (`[JS-ERROR]` entries).
- WebView2 creation retries 3× (works around transient AV interference `0x800704C7`).
- `doc/` knowledge base (progressive disclosure) for humans and AI assistants.

### Changed
- Replaced v1-only `EnvSub` with `DateAdd` (v2 has no EnvSub — undefined function calls fail script load silently).

## [1.1.0.1-beta.2] - 2026-07-12

### Fixed
- Include the `ws` runtime dependency in CI-built plugin bundles. Beta 1 could not start on either Windows or macOS and left the Property Inspector on “Detecting devices…”.

### Added
- Experimental macOS 13+ support for the Stream Deck plugin through a native universal Swift helper.
- macOS CI build, parser tests, and an installable beta artifact for hardware testing.

### Changed
- The Stream Deck runtime now selects the Windows or macOS Bluetooth helper automatically.
- System feedback sounds and Bluetooth setup text are platform-aware.

## [1.0.5.0] - 2026-05-31

### Fixed
- **Speaker-only devices now connect** (e.g. Amazon Echo Dot, Bluetooth speakers). Connecting no longer aborts when a device lacks the Handsfree (HFP) profile; each audio profile is toggled independently and the action succeeds if at least one connects.
- **Device names with special characters** no longer break the command — the helper executable is now invoked with an argument array instead of a shell string.
- **Button no longer gets stuck on "Connecting"** when the helper returns unexpected output.
- Standalone script: added a retry cap that previously allowed an infinite loop on unsupported devices.

### Added
- **Device picker** in the Property Inspector — choose a paired device from a dropdown instead of typing its exact name.
- **Live connection state** — the key reflects the device's real connection status when it appears (survives Stream Deck restarts).

### Changed
- Disabled Node debug mode in the published manifest.
- Slimmed the packaged plugin to the runtime dependency only.

## [1.0.4.0] - 2025-12-17

### Fixed
- Resolved disconnect issues and multiple-instance errors for the Marketplace submission.

## [1.0.1] - 2025-12-06

### Changed
- **Compiled AutoHotkey script to standalone executable** - Plugin now uses `BluetoothConnector.exe` instead of runtime + script
- **Improved startup performance** - No script parsing overhead
- **Simplified package structure** - Single executable instead of two files

### Removed
- AutoHotkey64.exe runtime (no longer needed)
- bluetooth_connector.ahk script file (compiled into .exe)

## [1.0.0] - 2025-12-06

### Added

#### Stream Deck Plugin
- **Initial Stream Deck plugin release** - Connect/disconnect Bluetooth devices with a single button press
- **Visual state indicators** - Button shows different states with colored overlays:
  - Disconnected (default icon)
  - Connecting (orange dot)
  - Connected (green dot)
  - Error (red dot)
- **Toggle functionality** - Press once to connect, press again to disconnect
- **Audio notifications** - Windows system sounds for success and error states
- **Visual notifications** - Temporary text display on button ("Connected!", "Disconnected!", "Error!")
- **Multi-device support** - Add multiple plugin instances for different Bluetooth devices
- **Configurable device name** - Set target device in Property Inspector
- **AutoHotkey v2 migration** - Migrated script from v1 to v2 for better performance

#### Core Features
- Bluetooth device connection via Windows Bluetooth API
- Support for audio devices (Handsfree and AudioSink profiles)
- CLI support for automation and integration

### Technical Details
- Built with TypeScript and Node.js
- Uses Stream Deck SDK v2
- AutoHotkey v2 for Windows Bluetooth control
- WebSocket communication between Stream Deck and plugin
- State management for connection tracking

### Package Contents
- Stream Deck plugin with all icons
- AutoHotkey runtime and script
- Property Inspector for configuration
- Complete documentation

---

## [Unreleased]

### Added
- The standalone AutoHotkey script now supports configurable `connect` and `disconnect` actions plus `a2dp` and `a2dp-hfp` audio profiles through editable defaults or command-line arguments.

### Changed
- Stereo-only standalone connections explicitly disable Hands-Free before enabling A2DP, while combined mode preserves the previous stereo-plus-microphone behavior.
- The standalone script now uses the same bounded retry and speaker-only compatibility rules as the Windows helper bundled with the Stream Deck plugin.

### Planned Features
- Configurable connection timeout
- Custom sound notifications
- Auto-reconnect on connection loss
- Connection history and logging

## [1.1.0.5] - 2026-08-06

### Added
- After a successful Windows connection, the plugin now selects and verifies the matching default playback endpoint. With the combined A2DP + HFP profile, it also attempts to select and verify the device's microphone when Windows exposes one.

### Fixed
- Switching Bluetooth targets no longer leaves Windows audio routed to the previously active device.
- Migrating a key from the implicit legacy default device now preserves that device as the pending handoff target, so it is disconnected before the newly selected device connects.

## [1.1.0.4] - 2026-08-06

### Added
- Changing the device assigned to a Stream Deck key now creates an exclusive handoff: the next press disconnects that key's previous audio target before connecting the newly selected one.

### Fixed
- Rapid Property Inspector changes no longer race plugin-side handoff updates or restore an older device selection.
- Connect/disconnect operations no longer report success when one exposed Bluetooth audio service failed to reach the requested state.
- macOS helper failures now preserve `stderr` details for accurate not-found handling and diagnostics.
- Delayed visual-feedback timers can no longer overwrite a newer action or settings state.

## [1.1.0.3] - 2026-08-06

### Fixed
- A2DP-only connections no longer show an error when Windows reports `ERROR_NOT_FOUND` for an already unavailable Hands-Free profile.

## [1.1.0.2] - 2026-08-06

### Added
- Stream Deck keys can now select **Stereo only (A2DP)** or **Stereo + microphone (A2DP + HFP)** on Windows.

### Changed
- Stereo-only connections explicitly disable Hands-Free before enabling A2DP, while existing keys without the new setting retain their combined-profile behavior.
- Stereo-only keys reconcile A2DP on their first press when Windows reports only a device-wide Bluetooth connection.
- Updated the bundled `ws` runtime dependency to 8.21.2.

### Fixed
- Manual helper launches without an attached console now return cleanly instead of showing an AutoHotkey invalid-handle dialog.



