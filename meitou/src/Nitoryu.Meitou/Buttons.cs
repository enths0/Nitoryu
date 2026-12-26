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
            var ini = rules.Options.Ini;
            int size = (int)(ini.Number("UI", "button_size") ?? 22);
            if (size is < 12 or > 64) size = 22;
            var root = new UiNode("nitoryu-buttons") { Pickable = false };
            void Add(string id, StanceSwitch which, int place, string picture, string tip)
            {
                string who = $"{which} {c.Id.Slot} {c.Id.Generation}";
                _presses[who] = () => context.Enqueue(new StanceCommand([c.Id], which, which == StanceSwitch.Dual ? !sheet.On : !sheet.Any) { Tick = context.Tick });
                string text = ini.On("UI", "button_tips") ? look.Texts[tip].Replace("\\n", "\n") : "";
                var button = new UiNode(id, UiNodeKind.Button)
                {
                    Placement = new(size, size, Right: place * (size + 2)), Style = style, Action = press, Argument = who, Tooltip = text,
                };
                button.Children.Add(new UiNode(id + "-icon", UiNodeKind.Image) { Placement = new(size - 4, size - 4, 2, 2), Image = look.Picture(picture), Tooltip = text });
                root.Children.Add(button);
            }
            if (ini.On("UI", "toggle_button") && (sheet.Paired || !sheet.On)) Add("nitoryu-dual", StanceSwitch.Dual, 0, sheet.On ? "two_blades" : "one_blade", "tip.stance_button");
            if (ini.On("UI", "any_weapon_button") && (sheet.Any || sheet.NeedsAny))
                Add("nitoryu-any", StanceSwitch.AnyWeapon, 1, sheet.Any ? "any_weapon" : "any_weapon_off", "tip.any_weapon_button");
            return root.Children.Count > 0 ? root : null;
        });
    }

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
