using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameServer.Core.World;

/// <summary>
/// The monsters a room places by a plain named point: the MonsterVarieties Id as the point's name, with or without "force:"
/// (the Terracotta Guardians of the Lost City, the vultures on the walls of the Spires). How each waits comes from
/// data/poe2/room-monsters.json (scripts/re/poe2/room_monsters.py): in the open, in a pose that its ChangeToStance1 ends, or
/// frozen or hidden until it rises (<see cref="Poe2MonsterEmerge"/>). Points with a rare's prefix are not read here.
/// </summary>
public sealed class Poe2RoomMonsters
{
    /// <summary>Poe2MonsterEmerge's entry, or why the point is left out: an ally, a marker, a boss, a scene that is not served.</summary>
    public sealed record Entry(string? LeftOut = null, string? Action = null, int Hash16 = 0, ushort SkillId = 0, bool Hidden = false,
        string? Via = null, string? State = null, bool OnTransition = false, string? Clip = null, int? EmergeMs = null, bool Dead = false)
    {
        /// <summary>How it waits; null when it stands in the open.</summary>
        [JsonIgnore]
        public Poe2MonsterEmerge.Entry? Wait => Via is null ? null : new(Action, Hash16, SkillId, Hidden, Via, State, OnTransition, Clip, EmergeMs);
    }

    /// <summary>A point that places nothing, and why.</summary>
    public sealed record Dropped(string Variety, string Reason);

    public const string DefaultPath = "data/poe2/room-monsters.json";

    /// <summary>On unless Game_POE2_ROOM_MONSTERS=0.</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("Game_POE2_ROOM_MONSTERS") != "0";

    /// <summary>Which of those that wait asleep are placed: none, those the real client was seen waking, or all.</summary>
    public enum Sleeping { None, Seen, All }

    /// <summary>Game_POE2_ROOM_SLEEPERS: 0 places none, seen only those the real client was seen waking (<see cref="SeenWaking"/>); without it every one.</summary>
    public static Sleeping Sleepers => SleepersOf(Environment.GetEnvironmentVariable("Game_POE2_ROOM_SLEEPERS"));

    public static Sleeping SleepersOf(string? value) => value switch { "0" => Sleeping.None, "seen" => Sleeping.Seen, _ => Sleeping.All };

    /// <summary>Statues that stand in sight and break loose (their Transitionable and the action Emerge): seen right in the real client on
    /// 2026-12-27, the Terracotta Guardians of G2_3. The poses that ChangeToStance1 ends (cultists at prayer, the vultures on the walls,
    /// the vases) and those hidden until they rise were not.</summary>
    public static bool SeenWaking(Entry entry) => entry is { Via: "transitionable", Hidden: false };

    private readonly Dictionary<string, Entry> _byVariety;

    public Poe2RoomMonsters(IReadOnlyDictionary<string, Entry> byVariety) => _byVariety = new(byVariety, StringComparer.OrdinalIgnoreCase);

    public int Count => _byVariety.Count;

    public Entry? Find(string variety) => _byVariety.GetValueOrDefault(variety);

    /// <summary>Whether a room's object is a monster that waits (the Undercroft's urns, the Oathsworn at prayer): it is placed as those of the points are.</summary>
    public bool Waits(Poe2Areas.PlacedObject o) => Find(o.Type)?.Wait is { Emerges: true };

    /// <summary>The variety a point's name places as an ordinary monster, or null.</summary>
    public static string? VarietyOf(string point)
    {
        string name = point.StartsWith("force:", StringComparison.Ordinal) ? point["force:".Length..] : point;
        return name.StartsWith("Metadata/Monsters/", StringComparison.Ordinal) ? name : null;
    }

    /// <summary>The monsters among a level's points, each once on its cell, and what is left out. <paramref name="taken"/>: what the
    /// level has already, <paramref name="boss"/>: the varieties their fight places.</summary>
    public (IReadOnlyList<Poe2Areas.PlacedObject> Placed, IReadOnlyList<Dropped> Dropped) In(IEnumerable<Poe2Bosses.RoomPoint> points,
        IEnumerable<(string Variety, int X, int Y)> taken, Func<string, bool> boss, Sleeping sleepers)
    {
        var placed = new List<Poe2Areas.PlacedObject>();
        var dropped = new List<Dropped>();
        var cells = taken.Select(t => (t.Variety.ToUpperInvariant(), t.X, t.Y)).ToHashSet();
        foreach (var p in points)
        {
            if (VarietyOf(p.Name) is not { } variety) continue;
            string? reason = boss(variety) ? "a boss: its fight places it"
                : Find(variety) is not { } entry ? $"not in {DefaultPath} (scripts/re/poe2/room_monsters.py)"
                : entry.LeftOut ?? (entry.Wait is { Emerges: true } && !(sleepers == Sleeping.All || sleepers == Sleeping.Seen && SeenWaking(entry))
                    ? "waits asleep (Game_POE2_ROOM_SLEEPERS)" : null);
            if (reason is not null) dropped.Add(new(variety, reason));
            else if (cells.Add((variety.ToUpperInvariant(), p.X, p.Y))) placed.Add(new(variety, null, null, p.X, p.Y, p.Angle));
        }
        return (placed, dropped);
    }

    /// <summary>The table from <paramref name="path"/>; empty without the file.</summary>
    public static Poe2RoomMonsters Load(string path = DefaultPath) => new(File.Exists(path)
        ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? []
        : []);
}
