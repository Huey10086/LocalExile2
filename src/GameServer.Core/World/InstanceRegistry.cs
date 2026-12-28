namespace GameServer.Core.World;

/// <summary>
/// The live area instances of the official-client servers (Auth hands out tickets for them, Gateway serves them).
/// Rules (as on the official servers):
/// <list type="bullet">
/// <item>Each league shares one town instance. A capture tour can request a private layout with another seed.</item>
/// <item>Other areas can have any number of instances. A plain area transition click joins the character's previous live instance of
/// that area, else creates one; the instance chooser (Ctrl+click on an area transition) lists them and can create a new one.</item>
/// <item>An instance is kept after its last player leaves for a time of its own (<see cref="AreaInstanceState.Lifetime"/>), then
/// it is gone; a town is recreated on the next entry. The time is drawn once, when the instance is made, from 8 to 15 minutes: the
/// 1.0 client's ClientStrings row 785, "Instances stay open for 8-15 minutes". How the game spreads it within the range is not
/// known: the even spread is this server's choice. A client log of the official game agrees with the range: of its returns to a
/// campaign area, nearly all within 8 minutes found the same level, most between 8 and 15, few between 15 and 20 and none later.</item>
/// </list>
/// Thread-safe. Time comes from <see cref="TimeProvider"/> so tests can move it.
/// </summary>
public sealed class InstanceRegistry(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _lock = new();
    private readonly Random _random = ServerRandom.Create();   // under the lock
    private readonly Dictionary<ulong, AreaInstanceState> _instances = [];
    // By the character's id where the caller gives one: a deleted character's name can be taken again.
    private readonly Dictionary<(string Character, string League, ushort Area), ulong> _last = [];
    private ulong _nextId = 1;

    /// <summary>The number of the first instance. The client is told each instance's number (0x1e): an Auth that takes over from
    /// another under a client that stays open goes on where that one ended (Game_POE2_FIRST_INSTANCE).</summary>
    public ulong FirstId { init => _nextId = Math.Max(1, value); }

    /// <summary>The range of an instance's lifetime (ClientStrings row 785).</summary>
    public static readonly TimeSpan ShortestLifetime = TimeSpan.FromMinutes(8), LongestLifetime = TimeSpan.FromMinutes(15);

    /// <summary>One lifetime for every new instance (tests); null: each its own from the range.</summary>
    public TimeSpan? Lifetime { get; init; }

    /// <summary>Areas that are towns (WorldAreas.IsTown), by HASH16.</summary>
    public IReadOnlySet<ushort> Towns { get; init; } = Poe2Areas.Towns.Select(t => t.Hash).ToHashSet();

    public bool IsTown(ushort area) => Towns.Contains(area);

    /// <summary>New non-town instances can pin a seed for reproducible generation. Towns use 1.</summary>
    public Func<ushort, uint>? SeedFor { get; init; }

    /// <summary><see cref="SeedFor"/> from Auth's environment: <paramref name="fixedSeed"/> (Game_SEED) for every area when it
    /// names one; else with <paramref name="random"/> (Game_POE2_RANDOM_SEEDS) "1" a seed of its own per new instance, as in
    /// the game (<paramref name="source"/>; the registry asks under its lock); else 1. Off by default: a layout that differs from the
    /// client's does not stop the generator, and few areas are compared with the client beyond seed 1.</summary>
    public static Func<ushort, uint> SeedRule(string? fixedSeed, string? random, Random source)
    {
        if (uint.TryParse(fixedSeed, out uint seed) && seed != 0) return _ => seed;
        if (random != "1") return _ => 1;
        return _ => (uint)source.NextInt64(1, 1L + uint.MaxValue);
    }

    /// <summary>A character's quest flags, read when it creates an instance (<see cref="AreaInstanceState.QuestFlags"/>).</summary>
    public Func<string, IReadOnlyCollection<string>?>? QuestFlagsOf { get; init; }

    /// <summary>The instance a character enters for <paramref name="area"/> without choosing: the town's single instance,
    /// else the character's previous live instance of that area, else a new one. With <paramref name="seed"/> (a login back to
    /// the area left) the instance has that seed, also when the one left is gone. <paramref name="identity"/> is the
    /// character's id (null: its name): a new character does not go on in the instance of a deleted one of its name.</summary>
    public AreaInstanceState Enter(ushort area, string character, string? league = null, bool solo = false, string? identity = null,
        uint seed = 0)
    {
        lock (_lock)
        {
            Prune();
            if (IsTown(area)) return Join(TownLocked(area, league), character, identity);
            if (_last.TryGetValue(((identity ?? character).ToUpperInvariant(), LeagueKey(league), area), out ulong id)
                && _instances.TryGetValue(id, out var previous) && CanEnter(previous, identity ?? character, league, solo)
                && (seed == 0 || previous.Seed == seed))
                return Join(previous, character, identity);
            return Join(CreateLocked(area, league, solo ? identity ?? character : null, seed, character), character, identity);
        }
    }

    /// <summary>Joins a specific live instance (chooser), or null if it expired. Towns ignore the id (there is only one).</summary>
    public AreaInstanceState? EnterExisting(ulong id, string character, string? league = null, bool solo = false,
        ushort? expectedArea = null, string? identity = null)
    {
        lock (_lock)
        {
            Prune();
            if (!_instances.TryGetValue(id, out var inst) || (expectedArea is { } area && inst.AreaHash != area)
                || !CanEnter(inst, identity ?? character, league, solo)) return null;
            return Join(inst, character, identity);
        }
    }

    /// <summary>Creates and joins a new instance. Towns use the shared layout unless a capture tour
    /// explicitly asks for another seed. The tour's ticket can resolve that layout until it expires.</summary>
    public AreaInstanceState EnterNew(ushort area, string character, string? league = null, bool solo = false, string? identity = null,
        uint seed = 0, bool allowTownSeed = false)
    {
        lock (_lock)
        {
            Prune();
            return Join(IsTown(area) && !(allowTownSeed && seed > 1) ? TownLocked(area, league)
                : CreateLocked(area, league, solo ? identity ?? character : null, seed, character), character, identity);
        }
    }

    /// <summary>The character's client connects to the instance it was assigned: it is in it, also when an earlier connection
    /// had left (a ticket can be used again).</summary>
    public void Arrive(ulong id, string character, string? identity = null)
    {
        lock (_lock)
            if (_instances.TryGetValue(id, out var inst)) Join(inst, character, identity);
    }

    public void Leave(ulong id, string character)
    {
        lock (_lock)
        {
            if (!_instances.TryGetValue(id, out var inst)) return;
            // One who went on to another area left when it was assigned: the connection closing later says nothing new.
            if (inst.Players.Remove(character) && inst.Players.Count == 0) inst.EmptySince = _clock.GetUtcNow();
        }
    }

    /// <summary>Every player leaves every instance, which starts the expiry of the ones they were in: a Gateway that
    /// restarted lost its connections without sending "leave". Returns how many players were removed.</summary>
    public int LeaveAll()
    {
        lock (_lock)
        {
            var now = _clock.GetUtcNow();
            int removed = 0;
            foreach (var inst in _instances.Values.Where(i => i.Players.Count > 0))
            {
                removed += inst.Players.Count;
                inst.Players.Clear();
                inst.EmptySince = now;
            }
            return removed;
        }
    }

    /// <summary>Live instances of an area, newest first.</summary>
    public IReadOnlyList<AreaInstanceState> List(ushort area, string? character = null, string? league = null, bool solo = false,
        string? identity = null)
    {
        lock (_lock)
        {
            Prune();
            return [.. _instances.Values.Where(i => i.AreaHash == area && CanEnter(i, identity ?? character, league, solo))
                .OrderByDescending(i => i.Created)];
        }
    }

    /// <summary>How long until an instance expires: its full lifetime while someone is in it.</summary>
    public TimeSpan TimeLeft(AreaInstanceState inst)
    {
        lock (_lock)
        {
            if (inst.EmptySince is not { } t) return inst.Lifetime;
            var left = inst.Lifetime - (_clock.GetUtcNow() - t);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    public AreaInstanceState? Get(ulong id)
    {
        lock (_lock)
        {
            Prune();
            return _instances.GetValueOrDefault(id);
        }
    }

    private static string LeagueKey(string? league) => string.IsNullOrWhiteSpace(league) ? "STANDARD" : league.Trim().ToUpperInvariant();

    private static bool CanEnter(AreaInstanceState inst, string? character, string? league, bool solo) =>
        !inst.IsTourTown && inst.League == LeagueKey(league) && (inst.IsTown
            || (solo ? string.Equals(inst.SoloOwner, character, StringComparison.OrdinalIgnoreCase)
                : inst.SoloOwner is null));

    private AreaInstanceState TownLocked(ushort area, string? league) =>
        _instances.Values.FirstOrDefault(i => !i.IsTourTown && i.AreaHash == area && i.League == LeagueKey(league)) ?? CreateLocked(area, league);

    private AreaInstanceState CreateLocked(ushort area, string? league, string? soloOwner = null, uint requested = 0, string? creator = null)
    {
        bool town = IsTown(area);
        uint seed = requested != 0 ? requested : town ? 1u : SeedFor?.Invoke(area) ?? (uint)_random.Next(1, int.MaxValue);
        var inst = new AreaInstanceState(_nextId++, area, town, seed, _clock.GetUtcNow(), LeagueKey(league), soloOwner)
        {
            Lifetime = Lifetime ?? ShortestLifetime + _random.NextDouble() * (LongestLifetime - ShortestLifetime),
            QuestFlags = town || creator is null ? null : QuestFlagsOf?.Invoke(creator)?.ToArray(),
        };
        _instances[inst.Id] = inst;
        return inst;
    }

    private AreaInstanceState Join(AreaInstanceState inst, string character, string? identity)
    {
        // A character is in one instance at a time.
        foreach (var other in _instances.Values)
            if (other != inst && other.Players.Remove(character) && other.Players.Count == 0) other.EmptySince = _clock.GetUtcNow();
        inst.Players.Add(character);
        inst.EmptySince = null;
        _last[((identity ?? character).ToUpperInvariant(), inst.League, inst.AreaHash)] = inst.Id;
        return inst;
    }

    private void Prune()
    {
        var now = _clock.GetUtcNow();
        foreach (var inst in _instances.Values.Where(i => i.EmptySince is { } t && now - t >= i.Lifetime).ToList())
        {
            _instances.Remove(inst.Id);
            foreach (var key in _last.Where(kv => kv.Value == inst.Id).Select(kv => kv.Key).ToList()) _last.Remove(key);
        }
    }
}

public sealed class AreaInstanceState(ulong id, ushort areaHash, bool isTown, uint seed, DateTimeOffset created,
    string league = "STANDARD", string? soloOwner = null)
{
    public ulong Id { get; } = id;
    public ushort AreaHash { get; } = areaHash;
    public bool IsTown { get; } = isTown;
    public uint Seed { get; } = seed;
    // A non-default town layout is private to a tour. Ordinary travel and the chooser must never join it.
    internal bool IsTourTown => IsTown && Seed != 1;
    public DateTimeOffset Created { get; } = created;
    /// <summary>Canonical full league identity: Hardcore and SSF variants are separate economies.</summary>
    public string League { get; } = league;
    /// <summary>SSF non-town instances are private to this character, including after leaving and re-entering.</summary>
    public string? SoloOwner { get; } = soloOwner;
    /// <summary>The quest flags its creator had then; null for a town. They set the instance's level for good
    /// (<see cref="Poe2Areas.Area.AtLevel"/>): the official servers' second tomb stayed level 9 on every return
    /// (a client log of the official game), and its monsters are made at that level.</summary>
    public IReadOnlyList<string>? QuestFlags { get; init; }
    /// <summary>How long it is kept after its last player left, the one time for all that lasts as long as the instance.</summary>
    public TimeSpan Lifetime { get; init; }
    /// <summary>When the last player left (expiry starts), or null while someone is in it.</summary>
    public DateTimeOffset? EmptySince { get; internal set; }
    public HashSet<string> Players { get; } = new(StringComparer.OrdinalIgnoreCase);
}
