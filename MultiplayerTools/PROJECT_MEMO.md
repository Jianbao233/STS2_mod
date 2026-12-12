# MultiplayerTools 项目技术状态

当前版本为 0.4.0（2026-12-13）。编译基线为 v0.107.1，验证范围见 [0.4.0 记录](docs/VALIDATION_0.4.0.md)。

## 运行边界

正式入口为主菜单六页：存档选择、接管、添加、移除、备份、设置。未发布的角色编辑/模板/运行中应用源码保留，但已从 csproj 编译项排除。工程属于 STS2_mod 主仓，staging、历史 ZIP 和验证输出不进 Git。

## 当前架构

- MultiplayerToolsMain：游戏 ModInitializer，下一帧挂载输入和入口，避免重复初始化。
- GameSaveCodec：游戏迁移链、角色工厂、完整 RunState 校验和二进制涂鸦转换器；保留未知 JSON，不调用游戏恢复/写盘接口。
- PlayerOpsService：统一指纹事务、房主保护、ID 检查、玩家、历史、涂鸦与房间待发奖励操作。
- SaveManagerHelper：跨平台扫描、gzip/JSON、精确数值、原子提交及自动备份。
- SavePaths：识别完整平台/账户/[modded/]profileN 身份，拒绝越界和链接。
- SaveBackupService：带身份与哈希的备份、严格恢复、撤销备份及提交异常回滚；旧备份身份不确定时禁止恢复。
- MpSessionState：选中内容与文件指纹来自同一字节快照；UI 操作携带该指纹。
- NativeDialogs：复用 NGenericPopup/NVerticalPopup、模态遮罩及确认/取消按钮。
- MpPanel / ToolUi / SlateTheme：侧栏导航、原生角色头像、角色列表与操作分栏，宽度不足时自动上下排列；模组私有主题和中英文字体，不修改游戏共享资源。
- Config：用户数据区设置，兼容旧字符串字段；原子保存并保留未知项。
- tests：真实 Godot Mono 中运行的原生业务和 UI 生命周期测试。

## 易错点

1. 正式版 RNG 构造参数为 uint，beta 已扩为 ulong；用运行时构造和稳定 32 位种子摘要，避免依赖返回类型变化的 StringHelper。必须实际加载同一 DLL 测两版。
2. 旧 schema 先经过当前游戏迁移链升级，不能向旧格式塞新版字段。
3. map_drawings 是压缩二进制，不能写空字符串或当 JSON；只修改相关玩家，添加保留现有数据。
4. 原生初始角色工厂不会自动填充遗物池，新建角色需初始化遗物池和 RNG，沿用房主解锁上下文。
5. 复制保留完整状态，不额外满血或清药水。
6. 原子提交前复核指纹；显示数据与指纹来自同一快照。
7. 原生弹窗层级低于工具 CanvasLayer，因此期间隐藏工具，弹窗退出后延迟恢复；取消或场景切换不执行操作。
8. 配置和本地化不能散放到游戏递归扫描的 mods 包；本地化嵌入 DLL，配置位于用户数据区。
9. Godot 的 Assembly.Location 可能为空，不能用它构造必需路径。
10. CanvasLayer 必须入树；根节点处于 _Ready 子节点初始化阶段时不能再 AddChild，入口延后一帧。
11. 进阶效果只对新角色调用一次。用临时 RunState 附着角色，按当前 API 选择原生 AscensionManager 构造函数。
12. 手动备份沿用 v2。撤销副本使用 v3，Hashes 记录恢复前的内容，ExpectedCurrent 记录恢复后的预期内容，空串表示不存在。恢复前后都按实际涉及的文件检查。
13. 原生弹窗脚本已由游戏程序集提供。若导出资源没有附带脚本路径文件，测试器根据程序集的 ScriptPathAttribute 挂载同名空目录项，仍需真实场景和原生控制器完成交互。

## 构建及证据

默认 build.ps1 构建 Release、用独立测试工程验证该 DLL，再同步 torelease。-Deploy 明确执行本地部署，旧目录完整移到 release，不触发工坊上传。

test.ps1 报告记录断言、跳过项和游戏/DLL 哈希，旧档只读到副本。历史 SDK 不含完整历史资源及依赖，历史 API 验证与当前安装资产验证分别报告。

2026-11-01：增加原生确认/取消/直接关闭的按钮回调验证；默认 headless，截图使用隐藏的屏幕外渲染，两者均强制 Dummy 音频并静音。当前安装 28 组/223 断言，截图轮 241；历史 SDK 207，原生资产与弹窗交互两项明确跳过。修复长路径裁切和中文备份页重新扫描文案，最新结果及包哈希见 docs/VALIDATION_0.3.0.md；本轮仅更新 staging/本地归档，部署仍是 10-28 构建。

尚需真实环境验收：Steam 双端接管和续档、第三方角色特殊初始化、安卓触摸和平台身份。不得把独立 Godot 测试写成这些实机项目已通过。

2026-11-01 后续：0.3.1 采用已确认的 A 深青灰风格，移除撕边底板和纹理按钮；NativeDialogs 保留原生确认/取消与热键，关闭原生文字自动放大并重设按钮最小尺寸，防止重新撑大和重叠。29 组：无头 257、含截图 285，均无失败；历史 SDK 222、跳过 2。已部署，旧包保存在 release/deployment-before-20261101-155824-335；详见 docs/VALIDATION_0.3.1.md。

2026-11-01 角色适配：0.3.2 使用 ModelDb.AllCharacters 可玩名单，排除酒狐的空牌组变身子类；角色名称使用原生 LocString，头像使用角色覆盖的 CharacterSelectIconPath。ModPlayerData 处理 RitsuLib v1 按玩家 ID 保存的扩展槽位，接管/复制/删除同步所有模组的 owner key，全新角色清理残留槽位且不继承状态。四个订阅角色的实际 DLL/PCK + RitsuLib 0.6.10 实现通过无头禁音验证；另有真实 RegisterPerPlayer 注册槽位读回验证。原版回归 301、角色场景 198、历史 SDK 266 条断言通过；后者缺原生资源跳过 2 项。仅本地部署，完整第三方启动与双端战斗未验；详见 docs/VALIDATION_0.3.2.md。

2026-11-01 已更新公开工坊条目 3747498878 至 0.3.2，英文和简体中文页面回读通过。
