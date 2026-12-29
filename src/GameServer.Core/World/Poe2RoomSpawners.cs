using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Monsters a room's own spawner object brings (the object is server_only: a name, a place, an angle). Which one, how many and by which action is the
/// client's own table, <c>Data/Balance/TableMonsterSpawners</c> (a row per spawner type and area level: Agents/docs/poe2-tile-objects.md). The Mud Burrow's
/// <c>MudGolemSpawnerBase&lt;clip&gt;</c>, recorded on the official server (2026-12-27, build 1.0.1): on each of the twelve that came into sight stood one
/// Mud Simulacrum of normal rarity (<see cref="MudGolem"/>), at the spawner's own cell, in the stance whose <c>ChangeToStance1</c> is the clip the
/// spawner's name ends in (<c>01_02</c>: <c>emerge_slam_v01_02</c>), frozen in it (<c>encase_at_start</c>). It came out as she got within 30 cells
/// (seven of seven at 28.2 to 29.7, the nearest she had been before 28.6 to 30.3), in place, for the clip's 3.7 s.
/// <para>The table's other two here, Ogham Village's exploding boars and the scarabs of Keth, name a monster that has no hiding state: it is created only
/// when it comes out (<see cref="Poe2Monster.ComesAfter"/>). The boar's distance is recorded (<see cref="ExplodingPigComesAt"/>); that the scarabs wait for the golems' is inferred.</para>
/// <c>Game_POE2_ROOM_SPAWNERS=0</c> leaves them out.
/// </summary>
public static class Poe2RoomSpawners
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ROOM_SPAWNERS") != "0";

    public const string MudGolem = "Metadata/Monsters/MudGolem/MudGolemWetEncased1";
    public const string MudGolemSpawner = "Metadata/Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase";
    public const int MudGolemRisesAt = 30;

    /// <summary>Ogham Village's burning boar (TableMonsterSpawners row 114, one of each): out of a house's door by its WalkEmergeExplodingPig.</summary>
    public const string ExplodingPig = "Metadata/Monsters/KaruiBoar/ExplosivePigOnFire";
    /// <remarks>Recorded once on the official server (2026-12-28, build 1.0.1): one came as she was 69 cells from its spawner, and five spawners that she
    /// passed at 124 cells or more brought none. The distance is between the two.</remarks>
    public const int ExplodingPigComesAt = 70;
    public const string ExplodingPigSpawner = "Metadata/Terrain/Gallows/Act1/1_13/Objects/ExplodingPigSpawner";

    /// <summary>The scarabs of Keth and the Lost City (row 23, two of each): out of the ground by their Emerge.</summary>
    public const string SmallScarab = "Metadata/Monsters/EtchedBeetles/SmallEtchedBeetleArmoured";
    public const string SmallScarabSpawner = "Metadata/Terrain/Gallows/Act2/2_4/Objects/SmallScarabSpawner";

    // Row 23's 750 ms before the first and 250 to 1250 ms between two (its columns have no names: inferred from their values over the 321 rows).
    private static readonly (double, double)[] ScarabsComeAfter = [(0.75, 0.75), (1.0, 2.0)];

    // MudGolem.act's stances by the clip that ends each, in the file's order (MudGolemWallEncased.ot plays the same clips).
    private static readonly string[] MudGolemClips = ["01_02", "01_06", "02_011", "02_03", "04_01"];

    /// <summary>What a spawner places and from how near it wakes: in a stance (its name and its place among the ACT's), or not there until it comes out,
    /// so many seconds after she came near.</summary>
    public sealed record Spawned(Poe2Areas.PlacedObject Monster, (string Name, byte Number)? Stance, int RisesAt, (double AtLeast, double AtMost)? ComesAfter = null);

    public static IReadOnlyList<Spawned> In(IEnumerable<Poe2Areas.PlacedObject> objects) => [.. objects.SelectMany(Of)];

    /// <summary>The monsters made of them as they wait, each at its own spawner. Left out: one whose data lacks the skill it comes out by.</summary>
    public static IReadOnlyList<Poe2Monster> Waiting(IEnumerable<Spawned> spawned, IEnumerable<Poe2Monster> made)
    {
        var left = spawned.ToList();    // (a spawner may bring two)
        var waiting = new List<Poe2Monster>();
        foreach (var m in made)
        {
            var s = left.First(s => (s.Monster.X, s.Monster.Y) == (m.Object.GridX, m.Object.GridY));
            left.Remove(s);
            if ((s.Stance is null ? Out(m) : Wait) is { } emerge) waiting.Add(m with { Emerge = emerge, WaitStance = s.Stance, RisesAt = s.RisesAt, ComesAfter = s.ComesAfter });
        }
        return waiting;
    }

    private static IEnumerable<Spawned> Of(Poe2Areas.PlacedObject o)
    {
        Poe2Areas.PlacedObject Placed(string variety) => new(variety, null, o.Room, o.X, o.Y, o.Rotation);
        if (o.Type.StartsWith(MudGolemSpawner, StringComparison.OrdinalIgnoreCase))
            return Array.IndexOf(MudGolemClips, o.Type[MudGolemSpawner.Length..]) is >= 0 and var n
                ? [new(Placed(MudGolem), ($"stance{n + 2}", (byte)(n + 1)), MudGolemRisesAt)] : [];
        if (o.Type.Equals(ExplodingPigSpawner, StringComparison.OrdinalIgnoreCase)) return [new(Placed(ExplodingPig), null, ExplodingPigComesAt, (0, 0))];
        if (o.Type.Equals(SmallScarabSpawner, StringComparison.OrdinalIgnoreCase))
            return ScarabsComeAfter.Select(after => new Spawned(Placed(SmallScarab), null, MudGolemRisesAt, after));
        return [];
    }

    /// <summary>How such a monster waits: visible in its stance until its ChangeToStance1.</summary>
    public static Poe2MonsterEmerge.Entry Wait { get; } = new("ChangeToStance1", 5831, 5831, Via: Poe2MonsterEmerge.ViaPose, OnTransition: true);

    // How one that is not there yet comes out: the row's action, the boar's a skill in its own list.
    private static Poe2MonsterEmerge.Entry? Out(Poe2Monster m)
    {
        if (!m.VarietyId.Equals(ExplodingPig, StringComparison.OrdinalIgnoreCase)) return new("Emerge", 16641, 257, Hidden: true, EmergeMs: 833);
        return m.Kit?.WalksOut is { } walk ? new("WalkEmerge", 0, (ushort)walk.SkillId, Hidden: true, EmergeMs: walk.CastMs) : null;
    }
}
