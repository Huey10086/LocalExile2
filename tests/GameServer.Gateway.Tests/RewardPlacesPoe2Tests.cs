using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

/// <summary>The one-time rewards' places in generated levels: the shrine, the altars, the relics' and the heart's markers, the rares a
/// room names and the dog encounter. Each with the data the server creates it from.</summary>
[Collection("Private campaign")]
public sealed class RewardPlacesPoe2Tests : IClassFixture<LocalBundles>, IDisposable
{
    readonly LocalBundles bundles;
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;

    // As the Gateway runs it, with the boss framework on: three of the named rares have a Preload.
    public RewardPlacesPoe2Tests(LocalBundles local) { bundles = local; MonsterObjectPoe2.AllowNoDataExtras = true; }

    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    sealed class RealDataTheoryAttribute : TheoryAttribute { public RealDataTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    [RealDataTheory]
    [InlineData("G2_9_2", Poe2QuestObjects.KinarhaShrine)]
    [InlineData("G2_9_2", Poe2QuestObjects.KinarhaIcon)]
    [InlineData("G2_6", Poe2QuestObjects.RelicAltar)]
    [InlineData("G4_5_1", Poe2QuestObjects.JusticeStatue)]
    [InlineData("G1_14", Poe2QuestObjects.HangingBody)]
    [InlineData("G2_4_3", Poe2QuestObjects.Offering + "Fire")]
    [InlineData("G2_4_3", Poe2QuestObjects.Offering + "Cold")]
    [InlineData("G2_4_3", Poe2QuestObjects.Offering + "Lightning")]
    [InlineData("G3_14", Poe2QuestObjects.TrialmastersGift)]
    [InlineData("G3_14", "Metadata/Terrain/Gallows/Act3/3_14/Objects/GoldIdol1")]
    [InlineData("G3_14", "Metadata/Terrain/Gallows/Act3/3_14/Objects/GoldIdol2")]
    [InlineData("G3_14", "Metadata/Terrain/Gallows/Act3/3_14/Objects/GoldIdol3")]
    [InlineData("G3_16", "Metadata/Terrain/Gallows/Act3/3_16/Objects/GoldIdol4")]
    [InlineData("G3_16", "Metadata/Terrain/Gallows/Act3/3_16/Objects/GoldIdol5")]
    [InlineData("G3_16", "Metadata/Terrain/Gallows/Act3/3_16/Objects/GoldIdol6")]
    [InlineData("G3_16", Poe2QuestObjects.HeartPlace)]
    [InlineData("G3_16", Poe2QuestObjects.HeartDestroy)]
    [InlineData("G4_8b", Poe2QuestObjects.ArastasBell + "Exalted")]
    [InlineData("G4_8b", Poe2QuestObjects.ArastasBell + "Regal")]
    [InlineData("G5_15", Poe2QuestObjects.DomesBell + "Chance")]
    [InlineData("G5_15", Poe2QuestObjects.DomesBell + "Alchemy")]
    [InlineData("G5_15", Poe2QuestObjects.DomesBell + "Regal")]
    [InlineData("G5_3_1", Poe2QuestObjects.WaterWheel)]
    [InlineData("G5_3_1", Poe2QuestObjects.WaterWheelNests)]
    [InlineData("G5_3_1", Poe2QuestObjects.WaterWheelIcon)]
    public void The_place_is_in_the_level_once_and_can_be_created(string area, string type)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var at = Assert.Single((level.Objects ?? []).Concat(level.QuestTiles), o => string.Equals(o.Type, type, StringComparison.OrdinalIgnoreCase));
        var types = Poe2ServerObjects.Load(Stage(Poe2QuestObjects.DefaultPath));
        Assert.Null(Poe2ServerObjects.LeftOut(types[type]));
        var notes = new List<string>();
        Assert.Single(Poe2ServerObjects.InArea([at], types, notes));
        Assert.Empty(notes);
    }

    [RealDataTheory]
    [InlineData("G4_2_2", 5)]
    public void Freyas_prison_has_its_totems_round_the_place_where_she_stands(string area, int totems)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var objects = (level.Objects ?? []).Concat(level.QuestTiles).ToList();
        var at = Assert.Single(objects, o => o.Type == Poe2QuestObjects.FreyaEncounter);
        var statues = objects.Where(o => o.Type == Poe2QuestObjects.FreyaTotem).ToList();
        Assert.Equal(totems, statues.Count);
        Assert.All(statues, s => Assert.InRange(Math.Max(Math.Abs(s.X - at.X), Math.Abs(s.Y - at.Y)), 0, 50));
        Assert.Null(Poe2ServerObjects.LeftOut(Poe2ServerObjects.Load(Stage(Poe2QuestObjects.DefaultPath))[Poe2QuestObjects.FreyaTotem]));
        Assert.Contains(Poe2ArenaTests.Omniphobia, Varieties().Keys);
    }

    [RealDataTheory]
    [InlineData("G5_3_1")]
    public void The_Waterwheel_has_six_nests_near_it(string area)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var test = Poe2ArenaTests.All.Single(t => t.Area == area);
        var wheel = Assert.Single(level.Objects ?? [], o => o.Type == test.Controller);
        Assert.Equal(6, (level.Objects ?? []).Count(o => o.Type == Poe2ArenaTests.RoachNest && Math.Max(Math.Abs(o.X - wheel.X), Math.Abs(o.Y - wheel.Y)) <= 80));
        Assert.Contains(Poe2ArenaTests.RoachNest, Varieties().Keys);
    }

    [RealDataTheory]
    [InlineData("G5_8_2")]
    public void The_Revulsion_and_the_swarm_can_be_created(string area)
    {
        var varieties = Varieties();
        Assert.All(InstanceSessionPoe2.BlightedSwarm.Select(s => s.Variety).Append(InstanceSessionPoe2.BlightedRevulsion), id => Assert.Contains(id, varieties.Keys));
        var boss = Poe2Bosses.Load(Stage(Poe2Bosses.DefaultPath)).Find(InstanceSessionPoe2.BlightedRevulsion)!;
        Assert.Equal((area, "Act5BlightedBossKilled"), (Assert.Single(boss.Areas).Area, boss.KillFlag));
    }

    [RealDataTheory]
    [InlineData("G2_4_1")]
    [InlineData("G2_5_2")]
    [InlineData("G3_14")]
    [InlineData("G3_16")]
    public void The_marker_of_a_monsters_quest_item_is_in_the_level(string area) =>
        Assert.Single(ServerLevelsPoe2.From(bundles.Generate(area, 1)).QuestMarkers, o => Poe2QuestObjects.DropMarkers.ContainsKey(o.Type));

    [RealDataTheory]
    [InlineData("G3_16")]
    public void The_daggers_chest_is_in_the_level(string area) =>
        Assert.Single(Poe2QuestObjects.ChestsIn(Program.Poe2QuestChestPlaces(ServerLevelsPoe2.From(bundles.Generate(area, 1)))), c => c.Type == Poe2QuestObjects.DaggerChest);

    [RealDataTheory]
    [InlineData("G1_4", "BansheeRemake/WitchHutBanshee")]
    [InlineData("G2_5_1", "BoneCultists/OgTheMangler/OgTheManglerLandmarkRare")]
    [InlineData("G3_5", "MushroomFungus/MushroomFungusPurple")]
    public void A_named_rare_is_placed_as_a_rare(string area, string variety)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var varieties = Varieties();
        var rares = Program.Poe2NamedRareMonsters("test", area, [.. level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))], 5, new Random(1), varieties).ToList();
        var rare = Assert.Single(rares, m => m.VarietyId == "Metadata/Monsters/" + variety);
        Assert.Equal(MonsterRarity.Rare, rare.Object.Rarity);
        Assert.True(level.Walkable!(rare.Object.GridX, rare.Object.GridY));
    }

    // A variety a room names that no generated file holds is a monster the player never meets.
    [RealDataTheory]
    [InlineData("G1_4")]
    [InlineData("G1_13_1")]
    [InlineData("G2_3")]
    [InlineData("G2_5_1")]
    [InlineData("G2_8")]
    [InlineData("G2_9_2")]
    [InlineData("G2_10_1")]
    [InlineData("G3_1")]
    [InlineData("G3_2_1")]
    [InlineData("G3_2_2")]
    [InlineData("G3_5")]
    public void Every_rare_a_room_names_can_be_created(string area)
    {
        var varieties = Varieties();
        var points = ServerLevelsPoe2.From(bundles.Generate(area, 1)).Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room)).ToList();
        int named = Poe2NamedRares.In(points).Count();
        Assert.NotEqual(0, named);
        Assert.Equal(named, Program.Poe2NamedRareMonsters("test", area, points, 5, new Random(1), varieties).Count());
    }

    [RealDataTheory]
    [InlineData("G1_13_1")]
    public void The_dog_encounter_has_its_dogs_and_the_mutt(string area)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var monsters = Program.Poe2ArenaTestMonsters("test", area, level.Objects!, 12, new Random(1), Varieties()).ToList();
        Assert.Equal(15, monsters.Count(m => m.ArenaWave!.Value.Wave == 0));
        Assert.EndsWith("RabidDogLargeFarmlands", Assert.Single(monsters, m => m.ArenaWave!.Value.Wave == 1).VarietyId);
        Assert.All(monsters, m => Assert.True(m.Dormant));
    }

    [RealDataTheory]
    [InlineData("G1_14")]
    public void The_gallows_have_a_magic_pack_that_waits(string area)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var monsters = Program.Poe2ArenaTestMonsters("test", area, level.Objects!, 14, new Random(1), Varieties()).ToList();
        Assert.Equal(5, monsters.Count);
        Assert.All(monsters, m => Assert.True(m.Dormant));
        Assert.Contains(monsters, m => level.Walkable!(m.Object.GridX, m.Object.GridY));
    }

    [RealDataTheory]
    [InlineData("G1_4")]
    [InlineData("G1_7")]
    [InlineData("G1_12")]
    [InlineData("G1_13_2")]
    [InlineData("G2_3")]
    [InlineData("G2_4_1")]
    [InlineData("G2_7")]
    [InlineData("G2_8")]
    [InlineData("G2_10_1")]
    [InlineData("G3_1")]
    [InlineData("G3_2_1")]
    [InlineData("G3_2_2")]
    [InlineData("G3_3")]
    [InlineData("G3_5")]
    public void The_chest_or_the_rare_of_an_item_reward_is_in_the_level(string area)
    {
        // The supply chest is the league camp's, which this level has not (SupplyCampsPoe2Tests).
        var rewards = Poe2GemRewards.Items.Where(r => r.Area == area && r.Source != Poe2SupplyCamps.ChestType).ToList();
        Assert.NotEmpty(rewards);
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        // The chests as the Gateway makes them of the level, not only their places: a room's named point has to become one too.
        var table = Poe2Chests.Load(Stage(Poe2Chests.DefaultPath));
        var places = Poe2Chests.FromLevel(Program.Poe2ChestPlaces(level.Objects ?? [], level), table, new Random(1)).Select(c => c.TypePath)
            .Concat(Poe2QuestObjects.ChestsIn(Program.Poe2QuestChestPlaces(level)).Select(c => c.Type))
            .Concat(Poe2NamedRares.In(level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))).Select(r => r.Type)).ToList();
        foreach (var reward in rewards) Assert.Single(places, p => string.Equals(p, reward.Source, StringComparison.OrdinalIgnoreCase));
    }

    [RealDataTheory]
    [InlineData("G2_2")]
    [InlineData("G2_4_2")]
    [InlineData("G2_5_1")]
    [InlineData("G2_9_1")]
    public void The_chest_of_a_gem_is_in_the_level_once(string area)
    {
        var reward = Assert.Single(Poe2GemRewards.All, r => r.Area == area && !r.Source.StartsWith("Metadata/Monsters/", StringComparison.Ordinal));
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        Assert.Single(Poe2Chests.FromLevel(Program.Poe2ChestPlaces(level.Objects ?? [], level), Poe2Chests.Load(Stage(Poe2Chests.DefaultPath)), new Random(1)),
            c => string.Equals(c.TypePath, reward.Source, StringComparison.OrdinalIgnoreCase));
    }

    [RealDataTheory]
    [InlineData("G3_4", Poe2QuestObjects.SnakeCorpse, 1)]
    [InlineData("G2_8", Poe2QuestObjects.DesharCorpse, 4)]       // one at each tower
    public void The_corpse_with_a_quest_item_is_a_quest_chest(string area, string chest, int count)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        Assert.Equal(count, Poe2QuestObjects.ChestsIn(Program.Poe2QuestChestPlaces(level)).Count(c => c.Type == chest));
        Assert.DoesNotContain(Poe2Chests.FromLevel(Program.Poe2ChestPlaces(level.Objects ?? [], level), Poe2Chests.Load(Stage(Poe2Chests.DefaultPath)), new Random(1)), c => c.TypePath == chest);
    }

    [RealDataTheory]
    [InlineData("G1_11", 3, 1)]
    [InlineData("G3_3", 2, 0)]
    [InlineData("G3_2_1", 2, 2)]
    public void The_ritual_and_the_camps_have_their_monsters(string area, int first, int second)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate(area, 1));
        var monsters = Program.Poe2ArenaTestMonsters("test", area, level.Objects!, 30, new Random(1), Varieties()).ToList();
        Assert.Equal((first, second), (monsters.Count(m => m.ArenaWave!.Value.Wave == 0), monsters.Count(m => m.ArenaWave!.Value.Wave == 1)));
        Assert.All(monsters, m => Assert.True(m.Dormant));
        if (area != "G1_11") Assert.Single(Poe2QuestObjects.CampHunters(level.Points.Select(p => new Poe2Areas.PlacedObject(p.Name, null, p.Room, p.X, p.Y, p.Angle))));
    }

    // On the real tables each gives what its row says, of the rarity it says.
    [RealDataTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void Every_item_reward_can_be_rolled(int seed)
    {
        var types = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        var mods = Poe2ModTable.Load(Stage(Poe2ModTable.DefaultPath));
        var random = new Random(seed);
        foreach (var reward in Poe2GemRewards.Items)
        {
            int level = Poe2Level.LoadArea(bundles.Read, reward.Area).Level;
            var item = Poe2GemRewards.Roll(reward, types, mods, level, random);
            Assert.NotNull(item);
            Assert.Equal(reward.Rarity, item.Rarity);
            var type = types.Values.Single(t => t.Hash == item.TypeHash);
            Assert.True(reward.Classes?.Contains(type.ClassName) ?? reward.OneOf?.Contains(type.Id) ?? reward.Item == type.Id);
            if (reward.OneOf is { } any) Assert.All(any, id => Assert.True(types.ContainsKey(id), id));
            if (reward.With is { } with) Assert.True(types.ContainsKey(with));
        }
    }

    // Each rare with a pin of its own stands in one area's rooms.
    [RealDataTheory]
    [InlineData("G1_13_1", "G1_13_1FrostwolfDefeated")]
    [InlineData("G1_13_2", "G1_13_2FlameWraithDefeated")]
    [InlineData("G2_5_1", "G2_5_1OgTheManglerDefeated")]
    [InlineData("G2_9_2", "G2_9_2LocustmasterDefeated")]
    [InlineData("G2_10_1", "G2_10_1RashidaDefeated")]
    [InlineData("G3_2_1", "G3_2_1AntRareDefeated")]
    [InlineData("G3_2_2", "WaterwaysRareKilled")]
    public void The_rare_of_a_map_pin_is_in_its_area(string area, string flag)
    {
        string variety = Poe2NamedRares.KillFlags.Single(k => k.Value == flag).Key;
        var points = ServerLevelsPoe2.From(bundles.Generate(area, 1)).Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room));
        Assert.Contains(Poe2NamedRares.In(points), r => r.Type == variety);
    }

    static IReadOnlyDictionary<string, Poe2Monsters.Variety> Varieties()
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>(Poe2Monsters.Load(Stage(Poe2Monsters.DefaultPath)));
        foreach (var (id, v) in Poe2Monsters.Load(Stage("data/poe2/monster-varieties-later.json"))) all[id] = v;
        return all;
    }
}
