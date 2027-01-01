using Meitou.Data.Ui;
using Meitou.Game.Host.Input;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>
/// The two buttons in the corner of the back weapon slot: the two-blade stance and the any-weapon pair. A press is a command, so it works while the
/// game is paused and on a server.
/// </summary>
internal sealed class Buttons(Rules rules, Look look) : IUiExtension
{
    const string Slot = "back";

    // Without a tick since the load nobody was looked at yet; one harmless command makes the paused game do it.
    (CharacterId Id, long Tick) _asked;
    // By the button's argument: several inventories may be open at once.
    readonly Dictionary<string, Action> _presses = [];
    // By the window: where its slot was when the buttons were put there.
    readonly Dictionary<string, UiRect> _slots = [];
    Options? _iniOf;
    bool _tips, _toggle, _any;
    int _size = 22;

    Options O => rules.Options;

    void RefreshIni()
    {
        var o = O;
        if (ReferenceEquals(_iniOf, o)) return;
        _iniOf = o;
        var ini = o.Ini;
        _tips = ini.On("UI", "button_tips");
        _toggle = ini.On("UI", "toggle_button");
        _any = ini.On("UI", "any_weapon_button");
        _size = (int)(ini.Number("UI", "button_size") ?? 22) is >= 12 and <= 64 and var size ? size : 22;
    }

    public string Id => "nitoryu.buttons";

    public void Register(UiRegistration registration)
    {
        string style = registration.RegisterStyle("button", new() { Skin = "Kenshi_Button1Skin", TextAlign = "Center" });
        string press = registration.RegisterAction("press", action => _presses.GetValueOrDefault(action.Argument)?.Invoke());
        registration.AddScreenControls("inventory", Slot, UiAnchorPlacement.Inside, context =>
        {
            if (Duels.Stopped || context.Character is not { } c || !look.Mine(c)) return null;
            if (look.Sheets?.GetValueOrDefault(c.Id) is not { } sheet)
            {
                if (look.Paused && _asked != (c.Id, context.Tick)) context.Enqueue(new StanceCommand([], StanceSwitch.Dual, true) { Tick = context.Tick });
                _asked = (c.Id, context.Tick);
                return null;
            }
            RefreshIni();
            int size = _size;
            var root = new UiNode("nitoryu-buttons") { Pickable = false };
            void Add(string id, StanceSwitch which, int place, string picture, string tip)
            {
                string who = $"{which} {c.Id.Slot} {c.Id.Generation}";
                _presses[who] = () => context.Enqueue(new StanceCommand([c.Id], which, which == StanceSwitch.Dual ? !sheet.On : !sheet.Any) { Tick = context.Tick });
                string text = _tips ? look.Tip(tip) : "";
                var button = new UiNode(id, UiNodeKind.Button)
                {
                    Placement = new(size, size, Right: place * (size + 2)), Style = style, Action = press, Argument = who, Tooltip = text,
                };
                button.Children.Add(new UiNode(id + "-icon", UiNodeKind.Image) { Placement = new(size - 4, size - 4, 2, 2), Image = look.Picture(picture), Tooltip = text });
                root.Children.Add(button);
            }
            if (_toggle && (sheet.Paired || !sheet.On)) Add("nitoryu-dual", StanceSwitch.Dual, 0, sheet.On ? "two_blades" : "one_blade", "tip.stance_button");
            if (_any && (sheet.Any || sheet.NeedsAny))
                Add("nitoryu-any", StanceSwitch.AnyWeapon, 1, sheet.Any ? "any_weapon" : "any_weapon_off", "tip.any_weapon_button");
            if (root.Children.Count == 0) return null;
            _slots[context.Screen] = context.Anchor;
            return root;
        });
    }

    int Size { get { RefreshIni(); return _size; } }

    /// <summary>
    /// A mod that lays the finished window out again (NUE) moves the slot away from the buttons: they go after it, and away with it. In a slot it made
    /// smaller they shrink to three eighths of its height and take the left corner: the weapon lies there from the bottom left to the top right.
    /// </summary>
    internal void Follow(string screen, List<UiControl> controls)
    {
        if (!_slots.Remove(screen, out var was)) return;
        if (controls.Find(c => c.Name == Slot) is not { Bounds: var slot })
        {
            controls.RemoveAll(Ours);
            return;
        }
        if (slot == was) return;
        bool small = slot.Width < was.Width;
        int size = small ? Math.Min(Size, (int)(slot.Height * 3 / 8)) : Size, place = -1;
        for (int i = 0; i < controls.Count; i++)
        {
            if (!Ours(controls[i]) || controls[i].Name.EndsWith("/nitoryu-buttons", StringComparison.Ordinal)) continue;   // that one only holds them
            bool icon = controls[i].Name.EndsWith("-icon", StringComparison.Ordinal);   // comes after its button
            if (!icon) place++;
            float x = small ? slot.X + place * (size + 2) : slot.X + slot.Width - size - place * (size + 2);
            var button = new UiRect(x, slot.Y, size, size);
            controls[i] = controls[i] with { Bounds = icon ? new(x + 2, slot.Y + 2, size - 4, size - 4) : button, Clip = button };
        }
    }

    bool Ours(UiControl control) => control.Name.StartsWith(Id + ":", StringComparison.Ordinal);

    /// <summary>The key of the settings' Controls page: the stance of the first selected character.</summary>
    internal void Key(ModKeyContext context)
    {
        if (context.Selected.Count == 0 || look.Sheets?.GetValueOrDefault(context.Selected[0]) is not { } sheet) return;
        context.Enqueue(new StanceCommand([context.Selected[0]], StanceSwitch.Dual, !sheet.On) { Tick = context.Tick });
    }

    /// <summary>"alt+shift+n" of the ini; none by default, as Alt+Shift switches the keyboard layout in Windows.</summary>
    internal static Binding[] Hotkey(IniFile ini)
    {
        string text = (ini.Text("UI", "hotkey") ?? "").ToLowerInvariant();
        string key = text[(text.LastIndexOf('+') + 1)..].Trim();
        if (key.Length != 1 || !char.IsAsciiLetterOrDigit(key[0])) return [];
        var held = (text.Contains("alt") ? KeyModifiers.Alt : 0) | (text.Contains("shift") ? KeyModifiers.Shift : 0);
        if (!Binding.TryParse(char.IsAsciiDigit(key[0]) ? "D" + key : key.ToUpperInvariant(), out var binding)) return [];
        return [held == KeyModifiers.None ? binding : binding.With(held)];
    }
}
