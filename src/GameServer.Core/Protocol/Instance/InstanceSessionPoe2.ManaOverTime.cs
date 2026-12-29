namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The mana of a use leaves from the action's start to its release, not at once: the player gets the invisible buff skill_cost_over_time (row 1809)
/// and mana_spent_per_minute, and both go at the release, or when the action is cut, which leaves the rest unpaid. Recorded on the official server,
/// 28 Dec, 1.0.1: 742 of 742 arrows and 116 of 116 rods, the rate being the cost over whole frames (8 mana in 7 frames: 2077 a minute).
/// The server takes the cost off its own pool at the start, so that nothing else can spend it; what the client is told has the rest of it still.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether it does (env <c>Game_POE2_COST_OVER_TIME</c>; on unless "0": the whole cost behind the action's start).</summary>
    public static bool CostOverTimeDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COST_OVER_TIME") != "0";

    /// <summary>This session's <see cref="CostOverTimeDefault"/>.</summary>
    public bool CostOverTime { get; set; } = CostOverTimeDefault;

    public const string CostOverTimeBuff = "skill_cost_over_time";
    public static uint ManaSpentPerMinuteKey => 0x3579u;

    private sealed record ManaRun(int Amount, double Start, double End, uint SkillId)
    {
        public int Left(double now) => (int)Math.Ceiling(Amount * Math.Clamp((End - now) / (End - Start), 0, 1) - 1e-9);
    }

    private ManaRun? _manaRun;
    private readonly List<byte[]> _manaRunSays = [];

    // The player's action begins: the mana its use has just cost runs until the action's release.
    private void BeginManaRun(uint skillId, double now)
    {
        var costs = _untold.Where(c => !c.Left && c.Pool == InstanceCombatPoe2.ManaPool).ToList();
        if (!CostOverTime || costs.Count == 0
            || _actionTiming is not { } timing || timing.SkillId != skillId || timing.Seconds <= 0 || timing.Start > now + 1e-6
            || GemOf(skillId)?.Gem.Effect.Is("Channel") == true) return;
        double takes = ClipContacts(PlayerEffectId(skillId), timing.Seconds) is [var first, ..] ? first : timing.Seconds * SpellReleasePoint;
        int frames = (int)Math.Ceiling(takes * 1000 / FrameMs - 1e-6);
        if (frames <= 0) return;
        EndManaRun(now);
        foreach (var cost in costs) _untold.Remove(cost);
        double seconds = frames * FrameMs / 1000.0;
        var run = _manaRun = new(costs.Sum(c => c.Amount), now, now + seconds, skillId);
        _manaRunSays.AddRange(ShowBuff(PlayerId, CostOverTimeBuff, double.PositiveInfinity, now, skillId));
        _manaRunSays.AddRange(InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(ManaSpentPerMinuteKey, (int)(run.Amount * 60 / seconds))]));
    }

    // The release has come, or the action is cut: what has not been paid by then stays hers.
    private void EndManaRun(double now)
    {
        if (_manaRun is not { } run) return;
        _manaRun = null;
        if (run.Left(now) is > 0 and var back) _playerMana = Math.Max(_playerMana, Math.Min(_maximumMana, _playerMana + back));
        _manaRunSays.AddRange(HideBuff(PlayerId, CostOverTimeBuff, now));
        _manaRunSays.AddRange(InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(ManaSpentPerMinuteKey, 0)]));
        _manaRunSays.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
    }

    // What a call sends, with the mana that still runs in the values it tells, and with the run's own messages behind the action.
    private IReadOnlyList<byte[]> WithManaRun(IReadOnlyList<byte[]> sent, double now)
    {
        if (_manaRun is { } over && now >= over.End - 1e-6) EndManaRun(now);
        if (_manaRun is { } run && run.Left(now) is > 0 and var left)
            sent = [.. sent.Select(m => InstanceCombatPoe2.ReadLifeUpdate(m) is { } u && u.ObjectId == PlayerId && u.Pool == InstanceCombatPoe2.ManaPool
                ? InstanceCombatPoe2.LifeUpdate(PlayerId, u.Current + left, u.Pool, u.Reason, u.Fraction) : m)];
        if (_manaRunSays.Count == 0) return sent;
        sent = [.. sent, .. _manaRunSays];
        _manaRunSays.Clear();
        return sent;
    }
}
