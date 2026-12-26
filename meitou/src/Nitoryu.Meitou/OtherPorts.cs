using HarmonyLib;
using Meitou.Content;
using Meitou.Modding;

namespace Nitoryu.Port;

/// <summary>
/// Two ports of Nitoryu never run at once. The manifest's <c>incompatible</c> sees to the known id: the port that loads second is refused, so ours
/// runs when Nitoryu is above the other one. What is left here is a port the client could not match by its id: ours does not start beside it.
/// </summary>
internal static class OtherPorts
{
    const string Id = "dxseba.nitoryu";
    static readonly string[] Names = ["MeitouNitoryu", "MeitouNitoryuPort"], Items = ["3845650929", "3857167195"];

    /// <summary>Throws before anything is registered; the client undoes the mod and shows the text to the player.</summary>
    internal static void Yield(string self, string folder)
    {
        if (Enabled(self) is { } other)
            throw new InvalidOperationException(Texts.Read(folder, "").Port(other));
    }

    // Read the same way the client reads it. A list without ourselves was not read, so another port cannot be ruled out.
    static string? Enabled(string self)
    {
        if (GameInstall.Locate() is not { } install) return "?";
        var mods = ModHost.EnabledCodeMods(install);
        if (!mods.Any(m => m.Name == self)) return "?";
        return mods.FirstOrDefault(m => m.Name != self && IsPort(m.Name, m.Folder, CodeModManifest.TryReadId(m.CodeManifestPath)))?.Name;
    }

    // With the known id the client has refused it or us already.
    static bool IsPort(string name, string folder, string? id) =>
        id != Id && (Names.Contains(name, StringComparer.OrdinalIgnoreCase) || Items.Contains(Path.GetFileName(folder)));

    /// <summary>The second guard: a port that slipped through is seen by the owner of its patches.</summary>
    internal static bool Patched() =>
        Harmony.GetAllPatchedMethods().Any(m => Harmony.GetPatchInfo(m) is { } info && info.Owners.Contains(Id));
}
