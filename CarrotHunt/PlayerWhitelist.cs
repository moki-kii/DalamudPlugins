namespace CarrotHunt;

// Pure name-list rules for the underground player gate. Saved names are exact character names
// (trimmed, case-insensitive); an unnamed or empty entry can never whitelist everybody.
internal static class PlayerWhitelist
{
    public static string Normalize(string? name) => name?.Trim() ?? "";

    public static bool Allows(IEnumerable<string>? names, string? candidate)
    {
        var normalized = Normalize(candidate);
        if (normalized.Length == 0 || names == null) return false;
        foreach (var name in names)
        {
            if (string.Equals(Normalize(name), normalized, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool Add(List<string> names, string? candidate)
    {
        var normalized = Normalize(candidate);
        if (normalized.Length == 0 || Allows(names, normalized)) return false;
        names.Add(normalized);
        return true;
    }

    public static bool Remove(List<string> names, string? candidate)
    {
        var normalized = Normalize(candidate);
        if (normalized.Length == 0) return false;
        return names.RemoveAll(name => string.Equals(Normalize(name), normalized, StringComparison.OrdinalIgnoreCase)) > 0;
    }
}
