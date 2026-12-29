using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The camps of the Conquerors league (<see cref="Poe2SupplyCamps"/>): who comes, where, and when the chest opens.</summary>
[Collection(SharedState.Name)]
public sealed class SupplyCampsPoe2Tests
{
    const string Guard = "Metadata/Monsters/Guard", Wolf = "Metadata/Monsters/Wolf", Prowler = "Metadata/Monsters/Prowler";

    static readonly Poe2SupplyCamps.Packs Both = new(
        new("guards", 3, 4, [(Guard, 100)], Additional: [(Guard, 1)]), new("wolves", 4, 5, [(Wolf, 100)], Additional: [(Prowler, 1)]));

    static Poe2SupplyCamps.Place Place(string spawner = Poe2SupplyCamps.SupplySpawner) =>
        new(new(spawner, null, "room", 100, 100, 0), new("crate", null, "room", 110, 100, 1.5f));

    static IReadOnlyList<Poe2SupplyCamps.Member> Draw(Poe2SupplyCamps.Place at, int seed, Func<int, int, bool>? walkable = null, Func<string, bool>? known = null) =>
        Poe2SupplyCamps.Draw(at, Both, walkable ?? ((_, _) => true), 300, 300, [], _ => 3, known ?? (_ => true), new Random(seed));

    [Fact]
    public void A_supply_camp_has_its_guards_and_a_pack_with_its_rare()
    {
        int rares = 0;
        for (int seed = 0; seed < 50; seed++)
        {
            var camp = Draw(Place(), seed);
            Assert.InRange(camp.Count(m => m.At.Type == Guard && m.Pack == 0), 3, 4);
            Assert.InRange(camp.Count(m => m.At.Type == Wolf && m.Pack == 1), 4, 5);
            Assert.InRange(camp.Count(m => m.Rare), 0, 1);
            foreach (var rare in camp.Where(m => m.Rare))
            {
                rares++;
                Assert.Equal((Prowler, 1), (rare.At.Type, rare.Pack));
                Assert.InRange(Math.Sqrt(Math.Pow(rare.At.X - 100, 2) + Math.Pow(rare.At.Y - 100, 2)), 0, Poe2SupplyCamps.RareSpread);
            }
            Assert.All(camp, m => Assert.InRange(Math.Sqrt(Math.Pow(m.At.X - 100, 2) + Math.Pow(m.At.Y - 100, 2)), 0, Poe2SupplyCamps.Spread));
        }
        Assert.InRange(rares, 13, 37);   // five of ten recorded camps had theirs
        Assert.DoesNotContain(Draw(Place(), 1, known: v => v != Prowler), m => m.Rare);
        Assert.DoesNotContain(Draw(Place(Poe2SupplyCamps.SkeletonCamp), 1), m => m.Rare);
    }

    // A wall through the camp: nobody stands behind it, where the chest would wait for a monster out of reach.
    [Fact]
    public void Nobody_stands_where_the_spawner_does_not_reach() =>
        Assert.All(Enumerable.Range(0, 20).SelectMany(seed => Draw(Place(), seed, (x, _) => x != 104)), m => Assert.True(m.At.X < 104));

    [Theory]
    [InlineData((byte)57, true)]
    [InlineData((byte)1, false)]
    [InlineData(null, false)]
    public void Only_the_league_has_them(byte? league, bool has) => Assert.Equal(has, Poe2SupplyCamps.In(league));

    [Fact]
    public void Without_the_file_there_are_no_packs() => Assert.Null(Poe2SupplyCamps.Load("no-such-file.json").Of("G1_4", Poe2SupplyCamps.SupplySpawner));

    static readonly string[] Parts = ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction", "StateMachine", "MinimapIcon", "TriggerableBlockage"];

    [Fact]
    public void The_chest_takes_a_click_only_after_the_camps_last_monster()
    {
        var chest = new ChestObjectPoe2(Poe2SupplyCamps.ChestType, 210, 200, Parts) { Camp = 0, States = [("unlocked", 0), ("opened", 0)] };
        var variety = new Poe2Monsters.Variety(Wolf, 260, MonsterObjectPoe2.BaseComponents, null, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 7);
        Poe2Monster At(int x, int? camp) => new(Wolf, 260, 3, new MonsterObjectPoe2(x, 200, 20, MonsterObjectPoe2.BaseComponents), variety, null, new Poe2Monsters.Attack(5, 5, 1000, 4, 21391, 26777)) { Camp = camp };
        InstanceSessionPoe2 Enter(params Poe2Monster[] monsters)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: monsters, chests: [chest], random: new Random(1));
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
        double now = 0;
        List<byte[]> Run(InstanceSessionPoe2 s, double seconds)
        {
            List<byte[]> sent = [];
            for (double end = now + seconds; now < end; now += 0.05) sent.AddRange(s.Tick(now));
            return sent;
        }
        void Click(InstanceSessionPoe2 s) => s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + s.ChestId(0).ToString("X8") + 210.ToString("X8") + 200.ToString("X8")), now);

        var session = Enter(At(290, 0), At(300, 0));
        Run(session, 0.5);
        Click(session);
        Run(session, 3);
        Assert.Empty(session.OpenedChests);
        Assert.True(session.Chests[0].Locked);
        foreach (int i in new[] { 0, 1 }) WornStats.Call(session, "HitMonsterOnce", i, 100, 100, 0, (200, 200), false, now);
        var unlocked = InstanceProgressionPoe2.ComponentUpdate(session.ChestId(0), (byte)Array.IndexOf(Parts, "StateMachine"), (chest.Unlock()).StateMachineData());
        Assert.Contains(Run(session, 1), m => m.SequenceEqual(unlocked));
        Click(session);
        Run(session, 4);
        Assert.Equal([0], session.OpenedChests);
        Assert.Equal([("unlocked", 1), ("opened", 1)], session.Chests[0].States);

        // Another visit, the camp's monsters dead before; one that is not the camp's does not count.
        var later = Enter(At(290, 0) with { Killed = true }, At(300, null));
        Assert.False(later.Chests[0].Locked);
    }
}
