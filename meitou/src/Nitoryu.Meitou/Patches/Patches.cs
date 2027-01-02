using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Combat;
using Meitou.Data.Ui;
using Meitou.Game;
using Meitou.Game.Host;
using Meitou.Game.Host.WorldSync;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace Nitoryu.Port.Patches;

/// <summary>
/// The only place that changes the game's own code: what no hook of the client can do (nitoryu/docs/MEITOU_UPGRADES.md has an entry for each).
/// A missing or changed method the stance cannot do without stops the start, so the player gets a plain fight and a message. One that serves a
/// single mechanic turns only that mechanic off.
/// </summary>
internal static class Patches
{
    static readonly ConditionalWeakTable<World, Duels> Worlds = [];

    /// <summary>For tests: the name of a method to take for a changed one, or "blow" for an error in the middle of a fight.</summary>
    internal static readonly string? Break = Environment.GetEnvironmentVariable("NITORYU_BREAK");

    // The JIT can build a small method into its caller, and a patch of it is then never asked: what ran at least once is shown by nitoryu-status.
    static readonly SortedDictionary<string, bool> Ran = [];

    internal static string Report
    {
        get
        {
            lock (Ran) return string.Join(", ", Ran.Select(p => $"{p.Key} {(p.Value ? "ran" : "not yet")}"));
        }
    }

    internal static Duels? Of(World world)
    {
        if (Duels.Stopped) return null;
        if (!Worlds.TryGetValue(world, out var duels))
        {
            if (world.Systems.OfType<Duels>().FirstOrDefault() is not { } found) return null;
            duels = Worlds.GetValue(world, _ => found);
        }
        // A system the client switched off after an error is not run any more, and its hooks must go quiet with it.
        return duels.Runs(world) ? duels : null;
    }

    internal static void Saw(ref bool seen, string name)
    {
        if (seen) return;
        lock (Ran) Ran[name] = seen = true;
    }

    /// <summary>An error of ours never reaches the game's fight: the port steps out.</summary>
    internal static void Failed(string where, Exception error) => Duels.Stop($"{where}: {error}");

    internal static void Apply(Harmony harmony, Action<string> log, Action pose)
    {
        Client.Bind();
        var ref_ = typeof(CombatSlot).MakeByRefType();
        // 0.49 split the ask from the swing: a fighter may win it out of reach and walk in, and one that circles picks an attack to see how near to ask.
        if (Has(typeof(CombatSystem), "CirclesIn"))
        {
            Patch(harmony, typeof(StartAttack), typeof(CombatSystem), "StartAttack", typeof(void), typeof(World), typeof(int), ref_, typeof(CharacterCold),
                typeof(ulong), typeof(int), typeof(float), typeof(EffectBuffer), typeof(bool), typeof(float));
            Patch(harmony, typeof(CirclesIn), typeof(CombatSystem), "CirclesIn", typeof(bool), typeof(World), typeof(int), ref_, typeof(CharacterCold),
                typeof(ulong), typeof(int), typeof(EffectBuffer));
        }
        else
            Patch(harmony, typeof(StartAttack), typeof(CombatSystem), "StartAttack", typeof(void), typeof(World), typeof(int), ref_, typeof(CharacterCold),
                typeof(ulong), typeof(int), typeof(float), typeof(EffectBuffer));
        Patch(harmony, typeof(ChooseAttack), typeof(TechniqueChooser), "ChooseAttack", typeof(int), typeof(IReadOnlyList<CombatTechnique>),
            typeof(AttackQuery).MakeByRefType(), typeof(float), typeof(float).MakeByRefType());
        Patch(harmony, typeof(ApplyBlow), typeof(CombatSystem), "ApplyBlow", typeof(void), typeof(World), typeof(Effect).MakeByRefType());
        Part("Pressure and Tempo", () =>
        {
            Patch(harmony, typeof(AttackRating), typeof(CombatSystem), "AttackRating", typeof(float), typeof(World), typeof(int), typeof(CharacterCold), typeof(Fighter));
            Patch(harmony, typeof(HasInitiative), typeof(CombatSystem), "HasInitiative", typeof(bool), typeof(World), typeof(int), ref_, typeof(int),
                typeof(CharacterCold), typeof(CharacterCold), typeof(int), typeof(EffectBuffer));
        });
        Part("Scissor", () => Patch(harmony, typeof(Rolled), typeof(MedicalState), "Rolled", typeof(int), typeof(MedicalContext).MakeByRefType(), typeof(bool), typeof(bool)));
        Part("Left-hand fighting", () => Patch(harmony, typeof(FollowArms), typeof(CombatSystem), "FollowArms", typeof(void), typeof(World), typeof(int), typeof(CharacterCold), ref_));
        // One without the other would leave a blade in the air, or move an empty hand.
        Part("the second blade in the hand", () =>
        {
            Patch(harmony, typeof(Derive), typeof(PoseScratch), "Derive", typeof(void), typeof(BodyShapeData), typeof(BonePose), typeof((float, float)));
            // 0.47 dresses the player's people for Christmas after the hats, so the last word is the feed's; and it lists a crowd on several threads.
            if (Has(typeof(CharacterFeed), "WorldLook"))
            {
                Patch(harmony, typeof(WorldLook), typeof(CharacterFeed), "WorldLook", typeof(CharacterAppearance), typeof(CharacterSnapshot),
                    typeof(CharacterAppearance).MakeByRefType());
                if (typeof(CharacterFeed).GetNestedType("Fill", Any) is { } fill)
                    Patch(harmony, typeof(Alone), typeof(CharacterFeed), "Alone", typeof(bool), fill.MakeByRefType(), typeof(CharacterSnapshot));
            }
            else
                Patch(harmony, typeof(WorldLook), typeof(HiddenHatLooks), "WorldLook", typeof(CharacterAppearance), typeof(CharacterSnapshot),
                    typeof(CharacterAppearance).MakeByRefType());
            pose();
        });
        Part("the buttons in a window another mod lays out", () =>
            Patch(harmony, typeof(AddFaithfulContent), typeof(ScreenRouter), "AddFaithfulContent", typeof(void), typeof(string), typeof(List<UiControl>)));
        log($"{Ran.Count} patches");

        void Part(string mechanic, Action patch)
        {
            try { patch(); }
            catch (InvalidOperationException error) { log($"{mechanic} is off: {error.Message}"); }
        }
    }

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static bool Has(Type type, string name) => type.GetMember(name, MemberTypes.Method, Any).Length > 0;

    static void Patch(Harmony harmony, Type patch, Type type, string name, Type returns, params Type[] parameters)
    {
        var target = type.GetMethod(name, Any, parameters);
        if (target is null || target.ReturnType != returns || Break == name)
            throw new InvalidOperationException($"{type.Name}.{name} is not the method this version was made for");
        HarmonyMethod? Part(string part) => patch.GetMethod(part, BindingFlags.Static | BindingFlags.NonPublic) is { } method ? new(method) : null;
        harmony.Patch(target, Part("Prefix"), Part("Postfix"), finalizer: Part("Finalizer"));
        lock (Ran) Ran[name] = false;
    }
}

/// <summary>Who is choosing: <c>AttackQuery</c> does not say.</summary>
internal static class StartAttack
{
    static bool _ran;

    static void Prefix(World world, int i, in CombatSlot s)
    {
        try
        {
            if (Patches.Of(world) is not { } duels) return;
            Patches.Saw(ref _ran, nameof(StartAttack));
            duels.Asking(world, i, s);
        }
        catch (Exception error) { Patches.Failed(nameof(StartAttack), error); }
    }

    static void Postfix(in CombatSlot s)
    {
        try { Duels.Asked(s); }
        catch (Exception error) { Patches.Failed(nameof(StartAttack), error); }
    }
}

/// <summary>The same for a fighter that circles (0.49): it asks from the reach of the attack picked here, and picks again before it swings.</summary>
internal static class CirclesIn
{
    static bool _ran;

    static void Prefix(World world, int i, in CombatSlot s)
    {
        try
        {
            if (Patches.Of(world) is not { } duels) return;
            Patches.Saw(ref _ran, nameof(CirclesIn));
            duels.Asking(world, i, s);
        }
        catch (Exception error) { Patches.Failed(nameof(CirclesIn), error); }
    }

    static void Postfix(in CombatSlot s)
    {
        try { Duels.Asked(s); }
        catch (Exception error) { Patches.Failed(nameof(CirclesIn), error); }
    }
}

/// <summary>Our attack in place of the game's: no filter of a chosen attack exists.</summary>
internal static class ChooseAttack
{
    static bool _ran;

    static void Prefix(ref AttackQuery q)
    {
        try { Duels.Hands(ref q); }
        catch (Exception error) { Patches.Failed(nameof(ChooseAttack), error); }
    }

    static void Postfix(IReadOnlyList<CombatTechnique> all, in AttackQuery q, ref float maxReach, ref int __result)
    {
        var (pick, reach) = (__result, maxReach);
        try
        {
            if (!Duels.Choose(all, q, ref pick, ref reach)) return;
            Patches.Saw(ref _ran, nameof(ChooseAttack));
            (__result, maxReach) = (pick, reach);
        }
        catch (Exception error) { Patches.Failed(nameof(ChooseAttack), error); }
    }
}

/// <summary>Pressure and Tempo decide who strikes first and nothing else.</summary>
internal static class HasInitiative
{
    static bool _ran;

    static void Prefix(World world, int i, int t)
    {
        try
        {
            if (Patches.Of(world) is not { } duels) return;
            Patches.Saw(ref _ran, nameof(HasInitiative));
            duels.Contest(world, i, t);
        }
        catch (Exception error) { Patches.Failed(nameof(HasInitiative), error); }
    }

    static void Finalizer() => Duels.EndContest();
}

/// <summary>The rating the contest reads; outside of it nothing changes.</summary>
internal static class AttackRating
{
    static bool _ran;

    static void Postfix(int slot, ref float __result)
    {
        if (Duels.LeadOf(slot) is not { } lead) return;
        Patches.Saw(ref _ran, nameof(AttackRating));
        __result += lead;
    }
}

/// <summary>The second blade's own target, its extra blow, and a parry that counts as a block.</summary>
internal static class ApplyBlow
{
    static bool _ran;

    static bool Prefix(World world, in Effect e, out (Duels? Previous, Duels? Duels, Duels.BlowNote? Blow) __state)
    {
        var previous = Duels._current;
        __state = (previous, null, null);
        try
        {
            if (Patches.Of(world) is not { } duels) return true;
            Patches.Saw(ref _ran, nameof(ApplyBlow));
            Duels._current = duels;
            if (Patches.Break == "blow" && world.Tick > 200) throw new InvalidOperationException("a test");
            var blow = duels.Arrive(world, e, out bool away);
            __state = (previous, duels, blow);
            if (away) Duels._current = previous;
            return !away;
        }
        catch (Exception error)
        {
            Duels._current = previous;
            Patches.Failed(nameof(ApplyBlow), error);
            return true;
        }
    }

    static void Postfix(World world, in Effect e, (Duels? Previous, Duels? Duels, Duels.BlowNote? Blow) __state)
    {
        try
        {
            if (__state is { Duels: { } duels, Blow: { } blow }) duels.Done(world, e, blow);
        }
        catch (Exception error) { Patches.Failed(nameof(ApplyBlow), error); }
        finally
        {
            Duels._current = __state.Previous;
        }
    }
}

/// <summary>Scissor: the second blade follows the first to the part it hit.</summary>
internal static class Rolled
{
    static bool _ran;

    static void Postfix(MedicalState __instance, bool lowStrike, bool directionSix, ref int __result)
    {
        if (Duels.ForcedPart(__instance, lowStrike, directionSix) is not (>= 0 and var part)) return;
        Patches.Saw(ref _ran, nameof(Rolled));
        __result = part;
    }
}

/// <summary>A fighter with a broken right arm goes on with the left one: the game would put the weapon away.</summary>
internal static class FollowArms
{
    static bool _ran;

    static bool Prefix(World world, int i, CharacterCold cold, ref CombatSlot s)
    {
        try
        {
            if (Patches.Of(world) is not { } duels) return true;
            Patches.Saw(ref _ran, nameof(FollowArms));
            return !duels.KeepsWeapon(world, i, cold, ref s);
        }
        catch (Exception error)
        {
            Patches.Failed(nameof(FollowArms), error);
            return true;
        }
    }
}

/// <summary>The second blade in the left hand: a look can be given no part by a mod.</summary>
internal static class WorldLook
{
    static bool _ran;
    static readonly AccessTools.FieldRef<HiddenHatLooks, GameHost> OfHats = AccessTools.FieldRefAccess<HiddenHatLooks, GameHost>("<host>P");
    internal static readonly AccessTools.FieldRef<CharacterFeed, GameHost> OfFeed = AccessTools.FieldRefAccess<CharacterFeed, GameHost>("<host>P");

    static void Postfix(object __instance, CharacterSnapshot c, ref CharacterAppearance? __1, ref CharacterAppearance __result)
    {
        if (!BladePose.Works) return;
        try
        {
            var look = SecondBlade.Add(__instance is CharacterFeed feed ? OfFeed(feed) : OfHats((HiddenHatLooks)__instance), c, __result, ref __1);
            if (!ReferenceEquals(look, __result)) Patches.Saw(ref _ran, nameof(WorldLook));
            __result = look;
        }
        catch (Exception error) { BladePose.Failed(error); }
    }
}

/// <summary>From 256 characters on the client lists them on several threads, but none whose look is made on the way: ours are such.</summary>
internal static class Alone
{
    static bool _ran;

    static void Postfix(CharacterFeed __instance, CharacterSnapshot c, ref bool __result)
    {
        Patches.Saw(ref _ran, nameof(Alone));
        if (!__result || !BladePose.Works) return;
        try { __result = !SecondBlade.Makes(WorldLook.OfFeed(__instance), c); }
        catch (Exception error) { BladePose.Failed(error); }
    }
}

/// <summary>The blended pose before it becomes the places of the bones: the public modifier comes too early and has no animations.</summary>
internal static class Derive
{
    static bool _ran;

    static void Prefix(PoseScratch __instance, BodyShapeData? shape, BonePose? overrides)
    {
        try
        {
            if (BladePose.Edit(__instance, shape, overrides)) Patches.Saw(ref _ran, nameof(Derive));
        }
        catch (Exception error) { BladePose.Failed(error); }
    }
}

/// <summary>The buttons go after a slot that another mod moved once the window was finished.</summary>
internal static class AddFaithfulContent
{
    static bool _ran;

    internal static Buttons? Buttons;

    [HarmonyAfter("nue.unified"), HarmonyPriority(Priority.Last)]
    static void Postfix(string id, List<UiControl> controls)
    {
        try
        {
            Patches.Saw(ref _ran, nameof(AddFaithfulContent));
            Buttons?.Follow(id, controls);
        }
        catch (Exception error)
        {
            Buttons = null;   // the fight has no part in it
            Duels.Say($"{nameof(AddFaithfulContent)}: {error}");
        }
    }
}
