using System.Collections.Concurrent;
using GameServer.Core.Accounts;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 endgame as the server runs it (PORTING-POE2.md wave 105), only with Game_POE2_ENDGAME=1: the hub (The Ziggurat
/// Refuge, G_Endgame_Town), each character's Atlas (<see cref="Poe2Atlas"/>), the map a waystone opened with its portals,
/// and a node's completion.
/// <list type="bullet">
/// <item>The hub: WorldAreas row 428 G_Endgame_Town (HASH16 6510, level 65, a town, RequiredFlags
/// DoryaniGoToZigguratEndgameSeen, FlagOnEntered Visited-G_Endgame_Town), EndgameMaps row 0 (the Atlas's start), and the
/// World panel's town button in the endgame (WorldMapQuickTravelButtons row 0 "Current Town", EndgameArea = 428). A
/// character reaches it once it has one of <see cref="UnlockFlags"/>.</item>
/// <item>The device's portals: the hub's room (Hideouts/Ziggurat_present/Rooms/town.arm) places
/// Metadata/MiscellaneousObjects/TownPortal objects in a ring of about 32 cells around its waypoint. Entries are not
/// counted: KeywordPopups row 320 (LimitedRespawn, "Revival Availability") limits an area's deaths and says "Most areas
/// allow unlimited leaving and re-entry for other reasons except while fighting a boss". How many Revivals a map has is
/// not known, so deaths are not counted either.</item>
/// </list>
/// </summary>
public static class Poe2Endgame
{
    /// <summary>Whether the endgame is served (Game_POE2_ENDGAME=1 and its tables read).</summary>
    public static bool Enabled { get; set; }

    /// <summary>The Atlas rules read from the game's tables; null until the Gateway loaded them.</summary>
    public static Poe2Atlas.Rules? Rules { get; set; }

    /// <summary>The waystone tiers' area levels (MapTiers).</summary>
    public static Poe2Waystones.Tiers Tiers { get; set; } = Poe2Waystones.Tiers.Default;

    /// <summary>Any character may go to the hub (Game_POE2_ENDGAME_OPEN=1: a test aid, the campaign need not be done).</summary>
    public static bool OpenToAll { get; set; }

    /// <summary>The quest flags that open the hub: the only RequiredFlags of its WorldAreas row (1.0 row 477),
    /// DoryaniGoToZigguratEndgameSeen, and the hub's own FlagOnEntered, so that a character who has been there (this server
    /// let EndGameAvailable and EndGameEnabled in once) keeps its way back.</summary>
    public static readonly string[] UnlockFlags = ["DoryaniGoToZigguratEndgameSeen", "Visited-G_Endgame_Town"];

    public static Poe2Areas.Area? Hub => Rules is null ? null : Poe2Areas.ById(Rules.Hub);

    public static bool IsHub(ushort hash) => Hub is { } hub && hub.Hash == hash;

    /// <summary>Whether a character with these flags may go to the hub.</summary>
    public static bool Unlocked(IEnumerable<string> flags) => OpenToAll || flags.Any(f => UnlockFlags.Contains(f, StringComparer.Ordinal));

    /// <summary>An area at a waystone run's level (the tier's, MapTiers) instead of its WorldAreas row's; the area as it is
    /// without a run. The resistance penalty, the chests and the drops read this level.</summary>
    public static Poe2Areas.Area? AtLevel(Poe2Areas.Area? area, Poe2Waystones.MapRun? run) =>
        area is null || run is null ? area : area with { Level = run.Level };

    static readonly ConcurrentDictionary<uint, Poe2Atlas.Layout> Layouts = new();
    // The states and open maps go by the character's key: its id (Program.Poe2Ticket.MemoryKey), not its name, which a new
    // character can take over from a deleted one.
    static readonly ConcurrentDictionary<string, Poe2Atlas.State> States = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The layout of a seed (made once per seed).</summary>
    public static Poe2Atlas.Layout? LayoutOf(uint seed) => Rules is { } rules ? Layouts.GetOrAdd(seed, s => Poe2Atlas.Generate(rules, s)) : null;

    /// <summary>The character's Atlas: this Gateway's copy, else its save, else a new one, its seed from <paramref name="name"/>
    /// (null: from the key).</summary>
    public static Poe2Atlas.State? StateOf(string character, SavedAtlasPoe2? saved = null, string? name = null)
    {
        if (States.TryGetValue(character, out var known)) return known;
        return LayoutOf(SeedOf(character, saved, name)) is { } layout
            ? States.GetOrAdd(character, _ => new Poe2Atlas.State(layout, saved?.Completed)) : null;
    }

    static uint SeedOf(string character, SavedAtlasPoe2? saved, string? name) =>
        saved is { Seed: not 0 } ? saved.Seed : Poe2Atlas.SeedFor(name ?? character);

    /// <summary>The character's Atlas and open map as a session begins with them. The save decides: a Gateway that restarted has
    /// no copy, and one whose write failed has opened or closed a map without its waystone. This Gateway's copy stays where it
    /// only has more: a completed node not saved yet (the Gateway's Poe2AtlasSaves sends it again) and the open map's instance.
    /// Without a save it stays as it is. A first Atlas takes its seed from <paramref name="name"/> (null: from the key).</summary>
    public static Poe2Atlas.State? Load(string character, SavedAtlasPoe2? saved, string? name = null)
    {
        if (saved is null) return StateOf(character, name: name);
        // Seed 0: never saved. The key is the character's id, so a node in this Gateway's copy is still its own.
        uint seed = SeedOf(character, saved, name);
        if (LayoutOf(seed) is not { } layout) return null;
        var state = States.GetValueOrDefault(character) is { } known && known.Reconcile(seed, saved.Completed)
            ? known : States[character] = new(layout, saved.Completed);
        // A later run of a node must not draw the seed of one from before the restart: its seed is what names a run.
        for (int runs = _runs; runs < saved.Runs; runs = _runs) Interlocked.CompareExchange(ref _runs, saved.Runs, runs);
        lock (state.Gate)
        {
            if (OpenOf(character)?.Seed == saved.Open?.Seed) return state;
            if (saved.Open is { } open && state.Layout.At(open.Node)?.Area == open.Area && Poe2Areas.ById(open.Area) is { } area)
                Open[character] = new OpenMap(open.Node, open.Area, area.Hash, open.Run, open.Seed,
                    Completed: open.Completed || state.IsCompleted(open.Node), Waystone: open.Waystone);
            else Open.TryRemove(character, out _);
            return state;
        }
    }

    /// <summary>What of an Atlas only grows: its seed and completed nodes (Auth keeps the open map it has).</summary>
    public static SavedAtlasPoe2 Save(Poe2Atlas.State state) => new(state.Seed, [.. state.Completed]);

    /// <summary>The save of a character's Atlas and open map, or of <paramref name="opening"/> in its place (a map whose waystone
    /// is being paid); null when the endgame is not loaded.</summary>
    public static SavedAtlasPoe2? Save(string character, OpenMap? opening = null) => StateOf(character) is not { } state ? null
        : Save(state) with
        {
            Open = (opening ?? OpenOf(character)) is { } m ? new(m.Node, m.Area, m.Seed, m.Run, m.Completed, m.Waystone) : null, Runs = _runs,
        };

    /// <summary>A map a waystone opened: the node, its area, the run's rewards, the seed of its instance, the instance
    /// once entered (0 before), whether its objective is done, and the waystone spent on it (<see cref="GiveBack"/>).</summary>
    public sealed record OpenMap(int Node, string Area, ushort Hash, Poe2Waystones.MapRun Run, uint Seed, ulong Instance = 0,
        bool Completed = false, SavedItem? Waystone = null)
    {
        /// <summary>The checked level and monsters this run is entered with (<see cref="Activate"/>); null after a restart.</summary>
        public Poe2MapEncounter? Encounter { get; init; }
    }

    static readonly ConcurrentDictionary<string, OpenMap> Open = new(StringComparer.OrdinalIgnoreCase);

    public static OpenMap? OpenOf(string character) => Open.GetValueOrDefault(character);

    /// <summary>The open map of the character when an instance of the area <paramref name="hash"/> made with
    /// <paramref name="seed"/> (Auth's) is its own, else null. Each run has a seed of its own (<see cref="Activate"/>), which an
    /// instance made after the first expired keeps: an older map of the same area is not the open one.</summary>
    public static OpenMap? RunIn(string character, ushort hash, uint seed) =>
        OpenOf(character) is { } m && m.Hash == hash && m.Seed == seed ? m : null;

    /// <summary>The seed of a node's map instance: from the Atlas seed and the node, never 0 (a 0 seed asks Auth for no
    /// new instance).</summary>
    public static uint MapSeed(uint atlasSeed, int node, int run = 0)
    {
        uint h = unchecked(atlasSeed * 0x9e3779b1u ^ (uint)node * 0x85ebca6bu ^ (uint)run * 0xc2b2ae35u);
        return h == 0 ? 1 : h;
    }

    static int _runs;

    /// <summary>How many seeds <see cref="PickSeed"/> tries for a map the generator stops on.</summary>
    public const int SeedTries = 5;

    /// <summary>Why the character cannot run a node now; null when it can.</summary>
    public static string? WhyNot(string character, int node)
    {
        if (StateOf(character) is not { } state) return "the Atlas is not loaded";
        if (state.Layout.At(node) is not { } n) return $"no node {node}";
        if (!state.CanRun(node)) return state.IsCompleted(node) ? $"node {node} is completed" : $"node {node} is not revealed";
        return Poe2Areas.ById(n.Area) is { Town: false } ? null : $"{n.Area} is not a served map";
    }

    /// <summary>The seed of a node's next run, the server's choice: with <paramref name="generates"/> (area, seed) the first of
    /// <see cref="SeedTries"/> whose level this server can make, 0 when it can make none. Making a level takes its time: not
    /// under a session's lock.</summary>
    public static uint PickSeed(string character, int node, Func<string, uint, bool>? generates)
    {
        if (StateOf(character) is not { } state || state.Layout.At(node) is not { } n) return 0;
        for (int i = 0; i < SeedTries; i++)
        {
            uint seed = MapSeed(state.Seed, node, Interlocked.Increment(ref _runs));
            if (generates?.Invoke(n.Area, seed) != false) return seed;
        }
        return 0;
    }

    /// <summary>Opens node <paramref name="node"/> of the character's Atlas with a waystone's run (replacing a map opened
    /// before), or null with the reason when the node cannot be run. The <paramref name="seed"/> is <see cref="PickSeed"/>'s
    /// (null: any), so that a generator feature not ported, or a boss without a place, does not cost the
    /// <paramref name="waystone"/>, which the map notes (<see cref="GiveBack"/>).</summary>
    public static (OpenMap? Map, string? Why) Activate(string character, int node, Poe2Waystones.MapRun run,
        Func<OpenMap, Poe2MapEncounter?>? prepare = null, Func<OpenMap, bool>? commitCost = null, SavedItem? waystone = null, uint? seed = null)
    {
        if (WhyNot(character, node) is { } refused) return (null, refused);
        var state = StateOf(character)!;
        var previous = OpenOf(character);
        string area = state.Layout.At(node)!.Area;
        uint picked = seed ?? PickSeed(character, node, null);
        if (picked == 0) return (null, $"this server cannot make {area} so that it can be completed yet");
        // Each activation owns a distinct run, even when two waystones have identical rolls.
        var map = new OpenMap(node, area, Poe2Areas.ById(area)!.Hash, run with { }, picked, Waystone: waystone);
        // Only publish a successful roll. A refusal cannot replace existing portals, spend a stone or mark the node.
        if (prepare is not null)
        {
            if (prepare(map) is not { } encounter) return (null, "the map could not be generated");
            if (encounter.Failure(area) is { } why) return (null, why);
            map = map with { Encounter = encounter };
        }
        lock (state.Gate)
        {
            // Do not hold the progress lock during generation, or let a late roll replace a newer run.
            if (!ReferenceEquals(previous, OpenOf(character)) || !state.CanRun(node))
                return (null, "the active map or node changed during preparation");
            // Only the winner may charge the inventory. Keep the old run visible until Auth acknowledges the write.
            if (commitCost is not null && !commitCost(map)) return (null, "waystone save unconfirmed");
            Open[character] = map;
            return (map, null);
        }
    }

    /// <summary>Takes a portal into the character's open map: the map (its instance to enter, 0 for a new one), or null when none
    /// is open, or not <paramref name="expected"/>'s. Entries are not counted (the class's remarks). A return
    /// <paramref name="fromTown"/> closes that town portal.</summary>
    public static OpenMap? TakePortal(string character, Poe2Waystones.MapRun? expected = null,
        (string? Owner, Poe2TownPortals.Open Portal)? fromTown = null)
    {
        if (!States.TryGetValue(character, out var state)) return null;
        lock (state.Gate)
        {
            if (!Open.TryGetValue(character, out var map) || expected is not null && !ReferenceEquals(expected, map.Run)) return null;
            // A return click must win the original cast of this run.
            if (fromTown is { } back && (!ReferenceEquals(back.Portal.FromMap?.Run, map.Run)
                || back.Portal.Area != map.Hash || map.Instance == 0 || back.Portal.Instance != map.Instance
                || !Poe2TownPortals.Close(back.Owner, back.Portal))) return null;
            return map;
        }
    }

    /// <summary>The character is in an instance of its open map: the portals lead there. A second instance with the run's own seed
    /// only exists because the first expired (Auth gives the same one otherwise): it takes its place, and the run's town portal
    /// leads to it. Null when that is not the open map.</summary>
    public static OpenMap? Entered(string character, ushort hash, uint seed, ulong instance)
    {
        if (instance == 0 || !States.TryGetValue(character, out var state)) return null;
        lock (state.Gate)
        {
            if (RunIn(character, hash, seed) is not { } map) return null;
            if (map.Instance == instance) return map;
            if (map.Instance != 0) Poe2TownPortals.Follow(character, map.Run, instance);
            return Open[character] = map with { Instance = instance };
        }
    }

    /// <summary>The character's open map's objective is done: its node is completed on the Atlas. Returns the nodes it
    /// reveals (empty when none), or null when <paramref name="expected"/> is not the open map's run or it was completed already.</summary>
    public static IReadOnlyList<int>? Complete(string character, Poe2Waystones.MapRun expected)
    {
        if (!States.TryGetValue(character, out var state)) return null;
        lock (state.Gate)
        {
            if (!Open.TryGetValue(character, out var map) || !ReferenceEquals(expected, map.Run) || map.Completed)
                return null;
            var revealed = state.Complete(map.Node);
            Open[character] = map with { Completed = true };
            return revealed ?? [];
        }
    }

    /// <summary>Closes the run with <paramref name="seed"/>, which cannot be completed, and returns the waystone spent on it: once,
    /// and null when that run is not the open map, is completed or has none noted.</summary>
    public static SavedItem? GiveBack(string character, uint seed)
    {
        if (!States.TryGetValue(character, out var state)) return null;
        lock (state.Gate)
            return OpenOf(character) is { Completed: false, Waystone: { } waystone } map && map.Seed == seed
                && Open.TryRemove(character, out _) ? waystone : null;
    }

    /// <summary>Closes the character's open map (its portals are gone).</summary>
    public static void Close(string character)
    {
        if (States.TryGetValue(character, out var state))
            lock (state.Gate) Open.TryRemove(character, out _);
    }

    /// <summary>Forgets every character's state and open map, as a restart does (tests).</summary>
    public static void Reset()
    {
        States.Clear();
        Open.Clear();
        Layouts.Clear();
        Interlocked.Exchange(ref _runs, 0);
    }
}
