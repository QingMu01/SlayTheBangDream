# SlayTheBangDream

《Slay the Spire 2》的 BanG Dream! 企划：一个核心模组 + 一个角色内容模组。

## 项目

| 子项目 | mod id | 定位 |
|---|---|---|
| [`BangDreamInSpire/`](BangDreamInSpire/) | `BangDreamInSpire` | **核心模组**：通用前置依赖（组件 / 机制 / 特效）+ 新增层级与新怪物 |
| [`ItsCrychic/`](ItsCrychic/) | `ItsCrychic` | **角色内容模组**：Crychic 乐队角色与配套卡牌 / 遗物 / 机制，依赖核心模组 |

仓库唯一的解决方案是 `SlayTheBangDream.sln`（两个模组一起构建）；
C# 代码在各项目 `Scripts/` 下，Godot 资源（图片、场景、本地化 JSON）在 mod-id 命名的子文件夹中
（`BangDreamInSpire/BangDreamInSpire/`、`ItsCrychic/ItsCrychic/`）。
两个 mod id 是存档与本地化键的前缀（`BANG_DREAM_IN_SPIRE_*` / `ITS_CRYCHIC_*`），**改名等于破坏性变更**。

## 构建

需要 .NET 9 SDK、Godot 4.5.1（Mono 版）、游戏本体与 [STS2-RitsuLib](https://github.com/BAKAOLC/STS2-RitsuLib)。

```bash
# 指向自己的游戏本体（优先级从高到低）
#   1) 命令行： -p:Sts2Dir=/path/to/Slay\ the\ Spire\ 2
#   2) 环境变量：STS2_DIR / GODOT_EXE

# 企划总解决方案（两个模组一起构建；仓库里只有这一个 .sln）
dotnet build SlayTheBangDream.sln -c Debug

# 或只构建其中一个
dotnet build BangDreamInSpire/BangDreamInSpire.csproj -c Debug
dotnet build ItsCrychic/ItsCrychic.csproj -c Debug
```

部署到游戏目录时建议用工作区内目录重定向，避免写进 Steam 安装目录。
**重定向 `Sts2Dir` 时必须同时固定 `Sts2DataDir`**（它的默认值由 `Sts2Dir` 派生，否则本体引用会解析到空目录）：

```bash
dotnet build SlayTheBangDream.sln -c Debug \
  -p:Sts2Dir="$PWD/bin/BuildDeploy" \
  -p:Sts2DataDir="$(dotnet msbuild BangDreamInSpire/BangDreamInSpire.csproj -getProperty:Sts2DataDir)"
```

打包模组 pck 用 `dotnet publish`：`ExportPck` 目标会先 `--import`，再跑
`tools/check-resource-uids.py` 校验场景 `ext_resource` 的 uid 与 `.import`/`.uid` 实际值，
发现漂移（典型原因：恢复美术时漏了 `.import`，引擎重新生成了新 uid）即中止打包，
最后才 `--export-pack`。

```bash
dotnet publish BangDreamInSpire/BangDreamInSpire.csproj -c Release
python3 tools/check-resource-uids.py   # 也可单独跑，只校验不打包
```

## 资源与仓库边界

三类资源目录必须分清：

- **mod 自己的资源**：`<mod-id>/`（`BangDreamInSpire/BangDreamInSpire/`、`ItsCrychic/ItsCrychic/`），
  受 git 跟踪，会进模组 pck。
- **美术资产**：`**/images/**`、`mod_image.png`、Spine 的 `.skel` / `.atlas` / `skeleton.png` 及其 `.import`，
  因**分发合规不入库**，只保留在本机。新克隆必须另行获取并放回对应路径，否则编辑器里图片引用显示缺失
  （**C# 编译不受影响**）。不要为了「让仓库完整」把它们加回 git，`.gitignore` 已显式排除。
- **本体资源**：`<mod-id>/{images,scenes,animations,fonts,materials,models,shaders,themes,addons/mega_text}`，
  由 `tools/sync-sts2-assets.sh` 从解包源同步到 `BangDreamInSpire` 与 `ItsCrychic` 两个工程；已被 `.gitignore` 忽略、
  只服务编辑器与 VFX Studio、被两个 `export_presets.cfg` 的 `exclude_filter` 挡在 pck 之外。场景按**本体 uid**
  （`res://images/...`）引用它们，**新克隆必须先跑该脚本**，否则编辑器与内容工程 Studio 里这些引用会显示资源缺失。
  默认同时同步到核心与内容工程（内容工程的本体资源只服务编辑器与 VFX Studio，不进模组 pck）：

  ```bash
  tools/sync-sts2-assets.sh
  ```

新克隆步骤：先跑 `tools/sync-sts2-assets.sh`，再按需补齐本机美术资产。

## 依赖与源码查阅

- **本体定位可覆盖**：`Sts2Dir` / `Sts2DataDir` / `GodotExe` 的解析优先级为
  命令行 `-p:` > 环境变量 `STS2_DIR` / `GODOT_EXE` > `Directory.Build.props` 默认值。
  `Sts2DataDir` 默认由 `Sts2Dir` 派生；**把 `Sts2Dir` 重定向到工作区时，必须同时固定 `Sts2DataDir`**，
  否则本体引用会解析到空目录。本机路径不同时用命令行参数或环境变量覆盖，不要改被跟踪的
  `Directory.Build.props` 默认值。
- **STS2-RitsuLib**：文档见其 `README.zh.md` 与 `docs/pages/guide/*.md`。XML 文档在 NuGet 包内且**按程序集分片**：
  `~/.nuget/packages/sts2.ritsulib/<版本>/lib/net9.0/` 下 `STS2-RitsuLib.Runtime.xml`（主 API）、`.Ui.xml`、
  `.Settings.xml`、`.Shared.xml`；同目录的 `STS2-RitsuLib.xml` 是**空壳**，查文档别读它。
- **游戏本体**：`sts2.dll` 的同名 XML 文档在本体安装目录
  （`dotnet msbuild BangDreamInSpire/BangDreamInSpire.csproj -getProperty:Sts2DataDir`）。
  查本体实现读解包源 `../sts2unpack/<版本>/src`（`main` 用 0.111.0、`beta` 用 0.115.0；可用 `$STS2_UNPACKED` 覆盖，
  或用 `tools/sync-sts2-assets.sh -s` 指定）。
- **日志**：当前环境下，游戏日志默认放置于 `~/.local/share/SlayTheSpire2/logs`。

## 分支与版本

分支划分、各分支对应的本体与解包源、长期共存与版本声明同步规则见 [`AGENTS.md`](AGENTS.md) 的「分支与游戏版本」。

版本号口径：游戏本体取游戏日志的 `Release Version`（`~/.local/share/SlayTheSpire2/logs/godot.log`，
也可看 `[RitsuLib.Loader] Host=`），解包源取 `../sts2unpack/<目录名>`。两者差一个补丁位是正常的
（当前 beta：0.115.0 本体 / 0.115.0 解包）。

## 项目规范

开发规范在 [`docs/`](docs/)，可执行工作流在 [`.agents/skills/`](.agents/skills/)：

| 文档 | 内容 |
|---|---|
| [`AGENTS.md`](AGENTS.md) | 仓库硬性约定、分支与版本（改任何东西前先读） |
| [`docs/card-authoring.md`](docs/card-authoring.md) | 卡牌实现规范 |
| [`docs/mechanic-authoring.md`](docs/mechanic-authoring.md) | 机制接入规范 |
| [`docs/vfx-authoring.md`](docs/vfx-authoring.md) | 特效规范和[预览机制](docs/vfx-preview-mechanism.md) |
| [VFX Studio 操作手册](docs/vfx-studio.md) | 战斗舞台、离线素材、调参和原速录像。运行 `python3 tools/vfx/studio.py preview` |
| [`docs/comment-authoring.md`](docs/comment-authoring.md) | 代码注释判定与自检 |
| [`docs/cleanup-authoring.md`](docs/cleanup-authoring.md) | 删除文件前的判定与安全域 |
| [`docs/performance-monitoring.md`](docs/performance-monitoring.md) | 性能诊断（BDS-Perf）报告与读法 |
| [`docs/architecture/coupling-boundaries.md`](docs/architecture/coupling-boundaries.md) | 模块依赖边界与检查规则 |
| [`docs/architecture/music-cardtype-and-skin-isolation.md`](docs/architecture/music-cardtype-and-skin-isolation.md) | 音乐牌 CardType 与皮肤隔离的决策记录（ADR） |
| `docs/cleanup-log.md` | 执行清理后由脚本生成并追加的批次记录（清理脚本首次执行时生成） |
| [`tools/localization.py`](tools/localization.py) | 本地化表校验 / 骨架生成 / 术语表抽取 |

可执行工作流：[卡牌开发](.agents/skills/card-development/SKILL.md) · [特效创作](.agents/skills/vfx-authoring/SKILL.md) · [舞台调试](.agents/skills/vfx-studio/SKILL.md) · [过时文件清理](.agents/skills/obsolete-file-cleanup/SKILL.md)。规范回答「应该长什么样」，skill 回答「按什么顺序做」。
