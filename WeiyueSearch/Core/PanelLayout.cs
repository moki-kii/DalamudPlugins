namespace WeiyueSearch.Core;

/// <summary>
/// Computes the width of the right-hand price/wiki pane. Kept independent of ImGui so
/// splitter limits can be unit-tested without a running game window.
/// </summary>
public static class PanelLayout
{
    public const float MinLeftWidth = 240f;
    public const float MinRightWidth = 300f;
    public const float Gap = 14f;
    public const float DefaultFraction = 0.37f;
    public const float DefaultMinWidth = 330f;
    public const float DefaultMaxWidth = 430f;

    /// <summary>
    /// Width used for layout. A positive preferred width is the user's dragged width;
    /// zero or an invalid value asks for the built-in default. On very small windows the
    /// two panes share the available width proportionally instead of overlapping.
    /// </summary>
    public static float ResolveRightWidth(float totalWidth, float preferredWidth)
    {
        if (!float.IsFinite(totalWidth) || totalWidth <= 0f)
            return 0f;

        var available = Math.Max(0f, totalWidth - Gap);
        var (minRight, maxRight) = Bounds(available);
        var hasPreferred = float.IsFinite(preferredWidth) && preferredWidth > 0f;
        var desired = hasPreferred ? preferredWidth : DefaultRightWidth(totalWidth);
        return Math.Clamp(desired, minRight, maxRight);
    }

    /// <summary>Clamps a width requested by dragging the splitter to the valid pane range.</summary>
    public static float ClampRightWidth(float totalWidth, float requestedWidth)
    {
        if (!float.IsFinite(totalWidth) || totalWidth <= 0f)
            return 0f;

        var available = Math.Max(0f, totalWidth - Gap);
        var (minRight, maxRight) = Bounds(available);
        var desired = float.IsFinite(requestedWidth) ? requestedWidth : DefaultRightWidth(totalWidth);
        return Math.Clamp(desired, minRight, maxRight);
    }

    /// <summary>Initial width before the user has dragged the splitter (or after a double-click reset).</summary>
    public static float DefaultRightWidth(float totalWidth)
    {
        if (!float.IsFinite(totalWidth) || totalWidth <= 0f)
            return 0f;
        var available = Math.Max(0f, totalWidth - Gap);
        var (minRight, maxRight) = Bounds(available);
        var desired = maxRight < MinRightWidth
            ? totalWidth * DefaultFraction
            : Math.Clamp(totalWidth * DefaultFraction, DefaultMinWidth, DefaultMaxWidth);
        return Math.Clamp(desired, minRight, maxRight);
    }

    private static (float MinRight, float MaxRight) Bounds(float available)
    {
        // 宽窗口：左栏至少 240、右栏至少 300。窗口极窄时两栏各保留至多一半，绝不重叠。
        var minLeft = Math.Min(MinLeftWidth, available * 0.5f);
        var minRight = Math.Min(MinRightWidth, available * 0.5f);
        return (minRight, available - minLeft);
    }
}
