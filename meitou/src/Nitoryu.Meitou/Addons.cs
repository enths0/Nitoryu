using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Nitoryu.Api;
using Nitoryu.Core;
using MoveKind = Nitoryu.Core.MoveKind;

namespace Nitoryu.Port;

/// <summary>A pair rule's word with its numbers in range.</summary>
internal readonly record struct PairTuning(PairAnswer Answer, float Weight, float AttackSpeed, float BlockSpeed, float OffHandDamage)
{
    internal static readonly PairTuning Plain = new(PairAnswer.Default, 1, 1, 1, 1);
}

/// <summary>The other mods that asked for a part in the fight. One that throws is not asked again.</summary>
internal sealed class Addons(Action<string> log)
{
    sealed class Asked<T>(string owner, T call)
    {
        internal readonly string Owner = owner;
        internal readonly T Call = call;
        internal volatile bool Dead;
    }

    volatile Asked<Action<World, DuelEvent>>[] _listeners = [];
    volatile Asked<Func<PairQuery, PairDecision>>[] _rules = [];
    volatile Asked<Func<MoveQuery, MoveWord>>[] _filters = [];
    readonly Lock _lock = new();
    readonly HashSet<(string, int, int, PairWord)> _told = [];

    volatile bool _open = true;

    /// <summary>The setting `nitoryu addons`.</summary>
    internal bool Open { get => _open; set => _open = value; }

    internal bool Heard => Open && _listeners.Length > 0;
    internal bool Filters => Open && _filters.Length > 0;

    internal void Listen(string owner, Action<World, DuelEvent> heard) { lock (_lock) _listeners = [.. _listeners, new(owner, heard)]; }
    internal void Rule(string owner, Func<PairQuery, PairDecision> rule) { lock (_lock) _rules = [.. _rules, new(owner, rule)]; }
    internal void Filter(string owner, Func<MoveQuery, MoveWord> filter) { lock (_lock) _filters = [.. _filters, new(owner, filter)]; }

    void Bury<T>(Asked<T> asked, string what, Exception e)
    {
        asked.Dead = true;
        log($"{asked.Owner}: its {what} failed and is not asked again: {e}");
    }

    internal void Tell(World world, DuelEvent e)
    {
        foreach (var listener in _listeners)
        {
            if (listener.Dead) continue;
            try { listener.Call(world, e); }
            catch (Exception x) { Bury(listener, $"{e.Kind} event", x); }
        }
    }

    internal PairTuning Pair(in PairQuery query)
    {
        if (!Open || _rules is not { Length: > 0 } rules) return PairTuning.Plain;
        PairDecision? let = null;
        string by = "";
        foreach (var rule in rules)
        {
            if (rule.Dead) continue;
            PairDecision said;
            try { said = rule.Call(query); }
            catch (Exception e)
            {
                Bury(rule, "pair rule", e);
                continue;
            }
            if (said.Word == PairWord.Refuse)
            {
                Note(rule.Owner, query, said.Word);
                return PairTuning.Plain with { Answer = PairAnswer.Refuse };
            }
            if (let is null && said.Word is PairWord.Allow or PairWord.AllowTwoHanded) (let, by) = (said, rule.Owner);
        }
        // A pair fights with the two weapons' skills: both categories need one the game has.
        if (let is not { } best || !HasSkill(query.CategoryA) || !HasSkill(query.CategoryB)) return PairTuning.Plain;
        Note(by, query, best.Word);
        static float Number(float v) => v is >= 0.1f and <= 10 ? v : 1;
        return new(best.Word == PairWord.Allow ? PairAnswer.Allow : PairAnswer.AllowTwoHanded, Number(best.Weight), Number(best.AttackSpeed), Number(best.BlockSpeed),
            Number(best.OffHandDamage));
    }

    static bool HasSkill(int category) => category is >= 0 and <= 4 or 8;

    // One line for each kind of decision, so a pack's author sees which mod let a pair in.
    void Note(string owner, in PairQuery q, PairWord word)
    {
        var key = (owner, Math.Min(q.CategoryA, q.CategoryB), Math.Max(q.CategoryA, q.CategoryB), word);
        lock (_lock) if (_told.Count >= 48 || !_told.Add(key)) return;
        log($"{owner}: a pair of weapon types {key.Item2} and {key.Item3}: {word}");
    }

    internal bool Lets(in MoveQuery query)
    {
        bool allowed = query.Listed;
        foreach (var filter in _filters)
        {
            if (filter.Dead) continue;
            MoveWord said;
            try { said = filter.Call(query); }
            catch (Exception e)
            {
                Bury(filter, "move filter", e);
                continue;
            }
            if (said == MoveWord.Refuse) return false;
            if (said == MoveWord.Allow) allowed = true;
        }
        return allowed;
    }

    internal static Api.MoveKind KindOf(MoveKind kind) => (Api.MoveKind)(int)kind;

    internal static NotDual ReasonOf(StanceReason reason) => reason switch
    {
        StanceReason.Dual => NotDual.Dual, StanceReason.NotDrawn => NotDual.NotDrawn, StanceReason.Layout => NotDual.Layout,
        StanceReason.HandsNotInPair => NotDual.HandsNotInPair, StanceReason.WeaponRefused => NotDual.WeaponRefused, StanceReason.ModRefused => NotDual.ModRefused,
        StanceReason.TypeNotAllowed => NotDual.TypeNotAllowed, StanceReason.TwoHandedOnly => NotDual.TwoHandedOnly, StanceReason.NoBareMesh => NotDual.NoBareMesh,
        StanceReason.Arm => NotDual.Arm, StanceReason.ToggledOff => NotDual.ToggledOff, StanceReason.RaceRefused => NotDual.RaceRefused,
        StanceReason.NpcOff or StanceReason.NpcNotOptedIn or StanceReason.NpcDexterity or StanceReason.NpcSkill or StanceReason.NpcStrength => NotDual.Npc,
        _ => NotDual.Other,
    };
}
