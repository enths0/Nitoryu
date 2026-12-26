using Meitou.Modding;
using Meitou.Simulation;

namespace Nitoryu.Port;

internal enum StanceSwitch : byte { Dual, AnyWeapon }

/// <summary>
/// Turns a switch of some characters. It works while the game is paused. A server's player sends it too: <see cref="Net"/>.
/// </summary>
internal sealed record StanceCommand(CharacterId[] Characters, StanceSwitch Switch, bool On) : SimCommand, IPausedCommand
{
    internal static string Run(ConsoleCommandContext context)
    {
        (StanceSwitch, bool)? wanted = context.Arguments.FirstOrDefault() switch
        {
            "on" => (StanceSwitch.Dual, true), "off" => (StanceSwitch.Dual, false),
            "any" => (StanceSwitch.AnyWeapon, true), "types" => (StanceSwitch.AnyWeapon, false), _ => null,
        };
        if (wanted is not var (which, on)) return "nitoryu-stance on|off|any|types";
        if (context.Selected.Count == 0) return "Nobody is selected";
        context.Enqueue(new StanceCommand([.. context.Selected], which, on) { Tick = context.Tick });
        return $"{which} {(on ? "on" : "off")}: {context.Selected.Count}";
    }
}
