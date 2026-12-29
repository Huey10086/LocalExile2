using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// A monster on its way shoves whoever may be shoved along before it (PORTING-POE2.md, "A monster shoves the player along"). The client does it in the check
// of each step, of a walk and of a clip that moves alike (1.0.1: 0x142103880 -> 0x142108510), where the area message has set the area's pushing bit
// (AreaInstancePoe2.Pushes). The server only goes along with it: no message, no damage.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether this area's bodies push each other (<see cref="AreaInstancePoe2.Pushes"/>).</summary>
    public bool AreaPushes { get; set; } = AreaInstancePoe2.Pushes;

    // Whether the i-th monster's way goes on through a body of this pushiness (0x14210a2c0).
    private bool Shoves(int i, int pushiness) => AreaPushes && pushiness != 0 && (_monsters[i].Variety?.Pushiness ?? 0) > pushiness + Poe2Shove.Margin;

    private bool ShovesPlayer(int i, double now) => Shoves(i, Poe2Shove.PlayerPushiness) && MayBeShoved(now);

    // Not in a roll: recorded on the official server (1.0.1), a charge ran through the reach of a walking player and she rolled on in her straight line, twice clearly (27 Dec,
    // the Miller 8.9 cells from her; 28 Dec, a Bramble Rhoa 7.2). Not in a leap or another way of her own either (ours).
    private bool MayBeShoved(double now) => _playerLife > 0 && _roll is null && _slamTravel is null && _backflip is null && _ridden is null;

    /// <summary>Whether the run of a charge pushes in the direction its TableCharge row names (env <c>Game_POE2_CHARGE_PUSH_DIRECTION</c>, on unless "0": straight away
    /// from the mover, as every walk and every other clip does, movement_push_direction Away of the client's Positioned, 1.0.1 0x1420efb20). The client shoves cell by
    /// cell (0x1421032c0) and takes the direction from the whole way of the move, not from the step (0x142107d50); a charge hands over its row's (0x141c9f5ed).
    /// Straight away took her along to the end of the Miller's charge, 33 cells, while her client had put her aside. Recorded on the official server, 28 Dec, 1.0.1:
    /// his run (row 34, Sideways) put her across it onto 1198,503; replayed on his recorded cells this rule ends there, straight away six cells from it.</summary>
    public static bool ChargePushDirection { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGE_PUSH_DIRECTION") != "0";

    // The direction the running charge pushes in; null: straight away.
    private static Poe2Shove.Push? ChargePush(Poe2ClipMove move) => ChargePushDirection && move is Poe2TableCharge charge ? charge.Push : null;

    // One step of the i-th monster's: false when somebody before it cannot get out of its way, who then stops it.
    private bool ShovesPast(int i, (int X, int Y) here, (int X, int Y) there, double now, Poe2Shove.Push? push = null) => ShovesTo(i, here, there, now, push) == there;

    /// <summary>Whether a mover shoves away from the cell it steps onto (env <c>Game_POE2_SHOVE_FROM_NEW_CELL</c>, on unless "0": from the one it leaves; <see cref="Poe2Shove.Before"/>).</summary>
    public static bool ShovesFromNewCell { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHOVE_FROM_NEW_CELL") != "0";

    // How far the i-th monster gets from one cell to another, with everybody it touches put aside.
    private (int X, int Y) ShovesTo(int i, (int X, int Y) here, (int X, int Y) there, double now, Poe2Shove.Push? push = null)
    {
        if (!AreaPushes || here == there) return there;
        if (ShovesFromNewCell)
        {
            var stands = here;
            foreach (var cell in Poe2Projectiles.LineCells(here, there))
            {
                if (cell == here) continue;
                if (TouchesOneToShove(i, cell, now))
                {
                    var (mover, bodies) = BodiesToShove(i, cell, 0, now);
                    if (Poe2Shove.Before(mover, cell, bodies, push) is not { } aside) return stands;
                    foreach (var (id, put) in aside) ShoveNow(id, put, now);
                }
                stands = cell;
            }
            return there;
        }
        if (!TouchesOneToShove(i, there, now)) return there;
        var (end, shoved) = PushPast(i, here, there, now, push);
        foreach (var (id, cell) in shoved) ShoveNow(id, cell, now);
        return end;
    }

    private bool TouchesOneToShove(int i, (int X, int Y) cell, double now)
    {
        int size = MonsterBody(i).Size;
        if (!LeavesHerAlone && ShovesPlayer(i, now) && Walk.Peek(now).Cell is var she && Poe2Bodies.Blocks(cell, size, new(she.X, she.Y, Poe2ClientReach.Player.Size))) return true;
        for (int j = 0; j < _monsters.Count; j++)
            if (j != i && _monsterLife[j] > 0 && !WaitingToEmerge(j) && _monsterStates[j].HasBody(now) && Shoves(i, _monsters[j].Variety?.Pushiness ?? 0)
                && _monsterStates[j].Walk.StandsOn(now) is var c && Poe2Bodies.Blocks(cell, size, new(c.X, c.Y, MonsterBody(j).Size))) return true;
        return false;
    }

    /// <summary>Whether what stands here leaves a client alone that sends walk records (env <c>Game_POE2_REPORTER_UNSHOVED</c>, on unless "0"). It tells its place
    /// while a key is held and not while she stands, so a shove its own monsters do not make stays wrong until the next key. Seen in the game on
    /// 2026-12-29: of 10 such shoves of a standing player, by a walk or a swing, the client made one.</summary>
    public static bool ReporterUnshoved { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_REPORTER_UNSHOVED") != "0";

    // Who would shove her walks past her then: she is neither in its way nor put aside.
    private bool LeavesHerAlone => ReporterUnshoved && WalkRecords && Walk.ByRecords;

    // At once, a step at a time: the shoved one goes at the shover's speed.
    private void ShoveNow(int id, (int X, int Y) cell, double now)
    {
        if (id >= 0)
        {
            if (_monsterStates[id].ClipMove is { Done: false } run) run.Pushed = cell;
            else _monsterStates[id].Walk.PushedTo(cell, now);
            return;
        }
        if (id != PlayersBody || !MayBeShoved(now) || LeavesHerAlone) return;
        var from = now < _ownWay.Until ? _ownWay.From : Walk.Peek(now).Cell;
        Walk.Shift(cell.X, cell.Y, now);
        // What her client says of her from the way is no walk of hers.
        _ownWay = (from, cell, now + DashSettles, OwnWaySlack);
    }
}
