namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The boulder of the Boulder Ants (RockSlider, RockSliderVoltaxic): the client draws it until the shared state <c>no_rocks</c> is 1
/// (their .ot: HideMeshSegmentsBySubstring). Their heavy stun and melee clips are made, in every stance, for an ant that has lost it: in
/// knockdown_bwd_01 the five shards hang 90 to 256 units up for 2.1 of 2.9 s, in norock_attack_01 / 02 they lie 200 units under the ground
/// (Agents/docs/poe2-client-messages.md). So it is gone when the first of those clips begins.
/// <para><b>Inferred</b>: that moment. The client's data name the state, the clips and a buff for it (RockSliderLostRock, less fire and cold
/// resistance; not given here), not when the official server sets it: that stands in the monster's .ais, which no client has.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RocksLost = "no_rocks";

    /// <summary>Whether the client is told of a lost boulder (on unless <c>Game_POE2_LOST_ROCKS=0</c>). Not seen in the real client yet.</summary>
    public bool LostRocksShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LOST_ROCKS") != "0";

    // Once a monster: the state stays, and nothing comes for a type without it.
    private List<byte[]> LosesRocks(int i) => LostRocksShown ? SetMonsterState(i, RocksLost, 1) : [];
}
