using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The ordinary monsters the rooms place by plain named points (Poe2RoomMonsters), after the packs and the bosses.
// Game_POE2_ROOM_MONSTERS=0 leaves them out; of those that wait asleep Game_POE2_ROOM_SLEEPERS says which come.
partial class Program
{
    static readonly Lazy<Poe2RoomMonsters> Poe2RoomMonsterTable = new(() => Poe2RoomMonsters.Load());

    /// <summary>The area's monsters with those of its rooms' points added. They are of normal rarity: what the real server
    /// rolls for them is not in the client's data (ours).</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2WithRoomMonsters(string remote, string area, IReadOnlyList<Poe2Monster> monsters,
        IEnumerable<Poe2Bosses.RoomPoint> points, byte level, Poe2RoomMonsters.Sleeping sleepers, Poe2RoomMonsters? table = null,
        IReadOnlyDictionary<string, Poe2Monsters.Variety>? varieties = null)
    {
        table ??= Poe2RoomMonsterTable.Value;
        varieties ??= Poe2Varieties.Value;
        var (placed, dropped) = table.In(points, monsters.Select(m => (m.VarietyId, m.Object.GridX, m.Object.GridY)),
            variety => Poe2BossTable.Value.Find(variety) is not null, sleepers);
        var lost = dropped.Concat(placed.Where(o => !varieties.ContainsKey(o.Type))
            .Select(o => new Poe2RoomMonsters.Dropped(o.Type, "in no monster-varieties file (monster_varieties.py)")));
        foreach (var g in lost.GroupBy(d => d))
            Console.WriteLine($"[gateway] {remote} {area}: room point {g.Key.Variety} x{g.Count()} left out: {g.Key.Reason}");
        var notes = new List<string>();
        var made = Poe2Monsters.InArea(placed, varieties, level, Poe2MonsterLevels.Value, notes);
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: room point {note}");
        if (made.Count == 0) return monsters;
        made = [.. Poe2SkilledMonsters(remote, area, made).Select(m => table.Find(m.VarietyId)?.Wait is { } wait ? m with { Emerge = wait } : m)
            .Select(m => table.Find(m.VarietyId)?.Dead == true ? m with { Object = m.Object with { Dead = true } } : m)];
        Console.WriteLine($"[gateway] {remote} {area}: {made.Count} monsters at the rooms' points beside {monsters.Count} others, " +
                          $"{made.Count(m => m.Emerge is { Emerges: true })} of them asleep");
        return [.. monsters, .. made];
    }

    /// <summary>The burning pigs of a level's spawners, kept back (<see cref="Poe2RoomSpawners.Pigs"/>).</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2WithPigs(string remote, string area, IReadOnlyList<Poe2Monster> monsters, IEnumerable<Poe2Areas.PlacedObject> objects, byte level)
    {
        var pigs = Poe2RoomSpawners.Pigs(objects);
        if (pigs.Count == 0) return monsters;
        var notes = new List<string>();
        var made = Poe2SkilledMonsters(remote, area, Poe2Monsters.InArea(pigs, Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes))
            .Select(m => m with { Dormant = true, ComesAt = (Poe2RoomSpawners.PigComesAt, Poe2RoomSpawners.PigActsAfter),
                ComesWith = Poe2MonsterSkills.Enabled ? Poe2MonsterSkillTable.Value.WalksInWith(m.VarietyId) : null }).ToList();
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: spawner {note}");
        Console.WriteLine($"[gateway] {remote} {area}: {made.Count} burning pigs kept back at {pigs.Count} spawners");
        return [.. monsters, .. made];
    }

    /// <summary>The area's monsters with those of its rooms' spawners (<see cref="Poe2RoomSpawners"/>).</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2WithSpawned(string remote, string area, IReadOnlyList<Poe2Monster> monsters,
        IEnumerable<Poe2Areas.PlacedObject> objects, byte level)
    {
        var spawned = Poe2RoomSpawners.In(objects);
        if (spawned.Count == 0) return monsters;
        var notes = new List<string>();
        var made = Poe2RoomSpawners.Waiting(spawned, Poe2SkilledMonsters(remote, area,
            Poe2Monsters.InArea([.. spawned.Select(s => s.Monster)], Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes)));
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: spawner {note}");
        Console.WriteLine($"[gateway] {remote} {area}: {made.Count} monsters wait at {spawned.Count} spawners of its rooms");
        return [.. monsters, .. made];
    }
}
