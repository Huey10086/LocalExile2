using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the Warrior's warcries have in common: how far they are heard, the Power they count and the walk while shouting.</summary>
public class WarriorCryPoe2Tests
{
    // Fortifying Cry is refused without a shield.
    static string[] Hands(string cry) => cry == "FortifyingCryPlayer" ? [Base(5), "Metadata/Items/Armours/Shields/FourShieldStr1"] : [Base(5)];

    static void Shout(InstanceSessionPoe2 s, double until)
    {
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 1, 0), 1);
        s.Handle(Release, 1.05);
        for (double t = 1.05; t < until; t += 0.02) s.Tick(t);
    }

    static bool Provoked(InstanceSessionPoe2 s, int i)
    {
        var state = ((System.Collections.IList)WornStats.Get(s, "_monsterStates")!)[i]!;
        return (bool)state.GetType().GetField("Aggro")!.GetValue(state)!;
    }

    // The clip's contact, at 0.36 to 0.47 of the action, is when a cry counts and when its use is spent (ActiveSkills _40 = 2, 0x141c25860):
    // one stunned before it empowers nothing and may be used again.
    [Theory]
    [InlineData("InfernalCryPlayer", 1)]
    [InlineData("InfernalCryPlayer", 20)]
    [InlineData("FortifyingCryPlayer", 1)]
    [InlineData("FortifyingCryPlayer", 20)]
    public void It_is_heard_and_cools_down_from_its_contact_on(string cry, int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World() => Fight(cry, level, 0, [Still(206, 200, rarity: MonsterRarity.Unique)], wear: [Base(5), Base(12)]);
        var s = World();
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 1, 0), 1);
        s.Handle(Release, 1.01);
        double seconds = s.LastPlayerAction!.Value.Seconds, t = 1.01;
        for (; t < 1 + seconds * 0.35; t += 0.01) s.Tick(t);
        Assert.Equal(0, s.EmpoweredAttacks);
        Assert.Null(s.CooldownEnds(Slot()));
        for (; t < 1 + seconds * 0.5; t += 0.01) s.Tick(t);
        Assert.True(s.EmpoweredAttacks > 0);
        Assert.InRange(s.CooldownEnds(Slot())!.Value, 1 + seconds * 0.35 + 8, 1 + seconds * 0.5 + 8);

        var stunned = World();
        stunned.StunMessages = true;        // no stun without it
        stunned.StunRandom = new ItemWorldPoe2.Always(0);
        stunned.Handle(PresetWorldPoe2.UseAt(Slot(), 1, 0), 1);
        stunned.Handle(Release, 1.01);
        for (t = 1.01; t < 1 + seconds * 0.2; t += 0.01) stunned.Tick(t);
        WornStats.Call(stunned, "StunPlayer", 0, 100 * stunned.PlayerLife, new Poe2Monsters.Attack(1, 1, 1000, 7, 0, 0), t);
        Assert.True(stunned.PlayerStunned(t + 0.01));
        for (; t < 3; t += 0.01) stunned.Tick(t);
        Assert.Equal(0, stunned.EmpoweredAttacks);
        Assert.Null(stunned.CooldownEnds(Slot()));
    }

    // "Warcry radius is 4 metres": 40 units, to the body's edge.
    [Theory]
    [InlineData("InfernalCryPlayer", 1)]
    [InlineData("InfernalCryPlayer", 20)]
    [InlineData("FortifyingCryPlayer", 1)]
    [InlineData("FortifyingCryPlayer", 20)]
    [InlineData("SeismicCryPlayer", 1)]
    [InlineData("SeismicCryPlayer", 20)]
    [InlineData("IntimidatePlayer", 1)]
    [InlineData("IntimidatePlayer", 20)]
    [InlineData("AncestralCryPlayer", 1)]
    [InlineData("AncestralCryPlayer", 20)]
    public void It_is_heard_as_far_as_its_radius(string cry, int level)
    {
        if (!Ready) return;
        int far = (int)Math.Round(InstanceSessionPoe2.AreaCells(40) + InstanceSessionPoe2.AreaSlack), body = Poe2ClientReach.Body.Monster(0).TargetingSize;
        var s = Fight(cry, level, 0, [Still(200 + far + body - 2, 200), Still(200 - far - body - 3, 200)], wear: Hands(cry));
        s.FillGlory(1);
        Shout(s, 3);
        Assert.Equal((true, false), (Provoked(s, 0), Provoked(s, 1)));
    }

    // "Empowers an Attack for every {0} enemy Power, up to {1}": three uniques of 20 and a normal one of 1 are 61, over the limit of 50.
    [Theory]
    [InlineData("InfernalCryPlayer", 1, 5)]
    [InlineData("InfernalCryPlayer", 20, 5)]
    [InlineData("SeismicCryPlayer", 1, 5)]
    [InlineData("SeismicCryPlayer", 20, 5)]
    [InlineData("IntimidatePlayer", 1, 5)]
    [InlineData("IntimidatePlayer", 20, 5)]
    [InlineData("FortifyingCryPlayer", 1, 10)]          // a Shield Wave for every 5
    [InlineData("FortifyingCryPlayer", 20, 10)]
    public void It_empowers_by_the_power_it_counts_up_to_its_limit(string cry, int level, int attacks)
    {
        if (!Ready) return;
        int Of(params MonsterRarity[] near)
        {
            var s = Fight(cry, level, 0, [Still(212, 200), .. near.Select((r, k) => Still(188, 190 + 10 * k, rarity: r))], wear: [Base(5), Base(12)]);
            Prime(s, 0, 1, 0.99);       // Seismic Cry empowers when it stuns one heavily
            Shout(s, 3);
            return s.EmpoweredAttacks;
        }
        Assert.Equal(attacks, Of(MonsterRarity.Unique, MonsterRarity.Unique, MonsterRarity.Unique));
        Assert.Equal(20 / (50 / attacks), Of(MonsterRarity.Unique));
        Assert.Equal(1, Of());          // less than one attack's Power is still one
    }

    // movement_speed_+%_final_while_performing_action -70, its acceleration of 160 a second and the locked half of the action
    // (Poe2ActionPace), in a shout of half the speed, which lasts long enough to come down to the 30 %.
    [Theory]
    [InlineData("InfernalCryPlayer", 1)]
    [InlineData("InfernalCryPlayer", 20)]
    [InlineData("FortifyingCryPlayer", 1)]
    [InlineData("FortifyingCryPlayer", 20)]
    [InlineData("SeismicCryPlayer", 1)]
    [InlineData("SeismicCryPlayer", 20)]
    [InlineData("IntimidatePlayer", 1)]
    [InlineData("IntimidatePlayer", 20)]
    [InlineData("AncestralCryPlayer", 1)]
    [InlineData("AncestralCryPlayer", 20)]
    public void The_player_walks_on_at_a_lower_pace(string cry, int level)
    {
        if (!Ready) return;
        var s = Fight(cry, level, 0, [Still(212, 200)], wear: Hands(cry));
        s.FillGlory(1);
        s.BonusPlayerStats["warcry_speed_+%"] = -50;
        WornStats.Call(s, "ForgetCombatStats");
        Shout(s, 1.2);
        var pace = s.Walk.Pace!;
        Assert.Equal(1 - 1.6 * 0.1, pace.At(1.1), 2);
        Assert.Equal(0.3, pace.At(1.7), 2);
        Assert.Equal(0.3 + 1.6 * 0.1, pace.At(1.9), 2);        // free from the middle of its 1.6 s on
    }
}
