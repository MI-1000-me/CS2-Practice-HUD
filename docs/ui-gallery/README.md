# CS2 Practice HUD · Windows 桌面界面图集

基于 [fa9e85a](https://github.com/MI-1000-me/CS2-Practice-HUD/commit/fa9e85a856a7ab95493a593a09ad15016ccec7ca) 的原生 WPF 界面，包含 34 组深浅色对照和一张系统托盘菜单。点击图片打开原尺寸。主窗口通常为 1240 × 760，窄窗口为 470 × 760。截图保留改版前的布局和滚动位置。新版 WPF 已移除快速切换弹窗并使用左侧导航，待 Windows 实机重新截图。

[总览与设置](#main) · [fast](#fast) · [5e_aimhub](#aimhub) · [环境](#env) · [窄窗口](#small) · [空状态](#empty) · [占位页](#placeholder) · [托盘](#tray)

## 测试记录

[下载逐枪 CSV](data/shots.csv) · [查看完整场次 JSON](data/runs.json) · [复盘界面源码](../../src/Desktop/Views/Overview.xaml) · [窗口与导航](../../src/Desktop/MainWindow.xaml)

| 地图 | 发数 | 合格 | 不合格 | 不确定 | 排除 | 急停率 | 展示分组 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| fast | 93 | 30 | 6 | 1 | 56 | 83.3% | 46 |
| 5e_aimhub | 153 | 19 | 7 | 5 | 122 | 73.1% | 42 |

两场来自本地练习。场次 ID 和开始时间已替换，逐枪速度、武器、相对时间、判定和遥测字段保留。JSON 是包含明细的 `PracticeRun[]`，每场按枪次倒序排列。CSV 使用桌面端的导出格式，按场内开枪顺序排列。两份文件供离线复盘与 UI 测试使用，请勿直接覆盖本机历史索引。

统计沿用当时的训练参考规则。急停率只计算合格和不合格的枪次。分组按展示层合并，原始组号可能不连续。日志来自隔离实例，环境窗口使用测试状态和示例安装路径，未运行游戏或切换模式。

**复盘示例**　打开 5e_aimhub 第 88 组时，列表优先显示后续连射。对照[打开时](dark/5e_aimhub-miss.png)和[滚到首枪后](dark/5e_aimhub-miss-first.png)，可检查首枪速度、参考分界和判定是否容易找到。

<a id="main"></a>

## 主要页面

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 总览 | [![总览 · 深色](dark/overview.png)](dark/overview.png) | [![总览 · 浅色](light/overview.png)](light/overview.png) |
| 设置 | [![设置 · 深色](dark/settings.png)](dark/settings.png) | [![设置 · 浅色](light/settings.png)](light/settings.png) |
| 设置 · 加高窗口查看全部武器 | [![设置 · 加高窗口查看全部武器 · 深色](dark/settings-full.png)](dark/settings-full.png) | [![设置 · 加高窗口查看全部武器 · 浅色](light/settings-full.png)](light/settings-full.png) |
| 练习数据 · 场次列表 | [![练习数据 · 场次列表 · 深色](dark/practice.png)](dark/practice.png) | [![练习数据 · 场次列表 · 浅色](light/practice.png)](light/practice.png) |
| 日志 | [![日志 · 深色](dark/logs.png)](dark/logs.png) | [![日志 · 浅色](light/logs.png)](light/logs.png) |
| 日志 · 搜索与暂停 | [![日志 · 搜索与暂停 · 深色](dark/logs-paused.png)](dark/logs-paused.png) | [![日志 · 搜索与暂停 · 浅色](light/logs-paused.png)](light/logs-paused.png) |
| 快速切换 · Ctrl+K | [![快速切换 · Ctrl+K · 深色](dark/switcher.png)](dark/switcher.png) | [![快速切换 · Ctrl+K · 浅色](light/switcher.png)](light/switcher.png) |

<a id="fast"></a>

## fast 复盘

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 射击分组 | [![射击分组 · 深色](dark/fast-groups.png)](dark/fast-groups.png) | [![射击分组 · 浅色](light/fast-groups.png)](light/fast-groups.png) |
| 分组列表底部 | [![分组列表底部 · 深色](dark/fast-bottom.png)](dark/fast-bottom.png) | [![分组列表底部 · 浅色](light/fast-bottom.png)](light/fast-bottom.png) |
| 长连射逐枪明细 | [![长连射逐枪明细 · 深色](dark/fast-shots.png)](dark/fast-shots.png) | [![长连射逐枪明细 · 浅色](light/fast-shots.png)](light/fast-shots.png) |
| 长连射明细底部 | [![长连射明细底部 · 深色](dark/fast-shots-bottom.png)](dark/fast-shots-bottom.png) | [![长连射明细底部 · 浅色](light/fast-shots-bottom.png)](light/fast-shots-bottom.png) |
| 不合格首枪所在组 | [![不合格首枪所在组 · 深色](dark/fast-miss.png)](dark/fast-miss.png) | [![不合格首枪所在组 · 浅色](light/fast-miss.png)](light/fast-miss.png) |
| 不合格首枪所在组 · 滚到首枪 | [![不合格首枪所在组 · 滚到首枪 · 深色](dark/fast-miss-first.png)](dark/fast-miss-first.png) | [![不合格首枪所在组 · 滚到首枪 · 浅色](light/fast-miss-first.png)](light/fast-miss-first.png) |

<a id="aimhub"></a>

## 5e_aimhub 复盘

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 射击分组 | [![射击分组 · 深色](dark/5e_aimhub-groups.png)](dark/5e_aimhub-groups.png) | [![射击分组 · 浅色](light/5e_aimhub-groups.png)](light/5e_aimhub-groups.png) |
| 分组列表底部 | [![分组列表底部 · 深色](dark/5e_aimhub-bottom.png)](dark/5e_aimhub-bottom.png) | [![分组列表底部 · 浅色](light/5e_aimhub-bottom.png)](light/5e_aimhub-bottom.png) |
| 长连射逐枪明细 | [![长连射逐枪明细 · 深色](dark/5e_aimhub-shots.png)](dark/5e_aimhub-shots.png) | [![长连射逐枪明细 · 浅色](light/5e_aimhub-shots.png)](light/5e_aimhub-shots.png) |
| 长连射明细底部 | [![长连射明细底部 · 深色](dark/5e_aimhub-shots-bottom.png)](dark/5e_aimhub-shots-bottom.png) | [![长连射明细底部 · 浅色](light/5e_aimhub-shots-bottom.png)](light/5e_aimhub-shots-bottom.png) |
| 不合格首枪所在组 | [![不合格首枪所在组 · 深色](dark/5e_aimhub-miss.png)](dark/5e_aimhub-miss.png) | [![不合格首枪所在组 · 浅色](light/5e_aimhub-miss.png)](light/5e_aimhub-miss.png) |
| 不合格首枪所在组 · 滚到首枪 | [![不合格首枪所在组 · 滚到首枪 · 深色](dark/5e_aimhub-miss-first.png)](dark/5e_aimhub-miss-first.png) | [![不合格首枪所在组 · 滚到首枪 · 浅色](light/5e_aimhub-miss-first.png)](light/5e_aimhub-miss-first.png) |

<a id="env"></a>

## 环境窗口

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 本地练习 | [![本地练习 · 深色](dark/environment-practice.png)](dark/environment-practice.png) | [![本地练习 · 浅色](light/environment-practice.png)](light/environment-practice.png) |
| 正常联机 | [![正常联机 · 深色](dark/environment-online.png)](dark/environment-online.png) | [![正常联机 · 浅色](light/environment-online.png)](light/environment-online.png) |
| 游戏运行时禁用切换 | [![游戏运行时禁用切换 · 深色](dark/environment-running.png)](dark/environment-running.png) | [![游戏运行时禁用切换 · 浅色](light/environment-running.png)](light/environment-running.png) |
| 未定位游戏 | [![未定位游戏 · 深色](dark/environment-unknown.png)](dark/environment-unknown.png) | [![未定位游戏 · 浅色](light/environment-unknown.png)](light/environment-unknown.png) |

<a id="small"></a>

## 窄窗口

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 总览 | [![总览 · 深色](dark/narrow-overview.png)](dark/narrow-overview.png) | [![总览 · 浅色](light/narrow-overview.png)](light/narrow-overview.png) |
| 设置 | [![设置 · 深色](dark/narrow-settings.png)](dark/narrow-settings.png) | [![设置 · 浅色](light/narrow-settings.png)](light/narrow-settings.png) |
| 场次列表 | [![场次列表 · 深色](dark/narrow-practice.png)](dark/narrow-practice.png) | [![场次列表 · 浅色](light/narrow-practice.png)](light/narrow-practice.png) |
| 射击分组 | [![射击分组 · 深色](dark/narrow-groups.png)](dark/narrow-groups.png) | [![射击分组 · 浅色](light/narrow-groups.png)](light/narrow-groups.png) |
| 日志 | [![日志 · 深色](dark/narrow-logs.png)](dark/narrow-logs.png) | [![日志 · 浅色](light/narrow-logs.png)](light/narrow-logs.png) |

<a id="empty"></a>

## 空状态

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 总览 · 尚无记录 | [![总览 · 尚无记录 · 深色](dark/overview-empty.png)](dark/overview-empty.png) | [![总览 · 尚无记录 · 浅色](light/overview-empty.png)](light/overview-empty.png) |
| 练习数据 · 尚无记录 | [![练习数据 · 尚无记录 · 深色](dark/practice-empty.png)](dark/practice-empty.png) | [![练习数据 · 尚无记录 · 浅色](light/practice-empty.png)](light/practice-empty.png) |

<a id="placeholder"></a>

## 导航占位页

当前版本仅有导航和基础容器，以下空白内容与应用一致。

| 状态 | 深色 | 浅色 |
| --- | --- | --- |
| 分析 | [![分析 · 深色](dark/analysis.png)](dark/analysis.png) | [![分析 · 浅色](light/analysis.png)](light/analysis.png) |
| HUD 自定义 | [![HUD 自定义 · 深色](dark/hud.png)](dark/hud.png) | [![HUD 自定义 · 浅色](light/hud.png)](light/hud.png) |
| 插件扩展 | [![插件扩展 · 深色](dark/extensions.png)](dark/extensions.png) | [![插件扩展 · 浅色](light/extensions.png)](light/extensions.png) |
| 关于 | [![关于 · 深色](dark/about.png)](dark/about.png) | [![关于 · 浅色](light/about.png)](light/about.png) |

<a id="tray"></a>

## 托盘菜单

![系统托盘菜单](tray.png)
