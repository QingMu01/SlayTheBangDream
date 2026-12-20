# VFX Studio 操作手册

在仓库根执行下面的命令。Studio 有两套 Godot 工程入口：`core` 对应 `BangDreamInSpire`，`content` 对应 `ItsCrychic`；两边共用同一套 Studio 逻辑和 `res://Studio/vfx_studio.tscn` 场景路径。默认用 `core`，预设名只在 `content` 里存在时会自动切到 `content`，也可以用 `--project` 显式指定。

```bash
python3 tools/vfx/studio.py preview
python3 tools/vfx/studio.py check standard --hide player,enemies,ui --guides --no-build
python3 tools/vfx/studio.py record standard --no-build
python3 tools/vfx/studio.py check --project content oscillation surge mutsumi oblivion_form --no-build
python3 tools/vfx/studio.py preview --project content standard
```

核心 [standard](../BangDreamInSpire/Studio/standard.json) 展示玩家余音、飞行音符、信号触发的命中和通用槽位扫光；内容包 [standard](../ItsCrychic/Studio/standard.json) 展示震荡/激荡、祥子打击、触键无影、元素印框/身印、遗忘形态月轮与睦提线木偶，另有 [oscillation](../ItsCrychic/Studio/oscillation.json)、[surge](../ItsCrychic/Studio/surge.json)、[mutsumi](../ItsCrychic/Studio/mutsumi.json)、[oblivion_form](../ItsCrychic/Studio/oblivion_form.json) 独立预设。也可以在 Godot 中打开对应工程的 `res://Studio/vfx_studio.tscn` 按 F6 运行标准预设。

## 1. 环境与输出

- 依赖本项目的 .NET、Godot Mono、游戏程序集和 Python 3.10+。命令从 MSBuild 读取 `GodotExe` 和 `Sts2DataDir`。切换版本时按 [项目说明](../AGENTS.md) 选择对应解包源。
- 新工作区按 [资源配置](../README.md) 同步本体（默认同时同步两个工程；只补内容工程可运行 `bash tools/sync-sts2-assets.sh ItsCrychic`），恢复本机美术资产后分别对 `BangDreamInSpire` / `ItsCrychic` 运行 Godot 导入。内容工程首次同步后需要 `--import` 一次，本体资源与内容包贴图才会被 Godot 识别。Spine 模型需要编辑器可用的 Spine 扩展。缺少模型或扩展时，日志会标记占位角色。背景、HUD 贴图和特效自身资源仍需就绪。
- `preview` 打开交互窗口。`check` 用固定帧率无头运行一轮，检查加载、参数、时间轴和引擎错误。`record` 需要图形环境和 FFmpeg，默认 60 fps，窗口保持可见，录完一轮自动合成 MP4。
- `check` 与 `record` 可同时传多个预设，按输入顺序逐个运行。每批构建一次，命令行覆盖项应用到每份预设。发生错误时停止，已完成的输出保留。
- 每个预设打印独立目录 `.scratch/vfx/studio/<预设>-<随机串>/`。其中 `preset.json` 是本次实际输入，录像为 `studio.mp4`。预览和检查日志在同目录，录制日志和 PNG 序列在命令打印的 `.scratch/vfx/rec/` 子目录。
- 只改 JSON 或本地候选可加 `--no-build`。改 C# 后重新构建，换项目内图片后重新导入；`--project content` 构建 `ItsCrychic.csproj`，`record` 也按所选工程传给录制脚本。舞台代码使用 `TOOLS` 条件编译，发布预设排除舞台目录。

## 2. 调试

| 按键 | 操作 |
|---|---|
| 空格、右方向键 | 暂停或继续、推进一个处理帧 |
| R、F5 | 按当前配置重播、重载本次运行的 JSON 并重建舞台 |
| -、= | 减半、加倍播放速度，范围 0.125–4 倍 |
| P、E、B、U | 玩家、敌人、背景、整组 UI |
| L、I、H、S | 血条、意图、手牌、演奏区 |
| G | 命中框、特效锚点与目标名 |

命令行启动后编辑打印出的 `preset.json`，按 F5 复看。切换素材或序列时，编辑带 `asset` 的原始预设后重新运行命令，让启动器重新解析帧表。要保留对照版本，另存到 `.scratch/vfx/` 并把文件路径用作下一次命令的预设参数。热键开关只影响当前窗口，录像使用命令参数和预设。

```bash
python3 tools/vfx/studio.py preview --effect flying_music_note_default --from player --target enemy0 --set Speed=1140 --set TrajectoryVariation=0
python3 tools/vfx/studio.py preview --effect perform_flash_vfx --target slot1 --layer overlay
python3 tools/vfx/studio.py record --effect music_crystal_hit_vfx --hide-node Glow --hide-node Sparks --duration 1
python3 tools/vfx/studio.py check --effect music_equalizer_vfx --set Lifetime=1.4 --hide hand,intents
```

`--effect` 和 `--asset` 替换整条时间轴。`--set` 右侧使用 JSON 值，字符串需要保留双引号。起点、目标、层、缩放、参数与子节点开关应用到单个事件。多事件时直接编辑 JSON。`--hide` 覆盖舞台隐藏列表，接受逗号分隔的 `background,player,enemies,ui,bars,intents,hand,slots,guides`，也可指定 `enemy0` 等单个模型。`--hide ''` 清空预设的隐藏列表。隐藏模型仍保留目标位置和命中框。隐藏 UI 仍可观察叠加在槽位上的特效。

## 3. 自定义预设

下面的例子可保存为 `.scratch/vfx/two.json`，再运行 `python3 tools/vfx/studio.py preview .scratch/vfx/two.json`。

```json
{
  "duration": 2.4,
  "speed": 1,
  "loop": true,
  "background": "#2b2638",
  "player": {"position": [400, 740]},
  "enemies": [{"position": [1140, 650]}, {"position": [1510, 720]}],
  "hide": ["hand"],
  "guides": true,
  "timeline": [
    {"at": 0.1, "effect": "flying_music_note_default", "target": "enemy1",
     "set": {"Speed": 1100, "TrajectoryVariation": 0}, "on_hit": "music_crystal_hit_vfx"},
    {"at": 1.6, "effect": "music_crystal_hit_vfx", "target": "enemy0.head", "hide": ["Glow"]}
  ]
}
```

- 标准画布为 1920×1080，沿用核心工程的 Mobile 渲染器与 HDR 2D。背景可用十六进制颜色或 `res://` 贴图。世界点按 `(p - [960,540]) * zoom + [960,540] + offset` 投影。UI 采用屏幕坐标。
- 默认模型为铁甲战士和 Nibbit。角色的 `position` 为世界原点，`spawn`、`intent`、`hitbox_offset` 为相对原点的像素偏移，`size` 为命中框尺寸，`scale` 控制整体缩放。缺省命中框底边中点在角色原点。Spine 使用 `skeleton`、`animation`、`visual_offset`、`visual_scale` 与 `flip_x`。静态 `texture` 优先，默认按命中框摆放，提供 `texture_size` 时按指定尺寸和 `visual_offset` 摆放。
- `player`、`enemy0`、`enemy1` 等表示实际 VFX 出生点。后缀 `.center`、`.head`、`.ground` 分别取命中框中心、顶边中点、角色原点。`screen` 表示画面中心，`slot0` 到 `slot3` 对应 C、D、F、G。
- `layer` 可选 `back`（世界中，角色后方）、`front`（默认，角色与 UI 之间）、`overlay`（UI 上方）。余音使用独立的前后显示层。辅助线在最上方。
- `at` 为本轮秒数，范围从 0 到 `duration` 之前。默认起点 `player`、目标 `enemy0`。特效写核心工程 `scenes/vfx` 下的文件名主干或完整的 `res://…tscn` 路径。`scale` 为相对倍数。`set` 在入树前覆盖根脚本导出的数字、布尔和字符串参数，`Play` 与 `LoopPreview` 由各预览环境管理。`hide` 使用特效根下的相对节点路径。
- `on_hit` 监听飞行类的 `HitTriggered`，继承起点、目标和图层。新增需要注入数据的场景时，在 [VfxStudio.Configure](../BangDreamInSpire/Scripts/Studio/VfxStudio.cs) 调用正式脚本已有的配置方法。
- 震荡与激荡的舞台预设已随内容包迁到 `ItsCrychic/Studio/`；核心 Studio 只加载核心工程 `res://BangDreamInSpire/scenes/vfx/` 下的场景，`charge` / `index` / `hits` / `echoes` 字段保留给未来的内容包舞台复用。
- 检查与录制各运行一轮，录像帧数为 `ceil(duration * fps / speed)`。对照录像用 `speed: 1`。循环重建特效实例，随机粒子和角色待机动画可能跨轮变化。

### 3.1 睦的歌单提线

在仓库根运行 `python3 tools/vfx/studio.py preview --project content mutsumi`。内容舞台通过睦的演奏方案布置 `NPerformArea` 与 `NPerformItem`，使用玩家命中框和战斗里的提线、高光、槽位明暗与倾角。按 R 可以从小睦的待机状态重播。

| 字段或事件 | 用法 |
|---|---|
| `playlist_rows` | 每组显示 1 至 3 行，省略时采用角色方案的初始容量。 |
| `playlist` | 用全局槽位号指定示例卡，每张提供 `title`，可选 `portrait` 资源路径。C、D、F、G 首槽分别为 1、4、7、10，定位点依次为 `slot0` 至 `slot3`。未填的槽位显示空歌单。 |
| `mutsumi_playlist_freeze` | 四组同时挂线。使用睦的角色骨架时播放小睦切出、墨缇丝切入与待机。 |
| `mutsumi_group_activation` | `set.PreviewChords` 指定本次出牌的和弦。C、D、F、G 分别取 1、2、4、8，可相加组合，例如 5 同时解开 C 和 F。舞台累计已解开的组，四组齐备后播放小睦回场。解开的组会回正并移除提线，仍沿用墨缇丝期间的暗色。 |

[mutsumi.json](../ItsCrychic/Studio/mutsumi.json) 用 C、F、D、G 的顺序演示一次完整切换。要改出牌顺序，调整时间轴中的 `PreviewChords`。舞台用事件驱动真实歌单节点，死亡、出牌及复活结算需在战斗中核对。每组提线的收回节奏会有轻微随机差异，录制时可按一次完整循环观察整体效果。

## 4. 离线候选

本地单图和未导入 Godot 的图集可直接放在 `.scratch/vfx/` 下。按 [素材工作区约定](../.agents/skills/vfx-authoring/references/asset-selection.md) 准备原件及清单。以下命令中的路径与序列名换成实际候选。

```bash
python3 tools/vfx/studio.py preview --asset .scratch/vfx/burst/assets/a/glow.png --target player --scale 0.7
python3 tools/vfx/studio.py record --asset .scratch/vfx/burst/assets/b/asset.json --sequence default --target enemy0
```

时间轴也接受 `{"asset":"burst/assets/b/asset.json","sequence":"default","target":"enemy0"}`。`asset` 相对于 `.scratch/vfx/`，命令行 `--asset` 相对于当前目录。支持 PNG、WebP、JPEG。启动时核对文件 SHA-256，按清单处理裁边、旋转、轴心、空帧、重复帧和循环。单图显示至本轮结束。候选以普通透明混合展示，正式材质、辉光与运动需要再用特效场景检查。

## 5. 采集与校准

加载带采集命令的模组，在战斗中用开发控制台运行 `vfxtest capture`。日志会输出一行 `[studio-layout]` 和 JSON。可传纯 JSON 文件，或传扩展名为 `.log` 的游戏日志读取最近一次采集。

```bash
python3 tools/vfx/studio.py preview standard --layout "$HOME/.local/share/SlayTheSpire2/logs/godot.log" --guides
```

载入会覆盖玩家、存活敌人、缩放和偏移。预设的敌人编号须能在采集结果中找到。背景场景路径、视口和 HDR 随采集保存供人工校对。模型缺失时优先核对资源路径、扩展和动作名。采集适合标准画幅、镜头平稳时的单玩家布局。

对照同一场战斗的截图或录像，检查落点、前后层、角色尺寸、意图和手牌遮挡。有差异时先校准坐标、容器变换、体型、时序与注入数据。舞台使用简化 HUD、固定手牌与演奏槽、单张背景和默认待机动作。动态镜头、皮肤状态、实际出牌与伤害时序仍由游戏决定。最终观感按 [实战验收要求](vfx-authoring.md) 核对。
