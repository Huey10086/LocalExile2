using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What passive nodes make of a flask's use: Guard, Onslaught and infusions from it, one pool's recovery that is the other's too, a cost
/// paid with life, and the charges of nearly empty mana flasks. The amounts are the nodes' texts; no calculator of the client reads these.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ChargesBelowTen = "mana_flasks_generate_x_charges_per_minute_while_below_10_charges";

    private IEnumerable<byte[]> FlaskUseGives(Poe2FlaskRules.Use use, Dictionary<string, int> stats, double now)
    {
        if (!Poe2PassiveStats.Enabled) yield break;
        // "Life Flasks applied to you grant Guard for 4 seconds equal to {0}% of the Life Recovery they apply".
        if (use.Life > 0 && S(stats, "gain_%_of_total_life_recovery_as_guard_for_4_seconds_on_life_flask_use") is > 0 and var guard)
            foreach (var m in GainGuard((int)(use.Life * guard / 100), 4, now)) yield return m;
        foreach (var m in GrantOnslaught(S(stats, "onslaught_for_X_ms_on_flask_use") / 1000.0, now)) yield return m;
        // "{0}% chance to gain a random Elemental Infusion when you use a Mana Flask".
        if (use.Mana > 0 && Roll(S(stats, "gain_random_infusion_on_mana_flask_use_%_chance")))
            foreach (var m in GainInfusion(new[] { InfusionPoe2.Fire, InfusionPoe2.Cold, InfusionPoe2.Lightning }[ChargeRandom.Next(3)], 1, now)) yield return m;
    }

    // KeywordPopups Onslaught: "20% increased Skill Speed and 10% increased movement speed".
    private IEnumerable<byte[]> GrantOnslaught(double seconds, double now) => seconds <= 0 ? []
        : GrantSupportBuff(0, "onslaught", seconds, now, ("skill_speed_+%", Poe2Build.Stat(19624), 20), ("base_movement_velocity_+%", 173, 10));

    // "{0}% of Life Recovery from Flasks also applies to Mana", and the other way round.
    private IEnumerable<byte[]> FlaskAlsoRecovers(byte pool, double amount, Dictionary<string, int> stats)
    {
        bool life = pool == InstanceCombatPoe2.LifePool;
        int share = S(stats, life ? "life_recovery_from_flasks_also_recovers_mana_%" : "mana_recovery_from_flasks_also_recovers_life_%");
        if (share <= 0 || amount <= 0 || !life && !Poe2PassiveStats.LifeRecoveryAllowed(stats)) return [];
        return RecoverPlayer(life ? InstanceCombatPoe2.ManaPool : InstanceCombatPoe2.LifePool, amount * share / 100, "flask");
    }

    // "{0}% of Skill Mana costs Converted to Life Costs if you've used a Life Flask in the past 8 seconds": of what is to be paid now.
    private int LifeFlaskPaysMana(double mana) => observationTime - _lifeFlaskAt < 8
        ? (int)Math.Round(mana * Math.Min(100, S(PassiveStatBag(), "skill_mana_costs_converted_to_life_costs_%_if_used_life_flask_in_past_8_seconds")) / 100.0, MidpointRounding.AwayFromZero) : 0;

    // "Mana Flasks gain {0} charges per Second while they have less than 10 charges" (the stat's own number is per minute).
    private List<byte[]> ManaFlasksBelowTen(double minutes, Dictionary<string, int> stats) => S(stats, ChargesBelowTen) is not (> 0 and var perMinute) ? []
        : AddFlaskCharges((kind, local) => kind == Poe2FlaskRules.Kind.Mana ? perMinute * minutes * Poe2FlaskRules.ChargeGainFactor(kind, local, stats) : 0, below: 10);

    /// <summary>Tests: a flask's charges, and those it is to have.</summary>
    internal int FlaskCharges(int slot) { lock (_lock) return _flasks.Items.First(f => f.X == slot).Item.Charges; }
    internal void SetFlaskCharges(int slot, int charges)
    {
        lock (_lock) { var f = _flasks.Items.First(f => f.X == slot); _flasks.Replace(f.Id, f.Item with { Charges = charges }); }
    }

    /// <summary>Whether the player has a buff (BuffDefinitions Id) now.</summary>
    internal bool HasPlayerBuff(string id, double now) { lock (_lock) return HasBuff(PlayerId, id, now); }

    // Whether a life flask on the belt has the charges for a use ("while you have no Life Flask uses left").
    private bool LifeFlaskUsable() => _flasks.Items.Any(e => _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { Flask: { } flask } type
        && Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Life
        && e.Item.Charges >= Poe2FlaskRules.ChargesPerUse(flask, LocalFlaskStats(e.Item, type), S(PassiveStatBag(), "flask_charges_used_+%")));
}
