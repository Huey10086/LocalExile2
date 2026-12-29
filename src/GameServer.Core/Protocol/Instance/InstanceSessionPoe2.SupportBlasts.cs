using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The blasts a support sets off, each a skill of its own (gems.json "triggered") at the supported gem's level, with the
/// gem's supports:
/// <list type="bullet">
/// <item>Armour Explosion: a hit of the supported skill that fully breaks a monster's armour sets off a Fiery Explosion round
/// it (TriggeredArmourExplosionPlayer, an attack; it breaks no armour itself);</item>
/// <item>Impending Doom: a monster that dies with the supported curse on it sets off Doom Blast (DoomBlastPlayer: three stored
/// uses);</item>
/// <item>Imminent Doom: the supported curse coming off a monster does (DoomBlastPlayerTwo, no cooldown), up to
/// vicious_hex_explosion_delay_ms_maximum later. Ours: every time in that range is as likely, and a dead monster's curse does
/// not count (its text names the removal, Impending Doom's the death).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ArmourExplosionEffect = "TriggeredArmourExplosionPlayer", DeathDoomEffect = "DoomBlastPlayer", RemovedDoomEffect = "DoomBlastPlayerTwo",
        FieryDeathEffect = "TriggeredFieryDeathPlayer", DischargeEffect = "TriggeredElementalDischargePlayer", WastingEffect = "TriggeredWastingHexPlayer",
        ReprieveEffect = "TriggeredReprievePlayer";

    /// <summary>The delays of Imminent Doom's blasts: rolls of their own, so that the damage rolls do not move.</summary>
    public Random DoomRandom { get; set; } = new(568);

    // When each blast's stored uses are all back.
    private readonly Dictionary<(uint Skill, string Effect), double> _blastsFull = [];

    // Takes one of the stored uses, if the blast has a cooldown at all.
    private bool TakeBlast(uint skillId, string effect, Poe2Gems.Combat? combat, double now)
    {
        if (combat is not { CooldownMs: > 0 }) return true;
        double each = combat.CooldownMs / 1000.0 / Math.Max(0.01, 1 + PlayerCooldownRecovery() / 100.0);
        double full = Math.Max(now, _blastsFull.GetValueOrDefault((skillId, effect)));
        if (full - now > each * (Math.Max(1, combat.Uses) - 1) + 1e-9) return false;
        _blastsFull[(skillId, effect)] = full + each;
        return true;
    }

    // A hit of the skill has fully broken the i-th monster's armour.
    private IEnumerable<byte[]> ArmourExplosion(uint skillId, int i, double now)
    {
        if (GemModifiers(skillId).Stat("support_armour_explosion") == 0 || _gemTable.Triggered(ArmourExplosionEffect) is not { } blast
            || TriggeredUse(skillId, blast, now) is not { } use || !TakeBlast(skillId, ArmourExplosionEffect, use.Combat, now)) return [];
        var at = MonsterCell(i, now);
        return ShowTriggered(skillId, blast, at).Concat(AttackArea(use, 0, at, SetRadius(use, 0), now));
    }

    // The curse is off the living monster.
    private IEnumerable<byte[]> CurseRemoved(int i, Debuff curse, double now)
    {
        if (curse.Kind != Poe2SkillKinds.Kind.Curse || SocketedSkill(curse.EffectId) is not uint skill
            || GemModifiers(skill) is not { } m || m.Stat("trigger_doom_blast_when_curse_is_removed") == 0) return [];
        double delay = DoomRandom.NextDouble() * m.Stat("vicious_hex_explosion_delay_ms_maximum") / 1000.0;
        Schedule(now + delay, t => DoomBlast(skill, RemovedDoomEffect, MonsterCell(i, t), t));
        return [];
    }

    // The i-th monster died: once for each curse on it.
    private void DoomOnDeath(int i, double now)
    {
        foreach (var curse in DebuffsOn(i, now).Where(d => d.Kind == Poe2SkillKinds.Kind.Curse).ToList())
            if (SocketedSkill(curse.EffectId) is uint skill && GemModifiers(skill).Stat("trigger_doom_blast_when_target_is_killed") != 0)
            {
                var at = MonsterCell(i, now);
                Schedule(now, t => DoomBlast(skill, DeathDoomEffect, at, t));
            }
    }

    private IEnumerable<byte[]> DoomBlast(uint skillId, string effect, (int X, int Y) at, double now)
    {
        if (_gemTable.Triggered(effect) is not { } blast || TriggeredSpell(skillId, blast, at, now) is not { } spell
            || !TakeBlast(skillId, effect, spell.Cast.Combat, now)) return [];
        if (spell.Def.Main is not { } main) return [];
        return ShowTriggered(skillId, blast, at).Concat(SpellHitArea(spell, main, at, SpellRadius(main.Radius, spell), now));
    }

    // ---- Fiery Death ----

    // The skills whose ignite is on each monster, with their chance to make it explode.
    private readonly Dictionary<int, Dictionary<uint, int>> _fieryDeath = [];

    private void NoteFieryDeath(int i, uint skillId, SkillModifiers m)
    {
        if (m.Stat("chance_to_trigger_fiery_death_on_ignited_enemy_death_%") is not (> 0 and var chance)) return;
        if (!_fieryDeath.TryGetValue(i, out var by)) _fieryDeath[i] = by = [];
        by[skillId] = chance;
    }

    // "Enemies Ignited by Supported Skills have {0}% chance to explode on death": fire damage of a share of the corpse's maximum life.
    private void FieryDeathOnDeath(int i, double now)
    {
        if (!_fieryDeath.Remove(i, out var by) || !_spellDots.Any(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until)) return;
        var at = MonsterCell(i, now);
        int life = SpellMaximumLife(i);
        foreach (var (skill, chance) in by)
            if (DoomRandom.NextDouble() * 100 < chance)
                Schedule(now, t => _gemTable.Triggered(FieryDeathEffect) is { } blast && TriggeredSpell(skill, blast, at, t) is { } spell
                    ? ShowTriggered(skill, blast, at).Concat(SpellHitArea(spell, Dealing(spell.Def.First, (Poe2DamageType.Fire,
                        life * spell.Def.First.Stat("corpse_explosion_monster_life_%") / 100)), at, SpellRadius(spell.Def.First.Radius, spell), t)) : []);
    }

    private static SpellPayload Dealing(SpellPayload part, params (Poe2DamageType Type, int Amount)[] hits) =>
        part with { Hit = [.. hits.Where(h => h.Amount > 0).Select(h => new SpellDamage(h.Type, h.Amount, h.Amount))] };

    // ---- Elemental Discharge ----

    // A spell's hit: "Consume Freeze, Shock and Ignite on hit to trigger Elemental Discharge", its damage "of Types matching the
    // Consumed Ailments". Inferred: while it is on cooldown nothing is consumed.
    private IEnumerable<byte[]> ElementalDischarge(uint skillId, SkillModifiers m, int i, double now)
    {
        if (m.Stat("consume_ignite_freeze_shock_on_hit_to_trigger_elemental_discharge") == 0) return [];
        List<InfusionPoe2> on = [];
        if (_spellDots.Any(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until)) on.Add(InfusionPoe2.Fire);
        if (IsMonsterFrozen(i, now)) on.Add(InfusionPoe2.Cold);
        if (now < SpellAilmentOf(i).ShockUntil) on.Add(InfusionPoe2.Lightning);
        var at = MonsterCell(i, now);
        if (on.Count == 0 || _gemTable.Triggered(DischargeEffect) is not { } blast || TriggeredSpell(skillId, blast, at, now) is not { } spell
            || !TakeBlast(skillId, DischargeEffect, spell.Cast.Combat, now)) return [];
        List<byte[]> sent = [];
        foreach (var type in on) sent.AddRange(ConsumeAilment(i, type, now));
        bool Matches(Poe2DamageType t) => t switch { Poe2DamageType.Fire => on.Contains(InfusionPoe2.Fire),
            Poe2DamageType.Cold => on.Contains(InfusionPoe2.Cold), Poe2DamageType.Lightning => on.Contains(InfusionPoe2.Lightning), _ => false };
        var main = spell.Def.First;
        main = main with { Hit = [.. main.Hit.Where(h => Matches(h.Type))] };
        sent.AddRange(ShowTriggered(skillId, blast, at));
        sent.AddRange(SpellHitArea(spell, main, at, SpellRadius(main.Radius, spell), now));
        return sent;
    }

    // ---- Wasting Hex ----

    // "Supported Skills trigger Wasting Torment on each target Cursed". The stat is in the constants (5000 a minute) and the level's: they add up.
    private IEnumerable<byte[]> WastingHex(Debuff curse, int i, double now)
    {
        if (SocketedSkill(curse.EffectId) is not uint skill || GemModifiers(skill).Stat("curse_triggers_wasting_hex") == 0
            || _gemTable.Triggered(WastingEffect) is not { } hex || TriggeredSpell(skill, hex, MonsterCell(i, now), now) is not { } spell) return [];
        var first = spell.Def.First;
        double perSecond = first.Stat("base_chaos_damage_to_deal_per_minute") / 60.0 + first.Dot.Where(d => d.Type == Poe2DamageType.Chaos).Sum(d => d.PerSecond);
        double seconds = first.DurationMs / 1000.0 * ModifiersOf(spell.Cast).DurationMultiplier;
        return SpellAddDot(i, $"wasting:{skill}:Chaos", perSecond * SpellDotMore(spell, Poe2DamageType.Chaos), now + seconds, now, "accursed_wasting", spell);
    }

    // ---- Reprieve ----

    private readonly Dictionary<int, (double Until, double Slow)> _reprieved = [];

    // Each use of the skill, once per cooldown: "Reprieve Slows targets by {0}%" round the player.
    private IEnumerable<byte[]> Reprieve(uint skillId, double now)
    {
        if (GemOf(skillId) is null || GemModifiers(skillId).Stat("skill_triggers_reprieve_on_skill_use") == 0) return [];
        var at = Walk.Cell(now);
        if (_gemTable.Triggered(ReprieveEffect) is not { Effect.Sets: [var set, ..] } reprieve || GemOf(skillId) is not { } g) return [];
        var supports = SupportsOf(g.Slot);
        if (!TakeBlast(skillId, ReprieveEffect, InstanceGemsPoe2.SupportedCombat(reprieve, g.Level, supports, SkillPlayerStats()), now)) return [];
        var m = SupportsPoe2.Modifiers(reprieve, supports, SkillPlayerStats());
        double seconds = set.Stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * m.DurationMultiplier;
        double radius = AreaCells(set.Stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"), m.RadiusMultiplier) + AreaSlack;
        double slow = -set.Stats.GetValueOrDefault("time_reprieve_debuff_action_speed_+%_final") / 100.0 * SlowMagnitude(m);
        List<byte[]> sent = [.. ShowTriggered(skillId, reprieve, at)];
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !InArea(i, at, radius, now)) continue;
            _reprieved[i] = (now + seconds, slow);
            sent.AddRange(ApplyBuff(MonsterId(i), "time_reprieve", seconds, now, values: [-(int)Math.Round(slow * MonsterSlowShare(i) * 100)]));
        }
        return sent;
    }

    private double MonsterReprieve(int i, double now) =>
        _reprieved.TryGetValue(i, out var r) && now < r.Until ? 1 - r.Slow * MonsterSlowShare(i) : 1;

    // The cast of a spell that a socketed gem's support sets off at a place: TriggeredUse's counterpart.
    private SpellCast? TriggeredSpell(uint skillId, Poe2Gems.Gem spell, (int X, int Y) at, double now)
    {
        if (GemOf(skillId) is not { } gem) return null;
        spell = AsGoodAs(gem.Gem, spell);
        var supports = SupportsOf(gem.Slot);
        if (InstanceGemsPoe2.Skill(spell, gem.Level, gem.Slot, InstanceGemsPoe2.HandOf(_player.Skills), supports, playerStats: SkillPlayerStats(),
                playerRecoveryPercent: PlayerCooldownRecovery()) is not { } record) return null;
        var cast = new SkillCastPoe2(record.Id, spell.Effect.Id, record, spell, gem.Level, spell.Effect,
            InstanceGemsPoe2.SupportedCombat(spell, gem.Level, supports, SkillPlayerStats()), supports, null, 0, 0, null,
            at, (0, 0), now, now, 0) { Sequence = NextActionSequence(PlayerId) };
        if (OffenceDamage(cast, now) is { } typed) cast = cast with { TypedDamage = typed };
        if (supports.Count > 0) ApplySupportModifiers(ref cast);
        // Not through SpellDefOf: it leaves the triggered spells out, which no player casts.
        if (Poe2Spells.Resolve(spell.Effect, cast.Combat, any: true) is not { } def) return null;
        var (more, area) = SpellSupports(cast);
        return new SpellCast(cast, def, more, area);
    }
}
