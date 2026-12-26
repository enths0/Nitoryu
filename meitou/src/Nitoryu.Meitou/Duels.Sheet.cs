using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Nitoryu.Core;

namespace Nitoryu.Port;

/// <summary>What the inventory and the stats window show of one of the player's characters. Never changed after it was made.</summary>
/// <param name="Paired">The two weapons it carries may fight as a pair. <paramref name="NeedsAny"/>: only with the any-weapon switch on.</param>
/// <param name="Stance">What it would fight with now, weapons drawn or not: its Path, ranks, effective Dual Wielding and speed.</param>
/// <param name="Mixed">The second weapon's defence bonus counts in full.</param>
internal sealed record Sheet(bool Paired, bool NeedsAny, bool On, bool Any, float Level, Stance Stance, float Overload, float LoadFactor, float ArmourFactor,
    PairShape Shape, bool Mixed);

internal sealed partial class Duels
{
    Sheet Read(World world, int slot, Duelist d, CharacterCold cold, Fighter fighter)
    {
        var stats = cold.Stats!;
        WeaponInstance? first = fighter.BackWeapon, second = d.BackSecond ?? fighter.HipWeapon;
        PairVerdict verdict = default;
        var shape = PairShape.Plain;
        bool mixed = false, paired = false;
        float skill = 0;
        if (first is not null && second is not null && _rules.Weapons.TryGetValue(first.Data.StringId, out var a) && _rules.Weapons.TryGetValue(second.Data.StringId, out var b))
        {
            verdict = MayPair(d, true, new(first, a), new(second, b), out _);
            paired = verdict.Allowed;
            if (paired)
            {
                skill = Math.Min(stats[first.Skill], stats[second.Skill]);
                shape = Blades.Shape(O, a.Length, b.Length);
                var off = fighter.Weapon == second ? first : second;
                mixed = O.On(SettingId.PairOn) && off.Stats.DefenceMod > 0 && a.Facts.Category != b.Facts.Category
                    && O.F(SettingId.PairMixedDefence) > O.F(SettingId.OffWeaponBonusShare);
            }
        }
        if (!paired)
            foreach (int type in SeedTypes)
                if (_rules.Stance.Allows(type)) skill = Math.Max(skill, stats[WeaponInstance.SkillOf(type)]);
        string? faction = _data.FactionId(cold.Faction);
        float level = Level(world, d.Id, cold), load = _rules.Stance.LoadFactor(fighter.EncumbranceFactor), armour = _rules.Stance.ArmourFactor(d.ArmourCut);
        var stance = _rules.Stance.Judge(new StanceFacts(true, false, skill, skill, CombatSystem.Eff(cold, StatsEnumerated.Dexterity),
            CombatSystem.Eff(cold, StatsEnumerated.Strength), CombatSystem.AttackRating(world, slot, cold, fighter) - d.AttackShift * stats.Scale,
            CombatSystem.DefenceRating(world, slot, cold, fighter, guard: false) - d.DefenceShift, 0, 0, Tested(cold) ?? level, load, armour,
            _rules.Authored.Path(cold.RecordId, faction)));
        return new(paired, first is not null && second is not null && verdict.NeedsButton, !d.Off, d.AnyWeapon, level, stance,
            Mastery.Overload(fighter.EncumbranceFactor), load, armour, shape, mixed);
    }
}
