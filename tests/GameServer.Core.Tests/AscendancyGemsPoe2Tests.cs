using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Gemling Legionnaire's nodes that count or better the gems, the Infernalist's reserved life and the
/// Warbringer's totem that takes hits: each in play with the node and without it.</summary>
public class AscendancyGemsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int a, int b) => a + (b - a) / 2;
        public override int Next(int b) => b / 2;
        public override double NextDouble() => 0.5;
    }

    static Poe2Gems.Gem GemOf(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect && g.Kind != Poe2Gems.SupportKind);

    // Supports of a colour (SkillGems: 1 red, 2 green, 3 blue) that the skill takes together.
    static List<Poe2Gems.Gem> Supports(Poe2Gems.Gem skill, params int[] colours)
    {
        var taken = new List<Poe2Gems.Gem>();
        foreach (int colour in colours)
            taken.Add(PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Colour == colour && !g.Name.Contains("DNT") && taken.All(t => t.Row != g.Row)
                && SupportsPoe2.Compatible(skill, [.. taken.Append(g).Select(t => (t, 1))]).Count() == taken.Count + 1));
        return taken;
    }

    internal static InstanceSessionPoe2 World(int[] nodes, string effect = "FireballPlayer", int[]? colours = null, int quality = 0, params (string, int)[] stats)
    {
        var gem = GemOf(effect);
        var item = new SavedItem(1, 0, 0, gem.Hash, 1, Craft: new((byte)quality));
        List<SavedGem> gems = [new(gem.Hash, 10, 0, Item: item), .. Supports(gem, colours ?? []).Select((g, i) => new SavedGem(g.Hash, 1, 0, i))];
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 10, new MonsterObjectPoe2(210, 200, 1_000_000_000, MonsterObjectPoe2.BaseComponents))
            { LevelStats = new(10, 0, 0, 0, 1000, 0, 0) };
        var s = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, nodes, 90, gems, [monster]);
        s.CombatRules = true;
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRandom = new Middle();
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_skill_gems_no_attribute_requirements"] = 1;     // the gems are asked at each use (GemUnusable)
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        return s;
    }

    static readonly uint First = InstanceGemsPoe2.GemSkillId(0);

    static void Use(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 210, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
    }

    static double Hit(InstanceSessionPoe2 s, double at = 1)
    {
        double before = s.MonsterLife(0);
        Use(s, at);
        for (double t = at; t < at + 4; t += 0.01)
        {
            s.Tick(t);
            if (s.MonsterLife(0) is var left && left != before) return before - left;
        }
        return 0;
    }

    [Theory]
    [InlineData(34882)]
    [InlineData(45248)]
    [InlineData(55582)]
    public void Skill_gem_quality_nodes_make_every_skill_two_percent_better(int node)
    {
        if (!Ready) return;
        string Stats(InstanceSessionPoe2 s) => string.Join(" ", s.SkillStatBag(First).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"));
        int better = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == "skill" && g.QualityStats.Count > 0).Take(40))
        {
            string with = Stats(World([node], gem.Effect.Id, quality: 10));
            Assert.Equal(Stats(World([], gem.Effect.Id, quality: 12)), with);
            if (with != Stats(World([], gem.Effect.Id, quality: 10))) better++;
        }
        Assert.True(better >= 20, $"{better} gems changed");
    }

    [Fact]
    public void The_quality_a_node_adds_goes_with_it()
    {
        if (!Ready) return;
        var s = World([34882], quality: 10);
        Assert.Equal(12, ((ValueTuple<Poe2Gems.Gem, int, byte>)WornStats.Call(s, "GemOf", First)!).Item1.Quality);
        Assert.Equal(10, s.SavedGems.Single().Item!.Craft!.Quality);        // the item stays what it is
    }

    [Theory]
    [InlineData(32952, "strength")]
    [InlineData(63259, "dexterity")]
    [InlineData(37397, "intelligence")]
    public void Implants_raise_the_skills_that_require_their_attribute(int node, string attribute)
    {
        if (!Ready) return;
        int Share(Poe2Gems.Gem g) => attribute switch { "strength" => g.Strength, "dexterity" => g.Dexterity, _ => g.Intelligence };
        int raised = 0, left = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == "skill" && g.At(12) is not null).Take(80))
        {
            int with = World([node], gem.Effect.Id).GemLevelInUse(0);
            Assert.Equal(Share(gem) > 0 ? 12 : 10, with);
            if (Share(gem) > 0) raised++; else left++;
        }
        Assert.True(raised > 3 && left > 3, $"{raised} raised, {left} not");
    }

    [Theory]
    [InlineData(1, Poe2DamageType.Fire)]
    [InlineData(2, Poe2DamageType.Lightning)]
    [InlineData(3, Poe2DamageType.Cold)]
    public void Thaumaturgical_Infusion_raises_a_maximum_for_every_third_support_of_its_colour(int colour, Poe2DamageType type)
    {
        if (!Ready) return;
        int Maximum(int[] nodes, int count) =>
            World(nodes, colours: [.. Enumerable.Repeat(colour, count)], stats: ("base_resist_all_elements_%", 500)).PlayerResistance(type, 1);
        int plain = Maximum([], 5);
        Assert.Equal([plain, plain, plain + 1, plain + 1], new[] { 0, 2, 3, 5 }.Select(n => Maximum([36728], n)));
        // The others stay.
        foreach (var other in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning }.Where(o => o != type))
            Assert.Equal(plain, World([36728], colours: [colour, colour, colour], stats: ("base_resist_all_elements_%", 500)).PlayerResistance(other, 1));
    }

    [Theory]
    [InlineData("FireballPlayer", 0)]
    [InlineData("FireballPlayer", 1)]
    [InlineData("FireballPlayer", 2)]
    [InlineData("LightningArrowPlayer", 0)]
    [InlineData("LightningArrowPlayer", 2)]
    public void Integrated_Efficiency_raises_damage_by_a_fifth_for_each_connected_red_support(string effect, int red)
    {
        if (!Ready) return;
        int[] colours = [.. Enumerable.Repeat(1, red), 2];
        (string, int)[] added = [.. new[] { "spell", "attack" }.SelectMany(k => new[] { ($"{k}_minimum_added_fire_damage", 10_000), ($"{k}_maximum_added_fire_damage", 10_000) })];
        double Dealt(int[] nodes)
        {
            var s = World(nodes, effect, colours, stats: added);
            if (effect == "LightningArrowPlayer") Assert.True(s.Arrange("wear", 0.01, Bench.BaseOf(6)).Result.Ok);
            return Hit(s);
        }
        double plain = Dealt([]), with = Dealt([57819]);
        Assert.True(plain > 1000);
        Assert.True(Math.Abs(with / plain - 1 - 0.2 * red) < 0.001, $"{plain} -> {with} with {string.Join(", ", Supports(GemOf(effect), colours).Select(g => g.Name))}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Integrated_Efficiency_raises_speed_for_each_green_and_criticals_for_each_blue_support(int count)
    {
        if (!Ready) return;
        // The time from the use to the hit's cast end, by the action the server runs.
        double Speed(int[] nodes) => 1 / World(nodes, colours: [.. Enumerable.Repeat(2, count)]).GemModifiers(First).ActionTimeMultiplier(attack: false);
        Assert.Equal(1 + 0.06 * count, Speed([57819]) / Speed([]), 0.001);
        double Critical(int[] nodes)
        {
            // The highest roll that is still a critical hit.
            double low = 0, high = 1;
            while (high - low > 1e-5)
            {
                double at = (low + high) / 2;
                var s = World(nodes, colours: [.. Enumerable.Repeat(3, count)], stats: ("critical_strike_chance_+%", 0));
                s.CombatRandom = new Roll(at);
                Hit(s);
                if (s.LastSpellCritical) low = at; else high = at;
            }
            return low;
        }
        double plain = Critical([]);
        Assert.InRange(plain, 0.02, 0.3);
        Assert.Equal(1 + 0.2 * count, Critical([57819]) / plain, 0.005);
    }

    sealed class Roll(double value) : Random(0) { public override double NextDouble() => value; }

    [Theory]
    [InlineData(new[] { 3, 3, 1 }, true)]
    [InlineData(new[] { 3, 1 }, true)]
    [InlineData(new[] { 3, 1, 1 }, false)]
    [InlineData(new int[0], false)]
    public void Gem_Studded_cuts_costs_while_blue_supports_are_most_numerous(int[] colours, bool most)
    {
        if (!Ready) return;
        double Cost(int[] nodes)
        {
            var s = World(nodes, colours: colours, stats: ("base_maximum_mana", 5000));
            s.Arrange("heal", 0.5);
            int before = s.PlayerMana;
            Use(s, 1);
            return before - s.PlayerMana;
        }
        double plain = Cost([]);
        Assert.True(plain >= 10, $"{plain}");
        Assert.Equal(plain * (most ? 0.7 : 1), Cost([30996]), 1.01);
    }

    [Theory]
    [InlineData(new[] { 2 }, true)]
    [InlineData(new[] { 2, 3, 3 }, false)]
    public void Gem_Studded_lessens_the_walk_penalty_while_green_supports_are_most_numerous(int[] colours, bool most)
    {
        if (!Ready) return;
        int Change(int[] nodes) => World(nodes, colours: colours).RecordStat(First, Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.PacePenalty]);
        Assert.Equal(0, Change([]));
        Assert.Equal(most ? -40 : 0, Change([30996]));
    }

    [Theory]
    [InlineData(36564, "mana", 6)]
    [InlineData(24039, "shield", 8)]
    [InlineData(46644, "spirit", 25)]
    public void Beidats_nodes_reserve_a_third_of_the_life_for_more_of_another_pool(int node, string pool, int each)
    {
        if (!Ready) return;
        var ((plain, t), (with, _)) = (Bench.Enter(Bench.Plain), Bench.Enter(Bench.Plain, null, null, [(ushort)node]));
        int maximum = with.Sheet.MaximumLife, unreserved = maximum - (int)Math.Round(maximum * 0.33);
        Assert.Equal(plain.Sheet.MaximumLife, maximum);
        int Of(InstanceSessionPoe2 s) => pool switch { "mana" => s.Sheet.MaximumMana, "shield" => s.Sheet.MaximumEnergyShield, _ => s.Sheet.Spirit };
        Assert.Equal(Of(plain) + maximum / each, Of(with), 1.01);
        Assert.Equal((maximum, unreserved), (plain.PlayerLife, with.PlayerLife));
        // No recovery fills what is reserved.
        with.SetPools(life: unreserved - 5);
        with.Handle(Convert.FromHexString("008C0000000000"), t);
        Bench.Play(with, t, t + 3);
        Assert.Equal(unreserved, with.PlayerLife);
        with.Arrange("heal", t + 3);
        Assert.Equal(unreserved, with.PlayerLife);
    }

    [Fact]
    public void Wooden_Wall_lets_the_nearest_totem_take_three_tenths_of_a_hit()
    {
        if (!Ready) return;
        (double Player, double Totem) Taken(bool totem, params int[] nodes)
        {
            var scene = new Bench.Scene("made", new Dictionary<string, int> { ["base_maximum_life"] = 20_000, ["totem_life_+%"] = 100_000, ["global_no_attribute_requirements"] = 1 }, Weapon: Bench.BaseOf(5));
            var (s, t) = Bench.Enter(scene, null, "ShockwaveTotemPlayer", [.. nodes.Select(n => (ushort)n)]);
            if (totem)
            {
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t);
                t = Bench.Play(s, t, t + 3);
                Assert.Single(s.MinionIds);
            }
            int life = s.PlayerLife, wood = totem ? s.MinionLife(s.MinionIds[0])!.Value : 0;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777), t, 0, false);
            return (life - s.PlayerLife, totem ? wood - s.MinionLife(s.MinionIds[0])!.Value : 0);
        }
        var plain = Taken(true);
        Assert.True(plain.Player > 500 && plain.Totem == 0);
        var with = Taken(true, 40915);
        Assert.Equal(plain.Player * 0.3, with.Totem, 1.01);
        Assert.Equal(plain.Player, with.Player + with.Totem, 1.01);
        Assert.Equal(Taken(false), Taken(false, 40915));            // without a totem nothing changes
    }
}
