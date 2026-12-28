namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Jagged Edge (ActiveSkills jagged_edge, build 27491293): "While active, extracting Impales coats your Melee Weapons in shards. Each
/// shard grants base Physical damage to your Melee Hits." One for each Impale taken off, each for 8 s of its own (the buff jagged_edge
/// has MergeMode 1), 2 (gem level 1) to 21 (20) at most. The buff's stats are melee_attack_minimum/maximum_added_physical_damage,
/// which the client's attack damage reads (0x142673a60, 0x142674a50).
/// Inferred: at the most the oldest gives way.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string JaggedEdgeEffect = "JaggedEdgePlayer", ShardBuff = "jagged_edge";
    internal const string MeleeAddedMinimum = "melee_attack_minimum_added_physical_damage", MeleeAddedMaximum = "melee_attack_maximum_added_physical_damage";

    private readonly List<double> _shards = [];   // when each ends

    /// <summary>The shards of Jagged Edge the player has.</summary>
    public int Shards(double now) { lock (_lock) return _shards.Count(until => now < until); }

    private IEnumerable<byte[]> GainShard(double now)
    {
        if (StatsWhileOn(JaggedEdgeEffect) is not { } stats || SocketedSkill(JaggedEdgeEffect) is not uint skill) return [];
        int most = stats.GetValueOrDefault("skill_buff_grants_maximum_jagged_edges_+");
        if (most <= 0) return [];
        double seconds = stats.GetValueOrDefault("skill_buff_grants_jagged_edge_base_buff_duration_ms") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        _shards.RemoveAll(until => now >= until);
        while (_shards.Count >= most) _shards.RemoveAt(0);
        _shards.Add(now + seconds);
        return ShowShards(stats, skill, now);
    }

    private List<byte[]> ShowShards(Dictionary<string, int>? stats, uint skill, double now)
    {
        (string, uint, int)[] given = stats is null || _shards.Count == 0 ? [] :
        [
            (MeleeAddedMinimum, Poe2Build.Stat(0x70a1), _shards.Count * stats.GetValueOrDefault("skill_buff_grants_jagged_edge_melee_attack_minimum_added_physical_damage")),
            (MeleeAddedMaximum, Poe2Build.Stat(0x70a4), _shards.Count * stats.GetValueOrDefault("skill_buff_grants_jagged_edge_melee_attack_maximum_added_physical_damage")),
        ];
        return [.. given.Length > 0 ? ApplyBuff(PlayerId, ShardBuff, _shards[^1] - now, now, skill, stacks: _shards.Count) : RemoveBuff(PlayerId, ShardBuff),
            .. GiveSpiritStats(JaggedEdgeEffect, now, given)];
    }

    private IEnumerable<byte[]> JaggedEdgeTick(double now)
    {
        if (_shards.Count == 0) return [];
        var stats = _playerLife > 0 ? StatsWhileOn(JaggedEdgeEffect) : null;
        if (stats is null) _shards.Clear();
        else if (_shards.RemoveAll(until => now >= until) == 0) return [];
        return ShowShards(stats, SocketedSkill(JaggedEdgeEffect) ?? 0, now);
    }
}
