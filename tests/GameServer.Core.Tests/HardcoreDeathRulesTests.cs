using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class HardcoreDeathRulesTests
{
    static readonly DateTimeOffset DiedAt = DateTimeOffset.Parse("2026-10-26T12:00:00Z");
    static Character NewCharacter(string league) => new(Guid.NewGuid(), Guid.NewGuid(), "DeathProbe", CharacterClass.Witch,
        12, league, "G1_2", DiedAt.AddDays(-1), DiedAt, "G1_town", 3);

    [Theory]
    [InlineData("Hardcore", "Standard", false)]
    [InlineData("SSF Hardcore", "SSF Standard", false)]
    public void Death_retains_base_and_ssf(string league, string target, bool terminal)
    {
        var source = LeagueCatalog.Default.ResolveSavedLeague(league)!;
        var original = NewCharacter(league);
        var dead = HardcoreDeathRules.Apply(original, source, DiedAt);
        Assert.Equal(target, dead.League);
        Assert.Equal(new HardcoreDeathRecord(league, DiedAt, terminal), dead.HardcoreDeath);
        Assert.Equal(original with { League = target, HardcoreDeath = dead.HardcoreDeath }, dead);
        Assert.Equal(!terminal, HardcoreDeathRules.CanEnter(dead));
        Assert.Same(dead, HardcoreDeathRules.Apply(dead, source, DiedAt.AddMinutes(1)));
    }

    // The death is told once, and the death screen's button leads to the character selection; without the switch to the checkpoint.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_hardcore_character_does_not_come_back_to_life(bool hardcore)
    {
        int told = 0;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6));
        if (hardcore) session.OnHardcoreDeath = () => told++;
        session.Handle([0, (byte)InstanceProtocolPoe2.AreaGeneratedId, .. new byte[9]], -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(1);
        Assert.Equal(0, told);

        var life = typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        life.SetValue(session, 0);
        session.Tick(2);
        session.Tick(3);
        var answers = session.Handle([0, (byte)InstanceCombatPoe2.ResurrectId, 0, 0], 4);

        Assert.Equal((hardcore ? 1 : 0, hardcore, hardcore), (told, session.ExitRequested, answers.Count == 0));
        Assert.Equal(hardcore, (int)life.GetValue(session)! == 0);
    }

}
