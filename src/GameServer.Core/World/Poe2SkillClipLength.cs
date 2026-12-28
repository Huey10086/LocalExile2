namespace GameServer.Core.World;

/// <summary>
/// The bosses whose skills say one by one that their action lasts as long as its clip. Monster.ot sets
/// action_attack_or_cast_time_uses_animation_length for every monster; the .ot of Count Geonor's human form and of Tavakai put it back to 0
/// ("this breaks the shapeshift skill timing so get rid of it", BaronHumanForm.ot), and the stat sets of their skills have it again as a flag, all but
/// the Count's change back from the wolf. The client does not take the flag from the set by itself: the skill's record has to carry the stat and the virtual one
/// made of it, as the dodge roll's does (<see cref="Protocol.Instance.InstanceSessionPoe2.UsesAnimationLengthStat"/>). Without them the Count's
/// slam, a clip of 5.13 s, was played in 0.98 s (recorded 2026-12-27), and its crack, which hangs on his root, turned with him as he went on.
/// </summary>
public static class Poe2SkillClipLength
{
    /// <summary>env <c>Game_POE2_SKILL_CLIP_LENGTH</c>, on unless "0" (the records and the server's times together).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SKILL_CLIP_LENGTH") != "0";

    public const string Flag = "action_attack_or_cast_time_uses_animation_length";

    // By variety: the animation keys that its skills play without the flag. (The data's own list is checked by SkillClipLengthPoe2Tests.)
    static readonly Dictionary<string, string[]> Bosses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Monsters/Baron/BaronBossHumanForm"] = ["SpellBuffCold"],
        ["Metadata/Monsters/Baron/BaronBossHumanFormMap"] = ["SpellBuffCold"],
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss"] = [],
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3"] = [],
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_Map"] = [],
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3Map"] = [],
    };

    /// <summary>Whether the variety is one of them.</summary>
    public static bool Has(string varietyId) => Bosses.ContainsKey(varietyId);

    /// <summary>Whether the variety's action that plays this animation key lasts as long as its clip by the skill's own flag.</summary>
    public static bool Of(string varietyId, string key) =>
        Enabled && Bosses.TryGetValue(varietyId, out var not) && !not.Contains(key, StringComparer.Ordinal);

    /// <summary>A boss skill's record stats with the two that make the client play its clip at its own length, in ascending order.</summary>
    public static IReadOnlyList<(uint Key, int Value)> WithLength(string varietyId, string[]? flags, IReadOnlyList<(uint Key, int Value)> stats)
    {
        if (!Enabled || !Protocol.Poe2Build.Is100 || !Has(varietyId) || flags?.Contains(Flag, StringComparer.Ordinal) != true) return stats;
        (uint Key, int Value)[] both = [(Protocol.Instance.InstanceSessionPoe2.UsesAnimationLengthStat, 1), (Protocol.Instance.InstanceSessionPoe2.VirtualUsesAnimationLengthStat, 1)];
        return [.. stats.Where(s => both.All(l => l.Key != s.Key)).Concat(both).OrderBy(s => s.Key)];
    }
}
