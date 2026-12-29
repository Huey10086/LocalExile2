using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A boss who walks to his attack by the attack's own order, as the ordinary monsters do (InstanceSessionPoe2.ChaseOrders.cs). Recorded on the official
/// server (28 Dec 2026, 1.0.1, the Crowbell): the attack at her is ordered as the last one ends, however far she is, and again every 6 frames with a newly
/// chosen attack while he walks; the client begins it in the frame in which she is in its range. In 44 of 44 rests between two of his attacks his client
/// never stood; with direction moves and an order in range he stood 0.03 to 0.13 s before each.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a boss whose script says so walks by the orders of his attacks (env <c>Game_POE2_BOSS_BY_ORDER</c>, on unless "0").</summary>
    public bool BossByOrder { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_BY_ORDER") != "0";

    private bool BossWalksByOrder(int i) => ChaseByOrder && BossByOrder && _bosses.TryGetValue(i, out var b) && b.Script.ByOrder;

    // A move the client walks to and begins by itself: at her, with a range of its class. (Without the client's search he would walk through walls.)
    private bool BossOrders(int i, BossState b, BossMovePoe2 move) => _monsterStates[i].Walk.ByOrder && WalkArea is not null && MonsterClientPathEnabled
        && move is { Aim: BossAim.Target, BodyMove: false, StartsHere: false, Before: null } && BossGround(i, b, move) is not null;

    private bool BossOrderBegins(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player) =>
        GroundPlace(i, b, move, at, player) == at && BossLineClear(i, b, move, at, player);

    // In every frame of his way: whether he decides now, as the attack begins, the next order is due or he is to change.
    private bool BossOrderDecides(int i, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        if (!_bosses.TryGetValue(i, out var b) || b.OnOrder is not { } move || now < s.FreeAt || MonsterStunned(i, now)) return false;
        return b.PendingPhase is not null || now - s.OrderAt >= OrderSeconds - HalfAFrame || BossOrderBegins(i, b, move, MonsterCell(i, now), player);
    }

    private byte[] OrderBoss(int i, BossState b, BossMovePoe2 move, (int X, int Y) at, (int X, int Y) player, double now)
    {
        var s = _monsterStates[i];
        (b.OnOrder, s.Order, s.OrderAt, s.OrderFoe) = (move, NextOrderNumber(MonsterId(i)), now, null);
        s.Walk.Speed = Math.Max(1, _monsters[i].Variety!.MovementSpeed) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(i, now);
        s.Walk.Follow(BossOrderWay(i, b, move), now);
        TurnsTo(i, player.X - at.X, player.Y - at.Y);
        MonsterTrace?.Invoke(FormattableString.Invariant($"order {MonsterId(i)} n {s.Order} {move.Effect} at {at.X},{at.Y} to {player.X},{player.Y} speed {s.Walk.Speed:0.##}"));
        return Decided(MonsterId(i), InstanceSkillsPoe2.ActionStarted(MonsterId(i), at.X, at.Y, player.X, player.Y, SkillIdOf(b, move.Effect), AttackOrderFlags, PlayerId, s.Order, OrderLast));
    }

    // The client's way to where this move starts from.
    private MonsterWalk.OrderedWay BossOrderWay(int i, BossState b, BossMovePoe2 move) => (t, place, from) =>
    {
        var goal = Walk.Peek(t).Cell;
        if (BossGround(i, b, move) is not { } range || WalkArea is not { } area || BossOrderBegins(i, b, move, from, goal)) return [];
        double d = Distance(from, goal);
        if (d >= FarthestAim)
        {
            goal = (from.X + (int)((goal.X - from.X) * PulledAim / d), from.Y + (int)((goal.Y - from.Y) * PulledAim / d));
            return ClientWay(i, area, t, from, goal, within: place);
        }
        int size = TargetBody(null).TargetingSize;
        return ClientWay(i, area, t, from, goal, new Poe2Pathfinder.Range(Math.Max(0, range.Near - size), Math.Max(0, range.Far - size), size,
            MonsterStartLine ? LineBlockedAt : null), place);
    };
}
