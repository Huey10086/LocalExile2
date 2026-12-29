using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Buffs and debuffs that count up, given by unique weapons and off-hand items (Magic Barrier, Gruelling Madness, Unholy Might), and
/// what their kills and minions set off. The numbers are KeywordPopups' and the items' texts; what those leave open is named as ours.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Magic Barrier ----------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups MagicBarrier: "causes Hits you receive to be Deflected. You can have up to 5 Magic Barriers, but lose 1
    /// whenever you take damage from a Deflected Hit."</summary>
    public const int MostMagicBarriers = 5;
    private const string MagicBarrierBuff = "magic_barrier";
    private int _magicBarriers;

    /// <summary>The Magic Barriers the player has.</summary>
    public int MagicBarriers { get { lock (_lock) return _magicBarriers; } }

    // "Gain 1 Magic Barrier when you inflict Parried".
    private IEnumerable<byte[]> BarrierOfParry(Dictionary<string, int> s, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(s, "gain_magic_barrier_when_you_inflict_parried") == 0 || _playerLife <= 0) return [];
        _magicBarriers = Math.Min(MostMagicBarriers, _magicBarriers + 1);
        return ApplyBuff(PlayerId, MagicBarrierBuff, double.PositiveInfinity, now, stacks: _magicBarriers);
    }

    // "Deal Physical damage equal to {0}% of target's Corrupted Blood when inflicting Parried": a hit, as the stat's name says, past its
    // armour; it removes as much of the blood as any other.
    private IEnumerable<byte[]> BloodOfParry(int i, Dictionary<string, int> s, double now) =>
        S(s, "on_parry_hit_target_for_%_corrupted_blood_as_phys_damage") is > 0 and var share && _corruptedBlood.GetValueOrDefault(i) * share / 100 is >= 1 and var blood && MonsterAlive(i)
            ? DamageMonster(i, WholeHit(PhysicalHitTaken(i, blood, now)), now, mitigated: true) : [];

    private void LoseMagicBarrier(double now)
    {
        if (_magicBarriers <= 0) return;
        _magicBarriers--;
        _stormMessages.AddRange(_magicBarriers == 0 ? RemoveBuff(PlayerId, MagicBarrierBuff) : ApplyBuff(PlayerId, MagicBarrierBuff, double.PositiveInfinity, now, stacks: _magicBarriers));
    }

    // ---- Gruelling Madness ------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups GruellingMadness: the first slows the movement speed by 15 %, each further one raises the potency of every
    /// slow on the target by 10 %, at most 10; one is lost every 2 seconds without more being inflicted.</summary>
    public const int MadnessSlow = 15, MadnessPotency = 10, MostMadness = 10;
    public const double MadnessLossSeconds = 2;
    private const string MadnessBuff = "gruelling_madness";
    private readonly Dictionary<int, (int Count, double At)> _madness = [];

    /// <summary>The Gruelling Madness on the i-th monster.</summary>
    public int MonsterMadness(int i, double now) => _madness.TryGetValue(i, out var m) ? Math.Max(0, m.Count - (int)((now - m.At) / MadnessLossSeconds + 1e-9)) : 0;

    private IEnumerable<byte[]> Madden(int i, int count, double now, uint skillId = 0)
    {
        if (count <= 0 || !MonsterAlive(i)) return [];
        int stacks = Math.Min(MostMadness, MonsterMadness(i, now) + count);
        _madness[i] = (stacks, now);
        return ApplyBuff(MonsterId(i), MadnessBuff, stacks * MadnessLossSeconds, now, skillId, stacks: stacks);
    }

    private double MadnessSlows(int i, double now) => MonsterMadness(i, now) > 0 ? Math.Max(0, 1 - MadnessSlow / 100.0 * MonsterSlowShare(i)) : 1;
    private double MadnessSlowPotency(int i) => MonsterMadness(i, observationTime) is > 1 and var n ? 1 + (n - 1) * MadnessPotency / 100.0 : 1;

    // "Enemies in your Presence have additional Power equal to their Gruelling Madness".
    private int MadnessPower(int i) => _madness.Count > 0 && Poe2PassiveStats.Enabled && MonsterInPresence(i, observationTime)
        && S(PassiveStatBag(), "monsters_in_your_presence_have_additional_power_equal_to_their_gruelling_madness_stacks") != 0 ? MonsterMadness(i, observationTime) : 0;

    // ---- Unholy Might -----------------------------------------------------------------------------------------------

    private double _unholyMightUntil = double.NegativeInfinity;

    /// <summary>Whether the player has Unholy Might.</summary>
    public bool PlayerUnholyMight(double now) => now < _unholyMightUntil;

    // "Gain Unholy Might for {0} seconds when your Minions Revive".
    private IEnumerable<byte[]> MinionRevived(double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "gain_unholy_might_for_X_ms_when_one_of_your_minions_is_revived") is not (> 0 and var ms)) return [];
        _unholyMightUntil = Math.Max(_unholyMightUntil, now + ms / 1000.0);
        ForgetCombatStats();
        if (_unholyMight) return [];      // there for good already
        return ApplyBuff(PlayerId, "unholy_might", _unholyMightUntil - now, now);
    }

    // ---- What the minions' hits and deaths do -----------------------------------------------------------------------

    // After a minion's hit that took `dealt` life: "Minions have {0}% chance to inflict Gruelling Madness on Hit".
    private IEnumerable<byte[]> MinionMaddens(Minion m, int i, int dealt, double now)
    {
        if (m.TotemRadius > 0 || !Poe2PassiveStats.Enabled || dealt <= 0 || !MonsterAlive(i)) yield break;
        var s = PassiveStatBag();
        if (S(s, "minion_chance_to_apply_gruelling_madness_on_hit_%") is > 0 and var chance && MaimRandom.NextDouble() * 100 < chance)
            foreach (var b in Madden(i, 1, now, m.SkillId)) yield return b;
    }

    // "Minions explode on death, dealing {0}% of their maximum life as Physical Damage to enemies within 2 metres".
    private void MinionExplodes(Minion m, double now)
    {
        if (m.TotemRadius > 0 || !Poe2PassiveStats.Enabled) return;
        if (S(PassiveStatBag(), "unique_minions_explode_on_death_for_%_max_life_as_physical_damage_in_2m_radius") is > 0 and var share)
            ExplodeAt(MinionCell(m, now), m.MaximumLife * share / 100.0, -1, m, now);
    }

    // ---- Kills with the weapon --------------------------------------------------------------------------------------

    private const int ExplosionUnits = 20;      // the texts' "within 2 metres"

    // "Enemies killed with this Weapon explode, dealing {0}% of their maximum Life as Physical Damage per Impale on them to targets
    // within 2 metres": the Impales it had when it died.
    private void WeaponKillExplodes(int i, double now)
    {
        if (_hitBy is not null || !_hitOfWeapon || !HitTriggers) return;
        if (StrikingHandLocal("local_explode_on_kill_%_maximum_life_as_physical_damage_per_impale") * MonsterImpales(i, now).Count is > 0 and var share)
            ExplodeAt(MonsterCell(i, now), SpellMaximumLife(i) * share / 100.0, i, null, now);
        // "Causes Enemies to Explode on Critical kill, for {0}% of their Life as Physical Damage" (no radius said: as the other's).
        if (LastAttackCritical && StrikingHandLocal("local_explode_on_kill_with_crit_%_physical_damage_to_deal") is > 0 and var burst)
            ExplodeAt(MonsterCell(i, now), SpellMaximumLife(i) * burst / 100.0, i, null, now);
    }

    // An explosion of a share of a dead one's life: a hit of its own, in the next frame; nothing of the player's scales it (ours: the
    // texts give the damage itself).
    private void ExplodeAt((int X, int Y) centre, double damage, int dead, Minion? by, double now, Poe2SkillKinds.Element type = Poe2SkillKinds.Element.Physical) => Schedule(now, t =>
    {
        var sent = new List<byte[]>();
        for (int k = 0; k < _monsters.Count; k++)
            if (k != dead && MonsterAlive(k) && InArea(k, centre, AreaCells(ExplosionUnits), t))
            {
                int struck = k;
                sent.AddRange(HitWith(type, by, () => DamageMonster(struck, Math.Max(1, (int)Math.Round(damage, MidpointRounding.AwayFromZero)), t)));
            }
        return sent;
    });

    // "{0}% chance to load a bolt into all Crossbow skills on Kill": one more, at most what a reload gives.
    private void LoadABolt(double now)
    {
        foreach (byte slot in _gems.Keys)
        {
            uint skill = InstanceGemsPoe2.GemSkillId(slot);
            if (GemOf(skill) is not { } g || !g.Gem.Effect.Is("CrossbowAmmoSkill") || GemCombat(skill)?.Shot is not { } shot) continue;
            if (_bolts.GetValueOrDefault(skill) >= LoadOf(shot.Bolts, now)) continue;
            _bolts[skill] = _bolts.GetValueOrDefault(skill) + 1;
            TellBolts(skill);
        }
    }

    // ---- What an attack takes to be stronger ------------------------------------------------------------------------

    // "Damaging Attacks which do not already consume Endurance Charges consume an Endurance Charge if able to Gain {0}% of damage as
    // Chaos damage" (0x141d81740): what this use gains.
    private int TakeEndurance(Poe2Gems.Gem gem, SkillModifiers m, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "attack_consume_endurance_charge_to_gain_%_of_damage_as_chaos") is not (> 0 and var gain)
            || gem.Is("SkillConsumesEnduranceChargesOnUse") || m.Stat("support_consume_X_endurance_charges_on_use") > 0) return 0;
        _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Endurance, 1, now, out int taken));
        return taken > 0 ? gain : 0;
    }

    private (ushort Sequence, int Count) _minionArrows;

    // "Bow Attacks Sacrifice a random Reviving Minion to fire {0} additional Arrows", "... Gain {0}% of Damage as Extra Physical
    // Damage": the percent. The one sacrificed dies again: its revival starts anew (ours: the texts leave open what becomes of it).
    private int SacrificeForArrows(Poe2Gems.Gem gem, double now)
    {
        if (!Poe2PassiveStats.Enabled || gem.Weapons is not [6] || _reviving.Count == 0
            || S(PassiveStatBag(), "sacrifice_minion_to_fire_X_additional_arrows") is not (> 0 and var arrows)) return 0;
        int k = _random.Next(_reviving.Count);
        var (skill, life) = _reviving[k];
        _reviving.RemoveAt(k);
        ReviveLater(skill, life, now);
        _minionArrows = (_timedEnd is null ? UpcomingSequence(PlayerId) : _clientSequence, arrows);
        return S(PassiveStatBag(), "sacrificed_minion_bow_attacks_gain_%_of_damage_as_extra_physical");
    }

    // ---- Freeze -----------------------------------------------------------------------------------------------------

    // "Your Skills treat Electrocuted targets as though also Frozen": for what a skill, its supports and the weapon ask of a target.
    private bool FrozenForSkills(int i, double now) => IsMonsterFrozen(i, now)
        || MonsterElectrocuted(i, now) && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "skills_treat_electrocuted_targets_as_frozen") != 0;

    // "Freeze you inflict can be Consumed {0} times before being removed", beside what the rarity allows.
    private int FreezeConsumptions => Poe2PassiveStats.Enabled ? Math.Max(0, S(PassiveStatBag(), "freeze_consumptions_+")) : 0;

    // ---- Everlasting Sacrifice --------------------------------------------------------------------------------------

    /// <summary>KeywordPopups EverlastingSacrifice: "When you reach full Energy Shield, Sacrifice all Energy Shield to gain +5% to all
    /// Maximum Resistances for 4 seconds".</summary>
    public const int EverlastingResistance = 5;
    public const double EverlastingSeconds = 4;
    private double _everlastingUntil = double.NegativeInfinity;

    private IEnumerable<byte[]> EverlastingTick(Dictionary<string, int> s, double now)
    {
        if (S(s, "keystone_everlasting_sacrifice") == 0 || _maximumEnergyShield <= 0 || _playerEnergyShield < _maximumEnergyShield) return [];
        _playerEnergyShield = 0;
        _everlastingUntil = now + EverlastingSeconds;
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, 0, InstanceCombatPoe2.EnergyShieldPool), .. ApplyBuff(PlayerId, "keystone_everlasting_sacrifice_resistance", EverlastingSeconds, now)];
    }

    // ---- Combo and Glory --------------------------------------------------------------------------------------------

    // "Gain {0} Guard for 0.5 seconds per Combo expended when using Skills": the Combo lengthens it (as Finality's
    // gain_finality_for_x_ms_per_combo_lost_using_skills says it for the same item; the text allows the other reading too).
    private void ComboSpent(int combo, double now)
    {
        _stormMessages.AddRange(GainFinality(combo, now));
        if (combo > 0 && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "unique_gain_x_guard_for_500_ms_per_combo_lost_using_skills") is > 0 and var guard)
            _stormMessages.AddRange(GainGuard(guard, 0.5 * combo, now));
    }

    // ---- Damage the player takes from its own item ------------------------------------------------------------------

    private double _selfChaosFrom = double.NaN, _selfChaosDue;

    // "Take {0} Chaos damage per second per Endurance Charge": damage over time, so the chaos resistance takes its part.
    private IEnumerable<byte[]> SelfChaosTick(Dictionary<string, int> s, double now)
    {
        double from = _selfChaosFrom;
        // "Take {0} Chaos Damage per second per Entropic Wasting while not on Low Life".
        int perMinute = (_entropicWasting > 0 && _playerLife > _maximumLife * LowLifeFraction ? _entropicWasting * S(s, "base_chaos_damage_taken_per_minute_per_entropic_wasting_stack_while_not_on_low_life") : 0) + (S(s, "self_chaos_damage_taken_per_minute_per_endurance_charge") is not 0 and var each ? each * _charges.Count(ChargeTypePoe2.Endurance, now) : 0);
        if (perMinute <= 0) { (_selfChaosFrom, _selfChaosDue) = (double.NaN, 0); return []; }
        if (double.IsNaN(from)) { _selfChaosFrom = now; return []; }
        if (now - from < DotTickSeconds) return [];
        _selfChaosFrom = now;
        _selfChaosDue += DotTaken(Poe2DamageType.Chaos, 1, now) * OverTimeTaken(now) * perMinute / 60.0 * (now - from);
        int whole = (int)_selfChaosDue;
        _selfChaosDue -= whole;
        return GroundDamagePlayer(whole, now, chaos: whole);
    }
}
