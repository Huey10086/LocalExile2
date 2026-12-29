namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The way on in or behind a boss's arena on a later visit (<see cref="AreaTransitionObjectPoe2.ArenaBoss"/>): the gate from Ogham
/// Village to Ogham Manor and four in the later acts (<see cref="World.Poe2ScriptedWays.HiddenInArena"/>). The client hides every area transition while all the players of the area stand in a sector named
/// <c>hide_teleports</c> (1.0.1: 0x1418deb10), and their rooms lay that sector over the arena and the exit: the ground from which it
/// could be seen begins 50 to 300 cells off. The boss's death deletes the sector (BossBase.ot). A client that
/// comes back makes it again, and a boss killed before is not placed, so nothing deletes it (live 2026-12-29: no name, no
/// click). The server then takes the exit when the player walks in.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How near the exit's walkable cell such a way is taken, in cells (ours): the gate's passage, 22 cells wide and 17
    /// deep, leads nowhere else, and who comes back from the Manor arrives outside it. An exit that stands on open ground, inside the
    /// arena, is taken from <see cref="ExitReach"/> only.</summary>
    public const int ArenaExitReach = 10;

    // Whether the player stood in such an exit's reach at the last look: only a step in takes it, not the arrival in it.
    private readonly Dictionary<int, bool> _inArenaExit = [];

    // Null: no such way is taken.
    private IReadOnlyList<byte[]>? ArenaExitTick(double now)
    {
        if (_playerLife <= 0 || PlayerStunBlocks(now)) return null;
        for (int i = 0; i < _exits.Count; i++)
        {
            if (_exits[i] is not { ArenaBoss: { } boss } exit) continue;
            var (at, to) = (Walk.Cell(now), ExitTrigger(exit));
            bool inside = Math.Max(Math.Abs(at.X - to.X), Math.Abs(at.Y - to.Y)) <= (to == (exit.GridX, exit.GridY) ? ExitReach : ArenaExitReach);
            bool stepsIn = inside && _inArenaExit.TryGetValue(i, out bool was) && !was;
            _inArenaExit[i] = inside;
            if (stepsIn && exit.Open(_questFlags, _openers) && !_monsters.Any(m => !m.Killed && string.Equals(m.VarietyId, boss, StringComparison.OrdinalIgnoreCase)))
                return TakeExit(exit, now);
        }
        return null;
    }
}
