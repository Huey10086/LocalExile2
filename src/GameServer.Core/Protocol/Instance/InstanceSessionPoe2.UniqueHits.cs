using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the stats of uniques do at a hit of the player's, at one the player takes and at a flask's or skill's use. Where the
/// client works a value out its function is named; the others only have their text, and the amounts are the text's and
/// KeywordPopups' (Intimidate and Withered 4 seconds as written, Arcane Surge "8 seconds by default").
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private bool Chance(int percent) => percent > 0 && (percent >= 100 || MaimRandom.Next(100) < percent);

    // After a hit of the player's own, an attack's or a spell's, on the i-th monster, which had `before` life.
    private IEnumerable<byte[]> UniqueAfterHit(int i, int before, bool attack, uint skillId, double now, bool broken = false, bool frozen = false)
    {
        if (!HitStats || !Poe2PassiveStats.Enabled) yield break;
        var s = PassiveStatBag();
        bool critical = attack ? LastAttackCritical : LastSpellCritical;
        foreach (var m in SurpriseOver(i)) yield return m;
        // "Enemies you Critically Hit get {0}% increased Life Regeneration Rate for 4 seconds" (InstanceSessionPoe2.LateNodes.cs).
        if (critical && S(s, CriticalRegeneration) != 0) _struckCriticallyAt[i] = now;
        foreach (var m in ConquerorsOnHit(i, before, skillId, frozen, now)) yield return m;
        foreach (var m in GainsOnHit(critical, attack, skillId, now)) yield return m;
        foreach (var m in DarknessOnHit(skillId, now)) yield return m;
        if (!attack) foreach (var m in BindOnSpellHit(now)) yield return m;
        if (critical) foreach (var m in BoltOnCritical(i, skillId, now)) yield return m;
        // "Gain Onslaught for 4 seconds on Hit", a chance in its name (0x1427db96b); the hit that kills is one too.
        if (before > 0 && Chance(S(s, "base_onlsaught_on_hit_%_chance"))) foreach (var m in GainOnslaught(OnslaughtSeconds, now)) yield return m;
        if (_monsterLife[i] <= 0)
        {
            // "Recover {0} Mana when you Kill an Enemy with a Critical Hit".
            if (before > 0 && critical && S(s, "recover_X_mana_on_killing_blows_which_are_critical_hits") is > 0 and var mana)
                foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
            // "{0}% chance to gain Onslaught on Killing Hits with this Weapon", as long as Onslaught lasts elsewhere (ours: no text says it).
            if (before > 0 && attack && Chance(StrikingHandLocal("local_chance_to_gain_onslaught_on_killing_blow_%")))
                foreach (var m in GainOnslaught(OnslaughtSeconds, now)) yield return m;
            if (before > 0 && ShattersBroken(broken)) foreach (var m in ShatterCorpse(i)) yield return m;
            yield break;
        }
        foreach (var m in CrystalsOnHit(skillId, i, frozen, now)) yield return m;
        foreach (var m in SoulOfWeakness(i, before, s, now)) yield return m;
        foreach (var m in ExposesOnHit(i, s, now)) yield return m;
        foreach (var m in WitherByNecrotic(i, s, skillId, now)) yield return m;
        foreach (var m in GildMonster(i, skillId, now)) yield return m;
        if (attack) foreach (var m in ChallengeOnHit(i, s, skillId, now)) yield return m;
        foreach (var m in LanceOnHit(i, s, skillId, now)) yield return m;
        if (attack) foreach (var m in HauntMonster(i, skillId, now)) yield return m;
        // "{0}% chance to Intimidate Enemies for 4 seconds on Hit".
        if (Chance(S(s, "chance_to_intimidate_on_hit_%"))) foreach (var m in IntimidateMonster(i, 4, now)) yield return m;
        // "Inflict Abyssal Wasting on Hit".
        if (S(s, "abyssal_wasting_on_hit") != 0) foreach (var m in WasteMonster(i, s, now)) yield return m;
        // "Blind Chilled enemies on Hit".
        if (now < SpellAilmentOf(i).ChillUntil && Chance(S(s, "blind_chilled_enemies_on_hit_%"))) foreach (var m in BlindMonster(i, now, skillId)) yield return m;
        // "Critical Hits Break {0} Armour".
        if (critical) foreach (var m in BreakArmour(skillId, i, S(s, "global_apply_X_armour_break_on_crit"), now)) yield return m;
        if (_monsterLife[i] <= 0) yield break;
        // "Hits Daze enemies that are on full life": on it before the hit.
        if ((before >= SpellMaximumLife(i) || CountsAsFullLife(i)) && S(s, "daze_on_hit_vs_enemies_at_full_life") != 0) foreach (var m in DazeMonster(i, now, skillId)) yield return m;
        // "Aggravate Bleeding on targets you Critically Hit with Attacks": what is on it at the hit, not what the hit inflicts (inferred).
        if (attack && critical && Chance(S(s, "aggravate_bleeding_on_attack_crit_chance_%"))) AggravateBleeding(i);
        // "Inflict Elemental Exposure on Hit": its value is the Exposure's own percent, as a skill's of the name is.
        if (S(s, "all_exposure_on_hit_magnitude") is > 0 and var exposure) foreach (var m in ExposeMonster(i, ExposureSeconds, now, exposure)) yield return m;
        foreach (var m in AnaemiaOnHit(i, skillId, now)) yield return m;
        // "Debilitate Enemies on Hit while you have an Emerald and a Sapphire socketed in your tree" and its two likes.
        if (S(s, "apply_debilitate_on_hit_while_emerald_sapphire_socketed") != 0 && TreeHolds("Dex", "Int")) foreach (var m in DebilitateMonster(i, DebilitateSeconds, now)) yield return m;
        if (S(s, "apply_blind_on_hit_while_ruby_sapphire_socketed") != 0 && TreeHolds("Str", "Int")) foreach (var m in BlindMonster(i, now, skillId)) yield return m;
        if (S(s, "apply_exposure_on_hit_while_ruby_emerald_socketed") != 0 && TreeHolds("Str", "Dex")) foreach (var m in ExposeMonster(i, ExposureSeconds, now)) yield return m;
        if (attack)
        {
            foreach (var m in SocketablesAfterAttack(i, skillId, s, now)) yield return m;
            yield break;
        }
        // "Spells have a {0}% chance to inflict Withered for 4 seconds on Hit".
        if (Chance(S(s, "spells_have_x%_chance_inflict_withered_on_hit"))) foreach (var m in Wither(i, 4, skillId, now)) yield return m;
        // "Critical Hits with Spells apply {0} Stack of Critical Weakness".
        if (critical) foreach (var m in WeakenToCriticals(i, S(s, "apply_X_stacks_of_critical_weakness_on_critical_hit_with_spells"), skillId, now)) yield return m;
    }

    // The increased damage taken a monster has from the player's own ailments on it: "Enemies Frozen by you take {0}% increased
    // Damage", "Enemies Chilled by your Hits increase damage taken by Chill Magnitude", "Enemies take {0}% increased Damage for each
    // Elemental Ailment type among your Ailments on them".
    private double TakenForAilments(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 0;
        var s = CombatStatsLocked(now);
        return (IsMonsterFrozen(i, now) ? S(s, "frozen_monsters_take_increased_damage") : 0)
            + (S(s, "enemies_chilled_by_hits_take_damage_increased_by_chill_effect") != 0 ? MonsterChillSlow(i, now) * 100 : 0)
            + (S(s, "elemental_ailment_types_apply_damage_taken_+%") is not 0 and var each ? each * ElementalAilmentsOn(i, now) : 0);
    }

    // "Bleeding you inflict is Aggravated": the chance to aggravate it, all of it with either flag (0x1427ae610).
    private bool AggravatesBleeding()
    {
        if (!Poe2PassiveStats.Enabled) return false;
        var s = PassiveStatBag();
        return S(s, "aggravate_inflicted_bleeding") != 0 || S(s, "keystone_crimson_assault") != 0 || Chance(S(s, "base_aggravate_bleeding_when_inflicted_chance_%"));
    }

    // What an attack hit adds to or takes from a physical part of the damage taken, after its mitigation (ours: the client reads neither
    // stat): "{0} Physical Damage taken from Attack Hits", "... from Projectile Attacks".
    private int PhysicalAttackTaken(Poe2Monsters.Attack attack)
    {
        if (!HitStats || !Poe2PassiveStats.Enabled) return 0;
        var s = PassiveStatBag();
        return S(s, "physical_damage_taken_+") + (!_playerHitKind.Attack ? 0 : S(s, "physical_attack_damage_taken_+") + (attack.Projectile is not null ? S(s, "physical_ranged_attack_damage_taken_+") : 0));
    }

    // "{0}% of Melee Physical Damage taken reflected to Attacker": a hit of what the player took, which the monster's armour meets.
    private IEnumerable<byte[]> ReflectMelee(int monster, Poe2Monsters.Attack attack, double now)
    {
        if (!HitStats || !Poe2PassiveStats.Enabled || attack.Projectile is not null || !MonsterAlive(monster)
            || S(PassiveStatBag(), "melee_physical_damage_taken_%_to_deal_to_attacker") is not (> 0 and var share)) yield break;
        double physical = HitPart(Poe2DamageType.Physical) * share / 100.0;
        if (physical <= 0) yield break;
        NoteHitSkill(monster, 0);
        var parts = new DamagePoe2 { Physical = physical };
        if (CombatRules) parts = MitigateAttack(monster, 0, new AttackRoll((int)Math.Round(physical), 0, null), parts, now);
        foreach (var m in WithParts(parts, () => DamageMonster(monster, WholeHit(parts.Total), now, mitigated: CombatRules))) yield return m;
    }

    // "Lose {0} Life when you use a Skill" (0x1427f050a), never the last point (ours).
    private IEnumerable<byte[]> LoseLifeOnUse()
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "lose_x_life_when_you_use_skill") is not (> 0 and var lost) || Math.Min(lost, _playerLife - 1) is not (> 0 and var life)) return [];
        _playerLife -= life;
        LostLife(life);
        measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "life", cause = "skill_use", before = _playerLife + life, after = _playerLife, maximum = _maximumLife });
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
    }

    // "Gain Arcane Surge when you use a Mana Flask", "Using a Mana Flask grants Guard equal to {0}% of Flask's recovery amount for 4 seconds".
    private IEnumerable<byte[]> ManaFlaskUsed(double amount, double now)
    {
        var s = PlayerStatBag();
        if (S(s, "gain_arcane_surge_on_mana_flask_use") != 0) foreach (var m in GrantArcaneSurge(0, ArcaneSurgeSeconds, now)) yield return m;
        foreach (var m in GainGuard((int)(amount * S(s, "using_mana_flask_grants_%_recovery_amount_as_guard_for_4s") / 100), 4, now)) yield return m;
    }

    private const string WeaponCriticalOverride = "override_weapon_base_critical_strike_chance";

    // The thorns' critical hit: their own base chance (0x142743653) with the critical increases, and their bonus
    // (0x14274bb70: base_thorns_critical_strike_multiplier_+ on top of every hit's).
    private double ThornsCritical(IReadOnlyDictionary<string, int> bag)
    {
        if (!CombatRules || S(bag, "base_thorns_critical_strike_chance") is not (> 0 and var chance)) return 1;
        int all = Poe2OffenceCalc.CriticalChance(chance, S(bag, "additional_base_critical_strike_chance"),
            S(bag, "critical_strike_chance_+%") + S(bag, "thorns_critical_strike_chance_+%"), 0);
        if (CombatRandom.NextDouble() * 10000 >= all) return 1;
        return 1 + Poe2OffenceCalc.CriticalBonus(100, S(bag, "base_critical_strike_multiplier_+") + S(bag, "base_thorns_critical_strike_multiplier_+")   // 0x14274bc3a
            + S(bag, "thorns_critical_strike_multiplier_+"), 0, 0) / 100.0;
    }

    private double _shieldLoss;

    private IEnumerable<byte[]> LoseEnergyShield(int perMinute, double now)
    {
        double from = _rechargeFrom;
        _rechargeFrom = now;
        if (_playerLife <= 0 || _playerEnergyShield <= 0) { _shieldLoss = 0; yield break; }
        _shieldLoss += _maximumEnergyShield * perMinute / 6000.0 * Math.Max(0, now - from);
        int whole = Math.Min(_playerEnergyShield, (int)_shieldLoss);
        if (whole <= 0) yield break;
        _shieldLoss -= whole;
        _playerEnergyShield -= whole;
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
    }

    // "You cannot be Chilled for {0} seconds after being Chilled" and the other three: from the moment it is put on.
    private void PreventAilment(PlayerAilmentPoe2 ailment, double now)
    {
        string? stat = ailment switch
        {
            PlayerAilmentPoe2.Chill => "chill_prevention_ms_when_chilled", PlayerAilmentPoe2.Freeze => "freeze_prevention_ms_when_frozen",
            PlayerAilmentPoe2.Ignite => "ignite_prevention_ms_when_ignited", PlayerAilmentPoe2.Shock => "shock_prevention_ms_when_shocked", _ => null,
        };
        if (stat is not null && Poe2PassiveStats.Enabled && S(PassiveStatBag(), stat) is > 0 and var ms)
            _ailmentImmuneUntil[ailment] = Math.Max(_ailmentImmuneUntil.GetValueOrDefault(ailment), now + ms / 1000.0);
    }

    private IEnumerable<byte[]> GainOnslaught(double seconds, double now) =>
        GrantSupportBuff(0, "onslaught", seconds, now, ("skill_speed_+%", 19626u, 20), ("base_movement_velocity_+%", 173, 10));

    // What unique charms do at their use or while their effect lasts: Onslaught "20% increased Skill Speed and 10% increased Movement
    // Speed" (KeywordPopups Onslaught), "Defend with 200% of Armour", "Recover Life equal to {0}% of Mana Flask's Recovery Amount".
    private IEnumerable<byte[]> UniqueCharmUsed(IReadOnlyDictionary<string, int> local, Dictionary<string, int> stats, double seconds, double now)
    {
        if (local.GetValueOrDefault("charm_gain_onslaught_during_effect") != 0)
            foreach (var m in GainOnslaught(seconds, now)) yield return m;
        foreach (string during in CharmsDuring)
            if (local.GetValueOrDefault(during) is var value and not 0) _charmStats[during] = (now + seconds, value);
        if (local.GetValueOrDefault("charm_create_consecrated_ground_when_used") != 0)
            foreach (var m in AddGround(new GroundSpecPoe2("Consecration", 0, (Walk.Cell(now).X, Walk.Cell(now).Y), AreaCells(local.GetValueOrDefault("charm_create_consecrated_ground_when_used_radius")),
                local.GetValueOrDefault("charm_create_consecrated_ground_when_used_duration_ms") / 1000.0, Hostile: false, Key: "charm consecrated", Limit: 1), now)) yield return m;
        if (local.GetValueOrDefault("charm_defend_with_double_armour_during_effect") != 0)
        {
            _supportBuffs[CharmArmour] = now + seconds;
            foreach (var m in GiveSpiritStats(CharmArmour, now, ("double_armour_effect", 0x5043u, 1))) yield return m;
        }
        double life = FlaskAmount(Poe2FlaskRules.Kind.Mana, stats) * local.GetValueOrDefault("charm_recover_life_equal_to_x%_of_mana_flask_recovery_amount") / 100,
            mana = FlaskAmount(Poe2FlaskRules.Kind.Life, stats) * local.GetValueOrDefault("charm_recover_mana_equal_to_x%_of_life_flask_recovery_amount") / 100;
        if (life > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life)) yield return m;
        if (mana > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
    }

    private const string CharmArmour = "charm_double_armour";

    // What the worn life or mana flask recovers.
    private double FlaskAmount(Poe2FlaskRules.Kind kind, Dictionary<string, int> stats) => _flasks.Items.Select(entry =>
        _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is { Flask: { } flask } type && Poe2FlaskRules.KindOf(flask) == kind
            && Poe2FlaskRules.UseOf(flask, entry.Item.Quality, LocalFlaskStats(entry.Item, type), stats) is var use ? use.Life + use.Mana : 0).FirstOrDefault(v => v > 0);
}
