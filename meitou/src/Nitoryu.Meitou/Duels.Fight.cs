using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using Nitoryu.Api;
using Nitoryu.Core;
using MoveKind = Nitoryu.Core.MoveKind;

namespace Nitoryu.Port;

/// <summary>What happens when a blow arrives. The game applies blows one by one on one thread.</summary>
internal sealed partial class Duels
{
    /// <summary>The second blade's extra blow is a blow of its own to the game: the attack's number moved by this. Exact as a float.</summary>
    const int EchoSequence = 1 << 22;

    enum Salt : ulong { Guard = 1, Scissor, Split, Mugen }

    /// <summary>One blow between two fighters, from its arrival to its result.</summary>
    internal sealed class BlowNote
    {
        internal required int Attacker, Victim, Sequence, Number;
        internal required CombatTechnique Technique;
        internal Move? Move;
        /// <summary>Their records, null for an animal. The stance is checked where it matters.</summary>
        internal Duelist? A, V;
        internal bool Second, Series, Echo, Parried;
        internal int ForcedPart = -1;
        internal BlowOutcome Outcome = BlowOutcome.Missed;
        internal int Part = -1;
        internal List<(CharacterCold Who, StatsEnumerated From, StatsEnumerated To, float Amount, float Ratio)>? Lessons;
        internal BlowNote? Outer;

        internal bool Twin => Move?.Kind == MoveKind.Twin;
    }

    BlowNote? _blow;

    float Roll(World world, ulong key, Salt salt, BlowNote blow) => Rng.Float(Rng.Hash(world.Seed, key, _rules.Purpose,
        Rng.Mix((ulong)world.Tick << 8 | (ulong)salt) ^ Rng.Mix((ulong)(uint)blow.Attacker << 40 | (ulong)(uint)blow.Sequence << 8 | (uint)blow.Number)));

    /// <summary>A blow arrives. Null: it is not ours to follow. <paramref name="away"/>: the second blade went to another enemy, this one gets nothing.</summary>
    internal BlowNote? Arrive(World world, in Effect e, out bool away)
    {
        away = false;
        int a = e.Source, v = e.Target;
        var (attacker, victim) = (At(a), At(v));
        if (attacker is not { Ours: true } && victim is not { Ours: true } && attacker?.Memory is null || !Lands(world, a, v)) return null;

        int sequence = (int)e.Amount, technique = (int)e.Position.X;
        var move = attacker is { Dual: true } ? _rules.Moves.Of(technique) : null;
        var blow = new BlowNote
        {
            Attacker = a, Victim = v, Sequence = sequence, Number = e.Arg, Technique = _rules.Techniques[technique], Move = move, A = attacker, V = victim,
            Outer = _blow,
        };
        double now = Now(world);
        bool echo = sequence >= EchoSequence;
        blow.Second = attacker is { Dual: true } && (echo || move is { Echo: false } && blow.Technique.LimbOf(e.Arg) == 0);
        bool foreignDash = move is null && attacker is { Dual: true }
            && _chooser.Mirrors(attacker.Stance, technique, blow.Technique.AttackDistance, MemoryOf(attacker).Pick);
        blow.Echo = !echo && attacker is { Dual: true } && (move is { Echo: true } || foreignDash);
        if (victim is { Dual: true }) blow.Series = MemoryOf(victim).Series(Key(world, a), technique, e.Arg, now);

        if (blow.Outer is null && blow.Second && move?.Kind is (MoveKind.Twin or MoveKind.Finisher) && Flanker(world, blow, now) is >= 0 and var flanker)
        {
            away = true;
            if (Traces.On) Traces.Write(world, () => $"split {a} {v} {flanker}");
            _blow = blow;   // the flanker is no first enemy: it is not split again
            try { _combat.ApplyBlow(world, e with { Target = flanker }); }
            finally { _blow = null; }
            return null;
        }
        return _blow = blow;
    }

    // The same tests the game makes first: a blow that fails them never happened.
    bool Lands(World world, int a, int v)
    {
        var table = world.Characters;
        if (_combat._write[a].CancelTick == world.Tick || table.Cold(a) is not { Fighter: not null, Stats: not null, Medical: not null, Race: not null }
            || table.Cold(v) is not { Fighter: not null, Stats: not null, Medical: not null, Race: not null } cold) return false;
        return world.Players.Sparring.Opponent(a) is not { } opponent || opponent == v && !cold.Medical.Incapacitated;
    }

    static ulong Key(World world, int slot) => Rng.Key(world.Characters.IdOf(slot));

    /// <summary>The game is done with the blow.</summary>
    internal void Done(World world, in Effect e, BlowNote blow)
    {
        if (blow.Parried)
        {
            FinishParry(world, blow);
            Note(new(DuelEventKind.OffHandParry, blow.V!.Id) { Other = world.Characters.IdOf(blow.Attacker) });
        }
        if (blow is { Second: true, Outcome: BlowOutcome.Hit, A: { } hitter })
            Note(new(DuelEventKind.OffHandHit, hitter.Id)
            {
                Other = world.Characters.IdOf(blow.Victim), Weapon = hitter.Second.Weapon, Move = Addons.KindOf(blow.Move?.Kind ?? MoveKind.Other), Text = blow.Technique.AnimName,
            });
        _blow = blow.Outer;
        Learn(world, blow);
        Remember(world, blow);
        if (Traces.On) Traces.Write(world, () => $"blow {blow.Attacker} {blow.Victim} {blow.Sequence} {blow.Number} {(blow.Second ? "second" : "main")} {blow.Outcome}{(blow.Parried ? " parried" : "")} part {blow.Part}{(blow.ForcedPart >= 0 ? " scissor" : "")}");
        if (blow.Echo && blow.A is { Dual: true } && world.Characters.Cold(blow.Victim)?.Medical?.Dead == false) _combat.ApplyBlow(world, e with { Amount = e.Amount + EchoSequence });
    }

    // --- the hit: damage, the second blade's guard, Scissor ---

    public void HitLanding(World world, ref PendingHit hit)
    {
        if (Stopped || hit.Source != CombatHitSource.Melee || _blow is not { } blow) return;
        if (blow.A is { Dual: true } a) hit.Packet = Damage(world, blow, a, hit.Packet);
        else if (blow.A is { FightsLeft: true } left) hit.Packet = Scaled(hit.Packet, _rules.Left.Damage(left.LeftSkill), stun: 1);
        if (blow.V is { Dual: true } v && Guards(world, blow, v))
        {
            // The filter can only cancel a hit, which the game counts as a miss: Done makes a block of it.
            hit.Cancelled = blow.Parried = true;
            return;
        }
        if (!blow.Twin || !O.On(SettingId.ScissorOn)) return;
        var memory = MemoryOf(blow.A!);
        int part = memory.ScissorSecond(O, Key(world, blow.Victim), blow.Second, Now(world));
        if (part >= 0 && Roll(world, blow.A!.Key, Salt.Scissor, blow) < O.At(SettingId.ScissorChance, blow.A.Stance.Path)) blow.ForcedPart = part;
    }

    DamagePacket Damage(World world, BlowNote blow, Duelist a, DamagePacket packet)
    {
        var table = world.Characters;
        var (cold, target) = (table.Cold(blow.Attacker)!, table.Cold(blow.Victim)!);
        var c = _data.Combat.Constants;
        float dex = CombatSystem.Eff(cold, StatsEnumerated.Dexterity);
        float bonus = Math.Clamp(O.F(SettingId.DexBonus), 0, 1);
        if (a.Memory is { } memory && memory.InFlow(O, a.Stance, Now(world))) bonus += Math.Clamp(O.F(SettingId.FlowDexBonus), 0, 1);
        float strength = CombatSystem.Eff(cold, StatsEnumerated.Strength);
        // Dexterity counts higher in the cut of every blow, the second blade's by the main blade's share as in the original.
        float Cut(float dexterity) => DamageFormulas.Packet(a.Stance.SkillMain, dexterity, strength, a.Main.Weapon, TargetKind.None, null, 1, c).Cut;
        float plain = Cut(dex), sharper = plain > 0.001f ? Cut(dex * (1 + bonus)) / plain : 1;
        if (blow.Second)
        {
            var kind = target.Race!.IsRobot ? TargetKind.Robot : target.Fighter!.IsAnimal ? TargetKind.Animal : TargetKind.Human;
            var own = DamageFormulas.Packet(a.Stance.SkillOff, dex, strength, a.Second.Weapon, kind, target.Race.StringId, cold.Fighter!.DamageOutput, c);
            packet = CombatSystem.Powered(own, blow.Technique, blow.Number);
            float share = O.At(SettingId.OffHandDamage, a.Stance.Path) * a.Second.Traits.OffHandDamage * a.Tuning.OffHandDamage;
            packet = Scaled(packet, share, share);
        }
        return packet with { Cut = packet.Cut * sharper };
    }

    static DamagePacket Scaled(DamagePacket p, float share, float stun) =>
        p with { Cut = p.Cut * share, Blunt = p.Blunt * share, Pierce = p.Pierce * share, Stun = p.Stun * stun };

    bool Guards(World world, BlowNote blow, Duelist v)
    {
        var table = world.Characters;
        var cold = table.Cold(blow.Victim)!;
        ref readonly var slot = ref _combat._write[blow.Victim];
        // The body is committed: its own swing, a stagger, the ground.
        if (slot.AttackTech >= 0 || world.Tick < slot.StunUntil || slot.Down || !cold.InCombat || CharacterFacts.Down(cold)) return false;

        double now = Now(world);
        var memory = MemoryOf(v);
        ulong attacker = Key(world, blow.Attacker);
        bool blocking = slot.ReactTech >= 0 && _rules.Techniques[slot.ReactTech].IsBlock && world.Tick < slot.ReactStart + slot.ReactTicks;
        ulong foe = memory.Foe(blocking && slot.ReactedSlot >= 0 ? Key(world, slot.ReactedSlot) : 0, now);
        float facing = Facing(world, blow);
        var c = _data.Combat.Constants;
        float block = DefenceFormulas.BlockChance(CombatSystem.DefenceRating(world, blow.Victim, cold, cold.Fighter!), _combat._write[blow.Attacker].AttackSkill, c);
        float chance = memory.GuardChance(O, new GuardAsk(v.Stance, v.Shape, facing < MathF.Cos(Math.Clamp(O.F(SettingId.GuardArcDeg), 0, 180) * MathF.PI / 180),
            blow.Series, foe != 0 && foe != attacker, block, c.BaseBlockChance), now);
        if (Traces.On) Traces.Write(world, () => FormattableString.Invariant($"guard {blow.Victim} {blow.Attacker} chance {chance:0.000} block {block:0.0} facing {facing:0.00} series {blow.Series} foe {foe != 0} other {foe != 0 && foe != attacker}"));
        return chance > 0 && Roll(world, v.Key, Salt.Guard, blow) < chance;
    }

    // The game's own steps of a block, which the cancelled hit skipped.
    void FinishParry(World world, BlowNote blow)
    {
        int a = blow.Attacker, v = blow.Victim, now = (int)world.Tick;
        var table = world.Characters;
        var ac = table.Cold(a)!;
        var dc = table.Cold(v)!;
        ref var attacker = ref _combat._write[a];
        ref var defender = ref _combat._write[v];
        if (attacker.AttackSeq == blow.Sequence % EchoSequence)
        {
            if (attacker.AttackTech >= 0) attacker.LastOutcome = BlowOutcome.Blocked;   // the swing's end reads it for the pause
            else _combat.Pause(world, ref attacker, BlowOutcome.Blocked, now);
        }
        attacker.Parried++;
        defender.Blocks++;
        defender.ReactCheckTick = now + 1;
        if (defender.TargetSlot == a && defender.TargetGeneration == table.Previous[a].Generation) defender.Engaged = false;
        _combat._alerted.Remove(a, table.IdOf(v));
        blow.Outcome = BlowOutcome.Blocked;
        if (world.Players.Sparring.Opponent(a) != v) world.SystemOf<DialogueSystem>()?.TagEnemy(world, v, a);
        float xpScale = Patches.Client.XpScale(world, a, v);
        Patches.Client.BlockXp(_combat, world, a, v, xpScale);
        bool isDodge = defender.ReactTech >= 0 && _rules.Techniques[defender.ReactTech].IsDodge;
        bool parry = CombatSystem.IsParry(ac, dc, blow.Technique, blow.Number);
        if (!isDodge) CombatSystem.Sound(world, SoundKind.Blocked, v, a, table.Previous[v].Position, unarmed: !parry, robot: false);
        if (!isDodge && parry) world.BlockSparks?.Enqueue(table.IdOf(v));
        Patches.Client.Punch(_combat, world, a, ac, dc, blow.Technique, blow.Number, 5, xpScale);
        if (!world.CombatDefenceObservers.Active) return;
        bool intended = v == attacker.TargetSlot && table.Previous[v].Generation == attacker.TargetGeneration;
        world.CombatDefenceObservers.Observe(world, new CombatDefence(world.Tick, table.IdOf(a), table.IdOf(v), blow.Sequence, blow.Number,
            CombatDefenceKind.Blocked, true, intended));
    }

    public void HitResolved(World world, in CombatHit hit)
    {
        if (hit.Source == CombatHitSource.Melee && _blow is { } blow) (blow.Outcome, blow.Part) = (BlowOutcome.Hit, hit.Part);
    }

    public void Defended(World world, in CombatDefence defence)
    {
        if (_blow is { } blow && defence.Kind == CombatDefenceKind.Blocked) blow.Outcome = BlowOutcome.Blocked;
    }

    /// <summary>The body part a hit goes to, for Scissor; -1 leaves the game's roll.</summary>
    internal static int ForcedPart(MedicalState body, bool lowStrike, bool directionSix) => _current?._blow is { ForcedPart: >= 0 and var part }
        && part < body.Parts.Count && MedicalState.Weight(body.Parts[part], lowStrike, directionSix) > 0 ? part : -1;

    /// <summary>The world whose blow is being applied on this thread.</summary>
    [ThreadStatic] internal static Duels? _current;

    // --- what the fighters keep of it ---

    void Remember(World world, BlowNote blow)
    {
        double now = Now(world);
        var (a, v) = (blow.A, blow.V);
        ulong attacker = Key(world, blow.Attacker), victim = Key(world, blow.Victim);
        bool landed = blow.Outcome == BlowOutcome.Hit, blocked = blow.Outcome == BlowOutcome.Blocked;
        if (blocked && v is { Dual: true }) MemoryOf(v).Blocked(O, v.Stance, attacker, blow.Parried, now);
        if (blocked && v is not null && a is { Dual: true }) MemoryOf(v).Press(O, attacker, a.Stance, now);
        if (landed) a?.Memory?.Break(victim);
        if (v is { Dual: true }) Show(world, blow, v);
        if (v is { Dual: true } && !CharacterFacts.Down(world.Characters.Cold(blow.Victim)!))
        {
            if (MemoryOf(v).Aimed(O, v.Stance, now) && Traces.On) Traces.Write(world, () => $"flow {blow.Victim}");
        }
        if (v is { Dual: true } && O.On(SettingId.SplitOn) && v.Stance.Rank >= O.I(SettingId.SplitMinTier)) MemoryOf(v).Attacked(attacker, now);
        if (!landed || !blow.Twin || a is not { Dual: true }) return;
        if (blow.ForcedPart < 0) MemoryOf(a).ScissorFirst(victim, blow.Part, blow.Second, now);
        if (blow.Second && _chooser.HasMugen(a.Stance) && Roll(world, a.Key, Salt.Mugen, blow) < O.At(SettingId.MugenChain, a.Stance.Path))
            MemoryOf(a).Pick.ChainAt = now;
    }

    // --- the second enemy ---

    int Flanker(World world, BlowNote blow, double now)
    {
        var a = blow.A!;
        if (!O.On(SettingId.SplitOn) || a.Stance.Rank < O.I(SettingId.SplitMinTier) || a.Memory is not { } memory || !memory.MaySplit(blow.Sequence, blow.Number, now)) return -1;
        var table = world.Characters;
        var me = table.Previous[blow.Attacker];
        float reach = O.F(SettingId.SplitReach) * 0.5f * a.Second.Traits.Length;
        float arc = MathF.Cos(Math.Clamp(O.F(SettingId.SplitArcDeg), 0, 360) * 0.5f * MathF.PI / 180);
        int best = -1;
        float nearest = float.MaxValue;
        for (int n = 0; n < table.HighWater; n++)
        {
            if (n == blow.Attacker || n == blow.Victim || table.Cold(n) is not { Fighter: not null } cold) continue;
            if (!memory.AttackedBy(Key(world, n), O.Ms(SettingId.SplitAttackerMs), now) || CharacterFacts.Down(cold)) continue;
            if (_combat._zones.Contains(blow.Attacker, n)) continue;   // the swing reaches it by itself
            float gap = CombatTuning.Gap(me.Position, table.Previous[n].Position, table.Cold(blow.Attacker)!, cold);
            var to = table.Previous[n].Position - me.Position;
            float distance = MathF.Sqrt(to.X * to.X + to.Z * to.Z);
            if (gap > reach || distance > 0.01f && (to.X * MathF.Sin(me.Yaw) + to.Z * MathF.Cos(me.Yaw)) / distance < arc || gap >= nearest) continue;
            (best, nearest) = (n, gap);
        }
        return best >= 0 && Roll(world, a.Key, Salt.Split, blow) < O.At(SettingId.SplitChance, a.Stance.Path) ? best : -1;
    }

    // --- experience ---

    void Learn(World world, BlowNote blow)
    {
        bool reached = blow.Outcome is BlowOutcome.Hit or BlowOutcome.Blocked;
        if (blow.Lessons is { } lessons)
            foreach (var (who, from, to, amount, ratio) in lessons)
            {
                // An exchange of the second blade teaches the second weapon's skill; one that missed stays the main one's.
                if (reached) who.Stats!.Gain(to, amount * ratio, CharacterStats.XpCap, ExperienceSource.Other);
                else who.Stats!.Gain(from, amount, CharacterStats.XpCap, ExperienceSource.Other);
            }
        var lesson = blow.Outcome switch { BlowOutcome.Hit => Lesson.Hit, BlowOutcome.Blocked => Lesson.WasBlocked, _ => Lesson.Missed };
        if (blow.V is { Dual: true } v && reached) MemoryOf(v).Reached(Key(world, blow.Attacker), Now(world));
        if (blow.A is { Ours: true }) Teach(world, blow, blow.Attacker, blow.Victim, lesson);
        if (blow.V is { Ours: true } && reached) Teach(world, blow, blow.Victim, blow.Attacker, lesson == Lesson.Hit ? Lesson.HitTaken : Lesson.Blocked);
    }

    void Teach(World world, BlowNote blow, int slot, int other, Lesson lesson)
    {
        var table = world.Characters;
        var (cold, foe, d) = (table.Cold(slot)!, table.Cold(other)!, At(slot)!);
        bool mine = slot == blow.Attacker;
        var skill = (d.Dual ? d.Main : d.LeftBlade).Weapon.Skill;
        float level = Level(world, d.Id, cold);
        float his = mine ? CombatSystem.DefenceRating(world, other, foe, foe.Fighter!, guard: false) : CombatSystem.AttackRating(world, other, foe, foe.Fighter!);
        float race = cold.Race!.StatMultiplier(lesson == Lesson.HitTaken ? StatsEnumerated.MeleeDefence : skill);
        float amount = Training.Amount(O, lesson, _combat._xp.EventUnit * _data.BodyOptions.GlobalDamageMultiplier, _combat._xp.SkillDifferenceFactor(level, his),
            race, blow.Move?.Twin == true, mine && d.Memory is { Pick.Riposte: >= 0 and var riposte } && riposte == blow.Move?.Technique, blow.Parried,
            d.Memory?.Outnumbered(O, Now(world)) == true, d.Dual ? d.Main.Traits.Training * d.Second.Traits.Training : d.LeftBlade.Traits.Training,
            d.Dual ? Math.Min(d.Stance.SkillMain, d.Stance.SkillOff) : cold.Stats![skill], level);
        if (amount <= 0) return;
        float next = _rules.Skill.Gain(cold.Stats!, amount);
        if (next != level) world.SaveFields.SetFloat(d.Id, Saved, LevelKey, next);
    }

    public float Gain(World world, in ExperienceGain gain) => gain.Amount;

    public ExperienceGain Adjust(World world, in ExperienceGain gain)
    {
        if (!Stopped && gain.Source == ExperienceSource.Training) return Drill(world, gain);
        if (Stopped || _blow is not { } blow || gain.Source != ExperienceSource.Combat) return gain;
        bool mine = blow.A is { Dual: true } a && gain.Character == a.Id && blow.Second;
        bool parry = !mine && blow is { Parried: true, V: { } v } && gain.Character == v.Id;
        if (!mine && !parry) return gain;
        var d = mine ? blow.A! : blow.V!;
        var (main, second) = (d.Main.Weapon.Skill, d.Second.Weapon.Skill);
        if (gain.Skill != main || main == second) return gain;
        var table = world.Characters;
        var cold = table.Cold(gain.Character.Slot)!;
        int other = mine ? blow.Victim : blow.Attacker;
        var foe = table.Cold(other)!;
        float his = mine ? CombatSystem.DefenceRating(world, other, foe, foe.Fighter!, guard: false) : CombatSystem.AttackRating(world, other, foe, foe.Fighter!);
        float race = cold.Race!.StatMultiplier(StatsEnumerated.Weapons);
        float of = _combat._xp.SkillDifferenceFactor(cold.Stats!.Stored(main) * race, his);
        float ratio = MathF.Abs(of) > 0.001f ? _combat._xp.SkillDifferenceFactor(cold.Stats.Stored(second) * race, his) / of : 1;
        (blow.Lessons ??= []).Add((cold, main, second, gain.Amount, MathF.Max(0, ratio)));
        return gain with { Amount = 0 };
    }

    // --- speed ---

    /// <summary>The stance's rate: both blades' weight, more Dexterity, the Path. Asked on any thread.</summary>
    public float Rate(World world, in CombatSpeedAsk ask)
    {
        if (Stopped || ask.Kind is not (CombatSpeedKind.Attack or CombatSpeedKind.Block) || Of(ask.Character) is not { Ours: true } d) return ask.Rate;
        if (d.FightsLeft) return ask.Rate * _rules.Left.Speed(d.LeftSkill);
        int slot = ask.Character.Slot;
        if (world.Characters.Cold(slot) is not { Fighter: { Unarmed: false } fighter, Stats: { } stats, Medical: { } medical } cold) return ask.Rate;
        bool block = ask.Kind == CombatSpeedKind.Block;
        var k = _combat._constants;
        float strength = stats[StatsEnumerated.Strength], whole = medical.StatMultiplier(StatsEnumerated.Strength);
        float Share(float weight) => 0.5f + 0.5f * MathF.Min(1, fighter.EncumbranceFactor + 0.5f)
            * (1 - Math.Clamp(_combat._xp.WeaponWeightStrengthFactor(weight, strength, whole) / (k.WeightStrengthDiffMax > 0 ? k.WeightStrengthDiffMax : 1), 0, 1));
        float rate = ask.Rate * Share(d.Stance.Weight) / Share(fighter.Weapon!.Stats.CombatWeight);
        float skill = block ? CombatSystem.DefenceRating(world, slot, cold, fighter) : CombatSystem.AttackRating(world, slot, cold, fighter);
        bool flow = !block && d.Memory is { } memory && memory.InFlow(O, d.Stance, Now(world));
        return _rules.Stance.Rate(rate, d.Stance, CombatSystem.Eff(cold, StatsEnumerated.Dexterity), skill, block,
            (flow ? 1 + Math.Clamp(O.F(SettingId.FlowSpeed), 0, 1) : 1) * (block ? d.Tuning.BlockSpeed : d.Tuning.AttackSpeed), flow ? O.F(SettingId.FlowCapBonus) : 0);
    }
}
