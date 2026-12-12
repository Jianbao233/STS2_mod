# 项目日志 (Changelog)

---

## 2026-12-13 — v0.4.0 存档恢复与新版角色适配

- 接管和移除会同步处理房间待发奖励，避免续局引用离队玩家。新增或复制玩家不继承这些奖励。
- 新建角色按当前游戏模式应用开局进阶效果，保留已有角色的状态。写入前检查缺失内容并提示具体 ID。
- 玩家卡片常显身份。切换添加方式或角色保留好友选择，取消确认保留已选玩家和输入。仅剩房主时可直接转到添加页。
- 选档显示模式和修改时间，刷新同步已选内容。独立处理损坏档与非标准目录。
- 备份支持筛选、翻页及按文件撤销。确认期间复核来源与目标，拒绝误删未知文件和临时副本。旧压缩副本恢复为游戏可读取的文本。

## 2026-11-01 — v0.3.2 模组角色与扩展存档适配

- 使用游戏/框架注册的可玩角色列表，排除隐藏变身；全新角色创建拒绝非可玩 ID。
- 读取角色模组自己的本地化名称与头像资源，兼容命名空间模型 ID 和自定义资源目录。
- 接管、复制、删除同步 RitsuLib v1 玩家扩展数据；全新角色使用框架默认值，保留 run 级状态与未知 payload。
- 损坏/未来扩展格式、接管或复制目标的残留数据冲突拒绝写入，自动备份保留修改前的原始扩展数据。
- 实际酒狐、无厌沙虫、瓦伦希娜和艾佩莉雅 DLL/PCK 的无头禁音隔离验证，以及真实 RitsuLib 注册槽位读回；原版和历史 SDK 回归通过，详见 docs/VALIDATION_0.3.2.md。

---

## 2026-11-01 — v0.3.1 深青灰现代界面

- 六页统一为深青灰、青蓝与暖金主题；侧栏导航、角色头像列表、右侧操作卡片，窗口变窄时自动上下排列。
- 添加页拆分复制/全新模式，原生初始角色头像可直接选择；输入不自动填入当前玩家 ID。
- 原生确认弹窗保留控制器、模态遮罩及热键，外观统一；修复原生最小尺寸与文字自动放大影响布局的问题。
- 备份恢复后刷新列表与状态；保留其他弹窗已打开时的互斥检查。
- 新增列表选择到复制/全新添加/移除/接管的交互测试，最大字号与 960×640 布局验证；无头 257、截图 285 条断言通过。

---

## 2026-11-01 — v0.3.0 禁音自测与界面修正

- 测试进程强制 Dummy 音频并静音主总线，记录实际音频/显示驱动；区分无头业务测试与隐藏窗口截图。
- 增加页面按钮到原生弹窗的确认、取消、直接关闭及结果重载验证，保留六页和操作结果截图。
- 备份与设置页长路径按字符换行，避免横向裁切；补齐中文“重新扫描”文案。
- 当前和历史 SDK 使用同一 Release DLL 通过验证；本地归档与 staging 已更新，未替换部署或上传工坊。

---

## 2026-10-28 — v0.3.0 存档业务重构

- 六个正式页面统一业务接口，复用原生确认弹窗、字体和面板/按钮资源。
- 原生角色工厂正确创建球槽、卡组、遗物池、解锁及 RNG；复制保留生命和药水。
- 接管和删除同步历史与原生二进制涂鸦；一人联机档继续可选，兼容短玩家 ID。
- 写前原生 schema 迁移及完整 RunState 校验，保留未知 JSON、精确数值与 UInt64 ID。
- 操作携带选中时指纹，拒绝覆盖新数据；自动备份和原子提交。
- 备份记录完整身份和哈希，取消跨档回退；恢复前创建撤销备份，异常时回滚已写文件。
- 修复设置类型与快捷键；本地化嵌入 DLL，设置放用户数据区。
- 构建路径可配置，默认不部署；增加 Godot 原生业务、历史 SDK 和页面渲染验证。
- 未发布实验源码保留并排除运行包；未执行 Steam 工坊上传。

---

## 2026-04-07 — MultiplayerTools v0.2.0 安卓存档适配与主菜单安全限制

### 变更内容

1. **工具入口限制为主菜单首页**
   - 悬浮按钮离开主菜单首页时自动隐藏，返回主页面时自动恢复
   - 快捷键 `F1` 仅在主菜单首页生效
   - 工具面板本体增加守卫，避免在游戏过程中被误打开导致风险操作

2. **新增安卓端存档路径适配**
   - 存档扫描不再只依赖 PC 的 `steam/{id}` 目录
   - 现可同时识别 `steam` / `default` / `editor` 账户目录
   - 兼容安卓实际目录结构：`user://default/{localPlayerId}/[modded/]profileN/saves/`

3. **新增安卓端本地玩家 ID 适配**
   - 移动端不再显示“Steam ID unavailable”占位
   - 改为读取游戏本体的本地玩家 ID 作为当前身份
   - 在当前测试设备上，本地玩家 ID 为 `1`

4. **设置页与备份扫描同步适配安卓路径**
   - 设置页显示的 Save root / Backup root 改为实际运行平台路径
   - 备份页的 legacy backup 扫描逻辑同步支持非 Steam 账户目录

5. **实机验证通过**
   - 已将 PC 端多人联机存档改写为安卓本地玩家 ID 后部署到手机
   - 手机端可以成功读取该多人存档
   - 说明安卓端多人联机存档格式与 PC 端一致，之前的核心问题是路径与本地 ID 适配

---

## 2026-04-02 — MultiplayerTools 删除玩家后存档列表不刷新

### 根因

`RemovePlayerPage` 和 `AddPlayerPage` 成功修改存档文件后，调用 `ReloadSave()` 刷新内存数据，但 **没有重新扫描 `AllProfiles`**。

`SaveSelectPage` 的存档列表数据源是 `MpSessionState.AllProfiles`（启动时一次性扫描缓存），其中每个 `SaveProfile` 的 `PlayerCount` 字段在启动时从 `current_run_mp.save` 读取。删除玩家后，这个缓存值仍然是 2，导致工具的 SaveSelect 列表无法反映最新状态。

此外，删除成功后切换到 Takeover 页面（`SwitchPage(PAGE_TAKEOVER)`），如果此时 AllProfiles 缓存未刷新，Takeover 页面的玩家列表也可能显示旧数据。

### 修复

1. **`ReloadSave()` 新增 `RefreshProfiles()` 调用** — `LoadSave` 成功后立即重新扫描所有 profile，使 `SaveProfile.PlayerCount` 反映磁盘最新值。`RefreshProfiles()` 会触发 `ProfilesChanged` 事件，`MpPanel.OnSessionProfilesChanged` 自动重建 SaveSelect 页面。

2. **`RemovePlayerPage` 成功后改为 `RefreshCurrentPage()`** — 不再跳转到 Takeover 页面（避免 AllProfiles 未刷新的窗口期），直接重建当前页面，`Build()` 会重新从 `MpSessionState.GetPlayers()` 读取新的玩家数量。

3. **`AddPlayerPage` 同样改为 `RefreshCurrentPage()`** — 保持一致。

4. **`EnumerateSaveRoots()` 改为 `internal`** — `BackupPage.cs` 需要访问。

5. **`WriteSaveFile()` 新增 `makeBackup` 参数** — 向后兼容。

6. **`SaveManagerHelper.DebugNdjsonLogPath`** — 新增 internal 属性，供调试日志使用。

---

## 2026-04-01 — NCC v1.3.0 卡组状态回滚检测

### 新增：卡组状态回滚检测

多人联机时，客机可能在休息点/事件中利用 UI bug（键盘方向键多选卡牌）超额升级、删除或转化卡牌。

**检测机制**：主机在执行休息点/事件选项后记录卡组快照（`RestSiteSynchronizer.ChooseOption` Postfix），收到客机同步消息时对比（`CombatStateSynchronizer.OnSyncPlayerMessageReceived` Prefix），不一致则强制回滚。

**覆盖场景**：
- 篝火升级（SMITH）—— 可检测超额升级
- 篝火烹饪（COOK，删2张）—— 可检测超额删除
- 所有涉及卡牌选择的遗物触发（`Pomander`、`PrecariousShears`、`NewLeaf` 等）
- 所有涉及卡牌选择的活动事件（`Trial`、`ZenWeaver` 等）

**不覆盖**：战斗中的卡牌操作（Entropower、TriBoomerang 等）—— 无合适的休息点同步时机。

**回滚方式**：通过 `INetGameService.SendMessage<SyncPlayerDataMessage>` 向作弊客机定向发送正确卡组状态，`SyncWithSerializedPlayer` 自动重建卡组。

**新增文件**：`NoClientCheats/DeckSyncPatches.cs`

---

## 2026-04-01 — MultiplayerTools 面板不可见 Bug 修复

### 问题描述
按 F1 后，面板完全不显示（无报错，无任何 UI）。

### 根本原因

`MpPanel.Build()` 中创建了 `CanvasLayer`，但**从未将其加入场景树**：

```csharp
// 之前 — _layer 创建后直接 AddChild 子节点，但 _layer 本身不在树中
_layer = new CanvasLayer { Layer = 200, Name = "MpPanel" };
_layer.AddChild(backdrop);   // backdrop 的父节点存在，但 _layer 不在树中
_layer.AddChild(_panel);
```

结果：`_layer` 及其全部子节点在 Godot 渲染阶段完全不可见，因为 Godot 的渲染器只遍历场景树中的节点。

### 调试过程

1. **误判阶段** — 检查了锚点、偏移量、`UiFont.ApplyTo`、样式覆盖等，均未发现问题
2. **关键发现** — 尝试用 `Timer` 延迟打印调试信息时，Godot 报错：`Unable to start the timer because it's not inside the scene tree`
3. **推论** — 该报错暗示 `_layer` 在 F1 触发时不在场景树中，进而怀疑 `CanvasLayer` 从未被加入根节点
4. **确认** — 检查 `Build()` 代码，发现 `_layer = new CanvasLayer(...)` 后没有 `AddChild(_layer)` 调用

### 修复内容 (`MpPanel.cs`)

1. **核心修复** — 在 `Build()` 中，`_layer` 创建后立即加入场景树：
   ```csharp
   _layer = new CanvasLayer { Layer = 200, Name = "MpPanel" };
   (Engine.GetMainLoop() as SceneTree)?.Root?.AddChild(_layer, false, Node.InternalMode.Disabled);
   ```

2. **backdrop 锚点补全** — 确保全屏遮罩正确填满：
   ```csharp
   var backdrop = new ColorRect {
       AnchorLeft = 0, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 1,
       OffsetRight = 0, OffsetBottom = 0,
       Color = Panel.Styles.Backdrop,
       MouseFilter = Control.MouseFilterEnum.Ignore
   };
   ```

3. **_panel 偏移补全** — 响应锚点的 `OffsetRight`/`OffsetBottom`：
   ```csharp
   _panel = new Panel {
       AnchorLeft = 0.5f, AnchorRight = 0.5f,
       AnchorTop = 0.5f, AnchorBottom = 0.5f,
       OffsetRight = 500, OffsetBottom = 600,
       OffsetLeft = -250, OffsetTop = -300,
       MouseFilter = Control.MouseFilterEnum.Ignore
   };
   ```

4. **_mainVBox 锚点补全** — 确保 `VBoxContainer` 填满面板：
   ```csharp
   _mainVBox = new VBoxContainer {
       AnchorLeft = 0, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 1,
       OffsetRight = 0, OffsetBottom = 0
   };
   ```

### 经验教训

1. **Godot 中节点必须入树才能工作** — 创建节点只是内存分配，渲染、输入、生命周期全部依赖 `GetTree() != null`
2. **日志会说谎** — `_layer.Visible = true` 在日志中出现不代表节点在正确的父节点下。只说明赋值语句执行了
3. **调试 Godot UI 时，第一步永远是检查 `node.GetTree() != null`**
4. **CanvasLayer 是独立的层** — 它本身需要通过 `SceneTree.Root.AddChild()` 显式加入根节点，不能依赖 Godot 的场景合并机制
