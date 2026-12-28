using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ascendancy nodes that hold a state on the player or on the enemies about it (build 27491293; the texts are the nodes',
/// the numbers the nodes' stats and KeywordPopups'):
/// <list type="bullet">
/// <item>Necromantic Conduit: Unholy Might while not on Low Mana, 5 % of the maximum mana lost a second;</item>
/// <item>Apex of the Moment and Turning of the Seasons: enemies in the presence are slowed, or have Exposure;</item>
/// <item>Judge, Jury, and Executioner: Decimating Strike;</item>
/// <item>Eternal Life, Price of Power, Furious Wellspring's Rage cost, the overflowing leech.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>KeywordPopups UnholyMight: "grants 30% of all damage as extra Chaos Damage".</summary>
    public const int UnholyMightPercent = 30;

    // Blackened Heart, "{0}% increased Magnitude of Unholy Might Buffs you grant per 100 maximum Mana" (0x1427d99b3: whole hundreds).
    private int UnholyMightGranted => UnholyMightPercent * (100 + BagStat("base_unholy_might_granted_magnitude_+%") + BagStat("unholy_might_granted_magnitude_+%_per_100_maximum_mana") * (_maximumMana / 100)) / 100;

    private const string UnholyMightBuff = "unholy_might", PresenceSlowStat = "ascendancy_chronomancer_apex_of_the_moment_base_slow_aura_value",
        PresenceSlowBuff = "chronomancer_aura_slow", PresenceExposureStat = "enemies_in_presence_have_exposure";

    private bool _unholyMight;
    private double _ascendancyFrom = double.NaN, _manaLossDue;
    private readonly HashSet<int> _slowedInPresence = [], _exposedInPresence = [];

    // A stat of the player's, from the kept sum (asked for every monster of a frame).
    private int BagStat(string id) => Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault(id) : 0;

    private bool InPresence(int i, double now) => Distance(MonsterCell(i, now), Walk.Look(now)) <= PresenceCells();

    private IEnumerable<byte[]> AscendancyStatesTick(double now)
    {
        double passed = double.IsNaN(_ascendancyFrom) ? 0 : Math.Max(0, now - _ascendancyFrom);
        _ascendancyFrom = now;
        // "Lose {0}% of maximum Mana per Second" (a minute's percent), not less than nothing; before the state it decides.
        if (BagStat("mana_degeneration_%_per_minute_not_in_grace") is > 0 and var percent && _playerLife > 0 && !InScene(now))
        {
            _manaLossDue += _maximumMana * percent / 100.0 / 60 * passed;
            int lost = Math.Min(_playerMana, (int)(_manaLossDue + 1e-9));
            _manaLossDue -= (int)(_manaLossDue + 1e-9);
            if (lost > 0)
            {
                _playerMana -= lost;
                measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "mana", cause = "degeneration", before = _playerMana + lost, after = _playerMana, maximum = _maximumMana });
                yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
            }
        }
        // The client's one flag of the two (0x1427d9a40).
        bool might = _playerLife > 0 && (BagStat("grant_unholy_might_to_self_while_not_on_low_mana") != 0 && !PlayerOnLowMana || BagStat("have_unholy_might") != 0);
        if (might != _unholyMight)
        {
            _unholyMight = might;
            ForgetCombatStats();
            foreach (var m in might ? ApplyBuff(PlayerId, UnholyMightBuff, double.PositiveInfinity, now) : PlayerUnholyMight(now) ? ApplyBuff(PlayerId, UnholyMightBuff, _unholyMightUntil - now, now)
                : [.. RemoveBuff(PlayerId, UnholyMightBuff), .. ShowCommandMight(now)]) yield return m;
        }
        foreach (var m in PresenceStates(now)) yield return m;
        foreach (var m in StolenSightTick(now)) yield return m;
        foreach (var m in AscendancyRulesTick(now)) yield return m;
    }

    /// <summary>KeywordPopups StolenSight: 20 % more accuracy and evasion rating and 30 % increased critical hit chance; "Modifiers to
    /// Magnitude of Blind you inflict also apply to Stolen Sight".</summary>
    public const int StolenSightCriticalPercent = 30;
    private const string StolenSightBuff = "stolen_sight", StolenSightEvasion = "evasion_rating_+%_final_from_stolen_sight";

    // "You have Stolen Sight while a Blinded enemy is in your Presence".
    private IEnumerable<byte[]> StolenSightTick(double now)
    {
        bool has = BagStat("you_have_stolen_sight_while_blind_enemy_in_your_presence") != 0 && _playerLife > 0
            && Enumerable.Range(0, _monsters.Count).Any(i => MonsterAlive(i) && MonsterBlinded(i, now) && InPresence(i, now));
        if (!has) return HasBuff(PlayerId, StolenSightBuff, now) ? [.. RemoveBuff(PlayerId, StolenSightBuff), .. GiveSpiritStats(StolenSightBuff, now)] : [];
        int more = (int)Math.Round(BlindMagnitude(now), MidpointRounding.AwayFromZero);
        int critical = (int)Math.Round(StolenSightCriticalPercent * BlindMagnitude(now) / BlindPercent, MidpointRounding.AwayFromZero);
        var given = GiveSpiritStats(StolenSightBuff, now, ("accuracy_rating_+%_final_from_stolen_sight", Poe2Build.Stat(0x7235), more),
            (StolenSightEvasion, Poe2Build.Stat(0x7236), more), ("critical_strike_chance_+%", 0x220, critical));
        return HasBuff(PlayerId, StolenSightBuff, now) && !given.Any() ? []
            : [.. ApplyBuff(PlayerId, StolenSightBuff, double.PositiveInfinity, now, values: [more, more, critical]), .. given];
    }

    // The buffs of the presence's slow and Exposure on the enemies that came in or went out.
    private IEnumerable<byte[]> PresenceStates(double now)
    {
        bool slows = BagStat(PresenceSlowStat) != 0, exposes = BagStat(PresenceExposureStat) != 0;
        if (!slows && !exposes && _slowedInPresence.Count == 0 && _exposedInPresence.Count == 0) yield break;
        for (int i = 0; i < Math.Min(_monsters.Count, _monsterStates.Length); i++)
        {
            bool near = MonsterAlive(i) && InPresence(i, now);
            if (slows && near ? _slowedInPresence.Add(i) : _slowedInPresence.Remove(i) && !(slows && near))
                foreach (var m in slows && near ? ApplyBuff(MonsterId(i), PresenceSlowBuff, double.PositiveInfinity, now) : RemoveBuff(MonsterId(i), PresenceSlowBuff)) yield return m;
            if (exposes && near ? !_exposedInPresence.Add(i) : !_exposedInPresence.Remove(i)) continue;
            foreach (var (type, buff) in ExposureBuffs)
            {
                // One inflicted for a time comes to the front again where the presence's ends.
                double left = exposes && near ? double.PositiveInfinity : _exposed.TryGetValue((i, type, false), out var own) ? own.Until - now : 0;
                foreach (var m in left > 0 && MonsterAlive(i) ? ApplyBuff(MonsterId(i), buff, left, now, values: [ExposureOf(i, type, elemental: false, now)]) : RemoveBuff(MonsterId(i), buff)) yield return m;
            }
        }
    }

    // The share of its action speed the presence's slow leaves the i-th monster.
    private double PresenceSlowMore(int i, double now) =>
        BagStat(PresenceSlowStat) is < 0 and var slow && InPresence(i, now) ? 1 + slow / 100.0 * MonsterSlowShare(i) : 1;

    /// <summary>KeywordPopups DecimatingStrike: "between 5% and 30% of Life".</summary>
    public const int DecimatingLeast = 5, DecimatingMost = 30;

    // "Opening Blows remove between 5% and 30% of Life, in addition to the damage of the Hit": of the maximum, a whole percent
    // (both inferred); removed, so nothing mitigates it and no energy shield takes it.
    // Inferred: what it takes, and a cull by a node (CullsByNode), goes past the monster's energy shield, as it is of the life.
    private IEnumerable<byte[]> DecimatingStrike(int i, int before, double now)
    {
        if (_hitBy is not null || BagStat("decimating_strike") == 0 || !MonsterAlive(i)) return [];
        if (!OpeningBlow(i, before)) return [];
        int full = Math.Max(1, (int)_monsters[i].Object.Life);
        int removed = (int)((long)full * CombatRandom.Next(DecimatingLeast, DecimatingMost + 1) / 100);
        return removed <= 0 ? [] : DamageMonster(i, removed, now, mitigated: true, pastShield: true, kill: true);
    }

    // Pitiless Killer, "Culling Strike": every hit of the player's, by the life before it.
    private bool CullsByNode(int i, int before, double now) => _hitBy is null && BagStat("kill_enemy_on_hit_if_under_10%_life") != 0
        && SkillModifiers.InCullRange((int)(_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity), before / (double)SpellMaximumLife(i), CullThreshold(i, now));

    // After each hit of the player's, of an attack or a spell, supported or not.
    private IEnumerable<byte[]> KillingNodes(int i, int before, double now) =>
        [.. LifeOnOpeningBlow(i, before), .. KillsOutright(i, before, now), .. OpeningBlowCrushes(i, before, now)];

    // "Opening Blows Crush targets" (Pale Sovereign's Demand's Lesser Impact Affinity): Crushed for its 4 seconds, after the hit itself as every Crush on Hit (inferred).
    private IEnumerable<byte[]> OpeningBlowCrushes(int i, int before, double now) =>
        _hitBy is null && BagStat("opening_blows_crush_targets") != 0 && MonsterAlive(i) && OpeningBlow(i, before) ? CrushMonster(i, CrushedSeconds, now) : [];

    private IEnumerable<byte[]> KillsOutright(int i, int before, double now) =>
        (SpendsReapersTouch(i, now) | CullsByNode(i, before, now) | KillstreakCulls(i, before, now)) && MonsterAlive(i)
            ? [.. DamageMonster(i, _monsterLife[i], now, mitigated: true, pastShield: true, kill: true), .. OnCull(i, now)] : DecimatingStrike(i, before, now);

    // Eternal Life, "Your Life cannot change while you have Energy Shield": the shield left after a hit's own share of it.
    private bool LifeHeld => _playerEnergyShield > 0 && BagStat("your_life_cannot_change_while_you_have_energy_shield") != 0;

    // Price of Power, "Spells which do not already consume Power Charges consume a Power Charge if able to deal {0}% more Damage":
    // the client reads it with the supports' charges at the action's start (0x141d819e5) and works the damage out from
    // damage_+%_final_from_lich_ascendancy_consuming_power_charge, a value the server gives.
    private const string LichCharge = "ascendancy_lich_spells_consume_power_charges_for_spell_damage_+%_final",
        LichChargeDamage = "damage_+%_final_from_lich_ascendancy_consuming_power_charge";
    private readonly HashSet<uint> _lichCharged = [];

    private IEnumerable<byte[]> ConsumeLichCharge(uint skillId, double now)
    {
        _lichCharged.Remove(skillId);
        if (BagStat(LichCharge) == 0 || GemOf(skillId) is not { } g || g.Gem.Effect?.Is("Spell") != true) return [];
        if (SkillChargesPoe2.ConsumedBy(SkillStatBag(skillId).Keys.Where(k => k != LichCharge)).ContainsKey(ChargeTypePoe2.Power)) return [];
        var sent = ConsumeCharges(ChargeTypePoe2.Power, 1, now, out int taken);
        if (taken > 0) _lichCharged.Add(skillId);
        return sent;
    }

    // Furious Wellspring, "Skills have +5 to Rage cost": no use without it.
    // The general cost increases and efficiencies and the Rage cost's own efficiency count on it (0x1427d3573).
    private int AddedRageCost(uint skillId) => BagStat("natures_sustenance_added_rage_cost") is > 0 and var added && GemModifiers(skillId) is var m
        ? (int)Math.Round(added * Math.Max(0, 1 + m.CostIncrease / 100.0) * m.SupportCostFinal / Math.Max(0.01, 1 + (m.CostEfficiency + BagStat(ChannelCostPoe2.RageEfficiency)) / 100.0), MidpointRounding.AwayFromZero) : 0;
}
