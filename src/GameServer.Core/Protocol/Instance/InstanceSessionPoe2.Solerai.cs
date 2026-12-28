using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Spirits of Solerai (1.0): "Fire Spells you or your Meta Minions use will also manifest a Spirit of Solerai for a short time.
/// These invulnerable Spirits seek out enemies and cast your Spiritfire Spell." One spirit for an action
/// (skill_raging_spirits_max_per_action 1), 12 s, six to nine at a time; the oldest goes for a new one. A spirit goes as near as
/// its variety's attack distance and casts <c>SpiritsOfSoleraiSpell</c>, the player's own spell at the gem's level (so with the
/// player's increases and the gem's supports), at the monster: fire damage in 18 units around it, a cast a second.
/// Inferred: that it is manifested when the spell leaves, beside the player; a triggered spell, which is not used, brings none.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SoleraiEffect = "SpiritsOfSoleraiPlayer", SoleraiSpell = "SpiritsOfSoleraiSpell";

    private IEnumerable<byte[]> ManifestSolerai(SpellCast c, double now)
    {
        if (!PersistentOn(SoleraiEffect) || !IsFireSpell(c) || c.Cast.Caster is null && _socketedSkills.ContainsKey(c.SkillId)
            || SocketedSkill(SoleraiEffect) is not uint skill || SkillKind(skill) is not { } kind || _gemTable.Triggered(SoleraiSpell) is null
            || SkillMinionType(Poe2SkillKinds.SpiritOfSolerai, kind.Combat) is not { } type || kind.Combat.Stat("skill_raging_spirits_max_per_action", 0) < 1) return [];
        return SpawnMinion(type, BesidePlayer(now, type.Variety), kind.Combat.DurationMs / 1000.0 is > 0 and var s ? s : kind.Combat.Stat("base_skill_effect_duration", 12000) / 1000.0, skill,
            kind.Combat.Stat("base_number_of_spirits_of_solerai_allowed", 6), now,
            m => (m.Untargetable, m.Spiritfire, m.Elements, m.FreeAt) = (true, true, Poe2SkillKinds.Element.Fire, now));
    }

    // The spirit's spell at a monster.
    private IEnumerable<byte[]> Spiritfire(Minion spirit, int monster, (int X, int Y) from, double now)
    {
        if (GemOf(spirit.SkillId) is not { } gem || SecondEffect(spirit.SkillId, SoleraiSpell) is not { } spell) return [];
        var supports = SupportsOf(gem.Slot);
        if (InstanceGemsPoe2.Skill(spell, gem.Level, gem.Slot, InstanceGemsPoe2.HandOf(_player.Skills), supports, playerStats: SkillPlayerStats(),
                playerRecoveryPercent: PlayerCooldownRecovery()) is not { } record) return [];
        var at = MonsterCell(monster, now);
        var cast = new SkillCastPoe2(record.Id, SoleraiSpell, record, spell, gem.Level, spell.Effect,
            InstanceGemsPoe2.SupportedCombat(spell, gem.Level, supports, SkillPlayerStats()), supports, null, 0, MonsterId(monster), monster,
            from, (at.X - from.X, at.Y - from.Y), now, now, 0) { Sequence = NextActionSequence(spirit.Id) };
        if (OffenceDamage(cast, now) is { } typed) cast = cast with { TypedDamage = typed };
        if (supports.Count > 0) ApplySupportModifiers(ref cast);
        if (SpellDefOf(cast) is not { Main: { } main } def) return [];
        var (more, area) = SpellSupports(cast);
        var c = new SpellCast(cast, def, more, area);
        return SpellHitArea(c, main, at, SpellRadius(main.Radius, c), now);
    }
}
