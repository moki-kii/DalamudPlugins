using System.Numerics;

internal static class InventoryLayout
{
    // Both plugins reserve the same space even when installed separately.
    public static Vector2 Position(bool pick, Vector2 origin, float width, float scale,
        Vector2 size, float pickWidth, Vector2 viewport, Vector2 extent)
    {
        var limit = Vector2.Max(viewport, viewport + extent - size);
        Vector2 Fit(Vector2 p) => Vector2.Clamp(p, viewport, limit);
        float left = Math.Clamp(origin.X + 64 * scale, viewport.X,
            Math.Max(viewport.X, viewport.X + extent.X - pickWidth));
        float y = origin.Y + 26 * scale - size.Y / 2;
        if (pick) return Fit(new(left, y));

        float afterPick = left + pickWidth + 6 * scale;
        float x = Math.Max(afterPick, origin.X + (width - size.X) / 2);
        if (x <= limit.X && x + size.X <= origin.X + width - 42 * scale && size.Y <= 32 * scale)
            return Fit(new(x, y));

        // A narrow inventory may touch the top or either side of the screen.
        float above = origin.Y - size.Y - 3;
        if (above >= viewport.Y) return Fit(new(origin.X + (width - size.X) / 2, above));
        if (origin.X + width + 3 <= limit.X)
            return Fit(new(Math.Max(afterPick, origin.X + width + 3), origin.Y));
        if (origin.X - size.X - 3 >= viewport.X)
            return Fit(new(origin.X - size.X - 3, origin.Y));
        return Fit(new(limit.X, limit.X >= afterPick ? y : Math.Max(viewport.Y, y) + size.Y + 3));
    }
}
