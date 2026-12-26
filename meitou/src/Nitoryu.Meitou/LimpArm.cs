using System.Numerics;

namespace Nitoryu.Port;

/// <summary>The broken right arm of a left-hander: the elbow and the hand hang on two links under gravity and swing with the shoulder.</summary>
internal sealed class LimpArm
{
    /// <summary>A unit of the skeleton is about 9 cm.</summary>
    const float Gravity = 109, Damping = 3.5f, StepsPerSecond = 90;
    /// <summary>How far each link may lean: the upper arm from hanging, the forearm from the upper arm.</summary>
    static readonly float ShoulderCos = 0.643f, ElbowCos = 0.5f;

    Vector3 _elbow, _hand, _elbowPace, _handPace;
    double _last = double.NegativeInfinity;

    internal void Hang(ArmRig rig, Quaternion[] pose, Vector3[] places, double seconds, bool swings)
    {
        if (!rig.HasRightArm) return;
        var (arm, forearm, hand) = rig.RightArm;
        var down = Vector3.Normalize(-rig.Up - rig.Across * 0.12f);
        Vector3 shoulderAt = rig.Place(arm, pose, places), elbowAt = rig.Place(forearm, pose, places), handAt = rig.Place(hand, pose, places);
        float upper = (elbowAt - shoulderAt).Length(), lower = (handAt - elbowAt).Length();
        var (first, second) = (down, down);
        if (swings && upper > 1e-4f && lower > 1e-4f)
        {
            float passed = (float)(seconds - _last);
            _last = seconds;
            if (passed is < 0 or > 0.5f)
            {
                _elbow = shoulderAt + down * upper;
                _hand = _elbow + down * lower;
                _elbowPace = _handPace = Vector3.Zero;
            }
            else if (passed > 0)
            {
                int steps = Math.Clamp((int)MathF.Ceiling(passed * StepsPerSecond), 1, 8);
                float step = passed / steps;
                for (int n = 0; n < steps; n++)
                {
                    Swing(ref _elbow, ref _elbowPace, shoulderAt, upper, down, ShoulderCos, rig, step);
                    Swing(ref _hand, ref _handPace, _elbow, lower, Vector3.Normalize(_elbow - shoulderAt), ElbowCos, rig, step);
                }
            }
            (first, second) = (Vector3.Normalize(_elbow - shoulderAt), Vector3.Normalize(_hand - _elbow));
        }
        rig.Aim(arm, forearm, first, pose, places);
        rig.Aim(forearm, hand, second, pose, places);
    }

    // The pace is what the step really moved the point by, so a shoulder that moves drags it along.
    static void Swing(ref Vector3 point, ref Vector3 pace, Vector3 hangsOn, float length, Vector3 axis, float leastCos, ArmRig rig, float step)
    {
        var before = point;
        pace = (pace - rig.Up * (Gravity * step)) * MathF.Max(0, 1 - Damping * step);
        var way = point + pace * step - hangsOn;
        way = way.Length() < 1e-5f ? axis : Vector3.Normalize(way);
        float inward = Vector3.Dot(way, rig.Across);
        if (inward > 0) way = Vector3.Normalize(way - rig.Across * inward);   // not through the body
        float cos = Vector3.Dot(way, axis);
        if (cos < leastCos)
        {
            var side = way - axis * cos;
            way = side.Length() < 1e-5f ? axis : Vector3.Normalize(axis * leastCos + Vector3.Normalize(side) * MathF.Sqrt(1 - leastCos * leastCos));
        }
        point = hangsOn + way * length;
        pace = (point - before) / step;
    }
}
