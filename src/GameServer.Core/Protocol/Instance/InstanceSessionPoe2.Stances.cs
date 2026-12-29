using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The ACT stance each monster is in on the client, for its clips' times (<see cref="Poe2AnimationClips.InStance"/>): the one its last
/// ChangeToStance action named. Until then it plays the keys of the stance its type is created in, as before.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a monster's clips are those of the stance it has changed to (env <c>Game_POE2_STANCE_CLIPS</c>, on unless "0").</summary>
    public static bool StanceClips { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STANCE_CLIPS") != "0";

    private readonly Dictionary<Poe2Monster, (string Now, string? Before)> _stances = new(ReferenceEqualityComparer.Instance);

    // The stance the i-th monster has changed to ("stance1": back to the ACT's top level); null: none yet.
    internal string? StanceOf(int i) => _stances.TryGetValue(_monsters[i], out var s) ? s.Now : null;

    // It has been sent a ChangeToStance action: "ChangeToStance3", "ChangeToStance3Immediate", "change_to_stance3" (a skill's active name).
    internal void NoteStance(int i, string? action)
    {
        if (StanceNamed(action) is { } stance && StanceOf(i) != stance) _stances[_monsters[i]] = (stance, StanceOf(i));
    }

    private static string? StanceNamed(string? action)
    {
        foreach (var start in (string[])["ChangeToStance", "change_to_stance"])
            if (action?.StartsWith(start, StringComparison.Ordinal) == true && action.Length > start.Length && char.IsAsciiDigit(action[start.Length]))
                return "stance" + action[start.Length];
        return null;
    }

    /// <summary>Whether a monster is created in the stance its type is made for (env <c>Game_POE2_CREATION_STANCE</c>, on unless "0"). Recorded on the
    /// official server (2026-12-27, 1.0.1): urchins, zombies and all of the Rust King's soldiers stood, walked, rose and died with their own stance's
    /// clips and never with the default one's, where the ACT has both. The clips file always gave the server that stance's times.</summary>
    public static bool CreationStanceTold { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CREATION_STANCE") != "0";

    // The number of the stance a type is created in; 0: the default one. One whose stance is a wait that a ChangeToStance1 of its own ends (a cultist at
    // prayer, a patrol) is created in it only where something here plays that end: a boss's intro, a monster's first sight of her.
    internal byte CreatedStance(string varietyId, bool leaves = false) =>
        CreationStanceTold && AnimationClips.VarietyOf(varietyId) is { StanceNumber: byte n } v && (leaves || !v.Acts.ContainsKey("ChangeToStance1")) ? n : (byte)0;

    // Whether it waits in a pose that its emerge ends (EmergeTick).
    private bool WaitsInPose(int i) => _monsters[i].Emerge is { Emerges: true, Via: Poe2MonsterEmerge.ViaPose } && (i >= _emerge.Length || _emerge[i] != EmergePhase.Risen);

    private byte StanceNumberOf(int i) => _monsters[i].WaitStance is { } wait
        ? CreationStanceTold && WaitsInPose(i) ? wait.Number : (byte)0 : CreatedStance(_monsters[i].VarietyId, _bosses.TryGetValue(i, out var b) ? LeavesItsStance(i, b)
        : WaitsInPose(i) || LeavesItsWait(i) || _monsters[i] is { ComesAt: not null } or { ComesAfter: not null });     // out of its spawner it is in its own stance, no wait

    private bool StandsInItsStance(int i) => StanceNumberOf(i) != 0;

    // Whether a monster that is no boss ends its waiting stance itself when it first turns on her: each of the 116 kinds whose creation stance has a
    // ChangeToStance1 clip declares that basic action (read from their .ot). (Recorded on the official server on 2026-12-27: Clearfell's bridge guards and the Red
    // Vale's Bloom Serpents each played it as they noticed her or a neighbor did, single ones at 41 to 45 cells, and walked when it was over. The two that also have an
    // Emerge, the Dune Lurkers, stay as they were.)
    // A burning pig (ComesAt) keeps its stance, its charge: recorded once (28 Dec 2026, 1.0.1), it ran at 50 to 53 cells a second 0.82 s after it came and
    // played no ChangeToStance1 until its death; ours broke off its first run for it and ran on at 36.
    private bool LeavesItsWait(int i) => BossBasicActions && _monsters[i].ComesAt is null && _monsters[i].Emerge is not { Emerges: true }
        && AnimationClips.VarietyOf(_monsters[i].VarietyId) is { EmergeMs: null } v && v.Acts.ContainsKey("ChangeToStance1");

    // How a waiting stance ends, recorded there: nine single serpents and one of each group at 41.1 to 44.9 cells from her; a neighbor up to 56 cells
    // from the one that noticed her 0.02 to 0.56 s after it, one at 63 not, nor the neighbor of one that was only alerted. The six guards at Clearfell's
    // bridge belong to one encounter: the first at 53.8 cells, the others later by their distance from it at 50 cells a second, to 94 cells.
    private const double WaitNotices = 45, WaitAlerts = 60, WaitAlertedWithin = 0.56, EncounterNotices = 54, EncounterAlertSpeed = 50;
    private const string BridgeGuards = "Metadata/Monsters/Conquerors/Encounters/CourtGuardsClearfell";

    // When a waiting one gets up that another has alerted.
    private readonly Dictionary<int, double> _alertedAt = [];

    // Whether it still stands in the stance that its first sight of her ends.
    private bool StillWaits(int i) => WaitingToEmerge(i) ? WaitsInPose(i) && _monsters[i].RisesAt is null
        : !_bosses.ContainsKey(i) && LeavesItsWait(i) && StandsInItsStance(i) && !_stances.ContainsKey(_monsters[i]);

    private bool OfBridge(int i) => _monsters[i].VarietyId.StartsWith(BridgeGuards, StringComparison.OrdinalIgnoreCase);

    // Whether a waiting monster turns on her now: she is near, or its time after another's alert has come.
    private bool WaitEnds(int i, double toPlayer, double now)
    {
        if (_alertedAt.TryGetValue(i, out double at) && now >= at) return true;
        if (toPlayer > (OfBridge(i) ? EncounterNotices : WaitNotices)) return false;
        var here = MonsterCell(i, now);
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (j == i || _dormant[j] || _monsterLife[j] <= 0 || _alertedAt.ContainsKey(j) || !StillWaits(j) || _monsterStates[j].Aggro || OfBridge(i) != OfBridge(j)) continue;
            double far = Distance(here, MonsterCell(j, now));
            if (OfBridge(i)) _alertedAt[j] = now + far / EncounterAlertSpeed;
            else if (far <= WaitAlerts) _alertedAt[j] = now + _random.NextDouble() * WaitAlertedWithin;
        }
        return true;
    }

    // Each tick, after the monsters decide: one that has turned on her leaves its waiting stance before anything else.
    private IEnumerable<byte[]> LeaveWaits(double now)
    {
        if (!CreationStanceTold) yield break;
        for (int i = 0; i < _monsters.Count; i++)
        {
            var s = _monsterStates[i];
            if (!s.Aggro || s.FreeAt > now || _dormant[i] || _monsterLife[i] <= 0 || _bosses.ContainsKey(i) || WaitingToEmerge(i) || _stances.ContainsKey(_monsters[i])
                || !LeavesItsWait(i) || !StandsInItsStance(i)) continue;
            foreach (var m in PlayBasicAction(i, "ChangeToStance1", now, 0)) yield return m;
        }
    }

    // Whether a boss's fight begins with the way out of his creation stance (BossIntroStanceChange).
    private bool LeavesItsStance(int i, BossState b) => b.Data?.SkillId(IntroStanceEffect) is not null
        || BossBasicActionsPoe2.ForIntro(_monsters[i].VarietyId, CreationStance(i)) is not null;

    // Its object as the client gets it: a body lies in the default stance.
    private byte[] CreationBlob(int i, MonsterObjectPoe2 o)
    {
        o = CrowbellBorn(i, WithStunStats(i, o));
        return (o.Dead || !StandsInItsStance(i) ? o : o with { Stance = StanceNumberOf(i) }).Blob();
    }

    // Its object is created again on the client, in no changed stance.
    private void ForgetStance(int i) => _stances.Remove(_monsters[i]);

    // The name the clips file is asked by for a monster's key now. The change into a stance is itself a clip of the stance it leaves.
    private string Stanced(Poe2Monster m, string varietyId, string? key = null) =>
        StanceClips && _stances.TryGetValue(m, out var s) ? AnimationClips.InStance(varietyId, StanceNamed(key) == s.Now ? s.Before : s.Now)
        : StanceClips && ManifestStance(m) is { } held ? AnimationClips.InStance(varietyId, held) : varietyId;

    internal string Stanced(int i, string? key = null) => Stanced(_monsters[i], _monsters[i].VarietyId, key);
}
