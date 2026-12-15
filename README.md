# CS2 Practice HUD · 重构工作区

以 2026 年 12 月 15 日提供的 **v0.6.1 HTML** 为当前视觉基准。版本号仅指设计稿。用浏览器打开 [可编辑入口](src/ui/index.html)，无需启动游戏、联网或安装工具链。

## 目录

- [设计原稿](design/CS2-Practice-HUD-v0.6.1.html) 保持原样。SHA-256 为 62941E81EA2AD08FA2BD0E6AC759A69CC0F1F1F6CED02DC942B4C7FF1052A304。
- [前端入口](src/ui/index.html) 从设计原稿逐字节复制，后续在这里迭代，目前未接入真实数据。
- [旧版实现](legacy/README.md) 保存旧版源码、测试和打包脚本。旧版安装说明仅供查阅。
- 本机迁移时若发现旧版游戏文件，会在 .local/backup 保存校验过的备份，不纳入版本控制。

## 设计基准

沿用原稿的总览、设置、练习数据、分析、HUD 自定义、插件扩展、日志、关于八个入口。当前只有总览有完整内容。主题、窗口模拟和导航交互来自原稿。此前讨论的模式选择和最近 30 次本地练习记录仍为待设计功能。

## 旧版技术栈

| 模块 | 原有实现 |
| --- | --- |
| 服务端插件 0.1.2 | C#、.NET 10、CounterStrikeSharp，引用本机 API 程序集 |
| 桌面宿主 | C#、.NET 8 Windows、WPF、WinForms 托盘、Windows Raw Input |
| Xbox Game Bar 小组件 0.1.0.5 | C#、.NET 10、UWP XAML、Xbox Game Bar SDK、CsWinRT、MSIX |
| 共享层 | .NET 8 和 .NET 10 双目标，命名管道传输 JSON，配置用本地 JSON |
| 当前设计稿 | 原生 HTML、CSS、JavaScript 和内嵌 SVG |

新版应用框架尚未选定。保留本地练习限制，无法确认环境时停采并隐藏。不得读取游戏进程内存、注入、模拟输入或改动其他 Mod。游戏 HUD 与桌面管理界面分开。

旧版 PowerShell 7 构建脚本依赖本机离线 SDK 和缓存。这份项目未复制约 1.2 GB 的 SDK、NuGet 缓存和生成物。复建旧版时在原工作区运行 Build-Hud.ps1。
