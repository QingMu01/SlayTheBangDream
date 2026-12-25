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
| 歌单冻结 | 小睦受到致命伤时，`AfterPreventingDeath` 切换到墨缇丝，调用 `PerformManager.SetPlaylistFrozen(true)`。整个傀儡形态都禁止演奏，包括已解除提线的分组。槽位演奏、即兴演奏和等待入场结束的演奏在结算前检查冻结状态。 |
| 和弦激活 | `MutsumiSpecialRules.AfterCardPlayed` 读取卡上的和弦，通过 `RequestChordPerform` 在冻结期间调用 `PuppeteerFormManager.ActivateGroups`。多和弦同时解开对应组，重复和弦只计一次。指定槽位和单牌的演奏请求分别按槽位和卡牌所属分组激活。 |
| 复活 | 生命 = `min(HostMaxHp, PerformManager.Capacity × 2)`（默认四组各 1 → 8）；切回本体、解冻、清空激活位，播 `PuppetSwitchOutTrigger`。 |
| 形态动作 | 不换场景、不换皮肤：`IPuppeteerCharacter` 给出 `PuppetSwitchInTrigger` / `PuppetSwitchOutTrigger` / `PuppetIdleTrigger` / `PuppetDieTrigger`，角色在自己的 `GenerateAnimator` 里注册（睦为 Spine 的 `Doll_Switchin` / `Doll_SwitchOut` / `Doll_Idle` / `Doll_Die`）。`Doll_Die` 的 `AddAnyState("Dead", ...)` 带条件 `IsPuppetForm(creature)`，因此只在傀儡形态阵亡时生效，条件失败落回通用死亡动作。 |
| 提线 | `ItsCrychic.RegisterPerformAreaVisuals` 为战斗和内容 Studio 注册同一套表现。`NPerformArea.SetFrozen(true)` 让所有歌单持续保持暗色，`MutsumiPlaylistFreezeVfx` 用 0.32 秒从上方垂下两根渐隐细线，线头靠近时槽位倾斜。每组独立悬挂，静止后停止逐帧更新。 |
| 解线 | `NPerformArea.SetActivatedGroups` 让新激活的组回正并移除提线，暗色持续到整个傀儡形态解除冻结。该组的两根线从原挂点松脱，等待时间、收线时长和左右线节奏在视觉层轻微随机化。`MutsumiGroupActivationVfx` 在 0.36 秒内沿本组顶边扫过和弦色高光。最后一组的收线与小睦回场同时播放。提线和高光均由 Godot 在歌单节点内绘制，颜色取自 `PerformChordColors` 和脚本中的银紫色线材。 |
| 调试 | `puppet state` / `puppet kill` / `puppet activate CDFG` / `puppet freeze` / `puppet unfreeze`（`PuppeteerConsoleCmd`）。 |

## 11. 破绽 / 弱点击破

`break` 机制全局启用（不绑角色）：破绽可施加给任意单位，任何角色/敌人都能用。

| 项 | 约定 |
|---|---|
| 层数与状态 | `WeaknessBreakPower` 上限 `BreakConst.MaxStacks` = 4（`TryModifyPowerAmountReceived` 截断 + `AfterApplied` 兜底）；满 4 层时由 `BreakCmd` 施加 `WeakPointBreakPower`（1 回合，目标一侧 `AfterSideTurnEnd` 递减，归零移除并清空破绽）。处于弱点击破时 `BreakCmd.CanDiscover` 短路，不能再被发现破绽。 |
| 唯一入口 | **必须走 `BreakCmd.Discover(ctx, target, amount, source)`**：层数截断、满层进状态、Hook 广播、VFX 刷新都在里面。`source` 传卡牌才能让这次发现计入该牌的「击破」命中集合。 |
| 广播 | `IWeaknessBreakHookListener`（`Scripts/Interfaces/GameHook/`）三个点：发现、进入弱点击破、击破触发；派发在 `BangDreamHook`，不 push `LastInvolvedModel`（与 `OnCardTriggeredPerform` 同款）。 |
| 击破触发 | 卡牌实现 `IWeaknessBreakCard`（`HasBreakEffect` + `OnWeakPointBreak(ctx, play, target)`）。`BreakRules` 在 `BeforeCardPlayed` 压帧（先记 `CardPlay.Target`），出牌中按 `cardSource` 从 `AfterDamageReceived` / `AfterPowerAmountChanged` 补记命中目标（覆盖随机 / AOE / 非伤害；给自己上的增益不算），`AfterCardPlayedLate` 出栈逐个触发——此时「发现破绽 → 满层 → 弱点击破」已结算完，因此同张牌可以「先发现凑满、再触发击破」。同一张牌对同一目标只触发一次，不同目标各一次。**触发语义写死为「本牌命中的目标此刻仍处于弱点击破」，不是「本牌造成了这次击破」**：队友或前一张牌刚打出的弱点击破同样算，后续命中该目标的牌继续触发「击破：」——这是有意设计（决策 B-08），不要按击破来源过滤。 |
| 视觉 | 不占 Power 图标（`IsVisibleInternal = false`）：常驻 `NWeaknessBreakVfx` 挂在 `NCreature` 上，条带在命中框上缘之上 6px。1–3 层是冷白菱形层数点（半径 9px、间距 30px）加每层一条从破绽点爬进身体的裂纹——新叠层时 0.12s 生长出来，叠到 3 层交汇时提亮；满 4 层换成本体放射尖刺 + 碎裂图 + 4 枚红菱形，碎裂图经 0.12s 过渡落进 0.18–0.42 的呼吸保持（入场末帧不能直接跳到保持值），红菱形依次心跳，裂纹网压在层数点之下画。三张贴图（本地 `weakness_break_cracks.png`、本体 `vfx_rock_shatter_shine_01.png` 与 `common_outward_streaks.png`）进战斗预载集。Hover 时 `NHoverTipSet.CreateAndShow` 弹能力同款 tips，移除后淡出。施加能力用 `silent: true`，避免无图标却有受击抖动。 |
| 调试 | `break 2` / `break 4` / `break self 3` / `break clear`（`BreakConsoleCmd`）。 |

## 12. 演奏区槽位与特效接入契约

本节是演奏区槽位几何与演奏特效的接入契约，以及现有实现的索引。槽位不是方形卡槽，而是斜切平行四边形播放列表行。

| 项 | 契约 | 出处 |
|---|---|---|
| 单行尺寸 | `NPerformItem.LocalSize` 高 50、最小宽 160（`MinimumItemWidth = 160`，宽度随卡名自适应）；`NPerformArea.ItemScale` 默认 0.7，实渲染约 112×35 | `BangDreamInSpire/BangDreamInSpire/scenes/perform_item.tscn`、`NPerformItem.UpdateAdaptiveWidth`、`NPerformArea.ItemScale` |
| 斜切 | `parallelogram_clip.gdshader` 与 `PerformRowShape.SlantSlope` 同为 `slant_slope = 0.3`，顶/底边水平偏移 `0.3 × 行高`；右列 `Scale.x = -ItemScale` 镜像，标题反向翻转保持正读 | `BangDreamInSpire/BangDreamInSpire/shaders/parallelogram_clip.gdshader`、`NPerformItem.ApplyLayoutScale` |
| 槽位原点 | 原点在靠近角色一侧的中点：左列右中点、右列镜像后左中点；`NPerformItem.GetSlotGlobalCenter()` 返回卡面中心 | `BangDreamInSpire/Scripts/Nodes/SubNode/NPerformItem.cs`、`NPerformArea.TryGetGroupRows` |
| 分组与列 | `IPerformScheme` 用 `PerformSlotCorner` 定锚：C=TopLeft、D=BottomLeft、F=TopRight、G=BottomRight，左右各成列、右列镜像；左右锚点距命中框 `SlotHitboxGap = 10px` | `ItsCrychic/Scripts/Character/PerformSchemes/MutsumiPerformScheme.cs`、`NPerformArea.GetItemPosition` |
| 行距与定锚 | 同组相邻行按 `ItemSpacing(70) × ItemScale`（默认约 49px）叠放，首行中心距命中框顶/底 `ItemHeight/2 = 32px`；演奏区整体由 `PerformAreaPlacement` 放在 `LeftOfHitbox`（默认，`VfxSpawnPosition` 左侧加 `Hitbox.Size.X / 2 + HorizontalMargin`）或 `HitboxCenter` | `BangDreamInSpire/Scripts/Nodes/NPerformArea.Layout.cs`、`BangDreamInSpire/Scripts/Nodes/PerformAreaMechanic.cs` |
| 行坐标获取 | `NPerformArea.TryGetGroupRows(descriptor, out rows, out mirrored)` 是分组行坐标入口：返回每行 `Rect`（`LocalSize` 经实际缩放、按镜像定延展方向）与 `HangTilt`，右列由 `IsMirroredCorner` 定镜像 | `BangDreamInSpire/Scripts/Nodes/NPerformArea.Freeze.cs` |
| 提线挂点 | 每组按画面高度取最上行，线头挂在斜切顶边（内缩 9px）；净空不足时改挂首行两侧，同组相邻行只在重合宽度内露短线；已解开的相邻组仍参与净空计算，`PerformRowShape` 提供斜切顶边与角点 | `ItsCrychic/Scripts/Nodes/VFX/MutsumiPlaylistFreezeVfx.cs`、`ItsCrychic/Scripts/Utils/PerformRowShape.cs` |
| 命中框锚点 | 槽位与命中框关系由方案控制：左/右列按 `GetHitboxLeftX() - SlotHitboxGap` / `GetHitboxRightX() + SlotHitboxGap` 摆位，未镜像以右缘、镜像以左缘贴锚点 | `NPerformArea.GetItemPosition` |

### 12.1 演奏反馈接入契约（元素之印 / Symbol 系列）

触发点唯一：`PerformManager.PerformCard` → `PlayPerformFlashVfx` → `NPerformArea.PlayFlashVfx(card)`（即兴牌入场后走同一条路）。槽位特效在解算槽位几何之后由 `TryPlaySlotVfx` 解析，未命中才回落通用扫光。

| 项 | 契约 | 出处 |
|---|---|---|
| 声明 | 卡牌实现 `IPerformSlotVfxCard.PerformSlotVfxKey`，只返回登记键 | `BangDreamInSpire/Scripts/Interfaces/CardAugment/IPerformSlotVfxCard.cs` |
| 登记与解析 | `PerformSlotVfxRegistry.Register(key, scenePath, preload = true)`：键全局唯一（重复登记抛 `InvalidOperationException` 并带出占用路径），建议 `模组.用途`；默认按 `perform_slot_vfx_{key}` 加入战斗预载；`TryResolve` 对空键/未登记返回 false | `BangDreamInSpire/Scripts/Utils/Infos/PerformSlotVfxRegistry.cs` |
| 场景契约 | 场景根实现 `IPerformSlotVfx.ConfigureSlot(Vector2 slotSize, Transform2D slotTransform)`；继承 `PerformSealVfx` 即自动满足 | `BangDreamInSpire/Scripts/Interfaces/Mechanics/IPerformSlotVfx.cs`、`ItsCrychic/Scripts/Nodes/VFX/PerformSealVfx.cs` |
| 尺寸与变换 | 入树前注入未缩放槽位尺寸与相对演奏区变换；`PerformSealVfx` 按 `slotSize / (160×50)` 铺开几何且不缩放笔粗，并把节点 `Transform` 直接设为注入变换，因此变换必须自带槽位位移；预览态保留作者摆放。`LifeTime = 0.56s`（上限 0.6s） | 同左 |
| 回落 | 键空/未登记、场景文件缺失 → 静默回落 `BangDreamInSpire/BangDreamInSpire/scenes/vfx/perform_flash_vfx.tscn`；根节点不实现 `IPerformSlotVfx` → 打 Warn 后回落；回落同样调用 `ConfigureSlot` | `BangDreamInSpire/Scripts/Nodes/NPerformArea.cs` 的 `TryPlaySlotVfx` / `PlayFlashVfx` |
| 五元素键 | `PerformSlotVfxKeys`：`symbol.fire` / `symbol.wind` / `symbol.water` / `symbol.earth` / `symbol.stars`；内容模组 `ItsCrychic/ItsCrychic.cs` 的 `Initialize()` 为每键同时登记槽位与身印场景，默认预载 | `ItsCrychic/Scripts/Utils/PerformSlotVfxKeys.cs`、`ItsCrychic/ItsCrychic.cs` |
| 素材 | BODY：`res://images/vfx/dot.png`、`res://images/vfx/light.png`、`res://images/vfx/globby_spark.png`、`res://images/vfx/fire/flame_paricle_tex.png`、`res://images/vfx/fire/cinder_particle.png`、`res://images/vfx/fire/fire_base_pointy.png`、`res://images/vfx/shared_use/blur_diamond_vfx.png`、`res://images/packed/vfx/generic/sparkle_2.png`；LOCAL：`ItsCrychic/ItsCrychic/images/vfx/star_322.png`（`uid://j3vv37w6ctqs`） | 五套印框场景 |

| 卡 | 元素 | 键 | 槽位场景 | 身印场景 |
|---|---|---|---|---|
| Symbol I | 火 | `symbol.fire` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_seal_fire_vfx.tscn` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_body_fire_vfx.tscn` |
| Symbol II | 风 | `symbol.wind` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_seal_wind_vfx.tscn` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_body_wind_vfx.tscn` |
| Symbol III | 水 | `symbol.water` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_seal_water_vfx.tscn` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_body_water_vfx.tscn` |
| Symbol IV | 自然/土 | `symbol.earth` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_seal_earth_vfx.tscn` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_body_earth_vfx.tscn` |
| Ether | 群星 | `symbol.stars` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_seal_stars_vfx.tscn` | `ItsCrychic/ItsCrychic/scenes/vfx/perform_body_stars_vfx.tscn` |

新增槽位反馈不改核心演奏流程：

1. 场景根挂 `PerformSealVfx` 复用统一时间线，或自写实现 `IPerformSlotVfx` 的 `Node2D`。
2. 内容模组 `Initialize()` 调 `PerformSlotVfxRegistry.Register(key, "res://.../xxx.tscn")` 登记并默认预载，同键登记身印场景。
3. 卡牌实现 `IPerformSlotVfxCard` 返回该键；键全局唯一，建议 `模组.用途`。

### 12.2 演奏身印接入契约（落在演奏者身上）

| 项 | 契约 | 出处 |
|---|---|---|
| 触发 | 与槽位印框同一触发点；`NPerformArea.PlayFlashVfx` 在解算槽位几何之前调用 `PerformBodyVfxRegistry.TryPlay(card)`（身印不依赖槽位布局），`PerformManager` 不直接引用 Nodes 层 | `BangDreamInSpire/Scripts/Nodes/NPerformArea.cs` |
| 元素键 | 复用 `IPerformSlotVfxCard.PerformSlotVfxKey`，一个键同时驱动槽位与身印，牌上不重复声明 | `BangDreamInSpire/Scripts/Utils/Infos/PerformBodyVfxRegistry.cs` |
| 登记与预载 | `PerformBodyVfxRegistry.Register(key, scenePath, preload = true)` 由内容模组 `Initialize()` 登记，键全局唯一；默认按 `perform_body_vfx_{key}` 加入战斗预载 | 同左、`ItsCrychic/ItsCrychic.cs` |
| 锚点与定尺 | 取 `NCreature.Hitbox` 世界矩形：`ConfigureBody(center, size)` 注入中心 `Hitbox.GlobalPosition + Hitbox.Size / 2` 与世界尺寸；设计基准 **320×300**（`DesignBodySize`），按尺寸比例缩放。节点挂 `NCombatRoom.CombatVfxContainer`（本体容器 `ZIndex = -9`，位于角色之上） | `ItsCrychic/Scripts/Nodes/VFX/PerformBodyVfx.cs`、`PerformBodyVfxRegistry.TryPlay` |
| 场景契约 | 根节点实现 `IPerformBodyVfx.ConfigureBody(center, size)`；脚本 `ItsCrychic/Scripts/Nodes/VFX/PerformBodyVfx.cs`，五套身印场景同 12.1 表，`LifeTime = 0.56s`（上限 0.6s） | 同左 |
| 新元素接入 | 内容模组为同一键同时登记槽位场景与身印场景；卡牌仍只实现 `IPerformSlotVfxCard` 声明一次键 | 同左 |
| 缺失语义 | 编辑器态、卡不实现接口、键未登记、战斗房间/角色节点不可用、hitbox 尺寸 ≤0、场景缺失 → 静默跳过，不影响演奏结算；根节点不实现 `IPerformBodyVfx` → Warn 后跳过 | `PerformBodyVfxRegistry.TryPlay` |

### 12.3 卡牌专属特效：震荡

| 项 | 契约 / 索引 |
|---|---|
| 触发入口 | `ItsCrychic/Scripts/Cards/Saki/Attack/Oscillation.cs` 的 `OnPlay`：`WithAttackerFx` 建 `OscillationWaveVfx`，`WithWaitBeforeHit` 等飞行，`WithHitVfxNode` 每目标建 `OscillationHitVfx`；`RegisterArchaicToothTranscendence` 关联先古牌 `Surge` |
| 场景 / 脚本 | `ItsCrychic/ItsCrychic/scenes/vfx/oscillation_wave_vfx.tscn` ↔ `ItsCrychic/Scripts/Nodes/VFX/OscillationWaveVfx.cs`；`ItsCrychic/ItsCrychic/scenes/vfx/oscillation_hit_vfx.tscn` ↔ `ItsCrychic/Scripts/Nodes/VFX/OscillationHitVfx.cs`；共用 `ItsCrychic/Scripts/Nodes/VFX/SoundWaveChord.cs`、`ItsCrychic/Scripts/Nodes/VFX/SoundWaveRibbon.cs`、`ItsCrychic/Scripts/Nodes/VFX/SoundWaveImpact.cs`、`ItsCrychic/Scripts/Nodes/VFX/SoundWaveEcho.cs`；两幕均为 `Node2D` |
| 时序约束 | 击弦点 `SoundWaveChord.AnchorOffset = (114, -36)`；蓄势用 `AttackAnimWait(AttackAnimDelay)`，飞行时长 `FrontTravelSeconds` 与 `WithWaitBeforeHit` 双端共用；`SoundWaveChord.Wait` 区分 Fast/Instant（震荡标准 0.15 + 0.15、快速 0.075 + 0.1275、瞬时两段归零）；各受击目标同拍命中 |
| 余音 | 卡牌在伤害结算后按 `gainPerEnemy × CombatState.HittableEnemies.Count` 走 `SecondaryResourceCmd.Gain`；命中幕按每目标 `gainPerEnemy` 展示回程球（升级后 2 颗），击杀会使入账与球数不同 |
| 失效 / 定尺 | `TestMode` 或角色节点缺失时 `Create` 返回 null；命中幕按 `SoundWaveImpact.Fit(target.Hitbox.Size)` 适配；回程与收束独立于伤害结算。收束环与加色材质见 12.4 共用素材表 |
| 预载 / Studio | `ItsCrychic/ItsCrychic.cs` 登记 `sakiko_oscillation_wave` / `sakiko_oscillation_hit`；复放 `python3 tools/vfx/studio.py preview --project content oscillation`，预设 [oscillation.json](../ItsCrychic/Studio/oscillation.json) |

### 12.4 卡牌专属特效：激荡

| 项 | 契约 / 索引 |
|---|---|
| 触发入口 | `ItsCrychic/Scripts/Cards/Saki/Attack/Surge.cs`：`OnPlay` 快照 `HittableEnemies`，`WithHitCount(hitCount)` 逐击结算；`WithAttackerFx` 每击建 `SurgeWaveVfx`；`BeforeAttackHit` 收窄单目标、应用 `10 × 2^i`（升级 `12 × 2^i`）倍率并建 `SurgeHitVfx`；`AfterAttackHit` 每击入账 3 点余音 |
| 场景 / 脚本 | `ItsCrychic/ItsCrychic/scenes/vfx/surge_wave_vfx.tscn` ↔ `ItsCrychic/Scripts/Nodes/VFX/SurgeWaveVfx.cs`；`ItsCrychic/ItsCrychic/scenes/vfx/surge_hit_vfx.tscn` ↔ `ItsCrychic/Scripts/Nodes/VFX/SurgeHitVfx.cs`；复用 `SoundWaveChord` / `SoundWaveRibbon` / `SoundWaveImpact` / `SoundWaveEcho`；两幕均为 `Node2D` |
| 时序 / 同步约束 | `WithHitVfxNode` 在多目标时会早于 hook 收窄目标、给每个存活敌人建节点，故命中幕只能在 `BeforeAttackHit` 按 `context.Targets` 创建并挂 `target.GetVfxContainer()`；`AfterAttackHit` 的资源入账放在伤害后，避免溢出转换拉长下一击间隔；`SurgeWaveVfx.HitWaitFast/HitWaitStandard` 与 `WithWaitBeforeHit` 共用（标准 0.15/0.12、快速 0.075/0.08、瞬时两段各 0.05） |
| 传播规则 | 首击从琴键 `SoundWaveChord.AnchorOffset` 发出；上一名敌人存活时从上一名命中框宽度的 30%（不超过半程）接力，死亡则退回奏者击发；波前数量按 `2^i`（上限 8），末击尾段 0.21s、其余 0.13s |
| 预载 / Studio | `ItsCrychic/ItsCrychic.cs` 登记 `sakiko_surge_wave` / `sakiko_surge_hit`；复放 `python3 tools/vfx/studio.py preview --project content surge`，预设 [surge.json](../ItsCrychic/Studio/surge.json) |
| 素材 provenance | 见下方共用表 |

| 素材 | 归属 / 路径 / UID | 来源 |
|---|---|---|
| 激荡碎晶 | LOCAL `ItsCrychic/ItsCrychic/images/vfx/oscillation/oscillation_shard.png`，`uid://2412o0k2j8wd` | Polaris `fx_301403_tex_002`（`9d0b74d2-b8d6-4580-a163-79ee596bd38e`，2×2 图集）；SHA-256 `cb03ad66b156a2f668137311529dc9fcc6ac782d1044dc2082a5d16bd72e9143` |
| 两牌收束环 | LOCAL `ItsCrychic/ItsCrychic/images/vfx/whiteRing.png`，`uid://cuaw8f1xw0rsa` | 更早来源未记录；SHA-256 `e1238122d25922a550cbb9a4360e5f09b0f516355eb582fa9e804a9e020fd0ab` |
| 加色材质 | BODY `res://themes/canvas_item_material_additive_shared.tres`，`uid://c4ycqv0gdxvmr` | 本体共享材质 |

### 12.5 卡牌专属特效：触键无影

| 项 | 契约 / 索引 |
|---|---|
| 触发入口 | `ItsCrychic/Scripts/Cards/Saki/Attack/TouchKeyShadowless.cs` 的 `OnPlay` 只通过 `WithHitVfxNode(t => TouchKeyShadowlessHitVfx.Create(t, caster))` 建命中幕；施法幕与独立回弦幕不建节点 |
| 场景 / 脚本 | `ItsCrychic/ItsCrychic/scenes/vfx/touch_key_shadowless_hit_vfx.tscn` ↔ `ItsCrychic/Scripts/Nodes/VFX/TouchKeyShadowlessHitVfx.cs`，`Node2D`，`Life = 0.38s`；朝向取奏者→目标方向 |
| 时序 / 余音 | 命中节点在伤害命令目标结算时创建；卡牌在攻击结算后按 `TotalDamage + OverkillDamage` 走 `SecondaryResourceCmd.Gain`，资源变化不额外播放专属节点；`TestMode` 或目标无节点时 `Create` 返回 null |
| 定尺 | `DesignWidth = 260`、`TargetWidthRatio = 0.74`、`MaxVisibleWidth = 220`；`_bodyFit = clamp(min(hitbox.X × 0.74 / 260, hitbox.Y × 0.72 / 180, 220 / 260), 0.68, 1.10)` |
| 预载 | `ItsCrychic/ItsCrychic.cs` 登记 `sakiko_touch_hit` 与三张本地贴图（`sakiko_touch_strike` 当前未参与播放） |
| 素材 provenance | 两张参与播放的贴图均经 `.agents/skills/vfx-authoring/scripts/check_asset_origin.py` 判定为 LOCAL：`ItsCrychic/ItsCrychic/images/vfx/touch_key_shadowless/fx_eriko1_skill0_tex_051.png`（`uid://boh8co57egl5d`，Polaris `af58f37c-627f-4002-ae3e-90c978788bd6`）、`ItsCrychic/ItsCrychic/images/vfx/touch_key_shadowless/fx_croceair1_tex_106.png`（`uid://ckl3eybiwq72`，Polaris `f3ba1c48-c8ae-430f-88c3-c6b005fb3d10`） |

### 12.6 能力常驻特效：遗忘形态（月相）

| 项 | 契约 / 索引 |
|---|---|
| 触发入口 | `ItsCrychic/Scripts/Power/Buff/OblivionFormPower.cs`：`AfterApplied` → `ResolveMoonVfx()`（绑定 `ReadExtraDrawCount`、`PlayIntro()`）；`BeforeCardPlayed` 仅在主动 Attack 成功从曲库 `CardCmd.Exhaust` 后 `PlayConsume()`；`AfterCardPlayed` → `SettleAfterPlay()`；`AfterPowerAmountChanged`（只认 `power == this`）→ `FlashRim()`；`AfterRemoved` → `Dismiss()` |
| 场景 / 脚本 | `ItsCrychic/ItsCrychic/scenes/vfx/oblivion_form_moon.tscn` ↔ `ItsCrychic/Scripts/Nodes/VFX/OblivionFormMoonVfx.cs`，`Node2D`；无贴图，shader 为 `ItsCrychic/ItsCrychic/shaders/oblivion_form_moon.gdshader`、`ItsCrychic/ItsCrychic/shaders/oblivion_form_moon_card.gdshader`、`ItsCrychic/ItsCrychic/shaders/oblivion_form_floor_glow.gdshader` |
| 挂载 / 生命周期 | `OblivionFormMoonVfx.Create(Creature)` 取 `NCombatRoom.GetCreatureNode` 的 `Visuals` 父节点，插到 `Visuals` 之前兄弟位，继承 `ZAsRelative` / `ZIndex`，随角色变换移动；移除后 0.30s 淡出，期间同父节点存在退场实例时直接复活它，避免同时出现两轮月 |
| 状态语义 | 每帧读注入的 `Func<int>`：曲库 `N = 0/1/2/≥3` 对应 phase `0/0.25/0.5/0.75`、可见牌影 `0/1/2/3`；成功吞牌期间保持满月，直到 `SettleAfterPlay` 才落回真实余量；空库时 `PlayConsume` 不进入满月 |
| 定尺 | 以 `Hitbox`（皮肤 `Bounds`）等比推导：半径 `clamp(0.19 × Hitbox.h, 36, 72)`，月心 `x = Hitbox.x + 0.22 × Hitbox.w`、`y = Hitbox.y - 0.55 × radius`（月面下缘压入头顶 0.45R）；不写死像素 |
| 失效 / 预览 | `TestMode` 或房间/生物节点/`Visuals` 父节点缺失 → 不创建；曲库读取异常按 0 显示并在 0.5s 后重试；`_Ready` 在未被 Power 注入时自播演示（F6 / 舞台），游戏内由 Power 驱动 |
| 预载 / Studio | `ItsCrychic/ItsCrychic.cs` 登记 `sakiko_oblivion_moon`；复放 `python3 tools/vfx/studio.py preview --project content oblivion_form`，预设 [oblivion_form.json](../ItsCrychic/Studio/oblivion_form.json) |
| 素材 provenance | 无贴图；全部为本仓库 LOCAL shader（随仓库入库） |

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
