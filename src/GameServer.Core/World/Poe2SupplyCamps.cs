using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The camps of the league "Conquerors of Wraeclast" in the campaign areas, from data/poe2/supply-camps.json
/// (scripts/re/poe2/supply_camps.py). Only in a world of that league (<see cref="Poe2MapWorld.League"/> 57).
/// <list type="bullet">
/// <item><b>Where</b>: a room line <c>GenericGuardWerewolfSpawner</c> (server_only) is a supply camp, and the line its room links to it as
/// "main_chest" is the place of <see cref="ChestType"/>. The Red Vale's <c>G1_5SkeletonCountGuardCamp</c> is a camp without a chest of its own.</item>
/// <item><b>Who</b>: the two packs of the area's ConquerorsHumanPacksPerArea row, its guards and the natives they fight. Recorded on the
/// official server (once, 2026-12-27, build 1.0.1): the kinds and numbers of three supply camps and of the Red Vale's other camp are those of the rows.</item>
/// <item><b>Rarity</b>: where the natives' row names an additional monster, it came as the rare of its pack in five of ten supply camps (28 and
/// 27 Dec; the row that names none had no rare): <see cref="RareChance"/>. The guards were magic once and normal once, the other camp's two packs normal: these are rolled as any pack
/// of the area (ours), but never rare.</item>
/// <item><b>Places</b>: up to <see cref="Spread"/> cells from the spawner, the rare within <see cref="RareSpread"/>: the farthest recorded. How they
/// are spread within that is ours (evenly).</item>
/// <item><b>The chest</b> cannot be clicked until its state <c>unlocked</c> is 1 (SuppliesChestBase.ot). Recorded: opened within three seconds
/// of the last death in three of three. That it unlocks with the death of the camp's last monster is ours.</item>
/// <item><b>The small chest</b> stood at one of the room's two "small_chest" places in four of twelve camps (<see cref="SmallChestChance"/>), magic
/// in all four.</item>
/// </list>
/// Not built: the two sides do not fight each other as they did there, Varek does not come to the Mud Burrow's camp after the fight, and the
/// league's own supplies are not counted.
/// </summary>
public static class Poe2SupplyCamps
{
    public const string DefaultPath = "data/poe2/supply-camps.json";

    /// <summary>Env <c>Game_POE2_SUPPLY_CAMPS</c>, on unless "0".</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPLY_CAMPS") != "0";

    /// <summary>The league that has them.</summary>
    public const byte League = 57;

    public const string SupplySpawner = "Metadata/Terrain/Leagues/Conquerors/Encounters/Supplies/GenericGuardWerewolfSpawner";
    public const string SkeletonCamp = "Metadata/Terrain/Leagues/Conquerors/Encounters/Act1/G1_5SkeletonCountGuardCamp";
    public const string ChestType = "Metadata/Chests/Conquerors/SuppliesChestCampaign";

    /// <summary>The chance in percent of a camp's rare and of its small chest (above), and how much more life the rare has where guards fight its
    /// pack: 10.4 times the normal monster's in three of three camps with guards (406, 406, 458), 8.0 in two of two without. Recorded on the
    /// official server, 28 and 27 Dec, 1.0.1, monster levels 4 to 13. Where the factor comes from is not known.
    /// <c>Game_POE2_SUPPLY_CAMP_ODDS=0</c>: the rare always, no factor, no small chest.</summary>
    public const int RareChance = 50, SmallChestChance = 33;
    public const double RareLifeBesideGuards = 1.3;
    public static bool Odds { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPLY_CAMP_ODDS") != "0";
    public const string SmallChestType = "Metadata/Chests/Conquerors/SmallChest";

    /// <summary>How far from the spawner the farthest monster stood, and the farthest rare (cells; recorded).</summary>
    public const int Spread = 29, RareSpread = 8;

    /// <summary>A camp of a level: its spawner and the place of its chest.</summary>
    public sealed record Place(Poe2Areas.PlacedObject Spawner, Poe2Areas.PlacedObject? Chest)
    {
        /// <summary>The places of its small chest: one of them, or none (<see cref="SmallChestOf"/>).</summary>
        public IReadOnlyList<Poe2Areas.PlacedObject> Small { get; init; } = [];
    }

    /// <summary>The packs of a camp, either of which can be missing.</summary>
    public sealed record Packs(Poe2MonsterPacks.Pack? Guards, Poe2MonsterPacks.Pack? Natives);

    public sealed record Table(IReadOnlyDictionary<string, Packs> Areas, Packs? Skeletons)
    {
        public static readonly Table Empty = new(new Dictionary<string, Packs>(), null);

        /// <summary>What the camp of a spawner in an area has, null for a kind or an area without one.</summary>
        public Packs? Of(string area, string spawner) =>
            spawner.Equals(SupplySpawner, StringComparison.OrdinalIgnoreCase) ? Areas.GetValueOrDefault(area)
            : spawner.Equals(SkeletonCamp, StringComparison.OrdinalIgnoreCase) ? Skeletons : null;
    }

    /// <summary>The table, empty without the file.</summary>
    public static Table Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Table.Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        static Poe2MonsterPacks.Pack? Pack(JsonElement of, string side) =>
            of.TryGetProperty(side, out var p) && p.ValueKind == JsonValueKind.Object ? Poe2MonsterPacks.Read(p) : null;
        static Packs Both(JsonElement of) => new(Pack(of, "guards"), Pack(of, "natives"));
        return new(doc.RootElement.GetProperty("areas").EnumerateObject().ToDictionary(a => a.Name, a => Both(a.Value)),
            doc.RootElement.TryGetProperty("skeletonCamp", out var s) ? Both(s) : null);
    }

    /// <summary>Whether a world of this league has camps.</summary>
    public static bool In(byte? league) => Enabled && league == League;

    /// <summary>One monster of a camp before it is made: its pack (0 the guards, 1 the natives) and whether it is that pack's rare.</summary>
    public sealed record Member(Poe2Areas.PlacedObject At, int Pack, bool Rare);

    /// <summary>The monsters of a camp, on open ground that is reached from the spawner.</summary>
    /// <param name="sizeOf">A variety's body size: none starts inside another's body.</param>
    /// <param name="known">Whether the server can make the variety; an additional monster it cannot is left out.</param>
    public static IReadOnlyList<Member> Draw(Place camp, Packs packs, Func<int, int, bool> walkable, int width, int height,
        IReadOnlyList<(int X, int Y)> taken, Func<string, int> sizeOf, Func<string, bool> known, Random random)
    {
        var (x, y) = (camp.Spawner.X, camp.Spawner.Y);
        // Only the ground near the camp: a way round through the whole area is none.
        bool Near(int cx, int cy, int far) => (cx - x) * (cx - x) + (cy - y) * (cy - y) <= far * far;
        var open = Poe2MonsterPacks.Reached((cx, cy) => Near(cx, cy, Spread + 1) && walkable(cx, cy), width, height, (x, y), [], out _);
        var cells = (from cy in Enumerable.Range(y - Spread, 2 * Spread + 1)
                     from cx in Enumerable.Range(x - Spread, 2 * Spread + 1)
                     where Near(cx, cy, Spread) && Poe2MonsterPacks.Open(open, (cx, cy), 1) && !taken.Contains((cx, cy))
                         && (camp.Chest is not { } chest || Math.Max(Math.Abs(chest.X - cx), Math.Abs(chest.Y - cy)) > 2)
                     select (X: cx, Y: cy)).ToList();
        var members = new List<Member>();
        void Add(string variety, int pack, bool rare)
        {
            int size = sizeOf(variety);
            var free = cells.Where(c => (!rare || Near(c.X, c.Y, RareSpread))
                && !members.Any(m => Poe2Bodies.Blocks(c, size, new(m.At.X, m.At.Y, sizeOf(m.At.Type))))).ToList();
            if (free.Count == 0) return;
            var at = free[random.Next(free.Count)];
            members.Add(new(new(variety, null, null, at.X, at.Y, (float)(random.NextDouble() * Math.Tau)), pack, rare));
        }
        // The rare first: its ground is the smallest.
        bool supply = camp.Spawner.Type.Equals(SupplySpawner, StringComparison.OrdinalIgnoreCase);
        if (supply && packs.Natives?.Additional is { Count: > 0 } additional && additional.Where(a => known(a.Variety)).ToList() is { Count: > 0 } possible)
        {
            int roll = random.Next(possible.Sum(a => a.Count));
            if (!Odds || random.Next(100) < RareChance) Add(possible.First(a => (roll -= a.Count) < 0).Variety, 1, true);
        }
        foreach (var (pack, side) in new[] { (packs.Guards, 0), (packs.Natives, 1) })
            if (pack is not null)
                foreach (string variety in Poe2MonsterPacks.Members(pack with { Additional = null }, random)) Add(variety, side, false);
        return members;
    }

    /// <summary>A supply camp's chest, locked; null where the room names no place or the type is not written. Its rarity: magic once and rare
    /// once on the official server, the third not known; by which odds is not known, ours are those of the chests that are one of the two.</summary>
    public static ChestObjectPoe2? ChestOf(Place camp, int number, Poe2Chests.Table table, Random random) =>
        camp.Chest is not { } at || table.Types.GetValueOrDefault(ChestType) is not { } type || !Poe2Chests.Writable(type) ? null
        : Poe2Chests.Of(type, at.X, at.Y, at.Rotation, null, Poe2Chests.RarityOf(type with { Rarity = "MagicOrRare" }, random)) with { Camp = number };

    /// <summary>A camp's small chest, locked like the other, or null.</summary>
    public static ChestObjectPoe2? SmallChestOf(Place camp, int number, Poe2Chests.Table table, Random random)
    {
        if (!Odds || camp.Small.Count == 0 || table.Types.GetValueOrDefault(SmallChestType) is not { } type || !Poe2Chests.Writable(type)
            || random.Next(100) >= SmallChestChance) return null;
        var at = camp.Small[random.Next(camp.Small.Count)];
        return Poe2Chests.Of(type, at.X, at.Y, at.Rotation, null, 1) with { Camp = number };
    }

    /// <summary>The camp's monsters with the life its rare has beside guards.</summary>
    public static IReadOnlyList<Poe2Monster> WithCampLife(IReadOnlyList<Poe2Monster> camp, Packs packs, Func<Poe2Monster, bool> rare) =>
        !Odds || packs.Guards is null ? camp
        : [.. camp.Select(m => rare(m) ? m with { Object = m.Object with { Life = (uint)Math.Floor(m.Object.Life * RareLifeBesideGuards) } } : m)];
}
