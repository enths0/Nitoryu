using Meitou.Simulation;

namespace Nitoryu.Port;

/// <summary>A line per event of a fight in the file NITORYU_TRACE names, for tests. Nothing without it.</summary>
internal static class Traces
{
    static readonly string? File = Environment.GetEnvironmentVariable("NITORYU_TRACE") is { Length: > 0 } file ? file : null;
    static readonly Lock Gate = new();

    internal static bool On => File is not null;

    internal static void Write(World world, Func<string> line)
    {
        if (File is null) return;
        lock (Gate) System.IO.File.AppendAllText(File, $"{world.Tick} {line()}\n");
    }
}

/// <summary>A line per fighter and drawn frame in the file NITORYU_POSES names: what it does, the clip over it, the angles the blades were given.</summary>
internal static class PoseTrace
{
    static readonly string? File = Environment.GetEnvironmentVariable("NITORYU_POSES") is { Length: > 0 } file ? file : null;
    static readonly Lock Gate = new();

    internal static void Write(long key, FighterView view, FighterPose pose, float own)
    {
        if (File is null || key >> 53 << 53 != key >> 56 << 56) return;
        var (g, c) = (view.Guard, pose.Clips);
        string line = FormattableString.Invariant(
            $"{pose.Seconds:0.000} {view.Id.Slot} {g.Play} dir {g.BlockDirection} face {g.BlockFace ?? 999:0} rank {g.Rank} guard {c.Guard?.ToString() ?? "game"} clip {c.Clip?.ToString() ?? "none"} {c.Time:0.000} {c.Weight:0.00} own {own:0.00} {(view.InCombat ? "combat" : "calm")} {(g.Down ? "down" : view.Staggered ? "stagger" : "up")} kept {pose.HasGuard} blades {view.Blades}{(g.Foreign ? " foreign" : "")} speed {view.Speed:0}/{view.MaxSpeed:0} run {Hold(pose.Gaits.Run)} jog {Hold(pose.Gaits.Jog)} stance {pose.Stance.Over?.Clip.ToString() ?? "none"} {pose.Stance.Over?.Weight ?? 0:0.00} {pose.Stance.Over?.Body ?? 0:0.00} events {g.Parry}/{g.Blocked}/{g.Struck}\n");
        lock (Gate) System.IO.File.AppendAllText(File, line);
    }

    static string Hold(Nitoryu.Core.Gaits.Hold h) => h.Shown ? FormattableString.Invariant($"{h.Weight:0.00}/{h.StanceWeight:0.00}/{h.Phase:0.00}/{(h.Locked ? "legs" : "free")}/{h.Stance}") : "none";
}
