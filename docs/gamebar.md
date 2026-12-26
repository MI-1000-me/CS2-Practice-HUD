# Xbox Game Bar 接入与复查

## 日常使用

1. 按 **Win + G**，在小组件菜单选择 **CS2 Practice HUD**。如果宿主已在运行，小组件直接连接。首次找不到宿主时，它会请求启动包内桌面端一次。
2. 固定小组件，在 Game Bar 顶栏开启鼠标穿透，收起 Game Bar。编辑状态显示连接与固定提示。没有有效练习数据时，游戏内 HUD 保持隐藏。
3. 左键点击系统托盘的 HUD 图标可打开控制面板。关闭面板或小组件后，桌面宿主继续运行。彻底停止时在托盘选择「退出」，再关闭小组件。下次重新打开小组件即可请求启动。
4. 仅在[获准的本地练习环境](environment-4.8.1.md)使用正式采集插件。Game Bar 不安装插件，也不切换游戏配置。准备联机前按环境说明恢复配置并退出 HUD。

## 本机验证记录

2026-12-26，Windows 11 x64，Xbox Game Bar 7.326.11042.0。旧小组件 0.1.0.5 在 Windows 中显示 `Tampered, NeedsRemediation`。本次就地更新到 2026.12.26.6，包状态 `Ok`。旧版安全软件告警的成因仍待核实，本次没有恢复旧程序或设置排除项。

| 时间 | 实际观测 |
| --- | --- |
| 21:38:24.378 | Game Bar 激活小组件，日志出现 `Game Bar connected` |
| 21:38:24.813 | 小组件请求启动 `Desktop\PracticeHud.Desktop.exe` |
| 21:38:25.495 | 宿主加载原有 3 场练习 |
| 21:38:25.880 | 宿主记录 `Display pipe connected` |
| 21:38:26.007 | 小组件成功解码 `CS2PracticeHud.Widget.v2 hidden`，距请求启动约 1.19 秒 |

复查了当前进程路径、启动时间、包身份和连接日志。20 份本机设置、练习及安装相关文件的 SHA-256 与启动前一致，运行日志单独处理。未启动 CS2，固定后的键位、速度和急停反馈留待[游戏实测](roadmap.md)。

## 如何判断已连接

- 小组件日志位于 `%LOCALAPPDATA%\Packages\CS2PracticeHUD.Widget_9k1a1ht476yn0\LocalState\activation.log`。
- 宿主日志位于 `%LOCALAPPDATA%\CS2PracticeHud\logs\latest.log`。面板底部的插件状态表示游戏采集连接，和 Game Bar 显示连接分开。
- 宿主发来的 `null` 表示隐藏。有效画面还要求本机练习、游戏前台、存活及采样年龄小于 400 毫秒。连续 2.5 秒没有完整帧时，客户端清空状态并重连。重连不会再次请求启动宿主。
- 无需启动游戏即可复查。先退出桌面宿主，再从 Game Bar 打开小组件并保持打开。在源码根目录运行以下命令。若要验证连接到已有宿主，去掉 `-AutoStarted`。

```powershell
powershell.exe -NoProfile -File .\tests\PackagingChecks\Test-GameBar.ps1 -AutoStarted
```

脚本只读取当前会话的进程、包信息和激活日志，间隔四秒核对两次，不占用显示管道。若有多个进程、只有旧记录、版本不符或检查期间发生重连，检查不会通过。首帧为 `hidden` 或 `visible` 均可建立连接，后者仍需目视验证实际绘制。

## 后续本机更新

[打包脚本](packaging.md)只生成包。更新发布文件夹、更换开始菜单的桌面端、注册 Game Bar 小组件是三个独立动作。Game Bar 会优先连接已有宿主，核对版本时应分别检查两个进程的实际路径。

当前 MSIX 没有签名，含可运行桌面宿主的 `runFullTrust` 声明。仅用于可信源码的本地开发验证，不用于公开分发。关闭游戏、小组件和托盘宿主后，先核对来源与 `SHA256SUMS.txt`，再按 [Windows 未签名包说明](https://learn.microsoft.com/windows/msix/package/unsigned-package)执行更新。Windows 11 对这种含可执行入口的未签名包要求管理员权限，可能影响其他账户。普通权限曾返回 `0x80073D2B`。如果安全软件拦截，保留报告并暂停部署。

本次使用 Windows PowerShell 的 `Add-AppxPackage -Path <已核验的本地包路径> -AllowUnsigned` 进行就地更新。无需修改系统证书、启动参数或安全软件设置。
