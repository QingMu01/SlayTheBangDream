using BangDreamInSpire.Scripts.Utils;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;

namespace BangDreamInSpire.Scripts.Mechanics.ExtraDeck;

internal static class ExtraPileCmd
{
    public static async Task<IEnumerable<CardModel>> FromExtraDeckForRemoval(Player player,
        CardSelectorPrefs prefs)
    {
        var cards = BangDreamConst.ExtraDeck.GetPile(player).Cards
            .Where(card => card.IsRemovable)
            .ToList();
        if (cards.Count == 0)
        {
            return [];
        }

        if (!prefs.RequireManualConfirmation && cards.Count <= prefs.MinSelect)
        {
            return cards;
        }

        return await SelectExtraDeckCards(player, cards, prefs, async (_, localCards, localPrefs) =>
        {
            var screen = NDeckCardSelectScreen.Create(localCards, localPrefs);
            NOverlayStack.Instance!.Push(screen);
            return await screen.CardsSelected();
        });
    }

    public static async Task RemoveFromExtraDeck(CardModel card)
    {
        if (card.Pile?.Type != BangDreamConst.ExtraDeck)
        {
            throw new InvalidOperationException("You cannot remove a card that is not in the extra deck.");
        }

        card.Owner.RunState.CurrentMapPointHistoryEntry?.GetEntry(card.Owner.NetId).CardsRemoved
            .Add(card.ToSerializable());
        await Hook.BeforeCardRemoved(card.Owner.RunState, card);
        card.RemoveFromState();
    }

    /// <summary>升级额外牌组并补记 UpgradedCards；所有额外牌组升级入口统一走这里。</summary>
    public static void UpgradeInExtraDeck(CardModel card, CardPreviewStyle style = CardPreviewStyle.None)
    {
        if (card.Pile?.Type != BangDreamConst.ExtraDeck)
        {
            throw new InvalidOperationException("You cannot upgrade a card that is not in the extra deck.");
        }

        if (card.IsUpgradable)
        {
            card.Owner.RunState.CurrentMapPointHistoryEntry?.GetEntry(card.Owner.NetId).UpgradedCards.Add(card.Id);
        }

        CardCmd.Upgrade(card, style);
    }

    public static async Task<IEnumerable<CardModel>> FromExtraDeckForUpgrade(Player player, CardSelectorPrefs prefs)
    {
        var upgradableCards = BangDreamConst.ExtraDeck.GetPile(player).Cards
            .Where(card => card.IsUpgradable)
            .ToList();
        if (upgradableCards.Count == 0)
            return [];

        IEnumerable<CardModel> selectedCards;
        if (upgradableCards.Count <= prefs.MinSelect && !prefs.RequireManualConfirmation)
        {
            selectedCards = upgradableCards;
        }
        else
        {
            selectedCards = await SelectExtraDeckCards(player, upgradableCards, prefs,
                async (localPlayer, localCards, localPrefs) =>
                    (await NDeckUpgradeSelectScreen
                        .ShowScreen(localCards, localPrefs, localPlayer.RunState)
                        .CardsSelected()).ToList());
        }

        var result = selectedCards.ToList();
        LogChoice(player, result);
        return result;
    }

    private static async Task<IEnumerable<CardModel>> SelectExtraDeckCards(Player player, List<CardModel> candidates,
        CardSelectorPrefs prefs,
        Func<Player, IReadOnlyList<CardModel>, CardSelectorPrefs, Task<IEnumerable<CardModel>>> selectLocalScreen)
    {
        var selector = RunManager.Instance.CardSelectorStack.GetSelector(player);
        if (selector != null)
        {
            return await selector.GetSelectedCards(candidates, prefs.MinSelect, prefs.MaxSelect);
        }

        var choiceId = RunManager.Instance.PlayerChoiceSynchronizer.ReserveChoiceId(player);
        if (ShouldSelectLocalCard(player))
        {
            var localSelector = RunManager.Instance.CardSelectorStack.LocalSelector;
            if (localSelector != null)
            {
                return await localSelector.GetSelectedCards(candidates, prefs.MinSelect, prefs.MaxSelect);
            }

            var selected = await selectLocalScreen(player, candidates, prefs);
            RunManager.Instance.PlayerChoiceSynchronizer.SyncLocalChoice(
                player, choiceId,
                PlayerChoiceResult.FromIndexes(selected.Select(card => candidates.IndexOf(card)).ToList()));
            return selected;
        }

        return (await RunManager.Instance.PlayerChoiceSynchronizer.WaitForRemoteChoice(player, choiceId))
            .AsIndexes()
            // 各端候选集可能不同，越界索引直接丢弃。
            .Where(index => index >= 0 && index < candidates.Count)
            .Select(index => candidates[index])
            .ToList();
    }

    private static bool ShouldSelectLocalCard(Player player)
    {
        return LocalContext.IsMe(player) && RunManager.Instance.NetService.Type != NetGameType.Replay;
    }

    private static void LogChoice(Player player, IEnumerable<CardModel> cards)
    {
        var cardIds = string.Join(",", cards.Select(card => card.Id.Entry));
        BangDreamInSpireCore.Logger.Info($"Player {player.NetId} chose extra deck cards [{cardIds}]");
    }

    /// <summary>从额外抽牌堆抽牌，对照 CardPileCmd.DrawInternal 保持钩子与顺序。
    /// 不执行只服务原版 Draw/Discard 的洗回；AfterPreventingDraw 仅在 modifier 非空时调用。
    /// 战斗状态未就绪时直接返回。0.115.0 本体入口仍固定 PileType.Draw（CardPileCmd.DrawInternal），
    /// 因此必须保留本实现并同步后续抽牌流程变化。</summary>
    public static async Task<IEnumerable<CardModel>> Draw(PlayerChoiceContext choiceContext,
        decimal count,
        Player player,
        bool fromHandDraw = false)
    {
        if (CombatManager.Instance.IsOverOrEnding || player.Creature.CombatState == null)
            return [];
        if (!Hook.ShouldDraw(player.Creature.CombatState, player, fromHandDraw, out var modifier))
        {
            if (modifier != null)
            {
                await Hook.AfterPreventingDraw(player.Creature.CombatState, modifier);
            }

            return [];
        }

        var combatState = player.Creature.CombatState;
        var result = new List<CardModel>();
        var hand = PileType.Hand.GetPile(player);
        var drawPile = BangDreamConst.ExtraDraw.GetPile(player);
        var drawsRequested = count > 0M ? (int)Math.Ceiling(count) : 0;
        if (drawsRequested == 0)
            return result;
        var num = Math.Max(0, CardPile.MaxCardsInHand - hand.Cards.Count);
        if (num == 0)
        {
            CheckIfDrawIsPossibleAndShowThoughtBubbleIfNot(player);
            return result;
        }

        for (var i = 0; i < drawsRequested; ++i)
        {
            if (num <= 0)
                break;
            if (CombatManager.Instance.IsOverOrEnding)
                break;
            if (!CheckIfDrawIsPossibleAndShowThoughtBubbleIfNot(player))
                break;

            var card = drawPile.Cards.FirstOrDefault();
            if (card == null || hand.Cards.Count >= CardPile.MaxCardsInHand)
                break;

            result.Add(card);
            await CardPileCmd.Add(card, hand);
            CombatManager.Instance.History.CardDrawn(combatState, card, fromHandDraw);
            await Hook.AfterCardDrawn(combatState, choiceContext, card, fromHandDraw);
            card.InvokeDrawn();
            NDebugAudioManager.Instance?.Play("card_deal.mp3", 0.25f, PitchVariance.Small);
            num = Math.Max(0, CardPile.MaxCardsInHand - hand.Cards.Count);
        }

        return result;
    }

    private static bool CheckIfDrawIsPossibleAndShowThoughtBubbleIfNot(Player player)
    {
        if (BangDreamConst.ExtraDraw.GetPile(player).Cards.Count == 0)
        {
            ThinkCmd.Play(new LocString("combat_messages", "NO_DRAW"), player.Creature, 2.0);
            return false;
        }

        if (PileType.Hand.GetPile(player).Cards.Count < CardPile.MaxCardsInHand)
            return true;
        ThinkCmd.Play(new LocString("combat_messages", "HAND_FULL"), player.Creature, 2.0);
        return false;
    }
}
