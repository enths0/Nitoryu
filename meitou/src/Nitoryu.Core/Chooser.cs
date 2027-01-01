namespace Nitoryu.Core;

/// <summary>What one fighter remembers between its attacks. Times are the game's milliseconds.</summary>
public sealed class PickMemory(int cooldowns)
{
    const double Never = double.NegativeInfinity;

    readonly double[] _uses = Enumerable.Repeat(Never, cooldowns).ToArray();

    public double LastDouble { get; set; } = Never;
    public double CrossArmed { get; set; } = Never;
    /// <summary>The last of our ordinary strikes, not repeated while there is another.</summary>
    public int LastOwn { get; set; } = -1;
    public MoveKind Carried { get; set; }
    public double CarriedAt { get; set; } = Never;
    /// <summary>The strike that answered a block; it teaches more.</summary>
    public int Riposte { get; set; } = -1;
    /// <summary>Another mod's long dash that plays with one blade: the double hit was still on its cooldown.</summary>
    public int Quiet { get; set; } = -1;
    /// <summary>A block armed a riposte.</summary>
    public double CounterAt { get; set; } = Never;
    /// <summary>A landed twin armed another one (Mugen).</summary>
    public double ChainAt { get; set; } = Never;
    /// <summary>Strikes this pick added to the rank's tally.</summary>
    public (int Rank, int First, int Second) Played { get; set; } = (0, -1, -1);

    public bool Over(Move move, double now) => move.Cooldown < 0 || Passed(_uses[move.Cooldown], move.CooldownMs, now);

    public void Use(Move move, double now)
    {
        if (move.Cooldown >= 0) _uses[move.Cooldown] = now;
    }

    public void NotePlayed(int rank, int technique) => Played = (rank, technique, Played.First);

    public void CopyFrom(PickMemory other)
    {
        other._uses.CopyTo(_uses, 0);
        (LastDouble, CrossArmed, LastOwn, Carried, CarriedAt) = (other.LastDouble, other.CrossArmed, other.LastOwn, other.Carried, other.CarriedAt);
        (Riposte, Quiet, CounterAt, ChainAt, Played) = (other.Riposte, other.Quiet, other.CounterAt, other.ChainAt, other.Played);
    }

    /// <summary>How many values a memory with this many cooldowns gives in <see cref="Values"/> and <see cref="CopyValues"/>.</summary>
    public static int ValueCountFor(int cooldowns) => cooldowns + 12;

    /// <summary>How many values <see cref="Values"/> and <see cref="CopyValues"/> give.</summary>
    public int ValueCount => ValueCountFor(_uses.Length);

    /// <summary>The values of <see cref="Values"/> into a buffer of <see cref="ValueCount"/> places, without building a list.</summary>
    public void CopyValues(Span<double> values)
    {
        _uses.AsSpan().CopyTo(values);
        int at = _uses.Length;
        values[at++] = LastDouble;
        values[at++] = CrossArmed;
        values[at++] = LastOwn;
        values[at++] = (int)Carried;
        values[at++] = CarriedAt;
        values[at++] = Riposte;
        values[at++] = Quiet;
        values[at++] = CounterAt;
        values[at++] = ChainAt;
        values[at++] = Played.Rank;
        values[at++] = Played.First;
        values[at++] = Played.Second;
    }

    /// <summary>For a hash of the world's state.</summary>
    public IEnumerable<double> Values() =>
        [.. _uses, LastDouble, CrossArmed, LastOwn, (int)Carried, CarriedAt, Riposte, Quiet, CounterAt, ChainAt, Played.Rank, Played.First, Played.Second];

    internal static bool Passed(double last, double ms, double now) => now < last || now - last >= ms;

    internal static bool Within(double last, double ms, double now) => now >= last && now - last <= ms;
}

/// <summary>How often each strike was played, per rank and over all fighters, so short fights even out too.</summary>
public sealed class PlayTally(int techniques)
{
    const int Ranks = StanceRules.Ranks + 1;

    readonly int[] _counts = new int[Ranks * techniques];

    public int Of(int rank, int technique) => _counts[rank * techniques + technique];

    public void Add(int rank, int technique) => _counts[rank * techniques + technique]++;

    public ReadOnlySpan<int> Counts => _counts;
}

/// <summary>The game's side of one pick.</summary>
public interface IDraws
{
    /// <summary>The next random number, 0 to 1.</summary>
    float Roll();
    /// <summary>One draw from our own moves, weighed as the game weighs its techniques; -1 when none fits here.</summary>
    int Own();
    /// <summary>One draw of the game for the weapon in hand; -1 when nothing reaches.</summary>
    int Game();
    /// <summary>The first <see cref="Game"/> draw, the attack the game would start without us.</summary>
    int First { get; }
    /// <summary>The fighter may use this move of ours now, whatever the distance.</summary>
    bool Usable(int technique);
    float Distance(int technique);
    /// <summary>The record's <c>1 handed</c> flag.</summary>
    bool OneHanded(int technique);
    /// <summary>The pair may use this move of ours; <paramref name="listed"/> is what its record says. Another mod may say otherwise.</summary>
    bool Lets(Move move, bool listed) => listed;
}

/// <param name="Gap">The distance to the target past the fighter's own reach; a technique fits up to its own distance.</param>
/// <param name="Staggered">The target staggers. <paramref name="Pressed"/>: it carries every stack of this fighter's Pressure.</param>
/// <param name="LastBlock">When this fighter last stopped a blow, with either blade.</param>
/// <param name="BladeReady">The second blade is in the hand.</param>
/// <param name="TwoHandedPair">A mod let a two-handed weapon into the pair.</param>
public readonly record struct PickAsk(Stance Stance, int MainCategory, int OffCategory, PairShape Shape, float Gap, double Now, bool Staggered,
    bool Pressed, double LastBlock, bool BladeReady = true, bool TwoHandedPair = false);

/// <param name="Technique">-1: no attack from here, the fighter walks in.</param>
/// <param name="Window">An opener starts from this far past the reach: the fighter may stop there. Null: nothing to wait for.</param>
/// <param name="WalkIn">Only our strikes are allowed and none reaches: come this close. Null leaves the distance to the game.</param>
public readonly record struct Picked(int Technique, float? Window = null, float? WalkIn = null);

/// <summary>Which attack a fighter with two blades makes. Every stage of the original in its order.</summary>
public sealed class Chooser(Options options, StanceRules rules, MoveBook book, PlayTally tally)
{
    const int Budget = 32, ExactTries = 10, StrikeTries = 12, OnlyOwnTries = 16, OtherTries = 6;

    enum Hand { Off, Main }

    struct Draws(IDraws source)
    {
        public int Left = Budget;

        public int Own()
        {
            if (Left <= 0) return -1;
            Left--;
            return source.Own();
        }

        public int Game()
        {
            if (Left <= 0) return -1;
            Left--;
            return source.Game();
        }
    }

    public Picked Choose(in PickAsk ask, IDraws game, PickMemory memory)
    {
        var draws = new Draws(game);
        memory.Played = (0, -1, -1);
        if (ask.Stance.Rank < 1) return Finish(ask, game, ref draws, memory, game.First, false);

        bool special = Specials(ask.Stance), trigger = false;
        if (special)
        {
            trigger = ask.Staggered || ask.Pressed || Riposte(ask) && game.Roll() < options.F(SettingId.CrossRiposteChance);
            if (trigger) memory.CrossArmed = ask.Now;
            trigger |= PickMemory.Within(memory.CrossArmed, options.Ms(SettingId.CrossArmMs), ask.Now);
        }
        // Farther than any move of ours: the game's alone, nothing is rolled or used up.
        if (ask.Gap > options.F(SettingId.FarPickGap)) return Finish(ask, game, ref draws, memory, game.First, special);

        if (trigger)
        {
            for (int i = 0; i < book.Finishers.Count; i++)
            {
                var move = book.Finishers[i];
                if (!Finisher(ask, game, ref draws, memory, move)) continue;
                memory.CrossArmed = double.NegativeInfinity;
                return new(move.Technique);
            }
        }
        if (special)
        {
            for (int i = 0; i < book.Openers.Count; i++)
            {
                var move = book.Openers[i];
                bool waits = false;
                for (int j = 0; j < i && !waits; j++) waits = book.Openers[j].Priority > move.Priority && Up(book.Openers[j], ask, memory);
                if (!waits && Opener(ask, game, ref draws, memory, move)) return Finish(ask, game, ref draws, memory, move.Technique, special);
            }
        }
        int technique = SecondBlade(ask, game, ref draws, memory);
        if (technique < 0) technique = MainBlade(ask, game, ref draws, memory);
        return Finish(ask, game, ref draws, memory, technique >= 0 ? technique : game.First, special);
    }

    /// <summary>The X cut, the Dash and the Spin are open to this fighter.</summary>
    public bool Specials(in Stance s) => s.Dual && s.Rank >= 3 && s.Effective >= options.F(SettingId.SpecialMinAmbi);

    /// <summary>Another mod's long dash that hits with both blades.</summary>
    public bool Mirrors(in Stance s, int technique, float distance, PickMemory memory) =>
        options.On(SettingId.MirrorLongDash) && LongDash(technique, distance) && Specials(s) && memory.Quiet != technique;

    bool LongDash(int technique, float distance) => technique >= 0 && book.Of(technique) is null && distance >= options.F(SettingId.LongDashMin);

    bool Riposte(in PickAsk ask) => !ask.Staggered && !ask.Pressed && options.On(SettingId.CrossRiposte)
        && PickMemory.Within(ask.LastBlock, options.Ms(SettingId.CrossRiposteWindowMs), ask.Now);

    bool Up(Move move, in PickAsk ask, PickMemory memory) =>
        MoveBook.Available(move, ask.Stance) && ask.BladeReady && memory.Over(move, ask.Now);

    // A double hit waits for the last one; Mugen shortens the wait.
    bool DoubleReady(in PickAsk ask, PickMemory memory)
    {
        double wait = options.Ms(SettingId.DoubleHitCooldownMs);
        if (HasMugen(ask.Stance)) wait = Math.Min(wait, Math.Max(0, options.At(SettingId.MugenCooldownMs, ask.Stance.Path)));
        return PickMemory.Passed(memory.LastDouble, wait, ask.Now);
    }

    /// <summary>A twin landed and the next attack is one again.</summary>
    public bool Chained(in Stance s, PickMemory memory, double now) => HasMugen(s) && PickMemory.Within(memory.ChainAt, options.Ms(SettingId.MugenChainWindowMs), now);

    public bool HasMugen(in Stance s) => options.On(SettingId.MugenOn) && s.Dual && s.Rank >= options.I(SettingId.MugenMinTier);

    bool Finisher(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory, Move move)
    {
        if (!MoveBook.Available(move, ask.Stance) || !memory.Over(move, ask.Now) || !DoubleReady(ask, memory) || game.Roll() >= move.Roll) return false;
        // Up close the short moves win every draw, but the trigger has decided: in reach it plays.
        if (!Exact(ask, game, ref draws, move) && !(ask.Gap <= move.Distance)) return false;
        memory.Use(move, ask.Now);
        memory.LastDouble = ask.Now;
        return true;
    }

    bool Opener(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory, Move move)
    {
        if (!Up(move, ask, memory) || ask.Gap < move.MinGap || ask.Gap > move.MaxGap) return false;
        if (move.Echo && !DoubleReady(ask, memory) || game.Roll() >= move.Roll || !Exact(ask, game, ref draws, move)) return false;
        memory.Use(move, ask.Now);
        memory.LastDouble = ask.Now;
        return true;
    }

    bool Exact(in PickAsk ask, IDraws game, ref Draws draws, Move move)
    {
        if (!game.Lets(move, move.ForPair(ask.MainCategory, ask.OffCategory))) return false;
        for (int i = 0; i < ExactTries && draws.Left > 0; i++)
            if (draws.Own() == move.Technique) return true;
        return false;
    }

    int SecondBlade(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory)
    {
        var s = ask.Stance;
        bool counter = options.On(SettingId.CounterOn) && PickMemory.Within(memory.CounterAt, options.Ms(SettingId.CounterWindowMs), ask.Now);
        memory.CounterAt = double.NegativeInfinity;
        if (counter && game.Roll() >= CounterChance(s.Path)) counter = false;
        bool chain = HasMugen(s) && PickMemory.Within(memory.ChainAt, options.Ms(SettingId.MugenChainWindowMs), ask.Now) && !counter;
        memory.ChainAt = double.NegativeInfinity;

        var want = chain ? MoveKind.Twin : MoveKind.Single;
        bool carried = false;
        if (!counter && !chain)
        {
            carried = PickMemory.Within(memory.CarriedAt, options.Ms(SettingId.OffCarryMs), ask.Now);
            memory.CarriedAt = double.NegativeInfinity;
            if (carried) want = memory.Carried;
            else if (game.Roll() >= rules.OffHandShare(s.Path)) return -1;
        }
        if (!chain && !carried) want = game.Roll() < TwinShare(ask) ? MoveKind.Twin : MoveKind.Single;
        bool noTwin = !chain && !DoubleReady(ask, memory);
        if (noTwin) want = MoveKind.Single;

        int pick = Strike(ask, game, ref draws, memory, want, noTwin, Hand.Off);
        if (pick < 0)
        {
            // Nothing in reach: the strike waits for the next pick, once, so the share never grows past its value.
            if (!carried && options.On(SettingId.OffCarryOn)) (memory.Carried, memory.CarriedAt) = (want, ask.Now);
            return -1;
        }
        Note(memory, s.Rank, pick);
        memory.Riposte = counter ? pick : -1;
        if (book.Of(pick)!.Twin) memory.LastDouble = ask.Now;
        return pick;
    }

    int MainBlade(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory)
    {
        if (game.Roll() >= options.F(SettingId.MainMoveShare)) return -1;
        int pick = Strike(ask, game, ref draws, memory, MoveKind.Single, true, Hand.Main);
        if (pick >= 0) Note(memory, ask.Stance.Rank, pick);
        return pick;
    }

    static void Note(PickMemory memory, int rank, int technique)
    {
        memory.LastOwn = technique;
        memory.NotePlayed(rank, technique);
    }

    float CounterChance(float path) =>
        options.F(SettingId.CounterChanceFixed) is >= 0 and var set ? Math.Min(1, set) : options.At(SettingId.CounterChance, path);

    // Two equal blades twin more.
    float TwinShare(in PickAsk ask) => Math.Min(1, options.At(SettingId.TwinShare, ask.Stance.Path)
        * (ask.Shape == PairShape.Equal ? Math.Max(0, options.F(SettingId.PairTwinMult)) : 1));

    // Several draws, so the rank's whole pool comes up, and the least played of the wanted kind. The last strike and the other kind stand in
    // when nothing else fits.
    int Strike(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory, MoveKind want, bool noTwin, Hand hand)
    {
        int last = options.On(SettingId.NoRepeat) ? memory.LastOwn : -1;
        bool even = options.On(SettingId.EvenPicks);
        int repeat = -1, fallback = -1, first = -1;
        Span<int> candidates = stackalloc int[StrikeTries];
        int count = 0;
        for (int i = 0; i < StrikeTries && first < 0 && draws.Left > 0; i++)
        {
            int drawn = draws.Own();
            if (book.Of(drawn) is not { } move || move.NeedsClip && move.Clip is not null && !move.ClipOn) continue;
            if (move.MainHand != (hand == Hand.Main) || !game.Lets(move, move.ForPair(ask.MainCategory, ask.OffCategory))) continue;
            if (!move.Special && !memory.Over(move, ask.Now) || noTwin && move.Twin) continue;
            if (move.Kind == want)
            {
                if (drawn == last) repeat = drawn;
                else if (!even) first = drawn;
                else if (!candidates[..count].Contains(drawn)) candidates[count++] = drawn;
            }
            else if (fallback < 0 && !move.Special && drawn != last) fallback = drawn;
        }
        if (even) first = LeastPlayed(ask.Stance.Rank, candidates[..count]);
        return first >= 0 ? first : repeat >= 0 ? repeat : fallback;
    }

    int LeastPlayed(int rank, ReadOnlySpan<int> candidates)
    {
        int best = -1;
        float least = 0;
        foreach (int candidate in candidates)
        {
            var move = book.Of(candidate)!;
            float weight = rank < 3 ? move.Weight : move.WeightHigh >= 0 ? move.WeightHigh
                : move.BaseStrike ? move.Weight * options.F(SettingId.BaseStrikeWeightHigh) : move.Weight;
            if (weight <= 0) continue;
            float score = tally.Of(rank, candidate) / weight;
            if (best >= 0 && score >= least) continue;
            (best, least) = (candidate, score);
        }
        return best;
    }

    // The last stage of every pick but the X cut.
    Picked Finish(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory, int pick, bool special)
    {
        int wanted = pick;
        pick = OnlyOwn(ask, game, memory, pick);
        bool walkIn = wanted >= 0 && pick < 0;
        pick = SharedDash(ask, game, ref draws, memory, pick);
        var move = book.Of(pick);
        if (move is { Special: false }) memory.Use(move, ask.Now);
        bool dash = pick >= 0 && special && options.On(SettingId.MirrorLongDash) && LongDash(pick, game.Distance(pick));
        bool mirrored = dash && DoubleReady(ask, memory);
        if (mirrored) memory.LastDouble = ask.Now;
        else if (LongTwoHanded(game, pick) && !ask.TwoHandedPair)
        {
            // The left hand cannot join the grip.
            for (int i = 0; i < OtherTries && draws.Left > 0; i++)
            {
                int other = draws.Game();
                if (other < 0 || LongTwoHanded(game, other)) continue;
                pick = other;
                break;
            }
        }
        memory.Quiet = dash && !mirrored && LongDash(pick, game.Distance(pick)) ? pick : -1;
        return End(ask, memory, game, pick, special, walkIn);
    }

    bool LongTwoHanded(IDraws game, int technique) => technique >= 0 && book.Of(technique) is null
        && game.Distance(technique) > options.F(SettingId.ForeignRepickOver) && !game.OneHanded(technique);

    // "Only my strikes": the game's swing gives way to one of ours, or to walking in where none of ours reaches.
    int OnlyOwn(in PickAsk ask, IDraws game, PickMemory memory, int pick)
    {
        if (!options.On(SettingId.OnlyMyStrikes) || book.Of(pick) is { ClipOn: true } own && (own.Special || memory.Over(own, ask.Now))) return pick;
        int repeat = -1;
        bool cooling = false;
        Span<int> candidates = stackalloc int[OnlyOwnTries];
        int count = 0;
        for (int i = 0; i < OnlyOwnTries; i++)
        {
            int drawn = game.Own();
            if (book.Of(drawn) is not { ClipOn: true, Special: false } move) continue;
            if (!memory.Over(move, ask.Now)) cooling = true;
            else if (drawn == memory.LastOwn) repeat = drawn;
            else if (!candidates[..count].Contains(drawn)) candidates[count++] = drawn;
        }
        int instead = LeastPlayed(ask.Stance.Rank, candidates[..count]);
        if (instead < 0) instead = repeat;
        if (instead >= 0) Note(memory, ask.Stance.Rank, instead);
        else if (pick < 0 || !cooling && ask.Gap <= 0) return pick;
        return instead;
    }

    // Every long dash, ours or another mod's, shares the Dash slash's cooldown.
    int SharedDash(in PickAsk ask, IDraws game, ref Draws draws, PickMemory memory, int pick)
    {
        if (!options.On(SettingId.LongDashShared) || book.LongDash is not { } own || pick < 0 || !LongDash(pick, game.Distance(pick))) return pick;
        if (memory.Over(own, ask.Now))
        {
            memory.Use(own, ask.Now);
            return pick;
        }
        for (int i = 0; i < OtherTries && draws.Left > 0; i++)
            if (draws.Game() is >= 0 and var other && !LongDash(other, game.Distance(other))) return other;
        return -1;
    }

    // Where to fight from: the window of the opener that is up, unless this very pick turned it down. Without an attack from here, the longest of
    // our strikes: the fighter comes that close.
    Picked End(in PickAsk ask, PickMemory memory, IDraws game, int pick, bool special, bool walkIn)
    {
        float? window = null, walk = null;
        if (special && !walkIn)
        {
            float priority = float.NegativeInfinity;
            for (int i = 0; i < book.Openers.Count; i++)
            {
                var move = book.Openers[i];
                bool open = Up(move, ask, memory) && ask.Gap > move.MaxGap && game.Usable(move.Technique) && (!move.Echo || DoubleReady(ask, memory));
                if (!open || move.Priority < priority) continue;
                (priority, window) = (move.Priority, Math.Max(window ?? 0, move.MaxGap));
            }
        }
        if (walkIn)
        {
            for (int i = 0; i < book.All.Count; i++)
            {
                var move = book.All[i];
                if (!move.Special && move.ClipOn && game.Usable(move.Technique)) walk = Math.Max(walk ?? 0, move.Distance);
            }
        }
        return new(pick, window, walk);
    }
}
