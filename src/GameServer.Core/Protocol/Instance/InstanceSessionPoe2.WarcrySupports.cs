using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A warcry's cooldown and what bypasses it, and the supports of warcries (Agents/docs/poe2-gem-mechanics.md, "Warcries").
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>
    /// The skills whose cooldown an endurance charge bypasses: GrantedEffectsPerLevel CooldownBypassType 1 (2 frenzy, 3
    /// power, 5 none), the same at every level. These are all the player's gems that have it; Whispers of the Damned is a
    /// warcry with 5, Ancestral Cry has no cooldown.
    /// </summary>
    internal static readonly IReadOnlySet<string> EnduranceBypasses = new HashSet<string>
    {
        "InfernalCryPlayer", "SeismicCryPlayer", "FerociousRoarMetaPlayer", "FortifyingCryPlayer", "WolfArcticHowlPlayer", "IntimidatePlayer",
    };

    /// <summary>Enraged Warcry: Rage instead of the endurance charge. The client then counts the Rage alone (0x14222e7d3,
    /// 0x141c25760: rage / X uses).</summary>
    internal const string RageBypassStat = "warcry_bypass_cooldown_spending_X_rage_instead_of_endurance_charge";

    internal SkillCooldownPoe2 WarcryCooldown(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat c) =>
        SkillCooldownPoe2.Of(c, GemModifiers(skillId), PlayerCooldownRecovery(), GemOf(skillId) is { } g ? SkillCooldownPoe2.SkillStats(gem, g.Level) : null,
            SkillCooldownPoe2.PlayerAddedUses(SkillPlayerStats(), gem), S(PassiveStatBag(), SkillCooldownPoe2.PlayerModifierMs));

    // Whether the warcry can be used, and what a use past its cooldown costs (0x14222e750).
    internal bool WarcryReady(uint skillId, Poe2Gems.Gem gem, SkillCooldownPoe2 cooldown, double now, out bool bypasses)
    {
        bypasses = false;
        if (!MovedEnough(skillId, now)) return false;      // Echoing Cry
        // The cry in progress spends its use at its contact: it is taken all the same.
        if (_useToSpend == skillId && _skillCooldowns.UsesLeft(skillId, cooldown, now) <= 1) return false;
        // Warcaller's Bellow: "Ignore Warcry Cooldowns" (the client's skill_avoids_cooldown, 0x142795940).
        if (UseFree(skillId, cooldown, now) || PassiveStatBag().GetValueOrDefault("warcries_bypass_cooldown") != 0) return true;
        if (!EnduranceBypasses.Contains(gem.Effect.Id)) return false;
        bypasses = GemModifiers(skillId).Stat(RageBypassStat) is > 0 and var rage ? _rage >= rage : _charges.Count(ChargeTypePoe2.Endurance, now) > 0;
        return bypasses;
    }

    // A use of the warcry, where its action spends it: one of its uses, or the charge or Rage, which starts the running cooldown anew (0x14222e9b0: paid,
    // then recorded like any use; 0x1422a504e: with no use free the oldest entry gets the whole time again).
    private IEnumerable<byte[]> SpendWarcryUse(uint skillId, SkillCooldownPoe2 cooldown, bool bypasses, double now)
    {
        if (!bypasses || _skillCooldowns.Ready(skillId, cooldown, now))   // a use may have come back since the cry began
        {
            if (PassiveStatBag().GetValueOrDefault("warcries_bypass_cooldown") == 0 && !(cooldown.HasCooldown && AvoidsCooldown(skillId, _clientSequence)) && _skillCooldowns.TrySpend(skillId, cooldown, now) && cooldown.HasCooldown)
                RestoreOnCooldown(skillId, cooldown);
            return [];
        }
        _skillCooldowns.Restart(skillId, cooldown, now);
        if (GemModifiers(skillId).Stat(RageBypassStat) is not (> 0 and var rage)) return ConsumeCharges(ChargeTypePoe2.Endurance, 1, now, out _);
        var sent = new List<byte[]>();
        SpendRage(rage, now, sent);
        return sent;
    }

    // ---- Echoing Cry -------------------------------------------------------------------------------------------------

    internal static uint WarcryEchoCountStat => 0x5ef0u;
    internal static uint WarcryEchoDelayStat => 0x5ef1u;
    internal static uint WarcryEchoAreaStat => 0x5e90u;   // 1.0 keys

    /// <summary>How often a warcry echoes and after how many ms each time (warcry_echo_count 0x14277b860, warcry_echo_delay_ms
    /// 0x14277b8d0: the support's 1300, 500 without one; the support's text says 0.5 seconds all the same).</summary>
    internal static (int Count, int DelayMs) WarcryEchoes(Func<string, int> stat) =>
        stat("base_warcry_echo_X_times") is > 0 and var count ? (count, stat("warcry_echo_delay_ms_from_support") is not 0 and var ms ? ms : 500) : (0, 0);

    // The cry and its echoes, each the whole effect again round the player where he then is (0x141d99480: an action of its own per echo,
    // n delays later).
    private IEnumerable<byte[]> CryAndEchoes(uint skillId, Poe2Gems.Gem gem, Poe2SkillKinds.Info info, Poe2Gems.Combat c, double now, (int X, int Y) aim)
    {
        var (count, delay) = WarcryEchoes(GemModifiers(skillId).Stat);
        // Astral Projection. Inferred: at most as far off as a spell may land, and its echoes at the same place.
        (int X, int Y)? place = GemModifiers(skillId).Stat("nova_skills_cast_at_target_location") != 0 ? SpellClamp(Walk.Cell(now), aim, Poe2Spells.ActionRange) : null;
        for (int n = 1; n <= count; n++)
        {
            int echo = n;
            Schedule(now + n * delay / 1000.0, t => _playerLife > 0 ? Warcry(skillId, gem, info, c, t, echo, place) : []);
        }
        PactUsed(skillId, now);
        return Warcry(skillId, gem, info, c, now, place: place);
    }

    // The area's "more" of the n-th echo: 100 % for each time it echoed (0x141d9ae83, multiplied with the skill's).
    private static double EchoArea(SkillModifiers m, int echo) => 1 + m.Stat("warcry_echo_area_of_effect_+%_final_per_repeat") * echo / 100.0;

    // The Monster Power a warcry counts (0x141d989d7), a whole number.
    private static int CountedPower(SkillModifiers m, double power) => (int)(power * (100 + m.Stat("support_echoing_cry_warcry_monster_power_+%_final")) / 100 + 1e-6);

    // What a warcry's supports do with the enemies it counted.
    private IEnumerable<byte[]> WarcrySupports(uint skillId, Poe2Gems.Gem gem, int power, double now)
    {
        // Raging Cry: "Supported Skills grant {0} Rage per 5 Power of counted Enemies in range"; at least one part of it when any
        // is there (warcry_minimum_benefit_if_monster_power_present), as with the attacks a warcry empowers.
        // The Roaring Talisman's adds to it (ours: the client only names the stat).
        var worn = PlayerStatBag();
        GainFlatGlory(worn, S(worn, "glory_skills_generate_X_glory_when_you_warcry"), now);
        if (power > 0 && GemModifiers(skillId).Stat("warcry_grant_X_rage_per_5_power") + S(worn, "warcry_grant_X_rage_per_5_power") is > 0 and var rage)
        {
            int parts = power / 5;
            if (gem.Effect.Sets?[0].Flags.Contains("warcry_minimum_benefit_if_monster_power_present") == true) parts = Math.Max(1, parts);
            return GainRage(rage * parts, now);
        }
        return [];
    }

    // Corrupting Cry: "Supported Skills Trigger Corrupted Cry for each enemy in range", of the cry's level. Its Corrupted Blood is multiplied by
    // the Power of the monster (corrupted_blood_is_multiplied_by_monster_power), with half of it on unique ones. After the cry's own
    // hit (inferred), so that hit takes none of it away.
    private void CorruptedCry(uint skillId, IReadOnlyList<int> inRange)
    {
        if (inRange.Count == 0 || GemOf(skillId) is not { } cry
            || SupportsOf((byte)InstanceGemsPoe2.SlotOf(skillId)).FirstOrDefault(s => s.Gem.Effect.Id.StartsWith("SupportCorruptingCryPlayer", StringComparison.Ordinal)
                && s.Gem.Effect.Sets?.Any(set => set.Flags.Any(f => f is "warcry_triggers_corrupting_cry" or "warcry_triggers_paquates_pact")) == true).Gem is not { } support) return;
        string effect = support.Effect.Id["SupportCorruptingCryPlayer".Length..] switch
        {
            "Two" => "TriggeredCorruptingCryTwoPlayer", "Three" => "TriggeredCorruptingCryThreePlayer", _ => "TriggeredCorruptingCryPlayer",
        };
        if (_gemTable.Triggered(effect) is not { } corrupted || corrupted.At(cry.Level)?.Combat is not { } level) return;
        var stats = level.Sets is [{ Stats: { } own }, ..] ? own : null;
        double amount = (stats?.GetValueOrDefault("skill_corrupted_blood_amount_to_apply") ?? 0) * PactMore(skillId, stats);
        int unique = corrupted.Effect.Sets?[0].Stats.GetValueOrDefault("support_corrupting_cry_corrupted_blood_inflicted_on_uniques_+%_final") ?? 0;
        foreach (int i in inRange)
        {
            var rarity = _monsters[i].Object.Rarity;
            InflictCorruptedBlood(i, amount * Poe2SkillKinds.Power(rarity) * (rarity == MonsterRarity.Unique ? (100 + unique) / 100.0 : 1));
        }
    }

    // ---- Exposure ----------------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups Exposure: "lowers the affected enemy's total Elemental Resistances. By default it lowers
    /// Resistances by -30% and lasts for 4 seconds".</summary>
    public const int ExposurePercent = 30;
    public const double ExposureSeconds = 4;

    /// <summary>"15% less Exposure effect on Magic monsters, 30% less Exposure effect on Rare monsters, 50% less Exposure
    /// effect on Unique monsters".</summary>
    public static double ExposureShare(MonsterRarity rarity) =>
        rarity switch { MonsterRarity.Magic => 0.85, MonsterRarity.Rare => 0.7, MonsterRarity.Unique => 0.5, _ => 1 };

    internal static readonly (Poe2DamageType Type, string Buff)[] ExposureBuffs =
    [
        (Poe2DamageType.Fire, "exposure_fire"), (Poe2DamageType.Cold, "exposure_cold"), (Poe2DamageType.Lightning, "exposure_lightning"),
    ];

    // An exposure of one element and Elemental Exposure are two stats that the client takes off one after the other (0x14271f680), so both
    // are kept and add up; of each only the stronger.
    internal readonly Dictionary<(int Monster, Poe2DamageType Type, bool Elemental), (double Percent, double Until)> _exposed = [];

    /// <summary>What Exposure takes off the i-th monster's resistance to a type now (percent).</summary>
    public int MonsterExposure(int i, Poe2DamageType type, double now)
    {
        lock (_lock)
            return ExposureOf(i, type, elemental: false, now) + ExposureOf(i, type, elemental: true, now);
    }

    // "Enemies in your Presence have Exposure": the common exposure of each element, of which the stronger counts (none lies on a monster that is just made: `now` is infinite then, ShowResistances).
    private int ExposureOf(int i, Poe2DamageType type, bool elemental, double now)
    {
        double percent = _exposed.TryGetValue((i, type, elemental), out var e) && now < e.Until ? e.Percent : 0;
        if (!elemental && type is (Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning) && double.IsFinite(now) && BagStat(PresenceExposureStat) != 0 && InPresence(i, now))
            percent = Math.Max(percent, ExposurePercent * Longer("exposure_effect_+%"));
        return (int)Math.Round(percent * ExposureShare(MonsterRarityOf(i)), MidpointRounding.AwayFromZero);
    }

    // Exposure to every element on the i-th monster: the common one of a hit (all_exposure_on_hit_for_duration_ms), shown by a buff
    // each, or one of a percent of its own shown by `elemental` alone (Frost Bomb's). Ours: a weaker one leaves a stronger one alone
    // while that lasts; of two alike the one lying longer stays.
    internal IEnumerable<byte[]> ExposeMonster(int i, double seconds, double now, double percent = ExposurePercent, string? elemental = null, uint skillId = 0, int effect = 0)
    {
        if (skillId != 0) effect += GemModifiers(skillId).Stat("exposure_effect_+%");      // Potent Exposure: what the supported skill itself lays, Frost Bomb's too
        percent *= Longer("exposure_effect_+%") + effect / 100.0;      // "{0}% increased Exposure Effect": no calculator of the client reads it; the player's, as it is put on (inferred)
        // "Exposure you inflict lowers Resistances by an additional {0}%".
        if (percent > 0 && Poe2PassiveStats.Enabled) percent += S(PassiveStatBag(), "exposure_you_inflict_lowers_affected_resistance_by_extra_%");
        if (percent <= 0 || seconds <= 0) yield break;
        foreach (var (type, buff) in ExposureBuffs)
        {
            double until = now + seconds;
            if (_exposed.TryGetValue((i, type, elemental is not null), out var had) && now < had.Until)
            {
                if (had.Percent > percent) continue;
                if (had.Percent == percent) until = Math.Max(until, had.Until);
            }
            _exposed[(i, type, elemental is not null)] = (percent, until);
            if (elemental is null) foreach (var m in ApplyBuff(MonsterId(i), buff, until - now, now, values: [ExposureOf(i, type, elemental: false, now)])) yield return m;
            else if (type == Poe2DamageType.Fire)
                foreach (var m in ApplyBuff(MonsterId(i), elemental, until - now, now, skillId, values: [ExposureOf(i, type, elemental: true, now)])) yield return m;
        }
    }

    // A warcry's own hit on the i-th monster (Seismic Cry, Arctic Howl). Exposing Cry: "Supported Skills apply Exposure on Hit for {0}
    // second"; the hit itself meets the resistance as it was. What a support does after a hit (Armour Implosion) it does after this one too.
    // Its Physical damage breaks armour as an attack's or a spell's does (BreakByDamage, AnvilsWeight), which Battershout forbids.
    private IEnumerable<byte[]> WarcryHit(uint skillId, int i, BeforeHit was, IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled, double now) =>
        [.. CryBreaksArmour ? CryBreaks(skillId, i, rolled, now) : [], .. TriggersAfterHit(skillId, GemModifiers(skillId), i, was, critical: false, now), .. MonsterTargetable(i, now) && GemModifiers(skillId).Stat("all_exposure_on_hit_for_duration_ms") is > 0 and var ms ? ExposeMonster(i, ms / 1000.0, now, effect: GemModifiers(skillId).Stat("exposure_effect_+%")) : []];

    /// <summary>Whether a warcry's own hit breaks armour by the player's "Break Armour equal to {0}% of Physical Damage dealt" and of Hit Damage: on unless
    /// <c>Game_POE2_CRY_BREAKS_ARMOUR=0</c>. Neither text names attacks or spells, and Battershout's cannot_break_armour is a warcry's.</summary>
    public static bool CryBreaksArmour { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CRY_BREAKS_ARMOUR") != "0";

    private List<byte[]> CryBreaks(uint skillId, int i, IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled, double now) =>
        [.. AnvilsWeight(skillId, i, rolled.Sum(r => r.Amount), now),
            .. MonsterTargetable(i, now) ? BreakByDamage(skillId, i, rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => r.Amount), now) : []];
}
