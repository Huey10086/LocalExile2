using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ravenous Swarm (build 27491293): "While active and enemies are present, swarms of insects emerge from your body to pursue nearby enemies."
/// <list type="bullet">
/// <item>From the gem's texts and stats: "Spawn a new Swarm once every 0.5 seconds" (<c>base_cooldown_modifiable_repeat_interval_ms</c>,
/// faster by the cooldown recovery rate), "Limit 3 active Swarms", 5 at gem level 20 (<c>ravenous_swarm_maximum_swarm_count</c>), more by a support (SwarmLimit), "Swarms Attack
/// enemies within 4 metre radius of you" (40 units).</item>
/// <item>Its MinionType is invulnerable, the monster is not targetable. Its attack (RavenousSwarmAttack) always poisons and breaks
/// armour by the gem's level, 1 to 127 at level 20 (<c>global_poison_on_hit</c>, <c>apply_X_armour_break_on_hit</c>).</item>
/// <item>Ours, because no table has it: a swarm has no end of its own (no text names a duration) and goes with the skill; it comes up beside
/// the player and moves as the other minions do. The object's .ot says "the location is entirely set by gameplay code".</item>
/// <item>Inferred: its monster level is that of the other minion gems at this gem level; the gem names none.</item>
/// <item>Not built: the attack is an area's (<c>is_area_damage</c>), but no radius for it was found; it hits its target alone.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string SwarmEffect = "RavenousSwarmPlayer";

    /// <summary>On since the real client took the swarms through the lab's scenes of 2026-12-26 and 27 without harm; <c>Game_POE2_RAVENOUS_SWARM=0</c>
    /// turns them off: the skill then does nothing and its record names no Spirit cost.</summary>
    public static bool RavenousSwarmDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RAVENOUS_SWARM") != "0";
    public bool RavenousSwarm { get; set; } = RavenousSwarmDefault;

    private double _nextSwarm = double.NegativeInfinity;

    private IEnumerable<byte[]> SwarmTick(double now)
    {
        bool on = PersistentOn(SwarmEffect);
        if (!on && !_minions.Any(m => m.SwarmReach > 0) || on && now < _nextSwarm) yield break;
        var active = on ? _activePersistent.Values.FirstOrDefault(a => SkillKind(a.SkillId)?.Gem.Effect.Id == SwarmEffect) : null;
        var kind = active is null ? null : SkillKind(active.SkillId);
        var type = kind is { Info.Variety: { } variety } k ? SkillMinionType(variety, k.Combat) : null;
        // Those of a skill that is off, in another slot or of another level now.
        foreach (var gone in _minions.Where(m => m.SwarmReach > 0 && (type is null || m.SkillId != active!.SkillId || m.Monster.Level != type.Level)).ToList())
        {
            _minions.Remove(gone);
            Undeploy(d => d.ObjectId == gone.Id);
            yield return RemoveWorldObject(gone.Id);
        }
        if (type is null || kind is not { } skill || _playerLife <= 0) yield break;
        var player = Walk.Cell(now);
        double reach = AreaCells(skill.Combat.Stat("active_skill_base_area_of_effect_radius", 40), GemModifiers(active!.SkillId).RadiusMultiplier) + AreaSlack;
        foreach (var m in _minions.Where(m => m.SwarmReach > 0)) m.SwarmReach = reach;
        _nextSwarm = now + (skill.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("base_cooldown_modifiable_repeat_interval_ms", 500) ?? 500) / 1000.0
            / Math.Max(0.01, 1 + PlayerCooldownRecovery() / 100.0);
        int limit = SwarmLimit(skill.Combat.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault("ravenous_swarm_maximum_swarm_count") ?? 0, GemModifiers(active.SkillId));
        if (_minions.Count(m => m.SwarmReach > 0) >= limit || !Enumerable.Range(0, _monsters.Count).Any(i => MonsterTargetable(i, now) && InArea(i, player, reach, now))) yield break;
        int breaks = _gemTable.Triggered("RavenousSwarmAttack")?.At(skill.Level)?.Combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault("apply_X_armour_break_on_hit") ?? 0;
        foreach (var msg in SpawnMinion(type, BesidePlayer(now, type.Variety), double.PositiveInfinity, active.SkillId, limit, now,
                     m => (m.Untargetable, m.SwarmReach, m.SwarmBreak) = (true, reach, breaks), ownTypes: true)) yield return msg;
    }

    // virtual_ravenous_swarm_maximum_swarm_count (1.0.1: 0x14280fa90): with virtual_total_limit_+ and the temporary minions' limit, twice with
    // skill_has_double_limit; the archon's share is a factor of its own.
    private int SwarmLimit(int own, SkillModifiers m) => own == 0 ? 0 : (int)((own + m.LimitAdded + PassiveStat("temporary_minion_limit_+"))
        * (m.Stat("skill_has_double_limit") != 0 ? 2 : 1) * (1 + PassiveStat("temporary_minion_limit_+%_final_from_archon_of_undeath") / 100.0));

    /// <summary>Whether the client is told to draw the swarms (env <c>Game_POE2_SWARM_CLOUDS</c>; on since the
    /// real client showed them on 2026-12-27, "0" turns it off). Without it only a small cloud on the target shows (seen as well): the swarm's own model is empty, the insects belong to the manager
    /// (<see cref="InstanceTasksPoe2.Swarms"/>).</summary>
    public bool SwarmClouds { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SWARM_CLOUDS") != "0";

    private const double SwarmShownApart = 0.2;   // ours: the client must have looked up one before the next comes

    private readonly Dictionary<uint, bool> _shownSwarms = [];   // the client's list, and whether the swarm has a target there
    private uint? _shownSwarmSkill;
    private double _swarmShownAt = double.NegativeInfinity;

    // Inferred: that the clip of the attack is for a swarm with a target, the idle one for one without.
    private IEnumerable<byte[]> ShowSwarms(double now)
    {
        if (!SwarmClouds) yield break;
        foreach (uint gone in _shownSwarms.Keys.Where(id => FindMinion(id) is null).ToList()) _shownSwarms.Remove(gone);   // the client's go with their objects
        foreach (var m in _minions.Where(m => m.SwarmReach > 0))
        {
            bool attacks = m.Target >= 0;
            if (_shownSwarms.TryGetValue(m.Id, out bool attacked))
            {
                if (attacks == attacked) continue;
                yield return InstanceTasksPoe2.SwarmClip(PlayerId, m.Id, _shownSwarms[m.Id] = attacks);
                continue;
            }
            if (now < _swarmShownAt + SwarmShownApart) continue;
            _swarmShownAt = now;
            if (_shownSwarmSkill is null) yield return InstanceTasksPoe2.AddSwarms(PlayerId, m.SkillId);
            else if (_shownSwarmSkill != m.SkillId) yield return InstanceTasksPoe2.SetSwarmSkill(PlayerId, m.SkillId);
            _shownSwarmSkill = m.SkillId;
            _shownSwarms[m.Id] = attacks;
            yield return InstanceTasksPoe2.AddSwarm(PlayerId, m.Id);
            yield return InstanceTasksPoe2.SwarmSpeed(PlayerId, m.Id, Math.Max(1, m.Monster.Variety?.MovementSpeed ?? 30));
            if (attacks) yield return InstanceTasksPoe2.SwarmClip(PlayerId, m.Id, true);
        }
    }
}
