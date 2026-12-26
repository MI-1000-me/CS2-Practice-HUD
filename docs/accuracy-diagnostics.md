# CS2 本地精度诊断 0.1.2

仅用于获准的本机练习。测试环境为 CS2 1.42.0.2、CounterStrikeSharp 1.0.381、.NET 10。该工具只观察游戏回调，不评分，不写入正式练习历史。

[四把武器的 337 发实测结果与左右急停建议](accuracy-study-2026-12-21.md)

## 手动测试

1. 先在正式应用确认处于本地练习模式，然后从系统托盘退出。测试期间保持正式宿主、Game Bar 小组件关闭。游戏加载框架可能同时加载原有插件，未连接桌面时正式 HUD 不采样。
2. 确认使用本地练习配置后，按 Win+R，用实际 Steam 路径运行 `"D:\STEAM\steam.exe" -applaunch 730 -insecure`。不修改 Steam 常驻参数。仅进入本机地图，真人只有自己。
3. 拿 M4A4，在开发者控制台输入 `css_diag_start`。记录显示的消息 ID，-1 表示消息监听不可用。每次进入新地图都要重新开始。
4. 建议分三份记录，依次对墙、朝空处和对人机点射，每组 3–5 枪，间隔约一秒。每组结束后等一秒输入 `css_diag_stop`，然后 `css_diag_status` 确认保存完成，再开始下一组。按文件名时间区分组别。若计数异常，先停止测试并检查记录。
5. 先核对覆盖率。若字段可用，再分组对照站稳、蹲稳、持续蹲走、静步、全速跑、跑转蹲和反向急停。随后单独测跳跃、落地和连射。不要根据是否命中反推精度。
6. 退图、环境失效、超过容量（8192 条事件）或卸载时会结束当前记录。正常测试请先手动停止并确认保存，进程崩溃或断电可能丢失内存中的记录。

## 记录如何解释

每段写入 `%LOCALAPPDATA%\CS2PracticeHud\Diagnostics` 下同名 CSV 与 TXT。只在下达开始命令后记录，不保存原始消息、地图坐标或账号。

- Fire 是本地 weapon_fire 锚点，记录 XYZ 速度、水平速度、接地、蹲姿、开镜、武器参数等。move_base 是武器参数，不是当前移动惩罚。
- Message 来自 CMsgTEFireBullets，通过类型化接口及调试文本核对 player，两个来源冲突时拒绝。按 [CS2 SDK](https://github.com/alliedmodders/hl2sdk/blob/cs2/public/entityhandle.h) 将本地句柄转换为 14 位索引与 10 位序列号组成的网络句柄。仅接受本机角色或其控制器的完整网络句柄，统一用当前角色关联 Fire。精度数值仍只读取调试文本中实际出现的字段。unidentified 包括人机或无法确认身份的消息。extra 可能缺失，空白表示没有读到，0 表示文本明确给出零。格式变化也可能导致缺失。
- TXT 的 id_Pawn 和 id_Controller 为完整匹配次数。id_PawnIndexOnly 和 id_ControllerIndexOnly 只匹配 14 位网络索引，不纳入统计。id_Missing、id_Invalid、id_Conflict、id_Other 和 id_Oversize 分别表示缺失、无效、冲突、其他标识及文本过长。read_fail 表示类型化读取异常后尝试文本回退。只记录分类计数，不保存原始身份值。
- Damage 来自 bullet_damage，用于交叉核对。引擎的类型化事件可能返回默认零值，不能据此证明没有移动惩罚。
- last_observed_tick 是最近一次观察的游戏 Tick。attack_tick、attack_frac 和 message_tick 源自对应事件，可能为空。按同一角色、回调相隔不超过一个 Tick 且本机时间差不超过 100 毫秒寻找候选，允许消息先于开枪。这个窗口只用于关联，不是 CS2 评分规则。
- unique 是唯一候选，multiple 为同枪同源多条，ambiguous 为有多个候选枪次，unmatched 为无法配对。后面三类不进入唯一匹配覆盖率。unique_move 是唯一配对且存在移动字段的消息数与 Fire 数之比，不是急停率。未实测前不能保证接口覆盖或字段语义。

## 构建与移除

使用 .NET 10 SDK 运行 `dotnet build src/Diagnostics -c Release` 和 `dotnet run --project tests/DiagnosticsChecks -c Release`。可以用 `-p:CS2ApiDir=...` 指定本机 API 目录。只部署 PracticeHud.Diagnostics.dll 和对应 .deps.json。

完成测试后完全退出 CS2，将 `game\csgo\addons\counterstrikesharp\plugins\PracticeHud.Diagnostics` 移出 plugins 目录。保留其他插件。联机前恢复联机配置，退出所有训练工具。卸载诊断插件和退出桌面宿主都不会自动切换联机配置。
