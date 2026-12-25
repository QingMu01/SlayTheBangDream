using BangDreamInSpire.Scripts.Utils;
using Godot;

namespace BangDreamInSpire.Scripts.Nodes;

public partial class BangDreamCharacterSelector
{
    private static Color WithAlpha(Color color, float alpha)
    {
        return new Color(color.R, color.G, color.B, alpha);
    }

    /// <summary>应用角色与乐队主题色。</summary>
    private void ApplyAccent(Color bandColor, Color accentColor, Color memberColor)
    {
        var memberAccent = memberColor.ToAccentColor();

        _accentTween?.Kill();
        _accentTween = CreateTween()
            .SetParallel()
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);

        if (_showBg?.Material is ShaderMaterial material)
        {
            _accentTween.TweenProperty(material, $"shader_parameter/{BgColorShaderParameter}", memberColor,
                AccentTransitionDuration);
        }

        if (_leftGlow != null)
        {
            _accentTween.TweenProperty(_leftGlow, "self_modulate", WithAlpha(bandColor, 0.85f),
                AccentTransitionDuration);
        }

        if (_particles != null)
        {
            _accentTween.TweenProperty(_particles, "modulate", WithAlpha(bandColor, 0.55f), AccentTransitionDuration);
        }

        if (_posterBackdrop != null)
        {
            _accentTween.TweenProperty(_posterBackdrop, "color", WithAlpha(memberAccent, 0.22f),
                AccentTransitionDuration);
        }

        if (_accentBar != null)
        {
            _accentTween.TweenProperty(_accentBar, "color", accentColor, AccentTransitionDuration);
        }

        if (_divider1 != null)
        {
            _accentTween.TweenProperty(_divider1, "color", WithAlpha(accentColor, 0.5f), AccentTransitionDuration);
        }

        if (_divider2 != null)
        {
            _accentTween.TweenProperty(_divider2, "color", WithAlpha(accentColor, 0.28f), AccentTransitionDuration);
        }

        if (_classChipStyleBox != null)
        {
            _accentTween.TweenProperty(_classChipStyleBox, "bg_color", accentColor, AccentTransitionDuration);
        }

        if (_detailsNormalStyleBox != null)
        {
            _accentTween.TweenProperty(_detailsNormalStyleBox, "border_color", WithAlpha(accentColor, 0.45f),
                AccentTransitionDuration);
            _accentTween.TweenProperty(_detailsNormalStyleBox, "bg_color", WithAlpha(accentColor, 0.1f),
                AccentTransitionDuration);
        }

        if (_detailsHoverStyleBox != null)
        {
            _accentTween.TweenProperty(_detailsHoverStyleBox, "border_color", WithAlpha(accentColor, 0.7f),
                AccentTransitionDuration);
            _accentTween.TweenProperty(_detailsHoverStyleBox, "bg_color", WithAlpha(accentColor, 0.2f),
                AccentTransitionDuration);
        }

        if (_detailsButton != null)
        {
            _detailsButton.AddThemeColorOverride("font_color", accentColor);
            _detailsButton.AddThemeColorOverride("font_hover_color", accentColor);
            _detailsButton.AddThemeColorOverride("font_pressed_color", accentColor);
        }

        if (_emblemWatermark != null)
        {
            _accentTween.TweenProperty(_emblemWatermark, "self_modulate", WithAlpha(accentColor, 0.1f),
                AccentTransitionDuration);
        }

        if (_titleWatermark != null)
        {
            _accentTween.TweenProperty(_titleWatermark, "modulate", WithAlpha(accentColor, 0.05f),
                AccentTransitionDuration);
        }
    }

    private void PlayPosterIntro()
    {
        if (_characterPoster == null)
        {
            return;
        }

        _posterTween?.Kill();
        _floatTween?.Kill();

        _characterPoster.Position = _posterRestPosition;
        _characterPoster.Modulate = WithAlpha(Colors.White, 0f);
        _characterPoster.Scale = new Vector2(1.06f, 1.06f);

        _posterTween = CreateTween();
        _posterTween.SetParallel();
        _posterTween.TweenProperty(_characterPoster, "modulate:a", 1f, PosterFadeDuration);
        _posterTween.TweenProperty(_characterPoster, "scale", Vector2.One, PosterScaleDuration)
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        _posterTween.Chain().TweenCallback(Callable.From(StartPosterFloat));
    }

    /// <summary>立绘轻微呼吸浮动。</summary>
    private void StartPosterFloat()
    {
        if (_characterPoster == null)
        {
            return;
        }

        _floatTween?.Kill();
        _characterPoster.Position = _posterRestPosition;

        _floatTween = CreateTween().SetLoops();
        _floatTween.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        _floatTween.TweenProperty(_characterPoster, "position:y", _posterRestPosition.Y - PosterFloatAmplitude,
            PosterFloatDuration);
        _floatTween.TweenProperty(_characterPoster, "position:y", _posterRestPosition.Y + PosterFloatAmplitude,
            PosterFloatDuration);
    }

    /// <summary>信息区顺序淡入。</summary>
    private void PlayContentIntro()
    {
        _contentTween?.Kill();
        _contentTween = CreateTween().SetParallel();

        var delay = 0f;
        foreach (var item in _contentItems)
        {
            item.Modulate = WithAlpha(Colors.White, 0f);
            _contentTween.TweenProperty(item, "modulate:a", 1f, ContentFadeDuration).SetDelay(delay);
            delay += ContentFadeStagger;
        }
    }

    /// <summary>切换成员时播放乐队色扫光。</summary>
    private void PlayStageSweep()
    {
        if (_stageSweep?.Material is not ShaderMaterial sweepMaterial)
        {
            return;
        }

        _sweepTween?.Kill();
        _stageSweep.Visible = true;
        sweepMaterial.SetShaderParameter("reveal_progress", 0f);

        _sweepTween = CreateTween();
        _sweepTween.TweenMethod(
            Callable.From((float progress) => sweepMaterial.SetShaderParameter("reveal_progress", progress)),
            0f, 1f, 0.55f);
        _sweepTween.Chain().TweenCallback(Callable.From(() =>
        {
            if (_stageSweep != null)
            {
                _stageSweep.Visible = false;
            }
        }));
    }
}
