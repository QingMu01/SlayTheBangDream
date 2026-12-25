# 音乐牌 CardType 与皮肤纹理按角色隔离（ADR）

- 状态：现行决策
- 背景：本体 `CardType` 是封闭枚举，音乐牌需要一个新的运行时类型；皮肤卡框必须按**卡牌来源角色**解析，而不是按当前持有者。

## 核心决策

1. **类型取值**：在内容注册阶段用 RitsuLib 动态枚举分配 `BangDreamConst.MusicCardType = RitsuLibFramework.RegisterDynamicEnumValue<CardType>(ModId, "Music")`。
   值落在 `0x4000_0000+`，与本体/其它模组不冲突，同一 id 跨进程/存档稳定；**代码里不写死任何数值**。
2. **类型铭牌**：`CardTypeExtensions.ToLocString` 是穷举 switch 表达式且**没有 default**，新值会抛 `SwitchExpressionException`。
   必须用 **Prefix** 直接写 `__result` 并 `return false`（Postfix 在原方法抛异常时不会执行）；本地化键为 `gameplay_ui` 表的 `CARD_TYPE.MUSIC`。
3. **卡面纹理**：`FramePath` / `PortraitBorderPath` / `AncientTextBgPath` 三处私有 switch 对新值抛异常。
   默认卡框由 asset profile 提供：`IPerformCard.PerformCardAssets` 给出本体 quest 卡框与 skill 卡图边框，`MusicCardModel.AssetProfile` 将其并入；
   RitsuLib 的 getter Prefix 拿到非空路径后短路原版 switch，canonical 卡同样生效。
4. **类型颜色**：`BangDreamCharacterDetailsPopup.GetTypeColor` 用 `BangDreamConst.IsMusicCardType(type)` 前置判断，
   不能写进 switch 分支（值是运行时分配的，不是编译期常量）。
5. **皮肤只做替换、不参与兜底**：仅当「来源角色 + 皮肤配置 `Ui.MusicCardFrame` + 资源可用」三者都命中时才替换纹理，
   并同步清理框体的 `FrameMaterial` 池染色；否则保留 asset profile 的默认卡框。

## 来源角色解析（唯一权威）

`MusicCardModel.ResolveOriginCharacter(card)` 按以下优先级解析：

1. 显式 `OriginCharacter`（Token 牌可声明，如 `BasicScale` → `TogawaSakiko`）
2. `ModelDb.AllCharacters` 中 `CardPool == card.VisualCardPool` 的角色
3. 同上，`ExtraCardPool == card.VisualCardPool` 的角色（如 `MelodyFragments` 覆写 `VisualCardPool` 自动命中）
4. `null`（不替换，保留 asset profile 默认卡框）

只有 `IsMutable == true` 的音乐牌参与替换；卡牌库、奖励预览等 canonical 卡保持默认卡框。
`MusicCardModel` 的卡池→角色缓存（`ConditionalWeakTable`）**只缓存非空结果**，避免注册顺序未定时的未命中被永久固化。

## 皮肤解析规则

`SkinManager.ResolveSkinForCharacter(origin, runState)`：若 `runState.Players` 中存在 `Character == origin` 的玩家，取该玩家的玩家皮肤
（A 的卡在 B 手中时仍用 A 的配置；持有者只用于取得 `RunState`，不参与选皮肤）；否则回退到该角色 `CharacterSkinList` 中首个已注册的皮肤。

`SkinInfo` 在注册时统一对所有视觉路径槽位做空值归一化（空串视为未配置）与 `ResourceLoader.Exists` 校验：缺失资源置为 `null` 并 `Warn` 一次。
因此运行时与补丁侧（`MusicCardSkinFrames` / `MusicCardFramePatch` / `MusicCardFrameMaterialPatch`）不再重复做 `ResourceLoader.Exists`，
路径非空即视为可用；`TryResolveFramePath` 返回 false 时保留 asset profile 默认卡框。
已知限制：远端玩家皮肤数据尚未同步时回退角色默认皮肤；同角色多人时按 `Players` 顺序取第一个（当前不支持同角色多人）。

## 已知数据缺口

睦的两套皮肤 `MusicCardFrame` 仍指向祥子的 `default_music_bg_sakiko.png`，且睦的美术目录没有音乐背景图；
解析逻辑正确，美术补齐后改 JSON 即可生效。
