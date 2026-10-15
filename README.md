# 杀戮尖塔2 Mod 合集

Slay the Spire 2 mods and tools by `@Bilibili我叫煎包`, developed with AI assistance.

本目录同时容纳主仓项目和独立仓项目。目录位置不代表 Git 归属：主仓保存下面列出的源码；独立仓由各自的 `.git` 管理，主仓忽略整个目录，不使用 submodule 或 gitlink。

## 主仓项目

| 项目 | 用途 | 文档 |
|---|---|---|
| NoClientCheats | 联机反作弊、房主侧拦截与诊断 | [README](NoClientCheats/README.md) |
| MultiplayerTools | 多人存档、角色模板与备份面板 | [README](MultiplayerTools/README.md) |
| MP_PlayerManager | 游戏内 FreeLoadout 扩展与外部 Python 存档工具 | [README](MP_PlayerManager/README.md) |
| RunHistoryAnalyzer | 对局历史异常检测与来源追溯 | [README](RunHistoryAnalyzer/README.md) |
| UpgradeBugRestore | 恢复卡牌选择面板的多选交互 | [README](UpgradeBugRestore/README.md) |
| SpireInstrument | 尖塔乐器，多音色演奏、MIDI 与联机同步 | [README](SpireInstrument/README.md) · [Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3813268898) |
| SharedConfig | 配置持久化与设置控件共享库，不是独立 mod | [README](SharedConfig/README.md) |

主仓项目的发行包位于 [GitHub Releases](https://github.com/Jianbao233/STS2_mod/releases)。当前功能、兼容性和构建参数以项目 README、源码及运行证据为准。

## 独立仓项目

| 项目 | 用途 | 仓库 |
|---|---|---|
| AutoModSubscriber | 联机缺失 mod 自动订阅与多余 mod 禁用 | [Jianbao233/AutoModSubscriber](https://github.com/Jianbao233/AutoModSubscriber) |
| ModListHider | 联机模组列表显示与原版模式 | [Jianbao233/ModListHider](https://github.com/Jianbao233/ModListHider) |
| LoadOrderManager | 模组加载顺序与预设管理 | [Jianbao233/STS2-LoadOrderManager](https://github.com/Jianbao233/STS2-LoadOrderManager) |
| MerchantBlacklist | 本机商店遗物、药水与卡牌黑名单 | [Jianbao233/MerchantBlacklist](https://github.com/Jianbao233/MerchantBlacklist) |
| RefreshShop | 本地商店刷新与配置 | [Jianbao233/RefreshShop](https://github.com/Jianbao233/RefreshShop) |
| StandardSeedHost | 联机指定种子开局 | [Jianbao233/STS2-StandardSeedHost](https://github.com/Jianbao233/STS2-StandardSeedHost) |
| PVP_ParallelTurn | 并行回合 PVP 实验 | [Jianbao233/sts2-parallel-turn-pvp](https://github.com/Jianbao233/sts2-parallel-turn-pvp) |
| DimensionalTraveler | 次元旅人协作角色，独立维护 | [Jianbao233/STS2-DimensionalTraveler](https://github.com/Jianbao233/STS2-DimensionalTraveler) |
| PhoneticEnglish | 英语音译本地化，独立维护 | [Jianbao233/STS2-PhoneticEnglish](https://github.com/Jianbao233/STS2-PhoneticEnglish) |

独立仓的构建、版本和 Releases 在对应仓库维护。克隆本仓不会自动下载这些目录。

## 历史项目

以下项目已停止维护，保留源码供历史参考，不作为当前安装或构建入口：

- ControlPanel、HostPriority、RichPing。
- MP_PlayerManager_v1、MP_PlayerManager_v2、MP_SavePlayerRemover。
- MP_SaveSlotsNative、_废弃_Manifest格式修复。

## 文件与构建约定

- 从对应项目目录执行其构建脚本。不同项目使用的 SDK 和发布参数不同，不统一套用旧版命令。
- `torelease/` 是本地 staging，`release/` 保存本地发行包；两者不进入 Git。
- `.godot/`、`bin/`、`obj/` 是生成目录，不进入 Git。这里的规则不改变游戏发行包内版本分发目录的结构。
- `_workshop_workspaces/` 保存本地工坊发布 workspace，不进入 Git；永久保留其中的 `mod_id.txt`。
- 发布只使用项目验证过的 staging。旧构建缓存、历史 zip 和部署目录不能反过来作为源码真源。
- 长期技术文档见 [docs](docs/README.md)；内部设计和执行计划在独立维护的私有文档区。

## License

MIT；独立仓和第三方依赖按各自许可证执行。
