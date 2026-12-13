using Godot;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace BangDreamInSpire.Scripts.Utils;

/// <summary>
/// 特效与玩法结算对齐用的时序口径。
/// </summary>
public static class BangDreamVfxTiming
{
    /// <summary>
    /// 攻击动画的等待：与本体 <c>CreatureCmd.TriggerAnim</c> 同口径
    /// （快模式取一半、封顶 0.25s，瞬时模式不等待）。
    /// 攻击者特效创建到命中毒钩子之间隔着「动画等待 + 逐击等待」两段，
    /// 特效里吃掉前一段当蓄势，波前才不会比伤害早到（docs/vfx-authoring.md 5.1 第十四条）。
    /// 瞬时模式取 0.05 而不是 0：两段时长一起压到最短即可，特效本身仍需要几帧画出来。
    /// </summary>
    public static float AttackAnimWait(float attackAnimDelay)
    {
        var saveManager = SaveManager.Instance;
        return saveManager?.PrefsSave?.FastMode switch
        {
            FastModeType.Instant => 0.05f,
            FastModeType.Fast => Mathf.Min(attackAnimDelay * 0.5f, 0.25f),
            _ => attackAnimDelay,
        };
    }
}
