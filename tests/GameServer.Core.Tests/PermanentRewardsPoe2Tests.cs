using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The optional places of Acts 2 and 3 whose reward stays with the character: Blackjaw, Ignagduk, the shrine of the Sisters of
/// Garukhan, the clan relics and Aggorat's altar. The types, flags and reward rows are the client's.</summary>
[Collection(SharedState.Name)]
public class PermanentRewardsPoe2Tests : SharedState
{
    const string Q2 = "Metadata/Items/QuestItems/Gallows/Act2/", Q3 = "Metadata/Items/QuestItems/Gallows/Act3/", M = "Metadata/Monsters/";
    const string Core = Q3 + "SoulCoreConsumable", Skull = Q2 + "SpiritDraught2", Gemcrust = Q3 + "SpiritDraught3", Broom = Q3 + "BogWitchBroom", Heart = Q3 + "SacrificialHeart", Dagger = Q3 + "AggoratDagger";
    const string Serpent = Q2 + "MedallionSerpentClan", Hyena = Q2 + "MedallionHyenaClan";
    const string SerpentMarker = "Metadata/Terrain/Gallows/Act2/2_4_1/Objects/SerpentMedallionDrop";

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static readonly (string Id, string Held, string Used)[] Items =
    [
        (Gemcrust, "GemcrustSkullHeld", "GemcrustSkullUsed"),
        (Core, "SoulCoreConsumableHeld", "SoulCoreConsumableUsed"), (Skull, "SpiritDraught2Held", "SpiritDraught2Used"), (Broom, "BogWitchBroomHeld", "BogWitchBroomUsed"),
        (Heart, "SacrificialHeartHeld", "SacrificialHeartPlaced"), (Dagger, "AggoratDaggerHeld", "AggoratDaggerUsed"),
        (Serpent, "MedallionSerpentClanHeld", "MedallionSerpentClanUsed"), (Hyena, "MedallionHyenaClanHeld", "MedallionHyenaClanUsed"),
    ];
    static readonly Dictionary<string, Poe2Items.ItemType> Types = Items.Select((x, i) =>
        new Poe2Items.ItemType(x.Id, i + 1, x.Id.Split('/')[^1], 0x5000u + (uint)i, 1, 1, 1, 1, ["Base", "Quest"])).ToDictionary(t => t.Id);
    static readonly Poe2Quests Quests = new(
        [.. Items.SelectMany(x => new[] { x.Held, x.Used }), "KinarhaShrineActivated", "SacrificialHeartDestroyed", "MedallionSerpentActive", "MedallionHyenaActive",
            "JusticeScaleActive1", "JusticeScaleActive2", "GoddessOfJusticePoweredReceivedBefore", "GoddessOfJusticeUISeen", "MedallionUISeen", "OneMedallionUsed", "MedallionsUsedMaster", "G2_10_1RashidaDefeated"], [],
        passiveRewards: new Dictionary<string, Poe2Quests.PassiveReward>
        {
            ["KinarhaShrineActivated"] = new(0, 0, [("base_lightning_damage_resistance_%", 144, 10)]), ["SacrificialHeartDestroyed"] = new(2, 2),
            ["MedallionSerpentActive"] = new(0, 0, [("charm_charges_gained_+%", 19615, 30), ("num_charm_slots", 15677, 1)]),
            ["MedallionHyenaActive"] = new(0, 0, [("charm_duration_+%", 19617, 30), ("num_charm_slots", 15677, 1)]),
        },
        questItems: Items.ToDictionary(x => x.Id, x => new Poe2Quests.QuestItem(x.Held, x.Used)));

    static ServerObjectPoe2 Object(string id, int x, params string[] states) => Poe2ServerObjects.Of(
        new(id, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "Transitionable", "StateMachine"],
            SharedStates: [.. states.Select(s => new[] { JsonSerializer.SerializeToElement(s), JsonSerializer.SerializeToElement(0) })]), x, 200);

    static Poe2Monster Foe(string id, int x, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var level = new Poe2Monsters.LevelStats(20, 158, 29.93, 100, 0, 0, 0);
        var v = new Poe2Monsters.Variety(id, 2000, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1650, MaximumAttackDistance: 6, MovementSpeed: 0, ObjectSize: 3,
            MaxAgroRange: 5, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        return new(id, 2000, 20, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }, v, level, Poe2Monsters.AttackOf(v, level));
    }

    static InstanceSessionPoe2 Session(string[] flags, IReadOnlyList<ServerObjectPoe2>? objects = null, IReadOnlyList<Poe2Monster>? monsters = null,
        bool later = true, IReadOnlyList<Poe2Areas.PlacedObject>? markers = null, List<string>? saved = null, Poe2PassiveTree? tree = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), walkSpeed: 100, itemTypes: Types,
            serverObjects: objects ?? [], monsters: monsters ?? [], questFlags: flags, quests: Quests, area: new("G2_6", 0x5a11, 20, [], Act: 2), random: new Random(3),
            onQuestFlags: all => { saved?.Clear(); saved?.AddRange(all); })
            { LaterActsTravel = later, QuestDropMarkers = markers ?? [] };
        if (tree is not null) session.SetUpPassiveRules(tree, rules: true);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static List<byte[]> Use(InstanceSessionPoe2 s, int i, double now) =>
        [.. s.Handle(Click(s.ServerObjectId(i)), now), .. s.Handle(InstanceCombatPoe2Tests.Release, now), .. s.Tick(now + 1)];
    static void Kill(InstanceSessionPoe2 s, int monster, double now) { _ = s.DamageMonsterQuietly(monster, 1_000_000, now).ToList(); _ = s.Tick(now + 10).ToList(); }
    static string[] Fallen(InstanceSessionPoe2 s) => [.. s.GroundItems.Values.Select(g => Types.Values.FirstOrDefault(t => t.Hash == g.Item.TypeHash)?.Id).OfType<string>().Order()];

    [Theory]
    [InlineData("BlackJawSuperunique/BlackJaw", new[] { Core })]
    [InlineData("IgnagdukBogWitch/IgnagdukBogWitch", new[] { Skull, Broom })]
    [InlineData("PrimordialBlightBoss/PrimordialBlightBoss", new[] { Gemcrust })]
    public void A_boss_drops_its_reward_beside_its_quest_item_until_the_character_has_had_it(string boss, string[] items)
    {
        string[] Killed(params string[] flags)
        {
            var s = Session(flags, monsters: [Foe(M + boss, 210, MonsterRarity.Unique)]);
            Kill(s, 0, 1);
            return Fallen(s);
        }
        Assert.Equal(items.Order(), Killed());
        string reward = items[0], had = Items.Single(x => x.Id == reward).Used;
        Assert.Equal(items.Where(i => i != reward), Killed(had));
        Assert.Equal(items.Where(i => i != reward), Killed(Items.Single(x => x.Id == reward).Held));
    }

    [Fact]
    public void The_shrine_gives_its_resistance_once()
    {
        var s = Session([], [Object(Poe2QuestObjects.KinarhaShrine, 210, "active")]);
        Use(s, 0, 1);
        Assert.Contains("KinarhaShrineActivated", s.QuestFlags);
        Assert.Equal(1, s.ServerObjects[0].State("active"));
        // Used on an earlier visit: a target no more.
        Assert.Equal(1, Session(["KinarhaShrineActivated"], [Object(Poe2QuestObjects.KinarhaShrine, 210, "active")]).ServerObjects[0].State("active"));
    }

    [Fact]
    public void The_heart_is_placed_then_destroyed_with_the_dagger()
    {
        IReadOnlyList<ServerObjectPoe2> Altar() => [Object(Poe2QuestObjects.HeartPlace, 210), Object(Poe2QuestObjects.HeartDestroy, 210)];
        var without = Session(["AggoratDaggerHeld"], Altar());
        Use(without, 0, 1);
        Use(without, 1, 5);
        Assert.Equal(["AggoratDaggerHeld"], without.QuestFlags);
        Assert.Equal(0, without.QuestPassivePoints);

        var s = Session(["SacrificialHeartHeld", "AggoratDaggerHeld"], Altar());
        Use(s, 1, 1);
        Assert.DoesNotContain("SacrificialHeartDestroyed", s.QuestFlags);
        var placed = Use(s, 0, 5);
        Assert.Contains("SacrificialHeartPlaced", s.QuestFlags);
        Assert.Equal(2, s.ServerObjects[0].TransitionState);
        // The other half comes with the heart on it.
        Assert.Contains(placed, m => m is [0x02, 0xf7, ..] && m.AsSpan().IndexOf(Convert.FromHexString(s.ServerObjectId(1).ToString("X8"))) >= 0);
        Use(s, 1, 10);
        Assert.Contains("SacrificialHeartDestroyed", s.QuestFlags);
        Assert.Equal((2, 2), (s.QuestPassivePoints, s.WeaponSetPassivePoints));
        Use(s, 1, 20);
        Assert.Equal((2, 2), (s.QuestPassivePoints, s.WeaponSetPassivePoints));
    }

    [Fact]
    public void The_ordinary_monster_nearest_to_the_marker_carries_the_relic()
    {
        Poe2Areas.PlacedObject[] marker = [new(SerpentMarker, null, null, 260, 200, 0)];
        Poe2Monster[] monsters = [Foe(M + "Skeletons/A", 220), Foe(M + "Skeletons/B", 250), Foe(M + "IgnagdukBogWitch/IgnagdukBogWitch", 260) with { Dormant = true }];
        var s = Session([], monsters: monsters, markers: marker);
        Kill(s, 0, 1);
        Assert.Empty(Fallen(s));
        Kill(s, 1, 20);
        Assert.Equal([Serpent], Fallen(s));

        foreach (string flag in new[] { "MedallionSerpentClanHeld", "MedallionSerpentClanUsed" })
        {
            var had = Session([flag], monsters: monsters, markers: marker);
            Kill(had, 1, 1);
            Assert.Empty(Fallen(had));
        }
        var early = Session([], monsters: monsters, markers: marker, later: false);
        Kill(early, 1, 1);
        Assert.Empty(Fallen(early));
    }

    static byte[] Choose(bool serpent) => [0x02, 0xd5, 0, serpent ? (byte)1 : (byte)0];
    // The choices of 0x3a: u8 n, then n × raw u32 (node | choice << 16), its last field.
    static bool InWindow(IEnumerable<byte[]> sent, ushort node) =>
        Tree(sent).AsSpan().EndsWith((byte[])[1, 0x24, 0x59, (byte)node, (byte)(node >> 8)])
        && Tree(sent).AsSpan().IndexOf((byte[])[0, 1, 0x59, 0x24, 0]) >= 0;   // the allocated list: one node, on the main tree
    static byte[] Tree(IEnumerable<byte[]> sent) => sent.Last(m => m is [0x00, 0x3a, ..]);

    [Fact]
    public void The_relic_is_not_in_the_tree_with_its_switch_off()
    {
        var plain = Session(["MedallionSerpentClanHeld"], [Object(Poe2QuestObjects.RelicAltar, 210)]);
        InstanceSessionPoe2.RelicInTree = false;
        IReadOnlyList<byte[]> sent;
        try { sent = plain.Handle(Choose(serpent: true), 1); }
        finally { InstanceSessionPoe2.RelicInTree = true; }
        Assert.Contains("MedallionSerpentActive", plain.QuestFlags);
        Assert.Equal(InstancePassivesPoe2.CharacterPassives(1, 6)[^10..], Tree(sent)[^10..]);    // no node, no choice
    }

    [Fact]
    public void The_altar_takes_a_relic_and_only_one_is_in_use()
    {
        var saved = new List<string>();
        var s = Session(["MedallionSerpentClanHeld", "MedallionHyenaClanHeld"], [Object(Poe2QuestObjects.RelicAltar, 210)], saved: saved);
        Assert.True(InWindow(s.Handle(Choose(serpent: true), 1), 0xe800));
        Assert.Contains("MedallionSerpentActive", saved);
        Assert.Contains("MedallionSerpentClanUsed", saved);
        Assert.DoesNotContain("MedallionHyenaClanUsed", saved);
        Assert.Empty(s.Handle(Choose(serpent: true), 2));

        Assert.True(InWindow(s.Handle(Choose(serpent: false), 3), 0xcfed));
        Assert.Contains("MedallionHyenaActive", saved);
        Assert.DoesNotContain("MedallionSerpentActive", saved);
        // Back again: the used relic stays in the altar.
        Assert.True(InWindow(s.Handle(Choose(serpent: true), 4), 0xe800));
        Assert.DoesNotContain("MedallionHyenaActive", saved);
    }

    // Live 2026-12-29: without its quest flag in the message the client dropped the node, and the window showed neither side in use.
    [Fact]
    public void The_tree_names_the_quest_flag_the_relics_node_needs()
    {
        const string flag = "MedallionsUsedMaster", unmet = "GoddessOfJusticePoweredReceivedBefore";
        var tree = new Poe2PassiveTree(new Dictionary<ushort, Poe2PassiveTree.Node>
        {
            [Poe2QuestObjects.RelicNode] = new(Poe2QuestObjects.RelicNode, [], Free: true) { QuestFlag = flag },
            [Poe2QuestObjects.JusticeNode] = new(Poe2QuestObjects.JusticeNode, [], Free: true) { QuestFlag = unmet },
        }, new Dictionary<ushort, IReadOnlyList<int>>());
        Assert.Equal([unmet, flag], tree.QuestFlags);
        var s = Session(["MedallionSerpentClanHeld"], [Object(Poe2QuestObjects.RelicAltar, 210)], tree: tree);

        byte[] before = s.PassivesMessage(), after = Tree(s.Handle(Choose(serpent: true), 1));

        // Behind the ids, the points, the level and the class: u16 blocks, then u8 block and its bits. Only the flags the tree asks for.
        Assert.Equal([0, 0], before[11..13]);
        int row = Quests.FlagRow(flag)!.Value;
        Assert.Equal([0, 1, (byte)(row >> 6), .. BitConverter.GetBytes(1UL << (row & 63)), 0], after[11..23]);
        Assert.True(InWindow([after], 0xe800));
        // Any other flag of a node, set in play: the tree goes out again with it.
        Assert.Contains(s.SetQuestFlags([unmet]), m => m is [0x00, 0x3a, ..]);
        Assert.DoesNotContain(s.SetQuestFlags([unmet]), m => m is [0x00, 0x3a, ..]);
    }

    static byte[] Weigh(bool mana) => [0x02, 0xd6, 0, mana ? (byte)1 : (byte)0];

    [Fact]
    public void The_goddess_gives_one_of_her_two_gifts_and_changes_it_at_any_time()
    {
        var saved = new List<string>();
        var s = Session([], [Object(Poe2QuestObjects.JusticeStatue, 210)], saved: saved);
        Assert.NotEmpty(s.Handle(Weigh(mana: true), 1));
        Assert.Contains("JusticeScaleActive2", saved);
        Assert.DoesNotContain("JusticeScaleActive1", saved);
        Assert.Empty(s.Handle(Weigh(mana: true), 2));
        Assert.NotEmpty(s.Handle(Weigh(mana: false), 3));
        Assert.Contains("JusticeScaleActive1", saved);
        Assert.DoesNotContain("JusticeScaleActive2", saved);
        // In the tree, but not with the switch off; and nothing away from her.
        byte[] bare = InstancePassivesPoe2.CharacterPassives(1, 6)[^10..];
        Assert.NotEqual(bare, Tree(s.Handle(Weigh(mana: true), 4))[^10..]);
        InstanceSessionPoe2.RelicInTree = false;
        Assert.Equal(bare, Tree(s.Handle(Weigh(mana: false), 5))[^10..]);
        Assert.Empty(Session([]).Handle(Weigh(mana: true), 1));
    }

    [Fact]
    public void BothClansDropRelicsAndOnlyPickedUpRelicsCanBeInstalledAndReselected()
    {
        List<string> saved = [];
        var altar = Object(Poe2QuestObjects.RelicAltar, 210);
        var s = Session([], [altar], [Foe(M + "Skeletons/A", 211), Foe(M + "Skeletons/B", 225)], markers:
            [new(SerpentMarker, null, null, 211, 200, 0),
             new("Metadata/Terrain/Gallows/Act2/2_5_2/Objects/HyenaMedallionDrop", null, null, 225, 200, 0)], saved: saved);
        void Collect(int monster, bool serpent, string item, double start)
        {
            Kill(s, monster, start);
            var drop = Assert.Single(s.GroundItems, x => x.Value.Item.TypeHash == Types[item].Hash);
            Assert.Empty(s.Handle(Choose(serpent), start + 11));
            s.Handle(Click(drop.Key), start + 12);
            s.Handle(InstanceCombatPoe2Tests.Release, start + 12);
            s.Tick(start + 14);
            Assert.Contains("OneMedallionHeld", saved);
            Assert.Contains(s.MainInventory, x => x.Item.TypeHash == Types[item].Hash);
        }
        Collect(0, true, Serpent, 1);
        Collect(1, false, Hyena, 20);
        Assert.Contains("MedallionSerpentClanHeld", saved);
        Assert.Contains("MedallionHyenaClanHeld", saved);
        Use(s, 0, 36);
        Assert.Contains("MedallionUISeen", saved);
        Assert.Empty(s.Handle([0x02, 0xd5, 0, 2], 37.1));
        Assert.True(InWindow(s.Handle(Choose(true), 38), 0xe800));
        Assert.Single(s.MainInventory);
        Assert.True(InWindow(s.Handle(Choose(false), 39), 0xcfed));
        Assert.Empty(s.MainInventory);
        Assert.Contains("MedallionSerpentClanUsed", saved);
        Assert.Contains("MedallionHyenaClanUsed", saved);
        var again = Session([.. saved], [altar]);
        Assert.Contains("MedallionHyenaActive", again.QuestFlags);
        Assert.True(InWindow(again.Handle(Choose(true), 1), 0xe800));
        Assert.DoesNotContain("MedallionHyenaActive", again.QuestFlags);
        Assert.Contains("MedallionSerpentActive", again.QuestFlags);
        Assert.Empty(again.MainInventory);
    }

    [Fact]
    public void No_relic_is_used_without_it_or_away_from_the_altar()
    {
        var without = Session(["MedallionHyenaClanHeld"], [Object(Poe2QuestObjects.RelicAltar, 210)]);
        Assert.Empty(without.Handle(Choose(serpent: true), 1));
        var away = Session(["MedallionSerpentClanHeld"]);
        Assert.Empty(away.Handle(Choose(serpent: true), 1));
        var distant = Session(["MedallionSerpentClanHeld"], [Object(Poe2QuestObjects.RelicAltar, 390)]);
        Assert.Empty(distant.Handle(Choose(true), 1));
        Assert.DoesNotContain("MedallionSerpentClanUsed", distant.QuestFlags);
        Assert.DoesNotContain("MedallionSerpentActive", without.QuestFlags.Concat(away.QuestFlags));
    }

    [Theory]
    [InlineData("rare-Metadata/Monsters/BansheeRemake/WitchHutBanshee", "Metadata/Monsters/BansheeRemake/WitchHutBanshee")]
    [InlineData("rarenoname:Metadata/Monsters/A", "Metadata/Monsters/A")]
    [InlineData("force:rare:Metadata/Monsters/A", "Metadata/Monsters/A")]
    [InlineData("force:Metadata/Monsters/A", null)]
    [InlineData("rare:chest", null)]
    [InlineData("mapboss", null)]
    public void A_rooms_named_rare_is_read_from_its_point(string point, string? variety) => Assert.Equal(variety, Poe2NamedRares.VarietyOf(point));

    [Fact]
    public void The_feral_mutt_comes_after_the_dogs_in_every_instance()
    {
        var dogs = Poe2ArenaTests.All.Single(t => t.Area == "G1_13_1");
        Poe2Monster[] pack = [Foe(dogs.Waves[0].Variety, 230) with { Dormant = true, ArenaWave = ((210, 200), 0) },
            Foe(dogs.Waves[1].Variety, 235, MonsterRarity.Rare) with { Dormant = true, ArenaWave = ((210, 200), 1) }];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000, Mana: 30, ClassRow: 6), monsters: pack, quests: Quests,
            area: new("G1_13_1", 0x5a11, 12, []), random: new Random(3)) { ArenaTests = [new(dogs, 210, 200, null)] };
        session.Handle(AreaGenerated, 0);
        session.Tick(1);
        Assert.Equal((false, true), (session.IsDormant(0), session.IsDormant(1)));
        _ = session.DamageMonsterQuietly(0, 1_000_000, 2).ToList();
        session.Tick(2.5);
        Assert.False(session.IsDormant(1));
        _ = session.DamageMonsterQuietly(1, 1_000_000, 3).ToList();
        session.Tick(4);
        Assert.DoesNotContain("", session.QuestFlags);
    }

    [Fact]
    public void A_named_rares_death_marks_it_on_the_map()
    {
        var s = Session([], monsters: [Foe(M + "BoneCultists/BoneCultists_Savage/BoneCultistSavageLANDMARK", 210, MonsterRarity.Rare), Foe(M + "Other", 215)]);
        Kill(s, 1, 1);
        Assert.DoesNotContain("G2_10_1RashidaDefeated", s.QuestFlags);
        Kill(s, 0, 20);
        Assert.Contains("G2_10_1RashidaDefeated", s.QuestFlags);
    }
}
