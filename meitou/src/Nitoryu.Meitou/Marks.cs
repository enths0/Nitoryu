using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// The small marks of the rank skills at work: Flow with its bar, a waiting Mugen chain, Pressure as pips. Above the heads and on the squad's
/// portraits, with the sizes and places of 1.3.1. Reads the last snapshot, never the world.
/// </summary>
internal sealed class Marks(Rules rules, Look look) : IUiExtension
{
    const int Most = 96, MostPips = 10, PortraitPips = 5, Portraits = 1, Heads = 2;

    Options O => rules.Options;
    readonly List<(Vector2 At, MarkView Mark, bool Icons, bool Pips)> _heads = [];
    // The Meitou HUD tells where a portrait is only while it draws it; the pictures follow in the overlay.
    readonly Dictionary<CharacterId, UiRect> _portraits = [];
    readonly HashSet<CharacterId> _mine = [];

    bool Flow(MarkView mark) => mark.Flow > 0 && O.On(SettingId.HudFlow);
    bool Chain(MarkView mark) => mark.Chain && O.On(SettingId.HudMugen);

    public string Id => "nitoryu.marks";

    public void Register(UiRegistration registration)
    {
        registration.Contribute(UiSlots.Overlay, frame => Overhead(), order: 41);
        registration.Contribute(UiSlots.Overlay, frame => OnMeitouPortraits(), order: 42, mode: UiMode.Meitou);
        registration.AddScreenControls(UiScreens.Hud, UiScreens.Portraits, UiAnchorPlacement.Inside, context =>
        {
            if (context.Character is not { } c || !look.Mine(c) || !On(Portraits) || look.View?.Marks.GetValueOrDefault(c.Id) is not { } mark) return null;
            var root = new UiNode("nitoryu-portrait") { Pickable = false };
            Portrait(root, "nitoryu-portrait", mark, 0, 0, context.Anchor.Width);
            return root.Children.Count > 0 ? root : null;
        });
    }

    bool On(int place) => O.I(SettingId.HudMarks) > 0 && (O.I(SettingId.HudPlace) & place) != 0;

    /// <summary>Which fighters carry marks above the head this frame, and where.</summary>
    internal void Frame(ModFrame frame)
    {
        _heads.Clear();
        if (!On(Heads) || look.View is not { Marks.Count: > 0 } view || !frame.UiVisible) return;
        int scope = O.I(SettingId.HudMarks);
        var selected = look.Selected;
        var characters = frame.Snapshot.Characters;
        _mine.Clear();
        for (int i = 0; i < characters.Count; i++)
        {
            var c = characters[i];
            if (look.Mine(c) && (scope == 2 || selected.Contains(c.Id))) _mine.Add(c.Id);
        }
        bool Mine(CharacterId id) => scope >= 3 || _mine.Contains(id);
        var size = frame.ScreenSize;
        for (int i = 0; i < characters.Count; i++)
        {
            var c = characters[i];
            if (!view.Marks.TryGetValue(c.Id, out var mark)) continue;
            bool mine = Mine(c.Id), icons = mine && (Flow(mark) || Chain(mark));
            bool pips = O.On(SettingId.HudPressure) && mark.Stacks > 0 && (mine || Mine(mark.By));
            if (!icons && !pips) continue;
            var feet = frame.Ui.Where(c);
            if (frame.Project(feet + new Vector3(0, O.F(SettingId.HudHeight), 0)) is not { } at) continue;
            // The client's own count of the room the name takes above the head; none while no name shows.
            if (O.On(SettingId.HudOnName) && frame.Ui.StealthView is var tags && tags.TagClearance(c) is > 0 and var room && frame.Project(tags.TagAnchor(c, feet)) is { } head)
                at = head with { Y = head.Y - 4 * frame.UiScale - room };
            if (MathF.Abs(at.X / size.X - 0.5f) <= 0.55f && MathF.Abs(at.Y / size.Y - 0.5f) <= 0.55f) _heads.Add((at, mark, icons, pips));
        }
    }

    UiNode Overhead()
    {
        var root = new UiNode("nitoryu-heads") { Pickable = false, Animated = _heads.Count > 0, Layer = UiOverlayLayer.Back };
        int size = O.I(SettingId.HudSize), pip = size / 2;
        for (int i = 0; i < _heads.Count && root.Children.Count < Most; i++)
        {
            var (at, mark, icons, pips) = _heads[i];
            string id = "nitoryu-head-" + i;
            float x = MathF.Round(at.X), y = MathF.Round(at.Y);
            int shown = icons ? (Flow(mark) ? 1 : 0) + (Chain(mark) ? 1 : 0) : 0;
            float left = x - (shown * (size + 2) - 2) / 2f, top = y - size - 5;
            if (icons && Flow(mark))
            {
                Picture(root, id + "-flow", "flow", left, top, size, size, "tip.flow");
                Picture(root, id + "-bar", "bar", left, top + size + 2, MathF.Round(size * mark.Flow), 3, "tip.flow");
                left += size + 2;
            }
            if (icons && Chain(mark)) Picture(root, id + "-mugen", "mugen", left, top, size, size, "tip.mugen");
            if (pips) Row(root, id, mark.Stacks, Math.Min(mark.Stacks, MostPips), x, (shown > 0 ? y - size - 7 : y) - pip, pip, 2);
        }
        return root;
    }

    UiNode OnMeitouPortraits()
    {
        var root = new UiNode("nitoryu-portraits") { Pickable = false, Animated = _portraits.Count > 0 };
        foreach (var (id, area) in _portraits)
            if (look.View?.Marks.GetValueOrDefault(id) is { } mark) Portrait(root, $"nitoryu-portrait-{id.Slot}", mark, area.X, area.Y, area.Width);
        _portraits.Clear();
        return root;
    }

    /// <summary>The Meitou HUD draws a portrait of the squad.</summary>
    internal void Seen(CharacterSnapshot member, UiRect area)
    {
        if (On(Portraits) && look.Mine(member) && look.View?.Marks.ContainsKey(member.Id) == true) _portraits[member.Id] = area;
    }

    void Portrait(UiNode root, string id, MarkView mark, float x, float y, float width)
    {
        const float pad = 2, bar = 3;
        float icon = MathF.Max(12, MathF.Floor(width / 3)), pip = MathF.Max(6, MathF.Floor(width / 7));
        if (Flow(mark))
        {
            Picture(root, id + "-flow", "flow", x + pad, y + pad, icon, icon, "tip.flow");
            Picture(root, id + "-bar", "bar", x + pad, y + pad + icon, MathF.Round(icon * mark.Flow), bar, "tip.flow");
        }
        if (Chain(mark)) Picture(root, id + "-mugen", "mugen", x + width - icon - pad, y + pad, icon, icon, "tip.mugen");
        if (mark.Held > 0 && O.On(SettingId.HudPressure)) Row(root, id, mark.Held, Math.Min(mark.Held, PortraitPips), x + width / 2, y + pad + icon + bar + pad, pip, 1);
    }

    void Row(UiNode root, string id, int stacks, int count, float centre, float top, float pip, float gap)
    {
        string picture = stacks >= FightMemory.MostStacks(O) ? "pip_full" : "pip";
        float left = centre - (count * (pip + gap) - gap) / 2;
        for (int i = 0; i < count; i++) Picture(root, $"{id}-pip{i}", picture, left + i * (pip + gap), top, pip, pip, "tip.pressure");
    }

    void Picture(UiNode root, string id, string picture, float x, float y, float width, float height, string tip)
    {
        if (width <= 0) return;
        root.Children.Add(new UiNode(id, UiNodeKind.Image)
        {
            Placement = new(width, height, x, y), Image = look.MarkPicture(picture),
            Tooltip = O.On(SettingId.HudTips) ? look.Tip(tip) : "",
        });
    }
}

/// <summary>What the parts of the interface share: the last picture of the simulation, the mod's pictures and its texts.</summary>
internal sealed class Look(string folder, Texts texts)
{
    internal Texts Texts => texts;
    internal FightersView? View { get; private set; }
    internal IReadOnlyDictionary<CharacterId, Sheet>? Sheets { get; private set; }
    internal bool Paused { get; private set; }
    Meitou.Game.PlayerInterface? _viewer;
    readonly Dictionary<string, string> _pictures = [];
    readonly Dictionary<string, string> _markPictures = [];
    readonly Dictionary<string, string> _tips = [];
    WorldSnapshot? _selectedFor;
    internal IReadOnlyList<CharacterId> Selected { get; private set; } = [];

    /// <summary>One of the characters of whoever sits here; on a server other players may have their own.</summary>
    internal bool Mine(CharacterSnapshot c) => _viewer?.IsViewers(c) ?? c.IsPlayer;
    /// <summary>The character the stats window shows.</summary>
    internal CharacterId? Shown { get; private set; }
    internal UiMode Mode { get; private set; }

    /// <summary>What a server's player knows of the selected characters.</summary>
    internal string Status(ConsoleCommandContext context) => string.Join("\n", context.Selected.Select(id => $"{id.Slot}: " + (Sheets?.GetValueOrDefault(id) is not { } s ? "no sheet"
        : FormattableString.Invariant($"{(s.On ? "on" : "off")}{(s.Any ? " any" : "")}{(s.Paired ? " pair" : "")} path {s.Stance.Path:0.0} rank {s.Stance.Rank} dual wielding {s.Stance.Effective:0.0}")))
        .Append($"seen: {View?.Fighters.Count ?? 0} fighters, {View?.Marks.Count ?? 0} marks; patches: {Patches.Patches.Report}"));

    internal string Picture(string name) => _pictures.TryGetValue(name, out var path) ? path : _pictures[name] = Path.Combine(folder, $"Nitoryu_{name}.png");
    internal string MarkPicture(string name) => _markPictures.TryGetValue(name, out var path) ? path : _markPictures[name] = Picture("mark_" + name);
    internal string Tip(string key) => _tips.TryGetValue(key, out var text) ? text : _tips[key] = texts[key].Replace("\\n", "\n");

    internal void Frame(ModFrame frame)
    {
        var snapshot = frame.Snapshot;
        if (!ReferenceEquals(snapshot, _selectedFor))
        {
            _selectedFor = snapshot;
            Selected = frame.Selected;
        }
        View = Duels.Stopped ? null : snapshot.Extra<FightersView>();
        Sheets = Duels.Stopped ? null : snapshot.Extra<SheetsView>()?.Sheets;
        (_viewer, Paused) = (frame.Ui, frame.Paused);
        Shown = Selected.Count > 0 ? Selected[0] : null;
        Mode = frame.Ui.UiMode;
    }
}
