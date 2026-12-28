using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Assassin's granted skills (gems.json; the texts are ActiveSkills'): Assassin's Mark ("[Mark] a target, making them more
/// susceptible to being Immobilised. Immobilising the target Activates the Mark, inflicting potent Critical Weakness and Consuming the Mark");
/// Into the Shadows ("automatically Triggered when you are Hit, causing you to enter Stealth, create a Shade, and dull the senses of enemies around
/// you, reducing their ability to detect you as if they were Blinded"); Bloodstalker ("entering Stealth and creating a Shade. A random nearby enemy is
/// chosen as your Prey, and all other nearby enemies are Deathtouched ... Killing your Prey heals you and Triggers a bloodsoaked dagger that Chains between Deathtouched enemies").
/// Open: how much Deathtouched takes off the detection range (no
/// stat of the skill says it).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string AssassinsMark = "AssassinsMarkPlayer";

    // The factor of the immobilisation a hit builds up on the i-th monster: its mark's.
    private double MarkedImmobilisation(int i, double now) => 1 + DebuffsOn(i, now).Sum(d => d.Immobilisation) / 100.0;

    // hits_against_you_have_poise_cull_from_assassins_mark (0x14221aab1): any hit's build-up fills a heavy stun, freeze, electrocute or pin
    // bar that is primed; the ranges the client shows are the stun's for each (inferred for the other three).
    private double MarkedFrom(int i, double now) => MarkedBy(i, AssassinsMark, now) ? StunPoe2.PrimedShare(_monsters[i].Object.Rarity) : 1;

    // ---- Into the Shadows ----

    // After a hit that broke Stealth or found the player seen: skill_stealth_grace_period_override_ms before anyone looks for him.
    private IEnumerable<byte[]> IntoTheShadows(double now)
    {
        if (_playerLife <= 0 || SocketedSkill("IntoTheShadowsPlayer") is not uint skill || AttackCast(skill, now) is not { } cast || !CooldownReady(cast, now)) return [];
        StartCooldown(cast with { Start = now, Triggered = true });
        var stats = SkillStatBag(skill);
        var modifiers = GemModifiers(skill);
        double reach = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * modifiers.RadiusMultiplier;
        double dulled = stats.GetValueOrDefault("base_secondary_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, Walk.Cell(now), reach, now)) _dulledUntil[i] = now + dulled;
        return [.. CreateShade(skill, Walk.Cell(now), now), .. EnterStealth(now, graceSeconds: stats.GetValueOrDefault("skill_stealth_grace_period_override_ms") / 1000.0, skillId: skill)];
    }

    // ---- Scapegoat ----

    private double _scapegoatReady;

    // "While active, being Hit Triggers the creation of a Shade near you": by CreateShadeScapegoatPlayer's life and cooldown. Where the player
    // stands (inferred: no table gives a distance).
    private IEnumerable<byte[]> Scapegoat(double now)
    {
        if (now < _scapegoatReady || _playerLife <= 0 || StatsWhileOn("ScapegoatPlayer") is null || SocketedSkill("ScapegoatPlayer") is not uint skill
            || GemOf(skill) is not { } g || _gemTable?.Triggered("CreateShadeScapegoatPlayer") is not { } gem || gem.At(g.Level)?.Combat is not { } combat) return [];
        _scapegoatReady = now + combat.CooldownMs / 1000.0 / Math.Max(0.01, 1 + PlayerCooldownRecovery() / 100.0);
        return CreateShade(skill, Walk.Cell(now), now, gem);
    }

    // ---- Bloodstalker ----

    private const string PreyBuff = "bloodstalker_designated", DeathtouchedBuff = "bloodstalker_deathtouched", StalkingBuff = "bloodstalker_stealth_child_buff";

    private (int Monster, uint Skill, ushort Sequence)? _prey;
    private bool _stalking;

    /// <summary>The monster chosen as the player's Prey.</summary>
    public int? Prey { get { lock (_lock) return _prey?.Monster; } }

    private IEnumerable<byte[]> CastBloodstalker(SkillCastPoe2 cast)
    {
        ScheduleAction(cast.Start + cast.Seconds, t => _stormMessages.AddRange(Stalk(cast.SkillId, t, cast.Sequence)), cancellable: true);
        return [];
    }

    internal IEnumerable<byte[]> Stalk(uint skill, double now, ushort sequence = 0)
    {
        var stats = SkillStatBag(skill);
        var modifiers = GemModifiers(skill);
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier;
        double reach = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * modifiers.RadiusMultiplier;
        List<byte[]> sent = [.. ForgetPrey()];
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAliveInWorld(i) && InArea(i, Walk.Cell(now), reach, now)).ToList();
        if (near.Count > 0)
        {
            // At random within active_skill_unscalable_area_of_effect_radius, and only when nobody is there the nearest beyond (0x141cc71c0).
            var at = Walk.Cell(now);
            var close = near.Where(i => InArea(i, at, Math.Min(reach, AreaCells(stats.GetValueOrDefault("active_skill_unscalable_area_of_effect_radius"))), now)).ToList();
            int prey = close.Count > 0 ? close[DebuffRandom.Next(close.Count)] : near.MinBy(i => Distance(MonsterCell(i, now), at));
            _prey = (prey, skill, sequence);
            // The client takes for the Prey the first one without a Deathtouched of this use, which it knows by the buff's one number (0x141cc7821).
            foreach (int i in near) sent.AddRange(ApplyBuff(MonsterId(i), i == prey ? PreyBuff : DeathtouchedBuff, seconds, now, skill, data: i == prey ? null : [sequence]));
        }
        sent.AddRange(CreateShade(skill, Walk.Cell(now), now));
        sent.AddRange(EnterStealth(now, seconds, skillId: skill));
        _stalking = true;
        int faster = stats.GetValueOrDefault("base_skill_buff_movement_speed_+%_to_apply");
        return [.. sent, .. ApplyBuff(PlayerId, StalkingBuff, _stealthUntil!.Value - now, now, skill), .. GiveSpiritStats(StalkingBuff, now, ("base_movement_velocity_+%", 173, faster))];
    }

    // The speed lasts as long as the Stealth.
    private IEnumerable<byte[]> EndStalking(double now)
    {
        if (!_stalking) return [];
        _stalking = false;
        return [.. RemoveBuff(PlayerId, StalkingBuff), .. GiveSpiritStats(StalkingBuff, now)];
    }

    private IEnumerable<byte[]> ForgetPrey()
    {
        if (_prey is not { } prey) return [];
        _prey = null;
        return RemoveBuff(MonsterId(prey.Monster), PreyBuff);
    }

    // skill_reset_a_cooldown_charge_only_from_empty_on_kill_with_any_skill: Bloodstalker and Shroud, the only skills of gems.json with it.
    // Both skills' text: "Killing an enemy resets this Skill's Cooldown if it has no uses available and you are not in Stealth".
    // Shroud's skill_cannot_reset_cooldown_charges_when_above_X_level is 0 at every level: no limit.
    private void ResetOnKill(double now)
    {
        if (_stealthUntil is not null) return;
        foreach (string effect in new[] { "BloodstalkerPlayer", "ShroudPlayer" })
            if ((effect != ShroudEffect || now >= _shroudCoolsFrom) && SocketedSkill(effect) is uint skill && SkillStatBag(skill).GetValueOrDefault("skill_reset_a_cooldown_charge_only_from_empty_on_kill_with_any_skill") != 0
                && AttackCast(skill, now) is { } cast && _skillCooldowns.UsesLeft(skill, CooldownOf(cast), now) == 0)
                _skillCooldowns.Refund(skill, now);
    }

    private void PreyKilled(int i, double now)
    {
        ResetOnKill(now);
        if (_prey is not { } prey || prey.Monster != i) return;
        bool marked = HasBuff(MonsterId(i), PreyBuff, now);
        _prey = null;
        if (!marked) return;
        int percent = SkillStatBag(prey.Skill).GetValueOrDefault("bloodstalker_%_maximum_life_recovered_on_marked_kill");
        if (percent > 0 && Poe2PassiveStats.LifeRecoveryAllowed(PlayerStatBag()))
            _stormMessages.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * percent / 100));
        // Bloodstalker's action (reader 0x141cc7e30): 0 shows the Prey's death and the life it gives (0x141cc7cf0).
        if (Untried.Contains(PreyKilledShown) && GemOf(prey.Skill) is { } own)
            _stormMessages.Add(InstanceSkillsPoe2.ActionData(PlayerId, own.Gem.Effect.Action, prey.Skill, prey.Sequence, [0]));
        ScheduleAction(now, t => ThrowDeathsDagger(prey.Skill, t));
    }

    // ---- Death's Dagger ----

    private const string DeathsDagger = "BloodstalkerProjectilePlayer";

    private bool Deathtouched(int i, double now) => HasBuff(MonsterId(i), DeathtouchedBuff, now);

    // "A bloodsoaked dagger that Chains between Deathtouched enemies": from the player (ProjectilesFromUser) to the nearest of them. The
    // client's projectile always chains from an enemy that is_bloodstalker_designated and prefers such a one as its next target
    // (0x141d03bc6, 0x141f2ec30). Inferred, by the text: the Deathtouched are what it goes for once the Prey is dead.
    private void ThrowDeathsDagger(uint skill, double now)
    {
        if (_playerLife <= 0 || _gemTable?.Triggered(DeathsDagger) is not { } gem || TriggeredUse(skill, gem, now) is not { } use) return;
        var from = Walk.Cell(now);
        var touched = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAliveInWorld(i) && Deathtouched(i, now)).ToList();
        if (touched.Count == 0) return;
        var to = MonsterCell(touched.MinBy(i => Distance(MonsterCell(i, now), from)), now);
        double dx = to.X - from.X, dy = to.Y - from.Y, far = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
        var (min, max) = use.Damage(0);
        var continuation = AttackContinuation(use, use.Combat?.Hits is [var hit, ..] ? hit : new Poe2Gems.Hit(0, 0, 1, 0, 0), now);
        _skillProjectiles.Add(new SkillProjectile
        {
            X = from.X, Y = from.Y, Ux = far < 1 ? 1 : dx / far, Uy = far < 1 ? 0 : dy / far, Release = now, Length = Math.Max(use.Flight((0, 0)).Length, far + 2),
            FromPlayer = false, Use = use, Minimum = min, Maximum = max, Hunts = true,
            CollisionRadius = Poe2Spells.ProjectileRows.GetValueOrDefault(DeathsDagger)?.CollisionRadius ?? Poe2Spells.BaseProjectileCollisionRadius,
            CellsPerSecond = AttackProjectileSpeed(DeathsDagger) * SpeedFactor(use.Modifiers), Continuation = continuation, Hits = continuation?.Hits ?? new(),
        });
        _stormMessages.AddRange(ShowTriggered(skill, gem, to));
    }

    // Where it goes on to: a Deathtouched enemy before any other, of those the nearest (0x141d02e13, 0x141d02ea3). Inferred: it strikes none
    // twice, though the client's chain takes one struck before when no other is in reach, which would never end here.
    private int? HuntedNext(ProjectileContinuationPoe2 state, (int X, int Y) from, double now)
    {
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && !state.Struck.Contains(i)
            && Distance(MonsterCell(i, now), from) <= state.ChainRangeCells + MonsterBody(i).TargetingSize && ChainLineClear(from, MonsterCell(i, now))).ToList();
        return near.Count == 0 ? null : near.OrderBy(i => Deathtouched(i, now) ? 0 : 1).ThenBy(i => Distance(MonsterCell(i, now), from)).First();
    }

    // ---- Shadowcloak ----

    private const string ShadowcloakBuff = "darkguard";
    private int _shadowcloak, _cloaked;

    /// <summary>The stacks of Shadowcloak the player has.</summary>
    public int Shadowcloak { get { lock (_lock) return _shadowcloak; } }

    private IEnumerable<byte[]> SetShadowcloak(int stacks, double now)
    {
        if (stacks == _shadowcloak) return [];
        _shadowcloak = stacks;
        return stacks > 0 ? ApplyBuff(PlayerId, ShadowcloakBuff, double.PositiveInfinity, now, stacks: stacks) : RemoveBuff(PlayerId, ShadowcloakBuff);
    }

    // "Each stack of Shadowcloak causes you to take -1 Pre-mitigation Physical Damage from Hits" (GameConstants DarkguardPhysicalDamageTakenPlus):
    // the physical part of a hit with that much less of it. "You lose stacks equal to the amount of damage that was Mitigated": as many as it took
    // off before the armour (inferred: not what the armour would have left of them).
    private List<(Poe2DamageType Type, int Amount)> Cloaked(List<(Poe2DamageType Type, int Amount)> parts)
    {
        _cloaked = 0;
        return _shadowcloak <= 0 ? parts : [.. parts.Select(p =>
        {
            int less = p.Type == Poe2DamageType.Physical ? Math.Min(p.Amount, _shadowcloak - _cloaked) : 0;
            _cloaked += less;
            return (p.Type, p.Amount - less);
        })];
    }

    private IEnumerable<byte[]> WearShadowcloak(double now)
    {
        int less = _cloaked;
        _cloaked = 0;
        return less > 0 ? SetShadowcloak(_shadowcloak - less, now) : [];
    }

    // "Immobilising the target": the mark is consumed for its Critical Weakness. modifiers_to_mark_effect_also_apply_to_critical_weakness.
    private IEnumerable<byte[]> ActivateAssassinsMark(int i, double now)
    {
        if (!MarkedBy(i, AssassinsMark, now) || SocketedSkill(AssassinsMark) is not uint skill) return [];
        _debuffs[i].RemoveAll(d => d.EffectId == AssassinsMark);
        var stats = SkillStatBag(skill);
        int effect = stats.GetValueOrDefault("critical_weakness_effect_+%");
        if (stats.GetValueOrDefault("modifiers_to_mark_effect_also_apply_to_critical_weakness") != 0) effect += BagStat("mark_effect_+%");
        return [.. HideBuff(MonsterId(i), Poe2SkillKinds.Of(AssassinsMark)?.Buff, now), .. MarkActivated(skill, i, now), .. OnMarkConsumed(i, now), .. CallMarkAgain(AssassinsMark, i, now),
            .. WeakenToCriticals(i, stats.GetValueOrDefault("apply_X_critical_weakness_when_your_marks_activate"), skill, now, effect: effect)];
    }
}
