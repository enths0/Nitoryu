namespace Nitoryu.Core;

/// <summary>Where the two blades are seen: as the game has them, still whole on the body, bare in both hands, the second one alone in its hand.</summary>
public enum BladesShown { Usual, OnBody, InHands, SecondInHand }

/// <summary>What a fighter with a pair does as of now.</summary>
/// <param name="Dual">Both blades are out.</param>
/// <param name="Away">The game put the weapon away; the pair is still worn.</param>
public readonly record struct HandsFacts(double NowMs, bool Dual, bool Away)
{
    /// <summary>The second blade is worn on the hip.</summary>
    public bool Hip { get; init; }
    /// <summary>A swing, a block, a stagger or another mod's move has the arms.</summary>
    public bool Busy { get; init; }
    /// <summary>On the ground, out cold, carried.</summary>
    public bool Down { get; init; }
    /// <summary>What the character does now needs its hands.</summary>
    public bool Job { get; init; }
    /// <summary>It is in a fight with an enemy.</summary>
    public bool Fights { get; init; }
    /// <summary>The last enemy it fought is dead, down or out cold.</summary>
    public bool FoeDown { get; init; }
}

public sealed record HandsRules(Func<ClipId, bool> On, bool DrawHold, bool MainBlade, bool Yields)
{
    public static HandsRules Read(IniFile ini) => new(id => MoveBook.ClipIsOn(ClipTable.All[(int)id], ini), ini.On("Animations", "dual_draw_hold"),
        ini.On("Animations", "dual_sheathe_main_blade"), ini.On("Animations", "sheathe_yields_to_jobs"));
}

/// <summary>
/// Drawing both blades and putting them away. The game does either in one tick; the clips take the hilts and give them back at frames of their own,
/// so what is seen on the body and in the hands follows the clip. A fight never waits for it.
/// </summary>
public sealed class HandsClock(HandsRules rules)
{
    /// <summary>A blade that appears a frame before the fist closes reads better than one after the pull.</summary>
    const float GripEarly = 0.05f;
    /// <summary>The flick follows a fight that ended this long ago or less.</summary>
    public const double FlickMs = 8000;

    double _start, _fought = double.NegativeInfinity;
    bool? _dual;

    /// <summary>The clip of a draw or a sheathe that is on; null: none.</summary>
    public ClipId? Clip { get; private set; }
    public BladesShown Shown { get; private set; }
    public bool Sheathing => Clip is not (null or ClipId.Draw or ClipId.DrawHip);

    /// <summary>Seconds into the clip.</summary>
    public float Age(double nowMs) => (float)((nowMs - _start) / 1000);

    public void Update(in HandsFacts f)
    {
        bool? before = _dual;
        _dual = f.Dual;
        if (f.Dual && f.Fights) _fought = f.NowMs;
        if (Clip is not null && Over(f)) (Clip, Shown) = (null, BladesShown.Usual);
        if (f.Dual && before == false) Draw(f);
        else if (!f.Dual && before == true) Sheathe(f);
        if (Clip is { } clip) Shown = Now(clip, Age(f.NowMs));
    }

    bool Over(in HandsFacts f)
    {
        float age = Age(f.NowMs);
        if (f.Down || f.Busy || age < 0) return true;
        if (!Sheathing) return !f.Dual || age >= Whole(Clip!.Value);
        return !f.Away || f.Job && rules.Yields || age >= Whole(Clip!.Value);
    }

    static float Whole(ClipId clip) => ClipTable.Sheathes.TryGetValue(clip, out var times) ? times.Length : ClipTable.DrawGrip + 1;

    void Draw(in HandsFacts f)
    {
        var clip = f.Hip ? ClipId.DrawHip : ClipId.Draw;
        if (!f.Busy && !f.Down && rules.On(clip)) (Clip, _start) = (clip, f.NowMs);
    }

    void Sheathe(in HandsFacts f)
    {
        bool flick = f.NowMs - _fought <= FlickMs && f.FoeDown;
        _fought = double.NegativeInfinity;   // one fight, one flick
        if (!f.Away || f.Busy || f.Down || f.Job && rules.Yields || !rules.On(ClipId.Sheathe)) return;
        var blood = f.Hip ? ClipId.ChiburiHip : ClipId.Chiburi;
        (Clip, _start) = (flick && rules.On(blood) ? blood : f.Hip ? ClipId.SheatheHip : ClipId.Sheathe, f.NowMs);
    }

    BladesShown Now(ClipId clip, float age)
    {
        if (!ClipTable.Sheathes.TryGetValue(clip, out var times)) return rules.DrawHold && age < ClipTable.DrawGrip - GripEarly ? BladesShown.OnBody : BladesShown.Usual;
        if (age >= times.OffHome) return BladesShown.Usual;
        return rules.MainBlade && age < times.MainHome ? BladesShown.InHands : BladesShown.SecondInHand;
    }
}
