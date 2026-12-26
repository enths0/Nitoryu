namespace Nitoryu.Core;

public enum SettingType { Float, Int, Bool, Curve, List, Text }

/// <summary>A number a mod sets in FCS and a player in Nitoryu.ini. The range is for each number of a curve or a list.</summary>
/// <param name="IniKey">Empty: the ini has no key for it.</param>
public sealed record Setting(SettingId Id, SettingType Type, string Default, string FcsKey, string FcsSection, string IniSection, string IniKey,
    double Low, double High, string Tip);

public static partial class SettingTable
{
    public static Setting Of(SettingId id) => All[(int)id];
}

public enum MenuKind { Toggle, Whole, Number, Choice, Text, ListItem }

public sealed record MenuPage(int Index, string Id, string Title, string Tip);

/// <summary>A heading (<see cref="IniKey"/> is null) or one row of the settings page.</summary>
/// <remarks>A <see cref="MenuKind.ListItem"/> row is on while the number <see cref="Low"/> is in the key's list.</remarks>
public sealed record MenuEntry(int Page, string Heading, string? IniSection, string? IniKey, MenuKind Kind, string Default, double Low, double High,
    int Decimals, bool Restart, string Choices, string Label, string Tip)
{
    public MenuEntry(int page, string heading, string label) : this(page, heading, null, null, default, "", 0, 0, 0, false, "", label, "") { }
}

/// <param name="Track">The animation's name in our skeletons.</param>
/// <param name="Name">What the FCS field <c>nitoryu clip</c> calls it.</param>
/// <param name="Switch">The [Animations] key, shared by clips of one move.</param>
/// <param name="FullBody">Also drives the pelvis, the legs and the root.</param>
/// <param name="BaseTrack">The vanilla track of the same length the clip was made on.</param>
public sealed record Clip(ClipId Id, string Track, string Name, string Switch, bool FullBody, string? BaseTrack)
{
    /// <summary>An attack played on both arms; the others play over the second blade's swing.</summary>
    public bool TwinArms { get; init; }

    /// <summary>Its tail gives way to nothing but a block.</summary>
    public bool LongTail { get; init; }

    /// <summary>Its root is only the offset from the base track's travel, and is added to it. Any other root must never be added.</summary>
    public bool OwnTravel { get; init; }

    /// <summary>The offset has a sideways part.</summary>
    public bool SideTravel { get; init; }

    /// <summary>The first and last frame that loop while a block is held.</summary>
    public (int First, int Last, int End)? Hold { get; init; }
}

public readonly record struct SheatheTimes(float MainHome, float OffHome, float Length);

public enum MoveKind { Other, Single, Twin, Finisher, Opener }

/// <param name="Number">The record is <c>"Number-Nitoryu.mod"</c>.</param>
/// <param name="Tag">What counters and log lines call it.</param>
public sealed record MoveRecord(int Number, string Key, string Tag, string? Source, MoveKind Kind);
