using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Called Shots (MetaDeadeyeMarksPlayer, the Deadeye's node 59913), from the client's texts (meta_deadeye_marks.csd and ActiveSkills
/// row 963, build 27491293): "Applies a socketed Mark to 1 Enemy every five seconds", "to a nearby unmarked Enemy", within its radius
/// (active_skill_base_area_of_effect_radius 100: 10 metres); "Consuming socketed Marks will cause them to be reapplied to an
/// unmarked Enemy. This reapplication can happen at most once every few seconds."
/// Inferred: the five seconds count from a mark applied and wait for an enemy to mark (the client has a buff for "ready to Mark"
/// and one for "cannot yet Mark another enemy"); the "few seconds" of the reapplication are the same five; the nearest enemy
/// comes first (the data names a close and a middle band of the radius and says nothing of their use).
/// A triggered mark pays its cost, as the meta gems' other triggered skills do.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string CalledShotsEffect = "MetaDeadeyeMarksPlayer", MarksReady = "ascendancy_deadeye_marks_ready", MarksCooldown = "ascendancy_deadeye_marks_cooldown";
    private const double CalledShotsSeconds = 5;

    private double _calledShotAt, _calledAgainAt;
    private int _calledShotLast = -1;      // the socket used last: several marks take turns
    private bool _calledShotsReady;        // the ready buff is shown

    private IEnumerable<byte[]> CalledShotsTick(double now)
    {
        if (!PersistentOn(CalledShotsEffect) || _playerLife <= 0 || SocketedMarks().Count == 0)
        {
            if (!_calledShotsReady) return [];
            _calledShotsReady = false;
            return RemoveBuff(PlayerId, MarksReady);
        }
        if (now < _calledShotAt) return [];
        var sent = new List<byte[]>();
        if (CallMark(null, now) is { } marked)
        {
            _calledShotAt = now + CalledShotsSeconds;
            if (_calledShotsReady) sent.AddRange(RemoveBuff(PlayerId, MarksReady));
            _calledShotsReady = false;
            return [.. sent, .. ApplyBuff(PlayerId, MarksCooldown, CalledShotsSeconds, now, SocketedSkill(CalledShotsEffect) ?? 0), .. marked];
        }
        if (_calledShotsReady) return [];
        _calledShotsReady = true;
        return ApplyBuff(PlayerId, MarksReady, double.PositiveInfinity, now, SocketedSkill(CalledShotsEffect) ?? 0);
    }

    // The mark on the i-th monster was consumed: a socketed one goes to another enemy.
    private IEnumerable<byte[]> CallMarkAgain(string effectId, int i, double now)
    {
        if (now < _calledAgainAt || !PersistentOn(CalledShotsEffect)
            || SocketedMarks().Where(id => SocketedGemOf(id)!.Value.Gem.Effect.Id == effectId).Select(id => (uint?)id).FirstOrDefault() is not { } mark
            || CallMark(mark, now, not: i) is not { } marked) return [];
        _calledAgainAt = now + CalledShotsSeconds;
        return marked;
    }

    private List<uint> SocketedMarks() => SocketedSkill(CalledShotsEffect) is not { } meta ? []
        : [.. _socketedSkills.Keys.Where(id => (id & ~0xf00u) == meta && SocketedGemOf(id)?.Gem.Effect.Is("Mark") == true).Order()];

    // A socketed mark (the next one in turn, or this) on the nearest enemy in reach without a mark; null when there is none, or
    // the mark cannot be used now.
    private IEnumerable<byte[]>? CallMark(uint? only, double now, int not = -1)
    {
        if (SocketedSkill(CalledShotsEffect) is not { } meta || GemCombat(meta) is not { } area) return null;
        var from = Walk.Cell(now);
        double radius = AreaCells(area.Stat("active_skill_base_area_of_effect_radius", 100), GemModifiers(meta).RadiusMultiplier) + AreaSlack;
        double Distance(int i) => MonsterCell(i, now) is var c ? Math.Pow(c.X - from.X, 2) + Math.Pow(c.Y - from.Y, 2) : 0;
        int target = Enumerable.Range(0, _monsters.Count)
            .Where(i => i != not && MonsterAlive(i) && InArea(i, from, radius, now) && !DebuffsOn(i, now).Any(d => d.Kind == Poe2SkillKinds.Kind.Mark))
            .OrderBy(Distance).Select(i => (int?)i).FirstOrDefault() ?? -1;
        if (target < 0) return null;
        int Socket(uint id) => (int)(id >> 8 & 0xf);
        var marks = only is { } one ? [one] : SocketedMarks();
        foreach (uint id in marks.OrderBy(id => Socket(id) <= _calledShotLast ? 1 : 0).ThenBy(Socket))
        {
            if (SocketedGemOf(id) is not { } inner || Poe2SkillKinds.Of(inner.Gem.Effect.Id) is not { Kind: Poe2SkillKinds.Kind.Mark } info || GemCombat(id) is not { } combat
                || !SpendMana(id, out var spent)) continue;
            _calledShotLast = Socket(id);
            var at = MonsterCell(target, now);
            return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags), .. spent,
                .. Curse(id, inner.Gem.Effect.Id, info, combat, at, MonsterId(target), now)];
        }
        return null;
    }
}
