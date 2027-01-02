using System.Globalization;
using Nitoryu.Core;

/// <summary>The settings, the stance, the choice of an attack and the memory of a fight, on made-up fighters.</summary>
static class Rules
{
    static readonly Options Default = new(IniFile.Parse(""), _ => null);

    internal static void Run(Action<bool, string> check)
    {
        Ini(check);
        Settings(check);
        EveryWay(check);
        Stances(check);
        Choice(check);
        Fight(check);
        Lessons(check);
        Guards(check);
        Postures(check);
        Hands(check);
    }

    static Options With(params (SettingId Id, string Value)[] own) => new(IniFile.Parse(""), s => own.FirstOrDefault(o => o.Id == s.Id && o.Value is not null).Value);

    static void Ini(Action<bool, string> check)
    {
        var ini = IniFile.Parse("""
            stray=1
            [moves]
            ; dash_slash=0
            DASH_SLASH = "0"
            dash_slash=1
            spin=
            nothing=5
            [NPC]
            skill = 12-A.mod:70, faction:x:1e2 ,bad, 3-B.mod:-4, :5
            opt_in= a , b,,
            [Test]
            l3_spin=0
            [moves]
            spin=0
            """);
        check(!ini.On("Moves", "dash_slash") && ini.On("Moves", "spin"), "ini: the first key counts, an empty one is absent, a second section is not read");
        var skill = ini.IdValues("NPC", "skill");
        check(skill.Count == 2 && skill["12-A.mod"] == 70 && skill["faction:x"] == 100, "ini: ids with values");
        check(ini.Ids("NPC", "opt_in").SetEquals(["a", "b"]), "ini: ids");
        foreach (string word in (string[])["twice", "moves.nothing is not", "l3_spin is now", "\"bad\"", "3-B.mod"])
            check(ini.Problems.Any(p => p.Contains(word)), $"ini: \"{word}\" is reported");
        check(ini.Problems.Count == 6, "ini: " + string.Join("; ", ini.Problems));
        var spin = ClipTable.All.First(c => c.Switch == "spin");
        check(!MoveBook.ClipIsOn(spin, ini) && MoveBook.ClipIsOn(spin, IniFile.Parse("[Animations]\nspin=1\n[Test]\nl3_spin=0")), "ini: an old switch is read until the new one is set");
    }

    static void Settings(Action<bool, string> check)
    {
        check(Default.Problems.Count == 0, "settings: the defaults are clean: " + string.Join("; ", Default.Problems));
        var both = new Options(IniFile.Parse("[Guard]\nback_min_tier=4"), s => s.Id switch
        {
            SettingId.BackGuardMinTier => "5", SettingId.WSkill => "0.5x", SettingId.TwinShare => "0:0,50:9", SettingId.OffHandShare => "0:0,oops",
            SettingId.PairOn => "yes", SettingId.TierDp => "", SettingId.Clumsy0 => SettingTable.Of(SettingId.Clumsy0).Default, _ => null,
        });
        check(both.I(SettingId.BackGuardMinTier) == 4 && both.Source(SettingId.BackGuardMinTier) == SettingSource.Ini, "settings: the ini beats FCS");
        check(both.F(SettingId.WSkill) == 0.5f && both.Source(SettingId.WSkill) == SettingSource.Fcs, "settings: a number is read from its start");
        check(both.At(SettingId.TwinShare, 50) == (float)SettingTable.Of(SettingId.TwinShare).High, "settings: a curve is held in its range");
        check(both.Text(SettingId.OffHandShare) == SettingTable.Of(SettingId.OffHandShare).Default, "settings: a broken curve is the default");
        check(both.On(SettingId.PairOn) && both.List(SettingId.TierDp).Length == 0, "settings: a broken switch is the default, an empty list is empty");
        check(both.Source(SettingId.Clumsy0) == SettingSource.Default, "settings: a default written in FCS is nobody's choice");
        check(both.Problems.Count == 2, "settings: " + string.Join("; ", both.Problems));
    }

    // Each setting from FCS, from the ini and, when it has a row, from the page.
    static void EveryWay(Action<bool, string> check)
    {
        foreach (var s in SettingTable.All)
        {
            string other = Other(s.Type, s.Default, s.Low, s.High);
            var fcs = new Options(IniFile.Parse(""), x => x.Id == s.Id ? other : null);
            check(fcs.Source(s.Id) == SettingSource.Fcs && fcs.Problems.Count == 0 && fcs.Value(s.Id) != Default.Value(s.Id), $"{s.FcsKey}: \"{other}\" from FCS is read as {fcs.Value(s.Id)}");
            if (s.IniKey.Length == 0) continue;
            var ini = new Options(IniFile.Parse($"[{s.IniSection}]\n{s.IniKey}={other}"), _ => null);
            check(ini.Source(s.Id) == SettingSource.Ini && ini.Problems.Count == 0 && ini.Value(s.Id) == fcs.Value(s.Id), $"{s.IniKey}: \"{other}\" from the ini is read as {ini.Value(s.Id)}");
        }
        string[] start = MenuValues.Read(Default);
        for (int i = 0; i < start.Length; i++)
        {
            var e = MenuTable.Entries[i];
            if (e.IniKey is null) continue;
            string[] now = [.. start];
            now[i] = e.Kind switch
            {
                MenuKind.Toggle or MenuKind.ListItem => start[i] == "1" ? "0" : "1",
                MenuKind.Choice => MenuValues.Choices(e).First(c => c.Value != start[i]).Value,
                _ => (float.Parse(start[i], CultureInfo.InvariantCulture) == (float)e.High ? e.Low : e.High).ToString(CultureInfo.InvariantCulture),
            };
            var changes = MenuValues.Changes(start, now);
            string[] read = MenuValues.Read(new Options(IniFile.Parse("").With(changes), _ => null));
            check(changes.Count == 1 && read[i] == now[i] && read.Where((r, n) => n != i && r != start[n]).Count() == 0, $"page: {e.IniSection}.{e.IniKey}: {start[i]} -> {now[i]}, read {read[i]}");
        }
    }

    static string Other(SettingType type, string usual, double low, double high)
    {
        string Number(double n) => n.ToString(CultureInfo.InvariantCulture);
        return type switch
        {
            SettingType.Bool => usual is "1" or "true" ? "0" : "1",
            SettingType.Int or SettingType.Float => Number(double.Parse(usual, CultureInfo.InvariantCulture) == high ? low : high),
            SettingType.Curve => $"0:{Number(low)},100:{Number(high)}",
            SettingType.List => "1, 2",
            _ => "something else",
        };
    }

    static StanceFacts Facts(float all, float ambi, bool player = true) =>
        new(player, false, all, all, all, all, all, all, 4, 4, ambi, 1, 1, -1);

    static void Stances(Action<bool, string> check)
    {
        var rules = new StanceRules(Default);
        var novice = rules.Judge(Facts(5, 5));
        var master = rules.Judge(Facts(100, 100));
        check(novice is { Dual: true, Rank: 0, Clumsy: > 0, SpeedFactor: < 1 }, $"stance: a novice {novice}");
        check(master is { Dual: true, Rank: 5, Divided: 0, SpeedFactor: > 1 }, $"stance: a master {master}");
        var held = rules.Judge(Facts(100, 59));
        check(held.Rank < held.RankByPath && rules.PoolSkill(held) < rules.Threshold(held.Rank + 1), $"stance: Dual Wielding holds the rank {held}");
        check(rules.Judge(Facts(100, 59) with { AuthoredPath = 95 }).Rank == 5, "stance: a set Path stands above the caps");
        check(rules.Judge(Facts(5, 5, player: false)).Reason == StanceReason.NpcDexterity, "stance: a weak NPC keeps one blade");
        check(rules.Judge(Facts(5, 5, player: false) with { OptedIn = true }).Dual, "stance: an NPC a mod named does not");
        check(new StanceRules(With((SettingId.NpcMode, "authored"))).Judge(Facts(100, 100, player: false)).Reason == StanceReason.NpcNotOptedIn, "stance: authored only");
        float slow = rules.Rate(1, novice, 5, 5, block: false), fast = rules.Rate(1, master, 100, 100, block: false);
        check(slow < 1 && fast > 1 && fast <= Default.F(SettingId.DualAttackCap), $"stance: rates {slow} {fast}");
        check(rules.Rate(3, master, 100, 100, block: false) == 3, "stance: another mod's higher rate stays");
        check(!rules.Allows(3) && !rules.Allows(6) && !rules.Allows(8) && rules.Allows(0), "stance: two-handed types never pair");
        check(Blades.Shape(Default, 10, 20) == PairShape.LongShort && Blades.Shape(Default, 20, 20) == PairShape.Equal, "stance: blade lengths");
    }

    sealed record Fields(string Id, MoveKind Kind, float Distance = 5, bool Main = false, int Cooldown = 0, float Min = 0, float Max = 0, float Chance = 1) : IRecordFields
    {
        public int? Int(string key) => key switch { "nitoryu move" => (int)Kind, "nitoryu cooldown ms" => Cooldown, _ => null };
        public float? Float(string key) => key switch
        {
            "attack distance" => Distance, "nitoryu min gap" => Min, "nitoryu max gap" => Max, "chance" => Chance, _ => null,
        };
        public bool? Bool(string key) => key switch { "use R arm" => Main, "use L arm" => !Main, _ => null };
        public string? Text(string key) => key == "nitoryu clip" ? "x_cut" : null;
    }

    // 0 the game's swing, 1 and 2 left, 3 main, 4 twin, 5 the X cut, 6 the Dash, 7 another mod's long dash
    static readonly MoveBook Book = new(
    [
        (1, new Fields("901-Nitoryu.mod", MoveKind.Single), true), (2, new Fields("902-Nitoryu.mod", MoveKind.Single), true),
        (3, new Fields("903-Nitoryu.mod", MoveKind.Single, Main: true), true), (4, new Fields("904-Nitoryu.mod", MoveKind.Twin), true),
        (5, new Fields("9-Nitoryu.mod", MoveKind.Finisher, Cooldown: 3000), true),
        (6, new Fields("10-Nitoryu.mod", MoveKind.Opener, Distance: 35, Cooldown: 12000, Min: 6, Max: 35, Chance: 3), true),
        (8, new Fields("905-Nitoryu.mod", MoveKind.Single), false),
    ], IniFile.Parse(""));

    sealed class Fake(float gap, int seed, int first = 0) : IDraws
    {
        readonly Random _random = new(seed);
        public float Roll() => _random.NextSingle();
        public int Own()
        {
            var fits = Book.All.Where(m => gap <= m.Distance).ToArray();
            return fits.Length == 0 ? -1 : fits[_random.Next(fits.Length)].Technique;
        }
        public int Game() => 0;
        public int First => first;
        public bool Usable(int technique) => true;
        public float Distance(int technique) => technique == 7 ? 40 : Book.Of(technique)?.Distance ?? 8;
        public bool OneHanded(int technique) => false;
    }

    static void Choice(Action<bool, string> check)
    {
        check(Book.All.Count == 6 && Book.Ignored.SequenceEqual(["905-Nitoryu.mod"]) && Book.LongDash!.Technique == 6 && Book.Cooldowns == 2, "moves: the registry");
        var rules = new StanceRules(Default);
        var tally = new PlayTally(9);
        var chooser = new Chooser(Default, rules, Book, tally);
        var ask = new PickAsk(rules.Judge(Facts(100, 100)), 0, 0, PairShape.Plain, 2, 0, false, false, double.NegativeInfinity);
        var memory = new PickMemory(Book.Cooldowns);
        var seen = new int[9];
        double lastTwin = -1e9;
        for (int i = 0; i < 2000; i++)
        {
            var now = ask with { Now = i * 1500 };
            int pick = chooser.Choose(now, new Fake(2, i), memory).Technique;
            check(pick is >= 1 and <= 4, $"choice: only our strikes up close, not {pick}");
            if (pick == 4)
            {
                check(now.Now - lastTwin >= Default.Ms(SettingId.MugenCooldownMs) || now.Now - lastTwin >= Default.At(SettingId.MugenCooldownMs, ask.Stance.Path), "choice: a twin waits for the last one");
                lastTwin = now.Now;
            }
            seen[pick]++;
            if (memory.Played.First >= 0) tally.Add(memory.Played.Rank, memory.Played.First);
        }
        check(Math.Abs(seen[1] - seen[2]) <= 2, $"choice: even picks {seen[1]} {seen[2]}");
        check(seen[4] > 0 && seen[3] > 0, $"choice: twins {seen[4]} and main strikes {seen[3]}");

        var cross = new PickMemory(2);
        check(chooser.Choose(ask with { Staggered = true }, new Fake(2, 1), cross).Technique == 5, "choice: a staggered enemy gets the X cut");
        check(chooser.Choose(ask with { Staggered = true, Now = 1000 }, new Fake(2, 1), cross).Technique != 5, "choice: the X cut has a cooldown");
        var dash = Enumerable.Range(0, 200).Select(i => (Memory: new PickMemory(2), Seed: i))
            .Select(x => chooser.Choose(ask with { Gap = 20 }, new Fake(20, x.Seed), x.Memory)).ToArray();
        check(dash.All(p => p.Technique is 6 or -1) && dash.Count(p => p.Technique == 6) > 150, "choice: the Dash from its distance, or walking in");
        var far = chooser.Choose(ask with { Gap = 38 }, new Fake(38, 1), new PickMemory(2));
        check(far is { Technique: -1, WalkIn: 5 }, $"choice: out of reach {far}");
        var weak = chooser.Choose(ask with { Stance = rules.Judge(Facts(5, 5)) }, new Fake(2, 3), new PickMemory(2));
        check(weak.Technique is 1 or 2 or 3 or 4, "choice: only our strikes before the first rank too");
        var plain = new Chooser(With((SettingId.OnlyMyStrikes, "0"), (SettingId.MainMoveShare, "0")), rules, Book, tally);
        check(plain.Choose(ask with { Stance = rules.Judge(Facts(5, 5)) }, new Fake(2, 3), new PickMemory(2)).Technique == 0, "choice: the game's swing when allowed");
        var shared = new PickMemory(2);
        shared.Use(Book.LongDash!, 0);
        check(plain.Choose(ask with { Gap = 39, Now = 100 }, new Fake(39, 1, first: 7), shared).Technique == 0, "choice: a long dash waits for ours");
        var copy = new PickMemory(2);
        copy.CopyFrom(shared);
        check(copy.Values().SequenceEqual(shared.Values()), "choice: a copy is the same");
        var pickValues = new double[shared.ValueCount];
        shared.CopyValues(pickValues);
        check(pickValues.SequenceEqual(shared.Values()), "choice: the copied values are the same");
    }

    static void Fight(Action<bool, string> check)
    {
        var rules = new StanceRules(Default);
        var master = rules.Judge(Facts(100, 100));
        var m = new FightMemory(0);
        check(!m.Series(1, 5, 1, 0) && m.Series(1, 5, 2, 500) && !m.Series(2, 5, 2, 600) && !m.Series(1, 5, 3, 9000), "fight: a series of one swing");
        var ask = new GuardAsk(master, PairShape.Plain, false, false, true, 70, 70);
        float chance = m.GuardChance(Default, ask, 0);
        check(chance is > 0 and <= 1 && m.GuardChance(Default, ask with { Stance = rules.Judge(Facts(5, 5)) }, 0) == 0, $"fight: the guard {chance}");
        m.Blocked(Default, master, 7, secondBlade: true, 0);
        check(m.GuardChance(Default, ask, 10) == 0 && m.Foe(0, 10) == 7 && m.Foe(9, 10) == 9 && m.Foe(0, 5000) == 0, "fight: a parry has a cooldown");
        for (int i = 0; i < 30; i++) m.Press(Default, 7, master, 0);
        int most = FightMemory.MostStacks(Default);
        double decay = Default.Ms(SettingId.PressureDecayMs);
        check(m.Pressure(Default, 7, 0) == most && m.Pressure(Default, 7, decay * 1.5) == most - 1 && m.Pressure(Default, 8, 0) == 0, "fight: Pressure fades");
        check(m.PressureLead(Default, 7, 0) == most && FightMemory.Tempo(Default, master) == 0
            && FightMemory.Tempo(With((SettingId.TempoOn, "1")), master) == 5, "fight: Pressure leads");
        m.Break(7);
        check(m.Pressure(Default, 7, 0) == 0, "fight: a hit on the master breaks it");
        int attacks = 0;
        while (!m.Aimed(Default, master, attacks * 10)) attacks++;
        check(attacks + 1 == Default.I(SettingId.FlowAttacks) && m.InFlow(Default, master, attacks * 10), $"fight: Flow after {attacks + 1}");
        check(!m.InFlow(Default, master, attacks * 10 + Default.Ms(SettingId.FlowDurationMs)), "fight: Flow ends");
        m.Reached(1, 0);
        m.Reached(1, 10);
        check(!m.Outnumbered(Default, 20), "fight: one enemy is no crowd");
        m.Reached(2, 30);
        check(m.Outnumbered(Default, 40) && !m.Outnumbered(Default, 1e6), "fight: two are");
        m.Attacked(3, 0);
        check(m.AttackedBy(3, 100, 50) && !m.AttackedBy(3, 100, 500) && !m.AttackedBy(4, 100, 50), "fight: who attacked");
        check(m.MaySplit(1, 1, 0) && !m.MaySplit(1, 1, 10) && m.MaySplit(1, 2, 10), "fight: one split a blow");
        m.ScissorFirst(3, 2, off: false, 0);
        check(m.ScissorSecond(Default, 3, off: false, 1) == -1 && m.ScissorSecond(Default, 3, off: true, 1) == 2 && m.ScissorSecond(Default, 3, off: true, 1) == -1, "fight: Scissor is for the other blade, once");
        var fightValues = new double[m.ValueCount];
        m.CopyValues(fightValues);
        check(fightValues.SequenceEqual(m.Values()), "fight: the copied values are the same");
    }

    static void Lessons(Action<bool, string> check)
    {
        float Learn(Lesson lesson, bool twin = false, bool riposte = false, bool parried = false, bool many = false, float lower = 50, float level = 50) =>
            Training.Amount(Default, lesson, 1, 1, 1, twin, riposte, parried, many, 1, lower, level);
        check(Learn(Lesson.Hit) > Learn(Lesson.WasBlocked) && Learn(Lesson.WasBlocked) > Learn(Lesson.Missed) && Learn(Lesson.Missed) > 0, "training: a hit teaches most");
        check(Training.Amount(With((SettingId.AmbXpPull, "1")), Lesson.Hit, 1, 1, 1, false, false, false, false, 1, 100, 0) == 2 * Learn(Lesson.Hit),
            "training: it catches up with the weapon skill");
        check(Learn(Lesson.Blocked, parried: true) >= Learn(Lesson.Blocked) && Learn(Lesson.Hit, many: true) >= Learn(Lesson.Hit), "training: deeds teach more");
        check(Training.Amount(Default, Lesson.Hit, float.NaN, 1, 1, false, false, false, false, 1, 1, 1) == 0, "training: never a broken number");
    }

    // One block as it is drawn, frame by frame: the clip of the side, the way in, the hold, the hit and the way out.
    static void Guards(Action<bool, string> check)
    {
        GuardRules All(params ClipId[] off) => new(id => !off.Contains(id), 30, 3, false);
        var rules = All();
        ClipId? Clip(GuardRules of, int direction, float? face, int rank, bool coin) => of.Block(of.Zone(direction, face), direction, rank, coin);
        check(Clip(rules, Cut.RearDown, 170, 3, false) == ClipId.BackHighMainHeld && Clip(rules, Cut.RearRight, -170, 5, false) == ClipId.BackLowMainHeld, "guard: one blade behind the back");
        check(Clip(rules, Cut.RearDown, 170, 2, false) is null && Clip(All(ClipId.BackHighMainHeld), Cut.RearDown, 0, 5, false) is null, "guard: the game's own block from behind below the rank");
        check(Clip(rules, Cut.Down, 10, 0, false) == ClipId.MainOverhead && Clip(rules, Cut.Left, -10, 0, false) == ClipId.AngledL && Clip(rules, Cut.Right, null, 0, false) == ClipId.AngledR, "guard: the front by the blow's side");
        check(Clip(rules, 4, 0, 0, true) == ClipId.MainBlock && Clip(rules, 4, 0, 0, false) == ClipId.Scissor && Clip(All(ClipId.Scissor), 4, 0, 0, false) == ClipId.MainBlock, "guard: one blade or two");
        check(Clip(rules, Cut.Down, 40, 5, false) is null && Clip(rules, Cut.Down, -40, 5, false) is null && Clip(rules, Cut.Dodge, 0, 5, false) is null, "guard: outside the cone and a dodge are the game's");
        check(new GuardRules(_ => true, 180, 3, true) is var open && Clip(open, Cut.Left, 90, 0, false) == ClipId.AngledR, "guard: the cone can be switched off, the sides swapped");

        float Length(ClipId id) => ClipTable.All[(int)id].Hold is { } hold ? hold.End / 30f : 1;
        // Runs frames of 10 ms and returns what was shown at each.
        List<(ClipId? Clip, float Time, float Weight, bool Swapped)> Play(GuardClips clips, ref double now, double ms, Func<GuardFrame, GuardFrame> of)
        {
            var shown = new List<(ClipId?, float, float, bool)>();
            for (double end = now + ms; now < end; now += 10)
            {
                clips.Update(of(new GuardFrame(now, ArmsPlay.Mirror) { Rank = 5 }));
                shown.Add((clips.Clip, clips.Time, clips.Weight, clips.Swapped));
            }
            return shown;
        }
        GuardFrame Behind(GuardFrame f) => f with { Play = ArmsPlay.Block, BlockDirection = Cut.RearDown, BlockFace = 180 };

        double t = 0;
        var c = new GuardClips(rules, Length);
        Play(c, ref t, 50, f => f);
        var held = Play(c, ref t, 3000, Behind);
        check(held.All(x => x.Clip == ClipId.BackHighMainHeld) && held.Skip(30).All(x => x.Time >= 7 / 30f - 0.001f && x.Time <= 25 / 30f + 0.001f && x.Weight == 1), "guard: held as long as the block lasts");
        check(held.Zip(held.Skip(1)).All(p => MathF.Abs(p.Second.Time - p.First.Time) < 0.011f), "guard: the hold never jumps");
        var hit = Play(c, ref t, 600, f => Behind(f) with { Blocked = 7 });
        check(hit[0].Clip == ClipId.BackHighMainHeldHit && hit[0].Swapped && hit[^1].Clip == ClipId.BackHighMainHeld && hit[^1].Weight == 1, "guard: a blocked hit goes back into the hold");
        var leave = Play(c, ref t, 1500, f => f with { Blocked = 7 });
        check(leave[0].Clip == ClipId.BackHighMainHeld && leave[^1].Clip is null && leave.Zip(leave.Skip(1)).All(p => p.Second.Clip is null || p.Second.Time > p.First.Time), "guard: then on to its end");

        c = new GuardClips(rules, Length);
        t = 0;
        Play(c, ref t, 50, f => f);
        var front = Play(c, ref t, 300, f => f with { Play = ArmsPlay.Block, BlockDirection = Cut.Down, BlockFace = 0 });
        check(front[^1].Clip == ClipId.MainOverhead && front[^1].Weight == 1, "guard: a front clip");
        var impact = Play(c, ref t, 100, f => f with { Play = ArmsPlay.Block, BlockDirection = Cut.Down, BlockFace = 0, Blocked = 3 });
        check(impact[0].Clip == ClipId.MainOverheadImpact && impact[0].Swapped, "guard: its blocked hit");
        var turned = Play(c, ref t, 400, f => Behind(f) with { Blocked = 3 });
        check(turned[5].Clip == ClipId.MainOverheadImpact && turned[20].Clip == ClipId.BackHighMainHeld, "guard: a new side counts once it lasts");
        var swing = Play(c, ref t, 20, f => f with { Play = ArmsPlay.Own, Blocked = 3 });
        check(swing[0].Clip is null, "guard: a swing takes the arms");
        var parry = Play(c, ref t, 40, f => f with { Blocked = 3, Parry = 9 });
        check(parry[0].Clip == ClipId.OffBlock, "guard: the second blade's parry");
        var back = Play(c, ref t, 40, f => f with { Blocked = 3, Parry = 10, ParryBehind = true, BlockDirection = Cut.RearDown });
        check(back[0].Clip == ClipId.BackHigh && back[0].Swapped, "guard: the second blade behind the back");
        var struck = Play(c, ref t, 200, f => f with { Blocked = 3, Parry = 10, Struck = 11 });
        check(struck[^1].Clip is null, "guard: a hit that gets through ends it");
        struck = Play(c, ref t, 50, f => f with { Blocked = 3, Parry = 10, Struck = 12 });
        check(struck[0].Clip == ClipId.HitTaken, "guard: a flinch");
        check(Play(c, ref t, 200, f => f with { Blocked = 3, Parry = 10, Struck = 12, Down = true })[^1].Clip is null, "guard: no clip on the ground");
        c = new GuardClips(rules, _ => 0);
        check(Play(c, ref t, 200, Behind).All(x => x.Clip is null), "guard: a skeleton without the clips");
        c = new GuardClips(rules, Length);
        check(Play(c, ref t, 100, f => f with { Blocked = 3, Parry = 10, Struck = 12 }).All(x => x.Clip is null), "guard: nothing from before the fighter was seen");
    }

    /// <summary>The stances between the actions and the blades in a run.</summary>
    static void Postures(Action<bool, string> check)
    {
        double t = 1000;
        var idle = new IdleStance(true, _ => 2);
        List<(ClipId? Clip, float Weight, float Body, bool Under)> Stand(double ms, int rank, bool free, bool action, bool moving)
        {
            var shown = new List<(ClipId?, float, float, bool)>();
            for (double end = t + ms; t < end; t += 10)
            {
                idle.Update(t, rank, free, action, moving);
                shown.Add((idle.Over?.Clip, idle.Over?.Weight ?? 0, idle.Over?.Body ?? 0, idle.Under is not null));
            }
            return shown;
        }
        check(Stand(200, 0, true, false, false).All(x => x.Clip is null), "stance: rank 0 has none");
        var fades = Stand(500, 3, true, false, false);
        check(fades[^1] is (ClipId.StanceRonin, 1, 1, false) && fades[20].Weight is > 0.3f and < 0.7f, "stance: fades in within 0.4 s");
        var other = Stand(900, 4, true, false, false);
        check(other[10] is { Under: true, Clip: ClipId.StanceKenshi } && other[^1] is (ClipId.StanceKenshi, 1, 1, false), "stance: a new rank crosses over");
        check(Stand(250, 4, true, false, true)[^1] is { Body: 0, Weight: 1 }, "stance: the legs are the game's in a step");
        check(Stand(120, 4, false, true, false)[^1].Clip is null, "stance: out of the way of an action in 0.1 s");
        idle = new IdleStance(false, _ => 2);
        check(Stand(300, 5, true, false, false).All(x => x.Clip is null), "stance: switched off");

        GaitRules Read(string ini) => GaitRules.Read(new Options(IniFile.Parse(ini), _ => null));
        check(Read("") is { Run: true, Jog: true, Stances: 4, FreeWeight: 0.5f }, "gait: the defaults");
        check(Read("[Animations]\nrun_style=4").Stances == 5 && Read("[Animations]\nrun_style=0").Stances == 8 && Read("[Animations]\nrun_stances=1,2,9").Stances == 11, "gait: the choice of runs");
        check(Read("[Animations]\nrun_stances=1,2").Of(7) == Read("[Animations]\nrun_stances=1,2").Of(7) && Read("[Animations]\nrun_stances=4").Of(7) is null, "gait: a fighter keeps its run");
        check(Enumerable.Range(1, 200).Select(k => Read("[Animations]\nrun_stances=1,2,3").Of((ulong)k)).Distinct().Count() == 3, "gait: every ticked run is seen");

        // Legs that make a pair of strides in 0.8 s; the clip's track is as long.
        t = 1000;
        var gaits = new Gaits(new GaitRules(true, true, 4, 0.5f), 9);
        List<(float Run, float Jog, float Phase, bool Locked, float Torso)> Go(double ms, float speed, bool free = true, bool action = false, bool legs = true)
        {
            var shown = new List<(float, float, float, bool, float)>();
            for (double end = t + ms; t < end; t += 10)
            {
                gaits.Begin(t, speed > 1, speed, 100);
                foreach (var hold in (Gaits.Hold[])[gaits.Run, gaits.Jog])
                    if (gaits.Fades(hold, free, action)) gaits.Follow(hold, legs ? (float)(t / 800 % 1) : null, 0.8f);
                shown.Add((gaits.Run.Shown ? gaits.Run.Weight : 0, gaits.Jog.Shown ? gaits.Jog.Weight : 0, gaits.Run.Phase, gaits.Run.Locked, gaits.Run.Torso));
            }
            return shown;
        }
        check(Go(300, 20).All(x => x is { Run: 0, Jog: 0 }), "gait: a walk is the game's");
        var jog = Go(400, 50);
        check(jog[^1] is { Run: 0, Jog: 1 }, "gait: a jog");
        var run = Go(600, 100);
        check(run[^1] is { Run: 1, Jog: 0 } && run.All(x => x.Run + x.Jog > 0.99f), "gait: a run over the jog with no gap");
        check(MathF.Abs(run[^1].Phase - (float)((t - 10) / 800 % 1)) < 0.001f && run[^1].Torso == 1 && gaits.Run.StanceWeight == 1, "gait: in step with the legs");
        var loose = Go(400, 100, legs: false);
        check(loose[^1] is { Locked: false, Torso: 0.5f } && gaits.Run.StanceWeight == 0, "gait: over another run only the trailing blades stay");
        var back = Go(300, 100);
        check(back.Zip(back.Skip(1)).All(p => (p.Second.Phase - p.First.Phase + 1) % 1 < 0.1f), "gait: eased back to the legs");
        check(Go(120, 100, false, true)[^1] is { Run: 0, Jog: 0 }, "gait: a swing takes the arms in 0.1 s");

        check(Stride.Find(x => 1 - MathF.Abs(x - 0.31f), 0.8f, 0.9f) is { } at && MathF.Abs(at - 0.31f / 0.8f) < 0.01f && Stride.Find(_ => 0.5f, 0.8f, 0.9f) is null, "gait: the phase of the legs");
    }

    /// <summary>A draw and a sheathe: which clip, and where the blades are seen.</summary>
    static void Hands(Action<bool, string> check)
    {
        double t = 0;
        HandsClock Clock(string ini = "") => new(HandsRules.Read(IniFile.Parse(ini)));
        List<(ClipId? Clip, BladesShown Shown)> Run(HandsClock clock, double ms, HandsFacts facts)
        {
            var shown = new List<(ClipId?, BladesShown)>();
            for (double end = t + ms; t < end; t += 10)
            {
                clock.Update(facts with { NowMs = t });
                shown.Add((clock.Clip, clock.Shown));
            }
            return shown;
        }
        HandsFacts away = new(0, false, true), dual = new(0, true, false), fight = dual with { Fights = true }, won = away with { FoeDown = true };

        var c = Clock();
        check(Run(c, 100, dual).All(x => x.Clip is null), "hands: a pair first seen drawn is not drawn again");
        c = Clock();
        Run(c, 50, away);
        var draw = Run(c, 2000, fight);
        check(draw[0] is (ClipId.Draw, BladesShown.OnBody) && draw[57].Shown == BladesShown.OnBody && draw[60] is (ClipId.Draw, BladesShown.Usual) && draw[^1].Clip is null, "hands: the blades stay on the body until the grip");
        var flick = Run(c, 3000, won);
        check(flick[0] is (ClipId.Chiburi, BladesShown.InHands) && flick[170] is (ClipId.Chiburi, BladesShown.SecondInHand) && flick[210] is (ClipId.Chiburi, BladesShown.Usual) && flick[^1].Clip is null, "hands: the flick after a won fight, then one blade after the other");
        Run(c, 1000, dual);
        check(Run(c, 100, won)[0].Clip == ClipId.Sheathe, "hands: one fight, one flick");
        check(Run(c, 100, dual)[^1] is (ClipId.Draw, _), "hands: drawn again in the middle");
        check(Run(c, 100, dual with { Busy = true })[0] is (null, BladesShown.Usual), "hands: a swing takes the arms");
        check(Run(c, 100, away with { Job = true })[0].Clip is null, "hands: a job needs the hands");
        Run(c, 100, fight);
        Run(c, 9000, dual);
        check(Run(c, 100, won with { Hip = true })[0].Clip == ClipId.SheatheHip, "hands: no flick long after the fight");
        check(Run(c, 50, away with { Job = true })[0].Clip is null, "hands: a job cuts a sheathe short");
        Run(c, 100, dual);
        check(Run(c, 100, dual with { Down = true })[0].Clip is null && Run(c, 100, away)[0].Clip == ClipId.Sheathe, "hands: down");
        Run(c, 100, dual);
        check(Run(c, 100, new(0, false, false))[0].Clip is null, "hands: the stance ended with a blade out");
        c = Clock("[Animations]\ndual_draw_hold=0\ndual_sheathe_main_blade=0\nsheathe_yields_to_jobs=0\ndual_chiburi=0");
        Run(c, 50, away);
        check(Run(c, 200, fight with { Hip = true })[^1] is (ClipId.DrawHip, BladesShown.Usual) && Run(c, 100, won with { Job = true })[0] is (ClipId.Sheathe, BladesShown.SecondInHand), "hands: the ini's switches");

        var clips = new GuardClips(new GuardRules(_ => true, 45, 3, false), _ => 2);
        GuardFrame Frame(ClipId? hands, float age) => new(t, ArmsPlay.Mirror) { Hands = hands, HandsAge = age };
        clips.Update(Frame(ClipId.Draw, 0.1f));
        check(clips.Clip == ClipId.Draw && MathF.Abs(clips.Time - 0.1f) < 0.001f, "hands: the clip is where the blades are");
        t += 100;
        clips.Update(Frame(ClipId.Sheathe, 0));
        check(clips.Clip == ClipId.Sheathe && clips.Swapped, "hands: the next one takes over");
        for (int i = 0; i < 12; i++) { t += 10; clips.Update(Frame(null, 0)); }
        check(clips.Clip is null, "hands: cut short");
    }
}
