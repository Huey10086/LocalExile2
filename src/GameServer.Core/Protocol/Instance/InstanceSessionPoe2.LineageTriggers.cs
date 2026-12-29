using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the lineage supports trigger; the skills are gems.json's "triggered", at the gem's level.
/// <list type="bullet">
/// <item>Eonyr's Thunder: "Enemies Electrocuted by Supported Skills Trigger Voltaic Fulmination on death";</item>
/// <item>Xibaqua's Rending: "Trigger Fiery Reclamation on landing";</item>
/// <item>Sevira's Devotion: "Trigger Blood Nova on Attack Hit", from the struck enemy;</item>
/// <item>Darktongue's Reproach: "Trigger Bone Spire on hitting Pinned enemies", "Consuming their Pin" (GemEffects SupportText);</item>
/// <item>Mórrigan's Insight: "trigger Nature's Exchange when Consuming Freeze".</item>
/// </list>
/// Greatwolf's Bane arms the next attack: InstanceSessionPoe2.SupportCharges.cs.
/// <para>Inferred, because no file names them: the life Blood Nova consumes is the player's; Blood Nova and Bone Spire strike the
/// enemy they come from too; the corpses of a landing are those that lie there when the player lands, before its slam strikes.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Eonyr's Thunder ----

    /// <summary>The share of the corpse's maximum life Voltaic Fulmination deals, %. No stat of its record carries it; the 1.0.0 patch
    /// notes name it ("15% of the Corpse's Maximum Life", no longer by the gem's level).</summary>
    public const int VoltaicFulminationPercent = 15;

    private const string VoltaicFulminationEffect = "TriggeredLightningDetonateDeadPlayer";

    // The skill that electrocuted each monster, where its deaths explode; a new electrocution takes the entry away (Electrocute).
    private readonly Dictionary<int, uint> _voltaicDeath = [];

    private void VoltaicDeathOnDeath(int i, double now)
    {
        if (!_voltaicDeath.Remove(i, out uint skill) || now >= _electrocutedUntil.GetValueOrDefault(i)) return;
        var at = MonsterCell(i, now);
        int damage = (int)((long)SpellMaximumLife(i) * VoltaicFulminationPercent / 100);
        if (_gemTable.Triggered(VoltaicFulminationEffect) is not { } gem || Ready(skill, gem, at, now, stored: (Poe2DamageType.Lightning, damage)) is not { } blast) return;
        Schedule(now, _ => ShowTriggered(skill, gem, at));
        Schedule(now + blast.Stat("explosion_delay_ms") / 1000.0, t => TriggeredArea(blast, at, t));
    }

    // ---- Xibaqua's Rending ----

    private void FieryReclamation(AttackUse use, double lands, (int X, int Y)? leapt)
    {
        if (use.Modifiers.Stat("support_vaal_lineage_trigger_detonate_on_landing") == 0) return;
        ScheduleAction(lands, now =>
        {
            var land = leapt ?? Walk.Cell(now);     // a clip that moves him: where he then is
            if (_gemTable.Triggered("TriggeredXibaquasRendingPlayer") is not { } gem || Ready(use.SkillId, gem, land, now) is not { } first) return;
            double reach = AreaCells(first.Stat("active_skill_base_secondary_area_of_effect_radius"), first.Modifiers.RadiusMultiplier);
            var corpses = AllCorpses(now).Where(c => Distance(c.Cell, land) <= reach).OrderBy(c => Distance(c.Cell, land))
                .Take(first.Stat("detonate_on_landing_maximum_number_of_corpses_to_detonate")).ToList();
            if (corpses.Count == 0) return;
            _stormMessages.AddRange(ShowTriggered(use.SkillId, gem, land));
            double bursts = now + first.Stat("explosion_delay_ms") / 1000.0;
            foreach (var c in corpses)
            {
                _stormMessages.AddRange(ConsumeCorpse(c, use.SkillId, bursts + BurstCorpseSeconds));
                int fire = (int)((long)c.Life * first.Stat("corpse_explosion_monster_life_permillage_fire") / 1000);
                if (Ready(use.SkillId, gem, c.Cell, now, stored: (Poe2DamageType.Fire, fire)) is { } burst) Schedule(bursts, t => TriggeredArea(burst, c.Cell, t));
            }
        });
    }

    // ---- after a hit ----

    private IEnumerable<byte[]> LineageAfterHit(uint skillId, SkillModifiers m, int i, BeforeHit was, (int X, int Y) at, double now)
    {
        if (m.Stat("support_trigger_blood_nova_on_attack_hit") != 0) foreach (var msg in TriggerBloodNova(skillId, at, now)) yield return msg;
        if (was.Pinned && m.Stat("support_bone_spire_trigger_on_hit") != 0
            && Ready(skillId, _gemTable.Triggered("TriggeredBoneSpirePlayer"), at, now) is { } spire)
        {
            foreach (var msg in ConsumePin(i)) yield return msg;
            foreach (var msg in ShowTriggered(skillId, spire.Gem, at)) yield return msg;
            foreach (var msg in TriggeredArea(spire, at, now)) yield return msg;
        }
        foreach (var msg in OpenRift(skillId, m, at, now)) yield return msg;      // Electromagnetism (InstanceSessionPoe2.ShockingRift.cs)
        foreach (var msg in BloodAfterHit(m, i, was, now)) yield return msg;
        if (was.Ignited) foreach (var msg in SoleraisSpite(skillId, m, i, at, now)) yield return msg;
        if (was.Frozen && m.Stat("consume_enemy_freeze_to_trigger_morrigan_ward") != 0) foreach (var msg in NaturesExchange(skillId, at, now)) yield return msg;
    }

    // "Consumes 25% of current Life to deal that much base Physical Attack damage" and leaves its Blood Ground.
    private IEnumerable<byte[]> TriggerBloodNova(uint skillId, (int X, int Y) at, double now)
    {
        if (_gemTable.Triggered("TriggeredBloodNovaPlayer") is not { } gem || gem.Effect.Sets?[0].Stats.GetValueOrDefault("support_blood_nova_%_of_current_life_consumed") is not (> 0 and var percent)) return [];
        int spent = Math.Min(_playerLife - 1, (int)((long)_playerLife * percent / 100));
        if (spent <= 0 || Ready(skillId, gem, at, now, stored: (Poe2DamageType.Physical, spent)) is not { Use: { } use } nova || !Take(nova, now)) return [];
        _playerLife -= spent;
        List<byte[]> sent = [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife), .. ShowTriggered(skillId, gem, at), .. TriggeredArea(nova, at, now)];
        double perSecond = (use.Combat?.Sets?.FirstOrDefault(s => s.Set == 1)?.Dot.GetValueOrDefault("physical") ?? 0) / 60.0
            * SkillDotFactor(AttackOffence(skillId, now), Poe2DamageType.Physical, spell: false, projectile: false, area: true);
        sent.AddRange(AddGround(new("Blood", use.Value(1, "ground_blood_art_variation"), at,
            AreaCells(use.Value(1, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier),
            use.Value(1, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers), Hostile: false,
            Dot: [(Poe2DamageType.Physical, perSecond)], Key: $"blood nova:{skillId}") { Grows = GroundGrowth(use.Modifiers, 0, 0) }, now));
        return sent;
    }

    private const string ExchangeThorns = "morrigan_ward_cold_thorns";
    private double _exchangeUntil = double.NegativeInfinity;

    // "Grants {0} Guard", "Grants {0} to {1} Cold Thorns damage", for its buff duration.
    private IEnumerable<byte[]> NaturesExchange(uint skillId, (int X, int Y) at, double now)
    {
        if (_gemTable.Triggered("TriggeredMorrigansInsightPlayer") is not { } gem || TriggeredSpell(skillId, gem, at, now) is not { } spell
            || spell.Cast.Combat?.Sets is not [var set, ..] || !TakeBlast(skillId, gem.Effect.Id, spell.Cast.Combat, now)) return [];
        double seconds = spell.Def.First.Stat("base_skill_effect_duration", spell.Def.First.DurationMs) / 1000.0 * ModifiersOf(spell.Cast).DurationMultiplier;
        var (least, most) = set.Damage.GetValueOrDefault("cold");
        double until = _exchangeUntil = now + seconds;
        Schedule(until, t => t >= _exchangeUntil - 1e-6 ? GiveSpiritStats(ExchangeThorns, t) : []);
        return [.. ShowTriggered(skillId, gem, Walk.Cell(now)), .. GainGuard(set.Stats.GetValueOrDefault("morrigan_ward_gain_X_guard"), seconds, now),
            .. ApplyBuff(PlayerId, ExchangeThorns, seconds, now, skillId),
            .. GiveSpiritStats(ExchangeThorns, now, ("thorns_minimum_base_cold_damage", 0x4d2au, least), ("thorns_maximum_base_cold_damage", 0x4d2bu, most))];
    }
}
