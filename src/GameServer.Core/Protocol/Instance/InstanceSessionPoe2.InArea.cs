namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// In-area transitions (PORTING-POE2.md wave 86): Ogham Manor's stairs, AreaTransition objects whose
/// <see cref="AreaTransitionObjectPoe2.InAreaTarget"/> is the partner transition's cell (World.Poe2InAreaExits). A
/// click walks up and takes them as it does an exit (InstanceSessionPoe2.WalkUps.cs); they put the player at the partner
/// instead of changing area: S→C 0x1dd, the teleport Resurrect at Checkpoint uses.
/// The client sends a click on the stairs as an interaction (the stair's entity id) and leaves the walk and the arrival to
/// the server (live, 1.0.0c).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The in-area transitions the player took, as (from, to) cells, for the log and tests.</summary>
    public IReadOnlyList<((int X, int Y) From, (int X, int Y) To)> InAreaTaken { get { lock (_lock) return [.. _inAreaTaken]; } }

    private readonly List<((int X, int Y), (int X, int Y))> _inAreaTaken = [];

    /// <summary>The row boat's ways between an island of Act 4 and the ship beside it (Poe2Travel.RowBoatWays), by the event a dialogue
    /// option dispatches; empty (Game_POE2_ROW_BOAT=0): the option only ends the dialogue.</summary>
    public IReadOnlyDictionary<string, (int X, int Y)> RowBoatWays { get; init; } = new Dictionary<string, (int X, int Y)>();

    // The objects used and the varieties killed here that open a way (Poe2ScriptedWays).
    private readonly HashSet<string> _openers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The bosses killed in this instance on earlier visits, as <see cref="OnBossKilled"/> named them (the variety, or
    /// "variety#n"): they are not placed again, so the ways their deaths opened are open from the start.</summary>
    public IEnumerable<string> KilledBefore { init => _openers.UnionWith(value.Select(name => name.Split('#')[0])); }

    private IEnumerable<byte[]> OpenWays(string? opener)
    {
        if (opener is null || !_exits.Any(e => string.Equals(e.OpenedBy, opener, StringComparison.OrdinalIgnoreCase)) || !_openers.Add(opener)) yield break;
        for (int i = 0; i < _exits.Count; i++)
            if (string.Equals(_exits[i].OpenedBy, opener, StringComparison.OrdinalIgnoreCase) && _exits[i].Open(_questFlags, _openers)) yield return ExitCreated(i);
    }

    // The exit the player clicked with the move button and is on its way to: taken on arrival (ExitWalkTick).
    private int? _clickedExit;

    // A press of the move button on an exit, to another area or a stair: a single walk to the server's exit position, never a
    // remote teleport. The interaction with one is BeginExitWalk's (InstanceSessionPoe2.WalkUps.cs).
    private IReadOnlyList<byte[]>? UseOnExit(UseSkillPoe2 use, double now)
    {
        if (use.SkillId != ClickMoveSkill || use.TargetId is not uint target || ExitIndex(target) is not int i) return null;
        // The move button held over a way out of the area is the walk it was: only a press leaves.
        if (_exits[i].InAreaTarget is null && InstanceHeldPoe2.IsContinuation(use)) return null;
        if (LeavingTo is not null || !_exits[i].Open(_questFlags, _openers)) return [];
        var goal = ExitTrigger(_exits[i]);
        bool trialExit = TrialRoutesOn && _exits[i].InAreaTarget is null && _area?.Id is (Foyer or World.Poe2ChaosTrial.Airlock);
        var orders = FollowClick(goal.X, goal.Y, now, absoluteCell: true, trialExit: trialExit);
        _clickHeld = false;
        _clickedExit = i;
        return orders;
    }

    // Beside a checkpoint or a quest's closed gate that stands on it (the player's own map), where there is open ground.
    private (int X, int Y) InAreaLanding((int X, int Y) target)
    {
        var (x, y) = ExitTrigger(target.X, target.Y, _playerWalkable);
        return _playerWalkable?.Invoke(x, y) == false ? ExitTrigger(target.X, target.Y, _openGround) : (x, y);
    }

    // Takes an in-area transition to `target` (the partner's cell, or a telepad point): the player at the walkable cell
    // nearest to it, its actions ended.
    private IReadOnlyList<byte[]> TakeInAreaTransition((int X, int Y) target, double now)
    {
        var from = Walk.Cell(now);
        var stop = EndActionsForTeleport(now);
        var (x, y) = InAreaLanding(target);
        PlaceFar(x, y, now);
        _minionsLeftBehind = true;
        _inAreaTaken.Add((from, (x, y)));
        return [.. stop, InstanceMovementPoe2.Teleport(PlayerId, x, y)];
    }

    // The player's actions end before the server puts it elsewhere in the area (0x1dd): what it was walking to, its hold,
    // and a dodge roll, whose next tick would put the walk estimate back on the old floor. Returns the stop (0x64) to send
    // before the 0x1dd when the player is walking: the client keeps its stored direction through the position set and would
    // walk on from the new cell while the server has it standing there (live: off the landing into the manor's stairwell).
    private IReadOnlyList<byte[]> EndActionsForTeleport(double now)
    {
        bool walking = Walk.Walking || _clickPath is not null || _exitWalk is { Way.Walks: true };
        CancelAttack(now);
        EndObjectWalks(now);
        CutRoll(now);
        (_approach, _held) = (null, null);
        (_clickPath, _clickHeld) = (null, false);
        if (!walking) return [];
        var (x, y) = Walk.Turn(0, 0, now);
        return [InstanceMovementPoe2.DirectionMoveEcho(PlayerId, 0, 0, x, y)];
    }
}