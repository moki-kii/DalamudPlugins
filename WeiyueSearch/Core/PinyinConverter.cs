using System.Text;

namespace WeiyueSearch.Core;

/// <summary>
/// Produces concatenated full pinyin and initials for a name. Every listed reading of
/// a polyphonic character is considered, most common reading first.
/// </summary>
public static class PinyinConverter
{
    public const int MaxVariants = 128;
    public const int MaxReadingsPerCharacter = 4;

    public static (string[] Full, string[] Initials) Convert(string text, PinyinData data)
    {
        var full = new List<string> { string.Empty };
        var initials = new List<string> { string.Empty };

        foreach (var rune in text.EnumerateRunes())
        {
            if (!data.TryGetReadings(rune.Value, out var allReadings))
            {
                // Keep Latin letters/digits in mixed names (for example "T恤" or
                // "G1 魔晶石") so their pinyin keys still describe the whole name.
                // Han characters missing from the dictionary are simply skipped.
                if (TextNormalizer.IsHan(rune.Value))
                    continue;

                var literal = rune.ToString().ToLowerInvariant();
                AppendLiteral(full, literal);
                AppendLiteral(initials, literal);
                continue;
            }

            var usable = allReadings.Length > MaxReadingsPerCharacter
                ? allReadings[..MaxReadingsPerCharacter]
                : allReadings;

            if (usable.Length == 1)
            {
                AppendLiteral(full, usable[0]);
                AppendLiteral(initials, usable[0][..1]);
                continue;
            }
            full = Expand(full, usable, initialsOnly: false);
            initials = Expand(initials, usable, initialsOnly: true);
        }

        if (full.Count == 1 && full[0].Length == 0)
            return (Array.Empty<string>(), Array.Empty<string>());

        return (full.ToArray(), initials.ToArray());
    }

    private static List<string> Expand(List<string> prefixes, string[] readings, bool initialsOnly)
    {
        var next = new List<string>(Math.Min(prefixes.Count * readings.Length, MaxVariants));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prefix in prefixes)
        {
            foreach (var reading in readings)
            {
                var addition = initialsOnly ? reading[..1] : reading;
                var candidate = string.Concat(prefix, addition);
                if (!seen.Add(candidate))
                    continue;
                next.Add(candidate);
                if (next.Count >= MaxVariants)
                    return next;
            }
        }

        return next;
    }

    private static void AppendLiteral(List<string> prefixes, string literal)
    {
        for (var i = 0; i < prefixes.Count; i++)
            prefixes[i] = string.Concat(prefixes[i], literal);
    }
}
