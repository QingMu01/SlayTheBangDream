# AGENTS.md

Slay the Spire 2 模组项目：两个 C# 项目，使用 Godot.NET.Sdk/4.5.1 + Harmony。构建、资源与环境手册见 [README.md](README.md)。

## 项目与硬约束

- 两个 mod 的 id 分别是 `BangDreamInSpire`（核心依赖）与 `ItsCrychic`（角色与内容）。
  mod id 是存档与本地化键的前缀（`BANG_DREAM_IN_SPIRE_*` / `ITS_CRYCHIC_*`），**改名等于破坏性变更**，不要随手动。
- 仓库唯一的解决方案是 `SlayTheBangDream.sln`（两个模组一起构建）；只构建单个模组用 `dotnet build <项目>/<项目>.csproj`，
  不要引用不存在的分项目 `.sln`。
- C# 代码位于各项目的 `Scripts/` 目录下，Godot 资源（图片、场景、本地化 JSON）位于以 mod-id 命名的子文件夹中（`BangDreamInSpire/BangDreamInSpire/`、`ItsCrychic/ItsCrychic/`）。
- **三类资源目录必须分清**：mod 自己的资源（`<mod-id>/`）受 git 跟踪并进模组 pck；美术资产（`**/images/**`、`mod_image.png`、Spine 的 `.skel` / `.atlas` / `skeleton.png` 及其 `.import`）因**分发合规不入库**，不要为了「让仓库完整」把它们加回 git；本体同步目录已被 `.gitignore` 忽略、不进 pck，
  场景按本体 uid 引用。完整边界、同步脚本与新克隆步骤见 [README.md](README.md) 的「资源与仓库边界」。
- **命名空间**与 `Scripts/` 下目录结构完全对应，且第一段等于 mod 目录名（`BangDreamInSpire` / `ItsCrychic`）；卡图路径依赖它，
  写错会静默回退默认立绘（见 [`docs/card-authoring.md`](docs/card-authoring.md) 第 1.1 节）。
- **抽象类命名**：`ItsCrychic` 的角色卡 / 遗物基类用 `Abstract` 前缀（`AbstractSakikoCard` 等）；`BangDreamInSpire` 的共享抽象类**不带**前缀
  （`BandCardModel`、`MusicCardModel`、`BandPowerModel`、`BandRelicModel`、`BandTemporaryPowerModel`、`HiddenRelic`、`BandMemberModel`）。
- 项目全局启用 `<Nullable>enable</Nullable>`、`<LangVersion>13.0</LangVersion>`、`<ImplicitUsings>true</ImplicitUsings>`。

## 分支与游戏版本

| 分支 | 用途 | 游戏本体 | 解包源 |
|---|---|---|---|
| `main` | 游戏本体稳定分支发布线 | 0.111.0 | `../sts2unpack/0.111.0/src` |
| `beta` | 游戏本体测试分支发布线 | 0.115.0 | `../sts2unpack/0.115.0/src` |

- `main` 与 `beta` 长期共存，**不要**用 `feature/*` 承载长期分支。
- **两个 mod 清单里的版本声明随分支走，不跨分支合并**：`min_game_version`（`beta` 0.115.0 / `main` 0.111.0，
  取编译所用解包源的 API 地板值；0.115 起有破坏性 API 变更，旧本体不可加载）与 `dependencies[STS2-RitsuLib].min_version`
  （当前两分支均为 0.6.26）须与 `Directory.Build.props` 的 `PackageReference` **三处一起对**。清单里的版本声明只是加载门槛，
  不会自动跟随编译引用，漏改会在运行期炸 API 不匹配。
- 手动切换构建目标时用命令行 `-p:Sts2Dir=...` 或环境变量 `STS2_DIR` 覆盖，**不要**改被跟踪的 `Directory.Build.props` 默认值；切换后必须重新构建。
- 跨分支同步共享改动时，只合并源码、文档与场景文本；合并后必须在目标版本上重新构建 + 无头运行，不能只看能编译。

## 依赖版本权威

- **STS2-RitsuLib 的版本以 NuGet 编译引用为准**：唯一权威是 `Directory.Build.props` 里的 `PackageReference Include="STS2.RitsuLib"`（当前 0.6.26）。
  **不要为了「适配 beta」改这个引用**：上游通过自身的兼容层支持多个本体版本，分支差异只来自本体 API。本地源码与游戏目录 `mods/STS2-RitsuLib/mod_manifest.json` 只作参考，不得据此下版本结论。
- 依赖与源码查阅（路径覆盖、RitsuLib XML 分片、解包源与日志位置）见 [README.md](README.md) 的「依赖与源码查阅」。

## 开发约定

- **代码注释只写「为什么」**：不复述代码与调用顺序，不写「先…再…最后」的分步流程或箭头时间线，
  不把设计散文与工作过程痕迹（本次 / 实测 / 录帧 / 计划 § / 阶段编号）留在注释里。长设计说明写进 `docs/`，代码里留一句摘要 + 章节指路；
  同一处行内注释不超过 2 行。判定、正反例与自检三问见 [`docs/comment-authoring.md`](docs/comment-authoring.md)，写码后按第 4 节自查。
- **新增、修改、重构卡牌**遵循 [`docs/card-authoring.md`](docs/card-authoring.md)（规范与验收），执行流程见 [`.agents/skills/card-development/SKILL.md`](.agents/skills/card-development/SKILL.md)。
- **特效**：基类默认继承 `Node2D`，仅当明确需要「飞行道具」或「异步伤害」（命中时刻要驱动玩法结算）时才继承 `NBangDreamFlyingVfx`。
  创作与调试按 [`docs/vfx-authoring.md`](docs/vfx-authoring.md) 与 [`.agents/skills/vfx-authoring/SKILL.md`](.agents/skills/vfx-authoring/SKILL.md)、[`.agents/skills/vfx-studio/SKILL.md`](.agents/skills/vfx-studio/SKILL.md) 执行；统一舞台通过 `python3 tools/vfx/studio.py preview` 启动，
  操作与录制见 [`docs/vfx-studio.md`](docs/vfx-studio.md)，预览机制见 [`docs/vfx-preview-mechanism.md`](docs/vfx-preview-mechanism.md)。
- **特效素材接入**依照 [`docs/vfx-authoring.md`](docs/vfx-authoring.md) 第 4 节：候选先保存到 `.scratch/vfx/`；拟复制的文件运行 `.agents/skills/vfx-authoring/scripts/check_asset_origin.py` 校验归属；`BODY` 直接引用本体 UID，
  `LOCAL` 放入 `images/vfx/<特效名>/`，`REVIEW` 先核对；正式来源与触发点写入 [`docs/mechanic-authoring.md`](docs/mechanic-authoring.md)。特效目录**不产出** `README.md` / `SOURCES.md`。
- **临时文件只落 `.scratch/`**：所有中间产物统一放仓库根 `.scratch/`，按用途分子目录（`.scratch/vfx/`、`.scratch/cleanup/` 等）。
  不得在仓库根、`docs/`、脚本目录另建 `tmp` / `scratch` / `.tmp` 目录，也不要散落到系统临时目录；需要长期留档的结论写进 `docs/`。该目录已被 `.gitignore` 忽略、随时可整体删除。
- **删除任何文件前**遵循 [`docs/cleanup-authoring.md`](docs/cleanup-authoring.md)（判定与安全域）与 [`.agents/skills/obsolete-file-cleanup/SKILL.md`](.agents/skills/obsolete-file-cleanup/SKILL.md)：
  以引用图为唯一判据（不得凭 grep 无命中）、四态分流、三档分档、**签字后才删**、sidecar 与源同生共死、删除后必须残留搜索 + 构建验证。本体同步目录与用户未跟踪的 WIP 一律不碰。
- **模块耦合边界由脚本守**：`python3 tools/check-architecture.py` 检查依赖方向（内容模组只用稳定契约、机制层不直接依赖 UI、核心不出现角色专属标识符），HARD 违规时 exit 1。
  规则与例外登记见 [`docs/architecture/coupling-boundaries.md`](docs/architecture/coupling-boundaries.md)；新增例外必须写进脚本 `ALLOWLIST` 并注明原因，收口时用 `--strict`。

## Git 约定

- 一切改动以 `beta` 分支作为基准点，日常开发从 beta 开分支并合回 beta；main 只在发布时从 beta 合并，不直接接收 feature。
- 改动前：确认 `git status` 干净，然后根据任务类型新开一条分支。
- 改动中：按逻辑单元提交，message 写明改了什么、为什么；不改历史、不自动 push。
- 改动后：使用表格汇报变更内容。

## 本地化

- 修改 Card、Power 或 Relic 时需要同步修改其本地化文件；JSON 文件位于 `BangDreamInSpire/BangDreamInSpire/localization/zhs/` 和 `ItsCrychic/ItsCrychic/localization/zhs/`，是运行时加载的资源文件。
- 改完跑 `python3 tools/localization.py check`：校验表名、键集合、占位符与重复键；新增语言用 `stub` 铺骨架。
- `固有`、`消耗`、`虚无`等关键字由游戏自动添加说明，无需主动在本地化文件中添加。

## 游戏钩子

- 原版游戏提供 `Hook` 类（`MegaCrit.Sts2.Core.Hooks.Hook`）统一处理游戏事件。
- `BangDreamInSpire` 通过 `BangDreamHook` 类处理一系列自定义 Hook 接口（在 `Scripts/Interfaces/GameHook/` 下）供模组实现自定义游戏行为。
