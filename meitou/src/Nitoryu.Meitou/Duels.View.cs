using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>What the drawing needs of one fighter with a pair. Never changed after it was published.</summary>
internal sealed record FighterView(CharacterId Id, bool Dual, SecondPlace Second, GuardFrame Guard, bool InCombat, bool Staggered)
{
    /// <summary>One weapon, seen in the left hand of a mirrored body.</summary>
    public bool Left { get; init; }
    /// <summary>Whose blades are seen where, in a draw and a sheathe.</summary>
    public BladesShown Blades { get; init; }
    /// <summary>The arms are the port's: the stance, and the blades on their way home.</summary>
    public bool Posed { get; init; }
    /// <summary>What a fighter keeps for good is chosen by it.</summary>
    public ulong Key { get; init; }
    public float Speed { get; init; }
    public float MaxSpeed { get; init; }
    /// <summary>A run that another mod may have started: no hold yet.</summary>
    public bool RunHeld { get; init; }
}

/// <summary>Where the second blade hangs when it is away.</summary>
internal enum SecondPlace { Hip, Back, BackBesideMain }

/// <summary>The rank skills at work on one fighter, for the small marks. <see cref="Stacks"/>: the Pressure on it, by whom; <see cref="Held"/>: the
/// most it holds on one enemy.</summary>
internal sealed record MarkView(CharacterId Id)
{
    public float Flow { get; set; }
    public bool Chain { get; set; }
    public int Stacks { get; set; }
    public CharacterId By { get; set; }
    public int Held { get; set; }
}

/// <summary>All fighters with a pair as of one tick: what the drawing knows of the port. It never reads the world itself.</summary>
internal sealed record FightersView(IReadOnlyDictionary<CharacterId, FighterView> Fighters, IReadOnlyDictionary<CharacterId, MarkView> Marks);

internal sealed partial class Duels : ISnapshotSource
{
    /// <summary>An event older than this is not shown any more, as in the original.</summary>
    const double EventMs = 1000;

    public object? Publish(World world)
    {
        if (Stopped) return null;
        Dictionary<CharacterId, FighterView>? fighters = null;
        for (int i = 0; i < Math.Min(_duelists.Length, world.Characters.HighWater); i++)
        {
            if (_duelists[i] is not { } d || !d.FightsLeft && !(d.Paired && d.Stance.Reason is StanceReason.Dual or StanceReason.NotDrawn)) continue;
            if (world.Characters.Cold(i) is not { Fighter: { } fighter, Medical: not null } cold || world.Characters.IdOf(i) != d.Id) continue;
            var second = d.BackSecond is not null ? SecondPlace.BackBesideMain : fighter.Weapon == fighter.HipWeapon ? SecondPlace.Back : SecondPlace.Hip;
            bool posed = d.Ours || d.Hands is { Sheathing: true };
            (fighters ??= []).Add(d.Id, new(d.Id, d.Dual, second, posed ? Look(world, i, d, cold) : default, cold.InCombat, O.On(SettingId.YieldToReactions) && world.Tick < _combat._write[i].StunUntil)
            {
                Left = d.FightsLeft, Blades = d.FightsLeft ? BladesShown.Usual : d.Hands?.Shown ?? BladesShown.Usual, Posed = posed,
                RunHeld = d.RunSince >= 0 && Now(world) < d.ForeignUntil && Now(world) - d.RunSince < O.Ms(SettingId.ForeignRunMs),
                Key = d.Key, Speed = Speed(world, i), MaxSpeed = world.Characters.Previous[i].MaxSpeed,
            });
        }
        var marks = _marks = Marks(world);
        return fighters is null && marks is null ? null : new FightersView(fighters ?? NoFighters, marks ?? NoMarks);
    }

    /// <summary>The last one is given again while nothing changed.</summary>
    internal SheetsView? Sheets(World world)
    {
        if (Stopped) return null;
        int count = Math.Min(_duelists.Length, world.Characters.HighWater);
        if (_sheets is { Sheets.Count: var wasCount } last)
        {
            int seen = 0;
            bool same = true;
            for (int i = 0; i < count; i++)
            {
                if (_duelists[i] is not { Sheet: { } sheet } d || world.Characters.IdOf(i) != d.Id) continue;
                seen++;
                if (!same) continue;
                if (!last.Sheets.TryGetValue(d.Id, out var was) || was != sheet) same = false;
            }
            if (same && seen == wasCount) return last;
        }
        Dictionary<CharacterId, Sheet>? sheets = null;
        for (int i = 0; i < count; i++)
            if (_duelists[i] is { Sheet: { } sheet } d && world.Characters.IdOf(i) == d.Id) (sheets ??= []).TryAdd(d.Id, sheet);
        if (sheets is null) return _sheets = null;
        return _sheets = new(sheets);
    }

    SheetsView? _sheets;

    static readonly Dictionary<CharacterId, FighterView> NoFighters = [];
    static readonly Dictionary<CharacterId, MarkView> NoMarks = [];

    Dictionary<CharacterId, MarkView>? _marks;

    Dictionary<CharacterId, MarkView>? Marks(World world)
    {
        if (O.I(SettingId.HudMarks) == 0 && !Net.Serves(world)) return null;   // each player of a server picks the marks to see
        Dictionary<CharacterId, MarkView>? marks = null;
        MarkView Of(CharacterId id)
        {
            marks ??= [];
            if (!marks.TryGetValue(id, out var mark)) marks[id] = mark = new(id);
            return mark;
        }
        double now = Now(world);
        int count = Math.Min(_duelists.Length, world.Characters.HighWater);
        for (int i = 0; i < count; i++)
        {
            if (_duelists[i] is not { Memory: { } memory } d || world.Characters.IdOf(i) != d.Id) continue;
            float flow = memory.FlowLeft(O, d.Stance, now);
            bool chain = _chooser.Chained(d.Stance, memory.Pick, now);
            if (flow > 0) Of(d.Id).Flow = flow;
            if (chain) Of(d.Id).Chain = true;
            if (memory.Stacks(O, now) is not (> 0 and var stacks)) continue;
            // Few fighters carry Pressure at once, so its master is looked for each time.
            for (int j = 0; j < count; j++)
            {
                if (_duelists[j] is not { } master || master.Key != memory.Master || world.Characters.IdOf(j) != master.Id) continue;
                var (on, by) = (Of(d.Id), Of(master.Id));
                (on.Stacks, on.By) = (stacks, master.Id);
                by.Held = Math.Max(by.Held, stacks);
                break;
            }
        }
        return marks;
    }

    // The tasks that leave the arms free; under any other one, of a mod too, the blades go home the game's way.
    static readonly HashSet<TaskType> FreeHands =
    [
        TaskType.None, TaskType.Idle, TaskType.UnequipWeapon, TaskType.MeleeAttack, TaskType.FocusedMeleeAttack, TaskType.UnprovokedFocusedMeleeAttack,
        TaskType.ChooseEnemyAndAttack, TaskType.ChooseAttackerOfAlly, TaskType.AttackCharactersAttacker, TaskType.AttackAttackersOf, TaskType.ProtectAllies,
        TaskType.AttackEnemies, TaskType.Protection, TaskType.AttackEnemiesAndNeutrals, TaskType.SelfPreservation, TaskType.QuellAggression,
        TaskType.AttackTroubleMakers, TaskType.AttackEnemiesOfMySlavemaster, TaskType.Bodyguard, TaskType.Chase, TaskType.GetReadyForAction,
        TaskType.MoveOnFreeWill, TaskType.MoveCusOrdered, TaskType.HoldPosition, TaskType.StayCloseToTarget, TaskType.GetNearTo, TaskType.FollowPlayerOrder,
        TaskType.StandStill, TaskType.SquadWaitForMe,
    ];

    // For the drawing only, every tick after the stance was judged.
    void Handle(World world, int slot, Duelist d, CharacterCold cold)
    {
        if (!d.Paired)
        {
            d.Hands = null;
            return;
        }
        ref readonly var s = ref _combat._write[slot];
        double now = Now(world);
        d.Foreign = (d.Dual || d.Hands is { Clip: not null }) && _foreignCounts && _combat.ModMove(world, d.Id, world.Tick) is not null;
        if (d.Foreign) d.ForeignUntil = now + O.Ms(SettingId.ForeignHoldMs);
        float best = world.Characters.Previous[slot].MaxSpeed;
        d.RunSince = best <= 1 || Speed(world, slot) <= Gaits.RunShare * best ? -1 : d.RunSince < 0 ? now : d.RunSince;
        bool fights = d.Dual && cold.InCombat && s.TargetSlot >= 0;
        if (fights) d.Foe = world.Characters.IdOf(s.TargetSlot);
        bool FoeDown() => world.Characters.TryResolveNext(d.Foe, out int foe) && world.Characters.Cold(foe) is { Medical: not null } him
            && (!world.Characters.Next[foe].Alive || CharacterFacts.Down(him));
        (d.Hands ??= new(_rules.Hands)).Update(new(now, d.Dual, d.Stance.Reason == StanceReason.NotDrawn)
        {
            Hip = d.FromHip, Busy = s.AttackTech >= 0 || s.ReactTech >= 0 || world.Tick < s.StunUntil || d.Foreign, Down = CharacterFacts.Down(cold) || s.Down || !cold.CarriedBy.IsNone,
            Job = !FreeHands.Contains(cold.Running?.Row ?? TaskType.None), Fights = fights, FoeDown = !d.Dual && FoeDown(),
        });
    }

    static float Speed(World world, int slot)
    {
        var v = world.Characters.Previous[slot].Velocity;
        return MathF.Sqrt(v.X * v.X + v.Z * v.Z);
    }

    GuardFrame Look(World world, int slot, Duelist d, CharacterCold cold)
    {
        ref readonly var s = ref _combat._write[slot];
        bool down = O.On(SettingId.YieldToReactions) && (CharacterFacts.Down(cold) || s.Down || !cold.CarriedBy.IsNone);
        var play = d.FightsLeft ? ArmsPlay.Left : down ? ArmsPlay.Mirror : PlayOf(world, d, s);
        double now = Now(world);
        var frame = new GuardFrame(0, play)
        {
            Rank = d.Stance.Rank, Down = down, Foreign = d.Foreign, Parry = Seen(world, d.ParryTick, now), ParryBehind = d.ParryBehind,
            Blocked = Seen(world, d.BlockTick, now), BlockedBehind = d.BlockBehind, Struck = Seen(world, d.StruckTick, now),
            Hands = d.Hands?.Clip, HandsAge = d.Hands is { Clip: not null } hands ? hands.Age(now) : 0,
        };
        if (play != ArmsPlay.Block) return frame with { BlockDirection = d.EventDirection };
        var (direction, face) = Threat(world, slot, s);
        return frame with { BlockDirection = direction, BlockFace = face, Coin = (Rng.Hash(world.Seed, d.Key, _rules.Purpose, (ulong)(uint)s.ReactStart) & 1) != 0 };
    }

    long Seen(World world, long tick, double now) => tick >= 0 && now - At(world, tick) < EventMs ? tick : -1;

    ArmsPlay PlayOf(World world, Duelist d, in CombatSlot s)
    {
        if (s.AttackTech >= 0)
        {
            if (_rules.Moves.Of(s.AttackTech) is not { } move)
                return _chooser.Mirrors(d.Stance, s.AttackTech, _rules.Techniques[s.AttackTech].AttackDistance, MemoryOf(d).Pick) ? ArmsPlay.Twin : ArmsPlay.Hold;
            if (move is { ClipOn: true, Clip.FullBody: true }) return ArmsPlay.Own;
            return move.Arms switch
            {
                ArmsMode.Mirrored => ArmsPlay.Swap, ArmsMode.Both => ArmsPlay.Twin, ArmsMode.MainOnly => ArmsPlay.Hold,
                _ => move.Twin ? ArmsPlay.Twin : ArmsPlay.Swap,
            };
        }
        return s.ReactTech >= 0 ? ArmsPlay.Block : ArmsPlay.Mirror;
    }

    // The blow a block answers, as the game itself reads it: the swing's direction at its current blow, or its rear one when the attacker is behind.
    (int Direction, float? Face) Threat(World world, int slot, in CombatSlot s)
    {
        var own = _rules.Techniques[s.ReactTech];
        if (own.IsDodge) return (Cut.Dodge, null);
        var before = world.Characters.Previous;
        int a = s.ReactedSlot;
        if ((uint)a >= (uint)before.Length || a == slot || !before[a].Alive) return (own.AttackDirection1, null);
        var (me, him) = (before[slot], before[a]);
        var to = him.Position - me.Position;
        float sin = MathF.Sin(me.Yaw), cos = MathF.Cos(me.Yaw);
        float face = MathF.Atan2(cos * to.X - sin * to.Z, sin * to.X + cos * to.Z) * 180 / MathF.PI;
        int swing = _combat._write[a].AttackTech;
        int cut = swing >= 0 ? _rules.Techniques[swing].DirectionOf(s.ReactedBlow) : 0;
        return (cut > 0 ? HitOutcomes.Facing(cut, HitOutcomes.Behind(him.Position, me.Position, me.Yaw)) : own.AttackDirection1, face);
    }

    // For the clips of a parry, a blocked hit and a hit that got through.
    void Show(World world, BlowNote blow, Duelist v)
    {
        var before = world.Characters.Previous;
        bool behind = HitOutcomes.Behind(before[blow.Attacker].Position, before[blow.Victim].Position, before[blow.Victim].Yaw);
        bool turned = Facing(world, blow) < MathF.Cos(Math.Clamp(O.F(SettingId.GuardArcDeg), 0, 180) * MathF.PI / 180);
        if (blow.Outcome is BlowOutcome.Hit or BlowOutcome.Blocked) v.EventDirection = HitOutcomes.Facing(blow.Technique.DirectionOf(blow.Number), behind);
        if (blow.Parried) (v.ParryTick, v.ParryBehind) = (world.Tick, turned);
        else if (blow.Outcome == BlowOutcome.Blocked) (v.BlockTick, v.BlockBehind) = (world.Tick, turned && v.Stance.Rank >= O.I(SettingId.BackGuardMinTier));
        else if (blow.Outcome == BlowOutcome.Hit) v.StruckTick = world.Tick;
    }

    /// <summary>1: the attacker is right in front of the victim, -1: right behind.</summary>
    static float Facing(World world, BlowNote blow)
    {
        var before = world.Characters.Previous;
        var to = before[blow.Attacker].Position - before[blow.Victim].Position;
        float distance = MathF.Sqrt(to.X * to.X + to.Z * to.Z), yaw = before[blow.Victim].Yaw;
        return distance > 0.01f ? (to.X * MathF.Sin(yaw) + to.Z * MathF.Cos(yaw)) / distance : 1;
    }
}
