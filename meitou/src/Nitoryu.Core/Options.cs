using System.Globalization;

namespace Nitoryu.Core;

public enum SettingSource { Default, Fcs, Ini }

/// <summary>Every setting's value: the default, over it FCS, over it Nitoryu.ini. Never changes; a new reading is a new object.</summary>
public sealed class Options
{
    const int ListMost = 8, GuardRanks = 6;

    readonly double[] _numbers = new double[SettingTable.All.Count];
    readonly float[][] _lists = new float[SettingTable.All.Count][];
    readonly Curve?[] _curves = new Curve?[SettingTable.All.Count];
    readonly string[] _texts = new string[SettingTable.All.Count];
    readonly SettingSource[] _sources = new SettingSource[SettingTable.All.Count];
    readonly List<string> _problems = [];
    readonly float[] _guard;

    /// <param name="fcs">The setting's FCS value as text, null when no loaded mod sets it.</param>
    public Options(IniFile ini, Func<Setting, string?> fcs)
    {
        Ini = ini;
        foreach (var setting in SettingTable.All)
        {
            int i = (int)setting.Id;
            Put(setting, setting.Default, SettingSource.Default);
            var (number, text) = (_numbers[i], _texts[i]);
            if (fcs(setting) is { } value)
            {
                Put(setting, value, SettingSource.Fcs);
                // Nitoryu.mod holds every field at its default: only another value was set by somebody.
                if ((float)_numbers[i] == (float)number && _texts[i] == text) _sources[i] = SettingSource.Default;
            }
            if (setting.IniKey.Length > 0 && ini.Text(setting.IniSection, setting.IniKey) is { } own) Put(setting, own, SettingSource.Ini);
        }
        var six = Numbers(_texts[(int)SettingId.DividedGuard]);
        _guard = six.Count == GuardRanks ? [.. six] : [.. Numbers(SettingTable.Of(SettingId.DividedGuard).Default)];
        _problems.AddRange(ini.Problems);
    }

    public IniFile Ini { get; }

    /// <summary>Values that had to be changed and ini keys that do nothing.</summary>
    public IReadOnlyList<string> Problems => _problems;

    public float F(SettingId id) => (float)_numbers[(int)id];

    public double Ms(SettingId id) => Math.Max(0, _numbers[(int)id]);

    public int I(SettingId id) => (int)Math.Round(_numbers[(int)id], MidpointRounding.AwayFromZero);

    public bool On(SettingId id) => _numbers[(int)id] != 0;

    public ReadOnlySpan<float> List(SettingId id) => _lists[(int)id];

    public string Text(SettingId id) => _texts[(int)id];

    public float At(SettingId curve, float path) => _curves[(int)curve]!.At(path);

    public SettingSource Source(SettingId id) => _sources[(int)id];

    /// <summary>The Melee Defence points a rank loses because one mind guides two blades.</summary>
    public float DividedGuard(int rank) => _guard[Math.Clamp(rank, 0, GuardRanks - 1)];

    /// <summary>The value as text, for logs and the settings page.</summary>
    public string Value(SettingId id) => SettingTable.Of(id).Type is SettingType.Curve or SettingType.List or SettingType.Text
        ? _texts[(int)id] : Print(_numbers[(int)id]);

    void Put(Setting setting, string value, SettingSource source)
    {
        int i = (int)setting.Id;
        _sources[i] = source;
        _texts[i] = "";
        switch (setting.Type)
        {
            case SettingType.Bool:
                bool? on = value switch { "1" or "true" or "True" or "TRUE" => true, "0" or "false" or "False" or "FALSE" => false, _ => null };
                if (on is null) Tell(setting, value, "is not 0 or 1", setting.Default);
                _numbers[i] = on ?? setting.Default == "1" ? 1 : 0;
                break;
            case SettingType.Float or SettingType.Int:
                if (IniFile.NumberAt(value, 0, out _) is not { } number)
                {
                    number = double.Parse(setting.Default, CultureInfo.InvariantCulture);
                    Tell(setting, value, "is not a number", setting.Default);
                }
                _numbers[i] = Math.Clamp(number, setting.Low, setting.High);
                if (_numbers[i] != number) Tell(setting, value, "is out of range", Print(_numbers[i]));
                break;
            case SettingType.Curve:
                _texts[i] = Fit(setting, value) ?? setting.Default;
                if (Curve.Parse(_texts[i]) is not { } curve)
                {
                    curve = Curve.Parse(setting.Default)!;
                    _texts[i] = setting.Default;
                }
                _curves[i] = curve;
                if (_texts[i] == setting.Default && value != setting.Default) Tell(setting, value, "is not a curve", setting.Default);
                break;
            case SettingType.List:
                var list = Numbers(value);
                var fitted = list.Select(v => (float)Math.Clamp(v, setting.Low, setting.High)).ToArray();
                _lists[i] = fitted;
                _texts[i] = fitted.SequenceEqual(list) ? value : string.Join(',', fitted.Select(v => Print(v)));
                if (_texts[i] != value) Tell(setting, value, "is out of range", _texts[i]);
                break;
            default:
                _texts[i] = value;
                break;
        }
    }

    // "path:value,path:value" with each value in its range. Null: malformed.
    static string? Fit(Setting setting, string text)
    {
        var pairs = new List<string>();
        bool moved = false;
        foreach (string item in text.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (IniFile.NumberAt(item, 0, out int colon) is not { } path || colon >= item.Length || item[colon] != ':'
                || IniFile.NumberAt(item, colon + 1, out int end) is not { } value || end != item.Length)
                return null;
            double fitted = Math.Clamp(value, setting.Low, setting.High);
            moved |= fitted != value;
            pairs.Add($"{Print(path)}:{Print(fitted)}");
        }
        return pairs.Count == 0 ? null : moved ? string.Join(',', pairs) : text;
    }

    // Every number in the text; anything between them is skipped.
    static List<float> Numbers(string text)
    {
        var numbers = new List<float>();
        for (int at = 0; at < text.Length && numbers.Count < ListMost;)
        {
            if (IniFile.NumberAt(text, at, out int end) is { } value) numbers.Add((float)value);
            at = end > at ? end : at + 1;
        }
        return numbers;
    }

    void Tell(Setting setting, string value, string what, string used)
    {
        if (_sources[(int)setting.Id] != SettingSource.Default)
            _problems.Add($"{(_sources[(int)setting.Id] == SettingSource.Fcs ? setting.FcsKey : $"{setting.IniSection}.{setting.IniKey}")}: \"{value}\" {what}, used {used}");
    }

    static string Print(double value) => value.ToString("G6", CultureInfo.InvariantCulture);
}
