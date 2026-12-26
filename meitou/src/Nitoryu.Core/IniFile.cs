using System.Globalization;
using System.Text.RegularExpressions;

namespace Nitoryu.Core;

/// <summary>Nitoryu.ini the way Windows reads it for the original: case does not matter, the first of two equal keys counts.</summary>
public sealed partial class IniFile
{
    const int LongestValue = 511;
    const float LargestValue = 1.0e6f;

    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Keys nobody reads, keys that moved and keys written twice.</summary>
    public IReadOnlyList<string> Problems => _problems;

    readonly List<string> _problems = [];

    /// <summary>A missing file is an empty one: every value stays at its default.</summary>
    public static IniFile Read(string path) => Parse(File.Exists(path) ? File.ReadAllText(path) : "");

    public static IniFile Parse(string text)
    {
        var ini = new IniFile();
        var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? section = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[')
            {
                int end = line.IndexOf(']');
                section = line[1..(end < 0 ? line.Length : end)].Trim();
                if (!sections.Add(section)) section = null;   // only the first section of a name is read
                continue;
            }
            int equals = line.IndexOf('=');
            if (section is null || equals <= 0) continue;
            ini.Take($"{section}.{line[..equals].Trim()}", line[(equals + 1)..].Trim());
        }
        return ini;
    }

    /// <summary>The same file with some keys ("Section.key") set by the player in the game.</summary>
    public IniFile With(IReadOnlyDictionary<string, string> values)
    {
        var ini = new IniFile();
        foreach (var (key, value) in _values) ini._values[key] = value;
        foreach (var (key, value) in values) ini._values[key] = value;
        ini._problems.AddRange(_problems);
        return ini;
    }

    void Take(string key, string value)
    {
        if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0]) value = value[1..^1];
        if (!_values.TryAdd(key, value[..Math.Min(value.Length, LongestValue)])) _problems.Add($"{key} is written twice, the first one counts");
        else if (Retired.TryGetValue(key, out string? now)) _problems.Add($"{key} is now {now}");
        else if (!Known.Contains(key)) _problems.Add($"{key} is not a key of Nitoryu");
    }

    static readonly HashSet<string> Known = new(IniKeys.Known, StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> Retired = new(IniKeys.Retired, StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the key is absent or empty.</summary>
    public string? Text(string section, string key) => _values.TryGetValue($"{section}.{key}", out string? value) && value.Length > 0 ? value : null;

    /// <summary>A number at the start of the value; 0 when there is none, null when the key is absent.</summary>
    public double? Number(string section, string key) => Text(section, key) is { } text ? NumberAt(text, 0, out _) ?? 0 : null;

    public bool On(string section, string key, bool fallback = true) => Number(section, key) is { } value ? (int)value != 0 : fallback;

    /// <summary>"id, id": string ids of records.</summary>
    public IReadOnlySet<string> Ids(string section, string key) =>
        (Text(section, key) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    /// <summary>"id:value, id:value". An entry without a usable value is skipped and reported.</summary>
    public IReadOnlyDictionary<string, float> IdValues(string section, string key)
    {
        var values = new Dictionary<string, float>();
        foreach (string item in (Text(section, key) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = item.LastIndexOf(':');
            float value = colon < 0 ? -1 : (float)(NumberAt(item, colon + 1, out _) ?? 0);
            string id = colon < 0 ? "" : item[..colon].Trim();
            if (id.Length == 0 || value is not (>= 0 and <= LargestValue)) _problems.Add($"{section}.{key}: \"{item}\" is not id:value");
            else values[id] = value;
        }
        return values;
    }

    /// <summary>The number that starts at <paramref name="start"/>, as C's strtod reads it. Null: none, or not finite.</summary>
    internal static double? NumberAt(string text, int start, out int end)
    {
        var match = NumberPattern().Match(text, start);
        end = match.Success ? match.Index + match.Length : start;
        return match.Success && double.TryParse(match.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value : null;
    }

    [GeneratedRegex(@"\G[ \t]*[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?")]
    private static partial Regex NumberPattern();
}
