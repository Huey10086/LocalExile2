using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Small ascendancy nodes no line of player-stat-cases.tsv can hold: each in play with the node and without it.</summary>
public class AscendancySmallPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static Bench.Scene Of(params (string Stat, int Value)[] stats) => new("made", stats.ToDictionary(s => s.Stat, s => s.Value));

    static (InstanceSessionPoe2 Session, double At) Enter(Bench.Scene scene, string? gem, params int[] nodes)
    {
        var (s, t) = Bench.Enter(scene, null, gem, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static string Stat(string name) => (string)typeof(InstanceSessionPoe2).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    [Theory]
    [InlineData("FireballPlayer")]
    [InlineData("IceNovaPlayer")]
    public void Triggered_spells_deal_sixteen_percent_more_of_their_base(string spell)
    {
        if (!Ready) return;
        // The spell in a Cast on Critical, triggered by its energy, and the same spell cast by hand.
        double Dealt(bool triggered, params int[] nodes)
        {
            List<SavedGem> gems = [new(Bench.GemOf("MetaCastOnCritPlayer").Hash, 20, 1), new(Bench.GemOf(spell).Hash, 20, 1, 0), new(Bench.GemOf(spell).Hash, 20, 2)];
            var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(205, 200, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };
            var s = PresetWorldPoe2.WithTree(CharacterClass.Witch, nodes, 90, gems, [monster]);
            s.CombatRules = true;
            s.BonusSpirit = 1000;
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            WornStats.Set(s, "_random", new Middle());
            s.CombatRandom = new Middle();
            s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
            s.Arrange("mana", 0.01, "on");
            double t = Bench.Play(s, 0.1, 1);
            int before = s.MonsterLife(0);
            if (triggered) WornStats.Call(s, "GainEnergy", Stat("EnergyOnCrit"), 100_000.0, 0u, 0, t, null);
            else s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(2), s.MonsterId(0), 205, 200), t);
            for (double end = t + 4; t < end && s.MonsterLife(0) == before; t += 1 / 30.0) s.Tick(t);
            return before - s.MonsterLife(0);
        }
        double plain = Dealt(true);
        Assert.True(plain > 0);
        Assert.Equal(1.16, Dealt(true, 13065) / plain, 0.04);
        Assert.Equal(1, Dealt(false, 13065) / Dealt(false), 0.001);
    }

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 35)]
    [InlineData(MonsterRarity.Magic, 20)]
    [InlineData(MonsterRarity.Rare, 10)]
    [InlineData(MonsterRarity.Unique, 5)]
    public void Pitiless_Killer_culls_with_every_hit(MonsterRarity rarity, int percent)
    {
        if (!Ready) return;
        const int life = 100_000_000;
        bool Dies(string? gem, double share, params int[] nodes)
        {
            var scene = Of(("critical_strike_chance_+%", -1000)) with { Weapon = Bench.BaseOf(5), Targets = [new(Rarity: rarity)], Before = (s, t) => { s.SetMonsterLife(0, (int)(life / 100.0 * share)); return t; } };
            return Bench.Strike(scene, null, gem, 0.05, [.. nodes.Select(n => (ushort)n)]).Session.MonsterLife(0) == 0;
        }
        foreach (string? gem in new[] { null, "FireballPlayer", "LeapSlamPlayer" })
        {
            Assert.True(Dies(gem, percent - 0.5, 61973));
            Assert.False(Dies(gem, percent + 0.5, 61973));
            Assert.False(Dies(gem, percent - 0.5));
        }
    }

    [Theory]
    [InlineData(12488, 1.25)]
    [InlineData(44484, 1.25)]
    public void Remnants_are_collected_from_a_quarter_farther_away(int node, double more)
    {
        if (!Ready) return;
        double Reach(params int[] nodes)
        {
            // How far a remnant may lie, in tenths of a cell beside the player's.
            for (int far = 12; far > 0; far--)
            {
                var (s, t) = Enter(Of(), null, nodes);
                s.LeaveInfusion(InfusionPoe2.Cold, (200, 200 + far), 0, t);
                Bench.Play(s, t, t + 0.2);
                if (s.Infusions(InfusionPoe2.Cold) > 0) return far;
            }
            return 0;
        }
        Assert.Equal((int)InstanceSessionPoe2.RemnantPickupCells, Reach());
        Assert.Equal((int)(InstanceSessionPoe2.RemnantPickupCells * more), Reach(node));
    }

    [Fact]
    public void Minions_revive_a_tenth_sooner()
    {
        if (!Ready) return;
        double Back(params int[] nodes)
        {
            var (s, t) = Enter(Of() with { Targets = [new(330, 200)] }, "SummonSkeletalWarriorsPlayer", nodes);
            t = Bench.Play(s, t, t + 6);
            int count = s.MinionIds.Count;
            Assert.True(count > 0);
            WornStats.Call(s, "Unsummon", 0, t);   // as at the end of its life
            double died = t;
            for (double end = t + 30; t < end; t += 1 / 60.0)
            {
                s.Tick(t);
                if (t > died + 0.2 && s.MinionIds.Count(id => s.MinionLife(id) > 0) >= count) return t - died;
            }
            return double.NaN;
        }
        double plain = Back();
        Assert.Equal(InstanceSessionPoe2.ReviveSeconds, plain, 0.3);
        Assert.Equal(plain / 1.1, Back(770), 0.06);
    }

    // The first gem that asks for this share of intelligence alone, at a level where a Mercenary has it just not.
    static bool Meets(InstanceSessionPoe2 s, Poe2Gems.Gem gem, int level) => (bool)WornStats.Call(s, "MeetsGemRequirements", gem, level)!;

    [Theory]
    [InlineData(3084)]
    [InlineData(18146)]
    [InlineData(53762)]
    public void Requirements_of_gems_and_equipment_fall_by_four_percent(int node)
    {
        if (!Ready) return;
        // The intelligence a gem asks for, found by the character's own: the least with which it is allowed.
        int Least(params int[] nodes)
        {
            for (int more = 0; more < 300; more++)
            {
                var (s, _) = Enter(Of(("base_intelligence", more)), null, nodes);
                if (Meets(s, Bench.GemOf("FireballPlayer"), 20)) return s.Sheet.Intelligence;
            }
            return 0;
        }
        int plain = Least();
        Assert.InRange(plain, 60, 400);
        Assert.InRange(Least(node) - plain * 0.96, -1, 1);   // whole points
    }

    [Theory]
    [InlineData(3084)]
    [InlineData(18146)]
    [InlineData(53762)]
    public void Requirements_of_equipment_fall_by_four_percent(int node)
    {
        if (!Ready) return;
        var type = PresetWorldPoe2.Items["Metadata/Items/Armours/BodyArmours/FourBodyInt8EndgameVerisium"];
        int asks = type.Requirements!.Intelligence;
        var (holder, at) = Enter(Of(("global_no_attribute_requirements", 1)), null);
        holder.Arrange("wear", at, type.Id);
        var item = ((IEnumerable<Item?>)WornStats.Call(holder, "WornItems")!).First(i => i is not null);
        // The least intelligence with which the armour may be worn.
        int Least(params int[] nodes)
        {
            for (int more = 0; more < 300; more++)
            {
                var (s, _) = Enter(Of(("base_intelligence", more)), null, nodes);
                if ((bool)WornStats.Call(s, "CanWear", item, type, Poe2Equipment.BodyArmourRow)!) return s.Sheet.Intelligence;
            }
            return 0;
        }
        Assert.Equal(asks, Least());
        Assert.Equal((int)Math.Round(asks * 0.96), Least(node));
    }

    [Fact]
    public void Adaptive_Capability_lets_the_highest_attribute_satisfy_gems()
    {
        if (!Ready) return;
        var strong = Of(("base_strength", 400));
        Assert.False(Meets(Enter(strong, null).Session, Bench.GemOf("FireballPlayer"), 20));
        Assert.True(Meets(Enter(strong, null, 53108).Session, Bench.GemOf("FireballPlayer"), 20));
        Assert.False(Meets(Enter(Of(), null, 53108).Session, Bench.GemOf("FireballPlayer"), 20));
    }

    [Fact]
    public void Totems_attack_a_twentieth_faster()
    {
        if (!Ready) return;
        // The time between a Shockwave Totem's blows.
        double Between(params int[] nodes)
        {
            var (s, t) = Enter(Of() with { Weapon = Bench.BaseOf(5), Targets = [new(206, 200)] }, "ShockwaveTotemPlayer", nodes);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 4, 0), t);
            var hits = new List<double>();
            int life = s.MonsterLife(0);
            for (double end = t + 12; t < end; t += 0.005)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < life) { hits.Add(t); life = s.MonsterLife(0); }
            }
            Assert.True(hits.Count >= 4, $"{hits.Count} blows");
            return (hits[^1] - hits[0]) / (hits.Count - 1);
        }
        Assert.Equal(1.05, Between() / Between(15275), 0.01);
    }
}
