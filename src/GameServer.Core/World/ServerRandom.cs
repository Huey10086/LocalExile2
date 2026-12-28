namespace GameServer.Core.World;

/// <summary>Where the server's random generators come from when the caller gives none.</summary>
public static class ServerRandom
{
    /// <summary>Makes a session's (a registry's, an area's) generator: the process' shared one. The test projects set a seeded
    /// one once, before any test runs.</summary>
    public static Func<Random> Create { get; set; } = () => Random.Shared;

    /// <summary>A seed made of these numbers, the same in every run (<see cref="HashCode"/> differs from process to process):
    /// FNV-1a over their bytes.</summary>
    public static int Seed(params ReadOnlySpan<ulong> parts)
    {
        uint h = 2166136261;
        foreach (ulong part in parts)
            for (int i = 0; i < 64; i += 8) h = unchecked((h ^ (byte)(part >> i)) * 16777619);
        return unchecked((int)h);
    }
}
