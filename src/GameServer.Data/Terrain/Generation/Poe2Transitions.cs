using System.Text.RegularExpressions;

namespace GameServer.Data.Terrain.Generation;

/// <summary>
/// Which graph description each transition line of a placed PoE2 room serves. A graph node names a room's ways:
/// "entranceK" (the area's K-th connection), "teleportN" (to the "telepadN" point of the area) and "telepadN" (the
/// room's telepad point), with an optional "disabled" (closed when the level starts: an arena's way in and out during
/// the fight) and "-label". A room line names its own with the option <c>transition="…"</c> (Ogham Manor's stairs and
/// elevator, the Cemetery arena's way to the Hunting Grounds); lines without one take the room's remaining descriptions
/// in order, when there are as many (the Mausoleum's boss.arm: the exit portal "entrance2", the arena door
/// "teleport3disabled-Arena"), except that a single entrance is the line nearest to the room's one entrance point, where a
/// player arrives by it: 14 to 50 cells in every such room of the acts, and in three of the twelve (G2_4_1's exit_01.arm,
/// G4_8b's Exit_Gate_01.arm, the Cradle's arena) not the line the order gives. Points work the same: "telepadN" by name, "telepad" the room's telepadN in order.
/// "link" names the way between a level and the sub-area its graph puts into it ("subarea=…"): both rooms carry it (the watchtower
/// of Plunder's Point and the entrance of the Deserted Post; no other node of the game's graphs but those of sub-areas does).
/// </summary>
public static class Poe2Transitions
{
    static readonly Regex Way = new(@"^(entrance|teleport)\d+", RegexOptions.CultureInvariant);
    static readonly Regex Entrance = new(@"^entrance\d+$", RegexOptions.CultureInvariant);
    static readonly Regex Telepad = new(@"^telepad(\d+)$", RegexOptions.CultureInvariant);
    static readonly Regex Teleport = new(@"^teleport(\d+)(?!\d|disabled)", RegexOptions.CultureInvariant);

    /// <summary>The way between a level and its sub-area.</summary>
    public const string Link = "link";

    /// <summary>The object type every area transition extends.</summary>
    const string TransitionType = "Metadata/MiscellaneousObjects/AreaTransition";

    static readonly Regex OwnTransition = new(@"^AreaTransition\s*(?:\{|$)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    static readonly Regex Taken = new(@"^InteractionAction\s*(?:\{|$)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="type"/> is an area transition or extends one (its .ot's chain), or has its two components
    /// itself: AreaTransition and the InteractionAction it is taken with (the cranes between Mawdun Quarry and its Mine extend
    /// "nothing"). AreaTransitionDelete has the first alone: no one takes it.</summary>
    public static bool IsTransition(Func<string, string?> text, string type)
    {
        for (int depth = 0; depth < 8; depth++)
        {
            if (string.Equals(type, TransitionType, StringComparison.OrdinalIgnoreCase)) return true;
            if (!type.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) || text(type + ".ot") is not { } ot) return false;
            string server = ServerPart(ot);
            if (OwnTransition.IsMatch(server) && Taken.IsMatch(server)) return true;
            if (Regex.Match(ot, @"^\s*extends\s+""([^""]+)""", RegexOptions.Multiline) is not { Success: true } parent) return false;
            type = parent.Groups[1].Value;
        }
        return false;
    }

    static string ServerPart(string ot) => Regex.Split(ot, @"^client\s*(?:\{.*)?$", RegexOptions.Multiline)[0];

    /// <summary>When a transition is open: <paramref name="Flag"/> the quest flag it takes (null: none);
    /// <paramref name="Scripted"/> when it opens by something this server does not do: a script of the real server's, which no game file holds, or a click.</summary>
    public readonly record struct Opening(string? Flag, bool Scripted);

    static readonly Regex SentFrom = new(@"^\s*serialisation_start_flag\s*=\s*""([^""]+)""", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    static readonly Regex ShownWith = new(@"^\s*per_player_quest_flag_state_(?:visible|targetable|unlocked)_1\s*=\s*""([^""]+)""",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);
    static readonly Regex OpenedByScript = new(@"^\s*Transitionable\s*(?:\{|$)|define_shared_state\s*=\s*""unlocked""|^\s*disable_auto\s*=\s*true",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>When a transition of <paramref name="type"/> is open, from the server part of its .ot and of those it extends:
    /// the flag it is sent from (WaterwaysTransition: G3_2_2EntranceOpened) or shown with (LowerDoorTransition's state
    /// "targetable": ZigguratEntranceUnlocked). Unless a flag shows it, a Transitionable component (ExitTransition,
    /// PortalToggleable) or the state "unlocked" (AreaTransition_Animate_Toggleable) leaves it to a script; one with
    /// disable_auto (the ancient seals' portals) is clicked, not walked into. Neither: open from the start.
    /// The Act 6 dreams' BossExitTeleport ("LeaveDream") says nothing either, but stands in the boss's arena, on the way in
    /// and beside the boss: walked into, it would end the fight before it began. It counts as opened by a script.</summary>
    public static Opening OpeningOf(Func<string, string?> text, string type)
    {
        string? sentFrom = null;
        bool scripted = type.EndsWith("/BossExitTeleport", StringComparison.OrdinalIgnoreCase);
        for (int depth = 0; depth < 8 && type.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) && text(type + ".ot") is { } ot; depth++)
        {
            string server = ServerPart(ot);
            if (ShownWith.Match(server) is { Success: true } shown) return new(shown.Groups[1].Value, false);
            if (SentFrom.Match(server) is { Success: true } sent) sentFrom ??= sent.Groups[1].Value;
            scripted |= OpenedByScript.IsMatch(server);
            if (Regex.Match(server, @"^\s*extends\s+""([^""]+)""", RegexOptions.Multiline) is not { Success: true } parent) break;
            type = parent.Groups[1].Value;
        }
        return new(sentFrom, scripted);
    }

    /// <summary>The way each of a room's transition lines serves, from their own options (<paramref name="own"/>, null
    /// for none), the room's descriptions and <paramref name="fromEntrance"/>, each line's distance to the room's entrance point
    /// (null: it has none, or several); null where none tells.</summary>
    public static string?[] Ways(IReadOnlyList<string?> own, IReadOnlyList<string> descriptions, IReadOnlyList<double>? fromEntrance = null)
    {
        var ways = own.ToArray();
        var left = descriptions.Where(d => Way.IsMatch(d)).ToList();
        foreach (var o in own)
            if (o is not null) left.RemoveAll(d => Way.Match(d).Value == Way.Match(o).Value);
        if (left.Count != own.Count(o => o is null)) return ways;
        if (fromEntrance is not null && left.Where(IsEntrance).ToList() is [var entrance])
        {
            ways[Enumerable.Range(0, ways.Length).Where(i => ways[i] is null).MinBy(i => fromEntrance[i])] = entrance;
            left.Remove(entrance);
        }
        for (int i = 0, k = 0; i < ways.Length; i++) ways[i] ??= left[k++];
        return ways;
    }

    /// <summary>The descriptions of a room in the order of its lines and points: as the graph has them, except in Jamanra's arena in the
    /// Halani Gates, whose twelve graphs all name them the other way round. In their order the door "teleport3disabled-Arena" would be the
    /// one to the canyon and end 16 cells before itself, and the canyon's way back would end at the arena's outer door. The other way round
    /// the outer door ends behind the arena's blockers, as such doors do, and the inner one, where Asala's path leaves the arena, in the
    /// canyon, where it goes on. Inferred from these places; no file pairs them.</summary>
    internal static IReadOnlyList<string> InLineOrder(string room, IReadOnlyList<string> descriptions) =>
        room.EndsWith("/2_3/Rooms/Unique/boss_endcap.arm", StringComparison.OrdinalIgnoreCase) ? [.. descriptions.Reverse()] : descriptions;

    static bool IsEntrance(string name) => name.StartsWith("entrance", StringComparison.Ordinal);

    /// <summary>The way of each doodad line of <paramref name="room"/>, by line index.</summary>
    internal static Dictionary<int, string> OfRoom(PlacedRoom room, Func<string, bool> isTransition)
    {
        var lines = room.Room.Doodads.Select((d, i) => (Doodad: d, Index: i)).Where(l => isTransition(Poe2Objects.Bare(l.Doodad.Type))).ToList();
        double[]? fromEntrance = room.Room.Points.Where(p => IsEntrance(p.Name)).ToList() is [var at]
            ? [.. lines.Select(l => Math.Sqrt(Math.Pow(l.Doodad.X - at.X, 2) + Math.Pow(l.Doodad.Y - at.Y, 2)))] : null;
        // The one way of a room with a link is the link: its other ways are not lines (Plunder's Point's "teleport1" leads back to the
        // ship, whose room has telepad1, and is taken by BoatReturn).
        if (lines is [{ Doodad.Transition: null } only] && room.Descriptions.Contains(Link)) return new() { [only.Index] = Link };
        var ways = Ways([.. lines.Select(l => l.Doodad.Transition)], InLineOrder(room.Room.Path, room.Descriptions), fromEntrance);
        // Other counts, but numbered entrance points: the entrance whose point is the nearest (the Trading Town's two doors for
        // entrance1disabled, entrance2 and entrance3: the way back to Act 1, and the caravan's).
        var numbered = room.Room.Points.Where(p => Entrance.IsMatch(p.Name)).ToList();
        for (int i = 0; i < ways.Length && numbered.Count > 0; i++)
            ways[i] ??= numbered.OrderBy(p => Math.Pow(lines[i].Doodad.X - p.X, 2) + Math.Pow(lines[i].Doodad.Y - p.Y, 2)).Select(p => p.Name).First() is var near
                ? room.Descriptions.FirstOrDefault(d => Way.Match(d).Value == near) : null;
        return lines.Zip(ways).Where(p => p.Second is not null).ToDictionary(p => p.First.Index, p => p.Second!);
    }

    /// <summary>The ends of the level's link: each room with it, the cell of its transition and the one where a player arrives there:
    /// the room's telepad nearest to the transition, or its "default" point where it has none.</summary>
    internal static List<(string Room, (int X, int Y) At, (int X, int Y) Arrival)> Links(GenerationResult result, Func<string, bool> isTransition)
    {
        var ends = new List<(string, (int, int), (int, int))>();
        foreach (var room in result.Records.SelectMany(r => r.Rooms).Where(r => r.Orientation is >= 0 and <= 7 && r.Descriptions.Contains(Link)))
        {
            (int, int) Cell(double x, double y)
            {
                var (cx, cy) = Orientation.Map(room.Orientation, (int)x, (int)y, room.Room.Width * 23, room.Room.Height * 23);
                return (room.X * 23 + cx, room.Y * 23 + cy);
            }
            if (OfRoom(room, isTransition).Where(w => w.Value == Link).Select(w => room.Room.Doodads[w.Key]).ToList() is not [var line]) continue;
            var points = room.Room.Points.Where(p => p.Name == "telepad").ToList();
            if (points.Count == 0) points = [.. room.Room.Points.Where(p => p.Name == "default")];
            if (points.Count == 0) continue;
            var arrival = points.MinBy(p => Math.Pow(p.X - line.X, 2) + Math.Pow(p.Y - line.Y, 2));
            ends.Add((room.Room.Path, Cell(line.X, line.Y), Cell(arrival!.X, arrival.Y)));
        }
        return ends;
    }

    /// <summary>Where the link's transition at (<paramref name="x"/>, <paramref name="y"/>) of <paramref name="room"/> leads: the
    /// arrival of the other end; null unless there are two ends.</summary>
    internal static (int X, int Y)? OtherEnd(IReadOnlyList<(string Room, (int X, int Y) At, (int X, int Y) Arrival)> links, string? room, int x, int y) =>
        links.Count == 2 && links.Any(l => l.Room == room && l.At == (x, y)) ? links.First(l => l.Room != room || l.At != (x, y)).Arrival : null;

    /// <summary>The level's telepads: N → cell. A number two different points claim is left out.</summary>
    internal static Dictionary<int, (int X, int Y)> Telepads(GenerationResult result)
    {
        var found = new Dictionary<int, (int X, int Y)>();
        var twice = new HashSet<int>();
        void Add(int n, (int, int) cell)
        {
            if (!found.TryAdd(n, cell) && found[n] != cell) twice.Add(n);
        }
        foreach (var room in result.Records.SelectMany(r => r.Rooms).Where(r => r.Orientation is >= 0 and <= 7))
        {
            (int, int) Cell(NamedPoint p)
            {
                var (cx, cy) = Orientation.Map(room.Orientation, (int)p.X, (int)p.Y, room.Room.Width * 23, room.Room.Height * 23);
                return (room.X * 23 + cx, room.Y * 23 + cy);
            }
            var named = InLineOrder(room.Room.Path, room.Descriptions).Select(d => Telepad.Match(d)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();
            foreach (var p in room.Room.Points)
                if (Telepad.Match(p.Name) is { Success: true } m)
                {
                    int n = int.Parse(m.Groups[1].Value);
                    Add(n, Cell(p));
                    named.Remove(n);
                }
            var plain = room.Room.Points.Where(p => p.Name == "telepad").ToList();
            if (plain.Count == named.Count)
                foreach (var (p, n) in plain.Zip(named)) Add(n, Cell(p));
        }
        foreach (int n in twice) found.Remove(n);
        return found;
    }

    /// <summary>The telepad an open "teleportN" leads to; null for a closed one, another way, or a telepad not in the level.</summary>
    public static (int X, int Y)? Target(string? way, IReadOnlyDictionary<int, (int X, int Y)> telepads) =>
        way is not null && Teleport.Match(way) is { Success: true } m && telepads.TryGetValue(int.Parse(m.Groups[1].Value), out var cell) ? cell : null;
}
