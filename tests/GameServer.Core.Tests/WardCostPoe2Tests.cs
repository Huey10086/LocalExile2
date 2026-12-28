using GameServer.TestSupport;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Runic Ward as a cost: how much, that it is paid and refused, and what the damage gains from it.</summary>
[Collection(SharedState.Name)]
public class WardCostPoe2Tests : SharedState
{
    static readonly int Bow = 6;

    static (InstanceSessionPoe2 Session, double At) World(string gem, int ward, string? support = null, params (string Stat, int Value)[] more) =>
        Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(Bow), Supports = support is null ? null : [support], Stats = new Dictionary<string, int> { ["base_maximum_ward"] = ward } },
            more.ToDictionary(m => m.Stat, m => m.Value), gem);

    static int Record(InstanceSessionPoe2 s, uint key) =>
        s.PlayerSkills.First(x => x.Id == InstanceGemsPoe2.GemSkillId(0)).Stats?.FirstOrDefault(x => x.Key == key).Value ?? 0;

    static (int Ward, int Mana, bool Used) Paid(InstanceSessionPoe2 s, double t, int? ward = null)
    {
        s.Arrange("mana", t, "off");
        t = Bench.Play(s, t, t + 0.1);
        if (ward is { } w) s.SetPools(ward: w);
        int before = s.PlayerWard, mana = s.PlayerMana;
        var c = s.MonsterCell(0, t);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), c.X, c.Y), t);
        return (before - s.PlayerWard, mana - s.PlayerMana, s.LastPlayerAction?.SkillId == InstanceGemsPoe2.GemSkillId(0));
    }

    // The 1.0 client's own total_base_ward_cost (0x1427d0b80) and ward_cost (0x1427d38d0) under scripts/re/poe2/calc_emu.py.
    [Theory]
    [InlineData(100, 7, 0, 0, 150, 0, 0, 0, 160)]
    [InlineData(101, 0, 0, 0, 150, 0, 0, 0, 151)]
    [InlineData(0, 0, 5, 1010, 400, 0, 0, 0, 200)]
    [InlineData(101, 0, 0, 0, 100, 50, 0, 0, 151)]
    [InlineData(101, 0, 0, 0, 100, 50, 20, 0, 181)]
    [InlineData(101, 0, 0, 0, 100, -25, -30, 0, 54)]
    [InlineData(33, 0, 0, 0, 100, 7, -15, 13, 27)]
    [InlineData(100, 0, 0, 0, 100, 0, 0, 50, 67)]
    [InlineData(98, 0, 0, 0, 100, 0, 0, 50, 65)]
    [InlineData(10, 0, 0, 0, 100, 0, 0, -50, 20)]
    public void The_cost_is_the_clients(int @base, int added, int ofMaximum, int maximum, int multiplier, int increase, int final, int efficiency, int cost)
    {
        var m = new SkillModifiers
        {
            WardCostAdded = added, WardCostOfMaximum = ofMaximum, MaximumWard = maximum, SupportCostMultiplier = multiplier / 100.0,
            CostIncrease = increase, SupportCostFinal = 1 + final / 100.0, WardCostEfficiency = efficiency,
        };
        Assert.Equal(cost, m.WardCost(@base, 0));
        // The two efficiencies are one sum.
        (m.CostEfficiency, m.WardCostEfficiency) = (efficiency - 3, 3);
        Assert.Equal(cost, m.WardCost(@base, 0));
    }

    [Theory]
    [InlineData(1, 40, false, 0)]
    [InlineData(3, 50, false, 2)]
    [InlineData(5, 50, false, 3)]
    [InlineData(7, 30, false, 2)]
    [InlineData(101, 50, true, 101)]    // with Sanguimancy as much base life
    public void A_share_of_the_life_and_mana_cost_is_rounded_to_the_nearest(int mana, int share, bool life, int cost) =>
        Assert.Equal(cost, new SkillModifiers { WardOfCost = share, BaseLifeOfMana = life }.WardCost(0, mana));

    // intermediate_life_cost (0x1427d2200) and es_cost (0x1427d2d00) under the emulator.
    [Fact]
    public void Life_and_energy_shield_costs_take_the_cost_increases_and_the_efficiency()
    {
        var stats = new Dictionary<string, int> { [Poe2PassiveStats.Sanguimancy] = 1, ["base_life_cost_+%"] = 50 };
        Assert.Equal(200, Poe2PassiveStats.Costs(stats, new(0, 0, []) { SanguimancyLife = 100, TotalMana = 0, CostIncrease = 50 }).Life);
        stats.Remove("base_life_cost_+%");
        Assert.Equal(150, Poe2PassiveStats.Costs(stats, new(0, 0, []) { SanguimancyLife = 100, TotalMana = 0, CostIncrease = 50 }).Life);
        Assert.Equal(67, Poe2PassiveStats.Costs(stats, new(0, 0, []) { SanguimancyLife = 100, TotalMana = 0, CostEfficiency = 50 }).Life);
        Assert.Equal((75, 33), (Poe2PassiveStats.WithIncrease(50, 50, 0), Poe2PassiveStats.WithIncrease(50, 0, 50)));
    }

    // The same two calculators, and intermediate_mana_cost (0x1427d1690), with 1000 mana.
    [Theory]
    [InlineData(1000, false, 50, -50, 0, 0, 0, 2000, 0)]   // cost_+% and mana_cost_+% are one sum
    [InlineData(1000, false, 50, 20, 0, 0, 0, 1300, 0)]
    [InlineData(1000, true, 0, -50, 0, 0, 0, 0, 1000)]     // Blood Magic: not the mana cost's own increase
    [InlineData(1000, true, 50, 0, 50, 0, 0, 0, 2000)]     // cost_+% and life_cost_+% are one sum
    [InlineData(1000, true, 0, 0, 0, 50, 0, 0, 667)]
    [InlineData(1000, true, 0, 0, 0, 50, 50, 0, 500)]      // the two efficiencies are one sum
    public void The_mana_and_life_costs_factors_are_the_clients(int cost, bool blood, int all, int manaLess, int life, int efficiency, int lifeEfficiency, int mana, int lifeCost)
    {
        var stats = new Dictionary<string, int>
        {
            ["base_cost_+%"] = all, ["base_mana_cost_-%"] = manaLess, ["base_life_cost_+%"] = life,
            ["base_skill_cost_efficiency_+%"] = efficiency, ["base_life_cost_efficiency_+%"] = lifeEfficiency,
        };
        if (blood) stats[Poe2PassiveStats.BloodMagic] = 1;
        var m = SupportsPoe2.Modifiers(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "FireballPlayer"), [], stats);
        var paid = Poe2PassiveStats.Costs(stats, InstanceGemsPoe2.Supported(new Poe2Gems.Combat(0, 0, [], cost), m)!, m.SkillTypes);
        Assert.Equal((mana, lifeCost), (paid.Mana, paid.Life));
    }

    [Theory]
    [InlineData(101, 50, 50, 51)]
    [InlineData(103, 50, 51, 52)]
    [InlineData(7, 30, 4, 2)]
    [InlineData(101, 33, 67, 33)]
    public void A_share_paid_as_life_is_cut_from_the_mana_and_rounded_in_the_life(int cost, int share, int mana, int life)
    {
        var paid = Poe2PassiveStats.Costs(new Dictionary<string, int> { ["base_skill_cost_life_instead_of_mana_%"] = share }, new(0, 0, [], cost));
        Assert.Equal((mana, life), (paid.Mana, paid.Life));
    }

    [Theory]
    [InlineData("FrostflameNovaPlayer")]
    [InlineData("GrimPillarsPlayer")]
    [InlineData("FragmentsOfThePastPlayer")]
    public void A_skill_that_costs_ward_takes_it_and_is_refused_with_too_little(string gem)
    {
        if (!PresetWorldPoe2.Ready) return;
        int cost = Bench.GemOf(gem).At(20)!.Combat!.Ward;
        Assert.True(cost > 0);
        var (s, t) = World(gem, 1000);
        Assert.Equal((cost, cost), (Record(s, InstanceGemsPoe2.WardCostStat), Record(s, InstanceGemsPoe2.BaseWardCostStat)));
        Assert.Equal((cost, 0, true), Paid(s, t));
        (s, t) = World(gem, 1000);
        Assert.Equal((cost, 0, true), Paid(s, t, cost));
        (s, t) = World(gem, 1000);
        Assert.Equal((0, 0, false), Paid(s, t, cost - 1));
        (s, t) = World(gem, 1000, null, ("base_ward_cost_efficiency_+%", 50));
        int less = (int)Math.Round(cost / 1.5, MidpointRounding.AwayFromZero);
        Assert.Equal(less, Record(s, InstanceGemsPoe2.WardCostStat));
        Assert.Equal((less, 0, true), Paid(s, t));
    }

    [Fact]
    public void Runic_Infusion_asks_a_share_of_the_maximum_and_adds_a_share_of_the_cost_as_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        const string gem = "LightningArrowPlayer";
        var (plain, t) = World(gem, 1000);
        var (_, mana, _) = Paid(plain, t);
        (var s, t) = World(gem, 1000, "Runic Infusion");
        Assert.Equal(200, Record(s, InstanceGemsPoe2.WardCostStat));
        Assert.Equal((200, mana, true), Paid(s, t));
        double Hit(string? support, params (string, int)[] more) => Bench.Strike(Bench.Plain with { Weapon = Bench.BaseOf(Bow), Roll = 0.5,
            Supports = support is null ? null : [support], Stats = new Dictionary<string, int> { ["base_maximum_ward"] = 1000 } }, more.ToDictionary(m => m.Item1, m => m.Item2), gem).Hit;
        double without = Hit(null), with = Hit("Runic Infusion"), added = Hit(null, ("attack_minimum_added_physical_damage", 50), ("attack_maximum_added_physical_damage", 50));
        Assert.True(added > without + 20);
        Assert.Equal(added, with);
        // "Skills Gain {0}% of damage as Extra Lightning damage per 50 Runic Ward Cost": 200 is four times.
        double per = Hit("Runic Infusion", ("non_skill_base_all_damage_%_to_gain_as_lightning_per_50_ward_cost", 5)), extra = Hit("Runic Infusion", ("non_skill_base_all_damage_%_to_gain_as_lightning", 20));
        Assert.True(per > with * 1.1);
        Assert.Equal(extra, per);
        Assert.Equal(without, Hit(null, ("non_skill_base_all_damage_%_to_gain_as_lightning_per_50_ward_cost", 5)));   // no ward cost
        SupportProof.Of("Runic Infusion", "base_ward_cost_+_%_of_maximum_ward", "added_physical_damage_%_ward_cost");
    }

    // "added Physical / Cold Damage equal to 15% of Ward Cost": with 1000 ward the cost is 200, and 30 of each come to the attack.
    [Fact]
    public void Olroths_Hubris_asks_a_fifth_of_the_maximum_and_adds_physical_and_cold_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        const string gem = "LightningArrowPlayer", support = "Olroth's Hubris";
        var (plain, t) = World(gem, 1000);
        var (_, mana, _) = Paid(plain, t);
        (var s, t) = World(gem, 1000, support);
        Assert.Equal((200, mana, true), Paid(s, t));
        double Hit(string? with, params (string, int)[] more) => Bench.Strike(Bench.Plain with { Weapon = Bench.BaseOf(Bow), Roll = 0.5,
            Supports = with is null ? null : [with], Stats = new Dictionary<string, int> { ["base_maximum_ward"] = 1000 } }, more.ToDictionary(m => m.Item1, m => m.Item2), gem).Hit;
        (string, int)[] physical = [("attack_minimum_added_physical_damage", 30), ("attack_maximum_added_physical_damage", 30)],
            cold = [("attack_minimum_added_cold_damage", 30), ("attack_maximum_added_cold_damage", 30)];
        double with = Hit(support), both = Hit(null, [.. physical, .. cold]);
        Assert.True(both > Hit(null, physical) + 10 && both > Hit(null, cold) + 10);
        Assert.Equal(both, with);
        SupportProof.Of(support, "base_ward_cost_+_%_of_maximum_ward", "added_physical_damage_%_ward_cost", "added_cold_damage_%_ward_cost");
    }

    [Theory]
    [InlineData("Runic Extraction", 20)]
    [InlineData("Scouring Flame", 25)]
    public void A_share_of_the_mana_cost_is_asked_in_ward_besides(string support, int share)
    {
        if (!PresetWorldPoe2.Ready) return;
        var (s, t) = World("IceNovaPlayer", 1000);
        var (none, mana, used) = Paid(s, t);
        Assert.Equal((0, true), (none, used));
        (s, t) = World("IceNovaPlayer", 1000, support);
        Assert.Equal(((int)Math.Round(mana * share / 100.0, MidpointRounding.AwayFromZero), mana, true), Paid(s, t));
        SupportProof.Of(support, "base_skill_ward_cost_as_%_of_life_and_mana_cost");
    }

    // ---- Overflow, Guard and the flasks ------------------------------------------------------------------------------------

    static InstanceSessionPoe2 Bare(params (string Stat, int Value)[] stats)
    {
        var s = Bench.World(Bench.Plain, new Dictionary<string, int> { ["base_maximum_ward"] = 1000 });
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        return s;
    }

    [Fact]
    public void Recovery_overflows_to_one_and_a_half_times_the_maximum_with_the_stat_only()
    {
        if (!PresetWorldPoe2.Ready) return;
        int After(int overflow, double seconds)
        {
            var s = Bare(("ward_regeneration_rate_+%", 900), ("ward_can_overcap", overflow));
            s.SetPools(ward: 900);
            Bench.Play(s, 0.1, 0.1 + seconds);
            return s.PlayerWard;
        }
        Assert.Equal((1000, 1500), (After(0, 3), After(1, 3)));
        Assert.InRange(After(1, 1), 1350, 1450);   // half the maximum a second, on past it
    }

    [Fact]
    public void Guard_comes_every_four_seconds_for_two()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = Bare(("gain_guard_%_of_max_ward_for_2s_every_4s", 25));
        s.Tick(1);
        List<double> began = [];
        for (int k = 1; k <= 13 * 30; k++)
        {
            double t = 1 + k / 30.0;
            int before = s.PlayerGuard(t - 1 / 30.0);
            s.Tick(t);
            if (before == 0 && s.PlayerGuard(t) > 0) { began.Add(t); Assert.Equal(250, s.PlayerGuard(t)); }
        }
        Assert.Equal(3, began.Count);
        Assert.Equal([4, 4], began.Zip(began.Skip(1), (a, b) => Math.Round(b - a, 1)));
        Assert.Equal((250, 0), (s.PlayerGuard(began[^1] + 1.9), s.PlayerGuard(began[^1] + 2.1)));
    }

    static readonly byte[][] Drink = [Convert.FromHexString("008C0000000000"), Convert.FromHexString("008C0000000001")];

    static InstanceSessionPoe2 WithFlask(string unique, byte x)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.ByName(unique)!;
        var mods = u.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(v => v.Max)])).ToList();
        var body = ItemWorldPoe2.Types.Values.Where(t => t.Armour is { Ward: > 0 } && t.ClassName == "Body Armour" && Item.CanSerialize(t.Components)).MaxBy(t => t.Armour!.Ward)!;
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(body) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }, ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], mods, unique: true, word: u.Word ?? 0) with { InventoryId = 12, X = x }]);
        s.BonusPlayerStats["ward_regeneration_rate_+%"] = -100_000;
        s.Tick(0.5);
        return s;
    }

    [Fact]
    public void Olroths_Resolve_fills_the_ward_and_turns_half_of_it_into_guard_at_its_end()
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready) return;
        var s = WithFlask("Olroth's Resolve", 0);
        s.SetPools(life: s.Sheet.MaximumLife / 2, ward: 10);
        s.Handle(Drink[0], 1);
        double t = 1;
        int most = 10, life = s.PlayerLife;
        for (; t < 30 && s.PlayerGuard(t) == 0; t += 1 / 30.0) { most = Math.Max(most, s.PlayerWard); s.Tick(t); }
        Assert.True(most > 50);
        Assert.InRange(s.PlayerWard, most * 0.5 - 15, most * 0.5 + 15);   // the last tick's own recovery is not in `most`
        int lost = s.PlayerGuard(t) / 2;                                   // 200 % of the ward lost
        Assert.InRange(lost, s.PlayerWard - 1, s.PlayerWard);
        Assert.InRange(s.PlayerLife - life, 0, 100);                       // nothing of the flask's goes to life
        Assert.True(s.PlayerGuard(t + 9.8) > 0 && s.PlayerGuard(t + 10.1) == 0);
    }

    [Fact]
    public void Uhtreds_Chalice_takes_a_twentieth_of_life_a_second_while_there_is_no_ward()
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready) return;
        int Lost(int ward)
        {
            var s = WithFlask("Uhtred's Chalice", 1);
            s.SetPools(mana: 1, ward: ward);
            s.Handle(Drink[1], 1);
            Bench.Play(s, 1, 1.1);
            int before = s.PlayerLife;
            Bench.Play(s, 1.1, 2.1);
            return before - s.PlayerLife;
        }
        var plain = WithFlask("Uhtred's Chalice", 1);
        Assert.InRange(Lost(0), plain.Sheet.MaximumLife / 20.0 - 2, plain.Sheet.MaximumLife / 20.0 + 2);
        Assert.Equal(0, Lost(1));
    }

    // As much as the same amount of added physical damage, for a tenth of the maximum; without enough of it the plain attack.
    [Theory]
    [InlineData(null)]
    [InlineData("LightningArrowPlayer")]
    public void Attacks_spend_ward_for_added_physical_damage(string? gem)
    {
        if (!PresetWorldPoe2.Ready) return;
        (double Hit, int Spent) Attack(int ward, params (string, int)[] stats)
        {
            int before = 0;
            var use = Bench.Strike(Bench.Plain with { Weapon = Bench.BaseOf(Bow), Stats = new Dictionary<string, int> { ["base_maximum_ward"] = 1000, ["ward_regeneration_rate_+%"] = -100 },
                Before = (s, t) => { s.Arrange("mana", t, "off"); s.SetPools(ward: ward); before = s.PlayerWard; return t; } }, stats.ToDictionary(x => x.Item1, x => x.Item2), gem);
            return (use.Hit, before - use.Session.PlayerWard);
        }
        const string spends = "attack_spend_x%_maximum_ward_for_added_physical_damage";
        var plain = Attack(500);
        var added = Attack(500, ("attack_minimum_added_physical_damage", 100), ("attack_maximum_added_physical_damage", 100));
        Assert.True(added.Hit > plain.Hit * 1.5);
        Assert.Equal((added.Hit, 100), Attack(500, (spends, 10)));
        Assert.Equal((added.Hit, 100), Attack(100, (spends, 10)));
        Assert.Equal((plain.Hit, 0), Attack(99, (spends, 10)));
    }

    // Low is 35 % of the maximum or less (KeywordPopups LowWard).
    [Theory]
    [InlineData("CometPlayer", 350, Poe2DamageType.Cold, 12)]
    [InlineData("CometPlayer", 351, Poe2DamageType.Cold, 0)]
    [InlineData("CometPlayer", 350, Poe2DamageType.Chaos, 0)]
    [InlineData("LightningArrowPlayer", 350, Poe2DamageType.Lightning, 0)]   // an attack
    public void Spells_penetrate_on_low_ward(string gem, int ward, Poe2DamageType type, int more)
    {
        if (!PresetWorldPoe2.Ready) return;
        int Penetration(params (string, int)[] stats)
        {
            var all = stats.ToDictionary(x => x.Item1, x => x.Item2);
            (all["base_maximum_ward"], all["ward_regeneration_rate_+%"]) = (1000, -100);
            var s = Bench.World(Bench.Plain with { Weapon = Bench.BaseOf(Bow) }, all, gem);
            s.SetPools(ward: ward);
            return s.PlayerPenetration(type, 3, InstanceGemsPoe2.GemSkillId(0));
        }
        Assert.Equal(more, Penetration(("spells_penetrates_elemental_resist_%_while_on_low_ward", 12)) - Penetration());
    }
}
