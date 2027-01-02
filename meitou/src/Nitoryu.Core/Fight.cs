namespace Nitoryu.Core;

/// <summary>What is known of a blow that is about to land on a fighter with two blades.</summary>
/// <param name="Combo">A later blow of a series: an earlier one of the same swing already arrived.</param>
/// <param name="Second">From someone other than the enemy the main blade holds.</param>
/// <param name="BlockChance">Percent, against this attacker, with every penalty of the stance. <paramref name="BlockBase"/>: the game's base.</param>
public readonly record struct GuardAsk(Stance Stance, PairShape Shape, bool Behind, bool Combo, bool Second, float BlockChance, float BlockBase);

/// <summary>Everything one fighter carries through a fight. Times are the game's milliseconds; enemies are keys, 0 is nobody.</summary>
public sealed class FightMemory(int cooldowns)
{
    const double Never = double.NegativeInfinity;
    const double Recent = 3000, OneSwing = 250;
    const int BlowsKept = 4, AttackersMost = 6, FlowMost = 8;

    public PickMemory Pick { get; } = new(cooldowns);

    // --- the guard ---
    readonly (ulong From, int Technique, int Blow, double At)[] _blows = new (ulong, int, int, double)[BlowsKept];
    int _nextBlow;
    ulong _blocked;
    double _blockedAt = Never, _mainBlockAt = Never, _parriedAt = Never;

    public double LastBlock => Math.Max(_mainBlockAt, _parriedAt);

    /// <summary>Notes a blow and tells whether it continues a series.</summary>
    public bool Series(ulong from, int technique, int blow, double now)
    {
        bool combo = false;
        foreach (var known in _blows)
            combo |= known.From == from && known.Technique == technique && known.Blow < blow && PickMemory.Within(known.At, Recent, now) && known.From != 0;
        _blows[_nextBlow] = (from, technique, blow, now);
        _nextBlow = (_nextBlow + 1) % BlowsKept;
        return combo;
    }

    /// <summary>The enemy the main blade holds: the one it blocks right now, else the last one it stopped.</summary>
    public ulong Foe(ulong blocking, double now) => blocking != 0 ? blocking : PickMemory.Within(_blockedAt, Recent, now) ? _blocked : 0;

    public void Blocked(Options o, in Stance s, ulong attacker, bool secondBlade, double now)
    {
        (_blocked, _blockedAt) = (attacker, now);
        if (secondBlade) _parriedAt = now;
        else _mainBlockAt = now;
        if (o.On(SettingId.CounterOn) && s.Rank >= o.I(SettingId.CounterMinTier)) Pick.CounterAt = now;
    }

    /// <summary>The chance, 0 to 1, that the second blade stops this blow.</summary>
    public float GuardChance(Options o, in GuardAsk a, double now)
    {
        var s = a.Stance;
        if (!o.On(SettingId.GuardOn) || s.Rank < o.I(SettingId.GuardMinTier)) return 0;
        if (a.Behind && s.Rank < o.I(SettingId.BackGuardMinTier)) return 0;
        bool group = a.Behind || a.Second;
        if (!group && !a.Combo && s.Rank < o.I(SettingId.MainGuardMinTier)) return 0;
        if (!PickMemory.Passed(_parriedAt, o.Ms(SettingId.GuardCooldownMs), now)) return 0;
        float share = group ? 1 : o.F(a.Combo ? SettingId.ComboGuardShare : SettingId.MainGuardShare);
        if (a.Behind) share *= o.F(SettingId.BackGuardShare);
        if (a.Shape == PairShape.LongShort) share *= o.F(SettingId.PairGuardMult);
        float whole = a.BlockBase is >= 1 and <= 100 ? a.BlockBase : 70;
        return share * o.At(SettingId.OffHandGuard, s.Path) * a.BlockChance / whole;
    }

    // --- Pressure: stacks another fighter put on this one ---
    public ulong Master { get; private set; }
    int _stacks;
    float _points;
    double _stackedAt;

    /// <summary>The stacks <paramref name="master"/> holds on this fighter now.</summary>
    public int Pressure(Options o, ulong master, double now) => master != 0 && Master == master ? Standing(o, now).Stacks : 0;

    /// <summary>The attack levels those stacks are worth.</summary>
    public float PressureLead(Options o, ulong master, double now) => Pressure(o, master, now) * _points;

    /// <summary>The stacks on this fighter now, whoever put them there.</summary>
    public int Stacks(Options o, double now) => Master != 0 ? Standing(o, now).Stacks : 0;

    (int Stacks, double At) Standing(Options o, double now)
    {
        double decay = o.Ms(SettingId.PressureDecayMs);
        if (_stacks == 0 || decay <= 0 || now - _stackedAt < decay) return (_stacks, _stackedAt);
        int gone = (int)Math.Min(int.MaxValue, (now - _stackedAt) / decay);
        return (Math.Max(0, _stacks - gone), _stackedAt + gone * decay);
    }

    public static int MostStacks(Options o) => Math.Clamp(o.I(SettingId.PressureMaxStacks), 1, 20);

    /// <summary>This fighter blocked a blow of <paramref name="master"/>, who gains a stack on it.</summary>
    /// <returns>The stacks after it, 0 when the master's rank gives none.</returns>
    public int Press(Options o, ulong master, in Stance stance, double now)
    {
        if (!o.On(SettingId.PressureOn) || !stance.Dual || stance.Rank < o.I(SettingId.PressureMinTier)) return 0;
        (_stacks, _stackedAt) = Standing(o, now);
        if (Master != master) (Master, _stacks) = (master, 0);
        _stacks = Math.Min(_stacks + 1, MostStacks(o));
        _points = o.F(SettingId.PressurePointsFixed) is >= 0 and var set ? set : o.At(SettingId.PressurePoints, stance.Path);
        _stackedAt = now;
        return _stacks;
    }

    /// <summary>This fighter landed a hit on its master.</summary>
    public void Break(ulong master)
    {
        if (Master == master) _stacks = 0;
    }

    /// <summary>The attack levels a fighter's Tempo adds when it is decided who strikes first.</summary>
    public static float Tempo(Options o, in Stance s) => o.On(SettingId.TempoOn) && s.Dual && s.Rank >= 3 ? o.At(SettingId.TempoPoints, s.Path) : 0;

    // --- Flow ---
    readonly double[] _aimed = Enumerable.Repeat(Never, FlowMost).ToArray();
    double _flowFrom = Never, _flowEnd = Never;

    public bool InFlow(Options o, in Stance s, double now) => HasFlow(o, s) && now >= _flowFrom && now < _flowEnd;

    /// <summary>The share of Flow still to run, 1 to 0.</summary>
    public float FlowLeft(Options o, in Stance s, double now) =>
        InFlow(o, s, now) ? Math.Clamp((float)((_flowEnd - now) / Math.Max(1, o.Ms(SettingId.FlowDurationMs))), 0.02f, 1) : 0;

    static bool HasFlow(Options o, in Stance s) => o.On(SettingId.FlowOn) && s.Dual && s.Rank >= o.I(SettingId.FlowMinTier);

    /// <summary>An attack was aimed at this fighter. True: Flow starts.</summary>
    public bool Aimed(Options o, in Stance s, double now)
    {
        if (!HasFlow(o, s) || now >= _flowFrom && now < _flowEnd + o.Ms(SettingId.FlowCooldownMs)) return false;
        for (int i = FlowMost - 1; i > 0; i--) _aimed[i] = _aimed[i - 1];
        _aimed[0] = now;
        int needed = Math.Clamp(o.I(SettingId.FlowAttacks), 1, FlowMost);
        if (!PickMemory.Within(_aimed[needed - 1], o.Ms(SettingId.FlowWindowMs), now)) return false;
        Array.Fill(_aimed, Never);
        (_flowFrom, _flowEnd) = (now, now + o.Ms(SettingId.FlowDurationMs));
        return true;
    }

    /// <summary>The fighter went down.</summary>
    public void EndFlow(double now)
    {
        if (now < _flowEnd) _flowEnd = now;
        Array.Fill(_aimed, Never);
    }

    // --- who is around: outnumbered and the second enemy of a split ---
    readonly (ulong From, double At)[] _attackers = new (ulong, double)[AttackersMost];

    public void Attacked(ulong by, double now)
    {
        int place = 0;
        for (int i = 0; i < AttackersMost; i++)
        {
            if (_attackers[i].From == by) { place = i; break; }
            if (_attackers[i].At < _attackers[place].At) place = i;
        }
        _attackers[place] = (by, now);
    }

    (ulong From, double At) _newest = (0, Never), _older = (0, Never);

    /// <summary>An attack of this enemy was blocked or landed.</summary>
    public void Reached(ulong by, double now)
    {
        if (_newest.From != by) _older = _newest;
        _newest = (by, now);
    }

    /// <summary>Attacks of two different enemies reached this fighter within the setting's time.</summary>
    public bool Outnumbered(Options o, double now) => _newest.From != 0 && _older.From != 0
        && PickMemory.Within(_newest.At, o.Ms(SettingId.AmbXpOutnumberedMs), now) && PickMemory.Within(_older.At, o.Ms(SettingId.AmbXpOutnumberedMs), now);

    public bool AttackedBy(ulong enemy, double ms, double now)
    {
        foreach (var (from, at) in _attackers)
            if (from == enemy && enemy != 0 && PickMemory.Within(at, ms, now)) return true;
        return false;
    }

    double _splitAt = Never;
    int _splitSwing = -1, _splitBlow = -1;

    /// <summary>One roll for a second enemy a swing and blow. True: this one may roll.</summary>
    public bool MaySplit(int swing, int blow, double now)
    {
        if (_splitSwing == swing && _splitBlow == blow && PickMemory.Within(_splitAt, OneSwing, now)) return false;
        (_splitSwing, _splitBlow, _splitAt) = (swing, blow, now);
        return true;
    }

    // --- Scissor: the part the first blade of a twin hit ---
    (ulong Victim, int Part, bool Off, double At) _first = (0, -1, false, Never);

    public void ScissorFirst(ulong victim, int part, bool off, double now) => _first = (victim, part, off, now);

    /// <summary>The part the other blade of this twin hit, once; -1 without one.</summary>
    public int ScissorSecond(Options o, ulong victim, bool off, double now)
    {
        if (_first.Victim != victim || victim == 0 || _first.Off == off || !PickMemory.Within(_first.At, o.Ms(SettingId.ScissorWindowMs), now)) return -1;
        int part = _first.Part;
        _first.Victim = 0;
        return part;
    }

    /// <summary>How many values a fight memory with this many cooldowns gives in <see cref="Values"/> and <see cref="CopyValues"/>.</summary>
    public static int ValueCountFor(int cooldowns) => PickMemory.ValueCountFor(cooldowns) + 4 * 4 + 22 + 8 + 6 * 2;

    /// <summary>How many values <see cref="Values"/> and <see cref="CopyValues"/> give.</summary>
    public int ValueCount => Pick.ValueCount + 58;

    /// <summary>The values of <see cref="Values"/> into a buffer of <see cref="ValueCount"/> places, without building a list.</summary>
    public void CopyValues(Span<double> values)
    {
        int at = 0;
        Pick.CopyValues(values);
        at += Pick.ValueCount;
        foreach (var b in _blows)
        {
            values[at++] = b.From;
            values[at++] = b.Technique;
            values[at++] = b.Blow;
            values[at++] = b.At;
        }
        values[at++] = _nextBlow;
        values[at++] = _blocked;
        values[at++] = _blockedAt;
        values[at++] = _mainBlockAt;
        values[at++] = _parriedAt;
        values[at++] = Master;
        values[at++] = _stacks;
        values[at++] = _points;
        values[at++] = _stackedAt;
        foreach (double value in _aimed) values[at++] = value;
        values[at++] = _flowFrom;
        values[at++] = _flowEnd;
        foreach (var a in _attackers)
        {
            values[at++] = a.From;
            values[at++] = a.At;
        }
        values[at++] = _newest.From;
        values[at++] = _newest.At;
        values[at++] = _older.From;
        values[at++] = _older.At;
        values[at++] = _splitAt;
        values[at++] = _splitSwing;
        values[at++] = _splitBlow;
        values[at++] = _first.Victim;
        values[at++] = _first.Part;
        values[at++] = _first.Off ? 1 : 0;
        values[at++] = _first.At;
    }

    /// <summary>For a hash of the world's state.</summary>
    public IEnumerable<double> Values() =>
    [
        .. Pick.Values(), .. _blows.SelectMany(b => new[] { b.From, b.Technique, b.Blow, b.At }), _nextBlow, _blocked, _blockedAt, _mainBlockAt,
        _parriedAt, Master, _stacks, _points, _stackedAt, .. _aimed, _flowFrom, _flowEnd, .. _attackers.SelectMany(a => new[] { a.From, a.At }),
        _newest.From, _newest.At, _older.From, _older.At, _splitAt, _splitSwing, _splitBlow, _first.Victim, _first.Part, _first.Off ? 1 : 0, _first.At,
    ];
}
