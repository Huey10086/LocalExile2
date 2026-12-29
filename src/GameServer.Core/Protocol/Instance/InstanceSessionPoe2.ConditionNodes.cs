using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Nodes whose effect hangs on what a hit, a kill or a skill meets (Agents/docs/poe2-gem-mechanics.md, "Nodes with a condition"). Where the
/// client has a calculator it is named; the others are their texts, which carry the numbers.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Rhythm of Ice, Specialty Sapper: how often a freeze or an electrocution can be consumed ----

    private readonly Dictionary<int, int> _spareElectrocutions = [];

    private bool _hazardHit;    // the hit whose ailments are being worked out is a hazard's

    // "{0}% Surpassing chance per monster Power for Freeze you inflict to be Consumable +1 time", "Freeze you inflict with Hazards can be
    // Consumed an additional time": settled as the enemy freezes.
    private int SpareFreezes(int i)
    {
        if (!Poe2PassiveStats.Enabled || _hitBy is not null) return 0;
        int chance = (int)(BagStat("surpassing_chance_%_per_monster_power_for_freeze_consumptions_+") * PowerOf(i));
        return chance / 100 + (Roll(chance % 100) ? 1 : 0)
            + (_hazardHit && BagStat("freeze_applied_by_hazards_can_be_consumed_an_additional_time") != 0 ? 1 : 0);
    }

    private void NoteElectrocution(int i)
    {
        if (_hitBy is null && _hazardHit && BagStat("electrocute_applied_by_hazards_can_be_consumed_an_additional_time") != 0) _spareElectrocutions[i] = 1;
        else _spareElectrocutions.Remove(i);
    }

    // ---- One with the Storm ----

    // skill_counts_as_consuming_x_additional_power_charges_when_consuming (0x1427a0450): a quarterstaff skill's. What consumes charges adds it to
    // a number that is not 0, before that is doubled (0x1420db7a5).
    private int ChargesCountedMore(ChargeTypePoe2 type, uint skillId) => type == ChargeTypePoe2.Power
        && BagStat("quarterstaff_skills_that_consume_power_charges_count_as_consuming_x_additional_power_charges") is > 0 and var more
        && GemOf(skillId)?.Gem.Weapons?.Contains(16) == true ? more : 0;

    // ---- Sniper ----

    // "Arrows gain Critical Damage Bonus as they travel farther, up to {0}% increased Critical Damage Bonus after 7 metres". Inferred: evenly from
    // the release on, as this text names no first 3.5 metres, unlike the others of its kind.
    private int ArrowFlownCritical() => Poe2PassiveStats.Enabled && _hitBy is null && _hitFlown is double flown && MainHandBase?.ClassName == "Bow"
        ? (int)(BagStat("arrow_critical_strike_damage_+%_max_as_distance_travelled_increases") * Math.Clamp(flown / AreaCells(10) / 7, 0, 1)) : 0;

    // ---- Coursing Energy ----

    private bool ElectrocutesOnShockedGround(int i, double now) => _hitBy is null && BagStat("all_lightning_damage_to_enemies_on_shocked_ground_can_electrocute") != 0
        && MonsterCell(i, now) is var at && _grounds.Any(g => g.Spec.Type == "ShockedGround" && now < g.Ends && Covers(g, (at.X, at.Y), now));

    // ---- Fragments ----

    private double _fragmentsAt = double.NegativeInfinity;

    // "Fragment Skills fire {0} additional Projectiles if no Fragments have been triggered Recently" (0x1427a2d59, for a skill_is_fragment_skill).
    private int FragmentsFired(Poe2Gems.Gem gem, int count, double now)
    {
        if (!gem.Is("Fragment")) return count;
        bool none = now - _fragmentsAt >= RecentSeconds;
        _fragmentsAt = now;
        return none && count > 0 ? count + BagStat("fragment_skill_fires_X_additional_projectiles_if_no_fragments_triggered_recently") : count;
    }

    // "Fragment Skills have {0}% increased Area of Effect per second of Detonation Time": whole seconds (0x14274afc4), in the sum of the
    // area's increases. The factor on a radius that has the others.
    private double FragmentWider(Poe2Gems.Gem gem, SkillModifiers m, double wait) => gem.Is("Fragment")
        && BagStat("fragment_skill_area_of_effect_+%_per_second_of_detonation_time") * (int)(wait + 1e-9) is not 0 and var increase
            ? m.RadiusMultiplierWith(1, increase) / m.RadiusMultiplierWith(1) : 1;

    // "Fragments have a {0}% chance to Detonate a second time": the client asks it of Ice Fragments (0x14282b5f0), as the text of the node's
    // other lines does. Inferred: each has its own roll, and the second comes as long after the first as a grenade's.
    private List<(int X, int Y)> DetonateAgain(Poe2Gems.Gem gem, IEnumerable<(int X, int Y)> cells) =>
        gem.Is("IceFragment") && BagStat("ice_fragment_%_chance_to_explode_twice") is > 0 and var chance ? [.. cells.Where(_ => Roll(chance))] : [];

    // ---- Melting Flames ----

    private readonly Dictionary<int, double> _ignitedFor = [];

    // For how long the monsters were ignited by the player, from what the ignites dealt since the last tick.
    private void CountIgnited(IEnumerable<(SpellDot Dot, double Seconds)> dealt)
    {
        foreach (var g in dealt.Where(d => d.Dot.Key is "ignite" or ChaosIgnite).GroupBy(d => d.Dot.Monster))
            _ignitedFor[g.Key] = _ignitedFor.GetValueOrDefault(g.Key) + g.GroupBy(d => d.Dot.Key).Max(k => k.Sum(d => d.Seconds));     // the weaker ones of a kind count none meanwhile
    }

    // "Enemies Ignited by you permanently take {0}% increased Fire Damage for each second they have ever been Ignited by you, up to a
    // maximum of 10%". Inferred: whole seconds.
    private int PermanentFire(int i, Poe2DamageType type) => type == Poe2DamageType.Fire && BagStat("permanent_fire_damage_+%_per_second_of_ignite_up_to_10%") is > 0 and var each
        ? Math.Min(10, each * (int)(_ignitedFor.GetValueOrDefault(i) + 1e-6)) : 0;

    // ---- Coagulation ----

    // "{0}% more Area of Effect of Ground Surfaces you create": what lies in the client's table of ground effects.
    private GroundSpecPoe2 WiderGround(GroundSpecPoe2 spec) => !spec.Hostile && spec.Covers is null && GroundEffectTable.Type(spec.Type) is not null
        && BagStat("ground_surface_area_of_effect_+%_final") is not 0 and var more ? spec with { RadiusCells = spec.RadiusCells * (float)Math.Sqrt(Math.Max(0, 1 + more / 100.0)) } : spec;

    // ---- Catalytic Trigger ----

    // "{0}% chance per Ailment on Enemies you kill to gain a Cooldown use of your Traps": each trap skill rolls for itself, by the stat's name.
    private void TrapUsesOnKill(int i, IReadOnlyDictionary<string, int> stats, double now)
    {
        const string PerAilment = "%_chance_on_kill_per_ailment_on_enemy_to_reset_single_cooldown_charge_of_each_trap_skill_independently";
        if (stats.GetValueOrDefault(PerAilment) is not (> 0 and var each)) return;
        int chance = each * AilmentsOn(i, now);
        foreach (var trap in (_player.Skills ?? []).Where(s => GemOf(s.Id) is { } g && g.Gem.Is("ThrowsTrap")))
            if (Roll(chance)) _skillCooldowns.Refund(trap.Id, now);
    }

    // The kinds of ailment on the i-th monster.
    private int AilmentsOn(int i, double now) => ElementalAilmentsOn(i, now)
        + (HasBuff(MonsterId(i), "bleeding", now) ? 1 : 0) + (HasBuff(MonsterId(i), "poison", now) || NecroticPoisonsOn(i, now) > 0 ? 1 : 0);

    // ---- Kaom's Blessing ----

    private const string KaomsBlessingBuff = "fire_spell_ancestral_boost";
    internal const string KaomsBlessing = "passive_notable_kaomsblessing_fire_spells_ancestral_boosted_when_you_warcry";
    private bool _kaomsBlessing;

    // "The next Fire Spell you cast yourself after using a Warcry is Ancestrally Boosted": the warcry's action asks it (0x141d95d67).
    private IEnumerable<byte[]> BlessedByWarcry(double now)
    {
        if (BagStat(KaomsBlessing) == 0) return [];
        _kaomsBlessing = true;
        return ApplyBuff(PlayerId, KaomsBlessingBuff, double.PositiveInfinity, now);
    }

    private bool TakeKaomsBlessing(SpellCast c)
    {
        if (!_kaomsBlessing || c.Cast.Caster is not null || c.Cast.ByTotem || c.Cast.Triggered || !IsFireSpell(c.SkillId)) return false;
        _kaomsBlessing = false;
        _stormMessages.AddRange(HideBuff(PlayerId, KaomsBlessingBuff, c.Cast.Now));
        return true;
    }

    // ---- Lone Warrior ----

    // "Your Aura Buffs do not affect Allies" (0x1428015d0): the auras of skills and the banners.
    private bool AurasSpareAllies => BagStat("buff_auras_dont_affect_allies") != 0;
}
