using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.World;

/// <summary>The actual roll that will be served through the portals. The Gateway also retains its generated layout.</summary>
public record Poe2MapEncounter(byte[] Cells, int Width, int Height, (int X, int Y) Spawn, IReadOnlyList<Poe2Monster> Monsters)
{
    // Activation and kill credit must agree on every target: the area's bosses, every placed one (none when they are missing: that
    // is a fault of ours, which no other kill makes good), a fight of several forms by its last (Count Geonor hides, his wolf
    // dies); in an area the game lists no boss for, all monsters or the rares. Dormant adds and dead entries are no objective.
    // A running session gives its own `dormant` state, the monsters that came `back`, and how many the area placed.
    internal static (MapObjective Kind, HashSet<int> Targets) ObjectiveFor(string area, IReadOnlyList<Poe2Monster> monsters,
        Func<int, bool>? dormant = null, Func<int, bool>? back = null, int placed = int.MaxValue)
    {
        if (Poe2Endgame.Rules is not { } rules) return (MapObjective.None, []);
        dormant ??= i => monsters[i].Dormant;
        var bosses = rules.BossesOf(area);
        var named = Enumerable.Range(0, monsters.Count).Where(i => !monsters[i].Killed && monsters[i].Object.Life != 0
            && bosses.Contains(monsters[i].VarietyId, StringComparer.OrdinalIgnoreCase)).ToHashSet();
        // The later forms of a fight won on an earlier visit are kept back for good: they are no boss left to beat.
        var over = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var beaten in monsters.Where(m => m.Killed))
            for (var form = BossScripts.Find(beaten.VarietyId)?.NextVariety; form is not null && over.Add(form); form = BossScripts.Find(form)?.NextVariety) ;
        named.RemoveWhere(i => dormant(i) && over.Contains(monsters[i].VarietyId));
        named.RemoveWhere(i => BossScripts.Find(monsters[i].VarietyId)?.NextVariety is { } next
            && named.Any(j => string.Equals(monsters[j].VarietyId, next, StringComparison.OrdinalIgnoreCase)));
        if (named.Count > 0) return (MapObjective.MapBoss, named);
        if (bosses.Count > 0) return (MapObjective.None, []);
        var kind = rules.ObjectiveOf(area) == Poe2Atlas.HideoutObjective ? MapObjective.AllMonsters : MapObjective.RareMonsters;
        var targets = Enumerable.Range(0, Math.Min(placed, monsters.Count)).Where(i => Counts(kind, monsters[i])
            && (back?.Invoke(i) == true || !monsters[i].Killed && monsters[i].Object.Life != 0)).ToHashSet();
        return (targets.Count == 0 ? MapObjective.None : kind, targets);
    }

    // Whether a monster is one of those an objective without a boss asks for. What a monster summons is not: it is kept back
    // again when its summoner's fight starts over.
    internal static bool Counts(MapObjective kind, Poe2Monster m) => !m.Dormant && (kind == MapObjective.AllMonsters
        || kind == MapObjective.RareMonsters && (m.Rolled?.Rarity ?? m.Object.Rarity) is MonsterRarity.Rare or MonsterRarity.Unique);

    /// <summary>Check every required target against the entry's connected walk grid before charging for the run.</summary>
    internal string? Failure(string area)
    {
        if (Width <= 0 || Height <= 0 || (long)Width * Height != Cells.Length) return "no usable map layout";
        var walkable = Walkable(Cells, Width, Height);
        if (!walkable(Spawn.X, Spawn.Y)) return "no walkable map entrance";
        var (_, targets) = ObjectiveFor(area, Monsters);
        if (targets.Count == 0) return "no map boss or rare monster was placed";

        // The movement search covers a small local window. Check connectivity once across the entire map instead.
        var reached = new bool[Cells.Length];
        var frontier = new Queue<int>();
        void Visit(int x, int y)
        {
            if (!walkable(x, y)) return;
            int cell = y * Width + x;
            if (reached[cell]) return;
            reached[cell] = true;
            frontier.Enqueue(cell);
        }
        Visit(Spawn.X, Spawn.Y);
        while (frontier.TryDequeue(out int next))
        {
            int x = next % Width, y = next / Width;
            Visit(x + 1, y);
            Visit(x - 1, y);
            Visit(x, y + 1);
            Visit(x, y - 1);
        }
        foreach (int i in targets)
        {
            var m = Monsters[i].Object;
            if (!walkable(m.GridX, m.GridY) || !reached[m.GridY * Width + m.GridX])
                return "a required monster is cut off from the entrance";
        }
        return null;
    }
}
