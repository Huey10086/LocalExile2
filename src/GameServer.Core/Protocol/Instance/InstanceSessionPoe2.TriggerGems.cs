using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The meta gems that gather energy and trigger the spells socketed in them (gems.json: the meta effect's stats and, as
/// <see cref="Poe2Gems.Gem.MetaStats"/>, those its support effect gives the socketed skills). From the client's texts
/// (KeywordPopups Energy, Trigger, Invocation; skill_stat_descriptions.csd): each has its own energy; a triggered skill occurs
/// at once, targets the cause of the trigger, is no use of the skill and gives no energy; channelled skills cannot be triggered.
/// A triggered spell pays its cost, unless the support effect says no_cost (Fire Spell on Hit).
/// Spellslinger: 0.2 energy for each 10 ms of the base cast time of a spell the player cast, when it leaves.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>What gives energy, by the end of the stats' names (hundredths of energy per Power of the enemy).</summary>
    private const string EnergyOnCrit = "_gain_X_centienergy_per_monster_power_on_crit", EnergyOnIgnite = "_gain_X_centienergy_per_monster_power_on_ignite",
        EnergyOnShock = "_gain_X_centienergy_per_monster_power_on_shock", EnergyOnFreeze = "_gain_X_centienergy_per_monster_power_on_freeze",
        EnergyOnMeleeKill = "_gain_X_centienergy_per_monster_power_on_melee_kill", EnergyOnMeleeHit = "_gain_X_centienergy_per_monster_power_on_hit",
        EnergyOnCast = "_gain_X_centienergy_per_10ms_base_cast_time",
        EnergyOnBlock = "_gain_X_centienergy_on_block",
        EnergyOnCharm = "_gain_X_centienergy_per_charm_charge_used_on_using_charm",
        EnergyOnDodge = "_gain_X_centienergy_per_unit_travelled_while_dodge_rolling";   // "per metre" in the client's text
    private const string FireSpellOnHitEffect = "MetaCastFireSpellOnHitPlayer";      // "Can only socket Fire Spells"
    private const string BarrierEnergyStat = "barrier_invocation_gain_1_energy_per_X_energy_shield_damage_taken_when_hit";
    // "Gains 50 base Energy when a Minion is killed, modified by the Minion's Power". That is monster_base_relative_defensiveness, which the client
    // fills from MonsterVarieties' LifeMultiplier (0x1421f584b, column +0x11c) and makes the minion's life of (0x14282ac62).
    private const string EnergyOnMinionDeath = "cast_on_minion_death_gain_1_energy_per_X_minion_relative_defensiveness_%", CastOnMinionDeathEffect = "MetaCastOnMinionDeathPlayer";
    private const string TriggersAtMaximum = "generic_ongoing_trigger_triggers_at_maximum_energy";

    // Hundredths of energy by the meta gem's skill, with the gem they were gathered in.
    internal readonly Dictionary<uint, (uint Gem, double Centi)> _energy = [];
    private readonly Dictionary<uint, double> _invokeReady = [];

    /// <summary>The energy a meta gem's skill has.</summary>
    public double EnergyOf(uint skillId) { lock (_lock) return CentiEnergy(skillId) / 100.0; }

    private double CentiEnergy(uint skillId) =>
        GemOf(skillId) is { } gem && _energy.TryGetValue(skillId, out var held) && held.Gem == gem.Gem.Hash ? held.Centi : 0;

    // The i-th monster's Power, by its rarity (a variety's own is not known).
    // "Enemies in your Presence have double Power".
    private double PowerOf(int i) => Poe2FlaskRules.MonsterPower(_monsters[i].Object.Rarity)
        * (Poe2PassiveStats.Enabled && S(PassiveStatBag(), "enemies_in_presence_have_double_monster_power") != 0 && MonsterInPresence(i, observationTime) ? 2 : 1) + MadnessPower(i) + (_challenged.Contains(i) ? ChallengePower : 0);

    // The skill gem in a meta gem's socket, by its place's id (InstanceGemsPoe2.SocketedSkillId).
    private (Poe2Gems.Gem Gem, int Level, byte Slot)? SocketedGemOf(uint skillId)
    {
        if (!_socketedSkills.ContainsKey(skillId)) return null;
        uint slot = InstanceGemsPoe2.SlotOf(skillId & ~0xf00u);
        int socket = (int)(skillId >> 8 & 0xf) - 1;
        if (ModSkillRow(skillId & ~0xf00u) is byte place)
            return ModSkillOf(place) is { } own && NestedGems(own.Nested).TryGetValue(socket, out var nested)
                ? (nested.Gem, EquippedLevel(nested.Gem, nested.Level, SupportsOf((byte)(FirstModSkillSlot + place))), (byte)(FirstModSkillSlot + place)) : null;
        return slot < InstanceGemsPoe2.GemSlotCount && _supports.TryGetValue((byte)slot, out var sockets) && sockets.TryGetValue(socket, out var inner)
            ? (inner.Gem, EquippedLevel(inner.Gem, inner.Level, SupportsOf((byte)slot)), (byte)slot) : null;
    }

    // A spell's cast time as energy counts it: "modifiers to Total use time are treated as though they were double the value"
    // (KeywordPopups Energy), for what a spell asks and for what its cast gives.
    private static int EnergyMs(Poe2Gems.Effect? effect, Poe2Gems.Combat? combat) =>
        BaseCastMs(effect, combat) is > 0 and var ms ? Math.Max(0, ms + 2 * (combat?.AddedCastMs ?? 0)) : 0;

    // The spells a meta gem can trigger, each with the energy (hundredths) its cast time asks for: one energy per X ms.
    internal List<(uint Id, long Centi)> TriggeredSpells(uint metaSkill)
    {
        if (GemOf(metaSkill)?.Gem.MetaStats.GetValueOrDefault(VisageCost) is > 0 and var visage) return VisageAttacks(metaSkill, visage);
        if (GemOf(metaSkill) is not { } meta || meta.Gem.MetaStats.GetValueOrDefault("generic_ongoing_trigger_1_maximum_energy_per_Xms_total_cast_time") is not (> 0 and var per))
            return [];
        // Ritual Cadence, "Invoked Spells consume 50% less Energy" (virtual_energy_cost_+%_final_from_meta_gem, 0x1427c4cf0: -50 for
        // an Invocation, which a gem is that does not trigger at its maximum, 0x1427c50f0).
        int share = Keystone(RitualCadence) && SkillStatBag(metaSkill).GetValueOrDefault(TriggersAtMaximum) == 0 ? 50 : 100;
        var spells = new List<(uint, long)>();
        foreach (uint id in _socketedSkills.Keys.Where(id => (id & ~0xf00u) == metaSkill).Order())
            if (SocketedGemOf(id) is { } inner && inner.Gem.Effect.Is("Spell") && (meta.Gem.Effect.Id != FireSpellOnHitEffect || inner.Gem.Effect.Is("Fire"))
                && (meta.Gem.Effect.Id != CastOnMinionDeathEffect || !inner.Gem.Effect.Is("CreatesMinion"))       // "Cannot socket Spells which create Minions"
                && !inner.Gem.Effect.Is("Channel")
                && EnergyMs(inner.Gem.Effect, GemCombat(id)) is > 0 and var ms)
                spells.Add((id, ms * 100L / per * share / 100));
        return spells;
    }

    // Energy for every meta gem that is on and gathers it from this: `units` times its stat `ending` (a Power, a share of one).
    // `by`: the skill that did it, none of a triggered one's. `cause`: the monster the triggered spells go at.
    private void GainEnergy(string ending, double units, uint by, int cause, double now, (int X, int Y)? aim = null)
    {
        if (units <= 0 || _socketedSkills.ContainsKey(by)) return;
        // What the skill's own data takes off: 98 % less for Incinerate, Soul Extraction and Flame Breath, 50 % for Flame Wall and Solar Orb.
        units *= Math.Max(0, 100 + SkillStatBag(by).GetValueOrDefault("active_skill_energy_generated_+%_final")) / 100.0;
        foreach (uint skill in _activePersistent.Values.Select(a => a.SkillId).ToList())
        {
            if (GemOf(skill)?.Gem.Effect.Is("Meta") != true) continue;
            var stats = SkillStatBag(skill);
            foreach (var (stat, value) in stats)
                if (stat.EndsWith(ending, StringComparison.Ordinal) && value > 0) AddEnergy(skill, stats, value * units, cause, now, aim);
        }
    }

    // A player's spell hit that was critical, for `taken` damage: the attack's rule (Cast on Critical; its text names no kind of skill).
    private void EnergyOnSpellCritical(uint skill, double taken, int i, double now)
    {
        if (LastSpellCritical && _hitBy is null) GainEnergy(EnergyOnCrit, PowerOf(i) * ThresholdShare(taken, MonsterAilmentThreshold(i)), skill, i, now);
    }

    // "modified by the percentage of the enemy's Ailment Threshold" the critical hit or the ignite will deal: at most all of it. The
    // client's text names no limit; the 1.0.0 patch notes do, for both (read in two copies on the web, not in the client).
    private static double ThresholdShare(double damage, double threshold) => Math.Min(1, damage / threshold);

    // Cast on Minion Death compares the summoning skill with the area, not the meta gem or player.
    // The exact curve is not in the data. Our local rule allows two regular gem tiers behind the
    // area's requirement table, then scales linearly. Level 20+ and areas without a level are exempt.
    internal static double MinionDeathEnergyFactor(int summonLevel, int areaLevel)
    {
        if (summonLevel is <= 0 or >= 20 || areaLevel <= 0) return 1;
        var thresholds = Poe2Gems.RegularRequiredLevel;
        int tier = thresholds.Count;
        while (tier > 1 && thresholds[tier - 1] > areaLevel) tier--;
        return Math.Min(1, (double)summonLevel / Math.Max(1, tier - 2));
    }

    // One of the player's persistent minions was killed. The spells go to where it fell.
    private void GainMinionDeathEnergy(Minion m, double now)
    {
        if (!m.Persistent) return;
        var (at, from) = (MinionCell(m, now), Walk.Cell(now));
        foreach (uint skill in _activePersistent.Values.Select(a => a.SkillId).ToList())
            if (GemOf(skill)?.Gem.Effect.Is("Meta") == true && SkillStatBag(skill) is var stats && stats.GetValueOrDefault(EnergyOnMinionDeath) is > 0 and var per)
            {
                int areaLevel = MapRun?.Level ?? _area?.Level ?? 0;
                double factor = MinionDeathEnergyFactor(SkillKind(m.SkillId)?.Level ?? 0, areaLevel);
                AddEnergy(skill, stats, (m.Monster.Variety?.LifeMultiplier ?? 100) * 100.0 * factor / per, -1, now, (at.X - from.X, at.Y - from.Y));
            }
    }

    // Whose doing it is that a charm is used now, while a hit on the player is worked out; and who hit him last, for a stun, which is seen in the
    // tick after it. -1: no enemy's.
    private int _charmCause = -1, _lastHitBy = -1;

    // A charm was used for `charges` of its own: Cast on Charm Use, "When a Charm is used gains {0} Energy per Charge used". The spells go at the enemy
    // that brought the charm on (its hit, curse, stun or death); at the player's own place when none did (inferred: no text says where).
    private void EnergyOfCharm(int charges, int cause, double now) => GainEnergy(EnergyOnCharm, charges, 0, cause, now, (0, 0));

    // An enemy's hit took `shield` energy shield: Barrier Invocation.
    private void GainBarrierEnergy(int shield, int cause, double now)
    {
        foreach (uint skill in _activePersistent.Values.Select(a => a.SkillId).ToList())
            if (SkillStatBag(skill) is var stats && stats.GetValueOrDefault(BarrierEnergyStat) is > 0 and var per)
                AddEnergy(skill, stats, shield * 100.0 / per, cause, now);
    }

    // "Invocated skills have {0}% increased Maximum Energy" and Energy Capacitor's, one sum (0x142816800), to a whole number.
    private int InvocationEnergy(uint skill, Dictionary<string, int> stats) => (int)Math.Round(stats.GetValueOrDefault("generic_ongoing_trigger_maximum_energy")
        * Math.Max(0, 100 + stats.GetValueOrDefault("skill_maximum_energy_+%")
            + (Poe2PassiveStats.Enabled && GemOf(skill)?.Gem.Effect.Is("Invocation") == true ? S(PassiveStatBag(), "invocation_skill_maximum_energy_+%") : 0)) / 100.0, MidpointRounding.AwayFromZero);

    // The most energy (hundredths) a meta gem holds.
    internal long MostEnergy(uint skill, List<(uint Id, long Centi)> spells, Dictionary<string, int> stats) => stats.GetValueOrDefault(TriggersAtMaximum) != 0
        ? spells.Sum(s => s.Centi) : InvocationEnergy(skill, stats) * 100L;

    // The energy in percent of the most, which is the count of the gem's own buff: the client writes the count as a percent on its icon
    // (UIStackMode 5 and 6; 0x14044b665). Null for a skill that keeps no energy; such a buff has no count.
    private int? EnergyPercent(uint skill)
    {
        if (GemOf(skill)?.Gem.Effect.Is("Meta") != true || SkillStatBag(skill) is not { } stats
            || stats.GetValueOrDefault(TriggersAtMaximum) == 0 && stats.GetValueOrDefault("generic_ongoing_trigger_maximum_energy") <= 0) return null;
        long most = MostEnergy(skill, TriggeredSpells(skill), stats);
        return most <= 0 ? 0 : (int)Math.Min(100, 100 * CentiEnergy(skill) / most);
    }

    private IEnumerable<byte[]> EnergyIconsTick(double now)
    {
        List<byte[]> sent = [];
        foreach (var active in _activePersistent.Values.ToList())
            if (active.Info.Buff is { } buff && Buffs.Find(buff) is { } def && _buffs.TryGetValue((PlayerId, def.Row), out var shown)
                && EnergyPercent(active.SkillId) is int percent && percent != shown.Stacks)
                sent.AddRange(ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, active.SkillId, stacks: percent,
                    action: SkillKind(active.SkillId)?.Gem.Effect.Action ?? 0, inPlace: true));
        return sent;
    }

    internal void AddEnergy(uint skill, Dictionary<string, int> stats, double centi, int cause, double now, (int X, int Y)? aim = null)
    {
        if (_rituals.Contains(skill)) return;
        var spells = TriggeredSpells(skill);
        bool atMaximum = stats.GetValueOrDefault(TriggersAtMaximum) != 0;
        long most = MostEnergy(skill, spells, stats);
        if (most <= 0) return;
        _hitDone = true;
        int more = Poe2PassiveStats.Enabled ? CombatStatsLocked(now).GetValueOrDefault("energy_generated_+%") : 0;
        _hitDone = false;
        double held = Math.Min(most, CentiEnergy(skill) + centi * (100 + stats.GetValueOrDefault("energy_generated_+%") + more) / 100
            // Invoker's The Soul Springs Eternal, "Meta Skills gain 35% more Energy".
            * (100 + PassiveStatBag().GetValueOrDefault("ascendancy_energy_generated_+%_final")) / 100
            * (Poe2PassiveStats.Enabled && PassiveStatBag().GetValueOrDefault("energy_generation_is_doubled") != 0 ? 2 : 1));   // 0x1427c4e00
        bool full = atMaximum && held >= most - 1e-6;
        _energy[skill] = (GemOf(skill)!.Value.Gem.Hash, full ? spells.Sum(s => Refund(stats, s.Centi)) : held);
        // At the maximum: all of them, and all energy is lost. After the hit that caused it, not in the middle of it.
        if (full)
            foreach (var (id, _) in spells)
                Schedule(now, t => TriggerSpell(id, skill, cause, aim, t));
    }

    // Energy Retention: "Skills Triggered by Supported Meta Skills have {0}% chance to refund half of their Energy cost", with the
    // player's own chance (the same stat on an item): one roll of the sum for each spell.
    private double Refund(Dictionary<string, int> stats, long centi) =>
        Roll(stats.GetValueOrDefault("trigger_skills_refund_half_energy_spent_chance_%") + BagStat("trigger_skills_refund_half_energy_spent_chance_%")) ? centi / 2.0 : 0;

    // An Invocation used by hand: each spell is triggered as often as the energy pays for it, in turn.
    private IEnumerable<byte[]> Invoke(uint skill, int? target, (int X, int Y) aim, double now)
    {
        if (now < _invokeReady.GetValueOrDefault(skill) || GemOf(skill) is not { } meta) return [];
        var spells = TriggeredSpells(skill);
        double held = CentiEnergy(skill);
        var stats = SkillStatBag(skill);
        if (!spells.Any(s => s.Centi <= held)) return [];
        if (_rituals.Contains(skill)) return [];
        var cooldown = GemCombat(skill) is { } combat
            ? SkillCooldownPoe2.Of(combat, GemModifiers(skill), PlayerCooldownRecovery(), SkillCooldownPoe2.SkillStats(meta.Gem, meta.Level)) : default;
        _invokeReady[skill] = now + (cooldown.HasCooldown ? cooldown.BaseSeconds / cooldown.Rate : 0);
        if (Keystone(RitualCadence))
        {
            _rituals.Add(skill);
            return RitualStep(skill, target, aim, now);
        }
        var sent = new List<byte[]>();
        int visages = 0;
        double apart = (meta.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("feral_invocation_clone_spawn_delay_ms") ?? 0) / 1000.0;
        while (spells.Any(s => s.Centi <= held))
            foreach (var (id, centi) in spells)
                if (centi <= held)
                {
                    // "Invocated Spells have {0}% chance to consume half as much Energy".
                    long paid = Poe2PassiveStats.Enabled && Chance(S(PassiveStatBag(), "invocation_spell_chance_to_cost_half_energy_%")) ? centi / 2 : centi;
                    held += Refund(stats, paid) - paid;   // Energy Retention, the player's own
                    if (meta.Gem.MetaStats.ContainsKey(VisageCost)) Schedule(now + apart * visages++, t => Visage(id, skill, target ?? -1, aim, t));
                    else sent.AddRange(TriggerSpell(id, skill, target ?? -1, aim, now, invoked: true));
                }
        _energy[skill] = (meta.Gem.Hash, held);
        return sent;
    }

    // Fluke: "Skills Triggered by Supported Skills deal between {0}% less and {1}% more Damage" and "recover between {0}% and {1}% of cost
    // on use", each rolled at every trigger, whole percents alike likely (inferred).
    private double FlukeDamage(uint skillId) => 1 + RolledBetween(GemModifiers(skillId), "support_randomise_lower_damage_+%_final", "support_randomise_higher_damage_+%_final") / 100.0;

    private int RolledBetween(SkillModifiers m, string low, string high) => (m.Stat(low), m.Stat(high)) is var (a, b) && a < b ? DebuffRandom.Next(a, b + 1) : 0;

    private IEnumerable<byte[]> FlukeCost(uint skillId, int cost)
    {
        int back = cost <= 0 ? 0 : cost * RolledBetween(GemModifiers(skillId), "support_randomise_lower_recover_%_cost_on_use", "support_randomise_higher_recover_%_cost_on_use") / 100;
        if (back <= 0) return [];
        _playerMana = Math.Min(_maximumMana, _playerMana + back);
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
    }

    private const string RitualCadence = "keystone_auto_invocation";
    private const double RitualSeconds = 2;
    private readonly HashSet<uint> _rituals = [];

    // Ritual Cadence, "Invocation Skills instead Trigger Spells every 2 seconds / Invocation Skills cannot gain Energy while
    // Triggering Spells": each spell once every two seconds while the energy pays for one. Inferred: the first ones come with the
    // use, and an Invocation that is still triggering is not used again.
    private IEnumerable<byte[]> RitualStep(uint skill, int? target, (int X, int Y) aim, double now)
    {
        double held = CentiEnergy(skill);
        var sent = new List<byte[]>();
        if (_playerLife > 0 && GemOf(skill) is { } meta && _activePersistent.Values.Any(a => a.SkillId == skill))
        {
            foreach (var (id, centi) in TriggeredSpells(skill))
                if (centi <= held)
                {
                    held -= centi;
                    sent.AddRange(TriggerSpell(id, skill, target ?? -1, aim, now));
                }
            _energy[skill] = (meta.Gem.Hash, held);
            if (TriggeredSpells(skill).Any(s => s.Centi <= held))
            {
                Schedule(now + RitualSeconds, t => RitualStep(skill, target, aim, t));
                return sent;
            }
        }
        _rituals.Remove(skill);
        return sent;
    }

    // One triggered spell, at once: at its cause, or where the Invocation was aimed. The client draws it as a triggered action of
    // the socketed skill, whose record it has (SocketedSkillsTick); that it shows a spell so is not seen live yet.
    private IEnumerable<byte[]> TriggerSpell(uint id, uint metaSkill, int cause, (int X, int Y)? aim, double now, bool invoked = false)
    {
        if (_playerLife <= 0 || SocketedGemOf(id) is not { } inner || GemOf(metaSkill) is not { } meta
            || !_socketedSkills.TryGetValue(id, out var record)) return [];
        bool monster = cause >= 0 && cause < _monsters.Count;
        if (!monster && aim is null) return [];
        var from = Walk.Cell(now);
        var at = monster ? MonsterCell(cause, now) : (from.X + aim!.Value.X, from.Y + aim.Value.Y);
        var cast = CastOf(record, inner.Gem.Effect.Id, 0, monster && MonsterAlive(cause) ? MonsterId(cause) : null,
            (at.Item1 - from.X, at.Item2 - from.Y), now, repeat: false, null);
        double share = (1 + meta.Gem.MetaStats.GetValueOrDefault("trigger_meta_gem_damage_+%_final") / 100.0) * FlukeDamage(metaSkill);
        cast = cast with { Start = now, Seconds = 0, Triggered = true, Invoked = invoked, DamageMore = cast.DamageMore * share, MoreBeforeSupports = (cast.MoreBeforeSupports ?? cast.DamageMore) * share };
        if (SpellDefOf(cast) is not { Main: not null } def || !CooldownReady(cast, now)) return [];
        byte[][] spent = [];
        int mana = _playerMana;
        if (meta.Gem.MetaStats.GetValueOrDefault("no_cost") == 0 && !SpendMana(id, out spent)) return [];
        spent = [.. spent, .. FlukeCost(metaSkill, mana - _playerMana)];
        StartCooldown(cast);
        _triggeredAt = now;
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);
        var (more, area) = SpellSupports(cast);
        // Ixchel's Torment rolls the area and the projectile speed too, each on its own (inferred, as Fluke's).
        var fluke = GemModifiers(metaSkill);
        area *= Math.Sqrt(Math.Max(0, 1 + RolledBetween(fluke, "support_randomise_lower_aoe_+%_final", "support_randomise_higher_aoe_+%_final") / 100.0));
        var spell = new SpellCast(cast, def, more, area) { Faster = 1 + RolledBetween(fluke, "support_randomise_lower_projectile_speed_+%_final", "support_randomise_higher_projectile_speed_+%_final") / 100.0 };
        TakeStartCell(cast.Monster, now, now, cast.AimCell, spell.AtStart);
        return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.Item1, at.Item2, TriggeredPartFlags), .. spent, .. SpellReleaseAt(spell, now)];
    }
}
