# 特效开发指南

从[创作工作流](../.agents/skills/vfx-authoring/SKILL.md)进入，按 [VFX Studio 手册](vfx-studio.md) 调整画面并录制。引擎行为见[预览机制](vfx-preview-mechanism.md)，代码注释遵循[注释规范](comment-authoring.md)。

## 0. 质量要求

1. 先确定主体运动、峰值与收尾，再选素材。
2. 角色意象应进入形状、运动或节奏，不能只换主题色。
3. 删除不服务主体、节奏或角色意象的装饰层。
4. 在 VFX Studio 用同一布局比较原速录像，最终观感以真实战斗原速录像为准。

## 1. 三条铁律（改错会破坏游戏内表现）

**一、不要用硬编码的初值覆盖场景里的美术基准值。** 重播时的重置必须用从场景读回的基础值，不能用 `Colors.White` / `Vector2.One`：

```csharp
// _Ready 里先记录
_spriteBaseScale = _sprites.Scale;      // flying_music_note_default 是 0.7，melody 是 0.5
_noteBaseColor = _musicNote.Modulate;   // music_wave 的 MainNote 是蓝色基调

// Replay 里再恢复
_sprites.Scale = _spriteBaseScale;
_musicNote.Modulate = _noteBaseColor;   // 原实现只动画 alpha，保留色相
```

**二、编辑器里不要写场景共享的 `ShaderMaterial` / `ParticleProcessMaterial`。** 逐帧写共享资源会把场景标记为「已修改」并污染资源。预览时改用实例级接口：

```csharp
if (Engine.IsEditorHint())
    node.SetInstanceShaderParameter(name, value);   // 每实例，不脏场景
else
    material.SetShaderParameter(name, value);        // 游戏内沿用原写法
```

粒子着色同理：编辑器用 `particles.SelfModulate`，游戏内写 `ProcessMaterial.Color`。

**三、并行 Tween 里不要对同一属性建两个 tweener。** `SetParallel(true)` 下每个 tweener 各自写自己的属性，后创建的会覆盖先创建的，**且不报任何错**。典型翻车是「淡入 + 淡出」写成两条：

```csharp
// 错误：两个 tweener 都写 modulate:a，淡出被静默吃掉，节点永远挂在画面上
var fadeIn = tween.TweenProperty(node, "modulate:a", 1f, 0.10f);
fadeIn.From(0f);
tween.TweenProperty(node, "modulate:a", 0f, 0.20f).SetDelay(0.30f);

// 正确：用一个 TweenMethod 按进度算出全部状态
tween.TweenMethod(Callable.From<float>(ApplyState), 0f, 1f, LifeTime);
```

同一个属性（`scale` 的「弹入」+「扩散」也是）必须合并成单一 `TweenMethod`，在方法内按 elapsed 分段求值。**症状是「动画看起来没生效」而不是报错**。

## 2. 基类怎么选：默认 `Node2D`

**除非明确需要「飞行道具」或「异步伤害」，否则一律继承 `Node2D`。**

`NBangDreamFlyingVfx` 不是「特效基类」，而是**玩法接缝**：它提供 `VfxSpawned / BeforeHit / HitTriggered / AfterHit / VfxFinished` 五个生命周期信号，供 `BangDreamVfxManager.SubmitVfx()` 转成可 `await` 的 Task，从而让**命中时机驱动伤害结算**。它的代价是：

- 节点被当作飞行道具管理，需要 `SetPath` 之类的外部注入，位置不能自己定；
- 自毁走 `EmitFinishSignal()` 而非 `QueueFreeSafely()`，混用会静默不销毁。

判定标准：

- **继承 `Node2D`** —— 纯视觉播放，命中/结束时机由 Tween 自身控制，调用方只关心「播了」。绝大多数攻击、命中、UI 特效都属于此类。
- **继承 `NBangDreamFlyingVfx`** —— 特效需要「飞过去」，且**命中时刻要驱动玩法状态**（如 `MusicNoteAsyncDamageEffect` 用 `HitTriggered` 决定何时施加伤害）。这是少数派。

参考实现：`MusicHitVfx` / `MusicFlashVfx` / `MusicWaveVfx` 等为 `Node2D`；`MusicNoteFlyingVfx` 为飞行类。写新特效时若不确定，先按 `Node2D` 写；等真的需要 `await` 命中信号时再改基类。部分参考实现没有配套 `.tscn`，不能按 F6 直接预览。

### 2.1 确认特效是否真的被接入

**做完特效不等于它在游戏里会出现。** 交付前用类名与场景路径搜索调用点；只命中定义文件时，将其列为孤儿候选，而不是直接判死或删除。删除判定必须走 [清理规范](cleanup-authoring.md) 的引用图与签字流程。

预留、参考与预览件的保留状态统一维护在 [keep-list](../.agents/skills/obsolete-file-cleanup/references/keep-list.md)，本节不复制清单。

**注意 `WithHitFx` 的路径解析规则**：游戏内走 `VfxCmd` → `SceneHelper.GetScenePath`，规则是 `"res://scenes/" + innerPath + ".tscn"`，解析到的是**游戏本体**的资源目录。所以 `WithHitFx("vfx/vfx_attack_slash")` 拿到的是原版斩击，**永远到不了 mod 自己的 `res://BangDreamInSpire/scenes/vfx/...`**。想让某张卡用上自定义特效，必须走注入路径（如 `PreloadManager.Cache.GetScene(...)` + `AddChildSafely`），不能只改字符串。

## 3. 新增特效接入清单

0. **先定基类**：默认 `Node2D`；只有明确需要「飞行道具」或「异步伤害」时才继承 `NBangDreamFlyingVfx`。见 §2。
1. 给脚本加 `[Tool]` 特性。
2. 把 `_Ready` 里的播放逻辑抽成公开的 `Replay()`；`_Ready` 只在 `VfxPreviewSupport.AutoPlayOnReady` 时调用它。
3. `_Ready` 里**不写任何视觉状态**（别隐藏子节点、别改缩放/颜色/着色参数），否则编辑器里会「看起来在动」或丢失作者摆放。所有初始化视觉的代码放进 `Replay()`。
4. `Replay()` 开头 `Kill()` 掉旧 `Tween`、把状态字段复位到**从场景记录的基础值**。
5. 播放结束的回调按 `ShouldSelfFree(this)` 决定自毁还是 `LoopPreview` 下重播。继承 `Node2D` 时自毁写 `this.QueueFreeSafely()`；继承 `NBangDreamFlyingVfx` 时写 `EmitFinishSignal()`。
6. 需要外部数据的（战斗状态、角色色）改为向 `VfxPreviewSupport` 提问。
7. 加 `[Export] Play` 与 `[Export] bool LoopPreview = true`；可调参数加 `[Export]`，setter 里用 `IsPreviewRun(this)` 判定后才重播（编辑器里不重播）。
8. 需要外部路径/目标的（如飞行类）用 `[Export]` 提供预览缺省值，在 `IsPreviewRun(this)` 成立且尚未注入时使用。Studio 由事件传入定位点和参数。
9. 由**外部管理器驱动**的特效（如 `NLingeredOrbitVfx` 由 `LingeredOrbitManager` 驱动）要特别小心：自播判断必须用 `IsPreviewRun(this)` 而非 `AutoPlayOnReady`，否则游戏内会凭空多出一份自驱动实例。同理，任何「外部未注入时的兜底行为」都要加 `IsPreviewRun` 守卫。
10. F6 默认摆放见[预览机制](vfx-preview-mechanism.md)第 3 节。Studio 的 `from`、`target`、`layer` 和事件配置见[操作手册](vfx-studio.md)第 3 节。
11. 素材来源见 §4。
12. **调观感必须录成视频并原速观看**（§3.1），按问题抽帧定位；不要只靠 `--headless` 或静态帧就认为完成。

### 3.1 录像与观感验收

以相同的站位、背景、播放速度和时长录制前后两版。先看完整原速画面，再定位最需要调整的一处。用户只给整体评价时按[四档反馈](../.agents/skills/vfx-authoring/references/creative-direction.md#8-将反馈转成可验证假设)自行判断下一次改动。

| 画面 | 需要核对的内容 |
|---|---|
| VFX Studio | 玩家与敌人、前后层、命中时刻、意图与手牌遮挡，连打与多目标效果的同屏压力 |
| F6 单场景 | 局部形状、素材边缘、节点生命周期、发光残留与瞬时伪影 |
| 真实战斗 | 在对应玩法中确认触发、目标、结算、实际镜头与 UI，按原速核对主体、峰值和收尾 |

```bash
python3 tools/vfx/studio.py record standard surge
bash .agents/skills/vfx-authoring/scripts/record.sh -s res://BangDreamInSpire/scenes/vfx/music_crystal_hit_vfx.tscn -n 45
```

录像和 PNG 序列位于 `.scratch/vfx/` 下的独立目录。固定帧率下，帧序号除以帧率可定位录像时间。单场景可用 `stage.sh` 做裁切对照，`verify_frames.py` 排查冻结和残留。灰底通常约为 76/255。舞台有动态角色与整屏底图，核对单层可在同一预设使用 `--hide-node` 或事件内的 `hide`。尚缺实战录像时明确写「实战观感未验收」。

## 4. 素材接入与归属

### 4.1 选材与留存

根据主体动作、尺寸和节奏选择本体、工程、程序化或外部候选。需要库存素材时优先查询 Shiori，Polaris 用于迁移和旧素材恢复。生图服务可按需要补充独立素材。各来源的工具、字段、离线回退与帧表示例见[素材工作区约定](../.agents/skills/vfx-authoring/references/asset-selection.md)。

候选放入 `.scratch/vfx/<effect>/assets/<candidate>/`，保存原件、来源凭据和必要的 `asset.json`。图集用已确认的帧表切分，按所选序列保留空帧、重复、停留、轴心与循环。静态缩略图辅助判断形态，Studio 使用本地原件检查运动和遮挡。

### 4.2 复制前核对本体归属

```bash
python3 .agents/skills/vfx-authoring/scripts/check_asset_origin.py .scratch/vfx/burst/assets/a/
```

本体根优先使用同步到 `BangDreamInSpire/images` 的文件，或通过 `--body-root` 指向对应版本的解包源。检查拟采用的原图与处理后文件。

| 脚本判定 | 依据 | 处理 |
|---|---|---|
| BODY | 文件字节命中，或尺寸与解码后的 RGBA 完全相同 | 直接引用本体 UID 与 `res://` 路径，省去本地副本 |
| LOCAL | 未找到本体匹配 | 按用途命名，如 `music_slash_main.png`，复制到 `BangDreamInSpire/BangDreamInSpire/images/vfx/<特效名>/` |
| REVIEW | 尺寸相同且感知哈希接近 | 核实原件与处理历史，判明归属后再按对应路径处理 |

运行 Godot `--headless --import` 生成导入文件和 UID。资源引用保留引擎生成的 UID 与路径，图片和 `.import` 在本机同目录保存，遵循仓库美术资产忽略规则。正式场景只依赖本体或模组内资源。外部服务与临时目录仅用于创作。

### 4.3 正式素材记录

草样和试选记录写入 `.scratch/vfx/plans/<slug>.md`。正式采用后，将清单写入 [机制文档](mechanic-authoring.md) 对应章节，连同触发点、层结构和用途一起保留。记录实际可取得的来源身份、版本或生成参数、源文件和最终文件 SHA-256、处理步骤、归属结论与正式路径。本体引用记录 UID 与路径，程序化实现记录代码位置和参数。保留历史素材的原始凭据，缺失信息注明未知。特效目录禁止生成 `README.md` 和 `SOURCES.md`。

## 5. 验证与常见坑

```bash
python3 tools/vfx/studio.py check standard surge
python3 tools/check-resource-uids.py
```

仅诊断单场景或刷新项目资源时使用 Godot 工程入口。

```bash
GODOT=$(dotnet msbuild BangDreamInSpire/BangDreamInSpire.csproj -getProperty:GodotExe)
"$GODOT" --headless --path BangDreamInSpire --import
"$GODOT" --headless --path BangDreamInSpire --fixed-fps 60 --quit-after 120 res://BangDreamInSpire/scenes/vfx/music_crystal_hit_vfx.tscn
```

检查退出码和引擎日志。场景 UID 由编辑器保存时生成，暂缺时保留路径引用。提交前按[注释规范](comment-authoring.md)第 4 节自查。脚本加载、UID 与时间轴通过后，按第 3.1 节核对画面。

- 出现 GDExtension 加载错误时，检查 `.godot/extension_list.cfg` 里的插件路径与实际文件。Spine 扩展会影响角色显示。独立启动时可能出现 Sentry 未加载提示。
- 出现 `ObjectDB instances leaked at exit` 时，使用 `--verbose` 检查实例和重播次数。舞台里的飞行特效在退出树时释放独立的命中上下文。
- 核心工程的 `config/icon` 指向 `res://icon.svg`，部分工作区缺此文件。录制脚本对这一条启动日志做了兼容，其他引擎错误会中断舞台录制。

场景文件头 `load_steps` 需与实际资源数一致（`ext_resource` + `sub_resource` + 1）。写错不会导致加载失败，但会让引擎重新计算并可能覆盖你的手改。

删除或替换已被场景引用的素材时，`--headless --import` 会报 `Failed loading resource: ...` / `ext_resource, invalid UID`。若你正准备改写该场景的引用，这是**预期内的中间态**，改完场景即消失；若改完仍报，说明场景里还有残留引用。

### 5.1 只能靠录帧发现的实现陷阱

**一、alpha 曲线方向写反。** `alpha = Lerp(A0, A1, 1 - x^pow)` 在 `A1 = 0` 时等价于 `A0 * x^pow`：alpha 从 0 涨到 `A0`，并在 `x` 被 clamp 到 1 后**永久停在 A0**。症状是「前段正常、后段整片挂着不消失」，且**不报任何错**。正确写法是让 `fade` 从 0 走到 1 当插值参数：`Lerp(A0, A1, fade)`。

**二、径向粒子贴图的朝向。** 贴图长轴沿局部 **Y 轴**时，要对齐径向 `offset.Angle() = φ` 需要旋转 `φ - π/2`；写成 `φ` 会让火花**切向横躺**，看起来像风车的碎片而不是飞散的拖尾。

**三、`CanvasItemMaterial`（ADD）+ 紫色 `modulate` 染「烘焙了颜色」的贴图会偏红。** 2D 加法混合在线性空间做乘法，粉色边 × 蓝紫 modulate 会压出偏红的灰紫。带颜色的贴图不要用 modulate 染色，改为 shader 里用**亮度重建颜色**（`glow_color * max(r,g,b)`）再 `blend_add` 输出（参考 `res://ItsCrychic/shaders/strike_sakiko_glow.gdshader`）。纯白/灰阶贴图可以直接 modulate。

**四、辉光层若固定用主帧贴图，主帧消失后会留下一整块刀影。** 辉光层应跟随主层**逐帧换同一张序列帧**，或与主层同生命周期隐藏；否则录帧会看到「白刀按帧消失、紫色大刀还在」。

**五、纯加色层在浅色背景上等于不存在。** `blend_add` 只能把画面加亮：卡面本身已经是米白/浅蓝时，
加色高光几乎看不出颜色，只剩一点白雾。给"会落在任意底色上的槽位/UI 反馈"做特效，必须同时有
一层 **MIX 的深色墨**（元素色压暗）与加法高光，两层才构成"深色饱和体 + 亮部"的可读结构；
只用加法会在亮底素材上白做。判定依据是录帧，不是算式。

**六、槽位驱动型特效注入的变换必须保留自身位移。** `ConfigureSlot(size, relativeTransform)` 内部会
`Transform = relativeTransform`。若调用方传 `Transform2D.Identity`（例如把多个特效并排摆进合成预览
场景），所有特效会被一起搬回容器原点——录出来是"整块特效消失了"，实际是位置被重置。合成预览要传
`vfx.Transform`（带上自身摆放），游戏内则传槽位相对变换。

**七、把「从画外进、到画外去」的墨带放进刚好等大的 `ColorRect` 会被硬切成横杠。** 演奏印框的墨带推进范围
是 `-0.35 → 1.35`，刻意让墨带在画布之外进出。把同一套搬到角色尺度、又把 `rect_size` 收紧到身体高度后，
墨带经过画布上下边缘时会被 `ColorRect` 的边界**直接切出一条硬边横杠**（录帧才看得见：像一块平移的玻璃板）。
两种解法：把推进范围收进画布内（如 `0.18 → 0.82`，墨在腰以下聚起、头顶之上淡掉），并给两侧加横向羽化
（`perform_seal_ink.gdshader` 的 `lateral_fade`），墨带才是笔触而不是板。

**八、程序化 shader 层的画布尺寸必须和它的「物理半径」一起写。** 用 `ColorRect` + 自定义 shader 画波前/环
时，形状是按 `UV × quad_size` 的像素坐标算的：只改 `Size` 不改 `quad_size`（或反过来），形状会按旧尺度
绘制并被方形画布硬切；表现是「弧在远处突然断成直线」或「整个特效缩在一角」。两者要在同一次赋值里成对写入，
并且都放进 `Replay()`（编辑器里不写，避免把作者摆放弄脏）。同理，径向波前必须显式把「前缘之外」压成 0，
`cos` 不会自己消失——否则整块画布都会被填满弧，读成一片雾。

**九、`Control` 的旋转轴是 `pivot_offset`，不是中心。** 用 `ColorRect` 当 shader 画布时，按默认
`pivot_offset = 0` 直接写 `Rotation`，整块画布会绕**左上角**转——转 180° 就把画布搬到另一个象限，
里面的波带于是「飘在半空」。症状极具欺骗性：单看该层像是位置错了，其实是画布被搬走了。
绕中心旋转的画布将 `Position` 设为 `-size * 0.5`，`Size` 设为 `size`，`PivotOffset` 设为 `size * 0.5`，
见 `SoundWaveEcho.ConfigureQuad`。连接多个目标时，每段应绕起点旋转，见 `SoundWaveRibbon.Configure`。
录帧定位时按「上方是否有游离亮块」逐帧扫一遍
上半屏，比盯着成片找更快。

**十、羽化要逐层检查，新加的那一层最容易漏。** 用 `ColorRect` + shader 分层堆特效时，每一层的四条画布边
都可能落在主体上。本次踩法：回波球后来新增了一支拖尾 shader，前一支 shader 加过边缘羽化、这支忘了，
而拖尾画布的前边缘正好压在球心上 —— 画面上表现为「球中心一条很明显的分界」，怎么查球体本身的 shader 都查不出来。
两条一起做才稳：① 每支 shader 都按 `min(UV.x, 1-UV.x, UV.y, 1-UV.y)` 做边缘羽化；
② 画布边缘不要压在主体关键位置（拖尾整块往球后推半个球径，把前缘埋进球体里）。
定位手法：单独给该层建一个只有它自己的最小场景录一帧；单层干净就说明是层间关系而不是 shader 数学。

**十一、`instance uniform` 一个 shader 最多 16 个，超了整支编译失败。** 报错只有一行
`Too many 'instance' uniforms in shader, maximum supported is 16`，场景里表现为整层不渲染。设计常量的 uniform
（宽度、衰减、角度、条带高度）改为普通 `uniform`、由材质给，只把逐帧/逐实例变化的留成 `instance uniform`。

**十二、把两种"纵深"函数 mix 成一条，会画出闭合的等值线。** 想在一个 shader 里切换"球面弧 / 平面波"时，
若写 `depth = mix(front_radius - radius, front_radius - centered.x, flatness)`，等值线会闭合成一个绕声源的椭圆环
（录帧看到"凭空多出一圈光环"）。正确做法是**两种形状各算各的强度，再按 `flatness` 交叉淡化强度**；
张角这类方向性因子也只能乘在球面那一侧，否则残留的球面分量会绕过声源。

**十三、AOE 攻击的"只属于本次目标"命中幕不要用 `WithHitVfxNode`。** 多目标时它在每击对**每个存活敌人**各调用
一次创建回调，而且发生在目标收窄之前（收窄只改伤害，节点已经建好）；用它会在所有敌人身上各放一份命中幕。
要只给本次真正被命中的目标，就在 `IAttackHitHookListener.BeforeAttackHit` 里按 `context.HitIndex` 自己
`target.GetVfxContainer().AddChildSafely(vfx)`——时序与 `WithHitVfxNode` 相同（都在伤害结算那一刻）。

**十四、攻击牌的波前抵达时间要计入攻击动画等待。** 每击从创建攻击者特效到触发 `BeforeAttackHit`，
包括 `TriggerAnim("Attack")` 和 `WithWaitBeforeHit` 两段等待。以激荡为例，`SurgeWaveVfx.AttackAnimWait`
决定蓄势时间，`TravelSeconds` 只决定离弦后的飞行时间。祥子普通模式下两段相加为 0.15 + 0.12 = 0.27 秒。

**十五、自定义 canvas_item shader 里覆写 `COLOR` 会让 `modulate` 失效。** 2D 片元里 `COLOR` 的初值已经含
「顶点色 × `modulate` × 纹理色」，直接 `COLOR = vec4(...)` 会把它整条覆盖掉：之后写
`node.Modulate = new Color(1,1,1,alpha)` 看起来**完全没生效**（不报错、不警告；症状是「淡入淡出突然跳变」或
「节点该消失了还挂在画面上」）。需要 alpha 时在 shader 里加 `instance uniform float alpha`，脚本用
`SetInstanceShaderParameter("alpha", ...)` 驱动。可参考 `touch_key_slice.gdshader`，以及 `SoundWaveEcho` 驱动球体的 `intensity` 和尾迹的 `strength`。
只有不覆写 `COLOR` 的层——例如带 `CanvasItemMaterial` 的 `Sprite2D`——才继续用 `modulate`。

**十六、程序化多边形在参数两端会退化成零面积，`DrawColoredPolygon` 直接不画。** 用采样多边形画
「按比例照亮 / 扇形 / 遮罩」这类形状时（月相、进度环、渐显扇面），参数走到 0 或满值时首尾两条边界会重合，
引擎只报 `Invalid polygon data, triangulation failed`（一行、不指位置），该层整帧消失。两条一起做：
① 把端值 clamp 在极值内侧（如终止线半轴 `a ∈ [−0.998R, R]`）；② 按**面积比例**提前跳过该 pass
（黑暗面上的淡层最先命中），不要指望三角形数为 0 时它自己忽略。

**十七、`DrawSetTransform` 缩放的是后续所有绘制，忘了复位会波及下一层。** 画压扁的地面反光、
椭圆光斑时用 `DrawSetTransform(offset, rot, Vector2(1, 0.26))` 很方便，但它一直有效到本次 `_Draw`
结束或下一次 `DrawSetTransform`；漏写复位后，后面每一层都被按 0.26 压扁，且画面上看起来只是「位置不对」。

**十八、shader 里不能重定义 `TAU` / `PI` / `E`。** 它们是 Godot 着色器的内置常量，写 `const float TAU = 6.2831853;`
只会得到一行 `SHADER ERROR: Redefinition of 'TAU'` 与「整支材质不渲染」——而且报错里不带场景/节点名，
排查时要按「哪支 shader 不显示」去逐个 grep。直接用内置常量，别为省事复制粘贴。

**十九、shader 层的 `ColorRect` 必须 `mouse_filter = 2`（IGNORE）。** 默认 `STOP` 会吃掉鼠标事件：
常驻特效盖在角色/卡面上时，点击与悬停会全部失效，表现为「卡牌点不动」而不是特效报错。
用 `ColorRect` 拼特效层时，顺手把整棵子树的 `mouse_filter` 都设成 IGNORE。

**二十、同一份 `ShaderMaterial` 被多个实例共用时，普通 `uniform` 会互相串值。** 想让每个实例有自己的
尺寸/颜色参数，子资源要标 `resource_local_to_scene = true`（每个场景实例一份），或者干脆只用
`instance uniform` + `SetInstanceShaderParameter` 逐实例写。前者适合「每实例一次」的常量（画布尺寸、半径），
后者适合逐帧变化的量（进度、亮度）。

**二十一、把世界坐标转换到特效节点的局部空间。** 当舞台事件设置了 `scale` 或后景图层跟随镜头缩放时，
直接把两个世界点之差写入子节点的 `Position` 会再次缩放这段距离。参考激荡的传播和回波，配置时保存世界落点，
入树并设置根节点的 `GlobalPosition` 后，在 `Replay()` 中通过 `ToLocal` 求出子节点的终点。
验收时改变图层缩放，核对波前、命中点和余音回收位置。

**二十二、`Line2D` 的 `gradient` 按顶点采样，不按像素。** 渐变只在折线的各个顶点处取色，顶点之间做插值：
两端顶点透明、中段不透明的渐变配一条只有两个顶点的线，整条线会**完全不可见**（不报错、不警告，录帧里
就是「这层根本没画」）。要两端收淡就把线拆成多个顶点，渐变 `offsets` 与顶点沿长度的比例对齐
（如顶点落在 0 / 0.2 / 0.5 / 0.8 / 1，offsets 也写这五个值）。
