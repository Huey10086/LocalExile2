using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A strike used on a monster hits every monster its swing covers, as one used at the ground does: the 1.0 client's swing driver
/// (27643583 0x141d69f10), its hit (0x141d66f00) and the check of whom it may hit (0x141d66dc0, 0x141d66bc0) never ask for the action's
/// target object, which only turns the swing. The monsters have a real one's body.</summary>
public class ClickedStrikesPoe2Tests
{
    static Poe2Monster Dog(int x, int y) => Still(x, y) with
    {
        Variety = PresetWorldPoe2.Minion("Metadata/Monsters/RabidFeralDogMonster/RabidDog", 60)!.Variety! with { MovementSpeed = 0 },
    };

    // Ahead and clicked, ahead of it, beside it, behind the player, ahead but far out of reach.
    static InstanceSessionPoe2 Fight(string effect) => InFight(effect, 20, 1, Dog(208, 200), Dog(205, 200), Dog(207, 204), Dog(188, 200), Dog(250, 200));

    [Theory]
    [InlineData("BoneshatterPlayer", 1)]
    [InlineData("ArmourBreakerPlayer", 1)]
    [InlineData("FangsOfFrostPlayer", 1)]
    [InlineData("IceStrikePlayer", 1)]
    [InlineData("KillingPalmPlayer", 1)]
    [InlineData("CullTheWeakPlayer", 1)]
    public void A_clicked_strike_hits_its_neighbours_once_and_nobody_behind(string effect, int each)
    {
        if (!Ready) return;
        var lost = Use(Fight(effect), 1, 2.5, target: 0, monsters: 5);
        Assert.Equal([each, each, each, 0, 0], Enumerable.Range(0, 5).Select(i => lost.Count(l => l.Monster == i)));
        Assert.Single(lost.Select(l => Math.Round(l.At, 2)).Distinct());
    }

    // Perfect Strike's swing is in the clip it is let go with; Lunar Assault's left and right claws are two parts of a chain; the two circles
    // of Gladiator's Prowess are its two swords; Rapid Assault's and Bloodied Blade's patterns are those of the clips theirs are views of.
    [Theory]
    [InlineData("PerfectStrikePlayer")]
    [InlineData("LunarAssaultPlayer")]
    [InlineData("GladiatorsProwessPlayer")]
    [InlineData("RapidAssaultPlayer")]
    [InlineData("ChannelledBloodiedBladePlayer")]
    public void Swings_found_in_another_clip_hit_the_neighbours_too(string effect)
    {
        if (!Ready) return;
        var lost = Use(InFight(effect, 20, 1, Dog(208, 200), Dog(205, 200), Dog(207, 201), Dog(250, 200)), 1, 4, target: 0, monsters: 4);
        double[] Times(int i) => [.. lost.Where(l => l.Monster == i).Select(l => Math.Round(l.At, 2))];
        Assert.NotEmpty(Times(0));
        Assert.Equal(Times(0), Times(1));
        Assert.Equal(Times(0), Times(2));
        Assert.Empty(Times(3));
    }

    [Fact]
    public void The_neighbours_take_what_the_clicked_one_takes()
    {
        if (!Ready) return;
        var lost = Use(InFight("BoneshatterPlayer", 20, MiddleDice, Dog(208, 200), Dog(207, 204)), 1, 2.5, target: 0, monsters: 2);
        Assert.Equal(2, lost.Count);
        Assert.Equal(lost[0].Life, lost[1].Life);
    }

    [Fact]
    public void A_swing_whose_clicked_monster_has_died_still_hits_the_others()
    {
        if (!Ready) return;
        var s = Fight("BoneshatterPlayer");
        bool dead = false;
        var lost = Use(s, 1, 2.5, target: 0, monsters: 5, each: t =>
        {
            if (!dead && t > 1.05) { dead = true; Call(s, "DamageMonster", 0, Many * 2, t); }
        });
        Assert.True(dead);
        Assert.Contains(lost, l => l.Monster == 1);
        Assert.Contains(lost, l => l.Monster == 2);
    }

    // The client moves the action's cell along with the clicked monster: the swing goes to where that is at the contact.
    [Fact]
    public void The_swing_turns_with_the_clicked_monster()
    {
        if (!Ready) return;
        var s = InFight("IceStrikePlayer", 20, 1, Dog(208, 200), Dog(193, 201), Dog(207, 201));
        bool moved = false;
        var lost = Use(s, 1, 2.5, target: 0, monsters: 3, each: t =>
        {
            if (!moved && t > 1.05) { moved = true; s.PlaceMonster(0, (192, 200), t); }
        });
        Assert.Equal([0, 1], lost.Select(l => l.Monster).Distinct().Order());
    }
}
