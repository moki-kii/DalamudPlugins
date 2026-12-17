using System.Reflection;
using System.Text;

namespace WeiyueSearch.Core;

/// <summary>
/// Offline, tone-free pinyin readings loaded from an embedded resource.
/// Derived from mozillazg/pinyin-data (MIT); see Data/PINYIN-LICENSE.txt.
/// </summary>
public sealed class PinyinData
{
    private const string ResourceName = "WeiyueSearch.PinyinData.txt";
    private readonly Dictionary<int, string[]> readings;

    private PinyinData(Dictionary<int, string[]> readings) => this.readings = readings;

    public int CharacterCount => this.readings.Count;

    public static PinyinData LoadDefault()
    {
        var assembly = typeof(PinyinData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded pinyin resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Parse(reader);
    }

    public static PinyinData Parse(TextReader reader)
    {
        var map = new Dictionary<int, string[]>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var separator = line.IndexOf(' ');
            if (separator <= 0 || separator + 1 >= line.Length)
                continue;

            if (!int.TryParse(line.AsSpan(0, separator), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var codePoint))
                continue;

            var alternatives = line[(separator + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (alternatives.Length > 0)
                map[codePoint] = alternatives;
        }

        if (map.Count == 0)
            throw new InvalidDataException("The embedded pinyin dictionary is empty.");
        return new PinyinData(map);
    }

    public bool TryGetReadings(int codePoint, out string[] alternatives) =>
        this.readings.TryGetValue(codePoint, out alternatives!);
}
