using System.Text.Json;
using GameServer.Core.Protocol;

namespace GameServer.Core.World;

/// <summary>
/// The world-map seed the area message carries (S→C 0x1e, <c>AreaInstancePoe2.WorldMapSeed</c>), one per character and instance.
/// The 1.0.1 client keeps one explored map file per area and area seed, with no character or instance in it, and takes it
/// back only when this number is the one it was saved with (<c>0x141404bf0</c>). So a new
/// instance or another character gets another number (unexplored) and a rejoin gets the same one (still explored). A town
/// goes by the character alone: it stays explored for it, as the client's own key for towns intends.
/// <para>The number also seeds the act's world map, which decides an area's exits. Only the numbers that give the same
/// pins and exits as 0 are used (<see cref="Pool"/>), so the layouts stay the ones the server has always sent.
/// RealWorldPoe2TestsMapNumbers compares all with 0 on the 1.0.1 files. The client's map screen draws every act by the current area's number, so pins of
/// another act can sit elsewhere there.</para>
/// <para>The client's file outlives the servers, so what was handed out is kept on disk.</para>
/// </summary>
public sealed class Poe2MapChecks
{
    /// <summary>Who got a number: the character and, outside towns, the instance.</summary>
    public sealed record Given(uint Seed, string Key);

    // k of the seeds k << 19: the client's picks among up to 8 use the low 19 bits only.
    // The same pins and exits as seed 0 in acts 1, 3, 5, 6 and 10 (the endgame), all at once.
    static readonly int[] Common =
    [
        20, 30, 41, 63, 83, 126, 143, 171, 182, 207, 233, 246, 252, 296, 299, 303, 326, 336, 344, 353, 359, 384, 414,
        434, 458, 468, 548, 569, 585, 594, 596, 618, 629, 647, 650, 659, 672, 686, 698, 710, 719, 756, 767, 774, 779,
        785, 804, 899, 911, 921, 933, 965, 971, 972, 974, 981, 990, 999, 1064, 1073, 1091, 1095, 1100, 1109, 1124,
        1125, 1142, 1164, 1194, 1196, 1232, 1236, 1272, 1284, 1332, 1347, 1374, 1394, 1407, 1445, 1506, 1532, 1562,
        1572, 1584, 1598, 1605, 1607, 1640, 1652, 1688, 1703, 1719, 1728, 1736, 1748, 1787, 1806, 1814, 1896, 1901,
        1907, 1910, 1911, 1916, 1949, 1977, 1986, 2010, 2018, 2055, 2060, 2066, 2081, 2112, 2145, 2219, 2246, 2250,
        2252, 2285, 2303, 2321, 2378, 2385, 2423, 2427, 2441, 2478, 2483, 2484, 2495, 2520, 2523, 2537, 2562, 2571,
        2583, 2597, 2607, 2627, 2648, 2672, 2702, 2724, 2732, 2739, 2741, 2747, 2748, 2756, 2819, 2822, 2880, 2895,
        2901, 2915, 2945, 2957, 2960, 2963, 3023, 3057, 3086, 3089, 3116, 3119, 3179, 3182, 3195, 3201, 3224, 3231,
        3236, 3251, 3302, 3311, 3324, 3329, 3356, 3374, 3383, 3390, 3449, 3464, 3488, 3489, 3495, 3504, 3525, 3539,
        3549, 3588, 3590, 3603, 3621, 3623, 3633, 3671, 3696, 3701, 3705, 3750, 3770, 3789, 3815, 3830, 3833, 3872,
        3926, 3962, 4004, 4005, 4016, 4038, 4061, 4076, 4155, 4181, 4184, 4209, 4227, 4296, 4313, 4325, 4376, 4395,
        4416, 4419, 4491, 4493, 4515, 4521, 4533, 4535, 4547, 4560, 4566, 4584, 4592, 4598, 4608, 4656, 4659, 4661,
        4667, 4692, 4694, 4730, 4734, 4737, 4754, 4803, 4830, 4847, 4881, 4941, 4973, 4995, 5003, 5013, 5030, 5070,
        5085, 5126, 5135, 5187, 5247, 5303, 5321, 5337, 5387, 5411, 5433, 5453, 5463, 5465, 5475, 5489, 5507, 5511,
        5583, 5759, 5763, 5777, 5843, 5889, 5901, 5915, 5979, 6077, 6119, 6261, 6279, 6305, 6311, 6317,
    ];

    // Acts 2 and 4 have few such numbers of their own, so 0 is used there too.
    static readonly int[] Act2 = [0, 2392, 4847, 7437], Act4 = [0, 2552, 5819];

    /// <summary>The world-map seeds that leave the act's areas as seed 0 makes them.</summary>
    public static IReadOnlyList<uint> Pool(int act) =>
        [.. (act switch { 2 => Act2, 4 => Act4, 1 or 3 or 5 or 6 or 10 => Common, _ => [0] }).Select(k => (uint)k << 19)];

    /// <summary>The numbers were worked out on the 1.0.1 client; Game_POE2_MAP_PER_INSTANCE=0 sends 0 again.</summary>
    public static bool Enabled { get; } = Poe2Build.Is101 && Environment.GetEnvironmentVariable("Game_POE2_MAP_PER_INSTANCE") != "0";

    readonly string? _path;
    readonly Action<string>? _log;
    readonly object _lock = new();
    // By area id, the least recently entered first. A number is in the list once.
    readonly Dictionary<string, List<Given>> _areas = [];

    /// <param name="path">Where the numbers are kept (null: in memory only).</param>
    public Poe2MapChecks(string? path = null, Action<string>? log = null)
    {
        (_path, _log) = (path, log);
        if (path is null || !File.Exists(path)) return;
        try { _areas = JsonSerializer.Deserialize<Dictionary<string, List<Given>>>(File.ReadAllText(path)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log?.Invoke($"explored map numbers not read ({e.Message}); starting over");
        }
    }

    /// <summary>The number for a character entering an instance. <paramref name="created"/> tells instances apart across
    /// Auth restarts, which start the ids at 1 again.</summary>
    public uint For(Poe2Areas.Area area, string character, ulong instance, long created)
    {
        var pool = Pool(area.Act);
        if (pool.Count < 2) return 0;
        string key = area.Town ? character : $"{character}/{instance}/{created}";
        lock (_lock)
        {
            // The files saved before this existed carry 0, so 0 counts as given to nobody known.
            if (!_areas.TryGetValue(area.Id, out var given)) _areas[area.Id] = given = [new(0, "")];
            int at = given.FindIndex(g => g.Key == key);
            Given mine;
            if (at >= 0) mine = given[at];
            else
            {
                // A number nobody has, else the one entered longest ago: never the last one, which the file has.
                uint? free = pool.Where(s => given.All(g => g.Seed != s)).Select(s => (uint?)s).FirstOrDefault();
                at = free is null ? given.FindIndex(g => pool.Contains(g.Seed)) : -1;
                mine = new(free ?? given[at].Seed, key);
            }
            if (at >= 0) given.RemoveAt(at);
            given.Add(mine);
            Save();
            return mine.Seed;
        }
    }

    void Save()
    {
        if (_path is null) return;
        try
        {
            if (Path.GetDirectoryName(_path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_areas));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"explored map numbers not saved ({e.Message})");
        }
    }
}
