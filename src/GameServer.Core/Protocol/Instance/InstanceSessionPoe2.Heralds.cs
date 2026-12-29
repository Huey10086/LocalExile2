using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Heralds (build 27491293): what a kill sets off while one is on. The words are the client's own
/// (specific_skill_stat_descriptions/herald_of_*.csd, ActiveSkills, KeywordPopups), the numbers the gem's (gems.json).
/// <list type="bullet">
/// <item>Herald of Ash: "Ignite surrounding enemies if Overkill damage is at least {20}% of enemy's maximum Life", "Ignites as
/// though dealing {30}% of Overkill damage as unscalable Fire damage". An ignite, no hit. By an attack that is no Herald's.</item>
/// <item>Herald of Ice: "Enemies you Shatter explode" (Shatter: a Frozen enemy killed), by an attack hit that is no Herald's; its
/// second stat set hits all round with a share of the weapon's damage, turned to cold.</item>
/// <item>Herald of Blood: "Enemies with Blood Loss you kill explode", whatever killed them: a hit of its own base damage, and
/// {15}% of the Blood Loss, which nothing scales. Its buff makes the bleeding inflicted larger. Blood Loss: all physical damage
/// over time taken, never more than the life missing.</item>
/// <item>Herald of Plague: "Each Poison affecting enemies you Kill is Spread to an enemy within {1.5} metres", with a chance to
/// Hinder it. A spread ailment is a new, matching one "from the same source" which "can potentially spread further, but never
/// back to the same target twice"; Necrotic Poison never spreads.</item>
/// <item>Herald of Chayula: "non-Herald Attack Hits inflict Decay", and a Killing Blow of the player's attacks consumes the target's:
/// an explosion of "{1} Chaos Damage per Decay consumed", its base damage, which scales as an attack's. The killing hit itself inflicts
/// none (inferred: its target is dead). Dreamer's Wrath, which sets the explosions off without a kill, is not there.</item>
/// </list>
/// Herald of Thunder's bolts are in InstanceSessionPoe2.LightningTriggers.cs.
/// The texts do not say which enemy in reach gets a poison, nor how long the new one lasts: here the nearest one, and the
/// time the first poison was inflicted for.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string AshEffect = "HeraldOfAshPlayer", IceEffect = "HeraldOfIcePlayer", BloodEffect = "HeraldOfBloodPlayer", PlagueEffect = "HeraldOfPlaguePlayer", ChayulaEffect = "HeraldOfChayulaPlayer";

    /// <summary>What the Heralds set off, as the client draws it (MiscAnimated HeraldOfThunderStrike, a bolt from above; HeraldOfAshExplosion,
    /// HeraldOfIceExplosion, HeraldOfBloodExplosionSmall). The client's code asks for none of these rows (their HASH32 is not in it; the
    /// Herald of Thunder's action, 0x1416dedf0, asks for its sounds alone), so the server places them. Recorded on the
    /// official server, 28 Dec, 1.0.1: one bolt a release, at the monster struck (<see cref="OneThunderBolt"/>). Inferred: the explosions at
    /// the dead one, and the small one of the sizes Ash and Blood have.</summary>
    public const string ThunderBoltModel = "Metadata/Effects/Spells/lightning_herald_of_thunder/thunder_bolt.ao", AshModel = "Metadata/Effects/Spells/herald_of_fire/onkill_AoE_01.ao",
        IceModel = "Metadata/Effects/Spells/cold_herald_of_ice/ao/ice_explosion.ao", BloodModel = "Metadata/Effects/Spells/reservation_herald_of_blood/ao/blood_explosion.ao";

    /// <summary>Whether Herald of Thunder shows one bolt a release, at the monster struck, and sounds as it is switched on, off and ready
    /// (<c>Game_POE2_ONE_THUNDER_BOLT=0</c>: a bolt on every monster hit and no sound). Recorded on the official server, 28 Dec, 1.0.1: one bolt in
    /// 145 of 173 frames with a release, two in 27; the sounds are effect objects at the player.</summary>
    public static bool OneThunderBolt { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ONE_THUNDER_BOLT") != "0";

    /// <summary>MiscAnimated HeraldOfThunderEmpoweredAudio, -SurgeAudio and -OffAudio: the hits are ready, the herald is on, it is off.</summary>
    public const string ThunderReadySound = "Metadata/Effects/Spells/lightning_herald_of_thunder/epk/HeraldOfThunder_EmpoweredAudio.ao",
        ThunderOnSound = "Metadata/Effects/Spells/lightning_herald_of_thunder/epk/HeraldOfThunder_SurgeAudio.ao",
        ThunderOffSound = "Metadata/Effects/Spells/lightning_herald_of_thunder/epk/HeraldOfThunder_OffAudio.ao";

    private IEnumerable<byte[]> ThunderSound(string model, double now) => OneThunderBolt ? ShowEffect(model, PlayerCellAt(now), now) : [];

    // An effect object at a place that plays its model's clip once; it goes after a second (ours: the clips' lengths are not read).
    private IEnumerable<byte[]> ShowEffect(string model, (int X, int Y) cell, double now) => !SkillObjectPoe2.Enabled ? []
        : [SpawnObject(ReleasedEffectType, new ServerObjectPoe2(ReleasedEffectType, cell.X, cell.Y, ["Positioned", "BaseEvents", "Animated"], Model: model).Blob(), now, 1).Create];

    // The damage past its life of the last hit that killed a monster (DamageMonster).
    private int _overkill;

    // An attack hit of the player's, not a Herald's, landed on the i-th monster; what it was before the hit.
    private IEnumerable<byte[]> HeraldsAfterHit(int i, (int X, int Y) at, bool wasAlive, bool wasShocked, bool wasFrozen, int overkill, double now)
    {
        var sent = new List<byte[]>(ReleaseThunder(at, now));
        if (wasAlive) sent.AddRange(ChayulaAfterHit(i, at, now));
        if (!wasAlive || _monsterLife[i] > 0) return sent;
        if (wasShocked) sent.AddRange(ArmThunder(now));
        sent.AddRange(AshIgnites(i, overkill, now));
        if (wasFrozen) sent.AddRange(HeraldExplodes(IceEffect, at, 0, now));
        return sent;
    }

    // The second stat set of a Herald as an area of hits at `at`; `unscalable` is physical damage that nothing scales.
    private IEnumerable<byte[]> HeraldExplodes(string effect, (int X, int Y) at, double unscalable, double now)
    {
        if (!PersistentOn(effect) || HeraldUse(effect, now) is not { Count: > 1 } use) return [];
        return ShowEffect(effect == IceEffect ? IceModel : BloodModel, at, now).Concat(AttackArea(use with { Unscalable = unscalable }, 1, at, SetRadius(use, 1), now));
    }

    // An item's own has no gem slot: its record's as a triggered use's.
    private AttackUse? HeraldUse(string effect, double now, int? consumed = null) =>
        SocketedSkill(effect) is uint item && ModSkillRow(item) is not null ? GemOf(item) is { } own ? TriggeredUse(item, own.Gem, now) : null :
        SocketedSkill(effect) is uint skill && GemAttackOf(skill) is { } g && _player.Skills?.FirstOrDefault(s => s.Id == skill) is { } record
            && AttackPoe2.Of(record) is { } weapon ? WithPlayerDamage(new AttackUse(skill, g.Gem, consumed is int decay ? WithDecayDamage(g.Combat, g.Gem, decay) : g.Combat, weapon, GemModifiers(skill), false), now) : null;

    // ---- Herald of Chayula ----

    private IEnumerable<byte[]> ChayulaAfterHit(int i, (int X, int Y) at, double now)
    {
        if (StatsWhileOn(ChayulaEffect) is not { } stats) return [];
        if (_monsterLife[i] > 0)
        {
            if (!MonsterTargetable(i, now)) return [];      // a boss it beat
            _decay[i] = _decay.GetValueOrDefault(i) + stats.GetValueOrDefault("skill_grants_apply_X_decay_on_hit_with_non_herald_attacks")
                * Math.Max(0, 1 + (stats.GetValueOrDefault("decay_inflicted_+%") + S(CombatStatsLocked(now), "decay_inflicted_+%")) / 100.0);
            return [];
        }
        if (!_decay.Remove(i, out double consumed)) return [];
        // Once the blow is dealt out: the explosion may kill again.
        Schedule(now, t =>
        {
            if (!PersistentOn(ChayulaEffect) || HeraldUse(ChayulaEffect, t, (int)Math.Round(consumed)) is not { Count: > 1 } use) return [];
            return AttackArea(use, 1, at, SetRadius(use, 1), t);
        });
        return [];
    }

    // The explosion's own damage in place of a weapon's: chaos alone, by the Decay consumed.
    private static Poe2Gems.Combat? WithDecayDamage(Poe2Gems.Combat? combat, Poe2Gems.Gem gem, int consumed)
    {
        int chaos = consumed * (gem.Effect.Sets is [_, var explosion, ..] ? explosion.Stats.GetValueOrDefault("skill_deal_X_chaos_damage_per_decay_consumed") : 0);
        return combat is null ? null : combat with
        {
            Sets = [.. (combat.Sets ?? []).Select(s => s.Set != 1 ? s : s with
            {
                Weapon = new Dictionary<string, (int, int)> { ["physical"] = (0, 0), ["fire"] = (0, 0), ["cold"] = (0, 0), ["lightning"] = (0, 0), ["chaos"] = (chaos, chaos) },
            })],
        };
    }

    // ---- Herald of Ash ----

    private const string AshShare = "herald_of_ash_%_overkill_damage_as_fire_attack_damage";

    private IEnumerable<byte[]> AshIgnites(int dead, int overkill, double now)
    {
        if (overkill <= 0 || StatsWhileOn(AshEffect) is not { } stats || SocketedSkill(AshEffect) is not uint skill) return [];
        if (overkill * 100.0 < stats.GetValueOrDefault("herald_of_ash_overkill_threshold_%") * (double)SpellMaximumLife(dead)) return [];
        var mods = GemModifiers(skill);
        int fire = (int)Math.Round((double)overkill * stats.GetValueOrDefault(AshShare) / 100.0, MidpointRounding.AwayFromZero);
        double radius = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"), mods.RadiusMultiplier) + AreaSlack;
        var centre = MonsterCell(dead, now);
        var sent = new List<byte[]>(fire > 0 ? ShowEffect(AshModel, centre, now) : []);
        for (int i = 0; fire > 0 && i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && InArea(i, centre, radius, now))
            {
                Provoke(i);
                sent.AddRange(ApplyHitAilments(skill, s => stats.GetValueOrDefault(s), f => stats.ContainsKey(f), mods, i, [(Poe2DamageType.Fire, fire)], now, attack: true));
            }
        return sent;
    }

    // ---- Herald of Blood ----

    private readonly Dictionary<int, double> _bloodLoss = [];
    private bool _bloodOfHit;
    private double _bloodShare;   // what of the damage DamageMonster is given now is Blood Loss: the physical share of damage over time, a hit's HitBloodShare

    /// <summary>The Blood Loss of the i-th monster.</summary>
    public double MonsterBloodLoss(int i) { lock (_lock) return _bloodLoss.GetValueOrDefault(i); }

    // The i-th monster went from `before` to the life it has.
    private void LoseBlood(int i, int before, double now)
    {
        double maximum = SpellMaximumLife(i), had = Math.Min(_bloodLoss.GetValueOrDefault(i), maximum - before);
        if (_bloodShare > 0 || had > 0) _bloodLoss[i] = Math.Min(Math.Max(0, had) + (before - _monsterLife[i]) * _bloodShare, maximum - _monsterLife[i]);
        double lost = _bloodOfHit ? 0 : (before - _monsterLife[i]) * _bloodShare;   // Bloodhound's Mark counts the damage over time alone
        (_bloodShare, _bloodOfHit) = (0, false);   // of this damage alone, not of what it sets off
        BuildUpFromBlood(i, lost, now);
    }

    private IEnumerable<byte[]> HeraldOfBloodTick(double now) => StatsWhileOn(BloodEffect) is { } stats
        ? GiveSpiritStats(BloodEffect, now, ("base_bleeding_effect_+%", 0x248du, stats.GetValueOrDefault("herald_of_blood_bleeding_effect_granted_+%")))
        : GiveSpiritStats(BloodEffect, now);

    // ---- a kill of the player's, of any kind ----

    private void HeraldsOnDeath(int i, double now)
    {
        var at = MonsterCell(i, now);
        double blood = _bloodLoss.GetValueOrDefault(i);
        _bloodLoss.Remove(i);
        if (_hitBy is not null) return;
        // Once the blow is dealt out: the explosion may kill again.
        if (blood > 0 && StatsWhileOn(BloodEffect) is { } stats)
            Schedule(now, t => HeraldExplodes(BloodEffect, at, blood * stats.GetValueOrDefault("skill_herald_bleeding_enemies_explode_for_%_blood_loss_as_unscalable_physical_damage") / 100.0, t));
        if (StatsWhileOn(PlagueEffect) is { } plague)
        {
            var poisons = _spellDots.Where(d => d.Monster == i && d.Until > now && d.Key.StartsWith("poison:", StringComparison.Ordinal)).ToList();
            if (poisons.Count > 0) Schedule(now, t => SpreadPoisons(i, at, poisons, plague, t));
        }
    }

    // ---- Herald of Plague ----

    private IEnumerable<byte[]> SpreadPoisons(int dead, (int X, int Y) at, List<SpellDot> poisons, Dictionary<string, int> stats, double now)
    {
        double radius = AreaCells(stats.GetValueOrDefault("herald_of_agony_poison_spread_on_kill_radius_base_magnitude_to_grant"), SocketedSkill(PlagueEffect) is uint herald ? GemModifiers(herald).RadiusMultiplier : 1);
        var sent = new List<byte[]>();
        foreach (var poison in poisons)
        {
            poison.Had.Add(dead);
            var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && !poison.Had.Contains(i) && InArea(i, at, radius, now))
                .Select(i => (Monster: i, Far: Distance(MonsterCell(i, now), at))).OrderBy(m => m.Far).ToList();
            if (near.Count == 0) continue;
            // skill_spreads_each_poison_X_times_across_available_targets_when_spreading_poisons: 3 to 5 by its level, each to another.
            var taking = near.Take(Math.Max(1, stats.GetValueOrDefault("skill_spreads_each_poison_X_times_across_available_targets_when_spreading_poisons"))).ToList();
            poison.Had.UnionWith(taking.Select(m => m.Monster));      // all of them have this one: it goes from none of them to another of them
            foreach (var (to, _) in taking)
            {
                Provoke(to);
                sent.AddRange(AddPoison(to, "poison", poison.PerSecond, poison.Seconds, poison.Limit, poison.Had, now));
                if (Rolled(stats.GetValueOrDefault("hinder_chance_%_on_spreading_poioson") / 100.0)) sent.AddRange(HinderMonster(to, SocketedSkill(PlagueEffect) ?? 0, now));
            }
        }
        return sent;
    }

    // ---- for the tests: the conditions a kill needs, and what the numbers are compared with ----

    internal int LastOverkill { get { lock (_lock) return _overkill; } }
    internal void FreezeMonster(int i, double until) { lock (_lock) SpellFreeze(i, until); }
    internal void ShockMonster(int i, double until) { lock (_lock) { SpellAilmentOf(i).Shocks.Clear(); SpellAilmentOf(i).ShockUntil = until; } }
    internal void ShockMonster(int i, double until, double shock) { lock (_lock) { SpellAilmentOf(i).Shocks.Clear(); (SpellAilmentOf(i).ShockUntil, SpellAilmentOf(i).Shock) = (until, shock); } }
    internal void ColdAilments(uint skill, IReadOnlyDictionary<string, int> stats, int i, int cold, double now)
    {
        lock (_lock) _ = ApplyHitAilments(skill, s => stats.GetValueOrDefault(s), stats.ContainsKey, GemModifiers(skill), i, [(Poe2DamageType.Cold, cold)], now, attack: false).ToList();
    }
    internal void PoisonMonster(int i, double perSecond, double seconds, double now) { lock (_lock) _ = AddPoison(i, "poison", perSecond, seconds, 1, null, now).ToList(); }
    internal void BleedMonster(int i, double perSecond, double seconds, double now) { lock (_lock) _ = SpellAddDot(i, "bleeding", perSecond, now + seconds, now, "bleeding").ToList(); }
    internal void LeaveEnergyShield(int points, double now) { lock (_lock) (_playerEnergyShield, _lastHitAt) = (points, now); }   // its recharge starts 4 s on
    internal int PlayerMaximumMana { get { lock (_lock) return _maximumMana; } }
    internal int SkillManaCost(uint skillId) { lock (_lock) return GemCombat(skillId)?.Mana ?? 0; }

    /// <summary>The mean damage of a spell's hit on the first monster by the player's stats.</summary>
    internal double SpellMeanDamage(uint skillId, double now)
    {
        lock (_lock)
            return SkillSpell(skillId, 0, now) is { } spell && OffenceSpellDamage(spell.Cast, spell.Def.Main!, now) is { } hits ? hits.Sum(h => (h.Minimum + h.Maximum) / 2.0) : 0;
    }

    /// <summary>The main hand's damage as the first gem's skill record has it.</summary>
    internal (int Low, int High) MainHandRange()
    {
        lock (_lock)
            return _player.Skills?.FirstOrDefault(s => s.Id == InstanceGemsPoe2.GemSkillId(0)) is { } record && AttackPoe2.Of(record) is { } w ? (w.MinimumDamage, w.MaximumDamage) : default;
    }
}
