using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class ReflectionPoe2Tests : SharedState
{
    const uint Grant = Poe2StartingSkills.WeaponGrantedSkillId;
    static readonly byte[] Cast = Convert.FromHexString("01A500000001050400FF000000001400000000");
    static readonly byte[] Swap = Convert.FromHexString("00FE0001");

    static readonly Poe2Items.ItemType Blade = new("Metadata/Items/Weapons/TwoHandWeapons/TwoHandSwords/FourTwoHandSwordUnique3",
        2019, "Primordial Blade", 168880640, 2, 4, 90, 4959,
        ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Weapon", "Quality", "Sockets"],
        ItemClass: 15, Stance: 6, Weapon: new(64, 119, 800, 16, 700), Attack: new(280, 240), Wieldable: 8, ClassName: "Two Hand Sword",
        Implicits: [new("SwordImplicitBejewelledDummyStat1", 28411, [new("dummy_display_stat_bejewelled_base", 1, 1)])], RuneSockets: 2);

    static readonly Poe2Uniques.Unique Echo = new("Echo of Kalandra", 2584912558, Blade.Id, 54589, "Sword", 90,
        new(84, 84, 0), "weapon", null, false,
        [new("UniqueGrantsReflection1", 61743, [new("dummy_stat_display_nothing", 1, 1)], Implicit: true),
         new("SwordImplicitBejewelledDummyStat1", 28411, [new("dummy_display_stat_bejewelled_base", 1, 1)], Implicit: true),
         new("IterExsiliumSwordSkillGemLevel", 50460, [new("sword_skill_gem_level_+", 5, 10)]),
         new("UniqueLocalIncreasedPhysicalDamagePercent12", 8337, [new("local_physical_damage_+%", 150, 200)])]);

    static readonly Poe2Gems.Gem Reflection = new("Metadata/Items/Gems/SkillGemReflection", 5916, "Reflection", 1251456464,
        1488, 1490, 4, Poe2Gems.SkillKind, 1, 0, 0, 0, new(9957, "ReflectionPlayer", 318648693, "reflection", "Reflection",
            Minion: true, CastMs: 1000, Types: ["Spell", "AttackInPlace"]),
        [new(20, 29661, [60203], new(0, 0, [new(0, 0)], MinionLevel: 40))], Weapons: [3, 8]);

    static readonly Poe2Gems.Gem Perforate = new("Metadata/Items/Gems/SkillGemPerforate", 5359, "Perforate", 1269817526,
        1195, 1181, 4, Poe2Gems.SkillKind, 15, 50, 50, 0, new(9489, "PerforatePlayer", 3762652290, "perforate", "Perforate",
            CastMs: 1000, Types: ["Attack", "Melee", "Area", "Strike"]),
        [new(14, 20734, [26469, 26509, 26549, 26589, 26629, 26669], new(0, 0, [new(500, 0)], Mana: 18, AttackSpeed: 30)),
         new(19, 20739, [26474, 26514, 26554, 26594, 26634, 26674], new(0, 0, [new(3400, 0)], Mana: 27, AttackSpeed: 30))],
        Weapons: [3, 8]);

    static Dictionary<string, int> ManaAMinute(int mana) => new() { ["Mana"] = mana };
    static readonly string[] CycloneTypes = ["Attack", "Melee", "Area", "Movement", "Channel", "UsableWhileMoving"];
    static readonly Poe2Gems.Gem Cyclone = new("Metadata/Items/Gems/SkillGemCyclone", 5360, "Cyclone", 1234567,
        1196, 1182, 4, Poe2Gems.SkillKind, 15, 50, 50, 0, new(9490, "CyclonePlayer", 1234568, "cyclone", "Cyclone",
            CastMs: 1000, Types: CycloneTypes, Sets: [new("CyclonePlayer",
                ["is_area_damage", "attack_speed_modifiers_apply_to_over_time_cost", "channel_start_lock_cancelling_scales_with_attack_speed"],
                new Dictionary<string, int> { ["channel_start_lock_cancelling_of_attack_time_%"] = 230, ["movement_speed_+%_final_while_performing_action"] = -40 })]),
        [new(14, 20740, [26475], new(0, 0, [new(0, 24, Flags: Poe2Gems.HitFlags.Area)], AttackSpeed: 230) { PerMinute = ManaAMinute(1817) }),
         new(19, 20745, [26480], new(0, 0, [new(0, 24, Flags: Poe2Gems.HitFlags.Area)], AttackSpeed: 230) { PerMinute = ManaAMinute(2737) })],
        SkillTypes: CycloneTypes, Weapons: [3, 8]);

    // A strike and a two-hit attack with the clips of Engage (one contact) and Bloodied Blade (two), and Cyclone's: the
    // lengths, bands and contacts of player-clips.json (build 27491293). No released sword attack has two hits in gems.json: that gem is ours.
    static readonly string[] StrikeTypes = ["Attack", "Melee", "MeleeSingleTarget", "Area", "Strike"];
    static Poe2Gems.Gem SwordAttack(string effect, int attackSpeed, Poe2Gems.Hit[] hits, Poe2Gems.StatSet[]? sets = null) => Perforate with
    {
        Effect = Perforate.Effect with { Id = effect, Types = StrikeTypes, Sets = sets }, SkillTypes = StrikeTypes,
        Levels = [.. Perforate.Levels.Select(l => l with
        {
            Combat = l.Combat! with
            {
                Hits = hits, AttackSpeed = attackSpeed,
                Sets = sets is null ? null : [new(0, new Dictionary<string, int>(), new Dictionary<string, (int, int)>(), new Dictionary<string, int>())],
            },
        })],
    };

    static readonly Poe2Gems.Gem OneHit = SwordAttack("EngagePlayer", 10, [new(0, 0)]);
    static readonly Poe2Gems.Gem TwoHits = SwordAttack("TwoHitPlayer", -10, [new(0, 0), new(-5000, 0)]);

    static readonly Poe2PlayerClips SwordClips = Poe2PlayerClips.Parse("""
        {
          "animations": {"SwordEngage": [1071, false], "BloodiedBlade": [1063, false], "Cyclone": [1029, false]},
          "effects": {"EngagePlayer": "SwordEngage", "TwoHitPlayer": "BloodiedBlade", "CyclonePlayer": "Cyclone"},
          "stances": [["Claw",false,null],["Dagger",false,null],["Wand",false,null],["OneHandSword",false,null],["Bow",false,null],
                      ["Staff",false,null],["TwoHandSword",false,3]],
          "classes": {"Metadata/Characters/Int/IntFour": "IntFour.act"},
          "characters": {"IntFour.act": {"TwoHandSword": {"SwordEngage": 0, "BloodiedBlade": 1, "Cyclone": 2} } },
          "chains": [
            [[{"clip": "engage_01", "min_duration": 0.84}, {"clip": "engage_02", "max_duration": 0.84, "min_duration": 0.65}]],
            [[{"clip": "blood_01", "min_duration": 1.0}, {"clip": "blood_02", "max_duration": 1.0, "min_duration": 0.85}]],
            [[{"clip": "cyclone_01", "min_duration": 0.17}]]
          ],
          "clips": {
            "engage_01": {"length": 1000, "contact": [578]}, "engage_02": {"length": 750, "contact": [578]},
            "blood_01": {"length": 1250, "contact": [335, 898]}, "blood_02": {"length": 1000, "contact": [335, 898]},
            "cyclone_01": {"length": 766, "contact": [239]}
          }
        }
        """);

    static readonly uint AttackId = InstanceGemsPoe2.FirstGemSkillId;
    static readonly byte[] UseAttack = Convert.FromHexString($"01A500{AttackId:X8}0400FF000000000E00000000");
    static readonly byte[] ButtonUp = Convert.FromHexString("01AC00");
    static readonly byte[] KeyUp = Convert.FromHexString($"01AD00{AttackId:X8}00");

    readonly Poe2Uniques _previous = Poe2Uniques.Current;
    public ReflectionPoe2Tests() => Poe2Uniques.Current = new([Echo]);
    public override void Dispose()
    {
        Poe2Uniques.Current = _previous;
        base.Dispose();
    }

    static InstanceSessionPoe2 Enter(bool unique = true, bool attack = true, bool cyclone = false, Poe2Gems.Gem? copied = null,
        int targetX = 214, uint mana = 40, int life = 1000, Poe2Gems? table = null, int[]? gems = null,
        Func<int, int, bool>? walkable = null, bool boss = false, params (int X, int Y)[] others)
    {
        var sword = new SavedItem(3, 0, 0, Blade.Hash, 1, ItemLevel: 90);
        if (unique) sword = sword with
        {
            Rarity = (byte)ItemRarity.Unique, Name = [2584912558u], Implicits = [new(28411, [1]), new(61743, [1])],
            Mods = [new(50460, [5]), new(8337, [150])],
        };
        var gem = copied ?? (cyclone ? Cyclone : Perforate);
        table ??= new Poe2Gems([Reflection, gem], []);
        gems ??= attack ? [Poe2Gems.Encode(gem.Row, 14, 0)] : [];
        var player = new PlayerObjectPoe2(200, 200, 58, Mana: mana, ClassRow: 1, Skills: InstanceGemsPoe2.Skills(table, gems));
        var target = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(targetX, 200, (uint)life, MonsterObjectPoe2.BaseComponents));
        var session = new InstanceSessionPoe2(player, monsters: [target, .. others.Select(c => target with { Object = target.Object with { GridX = c.X, GridY = c.Y } })], random: new Random(1), gems: gems, gemTable: table,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Blade.Id] = Blade }, items: [sword], skillSlots: [(int)Grant], walkable: walkable);
        if (copied is not null) session.PlayerClips = SwordClips;
        if (boss) session.OverrideBoss(target.VarietyId, new() { Immobile = true, Phases = [new("one") { Moves = [] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static bool IsPacket(byte[] msg, ushort opcode, uint actor) => msg.Length >= 6 &&
        BinaryPrimitives.ReadUInt16BigEndian(msg) == opcode && BinaryPrimitives.ReadUInt32BigEndian(msg.AsSpan(2)) == actor;

    [Fact]
    public void Innate_supports_and_jewels_use_distinct_sockets_and_stay_with_the_item()
    {
        const uint ruby = 1074674360, support = 7654321;
        var gem = new Poe2Gems.Gem("Support", 4100, "Support", support, 3200, 3000, 1, Poe2Gems.SupportKind, 1, 0, 0, 0,
            new(1000, "Support", 42, null, null), [new(1, 500, [501]), new(2, 502, [503])]);
        var types = new Dictionary<string, Poe2Items.ItemType>
        {
            [Blade.Id] = Blade,
            ["Ruby"] = new("Ruby", 624, "Ruby", ruby, 1, 1, 20, 51176, ["Base", "LocalStats", "Mods"], ClassName: "Jewel"),
            [gem.Id] = new(gem.Id, gem.Row, gem.Name, gem.Hash, 1, 1, 1, 9450, ["Base", "SkillGem", "Quality"]),
        };
        InstanceSessionPoe2 Load(IEnumerable<SavedItem> items)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 40, ClassRow: 1),
                itemTypes: types, items: items, gemTable: new([Reflection, gem], []));
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return session;
        }
        static byte[] Click(bool place, uint id, byte grant = 0, uint socket = 0) => Convert.FromHexString(
            place == Poe2Build.Is100
                ? $"00390000000003{id:X8}{socket:X8}{grant:X2}7F7F" : $"00380000000003{id:X8}{socket:X8}00{grant:X2}7F7F");
        var first = Load([new(3, 0, 0, Blade.Hash, 1, Rarity: 3, Name: [2584912558u], Craft: new(Sockets: [ruby, 0], Foresight: 7)),
            new(1, 0, 0, support, 1, GemExperience: 2)]);
        uint id = first.Weapon1.Single().Id;
        Assert.Empty(first.Handle(Click(false, id), 0));
        Assert.Null(first.Held);
        first.Handle(Convert.FromHexString("002A000000000100000001000000"), 0);
        Assert.Empty(first.Handle(Click(true, id, 1), 0));
        Assert.Empty(first.Handle(Click(true, id, 0, 5), 0));
        Assert.Equal(7u, first.Weapon1.Single().Item.Foresight);
        Assert.NotEmpty(first.Handle(Click(true, id), 0));
        Assert.Equal(0u, first.Weapon1.Single().Item.Foresight);                // a support is a change: Hinekora's Lock is gone
        Assert.Null(first.Held);
        Assert.Equal(502u, Assert.Single(first.PlayerSkills.Single(s => s.Id == Grant).Supports!).EffectsPerLevelRow);
        Assert.Empty(first.Gems);
        var next = Load(System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(first.SavedItems))!);
        var sword = next.Weapon1.Single();
        Assert.Equal(ruby, sword.Item.Sockets[0].Gem!.TypeHash);
        Assert.Equal(support, sword.Item.InherentSkill!.Sockets[0].Gem!.TypeHash);
        Assert.Equal(502u, Assert.Single(next.PlayerSkills.Single(s => s.Id == Grant).Supports!).EffectsPerLevelRow);
        Assert.NotEmpty(next.Handle(Click(false, sword.Id), 0));
        Assert.Equal((support, 2), (next.Held!.Item.TypeHash, next.Held!.Item.GemExperience));
        Assert.Null(next.PlayerSkills.Single(s => s.Id == Grant).Supports);
        Assert.Equal(ruby, next.Weapon1.Single().Item.Sockets[0].Gem!.TypeHash);
    }

    // One session whose data lacks the support as an item or as a gem, or has another gem for Reflection.
    [Theory]
    [InlineData("item type")]
    [InlineData("gem")]
    [InlineData("granted skill")]
    public void A_support_of_the_inherent_skill_that_the_data_does_not_have_comes_back_in_its_socket(string gap)
    {
        const uint support = 7654321, other = 7654323;
        static Poe2Gems.Gem Gem(string id, int row, uint hash) => new(id, row, id, hash, row, row, 1, Poe2Gems.SupportKind, 1, 0, 0, 0,
            new(row, id, hash + 100, null, null), [new(1, (uint)row, [501]), new(2, (uint)row + 1, [503])]);
        Poe2Gems.Gem lost = Gem("Support", 4100, support), second = Gem("Other", 4200, other);
        InstanceSessionPoe2 Load(IEnumerable<SavedItem> items, string? without = null)
        {
            var types = new[] { lost, second }.Where(g => without != "item type" || g != lost)
                .Select(g => new Poe2Items.ItemType(g.Id, g.Row, g.Name, g.Hash, 1, 1, 1, 9450, ["Base", "SkillGem", "Quality"])).Append(Blade);
            var grant = without == "granted skill" ? Reflection with { Effect = Reflection.Effect with { Id = "AnotherPlayer" } } : Reflection;
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 40, ClassRow: 1), itemTypes: types.ToDictionary(t => t.Id),
                items: items, gemTable: new(without == "gem" ? [grant, second] : [grant, lost, second], []));
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return session;
        }
        var saved = new SavedItem(0, 0, 0, support, 1, GemExperience: 2, Craft: new(Quality: 7));
        var first = Load([new(3, 0, 0, Blade.Hash, 1, Rarity: 3, Name: [2584912558u],
            Craft: new(InherentSupports: new Dictionary<int, SavedItem> { [2] = saved })), new(1, 0, 0, other, 1)], gap);
        first.Handle(Convert.FromHexString("002A000000000100000001000000"), 0);
        Assert.NotNull(first.Held);
        uint id = first.Weapon1.Single().Id;
        Assert.Empty(first.Handle(Convert.FromHexString(Poe2Build.Is100 ? $"00390000000003{id:X8}00000002007F7F" : $"00380000000003{id:X8}0000000200007F7F"), 0));
        var kept = Assert.Single(first.SavedItems.Single(i => i.InventoryId == 3).Craft!.InherentSupports!);
        Assert.Equal(2, kept.Key);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(saved), System.Text.Json.JsonSerializer.Serialize(kept.Value with { InventoryId = 0 }));   // a gem type without its gem lies in the socket as one, the others as saved

        var sockets = Load(System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(first.SavedItems))!)
            .Weapon1.Single().Item.InherentSkill!.Sockets;
        Assert.Equal((support, 2, (byte)7), (sockets[2].Gem!.TypeHash, sockets[2].Gem!.GemExperience, sockets[2].Gem!.Quality));
        Assert.Single(sockets, s => s.Gem is not null);
    }

    // 1.0's 0x61 with the weapon, its granted skill 0 and no chosen socket: the support goes into the first empty one.
    [Fact]
    public void A_support_gem_is_cut_into_the_inherent_skill()
    {
        const uint support = 7654321, uncut = 7654322;
        var gem = new Poe2Gems.Gem("Support", 4100, "Support", support, 3200, 3000, 1, Poe2Gems.SupportKind, 1, 0, 0, 0,
            new(1000, "Support", 42, null, null), [new(1, 500, [501])]);
        var types = new Dictionary<string, Poe2Items.ItemType>
        {
            [Blade.Id] = Blade,
            [gem.Id] = new(gem.Id, gem.Row, gem.Name, gem.Hash, 1, 1, 1, 9450, ["Base", "SkillGem", "Quality"]),
            ["Uncut"] = new("Uncut", 4922, "Uncut", uncut, 1, 1, 1, 16301, ["Base", "Usable", "Stack"], 10),
        };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 40, ClassRow: 1), itemTypes: types,
            items: [new(3, 0, 0, Blade.Hash, 1, Rarity: 3, Name: [2584912558u]), new(1, 0, 0, uncut, 1)],
            gemTable: new([Reflection, gem], [new("Uncut", 4922, "Uncut", uncut, 1, Poe2Gems.SupportKind)]));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);

        Assert.NotEmpty(session.Handle(Convert.FromHexString("006100" + support.ToString("X8") + "00000001"
            + session.MainInventory.Single().Id.ToString("X8") + "00000003" + session.Weapon1.Single().Id.ToString("X8") + "00FF"), 0));

        Assert.Empty(session.MainInventory);
        Assert.Equal(support, session.Weapon1.Single().Item.InherentSkill!.Sockets[0].Gem!.TypeHash);
    }

    static uint Summon(InstanceSessionPoe2 session)
    {
        var start = session.Handle(Cast, 0);
        Assert.Contains(start, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.PlayerId));
        session.Tick(0.99);
        Assert.Null(session.ReflectionId);
        var created = session.Tick(1.01);
        uint actor = Assert.IsType<uint>(session.ReflectionId);
        Assert.NotEqual(session.PlayerId, actor);
        Assert.NotEqual(session.MonsterId(0), actor);
        Assert.Contains(created, m => IsPacket(m, InstanceProtocolPoe2.CreateObjectId, actor));
        Assert.Contains(created, m => m.SequenceEqual(InstanceSkillsPoe2.WeaponRecords(actor, (16, InstanceSkillsPoe2.NoWeaponType), (InstanceSkillsPoe2.UnarmedType, InstanceSkillsPoe2.NoWeaponType), (InstanceSkillsPoe2.NoWeaponType, InstanceSkillsPoe2.NoWeaponType))));
        return actor;
    }

    [Fact]
    public void The_copy_is_put_beside_the_player_when_he_is_put_elsewhere()
    {
        var session = Enter();
        uint actor = Summon(session);

        session.Arrange("tp", 1.5, "600", "600");

        var put = Assert.Single(session.Tick(1.53), m => IsPacket(m, InstanceMovementPoe2.TeleportId, actor));
        Assert.InRange(BinaryPrimitives.ReadInt32BigEndian(put.AsSpan(13)), 570, 630);
        Assert.InRange(BinaryPrimitives.ReadInt32BigEndian(put.AsSpan(17)), 570, 630);
    }

    [Fact]
    public void Fresh_Echo_drops_and_chance_orb_results_show_the_inherent_skill_as_soon_as_identified()
    {
        var gem = new Poe2Items.ItemType(Reflection.Id, Reflection.Row, Reflection.Name, Reflection.Hash, 1, 1, 1,
            44893, ["Base", "SkillGem", "Quality", "Sockets"]);
        var types = new Dictionary<string, Poe2Items.ItemType> { [Blade.Id] = Blade, [gem.Id] = gem };
        var uniques = new Poe2Uniques([Echo]);
        var pool = uniques.DropPool(types);
        var drop = Assert.IsType<Item>(pool.Create(Assert.Single(pool.Drops), 90, new Random(1)));
        Assert.False(drop.Identified);
        Assert.Equal((drop with { InherentSkill = null }).Wire(), drop.Wire());
        var identified = Assert.IsType<Item>(Poe2Currency.Identify(drop));
        var chanced = Assert.IsType<Item>(uniques.ChanceUnique(Blade, types, new Random(2), 90));
        foreach (var sword in new[] { identified, chanced })
        {
            Assert.True(sword.Identified);
            var nested = Assert.IsType<Item>(sword.InherentSkill);
            Assert.Equal((Reflection.Hash, gem.VisualIdentity, Reflection.ItemExperience(20)),
                (nested.TypeHash, nested.VisualIdentity, nested.GemExperience));
            Assert.Equal(5, nested.Sockets.Count);
            Assert.All(nested.Sockets, socket => Assert.Equal(new ItemSocket(Poe2Items.SupportSocketColour), socket));
            Assert.NotEqual(-1, sword.Wire().AsSpan().IndexOf(nested.Payload()));
        }
    }

    [Fact]
    public void Echo_grants_level_twenty_Reflection_without_any_slotted_gem()
    {
        var session = Enter(attack: false);
        Assert.Empty(session.Gems);
        Assert.Empty(session.SkillSlots);
        var grant = Assert.Single(session.PlayerSkills, skill => skill.Id == Grant);
        Assert.Equal((29661u, 60203u), (grant.EffectsPerLevelRow, grant.StatSetsPerLevelRow));
        Assert.True(grant.Minion);
        var nested = Assert.IsType<Item>(session.Weapon1.Single().Item.InherentSkill);
        Assert.Equal(Reflection.Hash, nested.TypeHash);
        Assert.Equal(Reflection.ItemExperience(20), nested.GemExperience);
        uint actor = Summon(session);
        Assert.DoesNotContain(session.Tick(1.35), m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.Equal(1000, session.MonsterLife(0));
    }

    [Fact]
    public void Reflection_uses_the_equipped_Perforate_level_and_spends_the_owners_mana_at_swing_start()
    {
        var session = Enter();
        int mana = session.PlayerMana;
        uint actor = Summon(session);
        var swing = session.Tick(1.85);
        Assert.Contains(swing, m => m.SequenceEqual(InstanceSkillsPoe2.ActionStarted(actor, 209, 200, 214, 200,
            InstanceGemsPoe2.FirstGemSkillId, 0x400, session.MonsterId(0))));
        Assert.Equal(mana - 27, session.PlayerMana);
        Assert.Equal(1000, session.MonsterLife(0));
        Assert.Contains(session.Tick(2.35), m => IsPacket(m, InstanceSkillsPoe2.ActionHitId, actor));
        // Perforate level 14 + 5 from Echo, 134% of the weapon's 160–298 at first contact.
        Assert.InRange(1000 - session.MonsterLife(0), 214, 399);
    }

    // Seething Metal (gems.json, build 27491293) is a spirit gem for swords only: Echo's +5 to sword skill gems raises it too.
    static readonly Poe2Gems.Gem SeethingMetal = new("Metadata/Items/Gems/SkillGemSeethingMetal", 5647, "Seething Metal", 1879732355,
        1277, 1280, 4, Poe2Gems.SpiritKind, 10, 50, 50, 0, new(671, "SeethingMetalReservationPlayer", 500893952, "seething_metal", "Seething Metal",
            Types: ["OngoingSkill", "HasReservation", "Buff", "Persistent", "Attack"]),
        [new(14, 24095, [30953], new(0, 0, [new(0, 0)])), new(19, 24100, [30958], new(0, 0, [new(0, 0)]))], Weapons: [3, 8]);

    [Theory]
    [InlineData(true, true, 24100u, 30958u)]
    [InlineData(false, true, 24095u, 30953u)] // the plain sword adds no levels
    [InlineData(true, false, 24095u, 30953u)] // a gem for any weapon gets none
    public void Echo_raises_a_spirit_gem_for_swords_only(bool echo, bool swordsOnly, uint effectRow, uint statRow)
    {
        var session = Enter(unique: echo, copied: swordsOnly ? SeethingMetal : SeethingMetal with { Weapons = null });
        var skill = Assert.Single(session.PlayerSkills, s => s.Id == AttackId);
        Assert.Equal((effectRow, statRow), (skill.EffectsPerLevelRow, skill.StatSetsPerLevelRow));
        Assert.Equal(Poe2Gems.Encode(SeethingMetal.Row, 14, 0), Assert.Single(session.Gems));
    }

    // Ticks every millisecond and gives when each of the actor's hits went out (ms after the start) and the damage it did.
    // Nothing is paid meanwhile: the mana only regenerates.
    static List<(int At, int Damage)> Contacts(InstanceSessionPoe2 session, uint actor, double start, int milliseconds, int from = 1)
    {
        var contacts = new List<(int, int)>();
        for (int ms = from; ms <= milliseconds; ms++)
        {
            int before = session.MonsterLife(0), mana = session.PlayerMana;
            var sent = session.Tick(start + ms / 1000.0);
            Assert.True(session.PlayerMana >= mana, $"{mana - session.PlayerMana} mana paid at {ms} ms");
            Assert.DoesNotContain(sent, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
            int hits = sent.Count(m => IsPacket(m, InstanceSkillsPoe2.ActionHitId, actor));
            Assert.InRange(hits, 0, 1);
            if (hits == 1) contacts.Add((ms, before - session.MonsterLife(0)));
        }
        return contacts;
    }

    // The copy's first swing: it starts with the tick at 1.85 and pays then.
    const double SwingAt = 1.85;
    static uint Swing(InstanceSessionPoe2 session, double? recastAt = null, int cost = 27)
    {
        uint actor = Summon(session);
        if (recastAt is { } recast) session.Handle(Cast, recast);
        int mana = session.PlayerMana;
        Assert.Single(session.Tick(SwingAt), m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.Equal(mana - cost, session.PlayerMana);
        return actor;
    }

    // The 800 ms sword at +10% takes 727.3 ms: Engage's 750 ms clip has its contact at 578, so 560.5 ms. At -10% it takes
    // 888.9 ms: Bloodied Blade's 1000 ms clip has them at 335 and 898, so 297.8 and 798.2 ms. The owner's Cyclone strikes
    // at the middle of its 242.4 ms stroke, not at its clip's contact (75.6 ms), and so does the copy's.
    [Theory]
    [InlineData("strike", 27, 720, new[] { 561 })]
    [InlineData("two hits", 27, 880, new[] { 298, 799 })]
    [InlineData("cyclone", 11, 240, new[] { 122 })]
    public void Each_hit_of_the_copy_lands_at_the_contact_of_the_owners_own_attack_for_one_payment(string attack, int cost, int swing, int[] at)
    {
        var gem = attack switch { "strike" => OneHit, "two hits" => TwoHits, _ => Cyclone };
        var session = Enter(copied: gem, mana: 100);
        var copy = Contacts(session, Swing(session, cost: cost), SwingAt, swing);
        Assert.Equal(at, copy.Select(c => c.At));

        // The second hit does half of the first one's 160-298.
        Assert.InRange(copy[0].Damage, 160, 298);
        if (copy.Count == 2) Assert.InRange(copy[1].Damage, 80, 149);

        var own = Enter(copied: gem, targetX: 203, mana: 100);
        own.Handle(Convert.FromHexString($"01A500{AttackId:X8}0400FF08{own.MonsterId(0):X8}000000CB000000C8"), 0);
        own.Handle(ButtonUp, 0);
        Assert.Equal(at, Contacts(own, own.PlayerId, 0, swing).Select(c => c.At));
    }

    [Theory]
    [InlineData("dismissed")]
    [InlineData("replaced")]
    [InlineData("target dead")]
    [InlineData("target out of range")]
    [InlineData("target away")]
    public void The_copys_second_contact_checks_the_copy_and_its_target_again(string change)
    {
        var session = Enter(copied: TwoHits, mana: 100, boss: change == "target away");
        // A second cast takes a second: this one's copy replaces the first 700 ms into its swing.
        uint actor = Swing(session, change == "replaced" ? SwingAt - 0.3 : null);
        Assert.Equal([298], Contacts(session, actor, SwingAt, 700).Select(c => c.At));

        double now = SwingAt + 0.7;
        if (change == "dismissed") session.Handle(Swap, now);
        else if (change == "replaced") Assert.NotEqual(actor, Assert.IsType<uint>(session.ReflectionId));
        else if (change == "target dead") Assert.NotEmpty(session.DamageMonsterQuietly(0, 10_000, now).ToList());
        else if (change == "target away") session.MakeUntargetable(0, 1, now);
        else session.MonsterWalkOf(0).Place((260, 200), now);

        int life = session.MonsterLife(0);
        Assert.Empty(Contacts(session, actor, SwingAt, 880, from: 701));
        Assert.Equal(life, session.MonsterLife(0));
    }

    [Fact]
    public void The_copys_damage_is_the_hits_when_the_main_stat_set_deals_none()
    {
        // Sandblast: its first stat set deals no damage and its hit has the multiplier (-7500 at level 14).
        var sandblast = SwordAttack("EngagePlayer", 10, [new(-7500, 0)],
            [new("SandblastPlayer", ["base_deal_no_damage"], new Dictionary<string, int>())]);
        var session = Enter(copied: sandblast, mana: 100);
        var hit = Assert.Single(Contacts(session, Swing(session), SwingAt, 720));
        Assert.InRange(hit.Damage, 40, 75);
    }

    // CyclonePlayer at level 19 (gems.json, build 27491293): 2737 mana a minute, 11.06 for a stroke of 242.4 ms. Without a least time,
    // whose cost must be there before a channel starts.
    static readonly Poe2Gems.Gem CostlyCyclone = Cyclone with
    {
        Effect = Cyclone.Effect with { Sets = [new("CyclonePlayer", ["is_area_damage"], new Dictionary<string, int>())] },
    };

    [Fact]
    public void The_copys_Cyclone_pays_its_mana_a_minute_by_the_stroke()
    {
        var session = Enter(copied: CostlyCyclone, mana: 100);
        Swing(session, cost: 11);
        // One action for the whole channel, and a payment for each stroke of it.
        int mana = session.PlayerMana, starts = 0, strokes = 0;
        for (double t = SwingAt + 0.01; t < SwingAt + 0.7; t += 0.01)
        {
            int had = session.PlayerMana;
            starts += session.Tick(t).Count(m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.ReflectionId!.Value));
            if (had - session.PlayerMana is > 0 and var paid) { strokes++; Assert.InRange(paid, 10, 12); }
        }
        Assert.Equal((0, 2), (starts, strokes));      // at 242 and 485 ms
        Assert.InRange(mana - session.PlayerMana, 2 * 11 - 3, 2 * 11 + 1);      // it regains a little
    }

    [Fact]
    public void The_copys_Cyclone_stops_without_the_mana_for_a_stroke()
    {
        var session = Enter(copied: CostlyCyclone);
        uint actor = Summon(session);
        session.SetPools(mana: 15);
        Assert.Single(session.Tick(SwingAt), m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.InRange(session.PlayerMana, 4, 7);       // 11 paid, a little regained
        var sent = new List<byte[]>();
        for (double t = SwingAt + 0.01; t < SwingAt + 0.7; t += 0.01) sent.AddRange(session.Tick(t));
        AssertSingleFinish(sent, actor);
        Assert.DoesNotContain(sent, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.InRange(session.PlayerMana, 4, 10);
    }

    static void AssertSingleFinish(IEnumerable<byte[]> messages, uint actor)
    {
        var finish = Assert.Single(messages, m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, actor));
        // The player's actions are numbered; the clone's are not.
        Assert.Equal($"01CC{actor:X8}00000000000000{(actor == InstanceSessionPoe2.DefaultPlayerId ? "8001" : "FFFF")}00", Convert.ToHexString(finish));
    }

    [Fact]
    public void Tapping_Cyclone_finishes_once_even_if_the_key_release_also_arrives()
    {
        var session = Enter(cyclone: true);
        var start = session.Handle(UseAttack, 0);
        Assert.Single(start, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.PlayerId));
        Assert.DoesNotContain(start, m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, session.PlayerId));
        var released = session.Handle(ButtonUp, 0.01);
        Assert.Null(session.HeldSkillId);
        Assert.DoesNotContain(released.Concat(session.Tick(0.10)), m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, session.PlayerId));
        AssertSingleFinish(session.Tick(1), session.PlayerId);
        Assert.DoesNotContain(session.Handle(KeyUp, 1.01).Concat(session.Tick(2)),
            m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, session.PlayerId));
    }

    [Fact]
    public void Holding_Cyclone_repeats_without_restarting_and_only_its_own_key_ends_it()
    {
        var session = Enter(cyclone: true);
        int mana = session.PlayerMana;
        var start = session.Handle(UseAttack, 0);
        Assert.Equal(mana, session.PlayerMana);   // it pays by its time: level 14 + 5 from Echo, 2737 mana a minute
        var otherKey = session.Handle(Convert.FromHexString($"01AD00{Grant:X8}00"), 0.1);
        var repeat = session.Tick(0.35);
        Assert.Equal(AttackId, session.HeldSkillId);
        Assert.True(session.PlayerMana < mana - 11);
        Assert.Equal((ushort)0x8001, session.HeldSequence);   // the repeat goes on in the action the client has
        var held = start.Concat(otherKey).Concat(repeat);
        Assert.Single(held, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.PlayerId));
        Assert.DoesNotContain(held, m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, session.PlayerId));
        var released = session.Handle(KeyUp, 0.36);
        Assert.Null(session.HeldSkillId);
        var after = released.Concat(session.Handle(ButtonUp, 0.37)).Concat(session.Tick(1.36)).Concat(session.Tick(2));
        AssertSingleFinish(after, session.PlayerId);
        Assert.DoesNotContain(after, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.PlayerId));
    }

    [Fact]
    public void A_held_Cyclone_slows_the_walk_until_its_channel_is_finished()
    {
        if (!Poe2Build.Is100) return;
        var session = Enter(cyclone: true, targetX: 400);
        session.Handle(Convert.FromHexString("00630080B400000000"), 0);   // east
        session.SetPools(mana: 60);     // the channel's cost for a second; filled up again halfway
        session.Handle(UseAttack, 0);
        // The client's one action at 60 % (1.0 0x141c21c50; no acceleration: at once), through several spins of 242 ms.
        for (double t = 0.05; t < 0.99; t += 0.05) session.Tick(t);
        Assert.Equal(200 + (int)(0.5 + 37 * 0.6), session.Walk.Cell(1).X);
        session.Handle(Convert.FromHexString("0063000080B4000000"), 1);   // a turn does not end it
        session.SetPools(mana: 60);
        var turned = session.Walk.Cell(1);
        for (double t = 1.05; t < 1.99; t += 0.05) session.Tick(t);
        var before = session.Walk.Cell(2);
        Assert.InRange(Distance(turned, before), 21, 23.5);
        AssertSingleFinish(session.Handle(KeyUp, 2), session.PlayerId);   // its first spin is over: finished at once
        Assert.InRange(Distance(before, session.Walk.Cell(3)), 36, 38.5);

        static double Distance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    }

    // One channel as the owner's: started once, its strokes 242.4 ms apart, ended once when no target is left, and not before the
    // least time of its set (230% of a stroke in gems.json).
    [Fact]
    public void The_copys_Cyclone_is_one_channel_until_no_target_is_left()
    {
        var session = Enter(copied: Cyclone, mana: 1000);
        uint actor = Swing(session, cost: 11);
        var sent = new List<byte[]>();
        for (int ms = 1; ms <= 600; ms++) sent.AddRange(session.Tick(SwingAt + ms / 1000.0));
        Assert.DoesNotContain(sent, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor) || IsPacket(m, InstanceSkillsPoe2.FinishChannelId, actor));
        Assert.Equal(2, sent.Count(m => IsPacket(m, InstanceSkillsPoe2.ActionHitId, actor)));   // at 0.12 and 0.36 s
        Assert.NotEmpty(session.DamageMonsterQuietly(0, 10_000, SwingAt + 0.6).ToList());
        var end = Enumerable.Range(601, 900).SelectMany(ms => session.Tick(SwingAt + ms / 1000.0)).ToList();
        AssertSingleFinish(end, actor);
        Assert.DoesNotContain(end, m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, session.PlayerId));

        // Its target dies in the first stroke: 2.3 strokes all the same.
        var brief = Enter(copied: Cyclone, mana: 1000);
        uint other = Swing(brief, cost: 11);
        Assert.NotEmpty(brief.DamageMonsterQuietly(0, 10_000, SwingAt + 0.01).ToList());
        int ends = Enumerable.Range(11, 1000).First(ms => brief.Tick(SwingAt + ms / 1000.0).Any(m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, other)));
        Assert.InRange(ends, 557, 660);   // it looks again every tenth of a second
    }

    [Fact]
    public void A_stroke_of_the_copys_Cyclone_hits_all_round_it_for_one_payment()
    {
        // A row of monsters through the edge of its radius of 25 units.
        var session = Enter(cyclone: true, mana: 1000, others: [.. Enumerable.Range(15, 20).Select(d => (209, 200 + d))]);
        int mana = session.PlayerMana;
        uint actor = Swing(session, cost: 11);
        bool[] inside = [.. Enumerable.Range(0, 21).Select(i => session.InArea(i, (209, 200), 25 * 10 / InstanceSessionPoe2.UnitsPerCell, SwingAt))];
        Assert.InRange(inside.Count(i => i), 8, 18);   // its edge is among them
        var sent = Enumerable.Range(1, 200).SelectMany(ms => session.Tick(SwingAt + ms / 1000.0)).ToList();
        Assert.Equal(inside.Count(i => i), sent.Count(m => IsPacket(m, InstanceSkillsPoe2.ActionHitId, actor)));
        Assert.Equal(inside, Enumerable.Range(0, 21).Select(i => session.MonsterLife(i) < 1000));
        Assert.InRange(session.PlayerMana, mana - 11, mana);
    }

    [Fact]
    public void The_copy_keeps_the_cooldown_of_the_attack_it_copies()
    {
        int Starts(int cooldownMs)
        {
            var gem = OneHit with { Levels = [.. OneHit.Levels.Select(l => l with { Combat = l.Combat! with { CooldownMs = cooldownMs } })] };
            var session = Enter(copied: gem, mana: 1000);
            uint actor = Summon(session);
            return Enumerable.Range(1020, 4500).Sum(ms => session.Tick(ms / 1000.0).Count(m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor)));
        }
        Assert.Equal(1, Starts(4400));
        Assert.True(Starts(0) >= 2);
    }

    // Eviscerate's need: without a Frenzy Charge the copy does not begin, and nothing is paid.
    [Fact]
    public void The_copy_waits_for_the_charge_an_attack_needs()
    {
        if (!Poe2Build.Is100) return;
        var gem = SwordAttack("EngagePlayer", 10, [new(0, 0)], [new("EngagePlayer", [], new Dictionary<string, int> { ["active_skill_requires_X_frenzy_charges"] = 1 })]);
        var session = Enter(copied: gem, mana: 1000);
        uint actor = Summon(session);
        int mana = session.PlayerMana;
        bool Starts(int from, int milliseconds) => Enumerable.Range(from, milliseconds).Any(ms => session.Tick(ms / 1000.0).Any(m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor)));
        Assert.False(Starts(1020, 2000));
        Assert.True(session.PlayerMana >= mana);
        session.GainCharges(ChargeTypePoe2.Frenzy, 1, 3.02);
        Assert.True(Starts(3021, 500));
    }

    [Fact]
    public void The_copy_uses_no_channelled_attack_but_Cyclone()
    {
        var plunge = Cyclone with { Effect = Cyclone.Effect with { Id = "BladePlungePlayer" } };
        var session = Enter(copied: plunge, mana: 1000);
        uint actor = Summon(session);
        Assert.DoesNotContain(Enumerable.Range(1020, 2000).SelectMany(ms => session.Tick(ms / 1000.0)), m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
    }

    // A gem table that lacks the support (an older or half-made gems.json) does not take it out of the sword.
    [Fact]
    public void A_support_the_gem_table_does_not_have_stays_in_the_sword()
    {
        const uint support = 7654321;
        var types = new Dictionary<string, Poe2Items.ItemType>
        {
            [Blade.Id] = Blade, ["Support"] = new("Support", 4100, "Support", support, 1, 1, 1, 9450, ["Base", "SkillGem", "Quality"]),
        };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 40, ClassRow: 1), itemTypes: types, gemTable: new([Reflection], []),
            items: [new(3, 0, 0, Blade.Hash, 1, Rarity: 3, Name: [2584912558u], Craft: new(InherentSupports: new Dictionary<int, SavedItem> { [0] = new(0, 0, 0, support, 1, GemExperience: 2) }))]);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        Assert.Equal(support, session.Weapon1.Single().Item.InherentSkill!.Sockets[0].Unresolved!.TypeHash);
        Assert.Equal(support, session.SavedItems.Single(i => i.TypeHash == Blade.Hash).Craft!.InherentSupports![0].TypeHash);
        Assert.Null(session.PlayerSkills.Single(s => s.Id == Grant).Supports);
    }

    // What a copy (or the player) does from one millisecond to another after SwingAt, every <step> ms: its action starts and
    // channel finishes, its hits, and the mana paid.
    static string Play(InstanceSessionPoe2 session, uint actor, int from, int to, int step = 1, double start = SwingAt)
    {
        var log = new List<string>();
        for (int ms = from; ms <= to; ms += step)
        {
            int mana = session.PlayerMana;
            var sent = session.Tick(start + ms / 1000.0);
            foreach (var m in sent)
                if (IsPacket(m, InstanceSkillsPoe2.FinishChannelId, actor)) log.Add($"{ms} finish");
                else if (IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor)) log.Add($"{ms} start");
                else if (IsPacket(m, InstanceSkillsPoe2.ActionHitId, actor)) log.Add($"{ms} hit");
            if (session.PlayerMana < mana) log.Add($"{ms} pay {mana - session.PlayerMana}");
        }
        return string.Join(", ", log);
    }

    [Fact]
    public void The_copy_does_not_start_a_channel_on_an_absent_boss_and_resumes_when_it_returns()
    {
        var session = Enter(cyclone: true, boss: true);
        uint actor = Summon(session);
        session.MakeUntargetable(0, 1, SwingAt);
        Assert.Empty(Play(session, actor, 0, 999));
        Assert.Contains("start", Play(session, actor, 1000, 1500));
    }

    [Fact]
    public void An_intermission_during_the_copys_swing_cancels_contact_and_ends_the_channel_after_its_minimum()
    {
        var session = Enter(cyclone: true, boss: true);
        uint actor = Summon(session);
        Assert.Equal("0 start, 0 pay 11", Play(session, actor, 0, 50));
        session.MakeUntargetable(0, 3, SwingAt + .05);
        Assert.Equal("558 finish", Play(session, actor, 51, 1300));
    }

    // The 800 ms sword at +230% makes a stroke of 242.4 ms, which costs 2737 / 60 * 0.2424 = 11.06 mana and strikes at its
    // middle. 230% of a stroke's time, 557.6 ms, is the least a channel lasts: its third stroke is the first that may be its last.
    [Fact]
    public void The_copys_Cyclone_is_one_channel_paid_and_striking_every_stroke_while_its_target_stays()
    {
        var session = Enter(cyclone: true, life: 100_000);
        uint actor = Summon(session);
        Assert.Equal("0 start, 0 pay 11, 122 hit, 243 pay 11, 364 hit, 485 pay 11, 607 hit, 728 pay 11, 849 hit, 970 pay 11, 1091 hit, 1213 pay 11",
            Play(session, actor, 0, 1300));
    }

    // No target at the end of a stroke: no further stroke is paid, and the channel ends then, or at its least time (557.6 ms).
    [Theory]
    [InlineData("dead", 300, "0 start, 0 pay 11, 122 hit, 243 pay 11", "558 finish")]
    [InlineData("gone", 300, "0 start, 0 pay 11, 122 hit, 243 pay 11", "558 finish")]
    [InlineData("out of reach", 300, "0 start, 0 pay 11, 122 hit, 243 pay 11", "558 finish")]
    [InlineData("behind the wall", 300, "0 start, 0 pay 11, 122 hit, 243 pay 11", "558 finish")]
    [InlineData("dead", 800, "0 start, 0 pay 11, 122 hit, 243 pay 11, 364 hit, 485 pay 11, 607 hit, 728 pay 11", "970 finish")]
    [InlineData("gone", 800, "0 start, 0 pay 11, 122 hit, 243 pay 11, 364 hit, 485 pay 11, 607 hit, 728 pay 11", "970 finish")]
    public void The_copys_Cyclone_ends_with_the_stroke_its_target_is_lost_in_but_not_before_its_minimum(string how, int at, string before, string after)
    {
        // A wall south of the line between the copy at 209, 200 and its target.
        var session = Enter(cyclone: true, life: 100_000, walkable: (x, y) => x != 212 || y is < 201 or > 206);
        uint actor = Summon(session);
        Assert.Equal(before, Play(session, actor, 0, at));
        double now = SwingAt + at / 1000.0;
        if (how == "dead") Assert.NotEmpty(session.DamageMonsterQuietly(0, 200_000, now).ToList());
        else session.MonsterWalkOf(0).Place(how switch { "gone" => (260, 200), "out of reach" => (240, 200), _ => (214, 204) }, now);
        int life = session.MonsterLife(0);
        // It walks to a target it still sees and starts again there.
        Assert.Equal(after, Play(session, actor, at + 1, how is "dead" or "gone" ? 2000 : 590));
        Assert.Equal(life, session.MonsterLife(0));
    }

    [Theory]
    [InlineData("swap", 100, "0 start, 0 pay 11")]
    [InlineData("swap", 300, "0 start, 0 pay 11, 122 hit, 243 pay 11")]
    [InlineData("recast", 300, "0 start, 0 pay 11, 122 hit, 243 pay 11")]
    public void Dismissing_the_copy_finishes_its_Cyclone_once_and_nothing_more_is_paid_or_struck(string how, int at, string before)
    {
        var session = Enter(cyclone: true, life: 100_000);
        uint actor = Summon(session);
        double now = SwingAt + at / 1000.0;
        // The second cast takes a second and its copy replaces this one.
        if (how == "recast") session.Handle(Cast, now - 0.9995);
        Assert.Equal(before, Play(session, actor, 0, at));
        int life = session.MonsterLife(0), mana = session.PlayerMana;
        var dismissed = how == "swap" ? session.Handle(Swap, now) : session.Tick(now + 0.001);
        AssertSingleFinish(dismissed, actor);
        Assert.NotEqual(actor, session.ReflectionId);
        // The next copy rises before it acts: 0.81 s with its entrance on 1.0, less on 0.5.5.
        Assert.Equal("", Play(session, actor, at + 2, at + (int)(1000 * InstanceSessionPoe2.MinionRiseSeconds) - 5));
        Assert.Equal(life, session.MonsterLife(0));
        Assert.True(session.PlayerMana >= mana);
    }

    [Fact]
    public void A_copy_with_another_attack_ends_its_Cyclone_after_the_minimum_and_uses_that()
    {
        var session = Enter(life: 100_000, table: new([Reflection, Cyclone, Perforate], []),
            gems: [Poe2Gems.Encode(Cyclone.Row, 14, 0), Poe2Gems.Encode(Perforate.Row, 14, 1)]);
        uint actor = Summon(session);
        Assert.Equal("0 start, 0 pay 11, 122 hit, 243 pay 11, 364 hit, 485 pay 11, 607 hit", Play(session, actor, 0, 727));
        var sent = session.Tick(SwingAt + 0.728);
        AssertSingleFinish(sent, actor);
        var next = Assert.Single(sent, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.Equal(InstanceSkillsPoe2.ActionStarted(actor, 209, 200, 214, 200, InstanceGemsPoe2.GemSkillId(1), 0x400, session.MonsterId(0)), next);
        Assert.True(sent.ToList().FindIndex(m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, actor)) < sent.ToList().IndexOf(next));
    }

    static Poe2Gems.Gem WithManaPerMinute(int mana) =>
        Cyclone with { Levels = [.. Cyclone.Levels.Select(l => l with { Combat = l.Combat! with { PerMinute = ManaAMinute(mana) } })] };

    [Fact]
    public void The_copys_Cyclone_ends_when_the_owner_cannot_pay_its_next_stroke()
    {
        // 26.3 mana a stroke of the character's 64: two of them.
        var session = Enter(life: 100_000, copied: WithManaPerMinute(6500));
        uint actor = Summon(session);
        Assert.Equal("0 start, 0 pay 26, 122 hit, 243 pay 26, 364 hit, 485 finish", Play(session, actor, 0, 1300));
    }

    // Frames of 33 ms find each stroke over late: the next one still starts where it ended. After a longer gap it starts
    // when it is found.
    [Fact]
    public void The_copys_strokes_keep_their_rate_between_frames()
    {
        var session = Enter(cyclone: true, life: 100_000);
        uint actor = Summon(session);
        Assert.Equal("0 start, 0 pay 11, 132 hit, 264 pay 11, 396 hit, 495 pay 11, 627 hit, 759 pay 11, 858 hit", Play(session, actor, 0, 930, step: 33));
        // The fourth stroke ends at 969.7: found at 1100, the next one strikes 121.2 ms later.
        Assert.Equal("1100 pay 11, 1222 hit", Play(session, actor, 1100, 1300));
    }

    static readonly Poe2Supports.Support RapidAttacks = new(4127, "Rapid Attacks I", "RapidAttacksIPlayer", 1, 1, ["Attack"], [], [], false, false,
        [new(1, 100, new Dictionary<string, int> { ["attack_speed_+%"] = 15 })]);
    static readonly Poe2Supports.Support Efficiency = new(4037, "Efficiency I", "EfficiencyIPlayer", 1, 1, [], [], [], false, false,
        [new(1, 100, new Dictionary<string, int> { ["support_inspiration_cost_+%_final"] = -30 })]);

    // Cyclone (or a variant of it) at level 14 in the first slot with this support in its first socket.
    static InstanceSessionPoe2 EnterSupported(Poe2Gems.Gem gem, Poe2Supports.Support data)
    {
        var support = new Poe2Gems.Gem("Metadata/Items/Gems/SupportGem", data.Row, data.Name, 7000, 227, 327, 1, Poe2Gems.SupportKind, 1, 100, 0, 0,
            new(627, data.Effect, 4127, null, null), [new(1, 23127, [29127], new(0, 0, [new(0, 0)]))], GemType: 1);
        return Enter(life: 100_000, gems: [Poe2Gems.Encode(gem.Row, 14, 0), Poe2Gems.EncodeSupport(support.Row, 1, 0, 0)],
            table: Poe2Gems.WithSupports(new([Reflection, gem, support], []), new([data], [new(gem.Row, gem.Effect.Id, CycloneTypes, [], false)])));
    }

    // 15% faster strokes (+279% as the client's whole percent) take 211.1 ms and the cost a minute rises by the same 15%:
    // 11.07 mana. Without the skill's flag the cost a minute stays: 9.6. Efficiency takes 30% off: 7.7.
    [Theory]
    [InlineData("speed", true, "0 start, 0 pay 11, 106 hit, 212 pay 11")]
    [InlineData("speed", false, "0 start, 0 pay 9, 106 hit, 212 pay 10")]
    [InlineData("efficiency", true, "0 start, 0 pay 7, 122 hit, 243 pay 8")]
    public void A_stroke_costs_the_same_at_any_attack_speed_and_less_with_a_cost_support(string with, bool scales, string expected)
    {
        var set = Cyclone.Effect.Sets![0];
        var flags = set.Flags.Where(f => scales || f != "attack_speed_modifiers_apply_to_over_time_cost").ToArray();
        var session = EnterSupported(Cyclone with { Effect = Cyclone.Effect with { Sets = [set with { Flags = flags }] } },
            with == "speed" ? RapidAttacks : Efficiency);
        Assert.Equal(expected, Play(session, Summon(session), 0, 243));
    }

    [Fact]
    public void Taking_a_support_out_finishes_the_copys_Cyclone_before_its_new_skill_record_and_starts_it_again()
    {
        // 7.6 mana a stroke with the support, 10.9 without: the new channel does not owe the old one's fraction.
        var session = EnterSupported(WithManaPerMinute(2699), Efficiency);
        uint actor = Summon(session);
        Assert.Equal("0 start, 0 pay 7, 122 hit", Play(session, actor, 0, 200));
        uint slot = session.SkillSlots.Single(s => s.Item.TypeHash == Cyclone.Hash).Id;
        session.Handle(Convert.FromHexString(Poe2Build.Is100 ? $"0038000000003F{slot:X8}0000000000FF0000" : $"0039000000003F{slot:X8}00000000FF0000"), SwingAt + 0.2);
        var skill = Assert.Single(session.PlayerSkills, s => s.Id == AttackId);
        Assert.Null(skill.Supports);
        int mana = session.PlayerMana;
        var sent = session.Tick(SwingAt + 0.243).ToList();
        AssertSingleFinish(sent, actor);
        Assert.Equal(mana - 10, session.PlayerMana);
        int finish = sent.FindIndex(m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, actor));
        int record = sent.FindIndex(m => m.SequenceEqual(InstanceGemsPoe2.ActorSkills(actor, [skill], [], player: false)));
        int start = sent.FindIndex(m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.True(0 <= finish && finish < record && record < start, $"{finish} {record} {start}");
        Assert.Equal("365 hit, 486 pay 11", Play(session, actor, 244, 500));
    }

    // 2599 mana a minute is 43.3 a second, taken in whole points while the channel goes on (ChannelCostPoe2), whatever its strokes.
    // What is left under a point stays with the channel and does not go to the next one.
    [Fact]
    public void The_owners_Cyclone_pays_by_its_time_and_carries_its_fractions_within_the_channel()
    {
        var session = Enter(life: 100_000, copied: WithManaPerMinute(2599));
        session.SetPools(mana: 60);
        session.Handle(UseAttack, 0);
        Assert.Equal(60, session.PlayerMana);
        string played = Play(session, session.PlayerId, 1, 500, start: 0);
        Assert.Equal("122 hit, 364 hit", string.Join(", ", played.Split(", ").Where(e => !e.Contains("pay"))));
        Assert.InRange(60 - session.PlayerMana, 20, 21);     // 21.7, and it regains a little
        AssertSingleFinish(session.Handle(ButtonUp, 0.5), session.PlayerId);
        session.Tick(0.9);
        session.SetPools(mana: 60);
        session.Handle(UseAttack, 1);
        session.Tick(1.022);                                 // 0.95 of a point: the 0.7 of the last channel is not owed
        Assert.True(session.PlayerMana >= 60);
        session.Tick(1.05);
        Assert.True(session.PlayerMana < 60);
    }

    [Fact]
    public void The_mana_a_minute_is_read_from_the_gem_table()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {"skills": [{"id": "Cyclone", "row": 5360, "name": "Cyclone", "hash": 1, "skillGemsRow": 2, "gemEffectsRow": 3, "colour": 4,
                  "kind": "skill", "minLevel": 15, "strength": 50, "dexterity": 50, "intelligence": 0,
                  "effect": {"row": 579, "id": "CyclonePlayer", "hash": 4, "activeSkill": "cyclone", "skillName": "Cyclone"},
                  "levels": [[1, 20441, [25896], {"attackMs": 0, "reach": 0, "hits": [[0, 0]], "perMinute": {"Mana": 438}}],
                             [2, 20442, [25897], {"attackMs": 0, "reach": 0, "hits": [[0, 0]], "mana": 5}]]}], "uncut": []}
                """);
            var levels = Poe2Gems.Load(path).FindRow(5360)!.Levels;
            Assert.Equal([(438, 0), (0, 5)], levels.Select(l => (l.Combat!.PerMinute.GetValueOrDefault("Mana"), l.Combat.Mana)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Releasing_Perforate_does_not_send_a_channel_finish()
    {
        var session = Enter();
        var start = session.Handle(UseAttack, 0);
        Assert.Single(start, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.PlayerId));
        var released = session.Handle(ButtonUp, 0.01);
        Assert.DoesNotContain(start.Concat(released).Concat(session.Tick(1)),
            m => IsPacket(m, InstanceSkillsPoe2.FinishChannelId, session.PlayerId));
    }

    static void AssertStances(InstanceSessionPoe2 session, IEnumerable<byte[]> messages, string one, string two, string three)
    {
        var hands = Assert.Single(messages, m => IsPacket(m, InstanceSkillsPoe2.WeaponRecordsId, session.PlayerId));
        var reader = new LoginReader(hands.AsSpan(13));
        Assert.Equal(Poe2Build.Is100 ? (byte)1 : (byte)0, reader.U8());
        foreach (string stance in new[] { one, two, three })
        {
            reader.U16(); // Main and off hand types.
            Assert.Equal(Poe2Build.Is100 ? stance : "", reader.WStr());
        }
        Assert.False(reader.Short);
        Assert.Equal(hands.Length - 13, reader.Position);
    }

    [Fact]
    public void Removing_and_re_equipping_Echo_resets_the_stance_even_without_a_clip_table()
    {
        var session = Enter();
        session.PlayerClips = Poe2PlayerClips.Empty;
        var pick = Convert.FromHexString($"002A0000000003{session.Weapon1.Single().Id:X8}000000");
        AssertStances(session, session.Handle(pick, 0.1), "Unarmed", "", "");
        var place = Convert.FromHexString("002C00000000030000000000000000000000");
        AssertStances(session, session.Handle(place, 0.2), "TwoHandSword", "", "");
    }

    [Fact]
    public void Swapping_away_removes_the_copy_and_grant_and_cancels_pending_damage()
    {
        var session = Enter();
        uint actor = Summon(session);
        session.Tick(1.10);
        session.Tick(1.85);
        var changed = session.Handle(Swap, 1.90);
        AssertStances(session, changed, "TwoHandSword", "Unarmed", "");
        Assert.Contains(changed, m => m.SequenceEqual(GameServer.Core.Protocol.Poe2Build.Is100
            ? StunPoe2.ActorAnimation(actor, .75f, GameServer.Core.Protocol.Poe2Build.Animation(470)) : InstanceProtocolPoe2.RemoveObject(actor)));
        Assert.Null(session.ReflectionId);
        Assert.DoesNotContain(session.PlayerSkills, s => s.Id == Grant);
        Assert.DoesNotContain(session.Tick(2.35), m => IsPacket(m, InstanceSkillsPoe2.ActionHitId, actor));
        Assert.Equal(1000, session.MonsterLife(0));
        var back = session.Handle(Convert.FromHexString("00FE0000"), 2.4);
        AssertStances(session, back, "TwoHandSword", "", "");
        Assert.Single(session.PlayerSkills, s => s.Id == Grant);
        Assert.Null(session.ReflectionId);
    }

    [Fact]
    public void Recasting_replaces_the_previous_actor_only_after_the_next_cast_finishes()
    {
        var session = Enter(attack: false);
        uint first = Summon(session);
        session.Handle(Cast, 1.5);
        session.Tick(2.49);
        Assert.Equal(first, session.ReflectionId);
        var changed = session.Tick(2.51);
        uint second = Assert.IsType<uint>(session.ReflectionId);
        Assert.NotEqual(first, second);
        if (GameServer.Core.Protocol.Poe2Build.Is100)
        {
            Assert.Contains(changed, m => m.SequenceEqual(StunPoe2.ActorAnimation(first, .75f, GameServer.Core.Protocol.Poe2Build.Animation(470))));
            Assert.DoesNotContain(changed, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(first)));
            session.Tick(2.6);
            Assert.Contains(session.Tick(3.26), m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(first)));
            Assert.Equal(second, session.ReflectionId);
        }
        else Assert.Contains(changed, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(first)));
        Assert.Single(changed, m => IsPacket(m, InstanceProtocolPoe2.CreateObjectId, second));
    }

    [Fact]
    public void Reflection_uses_its_own_entrance_without_any_foreign_buffs()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var session = Enter();
        session.Buffs = new Poe2Buffs([new("spectre_buff", 79, true, 59, 0, false, [])]);
        session.Handle(Cast, 0);
        var created = session.Tick(1.01);
        uint actor = Assert.IsType<uint>(session.ReflectionId);
        var rise = session.Tick(1.10);
        Assert.Contains(rise, m => m.SequenceEqual(StunPoe2.ActorAnimation(actor, .75f, GameServer.Core.Protocol.Poe2Build.Animation(468))));
        var before = session.Tick(1.80);
        Assert.DoesNotContain(before, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        var after = session.Tick(1.82);
        Assert.Contains(after, m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, actor));
        Assert.DoesNotContain(created.Concat(rise).Concat(before).Concat(after),
            m => IsPacket(m, InstanceBuffsPoe2.AddBuffId, actor));
        Assert.Empty(session.BuffInstancesShown);
    }

    [Fact]
    public void An_early_swap_cancels_the_pending_entrance_and_removes_the_double_once()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var session = Enter();
        uint actor = Summon(session);
        var swap = session.Handle(Swap, 1.02);
        Assert.Contains(swap, m => m.SequenceEqual(StunPoe2.ActorAnimation(actor, .75f, GameServer.Core.Protocol.Poe2Build.Animation(470))));
        Assert.Null(session.ReflectionId);
        var late = session.Tick(1.1).Concat(session.Tick(1.76)).ToArray();
        Assert.DoesNotContain(late, m => IsPacket(m, StunPoe2.ActorAnimationId, actor)
            || m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(actor)));
        Assert.Single(session.Tick(1.78).Concat(session.Tick(2.5)),
            m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(actor)));
    }

    [Fact]
    public void A_swap_during_the_cast_prevents_a_late_spawn()
    {
        var session = Enter();
        session.Handle(Cast, 0);
        session.Handle(Swap, 0.5);
        session.Tick(1.01);
        Assert.Null(session.ReflectionId);
        Assert.DoesNotContain(session.PlayerSkills, s => s.Id == Grant);
    }

    // Its stun is an ally's, as a minion's is (MinionCommandsPoe2Tests.A_brutes_heavy_stun_gives_the_player_nothing).
    [Fact]
    public void The_copys_heavy_stun_gives_the_player_nothing()
    {
        var session = Enter();
        Swing(session);
        var poise = (StunPoe2.Poise)WornStats.Call(session, "PoiseOf", 0)!;
        (poise.Buildup, poise.LastHit) = ((double)WornStats.Call(session, "MonsterStunThreshold", 0)! * 0.99999, SwingAt);
        for (int k = 1; k <= 60 && !session.MonsterHeavyStunned(0, SwingAt + k / 100.0); k++) session.Tick(SwingAt + k / 100.0);
        Assert.True(session.MonsterHeavyStunned(0, 2.5));
        session.Tick(2.5);
        Assert.Equal(double.NegativeInfinity, WornStats.Get(session, "_stunnedEnemyAt"));
        WornStats.Call(session, "OnMonsterHeavyStunned", 0, 2.5);             // one of the player's own
        Assert.Equal(2.5, WornStats.Get(session, "_stunnedEnemyAt"));
    }

    [Fact]
    public void A_regular_Primordial_Blade_does_not_grant_Reflection()
    {
        var session = Enter(unique: false);
        Assert.Null(session.Weapon1.Single().Item.InherentSkill);
        Assert.DoesNotContain(session.PlayerSkills, skill => skill.Id == Grant);
        Assert.DoesNotContain(session.Handle(Cast, 0), m => IsPacket(m, InstanceSkillsPoe2.ActionStartedId, session.PlayerId));
        session.Tick(1.01);
        Assert.Null(session.ReflectionId);
    }
}
