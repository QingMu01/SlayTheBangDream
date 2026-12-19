---
name: vfx-studio
description: 在 SlayTheBangDream 的 Godot 战斗舞台预览、调参和录制特效。适用于复现实战布局、切换角色与 UI、验证命中和遮挡、比较版本、检查离线单图或图集，以及根据“不行、不够好、还行、很好”继续迭代。
---

# VFX Studio

在仓库根执行命令。按[操作手册](../../../docs/vfx-studio.md)准备本机资源、选择定位点和设置时间轴。新设计与正式接入使用[特效创作工作流](../vfx-authoring/SKILL.md)。

## 准备画面

1. 先确认特效属于哪个工程：核心机制/通用特效用 `--project core`（默认），内容包角色/卡牌专属效应用 `--project content`（如 `content` 的 `standard`、`oscillation`、`surge`、`mutsumi`、`oblivion_form`）。从实际调用点确认起点、目标、图层、时序、体型适配和连击，或把预设另存到 `.scratch/vfx/<effect>/`。有战斗采集时使用 `--layout`，核对敌人数和编号。
2. 简单特效用 `--effect`、`--target` 和 `--set`。多幕使用 JSON，飞行类可用 `on_hit` 触发命中。原图或图集按[素材约定](../vfx-authoring/references/asset-selection.md)保存后用 `--asset`。外部服务离线时复用本地候选。
3. 先用 `check` 核对日志中的角色、定位点、事件顺序和时间。若显示模型占位，核对资源后再判断角色遮挡。修改 C# 后重新构建，修改工程图片后重新导入。

```bash
python3 tools/vfx/studio.py check standard
python3 tools/vfx/studio.py check --project content standard oscillation surge mutsumi oblivion_form --no-build
python3 tools/vfx/studio.py preview --project content standard --guides --no-build
python3 tools/vfx/studio.py record --project content standard --no-build
```

内容工程使用前先跑 `bash tools/sync-sts2-assets.sh ItsCrychic` 并完成一次 Godot 导入；否则内容包场景引用的本体贴图/材质不会被识别。

## 调整与交付

- 交互窗口内可编辑命令打印的 `preset.json`，按 F5 重载。空格暂停，右方向键逐帧，R 重播。用 P、E、U、G 检查模型、UI 和辅助线。重新录制时传入实际采用的预设文件，写入需要保留的图层开关。
- 每轮聚焦一个问题。用相同布局、机位、时序和原速比较前后版本，按需用 `--hide-node` 排查干扰层。依据[四档反馈](../vfx-authoring/references/creative-direction.md#8-将反馈转成可验证假设)主动判断下一步。
- 交付原速 MP4 和可复放的预设路径，说明改动及观察结果。保留预设引用的本地素材。完整画面检查包含角色、背景和 UI。真实战斗中复核触发、结算与遮挡。缺少实战录像时标记「实战观感未验收」。
