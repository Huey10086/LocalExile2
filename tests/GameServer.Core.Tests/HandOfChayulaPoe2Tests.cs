using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Hand of Chayula (InstanceSessionPoe2.HandOfChayula.cs).</summary>
public class HandOfChayulaPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    const string Hand = "HandOfChayulaPlayer", Voltaic = "VoltaicMarkPlayer";

    static InstanceSessionPoe2 Palm(int level, string[] inside, params Poe2Monster[] monsters)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Monk, [new(Gem(Hand).Hash, 1, 0), new(Gem(Hand).Hash, level, 1),
            .. inside.Select((g, k) => new SavedGem(Gem(g).Hash, 1, 1, k))], monsters.Length > 0 ? monsters : [Still(230, 100_000_000)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == Gem(Hand).Weapons![0] && Poe2Items.IsGearBase(t))
            .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        Even(s);
        return s;
    }

    [Theory]
    [Trait("Confirms", Hand)]
    [InlineData(1, 0.67)]
    [InlineData(20, 2.09)]
    public void Hand_of_Chayula_dashes_to_an_enemy_and_deals_mostly_chaos(int level, double share)
    {
        if (!Ready) return;
        var s = Palm(level, []);
        int dealt = Strike(s, 1);
        var (low, high) = s.MainHandRange();
        Assert.InRange(dealt / ((low + high) / 2.0 * share), 0.97, 1.03);
        Assert.InRange(s.Walk.Cell(3).X, 215, 230);                          // beside it
        Assert.Empty(s.MonsterDebuffs(0, 3));
        // Armour takes the most it can of the 27 % that stay physical, and evasion counts for nothing.
        for (int k = 0; k < 5; k++)
        {
            var hard = Palm(level, [], Hard(230, 100_000_000, 100_000_000, 1_000_000));
            hard.CombatRules = true;
            double left = dealt * (0.73 + 0.27 * (1 - Poe2CombatRules.MonsterMaxPhysicalReduction / 100.0));
            Assert.InRange(Strike(hard, 1), left - 1, left + 1);                 // whole numbers
        }
        // Its dash of 65 cells counts with the step of 10, the weapon's reach not (0x141f20bf0, 0x141f20ae0): a target at the end of the dash is
        // struck as soon as one within the weapon's reach, and from a second's walk further away the player walks that second first.
        int plain = (int)(double)WornStats.Call(s, "PlayerMeleeReach", Slot(1), AttackPoe2.Of(s.PlayerSkills.Single(k => k.Id == Slot(1)))!,
            WornStats.Call(s, "GemCombat", Slot(1)), 0)!;
        int dash = Gem(Hand).Effect.Sets![0].Stats["base_melee_dash_range"], walk = (int)DirectionWalk.DefaultSpeed;
        Assert.Equal(65, dash);
        double Lands(int cells)
        {
            int x = 200 + cells;
            var far = Palm(level, [], Still(x, 100_000_000));
            int full = far.MonsterLife(0);
            far.Handle(PresetWorldPoe2.UseOn(Slot(1), far.MonsterId(0), x, 200), 1);
            for (double t = 1; t < 5; t += 1 / 30.0) { far.Tick(t); if (far.MonsterLife(0) < full) return t - 1; }
            return double.PositiveInfinity;
        }
        var combat = (Poe2Gems.Combat)WornStats.Call(s, "GemCombat", Slot(1))!;
        int farthest = (int)Poe2ClientReach.Reach(dash + combat.AddedReach, Poe2ClientReach.Player, (Poe2ClientReach.Body)WornStats.Call(s, "MonsterBody", 0)!, (int)WornStats.Call(s, "PlayerMeleeStep", Slot(1), combat)!);
        double near = Lands(plain), dashed = Lands(farthest), walked = Lands(farthest + walk);
        output.WriteLine(FormattableString.Invariant($"reach {plain}, dash {dash}: {near:0.000} s, {dashed:0.000} s, {walked:0.000} s"));
        Assert.Equal(near, dashed, 6);
        Assert.InRange(walked - dashed, 1 - 2 / 30.0, 1 + 2 / 30.0);          // two frames, or two cells of the way
    }

    [Theory]
    [Trait("Confirms", Hand)]
    [InlineData(1)]
    [InlineData(20)]
    public void Hand_of_Chayula_applies_its_curse_at_once_for_twice_the_time(int level)
    {
        if (!Ready) return;
        // Flammability: 6 s and a delay of 1.5 s by hand.
        var s = Palm(level, ["FlammabilityPlayer"], Still(230, 100_000_000), Still(231, 100_000_000), Still(270, 100_000_000));
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 230, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.1);
        double hit = 0, came = 0, went = 0;
        for (double t = 1.1; t < 20; t += 1 / 30.0)
        {
            s.Tick(t);
            if (hit == 0 && s.MonsterLife(0) < 100_000_000) hit = t;
            bool cursed = s.MonsterDebuffs(0, t).Count > 0;
            if (cursed && came == 0) came = t;
            if (!cursed && came > 0 && went == 0) went = t;
            Assert.Equal(cursed, s.MonsterDebuffs(1, t).Count > 0);          // each enemy struck
            Assert.Empty(s.MonsterDebuffs(2, t));
        }
        Assert.True(hit > 0);
        Assert.Equal(hit, came);
        Assert.InRange(went - came, 11.9, 12.1);
    }

    [Theory]
    [Trait("Confirms", Hand)]
    [InlineData(1, 1.30)]                       // 25 % with 20 % increased effect
    [InlineData(20, 1.3225)]                    // with 29 %
    public void Hand_of_Chayula_triggers_its_mark_with_more_effect(int level, double buildup)
    {
        if (!Ready) return;
        var s = Palm(level, [Voltaic]);
        double without = s.ElectrocuteBuildupForTest(0, 1);
        Strike(s, 1);
        Assert.Single(s.MonsterDebuffs(0, 3));
        Assert.Equal(buildup, s.ElectrocuteBuildupForTest(0, 3) / without, 3);
        Run(s, 3, 12);
        Assert.Empty(s.MonsterDebuffs(0, 12));                               // its own 8 s: only curses last longer
    }

    [Fact]
    [Trait("Confirms", Hand)]
    public void Hand_of_Chayula_marks_the_clicked_enemy_of_those_it_strikes()
    {
        if (!Ready) return;
        // The clicked one is the second in the list: the other is met first when the enemies are gone through.
        var s = Palm(20, [Voltaic], Still(231, 100_000_000), Still(230, 100_000_000));
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(1), 230, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.1);
        Run(s, 1.1, 3);
        Assert.True(s.MonsterLife(0) < 100_000_000 && s.MonsterLife(1) < 100_000_000);
        Assert.Empty(s.MonsterDebuffs(0, 3));
        Assert.Single(s.MonsterDebuffs(1, 3));
    }

    [Fact]
    [Trait("Confirms", Hand)]
    public void Hand_of_Chayulas_mark_costs_its_mana_and_waits_without_it()
    {
        if (!Ready) return;
        int Left(string[] inside, int mana, out bool marked)
        {
            var s = Palm(1, inside);
            s.Arrange("mana", 1, "off");
            int lost = 0;
            WornStats.Set(s, "_playerMana", mana);
            s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 230, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.1);
            for (double t = 1.1; t < 2.5; t += 1 / 30.0) { int had = s.PlayerMana; s.Tick(t); lost += Math.Max(0, had - s.PlayerMana); }
            Assert.True(s.MonsterLife(0) < 100_000_000);
            marked = s.MonsterDebuffs(0, 2.5).Count > 0;
            return lost;
        }
        Assert.Equal(0, Left([], 40, out _));                                // the strike itself pays when it begins
        Assert.InRange(Left([Voltaic], 40, out bool paid), 17, 18);              // 18, less what regenerates in that tick
        Assert.True(paid);
        Assert.Equal(0, Left([Voltaic], 15, out bool poor));
        Assert.False(poor);
    }
}
