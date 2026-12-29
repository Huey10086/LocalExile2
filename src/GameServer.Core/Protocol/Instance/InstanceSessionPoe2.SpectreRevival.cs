using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Only this effect identifies its subject as a fallen skeleton. Neither the Trench Hag nor
    // the Golemancer identifies the same target family. Do not use their animations as substitutes.
    private static MonsterMove? SpectreRevival(Minion m) => SpectreRevival(m.Monster);

    private static MonsterMove? SpectreRevival(Poe2Monster monster) =>
        monster.Kit is { Moves: [var x] } kit && x is
            { Effect: "BoneCultistReviveSkeletons", Active: "execute_geal", Kind: MonsterMoveKind.Action,
              Animation: "Revive", CooldownSeconds: > 0, Channels: false, EndsIt: false }
        && kit.Records.Any(r => r.Id == x.SkillId) && monster.Object.Skills?.Any(r => r.Id == x.SkillId) == true
            ? x : null;

    // A support-only spectre. Its decisions do not need a synthetic melee attack or a hostile target.
    // Reserve one corpse in the same table as clerics so the two cannot both act on it.
    private IEnumerable<byte[]> SpectreTends(Minion m, MonsterMove x, (int X, int Y) player, double now)
    {
        if (m.Hit is double contact && now >= contact)
        {
            m.Hit = null;
            if (_tended.Remove(m.Id, out var action) && action.Revive && m.DiesAt is null &&
                _activePersistent.Values.Any(a => a.SkillId == m.SkillId && a.Minions > 0))
                foreach (var msg in RaiseFallenSkeleton(m, action.Id, now)) yield return msg;
        }
        if (MinionWalksOn(m, now)) m.NextDecision = now;
        else if (m.Walk.Tick(now) is { } arrived) yield return SendWalk(m.Id, m.Walk, arrived, now);
        if (now < m.NextDecision || now < m.FreeAt || m.Hit is not null) yield break;

        m.NextDecision = now + MinionDecisionSeconds;
        var at = MinionCell(m, now);
        if (m.DiesAt is null && now >= m.MovesReady.GetValueOrDefault(x.SkillId, double.NegativeInfinity) &&
            _reviving.Count > 0 && _activePersistent.Values.Any(a => a.SkillId == m.SkillId && a.Minions > 0))
        {
            var fallen = _minionCorpses.Where(c => c.Reviving && c.SkillId != 0 && !_tended.ContainsValue((c.Id, true)) &&
                _reviving.Any(dead => dead.SkillId == c.SkillId) && Distance(at, c.Cell) <= x.MaxCells && ShotLineClear(at, c.Cell))
                .OrderBy(c => Distance(at, c.Cell)).FirstOrDefault();
            if (fallen.Id != 0)
            {
                if (m.Walk.Stop(now) is { } stop) yield return SendWalk(m.Id, m.Walk, stop, now);
                ushort seq = NextActionSequence(m.Id);
                double speed = As(m, x, () => MinionSpeedMore(m, now));
                var clip = ClockedAction(m.Monster, x.Animation, at, fallen.Cell,
                    (int)Math.Round(x.ActionSeconds * 1000), melee: false, seq);
                double duration = (clip?.Duration ?? x.ActionSeconds) / speed;
                double delay = (clip?.Contact ?? x.DelaySeconds) / speed;
                (m.Hit, m.HitTarget, m.Target, m.FreeAt, m.Following) = (now + delay, -1, -1, now + Math.Max(duration, delay), false);
                m.MovesReady[x.SkillId] = now + x.CooldownSeconds / Math.Max(0.01, 1 + MinionStat(m, "minion_cooldown_recovery_+%") / 100.0);
                _tended[m.Id] = (fallen.Id, true);
                yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, fallen.Cell.X, fallen.Cell.Y,
                    x.SkillId, MonsterActionFlags, fallen.Id, seq);
                yield break;
            }
        }
        foreach (var msg in FollowPlayer(m, at, player, now)) yield return msg;
    }
}
