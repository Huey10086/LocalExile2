using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Dryadic Ritual, the Troubled Camps, the Watchful Twins, and the rarity of quest rewards.</summary>
public sealed class LandmarkFightsPoe2Tests
{
    const string Vultures = "Metadata/Monsters/VultureZombie/GrimdropGrappleclaw", Support = "Metadata/Items/Gems/UncutSupportGem1";
    // They drop from level 90 on: only the reward gives one here.
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Support, Poe2GemRewards.DjinnBarya }
        .Select((id, i) => new Poe2Items.ItemType(id, i + 1, id.Split('/')[^1], id == Support ? 0x6000u : 2476637612u, 1, 1, 90, 1, id == Support ? ["Base", "Stack"] : ["Base"], 20)).ToDictionary(t => t.Id);
    static readonly Poe2Gems Gems = new([], [new Poe2Gems.Uncut(Support, 7, "Uncut Support Gem", 0x6000, 1, Poe2Gems.SupportKind)]);
    static readonly Poe2Quests Quests = new(["StoneHengeGemAcquired", "JungleDepthsLandmarkComplete", "JungleOutskirtsLandmarkComplete", "BurialSpiresLandmarkSanctumKeyPickedUp"], []);

    static Poe2Monster Foe(string variety, int x, ((int, int) Controller, int Wave)? wave = null)
    {
        var level = new Poe2Monsters.LevelStats(20, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety(variety, 2000, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1650, MaximumAttackDistance: 6, MovementSpeed: 0, ObjectSize: 3,
            MaxAgroRange: 5, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        return new(v.Id, 2000, 14, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }, v, level, Poe2Monsters.AttackOf(v, level))
            { Dormant = wave is not null, ArenaWave = wave };
    }

    static ServerObjectPoe2 Hunter(string id) => Poe2ServerObjects.Of(new(id, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine"],
        SharedStates: [.. new[] { ("relaxed", 0), ("aggro", 1), ("combat_over", 0) }.Select(s => new[] { JsonSerializer.SerializeToElement(s.Item1), JsonSerializer.SerializeToElement(s.Item2) })]), 210, 200);

    static InstanceSessionPoe2 Session(string area, Poe2Monster[] monsters, Poe2ArenaTests.Placed[]? tests = null, ServerObjectPoe2[]? objects = null, string[]? flags = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types, gemTable: Gems,
            serverObjects: objects ?? [], monsters: monsters, questFlags: flags ?? [], quests: Quests, area: new(area, 0x5a11, 30, []), random: new Random(3))
            { LaterActsTravel = true, ArenaTests = tests ?? [] };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    static void Kill(InstanceSessionPoe2 s, int monster, double now)
    {
        _ = s.DamageMonsterQuietly(monster, 1_000_000, now).ToList();
        s.Tick(now + 0.1);
    }

    static int Fallen(InstanceSessionPoe2 s, string id) => s.GroundItems.Values.Count(g => g.Item.TypeHash == Types[id].Hash);

    [Fact]
    public void The_treant_comes_once_the_sages_are_dead_and_leaves_the_gem_once()
    {
        var test = Poe2ArenaTests.All.Single(t => t.Area == "G1_11");
        InstanceSessionPoe2 Ritual(params string[] flags) => Session("G1_11", [Foe(test.Waves[0].Variety, 215, ((210, 200), 0)), Foe(test.Waves[1].Variety, 210, ((210, 200), 1))],
            [new(test, 210, 200, null)], flags: flags);
        var s = Ritual();
        s.Tick(1);
        Assert.Equal((false, true), (s.IsDormant(0), s.IsDormant(1)));
        Kill(s, 0, 2);
        Assert.False(s.IsDormant(1));
        Assert.Equal(0, Fallen(s, Support));
        Kill(s, 1, 5);
        Assert.Equal(1, Fallen(s, Support));

        var again = Ritual("StoneHengeGemAcquired");
        again.Tick(1);
        Kill(again, 0, 2);
        Kill(again, 1, 5);
        Assert.Equal(0, Fallen(again, Support));
    }

    [Theory]
    [InlineData("G3_3", "JungleDepthsLandmarkComplete")]
    [InlineData("G3_2_1", "JungleOutskirtsLandmarkComplete")]
    public void A_camps_hunter_can_be_spoken_to_once_the_monsters_are_dead(string area, string flag)
    {
        var test = Poe2ArenaTests.All.Single(t => t.Area == area);
        var monsters = Enumerable.Range(0, test.Waves.Length).Select(w => Foe(test.Waves[w].Variety, 215 + 5 * w, ((205, 200), w))).ToArray();
        var s = Session(area, monsters, [new(test, 205, 200, null)], [Hunter(test.TotemType)]);
        s.Tick(1);
        for (int k = 0; k < monsters.Length; k++)
        {
            Assert.False(s.IsDormant(k));
            Assert.DoesNotContain(flag, s.QuestFlags);
            Assert.Equal((1, 0), (s.ServerObjects[0].State("aggro"), s.ServerObjects[0].State("relaxed")));
            Kill(s, k, 2 + 3 * k);
        }
        Assert.Contains(flag, s.QuestFlags);
        Assert.Equal((0, 1, 1), (s.ServerObjects[0].State("aggro"), s.ServerObjects[0].State("relaxed"), s.ServerObjects[0].State("combat_over")));
    }

    [Fact]
    public void Two_markers_of_a_camp_bring_a_pack_each()
    {
        var test = Poe2ArenaTests.All.Single(t => t.Area == "G3_2_1");
        Poe2Areas.PlacedObject At(string type, int x) => new(type, null, "camp", x, 0, 0);
        var made = Poe2ArenaTests.Spawns("G3_2_1", [At(test.Controller, 0), At(test.Waves[0].Spawner, 90), At(test.Waves[0].Spawner, 30)]).ToList();
        Assert.Equal([30, 90], made.GroupBy(m => m.Wave).OrderBy(g => g.Key).Select(g => g.First().At.X));
        Assert.All(made.GroupBy(m => m.Wave), g => Assert.Equal(2, g.Count()));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void The_second_of_the_twins_leaves_the_barya(int first, int second)
    {
        var s = Session("G2_8", [Foe(Vultures + "Lightning", 210), Foe(Vultures + "Cold", 215)]);
        Kill(s, first, 1);
        Assert.Equal(0, Fallen(s, Poe2GemRewards.DjinnBarya));
        Kill(s, second, 5);
        var barya = Assert.Single(s.GroundItems.Values, g => g.Item.TypeHash == Types[Poe2GemRewards.DjinnBarya].Hash).Item;
        // The area's level, in Base: one byte more than without.
        Assert.Equal(30, barya.ItemLevel);
        Assert.Equal((barya with { ItemLevel = 0 }).Payload().Length + 1, barya.Payload().Length);
    }

    [Theory]
    [InlineData(ItemRarity.Normal)]
    [InlineData(ItemRarity.Magic)]
    [InlineData(ItemRarity.Rare)]
    public void A_quest_reward_has_the_rarity_of_its_row(ItemRarity rarity)
    {
        if (!ItemWorldPoe2.Ready) return;
        const string npc = "Metadata/NPC/Four_Act1/Renly", belt = "Metadata/Items/Belts/FourBelt1";
        var type = new Poe2ServerObjects.ObjectType(npc, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
            Talk: [new(1, "QuestReward", Requires: [], Excludes: ["BeltTaken"], Offer: "Belts")], NpcRow: 275);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, itemTypes: ItemWorldPoe2.Types, mods: ItemWorldPoe2.Mods,
            serverObjects: [Poe2ServerObjects.Of(type, 210, 200)], questFlags: ["Met-Renly"], area: Poe2Areas.ById("G1_town"), random: new Random(3),
            quests: new Poe2Quests(["BeltTaken"], [], offers: [new("Belts", "BeltTaken", [(belt, 39, 1)], Row: 0, Rarities: [rarity])])) { RewardWindow = true };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Handle(Convert.FromHexString("01A5002000C2660400FF0800001001000000D2000000C8"), 0);
        s.Handle(InstanceCombatPoe2Tests.Release, 0);
        s.Tick(3);
        s.Handle(Convert.FromHexString("00A10001"), 4);
        s.Handle(Convert.FromHexString($"00AD00{Assert.Single(s.RewardChoices):X8}00"), 5);
        var item = Assert.Single(s.MainInventory).Item;
        Assert.Equal((rarity, 39), (item.Rarity, (int)item.ItemLevel));
        Assert.Equal(rarity == ItemRarity.Normal, item.Identified);
    }
}
