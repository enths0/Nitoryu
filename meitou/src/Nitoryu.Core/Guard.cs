namespace Nitoryu.Core;

/// <summary>What the arms of a two-blade fighter do now.</summary>
public enum ArmsPlay
{
    /// <summary>The plain guard, a walk, a run: the left arm mirrors the right one.</summary>
    Mirror,
    /// <summary>One weapon in the left hand, the right arm is out: the whole body is mirrored in everything it does.</summary>
    Left,
    /// <summary>A strike of the main blade alone: the left arm keeps its guard.</summary>
    Hold,
    /// <summary>A block, which is one-handed: the left arm keeps its guard.</summary>
    Block,
    /// <summary>A strike of the second blade without a clip of its own: the whole body is mirrored.</summary>
    Swap,
    /// <summary>A strike of both blades without a clip of its own.</summary>
    Twin,
    /// <summary>A clip of ours moves both arms by itself.</summary>
    Own,
}

/// <summary>Where the blow of a block comes from.</summary>
public enum BlockZone { None, Front, RearHigh, RearLow, SideLeft, SideRight, Dodge }

/// <summary>The game's directions of a blow.</summary>
public static class Cut
{
    public const int Dodge = -2, Unknown = -1, Down = 1, Left = 2, Right = 3, RearDown = 7, RearLeft = 8, RearRight = 9;
}

/// <summary>One fighter for one drawn frame. The event numbers are ticks of the game, -1 for none: a new number is a new event.</summary>
public readonly record struct GuardFrame(double NowMs, ArmsPlay Play)
{
    public int Rank { get; init; }
    public int BlockDirection { get; init; } = Cut.Unknown;
    /// <summary>How far the attacker stands off the fighter's facing, positive to one side; null when unknown.</summary>
    public float? BlockFace { get; init; }
    /// <summary>A coin the world tossed for this block: one blade or two in front, high or low for an unknown blow.</summary>
    public bool Coin { get; init; }
    /// <summary>The second blade's parry.</summary>
    public long Parry { get; init; } = -1;
    public bool ParryBehind { get; init; }
    /// <summary>A hit the main blade blocked.</summary>
    public long Blocked { get; init; } = -1;
    public bool BlockedBehind { get; init; }
    /// <summary>A hit that got through.</summary>
    public long Struck { get; init; } = -1;
    /// <summary>On the ground, out cold, carried, getting up: the body is the game's.</summary>
    public bool Down { get; init; }
    /// <summary>Another mod plays a move of its own on the body, outside a fight.</summary>
    public bool Foreign { get; init; }
    /// <summary>The clip of a draw or a sheathe, and seconds into it.</summary>
    public ClipId? Hands { get; init; }
    public float HandsAge { get; init; }
}

/// <summary>Which clip of the original a block, a parry and a blocked hit show, with the player's switches.</summary>
public sealed class GuardRules(Func<ClipId, bool> on, float cone, int backRank, bool swapAngled)
{
    public bool On(ClipId clip) => on(clip);

    public BlockZone Zone(int direction, float? face) => direction switch
    {
        Cut.Dodge => BlockZone.Dodge,
        Cut.RearDown => BlockZone.RearHigh,
        Cut.RearLeft or Cut.RearRight => BlockZone.RearLow,
        _ when cone < 180 && face is { } side && MathF.Abs(side) > cone => side > 0 ? BlockZone.SideLeft : BlockZone.SideRight,
        _ => BlockZone.Front,
    };

    /// <summary>Null: the game's own block, made with one blade.</summary>
    public ClipId? Block(BlockZone zone, int direction, int rank, bool coin) => zone switch
    {
        BlockZone.RearHigh => Back(ClipId.BackHighMainHeld, rank),
        BlockZone.RearLow => Back(ClipId.BackLowMainHeld, rank),
        BlockZone.Front => Front(direction, coin),
        _ => null,
    };

    ClipId? Back(ClipId clip, int rank) => on(clip) && rank >= backRank ? clip : null;

    ClipId? Front(int direction, bool coin)
    {
        if (direction is Cut.Down or Cut.RearDown && on(ClipId.MainOverhead)) return ClipId.MainOverhead;
        if (direction is Cut.Left or Cut.RearLeft && on(ClipId.AngledL)) return swapAngled ? ClipId.AngledR : ClipId.AngledL;
        if (direction is Cut.Right or Cut.RearRight && on(ClipId.AngledL)) return swapAngled ? ClipId.AngledL : ClipId.AngledR;
        if (on(ClipId.MainBlock) && (!on(ClipId.Scissor) || coin)) return ClipId.MainBlock;
        return on(ClipId.Scissor) ? ClipId.Scissor : null;
    }

    /// <summary>One blade behind the back for one hit: the main one's or the second one's.</summary>
    public ClipId? BackHit(bool main, int direction, bool coin)
    {
        if (!on(ClipId.BackLow)) return null;
        bool high = direction is Cut.Down or Cut.RearDown || direction < 0 && coin;
        return main ? high ? ClipId.BackHighMain : ClipId.BackLowMain : high ? ClipId.BackHigh : ClipId.BackLow;
    }

    public ClipId? Parry() => on(ClipId.OffBlock) ? ClipId.OffBlock : on(ClipId.BlockLeft) ? ClipId.BlockLeft : null;

    /// <summary>The hit into a guard that is up. The scissor has none.</summary>
    public ClipId? Impact(ClipId? guard)
    {
        ClipId? hit = guard switch
        {
            ClipId.AngledL => ClipId.AngledLImpact, ClipId.AngledR => ClipId.AngledRImpact, ClipId.MainOverhead => ClipId.MainOverheadImpact,
            ClipId.MainBlock => ClipId.MainImpact, ClipId.Scissor => ClipId.ScissorImpact, _ => null,
        };
        return hit is { } clip && on(clip) ? hit : null;
    }

    public ClipId? HeldHit(ClipId? held)
    {
        ClipId? hit = held switch { ClipId.BackHighMainHeld => ClipId.BackHighMainHeldHit, ClipId.BackLowMainHeld => ClipId.BackLowMainHeldHit, _ => null };
        return hit is { } clip && on(clip) ? hit : null;
    }
}

/// <summary>The clip one fighter shows over the game's animation: which one, where in it and how strongly.</summary>
/// <param name="length">The length of a clip on the fighter's skeleton in seconds, 0 when it has none.</param>
public sealed class GuardClips(GuardRules rules, Func<ClipId, float> length)
{
    /// <summary>Into a clip, out of it, out of the way of a swing or a hit, and from one clip to another, in seconds.</summary>
    const float In = 0.06f, Out = 0.10f, Yield = 0.10f;
    public const float SwapSeconds = 0.10f;
    /// <summary>A new side has to last this long before the clip of a block follows it.</summary>
    const double RepickMs = 120;
    /// <summary>So many frames after the hold a blocked hit goes back into it.</summary>
    const int HitBackFrames = 9;

    enum Hold { None, On, Leaving, Hit }

    static readonly HashSet<ClipId> Impacts =
    [
        ClipId.BlockLeft, ClipId.OffBlock, ClipId.DualImpactL, ClipId.DualImpactR, ClipId.AngledLImpact, ClipId.AngledRImpact,
        ClipId.MainOverheadImpact, ClipId.MainImpact, ClipId.ScissorImpact, ClipId.HitTaken, ClipId.BackLow, ClipId.BackLowMain, ClipId.BackHigh, ClipId.BackHighMain,
    ];
    static readonly HashSet<ClipId> Blocks =
    [
        ClipId.Scissor, ClipId.AngledL, ClipId.AngledR, ClipId.MainOverhead, ClipId.MainBlock,
        ClipId.BackLowMainHeld, ClipId.BackLowMainHeldHit, ClipId.BackHighMainHeld, ClipId.BackHighMainHeldHit, .. Impacts.Where(c => c != ClipId.HitTaken),
    ];

    ClipId? _guard, _hands;
    ArmsPlay _play, _playSeen;
    BlockZone _zone, _wanted;
    double _wantedSince, _start, _last = -1;
    long _parry = -1, _blocked = -1, _struck = -1;
    bool _giveWay, _fresh, _known;
    double _yieldFrom = -1;
    Hold _hold;
    float _holdTime;
    int _holdWay;

    /// <summary>The clip shown now; null: none.</summary>
    public ClipId? Clip { get; private set; }
    /// <summary>Seconds into it.</summary>
    public float Time { get; private set; }
    /// <summary>Its share of the pose, 0 to 1.</summary>
    public float Weight { get; private set; }
    /// <summary>The clip of the block that is up; null for the game's own.</summary>
    public ClipId? Guard => _guard;
    /// <summary>Another clip took over in this frame: the pose has to go on from what was drawn.</summary>
    public bool Swapped { get; private set; }

    static Clip Of(ClipId id) => ClipTable.All[(int)id];

    static bool Held(ClipId? id) => id is { } clip && Of(clip).Hold is not null;

    public void Update(in GuardFrame f)
    {
        Swapped = false;
        if (!_known) (_known, _parry, _blocked, _struck) = (true, f.Parry, f.Blocked, f.Struck);   // what happened before the fighter was seen
        if (f.Struck != _struck) Strike(f);
        Block(f);
        if (f.Parry != _parry) Parry(f);
        if (f.Blocked != _blocked) Impact(f);
        Handle(f);
        Play(f);
        _last = f.NowMs;
    }

    void Strike(in GuardFrame f)
    {
        _struck = f.Struck;
        if (f.Struck < 0) return;
        if ((_play == ArmsPlay.Block || Clip is { } shown && Blocks.Contains(shown)) && _guard is not null)
        {
            _guard = null;
            _giveWay = Clip is not null;
        }
        else if (_play != ArmsPlay.Block && rules.On(ClipId.HitTaken) && !f.Down) Start(ClipId.HitTaken, f.NowMs);
        else _giveWay = Clip is not null;
    }

    void Block(in GuardFrame f)
    {
        if (f.Play == ArmsPlay.Block && _play != ArmsPlay.Block)
        {
            (_zone, _wanted) = (rules.Zone(f.BlockDirection, f.BlockFace), BlockZone.None);
            Show(rules.Block(_zone, f.BlockDirection, f.Rank, f.Coin), f.NowMs, turned: false);
        }
        else if (f.Play == ArmsPlay.Block && f.BlockDirection >= 0)
        {
            // The game keeps one block over several blows. Front or side is judged once: in a crowd the angle is not always the attacker's.
            var zone = rules.Zone(f.BlockDirection, f.BlockFace);
            if (zone is BlockZone.SideLeft or BlockZone.SideRight) zone = BlockZone.Front;
            if (zone == BlockZone.Front && _zone is BlockZone.SideLeft or BlockZone.SideRight) zone = _zone;
            if (zone == _zone) _wanted = BlockZone.None;
            else if (zone != _wanted) (_wanted, _wantedSince) = (zone, f.NowMs);
            else if (f.NowMs - _wantedSince >= RepickMs)
            {
                (_zone, _wanted) = (zone, BlockZone.None);
                Show(rules.Block(zone, f.BlockDirection, f.Rank, f.Coin), f.NowMs, turned: true);
            }
        }
        _play = f.Play;
    }

    void Show(ClipId? clip, double now, bool turned)
    {
        _guard = clip;
        if (turned && Clip is { } shown && Blocks.Contains(shown))
        {
            if (clip is null)
            {
                _giveWay = true;
                return;
            }
            (Clip, _hold, Swapped) = (null, Hold.None, true);
        }
        if (clip is not { } next) return;
        Start(next, now);
        if (!Held(next)) return;
        if (Clip != next) _guard = null;   // another clip plays on
        else (_hold, _holdTime, _holdWay, _last) = (Hold.On, 0, 1, now);
    }

    void Start(ClipId clip, double now)
    {
        if (Clip is not null)
        {
            if (!Impacts.Contains(clip)) return;
            Swapped = true;
        }
        (Clip, _start, _fresh, _yieldFrom, _giveWay, _hold) = (clip, now, true, -1, false, Hold.None);
    }

    void Parry(in GuardFrame f)
    {
        _parry = f.Parry;
        if (f.Parry < 0) return;
        var clip = (f.ParryBehind ? rules.BackHit(main: false, f.BlockDirection, f.Coin) : null) ?? rules.Parry();
        // The main blade's held guard stays: two clips do not share a body.
        if (clip is { } parry && !(Clip is not null && _hold is Hold.On or Hold.Hit)) Start(parry, f.NowMs);
    }

    void Impact(in GuardFrame f)
    {
        _blocked = f.Blocked;
        if (f.Blocked < 0) return;
        var held = Clip is not null && Clip == _guard && _hold == Hold.On ? rules.HeldHit(Clip) : null;
        if (held is not null)
        {
            (Clip, _yieldFrom, _giveWay, _hold, _holdTime, Swapped) = (held, -1, false, Hold.Hit, -1, true);
            return;
        }
        if (Held(Clip) && (Clip == _guard || _hold == Hold.Hit)) return;   // the held hit plays on
        var clip = (f.BlockedBehind ? rules.BackHit(main: true, f.BlockDirection, f.Coin) : null) ?? rules.Impact(_guard);
        if (clip is { } impact) Start(impact, f.NowMs);
    }

    void Handle(in GuardFrame f)
    {
        if (f.Hands == _hands) return;
        bool shown = Clip is not null && Clip == _hands;
        if (f.Hands is not { } clip)
        {
            _giveWay |= shown;   // cut short
            _hands = null;
            return;
        }
        if (Clip is not null && !shown || f.Play != ArmsPlay.Mirror || f.Down || f.Foreign) return;   // it joins in once the arms are free
        if (shown) (Clip, _hold, Swapped) = (null, Hold.None, true);
        _hands = clip;
        Start(clip, f.NowMs - f.HandsAge * 1000.0);
    }

    void Play(in GuardFrame f)
    {
        (Time, Weight) = (0, 0);
        if (Clip is not { } clip) return;
        float whole = length(clip);
        if (whole <= 0 || f.Play is ArmsPlay.Left or ArmsPlay.Swap or ArmsPlay.Twin or ArmsPlay.Own)
        {
            Clip = null;   // a swing owns the arms
            return;
        }
        float age = MathF.Max(0, (float)((f.NowMs - _start) / 1000)), time = age;
        if (_hold != Hold.None)
        {
            time = HeldTime(clip, whole, f);
            if (Clip != clip)
            {
                clip = Clip!.Value;   // back into the hold after a blocked hit
                whole = length(clip);
                time = whole > 0 ? HeldTime(clip, whole, f) : whole;
            }
        }
        if (time >= whole)
        {
            (Clip, _hold) = (null, Hold.None);
            return;
        }
        // A new action takes the arms at once; a block's own clip belongs to the block.
        if (_fresh) (_playSeen, _fresh) = (f.Play, false);
        bool action = f.Play != _playSeen && f.Play != ArmsPlay.Mirror && !(f.Play == ArmsPlay.Block && Blocks.Contains(clip));
        _playSeen = f.Play;
        if (_yieldFrom < 0 && (action || _giveWay || f.Down || f.Foreign)) _yieldFrom = age;
        float give = _yieldFrom < 0 ? 1 : 1 - (age - (float)_yieldFrom) / Yield;
        if (give <= 0)
        {
            (Clip, _hold) = (null, Hold.None);
            return;
        }
        (Time, Weight) = (time, Smooth(time / In) * Smooth((whole - time) / Out) * Smooth(give));
    }

    // A held clip has a clock of its own: the way in, back and forth over the held frames while the block lasts, then on to the end.
    float HeldTime(ClipId clip, float whole, in GuardFrame f)
    {
        var (first, last, end) = Of(clip).Hold!.Value;
        float step = _last < 0 ? 0 : (float)(Math.Clamp(f.NowMs - _last, 0, 100) / 1000), frame = whole / end;
        float from = first * frame, to = last * frame;
        if (_holdTime < 0) _holdTime = to;
        bool blocking = f.Play == ArmsPlay.Block && _guard is not null;
        if (_hold == Hold.On && !(blocking && _guard == clip)) _hold = Hold.Leaving;
        if (_hold == Hold.On && _holdTime + step >= from)
        {
            _holdTime += _holdWay * step;
            if (_holdTime >= to) (_holdTime, _holdWay) = (MathF.Max(from, 2 * to - _holdTime), -1);
            else if (_holdTime <= from) (_holdTime, _holdWay) = (MathF.Min(to, 2 * from - _holdTime), 1);
            return _holdTime;
        }
        _holdTime += step;
        if (_hold == Hold.Hit && blocking && _guard != clip && Held(_guard) && _holdTime >= to + HitBackFrames * frame)
            (Clip, _hold, _holdTime, _holdWay, Swapped, _last) = (_guard, Hold.On, -1, -1, true, f.NowMs);
        return _holdTime;
    }

    public static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
