# Nitoryu for C# code mods

*For a data-only mod nothing here is needed: weapons, NPCs, moves and settings are set in FCS (`FCS.md` of the item).*

This is the MeitouClient side of Nitoryu's plugin API. It does what the C++ header does for RE_Kenshi plugins, in C#. A C++ add-on needs a C# version of itself: Meitou loads no RE_Kenshi DLL.

`examples/NitoryuAddonSample` uses everything below in one file.

## Getting it

In your `meitou.json`:

```json
"dependencies": [ { "id": "enths0.nitoryu", "version": ">=1.0.0 <2.0.0", "optional": true } ]
```

- Reference `Nitoryu.Api.dll` from the item's folder with `Private="false"`. Never ship a copy.
- Your mod must stand **under** Nitoryu in the mod list, the client refuses it otherwise and says so.
- Keep the dependency `optional`: while another author's port of Nitoryu is enabled, ours does not start.

```csharp
if (context.HasDependency("enths0.nitoryu")) Join(context);

[MethodImpl(MethodImplOptions.NoInlining)]   // the types of an absent mod may not be looked up
static void Join(ModContext context)
{
    var nitoryu = context.Dependency<INitoryu>("enths0.nitoryu")!;
    nitoryu.Subscribe(context.Name, (world, e) => context.Log($"{e.Kind} {e.Character}"));
}
```

## What it gives

| You want to | Member |
|---|---|
| Know whether a character fights with two weapons, its rank, Path, Dual Wielding, the two weapons | `Info(world, id)` |
| Read a setting as it is in force | `Setting("nitoryu weapon categories")` |
| Hear when the stance goes on or off, a rank or the skill changes, the second blade hits or parries, a special starts, a character is gone | `Subscribe` |
| Let in or refuse a pair, with your own weight, speed and damage numbers | `AddPairRule` |
| Say which moves a pair may use | `AddMoveFilter` |

The order of decisions is the original's. A pair: the weapon's own record refuses, then the first rule that refuses, then the first rule that allows, then Nitoryu's own rule. A two-handed weapon pairs only by `AllowTwoHanded`. What still holds after that: a mesh for the left hand, both arms, the race, the player's button, an NPC's minimums. A move: the first filter that refuses, then one that allows, then the record's `nitoryu move weapons`.

## Rules

- **Simulation only.** `Info` and your callbacks belong to the simulation. In interface code keep what the events told you.
- **Pure rules.** A pair rule and a move filter only look at the question and answer. A filter is called on several threads at once. The same question must get the same answer, or a fight no longer repeats from its save.
- **Events come one tick later**, in one order, on one thread. There a mod may change the world through the client's own API.
- **An exception** in your callback is logged with your mod's name and that callback is not called again until the game restarts.
- The player can turn all of it off: `[Compat] addons=0`, FCS `nitoryu addons`.
- "Only Nitoryu strikes" (on by default) picks its strike without asking a move filter, as 1.3.1 does.
- Numbers of a pair rule are factors, 0.1 to 10; anything else counts as 1.

