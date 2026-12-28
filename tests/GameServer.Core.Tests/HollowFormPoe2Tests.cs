using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Hollow Form (InstanceSessionPoe2.HollowForm.cs).</summary>
public class HollowFormPoe2Tests : SpiritKitPoe2
{
    const string Hollow = "MetaHollowFormPlayer";
    const int Tough = 100_000_000;

    // The mace's attack time at 30 % less speed: the channel's (AttackSpeedMultiplier -30) and its images'.
    static double Slowed => PresetWorldPoe2.Items[Mace].Weapon!.AttackMs / 1000.0 / 0.7;

    static InstanceSessionPoe2 Channeller(int level, string inside = "ArmourBreakerPlayer", params Poe2Monster[] monsters)
    {
        var s = Fight("RollingSlamPlayer", 1, Hollow, level, inside, null, monsters.Length > 0 ? monsters : [Still(220, Tough)]);
        Even(s);
        return s;
    }

    // Holds the skill at a cell from 2 s on; the times at which images came.
    static List<double> Channels(InstanceSessionPoe2 s, double seconds, int x = 20, double from = 2)
    {
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), x, 0), from);
        var seen = new HashSet<uint>();
        var came = new List<double>();
        double t = from;
        for (; t < from + seconds; t += 1 / 60.0)
        {
            s.Tick(t);
            foreach (var image in s.HollowImages) if (seen.Add(image.Id)) came.Add(t - from);
        }
        s.Handle(Convert.FromHexString("01AC00"), t);
        return came;
    }

    [Theory]
    [Trait("Confirms", "MetaHollowFormPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_channel_makes_an_image_each_attack_time_that_strikes_once_and_vanishes(int level)
    {
        if (!Ready) return;
        var s = Channeller(level);
        double each = Slowed, strike = Slowed;
        int before = s.MonsterLife(0);
        var came = Channels(s, each * 3.5);
        Assert.Equal(3, came.Count);
        for (int k = 0; k < 3; k++) Assert.InRange(came[k], each * (k + 1) - 0.01, each * (k + 1) + 0.06);
        double end = 2 + each * 3.5;
        Run(s, end, end + strike + 0.8);
        Assert.Empty(s.HollowImages);
        int three = before - s.MonsterLife(0);
        Run(s, end + strike + 0.8, end + strike + 4);
        Assert.Equal(three, before - s.MonsterLife(0));                      // no more after the key is up

        // The same attack by hand: the image's is 15 % less.
        var hand = Fight("ArmourBreakerPlayer", 1, null, 1, null, null, Still(205, Tough));
        Even(hand);
        double own = Use(hand, Slot(0), 2);
        Assert.InRange(three / 3.0 / own, 0.84, 0.86);
    }

    [Theory]
    [Trait("Confirms", "MetaHollowFormPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_power_charge_makes_two_images_more_and_none_is_gained_meanwhile(int level)
    {
        if (!Ready) return;
        var s = Channeller(level);
        double each = Slowed;
        s.GainCharges(ChargeTypePoe2.Power, 1, 1.9);
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 20, 0), 2);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 2.01));               // it goes on use (SkillConsumesPowerChargesOnUse)
        Run(s, 2, 2 + each / 2);
        s.GainCharges(ChargeTypePoe2.Power, 1, 2 + each / 2);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 2 + each / 2));
        Run(s, 2 + each / 2, 2 + each * 1.2);
        Assert.Equal(3, s.HollowImages.Count);
        Assert.Equal(3, s.HollowImages.Select(i => i.Cell).Distinct().Count());
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 2 + each * 1.2));
        s.Handle(Convert.FromHexString("01AC00"), 2 + each * 1.2);
        Run(s, 2 + each * 1.2, 2 + each * 1.2 + 0.2);
        s.GainCharges(ChargeTypePoe2.Power, 1, 2 + each * 1.2 + 0.2);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Power, 2 + each * 1.2 + 0.2));
    }

    // Quality 20: "10% chance to not consume Power Charges" (base_power_charge_skip_consume_chance_%, 500 thousandths each).
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(0, 0, 0)]
    [InlineData(20, 10, 60)]
    public void Its_quality_can_keep_the_power_charge(int quality, int least, int most)
    {
        if (!Ready) return;
        var s = At(quality, () => Channeller(20));
        int kept = 0;
        double t = 2;
        for (int n = 0; n < 300; n++)
        {
            s.GainCharges(ChargeTypePoe2.Power, 1 - s.Charges(ChargeTypePoe2.Power, t), t);
            s.Handle(PresetWorldPoe2.UseAt(Slot(1), 20, 0), t);
            kept += s.Charges(ChargeTypePoe2.Power, t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            for (double end = t + Slowed + 0.5; t < end; t += 1 / 15.0) s.Tick(t);
        }
        Assert.InRange(kept, least, most);
    }

    [Theory]
    [Trait("Confirms", "MetaHollowFormPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void An_image_costs_four_fifths_of_the_socketed_skill(int level)
    {
        if (!Ready) return;
        var s = Channeller(level);
        double each = Slowed;
        s.Arrange("mana", 1.5, "off");
        int cost = Gem("ArmourBreakerPlayer").At(1)!.Combat!.Mana * 80 / 100;
        Assert.True(cost > 0);
        WornStats.Set(s, "_playerMana", cost);
        s.CombatRules = true;                                                // without them the regeneration goes on
        s.BonusPlayerStats["mana_regeneration_rate_+%"] = -100_000;
        var came = Channels(s, each * 2.5);
        Assert.Single(came);                                                 // the second one is not paid
        Assert.Equal(0, s.PlayerMana);
    }

    [Theory]
    [Trait("Confirms", "MetaHollowFormPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Images_strike_within_sixty_units_and_not_beyond(int level)
    {
        if (!Ready) return;
        int reach = (int)(60 * Unit);
        foreach (var (x, struck) in new[] { (reach, true), (reach + 8, false) })
        {
            var s = Channeller(level, "ArmourBreakerPlayer", Still(200 + x, Tough));
            Channels(s, Slowed * 1.5, x);
            Run(s, 5, 9);
            Assert.Equal(struck, s.MonsterLife(0) < Tough);
        }
    }

    // A channelled skill is none that an image can perform.
    [Fact]
    public void An_image_performs_no_skill_that_does_not_fit()
    {
        if (!Ready) return;
        var s = Channeller(1, "SparkPlayer");
        Assert.Empty(Channels(s, 3));
    }

    // MantraOfIllusions reads the image's object id from 0x1fb (0x1417897d0) and fades it out at the byte 0 of 0x30e (0x141789a80).
    [Theory]
    [InlineData("", 1)]
    [InlineData("-all", 0)]
    public void The_client_fades_an_image_in_and_out_unless_that_is_closed(string untried, int times)
    {
        if (!Ready) return;
        var s = Channeller(1);
        s.Untried = InstanceSessionPoe2.UntriedFrom(untried);
        var sent = new List<byte[]>(s.Handle(PresetWorldPoe2.UseAt(Slot(1), 20, 0), 2));
        double t = 2;
        for (; t < 2 + Slowed * 1.3; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        uint image = Assert.Single(s.HollowImages).Id;
        sent.AddRange(s.Handle(Convert.FromHexString("01AC00"), t));
        for (; t < 2 + Slowed * 2.5; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        int begun = sent.FindIndex(m => Is(m, InstanceSkillsPoe2.DetachedActionId)), ended = sent.FindIndex(m => Is(m, InstanceSkillsPoe2.DetachedActionEventId));
        Assert.Equal(times, sent.Count(m => Is(m, InstanceSkillsPoe2.DetachedActionId)));
        Assert.Equal(times, sent.Count(m => Is(m, InstanceSkillsPoe2.DetachedActionEventId)));
        if (times == 0) return;
        Assert.Equal(BitConverter.GetBytes(image), sent[begun][^4..]);
        Assert.Equal(0, sent[ended][^1]);
        Assert.True(sent.FindIndex(m => Is(m, InstanceProtocolPoe2.CreateObjectId)) < begun && begun < ended);
    }
}
