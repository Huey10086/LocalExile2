using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Thrashing Vines (AwakenedForest, client table 0x1438ce0a8): the cast leaves a growth area (the tertiary radius, 0x141747504) at the aim for its
/// duration, in which a vine grows at once and then every awakened_forest_spawn_vines_per_X%_cast_time of the action's time (0x1417473d2). The client
/// makes none of them itself (its slot 0x918 does nothing): the server sends each as a detached action of the same class with its two ends
/// (0x141747ae0). A vine slams at the contact of its clip and strikes all within the secondary radius of the line it lies along, which is the main
/// radius long (0x141dc88cf). It counts as a hit on its own: nothing keeps a second vine off the same enemy.
/// </summary>
/// <remarks>Inferred: the place is even over the area, and a vine turns to the nearest enemy it reaches that no other vine turned to within
/// thrashing_vines_base_retarget_frequency_ms ("Vines grow facing nearby targets, no more than once per 0.5 seconds for each target"), else any way.
/// A vine that becomes overgrown while it stands falls where it would have, wider and harder.</remarks>
public sealed partial class InstanceSessionPoe2
{
    public const string ThrashingVinesEffect = "ThrashingVinesPlayer";

    /// <summary>When a vine slams: `contact` of druid_vines/vine_attacker_01 to _05.ao, the same in each.</summary>
    public const double VineContact = 0.96329665184021;

    internal sealed class Forest(uint skill, (int X, int Y) centre)
    {
        public uint Skill => skill;
        public (int X, int Y) Centre => centre;
        public Dictionary<int, double> Faced { get; } = [];
        public bool Ended;
    }

    internal readonly List<Forest> _forests = [];

    // A vine that has not slammed yet and is not overgrown.
    private sealed class StandingVine(uint skill, (int X, int Y) root)
    {
        public uint Skill => skill;
        public (int X, int Y) Root => root;
        public bool Overgrown;
    }

    private readonly List<StandingVine> _standingVines = [];

    /// <summary>The centres of the player's vine growth areas, oldest first (tests).</summary>
    public IReadOnlyList<(int X, int Y)> VineGrowths { get { lock (_lock) return [.. _forests.Select(f => f.Centre)]; } }

    private IEnumerable<byte[]> GrowForest(SpellCast c, SpellPayload main, (int X, int Y) at, double now)
    {
        var p = c.Def.First;
        var forest = new Forest(c.SkillId, at);
        int limit = Math.Max(1, p.Stat("base_number_of_awakened_forests_allowed", 1) + ModifiersOf(c.Cast).LimitAdded);
        _forests.Add(forest);
        while (_forests.Count(f => f.Skill == c.SkillId) > limit) EndForest(_forests.First(f => f.Skill == c.SkillId));
        double until = now + p.DurationMs / 1000.0;
        // 100 / X in whole numbers, then the action's time over it (0x1417473e5).
        int each = p.Stat("awakened_forest_spawn_vines_per_X%_cast_time") is > 0 and var share ? 100 / share : 0;
        ScheduleAction(until, _ => EndForest(forest));
        if (each <= 0) return [];
        double interval = c.Cast.Seconds / each;
        for (int n = 1; now + n * interval < until; n++)
            Schedule(now + n * interval, t => forest.Ended ? [] : GrowVine(c, main, forest, t));
        return GrowVine(c, main, forest, now);
    }

    private void EndForest(Forest forest)
    {
        forest.Ended = true;
        _forests.Remove(forest);
    }

    private IEnumerable<byte[]> GrowVine(SpellCast c, SpellPayload main, Forest forest, double now)
    {
        var p = c.Def.First;
        double growth = SkillModifiers.Radius(p.Stat("active_skill_base_tertiary_area_of_effect_radius"), c.Area) * CellsPerRadiusUnit;
        double far = growth * Math.Sqrt(_random.NextDouble()), round = 2 * Math.PI * _random.NextDouble();
        (int X, int Y) from = (forest.Centre.X + (int)Math.Round(far * Math.Cos(round)), forest.Centre.Y + (int)Math.Round(far * Math.Sin(round)));
        SpellCast Overgrown(SpellCast vine) => vine with
        {
            More = vine.More * (1 + p.Stat("plant_skill_damage_+%_final_when_wet") / 100.0),
            Area = vine.Area * Math.Sqrt(1 + p.Stat("awakened_forest_area_of_effect_+%_final_when_wet") / 100.0),
        };
        bool overgrown = c.Overgrown || Overgrows(from, now);
        if (overgrown) c = Overgrown(c);
        var grown = overgrown ? PlantOvergrew(c.SkillId, from, now).ToList() : [];
        double Cells(int units) => SkillModifiers.Radius(units, c.Area) * CellsPerRadiusUnit;
        double length = Cells(main.Radius), half = Cells(p.SecondaryRadius);
        double pause = p.Stat("thrashing_vines_base_retarget_frequency_ms") / 1000.0, way = 2 * Math.PI * _random.NextDouble();
        int? facing = Enumerable.Range(0, _monsters.Count)
            .Where(i => MonsterAlive(i) && InArea(i, from, length, now) && !(forest.Faced.TryGetValue(i, out double faced) && now - faced < pause))
            .OrderBy(i => Distance(MonsterCell(i, now), from)).Select(i => (int?)i).FirstOrDefault();
        if (facing is int seen)
        {
            forest.Faced[seen] = now;
            var cell = MonsterCell(seen, now);
            if (cell != from) way = Math.Atan2(cell.Y - from.Y, cell.X - from.X);
        }
        (int X, int Y) end = (from.X + (int)Math.Round(length * Math.Cos(way)), from.Y + (int)Math.Round(length * Math.Sin(way)));
        var standing = overgrown ? null : new StandingVine(c.SkillId, from);
        if (standing is not null) _standingVines.Add(standing);
        Schedule(now + VineContact, t =>
        {
            if (standing is not null) _standingVines.Remove(standing);
            if (standing is { Overgrown: true })
            {
                c = Overgrown(c);
                half = Cells(p.SecondaryRadius);
            }
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && MonsterCell(i, t) is var cell && SpellSegmentDistance(cell, from, end) <= half + MonsterBody(i).TargetingSize)
                    sent.AddRange(SpellHit(c, main, i, from, t));
            return sent;
        });
        if (c.Cast.Effect is not { } effect) return grown;
        return [.. grown, InstanceSkillsPoe2.DetachedAction(PlayerId, (ushort)effect.Action, c.SkillId, NextActionSequence(PlayerId), InstanceSkillsPoe2.FirstDetachedClone,
            VineData(from, end))];
    }

    /// <summary>What the client reads of a vine (0x141747ae0): four little-endian i32, the cell it grows from and the cell it falls towards.</summary>
    internal static byte[] VineData((int X, int Y) from, (int X, int Y) end)
    {
        var data = new byte[16];
        int at = 0;
        foreach (int v in new[] { from.X, from.Y, end.X, end.Y }) BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4 * at++), v);
        return data;
    }
}
