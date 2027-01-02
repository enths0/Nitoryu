using HarmonyLib;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// The two-blade stance of every character: who has it, what it changes and what is saved. The fight itself is in the other parts of this class.
/// Stances are judged in the serial <see cref="Inputs"/>, so the parallel phases only read them.
/// </summary>
internal sealed partial class Duels : ICharacterLoadedObserver, IPausedCommandHandler, IStateHashed, ICombatHitFilter, ICombatHitObserver,
    ICombatDefenceObserver, ICombatSpeedFilter, IExperienceFilter
{
    const CharacterSaveRecord Saved = CharacterSaveRecord.Stats;
    const string LevelKey = "NIT_ambidexterity", OffKey = "NIT_dual_off", AnyKey = "NIT_any_weapon", RankKey = "NIT_rank", PortsKey = "NIT_meitou_ports";
    const string Modifier = "nitoryu";
    const double JudgeEveryMs = 500;   // as the original keeps a judged stance
    static readonly int[] SeedTypes = [0, 1, 2];

    /// <summary>The port gave up: every hook lets the game through until the client is started again.</summary>
    internal static volatile bool Stopped;
    static string? _why;
    internal static Harmony? Harmony;
    internal static Action<string> Say = _ => { };

    readonly Rules _rules;
    readonly CombatSystem _combat;
    readonly PopulationData _data;
    float _seedShare;
    bool _foreignCounts;
    Duelist?[] _duelists = [];
    readonly PlayTally _tally;
    Chooser _chooser;
    bool _checked, _left;
    long _tick = -1;
    (bool Skill, float Value)? _testPlayer, _testNpc;
    bool _forceTier, _rankUpMessage;
    Options? _settledFor;

    internal Duels(Rules rules, SystemBuildContext build)
    {
        _rules = rules;
        _data = build.Data;
        _combat = build.Standard.OfType<CombatSystem>().First();
        _tally = new(rules.Techniques.Count);
        Settle();
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_chooser))]
    void Settle()
    {
        _chooser = new(O, _rules.Stance, _rules.Moves, _tally);
        // The original looks for the other plugin's DLL; here the client itself says when a mod's move plays, so there is nothing to look for.
        _foreignCounts = O.Text(SettingId.ForeignMode).Trim() is not ("off" or "0");
        _seedShare = O.F(SettingId.AmbSeed);
        _rules.Addons.Open = O.On(SettingId.Addons);
        _testPlayer = TestRule("ambidexterity");
        _testNpc = TestRule("npc_ambidexterity");
        _forceTier = O.Ini.Number("Test", "force_tier") is not null;
        _rankUpMessage = O.Ini.On("Stats", "rank_up_message");
        _settledFor = O;
    }

    Options O => _rules.Options;

    (bool Skill, float Value)? TestRule(string key) =>
        O.Ini.Text("Test", key)?.Trim() == "skill" ? (true, 0) : O.Ini.Number("Test", key) is >= 0 and var set ? (false, (float)set) : null;

    /// <summary>Game milliseconds for everything that waits or fades. A server under load makes its ticks twice as long while the world runs
    /// (docs/dedicated-server.md "Slowshift"), so the time before the last change is kept apart: a plain Tick * TickSeconds would jump.</summary>
    internal double Now(World world) => At(world, world.Tick);

    /// <summary>The clock at a tick; before the last change of length only right back to the change before it.</summary>
    double At(World world, long tick) => _past + (tick - _since) * (double)(tick < _since ? _before : _step == 0 ? world.TickSeconds : _step) * 1000;

    void Wind(World world)
    {
        if (_step == world.TickSeconds) return;
        if (_step != 0) (_past, _since, _before) = (Now(world), world.Tick, _step);
        _step = world.TickSeconds;
        if (Traces.On) Traces.Write(world, () => FormattableString.Invariant($"clock {Now(world):0} {_step * 1000:0.0}"));
    }

    double _past;
    long _since;
    float _step, _before;

    /// <summary>The character's record; null for an animal or a slot nobody was read from yet.</summary>
    internal Duelist? At(int slot) => (uint)slot < (uint)_duelists.Length ? _duelists[slot] : null;

    Duelist? Of(CharacterId id) => At(id.Slot) is { } d && d.Id == id ? d : null;

    FightMemory MemoryOf(Duelist d) => d.Memory ??= new(_rules.Moves.Cooldowns);

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        if (!_checked) FirstTick(world);
        _tick = world.Tick;
        Wind(world);
        if (!ReferenceEquals(_settledFor, O))
        {
            Settle();
            foreach (var d in _duelists) if (d is not null) d.Read = null;
        }
        if (Stopped)
        {
            if (!_left) Leave(world);
            return;
        }
        var table = world.Characters;
        if (_duelists.Length < table.HighWater) Array.Resize(ref _duelists, Math.Max(table.HighWater, _duelists.Length * 2));
        SettingsCommand? set = null;
        foreach (var command in commands)
        {
            if (command is StanceCommand stance) Turn(world, stance);
            else if (command is SettingsCommand settings) set = settings;
        }
        // A dragged slider sends many: the last one says it all.
        if (set is not null && _rules.Take(set.Changes))
        {
            Settle();
            foreach (var d in _duelists) if (d is not null) d.Read = null;
        }
        int period = Math.Max(1, (int)(JudgeEveryMs / 1000 / world.TickSeconds));
        for (int i = 0; i < table.HighWater; i++)
        {
            if (table.Cold(i) is not { Stats: not null, Medical: not null, Race: not null, Fighter: { IsAnimal: false } fighter } cold)
            {
                Forget(_duelists[i]);
                _duelists[i] = null;
                continue;
            }
            var id = table.IdOf(i);
            var d = _duelists[i];
            if (d is not null && d.Id != id)
            {
                Forget(d);
                _duelists[i] = d = null;
            }
            if (!table.TryResolveNext(id, out _)) continue;   // made in this tick, or a player's fighter that a server took out of the world
            if (d is null) _duelists[i] = d = Meet(world, id);
            if (d.Played.First >= 0) Count(d);
            if (d.Drilled > 0) Drill(world, d, cold);
            bool drawn = Drawn(cold, fighter);
            bool changed = !ReferenceEquals(d.Read, fighter);
            if (changed) ReadPair(d, cold, fighter);
            if (changed || !ReferenceEquals(d.Held, fighter.Weapon) || d.Drawn != drawn || (world.Tick + i) % period == 0)
            {
                (d.Held, d.Drawn) = (fighter.Weapon, drawn);
                Judge(world, i, d, cold, fighter);
            }
            Handle(world, i, d, cold);
            Observe(world, d, cold);
        }
        Tell(world);
    }

    // The client may have been given another port after all: its patches are there before the world's first tick.
    void FirstTick(World world)
    {
        Worlds.AddOrUpdate(world, this);
        _checked = true;
        if (!OtherPorts.Patched()) return;
        Stopped = true;
        Harmony?.UnpatchAll(Harmony.Id);
        Say("another Nitoryu port is patching the game, this one is off");
    }

    /// <summary>Whether the client still runs this system; an error in a hook makes it switch a system off.</summary>
    internal bool Runs(World world) => world.Tick - _tick is 0 or 1;

    /// <summary>Something of ours failed: a plain fight is better than half a stance. Any thread.</summary>
    internal static void Stop(string why)
    {
        if (Stopped) return;
        Interlocked.CompareExchange(ref _why, why, null);
        Stopped = true;
        Say($"stopped: {why}");
    }

    // The stances and their modifiers go, the saved numbers stay.
    void Leave(World world)
    {
        _left = true;
        for (int i = 0; i < Math.Min(_duelists.Length, world.Characters.HighWater); i++)
            if (_duelists[i] is not null) world.Characters.Cold(i)?.Stats?.Modifiers.RemoveAll(Modifier);
        Array.Clear(_duelists);
        if (Last is { } last && ReferenceEquals(last, this)) _last = null;
        if (_why is not null) world.Post(_rules.Texts.Stopped);
    }

    // --- switches and saves ---

    // On a server a command comes from any of its players: each may switch only the characters the game lets that player order.
    void Turn(World world, StanceCommand command)
    {
        if (world.Players.SeatOf(command) is not { } seat) return;
        bool alone = seat.Id == 0 && !Net.Serves(world);
        foreach (var id in command.Characters)
        {
            if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { IsPlayer: true } || !(alone || world.Players.Orders(world.Characters, seat, id)) || Of(id) is not { } d)
            {
                if (Traces.On) Traces.Write(world, () => $"refused {command.Seat} {id.Slot}");
                continue;
            }
            if (command.Switch == StanceSwitch.Dual) d.Off = !command.On;
            else d.AnyWeapon = command.On;
            string key = command.Switch == StanceSwitch.Dual ? OffKey : AnyKey;
            bool set = command.Switch == StanceSwitch.Dual ? d.Off : d.AnyWeapon;
            // An untouched switch leaves no key, as in the original.
            if (set || world.SaveFields.Float(id, Saved, key) is not null) world.SaveFields.SetFloat(id, Saved, key, set ? 1 : 0);
            d.Read = null;
            if (Traces.On) Traces.Write(world, () => $"switched {command.Seat} {id.Slot} {command.Switch} {command.On}");
        }
    }

    // First sight of a character: its values from the save, those of the two older ports included.
    Duelist Meet(World world, CharacterId id)
    {
        var fields = world.SaveFields;
        if (fields.Float(id, Saved, PortsKey) is null)
        {
            bool found = false;
            void Take(string key, float? value)
            {
                if (value is not { } v) return;
                found = true;
                if (fields.Float(id, Saved, key) is null) fields.SetFloat(id, Saved, key, v);
            }
            Take(OffKey, fields.Bool(id, Saved, "nitoryu dual off") is { } off ? off ? 1 : 0 : null);
            Take(AnyKey, fields.Bool(id, Saved, "nitoryu any weapon") is { } any ? any ? 1 : 0 : null);
            Take(RankKey, fields.Int(id, Saved, "nitoryu rank seen"));
            if (found) fields.SetFloat(id, Saved, PortsKey, 1);
        }
        var cold = world.Characters.Cold(id.Slot)!;
        // The original's value wins: the client's own skill record is newer only where we wrote both.
        if (fields.Float(id, Saved, LevelKey) is >= 0 and < float.PositiveInfinity and var level) _rules.Skill.Set(cold.Stats!, level);
        else if (cold.Stats!.ModSkillsOrNull?.Get(_rules.Skill.Id) is { } port) fields.SetFloat(id, Saved, LevelKey, port);
        cold.Stats!.Modifiers.RemoveAll(Modifier);
        if ((fields.Float(id, Saved, LevelKey) is not null || fields.Float(id, Saved, PortsKey) is not null) && Traces.On)
            Traces.Write(world, () => FormattableString.Invariant($"met {id.Slot} {fields.Float(id, Saved, LevelKey) ?? -1} {fields.Float(id, Saved, OffKey) ?? -1} {fields.Float(id, Saved, AnyKey) ?? -1} {fields.Float(id, Saved, RankKey) ?? -1} {cold.Stats.ModSkillsOrNull?.Get(_rules.Skill.Id) ?? -1}"));
        return new Duelist
        {
            Id = id, Key = Rng.Key(id), Off = fields.Float(id, Saved, OffKey) is > 0, AnyWeapon = fields.Float(id, Saved, AnyKey) is > 0,
            RankSeen = fields.Float(id, Saved, RankKey) is { } rank ? (int)rank : null,
        };
    }

    public void Loaded(World world, in CharacterLoaded notice)
    {
        if (At(notice.Character.Slot) is not { } d) return;
        Forget(d);
        _duelists[notice.Character.Slot] = null;   // read again from the save it came with
    }

    /// <summary>Dual Wielding of a character. A value a mod or the player set is a floor: it raises a lower one and is outgrown like any other.</summary>
    internal float Level(World world, CharacterId id, CharacterCold cold)
    {
        float? known = cold.Stats!.ModSkillsOrNull?.Get(_rules.Skill.Id);
        float floor = _rules.Authored.Skill(cold.RecordId, _data.FactionId(cold.Faction));
        float level = Math.Max(known ?? Seed(cold.Stats), floor);
        if (level != known) Keep(world, id, cold.Stats, level);
        return level;
    }

    // [Test] in the ini: a Dual Wielding that is counted but never kept. "skill": the best weapon skill of a pair.
    float? Tested(CharacterCold cold) => (cold.IsPlayer ? _testPlayer : _testNpc) switch
    {
        { Skill: true } => BestSkill(cold.Stats!),
        { Value: var set } => set,
        _ => null,
    };

    void Keep(World world, CharacterId id, CharacterStats stats, float level)
    {
        _rules.Skill.Set(stats, level);
        world.SaveFields.SetFloat(id, Saved, LevelKey, level);
    }

    // Who has fought with one blade starts with a share of the best weapon skill a pair can use.
    float Seed(CharacterStats stats) => _seedShare * BestSkill(stats);

    float BestSkill(CharacterStats stats)
    {
        float best = 0;
        foreach (int type in SeedTypes)
            if (_rules.Stance.Allows(type)) best = Math.Max(best, stats.Stored(WeaponInstance.SkillOf(type)));
        return best;
    }

    // --- the pair ---

    static bool Drawn(CharacterCold cold, Fighter fighter) =>
        !fighter.Unarmed && !cold.FistsDrawn && (cold.InCombat || cold.DrawnWeapon == CombatSystem.MeleeDrawn(fighter));

    void ReadPair(Duelist d, CharacterCold cold, Fighter fighter)
    {
        d.Read = fighter;
        d.BackSecond = null;
        d.Paired = false;
        d.ArmourCut = fighter.ArmourItems.Sum(i => ArmourCut(i.Record));
        if (fighter.BackWeapon is null || cold.Inventory is null) return;
        var back = cold.Inventory.Items.Where(i => i.Section == "back" && i.Type == FcsRecordType.Weapon).Skip(1).FirstOrDefault();
        if (back is not null && _data.Combat.Weapon(back.Record) is { } data)
        {
            var c = _data.Combat;
            d.BackSecond = WeaponInstance.Create(back.Level * 0.01f, data, c.Manufacturer(back.CompanyId), c.WeaponMaterial(back.MaterialId), c.Constants);
        }
        d.Paired = d.BackSecond is not null || fighter.HipWeapon is not null;
    }

    float ArmourCut(string id)
    {
        if (_data.Db.Find(id) is not { } record) return 0;
        if (new Fields(record).Float("nitoryu dual wielding cut") is >= 0 and var own) return own;
        return record.GetInt("class") switch { 3 => O.F(SettingId.ArmourHeavyCut), 2 => O.F(SettingId.ArmourMediumCut), _ => 0 };
    }

    void Judge(World world, int slot, Duelist d, CharacterCold cold, Fighter fighter)
    {
        if (cold.IsPlayer) Level(world, d.Id, cold);
        var before = d.Stance.Reason;
        d.Stance = Stand(world, slot, d, cold, fighter);
        GoLeft(world, d, cold, fighter);
        Lean(world, slot, d, cold);
        if (d.Stance.Reason != before && Traces.On) Traces.Write(world, () => "stance " + Describe(d.Id));
        if (d.Memory is { } memory && CharacterFacts.Down(cold)) memory.EndFlow(Now(world));
        if (d.Dual && cold.IsPlayer) NoteRank(world, d, cold);
        d.Sheet = cold.IsPlayer ? Read(world, slot, d, cold, fighter) : null;
    }

    Stance Stand(World world, int slot, Duelist d, CharacterCold cold, Fighter fighter)
    {
        if (!d.Paired) return Stance.None(StanceReason.Layout);
        if (_data.Db.Find(cold.Race!.StringId)?.GetInt("nitoryu rig") == 2) return Stance.None(StanceReason.RaceRefused);
        if (!d.Drawn || fighter.Weapon is not { } held) return Stance.None(StanceReason.NotDrawn);
        WeaponInstance first = fighter.BackWeapon!, second = d.BackSecond ?? fighter.HipWeapon!;
        if (held != first && held != second) return Stance.None(StanceReason.HandsNotInPair);
        var other = held == first ? second : first;
        if (!_rules.Weapons.TryGetValue(held.Data.StringId, out var mainTraits) || !_rules.Weapons.TryGetValue(other.Data.StringId, out var otherTraits))
            return Stance.None(StanceReason.TypeNotAllowed);
        (d.Main, d.Second) = (new(held, mainTraits), new(other, otherTraits));
        d.FromHip = d.BackSecond is null && other == second;
        d.Shape = Blades.Shape(O, mainTraits.Length, otherTraits.Length);

        var pair = MayPair(d, cold.IsPlayer, d.Main, d.Second, out d.Tuning);
        if (!pair.Allowed) return Stance.None(Reason(pair.Reason));
        if (!otherTraits.Bare) return Stance.None(StanceReason.NoBareMesh);
        if (!cold.Medical!.ArmWorks(left: true) || !cold.Medical.ArmWorks(left: false)) return Stance.None(StanceReason.Arm);
        if (cold.IsPlayer && d.Off) return Stance.None(StanceReason.ToggledOff);

        var stats = cold.Stats!;
        string? faction = _data.FactionId(cold.Faction);
        return _rules.Stance.Judge(new StanceFacts(cold.IsPlayer, _rules.Authored.Named(cold.RecordId, faction), stats[held.Skill], stats[other.Skill],
            CombatSystem.Eff(cold, StatsEnumerated.Dexterity), CombatSystem.Eff(cold, StatsEnumerated.Strength),
            CombatSystem.AttackRating(world, slot, cold, fighter) - d.AttackShift * stats.Scale,
            CombatSystem.DefenceRating(world, slot, cold, fighter, guard: false) - d.DefenceShift, held.Stats.CombatWeight * d.Tuning.Weight, other.Stats.CombatWeight * d.Tuning.Weight,
            Tested(cold) ?? Level(world, d.Id, cold), _rules.Stance.LoadFactor(fighter.EncumbranceFactor), _rules.Stance.ArmourFactor(d.ArmourCut),
            _rules.Authored.Path(cold.RecordId, faction)));
    }

    // The second weapon's bonuses, clumsiness and the divided guard, as a modifier of the two stats: the game's own sums read them everywhere,
    // the block contest and who strikes first included, and they are never trained or saved.
    void Lean(World world, int slot, Duelist d, CharacterCold cold)
    {
        float attack = 0, defence = 0;
        if (d.Dual)
        {
            var off = d.Second.Weapon.Stats;
            bool inside = CombatSystem.CloseQuarters(world, slot);
            bool mixed = d.Main.Traits.Facts.Category != d.Second.Traits.Facts.Category;
            attack = Blades.AttackBonus(O, off.AttackMod, off.IndoorsMod, inside) - d.Stance.Clumsy;
            defence = Blades.DefenceBonus(O, off.DefenceMod, off.IndoorsMod, inside, mixed) - d.Stance.Clumsy - d.Stance.Divided;
        }
        else if (d.FightsLeft) defence = -_rules.Left.Defence(d.LeftSkill);
        if (attack == d.AttackShift && defence == d.DefenceShift) return;
        (d.AttackShift, d.DefenceShift) = (attack, defence);
        if (!d.Ours)
        {
            cold.Stats!.Modifiers.RemoveAll(Modifier);
            return;
        }
        cold.Stats!.Modifiers.Set(Modifier, StatsEnumerated.MeleeAttack, attack);
        cold.Stats.Modifiers.Set(Modifier, StatsEnumerated.MeleeDefence, defence);
    }

    void NoteRank(World world, Duelist d, CharacterCold cold)
    {
        int rank = d.Stance.Rank;
        if (_forceTier || d.RankSeen >= rank) return;
        bool news = d.RankSeen is not null;   // the first sight of an old character is no news
        d.RankSeen = rank;
        world.SaveFields.SetFloat(d.Id, Saved, RankKey, rank);
        if (!news || !_rankUpMessage || world.Players.Played(cold.Faction) is not { } played) return;
        var t = _rules.Texts;
        string Fill(string text) => text.Replace("{who}", cold.Name).Replace("{rank}", t[$"stats.rank{rank}"]).Replace("{opens}", t[$"stats.rank{rank}_opens"]);
        if (t[$"stats.rank{rank}"].Length > 0) world.Systems.OfType<DialogueSystem>().FirstOrDefault()?.Say(world, d.Id, t[$"stats.rank{rank}"] + ".");
        foreach (string line in (string[])[t["stats.rank_up"], t[$"stats.rank{rank}_opens"].Length > 0 ? t["stats.rank_up_opens"] : ""])
        {
            if (line.Length == 0) continue;
            world.Post(played, Fill(line));
            if (Traces.On) Traces.Write(world, () => "message " + Fill(line));
        }
    }

    internal static string Status(ConsoleCommandContext context) => Last is { } duels
        ? string.Join("\n", context.Selected.Select(duels.Describe).DefaultIfEmpty("Nobody is selected").Append($"patches: {Patches.Patches.Report}")) : "No world";

    static WeakReference<Duels>? _last;
    static Duels? Last => _last is { } weak && weak.TryGetTarget(out var duels) ? duels : null;

    string Describe(CharacterId id)
    {
        if (Of(id) is not { } d) return $"{id.Slot}: not a duelist";
        var s = d.Stance;
        return FormattableString.Invariant($"{id.Slot}: {s.Reason} path {s.Path:0.0} rank {s.Rank}/{s.RankByPath} dual wielding {s.Effective:0.0} attack {d.AttackShift:+0.0;-0.0;0} defence {d.DefenceShift:+0.0;-0.0;0} speed {s.SpeedFactor:0.00} {d.Shape}{(d.FightsLeft ? " left hand" : d.LeftHanded ? " may use the left hand" : "")}, marks: {Marked(id)}");
    }

    string Marked(CharacterId id) => _marks?.GetValueOrDefault(id) is { } m ? FormattableString.Invariant(
        $"{(m.Flow > 0 ? $"flow {m.Flow:0.00} " : "")}{(m.Chain ? "mugen " : "")}{(m.Held > 0 ? $"holds {m.Held} " : "")}{(m.Stacks > 0 ? $"pressed {m.Stacks}" : "")}") : "";

    public void SlowWorld(World world)
    {
        if (!ReferenceEquals(Last, this)) _last = new(this);
    }

    public void Hash(ref StateHasher hasher)
    {
        Span<double> values = stackalloc double[FightMemory.ValueCountFor(_rules.Moves.Cooldowns)];
        foreach (var d in _duelists)
        {
            if (d is null || d is { Paired: false, Memory: null, LeftHanded: false }) continue;
            hasher.Add(d.Id);
            hasher.Add(d.Off);
            hasher.Add(d.AnyWeapon);
            hasher.Add((int)d.Stance.Reason);
            hasher.Add(d.Stance.Path);
            hasher.Add(d.Stance.Rank);
            hasher.Add(d.LeftHanded);
            if (d.Memory is { } memory)
            {
                memory.CopyValues(values);
                foreach (double value in values) hasher.Add(value);
            }
        }
        foreach (int count in _tally.Counts) hasher.Add(count);
    }
}
