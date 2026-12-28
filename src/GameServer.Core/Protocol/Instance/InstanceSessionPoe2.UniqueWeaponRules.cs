using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What unique weapons and off-hand items change in the rules of the character: conversions by the kind of skill, damage gained by
/// what the target carries, what their enemies in the Presence suffer, marks, curses, energy. Functions named are the client's
/// (build 27491293); without one the text and KeywordPopups alone say it, and what they leave open is named as ours.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Damage by the kind of skill --------------------------------------------------------------------------------

    // A skill whose weapon requirement is that weapon alone (ActiveSkillWeaponRequirement's Stat: skill_is_sword_skill for the rows
    // of swords only, skill_is_mace_skill for those of maces only; none for a row that lists other weapons too).
    private static bool OnlyWith(Poe2Gems.Gem gem, params int[] classes) => gem.Weapons is { Count: > 0 } w && w.All(x => Array.IndexOf(classes, x) >= 0);
    private static bool IsSwordSkill(Poe2Gems.Gem gem) => OnlyWith(gem, 3, 8);
    private static bool IsMaceSkill(Poe2Gems.Gem gem) => OnlyWith(gem, 5, 10);

    private const string ChaosIncarnate = "keystone_chaos_incarnate";
    private static readonly string[] ConvertedToLightning = ["physical", "fire", "cold", "chaos"];

    // What converts a kind of skill's damage, in one sum with the other conversions of that type (0x14265a510, 0x14265a7d0,
    // 0x142659c70, 0x14265a2f0 and its like), and what raises the ones that are not channelled (0x1426bf9c0, 0x142742560).
    private void AddSkillGains(Dictionary<string, int> t, Poe2Gems.Gem? gem, IReadOnlyCollection<string>? types)
    {
        void Add(string id, int v) { if (v != 0) t[id] = t.GetValueOrDefault(id) + v; }
        if (gem is not null && IsSwordSkill(gem))
            Add("non_skill_base_physical_damage_%_to_convert_to_chaos", t.GetValueOrDefault("unique_sword_physical_damage_with_sword_skills_%_to_convert_to_chaos"));
        if (gem is not null && IsMaceSkill(gem))
            Add("non_skill_base_fire_damage_%_to_convert_to_cold", t.GetValueOrDefault("unique_mace_fire_damage_with_mace_skills_%_to_convert_to_cold"));
        if (types?.Contains("Bear") == true)
            Add("non_skill_base_physical_damage_%_to_convert_to_fire", t.GetValueOrDefault("non_skill_physical_damage_%_to_convert_to_fire_with_bear_skills"));
        if (types?.Contains("Wolf") == true || types?.Contains("IceFragment") == true)
            foreach (string type in ConvertedToLightning)
                Add($"non_skill_base_{type}_damage_%_to_convert_to_lightning", t.GetValueOrDefault("wolf_and_ice_fragment_non_skill_base_all_damage_%_to_convert_to_lightning"));
        // Chaos Incarnate: "100% of Attack Damage Converted to Chaos" (0x14265a53f and its like for each type, with skill_is_attack).
        if (types?.Contains("Attack") == true && Keystone(ChaosIncarnate))
            foreach (string type in new[] { "physical", "fire", "cold", "lightning" }) Add($"non_skill_base_{type}_damage_%_to_convert_to_chaos", 100);
        if (types?.Contains("Channel") == true) return;
        int hundreds = _maximumLife / 100;
        Add("spell_damage_+%", hundreds * t.GetValueOrDefault("spell_damage_+%_per_100_max_life_with_non_channelling_skills"));
        Add("spell_critical_strike_chance_+%", hundreds * t.GetValueOrDefault("spell_critical_strike_chance_+%_per_100_max_life_with_non_channelling_skills"));
    }

    // What counts for every hit of the character.
    private void AddUniqueOffence(Dictionary<string, int> t, double now)
    {
        if (!Poe2PassiveStats.Enabled) return;
        // "Gain {0}% of damage as Fire damage per 1% Chance to Block" (0x1426609f5).
        if (t.GetValueOrDefault("non_skill_all_damage_%_to_gain_as_fire_+_per_1%_attack_block_chance") is not 0 and var fire)
            t["non_skill_base_all_damage_%_to_gain_as_fire"] = t.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire") + fire * PlayerBlockChance(now);
        // "Increases and Reductions to Minion Damage also affect you": all of them (0x1427d8f40).
        if (t.GetValueOrDefault("minion_damage_increases_and_reductions_also_affects_you") != 0)
            t["damage_+%"] = t.GetValueOrDefault("damage_+%") + t.GetValueOrDefault("minion_damage_+%");
    }

    // What a hit gains for its target: "of Damage as Extra Cold Damage against Frozen targets", "Spell Hits Gain ... per Curse on target".
    private List<(string Stat, int Value)> TargetGains(int i, bool spell, double now)
    {
        var gains = new List<(string, int)>();
        if (!Poe2PassiveStats.Enabled) return gains;
        var s = CombatStatsLocked(now);
        if (S(s, "non_skill_all_damage_%_to_gain_as_cold_vs_frozen_enemies") is not 0 and var cold && FrozenForSkills(i, now))
            gains.Add(("non_skill_base_all_damage_%_to_gain_as_cold", cold));
        int chaos = S(s, "spells_gain_%_of_damage_as_extra_chaos_per_curse_on_target"), physical = S(s, "spells_gain_%_of_damage_as_extra_phys_per_curse_on_target");
        if (!spell || chaos + physical == 0) return gains;
        int curses = DebuffsOn(i, now).Count(d => d.Kind == Poe2SkillKinds.Kind.Curse);
        if (curses == 0) return gains;
        gains.Add(("non_skill_base_all_damage_%_to_gain_as_chaos", curses * chaos));
        gains.Add(("non_skill_base_all_damage_%_to_gain_as_physical", curses * physical));
        return gains;
    }

    // ---- Projectiles that pierced -----------------------------------------------------------------------------------

    // "Projectiles deal {0}% increased Damage with Hits / have {0}% increased Critical Hit chance for each time they have Pierced".
    private int PiercedIncrease(Dictionary<string, int> stats) => _hitPierced * S(stats, "projectile_damage_+%_per_pierced_enemy");
    private int PiercedCritical(double now) => _hitPierced <= 0 || !Poe2PassiveStats.Enabled ? 0
        : _hitPierced * S(CombatStatsLocked(now), "projectiles_crit_chance_+%_for_each_time_they_have_pierced");

    // ---- Power ------------------------------------------------------------------------------------------------------

    // The enemies hit by the weapon, when and with which Power: "gains maximum added Lightning damage equal to the enemy's Power for
    // 20 seconds, up to a total of {0}", each enemy once (total_monster_power_of_enemies_hit_in_past_20_seconds).
    private readonly Dictionary<int, (double At, int Power)> _powerHit = [];
    private const double PowerHitSeconds = 20;
    private const string PowerAsLightning = "local_maximum_added_lightning_damage_equal_to_total_monster_power_of_enemies_hit_in_past_20_seconds_up_to_X";

    private int LightningOfPower(double now, int most) => most > 0
        ? Math.Min(most, _powerHit.Values.Where(h => now - h.At < PowerHitSeconds).Sum(h => h.Power)) : 0;

    private int WholePower(int i) => (int)PowerOf(i);

    // ---- Enemies in the Presence ------------------------------------------------------------------------------------

    private const double PresenceDebuffSeconds = 1;
    private readonly Dictionary<int, double> _presenceHindered = [];

    // "Enemies in your Presence are Hindered" (their Exposure is PresenceStates'): while they are in it, given again before it runs out (ours: for a
    // second at a time).
    private IEnumerable<byte[]> UniquePresenceTick(Dictionary<string, int> s, double now)
    {
        bool hinders = S(s, "base_enemies_in_your_presence_are_hindered") != 0;
        if (!hinders) yield break;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !MonsterInPresence(i, now)) continue;
            if (hinders && _presenceHindered.GetValueOrDefault(i) < now + PresenceDebuffSeconds / 2)
            {
                _presenceHindered[i] = now + PresenceDebuffSeconds;
                foreach (var m in HinderFor(i, HinderPercent * SlowMagnitude(GemModifiers(0)), PresenceDebuffSeconds, 0, now)) yield return m;
            }
        }
    }

    // ---- Sundered Armour, Pacified ----------------------------------------------------------------------------------

    /// <summary>KeywordPopups SunderedArmour: "increases the Physical damage they take from Hits by an additional 25%. This effect
    /// stacks with the target's normal Fully Broken Armour." As long as Fully Broken Armour lasts, whose time is refreshed.</summary>
    public const int SunderedPhysicalTaken = 25;

    private IEnumerable<byte[]> SunderArmour(int i, uint skillId, double now) => SunderArmour(i, SunderedPhysicalTaken, skillId, now);

    // "Enemies Pinned by you are Pacified": KeywordPopups Pacify, "Pacified Enemies cannot deal damage".
    private bool MonsterPacified(int i, double now) => Poe2PassiveStats.Enabled && PinOf(i, now) is not null && S(PassiveStatBag(), "enemies_you_pin_are_pacified") != 0;

    // ---- Curses, marks, leech, ground -------------------------------------------------------------------------------

    // "Magnitudes of Curses you inflict are zero": a factor of its own ("final").
    private double CurseMagnitudeMore(Poe2SkillKinds.Kind kind) => kind != Poe2SkillKinds.Kind.Curse || !Poe2PassiveStats.Enabled ? 1
        : Math.Max(0, 1 + S(PassiveStatBag(), "coil_of_undoing_curse_magnitude_+%_final") / 100.0);

    // "Life Leech effects are not removed when Unreserved Life is Filled" (0x142791b40).
    private static bool LeechStays(Dictionary<string, int> s) => Poe2PassiveStats.Enabled
        && (Poe2PassiveStats.Has(s, Poe2PassiveStats.VaalPact) || S(s, "base_life_leech_does_not_stop_at_full_life") != 0);
}
