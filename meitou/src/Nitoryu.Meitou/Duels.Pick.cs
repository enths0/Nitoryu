using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>The choice of an attack. It runs in the parallel phase: it reads everybody and writes only its own fighter.</summary>
internal sealed partial class Duels
{
    /// <summary>The fighter whose attack is being chosen on this thread.</summary>
    [ThreadStatic] static Asker? _asker;

    sealed class Asker
    {
        internal Duels? Duels;
        internal World? World;
        internal WeakReference<Duels>? DraftOwner;
        internal Duelist? Who;
        internal int Slot, Sequence;
        internal bool Asked, Left;
        internal float Gap;
        internal PickMemory Draft = null!;
        internal readonly Draws Draws = new();

        internal void Reset()
        {
            (Duels, World, Who, Left) = (null, null, null, false);
            Draws.Release();
        }
    }

    /// <summary>Before the game starts an attack of this fighter.</summary>
    internal void Asking(World world, int slot, in CombatSlot s)
    {
        var asker = _asker ??= new();
        asker.Left = At(slot) is { FightsLeft: true };
        asker.Who = At(slot) is { Dual: true } d ? d : null;
        if (asker.Who is null && !asker.Left) return;
        asker.Duels = this;
        if (asker.DraftOwner is not { } owner || !owner.TryGetTarget(out var same) || !ReferenceEquals(same, this))
        {
            asker.Draft = new(_rules.Moves.Cooldowns);
            asker.DraftOwner = new(this);
        }
        (asker.World, asker.Slot, asker.Sequence, asker.Asked) = (world, slot, s.AttackSeq, false);
    }

    /// <summary>After it. The choice counts only when the attack really started: a refused one is asked again with the same rolls.</summary>
    internal static void Asked(in CombatSlot s)
    {
        if (_asker is not { } asker) return;
        try
        {
            if (asker.Left)
            {
                asker.Left = false;
                var (tech, number) = (s.AttackTech, s.AttackSeq);
                if (number != asker.Sequence && asker.World is { } leftWorld && asker.Duels is { } leftDuels && Traces.On)
                    Traces.Write(leftWorld, () => $"attack {asker.Slot} {number} {leftDuels._rules.Techniques[tech].StringId.Replace(' ', '_')} 0 Left 0 0");
            }
            if (asker.Who is not { } d || asker.Duels is not { } duels || asker.World is not { } world) return;
            asker.Who = null;
            if (!asker.Asked || s.AttackSeq == asker.Sequence) return;
            duels.MemoryOf(d).Pick.CopyFrom(asker.Draft);
            d.Played = asker.Draft.Played;
            var (sequence, technique, ticks) = (s.AttackSeq, s.AttackTech, s.AttackTicks);
            if (duels._rules.Moves.Of(technique) is { Kind: MoveKind.Finisher or MoveKind.Opener } special) duels.Started(d, special);
            if (Traces.On)
                Traces.Write(world, () => $"attack {asker.Slot} {sequence} {duels._rules.Techniques[technique].StringId.Replace(' ', '_')} {ticks} {KindOf(duels._rules.Moves.Of(technique))} {(int)d.Stance.Path} {(int)asker.Gap}");
        }
        finally { asker.Reset(); }
    }

    static string KindOf(Move? move) => move is null ? "Game" : move.Kind != MoveKind.Single ? move.Kind.ToString() : move.MainHand ? "Main" : "Off";

    /// <summary>A left-hander's body is mirrored: the arm that holds the weapon is the one the game's moves call right.</summary>
    internal static void Hands(ref AttackQuery query)
    {
        if (_asker is { Left: true }) query = query with { RightArm = true, LeftArm = false };
    }

    /// <summary>The game drew an attack: ours takes its place. False: this pick is not ours to make.</summary>
    internal static bool Choose(IReadOnlyList<CombatTechnique> all, in AttackQuery query, ref int pick, ref float reach)
    {
        if (_asker is not { Who: { } d, Duels: { } duels, World: not null } asker || query.Animal || query.Prone) return false;
        asker.Who = null;   // the game's own chooser is asked again below
        try { duels.Choose(asker, d, all, query, ref pick, ref reach); }
        finally { asker.Who = d; }
        return true;
    }

    void Choose(Asker asker, Duelist d, IReadOnlyList<CombatTechnique> all, in AttackQuery query, ref int pick, ref float reach)
    {
        var world = asker.World!;
        double now = Now(world);
        ref readonly var slot = ref _combat._read[asker.Slot];
        var foe = At(slot.TargetSlot);
        float half = query.WeaponLength * 0.5f;
        var memory = MemoryOf(d);
        asker.Draft.CopyFrom(memory.Pick);
        asker.Draws.Begin(this, world, d, all, query, asker.Sequence, pick);
        var ask = new PickAsk(d.Stance, d.Main.Traits.Facts.Category, d.Second.Traits.Facts.Category, d.Shape, query.Gap - half, now, query.TargetStaggered,
            foe?.Memory is { } hers && hers.Pressure(O, d.Key, now) >= FightMemory.MostStacks(O), memory.LastBlock,
            TwoHandedPair: d.Tuning.Answer == PairAnswer.AllowTwoHanded);
        var picked = _chooser.Choose(ask, asker.Draws, asker.Draft);
        asker.Asked = true;
        asker.Gap = query.Gap - half;
        pick = picked.Technique;
        if (picked.Window is { } window) reach = MathF.Max(reach, window + half);
        if (picked.WalkIn is { } near) reach = MathF.Min(reach, near + half);
    }

    // The strikes of the last pick join the tally all fighters share, in the order of the slots.
    void Count(Duelist d)
    {
        _tally.Add(d.Played.Rank, d.Played.First);
        if (d.Played.Second >= 0) _tally.Add(d.Played.Rank, d.Played.Second);
        d.Played = (0, -1, -1);
    }

    /// <summary>The game's side of one pick. Every roll follows from the world's seed, the fighter and the number of its attack.</summary>
    sealed class Draws : IDraws
    {
        Duels _duels = null!;
        Duelist _who = null!;
        IReadOnlyList<CombatTechnique> _all = null!;
        AttackQuery _query;
        ulong _seed, _key, _counter;
        float _skill, _total;
        float[] _weights = [];
        bool _weighed;

        internal void Begin(Duels duels, World world, Duelist d, IReadOnlyList<CombatTechnique> all, in AttackQuery query, int sequence, int first)
        {
            (_duels, _who, _all, _query, First) = (duels, d, all, query, first);
            (_seed, _key, _counter) = (world.Seed, d.Key, (ulong)(uint)(sequence + 1) << 16);
            (_skill, _weighed) = (duels._rules.Stance.PoolSkill(d.Stance), false);
        }

        internal void Release()
        {
            (_duels, _who, _all) = (null!, null!, null!);
            _query = default;
            _weighed = false;
        }

        public int First { get; private set; }

        public float Roll() => Rng.Float(Rng.Hash(_seed, _key, _duels._rules.Purpose, _counter++));

        public int Game() => TechniqueChooser.ChooseAttack(_all, _query, Roll(), out _);

        public bool OneHanded(int technique) => (_all[technique].Kinds & Meitou.Data.Gameplay.WeaponKinds.OneHanded) != 0;

        public bool Lets(Move move, bool listed) => _duels.Lets(_who, move, listed);

        public float Distance(int technique) => _all[technique].AttackDistance;

        public int Own()
        {
            var moves = _duels._rules.Moves.All;
            if (!_weighed)
            {
                if (_weights.Length < moves.Count) _weights = new float[moves.Count];
                _total = 0;
                for (int i = 0; i < moves.Count; i++) _total += _weights[i] = Weight(moves[i]);
                _weighed = true;
            }
            float roll = Roll() * _total;
            int last = -1;
            for (int i = 0; i < moves.Count; i++)
            {
                if (_weights[i] <= 0) continue;
                last = moves[i].Technique;
                if (roll < _weights[i]) return last;
                roll -= _weights[i];
            }
            return last;
        }

        public bool Usable(int technique) => _duels._rules.Moves.Of(technique) is { } move && Fits(move, _all[technique]);

        bool Fits(Move move, CombatTechnique t) => !t.Disabled && _skill >= move.MinSkill && _skill <= t.MaxSkill
            && (1 - _query.Encumbrance) * 100 <= t.MaxEncumbrance && t.IsProne == _query.Prone;

        // No weapon draws our techniques by itself, so the game's chooser never sees them. This is its weight for a technique in reach
        // (TechniqueChooser.Weigh), with the Path in place of the weapon skill.
        float Weight(Move move)
        {
            var t = _all[move.Technique];
            if (!Fits(move, t) || _query.Gap > TechniqueChooser.ReachOf(t, _query.WeaponLength)) return 0;
            float limbs = TechniqueChooser.LimbFactor(t, _query);
            if (limbs <= 0) return 0;
            float gap = _query.Gap + 3, ideal = _query.Scale * (t.AttackDistance + _query.WeaponLength * 0.25f) + 3;
            float weight = MathF.Min(gap, ideal) / MathF.Max(gap, ideal) * limbs * t.Chance;
            if (_query.Gap < t.AttackDistanceMinVsStatic) weight *= 0.02f;
            if (move.Technique == _query.Previous && !_query.TargetStaggered) weight *= 0.2f;
            return MathF.Max(0, weight);
        }
    }

    // --- who strikes first ---

    [ThreadStatic] static float _lead;
    [ThreadStatic] static int _leader;
    [ThreadStatic] static bool _contest;

    /// <summary>Before two fighters contest who strikes: Pressure and Tempo are attack levels of the asking side.</summary>
    internal void Contest(World world, int slot, int target)
    {
        EndContest();
        _contest = true;
        var (me, foe) = (At(slot), At(target));
        if (me?.Memory is null && foe?.Memory is null && me is not { Dual: true } && foe is not { Dual: true }) return;
        double now = Now(world);
        // Counted the same from both sides, or the two would disagree about one roll.
        _lead = Lead(me, foe, now) - Lead(foe, me, now);
        _leader = slot;
    }

    float Lead(Duelist? master, Duelist? pressed, double now) =>
        (master is not null && pressed?.Memory is { } memory ? memory.PressureLead(O, master.Key, now) : 0) + (master is null ? 0 : FightMemory.Tempo(O, master.Stance));

    internal static void EndContest() => (_lead, _contest) = (0, false);

    /// <summary>Null outside of a contest.</summary>
    internal static float? LeadOf(int slot) => !_contest ? null : _leader == slot ? _lead : 0;
}
