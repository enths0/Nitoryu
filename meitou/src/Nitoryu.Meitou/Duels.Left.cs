using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>Two things beside the pair: a fight with one weapon in the left hand and the dummy that trains Dual Wielding.</summary>
internal sealed partial class Duels
{
    // The game puts the weapon away for good when the right arm is out. Judged with the stance, before anybody acts.
    void GoLeft(World world, Duelist d, CharacterCold cold, Fighter fighter)
    {
        bool before = d.FightsLeft;
        (d.LeftHanded, d.FightsLeft) = (false, false);
        var medical = cold.Medical!;
        if (!_rules.Left.On || d.Dual || medical.ArmWorks(left: false) || !medical.ArmWorks(left: true) || cold.IsPlayer && d.Off) { }
        // The whole body is mirrored for it: a race kept out of the mirror does not fight this way.
        else if (_data.Db.Find(cold.Race!.StringId)?.GetInt("nitoryu rig") is not (1 or 2) && (Left(fighter.BackWeapon) ?? Left(fighter.HipWeapon)) is not null)
        {
            d.LeftSkill = (Tested(cold) ?? Level(world, d.Id, cold)) * _rules.Stance.LoadFactor(fighter.EncumbranceFactor) * _rules.Stance.ArmourFactor(d.ArmourCut);
            d.LeftHanded = _rules.Left.Enough(d.LeftSkill);
            if (d.LeftHanded && d.Drawn && Left(fighter.Weapon) is { } blade) (d.FightsLeft, d.LeftBlade) = (true, blade);
        }
        if (before != d.FightsLeft && Traces.On) Traces.Write(world, () => "left " + Describe(d.Id));
    }

    Blade? Left(WeaponInstance? weapon) =>
        weapon is not null && _rules.Weapons.TryGetValue(weapon.Data.StringId, out var traits) && Pair.OneHanded(traits.Facts) ? new(weapon, traits) : null;

    /// <summary>
    /// The arms of a left-hander, in place of the game's <c>FollowArms</c>: the left one counts as the right one, so the usual weapon stays in hand.
    /// False: it is not one, the game goes on. Runs for its own fighter in the parallel phase.
    /// </summary>
    internal bool KeepsWeapon(World world, int slot, CharacterCold cold, ref CombatSlot s)
    {
        if (At(slot) is not { LeftHanded: true } || cold.Medical!.ArmWorks(left: false) || !cold.Medical.ArmWorks(left: true)) return false;
        bool kept = cold.InCombat ? s.AttackTech >= 0 || s.ReactTech >= 0 : cold.DrawnWeapon != Meitou.Data.Gameplay.WeaponKinds.None && cold.Bashing is null;
        bool indoors = kept ? cold.Fighter!.FightsIndoors : cold.InCombat && !s.Ranged && CombatSystem.CloseQuarters(world, slot);
        if (cold.Fighter!.SetHands(right: true, left: false, indoors) && !s.Ranged && (cold.InCombat || cold.DrawnWeapon != Meitou.Data.Gameplay.WeaponKinds.None))
            cold.DrawnWeapon = CombatSystem.MeleeDrawn(cold.Fighter);
        return true;
    }

    // --- the pair dummy ---

    // The game counts what a dummy teaches, with its own amount and limit; at a pair dummy that goes to Dual Wielding. Asked while the user trains,
    // so it is only noted here.
    ExperienceGain Drill(World world, in ExperienceGain gain)
    {
        if (gain.Skill == _rules.Skill.Stat || !O.On(SettingId.DummyOn) || Of(gain.Character) is not { } d) return gain;
        if (world.Characters.Cold(gain.Character.Slot)?.OperateSite is not { } site
            || (world.Buildings.Find(site)?.Record ?? world.Fixtures.Find(site)?.RecordId) is not { } record
            || _data.Db.Find(record)?.GetBool("nitoryu pair dummy") != true) return gain;
        if (CarriesPair(d)) (d.Drilled, d.DrillCap) = (d.Drilled + gain.Amount, gain.Cap);
        return gain with { Amount = 0 };
    }

    void Drill(World world, Duelist d, CharacterCold cold)
    {
        float level = Level(world, d.Id, cold), next = CharacterStats.CoreGain(level, d.Drilled, d.DrillCap);
        d.Drilled = 0;
        if (!(next > level) || !float.IsFinite(next)) return;
        Keep(world, d.Id, cold.Stats!, next);
        if ((int)next != (int)level && Traces.On) Traces.Write(world, () => FormattableString.Invariant($"drill {d.Id.Slot} {level:0.00} {next:0.00} of {d.DrillCap}"));
    }

    // Two weapons the rules let into a pair, drawn or not.
    bool CarriesPair(Duelist d)
    {
        if (!d.Paired || d.Read is not { BackWeapon: { } first } fighter || (d.BackSecond ?? fighter.HipWeapon) is not { } second) return false;
        return _rules.Weapons.TryGetValue(first.Data.StringId, out var a) && _rules.Weapons.TryGetValue(second.Data.StringId, out var b)
            && MayPair(d, true, new(first, a), new(second, b), out _).Allowed;
    }
}
