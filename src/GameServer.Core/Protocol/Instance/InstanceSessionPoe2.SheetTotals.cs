using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The other totals of the character panel (Data/Balance/CharacterPanelStats, 1.0 build 27491293), each from the function the
/// server itself plays by. The client works such a total out only for a character without anything (mana recovery 1.4 a second, an
/// ailment threshold of 14); a total sent takes its place.
/// Not only the panel reads them. The Life component fills its pools itself every frame, from life_, mana_ and
/// energy_shield_recovery_per_minute (0x1421ea610; built at 0x1421e74f0), starts the energy shield's recharge after the delay
/// (0x1421ec9c0), loses Rage by virtual_inherent_rage_loss_per_minute (0x1421ea747) and holds no more than virtual_maximum_rage.
/// The server's own LifeUpdates move the pools at the same rate, so the two agree with the totals and not without them.
/// Not sent, for no number of the server's stands behind them or a hit would change them: the recovery from flasks, leech and
/// recharge now running, energy_shield_recovery_per_minute, the stun and block recovery. Not sent, for the client foretells with them:
/// cannot_be_stunned and cannot_be_frozen (0x14221a06c, 0x14221a87d: what a hit does to the player) and the flasks' and charms' charges
/// used (0x141f32200: whether one can be used). Agents/docs/poe2-audit-stats.md has the list.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the panel's totals are sent (Game_POE2_PANEL_TOTALS=0 turns it off). On since the real client was filmed with them, 2026-12-27.</summary>
    public static bool PanelTotalsDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PANEL_TOTALS") != "0";

    /// <inheritdoc cref="PanelTotalsDefault"/>
    public bool PanelTotals { get; init; } = PanelTotalsDefault;

    /// <summary>The totals' client keys (Stats row + 1 of 1.0).</summary>
    public static class PanelKeys
    {
        public static uint ManaRecovery => 0x57bu;
        public const uint ManaRegeneration = 0xf4;
        public static uint LifeRecovery => 0x57au;
        public const uint LifeRegeneration = 0xf3;
        public const uint ShieldRecharge = 0xf5;
        public static uint ShieldRechargeDelay => 0x5490u;
        public static uint AilmentThreshold => 0x25d6u;
        public static uint ArmourToPhysical => 0x5c13u;
        public static uint ArmourToFire => 0x5c14u;
        public static uint ArmourToCold => 0x5c15u;
        public static uint ArmourToLightning => 0x5c16u;
        public static uint ArmourToChaos => 0x5c17u;
        public static uint ElementalArmourAsOne => 0x5c11u;
        public static uint ShowBlock => 0x1a47u;
        public static uint LifeRecoup => 0x2273u;
        public static uint ManaRecoup => 0x42bu;
        public static uint ThornsMinimum => 0x4d32u;
        public static uint ThornsMaximum => 0x4d33u;
        public static uint RageLossDelay => 0x49dfu;
        public static uint RageLoss => 0x2b0du;
        public static uint IgniteDuration => 0x5221u;
        public static uint FreezeDuration => 0x5222u;
        public static uint ShockDuration => 0x5223u;
        public const uint ChillDuration = 0x26b;
        public static uint BleedDuration => 0x3d1au;
        public static uint PoisonDuration => 0x3d1bu;
        public static uint MaximumBlock => 0x3558u;
        public static uint MaximumEndurance => 0xa05u;
        public static uint MaximumFrenzy => 0xa06u;
        public static uint MaximumPower => 0xa07u;
        public static uint MaximumRage => 0x2ac8u;
        public static uint ItemArmour => 0x4a5eu;
        public static uint ItemShield => 0x5866u;
        public static uint ItemEvasion => 0x5867u;

        /// <summary>thorns_minimum_ and thorns_maximum_{type}_damage.</summary>
        public static readonly IReadOnlyList<(string Type, uint Minimum, uint Maximum)> Thorns =
            [("physical", 0x4d15u, 0x4d16u), ("fire", 0x4d19u, 0x4d1au), ("cold", 0x4d17u, 0x4d18u), ("lightning", 0x4d1bu, 0x4d1cu), ("chaos", 0x4d1du, 0x4d1eu)];

        /// <summary>immune_to_ (virtual_immune_to_ for bleeding and poison).</summary>
        public static readonly IReadOnlyList<(PlayerAilmentPoe2 Ailment, uint Key)> Immune =
            [(PlayerAilmentPoe2.Ignite, 0x1231u), (PlayerAilmentPoe2.Chill, 0x1232u), (PlayerAilmentPoe2.Freeze, 0x1230u), (PlayerAilmentPoe2.Shock, 0x11a8u),
                (PlayerAilmentPoe2.Bleed, 0x115cu), (PlayerAilmentPoe2.Poison, 0x1f95u)];

        /// <summary>The flask and charm rows that show a sum of the player's stats, as the flasks count it (Poe2FlaskRules).</summary>
        public static readonly IReadOnlyList<(string Stat, uint Key)> Flasks =
            [("flask_life_to_recover_+%", 0x187), ("flask_mana_to_recover_+%", 0x188), ("flask_life_recovery_rate_+%", 0x300),
                ("flask_mana_recovery_rate_+%", 0x301), ("charm_duration_+%", 0x4ca3u), ("generate_x_charges_for_charms_per_minute", 0x4abau)];
    }

    // These lead on, in the client's calculators, to speeds, costs and counts, but only with a stat of these names: every way there was read
    // from the calculators' code, and each first calculator on one run without such a stat (scripts/re/poe2/panel_foretold.py). With one the
    // total stays away, as it was before.
    private void AddForetoldTotals(List<(uint Key, int Value)> stats, double now, Dictionary<string, int> s)
    {
        bool charges = false, rage = false, block = false, items = false;
        foreach (var (id, value) in s)
        {
            if (value == 0) continue;
            charges |= id.Contains("charge", StringComparison.Ordinal) && (id.Contains("at_max", StringComparison.Ordinal) || id.Contains("equal_to_max", StringComparison.Ordinal)
                || id.Contains("charges_full", StringComparison.Ordinal) || id.Contains("per_maximum", StringComparison.Ordinal)
                || id.Contains("minimum_", StringComparison.Ordinal) && !id.Contains("damage", StringComparison.Ordinal));   // minimum_X_charges is held to the maximum, and counts as charges to use up
            rage |= id.Contains("at_maximum_rage", StringComparison.Ordinal) || id.Contains("speed", StringComparison.Ordinal) && id.EndsWith("_rage", StringComparison.Ordinal);
            block |= id.Contains("overcapped_block", StringComparison.Ordinal);
            items |= id.Contains("hollow_palm", StringComparison.Ordinal) || id.Contains("barkskin", StringComparison.Ordinal) || id.Contains("_armour_items", StringComparison.Ordinal)
                || id.Contains("base_armour_on_", StringComparison.Ordinal);
        }
        if (!block) stats.Add((PanelKeys.MaximumBlock, Math.Min(Poe2CombatRules.AbsoluteMaxBlock, Poe2CombatRules.BaseMaxBlock + AddedMaximumBlock(s, now))));
        if (!charges)
            stats.AddRange([(PanelKeys.MaximumEndurance, Most(ChargeTypePoe2.Endurance)), (PanelKeys.MaximumFrenzy, Most(ChargeTypePoe2.Frenzy)),
                (PanelKeys.MaximumPower, Most(ChargeTypePoe2.Power))]);
        if (!rage) stats.Add((PanelKeys.MaximumRage, MaximumRageLocked()));
        var (armour, evasion, shield) = (0, 0, 0);
        if (items) return;
        foreach (byte row in ActiveRows)
        {
            var own = WornDefences(row);
            (armour, evasion, shield) = (armour + own.Armour, evasion + StalkingPanther(row, own.Evasion), shield + own.EnergyShield);
        }
        stats.AddRange([(PanelKeys.ItemArmour, armour), (PanelKeys.ItemEvasion, evasion), (PanelKeys.ItemShield, shield)]);

        // As a gain sets it (GainChargesWithStats); _charges knows it only from the first gain on.
        int Most(ChargeTypePoe2 type) => Math.Max(0, SkillChargesPoe2.BaseMaximum + SkillChargesPoe2.AddedMaximumOf(type, id => S(s, id)));
    }

    // Always the same keys, 0 where there is nothing: a total that goes away goes out as 0.
    private void AddPanelTotals(List<(uint Key, int Value)> stats, double now, double armour, Dictionary<string, int> s)
    {
        int mana = Whole(60 * ManaRegenBase() * ManaRegenFactor(now)), life = LifeHeld ? 0 : Whole(60 * LifeRegenPerSecond(s, now));
        stats.AddRange([(PanelKeys.ManaRecovery, mana), (PanelKeys.ManaRegeneration, mana), (PanelKeys.LifeRecovery, life), (PanelKeys.LifeRegeneration, life),
            (PanelKeys.ShieldRecharge, Whole(60 * ShieldRechargePerSecond(now))), (PanelKeys.ShieldRechargeDelay, Whole(1000 * RechargeDelay(now))),
            (PanelKeys.AilmentThreshold, Whole(PlayerAilmentThreshold(now)))]);

        // display_armour_applying_to_X (0x142757620 to 0x142757aa0): the armour's share, cut off; nothing of the evasion's or shield's.
        int Share(Poe2DamageType type) => (int)Poe2PassiveStats.ElementalArmour(s, type, Whole(armour), 0) + (type == Poe2DamageType.Chaos ? 0 : (int)(Whole(armour) * (long)ArmourSharePerLowResistance(s, now) / 100));
        int fire = Share(Poe2DamageType.Fire), cold = Share(Poe2DamageType.Cold), lightning = Share(Poe2DamageType.Lightning);
        stats.AddRange([(PanelKeys.ArmourToPhysical, Whole(armour)), (PanelKeys.ArmourToFire, fire), (PanelKeys.ArmourToCold, cold),
            (PanelKeys.ArmourToLightning, lightning), (PanelKeys.ArmourToChaos, Share(Poe2DamageType.Chaos)),
            (PanelKeys.ElementalArmourAsOne, fire == cold && cold == lightning ? 1 : 0),
            (PanelKeys.ShowBlock, stats.Any(d => d.Key == BlockKey && d.Value > 0) ? 1 : 0),
            (PanelKeys.LifeRecoup, S(s, "damage_taken_goes_to_life_over_4_seconds_%")), (PanelKeys.ManaRecoup, S(s, "damage_taken_goes_to_mana_%")),
            (PanelKeys.RageLossDelay, Whole(1000 * RagePoe2.LossDelaySeconds(RageStat))), (PanelKeys.RageLoss, Whole(60 * RagePoe2.LossPerSecond(RageStat)))]);

        var thorns = ThornsBag(now, draw: false);
        var ranges = PanelKeys.Thorns.Select(t => (t.Minimum, t.Maximum, Range: thorns is null ? default : Poe2HitStats.Thorns(thorns, t.Type, _thornsOffences))).ToList();
        stats.Add((PanelKeys.ThornsMinimum, ranges.Sum(r => r.Range.Minimum)));
        stats.Add((PanelKeys.ThornsMaximum, ranges.Sum(r => r.Range.Maximum)));
        foreach (var r in ranges) stats.AddRange([(r.Minimum, r.Range.Minimum), (r.Maximum, r.Range.Maximum)]);

        foreach (var (ailment, key) in PanelKeys.Immune) stats.Add((key, PanelImmune(ailment, now, s) ? 1 : 0));
        // display_self_ignite_duration (0x14281e9f0) and its two like it count what is taken off, chill as well; bleeding and poison what is added.
        stats.AddRange([(PanelKeys.IgniteDuration, Shorter("ignite")), (PanelKeys.FreezeDuration, Shorter("freeze")), (PanelKeys.ShockDuration, Shorter("shock")),
            (PanelKeys.ChillDuration, Shorter("chill")), (PanelKeys.BleedDuration, -Shorter("bleed")), (PanelKeys.PoisonDuration, -Shorter("poison"))]);
        foreach (var (stat, key) in PanelKeys.Flasks) stats.Add((key, S(s, stat)));
        AddForetoldTotals(stats, now, s);

        int Shorter(string ailment) => HitStats ? Whole(100 - 100 * SelfDurationFactor(ailment, s)) : 0;
        static int Whole(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    // PlayerAilmentImmune with the "Immune to" stats alone ("Cannot be" has a row of its own), and without a measurement.
    private bool PanelImmune(PlayerAilmentPoe2 ailment, double now, Dictionary<string, int> s) =>
        ailment == PlayerAilmentPoe2.Bleed && Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(PassiveStatBag(), Poe2PassiveStats.ChaosInoculation)
        || AilmentImmunities.TryGetValue(ailment, out var ids) && ids.Any(id => id.Contains("immune_to_", StringComparison.Ordinal) && S(s, id) != 0)
        || _ailmentImmuneUntil.TryGetValue(ailment, out double until) && now < until;
}
