# CS2 Practice HUD · 重构工作区

以 2026 年 12 月 15 日提供的 **v0.6.1 HTML** 为当前视觉基准。版本号仅指设计稿。用浏览器打开 [可编辑入口](src/ui/index.html)，无需启动游戏、联网或安装工具链。

[桌面界面图集 · 69 张截图与两场测试记录](docs/ui-gallery/README.md)

## Windows 桌面应用

安装 .NET 9 SDK 后，在仓库根目录运行以下命令。无需安装 CS2 或 Visual Studio。

```powershell
dotnet run --project src/Desktop -c Release
dotnet run --project tests/DesktopSmoke -c Release
```

第一条启动面板。Ctrl+K 快速切换，Alt+1 至 Alt+8 直达页面。关闭窗口会隐藏面板，右键托盘图标可彻底退出。第二条在交互式 Windows 桌面运行独立测试实例，自动打开和关闭测试窗口。HTML 仅供设计参考。

同一 Windows 用户只运行一个新版宿主。重复双击会还原原面板并保留当前页面及未保存的输入。Game Bar 使用 `--gamebar-host` 启动时保持后台运行。启动或退出交接最多等待 10 秒，超时后不会再打开一份历史文件。升级前请先从托盘退出所有旧版宿主，旧版没有单实例保护。

[4.7 稳定性验收](docs/stability-4.7.md) · [更新记录](CHANGELOG.md) · [模块通信与待讨论事项](docs/data-flow.md)

## 游戏环境

点击窗口底部的「环境」检测 CS2 配置、切换加载入口或单独请求 Steam 启动。默认从 Steam 库自动查找，手动选择的游戏根目录或 `game/csgo` 也必须与 AppID 730 安装清单匹配。未安装游戏时仍可使用设置和复盘。

请在游戏、更新和其他切换工具关闭后操作。切换会影响所有共享 Metamod 的插件，不安装或删除任何 Mod。练习启动临时附加 `-insecure`，联机启动先停止宿主服务并归档，再检查游戏配置。正常联机前自行确认启动项和第三方工具已退出。检测结果不保证 VAC 或第三方平台兼容性。

[4.8.1 使用说明与隔离验收](docs/environment-4.8.1.md)

## 开发者日志

开发阶段默认记录最近一局本地练习的移动样本、练习键鼠状态变化和逐枪判定。按 Alt+7 打开「日志」，可搜索运行日志、打开日志目录或导出诊断 ZIP。**需要保留上一局时请在下一局开始前导出。** 诊断包包含练习操作时间线，分享前请检查内容。详见[日志说明和实机验收](docs/logging.md)。

## 训练仪表盘与复盘

总览展示当前地图的练习数据，离开地图后显示最近一次有记录的练习。死亡复活继续累计，换图、断线或正常退出宿主时归档。没有结算记录的练习不会保存。趋势图只包含已归档的练习。

总览可直接进入最近 5 场。练习数据按「场次 → 射击分组 → 逐枪记录」查看，列表可连续滚动。场次与分组按最近优先展示，组内按开枪顺序展示，首枪标记在第一行。复盘页宽度不足 720 DIP 时，每条记录用两行显示，长文本自动换行。逐枪页顶部显示本组首枪的判定、速度和分界。旧版未分组记录只列出留存明细。逐枪页可导出本场，返回分组或场次列表可导出全部。一次按住左键期间的同武器射击归为一组，缺少输入时标为推断。分组只用于回顾，不改变逐枪统计。导出本场或全部时按点击时的快照写入 UTF-8 CSV，每行一枪。同场汇总值只需按练习 ID 取一次。

最近 30 场已结束练习保存在 `%LocalAppData%\CS2PracticeHud\practice-v1.runs\`。每场保存全部已结算记录。首次升级自动迁移同目录上一级的 `practice-v1.json`，原文件保留为备份。旧版仅留下最近 200 枪的场次会标注明细不完整，缺少的记录无法恢复。单场明细损坏或缺失会提示并跳过，下次保存前备份旧索引。若索引本身无法读取或检测到写入冲突，请先导出内存中的练习。异常终止可能丢失尚未归档的练习。

设置页支持 34 把枪的独立速度分界。手动值单位为 u/s，低于分界才可能合格，保存后从下一枪生效，历史判定不变。留空或填 0 使用默认策略。自动策略根据开枪时武器模式的最大移速乘以可配置比例（默认 34%），关闭自动策略后缺少分界的有效尝试记为不确定。此比例为训练参考，不保证实际射击精度。设置保存至应用数据目录的 `weapons-v1.json`，首次未保存时沿用原配置。

## 游戏内 HUD

宿主已能逐枪评分、读取键位并在内存生成 HUD 显示快照。新版 [Game Bar 小组件](src/GameBarWidget) 已实现显示管道和绘制代码，尚未打包、安装和实机验证。单独启动面板不会显示游戏内 HUD。启动时只读 `%LocalAppData%\CS2PracticeHud\config.json`，无配置时使用默认值。游戏内 HUD 统计在每次确认新地图时重置，死亡复活保留，关闭面板仍继续处理。

小组件编译需要 .NET 10 SDK 和本地 widget-kit（含 Xbox Game Bar SDK、CsWinRT 投影和 Windows SDK 引用程序集）。使用 `dotnet build src/GameBarWidget -c Release -p:Kit="本机 widget-kit 绝对路径"`。包清单是模板，不能直接部署。旧小组件使用不兼容的 v1 协议，历史安全报警仍待核查。

## 新版采集与通信测试

在 Windows 上用 .NET 9 SDK 运行以下检查。最后一条会在独立管道上测试同进程通信，并在 Windows 创建子进程验证跨进程收发、归档与日志。测试不连接 CS2，也不会启动旧小组件。

```powershell
dotnet run --project tests/CoreChecks -c Release
dotnet run --project tests/TransportChecks -c Release -- --offline
dotnet run --project tests/TransportChecks -c Release
```

游戏采集管道已升级到 v3，插件和桌面宿主需要同步升级，旧版 v2 插件不能连接。Game Bar 显示管道保持 v2。

插件需 .NET 10 SDK，在能找到本机 CounterStrikeSharp API 的环境运行 `dotnet build src/ServerPlugin -c Release`。非默认路径用 `-p:CS2ApiDir="实际 API 目录"` 指定。构建不会安装插件。游戏关闭时，将 Release 目录中的 `PracticeHud.ServerPlugin.dll` 和同名 `.deps.json` 放到 `game/csgo/addons/counterstrikesharp/plugins/PracticeHud.ServerPlugin/`，不覆盖已有第三方文件。插件文件存在只代表安装完成。卸载时退出 CS2，仅移走本插件对应的安装文件。

### 4.8.2 首次联调

从面板底部「环境」确认本地练习后点「启动 CS2」。0.3.2 版采集插件仅在带独立 `-insecure` 参数的 CS2 客户端中启用，拒绝 `-secure`、`-dedicated` 及参数缺失的启动。启动条件通过后，仍要求本机管道已连接、地图有效且唯一真人使用回环地址。该检查不阻止框架加载 DLL。联机前请先退出 CS2，切回联机配置并退出 HUD。

| 底部状态 | 检查项 |
| --- | --- |
| 插件未连接 | 尚未启动游戏时正常。若已启动，请检查本地模式、插件加载日志及启动参数 |
| 已连接 · 等待地图 | 插件已连接，等待符合条件的本地练习 |
| 本地练习 · 等待角色 | 等待出生或首个样本 |
| 本地练习 · 采集中 | 已收到新鲜移动样本，可在本地人机地图测试点射与急停 |
| 本地练习 · 数据超时 | 最近样本已超过显示有效期，检查暂停或断线 |

进入本地练习后先原地点射，再做 AD 急停和移动开枪。查看练习数据的分组、逐枪速度及判定，按 Alt+7 查看连接及归档日志。核对单局文件中的 SHOT 和 RESULT 编号，切图前如需保留旧记录请先导出诊断包。游戏内 Game Bar 显示另行验收。

## 目录

- [设计原稿](design/CS2-Practice-HUD-v0.6.1.html) 保持原样。SHA-256 为 62941E81EA2AD08FA2BD0E6AC759A69CC0F1F1F6CED02DC942B4C7FF1052A304。
- [前端入口](src/ui/index.html) 从设计原稿逐字节复制，后续在这里迭代，目前未接入真实数据。
- [旧版实现](legacy/README.md) 保存旧版源码、测试和打包脚本。旧版安装说明仅供查阅。
- 本机迁移时若发现旧版游戏文件，会在 .local/backup 保存校验过的备份，不纳入版本控制。

## 设计基准

沿用原稿的总览、设置、练习数据、分析、HUD 自定义、插件扩展、日志、关于八个入口。总览、设置、练习数据和日志已接入业务，其余入口保留容器。

## 旧版技术栈

| 模块 | 原有实现 |
| --- | --- |
| 服务端插件 0.1.2 | C#、.NET 10、CounterStrikeSharp，引用本机 API 程序集 |
| 桌面宿主 | C#、.NET 8 Windows、WPF、WinForms 托盘、Windows Raw Input |
| Xbox Game Bar 小组件 0.1.0.5 | C#、.NET 10、UWP XAML、Xbox Game Bar SDK、CsWinRT、MSIX |
| 共享层 | .NET 8 和 .NET 10 双目标，命名管道传输 JSON，配置用本地 JSON |
| 当前设计稿 | 原生 HTML、CSS、JavaScript 和内嵌 SVG |

新版控制面板使用 C#、WPF 和 XAML。保留本地练习限制，无法确认环境时停采并隐藏。不得读取游戏进程内存、注入、模拟输入或改动其他 Mod。游戏 HUD 与桌面管理界面分开。

旧版 PowerShell 7 构建脚本依赖本机离线 SDK 和缓存。这份项目未复制约 1.2 GB 的 SDK、NuGet 缓存和生成物。复建旧版时在原工作区运行 Build-Hud.ps1。
