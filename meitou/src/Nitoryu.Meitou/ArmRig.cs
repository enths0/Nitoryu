using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;

namespace Nitoryu.Port;

/// <summary>What the arms of a skeleton need to be mirrored, squared and led by a clip. Made once per skeleton and only read afterwards.</summary>
internal sealed class ArmRig
{
    internal enum Role : byte { Other, Spine, LeftArm, RightArm }

    static readonly ConditionalWeakTable<SkeletonRig, ArmRig> Known = [];
    static readonly string[] SpineNames = ["Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2"];
    /// <summary>How much of the turn to the front each part of the spine takes, the chest all of it.</summary>
    static readonly float[] SpineShare = [0.34f, 0.5f, 1];

    internal readonly int Count, Root, Pelvis, Left, Right;   // Left and Right: where the blades are held
    internal readonly int[] Order, Parent, Spine;
    internal readonly Role[] Roles;
    /// <summary>What a clip of ours leads: the upper body always, the root, pelvis and legs only when it is made for the whole body.</summary>
    internal readonly bool[] Upper, Lower;
    /// <summary>The bones that swing with the legs: the spine, neck, head and collarbones.</summary>
    internal readonly bool[] Torso;
    /// <summary>-1 without them.</summary>
    internal readonly int LeftThigh, RightThigh;
    internal readonly Quaternion[] Rest;
    internal readonly Vector3[] RestAt;
    /// <summary>The skeleton has two arms and two mounts that mirror each other.</summary>
    internal readonly bool Fits;

    readonly int[] _partner;
    readonly Quaternion[] _before, _after;
    readonly Vector3 _across;
    readonly bool _canUncross;
    readonly int _clavicle, _arm, _forearm, _hand;
    readonly Vector3 _up, _side, _forward;
    /// <summary>From the feet to the head and from the right arm to the left, over the whole body.</summary>
    internal readonly Vector3 Up, Across;
    /// <summary>The right upper arm, forearm and hand; false in <see cref="HasRightArm"/> without them in a row.</summary>
    internal (int Arm, int Forearm, int Hand) RightArm => (_arm, _forearm, _hand);
    internal bool HasRightArm => _canUncross;

    internal static ArmRig Of(SkeletonRig rig) => Known.GetValue(rig, r => new ArmRig(r));

    ArmRig(SkeletonRig rig)
    {
        int Bone(string name) => rig.Handle("Bip01 " + name) ?? -1;
        (Count, Order, Parent) = (rig.BoneCount, rig.Order, rig.Parent);
        (Root, Pelvis, Left, Right) = (rig.Handle("Bip01") ?? -1, Bone("Pelvis"), Bone("Prop1"), Bone("Prop2"));
        Spine = [.. SpineNames.Select(n => rig.Handle(n) ?? -1)];
        (Roles, Upper, Lower, Torso) = (new Role[Count], new bool[Count], new bool[Count], new bool[Count]);
        (LeftThigh, RightThigh) = (Bone("L Thigh"), Bone("R Thigh"));
        (Rest, RestAt) = (new Quaternion[Count], new Vector3[Count]);
        (_partner, _before, _after) = (new int[Count], new Quaternion[Count], new Quaternion[Count]);
        int left = Bone("L Clavicle"), leftArm = Bone("L UpperArm"), head = Bone("Head");
        (_clavicle, _arm, _forearm, _hand) = (Bone("R Clavicle"), Bone("R UpperArm"), Bone("R Forearm"), Bone("R Hand"));
        if (new[] { Root, Left, Right, left, leftArm, _clavicle, _arm, _hand, Bone("L Hand") }.Contains(-1)) return;

        var span = rig.BindPosition[leftArm] - rig.BindPosition[_arm];
        if (span.Length() < 1e-4f) return;
        _across = Vector3.Normalize(span);
        var middle = (rig.BindPosition[leftArm] + rig.BindPosition[_arm]) / 2;
        foreach (int h in Order)
        {
            string name = rig.ByHandle[h]!.Name;
            (Rest[h], RestAt[h]) = (rig.ByHandle[h]!.Orientation, rig.ByHandle[h]!.Position);
            string other = name == "Bip01 Prop1" ? "Bip01 Prop2" : name == "Bip01 Prop2" ? "Bip01 Prop1"
                : name.Contains(" L ") ? name.Replace(" L ", " R ") : name.Replace(" R ", " L ");
            _partner[h] = rig.Handle(other) ?? h;
            Roles[h] = Under(h, _clavicle) ? Role.RightArm : Under(h, left) ? Role.LeftArm : Spine.Contains(h) ? Role.Spine : Role.Other;
            Upper[h] = Roles[h] != Role.Other || h == head || name == "Bip01 Neck";
            Torso[h] = Roles[h] == Role.Spine || h == left || h == _clavicle || h == head || name == "Bip01 Neck";
            Lower[h] = h == Root || h == Pelvis || name is ['B', 'i', 'p', '0', '1', ' ', 'L' or 'R', ' ', .. var part] && part is "Thigh" or "Calf" or "Foot" or "Toe0";
            // A body whose sides do not match would twist: it keeps the game's pose and gets no second blade.
            if (_partner[h] != h && h != Left && h != Right
                && (middle + Reflect(rig.BindPosition[_partner[h]] - middle) - rig.BindPosition[h]).Length() > 0.1f * span.Length()) return;
        }
        foreach (int h in Order)
        {
            // What takes a reflected bone frame to the partner's own; a blade's mount is symmetric by itself.
            _after[h] = h == Left || h == Right ? Quaternion.Identity : Reflect(rig.BindRotationInverse[_partner[h]]) * Quaternion.Inverse(rig.BindRotationInverse[h]);
            _before[h] = Parent[h] >= 0 ? Quaternion.Inverse(_after[Parent[h]]) : Quaternion.Identity;
        }
        _canUncross = _forearm >= 0 && Parent[_clavicle] >= 0 && Parent[_arm] == _clavicle && Parent[_forearm] == _arm && Parent[_hand] == _forearm;
        if (_canUncross)
        {
            var toChest = rig.BindRotationInverse[Parent[_clavicle]];
            var lateral = Vector3.Transform(_across, toChest);
            var up = Vector3.Transform(head >= 0 && Pelvis >= 0 ? rig.BindPosition[head] - rig.BindPosition[Pelvis] : Vector3.UnitY, toChest);
            _up = Vector3.Normalize(up - lateral * Vector3.Dot(up, lateral));
            _side = lateral * (Vector3.Dot(Vector3.Transform(rig.BindPosition[_arm] - rig.BindPosition[Parent[_clavicle]], toChest), lateral) > 0 ? 1 : -1);
            _forward = Vector3.Cross(_up, _side);
        }
        Across = _across;
        var rise = head >= 0 && Pelvis >= 0 ? rig.BindPosition[head] - rig.BindPosition[Pelvis] : Vector3.UnitY;
        Up = Vector3.Normalize(rise - _across * Vector3.Dot(rise, _across));
        Fits = true;
    }

    bool Under(int bone, int top)
    {
        for (int h = bone; h >= 0; h = Parent[h]) if (h == top) return true;
        return false;
    }

    Vector3 Reflect(Vector3 p) => p - _across * (2 * Vector3.Dot(p, _across));

    Quaternion Reflect(Quaternion q) => new(-Reflect(new Vector3(q.X, q.Y, q.Z)), q.W);

    /// <summary>The bone's turn as the mirror image of its partner's in <paramref name="pose"/>.</summary>
    internal Quaternion Mirrored(int bone, Quaternion[] pose) => _before[bone] * Reflect(pose[_partner[bone]]) * _after[bone];

    /// <summary>The same for the place of a blade's mount.</summary>
    internal Vector3 MirroredAt(int bone, Vector3[] places) => Vector3.Transform(Reflect(places[_partner[bone]]), _before[bone]);

    Quaternion World(int bone, Quaternion[] pose)
    {
        var turn = Quaternion.Identity;
        for (int h = bone; h >= 0; h = Parent[h]) turn = pose[h] * turn;
        return turn;
    }

    internal Vector3 Place(int bone, Quaternion[] pose, Vector3[] places)
    {
        var at = Vector3.Zero;
        for (int h = bone; h >= 0; h = Parent[h]) at = places[h] + Vector3.Transform(at, pose[h]);
        return at;
    }

    /// <summary>Turns a bone so that <paramref name="next"/> lies in this direction of the whole body.</summary>
    internal void Aim(int bone, int next, Vector3 way, Quaternion[] pose, Vector3[] places)
    {
        var now = Place(next, pose, places) - Place(bone, pose, places);
        if (now.Length() < 1e-4f || Parent[bone] < 0) return;
        pose[bone] = Quaternion.Inverse(World(Parent[bone], pose)) * Between(now, way) * World(bone, pose);
    }

    /// <summary>Turns the chest to the front, more towards the top, so the second blade is not behind the body.</summary>
    internal void Square(Quaternion[] pose, float amount)
    {
        if (amount <= 0) return;
        for (int k = 0; k < Spine.Length; k++)
        {
            int h = Spine[k];
            if (h < 0) continue;
            var under = Parent[h] >= 0 ? World(Parent[h], pose) : Quaternion.Identity;
            var now = under * pose[h];
            var even = Quaternion.Slerp(now, Reflect(now) * _after[h], 0.5f);
            pose[h] = Quaternion.Inverse(under) * Quaternion.Slerp(now, even, amount * SpineShare[k]);
        }
    }

    /// <summary>Keeps the right hand on its own side of the chest, or its mirror image would cross it.</summary>
    internal void Uncross(Quaternion[] pose, Vector3[] places, float amount)
    {
        if (!_canUncross || amount <= 0) return;
        var clavicle = pose[_clavicle];
        var shoulder = places[_clavicle] + Vector3.Transform(places[_arm], clavicle);
        var arm = clavicle * pose[_arm];
        var elbow = shoulder + Vector3.Transform(places[_forearm], arm);
        var hand = elbow + Vector3.Transform(places[_hand], arm * pose[_forearm]);
        float least = amount * Vector3.Dot(shoulder, _side);
        if (Vector3.Dot(hand, _side) >= least) return;
        var reach = hand - shoulder;
        var rise = _up * Vector3.Dot(reach, _up);
        var flat = reach - rise;
        float side = Vector3.Dot(flat, _side), ahead = Vector3.Dot(flat, _forward), length = MathF.Sqrt(side * side + ahead * ahead);
        if (length < 1e-4f) return;
        float goal = Math.Clamp(least - Vector3.Dot(shoulder, _side) - Vector3.Dot(rise, _side), -length, length);
        float rest = MathF.Sqrt(MathF.Max(0, length * length - goal * goal)) * (ahead < 0 ? -1 : 1);
        pose[_arm] = Quaternion.Inverse(clavicle) * Between(flat, _side * goal + _forward * rest) * arm;
    }

    static Quaternion Between(Vector3 a, Vector3 b)
    {
        (a, b) = (Vector3.Normalize(a), Vector3.Normalize(b));
        float dot = Vector3.Dot(a, b);
        if (dot < -0.9999f) return Quaternion.Identity;
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(a, b), 1 + dot));
    }
}
