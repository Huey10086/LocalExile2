using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The optional places of Acts 4 and 5: Freya Hartlin at Journey's End, the Waterwheel of the Cisterns, the bells of Arastas
/// and the Domes, the Magma Twins; and the flags that raise the other areas' level. The types and flags are the client's.</summary>
public sealed class CampaignPlacesPoe2Tests
{
    const string Currency = "Metadata/Items/Currency/", Rings = "Metadata/Items/Rings/", Golems = "Metadata/Monsters/SaltGolem/SaltGolem";
    const string Wheel = "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelController";
    static readonly string[] Spikes = ["ImposterWomanShoutAboutSpikesSeen", "Act4DannigRuneSpikesHeld"];

    static readonly Dictionary<string, Poe2Items.ItemType> Types =
        new[] { Rings + "FourRing3", Rings + "FourRing5", Poe2QuestObjects.FinalLetter }.Concat(Poe2GemRewards.Bells.Select(b => b.Item)).Distinct()
            .Select((id, i) => new Poe2Items.ItemType(id, i + 1, id.Split('/')[^1], 0x6000u + (uint)i, 1, 1, 90, 1, id.StartsWith(Currency) ? ["Base", "Stack"] : ["Base"], 20))
            .ToDictionary(t => t.Id);
    static readonly Poe2Quests Quests = new([.. Poe2GemRewards.Bells.SelectMany(b => b.Flags), .. Poe2QuestObjects.Uses.Values.SelectMany(u => u.Sets).Distinct(),
        .. Spikes, "Act4RattlecageRingAcquired", "VolcanoRattlecageKilled", "VolcanicWarrensRattlecageLandmarkComplete", "Act4DeliriumEncounterComplete",
        "A5WaterWheelSeen", "A5WaterWheelRestarted", "G4_8b_BellsFound", "Act5NobleTerracesBellsComplete", "SuicideNoteHeld", "SuicideNoteDelivered", "SuicideNoteUnavailable"], []);

    static ServerObjectPoe2 Object(string id, int x) => Poe2ServerObjects.Of(new(id, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "Transitionable", "StateMachine"],
        SharedStates: [[JsonSerializer.SerializeToElement("active"), JsonSerializer.SerializeToElement(0)]]), x, 200);

    static Poe2Monster Foe(string id, int x, ((int, int) Controller, int Wave)? wave = null)
    {
        var level = new Poe2Monsters.LevelStats(20, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety(id, 2000, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1650, MaximumAttackDistance: 6, MovementSpeed: 0, ObjectSize: 3,
            MaxAgroRange: 5, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        return new(id, 2000, 14, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Rare }, v, level, Poe2Monsters.AttackOf(v, level))
            { Dormant = wave is not null, ArenaWave = wave };
    }

    static InstanceSessionPoe2 Session(string area, string[]? objects = null, Poe2Monster[]? monsters = null, Poe2ArenaTests.Placed[]? tests = null, string[]? flags = null,
        ChestObjectPoe2[]? chests = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types,
            serverObjects: [.. (objects ?? []).Select((o, i) => Object(o, 205 + 3 * i))], monsters: monsters ?? [], questFlags: flags ?? [], quests: Quests,
            area: new(area, 0x5a11, 50, []), random: new Random(3), chests: chests) { LaterActsTravel = true, ArenaTests = tests ?? [] };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    static void Click(InstanceSessionPoe2 s, uint id, double now)
    {
        s.Handle(Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8"), now);
        s.Handle(InstanceCombatPoe2Tests.Release, now);
        s.Tick(now + 1);
    }

    static void Kill(InstanceSessionPoe2 s, int monster, double now)
    {
        _ = s.DamageMonsterQuietly(monster, 1_000_000, now).ToList();
        s.Tick(now + 0.1);
    }

    static string[] Fallen(InstanceSessionPoe2 s) => [.. s.GroundItems.Values.Select(g => Types.Values.Single(t => t.Hash == g.Item.TypeHash).Id)];

    [Fact]
    public void A_bell_drops_three_orbs_once_and_the_one_beside_it_swings()
    {
        foreach (var bell in Poe2GemRewards.Bells)
        {
            string swinging = bell.Bell[..(bell.Bell.LastIndexOf('/') + 1)] + "BellCosmeticAnimated";
            var s = Session("G4_8b", [bell.Bell, swinging]);
            Click(s, s.ServerObjectId(0), 1);
            Assert.Equal([bell.Item, bell.Item, bell.Item], Fallen(s));
            Assert.Equal(1, s.ServerObjects[1].State("active"));
            Assert.All(Poe2QuestObjects.Uses[bell.Bell].Sets, f => Assert.Contains(f, s.QuestFlags));
            Click(s, s.ServerObjectId(0), 5);
            Assert.Equal(3, Fallen(s).Length);

            var again = Session("G4_8b", [bell.Bell, swinging], flags: [.. s.QuestFlags]);
            Click(again, again.ServerObjectId(0), 1);
            Assert.Empty(Fallen(again));
        }
    }

    [Fact]
    public void The_corpse_of_Deshar_has_the_final_letter_until_the_player_has_it()
    {
        JsonElement[] Rule(string state, int value, string? flag = null) => [JsonSerializer.SerializeToElement(state), JsonSerializer.SerializeToElement(value),
            .. flag is null ? Array.Empty<JsonElement>() : [JsonSerializer.SerializeToElement(flag)]];
        var type = new Poe2Chests.ChestType(Poe2QuestObjects.DesharCorpse,
            ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction", "MinimapIcon", "StateMachine"],
            "Metadata/Chests/CorpseChests_95702/CorpseChest_01.ao", "Fallen Dekhara", 225, 0,
            SharedStates: [Rule("questitemheldhide", 0), Rule("questdonehide", 0), Rule("opened", 0)],
            QuestFlagStates: [Rule("questitemheldhide", 1, "SuicideNoteHeld"), Rule("questdonehide", 1, "SuicideNoteDelivered")]);
        ChestObjectPoe2 Corpse(params string[] flags) => Poe2QuestObjects.ChestOf(type, 205, 200, 0, flags.ToHashSet(), new Random(1));

        var s = Session("G2_8", chests: [Corpse(), Corpse() with { GridX = 208 }]);
        Click(s, s.ChestId(1), 1);
        Assert.Equal([Poe2QuestObjects.FinalLetter], Fallen(s));
        Click(s, s.ChestId(0), 5);
        Assert.True(s.Chests[0].Opened);
        Assert.Single(Fallen(s));                       // the other corpses have none

        foreach (string had in new[] { "SuicideNoteHeld", "SuicideNoteDelivered", "SuicideNoteUnavailable" })
        {
            var again = Session("G2_8", flags: [had], chests: [Corpse(had)]);
            Assert.True(again.Chests[0].Opened);
            Click(again, again.ChestId(0), 1);
            Assert.Empty(Fallen(again));
        }
    }

    [Fact]
    public void The_last_bell_marks_the_map()
    {
        Assert.Equal(["G4_8b_BellsFound"], Poe2QuestTriggers.Implied(new HashSet<string> { "TwilightExaltedBellUsed", "TwilightRegalBellUsed" }));
        string[] domes = ["Act5NobleTerracesAlchemyBellUsed", "Act5NobleTerracesChanceBellUsed", "Act5NobleTerracesRegalBellUsed"];
        Assert.Empty(Poe2QuestTriggers.Implied(domes[..2].ToHashSet()));
        Assert.Equal(["Act5NobleTerracesBellsComplete"], Poe2QuestTriggers.Implied(domes.ToHashSet()));
    }

    [Theory]
    [InlineData(0, "FourRing3")]
    [InlineData(1, "FourRing5")]
    public void The_twin_that_dies_last_gives_the_ring_of_its_element(int last, string ring)
    {
        InstanceSessionPoe2 Twins(params string[] flags) => Session("G4_1_2", monsters: [Foe(Golems + "VolcanicMiniboss", 215), Foe(Golems + "SulphiteMiniboss", 220)], flags: flags);
        var s = Twins();
        Kill(s, 1 - last, 1);
        Assert.Empty(Fallen(s));
        Assert.DoesNotContain("VolcanoRattlecageKilled", s.QuestFlags);
        Kill(s, last, 3);
        Assert.Equal([Rings + ring], Fallen(s));
        Assert.Contains("VolcanoRattlecageKilled", s.QuestFlags);
        Assert.Contains("VolcanicWarrensRattlecageLandmarkComplete", s.QuestFlags);

        var again = Twins("Act4RattlecageRingAcquired");
        Kill(again, 0, 1);
        Kill(again, 1, 3);
        Assert.Empty(Fallen(again));
    }

    static InstanceSessionPoe2 Prison(params string[] flags)
    {
        var test = Poe2ArenaTests.All.Single(t => t.Area == "G4_2_2");
        return Session("G4_2_2", [Poe2QuestObjects.FreyaTotem], [Foe(Poe2ArenaTests.Omniphobia, 215, ((210, 200), 0))], [new(test, 210, 200, null)], flags);
    }

    [Fact]
    public void A_spike_in_a_totem_brings_Omniphobia_and_its_death_ends_the_encounter()
    {
        var without = Prison("ImposterWomanShoutAboutSpikesSeen");
        Click(without, without.ServerObjectId(0), 1);
        Assert.True(without.IsDormant(0));

        var s = Prison(Spikes);
        s.Tick(1);
        Assert.True(s.IsDormant(0));                    // coming near is not enough
        Click(s, s.ServerObjectId(0), 2);
        s.Tick(4);
        Assert.False(s.IsDormant(0));
        Assert.Contains(Poe2QuestObjects.FreyaFreed, s.QuestFlags);
        Assert.DoesNotContain("Act4DeliriumEncounterComplete", s.QuestFlags);
        Kill(s, 0, 5);
        Assert.Contains("Act4DeliriumEncounterComplete", s.QuestFlags);
    }

    [Fact]
    public void A_player_who_left_the_fight_finds_Omniphobia_again()
    {
        var s = Prison([.. Spikes, Poe2QuestObjects.FreyaFreed]);       // the spikes are used up
        s.Tick(1);
        Assert.False(s.IsDormant(0));
        var done = Prison([.. Spikes, Poe2QuestObjects.FreyaFreed, "Act4DeliriumEncounterComplete"]);
        done.Tick(1);
        Assert.True(done.IsDormant(0));
    }

    [Fact]
    public void The_wheel_turns_when_its_last_nest_is_dead()
    {
        var test = Poe2ArenaTests.All.Single(t => t.Area == "G5_3_1");
        Assert.Equal((Wheel, 6), (test.Controller, test.Waves[0].Count));
        var s = Session("G5_3_1", [Poe2QuestObjects.WaterWheel, Poe2QuestObjects.WaterWheelNests],
            [.. Enumerable.Range(0, 6).Select(i => Foe(Poe2ArenaTests.RoachNest, 215 + 3 * i, ((210, 200), 0)))], [new(test, 210, 200, null)]);
        s.Tick(1);
        Assert.Contains("A5WaterWheelSeen", s.QuestFlags);
        for (int i = 0; i < 5; i++) Kill(s, i, 2 + i);
        Assert.Equal((0, 0), (s.ServerObjects[0].State("active"), s.ServerObjects[1].State("active")));
        Kill(s, 5, 8);
        Assert.Contains("A5WaterWheelRestarted", s.QuestFlags);
        Assert.Equal((1, 1), (s.ServerObjects[0].State("active"), s.ServerObjects[1].State("active")));
    }

    [Fact]
    public void Hartlin_s_death_and_that_of_both_Bone_Pits_bosses_raise_the_other_areas()
    {
        Assert.Contains("Act4CaptainHartlinKilled", Poe2QuestTriggers.Implied(new HashSet<string> { "Act4CaptainHartlinKilledJustNow" }));
        Assert.Empty(Poe2QuestTriggers.Implied(new HashSet<string> { "MastodonTusksBossKilled" }));
        Assert.Equal(["MastodonBossesKilled"], Poe2QuestTriggers.Implied(new HashSet<string> { "MastodonTusksBossKilled", "BonePitsNecromancerBossKilled" }));
    }
}
