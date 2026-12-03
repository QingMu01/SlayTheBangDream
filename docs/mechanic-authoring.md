# 机制模块与角色接入指南

BangDreamInSpire 的玩法机制被拆分为若干**机制模块**（mechanic）。每个模块自行声明它需要注册的内容、注入的补丁、玩家状态模型与战斗生命周期钩子；核心初始化流程（`BangDreamInSpireCore`）不再感知任何具体机制。角色只需实现对应**能力接口**即可自动接入机制，库代码中不出现任何具体角色名。

代码注释遵循 [注释规范](comment-authoring.md)：机制实现里的注释只留契约、时序与坑，设计叙事留在本文。

## 1. 现有机制模块

| 模块 | Id | 顺序 | 依赖 | 启用条件（角色接口） | 承载内容 |
|---|---|---|---|---|---|
| 卡面覆盖层 | `overlay_factories` | 10 | — | （全局） | 向 `CardOverlayRegistry` 注册和弦角标 / 休止提示的 UI 工厂 |
| 额外卡组 | `extra_deck` | 100 | — | `IExtraDeckSupportCharacter` | 额外卡池/额外卡组/额外抽牌堆、小祥商人、额外卡组删牌、音乐牌奖励、额外卡组升级休息选项、战斗开始克隆额外抽牌堆 |
| 演奏 | `perform` | 200 | `extra_deck` | `IPerformableCharacter` | 歌单容量与入队/重排/溢出、演奏触发、音乐卡牌类型铭牌、手动落位目标类型（AnySlot / RequestGroup）、卡牌和弦（`ChordCapability`） |
| 演奏区 | `perform_area` | 210 | `perform` | `IPerformableCharacter` | 演奏区节点创建与摆放（实现 `IPerformArea`），就绪后回填给 `PerformManager` |
| 傀儡师 | `puppeteer` | 250 | `perform` | `IPuppeteerCharacter` | 双生命池的跨战斗保存、本体/傀儡形态切换（死亡拦截）、傀儡形态下的歌单冻结与分组激活 |
| 余音 | `lingered` | 300 | — | `ILingeredResourceCharacter` | 余音二级资源与卡面费用 UI、休止结算与驱动、环绕资源预览 |
| 异步伤害 | `async_damage` | 350 | — | （全局） | 「有动画的伤害不卡手」的公共底座：批次发射、命中信号驱动结算、独立同步结算动作、回合结束屏障；音符只是它的一个实现 |
| 视觉动画 | `visuals_anim` | 360 | `async_damage` | （全局） | 「有位移的表现不卡手」：按生物串行、脱手推进的角色演出时间线；视觉代理（隐藏原体 + 克隆视觉）与 `VfxSpawnPosition` 重定向 |
| 音符 | `music_note` | 400 | `async_damage` | （全局） | 音符发射/弹跳、命中同拍结算、音符伤害追踪、VFX 容器 |
| 破绽 | `break` | 600 | — | （全局） | 破绽层数上限与「弱点击破」状态、发现/进入/击破三个 Hook 广播、常驻 VFX、击破效果触发规则 |

`Order` 越小越先装配；`Dependencies` 中的机制必须存在，否则装配阶段抛异常。

> **余音上限是硬上限「7」**：`LingeredResourcesRule.HardMaxAmount = 7` 同时用于溢出转换与兜底扣减，
> 任何提升二级资源上限的效果对余音无效（动态上限只能把它压得更低）。不要在其它位置再引入第二套上限口径。

机制按 `Assembly.GetTypes()` 自动发现（`IBangDreamMechanic` 的实现），因此新增模块只需新建类，无需登记。
**机制层不得直接依赖 `Scripts/Nodes/**`**：需要 UI 时按 `perform_area` / `overlay_factories` 的范式，
把节点创建留在 `Nodes` 侧，机制只依赖 `Scripts/Interfaces/Mechanics/**` 里的契约。边界由
`python3 tools/check-architecture.py` 检查（见 `docs/architecture/coupling-boundaries.md`）。

## 2. 角色如何接入机制

角色继承 `BandMemberModel<TCardPool, TRelicPool, TPotionPool>` 后，只需实现目标能力接口：

```csharp
public sealed class TogawaSakiko()
    : BandMemberModel<SakikoStandardCardPool, SakikoRelicPool, SakikoPotionPool>(...),
      IPerformableCharacter, ILingeredResourceCharacter
{
    public IPerformScheme CreatePerformScheme() => new SakikoPerformScheme(); // IPerformableCharacter：歌单分组与容量
    public bool AutoGenerateSubsideResource => true;    // ILingeredResourceCharacter：自动生成余音
    public CardPoolModel ExtraCardPool => ModelDb.CardPool<SakikoMusicalCardPool>(); // IExtraDeckSupportCharacter
    public bool ShouldAlwaysShowExtraDeck => true;
    public bool ShouldAlwaysShowExtraPile => true;
}
```

- `IPerformableCharacter` 继承 `IExtraDeckSupportCharacter`，因此实现演奏能力的角色自动获得额外卡组能力。
- 演奏方案实现由角色模组提供（本仓库示例见 `ItsCrychic/Scripts/Character/PerformSchemes/`）；核心只保留
  `EmptyPerformScheme` 与 `IPerformScheme` 契约，不包含角色名。
- `BandMemberModel` 已自带 `ISkinSupportCharacter`（皮肤）、`IGroupableCharacter`（角色选择分组）、`IBangDreamMateData`（主菜单资源）。
- 卡牌侧：`IPerformCard`（音乐牌）、`ISubsideCard`（休止牌）决定卡牌参与哪些机制。

## 3. 新增一个机制模块

1. 在 `BangDreamInSpire/Scripts/Mechanics/<Name>/` 下新建类，实现 `IBangDreamMechanic`：

```csharp
public sealed class MyMechanic : IBangDreamMechanic
{
    public string Id => "my_mechanic";
    public int Order => 500;
    // RequiredCharacterCapabilities 是预留字段，当前核心装配不读取；能力判定写在 manager 内。

    public void RegisterContent(BangDreamMechanicContext context)
    {
        // 关键字 / 牌堆 / 二级资源 / 奖励 / 节点附加 / Run 数据 / 能力注册
        // 生命周期：context.SubscribeLifecycle<ModelRegistryInitializedEvent>(...)
    }

    public void RegisterPatches(ModPatcher patcher)
    {
        patcher.RegisterPatch<MyPatch>();
    }

    // 可选：玩家状态模型（通常为单例模型的克隆）
    public IEnumerable<AbstractModel> InstantiatePlayerState(Player player)
    {
        var manager = (MyManager)ModelDb.Singleton<MyManager>().MutableClone();
        manager.Player = player;
        yield return manager;
    }

    // 可选：战斗期间需要被原版 hook 迭代的模型
    public IEnumerable<AbstractModel> GetCombatHookModels(Player player)
    {
        yield return player.AttachedData().MyManager;
    }

    // 可选：战斗开始/结束的每玩家订阅
    public void SubmitCombatState(Player player) => player.AttachedData().MyManager.SubmitCombatState();
    public void UnsubscribeCombatState(Player player) => player.AttachedData().MyManager.UnsubscribeCombatState();
}
```

2. 完成。`BangDreamInSpireCore` 会通过反射自动发现并装配该模块，**无需修改核心或其它机制**。

## 4. 契约参考

### `IBangDreamMechanic`

| 成员 | 说明 |
|---|---|
| `Id` | 唯一标识，用作补丁分组名与去重键 |
| `Order` | 装配排序权重，小者先装配 |
| `Dependencies` | 其它机制的 `Id`；缺失或成环抛异常 |
| `RequiredCharacterCapabilities` | 预留字段：当前核心装配不读取；能力判定在各 manager 内完成 |
| `RegisterContent(ctx)` | 注册静态内容 |
| `RegisterPatches(patcher)` | 注册本机制的 Harmony 补丁（全量注入，时机与核心一致） |
| `InstantiatePlayerState(player)` | 为该玩家实例化机制状态模型 |
| `GetCombatHookModels(player)` | 战斗中需被订阅的模型 |
| `SubmitCombatState` / `UnsubscribeCombatState` | 战斗开始 / 结束的每玩家钩子 |

### `BangDreamMechanicContext`

`ModId`、`RunData`、`Content`、`Keywords`、`CardTags`、`CardPiles`、`Rewards`、`SecondaryResources`、`NodeAttachments`、`SubscribeLifecycle<T>()`、`RegisterCardKeyword()`、`RegisterCardTag()`。

### `BangDreamCapabilities`

能力**粗判**的统一入口，只服务装配 / UI / 补丁的粗粒度判定；核心内部需要访问接口成员（读方案、取配置等）时仍可直接 `is IXxx`，不要求全面收口：

`HasExtraDeck`、`HasPerformArea`（实现演奏接口且 `CreatePerformScheme().TotalSlotCount > 0`，裸 `is IPerformableCharacter` 不等于它）、`HasLingered` 均有 `CharacterModel` / `Player` 重载；`IsPerformCard`、`IsSubsideCard` 接收 `CardModel`。

## 5. 兼容性约束

- 下列类型是面向第三方角色 mod 的稳定 API，**不随机制内部迁移而改变命名空间**：
  `Scripts/Interfaces/**`、`Scripts/Utils/Infos/*`（`CardPerform`、`PerformContext`、`PerformEnqueueRequest`、`PerformTargetTypes`、`VfxContext`、`SkinInfo` 等）、
  `Scripts/Cards/BandCardModel`、`MusicCardModel`、`Scripts/Powers/BandPowerModel`、`Scripts/Relics/BandRelicModel`、
  `Scripts/Character/BandMemberModel`、`Scripts/Utils/BangDreamConst`、`Scripts/Utils/BangDreamHook`、`Scripts/Extensions/**`。
- 机制实现类（`PerformManager`、`MusicNoteCmd`、`ExtraPileCmd`、`MusicCardReward`、`TechnicalPracticeOption` 等）
  仍位于 `Scripts/Mechanics/<Name>/`，但**不再作为内容模组的公开入口**：
  - 演奏状态通过 `AttachedData().Perform`（`IPerformService`）访问；槽位表现通过 `IPerformSlot`。
  - 音符发射用 `MusicNoteExtensions.ShootMusicNotes`；额外抽牌用 `ExtraDeckExtensions.DrawExtraCards`。
  - 和弦读写用 `ChordExtensions.GetChord/SetChord`；音乐牌奖励与休息处选项用 `ExtraDeckRewardExtensions`。
  - 音符伤害统计用 `AttachedData().MusicNoteTracker`（`IMusicNoteTracker`）。
- 关键字与卡牌标签的数值由 `XxHash32(id)` 确定性生成，与注册顺序无关，因此模块装配顺序调整不影响存档与网络兼容性。

## 6. 已知边界

- 游戏本体不支持运行时卸载 mod（`Mod.Unloadable` 写死为 `false`），因此「热插拔」在运行期体现为**按角色能力自动启用**，而非卸载 DLL。
- 补丁仍在初始化阶段全量注入；机制是否生效由运行时的角色能力判定控制。

## 7. 异步伤害结算时序约定

### 7.1 定位

`async_damage` 解决的是**「有动画的伤害会卡手」**：动画本身必须播，但播的这段时间玩家还要能继续出牌。
它的契约与具体表现类型无关——**音符只是它的一个实现**，任何「先播动画、命中时刻才结算」的伤害
（冲刺斩击、下落打击、光束、飞刀……）都通过同一个 `IAsyncDamageEffect` 接入。

判定标准：这个伤害的**表现时长**会让出牌手感变差吗？会，就用异步伤害；不会（< 0.3s 的普通攻击），
走本体的 `AttackCommand` 即可。

### 7.2 契约

`Scripts/Mechanics/AsyncDamage/IAsyncDamageEffect.cs`，实现者不继承任何 VFX 类型：

| 成员 | 时机 | 语义 |
|---|---|---|
| `BeforeSpawnAsync` | 每个根动画启动前 | 起手动作 / 批次内节奏。跑在脱手泵里，不占同步 Action |
| `GetLockedDamage` | 发射时刻 | 计算并**锁定**本次伤害；同时用于目标预留 |
| `StartAnimationAsync` | 发射时刻 | 启动动画并尽快返回句柄，**不得等待动画结束** |
| `ResolveDamageAsync` | 命中后 | 在独立同步结算 Action 内施加 `LockedDamage` |
| `AfterBatchAsync` | 批次全部落地后 | 收尾（如角色归位） |
| `GetTargetEffectiveHealth` | 发射时刻 | 目标预留用的有效血量口径 |

`AsyncDamageAnimationHandle.Landing` **必须**在动画抵达目标时完成；`Completion` 只用于观察生命周期，不驱动玩法。

**`BeforeSpawnAsync` 必须真的 `await`**（时序前提，不是风格问题）：表现泵是 `_ = PumpAsync(...)` 启动的，
而异步方法会**同步执行到第一个真正未完成的 await**。若 `BeforeSpawnAsync`（或紧随其后的
`StartAnimationAsync`）同步完成，整批会在发射方那个同步 Action 里一路推进到结束——「不占同步 Action」
对同步实现**不成立**。需要真正脱手的实现应在首个 await 处显式让出（`await Task.Yield()` 或等一帧）
再开始起手动作。

### 7.3 时序

1. 发起方（卡片 / 能力 / 遗物）把请求交给原版动作队列（`RitsuLibManagedNetActions.Request`），
   **立即返回，不阻塞出牌**。单机同样经由该队列。
2. 请求 Action 在各端执行 `LaunchAsync`：按注册顺序为整批根动画**一次性锁定**目标与伤害
   （`ReserveTarget` / `GetLockedDamage`）。飞行期间不再读取任何可变状态，故多端一致。
3. 表现层脱手：`CombatAsyncDamageManager` 用一条**表现泵**（`PumpAsync`）按注册顺序启动动画，
   不占用动作队列；`BeforeSpawnAsync` 负责批次内节奏。
4. **命中时刻由表现信号驱动**：`NBangDreamFlyingVfx.HitTriggered` → `VfxHandle.Arrived`
   → `AsyncDamageAnimationHandle.Landing`。**不用「距离 / 速度」推算**，避免与表现层的 Speed / 缓动耦合。
5. 命中时由**发射者**（`IsLocalDealer`）请求一条独立的同步结算 Action（`AsyncDamageResolveCmd`），
   各端在**同一队列位置**执行 `ResolveAsync` 并施加已锁定伤害。
6. 该结算 Action 被 `AsyncResolveNotPlayerDrivenPatch` 标记为「非玩家驱动」，
   使其在回合结束阶段仍能执行，不与回合结束屏障互相死锁。
7. 弹跳：上一目标命中后才登记并发射下一枚；`ExcludePreviousTargetFromChain` 决定是否排除上一目标。
8. 目标在命中前已不可命中 → 该次伤害**丢弃且不重定向**（确定性最强）。
9. 批次全部落地后执行 `AfterBatchAsync`，随后 `CheckWinCondition`。

**关键点：发射与结算被拆成两条独立的同步 Action，飞行发生在它们之间且不占队列。**

### 7.4 屏障与回合结束

`CombatResolutionBarrier` 按战斗登记尚未完成的批次（每批一个租赁，批次结束时释放）。
`WaitForAsyncDamageResolutionPatch` 让 `WaitUntilQueueIsEmptyOrWaitingOnNonPlayerDrivenAction`
在队列空后继续等待屏障，避免回合切换时在飞伤害被丢弃。
战斗结束由 `AsyncDamageMechanic` 订阅 `CombatEndedEvent` 调 `OnCombatEnded` 强制完成，
防止租赁悬挂让回合永远推进不了。

**覆盖范围：当前只有「玩家结束回合」这一个转场**。等待点挂在
`CombatManager.WaitUntilQueueIsEmptyOrWaitingOnNonPlayerDrivenAction` 上，而本体**只**在玩家结束回合的转场里
调用它。敌方回合结束、强制结束战斗等其它转场**不会**等在飞伤害：那里的批次要等命中信号到达才继续，
观感上结算可能落到下一个阶段之后；若该转场里战斗直接结束，`OnCombatEnded` 会清掉在飞记录并强制完成屏障，
**这部分伤害不再产生**。扩大覆盖范围（新增补丁目标）属于产品语义决策——每多挂一个转场就多一次跨端同步等待，
不要顺手加。

### 7.5 退化路径

| 场景 | 行为 |
|---|---|
| `NonInteractiveMode`（测试 / 无渲染） | `LaunchAsync` 走 `ResolveInlineAsync`：仍调一次 `StartAnimationAsync` 拿上下文，但不等待命中，按注册顺序就地结算 |
| 动画启动失败 / 战斗状态失效 | `FailNoteAsync` 兜底落地：释放预留、推进批次，保证屏障最终完成 |
| 表现泵异常 | `PumpAsync` 的 `finally` 调 `DrainQueueAsync`，把队列中剩余音符全部兜底落地 |
| 节点被移除 / 战斗结束 | `BangDreamVfxManager` 在 `TreeExited` / `VfxFinished` 时完成句柄，避免 `await` 永久挂起 |

> 注意：最后一条由**表现实现方**（`NBangDreamFlyingVfx` 系）提供，核心不保证。新接入其它表现类型时，
> 必须自己提供完成路径（或退回 `FailNoteAsync` 的兜底），不能假设 `BangDreamVfxManager` 会替你收口。

### 7.6 已知边界（尚未实现）

- **拿不到批次句柄**：交互模式下 `LaunchAsync` 返回 `Task.CompletedTask`（非交互模式返回 inline 任务），
  调用方无法「等这批落地再发下一批」。
  需要跨批次串联的编排（演出 → 伤害 → 演出 → 伤害）目前只能靠 `Cmd.Wait` 估算，不精确。
- **批次内多次命中无法串行**：`PumpAsync` 只等到 `StartAnimationAsync` 返回就启动下一枚，**不等 `Landing`**。
  这对音符是对的（各飞各的），但对「同一角色连续两次冲刺」是错的——两段位移会叠在一起。
- `FlushPendingAsync` 当前**没有调用点**，是预留的「就地落地」入口（注释里提到的 Finale / Moonlight 未接入）。

## 8. 音乐牌的手动落位目标类型

`PerformTargetTypes` 提供两个供音乐牌使用的 `TargetType`：

| 目标类型 | 语义 | 落位 |
|---|---|---|
| `AnySlot` | 指定任意已激活槽位（可跨分组） | 强制进入该槽位，槽位原有卡牌离开歌单（等价 `PerformEnqueueStrategy.Fixed`） |
| `RequestGroup` | 指定一个和弦分组，其他规则不变 | 只把分组换成所选分组，组内仍按卡牌自身的入队策略落位；卡牌和弦不改写（和弦不参与入组，见 §9） |

实现要点：

- **枚举值来源**：`CustomTargetType.RegisterMultiTargetType(BangDreamConst.ModId, "<stem>", _ => false)`，ID 形如 `BANG_DREAM_IN_SPIRE_TARGETTYPE_ANY_SLOT`，数值由 ID 确定性生成。词干（`any_slot` / `request_group`）**冻结**：改名会破坏存档与联机一致性。
- **注册为「群体目标类型 + 恒假谓词」**：RitsuLib 的目标类型只表达生物目标，无法表达槽位目标；注册为群体且不选任何生物，可让原版与 RitsuLib 的目标判定（`IsValidTarget(null)`、`CanPlayTargeting(null)`、目标指示器）都按「无需生物目标」处理。
- **出牌交互**：`PerformSlotTargetingPatches` 接管 `NMouseCardPlay.TargetSelection`、`NMouseCardPlay.IsCardInPlayZone` 与 `get_PlayZoneThreshold`、`NCardPlay.TryPlayCard`、`NCardPlay.Cleanup`，以 `NHandCardHolder.BeginDrag` 兜底；主入口是 `TargetSelection`（与 RitsuLib 处理自定义目标类型的方式一致）。任一钩子未生效时按常规规则出牌，不会出现打不出去的情况。
- **选择态 UI**：`NPerformArea` 在候选槽位上叠加高亮，指向判定优先用 `NPerformItem` 的 `MouseEntered/MouseExited`（Godot 自身拾取），再用「卡片容器全局中心 + 全局变换基向量长度换算半尺寸」兜底。半尺寸必须用**全局变换的基向量长度**而非节点自身的 `Scale`，否则父级带缩放时命中框会被算小。
- **原版交互**：接管后先 `CenterCard()` 归位，再复刻原版单体目标的判定——拖拽模式松开时指向候选槽位即选定，未指向则转入点击模式；点击模式点候选槽位即选定，点空取消；右键、Esc、手牌快捷键、拖到底部取消区都取消本次出牌（不耗能）。指示箭头复用 `NTargetManager` 的 `TargetingArrow`，不复用 `MultiCreatureTargeting`（它每帧把卡牌位置设为鼠标位置，会让箭头退化）。
- **回退规则**：容量为 0、无候选槽位、手柄方向导航、自动出牌（`CardCmd.AutoPlay` / `--autoslay`）、以及 `RequestGroup` 只有一个可达分组时**不进入选择态**，按卡牌自身规则出牌；一旦进入选择态，则完全按原版单体目标的判定收尾。每次进入/跳过/模式切换/收尾都写日志（`Manual slot selection ...` / `Manual slot targeting ...`）。
- **联机**：落位随 `Enter` 生命周期动作下发（`PerformNetworkActionPayload.RequestSlotIndex` / `RequestGroupMask`），各端在 `HandleCardAddedInternal` 内使用同一请求计算落位；缺字段（旧版本 payload）等价于无覆盖。
- **一次性语义**：请求写在卡牌的 `PerformContext.Request` 上，入队规划消费后即清空；出牌被取消时一并清空（`CancelManualSlotSelection`）。

## 9. 卡牌和弦

和弦是**卡牌**的属性，由 RitsuLib 模型能力 `ChordCapability` 承载：随卡牌一同克隆、随卡牌实例存档。

| 项 | 约定 |
|---|---|
| 用途 | **只**用于卡牌打出后激活对应分组中音乐牌的奏响（角色规则经 `IPerformTriggerListener` 读取，如 `MutsumiSpecialRules`）：该分组内**全部**已落位卡牌一起奏响；多和弦卡牌会同时激活其全部和弦分组。 |
| 不参与入组 | 音乐牌进入哪个分组由 `PerformTargetTypes.RequestGroup` 指定，未指定时落回 `IPerformScheme.DefaultGroup`（`PerformCapacityState.ResolveDefaultGroup()`，不读取和弦）。 |
| 赋值 | `card.GetOrCreateCapability<ChordCapability>().SetChord(chord)`；传 `PerformChord.None` 会移除该能力。 |
| 赋值时机 | 当前只有两处赋值：控制台命令，以及**休息处选项「和弦设计」**（仅睦）让玩家手动给卡组里的一张牌指定和弦（见 §9.2）。卡牌奖励流程尚未接入和弦。 |
| 读取 | `card.TryGetCapability<ChordCapability>(out var capability)`，没有该能力即无和弦。 |

- 能力类型由 `[RegisterModelCapability]` 自动注册，无需手动初始化。
- 和弦不参与入组判定，因此与 `RequestGroup` 目标类型正交：手动落位只换分组，不改写和弦。
- 奏响由 `PerformManager.PerformChordSlots(mask)` 执行：逐个奏响掩码覆盖分组内**已落位卡牌所在的槽位**（按槽位升序，跳过即兴牌），并输出 `Chord perform <mask> : slots [...]` 日志便于核对。

### 9.1 卡面书签

和弦通过能力实现的**卡面覆盖层**（`ICardOverlayContributor`）画在卡牌**右边缘**：`ChordCapability` 返回一个
`CardOverlayContribution`（`FromFactory`），节点是 `NChordBookmark`；RitsuLib 在 `NCard.ReloadOverlay()` 之后
把能力覆盖层挂到 `%OverlayContainer` 下并重建，所以卡牌模型刷新时书签自动跟随，无需自己订阅事件。

| 项 | 约定 |
|---|---|
| 书签几何 | 卡框**右边缘**的竖直色带 + 右端向右凸出的 `>` 形箭头尖端：矩形段 `x∈[146,156]`（左端压入卡框 4px、右端伸出 6px），尖端 `x=166`（相对右边缘外凸 16px），单枚高 20px。卡框 `x±150`、`y±211`（卡中心坐标）。 |
| 堆叠 | n 个和弦 = n 枚书签按 `C→D→F→G` 自上而下堆叠，枚间缝 4px，整组在卡框右边缘**垂直居中**（组高 `n×20+(n−1)×4`，1 枚时组顶 −10、4 枚时 −46）；组顶另有 −160 的硬下限，确保 1~4 枚都不会顶到标题横幅（横幅占 `y∈[−207,−124]`）。实现见 `NChordBookmark.BuildBookmarkRects` / `BuildBookmarkShape`。 |
| 渲染 | 纯程序化 `Polygon2D` 五边形 + 同色系加深的 `Line2D` 描边；可选贴图通道 `res://BangDreamInSpire/images/sceneui/chord_bookmark.png`（单枚画布 20×20，按 2× 导出，顶点 UV 映射），贴图缺失时退化为纯色多边形（形状与成品一致，可直接验收排版）。`images/**` 不入库，新克隆缺图会自动走占位。 |
| 配色 | `PerformChordColors` 是唯一来源：C `#7799CC`（祥子）、D `#FFDD88`（素世）、F `#77BBDD`（灯）、G `#7777AA`（立希）。`MutsumiPerformScheme.GetSlotColor`（演奏区四组槽位）与 `CrychicMemberEnum`（角色色）都引用这张表。 |
| 层级 | 能力覆盖层挂在 `%OverlayContainer` 下（排在 `TitleBanner`/`TitleLabel` 之前），书签是「贴在卡框侧边的书签」，不抢卡面前景。**不要**用 `ZIndex` 抬高它：Godot 的 z_index 在同一 canvas 内全局排序，会把书签抬到面板、HUD 等所有界面之上；也**不要**重排 `OverlayContainer` 的画布顺序（卡牌入场时父节点正处在 AddChild 构建阶段，同步 `MoveChild` 会被 Godot 拒绝并报 `Parent node is busy setting up children, move_child() failed`，结果只会让不同界面表现不一致）。 |
| 层级风险 | 书签尖端外凸 16px 依赖父级不裁剪。`card.tscn` 的 `%OverlayContainer` / `CardContainer` 均未开 `clip_contents`；若后续宿主容器开启裁剪，把 `BookmarkTipRight` 收到 ≤150 或改为「贴右缘竖直条 + 内凹箭头」即可，不影响其它逻辑。 |
| 调试 | 控制台 `chord CDF` / `chord 13` / `chord none`：给手牌设和弦并强制重建覆盖层，用于预览 1~4 枚书签的堆叠（`ChordConsoleCmd`）。 |

### 9.2 和弦设计（休息处选项）

睦的休息处多出「和弦设计」选项（`ChordDesignOption : ModRestSiteOptionTemplate`，由
`MutsumiSpecialRules.TryModifyRestSiteOptions` 在 `player.Character is WakabaMutsumi` 时注入）。
选择后打开自绘覆盖层面板 `NChordDesignScreen`（`BangDreamInSpire/Scripts/Nodes/Screens/`）：

| 项 | 约定 |
|---|---|
| 布局 | 三行居中排布（场景 `BangDreamInSpire/BangDreamInSpire/scenes/screens/chord_design_screen.tscn`，代码只填内容）：顶部和弦筹码（C/D/F/G，**始终同一行，不拆行**）→ 中央箭头 → 卡组卡牌行（**一格一张牌、始终同一行**）→ 箭头 → 居中结果预览卡。点筹码时**整行水平平移**，让选中筹码对齐到中央箭头正上方（其余筹码按原顺序让位、不交换；取消选中后整行回正）；点卡牌同样**整行水平平移**，让那张牌对齐下方箭头并保持常驻行内，结果区同步显示它的预览与和弦。打开时默认 C 和弦 + 第一张牌，两者都停在中轴上。左右分别是原版 `NBackButton` / `NConfirmButton`（取消返回、确定应用）。卡牌带高 406px（y294–700），行内容再乘 `CardLayerScale = 0.9`（静止 0.8×0.9 = 0.72 倍、悬停 1.0×0.9 = 0.9 倍），余量按「悬停放大后不被 `clip_contents` 裁切」定；箭头在 274–310 / 748–784，三行在 1080 高内紧凑分布。 |
| 结果 | `ChordDesignResult(CardIndex, Chord, Additive)`；面板返回后由选项在 `Player.Deck.Cards` 上 `GetOrCreateCapability<ChordCapability>().SetChord(...)`——**确定之前卡组模型完全不变**。面板内的卡牌只是 `NCard` 视图（`NodePool` 复用节点）；结果预览先隐掉卡面自带的能力书签，再把按「结果和弦」构建的书签挂到**预览卡的 `%OverlayContainer`**（继承卡的缩放/变换，和真实卡牌一样位于卡面前景之下）。预览卡回池前与新建卡后都会 `RemoveStaleChordBookmarks` 清掉直挂的残留书签，避免旧书签随节点复用被带到别的卡上。 |
| 收尾 | 确定后在 `DoLocalPostSelectVfx` 复用本体 `NCardUpgradeVfx`（与升级卡牌同一套表现）：屏幕中央放大展示（此时书签已是新和弦）→ 停留片刻 → `NCardFlyVfx` 飞入顶部卡组图标；选项 `AssetPaths` 追加 `NCardUpgradeVfx.AssetPaths` 以便预载，`DoLocalPostSelectVfx` 只等展示段结束（约 1.4–1.9s），飞行交给后场继续。 |
| 增加 / 覆盖 | 结果右侧开关默认「覆盖」，`Additive=true` 时与现有和弦取并集。开关默认隐藏（`NChordDesignScreen.ModeToggleUnlocked = false`），留给后续事件遗物解锁。 |
| 联机 | `OnSelect()` 在每个 peer 执行：本地玩家用 `ReserveChoiceId` + 面板结果 + `SyncLocalChoice(PlayerChoiceResult.FromIndexes([cardIndex, mask, additive]))`，其余 peer `WaitForRemoteChoice` 后以相同参数改卡；取消时同步空列表并 `return false`。 |
| 滚动 | 本体滚动容器只有纵向，面板自绘 `NChordScrollbar`（横向轨道）：滚轮按格步进、拖条吸附到最近的牌、键盘/手柄焦点进入某张牌也会把整行带到它上面；滑块位置 = 选中牌在卡组里的序号比例，可视比例按 `1/牌数` 计算（内容不足一屏时隐藏）。 |
| 接线 | 注入依赖玩家**拥有** `MutsumiSpecialRules`（`Hook.ModifyRestSiteOptions` 只遍历 `runState.IterateHookListeners` 里的已拥有模型）。该遗物已加 `[RegisterRelic(typeof(DeprecatedRelicPool))]`，两个睦皮肤 `skins/mutsumi/*.json` 的 `StartingRelics` 追加了 `ITS_CRYCHIC_RELIC_MUTSUMI_SPECIAL_RULES`（保留 `ITS_CRYCHIC_RELIC_SAKIKO_SPECIAL_RULES` 以复用音乐牌奖励逻辑）。 |
| 素材 | 选项图标 `res://BangDreamInSpire/images/sceneui/music_draw.png`（`images/**` 不入库，缺图时图标缺失但不影响逻辑）。 |

## 10. 傀儡师（双形态双生命池）

`puppeteer` 机制由 `IPuppeteerCharacter` 启用（继承 `IPerformableCharacter`，因此自动带演奏与额外卡组）。
状态分两层：跨战斗的双池在 `PuppeteerRunData`（`RunData.RegisterPerPlayer("PuppeteerState")`，`SyncLobbyOnChange`），
本场战斗的分组激活位只在每玩家克隆 `PuppeteerFormManager` 上；`Creature` 的 HP 表示**当前登场形态**的生命。

| 项 | 约定 |
|---|---|
| 形态与生命 | 本体（`PuppeteerForm.Host`）用角色 `StartingHp`；傀儡（`Puppet`）上限由 `IPuppeteerCharacter.PuppetMaxHp` 给出。切形态时先把旧形态当前血量写回运行数据，再 `SetMaxHpInternal` → `SetCurrentHpInternal` 写入新形态（顺序不能反：写上限会把当前值压进上限）。 |
| 死亡拦截 | **本体形态吞掉一切原版防死，傀儡形态正常吃。** 只拦「战斗内 + 本体形态 + 目标是本玩家角色」：`ShouldDie` 返回 `false`，在 `AfterPreventingDeath` 里切傀儡。原版 `Hook.ShouldDie` 先遍历全部 `ShouldDie`（首个 `false` 者胜出），全部通过后才遍历 `ShouldDieLate` —— 本体返回 `false` 时两轮都跑不到，故精灵药水（`ShouldDie` 型）与蜥蜴尾巴（`ShouldDieLate` 型）**都不触发也不消耗**；傀儡形态返回 `true`，两类防死照常生效。**顺序是硬约束**：本模型必须走 `GetRunStateHookModels`（运行态订阅组，`RunState.IterateHookListeners` 中排在遗物 / 药水**之前**）；挂到 `GetCombatHookModels`（战斗组最末、排在遗物之后）会让 `ShouldDie` 型防死抢先，本体就不切形态了。**必须在 `AfterPreventingDeath` 里把血量抬到 >0**，否则原版会递归重杀（10 次后抛异常）。傀儡形态阵亡才是真正的失败结算。 |
| 战斗边界 | 战斗开始强制本体形态（本体 0 血 → 1 血）；胜利 / 战斗结束（`AfterCombatVictory` + `AfterCombatEnd` + 解除订阅，三入口幂等）切回本体，本体已死则按 1 血强制复活。战斗外恒为 `Host`，读档不会卡在傀儡形态。 |
| 歌单冻结 | `PerformManager.IsPlaylistFrozen`：冻结时音乐牌不再进歌单（`ModifyCardPlayResultLocation` 保持原版去向）、`OnCardAdded` / `HandleCardAddedInternal` 拒绝入组、`Clean` / `RemoveOverflowItems` 整段跳过（歌单内容不可移除）。 |
| 演奏→激活 | 冻结时所有「演奏」入口（`PerformSlot` / `PerformChordSlots` / `RequestSlotPerform` / `RequestChordPerform` / `PerformCard`，以及打出音乐牌本身）不再发动效果、不再排网络动作，改为 `PuppeteerFormManager.ActivateGroups(...)`。分组来源：卡牌 `RequestGroup` / 指定槽位所属分组 → 该组；和弦掩码 → 掩码覆盖的所有组；都没有 → 方案默认分组。激活幂等，四组全亮触发复活。 |
| 复活 | 生命 = `min(HostMaxHp, PerformManager.Capacity × 2)`（默认四组各 1 → 8）；切回本体、解冻、清空激活位，播 `PuppetSwitchOutTrigger`。 |
| 形态动作 | 不换场景、不换皮肤：`IPuppeteerCharacter` 给出 `PuppetSwitchInTrigger` / `PuppetSwitchOutTrigger` / `PuppetIdleTrigger` / `PuppetDieTrigger`，角色在自己的 `GenerateAnimator` 里注册（睦为 Spine 的 `Doll_Switchin` / `Doll_SwitchOut` / `Doll_Idle` / `Doll_Die`）。`Doll_Die` 的 `AddAnyState("Dead", ...)` 带条件 `IsPuppetForm(creature)`，因此只在傀儡形态阵亡时生效，条件失败落回通用死亡动作。 |
| 占位表现 | `NPerformArea.SetFrozen(bool)`：槽位冷色相乘 + `FrozenOverlay` 覆盖层；`SetActivatedGroups(PerformChord)`：`ActivatedGroupBadge_<和弦>` 角标。正式特效替换点写在 `NPerformArea` 的字段注释里，外部接口不变。 |
| 调试 | `puppet state` / `puppet kill` / `puppet activate CDFG` / `puppet freeze` / `puppet unfreeze`（`PuppeteerConsoleCmd`）。 |

## 11. 破绽 / 弱点击破

`break` 机制全局启用（不绑角色）：破绽可施加给任意单位，任何角色/敌人都能用。

| 项 | 约定 |
|---|---|
| 层数与状态 | `WeaknessBreakPower` 上限 `BreakConst.MaxStacks` = 4（`TryModifyPowerAmountReceived` 截断 + `AfterApplied` 兜底）；满 4 层时由 `BreakCmd` 施加 `WeakPointBreakPower`（1 回合，目标一侧 `AfterSideTurnEnd` 递减，归零移除并清空破绽）。处于弱点击破时 `BreakCmd.CanDiscover` 短路，不能再被发现破绽。 |
| 唯一入口 | **必须走 `BreakCmd.Discover(ctx, target, amount, source)`**：层数截断、满层进状态、Hook 广播、VFX 刷新都在里面。`source` 传卡牌才能让这次发现计入该牌的「击破」命中集合。 |
| 广播 | `IWeaknessBreakHookListener`（`Scripts/Interfaces/GameHook/`）三个点：发现、进入弱点击破、击破触发；派发在 `BangDreamHook`，不 push `LastInvolvedModel`（与 `OnCardTriggeredPerform` 同款）。 |
| 击破触发 | 卡牌实现 `IWeaknessBreakCard`（`HasBreakEffect` + `OnWeakPointBreak(ctx, play, target)`）。`BreakRules` 在 `BeforeCardPlayed` 压帧（先记 `CardPlay.Target`），出牌中按 `cardSource` 从 `AfterDamageReceived` / `AfterPowerAmountChanged` 补记命中目标（覆盖随机 / AOE / 非伤害；给自己上的增益不算），`AfterCardPlayedLate` 出栈逐个触发——此时「发现破绽 → 满层 → 弱点击破」已结算完，因此同张牌可以「先发现凑满、再触发击破」。同一张牌对同一目标只触发一次，不同目标各一次。**触发语义写死为「本牌命中的目标此刻仍处于弱点击破」，不是「本牌造成了这次击破」**：队友或前一张牌刚打出的弱点击破同样算，后续命中该目标的牌继续触发「击破：」——这是有意设计（决策 B-08），不要按击破来源过滤。 |
| 视觉 | 不占 Power 图标（`IsVisibleInternal = false`）：常驻 `NWeaknessBreakVfx` 挂在 `NCreature` 上，1–3 层是 n 枚指示点、弱点击破换破裂形态；Hover 时 `NHoverTipSet.CreateAndShow` 弹能力同款 tips，移除后淡出。施加能力用 `silent: true`，避免无图标却有受击抖动。 |
| 调试 | `break 2` / `break 4` / `break self 3` / `break clear`（`BreakConsoleCmd`）。 |

## 12. 演奏区槽位的视觉形态（做特效/UI 前必读）

槽位不是「方形卡槽」，而是一条条**斜切平行四边形播放列表行**；设计演奏区特效（冻结、激活、落位高亮）时按下面的形态，不要按方块画。

| 项 | 事实 | 出处 |
|---|---|---|
| 单行尺寸 | `NPerformItem` 局部 **160×50**（宽度按卡名自适应，`MinimumItemWidth = 160`）；`NPerformArea.ItemScale` 默认 **0.7** → 实渲染约 **112×35** | `perform_item.tscn`、`NPerformItem.UpdateAdaptiveWidth`、`NPerformArea.ItemScale` |
| 斜切 | `parallelogram_clip.gdshader` 的 `slant_slope = 0.3` → 上下各偏移约 `0.3 × 高 / 2`（35px 高时约 5.25px） | `shaders/parallelogram_clip.gdshader` |
| 行内组成 | 卡面 portrait（同款斜切）+ 点阵叠加 + 渐变遮罩 + 白色标题（28px，右侧列整体水平镜像）；行**外端**另探出一条 165×25 的标题底色带（比卡面相片外扩约 14px，冻结层的外侧提线因此要放在它外面） | `perform_item.tscn` |
| 分组与列 | 四组 × 3 行，贴命中框左右两侧成**两列**：左列 **C（上）/ D（下）**，右列 **F（上）/ G（下，镜像）**；同一列上下两组在竖直中段留约 5px 缝 | `MutsumiPerformScheme` 的 `PerformSlotCorner`、`NPerformArea.GetItemPosition` |
| 间距 | 行距 `ItemSpacing(70) × ItemScale` ≈ **49px**；列与命中框边缘 `SlotHitboxGap = 10px`；`PerformAreaAnchor.HitboxCenter` 表示演奏区坐标原点在命中框中心 | `NPerformArea` |
| 分组角标 | 在该组**第一行的外端**，尺寸 22px（占位实现） | `NPerformArea.TryGetGroupBadgeAnchor` |
| 行坐标获取 | 特效逐行定位请读 `_items[i].Position`（实时值），不要写死像素；右侧列用 `IsMirroredCorner` 判断镜像 | `NPerformArea.ApplyItemScale` / `GetItemPosition` |

### 12.1 演奏反馈：元素之印（Symbol 系列）

`PerformManager.PerformCard` → `PlayPerformFlashVfx` → `NPerformArea.PlayFlashVfx(card)` 是演奏反馈的
**唯一触发点**（即兴牌入场表现结束后立即演奏，走同一条路）。这里先问卡牌要不要专属反馈：

| 项 | 事实 | 出处 |
|---|---|---|
| 声明 | 卡牌实现 `IPerformSlotVfxCard.PerformSlotVfxKey`，只返回一个**登记键**（内置元素见 `PerformSlotVfxKeys`） | `Scripts/Interfaces/CardAugment/IPerformSlotVfxCard.cs` |
| 键→场景 | `PerformSlotVfxRegistry`：`Register(key, scenePath, preload)` 登记、`TryResolve` 解析；内置五元素由 `RegisterBuiltIns()` 在演奏机制注册时自动登记 | `Scripts/Utils/Infos/PerformSlotVfxRegistry.cs` |
| 场景契约 | 场景根节点实现 `IPerformSlotVfx.ConfigureSlot(size, transform)`；继承 `PerformSealVfx` 即自动满足 | `Scripts/Interfaces/Mechanics/IPerformSlotVfx.cs` |
| 回落 | 键为空/未登记、场景缺失、或根节点不实现契约 → 通用 `perform_flash_vfx.tscn`（后两种情况打 Warn，不静默） | `NPerformArea.TryPlaySlotVfx` |
| 预载 | 默认 `preload: true` 随战斗预载；内置五套由核心自动加进预载集 | 同 registry |
| 布局 | `PerformSealVfx.ConfigureSlot(slotSize, slotRelativeTransform)`；横向按 `slotSize / 160` 铺开，笔粗细不缩放；**注入的变换必须带槽位自身位移**，否则会被重置到容器原点 | `Scripts/Nodes/VFX/PerformSealVfx.cs` |
| 时长 | `LifeTime = 0.56s`（要求 ≤ 0.6s）：0.42s 各层归零，0.50s 印框收完，录帧核对 0.56s 后无残留 | 同左 |

**五张共用一条时间线**（改 `PerformSealVfx` 的常量等于改整套设计语言）：墨带扫过 → 印框边缘吃光 →
中心落印白热点（峰值 0.10s，唯一峰值）→ 元素墨迹散尽。元素差异只在三条通道上：
**墨的运动方向 / 颗粒形态 / 节拍数**（火 2、风 1、水 3、土 1、星 3）；配色与材料取自各自卡图。

土的「运动」是**无序簇生**而不是一次统一朝向的斜掠：每支草刃的 rotation（朝向）、spin（翻转方向）、
`EndOffset`（落点）、`StartTime`（起跑时刻）与尺寸都刻意错开，并混入几支只抽一小截的矮株，
读成一丛各长各的草。改土之印的数据时别把它们收敛成同一个方向——那是这张牌唯一的"生长"语汇。

| 卡 | 元素 | 场景 | 墨的运动 | 节拍 |
|---|---|---|---|---|
| Symbol I | 火 | `perform_seal_fire_vfx.tscn` | 向上舔 | 2 |
| Symbol II | 风 | `perform_seal_wind_vfx.tscn` | 向两端甩 | 1 |
| Symbol III | 水 | `perform_seal_water_vfx.tscn` | 先溅后落 | 3 |
| Symbol IV | 自然 | `perform_seal_earth_vfx.tscn` | 无序簇生（朝向与落点不齐） | 1 |
| Ether | 群星 | `perform_seal_stars_vfx.tscn` | 逐点亮、放射 | 3 |

**接入一种新的演奏反馈**（不改核心演奏流程）：

1. 场景根节点挂 `PerformSealVfx` 复用统一时间线；或自己写一个实现 `IPerformSlotVfx` 的 `Node2D`。
2. 内容模组 `Initialize()` 里登记：`PerformSlotVfxRegistry.Register("crychic.freeze", "res://ItsCrychic/scenes/vfx/xxx.tscn");`
   （`Register` 默认把它加进战斗预载集，避免首次演奏时在主线程同步加载。）
3. 卡牌实现 `IPerformSlotVfxCard`：`public string? PerformSlotVfxKey => "crychic.freeze";`
4. 键**全局唯一**（重复登记直接抛错，错误信息带出已占用的路径），建议用 `模组.用途` 形式；
   内置元素之印的五个键（`symbol.fire` / `wind` / `water` / `earth` / `stars`）任何角色的牌都能直接复用。

**层级**（场景节点名即契约）：`Flow`（MIX 墨带，`perform_seal_ink.gdshader`）／`Rim`（ADD 边缘吃光，
`perform_seal_rim.gdshader`）／`Wash`（ADD 柔光）／`Core`（ADD 白热点）／`Streaks/*`
（`PerformSealStreak`：一笔带方向的残影）／`Emitters/*`（`PerformSealEmitter`：挂在第 N 拍发射的粒团）。

**为什么必须有 MIX 墨带**：槽位卡面是卡图本身，米白（风）/浅蓝（水）时加法层读不出颜色；墨带是这两张
牌唯一的元素色来源，也让「演奏」读成一个有方向的经过动作（另见 `docs/vfx-authoring.md` 5.1 第五、六条）。

**素材来源**：不新增 PNG。加法高光全部引用本体贴图（`res://images/vfx/dot.png`、`light.png`、
`globby_spark.png`、`fire/flame_paricle_tex.png`、`fire/cinder_particle.png`、`fire/fire_base_pointy.png`、
`shared_use/blur_diamond_vfx.png`、`packed/vfx/generic/sparkle_2.png` → BODY），四芒星主星用工程既有
`res://BangDreamInSpire/images/vfx/star_322.png`（LOCAL）；两个 shader 为新绘、随仓库入库。

### 12.2 演奏身印（落在演奏者身上的同一枚印）

槽位印框演在左侧演奏区的牌位上，身印演在**演奏者本人**身上：同一刻、同一配色、同一节拍数。

| 项 | 事实 | 出处 |
|---|---|---|
| 触发 | 与槽位印框同一触发点——`NPerformArea.PlayFlashVfx` 在解算槽位几何**之前**调用 `PerformBodyVfx.TryPlay(card)`（身印不依赖槽位布局）。`PerformManager` 不直接引用 Nodes 层，避免撞架构规则 H3 | `Scripts/Nodes/NPerformArea.cs`、`PerformBodyVfx.TryPlay` |
| 元素键 | 复用卡牌已声明的 `IPerformSlotVfxCard.PerformSlotVfxKey`：一个元素键同时驱动两处反馈，牌上不必再声明一次 | `PerformBodyVfx.ResolveScenePath` |
| 锚点/定尺 | `NCreature.Hitbox` 的世界矩形（各角色 `%Bounds` 换算）：中心作节点 `GlobalPosition`，尺寸作设计基准 **320×300** 的缩放比例；节点挂 `NCombatRoom.CombatVfxContainer`（`ZIndex = -9`，在角色之上），与本体 `NPowerAppliedBuffVfx` 同一套定位方式 | `PerformBodyVfx.ConfigureBody` |
| 时长 | `LifeTime = 0.56s`；五套场景录帧核对 0.567s 与 t=0 逐像素相同（无残留） | 五套 `perform_body_*_vfx.tscn` |
| 缺失 | 未登记元素、战斗房间/角色节点不可用、hitbox 尺寸为 0、场景缺失 → **静默跳过**：身印是加成表现，绝不能影响演奏结算 | 同左 |
| 预载 | `PerformBodyVfx.RegisterPreloads()` 由 `PerformAreaMechanic.RegisterContent` 调用（Nodes 层），把五套加入战斗预载集 | `Scripts/Nodes/PerformAreaMechanic.cs` |

**层与时间线**：`Flow`（MIX 墨带，纵向档：自脚底升过身体、在头顶之上淡出，0.02–0.40s）／`Stamp`（ADD，
**与槽位印框同一只 `perform_seal_rim.gdshader` 的横向档**，108×48 落在胸口，0.10–0.38s——「同一枚印按在奏者身上」）／
`Wash`（ADD 体色柔光）／`Core`（ADD 白热点，峰值 0.14s，比槽位落印晚约 0.04s）／`Streaks`·`Emitters`
（与槽位完全同一批脚本与素材）。元素差异仍只落在**运动方向 / 颗粒形态 / 节拍数**，且与槽位版逐条对应：

| 卡 | 元素 | 身印运动 | 颗粒位置 | 节拍 |
|---|---|---|---|---|
| Symbol I | 火 | 火舌自腰腿窜过头顶 | 腰→头顶 | 2 |
| Symbol II | 风 | 长丝横穿身体 | 全高、头顶也有一条 | 1 |
| Symbol III | 水 | 水珠自头顶上方滴落穿过身体 | 头顶→腰 | 3 |
| Symbol IV | 自然 | 草刃自脚底各处向外抽，朝向与方向不齐 | 脚→肩上 | 1 |
| Ether | 群星 | 星点逐亮点起、漂开 | 胸→头顶 | 3 |

**为什么身上不留大印框**：槽位的斜切印框是「牌」的形；把同一个大框照搬到角色身上会读成一块罩住人的
玻璃板/画框（实测录帧结论）。所以身印只在胸口留一枚**与槽位同尺寸的小印**，大框留在牌上——两处反馈
靠这只小印、同一对 shader、同一套配色与节拍认亲。相关实现坑见 `docs/vfx-authoring.md` 5.1 第七条。

### 12.3 卡牌专属特效：震荡（声学重构）

「震荡」是祥子的初始攻击（1 费、全体、8 伤害、`余音` 关键字），命中后按「可命中敌人数 × 每敌余音」
获得 `余音`。特效分施法 / 命中两幕，全部由**程序化 shader** 画，不新增序列帧。

| 项 | 事实 | 出处 |
|---|---|---|
| 触发 | `Oscillation.OnPlay`：`WithAttackerFx` 放施法幕、`WithHitVfxNode` 放命中幕 | `ItsCrychic/Scripts/Cards/Saki/Attack/Oscillation.cs` |
| 时序 | `WithWaitBeforeHit(FrontTravelSeconds×0.85, FrontTravelSeconds)`，伤害落在波前压到目标的那一刻；等待时长与 `OscillationWaveVfx.FrontTravelSeconds` **同一个常量**，改波速只改那一处 | 同上 |
| 回波数量 | 命中幕尾段飞回演奏者的**能量球**数 = 该目标给与的 `余音` 数（`Create(target, caster, gainPerEnemy)`），抵达时接 `NLingeredOrbitVfx` 的聚集动画 | `OscillationHitVfx.Create` |
| 基类 | 两者都是 `Node2D`，不参与结算（命中幕不阻塞，可超出伤害动画时长） | 按 §2 判定 |
| 时长 | 施法 0.34s（波前 0.15s 抵达敌阵）；命中 0.58s（含 0.24s 回程 + 0.14s 抵达收束） | 场景脚本常量 |

**声学语汇：三件事被写进形状与运动，而不只是换色**

1. **疏密波**：声音是压缩与稀疏的交替。施法幕的波包由「前缘 + 3 道压缩峰」组成，只有前缘之后
   （半径更小）才有波，前缘之外全空——波才有方向，不是光圈在放大。见 `oscillation_pressure_wave.gdshader`。
2. **谐波衰减**：高次分音先死。传播中后峰先消失（振幅 0.72/0.46/0.24 → 0.40/0.10/0）、各峰变宽
   （`crest_softness` 0.72→1.55）、峰间距被拉开（62/132/216 → 158/352/570px）。三件事分开调，
   合成「一道尖前缘在跑、越跑越软」而不是等距同心环。
3. **反射驻波**：波压到目标表面后，入射与反射在目标前方叠加成驻波——压力腹点贴表面、节线平行于表面、
   间距 λ/2。命中幕用竖条纹演这一片驻波（`oscillation_interference.gdshader`），条纹位置不动、
   整体亮度按拍频（响—弱—更弱）跳动；同时被压平的前缘线在表面上左右急颤、振幅指数衰减——
   「震荡」本体就落在这一条线上。

**线 ↔ 弧互换**是这张牌的角色语法（键盘/弦）：施法幕起点是一根**击弦竖线**（`blur_rain` 拉伸，
由抖到静），声一离体就成弧；命中幕的弧压到目标又**塌回一条竖线**，碎开后再化回弧飞回演奏者。

**层与时长**（场景节点名即契约）

| 幕 | 层 | 作用 | 起止 |
|---|---|---|---|
| 施法 | `Packet`（ColorRect + 压力波包 shader） | 主体：疏密波包 | 0–0.30s |
| 施法 | `Source/String`·`StringNear`·`StringFar`·`Core` | 声源：击弦竖线由抖到静 + 击弦核 | 0–0.16s |
| 命中 | `Front`（`oscillation_wavefront`） | 迎面波前压入 → 压平成竖线 → 余振 | 0–0.30s |
| 命中 | `Fringe`（`oscillation_interference`） | 反射驻波条纹（峰值所在） | 0.03–0.30s |
| 命中 | `Core` | 接触点高压核心 | 0–0.11s |
| 命中 | `Shards/Shard0..5`（2×2 碎晶图集） | 节线断裂的碎片 | 0.15–0.39s |
| 命中 | `Reflection`（`oscillation_wavefront`，转 180°） | 反向反射波 | 0.13–0.38s |
| 命中 | `Notes/Note0..2`（能量球）+ `Trail0..2`（短拖尾） | 余音回波（数量 = 该目标给与的余音） | 0.17–0.41s |
| 命中 | `Absorb/Ring` | 抵达：环收束成一点，接环绕件聚集 | 0.41–0.55s |

注意命中幕的 `_noteCount` 只决定「用前几个 Notes 槽位」，槽位本身固定 3 个（升级后每敌给 2 点余音）。

**回波为什么是能量球而不是音符**：音符贴图（`icon_music_note.png`，余音环绕件同款）在实战尺寸下
字形结构太细，读成一个歪斜的怪符号而不是「被吸回来的东西」。改成**玻璃球状的能量球 + 锥形短拖尾**，
两层都由程序化 shader 画，且刻意保留声学身份：

| 层 | shader | 画什么 | 为什么 |
|---|---|---|---|
| `Orb` | `oscillation_echo_orb` | 热核 + 薄壳 + 壳内填充/内环 + 壳外辉光 + 两处斜向高光 | 「被团住的声音」：薄壳是被拘住的压力波前，壳半径按 `phase` 呼吸、内环相位随飞行推进——球在响，不是一张静止贴图；两处高光给出玻璃珠的镜面感，避免糊成一团雾 |
| `Trail` | `oscillation_echo_trail` | 沿航向二次收细、亮度按 `(1-t)^3` 衰减的锥形尾迹 | 拉伸一张光斑贴图会等宽等亮、读成一根横杠；锥形收细才有「甩出去」的方向感 |

三颗球的画布边长 131/118/105px（可见球径约为它的 0.42，即 55/50/44px）、壳色三种同族蓝，读成不同分音；整颗球按航向拉伸 1.10:0.93
给速度感，拖尾作为子节点跟随、只需在局部 -x 方向铺开。余音的身份靠蓝色系（与环绕件同族）承接，不靠字形。

**素材来源**：回波球与拖尾**不用贴图**（两支 shader，随仓库入库）；`oscillation_shard.png`
（LOCAL，Polaris `fx_301403_tex_002` uuid `9d0b74d2-b8d6-4580-a163-79ee596bd38e`，2×2 白色弧形划痕）
作碎片；`dot.png`（击弦核心）与 `whiteRing.png`（抵达收束环）为本体 BODY 直接引用。碎晶按
`check_asset_origin.py` 判为 LOCAL 才复制进 `images/vfx/oscillation/`；同名同目录的两个新 shader
（`oscillation_pressure_wave` / `oscillation_wavefront` / `oscillation_interference`）随仓库入库。

### 12.4 卡牌专属特效：激荡（震荡的先古升格）

「激荡」是 `震荡` 的先古版（`[RegisterArchaicToothTranscendence(typeof(Surge))]` + `CardRarity.Ancient`）：
1 费、Attack、全体目标但**依次**结算——命中第 i 个可命中敌人造成 `10·2^i`（升级 `12·2^i`），
每次命中生成 3 点 `余音`。特效要回答的问题是「凭什么每一下都翻倍」，所以**翻倍本身必须是可见的**。

| 项 | 事实 | 出处 |
|---|---|---|
| 触发 | `Surge.OnPlay`：`WithAttackerFx` 放每击的传播幕；`BeforeAttackHit` 收窄目标、翻倍伤害、放命中幕；`AfterAttackHit` 入账 `余音` | `ItsCrychic/Scripts/Cards/Saki/Attack/Surge.cs` |
| 时序 | `WithWaitBeforeHit(HitWaitFast, HitWaitStandard)`（0.08 / 0.12s）；波前飞行时长与这两个值**同一个常量**，命中幕落在波前抵达那一刻 | `SurgeWaveVfx.TravelSeconds` |
| 命中幕的挂点 | **不用** `WithHitVfxNode`：多目标时它对每个存活敌人各建一次节点、且早于 hook 收窄目标，会在所有敌人身上各放一份。改为在 `BeforeAttackHit` 里按 `context.HitIndex` 只给 `_enemiesSnapshot[index]` 建一次 | 同上 |
| 蓄势时长 | 每击的 `TriggerAnim("Attack")` 会被 `await`（普通 0.15s / 快速 0.075s），这段等待在逐击等待**之前**。施法幕把它当「蓄势」，飞行段只用逐击等待；两段相加正好等于「攻击者 VFX 创建 → 命中毒钩子」的真实间隔 | `SurgeWaveVfx.AttackAnimWait` |
| 基类 | 两者都是 `Node2D`，不参与结算（命中幕 0.60s / 末击 0.74s，可超出伤害结算） | 按 §2 判定 |
| 单次时长 | 三敌时逐击间隔 0.47s（0.15 动画 + 0.12 逐击 + 0.20 结算尾等待），三击约 1.6s，末击余波到 2.5s 前散尽 | 合成舞台录帧 |

**翻倍的视觉语法：数量，而不是尺寸**

- **波前道数 = `2^i`**：第 0/1/2/3 击分别是 1/2/4/8 道**等幅**平行波前。首击是一道带疏密尾峰的单弧
  （与震荡同形、同族）；从第二击起，尾峰退场、换成越叠越厚的前列——「衰减」是震荡的语汇，
  「越来越厚的压力」才是激荡的。
- **弦数 = 已击次数（i+1）**：演奏者的每一次挥击多留一根还在响的弦（1/2/3/4 根），
  这是**动作**的累积；翻倍由波前道数承担，两者不重复计数。
- **命中叠层 = `2^i` 道波前一起压平**：越往后一起砸在表面上的层数越多、抖得越狠、
  碎晶多 2 片、驻波条纹更密更亮。末击再额外加一层：波前厚 1.3×、核心 1.3×、碎晶 +3。
- **色温只做陪衬**：阶数越高越往白走（`2^i` 的道数才是主读），不做单纯换色。

**接力而不是各打各的**：激荡是「依次」结算，第二击起波前**从上一个敌人身上弹出去**（声源 = 上一个
敌人朝目标的一侧），并在蓄势段把上一击留在它身上的驻波条纹**抽走**（`Pickup`）。如果每击都从演奏者
出波，视觉会读成「每一击都打了全体」，与伤害语义冲突。

**链路中途被打断：退回「重新击发」**。第 i 击的目标是快照里的第 i 个敌人，第 i-1 个敌人可能已被这串增幅伤害打死
（`GetCreatureNode` **只查存活生物**，被击杀的节点会立刻进 `_removingCreatureNodes`，死亡动画期间虽然还在画面上但查不到）。
此时没有活的承接者能把声音弹给下一个目标，这一击就退回**演奏者重新击发**：波从乐器重新出发、弦按全亮砸响、
乐器上放一圈外扩环当记号，并且不放「抽走上一击残响」的抽条。判定与造型都走显式的 `relay` 状态
（`Surge.PreviousLiveTarget` → `SurgeWaveVfx.Configure(..., relay, ...)`），不要用"节点查得到就接力"的隐式兜底，
否则会拿接力档的暗弦去配一次重新起手，还在乐器上吸残响。真实链路演出里这是**确定会发生的分支**（击杀即触发），
不是时序偶发；把尸体当声源（`GetCreatureNodeIncludingDying`）会让波从正在消散的敌人身上冒出来，读成 bug，故不采用。

**形状：首击是弧，接力是墙**。相邻两个敌人之间只有几十像素，球面波在这里会缩成一弯「月牙」；
所以接力的波前用平面波（`flatness` 1.0，仅两端带一点 `bow`），首击保留球面弧（`flatness` 0.45）
与震荡认亲。两种形状**分开求强度再交叉淡化**——直接对「纵深」做 mix 会得到一条闭合等值线，
画面上是一个绕声源的椭圆环。

**层与时长**（场景节点名即契约）

| 幕 | 层 | 作用 | 起止 |
|---|---|---|---|
| 传播 `surge_wave_vfx.tscn` | `Packet`（`surge_pressure_wave`） | 主体：蓄势收束 → 飞行展开成 `2^i` 道波前 | 0–0.44s（蓄势 + 飞行 + 拖尾） |
| 传播 | `Chord/String0..7` + `Chord/Core` | 声源：`i+1` 根弦被砸响、横摆衰减 | 0–0.18s |
| 传播 | `Pickup/Ring` + `Pickup/Stripes` | 上一击的残响被抽进离体的波（仅 i>0） | 0–蓄势结束 |
| 命中 `surge_hit_vfx.tscn` | `Front`（`surge_impact_front`） | 主体：`2^i` 道波前压平到表面（唯一峰值） | 0–0.30s |
| 命中 | `Fringe`（`oscillation_interference`） | 反射驻波：首击沿用震荡的粗条纹，接力改为细密纹理（避免与「层数」抢读） | 0.03–0.32s（末击 0.40s） |
| 命中 | `Core`、`Shards/Shard0..11` | 接触热核、表面压裂的碎晶 | 0–0.12s、0.13–0.41s |
| 命中 | `Notes/Note0..2` + `Trail` | 余音回波：3 颗玻璃球，与震荡同一套 shader | 0.17–0.48s |
| 命中 | `Through`（`surge_impact_front`） | 末击：波前穿过目标出画（波不回头） | 0.17–0.48s |
| 命中 | `Absorb/Ring` | 抵达收束，接环绕件聚集 | 0.44–0.58s |

**素材来源**：不新增 PNG。`surge_pressure_wave` / `surge_impact_front` 两支 shader 新绘随仓库入库；
`oscillation_interference` / `oscillation_echo_orb` / `oscillation_echo_trail` 直接复用（余音与驻波必须与
震荡同族）；`blur_rain.png`、`dot.png` 为 BODY，`whiteRing.png`、`oscillation_shard.png` 为工程既有 LOCAL。
两张场景随战斗预载（`BangDreamPreloadManager.CombatAssets`）。

**已知限制**：`FastMode = Instant`（玩家 UI 不提供，仅测试/非交互路径）下所有等待被跳过，三击会在同一帧结算，
三套特效应按「瞬发叠击」预期；此时两段时长会压到 0.05s 尽量跟上。

### 12.5 卡牌专属特效：触键无影（无影落键 / 迟到灰影 / 单球回弦）

「触键无影」是祥子的单体攻击（1 费、Uncommon、7 伤害 / 升级 9、`余音` 关键字），命中后按
`TotalDamage + OverkillDamage` 获得余音。观感设计见 [设计书](touch-key-shadowless-vfx-design.md)；实现拆成三幕、
全部程序化（不新增 PNG、不使用本体斩击）。

| 项 | 事实 | 出处 |
|---|---|---|
| 触发 | `TouchKeyShadowless.OnPlay`：`WithAttackerFx` 放 A、`WithHitVfxNode` 放 B、结果求和后按收益放 C | `ItsCrychic/Scripts/Cards/Saki/Attack/TouchKeyShadowless.cs` |
| 时序 | A 的压键峰值＝攻击动画等待（`Owner.Character.AttackAnimDelay`，本项目 0.15s），由卡牌传进 `Create(..., hitMoment)`，不写死常量；命中幕不进 `WithWaitBeforeHit` | `TouchKeyShadowlessCastVfx.Create` |
| 命中点缓存 | B 的 `CaptureHitWorld(target, caster)` 在伤害结算前取 `VfxSpawnPosition`：致死与溢出伤害时目标节点随后就查不到 | 同上 |
| 零收益 | 余音收益为 0（完全格挡 / 无效命中）时不生成 C；B 仍播低强度压键反馈 | 同上 |
| 基类 | 三幕都是 `Node2D`，不参与结算；C 挂 `NCombatRoom.CombatVfxContainer`，与目标存活解耦 | 按 §2 判定 |
| 时长 | A 0.29s（命中在 0.15s）、B 0.30s、C 0.38s（飞行 0.26s） | 场景脚本常量 |
| 预载 | 三张场景加入 `BangDreamPreloadManager.CombatAssets` | `Scripts/Utils/BangDreamPreloadManager.cs` |

**形状语法：三长两短的五枚相邻切片**（不是压在图上的完整键盘）

长键 54、短键 32、缝 3（命中幕总宽 240），顶端对齐、短键只到大半高、底端错落；短键骑在长键的接缝上，
读成黑键位。每片是一支 shader 画出来的完整琴键：navy 侧壁、键面竖向明暗（顶部受光）、前缘唇边 + 受光细线、
一道竖向反光、4% 微透视，五枚各带 2%–4% 的色偏——只换材质色的素矩形会读成「贴片」，这些才是琴键的厚度。
施法幕同一套几何缩到 194×82。

| 幕 | 层 | 作用 | 起止 |
|---|---|---|---|
| A `touch_key_shadowless_cast_vfx` | `Keys/Key0..4/Slice`（MIX：navy 侧壁 + 暖桃键面 + 唇边） | 主体：五枚切片同时显现，中央长键与右侧短键下陷 8px / 压缩到 0.86 | 0–0.29 |
| A | `Touch/Glint`（本体 `dot.png`，ADD 柔光）、`Touch/Edge`（ADD 短亮边） | 触点：只交代「按下了什么」 | 0.09–0.22 |
| B `touch_key_shadowless_hit_vfx` | `Keys/Key0..4/Slice`（同上） | 唯一峰值：五键同压，中央键压缩 0.82、其余 0.90/0.94 | 0–0.125 |
| B | `Core`（ADD 4×84 竖亮芯，`hdr_gain 3.2`） | 键缝挤出的光，高亮保持 2 帧 | 0.012–0.075 |
| B | `Shadow/Key0..4/Slice`（MIX `#8E8E8E`，材料峰值 α 0.30） | 迟到影：反向偏移 16px + 下移 6px → 70ms 内追齐 | 0.095–0.17 |
| B | `WipeLine`（ADD 横抹键线） | 从上往下扫过，扫到哪灰影消到哪（逐片按同一道锋面换算 wipe） | 0.17–0.222 |
| B | `Sliver`（MIX 阻尼正弦） | 收尾：一小段低亮声纹 | 0.222–0.292 |
| C `touch_key_shadowless_echo_vfx` | `Flight/Orb` + `Flight/Trail`（复用 `oscillation_echo_orb` / `_trail`） | **一颗**蓝球沿浅弧回弦，朝上弓以避开意图条 | 0–0.26 |
| C | `Absorb/Ring`（本体 `whiteRing.png`，约 37px） | 收束环接 `NLingeredOrbitVfx` 的聚集 | 0.245–0.375 |

**定尺**：B 按目标命中框缩放（设计基准 320×300、键组 240×128），宽度夹在目标宽的 78% 且不超过 280px；
命中框窄于 140px 时省掉两枚短键，只留三枚长键。亮芯与抹键线按世界尺寸重算，避免小体型把亮芯缩成一条缝。

**素材来源**：三支新 shader 随仓库入库——`touch_key_slice`（MIX 底形/键面 + 抹除）、`touch_key_core`（ADD 窄亮芯 /
短亮边 / 抹键线，同一支靠旋转改朝向）、`touch_key_echo_sliver`（MIX 声纹）。C 直接复用核心既有的回波球与拖尾 shader，
收束环引用本体 `res://BangDreamInSpire/images/vfx/whiteRing.png`（BODY），施法幕触点的柔光引用本体
`res://images/vfx/dot.png`（BODY，与震荡的接触热核同一张）。不新增 PNG、无 Polaris 导出。

**已知限制**：

- 「前一张的灰影 / 回弦在 80ms 内降亮收掉」没有做成显式机制：两幕各自计时，重叠时靠 0.30s / 0.38s 的自然收尾兜住
  （与震荡、激荡同档）。真实战斗里连续出牌的重叠尚未实测。
- `FastMode = Instant` 下等待被跳过，A 的压键可能与命中同帧，B / C 会更密。
- 实战原速观感（角色、敌人、背景、UI 同时在场）未验收；当前只有单场景与合成舞台录像。

### 12.6 能力常驻特效：遗忘形态（月相）

「遗忘形态」（3 费 Power、`PowerStackType.Single`）的常驻件：一轮月相停在肩后，最多三枚牌影沿有纵深的
椭圆轨道绕月；每次**主动**打出 Attack 且成功从曲库消耗一张牌时，一枚牌影入月、月相圆满，直到该牌
`AfterCardPlayed` 才落回真实余量。观感与状态语义见 [oblivion-form-vfx-design.md](oblivion-form-vfx-design.md)。

| 项 | 事实 | 出处 |
|---|---|---|
| 触发（常驻） | `AfterApplied` → `ResolveMoonVfx()`：节点挂成生物 `Visuals` **之前**的兄弟位（与 `NLingeredOrbitVfx` 同法）。父级变换保证月轮跟着角色走、整组在角色之后，且不需逐帧追位置 | `ItsCrychic/Scripts/Power/Buff/OblivionFormPower.cs` |
| 触发（吞牌） | `BeforeCardPlayed` 的**成功分支**（`CardCmd.Exhaust` 之后）→ `PlayConsume()`；`AfterCardPlayed` → `SettleAfterPlay()` | 同上 |
| 刷新 / 移除 | `AfterPowerAmountChanged`（只认 `power == this`）→ 月缘轻亮：`Single` 叠加不会重跑 `AfterApplied`；`AfterRemoved` → `Dismiss()` 0.30s 退成朔月后回收 | 同上 |
| 余量来源 | Power 注入 `Func<int>` 读 `BangDreamConst.ExtraDraw.GetPile(player).Cards.Count`，常驻每帧读一次，所以加牌/减牌不需要额外事件 | `ReadExtraDrawCount` |
| 基类 | `Node2D`：常驻件不参与结算，也不在 `ModifyDamageMultiplicative` 里创建或驱动节点 | 按 §2 判定 |
| 绘制 | 无贴图：月轮 / 牌影 / 地面反光各一支 `canvas_item` shader，逐帧只写 **instance uniform**（不碰共享材质） | 设计书 §10；实现见下 |
| 预览 | `_Ready` 只在「未被 Power 注入」时自播演示（F6 或舞台场景）；游戏内由 Power 驱动 | `OblivionFormMoonVfx.BeginPreview` |

**月相 = 曲库余量的压缩读法**：`N = 0/1/2/≥3` → 照亮比例 `0/0.25/0.5/0.75`、显示牌影 `0/1/2/3` 枚；
成功吞牌期间统一按满月显示，`AfterCardPlayed` 之后才落相，因此「最后一张曲库牌被消耗」也拿到完整满月反馈。
月面终止线取椭圆半轴 `a = R(1-2p)`（这样被照亮的面积恰好等于比例 `p`），由 shader 逐像素求 `litMask`，
不靠遮罩贴图缩放。

**纵深靠四件事一起成立**：轨道是 3D 圆在屏幕上的投影（长半轴 `2.571R`、倾角 −14°、短/长半轴比 `0.356`，
即轨道面倾角约 69°）；深度取 `sin(角度)`，牌影按深度连续改变缩放 0.71→1.12、透明度 0.22→0.66、
侧面横向压窄到 0.66、色相 navy→冷青。遮挡则靠**绘制顺序**：月后牌影 → 不透明暗盘 → 月前牌影——
被月盘盖住就是真的盖住，不需要 SubViewport。吞牌进度过 0.52 后同理改画在月盘之前，读成「被吞掉」而不是淡出。

**亮面朝外**：月轮落在肩后偏左，亮面若朝右（靠身体一侧），残月/弦月的亮部会被角色本体盖掉、月相读不出来；
亮面朝外后 `N = 1/2` 也一眼可读。卡图的紫红只出现在月缘与分瓣接缝，冷青负责月面，祥子蓝 `#7799CC` 负责牌影归属。

**层结构**（全部是 `ColorRect` + shader，用 `z_index` 排序；几何以月轮半径 R 为单位，R = `0.117 × Bounds.h`）

| z | 节点 | 画什么 | 作用 |
|---|---|---|---|
| -3 | `FloorGlow` | `oblivion_form_floor_glow`：扁椭圆径向衰减 | 满月时脚下那一圈极淡冷色反光 |
| -1 / +1 | `Card0..2`、`Swallow` | `oblivion_form_moon_card`：小圆角 + 一处斜切的卡形 SDF、牌框、立绘窗、题签条、冷光外晕 | 逐帧在「月后 / 月前」之间切换 `z_index`，这就是纵深遮挡本身 |
| 0 | `Moon` | `oblivion_form_moon`：月面质感、终止线、分瓣接缝、月缘、日冕 / 宽辉光 / 楔形光束 / 满月拉丝、三重薄月缘 | 常驻主体；盘内 alpha = 1，因此天然盖住月后牌影 |

**月面质感**（`oblivion_form_moon` 的核心）：两层低频 FBM 当「月海」、中频 FBM 阈值当环形山（暗坑 + 亮边），
叠加球面边缘压暗与最外侧一道内亮边；`face_glow` 驱动呼吸与满月峰值，`seam_glow` 驱动分瓣接缝与终止线暖光，
`burst` 驱动三重薄月缘与贴边辉光，`contact`/`contact_dir` 驱动吞牌接触线。全部是 `instance uniform`：
同一份材质被四个节点共用也不会互相串值，编辑器里也不会把场景标记为已修改。

**牌影的纵深**由节点变换承担（位置 / 旋转 / `Scale` / `Modulate`），质感由 `front`（0 月后 → 1 月前）承担：
填充对比、描边亮度、外晕宽度都随它变化；吞牌时收窄就是把 `Scale.x` 压到 0.07。

**牌面必须读成「牌」**：小尺寸下靠三件事——外轮廓往里 3 px 的**牌框**（比立绘窗实、比外晕沉）、
牌框内上方的**立绘窗**（半透明，能透出后面的月亮）、底部那条**题签条**。只画一块玻璃板会读成手机/面板。
另外两层是通用要求：外侧一圈**暗墨**（落在亮月面上仍保住轮廓）与朝向月亮的**边缘受光**
（`light_dir` 由脚本把「牌→月」方向换算到卡片局部空间，边缘亮度跟光源走）。

**月光要分得出层次**：贴着月缘的日冕（让轮廓在发光，而不是被描边）→ 双色宽辉光（近冷青、远偏触发浅紫）→
楔形光束（外宽内窄、长度取哈希、少数几束更长、缓慢起伏但不旋转）→ 只在满月峰值出现的横向拉丝。
光束全部乘一条画布边缘淡出，否则方形画布的边界会在背景上露出一条硬直边。

**尺寸口径**：以生物 `Hitbox`（= 皮肤场景 `Bounds`）等比推导，月轮半径 `0.117 × Bounds.h`（祥子 300 → 35 px，
即设计书的 70 px 直径）；月心横向取 `0.13 × Bounds.w`，纵向不按高度比例，而是比命中框上缘再高
`0.37 × 半径`（与 `NCreature.GetTopOfHitbox()` 同一口径，月面下缘约压在头顶线上）。`Bounds` 由各皮肤按自身轮廓手摆，高度百分比会把
体型不同的角色推到躯干里，而这张牌可能经游戏事件落到任何角色身上，所以统一以「头顶上缘」定位。
不写死像素：换皮肤、换镜头缩放时整组跟着角色一起缩放。落地坐标参考（16:9、常规遭遇战、单人）：
玩家 `NCreature ≈ (480, 740)`，祥子月心约在屏幕 `(382, 447)`。

## 13. 角色视觉动画时间线（`visuals_anim`）

### 13.1 分工

| 机制 | 解决什么 | 单位 | 串行粒度 |
|---|---|---|---|
| `async_damage` | 有动画的**伤害**不卡手 | 一次命中（动画 + 伤害） | 同一批内并行（音符各飞各的） |
| `visuals_anim` | 有**位移**的表现不卡手 | 一段编排（多步） | 按生物串行 |

两者通过 `VisualsAnimCmd.Callback` 组合：演出推进到某个位置时发射一次异步伤害。

**为什么演出必须脱手**：动作队列被占住时，`NPlayerHand` 会对**所有玩家**执行 `AnimDisable`
（手牌下移、变暗、禁用手柄导航），因为 `ActionQueueSet.AreAnyPlayerDrivenActionsBeingExecuted`
查的是全部队列。所以「把演出做成一串阻塞的 action」等于「演出期间全场不能出牌」——正是要消灭的问题。

**为什么按生物串行**：同一时刻只有一个身体，两段演出叠加会抢同一个视觉代理。
代价是连打两张演出牌时第二张整条时间线排在后面，与 STS1 `AbstractRenderer.effectList` 一致。

### 13.2 视觉代理：隐藏原体 + 克隆

演出期间把 `NCreature.Visuals` 设为不可见，用 `Creature.CreateVisuals()` 克隆一份挂在同一个
`NCreature` 下，由时间线自由驱动。要点：

- `Hitbox` / `HealthBar` / `Intents` / `SelectionReticle` 都是 `NCreature` 的**直接子节点**，
  不是 `NCreatureVisuals` 的后代 → 隐藏 `Visuals` 不影响选中、血条、意图；**不要隐藏整个 `NCreature`**，否则命中框收不到鼠标拾取。
- 血条留在布局坐标上（STS1 的 `AbstractRenderer` 偏移也只作用于精灵，血条本来就不跟着走）。
- 不用直接改 `Visuals.Position`：那个槽位被本体 `AnimShake` 占用。
- `CreateVisuals()` 是本体既有原语（`NGameOverScreen` / `NFakeMerchant` / `NUnlockCharacterScreen` 都在用），每次都是独立骨架实例。
- 克隆按生物缓存复用，演出时显示、结束时隐藏，战斗结束统一释放。

**节点结构**：`NCreature → Holder(Node2D) → Clone(NCreatureVisuals) → Mirror(Node)`。
位移写 `Holder.Position`，抖动与其它姿态写 `Clone` 的局部变换，二者互不覆盖。
载体加入后 `MoveChildSafely(holder, 0)` 前置——与原体 `Visuals` 一样排在最前面，
否则克隆会盖在后加的血条 / 意图图标之上。

**骨架动画必须跟随本体**。本体的 `CreatureAnimator` 绑定在 `NCreature.Visuals` 的骨架上
（`NCreature._spineAnimator`），`SetAnimationTrigger` 只转发给它；克隆是独立骨架实例，不会自动同步。
`VisualsAnimMirror` 在演出期间逐帧读本体的当前动画名、循环标记与轨道时间，镜像到克隆：

```csharp
using var sourceTrack = sourceAnim.GetCurrentTrack();
if (name != _lastAnimation) cloneAnim.SetAnimation(name, sourceTrack.IsLoop());
using var cloneTrack = cloneAnim.GetCurrentTrack();
cloneTrack?.SetTrackTime(sourceTrack.GetTrackTime());
```

这样攻击 / 施法 / 受击 / 死亡 / 待机全部自然同步，**不需要在克隆上再建一套状态机**
（那样既要复刻 `GenerateAnimator` 的状态图，又会因 `AnimState.MarkHasLooped` 之类的可变状态与本体互相干扰）。

受击抖动同理：`AnimShake` 写的是隐藏中原体的 `Visuals.Position`，`VisualsAnimShakeForwardPatch`
把它转发到克隆的局部位置，并复刻本体的守卫（正在抖动或正在播 `hurt` 时不重开）。

**命中特效的落点**由 `VisualsAnimVfxSpawnPositionPatch` 接管 `NCreature.VfxSpawnPosition` getter，
演出期间重定向到代理。本体几十个 VFX 类与模组侧都读这一个属性，所以只补这一处即可全部跟随。
这是 STS1 `EnhanceCreatureRenderPatch.Info.renderer` 那层间接的同构移植。

### 13.3 步骤与语义

`VisualsAnimCmd` 提供：`Move`（相对基准位置缓动）、`Teleport`、`Wait`、`Face`、`Spin`、`Reset`、`Callback`。
所有位移都相对 `VisualsAnimProxy.Home`（原体视觉的基准位置）表达，因此同一套编排在不同站位与分辨率下都成立。

- **`Teleport` 支持落位停留**：`Teleport(offset, holdSeconds = 0)`，对应 STS1 `TpProcess(x, y, duration)`
  的语义——到位是瞬时的，duration 是**到位之后的停留**，不是一段过渡。停留属于纯表现节奏，
  无渲染环境下不等待。
- **`Face` 与 `Spin` 不是一回事**。`Face` 是左右镜像（`Scale.X` 取符号）；`Spin` 是绕纵轴自转
  （`Scale.X = |base| × cos(弧度)`，90° 时侧面收窄为 0、越过 180° 后成背面镜像）。
  STS1 的 `FlipProcess(1, 0.1f)` 走的是 `renderer.rotateY(0→360°)`，对应的是 **`Spin` 而不是 `Face`**
  ——移植时最容易把这两个搞混。

- **主线程**：时间线全程在主线程推进（tween 信号、节点操作都在主线程）。`TweenAwaiter` 刻意不使用
  `RunContinuationsAsynchronously`，并在取消与节点退出时强制完成——`Tween.Kill()` **不会**发 `Finished`，
  直接 await 原始信号会永久挂起并卡死整条演出。
- **瞬间模式**：`FastModeType.Instant` 下视觉步骤直接落到终态，与 `Cmd.Wait` 的跳过行为一致。
- **无渲染环境**：`CreateVisuals()` 返回 null → 视觉步骤自行跳过，**`Callback` 照常执行**，
  保证 headless / 测试下玩法不缺。
- **`Move` 不是同步点**：里程碑要等真实表现时用 `Callback` 承载逻辑，不要用 `Cmd.Wait` 估算。

### 13.4 已知边界

- **回合结束时在跑的演出**（已处理）：`Callback` 里的请求走玩家驱动动作，玩家在演出中途结束回合时
  该请求会被 `StartCancellingAllPlayerDrivenCombatActions` 取消。现在 **含 `Callback` 的演出**
  在提交时会自动向 `CombatResolutionBarrier` 租一个租赁（同一战斗 key，额外一个 lease），
  时间线结束（含取消）时释放，因此回合结束会等这类演出跑完再推进。
  纯视觉演出不租，避免无谓拖住回合结束。实现见 `VisualsAnimCmd.AcquireResolutionLease`；
  该依赖使 `visuals_anim` 声明了 `Dependencies = ["async_damage"]`。
  **仍存的边界**：租赁只保证「回合结束会等」，不保证演出本身不被打断 ——
  战斗直接结束（`ResetCombat`）时演出仍会被取消。
- **`Home` 在创建时捕获**：战斗中途若布局重排（换位、召唤），基准位置会过期。
- **非骨架生物不镜像动画**：`VisualsAnimMirror` 只在 `NCreature.HasSpineAnimation` 与克隆同为真时创建。
  非 Spine（Live2D 等）的克隆只是一个静止画面，需要另行按 `Body` 实际类型驱动。
- **皮肤与恐惧症模式的体型**：克隆创建时补调 `NCreatureVisuals.SetUpSkin(Monster)`（与原体 `NCreature._Ready` 同序），
  有皮肤的怪物（拜尔丁的发色、多眼生物的瞳孔皮肤等）在演出中不会跳回默认皮肤；**玩家角色不受影响**
  （玩家的皮肤走 `GenerateAnimator`，本来就不经过 `SetUpSkin`）。
  **仍存的边界**：恐惧症模式的体型/皮肤切换（`NCreatureVisuals.UpdatePhobiaMode`）**没有复现**——
  骨架镜像只驱动 `SpineBody`（`_body`），切到 `%PhobiaModeVisuals` 后会停在 setup pose；
  加上克隆按生物缓存复用，创建之后再改该选项也不会同步。开启这一辅助选项的玩家，演出中的克隆显示普通体型。
- **拿不到异步伤害批次句柄**：演出无法「等这批命中再推进下一段」，见 §7.6。
