using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Skills that ascendancy nodes grant and no other system plays (Agents/docs/poe2-passive-tree.md, "Skills of ascendancy nodes"):
/// <list type="bullet">
/// <item>Time Freeze: time_stopped on the enemies within its radius: they do nothing for its duration.</item>
/// <item>Time Snap: the other skills' cooldowns are over.</item>
/// <item>Temporal Rift: back to the oldest afterimage's place, life, mana and energy shield.</item>
/// <item>Elemental Storm (a critical hit with a spell), Elemental Expression (a melee critical hit) and Hollow Resonance (any
/// critical hit of another skill): triggered, each with its own cooldown.</item>
/// <item>Demon Form: Demonflame each second, more spell damage and life lost for each, faster casts.</item>
/// <item>Into the Breach: Flames of Chayula appear around the player as remnants.</item>
/// <item>Meditate: the energy shield recharges at once, faster and past its maximum, until damage is taken or the button is let go.</item>
/// <item>Unbound Avatar: Unbound Fury from elemental ailments (KeywordPopups UnboundFury), spent on more elemental damage.</item>
/// </list>
/// The numbers are gems.json's.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    static void RegisterAscendancySkills(SkillRegistryPoe2 registry)
    {
        registry.Add("EncaseInJadePlayer", new SkillBehaviourPoe2((s, cast) => s.EncaseInJade(cast)));
        registry.Add("TimeFreezePlayer", new SkillBehaviourPoe2((s, cast) => s.FreezeTime(cast)) { Held = false });
        registry.Add("TimeSnapPlayer", new SkillBehaviourPoe2((s, cast) => s.SnapTime(cast)) { Held = false });
        registry.Add(RiftEffect, new SkillBehaviourPoe2((s, cast) => s.StepBack(cast)) { Held = false });
        registry.Add("DemonFormPlayer", new SkillBehaviourPoe2((s, cast) => s.TurnDemon(cast)) { Held = false });
        registry.Add("MeditatePlayer", new SkillBehaviourPoe2((s, cast) => s.Meditate(cast)) { WhileMoving = true, Release = (s, cast) => s.EndMeditation() });
        foreach (string covenant in Covenants.Keys)
            registry.Add(covenant, new SkillBehaviourPoe2((s, cast) => s.FormCovenant(cast)) { Held = false });
        registry.Add(InevitableAgony, new SkillBehaviourPoe2((s, cast) => s.CastAgony(cast)) { Held = false });
        registry.Add(TemperEffect, new SkillBehaviourPoe2((s, cast) => s.TemperWeapon(cast)) { OneChannel = true });
        registry.Add(ApocalypseEffect, new SkillBehaviourPoe2((s, cast) => s.BeginApocalypse(cast)) { Held = false });
        RegisterRitualSacrifice(registry);
        registry.Add("UnboundAvatarPlayer", new SkillBehaviourPoe2((s, cast) => s.BecomeUnbound(cast)) { Held = false });
    }

    // ---- Chronomancer: Time Freeze and Time Snap ----

    private const string TimeStopBuff = "time_stop_debuff";
    private readonly Dictionary<int, double> _timeStopped = [];

    /// <summary>Whether time is stopped for the i-th monster.</summary>
    public bool IsTimeStopped(int i, double now) { lock (_lock) return now < _timeStopped.GetValueOrDefault(i, double.NegativeInfinity); }

    // When time was stopped for a monster: "Affected Enemies have Time Freeze duration halved for each time they've been Time Frozen
    // in the past 30 seconds" (the client's text of time_freeze_resistance_duration_ms).
    private readonly Dictionary<int, List<double>> _timeStops = [];

    private IEnumerable<byte[]> FreezeTime(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem) return [];
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0) return [];
            var own = SkillCooldownPoe2.SkillStats(gem, cast.Level);
            var modifiers = ModifiersOf(cast);
            double seconds = own.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier;
            double radius = AreaCells(own.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * modifiers.RadiusMultiplier;
            var at = Walk.Cell(now);
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, at, radius + AreaSlack, now)) continue;
                Provoke(i);
                if (!_timeStops.TryGetValue(i, out var stops)) stops = _timeStops[i] = [];
                stops.RemoveAll(t => now - t >= own.GetValueOrDefault("time_freeze_resistance_duration_ms") / 1000.0);
                double lasts = seconds / Math.Pow(2, stops.Count);
                stops.Add(now);
                _timeStopped[i] = now + lasts;
                HoldMonster(i, now + lasts);
                sent.AddRange(ApplyBuff(MonsterId(i), TimeStopBuff, lasts, now, cast.SkillId));
            }
            return sent;
        }, cancellable: true);
        return [];
    }

    // ---- Blood Mage: Dominate ----

    private const string DominateEffect = "DominatePlayer";

    // "Curse causes monsters to be raised as Temporary Minions when slain" (curse_dominate): the monster itself, for the skill's
    // second duration, in its body's place. The client scales base_dominate_minion_damage_%_to_apply with the curse's magnitude
    // (0x142818ec0) and names it "Dominated Minion damage: 50%"; inferred from that wording, which says More elsewhere: the share of its
    // damage it deals. Not known, so not raised: a unique monster.
    private void RaiseDominated(int i, double now)
    {
        if (_monsters[i].Object.Rarity == MonsterRarity.Unique || !DebuffsOn(i, now).Any(d => d.EffectId == DominateEffect)
            || MonsterModStat(i, "cannot_be_dominated") != 0 || SocketedSkill(DominateEffect) is not uint skill) return;
        var stats = SkillStatBag(skill);
        double share = Math.Round(stats.GetValueOrDefault("base_dominate_minion_damage_%_to_apply") * Math.Max(0, 100 + BagStat("curse_effect_+%")) / 100.0,
            MidpointRounding.AwayFromZero) / 100;
        double seconds = stats.GetValueOrDefault("base_secondary_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        Schedule(now, t =>
        {
            if (_monsterLife[i] > 0 || _usedCorpses.Contains(i)) return [];
            var cell = CorpseCell(i, t);
            return [.. ConsumeCorpse(new(i, MonsterId(i), cell, 0), skill, t),
                .. SpawnMinion(_monsters[i], cell, seconds, skill, 0, t, m => m.SupportDamageMore *= share)];
        });
    }

    // The swing under way is lost and the monster waits (as SpellFreeze).
    private void HoldMonster(int i, double until)
    {
        var s = _monsterStates[i];
        (s.Hit, s.Curse) = (null, null);
        s.FreeAt = Math.Max(s.FreeAt, until);
        s.NextDecision = Math.Max(s.NextDecision, until);
    }

    private IEnumerable<byte[]> SnapTime(SkillCastPoe2 cast)
    {
        ScheduleAction(cast.Start + cast.Seconds, _ =>
        {
            foreach (uint skill in _skillCooldowns.Skills.Where(k => k != cast.SkillId).ToList()) _skillCooldowns.Clear(skill);
        }, cancellable: true);
        return [];
    }

    // ---- Chronomancer: Temporal Rift ----

    private const string RiftEffect = "TemporalRiftPlayer";
    private readonly List<(double At, (int X, int Y) Cell, int Life, int Mana, int Shield)> _afterimages = [];

    /// <summary>How many afterimages of the player there are.</summary>
    internal int Afterimages { get { lock (_lock) return _afterimages.Count; } }

    // One each temporal_rift_snapshot_interval, the last temporal_rift_maximum_snapshots of them. The client is told of none: which
    // message draws them is not known.
    private void LeaveAfterimages(double now)
    {
        if (_playerLife <= 0 || StatsWhileOn(RiftEffect) is not { } stats || stats.GetValueOrDefault("temporal_rift_snapshot_interval") is not (> 0 and var ms))
        {
            _afterimages.Clear();
            return;
        }
        if (_afterimages.Count > 0 && now < _afterimages[^1].At + ms / 1000.0 - 1e-6) return;
        _afterimages.Add((now, Walk.Cell(now), _playerLife, _playerMana, _playerEnergyShield));
        if (_afterimages.Count > stats.GetValueOrDefault("temporal_rift_maximum_snapshots")) _afterimages.RemoveAt(0);
    }

    // The three are put to what they were, up or down, but not past what they may be now.
    private IEnumerable<byte[]> StepBack(SkillCastPoe2 cast)
    {
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0 || _afterimages.Count == 0) return [];
            var past = _afterimages[0];
            _afterimages.Clear();
            _phasedRemoved++;
            EndPlayerActions(now);
            SetDown(past.Cell, now);
            // Back over stairs or the like that his minions came along on: they follow him back. After an ordinary step they walk (ours).
            _minionsLeftBehind |= past.At < _minionsBroughtAt;
            _playerLife = Math.Min(past.Life, LifeKept());
            _playerMana = Math.Min(past.Mana, ManaKept());
            _playerEnergyShield = Math.Min(past.Shield, _maximumEnergyShield);
            return [InstanceMovementPoe2.Teleport(PlayerId, past.Cell.X, past.Cell.Y), InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife),
                InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool),
                InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)];
        }, cancellable: true);
        return [];
    }

    // ---- What a critical hit triggers ----

    private const string ElementalStormEffect = "ElementalStormPlayer", ExpressionEffect = "ElementalExpressionTriggeredPlayer", ResonanceEffect = "HollowResonancePlayer";

    // Stormweaver, "Trigger Elemental Storm on Critical Hit with Spells": of the hit's highest elemental type, none without one, at the
    // enemy hit. It hits every tornado_base_damage_interval_ms, the first time after one interval (inferred), and hinders.
    private IEnumerable<byte[]> TriggerElementalStorm(IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled, int i, double now)
    {
        if (BagStat("trigger_elemental_storm_on_crit") == 0 || _playerLife <= 0 || SocketedSkill(ElementalStormEffect) is not uint id
            || _player.Skills?.FirstOrDefault(s => s.Id == id) is not { } record) return [];
        var elements = rolled.Where(r => r.Amount > 0 && r.Type is (Poe2DamageType.Fire or Poe2DamageType.Cold or Poe2DamageType.Lightning)).ToList();
        if (elements.Count == 0) return [];
        string part = $"ElementalStorm{elements.MaxBy(r => r.Amount).Type}Player";
        var (from, at) = (Walk.Cell(now), MonsterCell(i, now));
        var cast = CastOf(record, ElementalStormEffect, 0, null, (at.X - from.X, at.Y - from.Y), now, repeat: false, null) with { Start = now, Seconds = 0, Triggered = true };
        if (cast.Effect is not { } effect || Poe2Spells.Resolve(effect, cast.Combat) is not { } def || def.Parts.FirstOrDefault(p => p.Id == part) is not { } hits
            || !CooldownReady(cast, now) || !SpendMana(id, out var spent)) return [];
        StartCooldown(cast);
        _triggeredAt = now;
        def = SupportMechanicsPoe2.WithDuration(def with { Parts = [def.First, hits] }, cast.DurationMore);
        var (more, area) = SpellSupports(cast);
        var storm = new SpellCast(cast, def, more, area);
        double interval = def.First.Stat("tornado_base_damage_interval_ms", 250) / 1000.0, radius = SpellRadius(def.First.Radius, storm);
        for (int k = 1; k * interval <= def.First.DurationMs / 1000.0 + 1e-9; k++)
            Schedule(now + k * interval, t =>
            {
                var sent = new List<byte[]>();
                for (int m = 0; m < _monsters.Count; m++)
                    if (MonsterAlive(m) && InArea(m, at, radius, t)) sent.AddRange(HinderMonster(m, id, t));
                sent.AddRange(SpellHitArea(storm, def.Main!, at, radius, t));
                return sent;
            });
        return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags), .. spent];
    }

    // The use of an attack skill that a critical hit triggers, its cooldown started; null when it is not ready.
    private AttackUse? TriggeredAttack(string effect, double now, List<byte[]> sent, (int X, int Y) at)
    {
        if (_playerLife <= 0 || SocketedSkill(effect) is not uint id || GemOf(id) is not { } g || AttackCast(id, now) is not { } cast) return null;
        cast = cast with { Start = now, Seconds = 0, Triggered = true };
        if (TriggeredUse(id, g.Gem, now) is not { } use || !CooldownReady(cast, now) || !SpendMana(id, out var spent)) return null;
        StartCooldown(cast);
        _triggeredAt = now;
        sent.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags));
        sent.AddRange(spent);
        return use;
    }

    // After a critical hit of the player's own on the i-th monster (scheduled: not in the middle of that hit).
    private void OnOwnCritical(uint skill, int i, bool melee, double now) => OnOwnCritical(skill, i, MonsterCell(i, now), melee, now);

    // `i`: null for one on a bell of Hollow Focus.
    private void OnOwnCritical(uint skill, int? i, (int X, int Y) at, bool melee, double now)
    {
        // Martial Artist, "Critical Hits with other Skills will cause the bell to ring out, damaging nearby enemies": around the player.
        if (SocketedSkill(ResonanceEffect) is uint bell && bell != skill)
            Schedule(now, t =>
            {
                var sent = new List<byte[]>();
                var cell = Walk.Cell(t);
                if (TriggeredAttack(ResonanceEffect, t, sent, cell) is { } use) sent.AddRange(AttackArea(use, 0, cell, SetRadius(use, 0), t));
                return sent;
            });
        if (melee && BagStat("trigger_wild_strike_on_attack_crit") != 0 && SocketedSkill(ExpressionEffect) is uint expression && expression != skill)
            Schedule(now, t => Express(i, at, t));
    }

    // Invoker, "Create a fiery explosion, an arcing bolt of lightning, or an icy wave of projectiles", their chances by Strength, Dexterity
    // and Intelligence. The explosion is round the enemy hit, the bolt begins with it and the wave flies at it (inferred).
    private IEnumerable<byte[]> Express(int? i, (int X, int Y) at, double now)
    {
        var sent = new List<byte[]>();
        if (TriggeredAttack(ExpressionEffect, now, sent, at) is not { } use) return sent;
        var sheet = CurrentSheet();
        double strength = Math.Max(0, sheet.Strength), dexterity = Math.Max(0, sheet.Dexterity), intelligence = Math.Max(0, sheet.Intelligence);
        double roll = CombatRandom.NextDouble() * (strength + dexterity + intelligence);
        int set = roll < strength ? 1 : roll < strength + dexterity ? 3 : 2;
        LastExpression = set;
        var (min, max) = use.Damage(set);
        if (set == 1) sent.AddRange(AttackArea(use, set, at, SetRadius(use, set), now));
        else if (set == 3)
        {
            var struck = new HashSet<int>();
            int? next = i is int own && _monsterLife[own] > 0 ? own : SpellNearest(at, DefaultChainCells, struck, now);
            var origin = Walk.Cell(now);
            for (int left = ProjectileContinuationPoe2.BeamChains(use.Modifiers, use.Value(set, "number_of_chains")); next is int hit; left--)
            {
                struck.Add(hit);
                var cell = MonsterCell(hit, now);
                sent.AddRange(HitMonster(hit, min, max, 0, origin, melee: false, now, use, set));
                origin = cell;
                next = left > 0 ? SpellNearest(cell, DefaultChainCells, struck, now, line: true) : null;
            }
        }
        else
        {
            var from = Walk.Cell(now);
            (int X, int Y) aim = at == from ? ((int)_actionFacing.X, (int)_actionFacing.Y) : (at.X - from.X, at.Y - from.Y);
            foreach (var (x, y) in AttacksPoe2.Volley(aim, Math.Max(1, use.Value(set, "base_number_of_projectiles") + use.Modifiers.AdditionalProjectiles)))
            {
                var pierce = ProjectileContinuationPoe2.Fixed(piercesAll: true);
                _skillProjectiles.Add(new SkillProjectile
                {
                    X = from.X, Y = from.Y, Ux = x, Uy = y, Release = now, Length = Poe2StartingSkills.SpellProjectileRange, FromPlayer = false,
                    Minimum = min, Maximum = max, Use = use, Set = set, Continuation = pierce, Hits = pierce.Hits,
                    CellsPerSecond = (ProjectileGeometry ? AttackProjectileSpeed(use.Gem.Effect.Id) : ProjectileCellsPerSecond) * SpeedFactor(use.Modifiers),
                });
            }
        }
        return sent;
    }

    // ---- Smith of Kitava: Temper Weapon ----

    // "While Channelling each strike of the anvil Empowers your next {0} Melee Attacks. Empowered Attacks Trigger Combust on Hit": counted
    // at the contact of each cycle of the channel, at most imbue_weapon_max_exerts. Inferred: an empowered attack combusts once, at the first
    // enemy it hits. Which buff shows the attacks left was not found, so none is sent.
    private const string TemperEffect = "TemperWeaponPlayer", CombustEffect = "TemperWeaponCombustionPlayer";
    private int _tempered;
    private uint? _temperedUse;       // the attack empowered now
    private bool _combusts;

    /// <summary>The attacks that Temper Weapon still empowers.</summary>
    internal int TemperedAttacks { get { lock (_lock) return _tempered; } }

    private IEnumerable<byte[]> TemperWeapon(SkillCastPoe2 cast)
    {
        if (PlayerContacts(TemperEffect, cast.SkillId, cast.Seconds) is not [var strike, ..]) return [];
        var stats = SkillStatBag(cast.SkillId);
        // Olroth's Conviction adds to each strike, and the most stays (0x141e3bb60, 0x141e3bf6e of 1.0.1).
        int perStrike = stats.GetValueOrDefault("temper_weapon_empowers_per_strike") + GemModifiers(cast.SkillId).Stat(EmpowersMore);
        ScheduleAction(cast.Start + strike, _ =>
        {
            if (_held?.SkillId == cast.SkillId && _playerLife > 0)
                _tempered = Math.Min(stats.GetValueOrDefault("imbue_weapon_max_exerts"), _tempered + perStrike);
        }, cancellable: true);
        return [];
    }

    // A use of any skill: a melee attack spends one.
    private void SpendTempered(uint skillId, bool melee)
    {
        (_temperedUse, _combusts) = (null, false);
        if (_tempered <= 0 || !melee || SocketedSkill(TemperEffect) is not uint id) return;
        if (!Roll(GemModifiers(id).Stat("chance_for_exerted_attacks_to_not_reduce_count_%"))) _tempered--;
        (_temperedUse, _combusts) = (skillId, true);
    }

    // The empowered attack hit the i-th monster.
    private IEnumerable<byte[]> Combust(uint skillId, int i, double now)
    {
        if (!_combusts || _temperedUse != skillId || SocketedSkill(TemperEffect) is not uint id || _gemTable.Triggered(CombustEffect) is not { } combust
            || TriggeredUse(id, combust, now) is not { } use) return [];
        _combusts = false;
        var at = MonsterCell(i, now);
        return [.. ShowTriggered(id, combust, at), .. AttackArea(use, 0, at, SetRadius(use, 0), now)];
    }

    // ---- Shaman: Apocalypse ----

    // "become the walking Apocalypse for a duration, Triggering one of multiple powerful Elemental Skills at an interval": the client's data
    // has three, Hailstorm, Meteor and Crash Lightning. Inferred: each as likely as the others, the first after one interval, at a random enemy
    // in the skill's area or else at a random place in it; the pulses of Crash Lightning are spread evenly over the time to its final strike.
    private const string ApocalypseEffect = "ApocalypsePlayer", ApocalypseBuff = "unleash_the_elements";
    private static readonly string[] ApocalypseSkills = ["ApocalypseColdPlayer", "ApocalypseFirePlayer", "ApocalypseLightningPlayer"];
    private double _apocalypseUntil = double.NegativeInfinity;

    private IEnumerable<byte[]> BeginApocalypse(SkillCastPoe2 cast)
    {
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0) return [];
            var stats = SkillStatBag(cast.SkillId);
            double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * cast.DurationMore;
            double each = stats.GetValueOrDefault("unleash_the_elements_base_trigger_frequency_ms") / 1000.0
                / (1 + stats.GetValueOrDefault("unleash_the_elements_trigger_frequency_+%") / 100.0);
            if (each <= 0) return [];
            _apocalypseUntil = now + seconds;
            double radius = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * GemModifiers(cast.SkillId).RadiusMultiplier;
            for (int k = 1; k * each <= seconds + 1e-9; k++) Schedule(now + k * each, t => _playerLife > 0 ? Unleash(cast.SkillId, radius, t) : []);
            return ApplyBuff(PlayerId, ApocalypseBuff, seconds, now, cast.SkillId, real: true);
        }, cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> Unleash(uint skill, double radius, double now)
    {
        if (_gemTable.Triggered(ApocalypseSkills[(int)(CombatRandom.NextDouble() * ApocalypseSkills.Length)]) is not { } gem) return [];
        (int X, int Y) Around((int X, int Y) centre, double cells)
        {
            double far = cells * Math.Sqrt(CombatRandom.NextDouble()), angle = 2 * Math.PI * CombatRandom.NextDouble();
            return ((int)Math.Round(centre.X + far * Math.Cos(angle)), (int)Math.Round(centre.Y + far * Math.Sin(angle)));
        }
        var from = Walk.Cell(now);
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, from, radius + AreaSlack, now)).ToList();
        var at = near.Count > 0 ? MonsterCell(near[(int)(CombatRandom.NextDouble() * near.Count)], now) : Around(from, radius);
        if (ReleasedSpell(skill, gem, at, now) is not { } spell) return [];
        var main = spell.Def.First;
        double wide = SpellRadius(main.Radius, spell);
        if (main.Stat("unleash_blizzard_number_of_bolts") is > 0 and var bolts)
        {
            double t = now, least = main.Stat("unleash_blizzard_minimum_bolt_frequency_ms"), most = main.Stat("unleash_blizzard_maximum_bolt_frequency_ms");
            double small = SpellRadius(main.Stat("active_skill_base_secondary_area_of_effect_radius"), spell);
            for (int k = 0; k < bolts; k++)
            {
                t += (least + (most - least) * CombatRandom.NextDouble()) / 1000;
                var cell = Around(at, wide);
                Schedule(t, when => SpellHitArea(spell, main, cell, small, when));
            }
        }
        else if (main.Stat("unleash_static_field_time_till_final_strike_ms") is > 0 and var last)
        {
            int pulses = main.Stat("unleash_static_field_number_of_pluses");       // sic
            for (int k = 1; k <= pulses; k++) Schedule(now + k * last / 1000.0 / (pulses + 1), when => SpellHitArea(spell, main, at, wide, when));
            var strike = spell.Def.Parts[^1];
            Schedule(now + last / 1000.0, when => SpellHitArea(spell, strike, at, wide, when));
        }
        else Schedule(now + main.Stat("unleash_meteor_time_till_impact_ms") / 1000.0, when => SpellHitArea(spell, main, at, wide, when));
        return ShowTriggered(skill, gem, at);
    }

    // A spell that a gem's skill releases: at that gem's level, with its supports.
    private SpellCast? ReleasedSpell(uint skill, Poe2Gems.Gem spell, (int X, int Y) at, double now)
    {
        if (GemOf(skill) is not { } g || FurtherRecord(skill, spell) is not var (record, _)) return null;
        var (from, supports) = (Walk.Cell(now), SupportsOf(g.Slot));
        var cast = new SkillCastPoe2(record.Id, spell.Effect.Id, record, spell, g.Level, spell.Effect,
            InstanceGemsPoe2.SupportedCombat(spell, g.Level, supports, SkillPlayerStats()), supports, null, 0, null, null,
            from, (at.X - from.X, at.Y - from.Y), now, now, 0) { Sequence = UpcomingSequence(PlayerId), Triggered = true };
        if (OffenceDamage(cast, now) is { } typed) cast = cast with { TypedDamage = typed };
        ApplySupportModifiers(ref cast);
        if (Poe2Spells.Resolve(spell.Effect, cast.Combat) is not { } def) return null;
        var (more, area) = SpellSupports(cast);
        return new SpellCast(cast, def, more, area);
    }

    // ---- Amazon: Elemental Surge ----

    // "When you Consume a Charge, Trigger Elemental Surge to gain {0} Cold (Fire, Lightning) Surge"; KeywordPopups Surge: "consumed when
    // you use a non-Melee Projectile Attack ... causing them to trigger a Surging Blast when they reach the end of their flight", at most
    // maximum_number_of_instilling_stacks of each type, for the skill's duration, "specific to your current weapon", none for projectiles
    // that split or fork. Inferred: an attack consumes one of each type, and a gain starts the time of all of that type again.
    private const string SurgeEffect = "AmazonTriggerElementalSurgePlayer";
    private static readonly string[] SurgeTypes = ["cold", "fire", "lightning"];    // the skill's stat sets
    private readonly Dictionary<(int WeaponSet, int Type), (int Count, double Until)> _surges = [];
    internal readonly (int Count, double Until)[] _surgesShown = new (int, double)[3];

    /// <summary>The Cold, Fire and Lightning Surges on the weapon in hand.</summary>
    internal int[] SurgesAt(double now) { lock (_lock) return [.. SurgeTypes.Select((_, k) => SurgeOf(k, now).Count)]; }

    private (int Count, double Until) SurgeOf(int type, double now) =>
        _surges.GetValueOrDefault((_weaponSet, type)) is { Count: > 0 } there && now < there.Until ? there : default;

    private void GainSurges(int charges, double now)
    {
        if (SocketedSkill(SurgeEffect) is not uint id) return;
        var stats = SkillStatBag(id);
        double until = now + stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(id).DurationMultiplier;
        for (int k = 0; k < SurgeTypes.Length; k++)
            if (charges * BagStat($"gain_X_instilling_{SurgeTypes[k]}_when_charge_is_consumed") is > 0 and var gained)
                _surges[(_weaponSet, k)] = (Math.Min(stats.GetValueOrDefault("maximum_number_of_instilling_stacks"), SurgeOf(k, now).Count + gained), until);
    }

    private IReadOnlyList<int> TakeSurges(double now)
    {
        var taken = new List<int>();
        for (int k = 0; k < SurgeTypes.Length; k++)
            if (SurgeOf(k, now) is { Count: > 0 } there)
            {
                _surges[(_weaponSet, k)] = there with { Count = there.Count - 1 };
                taken.Add(k);
            }
        return taken;
    }

    private IEnumerable<byte[]> SurgingBlasts(AttackUse by, (int X, int Y) at, double now)
    {
        if (SocketedSkill(SurgeEffect) is not uint id || GemOf(id) is not { } g || TriggeredUse(id, g.Gem, now) is not { } use) return [];
        return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags),
            .. by.Surges.SelectMany(set => AttackArea(use, set, at, SetRadius(use, set), now))];
    }

    // What the client shows: the surges of the weapon in hand.
    private IEnumerable<byte[]> SurgeTick(double now)
    {
        if (_surges.Count == 0) return [];
        var sent = new List<byte[]>();
        for (int k = 0; k < SurgeTypes.Length; k++)
        {
            var there = SurgeOf(k, now);
            if (there == _surgesShown[k]) continue;
            _surgesShown[k] = there;
            sent.AddRange(there.Count > 0
                ? ApplyBuff(PlayerId, $"instilling_{SurgeTypes[k]}", there.Until - now, now, SocketedSkill(SurgeEffect) ?? 0, stacks: there.Count, real: true)
                : RemoveBuff(PlayerId, $"instilling_{SurgeTypes[k]}"));
        }
        return sent;
    }

    /// <summary>The stat set of the last Elemental Expression: 1 fire, 2 cold, 3 lightning (tests).</summary>
    internal int LastExpression { get; private set; }

    // ---- Infernalist: Demon Form ----

    private const string DemonBuff = "demon_form_buff", DemonGemBuff = "demon_form_spell_gem_buff";
    private (SkillCastPoe2 Cast, double Since, double Lost)? _demon;
    private int _demonflame;

    /// <summary>The player's Demonflame; null outside demon form.</summary>
    public int? Demonflame { get { lock (_lock) return _demon is null ? null : _demonflame; } }

    // "Revert to human form if you ... reactivate this Skill". Its cooldown does not tick in the form
    // (demon_transformation_cooldown_does_not_tick): it starts with the end of it.
    private IEnumerable<byte[]> TurnDemon(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem) return [];
        if (_demon is not null) return LeaveDemonForm(cast.Now);
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0) return [];
            _skillCooldowns.Clear(cast.SkillId);
            _demon = (cast, now, 0);
            _demonflame = 0;
            int speed = SkillCooldownPoe2.SkillStats(gem, cast.Level).GetValueOrDefault("demon_form_grants_cast_speed_+%");
            return [.. ApplyBuff(PlayerId, DemonGemBuff, double.PositiveInfinity, now, cast.SkillId, values: [0, speed, 0]),
                .. ApplyBuff(PlayerId, DemonBuff, double.PositiveInfinity, now, cast.SkillId), .. GiveSpiritStats(DemonGemBuff, now, ("base_cast_speed_+%", 0xd7, speed))];
        }, cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> LeaveDemonForm(double now)
    {
        if (_demon is not { } demon) return [];
        (_demon, _demonflame) = (null, 0);
        _skillCooldowns.Clear(demon.Cast.SkillId);
        StartCooldown(demon.Cast with { Start = now });
        return [.. RemoveBuff(PlayerId, DemonBuff), .. RemoveBuff(PlayerId, DemonGemBuff), .. GiveSpiritStats(DemonGemBuff, now)];
    }

    // "use a Skill that isn't a Spell": the action of another skill starts. The dodge roll and the like are no skills of the player's.
    private void DemonUses(uint skillId, double now)
    {
        if (_demon is not { } demon || skillId == demon.Cast.SkillId) return;
        if (GemOf(skillId) is { } g ? !g.Gem.Effect.Is("Spell") : skillId is Poe2StartingSkills.PunchId or Poe2StartingSkills.WeaponAttackId)
            _stormMessages.AddRange(LeaveDemonForm(now));
    }

    private double DemonSpellMore() => _demon is { Cast.Gem: { } gem } demon
        ? 1 + _demonflame * SkillCooldownPoe2.SkillStats(gem, demon.Cast.Level).GetValueOrDefault("demon_form_spell_damage_+%_final_per_stack") / 100.0 : 1;

    private double _demonAt;

    private IEnumerable<byte[]> DemonTick(double now)
    {
        LeaveAfterimages(now);
        double passed = Math.Max(0, now - _demonAt);
        _demonAt = now;
        if (_demon is not { Cast.Gem: { } gem } demon) return [];
        if (_playerLife <= 0) return LeaveDemonForm(now);
        passed = Math.Min(passed, now - demon.Since);
        var sent = new List<byte[]>();
        int flames = (int)(now - demon.Since + 1e-6);
        // Mastered Darkness, "Demonflame has no maximum".
        if (BagStat("demon_form_has_no_max_stacks") == 0) flames = Math.Min(flames, BagStat("max_demon_form_stacks"));
        double lost = demon.Lost + _demonflame * SkillCooldownPoe2.SkillStats(gem, demon.Cast.Level).GetValueOrDefault("demon_form_life_loss_per_minute_per_stack") / 60.0 * passed;
        int whole = (int)(lost + 1e-6);
        _demon = demon with { Lost = lost - whole };
        if (whole > 0 && !LifeHeld)
        {
            _playerLife = Math.Max(1, _playerLife - whole);
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
            if (_playerLife <= 1) return [.. sent, .. LeaveDemonForm(now)];
        }
        if (flames != _demonflame)
        {
            _demonflame = flames;
            sent.AddRange(ApplyBuff(PlayerId, DemonBuff, double.PositiveInfinity, now, demon.Cast.SkillId, stacks: flames));
        }
        return sent;
    }

    // ---- Invoker: Unbound Avatar ----

    private const string UnboundEffect = "UnboundAvatarPlayer", UnboundBuff = "ailment_bearer_buff", UnboundFuryBuff = "ailment_bearer_activation_buff";
    private int _unboundFury;

    /// <summary>The player's Unbound Fury.</summary>
    public int UnboundFury { get { lock (_lock) return _unboundFury; } }

    // KeywordPopups UnboundFury: 1 for chilling, shocking or igniting, 6 for freezing or electrocuting. None while Unbound (inferred: the
    // skill consumes it to become so).
    private IEnumerable<byte[]> GainUnboundFury(int gained, double now)
    {
        if (gained <= 0 || _hitBy is not null || BagStat("gain_unbound_ailment_stacks") == 0 || SocketedSkill(UnboundEffect) is not uint id || HasBuff(PlayerId, UnboundBuff, now)) return [];
        int most = SkillStatBag(id).GetValueOrDefault("display_max_ailment_bearer_charges"), had = _unboundFury;
        _unboundFury = Math.Min(most, _unboundFury + gained);
        return _unboundFury == had ? [] : ApplyBuff(PlayerId, UnboundFuryBuff, double.PositiveInfinity, now, id, stacks: _unboundFury);
    }

    private bool UnboundRefused(uint skillId) =>
        GemOf(skillId) is { Gem.Effect.Id: UnboundEffect } && _unboundFury < SkillStatBag(skillId).GetValueOrDefault("ailment_bearer_required_stacks_to_use");

    private int _unboundMore;

    private IEnumerable<byte[]> BecomeUnbound(SkillCastPoe2 cast)
    {
        var own = SkillStatBag(cast.SkillId);
        _unboundFury = 0;
        _unboundMore = own.GetValueOrDefault("ailment_bearer_elemental_damage_+%_final");
        double seconds = BuffSeconds(UnboundBuff, own.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * ModifiersOf(cast).DurationMultiplier);
        return [.. RemoveBuff(PlayerId, UnboundFuryBuff), .. ApplyBuff(PlayerId, UnboundBuff, seconds, cast.Now, cast.SkillId, real: true)];
    }

    private double UnboundMore(double now) => _unboundMore != 0 && HasBuff(PlayerId, UnboundBuff, now) ? 1 + _unboundMore / 100.0 : 1;

    // ---- Invoker: Meditate ----

    private (double From, double Owed)? _meditating;
    private bool _shieldOverflows;

    /// <summary>Whether the player meditates.</summary>
    internal bool Meditating { get { lock (_lock) return _meditating is not null; } }

    private IEnumerable<byte[]> Meditate(SkillCastPoe2 cast)
    {
        _meditating ??= (cast.Start, 0);
        _meditationMore = 1 + SkillStatBag(cast.SkillId).GetValueOrDefault("meditate_energy_shield_recharge_rate_+%_final") / 100.0;
        return [];
    }

    private double _meditationMore = 1;

    // "Channelling ends when you take damage": of the life or the energy shield.
    private void BreakMeditation()
    {
        if (_meditating is not null) (_meditating, _held) = (null, null);
    }

    private IEnumerable<byte[]> EndMeditation()
    {
        _meditating = null;
        return [];
    }

    // The recharge begins with the channel, without its delay (inferred: "Channel to Recharge Energy Shield"), and goes on to 1.5 times the
    // maximum (KeywordPopups Overflow). What makes the shield not recharge holds here too.
    private IEnumerable<byte[]> MeditationTick(double now)
    {
        if (_playerEnergyShield <= _maximumEnergyShield) _shieldOverflows = false;
        if (_meditating is not { } m) return [];
        int most = (int)(_maximumEnergyShield * 1.5);
        if (_playerLife <= 0 || _playerEnergyShield >= most)
        {
            _held = null;
            return EndMeditation();
        }
        var bag = PassiveStatBag();
        if (Poe2PassiveStats.Enabled && (Poe2PassiveStats.Has(bag, Poe2PassiveStats.ZealotsOath) || Poe2PassiveStats.Has(bag, Poe2PassiveStats.EternalYouth)) || Keystone(ScarredFaith)) return [];
        double gained = m.Owed + Math.Max(0, now - m.From) * _maximumEnergyShield * EnergyShieldRechargePerSecond * RechargeFactor(now) * _meditationMore;
        int whole = (int)gained;
        _meditating = m with { From = Math.Max(now, m.From), Owed = gained - whole };
        _rechargeFrom = now;       // the ordinary recharge does not count this time again
        if (whole <= 0) return [];
        _playerEnergyShield = Math.Min(most, _playerEnergyShield + whole);
        _shieldOverflows = _playerEnergyShield > _maximumEnergyShield;
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)];
    }

    // ---- Acolyte of Chayula: the Flames ----

    private const string BreachEffect = "IntoTheBreachPlayer", PurpleFlameBuff = "purple_breach_flame_buff", BreachBuff = "breach_walk_buff";
    private const double PurpleFlameSeconds = 8;      // KeywordPopups FlamesOfChayula: "for 8 seconds, and stacks up to 10 times"
    private const int PurpleFlameStacks = 10;

    /// <summary>The colours of the Flames of Chayula.</summary>
    internal enum ChayulaFlame { Red, Blue, Purple }

    private double _nextFlame = double.NaN, _purpleUntil;
    private int _purpleFlames, _purpleEach;

    /// <summary>The colours of the flames that appeared, in order (tests).</summary>
    internal List<ChayulaFlame> FlamesSeen { get; } = [];

    /// <summary>The player's stacks of purple flames.</summary>
    internal int PurpleFlames(double now) { lock (_lock) return now < _purpleUntil ? _purpleFlames : 0; }

    // One every breach_flame_spawn_rate_ms within breach_flame_spawn_radius of the player. Red and blue ones leech their share of the
    // maximum, purple ones add a stack. That each colour is as likely, and that a new stack renews them all, is inferred.
    private IEnumerable<byte[]> FlamesTick(double now)
    {
        var sent = new List<byte[]>();
        if (_purpleFlames > 0 && now >= _purpleUntil)
        {
            _purpleFlames = 0;
            sent.AddRange(RemoveBuff(PlayerId, PurpleFlameBuff));
            sent.AddRange(GiveSpiritStats(PurpleFlameBuff, now));
        }
        if (_playerLife <= 0 || StatsWhileOn(BreachEffect) is not { } stats || SocketedSkill(BreachEffect) is not uint skill || stats.GetValueOrDefault("breach_flame_spawn_rate_ms") is not (> 0 and var ms))
        {
            _nextFlame = double.NaN;
            sent.AddRange(GiveSpiritStats(BreachBuff, now));
            return sent;
        }
        // What the client draws the flames by.
        sent.AddRange(GiveSpiritStats(BreachBuff, now, ("can_consume_breach_flames", 0x4facu, 1)));
        if (double.IsNaN(_nextFlame)) _nextFlame = now + ms / 1000.0;
        if (now < _nextFlame) return sent;
        _nextFlame += ms / 1000.0;
        var flame = BagStat("can_only_spawn_red_flame_of_chayula_remnants") != 0 ? ChayulaFlame.Red
            : BagStat("can_only_spawn_blue_flame_of_chayula_remnants") != 0 ? ChayulaFlame.Blue
            : BagStat("can_only_spawn_purple_flame_of_chayula_remnants") != 0 ? ChayulaFlame.Purple : (ChayulaFlame)StormRandom.Next(3);
        FlamesSeen.Add(flame);
        var centre = Walk.Cell(now);
        double far = AreaCells(stats.GetValueOrDefault("breach_flame_spawn_radius")) * Math.Sqrt(StormRandom.NextDouble()), angle = 2 * Math.PI * StormRandom.NextDouble();
        (int X, int Y) cell = ((int)Math.Round(centre.X + far * Math.Cos(angle)), (int)Math.Round(centre.Y + far * Math.Sin(angle)));
        if (_walkable is { } walkable && !walkable(cell.X, cell.Y)) cell = centre;
        LeaveRemnant(cell, stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0, skill, now, t => CollectFlame(flame, skill, stats, t),
            // Seen from breach_walk_base_visibility_range on, "within 5m of you". Without the skill he can neither see nor consume them.
            look: new(RemnantKindPoe2.Flame, FlameArt(flame), (uint)Math.Round(AreaCells(stats.GetValueOrDefault("breach_walk_base_visibility_range")))), wanted: () => PersistentOn(BreachEffect));
        return sent;
    }

    // A colour's place in the client's art: breach_walk_flame_blue, _red, _purple (MiscAnimatedArtVariations 2932 to 2934 of build 27643583).
    internal static uint FlameArt(ChayulaFlame flame) => flame switch { ChayulaFlame.Blue => 0, ChayulaFlame.Red => 1, _ => 2 };

    private IEnumerable<byte[]> CollectFlame(ChayulaFlame flame, uint skill, Dictionary<string, int> stats, double now)
    {
        if (flame == ChayulaFlame.Red) return Leech(InstanceCombatPoe2.LifePool, _maximumLife * RemnantGain(stats.GetValueOrDefault("breach_flame_life_leech_%"), skill) / 100.0);
        if (flame == ChayulaFlame.Blue) return Leech(InstanceCombatPoe2.ManaPool, _maximumMana * RemnantGain(stats.GetValueOrDefault("breach_flame_mana_leech_%"), skill) / 100.0);
        return AddPurpleFlame(RemnantGain(stats.GetValueOrDefault("breach_flame_chaos_addition_%"), skill), PurpleFlameSeconds, skill, now);
    }

    // One more stack, whatever gives it (Into the Breach's remnants, the Mantra of Destruction's kills): one buff, one limit.
    private IEnumerable<byte[]> AddPurpleFlame(int each, double lasts, uint skill, double now)
    {
        (_purpleFlames, _purpleEach) = (Math.Min(PurpleFlameStacks, (now < _purpleUntil ? _purpleFlames : 0) + 1), each);
        double seconds = BuffSeconds(PurpleFlameBuff, lasts);
        _purpleUntil = now + seconds;
        return [.. ApplyBuff(PlayerId, PurpleFlameBuff, seconds, now, skill, stacks: _purpleFlames, real: true),
            .. GiveSpiritStats(PurpleFlameBuff, now, ("non_skill_base_all_damage_%_to_gain_as_chaos", 0x442du, _purpleFlames * _purpleEach))];
    }
}
