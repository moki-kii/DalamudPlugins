using System.Text;

namespace PyrosBunny.Core;

// 国服 LogMessage 9003–9006 的 switch 顺序，从正北开始顺时针。
internal enum Bearing { N, NE, E, SE, S, SW, W, NW }
internal enum RangeBand { VeryNear, Near, Far, VeryFar }

internal readonly record struct Hint(Bearing Bearing, RangeBand Band)
{
    public static readonly string[] Directions = ["正北", "东北", "正东", "东南", "正南", "西南", "正西", "西北"];
    public static readonly string[] Bands = ["很近", "不远", "稍远", "很远"];
    public override string ToString() => $"{Directions[(int)Bearing]} · {Bands[(int)Band]}";

    private static readonly Dictionary<string, Hint> Known = BuildMessages();

    private static Dictionary<string, Hint> BuildMessages()
    {
        var messages = new Dictionary<string, Hint>(StringComparer.Ordinal);
        for (var d = 0; d < Directions.Length; d++)
        for (var r = 0; r < Bands.Length; r++)
            messages.Add($"财宝好像是在{Directions[d]}方向{Bands[r]}的地方", new((Bearing)d, (RangeBand)r));
        return messages;
    }

    public static bool TryParse(string? text, out Hint hint)
    {
        hint = default;
        if (string.IsNullOrEmpty(text) || text.Length > 128 || !text.Contains("财宝", StringComparison.Ordinal))
            return false;
        var clean = new StringBuilder(text.Length);
        foreach (char c in text)
            if (!char.IsWhiteSpace(c) && c is not ('\u200b' or '\ufeff')) clean.Append(c);
        return Known.TryGetValue(clean.ToString().TrimEnd('!', '！', '。'), out hint);
    }
}
