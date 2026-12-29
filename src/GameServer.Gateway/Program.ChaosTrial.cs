using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Trial = GameServer.Core.World.Poe2ChaosTrial;

partial class Program
{
    // The generated entrance connects to the reward chamber. The other mapboss4 and
    // telepad markers belong to separate islands and cannot anchor a campaign fight.
    // Use the two actual end markers to divide that corridor into local encounters.
    internal static Poe2ChaosRooms? ChaosExpeditionRooms(ServerLevelsPoe2.AreaData layout, Poe2Chests.Table? table = null)
    {
        const string prefix = "Metadata/Terrain/Gallows/Act3/3_10/Objects/";
        if (ChaosTrialSpawn(layout) is not { } first || layout.Walkable is not { } walk ||
            layout.Points.FirstOrDefault(p => p.Name == "entrance1") is not { } entrance ||
            layout.Objects?.FirstOrDefault(o => o.Type == prefix + "RewardMarker") is not { } marker ||
            layout.Objects.FirstOrDefault(o => o.Type == prefix + "UltimatumRewardChest") is not { } anchor ||
            Math.Abs(marker.X - anchor.X) > 32 || Math.Abs(marker.Y - anchor.Y) > 8 ||
            Math.Abs(marker.Y - entrance.Y) > 4 || Math.Abs(marker.X - entrance.X) is < 220 or > 420) return null;
        int direction = Math.Sign(marker.X - entrance.X);
        // A missing connection must not become an implicit teleport into an isolated room.
        for (int x = entrance.X; x != marker.X; x += direction)
            for (int y = entrance.Y - 2; y <= entrance.Y + 2; y++)
                if (!walk(x, y)) return null;
        (int X, int Y) second = (entrance.X + 106 * direction, entrance.Y);
        (int X, int Y) third = (marker.X - 24 * direction, entrance.Y);
        (int X, int Y) last = (entrance.X + 184 * direction, entrance.Y);
        foreach (var boss in new[] { second, third, last })
            for (int x = boss.X - 5; x <= boss.X + 5; x++)
                for (int y = boss.Y - 5; y <= boss.Y + 5; y++)
                    if (!walk(x, y)) return null;
        // UltimatumRewardChest itself is absent from chests.json and sits on a blocked
        // cell. The local reward box uses a supported Vaal stone chest at RewardMarker.
        if (!walk(marker.X, marker.Y) ||
            !(table ?? Poe2ChestTable.Value).Types.TryGetValue(Poe2ChaosRooms.ChestType, out var type) ||
            type.Breakable || !ChestObjectPoe2.CanSerialize(type.Components)) return null;
        var chest = Poe2Chests.Of(type, marker.X, marker.Y, anchor.Rotation) with { NoLoot = true, Drops = 0 };
        return new((entrance.X, entrance.Y), first, second, third, last, chest);
    }

    internal static IReadOnlyList<Poe2Monster> ChaosRoomGuards(Poe2ChaosRooms rooms, byte level,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, IReadOnlyList<Poe2Monsters.LevelStats> levels,
        List<string> notes)
    {
        var markers = new List<Poe2Areas.PlacedObject>();
        for (int wave = 0; wave < 3; wave++)
        {
            var centre = rooms.Centre(wave);
            for (int i = 0; i < Poe2ChaosRooms.GuardCount(wave); i++)
            {
                int dx = wave == 1 ? (i % 3 - 1) * 4 : i % 2 == 0 ? -4 : 4;
                int dy = wave == 1 ? (i / 3 - 1) * 4 : i < 2 ? -4 : 4;
                markers.Add(new(Poe2ChaosRooms.GuardType, null, null, centre.X + dx, centre.Y + dy, 0,
                    Placement: Poe2ChaosRooms.GuardSlot(wave, i)));
            }
        }
        var guards = Poe2Monsters.InArea(markers, varieties, level, levels, notes);
        if (guards.Count != markers.Count || guards.Any(m => m.Attack is null)) return [];
        return [.. guards.Select(m => m with { Dormant = true })];
    }

    // G3_10's mapboss4 point is in the separate Trialmaster arena. The default layout
    // does not place the challenge rooms. Use a clear stretch of the entrance chamber,
    // in the direction of the second exit, for this opt-in local combat variant.
    internal static (int X, int Y)? ChaosTrialSpawn(ServerLevelsPoe2.AreaData layout)
    {
        if (layout.Source != "generated" || layout.Walkable is not { } walk ||
            layout.Points.FirstOrDefault(p => p.Name == "entrance1") is not { } entry ||
            layout.Points.FirstOrDefault(p => p.Name == "entrance2") is not { } exit ||
            !walk(entry.X, entry.Y)) return null;
        int dx = Math.Sign(exit.X - entry.X);
        if (dx == 0) return null;
        for (int i = 1; i <= 46; i++)
        {
            int x = entry.X + dx * i;
            if (!walk(x, entry.Y)) return null;
            if (i >= 32 && Enumerable.Range(-4, 9).All(a =>
                Enumerable.Range(-4, 9).All(b => walk(x + a, entry.Y + b))))
                return (x, entry.Y);
        }
        return null;
    }

    internal static IReadOnlyList<Poe2Monster> ChaosTrialRoster(
        ServerLevelsPoe2.AreaData layout, byte level, Poe2Bosses table,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties,
        IReadOnlyList<Poe2Monsters.LevelStats> levels, List<string> notes)
    {
        if (ChaosTrialSpawn(layout) is not { } cell) return [];
        var bosses = table.InArea(Trial.Arena);
        if (Trial.Waves.Any(wave => !bosses.Any(b => b.Id == wave.Variety))) return [];
        var markers = Trial.Waves.Select(wave => new Poe2Areas.PlacedObject(
            wave.Variety, null, null, cell.X, cell.Y, 0, Placement: wave.Placement)).ToArray();
        var roster = Poe2Monsters.InArea(markers, varieties, level, levels, notes);
        if (roster.Count != markers.Length) return [];
        return [.. roster.Select(m => m with { Dormant = true })];
    }

    internal static IReadOnlyList<Poe2Monster> ChaosTrialMonsters(string remote, IReadOnlyList<Poe2Monster> existing,
        byte level, ServerLevelsPoe2.AreaData layout, Random random)
    {
        if (!Poe2Bosses.Enabled || existing.Any(m => Trial.Waves.Any(w => w.Variety == m.VarietyId))) return existing;
        var notes = new List<string>();
        var roster = ChaosTrialRoster(layout, level, Poe2BossTable.Value, Poe2Varieties.Value, Poe2MonsterLevels.Value, notes);
        if (roster.Count == 0)
        {
            Console.WriteLine($"[gateway] {remote} no complete Trial of Chaos roster or reachable arena. {string.Join(", ", notes)}");
            return existing;
        }
        if (TrialExpeditionsEnabled && ChaosExpeditionRooms(layout) is { } rooms)
        {
            roster = [.. roster.Select(m => m with
                { Object = m.Object with { GridX = rooms.Last.X, GridY = rooms.Last.Y } })];
            var guards = ChaosRoomGuards(rooms, level, Poe2Varieties.Value, Poe2MonsterLevels.Value, notes);
            existing = [.. existing, .. guards];
        }
        if (Poe2MonsterMods.Value.Affixes.Count > 0)
            roster = [.. roster.Select(m => Poe2MonsterRarity.With(m,
                Poe2MonsterRarity.Roll(Poe2MonsterMods.Value, m.VarietyId, m.Level, MonsterRarity.Unique, random)))];
        // Use the normal boss skill and add builders. The session wakes a single boss
        // after admission, keyed to this roster rather than the ordinary boss cache.
        roster = Poe2BossMonsters(remote, Trial.Arena, roster, level, random);
        return [.. existing, .. roster];
    }
}
