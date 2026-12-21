# 4.8.1 游戏环境管理

## 使用

1. 从桌面窗口标题栏「训练 / 联机」打开管理窗口。若安装位置不唯一，可选 Steam 库里 CS2 的安装根目录或 game/csgo。切换或启动前会再次核实当前文件、进程、安装清单和当前 Steam 用户的启动选项。若使用其他工具改动过环境，请重新检测。
2. 退出 CS2 及其他模式面板。正常联机配置移除两个已知加载入口，练习配置恢复 Metamod 和此前记录的人机资源组合。首次从纯净配置切到练习只加 Metamod。若原 botprofile 已卸载，提示后仅恢复 Metamod。此操作影响共享插件的加载，保留各插件文件和设置。
3. 切换不自动启动。练习启动需要找到框架、HUD 插件文件和当前启用的资源。Steam 仅本次接收 -applaunch 730 -insecure。正常启动前先确认退出 HUD，等接收任务停止和归档结束后复核配置，调用 Steam -applaunch 730。Windows 宿主在退出回调里发出请求。Steam 的永久启动项不变。
4. 「日志」可查看最近的环境变化。当前模式表示识别到的搜索路径，文件存在不等于游戏已经成功加载插件，也不等于反作弊兼容认证。不要把正常联机启动作为测试手段。

## 独立性与故障恢复

GameEnvironment 为 .NET 9 类库，不引用 WPF、Core、Transport、插件或第三方面板。GameLocator 确定目录及当前启动项，EnvironmentDetector 读取配置，ModeSwitchService 对比快照并处理切换。启动前 GameLauncher 再次检查。面板只保留用户选择的游戏位置，不读取第三方 Mod 的私有配置。发现运行中的 Panel 进程时暂停操作，避免两个工具同时写入。

只管理 GameInfo / FileSystem / SearchPaths 下的 csgo/addons/metamod 与 csgo/overrides/botprofile.vpk。仅有人机入口时标记冲突并允许用户明确选择修复目标。重复、未知或非标准结构禁止自动写入。拒绝符号链接与目录联接路径。未找到 CS2、Steam 未就绪、游戏运行中或启动项冲突时禁用操作。

- 独立数据根目录为 %LocalAppData%\CS2PracticeHud。environment/install.txt 保存可选安装位置。environment/<安装路径指纹>/state.json 保存最近模式、文件指纹和人机组合。
- environment/backups/<安装路径指纹>/ 保留最近 10 份 .bak，未确认的 .pending 不参与轮换。日志在 logs/environment.log，不写入账户或完整启动参数。
- 预检、备份、临时写入、复核后用 File.Replace 替换。校验失败且文件仍是刚生成的内容时回滚。若已有其他写入，停止覆盖并保留备份和原件。请检查日志，先比较外部改动再恢复，避免拿旧版文件整份覆盖更新后的游戏配置。

## 验收

在仓库根目录运行：

```powershell
dotnet run --project tests/EnvironmentChecks -c Release
dotnet run --project tests/EnvironmentChecks -c Release -- --inspect
dotnet run --project tests/DesktopSmoke -c Release
```

默认环境测试只使用临时样本。--inspect 额外读取本机配置，当前模式为练习时复制 gameinfo.gi 到隔离目录执行往返验证，复核原件未变。测试仅检查启动参数，不启动真实游戏。

2026-12-20 的 Windows Release 验收通过 42 项环境、98 项核心、57 项通信和 46 项桌面检查。包括第三方文件哈希、原资源移除、配置冲突、锁定文件、校验失败回滚、外部改写保护、编码及换行、更新后的额外配置和深浅色窗口。未在真实安装目录写入，未联调 Steam 启动、实机加载或 Game Bar。
