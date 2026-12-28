using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What passive nodes count by what the character wears and has socketed: a piece's own defences and requirements, the support gems by
/// colour, the quality added to every skill gem; and with how much of its armour the player meets a hit. The client's calculators are
/// named at each (build 27491293).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Defending with more of the armour ------------------------------------------------------------------------------

    private double _defendsWith = 1;

    // "Defend with {0}% of Armour ...": no calculator reads these. Inferred: what each gives above 100 % adds up.
    private double DefendsWith(int monster, bool ranged, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 1;
        var s = CombatStatsLocked(now);
        int more = 0;
        void With(string stat, bool holds) { if (S(s, stat) is > 100 and var percent && holds) more += percent - 100; }
        With("defend_with_%_armour_against_ranged_attacks", ranged);
        With("defend_with_%_armour_against_hits_from_distance_greater_than_6m", monster >= 0 && Distance(MonsterCell(monster, now), Walk.Look(now)) > AreaCells(60));
        With("defend_with_%_of_armour_while_not_on_low_energy_shield", _maximumEnergyShield > 0 && _playerEnergyShield > _maximumEnergyShield * LowLifeFraction);
        With("defend_with_%_armour_while_you_have_energy_shield", _playerEnergyShield > 0);
        With("defend_with_%_armour_while_on_low_life", PlayerOnLowLife);
        if (Roll(S(s, "chance_to_double_armour_effect_on_hit_%"))) more += 100;   // "chance to Defend with 200% of Armour"
        return 1 + more / 100.0;
    }

    /// <summary>Tests: how many times its armour the player would meet a hit of that monster with.</summary>
    internal double DefendsWithNow(int monster, bool projectile, double now)
    {
        lock (_lock) return DefendsWith(monster, projectile, now);
    }

    // ---- What is worn ---------------------------------------------------------------------------------------------------

    private IEnumerable<byte> ArmourRows() => new[] { Poe2Equipment.BodyArmourRow, Poe2Equipment.HelmRow, Poe2Equipment.GlovesRow, Poe2Equipment.BootsRow }
        .Concat(OffHand?.Wieldable is 12 or 21 or 28 or 29 ? new[] { Poe2Equipment.OffRow(_weaponSet) } : []);

    private int BaseStrengthRequired(byte row) => !UnmetRows().Contains(row) && Equipment[row].Items.FirstOrDefault() is { } worn
        && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type ? Poe2ItemProperties.Requirements(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash).Strength : 0;

    // What the sheet itself takes of them: its life, mana, energy shield and movement speed (0x142645ae0, 0x142648770, 0x14263dc90, 0x14264a080).
    private IEnumerable<(string, uint, int)> SheetGrants(Dictionary<string, int> s)
    {
        if (!Poe2PassiveStats.Enabled) yield break;
        if (S(s, "maximum_life_+%_if_10_red_supports_socketed") is var life and not 0 && SupportsOf().Red >= 10) yield return ("maximum_life_+%", 0, life);
        if (S(s, "maximum_mana_+%_if_10_blue_supports_socketed") is var mana and not 0 && SupportsOf().Blue >= 10) yield return ("maximum_mana_+%", 0, mana);
        if (S(s, "movement_speed_+%_if_10_green_supports_socketed") is var speed and not 0 && SupportsOf().Green >= 10) yield return ("base_movement_velocity_+%", 0, speed);
        if (S(s, "movement_speed_+%_if_all_equipped_armour_items_grant_evasion") is var evasive and not 0 && AllArmourGrants(evasion: true)) yield return ("base_movement_velocity_+%", 0, evasive);
        int shield = S(s, "energy_shield_+_per_8_helmet_armour") is var ofHelmet and not 0 ? WornDefences(Poe2Equipment.HelmRow).Armour / 8 * ofHelmet : 0;
        if (S(s, "maximum_energy_shield_+1_per_x_body_armour_evasion_rating") is > 0 and var each) shield += WornBodyEvasion() / each;
        if (shield != 0) yield return ("base_maximum_energy_shield", 0, shield);
    }

    // ---- The gems -------------------------------------------------------------------------------------------------------

    // The support gems in the skill gems by colour (total_socketed_red_skill_support_gems and its two sisters; gems.json "colour").
    internal (int Red, int Green, int Blue) SupportsOf()
    {
        int Of(byte colour) => _supports.Sum(s => s.Value.Values.Count(g => g.Gem.Kind == Poe2Gems.SupportKind && g.Gem.Colour == colour));
        return (Of(1), Of(2), Of(3));
    }

    // A support gem went in or out: what counts them changes, and the client learns it.
    private IEnumerable<byte[]> SupportsCounted()
    {
        if (!Poe2PassiveStats.Enabled || !SheetStatBag().Any(s => s.Value != 0 && s.Key.EndsWith("_supports_socketed", StringComparison.Ordinal))) return [];
        return PassiveStatsMessages(changes: true);
    }

    // "+{0}% to Quality of all Skills".
    private int AddedGemQuality() => Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "all_skill_gem_quality_+") : 0;

    // The skill gems at their item's quality and what the player adds; the items keep their own.
    private void GemsAtQuality()
    {
        foreach (byte slot in _gems.Keys.ToList())
            if (_gemItems.ContainsKey(slot)) SetGemQuality(slot);
    }

    /// <summary>The quality the skill gem in a slot has in use, percent.</summary>
    internal int GemQualityInUse(byte slot) { lock (_lock) return _gems.TryGetValue(slot, out var g) ? g.Gem.Quality : 0; }

    // "Lose {0}% of maximum Life and Energy Shield when you use a Chaos Skill". Inferred: it leaves the last point of life, as a sacrifice.
    private IEnumerable<byte[]> LostToChaosSkill(uint skillId)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "lose_%_of_life_and_energy_shield_when_you_use_a_chaos_skill") is not (> 0 and var percent)
            || GemOf(skillId)?.Gem.Is("Chaos") != true) yield break;
        int life = Math.Min(_playerLife - 1, _maximumLife * percent / 100), shield = Math.Min(_playerEnergyShield, _maximumEnergyShield * percent / 100);
        if (life > 0) { _playerLife -= life; LostLife(life); yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife); }
        if (shield > 0) { _playerEnergyShield -= shield; yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool); }
    }
}
