using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The rules of Rage as the 1.0 client's calculators have them (build 27491293).</summary>
public static class RagePoe2
{
    /// <summary>GameConstants BaseMaximumRage, BaseRageLossPerMinute and BaseRageLossDelayMs (rows 115 to 117).</summary>
    public const int BaseMaximum = 30, LossPerMinute = 300, LossDelayMs = 4000;

    /// <summary>KeywordPopups Rage: "Only one Hit every 0.5 seconds can cause you to gain Rage."</summary>
    public const double HitSeconds = 0.5;

    /// <summary>Stats keys: current_rage (the server's to send, nothing in the client works it out), and the Life
    /// component's pool of Rage.</summary>
    public static uint CurrentStat => 0x1b06u;

    /// <inheritdoc cref="CurrentStat"/>
    public const byte Pool = 3;

    /// <summary>The most Rage (virtual_maximum_rage, 0x1427d5fe0). Left out: the tribute's, the swords' and the glory
    /// skills' counted ones, whose counts the server does not keep.</summary>
    public static int Maximum(Func<string, int> stat, bool axe, bool shapeshifted, bool gloryRecently)
    {
        int sum = BaseMaximum + stat("maximum_rage") + stat("natures_sustenance_additional_maximum_rage")
            + (axe ? stat("maximum_rage_+_while_wielding_axe") : 0) + (shapeshifted ? stat("maximum_rage_+_while_shapeshifted") : 0)
            + (gloryRecently ? stat("max_rage_+_if_glory_skill_used_in_last_20_seconds") : 0);
        return Math.Max(0, sum * (stat("maximum_rage_is_doubled") != 0 ? 2 : 1) * (stat("keystone_druidic_rage") != 0 ? 2 : 1));
    }

    /// <summary>What Rage loses by itself in a second (virtual_inherent_rage_loss_per_minute, 0x1427d6f10).</summary>
    public static double LossPerSecond(Func<string, int> stat) =>
        stat("no_inherent_rage_loss") != 0 ? 0 : Math.Max(0, LossPerMinute * (100 + stat("rage_decay_speed_+%")) / 100) / 60.0;

    /// <summary>How long a gain or damage taken holds the loss off (virtual_rage_loss_delay_ms, 0x1427d6b00).</summary>
    public static double LossDelaySeconds(Func<string, int> stat) =>
        Math.Max(0, (LossDelayMs + stat("rage_loss_delay_ms_+")) * 100 / Math.Max(1, 100 + stat("rage_loss_delay_recovery_rate_+%"))) / 1000.0;

    /// <summary>The Rage regenerated in a minute (virtual_rage_regeneration_rate_per_minute, 0x1427d6920), without what
    /// life, mana and sprinting would add to it. Primal Hunger: 15 for each Rage spent in the last four seconds, a base value
    /// as the others (total_base_rage_regeneration_rate_per_minute, 0x1427d6680).</summary>
    public static int RegenerationPerMinute(Func<string, int> stat, int maximum, int spentRecently = 0)
    {
        int rate = stat("mana_regeneration_rate_modifiers_apply_to_rage_regeneration") != 0 ? stat("mana_regeneration_rate_+%") : 0;
        return Math.Max(0, (stat("base_rage_regeneration_per_minute") + stat("base_rage_regeneration_rate_per_minute_%") * maximum / 100
            + (stat("keystone_druidic_rage") != 0 ? 15 * spentRecently : 0)) * (100 + rate) / 100);
    }

    /// <summary>The Rage its effects count with (effective_rage_for_per_rage_effects, client 1.0.1 0x1427d2490): the Rage times 100 and the
    /// increases, the blades' among them. Open: the calculator multiplies the increases alone with Restraint's factor, which then does nothing without
    /// any; here it is a factor of the whole, as its text says ("30% less effects of Rage").</summary>
    public static int Effective(Func<string, int> stat, int rage) => stat("keystone_druidic_rage") != 0 ? 0
        : (int)(rage * (float)(Math.Max(0, 100 + stat("master_at_arms_restraint_rage_effect_+%_final")) / 100f)
            * (Math.Max(0, 100 + stat("rage_effect_+%") + stat("rage_effect_+%_per_blade_pillar_in_presence") * stat(Blades)) / 100f)
            * Math.Max(0, (100 + stat("ascendancy_martial_artist_rage_effect_+%_final")) / 100f));

    internal const string Blades = "number_of_blade_pillars_in_presence";

    /// <summary>A stat the client works out from the effective Rage (0x1427be500 to 0x1427bf120: each needs a maximum above 0,
    /// which the player always has); null for another. <paramref name="stat"/> has current_rage too.</summary>
    public static int? FromRage(string name, Func<string, int> stat)
    {
        int Rage() => Effective(stat, stat("current_rage"));
        return name switch
        {
            "attack_damage_+%_final_from_rage" => Rage(),
            "attack_speed_+%_from_rage" => Rage() * stat("attack_speed_+%_per_rage") + Rage() / 2 * stat("attack_speed_+%_per_2_rage"),
            "spell_damage_+%_from_rage" => Rage() * stat("spell_damage_+%_per_rage"),
            "spell_damage_+%_final_from_rage" => Rage() / 2 * stat("ascendancy_shaman_spell_damage_+%_final_per_2_rage"),
            "fire_damage_+%_from_rage" => Rage() * stat("fire_damage_+%_per_rage"),
            "cold_damage_+%_from_rage" => Rage() * stat("cold_damage_+%_per_rage"),
            "lightning_damage_+%_from_rage" => Rage() * stat("lightning_damage_+%_per_rage"),
            _ => null,
        };
    }
}

/// <summary>
/// The player's Rage (KeywordPopups Rage; <see cref="RagePoe2"/>): 1 % more attack damage each, at most 30, one lost every
/// 0.2 s once neither a gain nor damage taken came for 4 s. The client keeps the amount in the Life component's fourth pool
/// (0x1cf) and works out what it does from the stat current_rage; the server sends both.
/// Ours: Rage is whole, a rest of a gain, a loss or regeneration waits until it makes one; a dead player has none. Inferred: a
/// point regenerated is Rage gained, so it holds the loss off (Eternal Rage's first level gives one every 4 s, the pause's length;
/// without this its last level would do no more than balance the loss).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal int _rage;
    private double _rageRest, _rageHeldUntil, _rageHitAt = double.NegativeInfinity, _rageFrom = double.NaN, _rageRegained, _rageGainedAt = double.NegativeInfinity;

    /// <summary>The player's Rage now.</summary>
    public int CurrentRage { get { lock (_lock) return _rage; } }

    /// <summary>The most Rage the player can have now.</summary>
    public int MaximumRage { get { lock (_lock) return MaximumRageLocked(); } }

    private int RageStat(string id) => id == RagePoe2.Blades ? BladesInPresence(observationTime) : PassiveStatBag().GetValueOrDefault(id);

    private int MaximumRageLocked() => RagePoe2.Maximum(RageStat, MainHand?.ClassName is "One Hand Axe" or "Two Hand Axe", shapeshifted: Shapeshifted, gloryRecently: _glorySkills.Within(20, observationTime) > 0);

    /// <summary>Gives the player Rage. <paramref name="fromHit"/>: a hit of the player's caused it, which counts once every
    /// half second (<see cref="RagePoe2.HitSeconds"/>).</summary>
    internal IEnumerable<byte[]> GainRage(double amount, double now, bool fromHit = false)
    {
        if (amount <= 0 || _playerLife <= 0 || RageStat("cannot_gain_rage") != 0 || RageStat("base_cannot_gain_rage") != 0 || _valour > 0 || ChannelBarsRage) return [];   // "While you have Valour, you may not gain Rage"
        if (fromHit)
        {
            if (now - _rageHitAt < RagePoe2.HitSeconds - 1e-9) return [];
            _rageHitAt = now;
            if (ChargeRandom.Next(100) < RageStat("gain_max_rage_on_rage_gain_from_hit_%_chance")) amount = MaximumRageLocked();
        }
        HoldRage(now);
        _rageGainedAt = now;
        return [.. AddRage(amount, now), .. RageCrowdsDarkness(now)];
    }

    /// <summary>Takes Rage from the player when there is as much; false and nothing taken otherwise.</summary>
    internal bool SpendRage(int amount, double now, List<byte[]> sent)
    {
        if (amount > _rage) return false;
        sent.AddRange(SetRage(_rage - amount, now));
        if (amount > 0) _rageSpent.Add((now, amount));
        sent.AddRange(BearSpentRage(amount, now));
        sent.AddRange(ProwessOfRage(amount, now));
        return true;
    }

    // What was spent, for "per {0} Rage spent Recently".
    private readonly List<(double At, int Amount)> _rageSpent = [];

    private int RageSpentRecently(double now)
    {
        _rageSpent.RemoveAll(s => s.At <= now - RecentlySeconds);
        return _rageSpent.Sum(s => s.Amount);
    }

    /// <summary>Tests: Rage given at once.</summary>
    internal void GainRageNow(int amount, double now) { lock (_lock) _ = GainRage(amount, now).Count(); }

    // Damage taken holds the loss off, as a gain does.
    private void HoldRage(double now)
    {
        _rageHeldUntil = now + RagePoe2.LossDelaySeconds(RageStat);
        _rageRest = Math.Max(0, _rageRest);   // a loss begun starts anew
    }

    private IEnumerable<byte[]> AddRage(double amount, double now)
    {
        double all = _rageRest + amount;
        int whole = (int)Math.Truncate(all + Math.Sign(all) * 1e-9), maximum = MaximumRageLocked();
        _rageRest = all - whole;
        int next = Math.Clamp(_rage + whole, 0, maximum);
        // "Excess Rage gained" is Walking Calamity's Glory.
        if (whole > 0 && _rage + whole - maximum is > 0 and var excess) GainGloryFrom(GloryPerExcessRage, Math.Min(excess, whole) / 100.0, now);
        bool full = next == maximum && _rage < maximum;
        if (next == maximum && _rageRest > 0 || next == 0 && _rageRest < 0) _rageRest = 0;
        var sent = SetRage(next, now);
        return full ? [.. sent, .. RageFull(now)] : sent;
    }

    private IEnumerable<byte[]> SetRage(int rage, double now)
    {
        if (rage == _rage) return [];
        int maximum = MaximumRageLocked();
        bool full = _rage >= maximum != rage >= maximum;
        _rage = rage;
        ForgetCombatStats();
        measure?.Emit("pool", now, null, PlayerId, new { pool = "rage", after = _rage });
        byte[][] sent = [InstanceCombatPoe2.LifeUpdate(PlayerId, _rage, RagePoe2.Pool), .. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(RagePoe2.CurrentStat, _rage)])];
        // A skill's time is in its record: only with speed for Rage does it change, or as the maximum is reached or left (Rage III).
        bool speed = full || RageStat("attack_speed_+%_per_rage") != 0 || RageStat("attack_speed_+%_per_2_rage") != 0;
        return speed ? [.. sent, .. PassiveSkillRecordsChanged()] : sent;
    }

    private IEnumerable<byte[]> RageTick(double now)
    {
        double from = double.IsNaN(_rageFrom) ? now : _rageFrom;
        _rageFrom = now;
        if (_playerLife <= 0) { _rageRest = _rageRegained = 0; return SetRage(0, now); }
        int maximum = MaximumRageLocked();
        var sent = new List<byte[]>();
        if (!ChannelBarsRage) _rageRegained += RagePoe2.RegenerationPerMinute(id => RageStat(id) + (id == "base_rage_regeneration_per_minute" ? CalamityRage(now) : 0), maximum, RageSpentRecently(now)) / 60.0 * (now - from);
        if ((int)(_rageRegained + 1e-9) is > 0 and var regained)
        {
            _rageRegained = Math.Max(0, _rageRegained - regained);
            HoldRage(now);
            _rageGainedAt = now;
            sent.AddRange(AddRage(regained, now));
        }
        double change = 0;
        if (_rage > 0 && FlaskDuring("local_flask_no_inherent_rage_loss_during_effect") == 0) change -= RagePoe2.LossPerSecond(RageStat) * Math.Max(0, now - Math.Max(from, _rageHeldUntil));
        sent.AddRange(change != 0 ? AddRage(change, now) : _rage > maximum ? SetRage(maximum, now) : []);
        return sent;
    }

    // The attack speed for Rage in the summed stats, where the skills' times read it (a skill's record has it, as the client
    // works a skill's time out of the record alone). The damage is worked out in Poe2OffenceStats.
    private void AddRageSpeed(Dictionary<string, int> stats)
    {
        if (_rage > 0 && _rage >= RagePoe2.Maximum(id => stats.GetValueOrDefault(id), MainHand?.ClassName is "One Hand Axe" or "Two Hand Axe", Shapeshifted, gloryRecently: false))
            stats[SupportsPoe2.AtMaximumRage] = 1;
        if (_rage > 0 && RagePoe2.FromRage("attack_speed_+%_from_rage", id => stats.GetValueOrDefault(id)) is > 0 and var speed)
            stats["attack_speed_+%"] = stats.GetValueOrDefault("attack_speed_+%") + speed;
    }

    // A landed attack hit: of a skill that says so (Maul, Fury of the Mountain), and the player's own "Gain {0} Rage on Melee Hit"
    // (gain_x_rage_on_hit, 0x1427be0d0: one sum), with an axe, after a consumed Frenzy Charge.
    private IEnumerable<byte[]> RageOnAttackHit(AttackUse use, bool melee, bool bleeding, double now)
    {
        int gained = SkillStatBag(use.SkillId).GetValueOrDefault("gain_x_rage_on_attack_hit") + StrikingHandLocal("local_gain_X_rage_on_hit") + RageOfSupports(use.SkillId, melee, bleeding);
        if (melee && Poe2PassiveStats.Enabled)
            gained += RageStat("gain_x_rage_on_melee_hit") + (WeaponWord == "axe" ? RageStat("gain_x_rage_on_hit_with_axes") : 0)
                + (BladesInPresence(now) > 0 ? RageStat("gain_x_rage_on_melee_hit_while_buried_blade_in_presence") : 0)
                + (ChargesConsumed(ChargeTypePoe2.Frenzy, RecentlySeconds, now) > 0 ? RageStat("gain_x_rage_on_melee_hit_if_consumed_frenzy_charge_recently") : 0);
        if (Poe2PassiveStats.Enabled) gained += RageStat("base_gain_x_rage_on_hit");
        return gained > 0 ? GainRage(gained, now, fromHit: true) : [];
    }

    // "Gain {0} Rage when Hit by an Enemy", "when you use a Life Flask", "when you summon a Totem", "when your Hit Ignites a target".
    private IEnumerable<byte[]> RageFor(string stat, double now, bool fromHit = false) =>
        Poe2PassiveStats.Enabled && RageStat(stat) is > 0 and var gained ? GainRage(gained, now, fromHit) : [];
}
