namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Cadence: "Supported Skills have {0}% more Attack speed for each time they've been used Recently", "Supported Skills are
/// unusable for {1} second after being used {0} or more times within four seconds".
/// <para>The client reads both from two invisible buffs of the player that name the skill: the stacks of
/// number_of_times_attacked_with_skill_recently × the support's percent go to the action's speed when it starts (0x141d84463,
/// 0x141d7e6bf), and with skill_disabled_by_support_measured_speed it refuses the use (0x141c19af0). One of each kind can be shown,
/// so of two skills with Cadence the client knows the one used last.</para>
/// <para>Not built: the attack speed a sustained skill gains while it goes on.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string CadenceStat = "support_measured_speed_attack_speed_+%_final_per_stack",
        CadenceBuff = "number_of_times_attacked_with_skill_recently", CadenceDisabledBuff = "skill_disabled_by_support_measured_speed";

    /// <summary>"Recently" and the limit's "within four seconds".</summary>
    public const double CadenceSeconds = 4;

    private sealed class CadenceState { public List<double> Uses = []; public int Stacks, Shown; public double DisabledFrom, DisabledUntil = double.NegativeInfinity; }

    private readonly Dictionary<uint, CadenceState> _cadence = [];

    // With the cost of a use: the uses before it make this one faster.
    private IEnumerable<byte[]> NoteCadence(uint skillId, double now)
    {
        var m = GemModifiers(skillId);
        if (m.Stat(CadenceStat) == 0 || Loads(skillId) || _channel is { Until: null } on && on.Skill == skillId) { _cadence.Remove(skillId); return []; }
        if (!_cadence.TryGetValue(skillId, out var state)) _cadence[skillId] = state = new();
        state.Uses.RemoveAll(at => now - at >= CadenceSeconds);
        state.Stacks = state.Uses.Count;
        state.Uses.Add(now);
        if (state.Uses.Count < m.Stat("support_measured_speed_maximum_stacks")) return ShowCadence(skillId, state, now);
        double seconds = m.Stat("support_measured_speed_disabled_ms") / 1000.0;
        (state.DisabledFrom, state.DisabledUntil) = (now, now + seconds);
        return [.. ShowCadence(skillId, state, now), .. ApplyBuff(PlayerId, CadenceDisabledBuff, seconds, now, skillId)];
    }

    private IEnumerable<byte[]> ShowCadence(uint skillId, CadenceState state, double now)
    {
        state.Shown = state.Uses.Count;
        return state.Shown == 0 ? RemoveBuff(PlayerId, CadenceBuff) : ApplyBuff(PlayerId, CadenceBuff, state.Uses[^1] + CadenceSeconds - now, now, skillId, stacks: state.Shown);
    }

    // Every frame: a use older than four seconds counts no more.
    private IEnumerable<byte[]> CadenceTick(double now)
    {
        foreach (var (skillId, state) in _cadence)
        {
            state.Uses.RemoveAll(at => now - at >= CadenceSeconds);
            if (state.Uses.Count != state.Shown) foreach (var m in ShowCadence(skillId, state, now)) yield return m;
        }
    }

    // The use that reached the limit still runs (it is asked about again after its cost).
    private bool CadenceDisabled(uint skillId, double now) => _cadence.TryGetValue(skillId, out var state) && now > state.DisabledFrom && now < state.DisabledUntil;

    private double CadenceSpeed(uint skillId) => _cadence.TryGetValue(skillId, out var state) ? 1 + state.Stacks * GemModifiers(skillId).Stat(CadenceStat) / 100.0 : 1;
}
