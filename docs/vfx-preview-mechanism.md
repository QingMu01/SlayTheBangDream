# 特效预览机制

特效脚本同时运行在四种环境下，行为各不相同：

| 环境 | 表现 |
|---|---|
| **编辑器里打开场景** | **完全静止**。节点保持 `.tscn` 中的作者摆放，脚本不播放、不写视觉状态，便于摆位设计 |
| **F6 单独运行场景** | 自动播放，循环预览，可实时调参 |
| **VFX Studio 舞台** | 由舞台提供角色、目标、定位点、时间轴和重播入口 |
| **游戏内** | 由战斗流程创建、配置和回收，命中信号可参与玩法结算 |

舞台操作与录制见 [VFX Studio 手册](vfx-studio.md)（`--project core` / `--project content` 两套工程入口），新特效实现见[开发指南](vfx-authoring.md)。

## 1. 判定接口

不能只用 `Engine.IsEditorHint()`：F6 运行时它为 `false`。`VfxPreviewSupport`（`Scripts/Utils/VfxPreviewSupport.cs`）是唯一的接缝，特效脚本只向它提问：

| 成员 | 用途 |
|---|---|
| `AutoPlayOnReady` | `_Ready` 时是否自动播放。**仅运行态为 true**，编辑器里编辑场景时为 false → 静止 |
| `IsPreviewRun(node)` | 是否正处于「F6 单独运行场景」的预览中（编辑器里为 false）。用于参数改动即时重播 |
| `IsStudioPreview(node)` | 仅在 `TOOLS` 构建中，节点已入树、运行时当前场景属于 `vfx_studio` 组时成立 |
| `IsPreview(node)` | 是否处于单独预览（编辑器打开 或 F6 运行时的场景根） |
| `IsCombatLive` | 真实战斗是否进行中；编辑器内恒 `true` |
| `ShouldContinuePlayback(node)` | 单场景预览、Studio 或战斗进行中允许继续播放 |
| `ShouldSelfFree(node)` | 播放结束后，Studio 与战斗中的实例自行释放。编辑器与 F6 的场景根保留 |
| `RandomCharacterColor(node)` | 角色主题色；预览态用桩调色板，游戏内用 `ModelDb` |

判定「场景根」的依据：游戏内的特效都是被 `AddChild` 到容器或角色上的**子节点**，因此

```csharp
// 编辑器里被编辑的场景根 / F6 运行时的场景根
Engine.IsEditorHint()
    ? node.GetTree().GetEditedSceneRoot() == node
    : node.GetTree().CurrentScene == node;
```

`IsPreview` 在编辑器里也为 true（编辑的场景根），用于让 `ShouldSelfFree` 在编辑器里返回 false；而**自动播放只看 `AutoPlayOnReady`**，所以编辑器里不会自己跑起来。

## 2. 播放开关约定

自驱动特效可采用游戏 `play_vfx_tool.gd` 的 Inspector 自复位开关。

```csharp
/// <summary>勾选即重播一次（自动复位，便于反复触发）。</summary>
[Export]
public bool Play
{
    get => false;                       // 永远读回 false，保证可反复勾选
    set { if (value) Replay(); }
}

/// <summary>预览态下播放结束后自动重播。</summary>
[Export] public bool LoopPreview { get; set; } = true;
```

自驱动特效的 `_Ready` 只在 `VfxPreviewSupport.AutoPlayOnReady` 成立时调用 `Replay()`。F6 运行特效根时用 `LoopPreview` 控制循环。Studio 给每次事件创建独立实例，整段重播由时间轴控制。

因为编辑器里不自动播放，想让编辑器预览也完全不动，`_Ready` 里**不要写任何视觉状态**（别隐藏子节点、别改缩放/颜色/着色参数）——这些交给 `Replay()` 在真正播放时做。例如均衡器只在非编辑器时才隐藏柱子，编辑器里保留作者摆放的可见性。

## 3. F6 单场景的默认位置

场景根节点都在 `(0,0)`，而 `(0,0)` 是视口左上角（本项目视口 1920×1080，无 Camera2D），所以不做处理时特效会贴在左上角附近。约定：

| 类型 | 预览默认位置 | 实现 |
|---|---|---|
| 静止类 | 视口中心 `(W/2, H/2)` | `Replay()` 里调 `VfxPreviewSupport.CenterForPreview(this)` |
| 移动类 | y 取中线，x 从 `W/4` 到 `3W/4` | `VfxPreviewSupport.PreviewTravelSpan(this)` |
| card_trail | 傀儡在 `W/4`↔`3W/4` 间往返，y 取中线 | 同上 |

相关辅助：`PreviewViewportSize(node)`、`PreviewPoint(node, fraction)`、`PreviewTravelSpan(node)`、`CenterForPreview(node)`。

`CenterForPreview` 内部判断 `IsPreviewRun`。其余方法只计算坐标，调用方要在 `IsPreviewRun` 成立并且尚未注入路径时才使用默认值。飞行类可以关闭 `AutoPreviewSpan`，用 `PreviewStart` 和 `PreviewEnd` 手填相对偏移。

Studio 和游戏由调用方定位。舞台从预设解析目标，为飞行类调用 `SetPath`，为演奏区提供槽位变换。静止类保留实例化时设置的位置。

## 4. card_trail 的特殊处理

`BangDreamCardTrailVfx` 继承游戏 `NCardTrailVfx`，必须注入一个跟随目标才能工作。游戏内由 `NCardTrailVfx.Create(card, path)` 注入；F6 预览时 `_Ready` 创建临时 `Control` 作为跟随目标，沿默认航程往返。Studio 在入树前用 `ConfigureStage(from, to)` 注入起终点，复用同一目标和补间。

编辑器里它**完全惰性**：`_Ready` 早在开头就把 `ProcessMode` 设为 `Disabled` 并直接返回，连基类 `_Ready` 都不调用（基类会启动跟随与入场补间）。想预览就按 F6，或在 Inspector 勾选 `Play`（会恢复进程并补上基类初始化）。

跟随目标挂在**根节点的父级**下（不是 `GetTree().Root`），以保证与根处于同一视口；且必须是根节点的「非后代」，否则根跟随傀儡、傀儡又随根移动会形成递归漂移。注入私有的 `_nodeToFollow` 走 `AccessTools.Field`（本仓库未公开游戏私有成员）。

## 5. `_Process` 驱动的特效

自驱动特效需要随战斗结束而停止时，像 `MusicNoteFlyingVfx` 一样调用 `ShouldContinuePlayback(this)`。该方法已包含 Studio 判断。预览环境会在读取战斗状态前返回，角色色由 `RandomCharacterColor` 提供备用调色板。

`NLingeredOrbitVfx` 的启动由外部管理器负责。仅在 `IsPreviewRun(this)` 成立时自行启动单场景预览。舞台按目标命中框调用 `FitTarget`，用 `Initialize` 注入余音数量并挂接背面显示层。重播时由舞台释放上一轮的实例。
