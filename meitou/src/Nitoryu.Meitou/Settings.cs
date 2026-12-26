using System.Globalization;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation.Combat;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>A game record as the core reads it: only fields the record really has.</summary>
internal sealed class Fields(GameRecord record) : IRecordFields
{
    public string Id => record.StringId;
    public int? Int(string key) => record.Ints.TryGetValue(key, out int v) ? v : null;
    public float? Float(string key) => record.Floats.TryGetValue(key, out float v) && float.IsFinite(v) ? v : Int(key);
    public bool? Bool(string key) => record.Bools.TryGetValue(key, out bool v) ? v : null;
    public string? Text(string key) => record.Strings.TryGetValue(key, out var v) ? v : null;
}

/// <summary>What the pair rules read of one weapon record.</summary>
/// <param name="Bare">Its bare blade can be shown in the left hand.</param>
internal sealed record WeaponTraits(WeaponFacts Facts, float Length, bool Bare, float OffHandDamage, float Training);

/// <summary>Everything the player and other mods can set, read at start and after a change on the settings page.</summary>
internal sealed record Settings(Options Options, IReadOnlyDictionary<string, WeaponTraits> Weapons, Authored Authored)
{
    const string Allow = "51-Nitoryu.mod", Refuse = "52-Nitoryu.mod";

    /// <param name="changes">What the player set in the game, over the file: "Section.key" and its value.</param>
    internal static Settings Read(GameDatabase db, string folder, IReadOnlyDictionary<string, string>? changes = null)
    {
        var constants = db.OfType(FcsRecordType.Constants).FirstOrDefault(r => r.StringId == "110-gamedata.quack");
        var ini = IniFile.Read(Path.Combine(folder, "Nitoryu.ini"));
        var options = new Options(changes is { Count: > 0 } ? ini.With(changes) : ini, s => constants is null ? null : Value(constants, s));
        return new(options, ReadWeapons(db, options), new Authored(db, options.Ini));
    }

    static string? Value(GameRecord r, Setting s) => s.Type switch
    {
        SettingType.Curve or SettingType.List or SettingType.Text => r.Strings.TryGetValue(s.FcsKey, out var text) ? text : null,
        SettingType.Bool => r.Bools.TryGetValue(s.FcsKey, out bool on) ? on ? "1" : "0" : null,
        _ => r.Floats.TryGetValue(s.FcsKey, out float f) ? f.ToString("G9", CultureInfo.InvariantCulture)
            : r.Ints.TryGetValue(s.FcsKey, out int i) ? i.ToString(CultureInfo.InvariantCulture) : null,
    };

    static Dictionary<string, WeaponTraits> ReadWeapons(GameDatabase db, Options options)
    {
        var rules = new StanceRules(options);
        HashSet<string> Listed(string vendor) => db.Find(vendor)?.GetReferences("weapons").Select(r => r.TargetStringId).ToHashSet() ?? [];
        var (allowed, refused) = (Listed(Allow), Listed(Refuse));
        var (iniAllow, iniRefuse) = (options.Ini.Ids("Weapons", "allow"), options.Ini.Ids("Weapons", "refuse"));
        var weapons = new Dictionary<string, WeaponTraits>();
        foreach (var record in db.OfType(FcsRecordType.Weapon))
        {
            string id = record.StringId;
            var data = WeaponData.From(record);
            var fields = new Fields(record);
            var own = iniRefuse.Contains(id) ? WeaponRecord.Refused : iniAllow.Contains(id) ? WeaponRecord.Allowed
                : fields.Int("nitoryu dual wield") switch
                {
                    1 => WeaponRecord.Allowed,
                    2 => WeaponRecord.Refused,
                    _ => refused.Contains(id) ? WeaponRecord.Refused : allowed.Contains(id) ? WeaponRecord.Allowed : WeaponRecord.ByCategory,
                };
            weapons[id] = new(new WeaponFacts(data.SkillCategory, own, Fighter.NeedsBothArms(data), rules.Allows(data.SkillCategory)),
                fields.Float("nitoryu pair length") is > 0 and var length ? length : data.Length, record.GetPath("bare sword").Length > 0,
                Math.Max(0, fields.Float("nitoryu off hand damage") ?? 1), Math.Max(0, fields.Float("nitoryu dual wielding xp") ?? 1));
        }
        return weapons;
    }
}

/// <summary>
/// The characters and factions a mod or the player set up. For a record the ini wins over its own fields, the fields over the lists of Nitoryu.mod
/// (the way without FCS Extended). A character's record wins over its faction's.
/// </summary>
internal sealed class Authored
{
    static readonly string[] Lists = ["squad", "squad2", "leader", "choosefrom list", "faction"];
    static readonly (string Record, float Skill)[] Vendors =
        [("11-Nitoryu.mod", -1), ("23-Nitoryu.mod", 40), ("24-Nitoryu.mod", 60), ("25-Nitoryu.mod", 80), ("26-Nitoryu.mod", 100)];

    readonly Dictionary<string, float> _skill = [], _path = [];
    readonly HashSet<string> _named = [];

    internal Authored(GameDatabase db, IniFile ini)
    {
        foreach (var (vendor, usual) in Vendors)
        {
            if (db.Find(vendor) is not { } record) continue;
            foreach (string list in Lists)
            {
                foreach (var entry in record.GetReferences(list))
                {
                    var (skill, path) = (entry.Values.Value0, entry.Values.Value1);
                    _named.Add(entry.TargetStringId);
                    float own = list != "faction" && skill >= 2 ? skill : usual;
                    if (own >= 0) Raise(_skill, entry.TargetStringId, own);
                    if (list.StartsWith("squad", StringComparison.Ordinal) && path >= 1) Raise(_path, entry.TargetStringId, path);
                }
            }
        }
        foreach (var record in db.OfType(FcsRecordType.Character).Concat(db.OfType(FcsRecordType.Faction)))
        {
            var fields = new Fields(record);
            if (fields.Bool("nitoryu dual wielder") == true) _named.Add(record.StringId);
            if (fields.Float("nitoryu dual wielding") is >= 0 and var skill) _skill[record.StringId] = skill;
            if (fields.Float("nitoryu path") is >= 0 and var path) _path[record.StringId] = path;
        }
        _named.UnionWith(ini.Ids("NPC", "opt_in"));
        foreach (var (id, value) in ini.IdValues("NPC", "skill")) _skill[id] = value;
        foreach (var (id, value) in ini.IdValues("NPC", "path")) _path[id] = value;
    }

    static void Raise(Dictionary<string, float> values, string id, float value) => values[id] = Math.Max(value, values.GetValueOrDefault(id, -1));

    /// <summary>Dual Wielding set for the character, below 0 when nobody did. So is <see cref="Path"/>.</summary>
    internal float Skill(string character, string? faction) => Of(_skill, character, faction);

    internal float Path(string character, string? faction) => Of(_path, character, faction);

    internal bool Named(string character, string? faction) => _named.Contains(character) || faction is not null && _named.Contains(faction);

    static float Of(Dictionary<string, float> values, string character, string? faction) =>
        values.TryGetValue(character, out float own) ? own : faction is not null && values.TryGetValue(faction, out float shared) ? shared : -1;
}
