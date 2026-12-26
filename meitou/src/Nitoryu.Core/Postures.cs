namespace Nitoryu.Core;

/// <summary>One looping clip over the pose: where in it, its share on the upper body, and how much of that share the legs and the height get.</summary>
public readonly record struct Posture(ClipId Clip, float Time, float Weight, float Body);

/// <summary>The stance of a rank in a fight, between the actions. Rank 0 keeps the mirrored guard.</summary>
/// <param name="length">The length of a clip on the fighter's skeleton in seconds, 0 when it has none.</param>
public sealed class IdleStance(bool on, Func<ClipId, float> length)
{
    /// <summary>In and back to the guard, out of the way of an action, from one rank's stance to another's, standing to walking; seconds.</summary>
    const float Fade = 0.40f, Yield = 0.10f, Cross = 0.80f, Walk = 0.20f;

    ClipId? _now, _before;
    double _start, _startBefore, _last;
    float _weight, _cross = 1, _body = 1;

    /// <summary>The stance that is left behind and the one that is taken, in the order they are laid.</summary>
    public Posture? Under { get; private set; }
    public Posture? Over { get; private set; }

    public static ClipId? Of(int rank) => rank switch
    {
        1 => ClipId.StanceDeshi, 2 => ClipId.StanceBushi, 3 => ClipId.StanceRonin, 4 => ClipId.StanceKenshi, 5 => ClipId.StanceKensei, _ => null,
    };

    /// <param name="free">In a fight, in the plain guard, with nothing else to show.</param>
    /// <param name="action">A swing, a block, a hit or another clip: the stance gives way at once.</param>
    public void Update(double nowMs, int rank, bool free, bool action, bool moving)
    {
        (Under, Over) = (null, null);
        var own = on ? Of(rank) : null;
        bool wanted = free && own is not null;
        float step = (float)Math.Clamp(nowMs - _last, 0, 250) / 1000;
        _last = nowMs;
        if (wanted && _now is null) (_now, _start, _before, _cross, _weight, _body) = (own, nowMs, null, 1, 0, moving ? 0 : 1);
        if (_now is not { } shown) return;
        if (wanted && _cross >= 1 && _now != own) (_before, _startBefore, _now, _start, _cross) = (_now, _start, own, nowMs, 0);
        _weight += (wanted ? step : -step) / (action ? Yield : Fade);
        if (_weight <= 0 && !wanted)
        {
            (_now, _before, _weight) = (null, null, 0);
            return;
        }
        _weight = Math.Clamp(_weight, 0, 1);
        _cross = MathF.Min(1, _cross + step / Cross);
        _body = Math.Clamp(_body + (moving ? -step : step) / Walk, 0, 1);
        float share = GuardClips.Smooth(_weight);
        if (_before is { } before && _cross < 1) Under = Layer(before, _startBefore, nowMs, share);
        Over = Layer(_now ?? shown, _start, nowMs, share * (_before is null ? 1 : GuardClips.Smooth(_cross)));
    }

    Posture? Layer(ClipId clip, double start, double nowMs, float weight) =>
        length(clip) is > 0 and var whole ? new Posture(clip, (float)((nowMs - start) / 1000) % whole, weight, GuardClips.Smooth(_body)) : null;
}

/// <summary>The player's choice of runs.</summary>
/// <param name="Stances">Bits: 1 the left arm thrown back, 2 the right blade dragging, 4 the right blade reversed, 8 both blades trailing.</param>
/// <param name="FreeWeight">The torso's share over legs that are not in the game's own run.</param>
public sealed record GaitRules(bool Run, bool Jog, int Stances, float FreeWeight)
{
    public static GaitRules Read(Options options) =>
        new(MoveBook.ClipIsOn(ClipTable.All[(int)ClipId.RunTrail], options.Ini), MoveBook.ClipIsOn(ClipTable.All[(int)ClipId.JogTrail], options.Ini), Bits(options),
            options.F(SettingId.RunHoldFreeWeight));

    static int Bits(Options options)
    {
        // The older single choice counts when it was set closer to the player than the list.
        if (options.Source(SettingId.RunStyle) > options.Source(SettingId.RunStances))
            return options.I(SettingId.RunStyle) switch { 1 => 1, 2 => 2, 3 => 4, 4 => 1 | 4, _ => 8 };
        int bits = 0;
        foreach (float n in options.List(SettingId.RunStances)) if ((int)n is >= 1 and <= 4 and var stance) bits |= 1 << stance - 1;
        return bits;
    }

    /// <summary>The run a fighter always shows, 0 to 2, or null for the trailing blades alone.</summary>
    public int? Of(ulong character)
    {
        Span<int> ticked = stackalloc int[4];
        int count = 0;
        for (int k = 0; k < 4; k++) if ((Stances & 1 << k) != 0) ticked[count++] = k;
        return count > 0 && ticked[(int)(Seed((uint)character, (uint)(character >> 32)) % (uint)count)] is < 3 and var stance ? stance : null;
    }

    static uint Seed(uint index, uint serial)
    {
        uint h = index * 0x9E3779B1 ^ (serial + 0x7F4A7C15 + (index << 6) + (index >> 2));
        h ^= h >> 16;
        h *= 0x85EBCA6B;
        return h ^ h >> 13;
    }
}

/// <summary>The blades in a run and in a jog, kept in step with the legs of the game.</summary>
public sealed class Gaits(GaitRules rules, ulong character)
{
    /// <summary>In and out, out of the way of an action, a stance over the trailing blades; seconds.</summary>
    const float Fade = 0.15f, Yield = 0.10f, StanceFade = 0.25f;
    /// <summary>A jog begins and ends at these speeds. The run takes over between two shares of the best speed, in no less than <see cref="MixSeconds"/>.</summary>
    const float JogFrom = 30, JogUntil = 25, MixFrom = 0.78f, MixTo = 0.90f, MixSeconds = 0.40f;
    /// <summary>A small step off the legs is taken at once, a big one is eased.</summary>
    const float Snap = 0.08f, EaseSeconds = 0.10f;
    /// <summary>How close the thighs have to be to the game's own run to be followed, and to be followed on.</summary>
    const float Match = 0.985f, StillMatch = 0.96f;
    public const float RunShare = 0.85f;

    public sealed class Hold
    {
        internal bool On, Followed;
        internal float Env, Full;

        public ClipId Trail { get; internal init; }
        public ClipId? Stance { get; internal set; }
        public bool Shown => On;
        /// <summary>0 to 1 along a pair of strides.</summary>
        public float Phase { get; internal set; }
        public bool Locked { get; internal set; }
        /// <summary>The share of the trailing blades on the arms, on the torso, and of the stance over them.</summary>
        public float Weight { get; internal set; }
        public float Torso { get; internal set; }
        public float StanceWeight { get; internal set; }
        public float LeastMatch => Followed && Locked ? StillMatch : Match;
    }

    bool _moving;
    float _mix, _step;
    double _last;

    public Hold Run { get; } = new() { Trail = ClipId.RunTrail };
    public Hold Jog { get; } = new() { Trail = ClipId.JogTrail };
    public bool Running { get; private set; }

    /// <param name="held">Another mod drove the body a moment ago: the run counts once it goes on.</param>
    public void Begin(double nowMs, bool moving, float speed, float best, bool held = false)
    {
        _step = (float)Math.Clamp(nowMs - _last, 0, 250) / 1000;
        _last = nowMs;
        Running = !held && moving && best > 1 && speed > RunShare * best;
        _moving = Running || moving && speed >= (_moving ? JogUntil : JogFrom);
        float goal = best > 1 ? Math.Clamp((speed / best - MixFrom) / (MixTo - MixFrom), 0, 1) : 0;
        _mix = Run.On || Jog.On ? _mix + Math.Clamp(goal - _mix, -_step / MixSeconds, _step / MixSeconds) : goal;   // from a stand: no fade from the other
    }

    /// <summary>True: the hold is on the screen and <see cref="Follow"/> has to be told of the legs.</summary>
    /// <param name="free">In the plain guard with nothing else to show.</param>
    /// <param name="action">A swing, a block or a hit.</param>
    public bool Fades(Hold hold, bool free, bool action)
    {
        bool jog = hold == Jog, on = jog ? rules.Jog : rules.Run;
        bool wanted = on && free && (jog || rules.Jog ? _moving : Running);
        if (wanted && !hold.On)
        {
            (hold.On, hold.Env, hold.Full, hold.Followed) = (true, 0, 0, false);
            hold.Stance = rules.Of(character) is { } n ? (jog ? ClipId.JogStanceA : ClipId.RunStanceA) + n : null;
        }
        if (!hold.On) return false;
        hold.Env += (wanted ? _step : -_step) / (action ? Yield : Fade);
        if (hold.Env <= 0 && !wanted)
        {
            hold.On = false;
            return false;
        }
        hold.Env = Math.Clamp(hold.Env, 0, 1);
        float share = GuardClips.Smooth(hold.Env);
        // On the screen the run is the mix and the jog the rest: the jog lies over the run.
        if (jog) share *= 1 - _mix;
        else if (rules.Jog)
        {
            float over = Jog.On ? GuardClips.Smooth(Jog.Env) * (1 - _mix) : 0;
            share = over < 0.999f ? MathF.Min(1, share * _mix / (1 - over)) : 0;
        }
        hold.Weight = share;
        return true;
    }

    /// <param name="legs">Where the legs are in the game's own track, 0 to 1; null when they are not in it.</param>
    /// <param name="length">The length of that track, or of the clip without it.</param>
    public void Follow(Hold hold, float? legs, float length)
    {
        bool locked = legs is not null;
        if (legs is { } phase)
        {
            float off = phase - hold.Phase;
            off -= MathF.Floor(off + 0.5f);   // the shorter way round
            hold.Phase = !hold.Followed || MathF.Abs(off) <= Snap ? phase : Part(hold.Phase + _step / length + off * MathF.Min(1, _step / EaseSeconds));
        }
        else hold.Phase = Part(hold.Phase + _step / length);
        (hold.Followed, hold.Locked) = (true, locked);
        // The arms of a stance are in step with the game's own legs only: over another run the trailing blades stay.
        hold.Full = hold.Stance is null ? 0 : Math.Clamp(hold.Full + (locked ? _step : -_step) / StanceFade, 0, 1);
        hold.StanceWeight = hold.Weight * GuardClips.Smooth(hold.Full);
        hold.Torso = locked ? hold.Weight : hold.Weight * rules.FreeWeight;
    }

    static float Part(float x) => x - MathF.Floor(x);
}

public static class Stride
{
    const int Samples = 28, Closer = 6;

    /// <summary>The phase of a looping track that is closest to the pose, null when none is closer than <paramref name="least"/>.</summary>
    /// <param name="match">How close the pose is to the track at a time, 1: the same.</param>
    public static float? Find(Func<float, float> match, float length, float least)
    {
        if (length <= 0) return null;
        float step = length / Samples, best = -1, at = 0;
        for (int i = 0; i < Samples; i++)
        {
            float m = match(step * i);
            if (m > best) (best, at) = (m, step * i);
        }
        if (best < least) return null;
        float Wrap(float t) => t - length * MathF.Floor(t / length);
        float low = at - step, high = at + step;
        for (int i = 0; i < Closer; i++)
        {
            float a = low + (high - low) / 3, b = high - (high - low) / 3;
            if (match(Wrap(a)) < match(Wrap(b))) low = a;
            else high = b;
        }
        return Wrap((low + high) / 2) / length;
    }
}
