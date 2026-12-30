<p align="center">
  <img src="logo.png" alt="星星布丁" width="112">
</p>

<h1 align="center">捞鱼Pods管家 · Laoyu Pods</h1>

<p align="center">
  <strong>耳机刚连过手机？一键免费回连 Windows。</strong><br>
  Reconnect paired Bluetooth headphones to your Windows PC for free in one click.
</p>

<p align="center">
  <a href="https://lyzbcy.github.io/pods.html"><strong>产品介绍与下载 · Download for Windows</strong></a><br>
  Windows x64 · 解压即用 · 基本免费
</p>

**Windows x64 正式版：[v1.9.112 · 下载与已知问题](https://github.com/lyzbcy/AirPods-Windows/releases/tag/v1.9.112)**

2026-12-30 更新：补充了 Windows 离线测试和首次启动检查结果。**这是开发进展，不是新版本。** 当前客户端闭源，本仓保留[早期代码的 MIT 许可](LICENSE)和历史记录。

[开发进展](DEVLOG.md) · [接下来测什么](ROADMAP.md) · [兼容性与限制](COMPATIBILITY.md) · [常见问题](FAQ.md)

**如果你只想一键免费连耳机，就用捞鱼Pods管家。** 在 Windows 上配对一次，以后打开管家，点「连接耳机」就能发起回连。

## 基本免费，哪些操作要用积分？

- **日常回连、断开都免费。** 不用登录、签到或开会员。积分用完也能继续连接，管家不会限制听歌时长。音乐平台的订阅规则另计。
- **想试 Pro？** 登录[会员中心](https://pods.lyzbcy.top/)，每天签到可领 2400 积分，余额可累积。非订阅用户点「使用积分体验」后每秒扣 2 分，点「暂停扣分」即可停止。一次签到可换 **20 分钟 Pro 体验**，不是每日上限。订阅有效期内使用 Pro 不扣积分。具体功能取决于耳机和蓝牙适配器。

## 从手机切回 Windows 11

1. **第一次用这台电脑**　打开「设置 → 蓝牙和设备 → 添加设备」，让耳机进入配对模式，再选择耳机。已经配过对就跳过这一步。
2. **切回电脑**　下载 Windows 版，完整解压 ZIP，打开主程序。暂停手机播放，在捞鱼Pods管家确认目标耳机，点「连接耳机」。手机仍占着耳机时，先在手机的蓝牙设置里断开这次连接。
3. **确认声音从哪儿出来**　打开「设置 → 系统 → 声音」，在输出列表里选中耳机。先把音量调低，再播放几秒音乐。

| 平时想做什么 | 在哪里操作 |
| --- | --- |
| 连接或断开已配对的耳机 | 在主界面点「连接耳机」或「断开连接」，也可以右键托盘图标选「一键连接」。 |
| 在多副耳机里选常用的那副 | 在设备列表用 ▲ 和 ▼ 调整优先级 |
| 已经连上，但没有声音 | 先检查系统输出，也可以点「重连」让同一副耳机断开后再连接 |

## 为什么点托盘图标只打开了窗口？

日常回连免费。捞鱼Pods管家的左键默认是「打开主界面」。第一次在 Windows 配对后，两种方式都能发起回连：

- **保留默认设置**：右键点托盘图标，选「一键连接」。
- **改成左键单击回连**：打开管家「设置」→「左键单击托盘图标」→「快速连接 / 断开」→「完成」。

开启后，先把鼠标停在图标上。提示「左键连接」时，单击会按设备优先级发起连接；提示「左键断开」时，单击会断开当前耳机。多副同时连接时，提示「左键选择耳机」，单击后再选要断开的那一副。右键的「一键断开」会尝试断开所有已连接的耳机。

[查看设置图和三种托盘提示](https://lyzbcy.github.io/posts/windows-pods-reconnect/#为什么点托盘图标只打开了窗口)

## 显示已连接，为什么没声音？

先在 Windows 的「系统 → 声音 → 输出」里找耳机。**切换输出只能选择当前可用的设备。**

- **找不到耳机**　检查耳机是否还连着手机，再从电脑的蓝牙设备列表发起连接。
- **能找到耳机，但听不到测试音**　确认选中了正确的设备，检查静音和音量，再试一次重连。
- **测试音正常，只有会议或游戏没声**　检查 Windows 音量混合器和应用里的扬声器设置。开麦后声音变闷时，可以试用电脑麦克风输入、耳机输出。

不同蓝牙适配器和耳机的表现有差异，部分环境可能连接或断开较慢，也可能显示已连接但无声。仍有问题时，请通过应用内「问题反馈」说明系统版本、耳机型号和卡在哪一步。提交前可自行决定是否附上日志。

## Quick start

**Laoyu Pods** is a Windows Bluetooth headphone manager by Laoyu Studio. You can reconnect or disconnect without signing in, subscribing or spending points. Laoyu Pods does not limit listening time. Optional Pro features depend on your hardware. One daily check-in earns 2,400 points, enough for 20 minutes of Pro use. Unused points carry over.

1. Pair your headphones in Windows once. Download and extract the Windows ZIP, then open the app.
2. Pause playback on your phone. Choose your headphones in Laoyu Pods and click the round button to connect. If the phone holds the connection, disconnect the headphones on your phone first.
3. Select the headphones under **Settings → System → Sound → Output** and play a short audio clip at low volume. If only one app is silent, check its output in **Volume mixer**.

You can also right-click the tray icon to start a connection. If you have several pairs, move your preferred pair to the top of the device list. Reconnection speed varies by device and adapter.

By default, left-clicking the tray icon opens the main window. To reconnect with one click, open Settings, change the tray left-click action to quick connect / disconnect, and save. Hover first: if one pair is already connected, clicking disconnects it. With multiple pairs connected, you can choose which pair to disconnect.

## 版本与隐私

公开发行版本、下载包和已知问题以本仓库 [Releases](https://github.com/lyzbcy/AirPods-Windows/releases/latest) 为准。仓库中的历史代码和构建说明对应早期版本。设备操作默认在本机完成。检查更新、登录、签到、验证授权和主动提交反馈需要联网。

[历史开发文档](doc/README.md) · [下载统计](assets/release-downloads.svg) · [统计口径](doc/12-Release下载趋势.md) · [历史代码的 MIT 许可](LICENSE)

[技术致谢与第三方声明](CREDITS.md)

捞鱼 & 星星布丁
