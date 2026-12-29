using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The nodes Honourbound and Oathsworn on the real tree (InstanceSessionPoe2.Honourbound.cs).</summary>
[Collection(SharedState.Name)]
public sealed class HonourboundPoe2Tests : SharedState
{
    const int Honourbound = 39210, Oathsworn = 14460, Life = 100_000_000;
    const string Strike = "ArmourBreakerPlayer";
    static bool Ready => SpiritKitPoe2.Ready;
    static uint Slot(int n) => InstanceGemsPoe2.GemSkillId((byte)n);
    static Poe2Monster Still(int x, MonsterRarity rarity = MonsterRarity.Normal) => SpiritKitPoe2.Still(x, Life, rarity);
    static void Run(InstanceSessionPoe2 s, double from, double to) => SpiritKitPoe2.Run(s, from, to);

    static InstanceSessionPoe2 World(int[] nodes, params Poe2Monster[] monsters)
    {
        var pick = PresetWorldPoe2.PassiveTree.Ascendancies.First(a => a.Row == PresetWorldPoe2.PassiveTree.Find(Honourbound)!.Ascendancy);
        var @class = Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == pick.Character);
        var s = PresetWorldPoe2.WithTree(@class, [Poe2Passives.EncodeAscendancy((byte)pick.ClassNo), .. nodes], 90,
            [new(SpiritKitPoe2.Gem(Strike).Hash, 20, 0), new(SpiritKitPoe2.Gem("WarBannerReservationPlayer").Hash, 1, 1)], monsters);
        (s.CombatRules, s.BonusSpirit) = (true, 2000);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.Arrange("wear", 0.01, SpiritKitPoe2.Mace);
        s.Arrange("mana", 0.01, "on");
        SpiritKitPoe2.Even(s);
        Run(s, 0.1, 1);
        return s;
    }

    static double Glory(InstanceSessionPoe2 s) => ((System.Collections.IDictionary)WornStats.Get(s, "_glory")!).Values.Cast<object>()
        .Sum(h => Convert.ToDouble(h.GetType().GetProperty("Amount")?.GetValue(h) ?? h.GetType().GetField("Amount")!.GetValue(h)));

    [Theory]
    [InlineData(MonsterRarity.Rare, true)]
    [InlineData(MonsterRarity.Unique, true)]
    [InlineData(MonsterRarity.Magic, false)]
    public void Valour_comes_every_two_seconds_beside_a_rare_or_unique_monster(MonsterRarity rarity, bool gains)
    {
        if (!Ready) return;
        var (s, plain) = (World([Honourbound], Still(210, rarity), Still(215, rarity)), World([], Still(210, rarity)));
        int before = s.Valour;
        Run(s, 1, 9);
        Run(plain, 1, 9);
        Assert.Equal((gains ? 16 : 0, 0), (s.Valour - before, plain.Valour));      // once, however many there are
        Assert.False(s.Honourbound);
    }

    [Fact]
    public void Ten_glory_consumed_give_four_valour()
    {
        if (!Ready) return;
        (int Valour, int Glory) Plants(params int[] nodes)
        {
            var s = World(nodes, Still(205), Still(900, MonsterRarity.Unique));       // the Glory comes from the unique, far away
            double at = 1;
            for (int k = 0; k < 12; k++, at += 0.5) { WornStats.Call(s, "GainGlory", 1, at); Run(s, at, at + 0.5); }
            Assert.Equal(0, s.Valour);
            double had = Glory(s);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
            Run(s, at, at + 1.2);
            Assert.NotNull(s.WarBanner);
            return (s.Valour, (int)(had - Glory(s)));
        }
        var with = Plants(Honourbound);
        Assert.True(with.Glory >= 10);
        Assert.Equal(with.Glory / 10 * 4, with.Valour);
        Assert.Equal(0, Plants().Valour);
    }

    [Fact]
    public void An_Honourbound_strike_takes_five_valour_and_launches_a_wave()
    {
        if (!Ready) return;
        var s = World([Honourbound], Still(205), Still(230), Still(170), Still(275));
        void Swing(InstanceSessionPoe2 of, double at)
        {
            of.Handle(PresetWorldPoe2.UseOn(Slot(0), of.MonsterId(0), 205, 200), at);
            of.Handle(Convert.FromHexString("01AC00"), at + 0.1);
            Run(of, at + 0.1, at + 2);
        }
        // Not yet: the strike reaches what stands before the player alone.
        WornStats.Call(s, "GainValour", 39, 1.0);
        Swing(s, 1.1);
        Assert.Equal((39, false, Life), (s.Valour, s.Honourbound, s.MonsterLife(1)));
        int blow = Life - s.MonsterLife(0);
        WornStats.Call(s, "GainValour", 4, 3.2);
        Assert.Equal((40, true), (s.Valour, s.Honourbound));
        int left = s.MonsterLife(0);
        double at = 3.3;
        for (int k = 1; k <= 8; k++, at += 2.1)
        {
            int was = s.MonsterLife(1);
            WornStats.Call(s, "GainValour", 4, at);                         // none while Honourbound
            Swing(s, at);
            Assert.Equal((40 - 5 * k, k < 8), (s.Valour, s.Honourbound));
            Assert.True(s.MonsterLife(1) < was);
        }
        int waves = Life - s.MonsterLife(1);
        // Level 20: 250 % of the weapon's damage.
        var (low, high) = s.MainHandRange();
        Assert.InRange(waves / 8.0 / ((low + high) / 2.0), 2.4, 2.6);
        Assert.Equal(waves + 8 * blow, left - s.MonsterLife(0), 8.0);       // the one struck has both
        Assert.Equal((Life, Life), (s.MonsterLife(2), s.MonsterLife(3)));   // behind him, and beyond the five metres
        Swing(s, at);
        Assert.Equal(waves, Life - s.MonsterLife(1));                       // over
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Oathsworn_gives_a_shrines_buff_for_twenty_seconds(bool taken)
    {
        if (!Ready) return;
        var s = World(taken ? [Honourbound, Oathsworn] : [Honourbound], Still(205));
        WornStats.Call(s, "GainValour", 36, 1.0);
        Run(s, 1, 1.5);
        Assert.Empty(s.HammerShrineBuffs(1.5));
        WornStats.Call(s, "GainValour", 4, 1.5);
        Run(s, 1.5, 2);
        Assert.Equal(taken ? 1 : 0, s.HammerShrineBuffs(21.4).Count);
        Assert.Empty(s.HammerShrineBuffs(21.6));
        Run(s, 2, 22);
        Assert.False(s.Honourbound);                                        // no Valour gained or consumed for 20 s
        Assert.Equal(0, s.Valour);
    }
}
