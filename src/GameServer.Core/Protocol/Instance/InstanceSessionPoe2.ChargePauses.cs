using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// When a Bramble Rhoa charges. Its skill has no cooldown in the client's data and its TableCharge row none either; the AI that picks it runs on the official
// server alone. Recorded there (28 Dec 2026, 1.0.1): while she walks up she is told an attack every 0.2 s, and one of these is the charge. (PORTING-POE2.md, "When a Rhoa charges".)
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether its charges come as late as the recorded ones (env <c>Game_POE2_CHARGE_PAUSES</c>, on unless "0": whenever she is in range and it is free).</summary>
    public static bool ChargePauses { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGE_PAUSES") != "0";

    private const string RhoaCharge = "BrambleRhoaTableCharge";

    // The orders to swing before the first charge of the thirteen that charged by themselves, and those of the three that came all the way without one.
    internal static readonly int[] OrdersBeforeCharge = [2, 1, 1, 3, 1, 1, 2, 13, 1, 2, 2, 4, 1, 8, 11, 20];

    // Seconds from a charge's begin to the next one of its own. (Not those told to several in one frame, side by side: another monster's charge took them along.)
    internal static readonly double[] SecondsBetweenCharges = [2.45, 3.01, 4.28];

    // Ours: which of the recorded ones it is, by an even roll.
    private void PauseBeforeCharge(MonsterKit kit, KitState k, double now)
    {
        if (ChargePauses && kit.Moves.FirstOrDefault(m => m.Effect == RhoaCharge) is { } charge)
            k.Ready[charge] = now + OrdersBeforeCharge[_random.Next(OrdersBeforeCharge.Length)] * OrderSeconds;
    }

    private void PauseAfterCharge(MonsterMove move, KitState k, double now)
    {
        if (ChargePauses && move.Effect == RhoaCharge) k.Ready[move] = now + SecondsBetweenCharges[_random.Next(SecondsBetweenCharges.Length)];
    }

    /// <summary>Whether a Rhoa's charge takes its fellows along (env <c>Game_POE2_CHARGE_TOGETHER</c>, on unless "0"). Recorded on one evening (28 Dec 2026, 1.0.1), 13 of 13 to
    /// 1.4 cells, 8 of them to the cell: when one charges at her, each fellow near it keeps the point "its place then and the charger's way", and charges there, naming no target,
    /// in place of a later order: 0.0 to 0.7 s after, or 2.8 to 7.5 s, once it was roused itself. One taken along takes nobody along.</summary>
    public static bool ChargesTogether { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGE_TOGETHER") != "0";

    // The farthest that went stood 32.8 cells off, the nearest that did not (it charged at her by itself later) 33.8.
    internal const double AlongCells = 33;

    private void TakesAlong(int i, MonsterMove move, (int X, int Y) at, (int X, int Y) to, double now)
    {
        if (!ChargesTogether || move.Effect != RhoaCharge) return;
        for (int j = 0; j < _monsters.Count; j++)
            if (j != i && MonsterAlive(j) && KitOf(j) is { } kit && kit.Moves.Any(m => m.Effect == RhoaCharge) && MonsterCell(j, now) is var its && Distance(its, at) <= AlongCells)
                KitStateOf(j).Along = (its.X + to.X - at.X, its.Y + to.Y - at.Y);
    }

    // The point it goes to now in place of its next order. (One just roused was told a swing first, all three.)
    private (int X, int Y)? GoesAlong(int i, MonsterKit kit, KitState k, MonsterState s, (int X, int Y) at, (int X, int Y) player, bool immobile, double now)
    {
        if (k.Along is not { } goal || immobile || !ChargesTogether || kit.Moves.FirstOrDefault(m => m.Effect == RhoaCharge && TableChargeOf(i, m) is not null) is not { } charge) return null;
        if (OrdersMoves(i, s, now) && (!s.Walk.HoldsOrder || !OrderDue(i, s, player, now))) return null;
        // (Ours: it keeps the point and asks again with its next order.)
        if (goal != at && !ChargeHasRoom(i, k, charge, at, goal, now)) return null;
        k.Along = null;
        return goal == at ? null : goal;
    }

    /// <summary>Whether a charge begins only where its run can take its first step (env <c>Game_POE2_CHARGE_NEEDS_ROOM</c>, on unless "0": also into a body that is right before it, and the
    /// run is over in the frame it begins). Recorded on the official server, 28 Dec 2026, 1.0.1, 29 charges of Bramble Rhoas in one session: none began with a body within 2 cells ahead, the
    /// nearest was 6.6 on, though 19 of the same Rhoas' 127 other orders had one there; a body farther along the way was no hindrance (10 of 29).</summary>
    public static bool ChargeNeedsRoom { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGE_NEEDS_ROOM") != "0";

    // One without room asks again with its next order, 0.2 s on.
    private bool ChargeHasRoom(int i, KitState k, MonsterMove move, (int X, int Y) at, (int X, int Y) goal, double now)
    {
        if (!ChargeNeedsRoom || TableChargeOf(i, move) is null) return true;
        if (now > k.RoomAsked && now < k.RoomAsked + OrderSeconds) return false;
        if (ChargeHasRoom(i, move, at, goal, now)) return true;
        k.RoomAsked = now;
        return false;
    }

    // (A row with a ChargeStart leaps first, and one that passes bodies is not stopped by them.) Only looked at: nobody is shoved yet.
    private bool ChargeHasRoom(int i, MonsterMove move, (int X, int Y) at, (int X, int Y) goal, double now)
    {
        if (at == goal || TableChargeOf(i, move) is not { Start: false } row || row.Passes && Poe2TableCharge.GoesOnward) return true;
        if (ClientPathfinder.Line(at, goal).FirstOrDefault(c => c != at, at) is var next && next == at) return true;
        if (MonsterLands(i) is { } lands && !lands(next.X, next.Y)) return false;
        if (!MonsterBodiesEnabled) return true;
        if (Poe2Bodies.Blocked(next, MonsterBody(i).Size, BodiesRound(i, now))) return false;
        if (!AreaPushes || !TouchesOneToShove(i, next, now)) return true;
        var (mover, bodies) = BodiesToShove(i, next, 0, now);
        return Poe2Shove.Before(mover, next, bodies) is not null;
    }
}
