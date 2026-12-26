namespace Nitoryu.Core;

/// <summary>Why a fighter does or does not fight with two blades. The order is the order of the checks.</summary>
public enum StanceReason
{
    Dual, Off, RaceRefused, Layout, NotDrawn, HandsNotInPair, WeaponRefused, ModRefused, TypeNotAllowed, TwoHandedOnly, NoBareMesh, Arm, ToggledOff,
    NpcOff, NpcNotOptedIn, NpcDexterity, NpcSkill, NpcStrength,
}

/// <summary>What the rules read of a fighter who holds an allowed pair.</summary>
/// <param name="Attack">Melee attack as the game counts it in a fight, without our changes. So is <paramref name="Defence"/>.</param>
/// <param name="Ambidexterity">Dual Wielding as trained; the factors of load and armour come on top.</param>
/// <param name="AuthoredPath">A Path a mod or the player set for this character, below 0 when none.</param>
public readonly record struct StanceFacts(bool Player, bool OptedIn, float SkillMain, float SkillOff, float Dexterity, float Strength, float Attack,
    float Defence, float WeightMain, float WeightOff, float Ambidexterity, float LoadFactor, float ArmourFactor, float AuthoredPath);

/// <summary>A fighter's stance and every number the fight takes from it.</summary>
/// <param name="Path">The Path, 0-100.</param>
/// <param name="Rank">The rank in force; <paramref name="RankByPath"/> is what the Path alone gives.</param>
/// <param name="Effective">Dual Wielding after load and armour.</param>
/// <param name="Clumsy">Points off Melee Attack and Defence. <paramref name="Divided"/>: more off Defence alone.</param>
public readonly record struct Stance(StanceReason Reason, float Path, int Rank, int RankByPath, float SkillMain, float SkillOff, float Effective,
    float Clumsy, float Divided, float SpeedFactor, float Weight)
{
    public bool Dual => Reason == StanceReason.Dual;

    public static Stance None(StanceReason reason) => new(reason, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0);
}

public enum NpcMode { All, Authored, Off }

/// <summary>The rules of the two-blade stance, read from the settings once.</summary>
public sealed class StanceRules
{
    public const int Ranks = 5;
    const int Heavy = 3, Bow = 6, Polearms = 8, Categories = 10;

    readonly Options _options;
    readonly float[] _thresholds, _least;
    readonly bool[] _categories = new bool[Categories];
    readonly int _npcRank;
    readonly int _forcedRank;
    readonly float _offHandTest;

    public StanceRules(Options options)
    {
        _options = options;
        _thresholds = options.List(SettingId.TierDp).ToArray();
        _least = options.List(SettingId.TierMinAmbi).ToArray();
        foreach (float value in options.List(SettingId.WeaponCategories))
            if ((int)value is >= 0 and < Categories and not (Heavy or Bow or Polearms)) _categories[(int)value] = true;
        Mode = options.Text(SettingId.NpcMode) switch { "off" => NpcMode.Off, "authored" => NpcMode.Authored, _ => NpcMode.All };
        _npcRank = Math.Clamp(options.I(SettingId.NpcMaxTier), 0, Ranks);
        int forced = (int)(options.Ini.Number("Test", "force_tier") ?? 0);
        _forcedRank = forced is >= 1 and <= Ranks ? forced : 0;
        _offHandTest = Math.Min(1, (float)(options.Ini.Number("Test", "follow_up_chance") ?? -1));
    }

    public NpcMode Mode { get; }

    /// <summary>The settings let this weapon category into a pair.</summary>
    public bool Allows(int category) => (uint)category < Categories && _categories[category];

    public int RankOf(float path) => Mastery.Rank(path, _thresholds, Ranks);

    /// <summary>The Path a rank starts at (1-5); out of reach when the settings do not name it.</summary>
    public float Threshold(int rank) => rank >= 1 && rank <= _thresholds.Length ? _thresholds[rank - 1] : 1000;

    /// <summary>The effective Dual Wielding a rank needs.</summary>
    public float LeastDualWielding(int rank) => rank >= 1 && rank <= _least.Length ? _least[rank - 1] : 0;

    public Stance Judge(in StanceFacts f)
    {
        var o = _options;
        float skill = Math.Min(f.SkillMain, f.SkillOff);
        float weight = o.F(SettingId.WeightMult) * (f.WeightMain + f.WeightOff);
        if (!f.Player)
        {
            if (Mode == NpcMode.Off) return Stance.None(StanceReason.NpcOff);
            if (Mode == NpcMode.Authored && !f.OptedIn) return Stance.None(StanceReason.NpcNotOptedIn);
            if (!f.OptedIn)
            {
                if (f.Dexterity < o.F(SettingId.NpcMinDex)) return Stance.None(StanceReason.NpcDexterity);
                if (skill < o.F(SettingId.NpcMinSkill)) return Stance.None(StanceReason.NpcSkill);
                if (f.Strength < o.F(SettingId.NpcStrShare) * weight) return Stance.None(StanceReason.NpcStrength);
            }
        }
        float effective = f.Ambidexterity * f.LoadFactor * f.ArmourFactor;
        float dexterity = Math.Clamp(f.Dexterity, 0, 100);
        float path = PathOf(skill, f.Dexterity, f.Attack, f.Defence, effective);
        // A set Path raises the counted one, and its own rank stands above the caps: a mod's master is a master.
        float authored = Math.Min(f.AuthoredPath, 100);
        int authoredRank = authored >= 0 ? RankOf(authored) : 0;
        path = Math.Max(path, authored);
        if (_forcedRank > 0) path = Math.Max(path, Threshold(_forcedRank));
        int byPath = RankOf(path);
        int rank = Mastery.CapRank(byPath, effective, _least);
        if (!f.Player && !f.OptedIn) rank = Math.Min(rank, _npcRank);
        rank = Math.Max(Math.Max(rank, authoredRank), _forcedRank);
        return new Stance(StanceReason.Dual, path, rank, byPath, f.SkillMain, f.SkillOff, effective,
            Mastery.Clumsiness(o.F(SettingId.Clumsy0), o.F(SettingId.ClumsySlope), path), o.DividedGuard(rank),
            Mastery.Speed(path, dexterity, o.F(SettingId.Speed0), o.F(SettingId.SpeedFullDp), o.F(SettingId.SpeedFrom),
                Math.Max(0, o.F(SettingId.SpeedBonus))), weight);
    }

    public float PathOf(float lowerSkill, float dexterity, float attack, float defence, float effective) => Mastery.Path(
        new PathWeights(_options.F(SettingId.WSkill), _options.F(SettingId.WDex), _options.F(SettingId.WAttack), _options.F(SettingId.WDefence),
            _options.F(SettingId.WAmbi)), lowerSkill, dexterity, attack, defence, effective);

    /// <summary>The skill our moves are drawn with: the Path, held under the next rank's moves while a cap holds the rank.</summary>
    public float PoolSkill(in Stance s) => s.Rank >= s.RankByPath || s.Rank >= Ranks ? s.Path : Math.Min(s.Path, Threshold(s.Rank + 1) - 0.01f);

    /// <summary>How often the second blade strikes.</summary>
    public float OffHandShare(float path) =>
        _offHandTest >= 0 ? _offHandTest : path < Threshold(1) ? 0 : _options.At(SettingId.OffHandShare, path);

    /// <summary>The cut of Dual Wielding for the load (from the game's encumbrance factor).</summary>
    public float LoadFactor(float encumbrance) => Mastery.OverloadFactor(Mastery.Overload(encumbrance), _options.F(SettingId.OverloadFloor));

    public float ArmourFactor(float cut) => Mastery.ArmourFactor(cut, _options.F(SettingId.ArmourFloor));

    /// <summary>
    /// An attack or block rate of the game with Dexterity counted higher and the stance's factor. A bonus stops at the cap; a rate the game or
    /// another mod already put above the cap stays.
    /// </summary>
    /// <param name="skill">The rating the game counted the rate from.</param>
    public float Rate(float game, in Stance s, float dexterity, float skill, bool block, float flowFactor = 1, float flowCap = 0)
    {
        var (low, high) = block ? (0.6f, 4f) : (0.8f, 1.2f);
        float Raw(float bonus) => Math.Clamp((0.6f * dexterity * (1 + bonus) + 0.4f * skill) * 0.01f, low, high);
        float bonus = Math.Clamp(_options.F(SettingId.DexBonus), 0, 1);
        float plain = Raw(0), with = Raw(bonus);
        if (with > plain) game = Math.Min(game * with / plain, Math.Max(high, game));
        float factor = s.SpeedFactor * flowFactor;
        if (factor <= 1) return game * factor;
        float cap = Math.Max(0.1f, _options.F(block ? SettingId.DualBlockCap : SettingId.DualAttackCap)) + flowCap;
        return Math.Min(game * factor, Math.Max(cap, game));
    }
}

/// <summary>How two blades of a pair relate by length.</summary>
public enum PairShape { Plain, LongShort, Equal }

public static class Blades
{
    public static PairShape Shape(Options o, float main, float off)
    {
        if (!o.On(SettingId.PairOn) || !(main > 0) || !(off > 0)) return PairShape.Plain;
        float ratio = Math.Min(main, off) / Math.Max(main, off);
        return ratio <= o.F(SettingId.PairShortRatio) ? PairShape.LongShort : ratio >= o.F(SettingId.PairEqualRatio) ? PairShape.Equal : PairShape.Plain;
    }

    /// <summary>What the second weapon adds to Melee Attack.</summary>
    public static float AttackBonus(Options o, int attack, int indoors, bool inside) =>
        o.F(SettingId.OffWeaponBonusShare) * (attack + (inside ? indoors : 0));

    /// <summary>What it adds to Melee Defence: its own bonus in full when the two are of different types.</summary>
    public static float DefenceBonus(Options o, int defence, int indoors, bool inside, bool mixed)
    {
        float usual = o.F(SettingId.OffWeaponBonusShare), full = o.F(SettingId.PairMixedDefence);
        float share = defence > 0 && mixed && o.On(SettingId.PairOn) && full > usual ? full : usual;
        return share * defence + (inside ? usual * indoors : 0);
    }
}
