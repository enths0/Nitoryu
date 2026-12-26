using System.Runtime.CompilerServices;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Nitoryu.Api;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>What other mods hear of the fight and may ask. Events wait for the serial start of the next tick.</summary>
internal sealed partial class Duels
{
    // The game lets the weapon go for a moment between two of its own states; only a stance that stayed off is told.
    const double OffHoldMs = 600;

    static readonly ConditionalWeakTable<World, Duels> Worlds = [];

    /// <summary>What the listeners know of a fighter.</summary>
    internal sealed class Told
    {
        internal bool Dual;
        internal int Rank, Level;
        internal double OffSince = -1;
    }

    readonly List<DuelEvent> _events = [];

    internal static DuelistInfo? Info(World world, CharacterId id)
    {
        if (Stopped || !Worlds.TryGetValue(world, out var duels) || duels.Of(id) is not { } d || world.Characters.Cold(id.Slot) is not { Stats: { } stats }) return null;
        var s = d.Stance;
        float level = duels.Known(stats);
        return s.Dual ? new(true, NotDual.Dual, s.Rank, s.RankByPath, s.Path, level, s.Effective, d.Main.Weapon, d.Second.Weapon, d.FromHip)
            : new(false, Addons.ReasonOf(s.Reason), 0, 0, 0, level, 0, null, null, false);
    }

    float Known(CharacterStats stats) => stats.ModSkillsOrNull?.Get(_rules.Skill.Id) ?? 0;

    /// <summary>May these two be a pair: the rules, the character's switch and what other mods say.</summary>
    PairVerdict MayPair(Duelist d, bool player, in Blade a, in Blade b, out PairTuning tuning)
    {
        var (first, second) = (a.Traits.Facts, b.Traits.Facts);
        bool any = player && d.AnyWeapon;
        var own = Pair.Judge(first, second, any, PairAnswer.Default);
        tuning = _rules.Addons.Pair(new PairQuery(d.Id, player, a.Weapon, b.Weapon, first.Category, second.Category, first.TwoHandedOnly, second.TwoHandedOnly, own.Allowed,
            own.Allowed ? NotDual.Dual : Addons.ReasonOf(Reason(own.Reason))));
        return tuning.Answer == PairAnswer.Default ? own : Pair.Judge(first, second, any, tuning.Answer);
    }

    static StanceReason Reason(PairReason reason) => reason switch
    {
        PairReason.Dual => StanceReason.Dual, PairReason.WeaponRefused => StanceReason.WeaponRefused, PairReason.ModRefused => StanceReason.ModRefused,
        PairReason.TwoHandedOnly => StanceReason.TwoHandedOnly, _ => StanceReason.TypeNotAllowed,
    };

    /// <summary>One of our moves may be used by this pair. Asked by the thread that picks the attack.</summary>
    bool Lets(Duelist d, Move move, bool listed) => !_rules.Addons.Filters ? listed : _rules.Addons.Lets(new MoveQuery(d.Id, Addons.KindOf(move.Kind), move.MainHand,
        d.Main.Traits.Facts.Category, d.Second.Traits.Facts.Category, d.Tuning.Answer == PairAnswer.AllowTwoHanded, listed, move.Id, _rules.Techniques[move.Technique].AnimName));

    void Note(DuelEvent e)
    {
        if (_rules.Addons.Heard) _events.Add(e);
    }

    void Observe(World world, Duelist d, CharacterCold cold)
    {
        if (!_rules.Addons.Heard) return;
        if (d.Special is { } special)
        {
            Note(new(DuelEventKind.Special, d.Id) { Move = Addons.KindOf(special.Kind), Text = ClipTable.Records.FirstOrDefault(m => m.Number == special.Number)?.Tag ?? special.Kind.ToString().ToLowerInvariant() });
            d.Special = null;
        }
        var s = d.Stance;
        var told = d.Told;
        int level = (int)Known(cold.Stats!);
        if (!s.Dual)
        {
            if (told is not { Dual: true }) return;
            if (told.OffSince < 0) told.OffSince = Now(world);
            if (Now(world) - told.OffSince < OffHoldMs) return;
            (told.Dual, told.OffSince) = (false, -1);
            Note(new(DuelEventKind.DualOff, d.Id) { Reason = Addons.ReasonOf(s.Reason) });
            return;
        }
        if (told is not { Dual: true }) Note(new(DuelEventKind.DualOn, d.Id) { Value = s.Rank });
        else
        {
            if (told.Rank != s.Rank) Note(new(DuelEventKind.RankChanged, d.Id) { Value = s.Rank, Amount = told.Rank });
            if (told.Level != level) Note(new(DuelEventKind.DualWieldingChanged, d.Id) { Amount = Known(cold.Stats!) });
        }
        d.Told = told ??= new();
        (told.Dual, told.Rank, told.Level, told.OffSince) = (true, s.Rank, level, -1);
    }

    /// <summary>A finisher or an opener starts. Asked by the thread that picks the attack, so it is told by the fighter's own turn in the next tick.</summary>
    void Started(Duelist d, Move move)
    {
        if (_rules.Addons.Heard) d.Special = move;
    }

    void Forget(Duelist? d)
    {
        if (d?.Told is not null) Note(new(DuelEventKind.CharacterGone, d.Id));
    }

    void Tell(World world)
    {
        if (_events.Count == 0) return;
        DuelEvent[] now = [.. _events];
        _events.Clear();
        if (_rules.Addons.Heard) foreach (var e in now) _rules.Addons.Tell(world, e);
    }
}
