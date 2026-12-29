using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The supports of Ice Crystals (<see cref="StandingObject"/>, build 27491293, the stats' texts; Creeping Chill's chill from poe2db.tw):
/// <list type="bullet">
/// <item>Crystalline Shards: "can Impale with Cold Damage as though it was Physical", "Impale on Hit" (<see cref="CrystalImpales"/>);</item>
/// <item>Splintering Ice: "Trigger Ice Fragment for every {0} Life they lose", as far as its stored uses go. The way a fragment flies: at random
/// (the client is told it, 0x141ec316c);</item>
/// <item>Creeping Chill: the Power Charge its use took lays growing Chilled Ground round the crystal, which deals its own cold damage over time and
/// "Chills as though dealing damage equal to 100% of the Ice Crystal's maximum Life";</item>
/// <item>Verglas: the client's own sum (0x142661276): life of the crystals destroyed in the past 6 s × the support's percent / 2000, in percent
/// of the damage gained as cold.</item>
/// </list>
/// They hold for Frost Wall's crystals too. Creeping Chill: one charge for the use, its ground round each of them; Splintering Ice: each crystal
/// counts the life it lost, and all share the stored uses (both *inferred*). A crystal shattered whatever its life sends no fragment.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static bool ExplodesCrystal(AttackUse? use, int set) => use is not null && use.Has(set, "is_ice_crystal_explosion");

    private static int CrystalImpales(AttackUse? use, int set) => ExplodesCrystal(use, set) ? use!.Modifiers.Stat("ice_crystal_explosion_impales_X_times_on_hit") : 0;

    // The cold of a crystal's explosion that Impale stores beside the physical damage.
    private static double ImpalingCold(AttackUse? use, int set, DamagePoe2 types) =>
        ExplodesCrystal(use, set) && use!.Modifiers.Stat("ice_crystal_explosion_cold_damage_can_impale") != 0 ? types.Cold : 0;

    // The same two of a spell's crystal (Frost Wall): its explosion's own part has the flag, the lightning of an infusion does not.
    private int CrystalImpales(SpellCast c, SpellPayload part) =>
        SpellFlag(part, "is_ice_crystal_explosion") ? ModifiersOf(c.Cast).Stat("ice_crystal_explosion_impales_X_times_on_hit") : 0;

    private bool ColdImpales(SpellCast c, SpellPayload part) =>
        SpellFlag(part, "is_ice_crystal_explosion") && ModifiersOf(c.Cast).Stat("ice_crystal_explosion_cold_damage_can_impale") != 0;

    // The crystal lost life.
    private IEnumerable<byte[]> SplinterIce(StandingObject o, double lost, double now)
    {
        o.Splinters = SplinterIce(o.Use.SkillId, o.Use.Modifiers, o.Cell, o.Splinters + lost, now);
        return [];
    }

    // The fragments for the life lost so far; the rest of it.
    private double SplinterIce(uint skillId, SkillModifiers by, (int X, int Y) cell, double lost, double now)
    {
        if (by.Stat("support_frozen_fragments_create_ice_fragment_every_X_life_lost") is not (> 0 and var each)) return 0;
        int due = (int)(lost / each);
        lost -= due * (double)each;
        if (due == 0 || Ready(skillId, Matching(by, "TriggeredSupportSplinteringIceIceFragmentAttackPlayer",
                "TriggeredSupportSplinteringIceIceFragmentSpellPlayer"), cell, now) is not { } ice) return lost;
        for (; due > 0 && Take(ice, now); due--) ScatterFragments(ice, cell, ice.Stat("base_number_of_projectiles") + ice.Modifiers.AdditionalProjectiles, now);
        return lost;
    }

    // The crystal stands: its use took the charge with its cost (ConsumeSupportCharges).
    private IEnumerable<byte[]> CreepingChill(StandingObject o, double now) => TookChillCharge(o.Use.SkillId) ? CreepingChill(o.Use.SkillId, o.Cell, o.Full, now, 8) : [];

    private bool TookChillCharge(uint skillId) =>
        WithCharge(skillId, ChargeTypePoe2.Power, "support_creeping_chill_consume_X_power_charges_to_trigger_on_ice_crystals") > 0;

    private IEnumerable<byte[]> CreepingChill(uint skillId, (int X, int Y) cell, double full, double now, int limit)
    {
        if (_gemTable.Triggered("TriggeredCreepingChillPlayer") is not { } chill || TriggeredSpell(skillId, chill, cell, now) is not { } spell) return [];
        var (first, m) = (spell.Def.First, ModifiersOf(spell.Cast));
        int cold = (int)(full * first.Stat("support_creeping_chill_cold_damage_equal_to_%_ice_crystal_maximum_life") / 100);
        return ShowTriggered(skillId, chill, cell).Concat(AddGround(new("ChilledGround", 0, cell,
            SpellRadius(first.Stat("active_skill_base_area_of_effect_radius", first.Radius), spell) - SpellSlack, first.Stat("base_skill_effect_duration", first.DurationMs) / 1000.0 * m.DurationMultiplier,
            Hostile: false, Dot: [.. first.Dot.Select(d => (d.Type, d.PerSecond * SpellDotMore(spell, d.Type)))], Key: $"creeping chill:{skillId}", Limit: limit)
        {
            Grows = GroundGrowth(m, first.Stat("active_skill_ground_effect_radius_+%_final_per_second"), first.Stat("active_skill_ground_effect_radius_+%_final_per_second_max")),
            OwnAilment = true,
            Stand = (i, t) => cold <= 0 ? [] : ApplyHitAilments(skillId, _ => 0, f => f == "never_freeze", m, i, [(Poe2DamageType.Cold, cold)], t, attack: false),
        }, now));
    }

    // ---- Verglas ----

    private const string CrystalLifeStat = "support_crystalshatter_buff_crystal_life_destroyed_in_past_duration", CrystalGain = "support_crystalshatter_buff_damage_%_gained_as_extra_cold_per_2000_crystal_life",
        VerglasBuff = "support_crystalshatter";
    private static uint CrystalLifeKey => 0x510cu;

    private readonly List<(double Until, int Life)> _crystalsDestroyed = [];

    private IEnumerable<byte[]> CrystalDestroyed(double life, double now)
    {
        // The longest of the supports that are in: the sum is one stat of the player's.
        double seconds = _gems.Keys.Select(slot => GemModifiers(InstanceGemsPoe2.GemSkillId(slot))).Where(m => m.Stat(CrystalGain) > 0)
            .Select(m => m.Stat("support_crystalshatter_buff_duration") / 1000.0 * m.DurationMultiplier).DefaultIfEmpty(0).Max();
        if (seconds <= 0) return [];
        _crystalsDestroyed.Add((now + seconds, (int)life));
        return ApplyBuff(PlayerId, VerglasBuff, seconds, now).Concat(CrystalLifeGone(now));
    }

    private IEnumerable<byte[]> CrystalLifeGone(double now)
    {
        _crystalsDestroyed.RemoveAll(c => now >= c.Until);
        int life = _crystalsDestroyed.Sum(c => c.Life);
        return GiveSpiritStats(VerglasBuff, now, life > 0 ? [(CrystalLifeStat, CrystalLifeKey, life)] : []);
    }

    private IEnumerable<byte[]> VerglasTick(double now) => _crystalsDestroyed.Exists(c => now >= c.Until) ? CrystalLifeGone(now) : [];

    private static void AddCrystalGain(Dictionary<string, int> t, SkillModifiers m)
    {
        if (m.Stat(CrystalGain) is not (> 0 and var each) || t.GetValueOrDefault(CrystalLifeStat) is not (> 0 and var life)) return;
        const string Gained = "non_skill_base_all_damage_%_to_gain_as_cold";
        t[Gained] = t.GetValueOrDefault(Gained) + (int)((long)life * each / 2000);
    }
}
