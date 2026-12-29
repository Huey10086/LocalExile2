using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using static GameServer.Core.Tests.WornStats;

namespace GameServer.Core.Tests;

/// <summary>The Squire of the passive node Esteemed Mentor (InstanceSessionPoe2.Squire.cs): his equipment and its save, his level,
/// attributes and life, his death and return, and what the client is told of him.</summary>
[Collection(SharedState.Name)]
public sealed class SquirePoe2Tests : SharedState
{
    internal const ushort Mentor = 52006;
    static readonly uint Player = InstanceSessionPoe2.DefaultPlayerId;
    internal const uint Skill = 0x80800000, Str = 0x232, Int = 0x235, Dex = 0x238;

    public SquirePoe2Tests() => (Poe2Squire.Enabled, MonsterObjectPoe2.AllowNoDataExtras) = (true, true);

    internal static bool Ready => ItemWorldPoe2.Ready && PresetWorldPoe2.Knows(Poe2Squire.Variety);

    internal static (CharacterClass Class, int Ascendancy) Owner()
    {
        var tree = PresetWorldPoe2.PassiveTree;
        var pick = tree.Ascendancies.First(a => a.Row == tree.Find(Mentor)!.Ascendancy);
        return (Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == pick.Character), Poe2Passives.EncodeAscendancy((byte)pick.ClassNo));
    }

    internal static InstanceSessionPoe2 With(int level = 90, IReadOnlyList<SavedItem>? items = null, IReadOnlyList<SavedGem>? gems = null, bool node = true,
        IReadOnlyList<Poe2Monster>? monsters = null)
    {
        var (c, ascendancy) = Owner();
        var s = PresetWorldPoe2.WithTree(c, node ? [Mentor, ascendancy] : [ascendancy], level, gems, monsters, items);
        s.CombatRules = true;
        return s;
    }

    internal static List<byte[]> Run(InstanceSessionPoe2 s, double from, double until)
    {
        var sent = new List<byte[]>();
        for (double t = from; t < until; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    internal static SavedItem In(byte row, SavedItem item) => item with { InventoryId = ItemWorldPoe2.Inventory(row) };
    internal static SavedItem Plain(byte row, string className, params (string Stat, int Value)[] stats) =>
        In(row, ItemWorldPoe2.Item(ItemWorldPoe2.Plain(className), stats.Select(s => ItemWorldPoe2.With(s))));
    static string Json(IEnumerable<SavedItem> items) => JsonSerializer.Serialize(items.OrderBy(i => i.InventoryId).ThenBy(i => i.X).ThenBy(i => i.Y));
    static uint[] Worn(InstanceSessionPoe2 s) => [.. s.SquireWorn.Where(w => w.Value.Count > 0).Select(w => (uint)w.Key)];
    internal static uint Him(InstanceSessionPoe2 s) => Assert.Single(s.MinionIds, id => s.MinionVariety(id) == Poe2Squire.Variety);

    static byte[] Click(string id, uint inventory, uint x, uint y = 0) => Convert.FromHexString(id + "00" + inventory.ToString("X8") + x.ToString("X8") + (id == "002C" ? y.ToString("X8") : "") + "000000");
    static void PickUp(InstanceSessionPoe2 s, uint inventory, uint item, double at) => s.Handle(Click("002A", inventory, item), at);
    static bool Give(InstanceSessionPoe2 s, uint hash, byte row, double at)
    {
        PickUp(s, ItemWorldPoe2.Main, s.MainInventory.First(e => e.Item.TypeHash == hash).Id, at);
        s.Handle(Click("002C", ItemWorldPoe2.Inventory(row), 0), at);
        bool taken = s.SquireWorn[row].Any(e => e.Item.TypeHash == hash);
        if (!taken) s.Handle(Click("002C", ItemWorldPoe2.Main, 0), at);
        return taken;
    }

    static bool Named(List<byte[]> sent, uint him) =>
        sent.Count(m => m.SequenceEqual(InstanceGealPoe2.SetValues(Player, ("mercenary", InstanceGealPoe2.Value.Object(him))))) == 1
        && sent.Count(m => m.SequenceEqual(InstanceGealPoe2.SetValues(him, ("mercenary_owner", InstanceGealPoe2.Value.Object(Player))))) == 1;

    static GrantedSkillPoe2 Record(InstanceSessionPoe2 s) => s.PlayerSkills.Single(k => k.Id == Skill);
    internal static int Entry(InstanceSessionPoe2 s, uint key) => Record(s).Minions![0].Single(e => e.Key == key).Value;

    // As a server saves them (a shield gets its display implicit when it is first loaded).
    static IReadOnlyList<SavedItem> Dress() => With(items: With(items: New()).SavedItems).SavedItems;
    static SavedItem[] New() =>
    [
        Plain(Poe2Squire.BodyArmourRow, "Body Armour"), Plain(Poe2Squire.HelmRow, "Helmet"), Plain(Poe2Squire.GlovesRow, "Gloves"),
        Plain(Poe2Squire.BootsRow, "Boots"), Plain(Poe2Squire.WeaponRow, "One Hand Mace"), Plain(Poe2Squire.OffhandRow, "TowerShield"),
    ];

    // ---- his equipment and the save ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_he_wears_comes_back_as_it_was_saved_with_the_switch_on_or_off(bool on)
    {
        if (!Ready) return;
        Poe2Squire.Enabled = on;
        var before = Dress();
        Assert.Equal([84u, 85u, 86u, 87u, 88u, 89u], before.Select(i => i.InventoryId).Order());
        var again = With(items: before);
        Assert.Equal(Json(before), Json(again.SavedItems));
        Assert.Empty(again.MainInventory);
        // The client hears of it only with the switch.
        int Changes(InstanceSessionPoe2 s) => s.EnterWorld().Count(m => m[0] == 0 && m[1] == 0xde);
        Assert.Equal(on ? 6 : 0, Changes(With(items: before)) - Changes(With()));
    }

    [Fact]
    public void A_character_without_a_squire_is_saved_as_before()
    {
        if (!Ready) return;
        SavedItem[] own = [ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Helmet")), Plain(Poe2Equipment.GlovesRow, "Gloves")];
        string Saved(bool on) { Poe2Squire.Enabled = on; return JsonSerializer.Serialize(With(items: own, node: false).SavedItems); }
        string off = Saved(false);
        Assert.Equal(off, Saved(true));
        Assert.DoesNotContain(JsonSerializer.Deserialize<SavedItem[]>(off)!, i => i.InventoryId is >= 84 and <= 89);
    }

    [Fact]
    public void The_node_refunded_keeps_his_equipment_and_taken_again_he_wears_it()
    {
        if (!Ready) return;
        var s = With(items: Dress());
        string dressed = Json(s.SavedItems);
        Run(s, 1, 3);
        Him(s);
        s.Handle(new LoginWriter().U16(InstancePassivesPoe2.RefundId).U8(0).U16(Mentor).U8(0).ToArray(), 3);
        Assert.DoesNotContain(Mentor, s.Passives.Select(p => (ushort)p));
        Run(s, 3, 4);
        Assert.Empty(s.MinionsOf(Skill));
        var saved = s.SavedItems;
        Assert.Equal(dressed, Json(saved));
        // Nobody is there to undress.
        PickUp(s, 85, s.SquireWorn[Poe2Squire.HelmRow][0].Id, 4);
        Assert.Null(s.Held);

        var without = With(items: saved, node: false);
        Run(without, 1, 3);
        Assert.Equal(dressed, Json(without.SavedItems));
        var again = With(items: without.SavedItems);
        Run(again, 1, 3);
        Assert.Equal(dressed, Json(again.SavedItems));
        Assert.True(again.MinionLife(Him(again)) > 0);
        PickUp(again, 85, again.SquireWorn[Poe2Squire.HelmRow][0].Id, 4);
        Assert.NotNull(again.Held);
    }

    [Theory]
    [InlineData("One Hand Sword", true)]
    [InlineData("Two Hand Sword", true)]
    [InlineData("One Hand Mace", true)]
    [InlineData("Two Hand Mace", true)]
    [InlineData("One Hand Axe", true)]
    [InlineData("Two Hand Axe", true)]
    [InlineData("Warstaff", true)]
    [InlineData("Spear", true)]
    [InlineData("Dagger", true)]
    [InlineData("Flail", true)]
    [InlineData("Bow", false)]
    [InlineData("Crossbow", false)]
    [InlineData("Wand", false)]
    [InlineData("Staff", false)]
    [InlineData("Sceptre", false)]
    [InlineData("Talisman", false)]
    public void He_takes_the_weapons_the_client_lets_him_have(string className, bool takes)
    {
        if (!Ready || !PresetWorldPoe2.Items.Values.Any(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t))) return;
        var type = ItemWorldPoe2.Plain(className) with { Requirements = null };
        Assert.Equal(takes, Poe2Squire.Fits(type, Poe2Squire.WeaponRow));
        Assert.False(Poe2Squire.Fits(type, Poe2Squire.HelmRow));
        if (!takes) Assert.False(Poe2Squire.Fits(type, Poe2Squire.OffhandRow));
    }

    [Fact]
    public void An_item_goes_on_and_off_by_hand_and_only_with_the_switch()
    {
        if (!Ready) return;
        var helmet = ItemWorldPoe2.Plain("Helmet");
        foreach (bool on in new[] { true, false })
        {
            Poe2Squire.Enabled = on;
            var s = With(items: [ItemWorldPoe2.Item(helmet)]);
            Assert.Equal(on, Give(s, helmet.Hash, Poe2Squire.HelmRow, 1));
            Assert.False(Give(With(items: [ItemWorldPoe2.Item(helmet)]), helmet.Hash, Poe2Squire.BootsRow, 1));
            Assert.Single(s.SavedItems);
            if (!on) continue;
            Assert.Equal([84u], Worn(s));
            Assert.Empty(s.Worn[Poe2Equipment.HelmRow]);
            PickUp(s, 85, s.SquireWorn[Poe2Squire.HelmRow][0].Id, 2);
            Assert.Equal(helmet.Hash, s.Held!.Item.TypeHash);
            Assert.Empty(Worn(s));
        }
    }

    [Fact]
    public void An_item_needs_his_level_and_his_attributes_not_the_players()
    {
        if (!Ready) return;
        bool Takes(SavedItem item, int level = 60) => Give(With(level, [item]), item.TypeHash, Poe2Squire.HelmRow, 1);
        var plain = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Helmet" && Poe2Items.IsGeneralGearBase(t) && t.Requirements is null or { Strength: 0, Dexterity: 0, Intelligence: 0 });
        Assert.True(Takes(ItemWorldPoe2.Item(plain, level: 59)));
        Assert.False(Takes(ItemWorldPoe2.Item(plain, level: 60)));
        Assert.True(Takes(ItemWorldPoe2.Item(plain, level: 60), 61));

        // The gem of a level 90 character is level 20: 120 of each.
        var heavy = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && t.Requirements is { Strength: > 120 and <= 170, Dexterity: 0, Intelligence: 0 }).OrderBy(t => t.Row).First();
        var bare = With(items: [ItemWorldPoe2.Item(heavy)]);
        Assert.Equal((120, 120, 120), (Entry(bare, Str), Entry(bare, Dex), Entry(bare, Int)));
        Assert.False(Give(bare, heavy.Hash, Poe2Squire.BodyArmourRow, 1));
        var slam = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Earthquake");
        var strong = With(items: [ItemWorldPoe2.Item(heavy)], gems: [Own(20), new(slam.Hash, 20, InstanceGemsPoe2.FirstAscendancySlot, 0)]);
        Assert.Equal((170, 120, 120), (Entry(strong, Str), Entry(strong, Dex), Entry(strong, Int)));
        Assert.True(Give(strong, heavy.Hash, Poe2Squire.BodyArmourRow, 1));
    }

    [Fact]
    public void His_hands_go_together_as_the_players_do()
    {
        if (!Ready) return;
        SavedItem Light(string className) => ItemWorldPoe2.Item(ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First());
        var (maul, shield, mace) = (Light("Two Hand Mace"), Light("TowerShield"), Light("One Hand Mace"));
        var s = With(items: [maul, shield with { X = 4 }]);
        Assert.True(Give(s, maul.TypeHash, Poe2Squire.WeaponRow, 1));
        Assert.False(Give(s, shield.TypeHash, Poe2Squire.OffhandRow, 2));
        var t = With(items: [mace, shield with { X = 4 }]);
        Assert.True(Give(t, mace.TypeHash, Poe2Squire.WeaponRow, 1));
        Assert.True(Give(t, shield.TypeHash, Poe2Squire.OffhandRow, 2));
    }

    // ---- the summons ----

    internal static SavedGem Own(int level) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == Poe2Squire.Effect).Hash, level, InstanceGemsPoe2.FirstAscendancySlot);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(50, 49)]
    [InlineData(100, 99)]
    public void He_comes_one_level_below_the_player_for_no_spirit(int player, int level)
    {
        if (!Ready) return;
        var s = With(player);
        var sent = Run(s, 1, 3);
        uint him = Him(s);
        Assert.Equal((Poe2Squire.Variety, level), (s.MinionVariety(him), s.MinionLevel(him)));
        Assert.Equal((int)PresetWorldPoe2.Minion(Poe2Squire.Variety, (byte)level)!.Object.Life, s.MinionLife(him));
        Assert.Equal(0, s.SpiritReserved);
        Assert.Contains(sent, m => m[0] == 2 && m[1] == 0xf7);
        // The object he is to the panel, on the player, and the player on him.
        Assert.True(Named(sent, him));

        Poe2Squire.Enabled = false;
        var off = With(player);
        Run(off, 1, 3);
        Assert.Empty(off.MinionIds);
        Assert.Null(Record(off).Minions);
    }

    // 6 at gem level 1, 120 at 20.
    [Theory]
    [InlineData(1, 6, 2)]
    [InlineData(26, 48, 2)]
    [InlineData(90, 120, 5)]
    public void His_attributes_and_sockets_come_from_his_gem(int player, int each, int sockets)
    {
        if (!Ready) return;
        var s = With(player);
        Assert.Equal((each, each, each), (Entry(s, Str), Entry(s, Dex), Entry(s, Int)));
        Assert.Equal(sockets, s.AscendancySkills[0].Item.Sockets.Count);
        Assert.Equal((2, 2, 3, 3, 4, 4, 5, 5), (Poe2Squire.SocketsAt(1), Poe2Squire.SocketsAt(9), Poe2Squire.SocketsAt(10), Poe2Squire.SocketsAt(14),
            Poe2Squire.SocketsAt(15), Poe2Squire.SocketsAt(19), Poe2Squire.SocketsAt(20), Poe2Squire.SocketsAt(40)));
    }

    // His object's Stats: what the client compares an item or a gem with while he is out (0x141a2cf20), each kind in the order Str, Dex, Int.
    static uint[][] OfHim => [[Str, Dex, Int],
        [Poe2CharacterStats.StrengthForRequirements, Poe2CharacterStats.DexterityForRequirements, Poe2CharacterStats.IntelligenceForRequirements],
        [Poe2CharacterStats.StrengthForGemRequirements, Poe2CharacterStats.DexterityForGemRequirements, Poe2CharacterStats.IntelligenceForGemRequirements]];

    // The keys as the client's own Stats table numbers them (row + 1).
    [Theory]
    [InlineData("level")]
    [InlineData("mercenary_companion_level_equals_player_level_minus_1")]
    [InlineData("life_unreserved")]
    [InlineData("is_commandable_skill")]
    [InlineData("virtual_strength_for_requirements")]
    [InlineData("virtual_intelligence_for_gem_requirements")]
    public void His_stats_keys_are_the_clients(string id)
    {
        string? file = Environment.GetEnvironmentVariable("Game_POE2_TEST_DATA") is { } dir ? Path.Combine(dir, "client-tables", "Stats.json") : null;
        if (file is null || !File.Exists(file)) return;
        using var rows = JsonDocument.Parse(File.ReadAllBytes(file));
        uint row = (uint)rows.RootElement.EnumerateArray().First(r => r.GetProperty("Id").GetString() == id).GetProperty("_row").GetInt32() + 1;
        Assert.Equal(row, id switch
        {
            "level" => InstanceSessionPoe2.LevelKey, "life_unreserved" => InstanceSessionPoe2.LifeUnreservedKey, "is_commandable_skill" => InstanceSessionPoe2.CommandableSkill,
            "virtual_strength_for_requirements" => Poe2CharacterStats.StrengthForRequirements,
            "virtual_intelligence_for_gem_requirements" => Poe2CharacterStats.IntelligenceForGemRequirements,
            _ => InstanceSessionPoe2.LevelBelowThePlayersKey,
        });
    }

    static void HisObjectHas(InstanceSessionPoe2 s, int strength, int dexterity, int intelligence)
    {
        var stats = s.MinionObject(Him(s)).ExtraStats;
        foreach (uint[] kind in OfHim)
            Assert.Equal((strength, dexterity, intelligence), (stats.Single(e => e.Key == kind[0]).Value, stats.Single(e => e.Key == kind[1]).Value, stats.Single(e => e.Key == kind[2]).Value));
        // The client takes one off this one because of the other.
        Assert.Equal((s.MinionLevel(Him(s)) + 1, 1), (stats.Single(e => e.Key == InstanceSessionPoe2.LevelKey).Value, stats.Single(e => e.Key == InstanceSessionPoe2.LevelBelowThePlayersKey).Value));
    }

    [Theory]
    [InlineData(1, 6)]
    [InlineData(90, 120)]
    public void His_object_has_his_attributes(int player, int each)
    {
        if (!Ready) return;
        var s = With(player);
        Run(s, 1, 3);
        HisObjectHas(s, each, each, each);
        // In the creation: the base list and one for each weapon set.
        byte[] told = [.. new BlobWriter().Stats([(Str, each)]).ToArray()[1..]], made = s.MinionObject(Him(s)).Blob();
        Assert.Equal(3, Enumerable.Range(0, made.Length - told.Length + 1).Count(i => made.AsSpan(i, told.Length).SequenceEqual(told)));
    }

    [Fact]
    public void His_object_hears_of_other_attributes_and_only_then()
    {
        if (!Ready) return;
        var s = With(items: [Plain(Poe2Squire.GlovesRow, "Gloves", ("additional_strength", 17), ("additional_dexterity", 5))]);
        Run(s, 1, 3);
        uint him = Him(s);
        HisObjectHas(s, 137, 125, 120);
        PickUp(s, 86, s.SquireWorn[Poe2Squire.GlovesRow][0].Id, 3);
        var sent = Run(s, 3, 4);
        HisObjectHas(s, 120, 120, 120);
        (uint, int)[] now = [(InstanceSessionPoe2.LevelKey, 90), (InstanceSessionPoe2.LevelBelowThePlayersKey, 1), .. OfHim.SelectMany(k => k.Select(key => (key, 120)))];
        foreach (var m in InstanceCombatPoe2.StatsUpdate(him, true, now)) Assert.Single(sent, m.SequenceEqual);
        Assert.Equal(him, Him(s));
        var later = Run(s, 4, 5);
        Assert.DoesNotContain(later, m => InstanceCombatPoe2.StatsUpdate(him, true, now).Any(m.SequenceEqual));
    }

    // Stats 0xf0, 0x232, 0x235, 0x238 in one entry, after the count of entries.
    [Fact]
    public void His_record_has_one_minion_entry_with_his_values()
    {
        if (!Ready) return;
        var s = With();
        var w = new BlobWriter();
        ActorSkillsPoe2.WriteRecord(w, Record(s));
        var bare = new BlobWriter();
        ActorSkillsPoe2.WriteRecord(bare, Record(s) with { Minions = null });
        byte[] entry = [.. new BlobWriter().U8(1).Stats(Record(s).Minions![0]).ToArray()];
        Assert.Equal([.. bare.ToArray()[..^2], .. entry, 0], w.ToArray());
        Assert.Equal((byte)0, bare.ToArray()[^2]);
    }

    [Fact]
    public void His_items_life_is_his_and_not_the_players()
    {
        if (!Ready) return;
        var s = With(items: [Plain(Poe2Squire.HelmRow, "Gloves")]);   // the wrong row: into the inventory
        Assert.Empty(Worn(s));
        Assert.Single(s.MainInventory);

        var ring = With();
        Run(ring, 1, 3);
        int own = ring.MinionLife(Him(ring))!.Value, player = (int)ring.PlayerObject.Life;
        var light = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Helmet" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
        var life = ItemWorldPoe2.Item(light, [ItemWorldPoe2.With(("base_maximum_life", 77))]);
        var worn = With(items: [In(Poe2Squire.HelmRow, life)]);
        Assert.Equal(player, (int)worn.PlayerObject.Life);
        Run(worn, 1, 3);
        Assert.Equal(own + 77, worn.MinionLife(Him(worn)));
        Assert.Equal(own + 77, Entry(worn, Poe2CharacterStats.MaximumLife));

        // Taken off and put on while he is out.
        PickUp(worn, 85, worn.SquireWorn[Poe2Squire.HelmRow][0].Id, 3);
        Run(worn, 3, 4);
        Assert.Equal((own, own), (worn.MinionLife(Him(worn)), Entry(worn, Poe2CharacterStats.MaximumLife)));
        worn.Handle(Click("002C", 85, 0), 4);
        Run(worn, 4, 5);
        Assert.Equal((own + 77, own + 77), (worn.MinionLife(Him(worn)), Entry(worn, Poe2CharacterStats.MaximumLife)));
    }

    static InstanceSessionPoe2 Hit(int damage, out int lost, IReadOnlyList<SavedItem>? items = null, params (string Stat, int Value)[] stats)
    {
        var s = With(items: items, monsters: ItemWorldPoe2.Dummies(null, (210, 200)));
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        Run(s, 1, 3);
        uint him = Him(s);
        lost = MinionCostSupportsPoe2Tests.Takes(s, him, Poe2DamageType.Fire, damage, 3);
        return s;
    }

    [Fact]
    public void He_takes_a_fifth_of_the_damage_and_increased_life_is_toughness()
    {
        if (!Ready) return;
        var s = Hit(1000, out int lost);
        Assert.InRange(lost, 139, 141);   // 1000 × 0.2, less his gem's 30 % of fire resistance
        int maximum = Entry(s, Poe2CharacterStats.MaximumLife);
        foreach (string stat in new[] { "minion_maximum_life_+%", "companion_maximum_life_+%" })
        {
            var tough = Hit(1000, out int less, null, (stat, 100));
            Assert.InRange(less, lost / 2.0 - 1.5, lost / 2.0 + 1.5);   // 100 / (100 + 100)
            Assert.Equal(maximum, Entry(tough, Poe2CharacterStats.MaximumLife));
        }
        Assert.Equal((1.0, 0.5, 0.8, 1.25), (Poe2Squire.DamageTaken(0), Poe2Squire.DamageTaken(100), Poe2Squire.DamageTaken(25), Poe2Squire.DamageTaken(-25)));
    }

    // His shield's own chance, raised by his items and at most 50; the hit is then gone.
    [Fact]
    public void His_shield_blocks_for_him()
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
        int own = type.Block!.Value;
        Assert.InRange(own, 1, 40);
        Edge(0, null);
        Edge(own, ItemWorldPoe2.Item(type));
        Edge((int)Math.Round(own * 1.2, MidpointRounding.AwayFromZero), ItemWorldPoe2.Item(type, [ItemWorldPoe2.With(("block_chance_+%", 20))]));
        Edge(50, ItemWorldPoe2.Item(type, [ItemWorldPoe2.With(("block_chance_+%", 900))]));

        // The last place of the roll that blocks, and the first that does not.
        static void Edge(int percent, SavedItem? shield)
        {
            var s = With(items: shield is null ? null : [In(Poe2Squire.OffhandRow, shield)], monsters: ItemWorldPoe2.Dummies(null, (210, 200)));
            Run(s, 1, 3);
            int Lost(int place)
            {
                s.CombatRandom = new ItemWorldPoe2.Always((place + 0.5) / 100);
                return MinionCostSupportsPoe2Tests.Takes(s, Him(s), Poe2DamageType.Fire, 1000, 3);
            }
            if (percent > 0) Assert.Equal(0, Lost(percent - 1));
            Assert.True(Lost(percent) > 0, $"{percent}");
        }
    }

    [Fact]
    public void His_resistances_are_his_gems_and_his_items()
    {
        if (!Ready) return;
        var light = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Helmet" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
        int[] Of(params (string, int)[] stats)
        {
            var s = With(items: [In(Poe2Squire.HelmRow, ItemWorldPoe2.Item(light, stats.Select(m => ItemWorldPoe2.With(m))))]);
            Run(s, 1, 3);
            var him = Call(s, "FindMinion", Him(s))!;
            return [.. new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos }.Select(t => (int)Call(s, "AllyResistance", him, t, 3.0)!)];
        }
        Assert.Equal([30, 30, 30, 0], Of());
        Assert.Equal([50, 30, 30, 0], Of(("base_fire_damage_resistance_%", 20)));
        Assert.Equal([40, 40, 40, 0], Of(("base_resist_all_elements_%", 10)));
        Assert.Equal([75, 30, 30, 0], Of(("base_fire_damage_resistance_%", 60)));
        Assert.Equal([30, 30, 30, 15], Of(("base_chaos_damage_resistance_%", 15)));
    }

    // What his panel shows: the numbers a hit on him is reckoned with, sent once and again when they change.
    [Fact]
    public void The_client_is_told_his_final_defences()
    {
        if (!Ready) return;
        var light = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Helmet" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
        var shield = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
        var s = With(items: [In(Poe2Squire.HelmRow, ItemWorldPoe2.Item(light, [ItemWorldPoe2.With(("base_fire_damage_resistance_%", 60))])), In(Poe2Squire.OffhandRow, ItemWorldPoe2.Item(shield))]);
        Run(s, 1, 3);
        var him = Call(s, "FindMinion", Him(s))!;
        Dictionary<uint, int> Told() => (((uint Key, int Value)[])Call(s, "AllyStatsTold", him, 3.0)!).ToDictionary(t => t.Key, t => t.Value);
        var told = Told();
        var keys = InstanceSessionPoe2.ResistanceKeys;
        Assert.Equal((75, 90, 75), (told[keys[Poe2DamageType.Fire].Capped], told[keys[Poe2DamageType.Fire].Uncapped], told[keys[Poe2DamageType.Fire].Maximum]));
        Assert.Equal((30, 30, 75), (told[keys[Poe2DamageType.Cold].Capped], told[keys[Poe2DamageType.Cold].Uncapped], told[keys[Poe2DamageType.Cold].Maximum]));
        Assert.Equal(30, told[keys[Poe2DamageType.Lightning].Capped]);
        Assert.False(told.ContainsKey(keys[Poe2DamageType.Chaos].Capped));
        Assert.Equal((int)Math.Round((double)Call(s, "AllyArmour", him, 3.0)!, MidpointRounding.AwayFromZero), told[Poe2CharacterStats.Armour]);
        Assert.Equal(shield.Block!.Value, told[InstanceSessionPoe2.BlockKey]);

        // The helmet off: the fire resistance is his gem's alone, and the client hears of it.
        PickUp(s, 85, s.SquireWorn[Poe2Squire.HelmRow][0].Id, 3);
        var sent = Run(s, 3, 4);
        told = Told();
        Assert.Equal(30, told[keys[Poe2DamageType.Fire].Capped]);
        byte[] now = InstanceCombatPoe2.StatsUpdate(Him(s), true, [.. told.OrderBy(t => t.Key).Select(t => (t.Key, t.Value))]).First();
        Assert.Single(sent, now.SequenceEqual);
    }

    [Fact]
    public void He_dies_and_comes_back_with_the_reviving_timer()
    {
        if (!Ready) return;
        var s = Hit(100_000_000, out _);
        Assert.Empty(s.MinionsOf(Skill));
        Run(s, 3, 3 + InstanceSessionPoe2.ReviveSeconds - 0.2);
        Assert.Empty(s.MinionsOf(Skill));
        var sent = Run(s, 3 + InstanceSessionPoe2.ReviveSeconds, 12);
        uint him = Him(s);
        Assert.Equal(Entry(s, Poe2CharacterStats.MaximumLife), s.MinionLife(him));
        Assert.True(Named(sent, him));
    }

    [Fact]
    public void He_grows_with_the_player_and_keeps_his_share_of_life()
    {
        if (!Ready) return;
        var s = With(50);
        Run(s, 1, 3);
        uint him = Him(s);
        int whole = s.MinionLife(him)!.Value;
        var minion = Call(s, "FindMinion", him)!;
        minion.GetType().GetField("Life")!.SetValue(minion, whole / 2);
        s.Arrange("level", 3, "60");
        var sent = Run(s, 3, 5);
        uint grown = Him(s);
        Assert.NotEqual(him, grown);
        Assert.Equal(59, s.MinionLevel(grown));
        int now = Entry(s, Poe2CharacterStats.MaximumLife);
        Assert.Equal((int)PresetWorldPoe2.Minion(Poe2Squire.Variety, 59)!.Object.Life, now);
        Assert.InRange(s.MinionLife(grown)!.Value, now * (whole / 2) / whole - 1, now / 2 + 1);
        Assert.Equal(1, sent.Count(m => m[0] == 2 && m[1] == 0xf7));
    }

    [Fact]
    public void He_follows_the_player()
    {
        if (!Ready) return;
        var s = With();
        Run(s, 1, 3);
        var him = Call(s, "FindMinion", Him(s))!;
        ((MonsterWalk)him.GetType().GetField("Walk")!.GetValue(him)!).Place((260, 200), 3);
        Run(s, 3, 8);
        var (x, _) = ((MonsterWalk)him.GetType().GetField("Walk")!.GetValue(him)!).Cell(8);
        Assert.InRange(x, 201, 225);
    }
}
