using System.Globalization;

namespace Nitoryu.Core;

/// <summary>A game record's own fields. Null: the record does not have the field.</summary>
public interface IRecordFields
{
    string Id { get; }
    int? Int(string key);
    float? Float(string key);
    bool? Bool(string key);
    string? Text(string key);
}

/// <summary>How the arms carry a move: the field <c>nitoryu arms</c>.</summary>
public enum ArmsMode { ByKind, Mirrored, Both, MainOnly }

/// <summary>One attack of ours, or of a mod that marked its COMBAT_TECHNIQUE with the <c>nitoryu ...</c> fields.</summary>
/// <param name="Technique">Its place in the game's list of techniques.</param>
/// <param name="Number">Of the record in Nitoryu.mod; 0 for another mod's.</param>
public sealed record Move(int Technique, int Number, string Id, MoveKind Kind)
{
    public ArmsMode Arms { get; init; }
    public Clip? Clip { get; init; }
    /// <summary>Its clip is switched on.</summary>
    public bool ClipOn { get; init; }
    public bool NeedsClip { get; init; }
    /// <summary>Each blow is followed by one of the second blade.</summary>
    public bool Echo { get; init; }
    /// <summary>The chance per pick once everything else fits (finishers and openers).</summary>
    public float Roll { get; init; } = 1;
    public double CooldownMs { get; init; }
    /// <summary>An opener starts between these distances, counted from the end of the fighter's reach.</summary>
    public float MinGap { get; init; }
    public float MaxGap { get; init; }
    /// <summary>The record's <c>chance</c>: the higher goes first among finishers and among openers.</summary>
    public float Priority { get; init; }
    public float Weight { get; init; } = 1;
    /// <summary>The weight from rank 3; below 0 the same as <see cref="Weight"/>.</summary>
    public float WeightHigh { get; init; } = -1;
    public bool BaseStrike { get; init; }
    /// <summary>A strike of the right blade alone.</summary>
    public bool MainHand { get; init; }
    /// <summary>A bit per weapon category the move is for, 0: every pair.</summary>
    public uint Weapons { get; init; }
    /// <summary>The Path the move needs.</summary>
    public float MinSkill { get; init; }
    public float Distance { get; init; }
    /// <summary>The record whose timing it follows, "" for its own.</summary>
    public string TimingFrom { get; init; } = "";
    /// <summary>Its place among the moves with a cooldown, -1 without one.</summary>
    public int Cooldown { get; init; } = -1;
    /// <summary>Switched on in the settings.</summary>
    public bool On { get; init; } = true;

    /// <summary>Both blades strike.</summary>
    public bool Twin => Kind is MoveKind.Twin or MoveKind.Finisher or MoveKind.Opener;
    /// <summary>Never an ordinary strike: gated by rank and Dual Wielding.</summary>
    public bool Special => Kind is MoveKind.Finisher or MoveKind.Opener;

    public bool ForPair(int main, int off) => Weapons == 0 || Has(main) && Has(off);

    bool Has(int category) => category is >= 0 and < 32 && (Weapons & 1u << category) != 0;
}

/// <summary>Every move of the loaded mods, with the player's switches and numbers from Nitoryu.ini.</summary>
public sealed class MoveBook
{
    const string File = "-Nitoryu.mod";
    const int Dash = 10, Spin = 12, BigChop = 49, SpinRank = 4, SpecialsMost = 12;

    readonly Dictionary<int, Move> _byTechnique = [];

    /// <param name="techniques">The game's techniques in its order; <c>Private</c>: no weapon draws it by itself.</param>
    public MoveBook(IEnumerable<(int Index, IRecordFields Fields, bool Private)> techniques, IniFile ini)
    {
        int cooldowns = 0;
        foreach (var (index, fields, isPrivate) in techniques)
        {
            if (Describe(index, fields, ini) is not { } move) continue;
            if (!isPrivate)
            {
                Ignored.Add(move.Id);   // the game would draw it for one-handed fighters too
                continue;
            }
            if (move.CooldownMs > 0) move = move with { Cooldown = cooldowns++ };
            _byTechnique[index] = move;
        }
        Cooldowns = cooldowns;
        All = [.. _byTechnique.Values];
        // Stable: equal ones keep the game's order, as they do in the original.
        var specials = All.Where(m => m.Special).OrderByDescending(m => m.Priority).ThenBy(m => m.MaxGap).Take(SpecialsMost).ToArray();
        Finishers = [.. specials.Where(m => m.Kind == MoveKind.Finisher)];
        Openers = [.. specials.Where(m => m.Kind == MoveKind.Opener)];
        LongDash = Openers.FirstOrDefault(m => m.Number == Dash);
    }

    public IReadOnlyList<Move> All { get; }
    public IReadOnlyList<Move> Finishers { get; }
    public IReadOnlyList<Move> Openers { get; }
    /// <summary>The Dash slash, whose cooldown every long dash shares.</summary>
    public Move? LongDash { get; }
    public int Cooldowns { get; }
    /// <summary>Records marked as moves that kept a weapon flag.</summary>
    public List<string> Ignored { get; } = [];

    /// <summary>Null for a technique that is not a move.</summary>
    public Move? Of(int technique) => _byTechnique.GetValueOrDefault(technique);

    /// <summary>The fighter may use it at all: on, the Path high enough, its clip on when it needs one.</summary>
    public static bool Available(Move move, in Stance s) =>
        move.On && s.Path >= move.MinSkill && (move.Number != Spin || s.Rank >= SpinRank) && !(move.NeedsClip && move.Clip is not null && !move.ClipOn);

    /// <summary>[Animations] key, else the older [Test] key, else on.</summary>
    public static bool ClipIsOn(Clip clip, IniFile ini) =>
        ini.On("Animations", clip.Switch, clip.Switch == "x_cut" ? ini.On("Animations", "cross_finisher", OldSwitch(clip, ini)) : OldSwitch(clip, ini));

    static bool OldSwitch(Clip clip, IniFile ini)
    {
        foreach (var (old, now) in IniKeys.Retired)
            if (now == "Animations." + clip.Switch && ini.Text("Test", old["Test.".Length..]) is not null) return ini.On("Test", old["Test.".Length..]);
        return true;
    }

    static Move? Describe(int index, IRecordFields f, IniFile ini)
    {
        if (f.Int("nitoryu move") is not (>= (int)MoveKind.Single and <= (int)MoveKind.Opener and var kind)) return null;
        int number = f.Id.EndsWith(File, StringComparison.Ordinal) && int.TryParse(f.Id[..^File.Length], out int n) ? n : 0;
        var clip = f.Text("nitoryu clip") is { Length: > 0 } name ? ClipTable.All.FirstOrDefault(c => c.Name == name) : null;
        double cooldown = Math.Max(0, f.Int("nitoryu cooldown ms") ?? 0);
        string? key = number switch { Dash => "dash_cooldown_ms", Spin => "spin_cooldown_ms", BigChop => "big_chop_cooldown_ms", _ => null };
        if (key is not null && ini.Number("Moves", key) is >= 0 and var own) cooldown = own;
        float least = f.Float("min skill") ?? 0;
        if (number == Spin && ini.Number("Moves", "spin_min_skill") is >= 0 and var spin) least = (float)spin;
        int arms = f.Int("nitoryu arms") ?? 0;
        return new Move(index, number, f.Id, (MoveKind)kind)
        {
            Arms = Enum.IsDefined((ArmsMode)arms) ? (ArmsMode)arms : ArmsMode.ByKind,
            Clip = clip,
            ClipOn = clip is not null && ClipIsOn(clip, ini),
            NeedsClip = f.Bool("nitoryu needs clip") ?? false,
            Echo = f.Bool("nitoryu echo") ?? false,
            Roll = Math.Clamp(f.Float("nitoryu roll") ?? 1, 0, 1),
            CooldownMs = cooldown,
            MinGap = f.Float("nitoryu min gap") ?? 0,
            MaxGap = f.Float("nitoryu max gap") ?? 0,
            Priority = f.Float("chance") ?? 1,
            Weight = Math.Max(0, f.Float("nitoryu weight") ?? 1),
            WeightHigh = f.Float("nitoryu weight high") ?? -1,
            BaseStrike = f.Bool("nitoryu base strike") ?? false,
            MainHand = (f.Bool("use R arm") ?? false) && !(f.Bool("use L arm") ?? true),
            Weapons = Categories(f.Text("nitoryu move weapons") ?? ""),
            MinSkill = least,
            Distance = f.Float("attack distance") ?? 0,
            TimingFrom = f.Text("nitoryu timing from") ?? "",
            On = number switch { Dash => ini.On("Moves", "dash_slash"), Spin => ini.On("Moves", "spin"), _ => true },
        };
    }

    static uint Categories(string text)
    {
        uint bits = 0;
        foreach (string item in new string([.. text.Select(c => char.IsAsciiDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(item, CultureInfo.InvariantCulture, out int value) && value < 32) bits |= 1u << value;
        return bits;
    }
}
