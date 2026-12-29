using System.Globalization;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The two inputs besides the area seed that decide which way a campaign area lies and where its exits are:
/// the league (Topologies +0x40; 57 is the Conquerors league's, which has a Clearfell of its own) and the seed of the act's
/// world map. The client reads both from S→C 0x1e, so the server's generation must take the same.
/// <c>Game_POE2_MAP_WORLD=&lt;league&gt;:&lt;world map seed&gt;</c>, for example <c>57:1</c>, which gives the areas that an official
/// 1.0.1 client logged (Agents/docs/re/011-level-generation.md). Unset: no league and seed 0, as before.</summary>
public static class Poe2MapWorld
{
    static readonly (byte? League, uint Seed) Chosen = Parse(Environment.GetEnvironmentVariable("Game_POE2_MAP_WORLD"));

    public static byte? League => Chosen.League;
    public static uint Seed => Chosen.Seed;
    public static bool Set => Chosen.League is not null || Chosen.Seed != 0;

    /// <summary>The world map seed to send: the chosen one, which the server's levels are made with, else <paramref name="own"/>
    /// (the character's own number, <see cref="World.Poe2MapChecks"/>).</summary>
    public static uint SeedOr(uint own) => SeedOr(own, Chosen);

    internal static uint SeedOr(uint own, (byte? League, uint Seed) chosen) => chosen.League is null && chosen.Seed == 0 ? own : chosen.Seed;

    const byte Conquerors = 57;

    /// <summary>The supply camp of the Conquerors league in an area: the culture that picks it (ContentCultures +0x54's number,
    /// 1341 Ezomyte) and the terrain feature it stands for (ConquerorsTerrainFeatures; an area with one of its own in its place is the
    /// generator's to know, Poe2LeagueFeatures.InArea). (0, null) for none. The areas of Act 1 with a chance for the league's feature
    /// (WorldAreaLeagueChances +0x74, 100 or 0): of those, the ten recorded on the official server (28 Dec, 1.0.1) had it, and the four
    /// recorded without a chance had not. The later acts have the chance too, but which culture the server gives them is not known.
    /// <c>Game_POE2_SUPPLY_CAMP_AREAS=0</c>: the Red Vale only.</summary>
    public static (ushort Culture, string? Feature) SiteOf(string? area) => SiteOf(area, League);

    internal static (ushort Culture, string? Feature) SiteOf(string? area, byte? league) =>
        league == Conquerors && area is not null && (EveryCampArea ? CampAreas.Contains(area) : area == "G1_5") ? ((ushort)1341, "ConquerorsSuppliesEzomyte") : ((ushort)0, null);

    static readonly bool EveryCampArea = Environment.GetEnvironmentVariable("Game_POE2_SUPPLY_CAMP_AREAS") != "0";

    /// <summary>Act 1's areas whose WorldAreaLeagueChances row has 100 at +0x74.</summary>
    public static readonly IReadOnlySet<string> CampAreas = new HashSet<string>
        { "G1_5", "G1_6", "G1_7", "G1_8", "G1_9", "G1_10", "G1_11", "G1_12", "G1_13_1", "G1_13_2", "G1_14", "G1_15" };

    /// <summary>"57:1" as (57, 1); (null, 0) for nothing. Anything else is an error: a client and a server that disagree
    /// about the level are worse than a server that does not start.</summary>
    public static (byte? League, uint Seed) Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (null, 0);
        var parts = value.Split(':');
        if (parts.Length == 2 && byte.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out byte league)
            && uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint seed)) return (league, seed);
        throw new FormatException($"Game_POE2_MAP_WORLD is <league>:<world map seed>, not \"{value}\"");
    }
}
