using System.Text;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>
/// Every object type the server can create, against the type the 1.0 client builds for it: the same components in the same
/// order, and data its readers take exactly. A shorter object ends the client with "Buffer Underflow" (the Corrupted
/// Expanse's Asala, ground effects, chests with an .ot of their own). The client's side is read from the game's files here
/// (<see cref="ClientObjectTypes"/>, <see cref="ClientObjectReader"/>), not from the generated data.
/// The types and data the server leaves out are printed by name in the test's output.
/// Not covered, because the layout hangs on more than the object's type: see <see cref="NotCovered"/>.
/// </summary>
[Collection("Private campaign")]
public sealed class ObjectLayoutsPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    /// <summary>What the check does not reach. Kept here so the list is read with the check.</summary>
    static readonly string[] NotCovered =
    [
        "the area message (0x1e) and a task's own data (0x2ff, 0x300)",
        "what a value means: a row, a stat or a sound the client does not have can still stop it",
    ];

    sealed class RealDataFactAttribute : FactAttribute { public RealDataFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    /// <summary>An object as the server sends it: its registered type, the components the server believes it has (null for
    /// a writer without a list) and its data.</summary>
    sealed record Sent(string From, string Type, IReadOnlyList<string>? Components, byte[] Data, bool Town = false,
        IReadOnlyList<(string Component, int Index, byte[] Data)>? Updates = null, bool Holds = false);

    ClientObjectTypes? _types;
    ClientObjectTypes Types => _types ??= new ClientObjectTypes(bundles.Read).FileRegister();

    ClientObjectReader.Tables? _tables;
    ClientObjectReader.Tables Tables => _tables ??= new ClientObjectReader.Tables(bundles.Read);

    static string? Fault(Sent o, ClientObjectTypes types, ClientObjectReader.Tables? tables)
    {
        if (types.Resolve(o.Type) is not { } client) return "the client has no such type";
        if (client.ClientOnly || client.NoSerialise) return "BaseEvents client_only or no_serialise: the client makes it itself";
        if (o.Components is { } sent && !sent.SequenceEqual(client.Components))
            return $"components\n      sent   {string.Join(", ", sent)}\n      client {string.Join(", ", client.Components)}";
        if (new ClientObjectReader(client, o.Data, tables, o.Town).Fault() is { } fault) return fault;
        foreach (var (component, index, data) in o.Updates ?? [])
        {
            if (index != client.Components.IndexOf(component)) return $"{component}'s update names component {index}, the client's is {client.Components.IndexOf(component)}";
            if (new ClientObjectReader(client, data, tables).UpdateFault(component) is { } update) return $"update: {update}";
        }
        return null;
    }

    [RealDataFact]
    public void Every_created_object_is_what_the_client_reads()
    {
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        MonsterObjectPoe2.AllowNoDataExtras = true;     // Game_POE2_BOSSES=1, as the server is played
        try
        {
            var leftOut = new List<string>();
            var all = Everything(leftOut).ToList();
            var faults = all.Select(o => (o, Fault: Fault(o, Types, Tables))).Where(f => f.Fault is not null).ToList();
            foreach (var from in all.GroupBy(o => o.From))
                output.WriteLine($"{from.Key}: {from.Select(o => o.Type).Distinct().Count()} types, {from.Count()} objects");
            output.WriteLine($"not served, {leftOut.Distinct().Count()}:\n  {string.Join("\n  ", leftOut.Distinct().Order())}");
            output.WriteLine($"not covered:\n  {string.Join("\n  ", NotCovered)}");
            Assert.Contains(all, o => o.From == "monsters" && o.Holds);
            Assert.Contains(all, o => o.From == "rare monsters");
            Assert.Contains(all, o => o.From == "monsters" && Types.Resolve(o.Type)?.WeaponSets == true);       // Lightning Mirage's clones
            foreach (string from in new[] { "the Squire", "server objects", "quest objects", "benches", "monster-shaped NPCs", "monsters", "minions", "chests", "pets", "spawned objects", "code", "essence prisons", "shrines", "strongboxes", "helpers", "skill objects", "born acting" })
                Assert.Contains(all, o => o.From == from);
            Assert.True(faults.Count == 0, $"{faults.Count} objects the client would misread: " +
                string.Join(" | ", faults.GroupBy(f => $"{f.o.From}: {f.Fault!.ReplaceLineEndings(" ")}").Take(8).Select(g => $"{g.Count()} x {g.Key} ({g.First().o.Type})")) + "\n" +
                string.Join("\n", faults.Select(f => $"  {f.o.From}: {f.o.Type}: {f.Fault}")));
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }
    }

    [RealDataFact]
    public void Every_item_type_has_the_clients_components()
    {
        var types = new ClientObjectTypes(bundles.Read, ".it").FileItems();
        using var rows = JsonDocument.Parse(File.ReadAllText(Stage("data/poe2/item-types.json")));
        var faults = new List<string>();
        int written = 0;
        foreach (var row in rows.RootElement.EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            string[] sent = [.. row.GetProperty("components").EnumerateArray().Select(c => c.GetString()!)];
            if (!Item.CanSerialize(sent)) continue;
            written++;
            var client = types.Resolve(id);
            if (client is not null && sent.SequenceEqual(client.Components)) continue;
            faults.Add($"{id}\n      sent   {string.Join(", ", sent)}\n      client {(client is null ? "none" : string.Join(", ", client.Components))}");
        }
        output.WriteLine($"{written} item types");
        Assert.NotEqual(0, written);
        Assert.True(faults.Count == 0, $"{faults.Count} items:\n  " + string.Join("\n  ", faults));
    }

    [RealDataFact]
    public void Every_item_is_what_the_client_reads()
    {
        var types = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        var mods = Poe2ModTable.Load(Stage(Poe2ModTable.DefaultPath));
        var gems = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        var items = new List<(string What, Item Item)>();
        var rune = Poe2Items.Create(types.Values.First(t => t.Components.Contains("SoulCore")));
        var skill = Poe2Items.Create(types.Values.First(t => gems.FindHash(t.Hash) is not null)) with { GemExperience = 5, GemVariant = 3 };
        int seed = 1;
        foreach (var type in types.Values.Where(t => Item.CanSerialize(t.Components)))
        {
            var item = Poe2Items.Create(type, 1, new Random(seed++)) with { Charges = 70, Quality = 20, DefenceBaseRoll = 17 };
            items.Add((type.Id, item));
            items.Add(($"{type.Id}, for sale", item with { Corrupted = true, Mirrored = true, Active = true, Note = "~b/o 5 exalted", Price = [(rune.TypeHash, 300)] }));
            items.Add(($"{type.Id}, socketed", item with { Sockets = [new(SocketColour.White), new(SocketColour.White, rune)], InherentSkill = skill }));
            items.Add(($"{type.Id}, three skills inside", item with { InherentSkills = [skill, skill with { GemExperience = 0, Sockets = [new(SocketColour.White, rune)] }, skill] }));
            var drop = Poe2Currency.RollDropRarity(item, type, mods, new Random(seed++), minimum: ItemRarity.Rare);
            items.Add(($"{type.Id}, unidentified", drop));
            items.Add(($"{type.Id}, rolled", drop with { Identified = true, FracturedCount = 1 }));
        }
        // Every mod by itself: the client counts a mod's values by its own row.
        var ring = types.Values.First(t => t.ClassName == "Ring" && Item.CanSerialize(t.Components));
        foreach (var mod in mods.Mods)
            items.Add(($"mod {mod.Id}", Poe2Items.Create(ring) with { Rarity = ItemRarity.Magic, Mods = [Poe2ModTable.Rolled(mod, new Random(1)) with { Flags = ItemMod.CraftedFlag }] }));
        // A captured beast with each of the monsters' modifiers.
        var companion = types.Values.First(t => t.Components.Contains("TamedMonster"));
        var affixes = Poe2MonsterRarity.Load(Stage(Poe2MonsterRarity.DefaultPath)).Affixes;
        Assert.NotEmpty(affixes);
        foreach (var affix in affixes)
            items.Add(($"captured beast with {affix.Id}", Poe2Items.Create(companion) with
                { Tamed = new(1, (byte)MonsterRarity.Rare, [new(ModSection.Explicit, affix.Hash, [.. affix.Stats.Select(s => s.Max)])]) }));
        var uniques = Poe2Uniques.Load(Stage(Poe2Uniques.DefaultPath));
        foreach (var unique in uniques.All)
            foreach (bool identified in new[] { false, true })
                if (uniques.Create(unique, types, new Random(1), 80, identified) is { } made) items.Add(($"unique {unique.Name}", made));

        var none = new ClientObjectTypes.ClientType();
        var faults = items.Select(i => (i.What, Fault: new ClientObjectReader(none, i.Item.Payload(), Tables).ItemFault())).Where(f => f.Fault is not null).ToList();
        output.WriteLine($"{items.Count} items, {mods.Count} mods, {uniques.All.Count} uniques");
        Assert.NotEqual(0, mods.Count);
        Assert.NotEmpty(uniques.All);
        Assert.True(faults.Count == 0, $"{faults.Count} items the client would misread:\n  " + string.Join("\n  ", faults.Take(200).Select(f => $"{f.What}: {f.Fault}")));
    }

    [RealDataFact]
    public void The_updates_and_messages_of_an_object_are_what_the_client_reads()
    {
        const uint player = 0x1000, chest = 0x1001;
        var sent = new List<(string What, byte[] Message)>();
        foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(player, [(1, 5), (300, -70000), (0x5746, -1), (20000, 1 << 25)])) sent.Add(("stats", m));
        sent.Add(("the Spirit reserved", InstanceCombatPoe2.SpiritReservation(player, 1, 30)));
        sent.Add(("a minion out", InstanceGemsPoe2.ActorDeployed(player, [new(InstanceGemsPoe2.DeployedChange.Add, 1, 0x1002, 0x85000000, 10966, 9),
            new(InstanceGemsPoe2.DeployedChange.Remove, 1, 0x1002, 0x85000000, 10966, 9)])));
        sent.Add(("a chest opened", ChestObjectPoe2.OpenedMessage(chest, player)));
        foreach (bool on in new[] { false, true }) sent.Add(("a blockage", ChestObjectPoe2.BlockageMessage(chest, on)));
        var buffs = Poe2Buffs.Load(Stage(Poe2Buffs.DefaultPath));
        using (var rows = JsonDocument.Parse(File.ReadAllText(Stage(Poe2Buffs.DefaultPath))))
            foreach (var b in rows.RootElement.GetProperty("rows").EnumerateArray().Select(e => buffs.FindRow(e.GetProperty("row").GetInt32())!))
            {
                // As InstanceSessionPoe2.ApplyBuff fills it.
                int[] values = new int[b.Values];
                ushort? extra = b.Extra ? (ushort)0 : null;
                sent.Add(($"buff {b.Id}", InstanceBuffsPoe2.AddBuff(player, 1, (ushort)b.Row, values: values, extra: extra)));
                sent.Add(($"buff {b.Id}, timed", InstanceBuffsPoe2.AddBuff(player, 1, (ushort)b.Row, player, 0, 4f, 3, 0x20002000, 5, 1.5f, values, extra, [1, 2, 3])));
            }
        // What a skill and a helper send, with each field that hangs on another one there and not.
        const uint skill = 0x85000000;
        foreach (uint? target in new uint?[] { null, chest })
        {
            sent.Add(("an action", InstanceSkillsPoe2.ActionStarted(player, 100, -70000, 5, 9000, skill, 0x488, target, 7)));
            foreach (var start in new (int, int)?[] { null, (300, 4) })
                foreach (int[]? data in new int[]?[] { null, [1, 2, 3] })
                    sent.Add(("a triggered action", InstanceSkillsPoe2.TriggeredAction(player, skill, 7, 300, 20000, 0x4c10, target, data, start)));
        }
        foreach (uint target in new uint[] { 5, 0x1001, 0x12345, 0x1234567, 0x12345678 })
            foreach (short? push in new short?[] { null, 100 })
            {
                foreach (ushort? sequence in new ushort?[] { null, 0xffff }) sent.Add(("a hit", InstanceSkillsPoe2.ActionHit(player, target, 0x4090, 9, sequence, knockback: push)));
                sent.Add(("a projectile's hit", InstanceSkillsPoe2.ProjectileHit(player, target, 0x4201, 9, push)));
            }
        sent.Add(("a held skill ended", InstanceSkillsPoe2.FinishChannel(player)));
        sent.Add(("a detached action", InstanceSkillsPoe2.DetachedAction(player, 5, skill, 7, 1, InstanceSkillsPoe2.StormData(100, 200))));
        sent.Add(("a detached action's event", InstanceSkillsPoe2.DetachedActionEvent(player, 5, skill, 7, 1, InstanceSkillsPoe2.SoulrendDirection(7, 2, 9))));
        sent.Add(("a buff's data", InstanceBuffsPoe2.BuffData(player, 1, [0, 2, 1, 0, 2, 0])));
        sent.Add(("a teleport", InstanceMovementPoe2.Teleport(player, 100, 200)));
        sent.Add(("an object gone", InstanceProtocolPoe2.RemoveObject(chest)));
        sent.Add(("a buff ended", InstanceBuffsPoe2.RemoveBuff(player, 1)));
        sent.Add(("experience", InstanceProgressionPoe2.PlayerExperience(player, 123456)));
        sent.Add(("quest flags", InstanceQuestsPoe2.PlayerQuestFlags(player, [1, 70, 4000])));
        sent.Add(("the worn items", InstanceEquipmentPoe2.Worn(player, [VisibleItem.Empty(1), new(2, 1234)], [0x100, 0x101])));
        var gems = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        var known = Poe2Items.Load(Stage(Poe2Items.DefaultPath)).Values.Select(t => gems.FindHash(t.Hash)).OfType<Poe2Gems.Gem>().ToList();
        var supports = known.Where(g => g.Kind == Poe2Gems.SupportKind).Select(g => (g, 1)).Chunk(200).ToList();     // a record counts them in a byte
        foreach (var gem in known.Where(g => g.Kind != Poe2Gems.SupportKind))
            foreach (int level in new[] { 1, 20 })
                foreach (var some in supports)
                    if (InstanceGemsPoe2.Skill(gem, level, 0, supports: some) is { } record)
                    {
                        sent.Add(($"{gem.Name}, level {level}", InstanceGemsPoe2.ActorSkills(player, [record], [0x101])));
                        // With what the client counts Combo by, a distance bonus, and the weapon set in its id (ammunition of each set).
                        var more = record with { Id = record.Id | 0x41, SkillStats = [.. record.SkillStats ?? [], (InstanceSessionPoe2.ComboNeededStat, 4),
                            (InstanceSessionPoe2.ComboStackingStat, 1), (InstanceSessionPoe2.ComboDecayStat, 8000), (Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.DistanceBonus], 30)] };
                        sent.Add(($"{gem.Name}, level {level}, for each set", InstanceGemsPoe2.ActorSkills(player, [more, more with { Id = record.Id | 0x40 }], [0x101])));
                    }

        var playerType = Types.Resolve("Metadata/Characters/Str/StrFour") ?? Types.Resolve(ClientObjectTypes.PlayerBase)!;
        var faults = sent.Select(m => (m.What, Fault: new ClientObjectReader(playerType, m.Message, Tables).MessageFault(id => id == player ? playerType : null)))
            .Where(f => f.Fault is not null).ToList();
        output.WriteLine($"{sent.Count} messages, {buffs.Count} buffs, {known.Count} gems, {supports.Sum(c => c.Length)} supports");
        Assert.NotEqual(0, buffs.Count);
        Assert.NotEmpty(supports);
        byte[][] routed = [InstanceProtocolPoe2.TownScene(13), InstanceExpeditionPoe2.AddRuleset(1, 1), InstanceExpeditionPoe2.Bounds(1, (1, 2), (300, 400)),
            InstanceExpeditionPoe2.State(1, (1, 2), (3, 4), 5, [(5, 6), (7, 8)]), InstanceExpeditionPoe2.Closed(1, (1, 2)), InstanceExpeditionPoe2.Placements(1, (1, 2), [(5, 6)])];
        Assert.All(routed, m => Assert.Null(new ClientObjectReader(playerType, m, Tables).RouteFault()));
        Assert.True(faults.Count == 0, $"{faults.Count} messages the client would misread:\n  " + string.Join("\n  ", faults.Take(200).Select(f => $"{f.What}: {f.Fault}")));
    }

    /// <summary>One of every other message the server builds, with its lists filled, as the client's reader for it takes it.</summary>
    [RealDataFact]
    public void The_windows_and_lists_are_what_the_client_reads()
    {
        const uint who = 0x1000;
        var types = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        var item = Poe2Items.Create(types.Values.First(t => t.ClassName == "Ring" && Item.CanSerialize(t.Components)));
        var mod = Poe2ModTable.Rolled(Poe2ModTable.Load(Stage(Poe2ModTable.DefaultPath)).Mods[0], new Random(1));
        string text = "Küche Жук " + char.ConvertFromUtf32(0x1F600);      // a letter of one, two and four bytes
        InstanceStash.Tab[] tabs = [new(0, text, 5, 1, 1, 2, 3), new(1, "", 6, 3, 1, 2, 3, InstanceStash.TabFlags.Premium, 1, 0, 0x01020304, true, "id", 7, 9)];
        InstanceMicrotransactions.Record[] records = [new(1, 2), new(3, 4, text, text, 5)];
        InstanceGuildPoe2.Details guild = new(text, "TAG", text, 7, 8);
        InstanceGuildPoe2.Member member = new(text, 1, 5);
        var slot = InstanceInventoriesPoe2.PlayerDefaults[0];
        byte[] key = new byte[64];
        var sent = new List<(string What, byte[] Message)>
        {
            ("a step", InstanceMovementPoe2.DirectionMoveEcho(who, 180, -180, 70000, 5)), ("a walk", InstanceMovementPoe2.MoveTo(who, 100, 200, 1.5f)),
            ("a dialogue", InstanceNpcsPoe2.Talk(who)), ("a line", InstanceNpcsPoe2.TextAudio(who, 1, 2, 3, interrupt: true)),
            ("a held skill's aim", InstanceHeldPoe2.ActionTarget(who, 1, -2)), ("life", InstanceCombatPoe2.LifeUpdate(who, 70000)), ("death", InstanceCombatPoe2.LifeUpdate(who, 0)),
            ("the weapon set", InstanceEquipmentPoe2.ActiveWeaponSet(who, 1)), ("the weapon set answered", InstanceEquipmentPoe2.WeaponSetAnswered()),
            ("a stun", StunPoe2.ActorAnimation(who, 1, 2)), ("the pause", InstanceProtocolPoe2.PauseState(true)),
            ("a call", InstanceGealPoe2.CallFunction(who, "Say", InstanceGealPoe2.Value.Object(1, 2), null, InstanceGealPoe2.Value.Int(-5))),
            ("a call without a word", InstanceGealPoe2.CallFunction(who, "Say")),
            ("a call with nobody", InstanceGealPoe2.CallFunction(who, "Say", InstanceGealPoe2.Value.Object(), InstanceGealPoe2.Value.Int(3))),
            ("variables", InstanceGealPoe2.SetVariables(who, ("a", 1), ("b", 2))), ("no variable", InstanceGealPoe2.SetValues(who, ("a", InstanceGealPoe2.Value.Object()), ("b", InstanceGealPoe2.Value.Object(1, 2)))),
            ("a task", InstanceTasksPoe2.AddFuel(who)),
            ("a task's update", InstanceTasksPoe2.SetSwarmSkill(who, 5)),
            ("the hands", InstanceSkillsPoe2.WeaponRecords(who, (1, 2), (3, 4), (5, 6), activeStance: "TwoHandSword")),
            ("a frame", InstanceProtocolPoe2.FrameEnd()), ("the frames' length", InstanceProtocolPoe2.FrameLength(33)),
            ("a chat line", InstanceShopPoe2.ChatLine(text)), ("types", InstanceProtocolPoe2.MonsterTypes([(1, 2), (3000, 80)])),
            ("the area entered", InstanceProtocolPoe2.EnterArea(tabs, tabs, who)), ("the player", InstanceProtocolPoe2.SetLocalPlayer(who)),
            ("goodbye", InstanceProtocolPoe2.Disconnect(5, text)), ("the way to an area", InstanceProtocolPoe2.ConnectInstance("127.0.0.1", 5, 6, 7, key)),
            ("the tree", InstancePassivesPoe2.CharacterPassives(20, 3, [5, 900], [(5, 2), (900, 1)], 1, 2, 3, new Dictionary<ushort, byte> { [5] = 1 })),
            ("the waypoints", InstanceWaypointsPoe2.Waypoints([1, 100])), ("the skill bar", InstanceProtocolPoe2.SkillList([(1, 2), (3, 4)], true)),
            ("the checkpoint", InstanceCheckpointsPoe2.CurrentCheckpoint(who)), ("the death screen", InstanceCombatPoe2.DeathScreen()),
            ("a window", InstanceWaypointsPoe2.OpenUi(1, 2, 3, 4, 5)), ("a reward", InstanceNpcsPoe2.QuestRewardWindow(5, 6, true)),
            ("a shop", InstanceNpcsPoe2.ShopWindow(who, 1, [5, 6], [new(1, text), new(300, "", false)])),
            ("no portals", TownPortalPoe2.List([])), ("the portals", TownPortalPoe2.List([new(1, 2, text, 3, 4), new(5, 0)], 6)),
            ("a sale opened", InstanceNpcsPoe2.TradeOpen(1, 2, 3, 4, text)), ("a sale closed", InstanceNpcsPoe2.TradeClose(1, true)),
            ("an inventory", InstanceInventoriesPoe2.AddInventory(5, slot)), ("a map tab's page", InstanceInventoriesPoe2.AddInventory(5, slot, 1, 77)),
            ("two inventories", [.. InstanceInventoriesPoe2.AddInventory(5, slot), .. InstanceInventoriesPoe2.AddInventory(6, slot, 1, 77)]),
            ("items moved", InstanceInventoriesPoe2.InventoryChange(5, 6, [1, 2], [new(3, 1, 2, item), new(4, 3, 4, item)])),
            ("a tab loaded", InstanceStashPoe2.TabLoaded(1, 2, 3)), ("the tabs", InstanceStashPoe2.TabList(tabs)),
            ("no room", InstanceSessionPoe2.InventoryFull()), ("a purchase", InstanceShopPoe2.PurchaseResult(1)), ("points", InstanceShopPoe2.Balance(5, 6)),
            ("a guild", InstanceGuildPoe2.Joined(guild, [member, member])), ("no guild", InstanceGuildPoe2.Left()), ("a member", InstanceGuildPoe2.MemberChanged(member)),
            ("a member gone", InstanceGuildPoe2.MemberRemoved(text)), ("the guild's names", InstanceGuildPoe2.DetailsChanged(guild)),
            ("cosmetics worn", InstanceShopPoe2.Worn(records, [new(1, 2, 3, 4)])), ("cosmetics", InstanceShopPoe2.Owned(records, 1)),
            ("hideouts", InstanceShopPoe2.Hideouts(false)), ("hideouts' parts", InstanceShopPoe2.HideoutUnlocks([1, 100])),
            ("a cosmetic more", InstanceMysteryBoxesPoe2.RecordAdded(records[1])), ("a cosmetic less", InstanceMysteryBoxesPoe2.RecordRemoved(1)),
            ("a prize", InstanceMysteryBoxesPoe2.Reveal(5, 6)), ("mods to choose", InstanceBenchesPoe2.RevealOptions([mod, mod])),
            ("a foreseen item", InstanceForesightPoe2.Result(1, item)), ("nothing foreseen", InstanceForesightPoe2.Failure(1)),
            ("gold", InstancePassivesPoe2.Gold(5)), ("sales", InstanceAsyncTradePoe2.SoldItems([new(1, 2, 3, item), new(1, 2, 3, item)], true)),
            ("earnings", InstanceAsyncTradePoe2.Earnings([(1, 2), (3, 4)])), ("a vendor", InstanceNpcsPoe2.VendorDialogue(who, InstanceNpcsPoe2.VendorEvent.Buy)),
            ("another area", InstanceProtocolPoe2.ChangeArea(5)), ("checkpoints", InstanceCheckpointsPoe2.List([new(1, true, 2, 3), new(2, false, 4, 5)])),
        };
        var none = new ClientObjectTypes.ClientType();
        var faults = sent.Select(m => (m.What, Fault: new ClientObjectReader(none, m.Message, Tables).SentFault(_ => null))).Where(f => f.Fault is not null).ToList();
        output.WriteLine($"{sent.Count} messages, {sent.Select(m => m.Message[0] << 8 | m.Message[1]).Distinct().Count()} kinds");
        Assert.True(faults.Count == 0, $"{faults.Count} messages the client would misread:\n  " + string.Join("\n  ", faults.Select(f => $"{f.What}: {f.Fault}")));
    }

    /// <summary>Everything a session sends as an area is entered and its monsters fight, read in order: each message whole, and no object
    /// of a monster's type before the type was announced (0x21).</summary>
    [RealDataFact]
    public void Everything_sent_in_a_fight_is_what_the_client_reads()
    {
        var levels = Poe2Monsters.LoadLevels(Stage(Poe2Monsters.DefaultLevelsPath));
        var varieties = Poe2MonsterWeapons.Load(Stage(Poe2MonsterWeapons.DefaultPath)).Attach(Poe2Monsters.Load(Stage(Poe2Monsters.DefaultPath)));
        var affixes = Poe2MonsterRarity.Load(Stage(Poe2MonsterRarity.DefaultPath));
        var items = Poe2Items.Load(Stage(Poe2Items.DefaultPath));
        var gems = Poe2Gems.Load(Stage(Poe2Gems.DefaultPath));
        var tables = ClientObjectTypes.TableHashes(bundles.Read);
        var able = Poe2Monsters.InArea([.. varieties.Keys.Select(id => new Poe2Areas.PlacedObject(id, null, "", 100, 100, 0))], varieties, 1, levels, [])
            .Where(m => m.Attack is not null && m.Object.Skills is { Count: > 0 }).ToList();
        Assert.NotEmpty(able);
        var warrior = Poe2Classes.Of(CharacterClass.Warrior);
        var faults = new HashSet<string>();
        var kinds = new SortedSet<int>();
        int messages = 0, created = 0, killed = 0;
        for (int scene = 0; scene < 12; scene++)
        {
            var monsters = Enumerable.Range(0, 5).Select(i => able[(scene * 5 + i) * 7 % able.Count]).Select((m, i) =>
            {
                m = m with { Object = m.Object with { GridX = 104 + 4 * i, GridY = 100, Life = 8 } };
                return i > 1 ? m : Poe2MonsterRarity.With(m, Poe2MonsterRarity.Roll(affixes, m.VarietyId, 1, i == 0 ? MonsterRarity.Rare : MonsterRarity.Magic, new Random(scene), full: true), visuals: true);
            }).ToList();
            var session = new InstanceSessionPoe2(new(100, 100, 100000, Name: "Local", ClassRow: warrior.Index, Skills: Poe2StartingSkills.For(warrior)), walkable: (_, _) => true,
                itemTypes: items, monsters: monsters, random: new Random(scene), gemTable: gems, startingFlasks: true, startingUncutGem: true,
                area: Poe2Areas.ById("G1_2"), mods: Poe2ModTable.Load(Stage(Poe2ModTable.DefaultPath)))
                { Buffs = Poe2Buffs.Load(Stage(Poe2Buffs.DefaultPath)), MonsterWarnings = true };
            var objects = new Dictionary<uint, ClientObjectTypes.ClientType?>();
            var announced = new HashSet<uint>();
            var types = monsters.DistinctBy(m => m.TypePath).ToDictionary(m => InstanceEntities.ObjectTypeHash(m.TypePath));
            var player = Types.Resolve("Metadata/Characters/Str/StrFour") ?? Types.Resolve(ClientObjectTypes.PlayerBase)!;
            void Read(IEnumerable<byte[]> sent)
            {
                foreach (var m in sent)
                {
                    int id = m[0] << 8 | m[1];
                    messages++;
                    kinds.Add(id);
                    if (id == InstanceProtocolPoe2.MonsterTypesId)
                        for (int n = m[3] << 8 | m[4], i = 0; i < n; i++)
                            foreach (var (hash, type) in types) if (type.Row == (m[7 + 2 * i] | m[8 + 2 * i] << 8) && type.Level == m[7 + 2 * n + i]) announced.Add(hash);
                    if (id == InstanceProtocolPoe2.CreateObjectId)
                    {
                        created++;
                        uint who = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), hash = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13));
                        objects[who] = who == session.PlayerId ? player : types.TryGetValue(hash, out var its) ? Types.Resolve(its.TypePath) : null;
                        if (!tables.Contains(hash) && !announced.Contains(hash)) faults.Add($"an object of the type 0x{hash:x8}, which was not announced");
                    }
                    if (new ClientObjectReader(player, m, Tables).SentFault(about => objects.GetValueOrDefault(about)) is { } fault) faults.Add($"0x{id:x}: {fault}");
                }
            }
            Read(session.Handle(Convert.FromHexString("009A000000000000000000"), 0));
            double now = 0;
            for (int i = 0; i < monsters.Count; i++)
                for (int swing = 0; swing < 12 && session.MonsterLife(i) > 0; swing++)
                {
                    var at = session.MonsterCell(i, now);
                    Read(session.Handle(Convert.FromHexString($"01A500{Poe2StartingSkills.PunchId:X8}0400FF08{session.MonsterId(i):X8}{at.X:X8}{at.Y:X8}"), now));
                    Read(session.Handle(Convert.FromHexString("01AC00"), now));
                    for (int tick = 0; tick < 31; tick++) Read(session.Tick(now += 0.033));
                }
            killed += Enumerable.Range(0, monsters.Count).Count(i => session.MonsterLife(i) <= 0);
        }
        output.WriteLine($"{messages} messages, {created} objects, {killed} kills, kinds {string.Join(" ", kinds.Select(k => $"0x{k:x}"))}");
        Assert.True(faults.Count == 0, $"{faults.Count} faults:\n  " + string.Join("\n  ", faults.Take(60)));
        Assert.NotEqual(0, killed);
        Assert.Contains((int)InstanceSkillsPoe2.ActionStartedId, kinds);
        Assert.Contains((int)InstanceProtocolPoe2.MonsterTypesId, kinds);
    }

    /// <summary>What the server creates wherever it likes must be in the client's own tables. The placed kinds are checked in their
    /// levels (KnownTypesPoe2Tests).</summary>
    [RealDataFact]
    public void Every_type_that_hangs_on_no_level_is_in_the_clients_tables()
    {
        string[] placed = ["exits", "server objects", "quest objects", "benches", "monster-shaped NPCs"];
        var tables = ClientObjectTypes.TableHashes(bundles.Read);
        var free = Everything([]).Where(o => !placed.Contains(o.From) && !Poe2EssencePrisons.Rooms.Any(r => r.Object == o.Type)).Select(o => (o.From, Type: o.Type.Split('@')[0])).Distinct().ToList();
        foreach (var from in free.GroupBy(o => o.From)) output.WriteLine($"{from.Key}: {from.Count()} types");
        var unknown = free.Where(o => !tables.Contains(InstanceEntities.ObjectTypeHash(o.Type))).ToList();
        Assert.True(unknown.Count == 0, $"{unknown.Count} types the client does not know:\n  " + string.Join("\n  ", unknown.Select(o => $"{o.From}: {o.Type}")));
    }

    [RealDataFact]
    public void The_player_updates_name_the_clients_components()
    {
        var player = Types.Resolve("Metadata/Characters/Str/StrFour") ?? Types.Resolve(ClientObjectTypes.PlayerBase)!;
        Assert.Equal(InstanceProgressionPoe2.PlayerComponent, player.Components.IndexOf("Player"));
        Assert.Equal(InstanceEquipmentPoe2.InventoriesComponent, player.Components.IndexOf("Inventories"));
        Assert.Equal(InstanceGemsPoe2.ActorComponent, player.Components.IndexOf("Actor"));
    }

    /// <summary>One object of every type the server can create, made by the code that serves it.</summary>
    IEnumerable<Sent> Everything(List<string> leftOut)
    {
        var levels = Poe2Monsters.LoadLevels(Stage(Poe2Monsters.DefaultLevelsPath));

        // The types an area's objects are looked up in, as Program.Poe2ObjectTypes merges them with every switch on.
        var act1 = Poe2ServerObjects.Load(Stage(Poe2ServerObjects.DefaultPath));
        var known = Poe2ServerObjects.WithLater(act1, Poe2ServerObjects.LoadLater(Stage(Poe2ServerObjects.LaterPath)), false, leftOut);
        var quest = Poe2QuestObjects.Load(Stage(Poe2QuestObjects.DefaultPath));
        // Both files are checked in full: which one wins for a type both have depends on the switches.
        foreach (var o in Objects("server objects", known.Values, leftOut, levels)) yield return o;
        foreach (var o in Objects("server objects", act1.Values, leftOut, levels)) yield return o;
        foreach (var o in Objects("server objects", Poe2ServerObjects.LoadLater(Stage(Poe2ServerObjects.LaterPath)), leftOut, levels)) yield return o;
        // The ones the client makes itself (the caravan's blockers) are kept out of what the Gateway places.
        var made = quest.Values.Where(t => t.ClientMade).ToList();
        Assert.All(made, t => Assert.DoesNotContain(t.Id, Poe2QuestObjects.Merge(known, quest).Keys));
        leftOut.AddRange(made.Select(t => t.Id));
        foreach (var o in Objects("quest objects", quest.Values.Except(made), leftOut, levels)) yield return o;
        foreach (var o in Objects("benches", Poe2Benches.Types, leftOut, levels)) yield return o;

        var skills = Poe2MonsterSkills.Load(Stage(Poe2MonsterSkills.DefaultPath));
        var weapons = Poe2MonsterWeapons.Load(Stage(Poe2MonsterWeapons.DefaultPath));
        var bosses = Poe2Bosses.Load(Stage(Poe2Bosses.DefaultPath));
        var affixes = Poe2MonsterRarity.Load(Stage(Poe2MonsterRarity.DefaultPath));
        int seed = 1;
        foreach (string path in new[] { Poe2Monsters.DefaultPath, Poe2Monsters.LaterPath, Poe2Monsters.EndgamePath, Poe2Strongboxes.VarietiesPath })
        {
            var varieties = weapons.Attach(Poe2Monsters.Load(Stage(path)));
            Poe2Areas.PlacedObject[] placed = [.. varieties.Keys.Select(id => new Poe2Areas.PlacedObject(id, null, "", 100, 100, 0))];
            foreach (byte level in new byte[] { 1, 80 })
                foreach (bool minion in new[] { false, true })
                    foreach (var m in Poe2Monsters.InArea(placed, varieties, level, levels, leftOut, minion))
                    {
                        string from = minion ? "minions" : "monsters";
                        // Its own seed, so a failure names the same monster every time.
                        foreach (var rarity in minion ? [] : new[] { MonsterRarity.Magic, MonsterRarity.Rare })
                            yield return Monster(rarity == MonsterRarity.Rare ? "rare monsters" : "magic monsters", m.TypePath, Poe2MonsterRarity.With(m,
                                Poe2MonsterRarity.Roll(affixes, m.VarietyId, level, rarity, new Random(seed++), full: true), visuals: true).Object);
                        yield return Monster(from, m.TypePath, m.Object);
                        // Asleep or awake: every state set, as a sleeper's or a boss's script sets some of them.
                        yield return Monster(from, m.TypePath, m.Object with { StateValues = m.Object.SharedStates?.Select(_ => 300).ToArray(),
                            ServerSet = Enumerable.Range(0, m.Object.SharedStates?.Count ?? 0).ToHashSet(), TransitionState = 2 });
                        if (Poe2MonsterSkills.Build(skills.Find(m.VarietyId), m) is { Records.Count: > 0 } kit)
                            yield return Monster(from, m.TypePath, m.Object with { Skills = kit.Records });
                        // As he is sent when he wears something in each of his six places.
                        if (minion && m.VarietyId == Poe2Squire.Variety)
                            yield return Monster("the Squire", m.TypePath, m.Object with
                            {
                                Held = new([.. Enumerable.Range(1, 6).Select(slot => new HeldItem((byte)slot, 1, 100, 1, 0))], 1), EnergyShield = 40,
                            });
                        if (!minion && bosses.Find(m.VarietyId) is { } boss)
                            yield return Monster(from, m.TypePath, m.Object with { Skills = Poe2Bosses.SkillsFor(boss, level, m.Attack) });
                    }
        }

        // Each affix by itself: the rolls above do not reach every one.
        var first = Poe2Monsters.Load(Stage(Poe2Monsters.DefaultPath));
        var carrier = Poe2Monsters.InArea([.. first.Keys.Select(id => new Poe2Areas.PlacedObject(id, null, "", 100, 100, 0))], first, 1, levels, [])
            .First(m => m.Object.Components.Contains("ObjectMagicProperties"));
        // Created in the middle of an action: a rise, in a stance and in none, and a skill's (its class reads nothing of its own), half a second in.
        yield return Monster("born acting", carrier.TypePath, carrier.Object with { Stance = 1, Acting = new(0x20004101, 7, 9, 100, 100, ActingPoe2.RiseFlags, ActingPoe2.EmergeRow, EmergeDelay: 0) });
        yield return Monster("born acting", carrier.TypePath, carrier.Object with { Acting = new(0x20004101, 7, 9, 100, 100, ActingPoe2.RiseFlags, ActingPoe2.EmergeRow, EmergeDelay: 0) });
        yield return Monster("born acting", carrier.TypePath, carrier.Object with { Stance = 1, Acting = new(0x40000000, 7, 9, 100, 100, ActingPoe2.RiseFlags, 100, 0.5f, 0.5f, 1.2f) });
        // A burning pig, which comes running.
        yield return Monster("born acting", carrier.TypePath, carrier.Object with { Stance = 1, Acting = new(ClientObjectReader.WalkEmergeSkill, 7, 9, 100, 100, ActingPoe2.RiseFlags, ActingPoe2.RunRow, Speed: 1.445f, Walked: 0) });
        foreach (var affix in affixes.Affixes)
            yield return Monster("affixes", carrier.TypePath, carrier.Object with { Rarity = MonsterRarity.Magic,
                Mods = [new(ModSection.Explicit, affix.Hash, [.. affix.Stats.Select(v => v.Max)])] });

        // The invisible helpers of rare monsters and the ones that announce a blow, alone and as a session makes them.
        var bodies = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in new[] { Poe2Monsters.DefaultPath, Poe2Monsters.LaterPath, Poe2Monsters.EndgamePath })
            foreach (var (id, variety) in weapons.Attach(Poe2Monsters.Load(Stage(path)))) bodies[id] = variety;
        var helping = (Poe2ModHelper.Enabled, Poe2ModHelper.All);
        (Poe2ModHelper.Enabled, Poe2ModHelper.All) = (true, true);
        try
        {
            foreach (var affix in affixes.Affixes)
            {
                var rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], affix.Stats.GroupBy(s => s.Stat).ToDictionary(g => g.Key, g => g.Sum(s => s.Max))) { Affixes = [affix] };
                foreach (var m in Poe2ModHelper.Of(rolled, 30, bodies, skills).Select(h => h.Monster).Concat(Poe2ModHelper.WarnersOf(rolled, 30, bodies, skills).Values))
                {
                    yield return Monster("helpers", m.TypePath, m.Object);
                    var owned = m.Object with { Owner = 0x1001 };
                    foreach (string state in new[] { "donut", "epk" }) if (owned.State(state) is not null) owned = owned.WithState(state, 1);
                    yield return Monster("helpers", m.TypePath, owned);
                }
            }
        }
        finally { (Poe2ModHelper.Enabled, Poe2ModHelper.All) = helping; }

        // What the skills leave in the world.
        foreach (var (path, type) in Poe2SkillObjects100.ByPath)
        {
            if (Poe2SkillObjects100.MadeByTheClient.Contains(path)) { leftOut.Add($"{path}: the client makes it itself"); continue; }
            var bare = new SkillObjectPoe2(path, 100, 100);
            var full = bare with { Owner = 0x1000, Model = "a.ao", Stats = [(5, 7), (300, -70000)], Arrow = path == SkillObjectPoe2.LightningRod ? 0 : null,
                States = type.States.ToDictionary(s => s.Name, _ => 300) };
            foreach (var o in new[] { bare, full })
                yield return new("skill objects", path, type.Components, o.Blob(),
                    Updates: type.States.Length == 0 ? [] : [("StateMachine", SkillObjectPoe2.ComponentIndex(path, "StateMachine"), o.StateMachineData())]);
        }

        var chests = Poe2Chests.Load(Stage(Poe2Chests.DefaultPath));
        foreach (var t in chests.Types.Values)
        {
            if (!Poe2Chests.Writable(t)) { leftOut.Add($"{t.Id}: chest"); continue; }
            var closed = Poe2Chests.Of(t, 100, 100);
            foreach (var c in new[] { closed, closed.Open() })
                yield return new("chests", c.TypePath, c.Components, c.Blob(), Updates: Updates(c.ComponentIndex, c.StateMachineData(), c.TransitionState));
        }

        // Strongboxes of every kind and rarity, closed, started, open and closed again, with what they rolled.
        var boxes = Poe2Strongboxes.Load(Stage(Poe2Strongboxes.DefaultPath), Stage(Poe2Strongboxes.PacksPath));
        for (int roll = 0; roll < 600; roll++)
        {
            int[] only = [0, 0, 0];
            only[roll % 3] = 1;
            var box = Poe2Strongboxes.Roll(boxes, new[] { 14, 44, 60, 82 }[roll % 4], only, (100, 100), 0, new Random(roll))!;
            if (Poe2Strongboxes.ObjectOf(box, chests) is not { } closed) { leftOut.Add($"{box.Kind.Type}: strongbox"); continue; }
            foreach (var c in new[] { closed, closed with { Blocking = true }, closed.Start(), closed.Start().Open(), closed.Start().Open().Close() })
                yield return new("strongboxes", c.TypePath, c.Components, c.Blob(), Updates: Updates(c.ComponentIndex, c.StateMachineData(), c.TransitionState));
        }

        // Crystals and shrines as a session makes them.
        var essences = Poe2EssencePrisons.Load(Stage(Poe2EssencePrisons.DefaultPath));
        foreach (var t in essences.Objects.Values)
            foreach (int count in new[] { 0, 1, 3 })
                foreach (bool emptied in new[] { false, true })
                {
                    var o = Poe2EssencePrisons.ObjectOf(essences, new(0, t.Id, 100, 100, [.. essences.Essences.Take(count)]), emptied)!;
                    yield return new("essence prisons", o.CreationPath, o.Components, o.Blob(), Updates: Updates(o.ComponentIndex, o.StateMachineData(), o.TransitionState));
                }
        var shrines = Poe2Shrines.Load(Stage(Poe2Shrines.DefaultPath));
        foreach (var kind in shrines.Shrines)
            foreach (bool used in new[] { false, true })
            {
                var o = Poe2Shrines.ObjectOf(shrines, new(0, 100, 100, kind), used)!;
                yield return new("shrines", o.CreationPath, o.Components, o.Blob(),
                    Updates: [.. new[] { o.Shrine!, o.Shrine! with { Additional = [54, 57] }, new(0xff, true, []) }.Select(p => ("Shrine", o.ComponentIndex("Shrine"), p.Update(5)))]);
            }

        var looks = Poe2CosmeticLooks.Load(Stage(Poe2CosmeticLooks.DefaultPath));
        foreach (var pet in looks.PetTypes)
        {
            if (!PetObjectPoe2.CanSerialize(pet.Components)) { leftOut.Add($"{pet.Type}: pet"); continue; }
            yield return new("pets", pet.Type, pet.Components,
                new PetObjectPoe2(100, 100, 1, pet.Components, SharedStates: [.. pet.SharedStates.Select(s => s.Default)], SharedTimers: pet.SharedTimers).Blob());
        }

        foreach (string path in new[] { Poe2Bosses.DefaultPath, Poe2BossesLate.DefaultPath, Poe2MonsterSkills.DefaultPath })
            foreach (var o in Spawned(Stage(path)))
            {
                if (o.Components is not { } components || !ServerObjectPoe2.CanSerialize(components)) { leftOut.Add($"{o.Type}: spawned object"); continue; }
                yield return new("spawned objects", o.Type, components, new ServerObjectPoe2(o.Type, 100, 100, components, SharedStates: o.SharedStates)
                    { SharedTimers = o.SharedTimers }.Blob());
            }

        // The types the code names.
        yield return new("code", InstanceSessionPoe2.ReleasedEffectType, ["Positioned", "BaseEvents", "Animated"],
            new ServerObjectPoe2(InstanceSessionPoe2.ReleasedEffectType, 100, 100, ["Positioned", "BaseEvents", "Animated"], Model: "a.ao").Blob());
        yield return new("code", GroundEffectObjectPoe2.TypePath, GroundEffectObjectPoe2.Components,
            new GroundEffectObjectPoe2(100, 100, 1, 10, 5, "a.ao").Blob());
        yield return new("code", GroundEffectObjectPoe2.TypePath, null, new GroundEffectObjectPoe2(100, 100, 1, 10, float.PositiveInfinity).Blob());
        foreach (byte look in new[] { PortalObjectPoe2.Opening, PortalObjectPoe2.Standing })
            yield return new("code", PortalObjectPoe2.MetadataPath, null, new PortalObjectPoe2(100, 100, PortalObjectPoe2.TownPortal, Look: look).Blob());
        yield return new("code", AreaTransitionObjectPoe2.MetadataPath, null, new AreaTransitionObjectPoe2(100, 100, 0x1234, Model: "a.ao").Blob());
        yield return new("exits", AreaTransitionObjectPoe2.AnimatePath, null, new AreaTransitionObjectPoe2(100, 100, 0x1234, Model: "a.ao") { Type = AreaTransitionObjectPoe2.AnimatePath }.Blob());
        foreach (int index in new[] { 0, 5, 200 })
            yield return new("code", AreaTransitionObjectPoe2.MetadataPath, null, new AreaTransitionObjectPoe2(100, 100, 0x1234, index).Blob(), Town: true);
        yield return new("code", WorldItemObjectPoe2.MetadataPath, null, new WorldItemObjectPoe2(100, 100, Poe2Items.Create(
            Poe2Items.Load(Stage(Poe2Items.DefaultPath))["Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1"])).Blob());
        foreach (var c in GameServer.Core.Accounts.Poe2Classes.Rows)
            yield return new("code", c.ObjectType, null, new PlayerObjectPoe2(100, 100, 100, 5, 50, "Exile", (byte)c.Index, 1000,
                [(1, 5), (300, -70000)], Poe2StartingSkills.For(c), [new(1, 5, 7)], [1, 70, 4000]).Blob());
    }

    static Sent Monster(string from, string type, MonsterObjectPoe2 o) => new(from, type, o.Components, o.Blob(),
        Updates: Updates(o.ComponentIndex, o.StateMachineData(), o.TransitionState), Holds: o.Held is not null);

    static IReadOnlyList<(string, int, byte[])> Updates(Func<string, int> index, byte[] states, byte transition)
    {
        var updates = new List<(string, int, byte[])>();
        if (index("StateMachine") is >= 0 and var machine) updates.Add(("StateMachine", machine, states));
        if (index("Transitionable") is >= 0 and var moved) updates.Add(("Transitionable", moved, [transition]));
        return updates;
    }

    static IEnumerable<Sent> Objects(string from, IEnumerable<Poe2ServerObjects.ObjectType> types, List<string> leftOut, IReadOnlyList<Poe2Monsters.LevelStats> levels)
    {
        foreach (var t in types)
        {
            if (Poe2ServerObjects.LeftOut(t) is { } reason) { leftOut.Add($"{t.Id}: {reason}"); continue; }
            var o = Poe2ServerObjects.Of(t, 100, 100);
            if (t.Monster is { } m) o = o with { Monster = Poe2ServerObjects.MonsterPart(m, 1, levels) };
            // The states a character's quest flags give, and the object raised on a pier or a trunk.
            var flags = t.Rules.Select(r => r.Flag).ToHashSet();
            // Then with every state at a value a flag or a script may set (the goddess burned, a sleeper awake).
            foreach (var v in new[] { o, o.ForFlags(flags), o with { Height = -192 }, o with { SharedStates = o.SharedStates?.Select(_ => 300).ToArray(), TransitionState = 2 } })
                yield return new(t.Monster is null ? from : "monster-shaped NPCs", v.CreationPath, v.Components, v.Blob(),
                    Updates: Updates(v.ComponentIndex, v.StateMachineData(), v.TransitionState));
        }
    }

    // Every object a SpawnObject row of the file can create ("components" beside "type" and "clip").
    static IEnumerable<SpawnedObjectType> Spawned(string path)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var found = new List<SpawnedObjectType>();
        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Walk(x);
            if (e.ValueKind != JsonValueKind.Object) return;
            if (e.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && e.TryGetProperty("components", out _))
                found.Add(e.Deserialize<SpawnedObjectType>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);
            foreach (var p in e.EnumerateObject()) Walk(p.Value);
        }
        Walk(file.RootElement);
        return found;
    }

    // ---- The check itself, on hand-made types --------------------------------------------------------------------------

    static ClientObjectTypes HandMade(params (string Path, string Text)[] files)
    {
        var known = files.ToDictionary(f => f.Path + ".ot", f => Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(f.Text)).ToArray());
        return new(p => known.GetValueOrDefault(p));
    }

    [Fact]
    public void The_check_finds_an_object_built_from_its_base_instead_of_its_own_file()
    {
        // The Corrupted Expanse's Asala: NPCs names NPC.ot, her own file adds a Transitionable and a state.
        var types = HandMade(("NPC", "version 3\nextends \"nothing\"\nBaseEvents { }\nAnimated { }\nNPC { }"),
            ("Asala", "version 3\nextends \"NPC\"\nTransitionable { }\nStateMachine { define_shared_state = \"pustule = 0;\" }"));
        types.Register("Asala", "NPC");
        types.Register("Other", "NPC");
        string[] npc = ["Positioned", "BaseEvents", "Animated", "NPC"];
        byte[] data = new ServerObjectPoe2("Asala", 1, 2, npc).Blob();
        Assert.Contains("components", Fault(new("", "Asala", npc, data), types, null));
        Assert.Contains("Buffer Underflow", Fault(new("", "Asala", null, data), types, null));
        Assert.Null(Fault(new("", "Other", npc, data), types, null));
        Assert.Equal("the client has no such type", Fault(new("", "Nobody", npc, data), types, null));

        var asala = new ServerObjectPoe2("Asala", 1, 2, [.. npc, "Transitionable", "StateMachine"], SharedStates: [0]);
        Assert.Null(Fault(new("", "Asala", asala.Components, asala.Blob()), types, null));
        Assert.Contains("0 shared states", Fault(new("", "Asala", null, (asala with { SharedStates = [] }).Blob()), types, null));
        Assert.Contains("bytes left", Fault(new("", "Other", null, [.. data, 0]), types, null));
    }

    [Fact]
    public void A_level_type_has_every_parent_and_a_comment_in_a_definition_is_a_state()
    {
        var types = HandMade(("Base", "Stats { enable_weapon_sets = true }\nclient { Render { } }"),
            ("Buff", "// StateMachine { }\nStateMachine\n{\n\tdefine_shared_state = \"\n\t\tdrum_buff;\n\t\tlook = 2; // 1 \"a\"\n\t\";\n}")
            , ("Portal", "StateMachine { define_shared_state = \"a; b = 1; // the last\" define_shared_timer = \"t\" }"));
        // The client keeps one entry per name, as first defined: "dead" stays unshared, "a" counts once.
        var twice = HandMade(("First", "StateMachine { define_state = \"dead\" define_shared_state = \"a\" }"),
            ("Second", "extends \"First\"\nStateMachine { define_shared_state = \"a = 2; dead; b\" }")).Resolve("Second")!;
        Assert.Equal(["a", "b"], twice.SharedStates);
        types.Register("Goblin", "Base", "Buff");
        var goblin = types.Resolve("Goblin@20")!;
        Assert.Equal(["Positioned", "Stats", "StateMachine"], goblin.Components);
        Assert.True(goblin.WeaponSets);
        Assert.Equal("drum_buff", goblin.SharedStates[0]);
        Assert.Equal(["a", "b", "// the last"], types.Resolve("Portal")!.SharedStates);
        Assert.Equal(["t"], types.Resolve("Portal")!.SharedTimers);
        Assert.Null(types.Resolve("Nothing"));
    }
}
