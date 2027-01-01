using System.Collections;
using System.Globalization;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// Dual Wielding in the stats window. The client lists the skill by itself in both of its interfaces; its texts here are lists that say what counts
/// for the character on show, so nothing is patched.
/// </summary>
internal sealed class StatsPage : IUiExtension
{
    const string Loss = "#FF5040", Locked = "#444444", Head = "#afa68b";
    static readonly string[] RankColours = [Locked, "#d9ccbf", "#4099b3", "#66fc80", "#fceb0d", "#e60000"];

    readonly Rules _rules;
    readonly Look _look;
    ModSkill? _skill;
    Options? _iniOf;
    bool _rankColours, _rankInTitle;

    internal StatsPage(Rules rules, Look look) => (_rules, _look) = (rules, look);

    Options O => _rules.Options;

    void RefreshIni()
    {
        var o = O;
        if (ReferenceEquals(_iniOf, o)) return;
        _iniOf = o;
        _rankColours = o.Ini.On("Stats", "rank_colours");
        _rankInTitle = o.Ini.On("Stats", "rank_in_title", false);
    }

    bool RankInTitle { get { RefreshIni(); return _rankInTitle; } }

    public string Id => "nitoryu.stats";

    Texts T => _look.Texts;
    Sheet? Shown => _look.Shown is { } id ? _look.Sheets?.GetValueOrDefault(id) : null;
    // The Meitou interface draws a text as it is, colour marks included.
    bool Coloured => _look.Mode == UiMode.Faithful;

    internal ModSkill Skill(string id) => _skill = new(id, T["stats.label"], O.I(SettingId.StatsGroup) == 1 ? SkillColumn.Weapons : SkillColumn.Combat)
    {
        Affects = new Lines(Affects), Training = [Plain(T["stats.train"])], Description = Description(),
    };

    // The game puts its own dash before a line.
    static string Plain(string text) => text.TrimStart('-').TrimEnd(':', '：');

    IReadOnlyList<string> Affects()
    {
        List<string> lines = [Plain(T["stats.affects"])];
        if (Shown is not { } sheet) return lines;
        void Line(string key, string value) => lines.Add($"{Plain(T["stats." + key])}: {value}");
        static string Times(float factor) => string.Create(CultureInfo.InvariantCulture, $"x{factor:0.00}");

        var s = sheet.Stance;
        Line("in_fight", Whole(s.Effective));
        if (sheet.LoadFactor < 0.999f) Line("overloaded", $"{MathF.Round(sheet.Overload * 100)}%: {Times(sheet.LoadFactor)}");
        if (sheet.ArmourFactor < 0.999f) Line("heavy_armour", Times(sheet.ArmourFactor));
        string path = Colour(s.Rank) + Rank(s.Rank, s.Path) + End;
        if (s.Rank < s.RankByPath && Least(s.Rank + 1) is > 0 and var needed && s.Effective < needed)
            path += "; " + T["stats.tier_capped"].Replace("{amb}", Whole(needed)).Replace("{next}", RankName(s.Rank + 1));
        Line("proficiency", path);
        Line("speed", Times(s.SpeedFactor));
        if (O.F(SettingId.DexBonus) > 0) Line("dex_bonus", $"+{MathF.Round(O.F(SettingId.DexBonus) * 100)}%");
        if (sheet is { Paired: true, Shape: not PairShape.Plain })
        {
            bool longShort = sheet.Shape == PairShape.LongShort;
            Line("pair", T[longShort ? "stats.pair_long_short" : "stats.pair_equal"].Replace("{x}", Times(O.F(longShort ? SettingId.PairGuardMult : SettingId.PairTwinMult))));
        }
        if (sheet is { Paired: true, Mixed: true }) Line("pair", T["stats.pair_mixed"]);
        for (int n = 1; n <= StanceRules.Ranks; n++)
        {
            string line = Colour(s.Rank >= n ? n : 0) + RankName(n);
            if (s.Rank < n)
            {
                float least = Least(n);
                line += " (" + T[least > 0 ? "stats.rank_needs" : "stats.rank_needs_dp"].Replace("{dp}", Whole(Item(SettingId.TierDp, n))).Replace("{amb}", Whole(least)) + ")";
            }
            lines.Add(line + ": " + T[$"stats.rank{n}_opens"] + End);
        }
        return Coloured ? [.. lines.SelectMany(Wrap)] : lines;
    }

    // The faithful panel cuts a line at its edge. A letter of Chinese or Japanese is as wide as two of the others.
    const int LineWidth = 46;
    const string More = "   ";

    internal static IEnumerable<string> Wrap(string text)
    {
        int start = 0, space = -1, width = 0;
        string colour = "", next = "";
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '#' && i + 7 <= text.Length && text.AsSpan(i + 1, 6).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
            {
                colour = text.Substring(i, 7);
                i += 6;
                continue;
            }
            if (text[i] == ' ') space = i;
            width += text[i] >= 0x2E80 ? 2 : 1;
            if (width <= LineWidth) continue;
            int cut = space > start ? space : i;
            yield return next + text[start..cut];
            next = More + colour;
            start = cut == space ? cut + 1 : cut;
            i = start - 1;
            (space, width) = (-1, More.Length);
        }
        yield return next + text[start..];
    }

    float Item(SettingId list, int rank) => O.List(list) is var values && rank <= values.Length ? values[rank - 1] : 0;

    float Least(int rank) => Item(SettingId.TierMinAmbi, rank);

    static string Whole(float value) => MathF.Floor(value + 0.0001f).ToString("0", CultureInfo.InvariantCulture);

    string Colour(int rank) { RefreshIni(); return Coloured && _rankColours ? RankColours[Math.Clamp(rank, 0, 5)] : ""; }

    string End { get { RefreshIni(); return Coloured && _rankColours ? Head : ""; } }

    string RankName(int rank) => T[$"stats.rank{rank}"] is { Length: > 0 } name ? name : $"{T["stats.tier"]} {rank}";

    string Rank(int rank, float path) => rank >= 1 && T[$"stats.rank{rank}"].Length > 0 ? $"{RankName(rank)} ({Whole(path)})"
        : $"{Whole(path)} ({T["stats.tier"]} {rank})";

    string Description()
    {
        var text = new List<string> { T["stats.description"], "", T["stats.path_title"] };
        static string Number(double value) => (Math.Round(value * 10, MidpointRounding.AwayFromZero) / 10).ToString("0.#", CultureInfo.InvariantCulture);
        string Share(SettingId id) => Number(O.F(id) * 100);
        text.AddRange(T["stats.path_formula"].Replace("{skill}", Share(SettingId.WSkill)).Replace("{dex}", Share(SettingId.WDex))
            .Replace("{atk}", Share(SettingId.WAttack)).Replace("{def}", Share(SettingId.WDefence)).Replace("{dw}", Share(SettingId.WAmbi)).Split('|'));
        text.Add(T["stats.path_note"]);
        List<string> marks = [];
        void Mark(string key, SettingId shown, SettingId works, params (string Key, double Value)[] numbers)
        {
            if (!O.On(shown) || !O.On(works)) return;
            string line = T["stats.mark_" + key];
            foreach (var (name, value) in numbers) line = line.Replace("{" + name + "}", Number(value));
            marks.AddRange(line.Split('|'));
        }
        Mark("pressure", SettingId.HudPressure, SettingId.PressureOn, ("max", FightMemory.MostStacks(O)));
        Mark("flow", SettingId.HudFlow, SettingId.FlowOn, ("attacks", O.F(SettingId.FlowAttacks)), ("window", O.Ms(SettingId.FlowWindowMs) / 1000),
            ("duration", O.Ms(SettingId.FlowDurationMs) / 1000));
        Mark("mugen", SettingId.HudMugen, SettingId.MugenOn);
        if (O.I(SettingId.HudMarks) != 0 && marks.Count > 0) text.AddRange(["", T["stats.marks_title"], .. marks]);
        return string.Join('\n', text);
    }

    int Index
    {
        get
        {
            if (_skill is null) return -1;
            var all = ModSkills.All;
            for (int i = 0; i < all.Count; i++) if (all[i].Id == _skill.Id) return i;
            return -1;
        }
    }

    // The faithful interface's own row: what load and armour take away in red, and the rank in the window's title.
    public void Register(UiRegistration registration)
    {
        registration.AddScreenOverrides("stats", "Skills*Panel-mod-value-*", context =>
        {
            if (Shown is not { } sheet || !context.AnchorWidget.EndsWith($"-mod-value-{Index}", StringComparison.Ordinal)) return null;
            int loss = (int)MathF.Floor(sheet.Level + 0.0001f) - (int)MathF.Floor(sheet.Stance.Effective + 0.0001f);
            return loss > 0 ? new() { Caption = $"{Whole(sheet.Level)} {Loss}(-{loss})", Bounds = context.Anchor with { X = context.Anchor.X - context.Anchor.Width, Width = 2 * context.Anchor.Width } } : null;
        });
        registration.AddScreenOverrides("stats", "stat-affected-*", context => context.Widget is { } line && line.Caption.StartsWith("-" + More, StringComparison.Ordinal)
            ? new() { Caption = line.Caption[1..] } : null);
        registration.AddScreenOverrides("stats", "*", context => RankInTitle && Shown is { Paired: true, Stance.Rank: >= 1 } sheet
            && context.Widget is { } widget && widget.Caption.Length > 0 && context.Character is { } c && string.Equals(widget.Caption, c.Name, StringComparison.OrdinalIgnoreCase)
            ? new() { Caption = $"{widget.Caption} {Colour(sheet.Stance.Rank)}{RankName(sheet.Stance.Rank)}" } : null);
    }

    /// <summary>Moves the row from the foot of the second column up under the last combat skill, over the Ranged ones.</summary>
    internal void Arrange(CharacterId character, List<UiControl> controls)
    {
        if (O.I(SettingId.StatsGroup) == 1 || Index < 0) return;
        const string column = "Skills2Panel";
        int At(string name) => controls.FindIndex(c => c.Name == name);
        int label = At($"{column}-mod-label-{Index}"), value = At($"{column}-mod-value-{Index}");
        var headings = controls.Where(c => c.Name.StartsWith($"{column}-heading-", StringComparison.Ordinal)).OrderBy(c => c.Bounds.Y).ToList();
        if (label < 0 || value < 0 || headings.Count < 2) return;
        float from = controls[label].Bounds.Y, row = controls[label].Bounds.Height, to = headings[1].Bounds.Y;
        if (from <= to) return;
        for (int i = 0; i < controls.Count; i++)
        {
            var c = controls[i];
            if (!c.Name.StartsWith(column + "-", StringComparison.Ordinal) || c.Name.Contains("-scroll-") || c.Bounds.Y >= from || c.Bounds.Y < to) continue;
            controls[i] = c with { Bounds = c.Bounds with { Y = c.Bounds.Y + row } };
        }
        foreach (int i in (int[])[label, value]) controls[i] = controls[i] with { Bounds = controls[i].Bounds with { Y = to + 2 } };
    }

    /// <summary>A list whose lines are made when they are read. The window reads one several times a frame.</summary>
    sealed class Lines(Func<IReadOnlyList<string>> make) : IReadOnlyList<string>
    {
        IReadOnlyList<string> _lines = [];
        long _made = -1;

        IReadOnlyList<string> Now
        {
            get
            {
                if (Environment.TickCount64 is var now && now - _made > 100) (_lines, _made) = (make(), now);
                return _lines;
            }
        }

        public int Count => Now.Count;
        public string this[int index] { get { var lines = Now; return (uint)index < (uint)lines.Count ? lines[index] : ""; } }
        public IEnumerator<string> GetEnumerator() => Now.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
