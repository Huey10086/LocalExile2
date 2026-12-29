namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the recorded bosses have in common (the official server, 27 and 28 Dec 2026, 1.0.1; PORTING-POE2.md, "What all bosses share").
/// </summary>
public static class RecordedBossesPoe2
{
    /// <summary>A recorded boss begins his next action as the last one ends (env <c>Game_POE2_BOSS_NO_PAUSES</c>, on unless "0"): 288 changes from one action
    /// to the next, ten bosses, 13 fights; 214 within 0.04 s, 65 with a walk or a stun between. Neither a random rest nor a voice line holds one back.</summary>
    public static bool NoPauses { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_NO_PAUSES") != "0";

    /// <summary>A boss takes a quarter of the damage as his fight begins, rising evenly to all of it in six seconds (env <c>Game_POE2_BOSS_TAPER</c>, on
    /// unless "0"), with the hidden buff <see cref="TaperBuff"/>. Recorded in 12 of 12 fights; that the bosses not recorded have it too is inferred from that.</summary>
    public static bool Taper { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_TAPER") != "0";

    /// <summary>A boss's object is created with the stats of his heavy stun, and the bar counts his own part of the threshold (env
    /// <c>Game_POE2_BOSS_STUN_STATS</c>, on unless "0").</summary>
    public static bool StunStats { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_STUN_STATS") != "0";

    /// <summary>BuffDefinitions 2980: no values, one u32 of data. The client has no implementation of that name, so the curve is the server's alone.</summary>
    public const string TaperBuff = "boss_base_tapering_damage_buff";

    /// <summary>Recorded: the buff's whole time in 12 fights, and the share it starts with, which is also its data (25).</summary>
    public const double TaperSeconds = 6, TaperFrom = 0.25;

    /// <summary>The share of the damage a boss takes so long after his fight began. Linear: fitted to the hits of 12 fights, not read anywhere.</summary>
    public static double TaperShare(double since) => since < 0 || since >= TaperSeconds ? 1 : TaperFrom + (1 - TaperFrom) * since / TaperSeconds;

    // The last part of the variety's id; virtual_heavy_stun_threshold_+%_final as the official client had it, 0 for those without. The client's data
    // names it nowhere, so it is known for these alone.
    private static readonly Dictionary<string, int> StunThresholds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SwollenMillerBoss"] = -50, ["FungusBehemoth"] = -51, ["CrowBellBoss_"] = -30, ["TheRustKingBoss"] = -28, ["UrchinHagBoss"] = -25,
        ["MudBurrowerHeadBoss"] = -25, ["VoodooKingBoss3"] = -25, ["GuillotineExecutioner"] = -18, ["HusbandMonster"] = -15,
        ["WifeMonster"] = 0, ["BitterGuyBoss"] = 0, ["VoodooKingBoss2"] = 0,
    };

    private static string Name(string varietyId) => varietyId[(varietyId.LastIndexOf('/') + 1)..];

    /// <summary>Whether a fight of this variety was recorded.</summary>
    public static bool Has(string varietyId) => StunThresholds.ContainsKey(Name(varietyId));

    /// <summary>The boss's own percent on his heavy stun threshold.</summary>
    public static int StunThreshold(string varietyId) => StunStats ? StunThresholds.GetValueOrDefault(Name(varietyId)) : 0;

    /// <summary>A recorded boss's script without pauses. A rest a script names itself stays. Whether he walks to a move he chose from afar is each script's own (WalksToMoves): the
    /// Husband does not.</summary>
    public static BossScriptPoe2 Apply(string varietyId, BossScriptPoe2 script) => !NoPauses || !Has(varietyId) ? script
        : script with { Rest = script.Rest ?? (_ => 0), NeverWaits = true };
}

public sealed partial class InstanceSessionPoe2
{
    private sealed partial class BossState
    {
        public double TaperedFrom = double.NaN;     // when his fight began, for the damage he takes
    }

    /// <summary>This session's switch for <see cref="RecordedBossesPoe2.Taper"/> (a test that counts exact damage on a boss who has just woken turns it off).</summary>
    public bool BossTapers { get; set; } = RecordedBossesPoe2.Taper;

    // The hidden buff of a fight's first seconds, from himself.
    private IEnumerable<byte[]> BeginTaper(int i, BossState b, double now)
    {
        if (!BossTapers || CrowbellRising(i)) return [];     // (the Crowbell's begins as he stands: CrowbellStep.Rises)
        b.TaperedFrom = now;
        return ApplyBuff(MonsterId(i), RecordedBossesPoe2.TaperBuff, RecordedBossesPoe2.TaperSeconds, now, sourceId: MonsterId(i),
            data: [(uint)Math.Round(RecordedBossesPoe2.TaperFrom * 100)]);
    }

    private IEnumerable<byte[]> EndTaper(int i, BossState b)
    {
        if (double.IsNaN(b.TaperedFrom)) return [];
        b.TaperedFrom = double.NaN;
        return RemoveBuff(MonsterId(i), RecordedBossesPoe2.TaperBuff);
    }

    /// <summary>The share of all damage the i-th monster takes for the time since its fight began: 1 for all but a boss in its first six seconds.</summary>
    internal double BossTaper(int i, double now) => _bosses.TryGetValue(i, out var b) && !double.IsNaN(b.TaperedFrom)
        ? RecordedBossesPoe2.TaperShare(now - b.TaperedFrom) : 1;

    // His own part of the heavy stun threshold: the client divides each gain of the bar by it (1.0.1: 0x142229401).
    private double BossStunThreshold(int i) => StunBar ? 1 + RecordedBossesPoe2.StunThreshold(_monsters[i].VarietyId) / 100.0 : 1;

    // Recorded in the memory of the official client for eleven bosses, and in no data file: both thresholds (the same number), the length of the heavy stun
    // (BossBase.ot has 4000, "will be overridden": without it the client plays Beira's clip of 5.333 s in 4.0) and the boss's own percent. That they came
    // with his object is inferred; no message for them was seen.
    private MonsterObjectPoe2 WithStunStats(int i, MonsterObjectPoe2 o)
    {
        if (!RecordedBossesPoe2.StunStats || !StunBar || !_bosses.ContainsKey(i)) return o;
        int threshold = (int)Math.Floor(MonsterBarThreshold(i)), own = RecordedBossesPoe2.StunThreshold(_monsters[i].VarietyId);
        return o with
        {
            ExtraStats = [.. o.ExtraStats, (StunPoe2.PoiseThresholdKey, threshold), (StunPoe2.IntermediaryPoiseThresholdKey, threshold),
                (StunPoe2.BaseHeavyStunDurationKey, (int)Math.Round(HeavyStunLength(i) * 1000)),
                .. own != 0 ? [(StunPoe2.VirtualHeavyStunThresholdKey, own)] : Array.Empty<(uint, int)>()],
        };
    }
}
