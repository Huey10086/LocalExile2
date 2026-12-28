namespace GameServer.Gateway.Tests;

/// <summary>
/// The main quests' steps from Act 2 on whose flags this server never sets, by QuestStates row, as
/// <see cref="CampaignChainPoe2Tests"/> finds them. The list may only get shorter: the test fails on a broken step that is
/// not here, and on a flag here that comes. Whoever closes a step takes its line out in the same commit.
/// </summary>
static class CampaignBrokenStepsPoe2
{
    public sealed record Step(int Row, string[] Missing);

    public static readonly IReadOnlyList<Step> Known =
    [
    ];
}
