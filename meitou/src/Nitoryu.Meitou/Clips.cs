using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// The mod's own animations, played by the client itself: linked to every race and given a record each, in memory only. The original lays its
/// clips over a vanilla track because the engine cannot be told of new ones; here the technique names the clip.
/// </summary>
internal static class Clips
{
    const string File = "28-Nitoryu.mod", Ours = "-Nitoryu.mod";
    static readonly string[] Timing = ["anim speed mult", "anim hesitate point", "acceptable end time"];

    internal static void Link(ModDataContext context)
    {
        if (context.Data.Find(File) is null) throw new InvalidOperationException("Nitoryu.mod is not enabled");
        var ini = IniFile.Read(Path.Combine(context.Folder, "Nitoryu.ini"));
        foreach (var race in context.Data.OfType(FcsRecordType.Race).ToArray())
        {
            var files = context.Edit(race.StringId).References;
            files["animation files"] = [.. files.GetValueOrDefault("animation files") ?? [], new FcsReference(File, 0, 0, 0)];
        }
        var added = new HashSet<string>();
        foreach (var technique in context.Data.OfType(FcsRecordType.CombatTechnique).ToArray())
        {
            if (technique.Ints.GetValueOrDefault("nitoryu move") is not (>= 1 and <= 4)) continue;
            Follow(context, technique);
            if (ClipTable.All.FirstOrDefault(c => c.Name == technique.GetString("nitoryu clip")) is not { FullBody: true } clip || !MoveBook.ClipIsOn(clip, ini)) continue;
            context.Edit(technique.StringId).Strings["anim name"] = clip.Track;
            if (!added.Add(clip.Track)) continue;
            var animation = context.Add($"clip {clip.Name}{Ours}", FcsRecordType.Animation, clip.Track);
            animation.Strings["anim name"] = clip.Track;
            animation.Strings["layer"] = "all";
            animation.Ints["category"] = 3;   // played by name only
            animation.Bools["loop"] = false;
            animation.Floats["play speed"] = 1;
        }
        context.Log($"{added.Count} clips");
    }

    static readonly ConditionalWeakTable<AnimationLengths, object> Led = [];

    /// <summary>
    /// A strike of ours carries the fighter as far as the vanilla clip it is made on, as in the original, where the engine plays that clip under ours.
    /// The root of our own track holds only what the body does on top of that (<see cref="Shift"/>), so by itself it leads nowhere.
    /// </summary>
    internal static void Lead(AnimationLengths? lengths, Action<string> log)
    {
        if (lengths is null) return;
        try
        {
            Lead(lengths);
            _leads = true;
        }
        catch (Exception error) when (error is MissingMemberException or InvalidOperationException)
        {
            // The table is the client's own business and a later version may keep it another way: the strikes stay on the spot then.
            log($"strikes do not carry the fighter: {error.Message}");
        }
    }

    static bool _leads;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Lead(AnimationLengths lengths)
    {
        lock (Led)
        {
            if (!Led.TryAdd(lengths, Led)) return;   // the next world of the same start
            foreach (var (file, table) in lengths._files) Take(table, Path.GetFileName(file).Contains("female", StringComparison.OrdinalIgnoreCase) ? lengths._femaleBase : lengths._maleBase);
            Take(lengths, lengths._maleBase);
            // What a body plays is put together once and kept.
            lengths._people.Clear();
            lengths._linkSets.Clear();
        }
    }

    static void Take(AnimationLengths table, AnimationLengths? game)
    {
        foreach (var clip in ClipTable.All)
            if (clip.BaseTrack is { } vanilla && table._roots.ContainsKey(clip.Track) && game is not null && game._roots.TryGetValue(vanilla, out var way))
                table.AddRoot(clip.Track, way.Times, way.Offsets);
    }

    /// <summary>Where the body is over the ground, off the place the game has it at: ahead in a lunge, behind while it gathers. Nothing at both ends.</summary>
    internal static Vector2 Shift(Clip clip, Vector3 root) => _leads && clip.OwnTravel ? new(clip.SideTravel ? root.X : 0, root.Z) : default;

    // `nitoryu timing from`: the move keeps the timing of a vanilla record, whatever a mod made of that one.
    static void Follow(ModDataContext context, Meitou.Data.GameRecord technique)
    {
        if (context.Data.Find(technique.GetString("nitoryu timing from")) is not { Type: FcsRecordType.CombatTechnique } source) return;
        var own = context.Edit(technique.StringId);
        int blows = technique.GetInt("num techniques");
        var fields = blows == source.GetInt("num techniques")
            ? Timing.Concat(Enumerable.Range(1, blows).SelectMany(n => new[] { $"anim blocked frame {n}", $"anim stop frame {n}" })) : Timing;
        foreach (string field in fields)
            if (source.Floats.TryGetValue(field, out float value)) own.Floats[field] = value;
            else if (source.Ints.TryGetValue(field, out int whole)) own.Ints[field] = whole;
    }
}
