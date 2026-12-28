using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"If you are Hit while Sprinting you will be Heavily Stunned, causing you to fall over" (KeywordPopups Sprint;
/// InstanceSessionPoe2.Sprint.cs, SprintMinimumSeconds, and SprintFall.cs).</summary>
public class SprintStunPoe2Tests
{
    static readonly byte[] DodgeUse = Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8");
    static readonly byte[] East = Convert.FromHexString("00630080B400000000");
    static readonly byte[] Stop = Convert.FromHexString("0063000000000000");
    static readonly Poe2Monsters.Attack Small = new(20, 20, 2000, 7, 21391, 26777);   // 2 % of the life: no light stun

    // A walking player of 1000 life whose dodge roll at 0.1 s sprints from 0.6 s on.
    static InstanceSessionPoe2 Walking(params (string Stat, int Value)[] stats)
    {
        var skills = Poe2StartingSkills.For(Accounts.Poe2Classes.Of(Accounts.CharacterClass.Warrior));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000, Skills: skills), random: new Random(1)) { StunMessages = true };
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Handle(East, 0);
        return s;
    }

    static InstanceSessionPoe2 Sprinting(params (string Stat, int Value)[] stats)
    {
        var s = Walking(stats);
        s.Handle(DodgeUse, 0.1);
        s.Tick(0.6);
        Assert.True(s.Sprinting);
        return s;
    }

    // As HitOnPlayer deals it: the damage is worked out within DamageCarryingStun, which looks at the hit before it.
    static List<byte[]> Hit(InstanceSessionPoe2 s, double t, Poe2Monsters.Attack? attack = null)
    {
        var damage = typeof(InstanceSessionPoe2).GetMethod("DamagePlayer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(s, [attack ?? Small, t, -1, true, null]);
        return (List<byte[]>)WornStats.Call(s, "DamageCarryingStun", damage)!;
    }

    static bool Fell(InstanceSessionPoe2 s, double t) => s.PlayerStunned(t) && s.PlayerStunned(t + StunPoe2.PlayerHeavyStunSeconds - 0.05);

    static bool Tells(IEnumerable<byte[]> sent, int value) => sent.Select(Convert.ToHexString).Contains(
        Convert.ToHexString(InstanceCombatPoe2.PlayerStatsUpdate(InstanceSessionPoe2.DefaultPlayerId, [(StunPoe2.AllHitsStunYouKey, value)]).First()));

    [Fact]
    public void A_small_hit_fells_a_sprinting_player_and_ends_the_sprint()
    {
        var walks = Walking();
        walks.Tick(1.5);
        Hit(walks, 1.5);
        Assert.False(walks.PlayerStunned(1.51));

        var s = Sprinting();
        Assert.True(Tells(s.Tick(0.71), 1));        // the client's all_hits_stun_you, a tenth of a second into the sprint
        s.Tick(1.5);
        Hit(s, 1.5);
        Assert.True(Fell(s, 1.51));
        Assert.False(s.Sprinting);
        Assert.False(s.PlayerStunned(1.5 + StunPoe2.PlayerHeavyStunSeconds + 0.01));
        Assert.Equal(980, s.PlayerLife);
        s.Tick(4.6);                                // the key is still down: up again, it does not sprint on
        Assert.False(s.Sprinting);
    }

    // Affinities of Pale Sovereign's Demand: "Cannot be Heavy Stunned while Sprinting if you've been Hit Recently", "Remove a random Ailment
    // when you start Sprinting".
    [Fact]
    public void A_hit_shortly_before_keeps_a_sprinting_player_up()
    {
        const string stat = "cannot_be_heavy_stunned_while_sprinting_if_hit_recently";
        bool Falls(bool before, int value)
        {
            var s = Sprinting((stat, value));
            if (before) s.WasHit(1.0);
            s.Tick(1.5);
            Hit(s, 1.5);
            return Fell(s, 1.51);
        }
        Assert.Equal((true, true, false), (Falls(true, 0), Falls(false, 1), Falls(true, 1)));
    }

    [Fact]
    public void The_start_of_a_sprint_cures_an_ailment()
    {
        bool Bleeds(int value)
        {
            var s = Walking(("remove_random_ailment_when_you_start_sprinting", value));
            WornStats.Call(s, "ApplyBuff", InstanceSessionPoe2.DefaultPlayerId, "bleeding", 100.0, 0.05);
            s.Handle(DodgeUse, 0.1);
            Assert.True(s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "bleeding", 0.3));
            s.Tick(0.6);
            Assert.True(s.Sprinting);
            return s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, "bleeding", 0.7);
        }
        Assert.Equal((true, false), (Bleeds(0), Bleeds(1)));
    }

    [Fact]
    public void Not_in_the_sprints_first_tenth_of_a_second_and_until_a_fifth_after_it()
    {
        var early = Sprinting();
        Hit(early, 0.65);
        Assert.False(early.PlayerStunned(0.66));

        foreach (var (after, falls) in new[] { (0.15, true), (0.25, false) })
        {
            var s = Sprinting();
            s.Tick(1.5);
            s.Handle(Stop, 1.6);
            Assert.False(s.Sprinting);
            Hit(s, 1.6 + after);
            Assert.Equal(falls, s.PlayerStunned(1.6 + after + 0.01));
        }
        var ended = Sprinting();
        ended.Tick(1.5);
        ended.Handle(Stop, 1.6);
        Assert.False(Tells(ended.Tick(1.75), 0));
        Assert.True(Tells(ended.Tick(1.81), 0));
    }

    [Fact]
    public void Unwavering_stance_takes_35_percent_of_the_bar_from_each_hit()
    {
        var s = Sprinting((Poe2PassiveStats.UnwaveringStance, 1));
        for (int n = 1; n <= 3; n++)
        {
            double t = 1.5 + n * 0.1;
            s.Tick(t);
            Assert.False(s.PlayerStunned(t));
            Hit(s, t);
            Assert.Equal(n == 3, s.PlayerStunned(t + 0.01));     // 35, 70, 105 %
        }
        Assert.True(Fell(s, 1.81));
    }

    [Fact]
    public void Running_assault_keeps_a_sprinting_player_up()
    {
        var s = Sprinting((InstanceSessionPoe2.SprintStunImmuneStat, 1));
        Assert.False(Tells(s.Tick(0.71), 1));
        s.Tick(1.5);
        Hit(s, 1.5);
        Assert.False(s.PlayerStunned(1.51));
        Assert.True(s.Sprinting);
    }

    [Fact]
    public void A_shield_that_takes_the_whole_hit_does_not_keep_the_player_up()
    {
        var s = Sprinting();
        s.Tick(1.5);
        WornStats.Set(s, "_playerEnergyShield", 500);
        Hit(s, 1.5);
        Assert.Equal(1000, s.PlayerLife);
        Assert.True(Fell(s, 1.51));
    }
}
