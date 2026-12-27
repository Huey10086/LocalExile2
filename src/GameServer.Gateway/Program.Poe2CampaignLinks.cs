using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

partial class Program
{
    static readonly bool CampaignRoutes = Environment.GetEnvironmentVariable("Game_POE2_CAMPAIGN_EXITS") == "1";

    internal static IReadOnlyList<AreaTransitionObjectPoe2> CompleteCampaignExits(
        Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout,
        IReadOnlyList<AreaTransitionObjectPoe2> exits, List<string> notes)
    {
        if (area.Id is "G2_3" or "G3_town" or "G3_12" or "G4_13" or "G5_1" or "G6_2" or "G6_3" or "G6_4")
            return CampaignRoomLinks(area, layout, exits, notes);
        return exits;
    }

    // The generated graph numbers the links. The rooms place the actual objects and
    // anonymous pads. The same transition model can lead to a town, a stair or an arena.
    internal static IReadOnlyList<AreaTransitionObjectPoe2> CampaignRoomLinks(
        Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits,
        List<string> notes)
    {
        if (layout.Source != "generated" || layout.Objects is not { } objects || layout.Walkable is not { } walk)
            return exits;
        var result = exits.ToList();
        const string animate = "Metadata/MiscellaneousObjects/AreaTransition_Animate";
        const string time = "Metadata/Terrain/Gallows/Act3/3_12/Objects/";
        const int clearance = 2 * InstanceSessionPoe2.ExitReach;
        static int Distance(int x, int y, int u, int v) => Math.Max(Math.Abs(x - u), Math.Abs(y - v));
        bool Free(int x, int y) => !result.Any(e => Distance(e.GridX, e.GridY, x, y) <= clearance);
        static T? One<T>(IEnumerable<T> items) where T : class =>
            items.Take(2).ToArray() is [var item] ? item : null;
        string? Room(params string[] tags) =>
            One(layout.RouteNodes.Where(kv => tags.All(kv.Value.Contains)).Select(kv => kv.Key));
        bool IsObject(AreaTransitionObjectPoe2 e, string room) => objects.Any(o => o.Room == room &&
            o.Type == animate && o.X == e.GridX && o.Y == e.GridY);
        if (area.Id == "G2_3")
        {
            // The two lift landings are themselves walkable. Neither room has a separate telepad.
            IEnumerable<Poe2Areas.PlacedObject> Landings(string room, string type) =>
                objects.Where(o => o.Room?.EndsWith("/" + room, StringComparison.OrdinalIgnoreCase) == true
                    && o.Type.EndsWith("/" + type, StringComparison.OrdinalIgnoreCase) && walk(o.X, o.Y));
            // Both ends of the boss room use the animated model. Pair the side facing
            // the starting portal, independent of which way the map was generated.
            if (One(Landings("start.arm", "PortalTransition")) is not { } bottom) return exits;
            var closest = Landings("boss_endcap.arm", "AreaTransition_Animate")
                .GroupBy(o => Distance(o.X, o.Y, bottom.X, bottom.Y)).OrderBy(group => group.Key).FirstOrDefault();
            if (closest is null || One(closest) is not { } top ||
                !Free(top.X, top.Y) || !Free(bottom.X, bottom.Y) ||
                Distance(top.X, top.Y, bottom.X, bottom.Y) <= clearance) return exits;
            result.Add(new(top.X, top.Y, area.Hash, Rotation: top.Rotation, InAreaTarget: (bottom.X, bottom.Y)));
            result.Add(new(bottom.X, bottom.Y, area.Hash, Rotation: bottom.Rotation, InAreaTarget: (top.X, top.Y)));
            return result;
        }
        if (area.Id == "G5_1")
        {
            // The offshore entrance is explicitly disabled by the graph. Keep the
            // boat waypoint as the arrival, and the onward gate as the actual exit.
            if (Room("entrance1disabled") is { } disabled &&
                objects.Any(o => o.Room == disabled && o.Type.EndsWith("/WaypointBoat", StringComparison.Ordinal)))
                result.RemoveAll(e => IsObject(e, disabled) && !walk(e.GridX, e.GridY)
                    && Poe2Areas.ByHash(e.DestinationHash16)?.Id == "G4_town");
            return result;
        }
        if (!Poe2InAreaOn) return exits;

        Poe2RoomPoint? Pad(string room, string type) =>
            One(layout.Points.Where(p => p.Room == room && p.Name == "telepad" && walk(p.X, p.Y) &&
                objects.Any(o => o.Type == type && o.Room == room && Distance(p.X, p.Y, o.X, o.Y) <= 40)));

        bool Pair(string? first, string? second, string typeA = animate, string typeB = animate,
            string[]? requireA = null, string[]? requireB = null, string? visitA = null)
        {
            if (first is null || second is null || first == second ||
                Pad(first, typeA) is not { } a || Pad(second, typeB) is not { } b ||
                Distance(a.X, a.Y, b.X, b.Y) <= clearance || !Free(a.X, a.Y) || !Free(b.X, b.Y))
                return false;
            result.Add(new(a.X, a.Y, area.Hash, Index: area.Town ? result.Count : null, Rotation: a.Angle, InAreaTarget: (b.X, b.Y))
                { RequiresAnyFlag = requireA ?? [], VisitFlag = visitA });
            result.Add(new(b.X, b.Y, area.Hash, Index: area.Town ? result.Count : null, Rotation: b.Angle, InAreaTarget: (a.X, a.Y))
                { RequiresAnyFlag = requireB ?? [] });
            notes.Add($"campaign stairs {a.X},{a.Y} <-> {b.X},{b.Y}");
            return true;
        }
        bool Stairs(int odd, string suffix = "") =>
            Pair(Room($"teleport{odd}{suffix}", $"telepad{odd + 1}"),
                 Room($"teleport{odd + 1}{suffix}", $"telepad{odd}"));
        switch (area.Id)
        {
            case "G3_town":
                Pair(Room("teleport1-G3TownTimePortal", "telepad2"), Room("teleport2-G3TownTimePortal", "telepad1"),
                    time + "TimePortal", time + "TimePortalPast", ["TimePortalSeen", "TimePortalQuickMode"],
                    ["MakeTimePortalVisible", "TimePortalEntered"], visitA: "TimePortalEntered");
                if (One(objects.Where(o => o.Type == "Metadata/Terrain/Gallows/Act3/3_town/Objects/LowerDoorTransition")) is { } door
                    && walk(door.X, door.Y) && Free(door.X, door.Y) && area.Connections.ElementAtOrDefault(2) == "G3_12"
                    && Poe2Areas.ById("G3_12") is { } ziggurat)
                    result.Add(new(door.X, door.Y, ziggurat.Hash, Index: result.Count, Rotation: door.Rotation)
                        { RequiresAnyFlag = ["ZigguratEntranceUnlocked", "G3_12EntranceOpened"] });
                break;
            case "G3_12":
                // entrance2disabled is a room-wide hint. It used to make all six boss
                // room objects, even disabled arena teleports, lead to town on seed 1.
                if (Room("teleport4", "telepad3", "entrance2disabled") is not { } boss) return exits;
                result.RemoveAll(e => IsObject(e, boss) && Poe2Areas.ByHash(e.DestinationHash16)?.Id == "G3_town");
                if (!result.Any(e => Poe2Areas.ByHash(e.DestinationHash16)?.Id == "G3_town") ||
                    !Stairs(1) || !Stairs(3)) return exits;
                break;
            case "G4_13":
                // The expedition sub-area and the shore both describe their joint as
                // "link". Keep the way to Kingsmarch at the shore's BoatReturn marker.
                if (Room("link", "teleport1", "telepad2", "subarea=ExpeditionSubArea_Kalguur_Act4") is not { } shore ||
                    Room("link", "default") is not { } expedition || Poe2Areas.ById("G4_town") is not { } port ||
                    One(objects.Where(o => o.Room == shore && o.Type == "Metadata/Terrain/Gallows/Act4/4_13/Objects/BoatReturn"))
                        is not { } boat || !walk(boat.X, boat.Y)) return exits;
                result.RemoveAll(e => e.DestinationHash16 == port.Hash && (IsObject(e, shore) || IsObject(e, expedition)));
                if (!Pair(shore, expedition,
                        requireA: ["Act4PlundersPointExpeditionComplete", "Act4PlundersPointExpeditionDungeonEntered", "Act4PlundersPointDungeonComplete"],
                        visitA: "Act4PlundersPointExpeditionDungeonEntered") || !Free(boat.X, boat.Y)) return exits;
                result.Add(new(boat.X, boat.Y, port.Hash, Rotation: boat.Rotation)
                    { RequiresAnyFlag = ["Act4PlundersPointDungeonComplete"] });
                break;
            case "G6_2":
                Stairs(3);
                Stairs(5);
                break;
            case "G6_4":
                Stairs(1, "-MapStairAlternativeLadder");
                break;
        }
        var killed = area.Id switch
        {
            "G6_2" => "AsalasNightmareBossKilled",
            "G6_3" => "DoryaniNightmareBossKilled",
            "G6_4" => "TavakaiNightmareBossKilled",
            _ => null
        };
        if (killed is null) return result;
        var path = $"Metadata/Terrain/Gallows/Act6/{area.Id[1..]}/Objects/BossExitTeleport";
        foreach (var t in layout.Teleports.Where(t => t.Type == path && t.Label == "LeaveDream" && !t.Disabled))
        {
            if (!walk(t.X, t.Y) || !walk(t.ToX, t.ToY) || !Free(t.X, t.Y)) continue;
            result.Add(new(t.X, t.Y, area.Hash, Rotation: t.Rotation, InAreaTarget: (t.ToX, t.ToY))
                { RequiresAnyFlag = [killed] });
        }
        return result;
    }
}
