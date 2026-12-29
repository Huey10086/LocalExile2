using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The secret doors of the Mausoleum of the Praetor (G1_8), each opened once by its switch. All four are tile objects.
/// From the client's .ot files (build 27643583):
/// <list type="bullet">
/// <item><c>CryptSecretDoorSwitch</c>: InteractionAction, state enabled 1; on_state_enabled_0 plays the pull and ends its targeting.
/// <c>CryptSecretDoor</c>: TriggerableBlockage start_blocked = true, on_transition plays the opening. Its model's Hull closes the only
/// way into the room behind it.</item>
/// <item><c>MausoleumSecretDoorSwitch</c>: InteractionAction, state open 0; on_state_open_1 plays the pull and ends its targeting.
/// <c>MausoleumSecretEntrance</c>: start_blocked = false, on_transition plays the tomb's opening. It never closes the walk: what is
/// closed is the way beside it ("teleport1disabled", <see cref="Poe2ScriptedWays"/>).</item>
/// </list>
/// No client file holds the script behind a click. That a switch opens the door of its own name is inferred: each stands in one
/// tile group with it, once a level, and on the near side of it (seeds 1 to 10). So is that the ground opens at the click, not at the clip's end.
/// </summary>
public static class Poe2SwitchDoors
{
    const string Crypt = "Metadata/Terrain/Maps/Crypt/Objects/", Mausoleum = "Metadata/Terrain/Gallows/Act1/1_8/Objects/";

    public const string CryptSwitch = Crypt + "CryptSecretDoorSwitch", CryptDoor = Crypt + "CryptSecretDoor",
        MausoleumSwitch = Mausoleum + "MausoleumSecretDoorSwitch", MausoleumDoor = Mausoleum + "MausoleumSecretEntrance";

    /// <summary>A switch and its door: the click takes <paramref name="State"/> to <paramref name="Used"/>;
    /// <paramref name="StartsBlocked"/> is the door's start_blocked.</summary>
    public sealed record Pair(string Switch, string State, int Used, string Door, bool StartsBlocked);

    public static readonly IReadOnlyList<Pair> Pairs =
        [new(CryptSwitch, "enabled", 0, CryptDoor, true), new(MausoleumSwitch, "open", 1, MausoleumDoor, false)];

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The pair of a switch's type, or null.</summary>
    public static Pair? Of(string type) => Pairs.FirstOrDefault(p => Same(p.Switch, type));

    /// <summary>The pair of a door's type, or null.</summary>
    public static Pair? OfDoor(string type) => Pairs.FirstOrDefault(p => Same(p.Door, type));

    /// <summary>Whether a type is one of the switches or doors.</summary>
    public static bool IsPart(string type) => Of(type) is not null || OfDoor(type) is not null;

    /// <summary>An area's objects on entering an instance where the switches <paramref name="used"/> were used before: those switches
    /// used and their doors open, the other doors as their files start them. A door without its switch is left out: nothing would open it.</summary>
    public static IReadOnlyList<ServerObjectPoe2> Served(IReadOnlyList<ServerObjectPoe2> objects, IReadOnlySet<string> used)
    {
        if (!objects.Any(o => IsPart(o.TypePath))) return objects;
        var served = new List<ServerObjectPoe2>();
        foreach (var o in objects)
        {
            if (Of(o.TypePath) is { } own) served.Add(used.Contains(own.Switch) ? o.WithState(own.State, own.Used) : o);
            else if (OfDoor(o.TypePath) is not { } pair) served.Add(o);
            else if (objects.Any(s => Same(s.TypePath, pair.Switch)))
                served.Add(used.Contains(pair.Switch) ? Opened(o) : o with { Shut = pair.StartsBlocked });
        }
        return served;
    }

    /// <summary>The door once its switch was used.</summary>
    public static ServerObjectPoe2 Opened(ServerObjectPoe2 door) => door with { TransitionState = 2, Shut = false };
}

/// <summary>The ground a shut door closes: the cells its model's Hull changed in the grids of one session, and what they were.</summary>
public sealed record Poe2DoorGround(string Door, IReadOnlyList<(byte[] Grid, int Cell, byte Open, byte Shut)> Cells)
{
    /// <summary>Where the door stands: an area can have several of one type.</summary>
    public (int X, int Y) At { get; init; }

    /// <summary>Whether the ground is closed now.</summary>
    public bool Closed { get; private set; } = true;

    /// <summary>Closes <paramref name="grids"/> with <paramref name="close"/> and remembers what it changed.</summary>
    public static Poe2DoorGround Close(string door, IReadOnlyList<byte[]> grids, Action close)
    {
        var before = grids.Select(g => (byte[])g.Clone()).ToList();
        close();
        return new(door, [.. grids.SelectMany((g, n) => Enumerable.Range(0, g.Length).Where(i => g[i] != before[n][i]).Select(i => (g, i, before[n][i], g[i])))]);
    }

    /// <summary>Puts the cells back. The grids are read at each step, so the way is open at once: for the player's walk, the
    /// monsters' and the shots.</summary>
    public void Open()
    {
        foreach (var (grid, cell, open, _) in Cells) grid[cell] = open;
        Closed = false;
    }

    /// <summary>Closes them again (the Crowbell's gates).</summary>
    public void Shut()
    {
        foreach (var (grid, cell, _, shut) in Cells) grid[cell] = shut;
        Closed = true;
    }
}
