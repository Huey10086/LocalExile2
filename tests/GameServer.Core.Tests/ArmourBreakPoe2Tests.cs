using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Armour break with the real gem data (InstanceSessionPoe2.ArmourBreak.cs).</summary>
public class ArmourBreakPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    [Theory]
    [InlineData(100, 0, 0, 0, 100)]
    [InlineData(100, 30, 0, 0, 130)]
    [InlineData(100, 30, 20, 50, 234)]
    [InlineData(3, 50, 0, 0, 4)]
    [InlineData(100, -150, 0, 0, 0)]
    public void The_amount_is_the_clients(int x, int increase, int support, int own, int amount) =>
        Assert.Equal(amount, InstanceSessionPoe2.ArmourBreakAmount(x, increase, support, own));

    // Armour Breaker at gem level 1 breaks 3.
    static InstanceSessionPoe2 Fight(MonsterRarity rarity, int armour)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Armour Breaker" && g.Kind == Poe2Gems.SkillKind);
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(205, 200, 1_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })
        { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new SavedGem(gem.Hash, 1, 0)], [monster]);
        // The heaviest: whole numbers of a small hit would hide the quarter.
        string mace = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        s.Arrange("wear", 0.01, mace);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static void Strike(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        for (double t = at + 0.1; t < at + 2.5; t += 1 / 30.0) s.Tick(t);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 9)]
    [InlineData(MonsterRarity.Magic, 6)]
    [InlineData(MonsterRarity.Rare, 3)]
    public void A_hit_lowers_the_armour_by_the_monsters_rarity(MonsterRarity rarity, int broken)
    {
        if (!Ready) return;
        var s = Fight(rarity, 1000);
        Strike(s, 1);
        Assert.Equal(1000 - broken, s.MonsterArmour(0, 3.5));
        Assert.False(s.MonsterArmourFullyBroken(0, 3.5));
        Assert.Single(s.BuffsOn(s.MonsterId(0)));
    }

    [Fact]
    public void Armour_at_zero_is_fully_broken_for_fifteen_seconds_and_then_whole_again()
    {
        if (!Ready) return;
        var s = Fight(MonsterRarity.Rare, 3);
        Strike(s, 1);
        Assert.True(s.MonsterArmourFullyBroken(0, 3.5));
        Assert.Equal(0, s.MonsterArmour(0, 3.5));
        Assert.False(s.MonsterArmourFullyBroken(0, 18.5));
        Assert.Equal(3, s.MonsterArmour(0, 18.5));
    }

    [Fact]
    public void Hits_on_fully_broken_armour_deal_a_quarter_more_physical_damage()
    {
        if (!Ready) return;
        // The same strike a second time: against armour of 1 (broken by the first) and against none to break.
        double Second(int armour)
        {
            var s = Fight(MonsterRarity.Rare, armour);
            s.CombatRules = true;     // without them armour does nothing
            Strike(s, 1);
            int before = s.MonsterLife(0);
            Strike(s, 4);
            return before - s.MonsterLife(0);
        }
        double plain = Second(0);
        Assert.True(plain > 0);
        Assert.InRange(Second(1) / plain, 1.2, 1.3);
    }

    // Imploding Impacts, "You can Break Enemy Armour to below 0": as far as the enemy's own armour (KeywordPopups ArmourOverbreak).
    [Theory]
    [InlineData(true, false, -50, -100)]
    [InlineData(false, false, 0, 0)]
    [InlineData(true, true, 0, 0)]      // a minion's break has nothing of the player's
    public void Armour_can_be_broken_below_zero_down_to_the_monsters_own(bool node, bool minion, int first, int second)
    {
        if (!Ready) return;
        var s = Fight(MonsterRarity.Rare, 100);
        if (node) s.BonusPlayerStats["warbringer_overbreak_armour"] = 1;
        void Break(int x, double at) { foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "BreakArmourBy", 0u, 0, x, at, false, minion)!) { } }
        double Taken(double at) => (double)WornStats.Call(s, "PhysicalHitTaken", 0, 100.0, at, false)!;
        Break(150, 1);
        Assert.Equal(first, s.MonsterArmour(0, 1.1));
        double before = Taken(1.1);
        Break(500, 2);
        Assert.Equal(second, s.MonsterArmour(0, 2.1));
        // -A / (A + 10 x damage): what the hit does more, beside the fully broken armour's own share.
        double More(int armour) => 1 + -armour / (-armour + 10 * 100.0);
        Assert.Equal(More(second) / More(first), Taken(2.1) / before, 6);
        Assert.True(s.MonsterArmourFullyBroken(0, 15.9));
        Assert.Equal(100, s.MonsterArmour(0, 16.1));        // 15 s from the full break on, then whole
    }

    [Fact]
    public void Negative_armour_adds_to_a_hit_by_the_clients_formula()
    {
        Assert.Equal(-0.5, Poe2CombatRules.ArmourReduction(-1000, 100), 6);
        Assert.Equal(Poe2OffenceCalc.ArmourReduction(-700, 0, 75, 0, 300), Poe2CombatRules.ArmourReduction(-700, 300, 75), 6);
    }
}
