using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Game;
using Meitou.Game.Host;
using Meitou.Simulation;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// The second blade in the left hand. A look with it is made once and kept: the client shows and hides its parts by the main weapon's state, so
/// nothing is swapped at a draw. Runs where the client lists what to draw, on its one thread for whoever <see cref="Makes"/> names.
/// </summary>
internal static class SecondBlade
{
    internal const string LeftMount = "Bip01 Prop1";
    const long OtherInstances = 7L << 53;   // the bits of the draw key that mark a character's hatless, falling-head and next-look copies

    /// <summary>A look for every place the blades are seen in, by <see cref="BladesShown"/>.</summary>
    sealed record Looks(CharacterAppearance?[] By);

    static readonly ConditionalWeakTable<CharacterAppearance, Looks>[] Made = [[], [], []];
    static readonly ConditionalWeakTable<CharacterAppearance, Looks> MadeLeft = [];
    static readonly ConcurrentDictionary<long, FighterView> Shown = new();
    static long _epoch = -1;

    // One lookup of the snapshot's fighters for all the drawn characters of a frame.
    static WorldSnapshot? _snapshot;
    static FightersView? _snapshotFighters;
    static readonly Lock SnapshotGate = new();

    static FightersView? Fighters(GameHost host)
    {
        var snapshot = host.Session.CurrentSnapshot;
        if (ReferenceEquals(Volatile.Read(ref _snapshot), snapshot)) return Volatile.Read(ref _snapshotFighters);
        lock (SnapshotGate)
        {
            if (!ReferenceEquals(_snapshot, snapshot))
            {
                _snapshotFighters = snapshot.Extra<FightersView>();
                Volatile.Write(ref _snapshot, snapshot);
            }
            return _snapshotFighters;
        }
    }

    /// <summary>The fighter drawn with this key, null when no second blade is drawn on it.</summary>
    internal static FighterView? Of(long key) => Shown.IsEmpty ? null : Shown.GetValueOrDefault(key & ~OtherInstances);

    /// <summary>Whether <see cref="Add"/> may make or change something for this one, so that it must not run beside others. Any thread.</summary>
    internal static bool Makes(GameHost host, CharacterSnapshot c) =>
        Fighters(host)?.Fighters.ContainsKey(c.Id) == true || !Shown.IsEmpty && Shown.ContainsKey(host.Characters.DrawKey(c.Id));

    internal static CharacterAppearance Add(GameHost host, CharacterSnapshot c, CharacterAppearance plain, ref CharacterAppearance? hidden)
    {
        long key = host.Characters.DrawKey(c.Id), epoch = host.Saves.WorldEpoch;
        if (key != KeyOf(c.Id, epoch)) throw new InvalidOperationException("the draw key is made another way");
        if (_epoch != epoch)
        {
            _epoch = epoch;
            Shown.Clear();
            BladePose.Forget();
        }
        var view = !Duels.Stopped && BladePose.ShowsBlade ? Fighters(host)?.Fighters.GetValueOrDefault(c.Id) : null;
        if (view is null || host.ActiveCharacters is not { } renderer) return Plain(key, plain);
        var made = view.Left ? MadeLeft : Made[(int)view.Second];
        if (!made.TryGetValue(plain, out var looks))
        {
            if (!renderer._assets.TryGetValue(plain, out var asset) || asset is null) return Plain(key, plain);
            looks = made.GetValue(plain, p => new(view.Left ? InLeftHand(p, asset.Rig) : Make(p, asset.Rig, view.Second)));
        }
        if (looks.By[0] is not { } usual) return Plain(key, plain);
        // Listed hidden, which is how the client prepares a look before it is worn; one at a time. Those of a draw and a sheathe wait for the first.
        foreach (var look in looks.By)
        {
            if (look is null || renderer.IsPrepared(look)) continue;
            // The one place may hold the look without its hat that a portrait is drawn from, for good: ours takes it for the frames it needs.
            if (hidden is null || renderer.IsPrepared(hidden)) hidden = look;
            break;
        }
        if (!renderer.IsPrepared(usual)) return Plain(key, plain);
        // The game puts the weapon away a tick before the stance knows of it: the blades stay in the hands that long.
        bool leaving = view.Dual && !c.WeaponDrawn && view.Blades == BladesShown.Usual && !Shown.IsEmpty && Shown.ContainsKey(key & ~OtherInstances);
        if (!view.Posed || !(leaving || (view.Dual || view.Left ? c.WeaponDrawn && !c.RangedDrawn : !c.WeaponDrawn))) return Plain(key, usual);
        if (Shown.IsEmpty || !Shown.TryGetValue(key, out var shown) || !Equals(shown, view)) Shown[key] = view;
        return looks.By[(int)(leaving ? BladesShown.InHands : view.Blades)] is { } now && renderer.IsPrepared(now) ? now : usual;
    }

    static CharacterAppearance Plain(long key, CharacterAppearance look)
    {
        if (Shown.IsEmpty) return look;
        if (Shown.TryRemove(key, out _)) BladePose.Forget(key);
        return look;
    }

    // CharacterFeed.DrawKey: the slot and generation plus one, the world's number in the top byte.
    static long KeyOf(CharacterId id, long epoch) => (((long)id.Slot << 32 | (uint)id.Generation) + 1) | epoch << 56;

    // At the mount's own binding place: no offset, and unlike a named point it takes no part in the optional gear sway.
    static CharacterPart Held(CharacterPart blade, SkeletonRig rig, int bone)
    {
        var mount = Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(rig.BindRotationInverse[bone])) * Matrix4x4.CreateTranslation(rig.BindPosition[bone]);
        return blade with { Point = null, BindPose = (LeftMount, (blade.Local ?? Matrix4x4.Identity) * mount) };
    }

    // One weapon and a broken right arm: what the game puts in the right hand is seen in the left one.
    static CharacterAppearance?[] InLeftHand(CharacterAppearance look, SkeletonRig rig)
    {
        var none = new CharacterAppearance?[4];
        if (look.Animal is not null || !ArmRig.Of(rig).Fits || rig.Handle(LeftMount) is not { } bone) return none;
        var copy = look.CopyFull();
        bool any = false;
        for (int i = 0; i < copy.Parts.Count; i++)
        {
            if (copy.Parts[i] is not { Field: "bare sword", Point: "hands" } blade) continue;
            (copy.Parts[i], any) = (Held(blade, rig, bone), true);
        }
        return any ? [copy, null, null, null] : none;
    }

    static CharacterAppearance?[] Make(CharacterAppearance look, SkeletonRig rig, SecondPlace place)
    {
        var none = new CharacterAppearance?[4];
        if (look.Animal is not null || !ArmRig.Of(rig).Fits || rig.Handle(LeftMount) is not { } bone) return none;
        // The parts of the second weapon follow the main one: away and out with it.
        var (away, drawn) = place == SecondPlace.Back ? (WeaponShown.Sheathed, WeaponShown.Drawn) : (WeaponShown.BackSheathed, WeaponShown.BackDrawn);
        var (itsAway, itsDrawn) = place == SecondPlace.Hip ? (WeaponShown.Sheathed, WeaponShown.Drawn) : (WeaponShown.BackSheathed, WeaponShown.BackDrawn);
        List<CharacterPart> rest = [], main = [], second = [];
        CharacterPart? blade;
        if (place == SecondPlace.BackBesideMain)
        {
            // The client gives a drawn form only to the weapon a fight can draw. A second one on the back is a whole mesh that never changes, so the
            // parts of its bare blade and empty sheath are made here. Two equal weapons differ only in the place they hang.
            var held = look.Parts.FirstOrDefault(p => p is { Field: "bare sword", Point: "hands", Shown: WeaponShown.BackDrawn });
            string? at = held is null ? null : look.Parts.FirstOrDefault(p => p.Record == held.Record && p.Shown == away)?.Point;
            var whole = look.Parts.FirstOrDefault(p => p is { Slot: AttachSlot.Weapon, Field: "mesh" or "mesh female", Shown: WeaponShown.Always }
                && p.Point != at && p.Record.GetPath("bare sword").Length > 0);
            if (whole is null) return none;
            foreach (var part in look.Parts)
                if (!(part.Slot == AttachSlot.Weapon && part.Record == whole.Record && part.Point == whole.Point)) (part.Shown == away || part.Shown == drawn ? main : rest).Add(part);
            second.Add(whole with { Shown = away });
            if (whole.Record.GetPath("sheath") is { Length: > 0 } sheath) second.Add(whole with { Mesh = sheath, Field = "sheath", Shown = drawn });
            blade = whole with { Mesh = whole.Record.GetPath("bare sword"), Field = "bare sword" };
        }
        else
        {
            blade = look.Parts.FirstOrDefault(p => p is { Field: "bare sword", Point: "hands" } && p.Shown == itsDrawn);
            if (blade is null) return none;
            foreach (var part in look.Parts)
            {
                bool its = part.Shown == itsAway || part.Shown == itsDrawn;
                if (!its) (part.Shown == away || part.Shown == drawn ? main : rest).Add(part);
                else if (part.Point == "hands") rest.Add(part);
                else second.Add(part with { Shown = part.Shown == itsAway ? away : drawn });
            }
        }
        second.Add(Held(blade, rig, bone) with { Shown = drawn });

        CharacterAppearance With(IEnumerable<CharacterPart> weapons)
        {
            var copy = look.CopyFull();
            copy.Parts.Clear();
            copy.Parts.AddRange(rest);
            copy.Parts.AddRange(weapons);
            return copy;
        }
        // The game's own state of the weapon stays; a part is seen in the other one.
        IEnumerable<CharacterPart> Swapped(List<CharacterPart> parts, WeaponShown from, WeaponShown to) => parts.Where(p => p.Shown == from).Select(p => p with { Shown = to });
        bool bare = main.Any(p => p.Shown == drawn);
        return
        [
            With([.. main, .. second]),
            bare ? With([.. Swapped(main, away, drawn), .. Swapped(second, away, drawn)]) : null,
            bare ? With([.. Swapped(main, drawn, away), .. Swapped(second, drawn, away)]) : null,
            With([.. main, .. Swapped(second, drawn, away)]),
        ];
    }
}
