<p align="center">
  <img src="logo.png" alt="星星布丁" width="112">
</p>

<h1 align="center">捞鱼Pods管家 · Laoyu Pods</h1>

<p align="center">
  <strong>耳机刚连过手机？点一下，把蓝牙耳机切回 Windows。</strong><br>
  Reconnect paired Bluetooth headphones to your Windows PC in one click.
</p>

<p align="center">
  <a href="https://lyzbcy.github.io/pods.html"><strong>产品介绍与下载 · Download for Windows</strong></a><br>
  Windows x64 · 免安装 · 基础连接免费
</p>

## 从手机切回 Windows 11

捞鱼Pods管家是捞鱼工作室做的 Windows 蓝牙耳机管理工具。如果你经常在手机和电脑之间换着听，可以把常用耳机排在第一位，之后直接从托盘发起连接。

1. **第一次用这台电脑**　打开「设置 → 蓝牙和设备 → 添加设备」，让耳机进入配对模式，再选择耳机。已经配过对就跳过这一步。
2. **切回电脑**　下载 Windows 版，完整解压 ZIP，打开主程序。暂停手机播放，在捞鱼Pods管家确认目标耳机，点主界面的圆形连接键。手机仍占着耳机时，先在手机的蓝牙设置里断开这次连接。
3. **确认声音从哪儿出来**　打开「设置 → 系统 → 声音」，在输出列表里选中耳机。先把音量调低，再播放几秒音乐。

| 平时想做什么 | 在哪里操作 |
| --- | --- |
| 连接或断开已配对的耳机 | 单击 Windows 托盘图标，或用主界面的连接键 |
| 在多副耳机里选常用的那副 | 在设备列表用 ▲ 和 ▼ 调整优先级 |
| 已经连上，但没有声音 | 先检查系统输出，也可以点「重连」让同一副耳机断开后再连接 |

## 显示已连接，为什么没声音？

先在 Windows 的「系统 → 声音 → 输出」里找耳机。**切换输出只能选择当前可用的设备。**

- **找不到耳机**　检查耳机是否还连着手机，再从电脑的蓝牙设备列表发起连接。
- **能找到耳机，但听不到测试音**　确认选中了正确的设备，检查静音和音量，再试一次重连。
- **测试音正常，只有会议或游戏没声**　检查 Windows 音量混合器和应用里的扬声器设置。开麦后声音变闷时，可以试用电脑麦克风输入、耳机输出。

不同蓝牙适配器和耳机的表现有差异，部分环境可能连接或断开较慢，也可能显示已连接但无声。仍有问题时，请通过应用内「问题反馈」说明系统版本、耳机型号和卡在哪一步。提交前可自行决定是否附上日志。

## Quick start

**Laoyu Pods** is a Windows Bluetooth headphone manager by Laoyu Studio. Basic connection controls are free.

1. Pair your headphones in Windows once. Download and extract the Windows ZIP, then open the app.
2. Pause playback on your phone. Choose your headphones in Laoyu Pods and click the round button to connect. If the phone holds the connection, disconnect the headphones on your phone first.
3. Select the headphones under **Settings → System → Sound → Output** and play a short audio clip at low volume. If only one app is silent, check its output in **Volume mixer**.

Use the tray icon to connect or disconnect. If you have several pairs, move your preferred pair to the top of the device list. Reconnection speed varies by device and adapter.

## 版本与隐私

公开发行版本、下载包和已知问题以本仓库 **Releases** 为准。仓库中的历史代码和构建说明对应早期版本。设备操作默认在本机完成。检查更新、登录、签到、验证授权和主动提交反馈需要联网。

[历史开发文档](doc/README.md) · [下载统计](assets/release-downloads.svg) · [统计口径](doc/12-Release下载趋势.md) · [MIT 许可](LICENSE)

## 致谢

感谢 [ChromuSx/BluetoothDeviceConnector](https://github.com/ChromuSx/BluetoothDeviceConnector) 的蓝牙连接实现、[thqby/ahk2_lib](https://github.com/thqby/ahk2_lib) 的 WebView2 支持，以及 [librepods](https://github.com/librepods-org/librepods) 的协议研究。

捞鱼 & 星星布丁
