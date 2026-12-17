namespace WeiyueSearch.Core;

/// <summary>Builds the built-in item search command. The caller sends it through the game UI.</summary>
public static class GameCommand
{
    public const string ISearch = "/isearch";

    public static string BuildISearch(string itemName)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            throw new ArgumentException("Item name must not be empty.", nameof(itemName));

        var trimmed = itemName.Trim();
        foreach (var c in trimmed)
        {
            if (char.IsControl(c) || c is '\r' or '\n' or '\0')
                throw new ArgumentException("Item name contains control characters.", nameof(itemName));
        }

        return $"{ISearch} {trimmed}";
    }
}
