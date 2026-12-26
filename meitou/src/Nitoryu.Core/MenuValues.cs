using System.Globalization;

namespace Nitoryu.Core;

/// <summary>
/// The rows of the settings page as texts, by their index in <see cref="MenuTable.Entries"/>. What the player changed there is laid over
/// Nitoryu.ini, so a value goes the same way whether it was written in the file or picked in the game.
/// </summary>
public static class MenuValues
{
    static readonly Dictionary<(string, string), SettingId> Settings = SettingTable.All.Where(s => s.IniKey.Length > 0)
        .GroupBy(s => (s.IniSection, s.IniKey)).ToDictionary(g => g.Key, g => g.First().Id);

    /// <summary>What every row stands at with these options; "" for a heading.</summary>
    public static string[] Read(Options options) => [.. MenuTable.Entries.Select(e => Read(options, e))];

    static string Read(Options options, MenuEntry e)
    {
        if (e.IniSection is not { } section || e.IniKey is not { } key) return "";
        string value = Settings.TryGetValue((section, key), out var id) ? options.Value(id) : options.Ini.Text(section, key) ?? e.Default;
        // A list's own row says whether its number is in the list; without a value the rows' defaults say it.
        if (e.Kind == MenuKind.ListItem) return Numbers(value) is { Count: > 0 } ticked ? ticked.Contains((int)e.Low) ? "1" : "0" : e.Default;
        if (e.Kind != MenuKind.Choice) return value;
        // An unknown word of the file shows as the first choice.
        var choices = Choices(e);
        return choices.Any(c => c.Value == value) ? value : choices.FirstOrDefault(c => c.Value == e.Default, choices[0]).Value;
    }

    public static IReadOnlyList<(string Value, string Label)> Choices(MenuEntry e) =>
        [.. e.Choices.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split('=', 2)).Select(c => (c[0], c[1]))];

    /// <summary>The keys of Nitoryu.ini that differ from the start, a list whole.</summary>
    public static IReadOnlyDictionary<string, string> Changes(IReadOnlyList<string> start, IReadOnlyList<string> now)
    {
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < MenuTable.Entries.Count; i++)
        {
            if (start[i] == now[i]) continue;
            var e = MenuTable.Entries[i];
            string key = $"{e.IniSection}.{e.IniKey}";
            changes[key] = e.Kind != MenuKind.ListItem ? now[i] : string.Join(", ", MenuTable.Entries.Select((x, n) => (x, n))
                .Where(x => x.x.Kind == MenuKind.ListItem && x.x.IniSection == e.IniSection && x.x.IniKey == e.IniKey && now[x.n] == "1")
                .Select(x => ((int)x.x.Low).ToString(CultureInfo.InvariantCulture)).DefaultIfEmpty("0"));
        }
        return changes;
    }

    static HashSet<int> Numbers(string text) => [.. text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
        .Select(x => float.TryParse(x, CultureInfo.InvariantCulture, out float n) ? (int)n : -1).Where(n => n >= 0)];
}
