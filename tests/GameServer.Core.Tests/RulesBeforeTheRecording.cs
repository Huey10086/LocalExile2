using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>For the tests of the drops and the vendors as they are where nothing was recorded (above level 13) or with the switches off: the rules
/// recorded on the official server have <see cref="RecordedDropsPoe2Tests"/>.</summary>
public abstract class RulesBeforeTheRecording : SharedState
{
    protected RulesBeforeTheRecording() => (Poe2Drops.Recorded, Poe2Drops.RecordedGold, Poe2Shops.Recorded, InstanceSessionPoe2.FullBagFalls) = (false, false, false, false);
}
