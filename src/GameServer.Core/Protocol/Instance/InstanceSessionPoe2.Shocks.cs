using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The shocks on one target. KeywordPopups Debuff: "Unless otherwise stated, Debuffs of the same type do not stack — only the copy with the
/// strongest effect applies", and Shock names no other rule. So each shock keeps its own magnitude and its own end: a weak one that lasts
/// longer does not prolong a strong one, and a short one does not end a long one early. That a copy's time runs on while a stronger one
/// applies is inferred from "copy". With "two of your Shocks at the same time" (Strike Twice) the two strongest add up (inferred).
/// The client has one buff: its value is what applies now, its time that of the last shock to end; when a weaker one is left, it is
/// sent again with that one's value.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>One shock: its magnitude (0.2 for 20 %), its end, its whole time, and whether a second one counts beside it.</summary>
    internal readonly record struct ShockCopy(double Value, double Until, double For, bool Beside = false);

    // What applies at `now` of the copies; `alone` while there is only one, which then has no copy in the list.
    private static double ShockValue(List<ShockCopy> on, double alone, double now)
    {
        if (on.Count == 0) return alone;
        double strongest = 0, first = 0, second = 0;
        foreach (var s in on)
        {
            if (now >= s.Until) continue;
            strongest = Math.Max(strongest, s.Value);
            if (!s.Beside) continue;
            if (s.Value > first) (first, second) = (s.Value, first);
            else second = Math.Max(second, s.Value);
        }
        return Math.Max(strongest, first + second);
    }

    // Lays one more beside those that last. A copy that others outdo in both magnitude and time never applies again and goes: one of them
    // is enough, two where two count. The list stays empty while there is only one.
    private static (double Value, double Until, double For) WithShock(List<ShockCopy> on, double value, double until, double lasted, ShockCopy laid, double now)
    {
        if (now >= until) on.Clear();
        else if (on.Count == 0) on.Add(new(value, until, lasted, laid.Beside));
        on.RemoveAll(s => now >= s.Until);
        on.Add(laid);
        for (int k = on.Count - 1; k >= 0; k--)
        {
            var one = on[k];
            int better = 0;
            for (int j = 0; j < on.Count; j++)
                if (j != k && (!one.Beside || on[j].Beside) && on[j].Value >= one.Value && on[j].Until >= one.Until) better++;
            if (better >= (one.Beside ? 2 : 1)) on.RemoveAt(k);
        }
        var strongest = on.MaxBy(s => s.Value);
        var left = (ShockValue(on, 0, now), on.Max(s => s.Until), strongest.For);
        if (on.Count == 1) on.Clear();
        return left;
    }

    // When less of the copies applies than now, while some are left.
    private static double? ShockFalls(List<ShockCopy> on, double now)
    {
        if (on.Count < 2) return null;
        double value = ShockValue(on, 0, now), last = on.Max(s => s.Until);
        var falls = on.Where(s => s.Until > now && s.Until < last && ShockValue(on, 0, s.Until) < value).Select(s => s.Until).ToList();
        return falls.Count == 0 ? null : falls.Min();
    }

    private static void ProlongShocks(List<ShockCopy> on, double seconds)
    {
        for (int k = 0; k < on.Count; k++) on[k] = on[k] with { Until = on[k].Until + seconds };
    }

    // ---- on a monster ----

    private static double ShockOf(SpellAilment a, double now) => now < a.ShockUntil ? ShockValue(a.Shocks, a.Shock, now) : 0;

    // "Targets can be affected by two of your Shocks at the same time", of the player or of the skill's supports.
    private bool TwoShocks(SkillModifiers? m, double now) => Poe2PassiveStats.Enabled && S(CombatStatsLocked(now), "can_apply_additional_shock") != 0
        || m?.Stat("can_apply_additional_shock") is not (null or 0);

    private void LayShock(int i, double value, double seconds, double now, bool beside = false, uint skillId = 0)
    {
        var a = SpellAilmentOf(i);
        a.LaidShock = new(value, now + seconds, seconds, beside);
        a.ShocksLaid++;
        (a.Shock, a.ShockUntil, a.ShockFor) = WithShock(a.Shocks, a.Shock, a.ShockUntil, a.ShockFor, a.LaidShock, now);
        FollowShock(i, a, skillId, now);
    }

    private IEnumerable<byte[]> ShowShock(int i, double now, uint skillId = 0)
    {
        var a = SpellAilmentOf(i);
        return ApplyBuff(MonsterId(i), "shocked", a.ShockUntil - now, now, skillId, values: [(int)Math.Round(ShockOf(a, now) * 100)]);
    }

    private void FollowShock(int i, SpellAilment a, uint skillId, double now)
    {
        int turn = ++a.ShockTurn;
        if (ShockFalls(a.Shocks, now) is { } falls)
            Schedule(falls, t =>
            {
                if (a.ShockTurn != turn || t >= a.ShockUntil || !MonsterAlive(i)) return [];
                FollowShock(i, a, skillId, t);
                return ShowShock(i, t, skillId);
            });
    }

    // ---- on the player ----

    private readonly List<ShockCopy> _playerShocks = [];
    private int _playerShockTurn;

    private double PlayerShockNow(double now) => now < _playerShockUntil ? ShockValue(_playerShocks, _playerShock, now) : 0;

    private IEnumerable<byte[]> ShockPlayer(double value, double seconds, double now)
    {
        (_playerShock, _playerShockUntil, _) = WithShock(_playerShocks, _playerShock, _playerShockUntil, 0, new(value, now + seconds, seconds), now);
        FollowPlayerShock(now);
        return ShowPlayerShock(now);
    }

    private IEnumerable<byte[]> ShowPlayerShock(double now) =>
        ApplyBuff(PlayerId, "shocked", _playerShockUntil - now, now, values: [(int)Math.Round(PlayerShockNow(now) * 100)]);

    private void FollowPlayerShock(double now)
    {
        int turn = ++_playerShockTurn;
        if (ShockFalls(_playerShocks, now) is { } falls)
            Schedule(falls, t =>
            {
                if (_playerShockTurn != turn || t >= _playerShockUntil || _playerLife <= 0) return [];
                FollowPlayerShock(t);
                return ShowPlayerShock(t);
            });
    }
}
