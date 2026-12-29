using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

// The PoE2 boss framework's placement (PORTING-POE2.md, wave 75), only with Game_POE2_BOSSES=1: each boss WorldAreas names
// for the area (data/poe2/bosses.json) stands where its boss room's points say (Poe2Bosses.SpotsOf: "mapboss", "mapbossN", the end of
// the boss's path; a capture takes them from its generation at the same seed), else at the boss room's minimap icon; it gets every skill of
// its data in its Actor list, and its script's adds and second stage are placed dormant. A boss killed in an instance is
// not placed again in it while the Gateway runs.
partial class Program
{
    static readonly Lazy<Poe2Bosses> Poe2BossTable = new(() =>
    {
        var table = Poe2Bosses.Load();
        if (Poe2Bosses.Enabled && table.Count == 0)
            Console.WriteLine($"[gateway] no {Poe2Bosses.DefaultPath} (scripts/re/poe2/bosses.py): no bosses");
        return table;
    });

    /// <summary>The flags only a boss's death sets, null when no bosses fight (Poe2LaterQuests.Granted).</summary>
    static IReadOnlySet<string>? Poe2BossKillFlags => Poe2Bosses.Enabled ? Poe2AllBossKillFlags.Value : null;
    static readonly Lazy<IReadOnlySet<string>> Poe2AllBossKillFlags = new(() => Poe2LaterQuests.KillFlagsOf(Poe2BossTable.Value.All));

    // The bosses killed per area instance (Poe2InstanceKey) while the Gateway runs.
    static readonly Poe2BossKills Poe2KilledBosses = new();

    /// <summary>The room point any boss of the area may stand at (Poe2Bosses.SpotsOf).</summary>
    const string MapBossPoint = "mapboss";

    static void Poe2BossDied(string remote, string key, string boss)
    {
        Poe2KilledBosses.Add(key, boss);
        Console.WriteLine($"[gateway] {remote} boss {boss.Split('/')[^1]} killed ({key})");
    }

    // A waystone map's boss anchor may sit on a blocked edge. Place the boss on a directly adjacent open cell
    // only in that case. Never move an already walkable target or change the grid. Activation checks the final
    // positions against the entrance, so an isolated boss or a fully blocked marker still refuses the run.
    internal static (int X, int Y, float Angle) Poe2BossSpot(Poe2RoomPoint point, ServerLevelsPoe2.AreaData? map)
    {
        var (x, y) = (point.X, point.Y);
        if (map?.Walkable is { } walk && x >= 0 && y >= 0 && x < map.Width && y < map.Height && !walk(x, y))
        {
            foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                if (walk(nx, ny)) return (nx, ny, point.Angle);
        }
        return (x, y, point.Angle);
    }

    /// <summary>The area's objects with its bosses added where none of them is placed yet (<see cref="Poe2Bosses.SpotsOf"/>), without the ones killed in this instance.</summary>
    /// <param name="map">A waystone map's level: a boss point on a blocked cell moves beside it (<see cref="Poe2BossSpot"/>).</param>
    static IReadOnlyList<Poe2Areas.PlacedObject> Poe2BossObjects(string remote, string area, string key,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, ServerLevelsPoe2.AreaData layout, ServerLevelsPoe2.AreaData? map = null)
    {
        if (!Poe2Bosses.Enabled) return Poe2BossTable.Value.Without(objects);
        return Poe2PlaceBosses(Poe2BossTable.Value, area, objects, layout, Poe2KilledBosses.In(key),
            line => Console.WriteLine($"[gateway] {remote} {area}: {line}"), map);
    }

    internal static IReadOnlyList<Poe2Areas.PlacedObject> Poe2PlaceBosses(Poe2Bosses table, string area, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        ServerLevelsPoe2.AreaData layout, IReadOnlySet<string> killed, Action<string>? log = null, ServerLevelsPoe2.AreaData? map = null) =>
        table.Place(area, objects, table.SpotsOf(area, layout.Bosses, objects,
            [.. layout.Points.Select(p => (Point: p, At: Poe2BossSpot(p, map)))
                .Select(p => new Poe2Bosses.RoomPoint(p.Point.Name, p.At.X, p.At.Y, p.At.Angle, p.Point.Room))]), killed, log, Poe2LaterForms(table, area));

    /// <summary>Whether one of the <paramref name="listed"/> bosses gets a place in the level, as an entry would place it, and is a
    /// variety the server can write.</summary>
    internal static bool Poe2BossStands(Poe2Bosses table, string area, IReadOnlyList<string> listed, ServerLevelsPoe2.AreaData layout,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties) =>
        Poe2Monsters.InArea(Poe2PlaceBosses(table, area, layout.Objects ?? [], layout, new HashSet<string>()), varieties, 1, [], [])
            .Any(m => listed.Contains(m.VarietyId, StringComparer.OrdinalIgnoreCase));

    /// <summary>The varieties the fights of an area's bosses go on with, each with the one before it.</summary>
    static IReadOnlyDictionary<string, string> Poe2LaterForms(Poe2Bosses table, string area)
    {
        var forms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var boss in table.InArea(area))
            if (InstanceSessionPoe2.BossScripts.Find(boss.Id)?.NextVariety is { } next) forms[next] = boss.Id;
        return forms;
    }

    /// <summary>What a boss's fight keeps back: its adds, and every later form of it (Tavakai has two) with the adds the
    /// forms before it do not have.</summary>
    internal static IReadOnlyList<(string Variety, int Count, bool Unique)> Poe2KeptBack(BossScriptPoe2 script, Func<string, BossScriptPoe2?> find)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        // An add that is the form the fight goes on with is that form, once and unique.
        static IEnumerable<(string Variety, int Count)> AddsOf(BossScriptPoe2 s) => s.Adds.Where(a => s.NextVariety is not { } form || !Same(a.Variety, form));
        static bool Unique(BossScriptPoe2 s, string add) => s.UniqueAdds.Any(u => Same(u, add));
        var kept = AddsOf(script).Select(a => (a.Variety, a.Count, Unique: Unique(script, a.Variety))).ToList();
        while (script.NextVariety is { } next && !kept.Any(e => Same(e.Variety, next)))
        {
            kept.Add((next, 1, true));
            script = find(next) ?? new BossScriptPoe2();
            kept.AddRange(AddsOf(script).Where(a => !kept.Any(e => Same(e.Variety, a.Variety))).Select(a => (a.Variety, a.Count, Unique(script, a.Variety))).ToList());
        }
        return kept;
    }

    static readonly Lazy<IReadOnlyDictionary<string, Poe2BossesLate.Boss>> Poe2LateBosses = new(() => Poe2BossesLate.Load());

    // A boss of a map with Game_POE2_MAP_BOSS_LIFE and Game_POE2_MAP_BOSS_DAMAGE, which are 0 by default.
    static Poe2Monster Poe2MapBoss(Poe2Monster m, string area) =>
        (Poe2BossesLate.MapBossLifePercent != 0 || Poe2BossesLate.MapBossDamagePercent != 0) && Poe2LateBosses.Value.TryGetValue(m.VarietyId, out var boss)
            ? Poe2BossesLate.Placed(m, boss, area) : m;

    /// <summary>The area's monsters at its level, one with a level of its own (<see cref="Poe2Bosses.RecordedLevel"/>) at that.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2AtTheirLevels(IReadOnlyList<Poe2Areas.PlacedObject> objects, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties,
        byte level, IReadOnlyList<Poe2Monsters.LevelStats> levels, List<string> notes) =>
        [.. objects.GroupBy(o => Poe2Bosses.RecordedLevel(o.Type, level)).OrderBy(g => g.Key != level)
            .SelectMany(g => Poe2Monsters.InArea([.. g], varieties, g.Key, levels, notes))];

    /// <summary>The monsters with the bosses' skill records (every skill of bosses.json, ids 0x102 on) and, at the end,
    /// their scripts' adds and second stages, dormant, at the boss's cell.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2BossMonsters(string remote, string area, IReadOnlyList<Poe2Monster> monsters, byte level, Random random)
    {
        if (!Poe2Bosses.Enabled || Poe2BossTable.Value.Count == 0) return monsters;
        var result = new List<Poe2Monster>(monsters.Count);
        var dormant = new List<Poe2Monster>();
        foreach (var placed in monsters)
        {
            var m = placed;
            if (Poe2BossTable.Value.Find(m.VarietyId) is not { } boss) { result.Add(m); continue; }
            // A boss its area's WorldAreas row does not name (the King in the Mists: G1_12 names none) is unique like his next
            // form below; the others got it from the area's rules. Without it he had the plain 123 life, the treant 3567.
            if (Poe2MonsterRarity.UniqueBosses && boss.Bar && (m.Rolled?.Rarity ?? m.Object.Rarity) == MonsterRarity.Normal && Poe2MonsterMods.Value is { Affixes.Count: > 0 } mods
                && boss.Areas.Any(a => string.Equals(a.Area, area, StringComparison.OrdinalIgnoreCase)) && mods.RulesFor(area)?.Bosses.Contains(boss.Id) != true)
            {
                m = Poe2MonsterRarity.With(m, Poe2MonsterRarity.Roll(mods, m.VarietyId, m.Level, MonsterRarity.Unique, random));
                Console.WriteLine($"[gateway] {remote} {area}: {boss.Name} is no boss of the area's row, unique by the boss table: life {m.Object.Life}");
            }
            m = Poe2MapBoss(m, area);
            var skills = Poe2Bosses.SkillsFor(boss, m.Level, m.Attack);
            // The Red Vale's Rust Kings wait for the last obelisk (InstanceSessionPoe2.QuestObjects.cs): one of them fights,
            // so their adds are there once.
            bool called = string.Equals(boss.Id, Poe2QuestObjects.RustKing, StringComparison.OrdinalIgnoreCase)
                || Poe2RitualAltars.Enabled && area == "G1_12" && boss.Id == Act1BossScripts.KingInTheMists;   // he comes out of the last altar's ritual
            bool again = called && boss.Id != Act1BossScripts.KingInTheMists && result.Any(r => string.Equals(r.VarietyId, boss.Id, StringComparison.OrdinalIgnoreCase));
            result.Add((skills.Count == 0 ? m : m with { Object = m.Object with { Skills = skills } }) with { Dormant = m.Dormant || called });
            if (again) continue;
            var script = InstanceSessionPoe2.BossScripts.Find(boss.Id) ?? BossScriptPoe2.FromData(boss);
            foreach (var (variety, count, unique) in Poe2KeptBack(script, InstanceSessionPoe2.BossScripts.Find))
                for (int n = 0; n < count; n++)
                {
                    var notes = new List<string>();
                    var made = Poe2Monsters.InArea([new(variety, null, null, m.Object.GridX, m.Object.GridY, 0)], Poe2Varieties.Value,
                        level, Poe2MonsterLevels.Value, notes).FirstOrDefault();
                    foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: boss add {note}");
                    if (made is null) { Console.WriteLine($"[gateway] {remote} {area}: {variety} not in {Poe2Monsters.DefaultPath}: {boss.Name} cannot summon it"); break; }
                    if (unique && Poe2MonsterMods.Value.Affixes.Count > 0)
                        made = Poe2MonsterRarity.With(made, Poe2MonsterRarity.Roll(Poe2MonsterMods.Value, made.VarietyId, made.Level, MonsterRarity.Unique, random));
                    if (unique) made = Poe2MapBoss(made, area);
                    if (Poe2BossTable.Value.Find(variety) is { } nextBoss && Poe2Bosses.SkillsFor(nextBoss, made.Level, made.Attack) is { Count: > 0 } own)
                        made = made with { Object = made.Object with { Skills = own } };
                    dormant.Add(made with { Dormant = true });
                }
        }
        if (dormant.Count > 0) Console.WriteLine($"[gateway] {remote} {area}: {dormant.Count} boss adds kept back");
        return [.. result, .. dormant];
    }
}
