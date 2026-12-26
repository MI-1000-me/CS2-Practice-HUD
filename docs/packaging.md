# Windows x64 分层打包

## 打开本机发布版

在资源管理器中进入源码文件夹的上一级，打开 **CS2 Practice HUD 发布版**。双击 `启动应用.exe` 可直接使用桌面端。需要安装、修复或卸载时，打开 `安装管理器.exe`。

```text
项目所在目录/
├─ cs2 practice HUD/             源码、文档和测试
└─ CS2 Practice HUD 发布版/
   ├─ 启动应用.exe
   ├─ 安装管理器.exe
   ├─ 安装包/                    可单独复制的分层包、版本清单和校验文件
   └─ 组件/                      两个入口使用的程序、插件和目录清单
```

两个入口通过相对路径查找组件。可以给入口创建快捷方式，请保持入口与 `组件` 同级。实际宿主保留 `PracticeHud.Desktop.exe` 文件名，以便本机采集管道验证进程。

## 使用安装包

在完整解压的 `CS2PracticeHUD-版本-win-x64.zip` 中双击 `Setup.exe`。管理器与桌面端都需要 [Microsoft .NET 9 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/9.0)，不随包分发。当前版本用于本地测试，未签名。

1. 点击「安装桌面端」，从开始菜单打开 CS2 Practice HUD。也可直接运行压缩包解压后的 `Desktop/PracticeHud.Desktop.exe`。使用相同 Windows 账户时，两种方式共享设置、练习记录和单实例机制。
2. 需要采集时，先在桌面端关闭训练入口，退出 CS2、第三方面板和托盘宿主，再单独点击「安装或更新插件」。确认窗口显示目标目录和安装状态。仅供获准的本地训练使用。安装后仍需在桌面端明确切换到练习配置。
3. 重新打开管理器可更新、修复或卸载。移除插件前也需先关闭训练入口。只卸载桌面端时，已安装的插件和当前游戏配置保持原状。请保留完整安装包。

| 交付内容 | 位置和用途 |
|---|---|
| 用户安装包 | `CS2PracticeHUD-版本-win-x64.zip` 包含管理器、桌面端与可选插件。默认只安装桌面端。 |
| 桌面便携包 | `Desktop-版本-win-x64.zip` 内有 WPF、Core、Transport 和 GameEnvironment，独立复盘无需游戏。 |
| 正式采集插件 | `PracticeHud.ServerPlugin-版本.zip` 仅含插件目录及 DLL、deps.json。版本来自插件 ModuleVersion，使用游戏侧运行时。 |
| Game Bar 验证包 | `GameBar-版本-unsigned.msix` 含小组件和同版桌面端。包内 WidgetHost 用 `--gamebar-host` 启动桌面宿主。需要 Windows 11、Game Bar、VCLibs 140、.NET 10 x64 和 .NET 9 Desktop x64。本机已[注册和验证](gamebar.md)，未签名，不能作为正式安装包直接分发。 |
| 研发诊断 | 仅显式指定 `-IncludeDiagnostics` 时输出到 源码下的 `.local/development/PracticeHud.Diagnostics.zip`。不进入用户 ZIP、便携包或 MSIX。 |

### 文件归属

- 桌面程序在 `%LOCALAPPDATA%\Programs\CS2PracticeHUD\Desktop`，只在当前账户的开始菜单添加快捷方式。安装数据和备份位于 `%LOCALAPPDATA%\CS2PracticeHud\installation`。备份包含有变化的原件及已有安装记录。练习记录、联机基准和个人设置不在卸载清单内。
- 桌面端安装不检查 Steam。操作插件时自动匹配唯一的 CS2 安装，要求已关闭训练加载入口。安装前检查 Metamod、CounterStrikeSharp 与编译时的 API 程序集版本，复核进程、配置及 Steam 状态。仅管理 `game/csgo/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin` 下清单列出的两个文件。不会修改共享框架、模式配置或 Steam 启动参数。已有手动安装需确认更新，未由管理器接管的文件不能直接卸载。
- 更新前比对内置清单并备份旧文件。发生可捕获的失败时按逆序回滚，遇到外部改动停止覆盖并提示检查备份。卸载会核对安装记录中的文件指纹。突然断电后的自动恢复、完整系统卸载注册、签名及在线更新仍待验证。
- `release.json` 记录组件版本、API、两条管道版本和文件 SHA-256。`SHA256SUMS.txt` 对照最终包。校验可发现文件不一致，发布者身份需要另外验证。

## 从源码构建

使用 Windows x64 PowerShell 7.2 或更高版本。两个本机入口由 Windows .NET Framework 4.x 的 64 位 C# 编译器生成。此批验证使用 .NET SDK 9.0.306 和 10.0.405、CounterStrikeSharp.API 1.0.381.0。指定 API 目录需包含 `CounterStrikeSharp.API.dll` 和 `Microsoft.Extensions.Logging.Abstractions.dll`。脚本仅引用它们。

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

默认使用「年.月.日.序号」版本，同日重复打包时递增。显式指定 `-Version` 时，四段版本号必须高于当前发布版。使用 `-IncludeDiagnostics` 可同时更新本机诊断包。

1. 先从托盘退出发布版宿主并关闭安装管理器。在源码的 `.local/build` 中暂存构建结果，生成清单、ZIP 和 MSIX。MSIX 使用系统打包接口和 [Pack.cs](../legacy/work/widget-kit/Pack.cs)。
2. 校验各分层包并启动两个隐藏窗口自检。已有发布版必须通过 `组件/目录清单.json` 核对。遇到未知目录、额外文件、文件变化或占用时，停止替换并保留原版。个人导出、截图和日志请放到发布目录外。
3. 通过检查后切换到同级固定目录，再次校验文件并自检。切换后自检失败会尝试恢复旧版。若恢复受阻，请保留脚本提示的 `previous` 路径以供检查。成功后清理旧版和本次暂存文件。已安装到开始菜单的副本需在管理器中另行更新。

## 验证范围

在仓库根目录用 PowerShell 运行以下命令。两个入口用 `--verify` 加载隔离的 WPF 窗口，管理器同时核对桌面端与采集插件。返回 0 表示自检通过。此操作不会安装插件或启动 CS2。

```powershell
. .\packaging\Release.ps1
$release = (Resolve-Path -LiteralPath '..\CS2 Practice HUD 发布版').Path
Test-HudInventory $release
Test-HudEntries $release
.\tests\PackagingChecks\ReleaseChecks.ps1
dotnet run --project tests/PackagingChecks -c Release -- "$release\安装包"
```

`ReleaseChecks.ps1` 在临时目录测试发布替换、旧版恢复与个人文件保护。最后一条命令复跑安装包检查。测试从 ZIP 解压并启动实际管理器的只读自检，验证损坏包拒绝、窗口初始状态、临时快捷方式、独立安装、升级、修复、模拟中断回滚和卸载保护。游戏进程拦截采用模拟检查，写入仅使用隔离目录。MSIX 在构建时核对包内文件、清单和宿主路径。构建脚本不修改游戏目录，也不自动注册 Game Bar 包。另行完成了[本机启动验收](gamebar.md)，未连接受保护服务器。
