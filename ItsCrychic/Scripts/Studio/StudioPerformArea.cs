#if TOOLS
using BangDreamInSpire.Scripts.Nodes;
using Godot;

namespace ItsCrychic.Scripts.Studio;

[Tool]
public partial class StudioPerformArea : NPerformArea
{
    /// <summary>Studio 没有战斗资源状态，避免退出时触发本体运行时程序集清理。</summary>
    public override void _ExitTree()
    {
    }
}
#endif
