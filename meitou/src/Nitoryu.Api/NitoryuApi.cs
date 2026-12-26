using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace Nitoryu.Api;

/// <summary>
/// What Nitoryu offers other code mods: <c>context.Dependency&lt;INitoryu&gt;("enths0.nitoryu")</c>. The manual is docs/api.md.
/// Members are only ever added; check <see cref="Version"/> for what a newer one brought.
/// </summary>
public interface INitoryu
{
    /// <summary>1 for this set of members.</summary>
    int Version { get; }

    /// <summary>The state of a character; null for an animal or somebody Nitoryu has not seen yet. Simulation code only, any phase.</summary>
    DuelistInfo? Info(World world, CharacterId character);

    /// <summary>A setting as it is in force, by its FCS key ("nitoryu weapon categories"). Null: there is no such key.</summary>
    string? Setting(string fcsKey);

    /// <summary>
    /// Calls <paramref name="heard"/> for every event, in the simulation, in the serial part of the tick after it happened. The same save gives the
    /// same events in the same order.
    /// </summary>
    /// <param name="owner">Your mod's name, for the log.</param>
    void Subscribe(string owner, Action<World, DuelEvent> heard);

    /// <summary>
    /// Adds a word on which two weapons pair. A weapon its own record refuses never pairs; then the first <see cref="PairWord.Refuse"/> decides, then
    /// the first rule that allows, then Nitoryu's own rule. The rule must be pure and quick: it is asked again and again, also for sheathed weapons.
    /// </summary>
    void AddPairRule(string owner, Func<PairQuery, PairDecision> rule);

    /// <summary>
    /// Adds a word on which moves a pair may use. The first <see cref="MoveWord.Refuse"/> decides, then an <see cref="MoveWord.Allow"/>, then the
    /// record's own <c>nitoryu move weapons</c>. Asked many times per attack, on several threads at once: it must be pure and must not write anything.
    /// </summary>
    void AddMoveFilter(string owner, Func<MoveQuery, MoveWord> filter);
}

/// <summary>Why a character does not fight with two weapons now. The numbers are those of the C++ API.</summary>
public enum NotDual
{
    /// <summary>It does.</summary>
    Dual = 0,
    /// <summary>A reason this version has no name for.</summary>
    Other = 1,
    /// <summary>Nothing in the hands.</summary>
    NotDrawn = 2,
    /// <summary>Not two weapons on the back, or one on the back and one on the hip.</summary>
    Layout = 3,
    /// <summary>The weapon in the hands is not one of the two.</summary>
    HandsNotInPair = 4,
    /// <summary>A weapon's own record keeps it out of pairs.</summary>
    WeaponRefused = 5,
    /// <summary>A weapon category that does not pair.</summary>
    TypeNotAllowed = 6,
    /// <summary>A heavy weapon, a polearm or a bow.</summary>
    TwoHandedOnly = 7,
    /// <summary>The second weapon has no mesh for the left hand.</summary>
    NoBareMesh = 8,
    /// <summary>An arm is lost or crippled.</summary>
    Arm = 9,
    /// <summary>The player switched the stance off for this character.</summary>
    ToggledOff = 10,
    /// <summary>The race's record says no.</summary>
    RaceRefused = 11,
    /// <summary>Below the minimums for an NPC, not opted in, or NPCs are off.</summary>
    Npc = 12,
    /// <summary>A mod's pair rule refused the pair.</summary>
    ModRefused = 14,
}

/// <summary>A character's state.</summary>
/// <param name="Dual">It fights with two weapons right now.</param>
/// <param name="Rank">0 to 5, after the caps; 0 when not dual. <paramref name="PathRank"/>: the rank the Path alone gives.</param>
/// <param name="Path">0 to 100; 0 when not dual.</param>
/// <param name="DualWielding">The skill as the stats window shows it. <paramref name="InFight"/>: as it counts, after load and armour; 0 when not dual.</param>
/// <param name="Main">The weapon in the hands; null when not dual, as <paramref name="Second"/> is.</param>
/// <param name="SecondFromHip">The second weapon is the hip one.</param>
public sealed record DuelistInfo(bool Dual, NotDual Reason, int Rank, int PathRank, float Path, float DualWielding, float InFight, WeaponInstance? Main,
    WeaponInstance? Second, bool SecondFromHip);

/// <summary>What a <see cref="DuelEvent"/> is about. The numbers are those of the C++ API.</summary>
public enum DuelEventKind
{
    /// <summary>The character now fights with two weapons; <see cref="DuelEvent.Value"/> is its rank.</summary>
    DualOn = 1,
    /// <summary>It no longer does, for at least 0.6 s; <see cref="DuelEvent.Reason"/> says why.</summary>
    DualOff = 2,
    /// <summary><see cref="DuelEvent.Value"/> is the new rank, <see cref="DuelEvent.Amount"/> the old one.</summary>
    RankChanged = 3,
    /// <summary>Dual Wielding passed a whole number; <see cref="DuelEvent.Amount"/> is the skill now.</summary>
    DualWieldingChanged = 4,
    /// <summary>The second weapon hit <see cref="DuelEvent.Other"/>; <see cref="DuelEvent.Weapon"/>, <see cref="DuelEvent.Move"/> and <see cref="DuelEvent.Text"/> (the clip) are set.</summary>
    OffHandHit = 5,
    /// <summary>The second weapon parried <see cref="DuelEvent.Other"/>.</summary>
    OffHandParry = 6,
    /// <summary>A finisher or an opener starts; <see cref="DuelEvent.Move"/> says which, <see cref="DuelEvent.Text"/> is its tag ("cross", "dash", "spin").</summary>
    Special = 7,
    /// <summary>A character named by an earlier event is gone or was loaded again: drop what you keep for it.</summary>
    CharacterGone = 8,
}

/// <summary>Something that happened to a fighter with two weapons.</summary>
public sealed record DuelEvent(DuelEventKind Kind, CharacterId Character)
{
    /// <summary>The other side, when the event has one.</summary>
    public CharacterId? Other { get; init; }
    /// <summary>The second weapon of a hit.</summary>
    public WeaponInstance? Weapon { get; init; }
    /// <summary>The rank or 0.</summary>
    public int Value { get; init; }
    /// <summary>See the kinds.</summary>
    public float Amount { get; init; }
    /// <summary>The kind of the move.</summary>
    public MoveKind Move { get; init; }
    /// <summary>Why the stance went off.</summary>
    public NotDual Reason { get; init; }
    /// <summary>A clip or a tag; never null.</summary>
    public string Text { get; init; } = "";
}

/// <summary>What a move is for.</summary>
public enum MoveKind
{
    /// <summary>None of the others.</summary>
    Other = 0,
    /// <summary>One weapon strikes.</summary>
    Strike = 1,
    /// <summary>Both strike in one swing.</summary>
    Twin = 2,
    /// <summary>The X cut and its like.</summary>
    Finisher = 3,
    /// <summary>The Dash, the Spin.</summary>
    Opener = 4,
}

/// <summary>A pair rule's answer. The numbers are those of the C++ API.</summary>
public enum PairWord
{
    /// <summary>No opinion.</summary>
    Default = 0,
    /// <summary>A pair, whatever the categories, but not with a two-handed weapon.</summary>
    Allow = 1,
    /// <summary>Not a pair.</summary>
    Refuse = 2,
    /// <summary>A pair, also with a two-handed weapon in it.</summary>
    AllowTwoHanded = 3,
}

/// <summary>Two carried weapons in no order: answer the same for (A, B) and (B, A).</summary>
/// <param name="Allowed">Nitoryu's own answer without any rule; <paramref name="Reason"/> says why not.</param>
/// <param name="CategoryA">The game's weapon category: 0 katana, 1 sabre, 2 blunt, 3 heavy, 4 hacker, 8 polearm.</param>
/// <param name="TwoHandedA">The game takes it in two hands only.</param>
public readonly record struct PairQuery(CharacterId Character, bool Player, WeaponInstance A, WeaponInstance B, int CategoryA, int CategoryB, bool TwoHandedA,
    bool TwoHandedB, bool Allowed, NotDual Reason);

/// <summary>
/// A rule's word and its numbers for the pair, used when the word lets it in. Each number is a factor on Nitoryu's own balance; one outside 0.1 to 10
/// counts as 1.
/// </summary>
public readonly record struct PairDecision(PairWord Word)
{
    /// <summary>The pair's weight in the strength and speed rule.</summary>
    public float Weight { get; init; } = 1;
    /// <summary>The attack speed.</summary>
    public float AttackSpeed { get; init; } = 1;
    /// <summary>The block speed.</summary>
    public float BlockSpeed { get; init; } = 1;
    /// <summary>The second weapon's damage.</summary>
    public float OffHandDamage { get; init; } = 1;

    /// <summary>A bare word is an answer too.</summary>
    public static implicit operator PairDecision(PairWord word) => new(word);
}

/// <summary>A move filter's answer.</summary>
public enum MoveWord
{
    /// <summary>No opinion.</summary>
    Default = 0,
    /// <summary>This pair may use the move, whatever its record says.</summary>
    Allow = 1,
    /// <summary>It may not.</summary>
    Refuse = 2,
}

/// <summary>A move that came up for a fighter.</summary>
/// <param name="MainHand">A strike of the weapon in the hands alone.</param>
/// <param name="TwoHandedPair">The pair is in by <see cref="PairWord.AllowTwoHanded"/>.</param>
/// <param name="Listed">The record's <c>nitoryu move weapons</c> lets this pair use it.</param>
/// <param name="Record">The COMBAT_TECHNIQUE's string id, "9-Nitoryu.mod".</param>
/// <param name="Clip">Its animation.</param>
public readonly record struct MoveQuery(CharacterId Character, MoveKind Kind, bool MainHand, int CategoryMain, int CategorySecond, bool TwoHandedPair, bool Listed,
    string Record, string Clip);
