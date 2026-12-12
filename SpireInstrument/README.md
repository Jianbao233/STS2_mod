# SpireInstrument / 尖塔乐器

游戏内可演奏的**多乐器浮窗**。等队友出牌、火堆休整的空档，按 `P` 唤出随手弹两句——联机的队友能同步听到。

- 依赖：`STS2-RitsuLib`（manifest 最低 `0.6.0`）
- manifest 最低游戏版本：`0.107.1`；本轮运行验证使用 `v0.115.0`，旧版仅核对编译兼容性
- [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3813268898)（公开条目，最新提交 v0.5.0）

## v0.5.0 · 篝火回响

按 `P` 打开面板，选「自由弹」或引导中的「篝火回响 · 四音成曲」。随手弹四下，可以重复。比如在光遇布局依次按 **Y I P K**，在原神布局按 **Z C B A**，两种弹法都会得到同一串音。再点「听回响」。

- **余烬**用分解和弦托着原句，约 8.5 秒。**星火**更跳跃，约 7.2 秒。换个曲风或音色就能重听刚才的四个音。
- 前半段按固定节拍重奏最近四个音，后半段接出答句，琴键跟着亮。遇到过高或过低的音，整句一起移动八度。用竖琴、钢琴或古筝更容易听清旋律。鼓和沙锤保留打击音色。
- 新按键会打断回响，替换最早的一个音。切布局或八度清空这四个音。录音时暂停收集，听回响不会覆盖录音或改变曲库选择。
- 点「复制回响」分享整首小曲和音色。朋友先将原录音码另存，再将收到的码复制到剪贴板，点「导入演奏码」和「回放录音」。导入会替换当前录音。
- 同版本联机从标准选人房间开始就能听到。回响沿用曲谱同步和听众静音设置，不用粘贴演奏码。

自动验证范围和限制见 [技术验收矩阵](REQUIREMENTS.md) 与 [联机验证](MULTIPLAYER_TEST.md)。

## 版本与发布状态

**v0.5.0 于 2026-12-13 提交至原公开条目**。[更新说明](https://steamcommunity.com/sharedfiles/filedetails/changelog/3813268898?l=schinese)介绍了篝火回响、切换曲风和分享演奏码。Steam 已确认新版内容与中英文介绍。检查本机是否已更新时，请以实际下载的 `mod_manifest.json` 中的 `version` 为准。

### 历史：v0.4.0 上传记录

**v0.4.0 已于 2026-10-26 上传工坊**：更新已有条目 `3813268898`，保持 public；本次更新说明为“优化了UI。”。中英文提交成功，Steam 日志与匿名公共 API 均确认新内容清单 `577792194409410449`，包体 457476 字节。

### 历史：v0.3.0 上传记录

v0.3.0 于 2026-10-18 更新到工坊条目 `3813268898`。该历史版本加入首分钟三卡片引导、SI3 演奏码、鼓掌/欢呼/爱心联机反应和 17 首内置曲；保留 MIDI 导入、自动演奏、跟弹和双布局。

### v0.4.0 本地验证记录

- 离线断言：**11631/11631 通过**（`build.ps1 -SelfTestOnly`）。
- 编译：**0 警告、0 错误**。
- 游戏内隔离自检：`verify-in-game.ps1` 当时 **PASS，failures=0**，版本 `0.4.0`。
- 真实隐藏渲染截图巡游：**11 张，PASS，failures=0**。证据：
  `D:\A-Developing\tmp\spireinstrument-v040-ui-final\run\verification.json`。
  本轮包含迷你/标准/大、双布局、中英文、听众条，以及 **1280×720 视口请求 200% UI 缩放**（实际按视口收敛）。截图文件在 `D:\A-Developing\tmp\spireinstrument-v040-ui-final\` 的 `spireinstrument_01_*.png` 至 `spireinstrument_11_*.png`。
- 联机自动回归：真实游戏房间 **88/88**、直接网络服务层 **88/88** 通过。两端的会话隔离、远端音色、听众策略与停止接收均为 true；服务层测试与真实房间测试分别保存结果。脚本覆盖范围见 [MULTIPLAYER_TEST.md](MULTIPLAYER_TEST.md)。

最终构建的无头、房间、服务层证据分别位于 `D:\A-Developing\tmp\spireinstrument-v040-accepted-engine\run\verification.json`、`spireinstrument-v040-accepted-room\verify-mp-result.json` 和 `spireinstrument-v040-accepted-service\verify-mp-result.json`。原始日志一并保留；截图轮与最终轮的具体边界见验收记录。

2026-10-26 发布前重新构建并对实际待发布 DLL 补跑验证：离线 11631/11631、无头 PASS、真实房间与直接服务层均 88/88。发布 DLL SHA-256 为 `0AAAEA51645A113501FC47A16596039EF7318C3634F3D6F594C597AFF287E843`；本轮证据位于 `D:\A-Developing\tmp\spireinstrument-release-20261026\`，本地历史包为 `release/SpireInstrument_v0.4.0.zip`。

## 玩法

| 层 | 说明 |
|---|---|
| 自由演奏 | 光遇风格 3×5（15 键）或原神风格 3×7（21 键）；键盘、鼠标共用同一发声与松键路径 |
| 自动演奏 | 17 首内置曲目，或导入自己的 `.mid`；带自动伴奏 |
| 跟弹引导 | 照着亮起的琴键，在圆环收拢时按下；支持 50% / 75% / 100% 练习速度，漏按有「辅助补音」兜底 |

**键位**：

- 光遇：`YUIOP / HJKL; / NM,./`
- 原神：`QWERTYU / ASDFGHJ / ZXCVBNM`

**导入自己的曲子**：在自动/跟弹面板点击“导入 MIDI”，打开 `%APPDATA%\SlayTheSpire2\songs\`，把 `.mid` 丢进去，曲目列表里就会出现。

**首屏与高级设置**：首屏提供音色、音量、模式、布局和琴盘；自动/跟弹时显示曲目与 MIDI 导入，自由弹时可直接录音和分享。听众控制独立显示，节拍器、预设和详细配置收在高级设置。浮窗支持迷你/标准/大三档；收起后是右下角音符图标。面板关闭时 `P` 唤出；光遇面板打开后 `P` 是正常琴键，`Esc` 收起面板。标题栏“关闭”额外停止本地曲谱。

## 当前技术行为

- **音色与曲库**：15 种音色，17 首内置曲（公有领域）+ MIDI 导入。声音由代码在运行时合成，不依赖外部音频文件。
- **录音与演奏码**：录音按真实按下/松开计时，松键补时值，停止录音会闭合仍在按住的音；重复按下不会重复记谱。演奏码格式为 `SI3:`，可选携带音色标识 `i`；旧码没有 `i` 时按默认 `harp` 回放，新码仅在音色不是默认值时写入 `i`。单条最多 512 个音符、10 分钟，边界会明确报错，不静默截断。
- **跟弹判定**：手动命中、辅助补音、漏按分开统计；完成率/准确率按 `命中 / (命中 + 辅助补音 + 漏按)` 计算，辅助补音计入分母。
- **联机**：实时音符走 **Unreliable**，曲谱与反应走 **Reliable**。`AudienceSession` 为每位队友维护独立播放器与声部组，曲谱声部和现场音统一受听众策略控制；支持全局静音、按人静音、战斗中静音及恢复。远端实时长音若丢失松键消息，有 **30 秒**自动释放兜底。
- **收起与关闭**：收起会停止录音并释放手动按住的琴键，但正在播放的曲谱和队友声音继续；轻量听众条仍提供鼓掌/喝彩/爱心、静音和“停止本机”。关闭面板会额外停止本地曲谱。
- **背景声压低**：乐器使用独立音频总线直达游戏 Master；演奏、自动播放或听到队友演奏时，默认平滑压低游戏音乐、环境音和音效 65%，结束后恢复。该功能只改运行时混音，不改玩家的游戏音量存档。

## 安装 / 构建

构建依赖（本机已就绪）：.NET SDK 9、NuGet 缓存含 `Godot.NET.Sdk 4.5.1`、游戏程序集目录 `F:\Steam\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64`、工坊 RitsuLib 目录（含 `RitsuLib.References.props`）。

```powershell
# 只跑离线自检（不需启动游戏）
.\build.ps1 -SelfTestOnly

# 完整流程：编译 + 自检 + 组装 torelease + 部署到游戏 mods 目录
.\build.ps1

# 只出包不部署
.\build.ps1 -NoLocalDeploy

# 换游戏分支编译，传入对应的游戏程序集目录
.\build.ps1 -Sts2DataDir "F:\Steam\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64"

# 游戏内隔离自检（PowerShell 7，目标游戏目录已放入同一份包，游戏进程已退出）
.\verify-in-game.ps1

# 游戏内截图巡游：窗口化跑一遍，产出真实渲染截图
.\verify-in-game.ps1 -Capture

# 两个独立游戏进程、真实房间的联机验收；最终结果以当次输出为准
.\verify-mp.ps1

# 标准选人大厅和独立网络服务分别互发两种回响
.\verify-mp.ps1 -Mode game -Campfire -OutDir .test/room
.\verify-mp.ps1 -Mode direct -Campfire -OutDir .test/service
```

`verify-in-game.ps1` 使用 PowerShell 7 的隔离环境参数（`Start-Process -Environment`）隔离 `APPDATA` / `TEMP`，以无头或隐藏渲染方式启动，音频驱动为 `Dummy`，不要求用户手动操作。两个验证脚本均支持 `-GameDir` 指向独立游戏目录，默认核对已放入的乐器与 staging 是否一致，不自动重建或部署乐器。`-Capture` 校验至少 13 张截图，包含两种布局播放回响的画面。

安装/更新时，将 `torelease/SpireInstrument.dll` 与 `mod_manifest.json` 放到游戏 `mods/SpireInstrument/`，并确保 RitsuLib 已安装。工坊上传不是本流程的一部分；上传前需另行核对 workspace 与审核记录。

设置文件：`%APPDATA%\SlayTheSpire2\mods_settings\SpireInstrument.json`。

## 文档索引

| 文档 | 内容 |
|---|---|
| [REQUIREMENTS.md](REQUIREMENTS.md) | 当前技术行为与验证矩阵（0.5.0） |
| [MULTIPLAYER_TEST.md](MULTIPLAYER_TEST.md) | 联机验证：自动真实房间 + 可选人工主观听感 |
| [DESIGN.md](DESIGN.md) | 历史设计记录与实现笔记；当前行为、验收口径以本 README 和 REQUIREMENTS 为准 |

## 已知特性与取舍（不是 bug）

* **拨弦（竖琴）稳态响度比持续音低约 11 dB**：拨弦是瞬态乐器，已顶到峰值上限 0.98，再响就必须削顶；听感上拨弦靠起音被感知。
* **和弦按发声数做线性补偿**（`1/N`）：保证不破音，代价是和弦整体略保守，可用音量滑块补回。
* **联机曲谱用固定起拍 + 可调补偿**：自动演奏默认 `lead=0.45s`，跟弹默认 `lead=2.0s`；跨地域若听出固定偏移，用面板“联机同步补偿”（0–500ms）自行校准。固定 lead 不能替代 RTT 测量，也不能单独证明公网听感齐拍。
* **远端实时长音有 30 秒兜底**：实时音符走 Unreliable，丢失松键时由 30 秒自动释放兜底，避免声部永久挂着。
* **SMPTE 时间基准的 MIDI** 按 480 tick/拍近似处理（真实文件极少用）。

## 目录

```
src/SpireInstrumentMod.cs     入口（[ModInitializer]）
src/Ui/PanelHost.cs           挂载 + 唤出键 + 输入独占
src/Ui/InstrumentPanel.cs     浮窗 UI 与演奏输入
src/Ui/Localizer.cs           建好 UI 后整树翻译（本地化）
src/Audio/InstrumentAudio.cs  声部池 + 采样缓存 + 独立乐器总线 / 游戏背景声压低
src/Audio/DuckingEnvelope.cs 背景声压低的起落与短音间隔保持（纯逻辑）
src/Audio/PcmRenderer.cs      纯 C# 合成（可离线自检）
src/Audio/ToneSynth.cs        PCM → AudioStreamWav
src/Audio/InstrumentLibrary.cs 乐器定义（15 音色 + 响度配平系数）
src/Core/ScaleMath.cs         纯 C# 音阶/吸附数学（可离线自检）
src/Core/MusicScale.cs        旧键位表（兼容历史离线测试）
src/Core/LyreLayout.cs        光遇/原神键位与音高映射
src/Core/Strings.cs           文案表（中→英，可离线自检）
src/Core/QuickStartFlow.cs    快速开始：首次体验卡片 + 推荐动作（可离线自检）
src/Core/SpireInstrumentSettings.cs 设置模型（纯 POCO，可离线自检）
src/Core/SettingsStore.cs     设置落盘（user://mods_settings/）
src/Core/ModSettings.cs       设置门面（防抖落盘）
src/Core/PerformanceCode.cs   SI3 演奏码编解码（可选音色，兼容旧码）
src/Core/PerformanceRecorder.cs 真实按下/松开录音模型（纯 C#）
src/Core/AudiencePolicy.cs     听众音量与静音策略（纯 C#）
src/Songs/CampfireEcho.cs     四音动机与两种编曲
src/Ui/CampfireStrip.cs       琴键轨迹、听回响与分享
src/Songs/SongModel.cs        记谱解析 + 编曲 + 键盘折叠（可离线自检）
src/Songs/SongLibrary.cs      17 首内置曲（公有领域）
src/Songs/MidiFileParser.cs   SMF 解析（可离线自检）
src/Songs/LearnJudge.cs       跟弹判定（可离线自检）
src/Songs/SongPlayer.cs       前视调度播放器
src/Songs/PerformanceSession.cs 本地演奏、录音与回放命令
src/Songs/SongFolder.cs       user://songs/ 扫描与加载
src/Net/NetMessages.cs        联机消息（音符 / 曲谱 / 鼓掌反应）
src/Net/InstrumentNet.cs      注册/收发/回环自检
src/Net/AudienceSession.cs    每位队友独立播放与听众控制
src/Net/NetLoopbackProbe.cs   进程内 ENet 回环探针
src/Net/MpTestDriver.cs       双进程验收驱动（仅命令行显式启用）
src/Ui/LyrePad.cs             自绘双布局琴盘
src/Settings/SettingsPage.cs  RitsuLib 原生设置页注册
src/SelfTest.cs               游戏内自检链（24 步）
src/SessionProbe.cs           录音时值、UI 重建与会话隔离回归
tests/SpireInstrument.Tests/  离线自检（含两种布局、全部八度的回响与演奏码往返）
```

## 作者

`@Bilibili我叫煎包`
