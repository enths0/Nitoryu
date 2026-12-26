namespace Nitoryu.Core;

/// <summary>The WEAPON field <c>nitoryu dual wield</c>.</summary>
public enum WeaponRecord { ByCategory, Allowed, Refused }

/// <summary>What another mod's rule said about the pair.</summary>
public enum PairAnswer { Default, Allow, Refuse, AllowTwoHanded }

public enum PairReason { Dual, WeaponRefused, ModRefused, TypeNotAllowed, TwoHandedOnly }

/// <param name="Category">The game's weapon category.</param>
/// <param name="CategoryAllowed">On the allow-list of the settings.</param>
public readonly record struct WeaponFacts(int Category, WeaponRecord Record, bool TwoHandedOnly, bool CategoryAllowed);

/// <param name="NeedsButton">Refused with the any-weapon switch off, allowed with it on.</param>
public readonly record struct PairVerdict(PairReason Reason, bool NeedsButton)
{
    public bool Allowed => Reason == PairReason.Dual;
}

/// <summary>May these two weapons fight as a pair: one decision for the stance, the buttons, the stats and left-hand fighting.</summary>
public static class Pair
{
    public const int Blunt = 2, Hackers = 4;

    /// <param name="anyWeapon">The character's any-weapon switch: it lets in blunt weapons and hackers, never a two-handed weapon.</param>
    public static PairVerdict Judge(in WeaponFacts a, in WeaponFacts b, bool anyWeapon, PairAnswer answer) => new(Decide(a, b, anyWeapon, answer),
        Decide(a, b, false, answer) != PairReason.Dual && Decide(a, b, true, answer) == PairReason.Dual);

    /// <summary>One weapon on its own, for left-hand fighting.</summary>
    public static bool OneHanded(in WeaponFacts w) => w.Record != WeaponRecord.Refused && LetIn(w, false) && !w.TwoHandedOnly;

    // The first match decides: a weapon's own record, a mod's refusal, the types, two hands.
    static PairReason Decide(in WeaponFacts a, in WeaponFacts b, bool anyWeapon, PairAnswer answer)
    {
        if (a.Record == WeaponRecord.Refused || b.Record == WeaponRecord.Refused) return PairReason.WeaponRefused;
        if (answer == PairAnswer.Refuse) return PairReason.ModRefused;
        if (answer is not (PairAnswer.Allow or PairAnswer.AllowTwoHanded) && !(LetIn(a, anyWeapon) && LetIn(b, anyWeapon))) return PairReason.TypeNotAllowed;
        return answer != PairAnswer.AllowTwoHanded && (a.TwoHandedOnly || b.TwoHandedOnly) ? PairReason.TwoHandedOnly : PairReason.Dual;
    }

    static bool LetIn(in WeaponFacts w, bool anyWeapon) =>
        w.Record == WeaponRecord.Allowed || w.CategoryAllowed || anyWeapon && w.Category is Blunt or Hackers;
}
