using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Where the player's endurance, frenzy and power charges come from, and their limits (PORTING-POE2.md, wave 95). The
/// pool is wave 83's (<see cref="SkillChargesPoe2"/>, InstanceSessionPoe2.Charges.cs).
/// <list type="bullet">
/// <item>Limits: Character.ot's 3 of each plus <c>max_{type}_charges</c>; 15 s × the duration increases
/// (<see cref="SkillChargesPoe2.AddedMaximumOf"/>, <see cref="SkillChargesPoe2.SecondsOf"/>). A gain may be one more
/// (<c>chance_to_gain_1_more_{type}_charge_%</c>) or fill the type (<c>gain_maximum_{type}_charges_on_{type}_charge_gained_%_chance</c>).</item>
/// <item>Kills: the killing skill's <c>skill_grant_X_{type}_charges_against_{normal_and_magic,rare,unique}_monsters</c>
/// (Killing Palm's power charges, Cull the Weak's frenzy charges), and the player's
/// <c>add_frenzy_charge_on_kill_%_chance</c>, <c>add_power_charge_on_kill_%_chance</c>, <c>endurance_charge_on_kill_%</c>
/// and <c>power_frenzy_or_endurance_charge_on_kill_%</c>.</item>
/// <item>Heavy stuns: the stunning skill's supports (Enduring Impact: <c>chance_to_gain_endurance_charge_on_heavy_stunning_non_unique_enemy_%</c>,
/// <c>gain_x_endurance_charges_on_heavy_stunning_unique_enemy</c>) and the passive
/// <c>gain_endurance_charge_on_heavy_stunning_rare_or_unique_enemy</c>; a stun by Wing Blast
/// (<c>wing_blast_chance_to_gain_power_charge_on_stun_%</c>: "Surpassing chance to grant a Power Charge on Heavy Stun, modified by
/// Monster Power").</item>
/// <item>On 1.0 both supports' chances are "Surpassing" and per monster power (<see cref="PerMonsterPower"/>): Enduring
/// Impact's <c>surpassing_chance_x%_to_gain_endurance_charge_per_monster_power_on_heavy_stun</c>, Break Endurance's and
/// Armour Break's <c>surpassing_chance_%_to_gain_endurance_charge_per_monster_power_on_full_armour_break</c>.</item>
/// <item>Armour break (Break Endurance, Armour Break II / III: <c>chance_to_gain_endurance_charge_on_armour_break_%</c>):
/// <see cref="OnMonsterArmourBroken"/>.</item>
/// <item>A skill with <c>skill_cannot_generate_{type}_charges</c> (its support) gives none of that type.</item>
/// <item>Death takes every charge (the BuffDefinitions rows are CancelOnDeath on PoE1; the client drops the buffs
/// itself, so the server forgets them without a 0x1ec).</item>
/// </list>
/// The player's stats are the passives, the quest rewards and the worn items' mods (<see cref="PlayerStatBag"/>), plus
/// <see cref="BonusPlayerStats"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Stats added to the player's (by Stats Id), for tests and experiments.</summary>
    public Dictionary<string, int> BonusPlayerStats { get; } = new(StringComparer.Ordinal);

    /// <summary>The rolls of the charge and flask chances (its own stream, so the damage rolls do not move).</summary>
    public Random ChargeRandom { get; set; }

    // The skill whose hit last struck each monster (its kill or stun gives that skill's charges), by monster index.
    private readonly Dictionary<int, uint> _lastHitSkill = [];
    // The gem attack (K2, InstanceSessionPoe2.Attacks.cs) whose hits and projectiles are on their way: its hits carry no
    // skill id, so the last one started is taken for them.
    private uint _attackSkillInFlight;
    // The monsters seen stunned / heavy-stunned at the last tick, to catch a new stun.
    private readonly HashSet<int> _stunSeen = [], _heavyStunSeen = [];
    private bool _playerDeathSeen, _playerStunSeen;

    // Whose hit stunned each monster since the last tick, for ChargeSourcesTick gives a stun's rewards after later hits may have
    // landed: the player's skill with the aftershock it leaves, or an ally, whose stuns are not the player's (inferred from the
    // texts' "when you Heavy Stun").
    private sealed record StunSource(uint Skill, bool Ally, (AttackUse Use, int Set, int Minimum, int Maximum)? Shockwave);
    private readonly Dictionary<int, StunSource> _stunnedBy = [];

    private StunSource HitSource(int i)
    {
        uint skill = _lastHitSkill.GetValueOrDefault(i);
        return new(skill, _hitBy is not null || _allysStun, _shockwaveHits.TryGetValue(i, out var hit) && hit.Use.SkillId == skill ? hit : null);
    }

    /// <summary>The player's stats by Stats Id: the passives (a weapon set node only while its set is in use), the quest
    /// rewards, the worn items' mods (their local stats left out) and <see cref="BonusPlayerStats"/>.</summary>
    internal Dictionary<string, int> PlayerStatBag()
    {
        // Records written together have it summed up once for each weapon set (RecordsTogether); each reader has a copy of its own.
        if (_bagsOfSets is not { } bags) return SumPlayerStatBag();
        if (!bags.TryGetValue(_weaponSet, out var shared)) bags[_weaponSet] = shared = SumPlayerStatBag();
        return new(shared, StringComparer.Ordinal);
    }

    private Dictionary<string, int> SumPlayerStatBag()
    {
        StatsSummed++;
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string id, int v) => d[id] = d.GetValueOrDefault(id) + v;
        foreach (var (id, _, v) in PassiveModifiers()) Add(id, v);   // a weapon set node only while its set is in use
        foreach (var (id, _, v) in _quests.RewardStats(_questFlags)) Add(id, v);
        foreach (var (id, v) in WornGlobalStats()) Add(id, v);
        foreach (var (id, v) in BonusPlayerStats) Add(id, v);
        Poe2ShapeShiftForms.Apply(d, _form, _level, recently: false);
        AddRageSpeed(d);
        if (Poe2PassiveStats.Enabled) Poe2Tribute.Apply(d);
        return d;
    }

    /// <summary>A gem skill's stats by Stats Id: its effect's constant stats and flags, its level's, and its supports'
    /// (added up); empty for 0 or a skill that is not a gem's.</summary>
    internal Dictionary<string, int> SkillStatBag(uint skillId)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        if (skillId == 0 || GemOf(skillId) is not { } g) return d;
        foreach (var set in g.Gem.Effect.Sets ?? [])
        {
            foreach (var (k, v) in set.Stats) d[k] = v;
            foreach (var f in set.Flags) d.TryAdd(f, 1);
        }
        if (g.Gem.At(g.Level)?.Combat is { } c)
        {
            foreach (var (k, v) in c.Stats) d[k] = v;
            foreach (var set in c.Sets ?? []) foreach (var (k, v) in set.Stats) d[k] = v;
            // A crossbow's bolt has its own (InstanceSessionPoe2.Bolts.cs).
            if (c.Shot is { } shot && BoltOf(skillId, shot) is { } bolt) Shoots(bolt.Gem, bolt.Combat);
        }
        // So has a ballista's (InstanceSessionPoe2.Ballistas.cs): Artillery Ballista's pins.
        if (HitDebuffs && SkillKind(skillId)?.Info.Shot is { } ballista && BoltGem(ballista, g.Gem) is { } fired) Shoots(fired, fired.At(g.Level)?.Combat);
        foreach (var (k, v) in GemModifiers(skillId).Stats) d[k] = d.GetValueOrDefault(k) + v;
        d[BagSkill] = (int)skillId;
        return d;

        void Shoots(Poe2Gems.Gem by, Poe2Gems.Combat? its)
        {
            foreach (var set in by.Effect.Sets ?? [])
            {
                foreach (var (k, v) in set.Stats) d[k] = v;
                foreach (var f in set.Flags) d.TryAdd(f, 1);
            }
            foreach (var set in its?.Sets ?? []) foreach (var (k, v) in set.Stats) d[k] = v;
        }
    }

    // HitMonster / DamageMonsterWith: the player's skill whose hit is landing on the monster.
    private void NoteHitSkill(int monster, uint skillId)
    {
        if (!_hitSourceSet) _lastHitSkill[monster] = skillId;
    }

    // The word of a type in the stats that drop "_charge" (skill_grant_X_power_charges_…, add_power_charge_on_kill_…).
    static string Short(ChargeTypePoe2 type) => type switch
    {
        ChargeTypePoe2.Endurance => "endurance",
        ChargeTypePoe2.Frenzy => "frenzy",
        _ => "power",
    };

    static bool CannotGenerate(IReadOnlyDictionary<string, int> skill, ChargeTypePoe2 type) =>
        skill.GetValueOrDefault($"skill_cannot_generate_{Short(type)}_charges") != 0;

    bool Roll(int percent) => percent >= 100 || (percent > 0 && ChargeRandom.Next(100) < percent);

    /// <summary>A gain of charges with the player's limits and gain modifiers (<paramref name="stats"/>: the player's,
    /// read when null): the charge buff with the new count, or nothing. <paramref name="skill"/>: the stats of the skill that
    /// generates them (Charge Profusion), null when the player's own stats do.</summary>
    internal IEnumerable<byte[]> GainChargesWithStats(ChargeTypePoe2 type, int amount, double now, Dictionary<string, int>? stats, IReadOnlyDictionary<string, int>? skill = null)
    {
        if (_playerLife <= 0 || amount <= 0) return [];
        stats ??= PlayerStatBag();
        int Stat(string id) => stats.GetValueOrDefault(id);
        if (Stat("cannot_gain_charges") != 0 || type == ChargeTypePoe2.Power && HollowFormKeepsPower) return [];
        if (skill is not null)
        {
            if (Roll(skill.GetValueOrDefault("chance_to_gain_1_more_charge_%"))) amount++;
            if (Roll(skill.GetValueOrDefault($"chance_to_gain_1_more_{Short(type)}_charge_%"))) amount++;   // Blood Rage's further quality
            if (Roll(skill.GetValueOrDefault("chance_to_gain_1_more_random_charge_%")))
                return [.. GainChargesWithStats(type, amount, now, stats, OnlySkill(skill)), .. GainChargesWithStats((ChargeTypePoe2)ChargeRandom.Next(3), 1, now, stats, OnlySkill(skill))];
        }
        // Resonance turns the charge into the next type; Conduit gives it to the allies in the presence instead.
        type = Poe2PassiveStats.TurnedCharge(stats, type);
        if (Poe2PassiveStats.Conducts(stats, type)) return GiveAlliesCharges(type, amount, now);
        if (type == ChargeTypePoe2.Power && now < _noPowerUntil) return [];   // Flicker Strike
        if (type == ChargeTypePoe2.Frenzy && now < _noFrenzyUntil) return [];  // Eviscerate
        _charges.SetAddedMaximum(type, SkillChargesPoe2.AddedMaximumOf(type, Stat));
        string w = Short(type);
        if (Roll(Stat($"chance_to_gain_1_more_{w}_charge_%"))) amount++;
        if (Roll(Stat("chance_to_gain_1_more_charge_%"))) amount++;   // "{0}% chance when you gain a Charge to gain an additional Charge"
        if (Roll(Stat($"gain_maximum_{w}_charges_on_{w}_charge_gained_%_chance"))) amount = _charges.Maximum(type);
        int held = _charges.Count(type, now);
        int count = _charges.Gain(type, amount, now, SkillChargesPoe2.SecondsOf(type, Stat));
        if (count > 0 && type == ChargeTypePoe2.Power) _powerChargeGainedAt = now;
        if (count <= 0) return [];
        if (type == ChargeTypePoe2.Frenzy) _frenzyChargeGainedAt = now;
        List<byte[]> sent = [.. ApplyBuff(PlayerId, SkillChargesPoe2.BuffId(type), _charges.Ends(type) - now, now, stacks: count), .. ArmOnCharge(type, skill, now)];
        if (type == ChargeTypePoe2.Power && count >= _charges.Maximum(type) && held < count && Poe2PassiveStats.Enabled) sent.AddRange(PowerChargesFull(stats, now));
        if (Stat("share_charges_with_allies_in_your_presence") != 0) sent.AddRange(GiveAlliesCharges(type, amount, now));
        return sent;
    }

    // The player's own kill, or anyone's of an enemy in its presence with "Enemies in your Presence killed by anyone count as being killed
    // by you instead". Inferred: also a kill by an ally of the player's that is itself out of the presence.
    private bool KilledByPlayer(int i, double now) => _hitBy is null
        || S(CombatStatsLocked(now), "deathgrip_presence") != 0 && Distance(MonsterCell(i, now), Walk.Cell(now)) <= PresenceCells();

    // A monster died (DamageMonster): the flasks' and charms' charges, the charges the kill gives. The charms that
    // trigger on killing a rare or unique enemy go before its drops (KillCharms).
    // `blow`: it died of a hit.
    private List<byte[]> KillRewards(int i, double now, bool blow = true)
    {
        var stats = SheetStatBag();   // the kept sum: many can die in one tick
        uint skill = _hitSourceSet ? 0 : _lastHitSkill.GetValueOrDefault(i);
        _lastHitSkill.Remove(i);
        if (skill != 0 && _killZone is { } zone && zone.Use.SkillId == skill) zone.Killed.Add(i);
        _stunSeen.Remove(i);
        _heavyStunSeen.Remove(i);
        // "{0}% increased Flask Charges gained on kill from High Alert Enemies".
        if (S(stats, "flask_charges_gained_+%_from_enemy_on_high_alert_killed") is var alert and not 0 && MonsterOnHighAlert(i, now))
            stats = new(stats) { ["flask_charges_gained_+%"] = S(stats, "flask_charges_gained_+%") + alert };
        var skillStats = SkillStatBag(skill);
        var rarity = _monsters[i].Object.Rarity;
        if (Poe2PassiveStats.Enabled) PassOnDecay(i, stats.GetValueOrDefault("inflict_%_of_killed_targets_decay_to_another_target"), now);
        var sent = new List<byte[]>();
        if (_hitBy is null && GemOf(skill) is { } killer && IsMelee(killer.Gem)) GainEnergy(EnergyOnMeleeKill, PowerOf(i), skill, i, now);
        if (blow) LoadOnKillingBlow(skill, now);
        sent.AddRange(SiphonsOnKill(i));
        sent.AddRange(FlaskChargesOnKill(rarity, stats, skillStats, _monsters[i].VarietyId));
        // Tear: "On-Kill Effects caused by killing blows on Bleeding Enemies with Supported Skills occur twice" (a chance by its stat).
        // The flasks' charges of every kill are no effect of the player's.
        bool twice = blow && _hitBy is null && HasBuff(MonsterId(i), "bleeding", now) && Roll(GemModifiers(skill).Stat("on_kill_effect_occur_twice_chance_%_vs_bleeding_enemies"));
        for (int k = 0; k < (twice ? 2 : 1); k++)
        {
            sent.AddRange(OnKillEffects(i, rarity, stats, skillStats, skill, now));
            VerisiumOnKill(skill, i, now);
        }
        if (blow) sent.AddRange(StealModifiers(skill, i, now));
        if (blow && _hitBy is null) sent.AddRange(ExecutionerOnKill(i, skillStats, now));
        sent.AddRange(HatchOnKill());   // counts the enemy killed: once, however often its on-kill effects happen
        return sent;
    }

    private List<byte[]> OnKillEffects(int i, MonsterRarity rarity, Dictionary<string, int> stats, Dictionary<string, int> skillStats, uint skill, double now)
    {
        var sent = new List<byte[]>();
        sent.AddRange(BountyCharges(stats, skillStats, now));
        sent.AddRange(ChargesOnKill(rarity, stats, skillStats, now));
        sent.AddRange(SoulOfTheDead(i, now));
        // The life and mana of a kill, shares of the maximum and flat (Poe2PassiveStats.OnKill): of the player's own kills, its
        // damage over time and ground effects included. The client's stats tell a minion's and a totem's kills apart ("if you or
        // your Totems Kill", "when your Skills or Minions Kill", "enemies killed nearby count as being killed by you"), and
        // KeywordPopups KillingBlow leaves damage over time out of killing blows only.
        if (_hitBy is { } ally) ExplodeOnKill(i, stats, 0, ally, now);
        // "On-Kill Effects happen twice": what the player's own stats give; the flasks' charges for a kill are no such effect (inferred).
        if (KilledByPlayer(i, now)) for (int time = TimesOnKill(stats); time > 0; time--)
        {
            GloryOnKill(stats, now);
            sent.AddRange(GrantOnslaught(stats.GetValueOrDefault("onslaught_buff_duration_on_kill_ms") / 1000.0, now));
            if (Roll(stats.GetValueOrDefault("chance_to_gain_onslaught_on_kill_%"))) sent.AddRange(GrantOnslaught(OnslaughtSeconds, now));   // "for 4 seconds"
            sent.AddRange(NodesOnKill(i, stats, skill, now));
            sent.AddRange(ManaOfNecroticKill(i, stats, now));
            TrapUsesOnKill(i, stats, now);
            sent.AddRange(ItemSkillsOnKill(i, skill, now));
            if (Roll(stats.GetValueOrDefault("chance_to_load_a_bolt_on_killing_an_enemy_%"))) LoadABolt(now);
            var (lifeOnKill, manaOnKill) = Poe2PassiveStats.OnKill(stats, _maximumLife, _maximumMana, _level, _charges.Count(ChargeTypePoe2.Frenzy, now));
            if (lifeOnKill > 0 && Poe2PassiveStats.LifeRecoveryAllowed(stats)) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, lifeOnKill));
            // "{0}% chance for Energy Shield Recharge to start when you Kill an Enemy".
            if (Roll(stats.GetValueOrDefault("energy_shield_recharges_on_kill_%"))) StartRecharge(now);
            // "Recover {0}% of maximum Life on Killing a Poisoned Enemy", and a Bleeding one.
            double ofLife = (HasBuff(MonsterId(i), "poison", now) ? stats.GetValueOrDefault("recover_%_maximum_life_on_killing_poisoned_enemy") : 0)
                + (HasBuff(MonsterId(i), "bleeding", now) ? stats.GetValueOrDefault("recover_permyriad_maximum_life_on_killing_bleeding_enemy") / 100.0 : 0);
            if (now - _lifeFlaskAt < 8) ofLife += stats.GetValueOrDefault("recover_%_maximum_life_on_kill_if_used_life_flask_in_past_8_seconds");
            if (Roll(stats.GetValueOrDefault("recover_maximum_life_on_enemy_killed_chance_%"))) ofLife = 100;
            if (ofLife > 0 && Poe2PassiveStats.LifeRecoveryAllowed(stats)) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * ofLife / 100));
            if (stats.GetValueOrDefault("recover_energy_shield_%_on_kill") is > 0 and var ofShield)
                sent.AddRange(RecoverShield(_maximumEnergyShield * ofShield / 100.0, now));
            if (manaOnKill > 0) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, manaOnKill));
            // "Every Rage also grants {0} Life gained per enemy killed" (life_gained_on_enemy_death 0x142781be0).
            if (Poe2PassiveStats.Enabled && _rage > 0 && S(stats, "life_recovered_on_kill_per_rage") * RagePoe2.Effective(RageStat, _rage) is > 0 and var raging
                && Poe2PassiveStats.LifeRecoveryAllowed(stats)) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, raging));
        }
        return sent;
    }

    // Bounty: "Gain {0} Life Flask, Mana Flask and Charm Charges when you kill an enemy with Supported Skills", and more of them "4
    // seconds after". The modifiers of the charges gained count for them as for every charge (ours: no text says otherwise).
    private IEnumerable<byte[]> BountyCharges(Dictionary<string, int> stats, Dictionary<string, int> skill, double now)
    {
        if (_hitBy is not null) return [];
        List<byte[]> Gain(int charges) => charges <= 0 ? [] : AddFlaskCharges((kind, local) => charges * Poe2FlaskRules.ChargeGainFactor(kind, local, stats, skill));
        if (skill.GetValueOrDefault("gain_X_flask_and_charm_charges_after_4_seconds_after_on_kill") is > 0 and var later) Schedule(now + 4, _ => Gain(later));
        return Gain(skill.GetValueOrDefault("gain_X_flask_and_charm_charges_on_kill"));
    }

    // "Used when you kill a Rare or Unique enemy": before the kill's drops are worked out, so that a Golden Charm (1 s of
    // item rarity) counts for the enemy that set it off (inferred: it would do next to nothing otherwise).
    private List<byte[]> KillCharms(int i, double now) => _monsters[i].Object.Rarity is MonsterRarity.Rare or MonsterRarity.Unique
        ? TriggerCharms(Poe2FlaskRules.CharmTrigger.KilledRareOrUnique, now, null, cause: i) : [];

    private static int TimesOnKill(Dictionary<string, int> stats) => Poe2PassiveStats.Enabled && S(stats, "on_kill_effects_occur_twice") != 0 ? 2 : 1;

    // The charges of a kill: the killing skill's grants by the monster's rarity, then the player's on-kill chances.
    private List<byte[]> ChargesOnKill(MonsterRarity rarity, Dictionary<string, int> stats, Dictionary<string, int> skill, double now)
    {
        var sent = new List<byte[]>();
        string against = rarity switch
        {
            MonsterRarity.Rare => "rare_monsters",
            MonsterRarity.Unique => "unique_monsters",
            _ => "normal_and_magic_monsters",
        };
        foreach (var type in Enum.GetValues<ChargeTypePoe2>())
        {
            if (CannotGenerate(skill, type)) continue;
            int n = skill.GetValueOrDefault($"skill_grant_X_{Short(type)}_charges_against_{against}");
            if (n > 0) sent.AddRange(GainChargesWithStats(type, n, now, stats, skill));
        }
        int times = TimesOnKill(stats);
        void Chance(string stat, ChargeTypePoe2 type)
        {
            for (int time = times; time > 0; time--)
                if (!CannotGenerate(skill, type) && Roll(stats.GetValueOrDefault(stat))) sent.AddRange(GainChargesWithStats(type, 1, now, stats));
        }
        Chance("add_frenzy_charge_on_kill_%_chance", ChargeTypePoe2.Frenzy);
        Chance("add_power_charge_on_kill_%_chance", ChargeTypePoe2.Power);
        Chance("endurance_charge_on_kill_%", ChargeTypePoe2.Endurance);
        for (int time = times; time > 0; time--) if (Roll(stats.GetValueOrDefault("power_frenzy_or_endurance_charge_on_kill_%")))
        {
            var type = (ChargeTypePoe2)ChargeRandom.Next(3);
            if (!CannotGenerate(skill, type)) sent.AddRange(GainChargesWithStats(type, 1, now, stats));
        }
        return sent;
    }

    // A monster newly heavy-stunned by the player's skill: Enduring Impact's endurance charges and the passive's.
    private List<byte[]> OnMonsterHeavyStunned(int i, double now)
    {
        _anvils.Remove(i);   // the last stun's (InstanceSessionPoe2.ForgedInFlame.cs)
        var by = _stunnedBy.GetValueOrDefault(i) ?? HitSource(i);
        if (by.Ally) return [];
        (_stunnedEnemyAt, _heavyStunnedEnemyAt) = (now, now);
        if (Poe2PassiveStats.TwoHandedMeleeWeapon(MainHandBase?.Wieldable ?? 0)) _stunnedTwoHandedAt = now;
        GainGemGlory(GloryPerHeavyStun, i, now);
        ActivateBloodhounds(i, now);
        if (MonsterRareOrUnique(i) && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "next_attack_is_ancestrally_boosted_for_x_seconds_on_heavy_stunning_unique_or_rare_enemy") is > 0 and var boosted)
            _nextBoostedUntil = now + boosted;
        var sent = new List<byte[]>([.. PracticalMagic(by.Skill, now), .. OverpoweringFury(i, now), .. StunforgedStun(i, by.Skill, now), .. HeavyStunBreaksArmour(i, now), .. DropAnchor(i, now), .. ConquerorsOnHeavyStun(i, now)]);
        if (MonsterRareOrUnique(i) && PlayerStatBag().GetValueOrDefault("recover_%_life_on_heavy_stunning_rare_or_unique_enemy") is > 0 and var ofLife && Poe2PassiveStats.LifeRecoveryAllowed(PlayerStatBag()))
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * ofLife / 100.0));
        // "Gain {0} Druidic Prowess when you Heavy Stun a Rare or Unique Enemy".
        if (MonsterRareOrUnique(i)) sent.AddRange(GainProwess(BagStat("gain_X_druidic_prowess_on_heavy_stunning_rare_or_unique_enemy"), now));
        if (Shapeshifted && Poe2PassiveStats.Enabled && PassiveStatBag().GetValueOrDefault("enemies_you_heavy_stun_while_shapeshifted_are_intimidated_for_x_seconds") is > 0 and var intimidated)
            sent.AddRange(IntimidateMonster(i, intimidated, now));
        if (by.Shockwave is { } hit) ImpactShockwave(i, hit, now);
        sent.AddRange(RunicShockwave(i, now));
        var skill = SkillStatBag(by.Skill);
        if (!CannotGenerate(skill, ChargeTypePoe2.Power) && PerMonsterPower(skill.GetValueOrDefault("wing_blast_chance_to_gain_power_charge_on_stun_%"), i) is > 0 and var power)
            sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, power, now, null, skill));
        if (CannotGenerate(skill, ChargeTypePoe2.Endurance)) return sent;
        var stats = PlayerStatBag();
        var rarity = _monsters[i].Object.Rarity;
        int gain = 0;
        if (rarity == MonsterRarity.Unique) gain += skill.GetValueOrDefault("gain_x_endurance_charges_on_heavy_stunning_unique_enemy");
        else if (Roll(skill.GetValueOrDefault("chance_to_gain_endurance_charge_on_heavy_stunning_non_unique_enemy_%"))) gain++;
        gain += PerMonsterPower(skill.GetValueOrDefault("surpassing_chance_x%_to_gain_endurance_charge_per_monster_power_on_heavy_stun"), i);
        bool own = gain > 0;
        if (rarity is MonsterRarity.Rare or MonsterRarity.Unique && stats.GetValueOrDefault("gain_endurance_charge_on_heavy_stunning_rare_or_unique_enemy") != 0)
            gain++;
        if (gain > 0) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Endurance, gain, now, stats, own ? skill : null));
        return sent;
    }

    // How often a "Surpassing" chance per monster power comes off (KeywordPopups "Surpassing": once for each whole 100 %,
    // then the rest as a chance). The power is the rarity's (Poe2FlaskRules.MonsterPower; a variety's own is not known).
    private int PerMonsterPower(int percent, int i)
    {
        if (percent <= 0) return 0;
        double chance = percent * PowerOf(i);
        int whole = (int)(chance / 100);
        return whole + (chance % 100 > 0 && ChargeRandom.NextDouble() * 100 < chance % 100 ? 1 : 0);
    }

    // A monster newly stunned (light or heavy) by the player's skill.
    private List<byte[]> OnMonsterStunned(int i, double now)
    {
        var by = _stunnedBy.GetValueOrDefault(i) ?? HitSource(i);
        if (by.Ally) return [];
        _stunnedEnemyAt = now;
        if (Poe2PassiveStats.TwoHandedMeleeWeapon(MainHandBase?.Wieldable ?? 0)) _stunnedTwoHandedAt = now;
        return [];
    }

    /// <summary>The i-th monster's armour was fully broken by the player's last hit on it: the endurance charge of Break
    /// Endurance / Armour Break II and III (<c>chance_to_gain_endurance_charge_on_armour_break_%</c>). From <see
    /// cref="BreakArmour"/>.</summary>
    internal IEnumerable<byte[]> OnMonsterArmourBroken(int i, double now)
    {
        var skill = SkillStatBag(_lastHitSkill.GetValueOrDefault(i));
        if (CannotGenerate(skill, ChargeTypePoe2.Endurance)) return [];
        int gain = (Roll(skill.GetValueOrDefault("chance_to_gain_endurance_charge_on_armour_break_%")) ? 1 : 0)
            + PerMonsterPower(skill.GetValueOrDefault("surpassing_chance_%_to_gain_endurance_charge_per_monster_power_on_full_armour_break"), i);
        return GainChargesWithStats(ChargeTypePoe2.Endurance, gain, now, null, skill);
    }

    // Each tick (from FlaskTick): the player's death (every charge lost), a new stun on the player (Stone Charm), and new
    // stuns on the monsters (their charges).
    private IEnumerable<byte[]> ChargeSourcesTick(double now)
    {
        if (_playerLife <= 0)
        {
            bool first = !_playerDeathSeen;
            if (first && TrialRoutesOn)
                foreach (var m in FailTrialRoute()) yield return m;
            if (first) OnPlayerDeath();
            _playerDeathSeen = true;
            _stunnedBy.Clear();
            if (first) foreach (var m in DeathExperiencePenalty()) yield return m;   // wave 107
            if (first) foreach (var m in ModHelpersGo()) yield return m;
            yield break;
        }
        _playerDeathSeen = false;
        foreach (var m in LowLifeOmensTick()) yield return m;
        bool stunned = _playerPoise.Stunned(now);
        if (stunned && !_playerStunSeen)
            foreach (var m in PlayerAilmentNow(_playerPoise.HeavyStunned(now) ? PlayerAilmentPoe2.HeavyStun : PlayerAilmentPoe2.Stun, now, _lastHitBy))
                yield return m;
        _playerStunSeen = stunned;
        PlayerBloodTick(now);
        if (_pausedAt is not null) yield break;   // else a stun that outlasts the pause ends in it and is rewarded again after it
        foreach (var m in PetrifyTick(now)) yield return m;
        foreach (var m in ImmobilisedTick(now)) yield return m;
        foreach (var m in PresenceEnteredTick(now)) yield return m;
        for (int i = 0; i < _monsterPoise.Length && i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0) { _stunSeen.Remove(i); _heavyStunSeen.Remove(i); continue; }
            var poise = _monsterPoise[i];
            if (poise.HeavyStunned(now)) { if (_heavyStunSeen.Add(i)) foreach (var m in OnMonsterHeavyStunned(i, now)) yield return m; }
            else _heavyStunSeen.Remove(i);
            if (poise.Stunned(now)) { if (_stunSeen.Add(i)) foreach (var m in OnMonsterStunned(i, now)) yield return m; }
            else _stunSeen.Remove(i);
        }
        _stunnedBy.Clear();
    }

    // Death: every charge goes, and the charms' effects. The client ends the buffs itself (CancelOnDeath), so the server
    // forgets them without sending 0x1ec.
    private void OnPlayerDeath()
    {
        _bodach = null;
        _mistRaven = null;
        _spiritVessel = null;
        _dismissedVesselLife = 0;
        if (OnHardcoreDeath is { } told && !_hardcoreDead)
        {
            _hardcoreDead = true;
            told();
        }
        _charges.Clear();
        ClearInfusions();
        ForgetShieldBuffs();
        foreach (var type in Enum.GetValues<ChargeTypePoe2>()) _ = RemoveBuff(PlayerId, SkillChargesPoe2.BuffId(type)).ToList();
        EndCharms();
    }
}
