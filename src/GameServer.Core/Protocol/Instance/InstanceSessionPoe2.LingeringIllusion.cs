using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Lingering Illusion (ActiveSkills lingering_illusion, build 27491293): "creates a short-lived illusory copy of yourself whenever you
/// dodge roll. The copy can be damaged by enemies, and copies that are destroyed by an enemy will drop a Remnant that grants you a
/// Power Charge on pickup." Its second effect has the numbers: 3 s, 1 % of the player's maximum life, a remnant of 5 s, and
/// a chance for another one (0 % at gem level 1, 76 % at 20).
/// Inferred: it stands where the roll began, does nothing, is an ally but no minion, and takes no increase of the minions' life. It is
/// shown as a copy of the player, as the mirage is.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string LingeringIllusionEffect = "LingeringIllusionPlayer", IllusionSpawnEffect = "LingeringIllusionSpawnPlayer";

    /// <summary>The illusions that stand: their object and their life.</summary>
    public IReadOnlyList<(uint Id, int Life)> Illusions { get { lock (_lock) return [.. _minions.Where(m => m.Illusion is not null).Select(m => (m.Id, m.Life))]; } }

    private IEnumerable<byte[]> LeaveIllusion((int X, int Y) cell, double now)
    {
        if (!PersistentOn(LingeringIllusionEffect) || SocketedSkill(LingeringIllusionEffect) is not uint skill || GemOf(skill) is not { } gem
            || SecondEffect(skill, IllusionSpawnEffect) is not { } spawn) return [];
        var stats = SkillCooldownPoe2.SkillStats(spawn, gem.Level);
        var modifiers = SupportsPoe2.Modifiers(spawn, SupportsOf(gem.Slot), SkillPlayerStats());
        uint life = (uint)Math.Max(1, _maximumLife * stats.GetValueOrDefault("lingering_illusion_clone_base_maximum_life_%_of_owner_maximum_life") / 100);
        var illusion = new Minion
        {
            Id = _nextItemId++, Monster = new(IllusionSpawnEffect, 0, 1, new MonsterObjectPoe2(cell.X, cell.Y, life, MonsterObjectPoe2.BaseComponents)),
            Walk = new MonsterWalk(cell.X, cell.Y, 1), Life = (int)life, SummonedAt = now, FreeAt = double.PositiveInfinity,
            Expires = now + stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier,
            Illusion = at => LeaveRemnant(cell, stats.GetValueOrDefault("base_remnant_duration_ms") / 1000.0 * modifiers.DurationMultiplier, skill, at,
                then => GainChargesNow(ChargeTypePoe2.Power, 1, then), chance: stats.GetValueOrDefault("chance_%_to_create_additional_remnant"),
                look: RemnantLookPoe2.Of(ChargeTypePoe2.Power)),
        };
        _minions.Add(illusion);
        var actor = _player with { Name = "Illusion", GridX = cell.X, GridY = cell.Y, Skills = [], QuestFlags = null, LeagueQuestFlags = null, Life = life };
        return [InstanceProtocolPoe2.CreateObject(illusion.Id, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob()), WeaponRecordsOf(illusion.Id),
            .. ShowIllusion(skill, spawn, illusion.Id)];
    }
}
