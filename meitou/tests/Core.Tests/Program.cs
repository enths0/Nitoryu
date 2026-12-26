using System.IO.Compression;
using System.Text.Json;
using Nitoryu.Core;

// Compares the C# core with the answers of the original's C++ (tests/fixtures/core.json.gz) and checks the tables.
// No test package is used, so nothing has to be downloaded. Exit code 1: something differs.
int checks = 0, failed = 0;

void Check(bool ok, string what)
{
    checks++;
    if (!ok && failed++ < 20) Console.WriteLine($"FAIL {what}");
}

// The last digit may differ: the original's compiler keeps some steps in double precision.
void Near(float ours, float original, string what) =>
    Check(MathF.Abs(ours - original) <= 2e-6f * MathF.Max(1, MathF.Abs(original)), $"{what}: {ours:G9}, the original {original:G9}");

using var file = new GZipStream(File.OpenRead(args[0]), CompressionMode.Decompress);
var root = JsonDocument.Parse(file).RootElement;
IEnumerable<float[]> Rows(string name) => root.GetProperty(name).EnumerateArray().Select(r => r.EnumerateArray().Select(v => v.GetSingle()).ToArray());

foreach (var row in root.GetProperty("curves").EnumerateArray())
{
    string text = row.GetProperty("text").GetString()!;
    var curve = Curve.Parse(text);
    var values = row.GetProperty("values");
    Check(curve is null == (values.ValueKind == JsonValueKind.Null), $"curve \"{text}\" is read by one side only");
    if (curve is null || values.ValueKind == JsonValueKind.Null) continue;
    int i = -4;
    foreach (var value in values.EnumerateArray()) Near(curve.At(i * 0.5f), value.GetSingle(), $"curve \"{text}\" at {i++ * 0.5f}");
}

PathWeights[] weights = [new(0.1f, 0.1f, 0.1f, 0.1f, 0.6f), new(0.5f, 0.4f, 0.3f, 0.2f, 0.1f)];
foreach (var r in Rows("path")) Near(Mastery.Path(weights[(int)r[0]], r[1], r[2], r[3], r[4], r[5]), r[6], "path " + string.Join(" ", r));

float[] ranks = [20, 40, 60, 75, 90], least = [0, 0, 40, 60, 80];
foreach (var r in Rows("rank"))
{
    int count = (int)r[0], rank = Mastery.Rank(r[1], ranks.AsSpan(0, count), 5);
    Check(rank == r[3] && Mastery.CapRank(rank, r[2], least.AsSpan(0, count)) == r[4], "rank " + string.Join(" ", r));
}
foreach (var r in Rows("speed"))
{
    Near(Mastery.Speed(r[0], r[1], 0.85f, 50, r[2], 0.15f), r[3], "speed " + string.Join(" ", r));
    Near(Mastery.Clumsiness(12, 0.2f, r[0]), r[4], "clumsiness " + r[0]);
}
foreach (var r in Rows("load"))
{
    Near(Mastery.Overload(r[0]), r[1], "overload " + r[0]);
    Near(Mastery.OverloadFactor(r[1], 0.25f), r[2], "overload factor " + r[1]);
    Near(Mastery.ArmourFactor(r[0], 0.4f), r[3], "armour factor " + r[0]);
}
Check(Mastery.Overload(float.NaN) == 0 && Mastery.ArmourFactor(float.NaN, 0) == 1, "a value that is not a number");

var weapons = Rows("weapons").Select(r => (Facts: new WeaponFacts((int)r[0], (WeaponRecord)(int)r[1], r[2] != 0, r[3] != 0), OneHanded: r[4] != 0)).ToArray();
foreach (var (facts, one) in weapons) Check(Pair.OneHanded(facts) == one, $"one-handed {facts}");
foreach (var r in Rows("pairs"))
{
    var (a, b) = (weapons[(int)r[0]].Facts, weapons[(int)r[1]].Facts);
    var verdict = Pair.Judge(a, b, r[2] != 0, (PairAnswer)(int)r[3]);
    Check((int)verdict.Reason == r[4] && verdict.NeedsButton == (r[5] != 0), $"pair {a} {b} {r[2]} {r[3]}: {verdict}");
}

// The tables: every value is readable, inside its range, and names what exists.
Check(SettingTable.All.Select((s, i) => (int)s.Id == i).All(x => x), "settings are in the order of their ids");
Check(ClipTable.All.Select((c, i) => (int)c.Id == i).All(x => x), "clips are in the order of their ids");
foreach (var c in ClipTable.All) Check(!c.OwnTravel || c.BaseTrack is not null, $"{c.Id}: its own root leads nowhere and no vanilla clip carries the fighter");
foreach (var s in SettingTable.All)
{
    var numbers = s.Type switch
    {
        SettingType.Curve => s.Default.Split(',').Select(p => p.Split(':')[1]),
        SettingType.Text => [],
        _ => s.Default.Split(','),
    };
    Check(numbers.All(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture) is var v
        && (s.Type == SettingType.Bool ? v is 0 or 1 : v >= s.Low && v <= s.High)), $"{s.Id}: the default {s.Default} is out of range");
    Check(s.Type != SettingType.Curve || Curve.Parse(s.Default) is not null, $"{s.Id}: not a curve");
    Check(s.IniKey == "" || IniKeys.Known.Contains($"{s.IniSection}.{s.IniKey}"), $"{s.Id}: unknown ini key");
}
foreach (var m in MenuTable.Entries.Where(m => m.IniKey is not null))
    Check(IniKeys.Known.Contains($"{m.IniSection}.{m.IniKey}"), $"menu row {m.IniSection}.{m.IniKey}: unknown ini key");
foreach (var c in ClipTable.All) Check(IniKeys.Known.Contains("Animations." + c.Switch), $"{c.Id}: unknown switch {c.Switch}");

Rules.Run(Check);

Console.WriteLine($"{checks} checks, {failed} failed; {SettingTable.All.Count} settings, {MenuTable.Entries.Count(m => m.IniKey is not null)} menu rows, "
    + $"{IniKeys.Known.Count} ini keys, {ClipTable.All.Count} clips");
return failed == 0 ? 0 : 1;
