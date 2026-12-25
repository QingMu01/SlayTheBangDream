using BangDreamInSpire.Scripts.Character;
using BangDreamInSpire.Scripts.Enums;
using BangDreamInSpire.Scripts.Extensions;
using BangDreamInSpire.Scripts.Interfaces.CharacterAugment;
using ItsCrychic.Scripts.Character.PerformSchemes;
using ItsCrychic.Scripts.Character.CardPools;
using ItsCrychic.Scripts.Character.PotionPools;
using ItsCrychic.Scripts.Character.RelicPools;
using ItsCrychic.Scripts.Utils;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace ItsCrychic.Scripts.Character;

public sealed class TogawaSakiko() : BandMemberModel<SakikoStandardCardPool, SakikoRelicPool, SakikoPotionPool>(
    CrychicMemberEnum.Sakiko.GetMemberColor()), IPerformableCharacter, ILingeredResourceCharacter
{
    public override int StartingHp => 75;
    public override int StartingGold => 99;

    public override CharacterGroup Group => CharacterGroup.Crychic;
    public override string MemberNameRoman => CrychicMemberEnum.Sakiko.GetMemberNameRoman();
    public override string MemberClass => BangDreamClass.Keyboard.GetBandClass();

    public IPerformScheme CreatePerformScheme() => SakikoPerformScheme.Instance;

    public bool AutoGenerateSubsideResource => true;

    public bool ShouldAlwaysShowExtraDeck => true;
    public bool ShouldAlwaysShowExtraPile => true;
    public CardPoolModel ExtraCardPool => ModelDb.CardPool<SakikoMusicalCardPool>();

    public string MerchantCharacterButtonScenePath =>
        "res://ItsCrychic/scenes/merchant/merchant_character_button.tscn";

    public override List<string> CharacterSkinList =>
    [
        "res://ItsCrychic/skins/sakiko/sakiko_default.json",
        "res://ItsCrychic/skins/sakiko/sakiko_melody.json"
    ];

    public override string SelectPoster =>
        "res://ItsCrychic/images/charui/img_sakiko-togawa_2.webp";

    public override string SelectLogo =>
        "res://ItsCrychic/images/charui/sakiko/sakiko_logo.png";

    public override string CustomTrailPath =>
        "res://BangDreamInSpire/scenes/vfx/card_trail.tscn";

    public override string CustomIconPath =>
        "res://ItsCrychic/scenes/char_icon/sakiko_icon.tscn";

    public override string CustomIconTexturePath =>
        "res://ItsCrychic/images/charui/sakiko/character_icon_saki.png";

    public override string CustomIconOutlineTexturePath =>
        "res://ItsCrychic/images/charui/sakiko/character_icon_saki_outline.png";

    public override string CustomCharacterSelectTransitionPath =>
        "res://ItsCrychic/themes/sakiko_transition.tres";

    public override CreatureAnimator GenerateAnimator(MegaSprite controller, Creature creature)
    {
        var start = new AnimState("Start");
        var idle = new AnimState("Idle", true);
        var combat = new AnimState("Skill_1");
        var attack = new AnimState("Attack");
        var die = new AnimState("Die");

        start.NextState = idle;
        combat.NextState = idle;
        attack.NextState = idle;

        var animator = new CreatureAnimator(start, controller);
        animator.AddAnyState("Idle", idle);
        animator.AddAnyState("Dead", die);
        animator.AddAnyState("Attack", attack);
        animator.AddAnyState("Cast", combat);
        return animator;
    }
}