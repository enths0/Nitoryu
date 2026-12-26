using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Game.Rendering.Characters;
using Meitou.Modding;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// The pose of a fighter with two blades, laid over the game's animation: the guard, the clips of blocks and parries. The public modifier says whose
/// pose comes next on this thread, the patch of <c>PoseScratch.Derive</c> hands over that pose once the animations are blended.
/// </summary>
internal sealed class BladePose : IPoseModifier
{
    static readonly ConcurrentDictionary<long, FighterPose> Poses = new();
    static readonly Dictionary<string, Clip> Ours = ClipTable.All.ToDictionary(c => c.Track, StringComparer.OrdinalIgnoreCase);
    static PoseRules _rules = null!;
    [ThreadStatic] static (FighterPose Pose, FighterView View, SkeletonRig Rig, double Seconds, long Key)? _next;

    /// <summary>False: the game's pose is left alone and no second blade is drawn, it would hang in the air.</summary>
    internal static volatile bool Works;
    static Action<string> _say = _ => { };

    internal static void Start(PoseRules rules, Action<string> say) => (_rules, _say, Works) = (rules, say, true);

    /// <summary>The player changed a setting: every fighter gets a pose made anew.</summary>
    internal static void Set(PoseRules rules)
    {
        _rules = rules;
        Poses.Clear();
    }

    internal static bool ShowsBlade => Works && _rules.Blade;

    /// <summary>After every other modifier: a pose another mod works out for itself is not taken for the character's.</summary>
    public int Priority => int.MaxValue;

    public BonePose? ResolveBonePose(in PoseModifierContext context, BonePose? current)
    {
        _next = null;
        if (Works && _rules.Poses && SecondBlade.Of(context.CharacterKey) is { } view && ArmRig.Of(context.Rig) is { Fits: true } rig)
        {
            // One instance is posed by one thread at a time.
            if (!Poses.TryGetValue(context.CharacterKey, out var pose) || pose.Skeleton != context.Rig)
                Poses[context.CharacterKey] = pose = new FighterPose(_rules, rig, context.Rig, view.Key);
            if (context.Snap) pose.Restart();
            _next = (pose, view, context.Rig, context.MotionSeconds, context.CharacterKey);
        }
        return current;
    }

    /// <summary>The pose the modifier announced, blended and not yet turned into the places of the bones.</summary>
    internal static bool Edit(PoseScratch scratch, BodyShapeData? shape, BonePose? overrides)
    {
        if (_next is not { } next) return false;
        _next = null;
        if (!ReferenceEquals(next.Rig, scratch.Rig)) throw new InvalidOperationException("the pose is not the announced character's");
        float own = 0;
        var shift = Vector2.Zero;
        foreach (var layer in CharacterRenderer.s_layers ?? [])
        {
            if (!Ours.TryGetValue(layer.Def.Clip.Name, out var clip)) continue;
            own += layer.Weight;
            if (layer.Def.Clip.Tracks[next.Pose.Root] is { } root) shift += Clips.Shift(clip, FighterPose.Key(root, layer.Time).Move) * layer.Weight;
        }
        next.Pose.Apply(scratch._local, next.View, next.Seconds, Math.Clamp(own, 0, 1), shape?.MovementScale ?? 1, overrides, shift);
        PoseTrace.Write(next.Key, next.View, next.Pose, own);
        return true;
    }

    internal static void Failed(Exception error)
    {
        if (!Works) return;
        Works = false;
        _say($"the second blade is not drawn any more: {error}");
    }

    internal static void Forget() => Poses.Clear();

    internal static void Forget(long key)
    {
        for (long copy = 0; copy < 8; copy++) Poses.TryRemove(key | copy << 53, out _);
    }
}

/// <summary>The numbers of the pose: ini keys of the original, never settings of FCS.</summary>
/// <param name="Blade">[OffHand] show_blade. <paramref name="Poses"/>: mirror_pose, off leaves the arms to the game. <paramref name="Swaps"/>:
/// swap_strikes, off keeps the body as it is in a strike of the left blade that has no clip.</param>
internal sealed record PoseRules(bool Blade, bool Poses, bool Swaps, GuardRules Guard, bool Stances, GaitRules Gaits, float Square, float Uncross, float BlendSeconds, bool CarryLean, bool LimpSwings)
{
    internal static PoseRules Read(Options options)
    {
        var ini = options.Ini;
        return new(ini.On("OffHand", "show_blade"), ini.On("OffHand", "mirror_pose"), ini.On("OffHand", "swap_strikes"), new GuardRules(id => MoveBook.ClipIsOn(ClipTable.All[(int)id], ini), options.F(SettingId.DualBlockCone), options.I(SettingId.BackGuardMinTier),
                ini.On("Animations", "angled_block_swap", false)), MoveBook.ClipIsOn(ClipTable.All[(int)ClipId.StanceDeshi], ini), GaitRules.Read(options),
            Math.Clamp((float)(ini.Number("OffHand", "square_torso") ?? 0.8), 0, 1), Math.Clamp((float)(ini.Number("OffHand", "uncross") ?? 0.7), 0, 1),
            (float)Math.Max(0, ini.Number("OffHand", "blend_ms") ?? 80) / 1000, options.On(SettingId.LeanCarry),
            ini.On("Animations", "limp_arm_swing"));
    }
}

/// <summary>One drawn fighter: its guard, its clip and the pose on the screen, which every change blends from.</summary>
internal sealed class FighterPose
{
    /// <summary>Into and out of an attack of ours, and from anything back to the guard. A block and a swing start at the ini's time.</summary>
    const float AttackBlend = 0.35f, ReturnBlend = 0.25f, RootEase = 0.25f;

    readonly PoseRules _rules;
    readonly ArmRig _rig;
    readonly AnimationClip?[] _clips = new AnimationClip?[ClipTable.All.Count];
    readonly bool[] _looked = new bool[ClipTable.All.Count];
    // The game's pose, the one wanted, the one on the screen, the one a change started from, and the guard the left arm keeps in a block.
    readonly Quaternion[] _game, _want, _shown, _from, _guard;
    readonly Vector3[] _gameAt, _wantAt, _shownAt, _fromAt, _guardAt;
    /// <summary>A pose this old goes on: the client also calls a new look of the same character a restart, in the middle of a draw.</summary>
    const float SameSeconds = 0.15f;
    bool _started, _restart, _hasGuard, _rootLed;
    float _rootCarry, _blend = 1, _blendSeconds;
    uint _frame;
    double _last;
    (ArmsPlay Play, bool Combat, int Reaction) _state;

    internal SkeletonRig Skeleton { get; }
    internal int Root => _rig.Root;
    internal GuardClips Clips { get; }
    internal bool HasGuard => _hasGuard;
    internal double Seconds => _last;

    readonly IdleStance _stance;
    readonly AnimationClip? _runLegs, _jogLegs;
    readonly LayerWay _clipWay, _runWay, _runStanceWay, _jogWay, _jogStanceWay, _stanceWay;

    readonly LimpArm _limp = new();

    internal IdleStance Stance => _stance;
    internal Gaits Gaits { get; }

    internal FighterPose(PoseRules rules, ArmRig rig, SkeletonRig skeleton, ulong character)
    {
        (_rules, _rig, Skeleton) = (rules, rig, skeleton);
        (_game, _want, _shown, _from, _guard) = (new Quaternion[rig.Count], new Quaternion[rig.Count], new Quaternion[rig.Count], new Quaternion[rig.Count], new Quaternion[rig.Count]);
        (_gameAt, _wantAt, _shownAt, _fromAt, _guardAt) = (new Vector3[rig.Count], new Vector3[rig.Count], new Vector3[rig.Count], new Vector3[rig.Count], new Vector3[rig.Count]);
        float Length(ClipId id) => Find(id)?.Length ?? 0;
        (Clips, _stance, Gaits) = (new GuardClips(rules.Guard, Length), new IdleStance(rules.Stances, Length), new Gaits(rules.Gaits, character));
        (_runLegs, _jogLegs) = (skeleton.Clip("run lower"), skeleton.Clip("jog lower"));
        (_clipWay, _runWay, _runStanceWay, _jogWay, _jogStanceWay, _stanceWay) = (new(rig.Count), new(rig.Count), new(rig.Count), new(rig.Count), new(rig.Count), new(rig.Count));
    }

    /// <summary>The next pose starts afresh: the character was moved or not seen for a while.</summary>
    internal void Restart() => _restart = true;

    AnimationClip? Find(ClipId id)
    {
        int n = (int)id;
        if (_looked[n]) return _clips[n];
        _looked[n] = true;
        return _clips[n] = Skeleton.Clip(ClipTable.All[n].Track);
    }

    /// <param name="shift">Where a strike of ours has the body, off the fighter's place on the ground.</param>
    internal void Apply(float[] local, FighterView view, double seconds, float own, float movement, BonePose? overrides, Vector2 shift)
    {
        if (_restart && Math.Abs(seconds - _last) > SameSeconds) _started = false;
        _restart = false;
        float step = _started ? (float)Math.Clamp(seconds - _last, 0, 0.25) : 0;
        _last = seconds;
        foreach (int h in _rig.Order)
        {
            (_game[h], _gameAt[h]) = (BoneLanes.Rotation(local, h), BoneLanes.Position(local, h));
            (_want[h], _wantAt[h]) = (_game[h], _gameAt[h]);
        }
        _gameAt[_rig.Root] += new Vector3(shift.X, 0, shift.Y) * movement;
        var guard = view.Guard with { NowMs = seconds * 1000 };
        if (guard.Play == ArmsPlay.Swap && !_rules.Swaps) guard = guard with { Play = ArmsPlay.Hold };
        Clips.Update(guard);
        Change((guard.Play, view.InCombat, guard.Down ? 2 : view.Staggered ? 1 : 0));
        Arms(guard, view, own);
        _rootLed = false;
        _frame++;
        if (Clips.Clip is { } clip && Clips.Weight > 0) Lay(clip, movement);
        Postures(guard, view, movement);
        Draw(local, step, overrides);
        _started = true;
    }

    void Change((ArmsPlay Play, bool Combat, int Reaction) now)
    {
        if (!_started || now != _state)
        {
            Begin(now.Play == ArmsPlay.Own || _started && _state.Play == ArmsPlay.Own ? AttackBlend : _rules.BlendSeconds);
            if (now.Play == ArmsPlay.Mirror) _blendSeconds = MathF.Max(_blendSeconds, ReturnBlend);
            _state = now;
        }
        if (!Clips.Swapped || !_started) return;
        float left = _blendSeconds * (1 - _blend);
        Begin(MathF.Max(left, GuardClips.SwapSeconds));
    }

    void Begin(float over)
    {
        (_started ? _shown : _game).CopyTo(_from, 0);
        (_started ? _shownAt : _gameAt).CopyTo(_fromAt, 0);
        (_blend, _blendSeconds) = (0, over);
    }

    void Arms(in GuardFrame guard, FighterView view, float own)
    {
        bool reacting = guard.Down || view.Staggered;
        switch (guard.Play)
        {
            case ArmsPlay.Left when guard.Down:
                MirrorLeft(_game, _gameAt);   // a body that falls is the game's, only the weapon stays in its hand
                break;
            case ArmsPlay.Left:
                MirrorAll();
                _limp.Hang(_rig, _want, _wantAt, _last, _rules.LimpSwings);
                break;
            case ArmsPlay.Hold or ArmsPlay.Block when _hasGuard:
                Keep(ArmRig.Role.LeftArm, _rig.Left);
                break;
            case ArmsPlay.Twin or ArmsPlay.Own:
                MirrorLeft(_game, _gameAt);
                break;
            case ArmsPlay.Swap:
                MirrorAll();
                if (_hasGuard) Keep(ArmRig.Role.RightArm, _rig.Right);
                break;
            default:
                bool plain = guard.Play == ArmsPlay.Mirror && !reacting;
                if (plain && view.InCombat) _rig.Square(_want, _rules.Square);
                if (plain) _rig.Uncross(_want, _gameAt, _rules.Uncross);
                MirrorLeft(_want, _wantAt);
                // The guard a block keeps is the stance of a fight, not the relaxed arm before it and not a stagger or the end of a strike.
                if (!plain || !view.InCombat || own > 0.01f) break;
                _want.CopyTo(_guard, 0);
                _wantAt.CopyTo(_guardAt, 0);
                _hasGuard = true;
                break;
        }
        if (own <= 0) return;
        // A clip of ours that still plays or fades moves both arms by itself.
        foreach (int h in _rig.Order) _want[h] = Quaternion.Slerp(_want[h], _game[h], own);
        foreach (int h in (ReadOnlySpan<int>)[_rig.Left, _rig.Right]) _wantAt[h] = Vector3.Lerp(_wantAt[h], _gameAt[h], own);
    }

    void Keep(ArmRig.Role arm, int mount)
    {
        foreach (int h in _rig.Order) if (_rig.Roles[h] == arm) _want[h] = _guard[h];
        (_want[mount], _wantAt[mount]) = (_guard[mount], _guardAt[mount]);
    }

    void MirrorAll()
    {
        foreach (int h in _rig.Order) _want[h] = _rig.Mirrored(h, _game);
        (_wantAt[_rig.Left], _wantAt[_rig.Right]) = (_rig.MirroredAt(_rig.Left, _gameAt), _gameAt[_rig.Right]);
    }

    void MirrorLeft(Quaternion[] pose, Vector3[] places)
    {
        foreach (int h in _rig.Order) if (_rig.Roles[h] == ArmRig.Role.LeftArm) _want[h] = _rig.Mirrored(h, pose);
        _want[_rig.Left] = _rig.Mirrored(_rig.Left, pose);
        _wantAt[_rig.Left] = _rig.MirroredAt(_rig.Left, places);
    }

    void Lay(ClipId id, float movement)
    {
        var clip = Find(id)!;
        bool whole = ClipTable.All[(int)id].FullBody;
        Lay(clip, Clips.Time, Clips.Weight, whole ? Clips.Weight : 0, movement, _clipWay);
        if (!whole && _rules.CarryLean) Lean(clip, Clips.Time, Clips.Weight);
        // Made on the body of the game's own block: another mod's may stand side-on and the crossed blades would point past the enemy.
        if (id is ClipId.Scissor or ClipId.BlockLeft) _rig.Square(_want, Clips.Weight);
    }

    void Lay(AnimationClip clip, float time, float weight, float lower, float movement, LayerWay way, float? torso = null, Quaternion? lean = null)
    {
        for (int h = 0; h < _rig.Count; h++)
        {
            if (clip.Tracks[h] is not { } track) continue;
            bool mount = h == _rig.Left || h == _rig.Right;
            float share = _rig.Torso[h] ? torso ?? weight : _rig.Upper[h] || mount ? weight : _rig.Lower[h] ? lower : 0;
            if (share <= 0) continue;
            var (turn, move) = Key(track, time);
            turn = _rig.Rest[h] * turn;
            if (lean is { } bent && h == _rig.Spine[0]) turn = bent * turn;
            _want[h] = way.Blend(_frame, h, share, _want[h], turn);
            if (mount) _wantAt[h] = Vector3.Lerp(_wantAt[h], _rig.RestAt[h] + move * movement, share);
            else if (h == _rig.Root)
            {
                // The height only: the game keeps the ground position.
                _wantAt[h].Y = float.Lerp(_wantAt[h].Y, _rig.RestAt[h].Y + move.Y * movement, share);
                _rootLed = true;
            }
        }
    }

    // What a fighter shows between the actions: the blades in a run, over it those of a jog, or the stance of its rank.
    void Postures(in GuardFrame guard, FighterView view, float movement)
    {
        bool reacting = guard.Down || view.Staggered, action = guard.Play != ArmsPlay.Mirror || reacting || guard.Foreign, clip = Clips.Clip is not null;
        double now = guard.NowMs;
        Gaits.Begin(now, view.Speed > 1, view.Speed, view.MaxSpeed, view.RunHeld);
        bool free = !action && !clip;
        Gait(Gaits.Run, _runLegs, free, action, movement, _runWay, _runStanceWay);
        Gait(Gaits.Jog, _jogLegs, free, action, movement, _jogWay, _jogStanceWay);
        bool gait = Gaits.Run.Shown || Gaits.Jog.Shown;
        _stance.Update(now, guard.Rank, view.InCombat && free && !gait && !Gaits.Running, action || clip || gait, view.Speed > 1);
        foreach (var posture in (ReadOnlySpan<Posture?>)[_stance.Under, _stance.Over])
        {
            if (posture is not { Weight: > 0 } p) continue;
            Lay(Find(p.Clip)!, p.Time, p.Weight, p.Weight * p.Body, movement, _stanceWay);
            if (_rules.CarryLean) Lean(Find(p.Clip)!, p.Time, p.Weight);
        }
    }

    void Gait(Gaits.Hold hold, AnimationClip? legs, bool free, bool action, float movement, LayerWay way, LayerWay stanceWay)
    {
        if (!Gaits.Fades(hold, free, action) || Find(hold.Trail) is not { Length: > 0 } trail) return;
        float? phase = Legs(legs, hold.LeastMatch);
        float length = phase is null ? trail.Length : legs!.Length;
        Gaits.Follow(hold, phase, length);
        Lay(trail, MathF.Min(hold.Phase * length, trail.Length - 0.001f), hold.Weight, 0, movement, way, hold.Torso);
        if (hold.StanceWeight <= 0 || hold.Stance is not { } id || Find(id) is not { Length: > 0 } stance) return;
        // Its arms only: the legs are the game's. The lean lived in its hips, so the spine takes it over the game's hips.
        float time = MathF.Min(hold.Phase * stance.Length, stance.Length - 0.001f);
        Lay(stance, time, hold.StanceWeight, 0, movement, stanceWay, lean: Hips(stance, time));
    }

    float? Legs(AnimationClip? legs, float least)
    {
        if (legs is null || _rig.LeftThigh < 0 || _rig.RightThigh < 0 || legs.Tracks[_rig.LeftThigh] is not { } left || legs.Tracks[_rig.RightThigh] is not { } right) return null;
        float One(int bone, BoneTrack track, float time) => MathF.Abs(Quaternion.Dot(_rig.Rest[bone] * Key(track, time).Turn, _game[bone]));
        return Stride.Find(time => (One(_rig.LeftThigh, left, time) + One(_rig.RightThigh, right, time)) / 2, legs.Length, least);
    }

    // An upper-body clip over other hips: the spine takes the turn between the two, so the chest sits as in the clip.
    void Lean(AnimationClip clip, float time, float weight)
    {
        if (Hips(clip, time) is { } lean) _want[_rig.Spine[0]] = Quaternion.Slerp(Quaternion.Identity, lean, weight) * _want[_rig.Spine[0]];
    }

    // The turn from the hips of the pose to those of the clip.
    Quaternion? Hips(AnimationClip clip, float time)
    {
        int spine = _rig.Spine[0], hips = spine >= 0 ? _rig.Parent[spine] : -1;
        if (hips < 0 || _rig.Parent[hips] != _rig.Root || clip.Tracks[_rig.Root] is not { } root || clip.Tracks[hips] is not { } pelvis) return null;
        var made = _rig.Rest[_rig.Root] * Key(root, time).Turn * (_rig.Rest[hips] * Key(pelvis, time).Turn);
        return Quaternion.Normalize(Quaternion.Inverse(_want[_rig.Root] * _want[hips]) * made);
    }

    internal static (Quaternion Turn, Vector3 Move) Key(BoneTrack track, float time)
    {
        float[] times = track.Times;
        int next = Array.BinarySearch(times, time);
        if (next < 0) next = ~next;
        if (next >= times.Length) return (track.Rotation[^1], track.Translation[^1]);
        if (next == 0) return (track.Rotation[0], track.Translation[0]);
        float share = (time - times[next - 1]) / MathF.Max(times[next] - times[next - 1], 1e-6f);
        return (Quaternion.Slerp(track.Rotation[next - 1], track.Rotation[next], share), Vector3.Lerp(track.Translation[next - 1], track.Translation[next], share));
    }

    void Draw(float[] local, float step, BonePose? overrides)
    {
        _blend = _blendSeconds > 0 ? MathF.Min(1, _blend + step / _blendSeconds) : 1;
        float t = GuardClips.Smooth(_blend);
        foreach (int h in _rig.Order)
        {
            _shown[h] = t >= 1 ? _want[h] : Quaternion.Slerp(_from[h], _want[h], t);
            if (!float.IsFinite(_shown[h].LengthSquared())) throw new InvalidOperationException($"bone {h} has no direction");
            _shownAt[h] = _gameAt[h];
            if (h == _rig.Left || h == _rig.Right) _shownAt[h] = Vector3.Lerp(_fromAt[h], _wantAt[h], t);
            else if (h == _rig.Root)
            {
                // The clip fades its height in and out by itself; one that was cut short eases back to the game's.
                _rootCarry = _rootLed ? _wantAt[h].Y - _gameAt[h].Y : _rootCarry * MathF.Max(0, 1 - step / RootEase);
                _shownAt[h].Y += _rootCarry;
            }
            if (overrides is not null && h < overrides.Set.Length && overrides.Set[h]) continue;   // a body that falls is the game's
            BoneLanes.SetRotation(local, h, _shown[h]);
            if (h == _rig.Left || h == _rig.Right || h == _rig.Root) BoneLanes.SetPosition(local, h, _shownAt[h]);
        }
    }
}

/// <summary>
/// The way round a clip fades over a moving pose. The shorter way switches sides when the two stand half a turn apart, and the bone jumps; here each
/// keeps its sign from the last frame, so the fade goes on the way it began.
/// </summary>
internal sealed class LayerWay(int bones)
{
    readonly Quaternion[] _under = new Quaternion[bones], _clip = new Quaternion[bones];
    readonly uint[] _seen = new uint[bones];

    internal Quaternion Blend(uint frame, int bone, float share, Quaternion under, Quaternion clip)
    {
        bool fresh = _seen[bone] + 1 != frame;
        _seen[bone] = frame;
        if (fresh || share is <= 0 or >= 1)
        {
            (_under[bone], _clip[bone]) = (under, Quaternion.Dot(under, clip) >= 0 ? clip : -clip);
            return Quaternion.Slerp(under, clip, share);
        }
        if (Quaternion.Dot(under, _under[bone]) < 0) under = -under;
        if (Quaternion.Dot(clip, _clip[bone]) < 0) clip = -clip;
        float dot = Quaternion.Dot(under, clip);
        if (dot < -0.999f) (clip, dot) = (-clip, -dot);   // they meet on the far way round, where they are the same pose
        (_under[bone], _clip[bone]) = (under, clip);
        if (dot >= 0) return Quaternion.Slerp(under, clip, share);
        float angle = MathF.Acos(MathF.Max(dot, -1)), sine = MathF.Sin(angle);
        return Quaternion.Normalize(under * (MathF.Sin((1 - share) * angle) / sine) + clip * (MathF.Sin(share * angle) / sine));
    }
}
