using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The lift out of the Temple of Kopec and the quest flags of the ways a script opens (<see cref="Poe2ScriptedWays"/>).
/// Alva's "Investigate Platform" calls her activate_lift (<see cref="Poe2ClientFunctions.ActivateLift"/>): 30 s of talk, then
/// the client fades the screen of those on the lift to black over 2 s. TimePortalLift itself, whose rise the client would show,
/// is placed by no room, so nothing rises here: who stands within its 35 cells is taken up when the screen is black, and the way
/// stays open for who was not.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>activate_lift: Delay( 30.0, … FadeToBlack( 2000, 8000, 1000 ) ).</summary>
    public const double LiftRideSeconds = 32;

    /// <summary>The radius of TimePortalLift.ot's ControlZone, whose players are the ones on it.</summary>
    public const int LiftRadius = 35;

    private double? _liftLeaves;
    private Poe2ScriptedWays.Opener? _wayTaken;

    // CallOnBoth( activate_lift ).
    private IEnumerable<byte[]> ActivateLift(NpcTalk talk, int npc, double now)
    {
        if (npc < 0 || npc >= _objects.Length || !Poe2ScriptedWays.ActivatesLift(talk.Script)
            || Poe2ClientFunctions.Of(_objects[npc].TypePath, Poe2ClientFunctions.ActivateLift) is not { } function) yield break;
        _liftLeaves ??= now + LiftRideSeconds;
        foreach (var m in CallClientFunction(ServerObjectId(npc), function)) yield return m;
        foreach (var m in SetQuestFlags([Poe2ScriptedWays.LiftFlag])) yield return m;
    }

    private IReadOnlyList<byte[]>? PortalLiftTick(double now)
    {
        if (_liftLeaves is not { } at || _pausedAt is not null || now < at) return null;
        _liftLeaves = null;
        var (x, y) = Walk.Cell(now);
        return LeavingTo is null && _playerLife > 0 && _exits.FirstOrDefault(e => e.OpenFlag == Poe2ScriptedWays.LiftFlag && e.InAreaTarget is null
                && e.Open(_questFlags, _openers) && Math.Max(Math.Abs(e.GridX - x), Math.Abs(e.GridY - y)) <= LiftRadius) is { } lift
            ? TakeExit(lift, now) : null;
    }

    // The flags of a way taken within the area, sent after its teleport.
    private IEnumerable<byte[]> WayTakenTick()
    {
        if (_wayTaken is not { } way) yield break;
        _wayTaken = null;
        if ((way.Drops ?? []).Count(_questFlags.Remove) > 0)
        {
            _onQuestFlags?.Invoke([.. _questFlags]);
            if (_quests.FlagCount > 0) yield return InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags));
        }
        foreach (var m in SetQuestFlags(way.Sets ?? [])) yield return m;
    }
}
