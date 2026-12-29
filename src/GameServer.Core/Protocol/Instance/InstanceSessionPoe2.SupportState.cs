using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What a support's "more" can ask of the player and of the skill's use, for hits and for damage over time: a charge held
// (Charge Inhibitor), the seconds of a channel (Burgeon), the time since a dodge roll or a travel skill (Stoicism), the
// elements of the skills used (Rising Tempest), the bolts reloaded (Fresh Clip, Rapid Clip) and the corpses the use consumed
// (Profanity). And Critical Weakness, which Find Weakness puts on a monster.
public sealed partial class InstanceSessionPoe2
{
    // The channel in use or the last one: when it began, and when it ended (null: still on).
    private (uint Skill, double From, double? Until)? _channel;
    private double _noFearFrom;     // since when Stoicism builds up
    private readonly Dictionary<string, double> _elementUsedAt = [];
    private readonly Dictionary<uint, List<(double At, int Bolts)>> _boltsReloaded = [];
    private readonly Dictionary<uint, int> _corpsesConsumed = [];   // by the skill's last use

    private static readonly string[] ElementTypes = ["Fire", "Cold", "Lightning"];

    // The player starts an action of the skill (StartPlayerAction).
    private void NoteActionOf(uint skillId, double now)
    {
        if (HandSkillOf(skillId) is { } command && command.Effect.Effect.Is("CommandsMinions")) _commandUsedAt[command.Effect.Effect.Id] = now;
        if (GemOf(skillId) is not { } g) return;
        NoteStunBuildup(skillId, now);
        if (g.Gem.Effect.Is("Spell"))
        {
            _spellCastAt[g.Gem.Effect.Id] = now;
            SpellCastChangesSpeed(now);
        }
        SpendMovedDistance(skillId, now);
        BeginRunningCost(skillId, _timed is { } channel && channel.Skill == skillId ? channel.Start : now);
        foreach (string element in ElementTypes) if (g.Gem.Effect.Is(element)) _elementUsedAt[element] = now;
        if (g.Gem.Effect.Is("Travel")) _noFearFrom = now;
        NoteUseOf(skillId, g.Gem, now);
        if (g.Gem.Effect.Is("Channel") && !(_channel is { Until: null } on && on.Skill == skillId)) _channel = (skillId, now, null);
    }

    private readonly Dictionary<string, double> _spellCastAt = [];     // by the spell, its last cast

    // Shifting Rapid Casting: "{0}% increased Cast Speed for each different Spell you've Cast in the last eight seconds", beside the
    // skill's other increases (the client's cast speed: Poe2OffenceConditions100). The casts before this one count.
    private double ShiftingSpeed(uint skillId)
    {
        var m = GemModifiers(skillId);
        int more = ShiftingIncrease(m, observationTime);
        return more == 0 ? 1 : Math.Max(0.01, 1 + (m.CastSpeedIncrease + more) / 100.0) / Math.Max(0.01, 1 + m.CastSpeedIncrease / 100.0);
    }

    private const string SpeedPerSpell = "support_cast_speed_+%_per_num_unique_spells_cast_in_last_8_seconds";
    private const double SpellsCountFor = 8;

    private int ShiftingIncrease(SkillModifiers m, double now) =>
        m.Stat(SpeedPerSpell) is not 0 and var each ? each * _spellCastAt.Values.Count(at => now - at <= SpellsCountFor) : 0;

    // The client times a cast by the record's combined_cast_speed_+% alone (InstanceGemsPoe2.CastTimeStats) and does not count the spells: the
    // records follow the count, now for the next cast and when this one no longer counts.
    private void SpellCastChangesSpeed(double now)
    {
        if (!AskedOfSupports(SpeedPerSpell)) return;
        _stormMessages.AddRange(PassiveSkillRecordsChanged());
        Schedule(now + SpellsCountFor + 0.001, _ => PassiveSkillRecordsChanged());
    }

    private GrantedSkillPoe2 WithShiftingSpeed(GrantedSkillPoe2 record)
    {
        var m = GemModifiers(record.Id);
        if (ShiftingIncrease(m, observationTime) is not (not 0 and var more) || record.Stats?.Any(s => s.Key == InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat) != true) return record;
        uint key = InstanceGemsPoe2.CombinedCastSpeedStat;
        return record with { Stats = [.. record.Stats.Where(s => s.Key != key), (key, m.CastSpeedIncrease + more)] };
    }

    private readonly Dictionary<uint, int> _shotsFired = [];           // by the skill, up to its next Charged Shot

    // Charged Shots: "Every {0} shot with Supported Skills is a Charged Shot", which recovers its share of the mana cost and gains
    // lightning damage: the percent, 0 for another shot. A use is one shot, whatever it fires (ours).
    private int ChargedShotGain(uint skillId, SkillModifiers m, double now)
    {
        if (m.Stat("support_charged_shots_applies_every_X_shots") is not (> 0 and var every)) return 0;
        if ((_shotsFired[skillId] = _shotsFired.GetValueOrDefault(skillId) + 1) < every) return 0;
        _shotsFired[skillId] = 0;
        if (m.Stat("support_charged_shots_recover_%_mana_cost_on_use") is > 0 and var back && GemCombat(skillId) is { Mana: > 0 } combat)
            _stormMessages.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, Poe2PassiveStats.Costs(PassiveStatBag(), combat).Mana * back / 100.0));
        return m.Stat("support_charged_shots_%_damage_to_gain_as_lightning");
    }

    // A channel ends when its skill is held no longer (or with a stun or a freeze: InterruptActions).
    private void ChannelTick(double now)
    {
        if (_held?.SkillId != _channel?.Skill && _fuelBurn?.SkillId != _channel?.Skill) EndChannel(now);
        OverchannelTick(now);
        ResolveTick(now);
    }

    private void EndChannel(double now)
    {
        if (_channel is not { Until: null } on) return;
        _channel = on with { Until = now };
        EndUseWay(on.Skill, now);
    }

    // The whole seconds the skill is channelled, or was (the client's channelling_seconds and was_channelled_for_seconds, of
    // which 0x1426b9b63 takes the larger).
    private int ChannelledSeconds(uint skillId, double now) => _channel is { } c && c.Skill == skillId ? (int)((c.Until ?? now) - c.From + 1e-6) : 0;

    /// <summary>The most Stoicism adds (percent): its text says "up to 20%" where the stat's name says 30.</summary>
    public const int StoicismMost = 20;

    // The conditions of the skill's use and of the player that `m`'s "more" ask for now.
    private void AddStateConditions(HitConditionsPoe2 conditions, SkillModifiers m, uint skillId, double now)
    {
        if (m.More.All(x => x.Condition is null)) return;
        // A "more" per something with a most: as often as the most allows.
        static double Most(double times, int most, int each) => each == 0 || most <= 0 ? times : Math.Min(times, most / (double)Math.Abs(each));
        int Bolts(double seconds) => _boltsReloaded.GetValueOrDefault(skillId)?.Where(b => now - b.At <= seconds).Sum(b => b.Bolts) ?? 0;
        foreach (string condition in m.More.Select(x => x.Condition).OfType<string>().Distinct())
            conditions.Add(condition, condition switch
            {
                SupportsPoe2.Conditions.HasCharge => Enum.GetValues<ChargeTypePoe2>().Any(t => _charges.Count(t, now) > 0) ? 1 : 0,
                SupportsPoe2.Conditions.UserHighMana => _playerMana > _maximumMana * 0.9 ? 1 : 0,
                SupportsPoe2.Conditions.HasInfusion => _infusions.Any(n => n > 0) ? 1 : 0,
                SupportsPoe2.Conditions.HasFireInfusion => _infusions[(int)InfusionPoe2.Fire] > 0 ? 1 : 0,
                SupportsPoe2.Conditions.HasColdInfusion => _infusions[(int)InfusionPoe2.Cold] > 0 ? 1 : 0,
                SupportsPoe2.Conditions.HasLightningInfusion => _infusions[(int)InfusionPoe2.Lightning] > 0 ? 1 : 0,
                SupportsPoe2.Conditions.ChannelledSeconds => Most(ChannelledSeconds(skillId, now), m.Stat("support_channelling_damage_cap"),
                    m.Stat("support_chanelling_damage_+%_final_per_second_channelling")),
                SupportsPoe2.Conditions.NoFearSeconds => Most((int)(now - _noFearFrom), StoicismMost, m.Stat("support_no_fear_damage_+%_final_per_second_up_to_30%")),
                SupportsPoe2.Conditions.ElementsUsed8 => _elementUsedAt.Values.Count(at => now - at <= 8),
                SupportsPoe2.Conditions.BoltsReloaded4 => Bolts(4),
                SupportsPoe2.Conditions.BoltsReloaded8 => Bolts(8),
                SupportsPoe2.Conditions.CorpsesConsumed => _corpsesConsumed.GetValueOrDefault(skillId),
                SupportsPoe2.Conditions.CorpseConsumed => _corpsesConsumed.GetValueOrDefault(skillId) > 0 ? 1 : 0,
                SupportsPoe2.Conditions.StunBuildup => _actedWithStunBuildup.Contains(skillId) ? 1 : 0,
                SupportsPoe2.Conditions.Enraged => _enraged.Contains(skillId) ? 1 : 0,
                SupportsPoe2.Conditions.ComboExpended => _comboSpent.GetValueOrDefault(skillId),
                SupportsPoe2.Conditions.ComboFinisher => ComboNeeded(skillId) > 0 ? 1 : 0,
                SupportsPoe2.Conditions.Momentum => HasMomentum(m, skillId, now) ? 1 : 0,
                SupportsPoe2.Conditions.MinionPact => _minionPacts.Contains(skillId) ? 1 : 0,
                SupportsPoe2.Conditions.Overchannel => Overchannelled(m, skillId, now) ? 1 : 0,
                SupportsPoe2.Conditions.WeaponSetOne => UsedInSet(skillId) == 1 ? 1 : 0,
                SupportsPoe2.Conditions.WeaponSetTwo => UsedInSet(skillId) == 2 ? 1 : 0,
                SupportsPoe2.Conditions.CommandsUsed15 => _commandUsedAt.Values.Count(at => now - at <= 15),
                SupportsPoe2.Conditions.CooldownSkillsUsed8 => _cooldownSkillAt.Values.Count(at => now - at <= 8),
                SupportsPoe2.Conditions.LifeFlaskUsed8 => now - _lifeFlaskAt < 8 ? 1 : 0,
                SupportsPoe2.Conditions.TasalioStacks => _tasalio,
                _ => 0,
            });
    }

    // The conditions of a skill's damage over time: those of the player and the use, not a hit's.
    private HitConditionsPoe2 StateConditions(SkillModifiers m, uint skillId, double now)
    {
        var conditions = new HitConditionsPoe2();
        if (_playerMana > _maximumMana * 0.9) conditions.Add(SupportsPoe2.Conditions.UserHighMana);
        if (PlayerOnLowLife) conditions.Add(SupportsPoe2.Conditions.UserLowLife);
        AddStateConditions(conditions, m, skillId, now);
        return conditions;
    }

    // When each crossbow skill was last loaded.
    private readonly Dictionary<uint, double> _reloadedAt = [];

    private void NoteReload(uint skillId, int bolts, double at)
    {
        if (!_boltsReloaded.TryGetValue(skillId, out var list)) _boltsReloaded[skillId] = list = [];
        list.RemoveAll(b => at - b.At > 8);
        list.Add((at, bolts));
        _reloadedAt[skillId] = at;
    }

    // Profanity: "Supported Skills consume up to {1} Corpses within {0} metres on use, if possible". A channel's repeats are
    // one use.
    private IEnumerable<byte[]> ConsumeCorpses(uint skillId, double now)
    {
        var m = GemModifiers(skillId);
        int most = m.Stat("skill_consume_up_to_X_corpses_on_use");
        if (most <= 0 || _channel is { Until: null } on && on.Skill == skillId) return [];
        var from = Walk.Cell(now);
        double reach = AreaCells(m.Stat("skill_consume_corpse_within_X_units_on_use"));
        var near = AllCorpses(now).Where(c => Distance(c.Cell, from) <= reach).OrderBy(c => Distance(c.Cell, from)).Take(most).ToList();
        _corpsesConsumed[skillId] = near.Count;
        return [.. near.SelectMany(c => ConsumeCorpse(c, skillId, now))];
    }

    // ---- Critical Weakness ----

    /// <summary>KeywordPopups CriticalWeakness: "+1% to Total Critical Hit Chance, and can stack up to 10 times. If not otherwise
    /// specified, each stack lasts for 8 seconds".</summary>
    public const int MaximumCriticalWeakness = 10, CriticalWeaknessSeconds = 8;

    private const string CriticalWeaknessBuff = "critical_weakness";

    private readonly Dictionary<int, List<double>> _criticalWeakness = [];   // by monster, when each ends

    /// <summary>What Critical Weakness adds to the critical chance (percent) of hits on the i-th monster.</summary>
    public double MonsterCriticalWeakness(int i, double now)
    {
        lock (_lock) return (_criticalWeakness.GetValueOrDefault(i)?.Count(until => now < until) ?? 0) * (100 + _weaknessEffect.GetValueOrDefault(i)) / 100.0;
    }

    // By monster, the critical_weakness_effect_+% of who weakened it (inferred: the strongest counts for all its stacks).
    private readonly Dictionary<int, int> _weaknessEffect = [];

    internal IEnumerable<byte[]> WeakenToCriticals(int i, int stacks, uint skillId, double now, double seconds = CriticalWeaknessSeconds, int effect = 0)
    {
        if (stacks <= 0 || !MonsterTargetable(i, now)) return [];
        effect += BagStat("critical_weakness_effect_+%");      // "increased Magnitude of Critical Weakness inflicted": the player's, whatever leaves it
        if (effect > _weaknessEffect.GetValueOrDefault(i)) _weaknessEffect[i] = effect;
        if (!_criticalWeakness.TryGetValue(i, out var ends)) _criticalWeakness[i] = ends = [];
        for (int n = 0; n < stacks; n++) ends.Add(now + seconds);
        ends.RemoveAll(until => now >= until);
        while (ends.Count > MaximumCriticalWeakness) ends.Remove(ends.Min());
        return ShowCriticalWeakness(i, skillId, now);
    }

    // The debuff with its count, and again when some of them end.
    private IEnumerable<byte[]> ShowCriticalWeakness(int i, uint skillId, double now)
    {
        var ends = _criticalWeakness[i];
        ends.RemoveAll(until => now >= until);
        if (!MonsterAlive(i) || ends.Count == 0) { _criticalWeakness.Remove(i); _weaknessEffect.Remove(i); return RemoveBuff(MonsterId(i), CriticalWeaknessBuff); }
        double first = ends.Min();
        Schedule(first, t => _criticalWeakness.TryGetValue(i, out var still) && ReferenceEquals(still, ends) && ends.Min() <= t + 1e-9 ? ShowCriticalWeakness(i, skillId, t) : []);
        return ApplyBuff(MonsterId(i), CriticalWeaknessBuff, ends.Max() - now, now, skillId, stacks: ends.Count,
            values: [100 + _weaknessEffect.GetValueOrDefault(i)]);   // GameConstants CriticalWeaknessTotalCriticalStrikeChance, in hundredths of a percent
    }
}
