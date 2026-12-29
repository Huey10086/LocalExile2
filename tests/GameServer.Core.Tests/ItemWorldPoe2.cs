using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>A level 100 character with chosen items on the real data tables, for the tests of what an item's stats do
/// (ItemStat*Poe2Tests). The tables are not in git: <see cref="Ready"/> is false without them. The uniques are the process's
/// own table: set <see cref="Poe2Uniques.Current"/> to <see cref="Uniques"/> in a class derived from SharedState.</summary>
static class ItemWorldPoe2
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    // Game_POE2_TEST_DATA: another whole data/poe2 folder, as in PresetWorldPoe2.
    internal static string Table(string name) => Environment.GetEnvironmentVariable("Game_POE2_TEST_DATA") is { Length: > 0 } other ? Path.Combine(other, name) : Path.Combine(FindRoot(), "data", "poe2", name);

    public static bool Ready => PresetWorldPoe2.Ready && File.Exists(Table("uniques.json"));

    internal static readonly Lazy<Poe2CraftingData> Crafting = new(() => Poe2CraftingData.Load(Table("crafting.json")));
    static readonly Lazy<Poe2ModTable> ModTable = new(() =>
    {
        var table = Poe2ModTable.Load(Table("mods.json"));
        (table.Unscalable, table.QualityTags) = (Crafting.Value.Unscalable, Crafting.Value.QualityTags);
        return table;
    });
    /// <summary>The crafting data for items with a catalyst's quality, which is named by it; the others are worn without.</summary>
    public static Poe2CraftingData? CraftingOf(IEnumerable<SavedItem>? items) => items?.Any(i => i.Craft?.QualityType is > 0) == true ? Crafting.Value : null;
    static readonly Lazy<Poe2Uniques> UniqueTable = new(() => { var t = Poe2Uniques.Load(Table("uniques.json")); t.Affixes = ModTable.Value; return t; });
    static readonly Lazy<Poe2ModSkills> ModSkillTable = new(() => Poe2ModSkills.Load(PresetWorldPoe2.Gems, Table("mod-skills.json")));
    /// <summary>The skills that modifiers grant; as the uniques, for <see cref="Poe2ModSkills.Current"/>.</summary>
    public static Poe2ModSkills ModSkills => ModSkillTable.Value;
    // The attribute requirements are lifted by a made passive node: the worn items ask for it while the session is made.
    const ushort NoRequirements = 65000;
    static Poe2Passives Nodes(ushort? node) => new(new Dictionary<ushort, Poe2Passives.Node>
        {
            [NoRequirements] = new(NoRequirements, "bench", "Bench", [("global_no_attribute_requirements", 0, 1)]),
            [node ?? WisdomOfTheMaji] = new(node ?? WisdomOfTheMaji, "node", "A node of the tree", [.. PresetWorldPoe2.Passives.ModifiersOf([node ?? WisdomOfTheMaji])]),
        });

    /// <summary>The Shaman's notable, with its own stats of the tree's table.</summary>
    public const ushort WisdomOfTheMaji = 42253;

    /// <summary>The Martial Artist's notable that makes worn gloves Fists of Stone.</summary>
    public const ushort WayOfTheStonefist = 39595;
    static readonly Lazy<Poe2Buffs> BuffTable = new(() => Poe2Buffs.Load(Table("buffs.json")));
    public static Poe2ModTable Mods => ModTable.Value;
    public static Poe2Uniques Uniques => UniqueTable.Value;
    public static IReadOnlyDictionary<string, Poe2Items.ItemType> Types => PresetWorldPoe2.Items;

    public const uint Main = 1;
    public static uint Inventory(byte row) => row + 1u;

    /// <summary>The same part of every roll's range: 0 the lowest, just under 1 the highest (and no critical hit).</summary>
    public sealed class Always(double part) : SteadyRandom
    {
        public override double NextDouble() => part;
        protected override double Sample() => part;
        public override int Next() => (int)(part * int.MaxValue);
        public override int Next(int max) => Next(0, max);
        public override int Next(int min, int max) => max <= min ? min : (int)Math.Min(max - 1, min + (long)(part * ((long)max - min)));
    }

    public static Poe2Items.ItemType Base(string name) => Types.Values.Where(t => t.Name == name && Poe2Items.IsGearBase(t)).OrderBy(t => t.Row).First();

    /// <summary>A class's base without an implicit (or, of a class whose bases all have one, any: <see cref="Item"/> leaves it off).</summary>
    public static Poe2Items.ItemType Plain(string className) => Types.Values.Where(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t)
        && ItemRecord.CanSerialize(t.Components)).OrderBy(t => t.Implicits?.Length > 0).ThenByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();

    /// <summary>An item with these mods (by HASH16) and no implicit but the given ones.</summary>
    public static SavedItem Item(Poe2Items.ItemType type, IEnumerable<SavedMod>? mods = null, IEnumerable<SavedMod>? implicits = null,
        int quality = 0, bool unique = false, IReadOnlyList<uint>? sockets = null, int level = 1, uint? word = null) =>
        new(Main, 0, 0, type.Hash, 1, ItemLevel: 100, Rarity: (byte)(unique ? ItemRarity.Unique : ItemRarity.Rare), RequiredLevel: level,
            Mods: [.. mods ?? []], Implicits: [.. implicits ?? []], Name: word is { } w ? [w] : null,
            Craft: quality != 0 || sockets is not null ? new SavedCraft(Quality: (byte)quality, Sockets: sockets) : null);

    /// <summary>A mod of the table by Id with these values (null: each stat's highest).</summary>
    public static SavedMod Mod(string id, params int[] values)
    {
        var mod = Mods.ById(id) ?? throw new ArgumentException(id);
        return new(mod.Hash, values.Length > 0 ? values : [.. mod.Stats.Select(s => s.Max)]);
    }

    /// <summary>The first mod of the table with exactly these stats, with these values.</summary>
    public static SavedMod With(params (string Stat, int Value)[] stats)
    {
        var ids = stats.Select(s => s.Stat);
        ushort hash = Mods.Mods.FirstOrDefault(m => m.Stats.Select(s => s.Id).SequenceEqual(ids))?.Hash
            ?? Uniques.All.SelectMany(u => u.Mods).FirstOrDefault(m => m.Stats.Select(s => s.Id).SequenceEqual(ids))?.Hash
            ?? throw new ArgumentException(string.Join(", ", ids));
        return new(hash, [.. stats.Select(s => s.Value)]);
    }

    /// <summary>A level 100 character at (200, 200), everything in <paramref name="items"/> at its inventory; the attribute
    /// requirements do not count unless <paramref name="requirements"/>.</summary>
    public static InstanceSessionPoe2 World(IEnumerable<SavedItem> items, CharacterClass @class = CharacterClass.Warrior, IReadOnlyList<Poe2Monster>? monsters = null,
        IReadOnlyList<SavedGem>? gems = null, double roll = 0.999999, bool requirements = false, int level = 100, ushort? node = null,
        IReadOnlyList<ServerObjectPoe2>? serverObjects = null, IEnumerable<string>? flags = null, Random? random = null, Action<IReadOnlyList<SavedItem>>? onItems = null, Poe2CraftingData? craftingData = null, IReadOnlyList<int>? switches = null, Func<int, int, bool>? walkable = null)
    {
        var row = Poe2Classes.Of(@class);
        var starts = Enumerable.Range(0, 100).Select(l => (uint)(l * 1000)).ToList();
        var sheet = Poe2CharacterStats.For(row, level, []);
        var table = PresetWorldPoe2.Gems;
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: starts[level - 1],
            Skills: [.. Poe2StartingSkills.For(row, null), .. InstanceGemsPoe2.Skills(table, Poe2SavedGems.ToRows(table, gems ?? [], out _), InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, null)))]);
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: monsters, random: random ?? new Always(roll), levelStarts: starts, walkable: walkable,
            itemTypes: Types, passives: [.. requirements ? [] : new int[] { NoRequirements }, .. node is { } n ? new int[] { n } : []], passiveNodes: Nodes(node), savedGems: gems ?? [], gemTable: table, items: items, mods: Mods, onItems: onItems, craftingData: craftingData ?? CraftingOf(items),
            serverObjects: serverObjects ?? [], questFlags: flags ?? [], minionAt: at => PresetWorldPoe2.Minion(Poe2Monsters.UnearthMinion, at), area: serverObjects is null ? null : Poe2Areas.ById("G1_town"))
        { SkillSwitches = switches, Buffs = BuffTable.Value, MinionOf = PresetWorldPoe2.AnyMinion, TamedAs = PresetWorldPoe2.TamedAs, CombatRules = true, RefusesClientEnders = false, CombatRandom = new Always(roll), AilmentRandom = new Always(roll),
            ChargeRandom = new Always(roll), StunRandom = new Always(roll), PlayerClips = PresetWorldPoe2.Clips };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    /// <summary>Monsters of 100 million life at these cells, without defences unless <paramref name="stats"/> has some.</summary>
    public static IReadOnlyList<Poe2Monster> Dummies(Poe2Monsters.LevelStats? stats, params (int X, int Y)[] cells) =>
        [.. cells.Select(c => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(c.X, c.Y, 100_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal }) { LevelStats = stats, Variety = ZombieBody })];

    /// <summary>The zombie with its own body (MonsterVarieties ObjectSize 3): without one a projectile of CollisionRadius 0, a
    /// crossbow's own shot, touches nothing.</summary>
    public static readonly Poe2Monsters.Variety ZombieBody = new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [], ObjectSize: 3);

    // The grid's own clicks (0x2a, 0x2c): 0x39 and 0x38 are the socket panel's for an item with sockets.
    public static byte[] PickUp(uint inventory, uint item) => Convert.FromHexString("002A00" + inventory.ToString("X8") + item.ToString("X8") + "000000");
    public static byte[] Place(uint inventory, uint x = 0) => Convert.FromHexString("002C00" + inventory.ToString("X8") + x.ToString("X8") + "00000000" + "000000");

    /// <summary>The player takes the item from the inventory and puts it on; whether it is worn then.</summary>
    public static bool PutOn(InstanceSessionPoe2 s, uint typeHash, byte row, double at)
    {
        s.Handle(PickUp(Main, s.MainInventory.First(e => e.Item.TypeHash == typeHash).Id), at);
        s.Handle(Place(Inventory(row)), at);
        return s.Worn[row].Any(e => e.Item.TypeHash == typeHash);
    }

    /// <summary>The player takes the item off and puts it in the inventory.</summary>
    public static void TakeOff(InstanceSessionPoe2 s, byte row, double at)
    {
        s.Handle(PickUp(Inventory(row), s.Worn[row].Single().Id), at);
        s.Handle(Place(Main), at);
    }

    /// <summary>The row an item of the type is worn in.</summary>
    public static byte RowOf(Poe2Items.ItemType type) => Poe2Equipment.KindOf(type) switch
    {
        Poe2Equipment.Kind.OneHandWeapon or Poe2Equipment.Kind.TwoHandWeapon => Poe2Equipment.Weapon1Row,
        Poe2Equipment.Kind.Offhand or Poe2Equipment.Kind.Quiver => Poe2Equipment.Offhand1Row,
        Poe2Equipment.Kind.BodyArmour => Poe2Equipment.BodyArmourRow, Poe2Equipment.Kind.Helmet => Poe2Equipment.HelmRow,
        Poe2Equipment.Kind.Gloves => Poe2Equipment.GlovesRow, Poe2Equipment.Kind.Boots => Poe2Equipment.BootsRow,
        Poe2Equipment.Kind.Ring => Poe2Equipment.Ring1Row, Poe2Equipment.Kind.Amulet => Poe2Equipment.AmuletRow,
        Poe2Equipment.Kind.Belt => Poe2Equipment.BeltRow, _ => 0xff,
    };

    /// <summary>The life the weapon's own attack takes from the i-th monster in one use begun at <paramref name="at"/>, and
    /// when its first hit landed.</summary>
    public static (int Damage, double Seconds) Attack(InstanceSessionPoe2 s, double at, int i = 0, uint skill = Poe2StartingSkills.WeaponAttackId, int x = 205, int y = 200)
    {
        int before = s.MonsterLife(i);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(i), x, y), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
        for (double t = at + 0.01; t < at + 6; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(i) != before) return (before - s.MonsterLife(i), t - at);
        }
        return (0, double.NaN);
    }

    /// <summary>An attack every so many seconds at the i-th monster, by the clock: <see cref="Attack"/> ends at the first loss, which a damage over
    /// time brings before the next hit does.</summary>
    public static double Attacks(InstanceSessionPoe2 s, double at, int times, uint skill = Poe2StartingSkills.WeaponAttackId, int x = 205, int y = 200, double every = 1)
    {
        for (int k = 0; k < times; k++, at += every)
        {
            // An ammunition gem is loaded, then its shot fires.
            s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(skill), s.MonsterId(0), x, y), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
            for (double t = at + 0.02; t < at + every; t += 1 / 61.0) s.Tick(t);
        }
        return at;
    }

    static string FindRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "AGENTS.md"))) at = at.Parent;
        return at?.FullName ?? AppContext.BaseDirectory;
    }
}
