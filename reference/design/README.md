# 开盒式 UI · 设计稿与合成截图

现状：已批准的三阶段稿按真实转轴还原（1.9.59 合并候选）｜ 负责人：项目维护者 ｜ 最后更新时间：2026-11-27

第三版视觉稿已获批准：整个窗口如充电盒开合，而非窗口内放置盒子。米白短上盖、分缝和指示灯；左侧选择设备，合拢中央连接；展开显示链路、播放状态、重试、断开和诊断。绿色仅由后端实际链路读回决定。

- [已批准第三版](airpods-case-approved.png)
- [四套精灵逐帧对齐检查](pet-alignment-review.jpg)

原始私人素材与设备实机截图只保留本机，不入库；设计稿里的设备都是虚构的。

## 降噪说明一图流（1.9.41）

「降噪 / 通透」功能页的说明。应用内弹窗和分享长图共用同一份标记，长图由 `python scripts/ui_fixture_shots.py --poster` 导出。

- [分享长图（1456×2847）](noise-control-explainer-1941.png)
- [应用内 · 顶部](advanced-explainer-1941-fixture.png)
- [应用内 · 底部](advanced-explainer-bottom-1941-fixture.png)
- [应用内 · 详细说明展开](advanced-explainer-details-1941-fixture.png)

五个站点：必须靠驱动、Windows 只认微软签名、同类软件让用户拆防护、找微软签名的正规路径与费用、当前暂缓。

**第二版设计已批准，已还原并离线核对，未安装**：2026-11-26 所有者批准 [第二版生图稿](noise-explainer-concept-v2-pending.png)，采用四张原创精选表情，重点展示持续性安全代价。另见 [详细说明文案工作稿](noise-explainer-article-draft.md)。要改这块先读 [接手简报](noise-explainer-brief.md)，里面有内容事实、设计约束、导出方法和验收清单。产品内不点名竞品，不写时间承诺。文案里的证书价格和微软政策会过时，变化时同步修改并重新导出。

## 1.9.39 合成设备截图

由无头 Edge 加载构建后的页面并注入虚构设备生成，不代表真机连接成功，不含实际设备名称和桌面内容。

- [合拢态](case-closed-1939-fixture.png)：左栏「遇到问题反馈」是一级入口；两副耳机完整可见，更长列表滚动。
- [展开 · 蓝牙链路未建立](case-linkfail-1939-fixture.png)：两个失败动作并排一行，自救清单默认收起。
- [展开 · 播放端点未就绪](case-audiofail-1939-fixture.png)
- [设置 · 通话音质说明](settings-callquality-1939-fixture.png)
- [快捷托盘菜单](tray-1939-fixture.png)：九项动作，新增「遇到问题反馈」。
- [独立实验室：无兼容接口时控件禁用](aap-lab-beta2-no-driver.png)

为了让失败时的按钮不掉到窗口底边以下，这一版调整了开盖布局：上盖从 126px 收到 108px，底座从 410px 加到 430px，底座内边距收窄；结果面板出现时隐藏重复的提示行和计时行。合拢态比例未变。

## 精灵核对（接管复核）

四张正式 WebP 均为透明 896×896，每张 49 个不同帧；196 帧脚底中心 x63.04–64.62、基线 y119–120。四张表与所有者素材库回流成品逐字节一致，也与 `pet_built.html` 内联内容一致。弹窗测试七项通过，涵盖逐帧、等待/待机循环、隐藏停表和减少动态效果；这不是对所有硬件或显示器上实际帧率的测量。

## 1.9.59 合并候选的合成截图

由无头 Edge 加载构建后的页面并注入虚构设备生成，不代表真机连接成功。

- [四种状态：合拢 / 开盒 / 故障 / 安装向导](case-states-1959.png)
- [开合逐帧：开盒 8 帧、关盒 2 帧、快速反向](case-motion-1959-frames.png)
- [通话麦克风一图流（四站）](mic-flow-1959.png)

1.9.57–1.9.58 并行会话的留档：[开合分帧](case-motion-1957-frames.png)、[配置一图流](mic-flow-1957.png)、[Win10 一图流](mic-flow-1958.png)。

## 2026-12-02 功能树整理候选 v1（待审核）

[三态图](case-feature-tree-v1-pending.png) · [接手简报及真值映射](case-feature-tree-v1-brief.md)。保留原获批开盒形态，探索普通连接与实验高级功能分层。示例状态非实机，未接入客户端。

## 姿态意图 · 离线交互实验（2026-12-02）

[打开合成预览](motion-intent-preview.html)（下载后浏览器直接打开）。数据取自实际 Python 意图算法的两组固定合成轨迹，支持播放、暂停、拖动时间轴、场景切换、光标轨迹及单次滚动。不接入真实耳机、不接管操作系统输入、不联网，不代表产品 UI 决策或硬件支持。通过 `python advanced/motion_preview.py --output reference/design/motion-intent-preview.html` 再生成、`python scripts/motion_preview_check.py` 核对浏览器交互与产物一致性。
