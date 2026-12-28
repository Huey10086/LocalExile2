using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Savage Fury (InstanceSessionPoe2.SavageFury.cs), without the animal form, which is open there.</summary>
public class GemsKnownSavageFuryPoe2Tests : SpiritKitPoe2
{
    const string Fury = "SavageFuryPlayer", Frenzy = "SavageFuryActivePlayer", Attack = "ArmourBreakerPlayer";

    static InstanceSessionPoe2 World(int level, bool on = true)
    {
        var s = Fight(Attack, 1, on ? Fury : null, level);
        Run(s, 1, 2);
        return s;
    }

    static void Release(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 3, 0), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.02);
        for (double t = at + 0.02; t < at + 2 && s.FrenzyUntil is null; t += 0.01) s.Tick(t);
    }

    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1)]
    [InlineData(20)]
    public void One_Fury_for_each_attack_that_hits_and_half_a_second_of_frenzy_for_each(int level)
    {
        if (!Ready) return;
        var without = World(level, on: false);
        Assert.True(Use(without, Slot(0), 2) > 0);
        Assert.Equal(0, without.Fury);

        var s = World(level);
        for (int k = 1; k <= 3; k++)
        {
            Assert.True(Use(s, Slot(0), 2 + 2.5 * (k - 1)) > 0);
            Assert.Equal(k, s.Fury);
        }
        Release(s, 10);
        double begins = SkillsEastWorldPoe2.Field(s, "_frenzyPaid") is double paid ? paid : 0;
        Assert.Equal(1.5, s.FrenzyUntil!.Value - begins, 0.05);
        Assert.Equal(0, s.Fury);
        Run(s, begins + 0.02, begins + 1.4);
        Assert.NotNull(s.FrenzyUntil);
        Run(s, begins + 1.4, begins + 1.6);
        Assert.Null(s.FrenzyUntil);
    }

    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_frenzy_gives_damage_and_takes_life_but_never_the_last(int level)
    {
        if (!Ready) return;
        int more = PresetWorldPoe2.Gems.Triggered(Frenzy)!.At(level)!.Combat!.Sets![0].Stats["wild_beast_damage_+%_final"];
        (int Damage, int Life) Of(bool frenzy)
        {
            var s = World(level);
            WornStats.Set(s, "_fury", frenzy ? 20 : 0);
            Release(s, 2);
            Assert.Equal(frenzy, s.FrenzyUntil is not null);
            Assert.Equal(frenzy, s.HasBuff(s.PlayerId, "onslaught", 4));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            return (Use(s, Slot(0), 4, 2), s.PlayerLife);
        }
        var (plain, with) = (Of(false), Of(true));
        Assert.True(plain.Damage > 0);
        double part = with.Damage / (double)plain.Damage / (1 + more / 100.0);
        Assert.True(part is > 0.97 and < 1.03, $"{plain.Damage} without, {with.Damage} with {more} % more");
        // 180 % of the life a minute: 3 % a second, for about four seconds.
        Assert.True((plain.Life - with.Life) / (double)plain.Life is > 0.09 and < 0.13, $"{plain.Life} without, {with.Life} with");

        var low = World(level);
        WornStats.Set(low, "_maximumLife", 10_000);
        WornStats.Set(low, "_playerLife", 50);
        WornStats.Set(low, "_fury", 20);
        Release(low, 2);
        for (double at = 4; at < 9; at += 0.05) { low.Tick(at); Assert.True(low.PlayerLife >= 1); }
    }
}
