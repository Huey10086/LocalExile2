using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Buffs that only unique items grant, on while the item is worn (InstanceSessionPoe2.ModSkills.cs): what they do is their own text
/// (ActiveSkills), the numbers are the skill's at the level the item gives (gems.json).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string SirensScalesEffect = "SirensScalesPlayer", BastionEffect = "BastionOfLightPlayer", BastionBuff = "bastion_of_light_buff";

    private double _itemBuffsFrom = double.NaN;

    private IEnumerable<byte[]> ItemBuffsTick(double now)
    {
        double passed = double.IsNaN(_itemBuffsFrom) ? 0 : Math.Max(0, now - _itemBuffsFrom);
        _itemBuffsFrom = now;
        return [.. WornBlinksTick(now), .. SirensScalesTick(passed, now), .. BastionTick(now), .. SerpentBearerTick(passed), .. StoneWardTick(), .. ArcticTombTick(now), .. RadianceTick(now), .. FlamewalkerTick(now), .. IdleHandsTick(passed, now), .. EnduringLegacyTick(now), .. DivineStrikesTick(now), .. PragmatismTick(now), .. PossessionShown(now), .. ItemTriggersTick(now)];
    }

    // ---- Nightscale: Siren's Scales ----

    private double _scalesDue;

    // "While active, constantly drains your mana to harness the scales of Diamora, reducing the amount of Physical and Cold Hit Damage taken."
    private IEnumerable<byte[]> SirensScalesTick(double passed, double now)
    {
        if (StatsWhileOn(SirensScalesEffect) is not { } stats || _playerLife <= 0) { _scalesDue = 0; return GiveSpiritStats(SirensScalesEffect, now); }
        int perMinute = stats.GetValueOrDefault("skill_mana_degeneration_per_minute");
        List<byte[]> sent = [.. GiveSpiritStats(SirensScalesEffect, now, ("mana_degeneration_per_minute", Poe2Build.Stat(0x42d), perMinute),
            ("physical_damage_taken_+", Poe2Build.Stat(0x48a), stats.GetValueOrDefault("skill_physical_damage_taken_+")), ("cold_damage_taken_+", Poe2Build.Stat(0x2047), stats.GetValueOrDefault("skill_cold_damage_taken_+")))];
        _scalesDue += perMinute / 60.0 * passed;
        int whole = (int)_scalesDue;
        _scalesDue -= whole;
        if (Math.Min(whole, _playerMana) is not (> 0 and var lost)) return sent;
        _playerMana -= lost;
        sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
        return sent;
    }

    // The cast of the skill that an item's buff triggers, the second one of its place (SecondSkills); null without the buff.
    private SkillCastPoe2? TriggeredByBuff(string buff, double now) =>
        SocketedSkill(buff) is uint skill && PersistentOn(buff) && HandSkillOf(skill | FurtherSkill) is { } second && RecordOf(second.Id) is { } record
            ? CastOf(record, second.Effect.Effect.Id, 0, null, (0, 0), now, repeat: false, null) with { Start = now, Seconds = 0, Triggered = true } : null;

    private byte[] ShowBuffsTrigger(uint skillId, double now)
    {
        var at = Walk.Cell(now);
        return InstanceSkillsPoe2.TriggeredAction(PlayerId, skillId, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags);
    }

    // ---- Quatl's Molt: Serpent Bearer ----

    private const string SerpentBearerEffect = "SerpentBearerPlayer";
    private double _venom;

    /// <summary>The Venom Serpent Bearer has stored.</summary>
    public int VenomStored { get { lock (_lock) return (int)_venom; } }

    // "While active, store Venom while you Sprint."
    private IEnumerable<byte[]> SerpentBearerTick(double passed)
    {
        if (StatsWhileOn(SerpentBearerEffect) is not { } stats || _playerLife <= 0) _venom = 0;
        else if (_sprinting)
            _venom = Math.Min(stats.GetValueOrDefault("serpent_bearer_maximum_stored_poison_damage"), _venom + stats.GetValueOrDefault("serpent_bearer_gains_venom_per_minute") / 60.0 * passed);
        return [];
    }

    // "When your sprint ends, this skill is Triggered to unleash the stored Venom to damage and apply Necrotic Poison to enemies around you."
    // The nova's hit is as Plague Bearer's, whose stats it has.
    private IEnumerable<byte[]> ReleaseVenom(double now)
    {
        double stored = _venom;
        _venom = 0;
        if (stored < 1 || _playerLife <= 0 || StatsWhileOn(SerpentBearerEffect) is not { } stats || TriggeredByBuff(SerpentBearerEffect, now) is not { } cast) return [];
        return [ShowBuffsTrigger(cast.SkillId, now), .. StoredNova(cast, stored, stats.GetValueOrDefault("serpent_bearer_maximum_stored_poison_damage"), "plague_bearer_nova_area_+%_final_per_incubation_%", now)];
    }

    // ---- Titanrot Cataphract: Stone Ward ----

    private const string StoneWardEffect = "StoneWardPlayer";
    private double _stoneWard, _stoneGuardUntil = double.NegativeInfinity;

    /// <summary>The damage prevention Stone Ward has stored: the Guard its use gives.</summary>
    public int StoneWardStored { get { lock (_lock) return (int)_stoneWard; } }

    // "While active, stores a portion of Physical Damage you prevent from Hits you take", none while its Guard is there
    // (display_cannot_gain_stone_ward_buildup_while_you_have_stone_ward_guard).
    private void StoreInStoneWard(int prevented, double now)
    {
        if (prevented <= 0 || now < _stoneGuardUntil && PlayerGuard(now) > 0 || StatsWhileOn(StoneWardEffect) is not { } stats) return;
        _stoneWard = Math.Min(stats.GetValueOrDefault("stone_ward_maximum_stored_mitigated_physical_damage"),
            _stoneWard + prevented * stats.GetValueOrDefault("stone_ward_gains_%_of_mitigated_physical_damage_as_guard") / 100.0);
    }

    private IEnumerable<byte[]> StoneWardTick()
    {
        if (_stoneWard > 0 && (_playerLife <= 0 || StatsWhileOn(StoneWardEffect) is null)) _stoneWard = 0;
        return [];
    }

    // "Using this skill creates an armour of stone, granting Guard based on the amount of damage prevention stored."
    private IEnumerable<byte[]> RaiseStoneWard(SkillCastPoe2 cast, double now)
    {
        if (cast.Gem is not { } gem) return [];
        double seconds = SkillCooldownPoe2.SkillStats(gem, cast.Level).GetValueOrDefault("stone_ward_guard_duration_ms") / 1000.0;
        int guard = (int)_stoneWard;
        _stoneWard = 0;
        _stoneGuardUntil = now + seconds;
        return GainGuard(guard, seconds, now);
    }

    // ---- Icetomb: Arctic Tomb ----

    private const string ArcticTombEffect = "ArcticTombPlayer", ArcticTombBuff = "arctic_tomb_stage";
    private int _tombStages;
    private double _nextTombStage = double.NaN;

    /// <summary>The stages of Arctic Tomb.</summary>
    public int ArcticTombStages { get { lock (_lock) return _tombStages; } }

    // "While active, periodically grants stages of an icy barrier that gives you more Armour per stage."
    private IEnumerable<byte[]> ArcticTombTick(double now)
    {
        if (StatsWhileOn(ArcticTombEffect) is not { } stats || _playerLife <= 0 || SocketedSkill(ArcticTombEffect) is not uint skill)
        {
            bool had = _tombStages > 0;
            (_tombStages, _nextTombStage) = (0, double.NaN);
            return had ? [.. RemoveBuff(PlayerId, ArcticTombBuff), .. GiveSpiritStats(ArcticTombEffect, now), .. SheetDefencesNow(now)] : [];
        }
        double every = Math.Max(1, stats.GetValueOrDefault("arctic_tomb_stages_gained_every_x_ms")) / 1000.0;
        if (double.IsNaN(_nextTombStage)) _nextTombStage = now + every;
        if (now < _nextTombStage) return [];
        _nextTombStage += every;
        if (_tombStages >= stats.GetValueOrDefault("arctic_tomb_maximum_number_of_stages")) return [];
        _tombStages++;
        return [.. ApplyBuff(PlayerId, ArcticTombBuff, double.PositiveInfinity, now, skill, stacks: _tombStages), .. TombArmour(stats, now)];
    }

    private IEnumerable<byte[]> TombArmour(IReadOnlyDictionary<string, int> stats, double now)
    {
        List<byte[]> sent = [.. _tombStages == 0 ? GiveSpiritStats(ArcticTombEffect, now)
            : GiveSpiritStats(ArcticTombEffect, now, ("arctic_tomb_total_armour_+%_final", Poe2Build.Stat(0x6b01), _tombStages * stats.GetValueOrDefault("arctic_tomb_armour_+%_final_per_stage")))];
        sent.AddRange(SheetDefencesNow(now));
        return sent;
    }

    // "Being Hit by an Enemy while you have this buff consumes all stages to Trigger Arctic Force, releasing a burst of Cold Spell damage around
    // you": its damage and its area are by the stages.
    private IEnumerable<byte[]> BreakArcticTomb(double now)
    {
        if (_tombStages == 0 || StatsWhileOn(ArcticTombEffect) is not { } stats || TriggeredByBuff(ArcticTombEffect, now) is not { Effect: { } effect } cast || !CooldownReady(cast, now)) return [];
        int stages = _tombStages;
        (_tombStages, _nextTombStage) = (0, double.NaN);
        StartCooldown(cast);
        List<byte[]> sent = [.. RemoveBuff(PlayerId, ArcticTombBuff), .. TombArmour(stats, now), ShowBuffsTrigger(cast.SkillId, now)];
        if (Poe2Spells.Resolve(effect, cast.Combat) is not { Parts: [var part, ..] } def) return sent;
        part = part with { Hit = [new(Poe2DamageType.Cold, stages * part.Stat("arctic_tomb_minimum_added_cold_damage_per_stage"), stages * part.Stat("arctic_tomb_maximum_added_cold_damage_per_stage"))] };
        def = def with { Kind = SpellKind.Nova, Parts = [part] };
        var (more, area) = SpellSupports(cast);
        var force = new SpellCast(cast, def, more, area * Math.Sqrt(1 + stages * part.Stat("arctic_tomb_area_of_effect_+%_final_per_stage") / 100.0));
        Schedule(now, t => SpellHitArea(force, part, Walk.Cell(t), SpellRadius(part.Radius, force), t));
        return sent;
    }

    // A buff's own damage as the spells' model has it: "Ignites as though dealing {0} to {1} Fire damage".
    private SpellCast? BuffDamage(string buff, double now) =>
        SocketedSkill(buff) is uint skill && PersistentOn(buff) && RecordOf(skill) is { } record
            ? DamageOfCast(CastOf(record, buff, 0, null, (0, 0), now, repeat: false, null) with { Start = now, Seconds = 0, Triggered = true }) : null;

    private SpellCast? DamageOfCast(SkillCastPoe2 cast)
    {
        if (cast.Effect is not { } effect || Poe2Spells.Resolve(effect, cast.Combat, any: true) is not { Parts: [{ Hit.Count: > 0 }, ..] } def) return null;
        var (more, area) = SpellSupports(cast);
        return new SpellCast(cast, def with { Kind = SpellKind.Nova }, more, area);
    }

    // ---- Radiant Grief: Radiance ----

    internal const string LightRadiusIsArea = "additive_modifiers_to_light_radius_also_apply_to_area_of_effect";

    // How often it ignites is not in the data. An ignite of the same source does not add up, so only the roll of its damage and how soon one that
    // comes near burns hang on it (inferred: as Torchoak Step's).
    private double _nextRadiance;

    // "Emit radiant light from your helmet, Igniting enemies in an Area around you based on your Light Radius."
    private IEnumerable<byte[]> RadianceTick(double now)
    {
        const string Effect = "RadiancePlayer";
        if (!PersistentOn(Effect)) { _nextRadiance = 0; yield break; }
        if (now < _nextRadiance || _playerLife <= 0) yield break;
        _nextRadiance = now + TotemIgniteSeconds;
        if (BuffDamage(Effect, now) is not { } light) yield break;
        var (part, at) = (light.Def.First, Walk.Cell(now));
        double radius = SpellRadius(part.Radius, light);
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, at, radius, now))
                foreach (var m in IgniteAs(light, part, i, now)) yield return m;
    }

    private IEnumerable<byte[]> IgniteAs(SpellCast c, SpellPayload part, int i, double now)
    {
        var fire = (OffenceSpellDamage(c.Cast, part, now) ?? part.Hit).Where(h => h.Type == Poe2DamageType.Fire).ToList();
        double amount = fire.Sum(h => h.Minimum + (h.Maximum - h.Minimum) * _random.NextDouble()) * c.More;
        if (amount < 1) return [];
        Provoke(i);
        return ApplyHitAilments(c.SkillId, s => SpellStat(part, s), f => f == "always_ignite" || SpellFlag(part, f), ModifiersOf(c.Cast), i, [(Poe2DamageType.Fire, (int)Math.Round(amount))], now, attack: false);
    }

    // ---- Birth of Fury: Flamewalker ----

    private const string FlamewalkerEffect = "FlamewalkerPlayer";
    private (double At, (int X, int Y) Where)? _fireTrail;
    // A monster the skill ignited: by how much a second, until when, whom it has been spread to from there, and since when each other one is near.
    private sealed record WalkersIgnite(double PerSecond, double Seconds, double Until, HashSet<int> Had)
    {
        public Dictionary<int, double> Near { get; init; } = [];
    }
    private readonly Dictionary<int, WalkersIgnite> _walkersIgnites = [];

    // "leaving a trail of Ignited Ground with every step", "which lasts 6 seconds"; a ground whose radius is not said has one of 2 metres
    // (KeywordPopups IgnitedGround). How far apart the patches lie: as a monster's own trail (inferred).
    private IEnumerable<byte[]> FlamewalkerTick(double now)
    {
        const double Seconds = 6;
        const int RadiusUnits = 20;
        if (!PersistentOn(FlamewalkerEffect) || _playerLife <= 0 || !GroundEffectsEnabled) { _fireTrail = null; _walkersIgnites.Clear(); yield break; }
        foreach (var m in SpreadWalkersIgnites(now)) yield return m;
        var p = Walk.Cell(now);
        if (_fireTrail is not { } last) { _fireTrail = (now, p); yield break; }
        if (now - last.At < Poe2MonsterModEffects.TrailSeconds || Distance(p, last.Where) < Poe2MonsterModEffects.TrailStepCells || BuffDamage(FlamewalkerEffect, now) is not { } fire) yield break;
        _fireTrail = (now, p);
        var stand = IgnitedGroundOf(fire, fire.Def.First);
        foreach (var m in AddGround(new("IgnitedGround", 0, last.Where, SpellRadius(RadiusUnits, fire), Seconds * ModifiersOf(fire.Cast).DurationMultiplier, Hostile: false, Dot: [], Key: "trail:flamewalker",
            Limit: (int)Math.Ceiling(Seconds / Poe2MonsterModEffects.TrailSeconds) + 1)
        {
            Stand = (i, t) =>
            {
                List<byte[]> sent = [.. stand(i, t)];
                if (_ignitedAt.GetValueOrDefault(i, double.NegativeInfinity) == t) NoteWalkersIgnite(i, [i], t);
                return sent;
            },
        }, now)) yield return m;
    }

    private void NoteWalkersIgnite(int i, HashSet<int> had, double now)
    {
        if (_spellDots.Where(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && d.Monster == i && now < d.Until).MaxBy(d => d.PerSecond) is { } dot)
            // The ground ignites anew with each of its ticks, which come faster than the spread's delay: who is near stays so.
            _walkersIgnites[i] = new(dot.PerSecond, dot.Until - now, dot.Until, had) { Near = _walkersIgnites.GetValueOrDefault(i)?.Near ?? [] };
    }

    // "Ignites inflicted by this Skill Spread to other enemies that stay within {0} metres for {1} seconds": "a new, matching ailment", which
    // can spread further, "but never back to the same target twice" (KeywordPopups AilmentSpread).
    private IEnumerable<byte[]> SpreadWalkersIgnites(double now)
    {
        if (_walkersIgnites.Count == 0 || StatsWhileOn(FlamewalkerEffect) is not { } stats) yield break;
        double reach = AreaCells(stats.GetValueOrDefault("flamewalker_ignite_proliferation_radius")), delay = stats.GetValueOrDefault("active_skill_ignite_proliferation_delay_ms") / 1000.0;
        foreach (var (i, ignite) in _walkersIgnites.ToList())
        {
            if (now >= ignite.Until || !MonsterAlive(i)) { _walkersIgnites.Remove(i); continue; }
            var at = MonsterCell(i, now);
            for (int k = 0; k < _monsters.Count; k++)
            {
                if (ignite.Had.Contains(k) || !MonsterAlive(k) || !InArea(k, at, reach, now)) { ignite.Near.Remove(k); continue; }
                if (!ignite.Near.TryGetValue(k, out double since)) { ignite.Near[k] = now; continue; }
                if (now - since < delay || HeldByFrostflame(k, now)) continue;
                ignite.Had.Add(k);
                foreach (var m in SpellAddDot(k, "ignite", ignite.PerSecond, now + ignite.Seconds, now, "ignited")) yield return m;
                _ignitedAt[k] = now;
                Provoke(k);
                _walkersIgnites[k] = new(ignite.PerSecond, ignite.Seconds, now + ignite.Seconds, ignite.Had);
            }
        }
    }

    // ---- Blueflame Bracers: Frostflame ----

    private const string FrostflameEffect = "FrostflameReservationPlayer";
    private readonly Dictionary<int, double> _latched = [];

    // "preventing them from being Ignited further until the Ignite expires".
    private bool HeldByFrostflame(int i, double now) => now < _latched.GetValueOrDefault(i) || now < _frostflame.GetValueOrDefault(i);   // or a Frostflame Nova's

    // "While active, ice latches onto enemies you Ignite, rapidly Freezing them": Volatile Ice, whose freeze buildup grows by the share of the
    // enemy's Ailment Threshold that the ignite deals in a second.
    private void LatchFrostflame(int i, double ignitePercent, double until, double now)
    {
        if (!PersistentOn(FrostflameEffect) || TriggeredByBuff(FrostflameEffect, now) is not { } cast || DamageOfCast(cast) is not { } ice) return;
        _latched[i] = until;
        var part = ice.Def.First;
        int more = (int)Math.Round(ignitePercent * part.Stat("active_skill_hit_damage_freeze_multiplier_+permyriad_final_per_1%_of_target_ailment_threshold_being_dealt_by_ignite_per_second") / 100.0);
        part = part with { Stats = new Dictionary<string, int>(part.Stats) { ["active_skill_hit_damage_freeze_multiplier_+%_final"] = part.Stat("active_skill_hit_damage_freeze_multiplier_+%_final") + more } };
        Schedule(now, t => MonsterAlive(i) ? [ShowBuffsTrigger(cast.SkillId, t), .. SpellHit(ice, part, i, MonsterCell(i, t), t)] : []);
    }

    // ---- Thunderfist: Crackling Palm ----

    private readonly List<double> _palmBolts = [];

    // "When you Hit with Unarmed Melee Attacks, calls down lightning bolts which deal Unarmed Attack damage to all surrounding enemies":
    // "Maximum {0} Bolts per {1} seconds". Inferred: each enemy hit calls one, down on itself.
    private void CallBolt(int i, double now)
    {
        const string Effect = "CracklingPalmPlayer";
        const int Bolt = 1;
        if (MainHand is not null || !PersistentOn(Effect) || SocketedSkill(Effect) is not uint skill || GemOf(skill) is not { } own || TriggeredUse(skill, own.Gem, now) is not { } use) return;
        _palmBolts.RemoveAll(t => now - t >= use.Value(Bolt, "thunderfist_bolt_delay_ms") / 1000.0);
        if (_palmBolts.Count >= use.Value(Bolt, "thunderfist_number_of_bolts_delays")) return;
        _palmBolts.Add(now);
        var at = MonsterCell(i, now);
        Schedule(now, t => AttackArea(use, Bolt, at, SetRadius(use, Bolt), t));
    }

    // ---- Obern's Bastion: Bastion of Light ----

    private double _bastionFrom = double.NaN;

    // "While stationary a Bastion of Light starts to charge. When fully charged, Consecrated Ground is placed at your feet and grants the Bastion
    // of Light Buff which provides Life Regeneration, Movement Speed, Elemental Ailment Immunity and Light Stun Immunity." Inferred: a step
    // takes the charge away, the next one starts at once, and the ground lasts as long as the buff.
    private IEnumerable<byte[]> BastionTick(double now)
    {
        if (StatsWhileOn(BastionEffect) is not { } stats || SocketedSkill(BastionEffect) is not uint skill || _playerLife <= 0 || PlayerStateLocked("is_moving", now) != 0)
        {
            _bastionFrom = double.NaN;
            return [];
        }
        if (double.IsNaN(_bastionFrom)) _bastionFrom = now;
        double full = 10_000.0 / Math.Max(1, stats.GetValueOrDefault("base_bastion_of_light_buildup_permyriad_per_second"));
        if (now < _bastionFrom + full) return [];
        _bastionFrom += full;
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        var at = Walk.Cell(now);
        return
        [
            .. AddGround(new("Consecration", 0, (at.X, at.Y), AreaCells(stats.GetValueOrDefault("bastion_of_light_consecrated_ground_radius")), seconds, Hostile: false, Key: "bastion"), now),
            .. GrantSupportBuff(skill, BastionBuff, seconds, now,
                [
                    ("base_movement_velocity_+%", 0xad, stats.GetValueOrDefault("base_skill_buff_movement_speed_+%_to_apply")),
                    ("base_life_regeneration_rate_per_minute", 0x78, stats.GetValueOrDefault("base_skill_buff_life_regeneration_rate_per_minute_to_apply")),
                    ("base_immune_to_elemental_ailments", Poe2Build.Stat(0x6a62), 1), ("cannot_be_light_stunned", Poe2Build.Stat(0x523f), 1),
                ]),
        ];
    }
}
