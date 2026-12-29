using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Jewels in the passive tree's sockets on the client's own tables (Agents/docs/poe2-passive-tree.md, "Jewel sockets").</summary>
[Collection(SharedState.Name)]
public class TreeJewelsPoe2Tests : SharedState
{
    const uint Tree = 24, Main = 1, Ruby = 1074674360, Emerald = 1065669911, Sapphire = 4200869335, Diamond = 419865063, TimeLostRuby = 1337855355;
    const ushort AttackDamage = 7096, AttackSpeed = 55214, RadiusAttackDamage = 5863, MediumRadius = 13144, LargeRadius = 47562, SmallEffect = 46190, NotableEffect = 9234,
        LifeRecoup = 31843;
    // Socket 31 of the client's list and what is around it: two small passives with 8 % attack damage (at 580 and 608), a notable with
    // 20 % (at 770), another small one with 8 % (at 907) and an attribute node (at 693).
    const ushort Socket = 36578, Small = 33974, OtherSmall = 51847, Notable = 31189, FarSmall = 64665, Attribute = 39298, Phylactery = 17788, Leylines = 36891;
    const byte Cell = 31, PhylacteryCell = 24, SinisterCell = 25;
    const ushort Sinister = 62152;
    const string Attack = "attack_damage_+%";

    static readonly bool Ready = PresetWorldPoe2.Ready && PresetWorldPoe2.PassiveTree.Jewels.Slots.Count > 0;

    public TreeJewelsPoe2Tests()
    {
        if (Ready) Poe2Uniques.Current = Uniques.Value;
    }

    static readonly Lazy<Poe2Uniques> Uniques = new(() => Poe2Uniques.Load(PresetWorldPoe2.Table("uniques.json")));

    static SavedItem Jewel(uint type, byte cell, uint inventory = Tree, ItemRarity rarity = ItemRarity.Magic, int level = 1, uint? name = null, bool corrupted = false, params (ushort Hash, int[] Values)[] mods) =>
        new(inventory, cell, 0, type, 1, 80, (byte)rarity, level, [.. mods.Select(m => new SavedMod(m.Hash, m.Values))], Name: name is uint word ? [word] : null,
            Craft: corrupted ? new(Corrupted: true) : null);

    static InstanceSessionPoe2 World(IReadOnlyList<ushort> nodes, params SavedItem[] items) =>
        PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [.. nodes.Select(n => (int)n)], items: items);

    static int Stat(InstanceSessionPoe2 s, string stat) => s.PlayerStatBag().GetValueOrDefault(stat);

    static byte[] PickUp(uint inventory, uint item) => Convert.FromHexString("002A00" + inventory.ToString("X8") + item.ToString("X8") + "000000");
    static byte[] Place(uint inventory, uint x) => Convert.FromHexString("002C00" + inventory.ToString("X8") + x.ToString("X8") + "00000000" + "00" + "0000");

    static bool Moved(InstanceSessionPoe2 s, byte cell)
    {
        s.Handle(PickUp(Main, s.MainInventory[0].Id), 1);
        s.Handle(Place(Tree, cell), 1);
        return s.TreeJewels.Any(e => e.X == cell);
    }

    static SavedItem Made(string name, int seed, byte cell)
    {
        var item = ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(seed))!;
        return new(Tree, cell, 0, item.TypeHash, 1, 80, (byte)item.Rarity, 1, [.. item.Mods.Select(m => new SavedMod(m.Hash, [.. m.Values]))], Name: [.. item.NameWords], Craft: new(Corrupted: true));
    }

    // "Allocates {0}", three times: the notables of its values, each once, and none twice that the character has himself.
    [Fact]
    public void Megalomaniac_grants_its_notables()
    {
        if (!Ready) return;
        for (int seed = 1; seed <= 12; seed++)
        {
            var jewel = Made("Megalomaniac", seed, Cell);
            var notables = jewel.Mods!.SelectMany(m => m.Values).Select(v => PresetWorldPoe2.Passives.Find((ushort)v)!).ToList();
            Assert.Equal((3, 3), (notables.Count, notables.Distinct().Count()));
            Assert.All(notables, n => Assert.True(n.Notable));
            Dictionary<string, int> Apart(params ushort[] own)
            {
                var (with, without) = (World([Socket, .. own], jewel).PlayerStatBag(), World([Socket, .. own]).PlayerStatBag());
                return with.Keys.Union(without.Keys).Select(k => (k, with.GetValueOrDefault(k) - without.GetValueOrDefault(k))).Where(x => x.Item2 != 0 && !x.k.StartsWith("unique_jewel_", StringComparison.Ordinal)).ToDictionary(x => x.k, x => x.Item2);
            }
            Dictionary<string, int> Sum(IEnumerable<Poe2Passives.Node> of) => of.SelectMany(n => n.Stats).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Sum(s => s.Value));
            var (all, none) = (Apart(), Apart([.. notables.Select(n => n.GraphId)]));
            foreach (var (id, value) in Sum(notables)) Assert.True(all.GetValueOrDefault(id) == value, $"{seed}: {id} {all.GetValueOrDefault(id)} instead of {value}");
            Assert.Empty(none);
        }
    }

    // The keystone of the index's row in the client's PassiveKeystoneList.
    [Fact]
    public void Flesh_Crucible_grants_its_keystone()
    {
        if (!Ready) return;
        string path = PresetWorldPoe2.Table(Path.Combine("client-tables", "PassiveKeystoneList.json"));
        if (!File.Exists(path)) return;
        using var table = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        static string Plain(string name) => string.Concat(name.Trim('[', ']').Split('|')[^1].Where(char.IsLetter)).ToLowerInvariant();
        var names = table.RootElement.EnumerateArray().Select(r => Plain(r.GetProperty("DisplayText").GetString()!)).ToList();
        Assert.Equal(38, names.Count);
        var jewel = Made("Flesh Crucible", 1, Cell);
        for (int index = 1; index <= names.Count; index++)
        {
            var keystone = PresetWorldPoe2.Passives.Find((ushort)Poe2UniqueJewels.KeystoneOf(index))!;
            Assert.True(keystone.Keystone);
            // Trarthan Rebellion Technique is what the list calls Trarthan Ingenuity, the one keystone left over (inferred).
            if (index != 37) Assert.Equal(names[index - 1], Plain(keystone.Name));
            var s = World([Socket], jewel with { Mods = [new(jewel.Mods![0].Hash, [index])] });
            foreach (var stat in keystone.Stats) Assert.Equal(stat.Value, Stat(s, stat.Id));
        }
        Assert.Equal(38, Enumerable.Range(1, 38).Select(Poe2UniqueJewels.KeystoneOf).Distinct().Count());
        Assert.Equal((0, 0), (Poe2UniqueJewels.KeystoneOf(0), Poe2UniqueJewels.KeystoneOf(39)));
    }

    [Fact]
    public void A_jewel_goes_into_an_allocated_socket_counts_there_and_is_saved_with_its_cell()
    {
        if (!Ready) return;
        var s = World([Socket], Jewel(Ruby, 0, Main, mods: (AttackDamage, [10])));
        Assert.Equal(0, Stat(s, Attack));
        Assert.True(Moved(s, Cell));
        Assert.Equal(10, Stat(s, Attack));
        var saved = Assert.Single(s.SavedItems, i => i.InventoryId == Tree);
        Assert.Equal((Cell, Ruby), (saved.X, saved.TypeHash));
        // As it comes back on the next entry.
        Assert.Equal(10, Stat(World([Socket], saved), Attack));
        // The refund is refused while the jewel is in, of the socket and of the whole tree ("All jewels need to be removed ...").
        s.Handle(Convert.FromHexString("003E00" + Socket.ToString("X4") + "00"), 2);
        Assert.Contains(Poe2Passives.Encode(Socket, 0), s.Passives);
        // Taken out, it counts no more, and the socket can go.
        s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 3);
        Assert.Empty(s.TreeJewels);
        Assert.Equal(0, Stat(s, Attack));
        s.Handle(Convert.FromHexString("003E00" + Socket.ToString("X4") + "00"), 4);
        Assert.DoesNotContain(Poe2Passives.Encode(Socket, 0), s.Passives);
    }

    [Fact]
    public void A_change_of_ascendancy_waits_until_the_phylactery_is_empty()
    {
        if (!Ready) return;
        var all = PresetWorldPoe2.PassiveTree.Ascendancies;
        var lich = all.Single(a => a.Row == PresetWorldPoe2.PassiveTree.Find(Phylactery)!.Ascendancy);
        var other = all.First(a => a.Character == lich.Character && a.Row != lich.Row && a.Base is null && !a.Disabled);
        var s = PresetWorldPoe2.WithTree(Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == lich.Character),
            [Phylactery, Poe2Passives.EncodeAscendancy((byte)lich.ClassNo)], items: [Jewel(Ruby, PhylacteryCell)],
            questFlags: [InstanceSessionPoe2.HaveAscendancyFlag, Poe2PassiveTree.CanRespecFlag]);
        byte[] choice = Convert.FromHexString("004100" + other.Row.ToString("X2"));
        s.Handle(choice, 1);
        Assert.Equal(lich.ClassNo, s.AscendancyClass);
        Assert.Contains(Poe2Passives.Encode(Phylactery, 0), s.Passives);
        s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 2);
        s.Handle(choice, 3);
        Assert.Equal(other.ClassNo, s.AscendancyClass);
        Assert.DoesNotContain(Poe2Passives.Encode(Phylactery, 0), s.Passives);
    }

    [Fact]
    public void A_socket_takes_only_what_the_clients_check_lets_in()
    {
        if (!Ready) return;
        SavedItem Held(uint type, ItemRarity rarity = ItemRarity.Magic, int level = 1, uint? name = null, params (ushort, int[])[] mods) => Jewel(type, 0, Main, rarity, level, name, false, mods);
        Assert.False(Moved(World([], Held(Ruby)), Cell));                       // the socket is not allocated
        Assert.False(Moved(World([Socket], Held(3529761442)), Cell));           // not a jewel (gloves)
        Assert.False(Moved(World([Socket], Held(Ruby, level: 91)), Cell));      // the character is level 90
        // The Lich's Crystalline Phylactery: no unique, no jewel with a radius.
        Assert.True(Moved(World([Phylactery], Held(Ruby, mods: (AttackDamage, [10]))), PhylacteryCell));
        Assert.False(Moved(World([Phylactery], Held(Ruby, ItemRarity.Unique, name: Word("Grand Spectrum"))), PhylacteryCell));
        Assert.False(Moved(World([Phylactery], Held(TimeLostRuby, mods: (MediumRadius, [150, 1]))), PhylacteryCell));
        // A Sinister socket: no unique.
        Assert.True(Moved(World([Sinister], Held(Ruby)), SinisterCell));
        Assert.False(Moved(World([Sinister], Held(Ruby, ItemRarity.Unique, name: Word("Grand Spectrum"))), SinisterCell));
        // Zarokh's Gift, "Sinister Jewel Socket": one more of them.
        const ushort Gift = 11184;
        byte gift = (byte)Enumerable.Range(0, PresetWorldPoe2.PassiveTree.Jewels.Slots.Count).First(c => PresetWorldPoe2.PassiveTree.Jewels.Slots[c].Node == Gift);
        Assert.True(PresetWorldPoe2.PassiveTree.Jewels.Slots[gift].Sinister);
        Assert.True(Moved(World([Gift], Held(Ruby)), gift));
        Assert.False(Moved(World([], Held(Ruby)), gift));
        Assert.False(Moved(World([Gift], Held(Ruby, ItemRarity.Unique, name: Word("Grand Spectrum"))), gift));
        Assert.Equal(10, Stat(World([Gift], Jewel(Ruby, gift, mods: (AttackDamage, [10]))), Attack) - Stat(World([Gift]), Attack));
        // Three of Grand Spectrum, one of The Adorned (UniqueJewelLimits).
        var cells = new byte[] { 0, 1, 2 };
        ushort[] sockets = [.. cells.Select(c => PresetWorldPoe2.PassiveTree.Jewels.Slots[c].Node), Socket];
        SavedItem In(string name, uint type, byte cell) => Jewel(type, cell, rarity: ItemRarity.Unique, name: Word(name));
        Assert.True(Moved(World(sockets, Held(Ruby, ItemRarity.Unique, name: Word("Grand Spectrum")), In("Grand Spectrum", Ruby, 0), In("Grand Spectrum", Ruby, 1)), Cell));
        Assert.False(Moved(World(sockets, [Held(Ruby, ItemRarity.Unique, name: Word("Grand Spectrum")), .. cells.Select(c => In("Grand Spectrum", Ruby, c))]), Cell));
        Assert.False(Moved(World(sockets, Held(Diamond, ItemRarity.Unique, name: Word("The Adorned")), In("The Adorned", Diamond, 0)), Cell));
    }

    static uint Word(string unique) => Uniques.Value.ByName(unique)!.Word!.Value;

    [Fact]
    public void A_radius_jewel_reaches_as_far_as_the_clients_multiplier_lets_it()
    {
        if (!Ready) return;
        ushort[] nodes = [Socket, Small, OtherSmall, Notable, FarSmall, Attribute];
        // 8 + 8 + 20 + 8 from the nodes themselves.
        Assert.Equal(44, Stat(World(nodes), Attack));
        // Without a larger radius (1000 x 0.84) the third small passive at 907 is outside; the notable and the attribute node get nothing.
        Assert.Equal(44 + 2 * 2, Stat(World(nodes, Jewel(TimeLostRuby, Cell, mods: (RadiusAttackDamage, [2]))), Attack));
        // Greater: 1150 x 0.84 = 966 reaches it.
        Assert.Equal(44 + 3 * 2, Stat(World(nodes, Jewel(TimeLostRuby, Cell, mods: [(MediumRadius, [150, 1]), (RadiusAttackDamage, [2])])), Attack));
        // A node that is not allocated grants nothing.
        Assert.Equal(8 + 2, Stat(World([Socket, Small], Jewel(TimeLostRuby, Cell, mods: (RadiusAttackDamage, [2]))), Attack));
        // What notables in the radius grant: the one notable, once.
        Assert.Equal(1, Stat(World(nodes, Jewel(TimeLostRuby, Cell, mods: (LifeRecoup, [1]))), "damage_taken_goes_to_life_over_4_seconds_%"));
    }

    [Fact]
    public void The_effect_of_passives_in_the_radius_raises_what_they_have_and_what_the_jewel_adds()
    {
        if (!Ready) return;
        ushort[] nodes = [Socket, Small, OtherSmall, Notable, FarSmall];
        // 25 % on the small ones: (8 + 2) x 1.25 = 12.5, cut to 12, twice; the notable 20, the one outside 8.
        Assert.Equal(12 + 12 + 20 + 8, Stat(World(nodes, Jewel(TimeLostRuby, Cell, mods: [(RadiusAttackDamage, [2]), (SmallEffect, [25])])), Attack));
        // 24 % on the notable: 20 x 1.24 = 24.8.
        Assert.Equal(8 + 8 + 24 + 8, Stat(World(nodes, Jewel(TimeLostRuby, Cell, mods: (NotableEffect, [24]))), Attack));
        // Grand: 1300 x 0.84, and 25 % less from the small ones, all three: 8 x 0.75 = 6.
        Assert.Equal(6 + 6 + 20 + 6, Stat(World(nodes, Jewel(TimeLostRuby, Cell, mods: (LargeRadius, [300, 2, -25]))), Attack));
    }

    // Liquid emotions' prefixes on a Time-Lost jewel: each passive in the radius that raises another element raises this one.
    [Theory]
    [InlineData("JewelRadiusIncLightningColdToFire", "fire")]
    [InlineData("JewelRadiusIncLightningFireToCold", "cold")]
    [InlineData("JewelRadiusIncColdFreToLightning", "lightning")]
    public void The_increases_to_two_elements_in_the_radius_turn_to_the_third(string mod, string to)
    {
        if (!Ready) return;
        ushort hash = PresetWorldPoe2.Mods.Mods.Single(m => m.Id == mod).Hash;
        string[] elements = ["fire", "cold", "lightning"];
        int looked = 0;
        for (byte cell = 0; cell < PresetWorldPoe2.PassiveTree.Jewels.Slots.Count; cell++)
        {
            var slot = PresetWorldPoe2.PassiveTree.Jewels.Slots[cell];
            if (slot.Sinister || slot.Rarities == 8) continue;
            // 1000 x 0.84 without a larger radius; the raising nodes near it, all three elements.
            var near = slot.Near.Where(n => PresetWorldPoe2.Passives.Find(n.Node)?.Stats.Any(s => elements.Any(e => s.Id == e + "_damage_+%")) == true).ToList();
            if (near.All(n => n.Distance > 840)) continue;
            ushort[] nodes = [slot.Node, .. near.Select(n => n.Node)];
            int Of(string element, bool inside) => near.Where(n => n.Distance <= 840 == inside).Sum(n => PresetWorldPoe2.Passives.Find(n.Node)!.Stats.Where(s => s.Id == element + "_damage_+%").Sum(s => s.Value));
            var s = World(nodes, Jewel(TimeLostRuby, cell, mods: (hash, [1])));
            foreach (string element in elements)
                Assert.Equal(Of(element, false) + (element == to ? elements.Sum(e => Of(e, true)) : 0), Stat(s, element + "_damage_+%"));
            looked++;
        }
        Assert.InRange(looked, 3, 100);
    }

    // "... on Hit while you have an Emerald and a Sapphire socketed in your tree" and its likes; the jewel with the line is one of them here.
    [Theory]
    [InlineData("CraftedJewelDebilitateOnHitWhileEmeraldSapphireSocketed", Emerald, Sapphire, Ruby)]
    [InlineData("CraftedJewelBlindOnHitWhileRubySapphireSocketed", Ruby, Sapphire, Emerald)]
    [InlineData("CraftedJewelExposureOnHitWhileRubyEmeraldSocketed", Ruby, Emerald, Diamond)]
    public void A_hit_weakens_while_two_kinds_of_jewel_are_in_the_tree(string mod, uint one, uint two, uint wrong)
    {
        if (!Ready) return;
        ushort hash = PresetWorldPoe2.Mods.Mods.Single(m => m.Id == mod).Hash;
        byte cell = (byte)Enumerable.Range(0, 20).First(c => PresetWorldPoe2.PassiveTree.Jewels.Slots[c] is { Sinister: false, Rarities: not 8 });
        ushort node = PresetWorldPoe2.PassiveTree.Jewels.Slots[cell].Node;
        (bool, bool, bool) After(uint second, bool allocated)
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, allocated ? [Socket, node] : [Socket], monsters: ItemWorldPoe2.Dummies(null, (205, 200)),
                items: [Jewel(one, Cell, mods: (hash, [1])), Jewel(second, cell)]);
            foreach (var _ in (System.Collections.IEnumerable)WornStats.Call(s, "UniqueAfterHit", 0, 100, true, 0u, 1.0)!) { }
            return (s.MonsterDebilitated(0, 1.5), s.MonsterBlinded(0, 1.5), s.MonsterExposure(0, Poe2DamageType.Fire, 1.5) > 0);
        }
        Assert.Equal((mod.Contains("Debilitate"), mod.Contains("Blind"), mod.Contains("Exposure")), After(two, true));
        Assert.Equal((false, false, false), After(wrong, true));
        Assert.Equal((false, false, false), After(two, false));
    }

    [Fact]
    public void The_phylactery_doubles_its_jewel_and_the_leylines_widen_a_radius()
    {
        if (!Ready) return;
        Assert.Equal(20, Stat(World([Phylactery], Jewel(Ruby, PhylacteryCell, mods: (AttackDamage, [10]))), Attack));
        // Baryanic Leylines, 40 % increased radius: 1400 x 0.84 reaches the small passive at 907.
        ushort[] nodes = [Socket, Small, OtherSmall, FarSmall];
        Assert.Equal(24 + 3 * 2, Stat(World([.. nodes, Leylines], Jewel(TimeLostRuby, Cell, mods: (RadiusAttackDamage, [2]))), Attack));
    }

    [Fact]
    public void The_Adorned_raises_corrupted_magic_jewels_and_Grand_Spectrum_counts_its_kind()
    {
        if (!Ready) return;
        var slots = PresetWorldPoe2.PassiveTree.Jewels.Slots;
        ushort[] nodes = [slots[0].Node, slots[1].Node, slots[2].Node, Sinister];
        var adorned = Jewel(Diamond, 0, rarity: ItemRarity.Unique, name: Word("The Adorned"), mods: (11126, [50]));
        Assert.Equal(15 + 10, Stat(World(nodes, adorned, Jewel(Ruby, 1, corrupted: true, mods: (AttackDamage, [10])), Jewel(Ruby, 2, mods: (AttackDamage, [10]))), Attack));
        // A rare jewel is not raised, nor one in a Sinister socket.
        Assert.Equal(10, Stat(World(nodes, adorned, Jewel(Ruby, 1, rarity: ItemRarity.Rare, corrupted: true, mods: (AttackDamage, [10]))), Attack));
        Assert.Equal(10, Stat(World(nodes, adorned, Jewel(Ruby, SinisterCell, corrupted: true, mods: (AttackDamage, [10]))), Attack));
        // 2 % increased maximum life per socketed Grand Spectrum: three of them give 3 x 2 x 3 %.
        SavedItem Spectrum(byte cell) => Jewel(Ruby, cell, rarity: ItemRarity.Unique, name: Word("Grand Spectrum"), mods: (30038, [2, 1]));
        // One rule for jewels and anything else: the sheet's own sum.
        static int Life(InstanceSessionPoe2 s) => ((IEnumerable<(string Id, uint Key, int Value)>)WornStats.Call(s, "UniqueSheetStats", s.PlayerStatBag())!).Where(l => l.Id == "maximum_life_+%").Sum(l => l.Value)
            + Stat(s, "maximum_life_+%");
        Assert.Equal(2, Life(World(nodes, Spectrum(0))));
        Assert.Equal(18, Life(World(nodes, Spectrum(0), Spectrum(1), Spectrum(2))));
    }

    [Fact]
    public void A_jewel_in_the_tree_raises_the_damage_of_a_hit()
    {
        if (!Ready) return;
        double Dealt(params SavedItem[] items)
        {
            var target = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(205, 200, 100_000_000, MonsterObjectPoe2.BaseComponents));
            var s = PresetWorldPoe2.WithTree(CharacterClass.Warrior, [Socket], items: items, monsters: [target]);
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            s.BonusPlayerStats["global_always_hit"] = 1;
            Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf("One Hand Mace")).Result is { Ok: true });
            double t = PlayerStatBenchPoe2.Play(s, 0.05, 0.2);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            for (double end = t + 4; t < end && s.MonsterLife(0) == 100_000_000;) t = PlayerStatBenchPoe2.Play(s, t, t + 0.03);
            return 100_000_000 - s.MonsterLife(0);
        }
        double plain = Dealt(), with = Dealt(Jewel(Ruby, Cell, mods: (AttackDamage, [100])));
        Assert.True(plain > 0);
        Assert.Equal(2, with / plain, 0.1);
    }

    // An attribute passive is asked for as one of its choices, as the client does; without one it is refused, connected or not.
    static bool Takes(InstanceSessionPoe2 s, ushort node)
    {
        ushort choice = PresetWorldPoe2.Passives.Find(node)?.Choices is [ushort first, ..] ? first : (ushort)0;
        s.Handle(new GameServer.Core.Protocol.Login.LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(0).U16(choice).U8(0).ToArray(), 1);
        return s.Passives.Contains(Poe2Passives.Encode(node, choice));
    }

    [Fact]
    public void Entwined_Realities_opens_the_passives_around_an_allocated_keystone()
    {
        if (!Ready) return;
        const ushort entwined = 32905, keystone = 19288, near = 38694, beyond = 18115, socket = Socket;
        Assert.False(Takes(World([keystone]), near));
        Assert.False(Takes(World([entwined]), near));
        var s = World([entwined, keystone]);
        Assert.True(Takes(s, near));        // 877 of 966
        Assert.False(Takes(s, beyond));     // 1054
        Assert.False(Takes(s, socket));     // 749, but a jewel socket
        // The keystone stays while a passive hangs on it.
        s.Handle(Convert.FromHexString("003E00" + keystone.ToString("X4") + "00"), 2);
        Assert.Contains(Poe2Passives.Encode(keystone, 0), s.Passives);
    }

    // Controlled Metamorphosis' mod, without its ring: with the ring's stat too, the client's own radius functions give an empty
    // ring (outer 800, inner 1250), so what the unique reaches in the game is open.
    [Fact]
    public void A_jewel_opens_unconnected_passives_in_its_radius_and_stays_while_one_is_taken()
    {
        if (!Ready) return;
        const ushort inside = 31112, outside = Notable;
        Assert.False(Takes(World([Socket]), inside));
        var s = World([Socket], Jewel(Diamond, Cell, rarity: ItemRarity.Unique, name: Word("Controlled Metamorphosis"), mods: (52686, [1, 800])));
        Assert.True(Takes(s, inside));       // 241 of 800 x 0.84
        Assert.False(Takes(s, outside));     // 770
        s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 3);
        Assert.Single(s.TreeJewels);
    }

    [Fact]
    public void Split_Personality_lets_the_tree_grow_from_another_start()
    {
        if (!Ready) return;
        var tree = PresetWorldPoe2.PassiveTree;
        // A passive beside the Sorceress's start.
        ushort beside = tree.Find(tree.ClassRoots(1).Single())!.Adjacent.First(n => tree.Find(n) is { Ascendancy: null });
        Assert.False(Takes(World([Socket]), beside));
        var s = World([Socket], Jewel(Ruby, Cell, rarity: ItemRarity.Unique, name: Word("Split Personality"), mods: (30699, [1])));
        Assert.True(Takes(s, beside));
        // The jewel stays while the passive is there.
        s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 3);
        Assert.Single(s.TreeJewels);
        s.Handle(Convert.FromHexString("003E00" + beside.ToString("X4") + "00"), 4);
        s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 5);
        Assert.Empty(s.TreeJewels);
    }

    const uint TimeLostDiamond = 295950615;
    const byte OtherCell = 0;
    const ushort OtherSocket = 26725, Lesser = 65054, Moderate = 9707, Greater = 5022, FireResistance = 17800, AddedFire = 56917;

    static bool Affinities => Ready && ItemWorldPoe2.Ready && File.Exists(PresetWorldPoe2.Table("unique-jewels.json"));

    static void UseAffinities() => Poe2UniqueJewels.Current = Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json"));

    static SavedItem Worn(string name, byte row, params ushort[] fire) => ItemWorldPoe2.Item(ItemWorldPoe2.Base(name), fire.Select(h => h == AddedFire ? new SavedMod(h, [1, 3]) : new SavedMod(h, [6])))
        with { InventoryId = ItemWorldPoe2.Inventory(row) };

    // Lesser Molten Affinity: 10% increased Fire Damage, +12% to Fire Resistance, +1% to its maximum; the second of the Moderate ones,
    // Scorching: +1% to the maximum, 20% reduced effect of Ignite on the player, Ignites 12% faster.
    [Fact]
    public void An_affinity_grants_one_bonus_more_for_each_equipped_item_with_a_modifier_of_its_kind()
    {
        if (!Affinities) return;
        UseAffinities();
        var jewel = Jewel(Diamond, Cell, rarity: ItemRarity.Unique, name: Word("Pale Sovereign's Demand"), mods: [(Lesser, [1]), (Moderate, [2])]);
        var worn = new[] { Worn("Iron Ring", Poe2Equipment.Ring1Row, FireResistance), Worn("Lapis Amulet", Poe2Equipment.AmuletRow, FireResistance, AddedFire),
            Worn("Rawhide Belt", Poe2Equipment.BeltRow, FireResistance) };
        string[] stats = ["fire_damage_+%", "base_fire_damage_resistance_%", "base_maximum_fire_damage_resistance_%", "ignite_effect_on_self_+%", "faster_burn_%"];
        int[] Gain(InstanceSessionPoe2 with, InstanceSessionPoe2 without) => [.. stats.Select(x => Stat(with, x) - Stat(without, x))];
        int[][] expected = [[0, 0, 0, 0, 0], [10, 0, 1, 0, 0], [10, 12, 1, -20, 0], [10, 12, 2, -20, 12]];
        for (int n = 0; n <= 3; n++)
        {
            var s = World([Socket], [jewel, .. worn.Take(n)]);
            Assert.Equal(expected[n], Gain(s, World([Socket], [.. worn.Take(n)])));
            Assert.Equal((n, 1), (Stat(s, "number_of_equipped_items_with_fire_mods"), Stat(s, "is_tracking_fire_mod_affinity")));
            Assert.Equal(0, Stat(s, "number_of_equipped_items_with_cold_mods"));
        }
        // Greater Molten Affinity, the first two of its seven: +20% to Fire Resistance, 33% reduced effect of Ignite on the player.
        var greater = Jewel(Diamond, Cell, rarity: ItemRarity.Unique, name: Word("Pale Sovereign's Demand"), mods: [(Lesser, [2]), (Moderate, [2]), (Greater, [1])]);
        Assert.Equal([0, 20, 1, -53, 0], Gain(World([Socket], greater, worn[0], worn[1]), World([Socket], worn[0], worn[1])));
        // An item without such a modifier, and a jewel in the tree, count nothing.
        var other = World([Socket, OtherSocket], jewel, worn[0], Worn("Iron Ring", Poe2Equipment.Ring2Row), Jewel(Ruby, OtherCell, mods: (AttackDamage, [10])));
        Assert.Equal(1, Stat(other, "number_of_equipped_items_with_fire_mods"));
        // It follows the items while they are taken off and put on.
        var play = World([Socket], [jewel, .. worn]);
        ItemWorldPoe2.TakeOff(play, Poe2Equipment.BeltRow, 1);
        Assert.Equal(expected[2], Gain(play, World([Socket], worn[0], worn[1])));
        Assert.True(ItemWorldPoe2.PutOn(play, ItemWorldPoe2.Base("Rawhide Belt").Hash, Poe2Equipment.BeltRow, 2));
        Assert.Equal(expected[3], Gain(play, World([Socket], worn)));
        // Without its socket the jewel gives nothing.
        Assert.Equal([0, 0, 0, 0, 0], Gain(World([], [jewel, .. worn]), World([], worn)));
    }

    [Fact]
    public void Every_affinity_grants_all_its_bonuses_in_their_order()
    {
        if (!Affinities) return;
        UseAffinities();
        var table = Poe2UniqueJewels.Current;
        Assert.Equal(97, table.Affinities.Count);
        Assert.Equal([3, 5, 7], table.Affinities.GroupBy(a => a.Tier).OrderBy(g => g.Key).Select(g => g.Select(a => a.Bonuses.Count).Distinct().Single()));
        foreach (var affinity in table.Affinities)
            Assert.Equal(affinity, Assert.Single(table.AffinitiesOf(new Dictionary<string, int> { [table.Tiers[affinity.Tier]] = affinity.Number })));
        Assert.All(table.Affinities.SelectMany(a => a.Bonuses), b => Assert.True(b.Key != 0 && b.Value != 0, b.Id));
        // An item with several modifiers of a kind counts once, and one of each kind it has.
        var item = ItemWorldPoe2.Uniques.Create("Pale Sovereign's Demand", ItemWorldPoe2.Types, new Random(1))! with
            { Mods = [new(ModSection.Explicit, FireResistance, [6]), new(ModSection.Explicit, AddedFire, [1, 3])] };
        Assert.Equal(["fire", "attack", "resistance"], table.Kinds.Zip(table.Count([item])).Where(k => k.Second == 1).Select(k => k.First.Tag));
    }

    [Fact]
    public void Pale_Sovereigns_Demand_and_Against_the_Darkness_roll_their_modifiers_and_keep_them()
    {
        if (!Affinities) return;
        UseAffinities();
        Item Made(string name, int seed) => ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(seed))!;
        var demands = Enumerable.Range(0, 200).Select(n => Made("Pale Sovereign's Demand", n)).ToList();
        Assert.All(demands, i => Assert.Equal([Lesser, Moderate], i.Mods.Take(2).Select(m => m.Hash)));
        Assert.Equal([2, 3], demands.Select(i => i.Mods.Count).Distinct().Order());
        Assert.All(demands.Where(i => i.Mods.Count == 3), i => Assert.Equal(Greater, i.Mods[2].Hash));
        Assert.Equal(Enumerable.Range(1, 19), demands.Select(i => i.Mods[0].Values[0]).Distinct().Order());
        var darkness = Enumerable.Range(0, 400).Select(n => Made("Against the Darkness", n).Mods.Where(m => m.Section == ModSection.Explicit).ToList()).ToList();
        Assert.All(darkness, m => Assert.Equal(2, m.Select(x => x.Hash).Distinct().Count()));
        Assert.Equal(25, darkness.SelectMany(m => m).Select(m => m.Hash).Distinct().Count());
        // As they come back from the save; a modifier of the other's pool does not.
        foreach (var (name, type) in new[] { ("Pale Sovereign's Demand", Diamond), ("Against the Darkness", TimeLostDiamond) })
        {
            var mods = Made(name, 3).Mods.Where(m => m.Section == ModSection.Explicit).Select(m => (m.Hash, m.Values.ToArray())).ToArray();
            var s = World([Socket], Jewel(type, 0, Main, ItemRarity.Unique, name: Word(name), mods: mods));
            Assert.True(Moved(s, Cell));
            Assert.Equal(mods.Select(m => m.Hash), Assert.Single(s.SavedItems, i => i.InventoryId == Tree).Mods!.Where(m => mods.Any(x => x.Hash == m.Hash)).Select(m => m.Hash));
        }
        ushort strange = darkness[0][0].Hash;
        var refused = World([Socket], Jewel(Diamond, Cell, rarity: ItemRarity.Unique, name: Word("Pale Sovereign's Demand"), mods: [(Lesser, [1]), (strange, [.. darkness[0][0].Values])]));
        Assert.Equal([Lesser], refused.TreeJewels[0].Item.Mods.Select(m => m.Hash));
    }

    // Time-Lost Diamond: radius 1000 x 0.84 = 840. What its small and its notable passives grant is Mods.RadiusJewelType's.
    [Fact]
    public void Against_the_Darkness_adds_to_the_passives_in_its_radius()
    {
        if (!Affinities) return;
        UseAffinities();
        const ushort cold = 31365, spirit = 61834;
        InstanceSessionPoe2 With(params ushort[] nodes) => World([Socket, .. nodes], Jewel(TimeLostDiamond, Cell, rarity: ItemRarity.Unique, name: Word("Against the Darkness"), mods: [(cold, [3]), (spirit, [7])]));
        (int, int) Gain(params ushort[] nodes) => (Stat(With(nodes), "base_cold_damage_resistance_%") - Stat(World([Socket, .. nodes]), "base_cold_damage_resistance_%"),
            Stat(With(nodes), "base_spirit") - Stat(World([Socket, .. nodes]), "base_spirit"));
        Assert.Equal((0, 0), Gain());
        Assert.Equal((3, 0), Gain(Small));
        Assert.Equal((6, 7), Gain(Small, OtherSmall, Notable));
        Assert.Equal((0, 0), Gain(FarSmall));       // at 907
        Assert.Equal((0, 0), Gain(Attribute));
    }

    [Fact]
    public void Against_the_Darkness_silences_allocated_small_passives_and_grants_the_unallocated()
    {
        if (!Affinities) return;
        UseAffinities();
        const ushort copy = 49532, nothing = 997, cold = 31365;
        InstanceSessionPoe2 With(params (ushort, int[])[] mods) => World([Socket, Small, Notable], Jewel(TimeLostDiamond, Cell, rarity: ItemRarity.Unique, name: Word("Against the Darkness"), mods: mods));
        int plain = Stat(World([Socket, Small, Notable]), Attack);
        Assert.Equal(28, plain);
        // "Allocated Small Passive Skills in Radius grant nothing", not what the jewel adds to them either; the notable stays.
        var silent = With((nothing, [1]), (cold, [3]));
        Assert.Equal(20, Stat(silent, Attack));
        Assert.Equal(Stat(World([Socket]), "base_cold_damage_resistance_%"), Stat(silent, "base_cold_damage_resistance_%"));
        // "Grants all bonuses of Unallocated Small Passive Skills in Radius": the modifier brings a radius of 1000 of its own, which the
        // client's sum adds to the base's. No keystone, notable or socket; an attribute passive without a choice has no bonus.
        var reached = PresetWorldPoe2.PassiveTree.Jewels.Slots.First(x => x.Node == Socket).Near.Where(n => n.Distance <= 1680 && n.Node != Small)
            .Select(n => PresetWorldPoe2.Passives.Find(n.Node)!).Where(n => n is { Keystone: false, Notable: false, JewelSocket: false }).ToList();
        int Sum(string stat) => reached.SelectMany(n => n.Stats).Where(x => x.Id == stat).Sum(x => x.Value);
        Assert.True(Sum(Attack) >= 16 && Sum("grenade_skill_damage_+%") > 0);
        var copied = With((copy, [1, 1000]));
        Assert.Equal((plain + Sum(Attack), Sum("grenade_skill_damage_+%"), 0), (Stat(copied, Attack), Stat(copied, "grenade_skill_damage_+%"), Stat(copied, "keystone_glancing_blows")));
        var both = With((nothing, [1]), (copy, [1, 1000]));
        Assert.Equal(20 + Sum(Attack), Stat(both, Attack));
        // What the jewel makes the small ones grant is copied with them.
        Assert.Equal(3 * (reached.Count(n => !n.Attribute) + 1), Stat(With((copy, [1, 1000]), (cold, [3])), "base_cold_damage_resistance_%") - Stat(World([Socket]), "base_cold_damage_resistance_%"));
    }

    [Fact]
    public void From_Nothing_opens_the_passives_round_the_keystone_it_names()
    {
        if (!Ready) return;
        var around = PresetWorldPoe2.PassiveTree.Jewels.Keystones;
        var stat = Uniques.Value.ByName("From Nothing")!.Mods.Single().Stats[0];
        Assert.Equal(38, stat.Pick!.Length);
        bool Plain(ushort n) => PresetWorldPoe2.Passives.Find(n) is { Keystone: false, JewelSocket: false } && PresetWorldPoe2.PassiveTree.Find(n) is { Ascendancy: null };
        foreach (ushort keystone in new[] { (ushort)stat.Pick[0], (ushort)stat.Pick[20] })
        {
            // Radius 1000 x 0.84.
            ushort inside = around[keystone].Last(n => n.Distance <= 840 && Plain(n.Node)).Node, outside = around[keystone].First(n => n.Distance > 840 && Plain(n.Node)).Node;
            InstanceSessionPoe2 With() => World([Socket], Jewel(Diamond, Cell, rarity: ItemRarity.Unique, name: Word("From Nothing"), mods: (50631, [keystone, 1000])));
            Assert.False(Takes(World([Socket]), inside));
            Assert.False(Takes(With(), outside));
            Assert.False(Takes(With(), keystone));
            var s = With();
            Assert.True(Takes(s, inside));
            // The jewel stays while a passive hangs on it.
            s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 3);
            Assert.Single(s.TreeJewels);
            s.Handle(Convert.FromHexString("003E00" + inside.ToString("X4") + "00"), 4);
            s.Handle(PickUp(Tree, s.TreeJewels[0].Id), 5);
            Assert.Empty(s.TreeJewels);
        }
    }

    // What the jewel makes of a passive is Poe2TimelessJewels', checked against the client's own numbers in TimelessJewelsPoe2Tests; here
    // that the character has it, and no longer what the passive had. Radius 1500 x 0.84 = 1260.
    [Theory]
    [InlineData("Heroic Tragedy", 62130, 6, 3)]
    [InlineData("Undying Hate", 19663, 7, 5)]
    public void A_timeless_jewel_conquers_the_passives_in_its_radius(string name, int hash, int version, int conquerors)
    {
        if (!Ready || !File.Exists(PresetWorldPoe2.Table("timeless-jewels.json"))) return;
        Poe2TimelessJewels.Current = Poe2TimelessJewels.Load(PresetWorldPoe2.Table("timeless-jewels.json"));
        const ushort keystone = 19288;
        uint type = ItemWorldPoe2.Types["Metadata/Items/Jewels/JewelTimeless"].Hash;
        var near = PresetWorldPoe2.PassiveTree.Jewels.Slots.First(x => x.Node == Socket).Near;
        for (int conqueror = 1; conqueror <= conquerors; conqueror++)
        {
            var values = new Dictionary<string, int> { ["local_unique_jewel_alternate_tree_version"] = version, ["local_unique_jewel_alternate_tree_keystone"] = conqueror,
                ["local_unique_jewel_alternate_tree_internal_revision"] = 1 };
            var jewel = Jewel(type, Cell, rarity: ItemRarity.Unique, name: Word(name), mods: ((ushort)hash, [version, 500, conqueror, 1500, 1, 1, 0]));
            ushort beyond = near.First(n => n.Distance > 1260 && PresetWorldPoe2.Passives.Find(n.Node) is { Notable: true }).Node;
            foreach (var (node, kind) in new[] { (Notable, Poe2TimelessJewels.Notable), (Small, Poe2TimelessJewels.Small), (keystone, Poe2TimelessJewels.Keystone), (beyond, 0) })
            {
                InstanceSessionPoe2 plain = World([Socket, node]), with = World([Socket, node], jewel), empty = World([Socket]);
                var own = PresetWorldPoe2.Passives.Find(node)!.Stats;
                var conquest = kind == 0 ? null : Poe2TimelessJewels.Current.Conquer(node, kind, values);
                Assert.Equal(kind == Poe2TimelessJewels.Small ? version == 7 : kind != 0, conquest?.Instead is not null);
                var expected = new Dictionary<string, int>();
                foreach (var (id, value) in (conquest?.Instead is null ? own.Select(x => (x.Id, x.Value)) : []).Concat(conquest?.Stats ?? [])) expected[id] = expected.GetValueOrDefault(id) + value;
                foreach (string id in own.Select(x => x.Id).Concat(expected.Keys).Distinct())
                    Assert.True(expected.GetValueOrDefault(id) == Stat(with, id) - Stat(empty, id), $"{name} {conqueror} {node}: {id} {Stat(with, id) - Stat(empty, id)}, not {expected.GetValueOrDefault(id)}");
                if (conquest?.Instead is null) Assert.All(own, x => Assert.Equal(Stat(plain, x.Id), Stat(with, x.Id)));
            }
        }
    }
}
