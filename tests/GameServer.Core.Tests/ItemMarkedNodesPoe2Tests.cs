using GameServer.Core.Accounts;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Passives whose stat the items' tests measure: the real nodes reach the same sum by their own amount
/// (passive-stat-marks-companions.tsv names those tests), and a quiver's bonuses, for which nodes are read on their own.</summary>
public class ItemMarkedNodesPoe2Tests
{
    static IReadOnlyList<(ushort Node, int Value)> With(string stat) => [.. Enumerable.Range(0, ushort.MaxValue + 1)
        .Select(i => PresetWorldPoe2.Passives.Find((ushort)i)).OfType<Poe2Passives.Node>()
        .Where(n => n.Stats.Any(s => s.Id == stat)).Select(n => (n.GraphId, n.Stats.Where(s => s.Id == stat).Sum(s => s.Value)))];

    [Theory]
    [InlineData("companion_damage_+%", 16)]
    [InlineData("companion_attack_speed_+%", 2)]
    [InlineData("companion_maximum_life_+%", 14)]
    [InlineData("companion_takes_%_damage_before_you", 2)]
    [InlineData("reservation_efficiency_+%_of_companion_skills", 2)]
    [InlineData("grenade_skill_number_of_additional_projectiles", 1)]
    [InlineData("grenade_skill_%_chance_to_explode_twice", 1)]
    public void A_node_gives_its_amount_to_the_players_sum(string stat, int atLeast)
    {
        if (!Ready) return;
        var nodes = With(stat);
        Assert.True(nodes.Count >= atLeast, $"{nodes.Count} nodes");
        int Sum(ushort? node) => ItemWorldPoe2.World([], node: node).PassiveStatBag().GetValueOrDefault(stat);
        Assert.Equal(0, Sum(null));
        Assert.All(nodes, n => Assert.Equal((n.Node, n.Value), (n.Node, Sum(n.Node))));
    }

    // An Explosive Grenade's fight: every grenade's area reaches the enemy.
    static GameServer.Core.Protocol.Instance.InstanceSessionPoe2 Grenades(int seed, string stat, int value)
    {
        var s = InFight("ExplosiveGrenadePlayer", 1, seed, Still(230, 200));
        s.BonusPlayerStats["base_skill_area_of_effect_+%"] = 2000;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.BonusPlayerStats[stat] = value;
        s.Tick(0.5);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Each_more_grenade_of_a_shot_hits(int more)
    {
        if (!Ready) return;
        // They go off one by one, so their bursts are added up; what burns loses far less in a frame.
        double Hit(int added) => Enumerable.Range(1, 16).Average(seed =>
        {
            var lost = Use(Grenades(seed, "grenade_skill_number_of_additional_projectiles", added), 1, 6, x: 30, monsters: 1);
            int most = lost.Max(l => l.Life);
            return lost.Where(l => l.Life > most / 10).Sum(l => l.Life);
        });
        // Each one's damage is rolled: a tenth of the sum is left for that.
        Assert.InRange(Hit(more) / Hit(0), 0.9 * (1 + more), 1.1 * (1 + more));
    }

    [Fact]
    public void A_grenade_goes_off_twice_by_the_players_chance()
    {
        if (!Ready) return;
        const int Chance = 50;
        var s = Grenades(1, Poe2PassiveStats.ExplodeTwice, Chance);
        var seen = new List<(bool Again, int Bursts)>();
        for (int k = 0; k < 12; k++)
        {
            double at = 1 + 20 * k;
            ushort sequence = (ushort)Call(s, "UpcomingSequence", s.PlayerId)!;
            var lost = Use(s, at, at + 15, x: 30, monsters: 1);
            int most = lost.Max(l => l.Life);
            var bursts = lost.Where(l => l.Life > most / 3).ToList();   // not what burns
            seen.Add((new Poe2TinyMt(sequence, GameServer.Core.Protocol.Instance.InstanceSkillsPoe2.FirstDetachedClone, s.PlayerId, 0, 0, 0, 0, 0).Range(0, 99) < Chance, bursts.Count));
            if (bursts.Count == 2) Assert.Equal(0.5, bursts[1].At - bursts[0].At, 0.05);
        }
        Assert.All(seen, x => Assert.Equal(x.Again ? 2 : 1, x.Bursts));
        Assert.Equal(2, seen.Select(x => x.Again).Distinct().Count());
    }

    // Culled from 35 % of a normal enemy's life, a Beast alone and with a Beast as companion alone.
    [Theory]
    [InlineData(true, true, 1, 350)]
    [InlineData(true, true, 0, 0)]
    [InlineData(false, true, 1, 0)]
    [InlineData(true, false, 1, 0)]
    public void Beasts_are_culled_beside_a_beast_companion(bool enemy, bool companion, int stat, int from)
    {
        if (!Ready) return;
        const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", Raven = "Metadata/Monsters/UniqueItemMonsters/MistRavenCompanion/MistRavenCompanion";
        Assert.True(Poe2MonsterTags.Load(PresetWorldPoe2.Table("monster-tags.json")).Has(Raven, Poe2MonsterTags.Beast));
        var tags = new Poe2MonsterTags(new Dictionary<string, string[]> { [Zombie] = enemy ? ["beast"] : ["undead"], [Raven] = companion ? ["beast"] : ["demon"] });
        var scene = new PlayerStatBenchPoe2.Scene("beasts", new Dictionary<string, int> { ["companion_attack_speed_+%"] = -99 }, PlayerStatBenchPoe2.BaseOf(5), Also: "SummonMistRavenPlayer",
            Before: (s, t) => { s.MonsterTags = tags; return PlayerStatBenchPoe2.Play(s, t, t + 1); });
        double culled = PlayerStatBenchPoe2.Probes["culled"](scene, new Dictionary<string, int> { ["culling_strike_vs_beasts_while_in_presence_of_beast_companion"] = stat });
        Assert.InRange(culled, from - 1, from + 1);
    }

    [Fact]
    public void A_node_raises_a_quivers_bonuses()
    {
        if (!Ready) return;
        SavedItem On(string type, byte row, params SavedMod[] mods) => ItemWorldPoe2.Item(ItemWorldPoe2.Plain(type), mods) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        int Dexterity(ushort? node, bool quiver) => ItemWorldPoe2.World([On("Bow", Poe2Equipment.Weapon1Row),
            .. quiver ? new[] { On("Quiver", Poe2Equipment.Offhand1Row, ItemWorldPoe2.With(("additional_dexterity", 400))) } : []], node: node).Sheet.Dexterity;
        int plain = Dexterity(null, true) - Dexterity(null, false);
        Assert.Equal(400, plain);
        var nodes = With("quiver_mod_effect_+%");
        Assert.True(nodes.Count >= 6, $"{nodes.Count} nodes");
        Assert.All(nodes, n => Assert.Equal((n.Node, 400 + 400 * n.Value / 100), (n.Node, Dexterity(n.Node, true) - Dexterity(n.Node, false))));
    }
}
