# CS2 Practice HUD · 服务端插件 0.1.2 · 小组件 0.1.0.5

**Game Bar 模式只需要打开小组件。** 按 Win + G，在小组件菜单中打开 CS2 Practice HUD。安装包已内置桌面宿主，打开时先尝试连接已有宿主，未连接时才启动一次。只用 Game Bar 且已有 0.1.2 游戏插件的用户只需更新 MSIX。

宿主启动或保存设置时会读取 Steam 当前用户的 cs2_user_keys_0_slot0.vcfg，只识别 S、空格和滚轮的直接绑定。不会执行脚本或修改游戏设置。滚轮跳每次亮 140 毫秒，连续滚动会续亮，代表实际滚动输入。关闭「跟随 CS2 的滚轮跳和空格后退绑定」可恢复标准布局。

适用本机 Windows 11 x64、CounterStrikeSharp 1.0.381。桌面宿主使用 .NET 8 Desktop Runtime，小组件包已带 .NET 10 运行时。无需安装 Visual Studio。只用于单人本地练习。

## 使用步骤

1. 退出 CS2，保留原有人机插件。把压缩包内整个 PracticeHud.ServerPlugin 文件夹复制到游戏的 game\csgo\addons\counterstrikesharp\plugins 下。目录与主 DLL 同名。不要把里面的 Shared.dll 和桌面宿主的同名文件混用。
2. **Game Bar 模式**　安装下方小组件，按 Win + G 打开 CS2 Practice HUD、固定并在 Game Bar 顶栏开启鼠标穿透。收起工具栏即可返回本地练习。点击小组件右上角的 × 关闭它，自动启动的宿主会在断开约 6 秒后退出，临时统计随之清空。仅收起工具栏会保留连接。
3. **桌面模式**　可单独运行 DesktopHost\PracticeHud.DesktopHost.exe。在系统托盘设置中关闭「使用 Xbox Game Bar」。如果已经手动运行此宿主，切回小组件时要在设置中勾选该项。手动运行的宿主通过托盘退出。
4. 托盘「统计」可查看连接状态和判定结果。「退出」会立即结束宿主，需要再次启动时关闭并重新打开小组件。插件在未连接时停止采样。正常联机前关闭小组件并退出工具和游戏，按原有人机 Mod 的方式恢复联机环境。卸载时只移除本工具的插件目录，在系统设置中卸载小组件并删除解压目录。

## Windows 11 本地测试包

小组件使用微软的 [FullTrustProcessLauncher](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.fulltrustprocesslauncher) 启动包内固定的 DesktopHost\PracticeHud.DesktopHost.exe。清单中的 runFullTrust 允许桌面宿主以当前用户权限运行。没有开机启动项、计划任务或后台服务。

PracticeHud.Widget.msix 是带有 Windows 未签名标记的本地开发包。Windows 11 安装这类含可执行文件的包需要管理员权限，会影响这台电脑的所有用户。确认需要安装后，在解压目录打开管理员 Windows PowerShell 执行下列命令。构建本身没有执行安装。

```powershell
Add-AppxPackage -Path .\PracticeHud.Widget.msix -AllowUnsigned
```

仅使用桌面模式可跳过此步。有关系统要求请参阅 [Microsoft 未签名 MSIX 文档](https://learn.microsoft.com/en-us/windows/msix/package/unsigned-package)。

## 如何理解反馈

- 默认采用 [Leetify 公开的 34% 速度分界](https://leetify.com/blog/leetify-stats-glossary/)，用于本地练习评分。插件从 [CounterStrikeSharp 的持械数据](https://docs.cssharp.dev/api/CounterStrikeSharp.API.Core.CCSWeaponBaseVData.html)按事件回调时的模式读取最高速度。手动输入大于 0 的分界会覆盖自动值，0 跟随自动开关。没有可用分界时不评分。这个比例未经本机精度实测，不能保证命中。
- LMB 默认为深色，实际按下为浅色。发生符合条件的游戏首发时，低于分界亮绿，达到或超过分界亮红，事件与相邻一 tick 的样本跨越分界或缺少邻近样本时亮黄。结果默认保持 650 毫秒。
- 急停率 = 绿 ÷（绿 + 红），尚无有效样本时显示「—」。只统计移动后的地面首发。要求当前速度达到分界，或最近 64 tick 内、上次开枪和落地后有达到分界的新移动。与上次开枪至少间隔 16 tick，落地后至少 3 tick。原地、连续、空中、刚落地和临界样本不计入。此处按本地练习定制了筛选规则，不复现第三方总分。服务端事件速度不保证子 tick 精度。托盘「统计」显示上次结果与分界，P95 仅测量事件到宿主的延迟。
- 只接受唯一真人且地址可确认为本机的会话。无数据时检查宿主、插件加载和本机地址条件。退出游戏、数据失效或窗口失去焦点后 HUD 隐藏。设置放在 %LocalAppData%\CS2PracticeHud\config.json。
- 已在本机验证 Game Bar 激活、宿主重连、CS2 重启后采样与数据传输。打开 Game Bar 时显示操作提示，收起后仅在本地练习、玩家存活且游戏在前台时显示训练数据。事件采样精度、阈值和独占全屏实际显示仍待验证。
- 如果只出现提示，请查看 CounterStrikeSharp 的 logs 目录下当天的 log-all 日志，搜索 PracticeHud state。sampling-loopback 或 sampling-local-ip 表示正在采样，waiting-alive-pawn 表示等待存活角色，no-human 表示尚未发现真人。地址不明确或有多名真人时会停止采样。无需调整武器阈值来启用键鼠与速度显示。
- 开发时可在宿主和已安装的小组件均已启动后运行 tests\Check-InstalledWidget.ps1。它检查本会话的应用容器管道和当前进程启动后的连接日志。普通进程间的构建测试无法覆盖 Windows 对小组件管道名称的重定向。

