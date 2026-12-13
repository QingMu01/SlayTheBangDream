using BangDreamInSpire.Scripts.Extensions;
using BangDreamInSpire.Scripts.Nodes.VFX;
using BangDreamInSpire.Scripts.Utils;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using STS2RitsuLib.Combat.SecondaryResources;

namespace ItsCrychic.Scripts.Cards.Saki.Attack;

public class TouchKeyShadowless() : AbstractSakikoCard(CustomCost, CustomType, CustomRarity, CustomTarget)
{
    private const int CustomCost = 1;
    private const CardType CustomType = CardType.Attack;
    private const CardRarity CustomRarity = CardRarity.Uncommon;
    private const TargetType CustomTarget = TargetType.AnyEnemy;

    protected override IEnumerable<CardKeyword> CardKeywords =>
    [
        BangDreamConst.Lingered
    ];

    protected override IEnumerable<DynamicVar> CardVars =>
    [
        QuickVar.Damage.Create(7)
    ];

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay play)
    {
        ArgumentNullException.ThrowIfNull(play.Target);

        var target = play.Target;
        var caster = Owner.Creature;
        // 目标可能被这一击打死：命中点必须在伤害结算前缓存，余音回弦不依赖活体节点。
        var hitWorld = TouchKeyShadowlessHitVfx.CaptureHitWorld(target, caster);

        var attackCommand = await DamageCmd.Attack(DynamicVars.Damage.BaseValue)
            .FromCard(this, play)
            .Targeting(target)
            .WithAttackerFx(() =>
                TouchKeyShadowlessCastVfx.Create(caster, target,
                    BangDreamVfxTiming.AttackAnimWait(Owner.Character.AttackAnimDelay)))
            .WithHitVfxNode(t => TouchKeyShadowlessHitVfx.Create(t, caster))
            .Execute(choiceContext);

        var gain = attackCommand.Results.SelectMany(r => r)
            .Sum((Func<DamageResult, int>)(r => r.TotalDamage + r.OverkillDamage));

        // 只回收本次结算出的余音：完全格挡时为 0，不伪造收益。
        if (gain > 0)
            TouchKeyShadowlessEchoVfx.Spawn(hitWorld, caster);

        await SecondaryResourceCmd.Gain(Owner, BangDreamConst.LingeredResource, gain, this);
    }

    protected override void OnUpgrade()
    {
        DynamicVars.Damage.UpgradeValueBy(2m);
    }
}
