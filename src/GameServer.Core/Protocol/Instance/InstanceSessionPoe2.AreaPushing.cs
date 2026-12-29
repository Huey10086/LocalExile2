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

    // Not in a roll, a leap or another way of her own, which have their own rules (ours).
    private bool MayBeShoved(double now) => _playerLife > 0 && _roll is null && _slamTravel is null && _backflip is null && _ridden is null;

    // One step of the i-th monster's: false when somebody before it cannot get out of its way, who then stops it.
    private bool ShovesPast(int i, (int X, int Y) here, (int X, int Y) there, double now) => ShovesTo(i, here, there, now) == there;

    // How far the i-th monster gets from one cell to another, with everybody it touches put aside.
    private (int X, int Y) ShovesTo(int i, (int X, int Y) here, (int X, int Y) there, double now)
    {
        if (!AreaPushes || here == there || !TouchesOneToShove(i, there, now)) return there;
        var (end, shoved) = PushPast(i, here, there, now);
        foreach (var (id, cell) in shoved) ShoveNow(id, cell, now);
        return end;
    }

    private bool TouchesOneToShove(int i, (int X, int Y) cell, double now)
    {
        int size = MonsterBody(i).Size;
        if (ShovesPlayer(i, now) && Walk.Peek(now).Cell is var she && Poe2Bodies.Blocks(cell, size, new(she.X, she.Y, Poe2ClientReach.Player.Size))) return true;
        for (int j = 0; j < _monsters.Count; j++)
            if (j != i && _monsterLife[j] > 0 && !WaitingToEmerge(j) && _monsterStates[j].HasBody(now) && Shoves(i, _monsters[j].Variety?.Pushiness ?? 0)
                && _monsterStates[j].Walk.StandsOn(now) is var c && Poe2Bodies.Blocks(cell, size, new(c.X, c.Y, MonsterBody(j).Size))) return true;
        return false;
    }

    // At once, a step at a time: the shoved one goes at the shover's speed.
    private void ShoveNow(int id, (int X, int Y) cell, double now)
    {
        if (id >= 0)
        {
            if (_monsterStates[id].ClipMove is { Done: false } run) run.Pushed = cell;
            else _monsterStates[id].Walk.PushedTo(cell, now);
            return;
        }
        if (id != PlayersBody || !MayBeShoved(now)) return;
        Walk.Shift(cell.X, cell.Y, now);
    }
}
