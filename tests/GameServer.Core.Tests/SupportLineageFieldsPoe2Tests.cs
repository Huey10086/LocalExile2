using System.Collections;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Paquate's Pact, Vruun's Aftermath (InstanceSessionPoe2.LineageCries.cs), Tawhoa's Tending and Cirel's Cultivation (.LineageTotems.cs).
public class SupportLineageFieldsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{

    static void ShoutsAt(InstanceSessionPoe2 s, double at)
    {
        s.Tick(at - 0.001);
        s.GainCharges(ChargeTypePoe2.Endurance, 1, at);
        Assert.NotEmpty(s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), at));
        s.Handle(Release, at + 0.02);
        s.Tick(at + 0.03);
    }

    [Theory]
    [InlineData(1, MonsterRarity.Normal)]
    [InlineData(20, MonsterRarity.Normal)]
    [InlineData(20, MonsterRarity.Rare)]
    [InlineData(20, MonsterRarity.Unique)]
    public void Paquates_Pact_costs_life_and_its_blood_grows_with_it(int level, MonsterRarity rarity)
    {
        if (!HitSupports) return;
        const string Support = "Paquate's Pact";
        (int[] Paid, double[] Blood, int[] Told, int Life) Fight(string? with)
        {
            var s = Equipped($"Infernal Cry:{level}", with, [], Still(205, 200, Many, rarity));
            s.Arrange("mana", 0.6, "off");
            s.BonusPlayerStats["life_regeneration_rate_+%"] = -1000;
            List<int> paid = [], told = [];
            List<double> blood = [];
            int most = Maximum(s, "_maximumLife");
            // Four within the four seconds that are Recently, one when those are over.
            foreach (double at in new[] { 1, 1.9, 2.8, 3.7, 9.0 })
            {
                s.Tick(at - 0.01);
                s.SetPools(life: most, mana: Maximum(s, "_maximumMana"));
                told.Add(LifeCostTold(s, First));
                double before = s.MonsterCorruptedBlood(0);
                ShoutsAt(s, at);
                paid.Add(most - s.PlayerLife);
                blood.Add(s.MonsterCorruptedBlood(0) - before);
            }
            return ([.. paid], [.. blood], [.. told], most);
        }
        var (plain, with) = (Fight(null), Fight(Support));
        output.WriteLine($"{level} {rarity}: {string.Join(",", with.Paid)} of {with.Life}, blood {string.Join(",", with.Blood)}");
        Assert.All(plain.Paid, p => Assert.Equal(0, p));
        Assert.All(plain.Blood, b => Assert.Equal(0, b));
        int[] cost = [.. new[] { 0, 10, 20, 30, 0 }.Select(p => (int)(with.Life * (p / 100f)))];
        Assert.Equal(cost, with.Paid);
        Assert.Equal(cost, with.Told);
        var pact = PresetWorldPoe2.Gems.Triggered("TriggeredCorruptingCryThreePlayer")!;
        var stats = pact.At(level)!.Combat!.Sets![0].Stats;
        double each = stats["skill_corrupted_blood_amount_to_apply"] * Poe2SkillKinds.Power(rarity) * (rarity == MonsterRarity.Unique ? 0.5 : 1);
        int permyriad = stats["support_corrupting_cry_apply_corrupted_blood_+%_final_permyriad_per_10_upfront_life_cost_of_triggering_skill"];
        for (int k = 0; k < cost.Length; k++) Assert.Equal(each * (1 + permyriad * (cost[k] / 10) / 10_000.0), with.Blood[k], tolerance: 1e-6);
        SupportProof.Of(Support, "warcry_triggers_paquates_pact", InstanceSessionPoe2.PactCostStat);
    }

    // What the client was last told a skill costs in life.
    static int LifeCostTold(InstanceSessionPoe2 s, uint skill) => ((PlayerObjectPoe2)Hidden(s, "_player")!).Skills!.First(k => k.Id == skill).Stats?
        .Where(k => k.Key == InstanceGemsPoe2.LifeCostStat).Sum(k => k.Value) ?? 0;

    [Theory]
    [InlineData(4, 0, 0, 0)]
    [InlineData(5, 0, 0, 3)]
    [InlineData(0, 5, 0, 3)]
    [InlineData(1, 2, 2, 3)]
    [InlineData(3, 4, 3, 6)]
    public void Vruuns_Aftermath_breaks_the_ice_and_empowers_for_every_five(int crystals, int pieces, int fragments, int more)
    {
        if (!HitSupports) return;
        const string Support = "Vruun's Aftermath";
        (int Empowered, int Lost, int Standing, int Lying) Fight(string? with)
        {
            var s = Equipped("Infernal Cry", with, ["Frozen Locus", "Escape Shot"], Still(205, 200, Many));
            s.Arrange("wear", 0.5, BestFor(GemNamed("Frozen Locus"))!);
            var second = InstanceGemsPoe2.GemSkillId(1);
            s.Handle(PresetWorldPoe2.UseOn(second, s.MonsterId(0), 205, 200), 1);
            s.Handle(Release, 1.02);
            To(s, 1.03, 3);
            var standing = (IList)Hidden(s, "_standing")!;
            object first = Assert.Single(standing.Cast<object>());
            var type = first.GetType();
            object Another((int, int) cell) => Activator.CreateInstance(type, AnyMember, null, [Of(first, "Use"), cell, 100.0, false, 1000.0], null)!;
            standing.Clear();
            for (int k = 0; k < crystals; k++) standing.Add(Another((203 + k, 200)));
            standing.Add(Another((300, 200)));      // out of the cry's reach
            object Ready(string effect) => WornStats.Call(s, "Ready", second, PresetWorldPoe2.Gems.Triggered(effect), (205, 200), 3.0, 1.0, 0, new[] { (Poe2DamageType.Cold, 100) })!;
            if (pieces > 0) WornStats.Call(s, "ScatterFragments", Ready("TriggeredSupportFrozenSpiteIceFragmentPlayer"), (205, 200), pieces, 3.0, null);
            if (fragments > 0) WornStats.Call(s, "ScatterFragments", Of(Ready("EscapeShotIceFragmentPlayer"), "Use"), fragments, (205, 200), 3.0);
            int before = s.MonsterLife(0);
            Assert.NotEmpty(s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 3.01));
            s.Tick(3.02);
            return (s.EmpoweredAttacks, before - s.MonsterLife(0), s.StandingObjects.Count, s.FragmentsWaiting.Count + s.WaitingFragments);
        }
        var (plain, with) = (Fight(null), Fight(Support));
        output.WriteLine($"{plain} -> {with}");
        Assert.Equal((0, crystals + 1, pieces + fragments), (plain.Lost, plain.Standing, plain.Lying));
        Assert.Equal((plain.Empowered + more, 1, 0), (with.Empowered, with.Standing, with.Lying));
        Assert.True(with.Lost > 0);
        SupportProof.Of(Support, "support_warcries_explode_ice_crystals", "support_warcries_detonate_your_ice_fragments",
            "support_warcries_empower_x_additional_per_5_total_ice_crystals_or_fragments_destroyed");
    }

    static object TotemOf(InstanceSessionPoe2 s) => ((IList)Hidden(s, "_minions")!)[0]!;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Tawhoas_Tending_makes_a_dying_totem_explode(int level)
    {
        if (!HitSupports) return;
        const string Support = "Tawhoa's Tending";
        (int Life, int Near) Dies(string? with, bool time)
        {
            var (s, at) = Font(with, level);
            int life = (int)Of(TotemOf(s), "MaximumLife");
            int before = s.MonsterLife(0);
            Set(TotemOf(s), "Hit", null!);                        // no slam of its own in this tick
            if (time) Set(TotemOf(s), "Expires", at); else Set(TotemOf(s), "Life", 0);
            s.Tick(at + 0.001);
            Assert.Empty(s.MinionIds);
            return (life, before - s.MonsterLife(0));
        }
        foreach (bool time in new[] { false, true })
        {
            var (plain, with) = (Dies(null, time), Dies(Support, time));
            output.WriteLine($"{level} {time}: {plain} -> {with}");
            Assert.Equal(0, plain.Near);
            Assert.Equal(1.25, with.Life / (double)plain.Life, 2);
            Assert.Equal(with.Life * 0.2, with.Near, 0.6);
        }
        SupportProof.Of(Support, "support_totem_life_+%_final", "support_hardy_totems_trigger_splinter_explosion_on_death_chance_%");
    }

    // The supported totem with so many others beside it, which reach nobody themselves.
    static (InstanceSessionPoe2 S, object Totem, double At) Grove(string? with, int others, int level = 20)
    {
        var (s, at) = Font(with, level);
        var totems = (IList)Hidden(s, "_minions")!;
        object own = totems[0]!;
        for (int k = 0; k < others; k++)
        {
            object other = typeof(object).GetMethod("MemberwiseClone", AnyMember)!.Invoke(own, null)!;
            Set(other, "Id", 900_000u + (uint)k);
            Set(other, "TotemRadius", 0.001);
            Set(other, "PlacedRadius", 0.0);
            totems.Add(other);
        }
        return (s, own, at);
    }

    [Theory]
    [InlineData(1, 1, 20)]
    [InlineData(3, 3, 20)]
    [InlineData(5, 5, 1)]
    [InlineData(5, 5, 20)]
    [InlineData(6, 5, 20)]
    public void Cirels_Cultivation_grows_with_the_totems_around(int others, int counted, int level)
    {
        if (!HitSupports) return;
        const string Support = "Cirel's Cultivation";
        (int Lost, double Reach, int Healed, int Life, int Hits) Fight(string? with, int near)
        {
            var (s, totem, at) = Grove(with, near, level);
            int most = (int)Of(totem, "MaximumLife"), before = s.MonsterLife(0);
            Set(totem, "Life", 1);
            int hits = 0;
            for (double t = at; t < at + 5; t += Frame)
            {
                int had = s.MonsterLife(0);
                s.Tick(t);
                if (s.MonsterLife(0) < had) hits++;
            }
            return (before - s.MonsterLife(0), (double)WornStats.Call(s, "TotemReach", totem, at + 5)! - InstanceSessionPoe2.AreaSlack, (int)Of(totem, "Life") - 1, most, hits);
        }
        var (plain, alone, with) = (Fight(null, others), Fight(Support, 0), Fight(Support, others));
        output.WriteLine($"{others} at {level}: {plain} {alone} -> {with}");
        Assert.True(plain.Lost > 0);
        Assert.Equal((plain.Lost, plain.Reach, 0), (alone.Lost, alone.Reach, alone.Healed));
        // Each hit is a whole number: the text's amount to less than one point a hit.
        Assert.Equal(plain.Hits, with.Hits);
        double more = 1 + counted * 0.1;
        Assert.InRange(with.Lost, plain.Lost * more - plain.Hits, (plain.Lost + plain.Hits) * more);
        // The area's increase as a radius: cut to a hundredth, then to a whole unit.
        int radius = (int)Math.Round(plain.Reach / InstanceSessionPoe2.AreaCells(1));
        Assert.Equal(InstanceSessionPoe2.AreaCells(SkillModifiers.Radius(radius, (int)(MathF.Sqrt(1 + counted * 0.05f) * 100f) / 100.0)), with.Reach, 6);
        Assert.InRange(with.Healed, with.Life * counted * 0.05 * 0.98 - 1, with.Life * counted * 0.05 * 1.01 + 1);
        SupportProof.Of(Support, [.. GemNamed(Support).SupportData!.At(1)!.Stats.Keys]);
    }

    [Fact]
    public void Cirels_Cultivation_allows_one_totem()
    {
        if (!HitSupports) return;
        var (s, at) = Font("Cirel's Cultivation");
        s.Handle(PresetWorldPoe2.UseAt(First, 5, 5), at + 1);
        s.Handle(Release, at + 1.02);
        To(s, at + 1.03, at + 2.5);
        Assert.Single(s.MinionIds);
    }

    [Fact]
    public void The_lineage_supports_of_cries_and_totems_go_with_their_skills()
    {
        if (!HitSupports) return;
        foreach (string s in new[] { "Paquate's Pact", "Vruun's Aftermath" }) Assert.Equal((true, false), (Supports("Infernal Cry", s), Supports("Boneshatter", s)));
        foreach (string s in new[] { "Tawhoa's Tending", "Cirel's Cultivation" }) Assert.Equal((true, false), (Supports("Shockwave Totem", s), Supports("Boneshatter", s)));
    }
}

/// <summary>Sets a switch of the server (FragmentsShown), so it runs alone.</summary>
[Collection(SharedState.Name)]
public class FragmentPlacesPoe2Tests : SkillSurveyKitPoe2
{
    // The client fires a skill's fragments itself, where its own random numbers say: it is told of them once, and the server's lie there.
    [Theory]
    [InlineData("TriggeredSupportFrozenSpiteIceFragmentPlayer", false, 3)]
    [InlineData("TriggeredHaemocrystalsPlayer", false, 4)]
    [InlineData("EscapeShotIceFragmentPlayer", true, 6)]
    public void Fragments_are_shown_and_lie_where_the_client_draws_them(string effect, bool attack, int count)
    {
        (List<byte[]> Shown, List<(int X, int Y)> Cells, int Lost) Fire(bool shown)
        {
            var was = InstanceSessionPoe2.FragmentsShown;
            InstanceSessionPoe2.FragmentsShown = shown;
            try
            {
                var s = Equipped("Infernal Cry", null, ["Frozen Locus", "Escape Shot"], Still(205, 200, Many));
                s.Arrange("wear", 0.5, BestFor(GemNamed("Escape Shot"))!);
                object ready = WornStats.Call(s, "Ready", InstanceGemsPoe2.GemSkillId(2), PresetWorldPoe2.Gems.Triggered(effect), (205, 200), 3.0, 1.0, 0, new[] { (Poe2DamageType.Cold, 100) })!;
                if (attack) WornStats.Call(s, "ScatterFragments", Of(ready, "Use"), count, (205, 200), 3.0);
                else WornStats.Call(s, "ScatterFragments", ready, (205, 200), count, 3.0, null);
                List<(int X, int Y)> cells = attack
                    ? [.. ((IList)Hidden(s, "_fragments")!).Cast<object>().SelectMany(g => (List<(int X, int Y)>)Of(g, "Cells")!)]
                    : [.. s.FragmentsWaiting.Select(f => (f.X, f.Y))];
                int before = s.MonsterLife(0);
                List<byte[]> sent = [];
                for (double t = 3.03; t < 7; t += 0.03) sent.AddRange(s.Tick(t).Where(m => m[0] << 8 == (InstanceSkillsPoe2.TriggeredActionId & 0xff00) && m[1] == (InstanceSkillsPoe2.TriggeredActionId & 0xff)));
                Assert.Equal(0, s.FragmentsWaiting.Count + s.WaitingFragments);
                return (sent, cells, before - s.MonsterLife(0));
            }
            finally { InstanceSessionPoe2.FragmentsShown = was; }
        }
        Assert.Empty(Fire(false).Shown);
        var with = Fire(true);
        var action = Assert.Single(with.Shown);
        ushort sequence = (ushort)(action[17] << 8 | action[18]);
        uint s0 = (uint)(action[2] << 24 | action[3] << 16 | action[4] << 8 | action[5]);
        var stats = PresetWorldPoe2.Gems.Triggered(effect)!.Effect.Sets![0].Stats;
        int least = stats["skill_fragment_min_firing_distance"], most = stats["skill_fragment_max_firing_distance"];
        Assert.Equal(count, with.Cells.Count);
        bool seeks = stats.GetValueOrDefault("skill_fragment_auto_aim_radius") > 0;
        for (int k = 0; k < count; k++)
        {
            double far = Math.Sqrt(Math.Pow(with.Cells[k].X - 205, 2) + Math.Pow(with.Cells[k].Y - 200, 2));
            Assert.InRange(far, seeks ? 0 : least - 1, most + 1);
        }
        // The way she faces is the only thing the message does not say: one turn fits all of them.
        if (!seeks) Assert.Contains(Enumerable.Range(0, 3600), turn => Enumerable.Range(0, count).All(k =>
        {
            var (by, late) = InstanceSessionPoe2.FragmentPlace(sequence, k, count, s0, (Math.Cos(turn * Math.PI / 1800), Math.Sin(turn * Math.PI / 1800)), least, most);
            Assert.InRange(late, 0, 0.177);
            return Math.Abs(by.X + 205 - with.Cells[k].X) <= 1 && Math.Abs(by.Y + 200 - with.Cells[k].Y) <= 1;
        }));
    }
}
