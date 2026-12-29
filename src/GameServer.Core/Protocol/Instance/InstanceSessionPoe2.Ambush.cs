namespace GameServer.Core.Protocol.Instance;

/// <summary>Monsters that are not there until the player is near (<see cref="Poe2Monster.ComesAt"/>).</summary>
public sealed partial class InstanceSessionPoe2
{
    // Those still to come; each comes once.
    private int[] _ambushers = [];

    private IEnumerable<byte[]> AmbushTick(double now)
    {
        if (_playerLife <= 0) return [];
        var at = Walk.Cell(now);
        var due = Array.FindAll(_ambushers, k => Distance((_monsters[k].Object.GridX, _monsters[k].Object.GridY), at) <= _monsters[k].ComesAt!.Value.Cells);
        if (due.Length == 0) return [];
        _ambushers = [.. _ambushers.Except(due)];
        return [.. due.Where(k => _dormant[k]).SelectMany(k => Comes(k, _monsters[k].ComesAt!.Value.ActsAfter, now))];
    }
}
