using System.Collections.Concurrent;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The large tables of the monsters and bosses, each file read once in a test program: the clips alone are 14 MB, and hundreds of cases read them
/// anew. Nothing writes into a loaded table, and the Gateway shares them between areas in the same way. A file that changes is read again.</summary>
static class TablesPoe2
{
    static readonly ConcurrentDictionary<(Type Kind, string Path, DateTime Written, long Length), Lazy<object>> Read = new();

    static T Of<T>(string path, Func<string, T> load) where T : class
    {
        var file = new FileInfo(path);
        return file.Exists ? (T)Read.GetOrAdd((typeof(T), file.FullName, file.LastWriteTimeUtc, file.Length), _ => new(() => load(path))).Value : load(path);
    }

    public static Poe2AnimationClips Clips(string path) => Of(path, Poe2AnimationClips.Load);
    public static Poe2MonsterSkills Skills(string path) => Of(path, Poe2MonsterSkills.Load);
    public static Poe2Bosses Bosses(string path) => Of(path, Poe2Bosses.Load);
    public static IReadOnlyDictionary<string, Poe2BossesLate.Boss> Late(string path) => Of(path, Poe2BossesLate.Load);
    public static IReadOnlyDictionary<string, Poe2Monsters.Variety> Varieties(string path) => Of(path, Poe2Monsters.Load);
    public static Poe2HitTypes HitTypes(string path) => Of(path, Poe2HitTypes.Load);
}
