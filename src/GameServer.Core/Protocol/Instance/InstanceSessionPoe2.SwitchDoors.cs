using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The doors a switch opens once (<see cref="Poe2SwitchDoors"/>: the secret doors of G1_8).</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The ground the area's shut doors close, in this session's own grids.</summary>
    public IReadOnlyList<Poe2DoorGround> DoorGrounds { get; init; } = [];

    /// <summary>A switch (its type) was used: the Gateway keeps it for the instance.</summary>
    public Action<string>? OnSwitchUsed { get; init; }

    /// <summary>The switches used in this instance on earlier visits: the ways they opened are open from the start.</summary>
    public IEnumerable<string> SwitchesUsedBefore { init => _openers.UnionWith(value); }

    // A click on a switch, once: the switch and its door play their events, the door's ground and the way behind it open.
    private IEnumerable<byte[]> UseSwitch(int i, Poe2SwitchDoors.Pair pair)
    {
        var o = _objects[i];
        if (o.State(pair.State) is not { } state || state == pair.Used) yield break;
        _objects[i] = o.WithState(pair.State, pair.Used);
        OnSwitchUsed?.Invoke(pair.Switch);
        foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
        for (int d = 0; d < _objects.Length; d++)
        {
            if (!string.Equals(_objects[d].TypePath, pair.Door, StringComparison.OrdinalIgnoreCase)) continue;
            var door = _objects[d];
            _objects[d] = Poe2SwitchDoors.Opened(door);
            foreach (var m in InPlaceUpdates(d, door, _objects[d])) yield return m;
            if (door.Shut) yield return ChestObjectPoe2.BlockageMessage(ServerObjectId(d), false);
        }
        foreach (var ground in DoorGrounds)
            if (string.Equals(ground.Door, pair.Door, StringComparison.OrdinalIgnoreCase)) ground.Open();
        foreach (var m in OpenWays(pair.Switch)) yield return m;
    }
}
