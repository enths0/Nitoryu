using HarmonyLib;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace Nitoryu.Port.Patches;

/// <summary>
/// The client's own methods the port calls and a release since 0.46.2 changed: one DLL serves them all.
/// </summary>
internal static class Client
{
    delegate void Gain46(CombatSystem combat, World world, int a, int d, CharacterCold attacker, CharacterCold defender, XpEvent his, XpEvent? hers, float damage);
    delegate void Gain49(CombatSystem combat, World world, int a, int d, CharacterCold attacker, CharacterCold defender, XpEvent his, XpEvent? hers, float damage, float scale);
    delegate float Factor(Sparring sparring, World world, int a, int d);
    delegate void Punch46(CombatSystem combat, World world, int a, CharacterCold attacker, CharacterCold defender, CombatTechnique tech, int blow, int material);
    delegate void Punch49(CombatSystem combat, World world, int a, CharacterCold attacker, CharacterCold defender, CombatTechnique tech, int blow, int material, float xpScale);

    static Gain46? _gain46;
    static Gain49? _gain49;
    static Factor? _factor;
    static Punch46? _punch46;
    static Punch49? _punch49;

    /// <summary>Finds them all at the start, so that a fight never meets a missing one.</summary>
    internal static void Bind()
    {
        const string Punch = "Punch";
        Type[] punch = [typeof(World), typeof(int), typeof(CharacterCold), typeof(CharacterCold), typeof(CombatTechnique), typeof(int), typeof(int)];
        if (AccessTools.DeclaredMethod(typeof(CombatSystem), Punch, punch) is { } oldPunch) _punch46 = oldPunch.CreateDelegate<Punch46>();
        else if (AccessTools.DeclaredMethod(typeof(CombatSystem), Punch, [.. punch, typeof(float)]) is { } newPunch) _punch49 = newPunch.CreateDelegate<Punch49>();
        else throw new InvalidOperationException($"{nameof(CombatSystem)}.{Punch} is not the method this version was made for");

        const string Gain = "GainCombatXp";
        Type[] blow = [typeof(World), typeof(int), typeof(int), typeof(CharacterCold), typeof(CharacterCold), typeof(XpEvent), typeof(XpEvent?), typeof(float)];
        if (AccessTools.DeclaredMethod(typeof(CombatSystem), Gain, blow) is { } old)
        {
            _gain46 = old.CreateDelegate<Gain46>();
            return;
        }
        // 0.49: a share for sparring players.
        if (AccessTools.DeclaredMethod(typeof(CombatSystem), Gain, [.. blow, typeof(float)]) is not { } now
            || AccessTools.DeclaredMethod(typeof(Sparring), "XpFactor", [typeof(World), typeof(int), typeof(int)]) is not { } factor)
            throw new InvalidOperationException($"{nameof(CombatSystem)}.{Gain} is not the method this version was made for");
        (_gain49, _factor) = (now.CreateDelegate<Gain49>(), factor.CreateDelegate<Factor>());
    }

    internal static float XpScale(World world, int a, int d) => _factor is null ? 1 : _factor(world.Players.Sparring, world, a, d);

    /// <summary>The experience of a blocked blow, for both sides.</summary>
    internal static void BlockXp(CombatSystem combat, World world, int a, int d, float xpScale)
    {
        var (attacker, defender) = (world.Characters.Cold(a)!, world.Characters.Cold(d)!);
        if (_gain49 is { } gain) gain(combat, world, a, d, attacker, defender, XpEvent.GlancingHit, XpEvent.Defended, 0, xpScale);
        else _gain46!(combat, world, a, d, attacker, defender, XpEvent.GlancingHit, XpEvent.Defended, 0);
    }

    /// <summary>An unarmed attacker's own fist, hurt by a block.</summary>
    internal static void Punch(CombatSystem combat, World world, int a, CharacterCold attacker, CharacterCold defender, CombatTechnique tech, int blow,
        int material, float xpScale)
    {
        if (_punch49 is { } punch) punch(combat, world, a, attacker, defender, tech, blow, material, xpScale);
        else _punch46!(combat, world, a, attacker, defender, tech, blow, material);
    }
}
