namespace BangDreamInSpire.Scripts.Mechanics.Perform;

/// <summary>单张牌在演奏流程中的临时标记，全部清除后可从管理器字典移除。</summary>
internal sealed class PerformCardState
{
    public bool HasArrivalVisual { get; set; }

    public bool PendingArrival { get; set; }

    public int ArrivalWatchToken { get; set; }

    public bool PendingPerformAreaAddition { get; set; }

    public bool InitialPerformAreaAddition { get; set; }

    public bool InstantPerformed { get; set; }

    public bool IsActive =>
        HasArrivalVisual ||
        PendingArrival ||
        ArrivalWatchToken != 0 ||
        PendingPerformAreaAddition ||
        InitialPerformAreaAddition ||
        InstantPerformed;
}
