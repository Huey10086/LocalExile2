using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Lightning Arrow Deadeye preset (Data/Presets/lightning-deadeye.json) as a character on the real
/// data tables, for the tests of its skills: built by the test helper (SceneSetupPoe2), then loaded again from what it saved.
/// The tables are not in git (data/poe2): <see cref="Ready"/> is false without them and a test then checks nothing.</summary>
static class PresetWorldPoe2
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly string Root = FindRoot();
    public static string Folder => Root;
    public static string Preset => File.ReadAllText(Path.Combine(Root, "tests", "GameServer.Core.Tests", "Data", "Presets", "lightning-deadeye.json"));

    // Game_POE2_TEST_DATA=<folder>: a whole data/poe2 folder to read instead, to test a generator's new output before it is installed.
    // It has to be whole: the gem loader reads supports.json and the client tables beside gems.json, and does without them in silence.
    static readonly string DataFolder = Environment.GetEnvironmentVariable("Game_POE2_TEST_DATA") is { Length: > 0 } other ? other : Path.Combine(Root, "data", "poe2");
    internal static string Table(string name) => File.Exists(Path.Combine(DataFolder, name)) || DataFolder.StartsWith(Root, StringComparison.OrdinalIgnoreCase)
        ? Path.Combine(DataFolder, name) : throw new FileNotFoundException("Game_POE2_TEST_DATA has no " + name);
    static readonly string[] Needed = ["gems.json", "supports.json", "item-types.json", "mods.json", "passives.json", "passive-tree.json", "quests.json", "buffs.json"];
    public static bool Ready => Needed.All(n => File.Exists(Table(n)));

    static readonly Lazy<Poe2Gems> GemTable = new(() => Poe2Gems.Load(Table("gems.json")));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Items.ItemType>> ItemTypes = new(() => Poe2Items.Load(Table("item-types.json")));
    static readonly Lazy<Poe2ModTable> ModTable = new(() => ItemWorldPoe2.Mods);
    static readonly Lazy<Poe2Passives> Nodes = new(() => Poe2Passives.Load(Table("passives.json"), Table("gold-respec-prices.json")));
    public static Poe2Passives NodeTable => Nodes.Value;
    static readonly Lazy<Poe2PassiveTree> Tree = new(() => Poe2PassiveTree.Load(Table("passive-tree.json")));
    static readonly Lazy<Poe2Quests> Quests = new(() => Poe2Quests.Load(Table("quests.json")));

    // As the Gateway: without it no limit of an augment is known.
    static readonly Lazy<Poe2CraftingData?> Crafting = new(() => File.Exists(Table("crafting.json")) ? Poe2CraftingData.Load(Table("crafting.json")) : null);

    static readonly Lazy<Poe2PlayerClips> ClipTable = new(() => Poe2PlayerClips.Load(Environment.GetEnvironmentVariable("PROBE_PLAYER_CLIPS") is { Length: > 0 } other ? other : Table("player-clips.json")));

    /// <summary>The real clips (empty without the file): a session's own come from the working directory, which has none.</summary>
    public static Poe2PlayerClips Clips => ClipTable.Value;

    public static Poe2Gems Gems => GemTable.Value;
    public static IReadOnlyDictionary<string, Poe2Items.ItemType> Items => ItemTypes.Value;
    public static Poe2ModTable Mods => ModTable.Value;
    public static Poe2Passives Passives => Nodes.Value;
    public static Poe2PassiveTree TreeRows => Tree.Value;
    public static Poe2Buffs BuffRows => BuffTable.Value;

    static readonly Lazy<(IReadOnlyDictionary<string, Poe2Monsters.Variety> Varieties, IReadOnlyList<Poe2Monsters.LevelStats> Levels)> Varieties =
        new(() => (Poe2Monsters.Load(Table("monster-varieties.json")), Poe2Monsters.LoadLevels(Table("default-monster-stats.json"))));

    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(Table("monster-skills.json")));

    // As the Gateway's Poe2Minion.
    /// <summary>Whether the data have a variety, whatever the switches let the server make of it.</summary>
    public static bool Knows(string variety) => Varieties.Value.Varieties.ContainsKey(variety);

    public static Poe2Monster? Minion(string variety, byte level) =>
        Poe2Monsters.InArea([new(variety, null, null, 0, 0, 0)], Varieties.Value.Varieties, level, Varieties.Value.Levels, [], minion: true).FirstOrDefault() is { } made
            ? Kits.Value.EquipMinion(made) : null;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Later = new(() => Poe2Monsters.Load(Table("monster-varieties-later.json")));

    static readonly Lazy<IReadOnlyDictionary<ushort, Poe2Monsters.Variety>> Bound = new(() =>
        Poe2Monsters.Beasts(Varieties.Value.Varieties.Concat(Later.Value).DistinctBy(v => v.Key).ToDictionary(v => v.Key, v => v.Value)));

    /// <summary>What a tamed beast's or a spectre's gem calls, by the number it keeps.</summary>
    public static Poe2Monsters.Variety? TamedAs(ushort number) => Bound.Value.GetValueOrDefault(number);

    /// <summary><see cref="Minion"/>, of the later acts' monsters too, as the Gateway has them.</summary>
    public static Poe2Monster? AnyMinion(string variety, byte level) => Minion(variety, level) ??
        (Poe2Monsters.InArea([new(variety, null, null, 0, 0, 0)], Later.Value, level, Varieties.Value.Levels, [], minion: true).FirstOrDefault() is { } made ? Kits.Value.EquipMinion(made) : null);

    /// <summary>An ordinary monster of the later acts' areas, which the first table does not hold.</summary>
    public static Poe2Monster? LaterMonster(string variety, byte level) =>
        Poe2Monsters.InArea([new(variety, null, null, 0, 0, 0)], Later.Value, level, Varieties.Value.Levels, []).FirstOrDefault();

    /// <summary>The server's own warm-up on the real tables.</summary>
    public static Poe2WarmUp.Tables WarmUp => new(Items, Gems, ModTable.Value, Nodes.Value, Varieties.Value.Varieties, Varieties.Value.Levels,
        [.. Enumerable.Range(0, 100).Select(l => (uint)(l * 1000))], s => s.Buffs = Poe2Buffs.Load(Table("buffs.json")));

    /// <summary>What a build saved, and what it said it could not do; the switches of its skills (weapon sets, spirit gems) and its class.</summary>
    public sealed record Saved(IReadOnlyList<SavedGem> SavedGems, IReadOnlyList<SavedItem> Items, IReadOnlyList<int> Passives,
        IReadOnlyList<string> Flags, IReadOnlyList<int> Slots, string Text, IReadOnlyList<int>? Switches = null, CharacterClass Class = CharacterClass.Ranger)
    {
        public IReadOnlyList<int> Gems => Poe2SavedGems.ToRows(PresetWorldPoe2.Gems, SavedGems, out _);
    }

    /// <summary>The character after `build`; `earlier` is what it was before (null: new).</summary>
    public static Saved Build(string preset, IEnumerable<SavedItem>? earlier = null)
    {
        IReadOnlyList<int> passives = [], slots = [], switches = [];
        var @class = ClassOf(preset);
        IReadOnlyList<SavedGem> gems = [];
        IReadOnlyList<SavedItem> items = [];
        IReadOnlyList<string> flags = [];
        var session = Session(1, [], [], [], [], [], earlier ?? [], g => gems = [.. g], p => passives = [.. p], f => flags = [.. f], i => items = i, s => slots = s, @class, onSwitches: s => switches = s);
        session.Handle(AreaGenerated, 0);
        string text = session.Arrange("build", 1, preset, "G1_town").Result.Text;
        return new(gems, items, passives, flags, slots, text, switches, @class);
    }

    // The preset's class; the Ranger's for a text that is no preset or names no class of ours: the build then says what is wrong.
    static CharacterClass ClassOf(string preset)
    {
        try { return Enum.TryParse(Poe2BuildPreset.Parse(preset).Class, true, out CharacterClass named) ? named : CharacterClass.Ranger; }
        catch (System.Text.Json.JsonException) { return CharacterClass.Ranger; }
    }

    /// <summary>A preset (Data/Presets) by its name, built once.</summary>
    public static Saved Named(string name) => ByName.GetOrAdd(name, n => new(() => Build(File.ReadAllText(Path.Combine(Root, "tests", "GameServer.Core.Tests", "Data", "Presets", n + ".json"))))).Value;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Saved>> ByName = new();

    /// <summary>A built character at (200, 200) among these monsters.</summary>
    public static InstanceSessionPoe2 Entered(Saved s, int level, IReadOnlyList<Poe2Monster> monsters)
    {
        var session = Session(level, monsters, s.SavedGems, s.Passives, s.Flags, s.Slots, s.Items, @class: s.Class, switches: s.Switches);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static readonly Lazy<Saved> Built = new(() => Build(Preset));
    public static Saved Default => Built.Value;

    /// <summary>The preset at (200, 200) among still monsters of `life` life.</summary>
    public static InstanceSessionPoe2 InWorld(int life, params (int X, int Y)[] monsters) => InWorld(life, MonsterRarity.Normal, monsters);

    public static InstanceSessionPoe2 InWorld(int life, MonsterRarity rarity, params (int X, int Y)[] monsters) => InWorld(life, rarity, null, monsters);

    /// <summary>The monsters with a body of their own (ItemWorldPoe2.ZombieBody): without one an arrow pulled back onto a monster does not strike it.</summary>
    public static InstanceSessionPoe2 InWorld(int life, MonsterRarity rarity, Poe2Monsters.Variety? body, params (int X, int Y)[] monsters)
    {
        var s = Default;
        var session = Session(88, monsters.Select(z => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(z.X, z.Y, (uint)life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }, body)).ToList(), s.SavedGems, s.Passives, s.Flags, s.Slots, s.Items);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    /// <summary>What a preset of the test's own makes, at `level`, among still monsters of `life` life; and what the build said.</summary>
    public static (InstanceSessionPoe2 Session, string Text) Made(string preset, int level, int life = 1000, params (int X, int Y)[] monsters)
    {
        var s = Build(preset);
        var session = Session(level, monsters.Select(z => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(z.X, z.Y, (uint)life, MonsterObjectPoe2.BaseComponents))).ToList(), s.SavedGems, s.Passives, s.Flags, s.Slots, s.Items, @class: s.Class, switches: s.Switches);
        session.Handle(AreaGenerated, 0);
        return (session, s.Text);
    }

    /// <summary>A level 90 character of the class with these gems of this table and nothing else, at (200, 200).</summary>
    public static InstanceSessionPoe2 Bare(Poe2Gems table, CharacterClass @class, IReadOnlyList<SavedGem> gems, IReadOnlyList<Poe2Monster> monsters,
        Random? random = null, IEnumerable<SavedItem>? items = null, IReadOnlyDictionary<string, int>? made = null,
        IEnumerable<int>? skillSlots = null, Action<IReadOnlyList<int>>? onSkillSlots = null)
    {
        var row = Poe2Classes.Of(@class);
        var starts = Enumerable.Range(0, 100).Select(l => (uint)(l * 1000)).ToList();
        // `made`: stats of a passive of the test's own, which the sheet's maximums count (BonusPlayerStats do not reach them).
        var nodes = made is null ? Nodes.Value : PlayerStatBenchPoe2.NodesWith(made, []);
        int[]? passives = made is null ? null : [PlayerStatBenchPoe2.MadeNode];
        var sheet = Poe2CharacterStats.For(row, 90, passives is null ? [] : nodes.ModifiersOf(passives));
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: starts[89],
            Skills: [.. Poe2StartingSkills.For(row, null), .. InstanceGemsPoe2.Skills(table, Poe2SavedGems.ToRows(table, gems, out _), InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, null)))]);
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: monsters, random: random ?? new Random(1), levelStarts: starts,
            itemTypes: ItemTypes.Value, passives: passives, passiveNodes: nodes, savedGems: gems, gemTable: table, mods: ModTable.Value, items: items,
            skillSlots: skillSlots, onSkillSlots: onSkillSlots, minionAt: level => Minion(Poe2Monsters.UnearthMinion, level))
        { RefusesClientEnders = false, Buffs = BuffTable.Value, MinionOf = Minion, AilmentRandom = random ?? new Random(1), BonusSpirit = 1000, ChargeRandom = random ?? new Random(1), StunRandom = random ?? new Random(1) };
        session.BonusPlayerStats["global_no_attribute_requirements"] = 1;   // the tests give it weapons its class has no attributes for
        session.Handle(AreaGenerated, 0);
        return session;
    }

    public static Poe2Passives PassiveNodes => Nodes.Value;
    public static Poe2PassiveTree PassiveTree => Tree.Value;

    /// <summary>A character of the class at (200, 200) with these allocations of the real tree (<see cref="Poe2Passives.Encode"/>), gems and items.</summary>
    public static InstanceSessionPoe2 WithTree(CharacterClass @class, IReadOnlyList<int> passives, int level = 90, IReadOnlyList<SavedGem>? gems = null,
        IReadOnlyList<Poe2Monster>? monsters = null, IReadOnlyList<SavedItem>? items = null, Action<IReadOnlyList<SavedGem>>? onGems = null, IEnumerable<string>? questFlags = null)
    {
        var row = Poe2Classes.Of(@class);
        var starts = Enumerable.Range(0, 100).Select(l => (uint)(l * 1000)).ToList();
        var sheet = Poe2CharacterStats.For(row, level, [.. Nodes.Value.ModifiersOf(passives, 0)]);
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: starts[level - 1],
            Skills: [.. Poe2StartingSkills.For(row, null), .. InstanceGemsPoe2.Skills(Gems, Poe2SavedGems.ToRows(Gems, gems ?? [], out _), InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, null)))]);
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: monsters ?? [], random: new Random(1), levelStarts: starts,
            itemTypes: ItemTypes.Value, passives: passives, passiveNodes: Nodes.Value, gold: 1_000_000_000, savedGems: gems ?? [], onGems: onGems, gemTable: Gems,
            questFlags: questFlags, items: items ?? [], mods: ModTable.Value, minionAt: at => Minion(Poe2Monsters.UnearthMinion, at), craftingData: ItemWorldPoe2.CraftingOf(items))
        { RefusesClientEnders = false, Buffs = BuffTable.Value, MinionOf = Minion, AilmentRandom = new Random(1), ChargeRandom = new Random(1), StunRandom = new Random(1) };
        session.SetUpPassiveRules(Tree.Value, true, true, true);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static readonly Lazy<Poe2Buffs> BuffTable = new(() => Poe2Buffs.Load(Table("buffs.json")));

    static InstanceSessionPoe2 Session(int level, IReadOnlyList<Poe2Monster> monsters, IReadOnlyList<SavedGem> gems, IReadOnlyList<int> passives,
        IReadOnlyList<string> flags, IReadOnlyList<int> slots, IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedGem>>? onGems = null,
        Action<IReadOnlyCollection<int>>? onPassives = null, Action<IReadOnlyCollection<string>>? onFlags = null,
        Action<IReadOnlyList<SavedItem>>? onItems = null, Action<IReadOnlyList<int>>? onSlots = null, CharacterClass @class = CharacterClass.Ranger,
        IReadOnlyList<int>? switches = null, Action<IReadOnlyList<int>>? onSwitches = null)
    {
        var row = Poe2Classes.Of(@class);
        var starts = Enumerable.Range(0, 100).Select(l => (uint)(l * 1000)).ToList();
        var sheet = Poe2CharacterStats.For(row, level, [.. Nodes.Value.ModifiersOf(passives, 0), .. Quests.Value.RewardStats(flags)]);
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: starts[level - 1],
            Skills: [.. Poe2StartingSkills.For(row, null), .. InstanceGemsPoe2.Skills(Gems, Poe2SavedGems.ToRows(Gems, gems, out _), InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, null)))]);
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: monsters, random: new Random(1), levelStarts: starts,
            itemTypes: ItemTypes.Value, questFlags: flags, quests: Quests.Value, onQuestFlags: onFlags, passives: passives, onPassives: onPassives,
            passiveNodes: Nodes.Value, savedGems: gems, onGems: onGems, gemTable: Gems, items: items, onItems: onItems, skillSlots: slots, onSkillSlots: onSlots, mods: ModTable.Value, craftingData: Crafting.Value)
        { Buffs = BuffTable.Value, MinionOf = Minion, SkillSwitches = switches, OnSkillSwitches = onSwitches };
        session.SetUpPassiveRules(Tree.Value, true, true, true);
        return session;
    }

    /// <summary>The plant Disciple of Varashta (plant-varashta.json) as the build saved it.</summary>
    public static Saved Plant => Named("plant-varashta");

    /// <summary>A built character at (200, 200) among these monsters, loaded from what the build saved.</summary>
    public static InstanceSessionPoe2 Loaded(Saved s, int level, IReadOnlyList<Poe2Monster> monsters) => Entered(s, level, monsters);

    /// <summary>The skill id of the preset's gem of this name.</summary>
    public static uint Skill(string name) => name == "Bow Shot" ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId((byte)Default.Gems.Where(g => !Poe2Gems.IsSupport(g)).Select(Poe2Gems.Decode)
        .First(g => Gems.FindRow(g.Row)!.Name == name).Slot);

    public static byte[] UseAt(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    public static byte[] UseOn(uint skill, uint target, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF08" + target.ToString("X8") + x.ToString("X8") + y.ToString("X8"));

    static string FindRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "AGENTS.md"))) at = at.Parent;
        return at?.FullName ?? AppContext.BaseDirectory;
    }
}
