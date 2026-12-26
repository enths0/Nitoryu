using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>One weapon of a pair: the thing in the hand and what the rules know of its record.</summary>
internal readonly record struct Blade(WeaponInstance Weapon, WeaponTraits Traits);

/// <summary>What the port knows of one character. Written in the serial phases; a fighter's own pick is written by the thread that runs it.</summary>
internal sealed class Duelist
{
    internal required CharacterId Id { get; init; }
    internal ulong Key { get; init; }

    // --- the player's switches and the highest rank, kept in the save ---
    internal bool Off, AnyWeapon;
    internal int? RankSeen;

    // --- the stance ---
    internal Stance Stance = Stance.None(StanceReason.Layout);
    internal Blade Main, Second;
    internal PairShape Shape;
    /// <summary>What another mod's pair rule said of the pair.</summary>
    internal PairTuning Tuning = PairTuning.Plain;
    internal Duels.Told? Told;
    /// <summary>The finisher or opener it just started, until the other mods are told.</summary>
    internal Move? Special;
    /// <summary>The second blade leaves the hip, not the back.</summary>
    internal bool FromHip;
    /// <summary>What the stance adds to the two ratings now.</summary>
    internal float AttackShift, DefenceShift;

    // --- one weapon in the left hand ---
    /// <summary>The right arm is out and the fighter may go on with the left one; it does while a weapon that allows it is drawn.</summary>
    internal bool LeftHanded, FightsLeft;
    /// <summary>The weapon it does it with and Dual Wielding after load and armour.</summary>
    internal Blade LeftBlade;
    internal float LeftSkill;

    /// <summary>What a pair dummy taught since the last tick, and the dummy's limit.</summary>
    internal float Drilled, DrillCap;

    /// <summary>For the inventory and the stats window. Only the player's characters have one.</summary>
    internal Sheet? Sheet;

    // --- what the pair was read from ---
    internal Fighter? Read;
    internal WeaponInstance? Held;
    internal bool Drawn;
    internal WeaponInstance? BackSecond;
    internal bool Paired;
    internal float ArmourCut;

    /// <summary>The fight so far. Null until something happened that has to be remembered.</summary>
    internal FightMemory? Memory;
    /// <summary>The strikes of the last pick, not yet in the shared tally.</summary>
    internal (int Rank, int First, int Second) Played = (0, -1, -1);

    // --- for the drawing only: the ticks of the last parry, blocked hit and hit taken ---
    internal long ParryTick = -1, BlockTick = -1, StruckTick = -1;
    internal bool ParryBehind, BlockBehind;
    internal int EventDirection = Cut.Unknown;
    /// <summary>A draw or a sheathe with both blades. Null until the pair was seen.</summary>
    internal HandsClock? Hands;
    internal CharacterId Foe;
    /// <summary>Another mod plays a move on the body now, and the time in ms up to which it counts as driving it.</summary>
    internal bool Foreign;
    internal double ForeignUntil = double.NegativeInfinity, RunSince = -1;

    internal bool Dual => Stance.Dual;
    /// <summary>The fighter's blows are ours to follow.</summary>
    internal bool Ours => Dual || FightsLeft;
}
