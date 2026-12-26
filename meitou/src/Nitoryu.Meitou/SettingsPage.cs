using System.Globalization;
using Meitou.Modding;
using Meitou.Simulation;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>What the player changed on the page. The simulation takes it in between two ticks, also while the game is paused.</summary>
internal sealed record SettingsCommand(IReadOnlyDictionary<string, string> Changes) : SimCommand, IPausedCommand;

/// <summary>
/// The mod's rows of the client's Mods page, the rows of the original's own menu. Every row starts at the value FCS and Nitoryu.ini give it, and the
/// client keeps only what the player changes.
/// </summary>
internal sealed partial class SettingsPage
{
    /// <summary>After the hint of a row the client reads only when it starts.</summary>
    internal const string Restart = ". Takes effect after the game is restarted";

    readonly string[] _start, _now;
    readonly Lock _lock = new();

    internal SettingsPage(Options options)
    {
        _start = MenuValues.Read(options);
        _now = [.. _start];
    }

    internal IReadOnlyDictionary<string, string> Changes
    {
        get { lock (_lock) return MenuValues.Changes(_start, _now); }
    }

    T Get<T>(int row)
    {
        string text;
        lock (_lock) text = _now[row];
        var e = MenuTable.Entries[row];
        object value = e.Kind switch
        {
            MenuKind.Toggle or MenuKind.ListItem => Number(text) != 0,
            MenuKind.Whole => (int)Math.Clamp(Math.Round(Number(text)), e.Low, e.High),
            MenuKind.Number => (float)Math.Clamp(Number(text), e.Low, e.High),
            _ => MenuValues.Choices(e) is var choices ? choices.FirstOrDefault(c => c.Value == text, choices[0]).Label : text,
        };
        return (T)value;
    }

    void Set<T>(int row, T value)
    {
        // The start's own text stays when the value is the same: 0.8 and "0.80" are no change.
        string text = Equals(value, Get<T>(row)) ? _now[row] : value switch
        {
            bool on => on ? "1" : "0",
            float number => number.ToString("0.####", CultureInfo.InvariantCulture),
            int whole => whole.ToString(CultureInfo.InvariantCulture),
            _ => MenuValues.Choices(MenuTable.Entries[row]).First(c => c.Label == value as string).Value,
        };
        lock (_lock) _now[row] = text;
    }

    static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : 0;

    /// <summary>The page in the player's language: the English texts of the rows and what lang/*.ini has for them.</summary>
    internal static IEnumerable<KeyValuePair<string, string>> Translations(Texts texts)
    {
        var known = new HashSet<string>();
        foreach (var e in MenuTable.Entries)
        {
            string key = e.IniKey is null ? "mcm.h." + e.Heading : $"mcm.{e.IniSection}.{e.IniKey}" + (e.Kind == MenuKind.ListItem ? $".{(int)e.Low}" : "");
            var rows = new List<(string English, string Own)> { (e.Label, texts[key]), (e.Tip, texts[key + ".tip"]) };
            if (e.Choices.Length > 0) rows.AddRange(MenuValues.Choices(e).Select(c => (c.Label, texts[$"{key}.{c.Value}"])));
            foreach (var (english, own) in rows)
            {
                if (english.Length == 0 || own.Length == 0 || !known.Add(english)) continue;
                yield return new(english, own);
                if (english == e.Tip) yield return new(english + Restart, own + texts.Restart);
            }
        }
    }
}
