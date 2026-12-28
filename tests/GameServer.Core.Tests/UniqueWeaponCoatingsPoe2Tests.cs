using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;
using West = GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Unique weapons' lines about coatings, Wind Blades, Blood Loss, Overgrown plants and spreading ignites (InstanceSessionPoe2.Coatings.cs,
/// InstanceSessionPoe2.SupportAilments.cs).</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponCoatingsPoe2Tests : SharedState
{
    const string Blood = "coated_in_blood", Sand = "coated_in_sand";
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static uint Slot(int k) => InstanceGemsPoe2.GemSkillId(k);

    sealed class Fixed(double at = 0.5) : SteadyRandom(1)
    {
        public override double NextDouble() => at;
        public override int Next(int minimum, int maximum) => minimum + (int)((maximum - minimum) * at);
        public override int Next(int maximum) => (int)(maximum * at);
    }

    // The unique's base with these stats, the gems in the slots.
    static InstanceSessionPoe2 With(string unique, string[] gems, CharacterClass @class, IReadOnlyList<Poe2Monster> monsters, int level, params (string Stat, int Value)[] local)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        var s = ItemWorldPoe2.World([Low.Worn(type, local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], @class, monsters,
            [.. gems.Select((g, k) => new SavedGem(Bench.GemOf(g).Hash, level, k))]);
        s.Arrange("mana", 0.01, "on");
        s.CombatRandom = new Fixed();
        s.Tick(0.5);
        return s;
    }

    static void Give(InstanceSessionPoe2 s, string buff, double at)
    {
        foreach (var _ in s.ApplyBuff(s.PlayerId, buff, double.PositiveInfinity, at)) { }
    }

    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.02) s.Tick(t); }

    // ---- The coatings ----

    [Theory]
    [InlineData(Blood)]
    [InlineData(Sand)]
    public void A_coating_is_consumed_by_a_skill_that_a_stance_changes_and_by_no_other(string buff)
    {
        if (Off) return;
        var s = With("Hiltless", ["PerforatePlayer", "EarthrendPlayer"], CharacterClass.Duelist, [West.Still(206, 200)], 1);
        West.Use(s, 1, 3.5, 6);
        Assert.Equal((false, false), s.UsedInStances);
        Give(s, buff, 3.5);
        West.Use(s, 3.6, 6, 6, slot: 1);
        Assert.True(s.HasBuff(s.PlayerId, buff, 6));
        Assert.Equal((false, false), s.UsedInStances);
        West.Use(s, 6.1, 8.5, 6);
        Assert.False(s.HasBuff(s.PlayerId, buff, 8.5));
        Assert.Equal((buff == Blood, buff == Sand), s.UsedInStances);
        Assert.False(s.UsedFromReadied);
        West.Use(s, 8.6, 11, 6);
        Assert.Equal((false, false), s.UsedInStances);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Always_blood_soaked_needs_no_buff_and_is_not_used_up(int value, bool soaked)
    {
        if (Off) return;
        var s = With("Hiltless", ["PerforatePlayer"], CharacterClass.Duelist, [West.Still(206, 200)], 1, ("always_coated_in_blood", value));
        West.Use(s, 1, 3.5, 6);
        Assert.Equal((soaked, false), s.UsedInStances);
        West.Use(s, 3.6, 6, 6);
        Assert.Equal((soaked, false), s.UsedInStances);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Elysium_gives_sand_after_a_skill_from_ready_stance(int value)
    {
        if (Off) return;
        var s = With("Elysium", ["ChannelledBloodiedBladePlayer", "EarthrendPlayer", "PerforatePlayer"], CharacterClass.Duelist, [West.Still(206, 200)], 1,
            ("gain_coated_in_sand_after_readied_skill_use", value));
        West.Use(s, 1, 3.5, 6, slot: 1);
        Assert.False(s.HasBuff(s.PlayerId, Sand, 3.5));          // not from the stance
        West.Use(s, 4, 8, 6, hold: 9);
        Assert.NotNull(s.StanceBuff(8));
        Assert.False(s.HasBuff(s.PlayerId, Sand, 8));            // entering it is no use from it
        West.Use(s, 8, 10.5, 6, slot: 1);
        Assert.True(s.UsedFromReadied);
        Assert.Equal(value != 0, s.HasBuff(s.PlayerId, Sand, 10.5));
        West.Use(s, 10.6, 13, 6, slot: 2);
        Assert.Equal((false, value != 0), s.UsedInStances);
        Assert.False(s.HasBuff(s.PlayerId, Sand, 13));
    }

    // ---- Wind Blades ----

    static void Cut(InstanceSessionPoe2 s, int i, int blades, double at) => WornStats.Call(s, "InflictWindBlades", i, 1000.0, Slot(0), s.GemModifiers(Slot(0)), at, blades);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Edge_of_Confluence_inflicts_one_more_on_a_unique_enemy(int value)
    {
        if (Off) return;
        var s = With("Edge of Confluence", ["PerforatePlayer"], CharacterClass.Duelist, [West.Still(206, 200, rarity: MonsterRarity.Unique), West.Still(206, 205, rarity: MonsterRarity.Rare)], 1,
            ("wind_blade_skills_apply_x_additional_wind_blades_to_unique_enemies", value));
        Cut(s, 0, 2, 1);
        Cut(s, 1, 2, 1);
        Assert.Equal((2 + value, 2), (s.MonsterWindBlades(0).Count, s.MonsterWindBlades(1).Count));
        Cut(s, 0, 0, 1.1);                                       // a hit that inflicts none inflicts none more
        Assert.Equal(2 + value, s.MonsterWindBlades(0).Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void Edge_of_Confluence_gives_sand_after_so_many_wind_blades(int each)
    {
        if (Off) return;
        var s = With("Edge of Confluence", ["PerforatePlayer"], CharacterClass.Duelist, [West.Still(206, 200), West.Still(206, 205)], 1, ("gain_sand_ingrained_after_applying_x_wind_blades", each));
        for (int round = 0; round < 2; round++)                  // it counts anew
        {
            for (int k = 0; k < 49; k++) Cut(s, k % 2, 1, 1 + round + k * 0.01);
            Assert.False(s.HasBuff(s.PlayerId, Sand, 1.5 + round));
            Cut(s, 0, 1, 1.5 + round);
            Assert.Equal(each > 0, s.HasBuff(s.PlayerId, Sand, 1.5 + round));
            foreach (var _ in s.RemoveBuff(s.PlayerId, Sand)) { }
        }
    }

    // ---- Hiltless ----

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void Hiltless_takes_a_share_of_the_life_at_each_attack_and_loses_that_blood(int percent)
    {
        if (Off) return;
        var s = With("Hiltless", ["EarthrendPlayer", "SeismicCryPlayer"], CharacterClass.Duelist, [West.Still(206, 200)], 1,
            ("unique_take_damage_equal_to_%_of_maximum_life_inflicting_blood_loss_when_you_use_an_attack", percent));
        int most = (int)WornStats.Get(s, "_maximumLife")!, share = most * percent / 100;
        int Life() => (int)WornStats.Get(s, "_playerLife")!;
        s.SetPools(life: most, shield: 0);
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 6, 0), 1);
        Assert.Equal((most, 0.0), (Life(), s.PlayerBloodLost));  // a warcry is no attack
        s.Handle(West.Release, 1.01);
        Play(s, 1.02, 4);
        s.SetPools(life: most, shield: 0);
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 6, 0), 4);
        Assert.Equal(share, most - Life());
        Assert.Equal(share, s.PlayerBloodLost);
        s.SetPools(life: most);                                  // "never more Blood Loss than the amount of Life it's missing"
        Assert.Equal(0, s.PlayerBloodLost);
        s.SetPools(life: 1);
        Assert.Equal(0, s.PlayerBloodLost);
    }

    [Fact]
    public void Bleeding_is_blood_loss_and_an_ignite_is_not()
    {
        if (Off) return;
        double Of(string kind, string buff)
        {
            var s = With("Hiltless", ["EarthrendPlayer"], CharacterClass.Duelist, [West.Still(400, 400)], 1);
            s.SetPools(life: (int)WornStats.Get(s, "_maximumLife")! / 2, shield: 0);
            WornStats.Call(s, "AddPlayerDot", kind, 10.0, 2.0, false, buff, 1.0);
            Play(s, 1.02, 3.5);
            return s.PlayerBloodLost;
        }
        Assert.InRange(Of("bleeding", "bleeding"), 1, 20.5);
        Assert.Equal(0, Of("ignite", "ignited"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hiltless_adds_damage_for_each_ten_blood_loss_to_attacks_that_consume_blood(int level)
    {
        if (Off) return;
        const string Least = "skills_that_consume_coatings_minimum_added_physical_damage_per_10_blood_loss_you_have", Most = "skills_that_consume_coatings_maximum_added_physical_damage_per_10_blood_loss_you_have";
        double Of(string gem, double blood, params (string, int)[] stats)
        {
            var s = With("Hiltless", [gem], CharacterClass.Duelist, [West.Still(206, 200)], level, stats);
            s.SetPools(life: 1);
            WornStats.Set(s, "_playerBloodLoss", blood);
            s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 206, 200), 1);
            s.Handle(West.Release, 1.01);
            Play(s, 1.02, 1.9);
            Assert.True(West.Lost(s, 0) > 0);
            return West.Lost(s, 0);
        }
        (string, int)[] item = [("always_coated_in_blood", 1), (Least, 30), (Most, 60)];
        double plain = Of("PerforatePlayer", 0, item);
        Assert.Equal(plain, Of("PerforatePlayer", 9, item));     // whole tens
        // 39 Blood Loss: three tens, as much as 90 to 180 added physical damage.
        double added = Of("PerforatePlayer", 39, item);
        Assert.True(added > plain);
        Assert.Equal(Of("PerforatePlayer", 0, ("attack_minimum_added_physical_damage", 90), ("attack_maximum_added_physical_damage", 180)), added);
        Assert.Equal(plain, Of("PerforatePlayer", 39, (Least, 30), (Most, 60)));         // without the coating
        Assert.Equal(Of("EarthrendPlayer", 0, item), Of("EarthrendPlayer", 39, item));   // a skill that consumes none
    }

    // ---- The Flame of Hope ----

    // One ignited at second 1 by an attack of the bow, one a metre beside it, one five metres off; the times after which these burn.
    static (double? Near, double? Far) Spreads(params (string, int)[] stats)
    {
        var s = With("The Flame of Hope", ["LightningArrowPlayer"], CharacterClass.Ranger, [West.Still(215, 200), West.Still(215, 209), West.Still(215, 250)], 1, stats);
        WornStats.Set(s, "_random", new Fixed(0));
        WornStats.Call(s, "ApplyHitAilments", Slot(0), (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
            s.GemModifiers(Slot(0)), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, West.Life) }, 1.0, true);
        bool Burns(int i) => s.BuffsOn(s.MonsterId(i)).Contains("ignited");
        Assert.True(Burns(0));
        double? near = null, far = null;
        for (double t = 1.01; t < 2.5; t += 0.01)
        {
            s.Tick(t);
            if (near is null && Burns(1)) near = t - 1;
            if (far is null && Burns(2)) far = t - 1;
        }
        return (near, far);
    }

    [Fact]
    public void The_Flame_of_Hopes_ignites_spread_within_two_metres_and_sooner_when_they_burn_faster()
    {
        if (Off) return;
        const string Radius = "local_ignite_proliferation_radius", Sooner = "ignite_faster_burn_%_applies_to_ignite_proliferation_delay_ms", Faster = "faster_burn_%";
        Assert.Equal((null, null), Spreads());
        var spread = Spreads((Radius, 20));
        Assert.InRange(spread.Near!.Value, 0.49, 0.54);
        Assert.Null(spread.Far);
        Assert.InRange(Spreads((Radius, 20), (Faster, 100)).Near!.Value, 0.49, 0.54);
        Assert.InRange(Spreads((Radius, 20), (Faster, 100), (Sooner, 1)).Near!.Value, 0.24, 0.29);
        Assert.InRange(Spreads((Radius, 20), (Faster, 50), (Sooner, 1)).Near!.Value, 0.32, 0.37);
    }

    // ---- Lifesprig ----

    const string Overgrows = "overgrow_next_plant_skill_after_spending_200_mana";

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lifesprigs_next_plant_after_200_mana_is_overgrown(int level)
    {
        if (Off) return;
        (double Lost, int Left) Of(int value, int spent)
        {
            var s = With("Lifesprig", ["ThrashingVinesPlayer"], CharacterClass.Witch, [West.Still(206, 200)], level, (Overgrows, value));
            WornStats.Set(s, "_random", new Fixed(0.01));                     // the vines grow beside the monster
            WornStats.Call(s, "SpentMana", spent, 0.9);
            s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 206, 200), 1);
            int before = s.MonsterLife(0), first = 0;
            bool held = true;
            for (double t = 1.02; t < 6 && first == 0; t += 0.02)
            {
                if (held && t > 1.6) { held = false; s.Handle(West.Release, t); }
                s.Tick(t);
                first = before - s.MonsterLife(0);
            }
            Assert.True(first > 0);
            return (first, (int)WornStats.Get(s, "_manaForPlants")!);
        }
        double plain = Of(0, 200).Lost;
        Assert.Equal(plain, Of(1, 199).Lost);
        var grown = Of(1, 200);
        Assert.InRange(grown.Lost, 1.5 * plain - 1.5, 1.5 * plain + 1.5);
        Assert.True(grown.Left < 200);                           // it counts anew
    }

    [Fact]
    public void An_overgrown_pustule_takes_the_poison_its_text_adds()
    {
        if (Off) return;
        double Of(int spent)
        {
            var s = With("The Flame of Hope", ["ToxicGrowthPlayer"], CharacterClass.Ranger, [West.Still(400, 400)], 1, (Overgrows, 1));
            WornStats.Call(s, "SpentMana", spent, 0.9);
            West.Use(s, 1, 3, 30);
            return s.Pustules.Max(p => p.Stored);
        }
        Assert.Equal(0, Of(199));
        Assert.True(Of(200) > 0);
    }
}
