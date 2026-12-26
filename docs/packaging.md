# Windows x64 分层打包

## 使用

在完整解压的 `CS2PracticeHUD-版本-win-x64.zip` 中双击 `Setup.exe`。管理器与桌面端都需要 [Microsoft .NET 9 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/9.0)，不随包分发。当前版本用于本地测试，未签名。

1. 点击「安装桌面端」，从开始菜单打开 CS2 Practice HUD。也可直接运行压缩包解压后的 `Desktop/PracticeHud.Desktop.exe`。使用相同 Windows 账户时，两种方式共享设置、练习记录和单实例机制。
2. 需要采集时，先在桌面端关闭训练入口，退出 CS2、第三方面板和托盘宿主，再单独点击「安装或更新插件」。确认窗口显示目标目录和安装状态。仅供获准的本地训练使用。安装后仍需在桌面端明确切换到练习配置。
3. 重新打开管理器可更新、修复或卸载。移除插件前也需先关闭训练入口。只卸载桌面端时，已安装的插件和当前游戏配置保持原状。请保留完整安装包。

| 交付内容 | 位置和用途 |
|---|---|
| 用户安装包 | `CS2PracticeHUD-版本-win-x64.zip` 包含管理器、桌面端与可选插件。默认只安装桌面端。 |
| 桌面便携包 | `Desktop-版本-win-x64.zip` 内有 WPF、Core、Transport 和 GameEnvironment，独立复盘无需游戏。 |
| 正式采集插件 | `PracticeHud.ServerPlugin-版本.zip` 仅含插件目录及 DLL、deps.json。版本来自插件 ModuleVersion，使用游戏侧运行时。 |
| Game Bar 验证包 | `GameBar-版本-unsigned.msix` 含小组件和同版桌面端。包内 WidgetHost 用 `--gamebar-host` 启动桌面宿主。需要 Windows 11、Game Bar、VCLibs 140、.NET 10 x64 和 .NET 9 Desktop x64。尚未签名和注册，不能作为正式安装包直接分发。 |
| 研发诊断 | 仅显式指定 `-IncludeDiagnostics` 时输出到 `outputs/development/版本`。不进入用户 ZIP、便携包或 MSIX。 |

### 文件归属

- 桌面程序在 `%LOCALAPPDATA%\Programs\CS2PracticeHUD\Desktop`，只在当前账户的开始菜单添加快捷方式。安装数据和备份位于 `%LOCALAPPDATA%\CS2PracticeHud\installation`。备份包含有变化的原件及已有安装记录。练习记录、联机基准和个人设置不在卸载清单内。
- 桌面端安装不检查 Steam。操作插件时自动匹配唯一的 CS2 安装，要求已关闭训练加载入口。安装前检查 Metamod、CounterStrikeSharp 与编译时的 API 程序集版本，复核进程、配置及 Steam 状态。仅管理 `game/csgo/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin` 下清单列出的两个文件。不会修改共享框架、模式配置或 Steam 启动参数。已有手动安装需确认更新，未由管理器接管的文件不能直接卸载。
- 更新前比对内置清单并备份旧文件。发生可捕获的失败时按逆序回滚，遇到外部改动停止覆盖并提示检查备份。卸载会核对安装记录中的文件指纹。突然断电后的自动恢复、完整系统卸载注册、签名及在线更新仍待验证。
- `release.json` 记录组件版本、API、两条管道版本和文件 SHA-256。`SHA256SUMS.txt` 对照最终包。校验可发现文件不一致，发布者身份需要另外验证。

## 从源码构建

使用 Windows x64 PowerShell 7.2 或更高版本。此批验证使用 .NET SDK 9.0.306 和 10.0.405、CounterStrikeSharp.API 1.0.381.0。指定 API 目录需包含 `CounterStrikeSharp.API.dll` 和 `Microsoft.Extensions.Logging.Abstractions.dll`。脚本仅引用它们。

准备本地 widget-kit。将下列 NuGet 包按完整包名和版本解压到同名目录下，目录名与 [Widget 项目](../src/GameBarWidget/PracticeHud.Widget.csproj) 一致。

- `microsoft.gaming.xboxgamebar.7.3.2607010`
- `microsoft.windows.cswinrt.2.2.0`
- `microsoft.windows.sdk.net.ref.10.0.26100.57`

首次构建或更新 Game Bar SDK 后生成投影。以下路径为示例。

```powershell
$kit = 'D:\Tools\widget-kit'
$gb = Join-Path $kit 'microsoft.gaming.xboxgamebar.7.3.2607010'
& "$kit\microsoft.windows.cswinrt.2.2.0\cswinrt.exe" -input "$env:windir\System32\WinMetadata" "$gb\lib\uap10.0" "$gb\private" -include Microsoft.Gaming.XboxGameBar -output "$kit\Projection" -target net8.0
```

在仓库根目录运行，按本机位置替换 SDK 和 API 路径。桌面 SDK 由 `-DotNet9` 指定，默认使用 PATH 中的 dotnet。

```powershell
$params = @{
    DotNet9 = 'C:\Program Files\dotnet\dotnet.exe'
    DotNet10 = 'D:\Tools\dotnet10\dotnet.exe'
    Kit = $kit
    CS2ApiDir = 'D:\Tools\counterstrikesharp\api'
}
.\packaging\Build.ps1 @params
```

默认生成「年.月.日.序号」版本，可用 `-Version` 指定未占用的四段版本号。构建顺序为发布组件、生成清单、嵌入管理器、生成 ZIP 和 MSIX、运行隔离检查。通过后输出到 `outputs/releases/版本`，同时解压一份到 `outputs/Setup-版本`。MSIX 使用系统打包接口和仓库已有的 [Pack.cs](../legacy/work/widget-kit/Pack.cs)，不运行旧版构建脚本。

## 验证范围

`Setup.exe --verify` 只核对相邻的两组组件，返回 0 表示一致，返回 1 表示校验失败。在 PowerShell 中用 `Start-Process -FilePath .\Setup.exe -ArgumentList '--verify' -WindowStyle Hidden -Wait -PassThru` 查看 ExitCode。

`dotnet run --project tests/PackagingChecks -c Release -- <发布目录>` 可复跑安装包检查。测试从 ZIP 解压并启动实际管理器的只读自检，验证损坏包拒绝、窗口初始状态、临时快捷方式、独立安装、升级、修复、模拟中断回滚和卸载保护。游戏进程拦截采用模拟检查，写入仅使用隔离目录。MSIX 在构建时核对包内文件、清单和宿主路径。没有在真实游戏目录安装，也未验证 Game Bar 注册、启动或受保护服务器。
