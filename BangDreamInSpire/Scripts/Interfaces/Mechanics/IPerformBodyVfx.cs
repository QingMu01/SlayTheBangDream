using Godot;

namespace BangDreamInSpire.Scripts.Interfaces.Mechanics;

/// <summary>演奏身印的最小契约：内容模组注册身印场景后，核心注入演奏者身体矩形。</summary>
public interface IPerformBodyVfx
{
    /// <summary>注入演奏者身体中心与世界尺寸。</summary>
    void ConfigureBody(Vector2 center, Vector2 size);
}
