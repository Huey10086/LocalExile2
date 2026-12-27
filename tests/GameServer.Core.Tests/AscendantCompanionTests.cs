using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

public class AscendantCompanionTests
{
    private const uint First = Session.AscendantSkillBase;
    private static byte[] Use(int row) => Convert.FromHexString($"01A500{First + row:X8}0400FF000000000300000000");

    private sealed class LocalCompanionFactAttribute : FactAttribute
    {
        public LocalCompanionFactAttribute()
        {
            if (!Poe2Build.Is101 || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LE2_STAGE")))
                Skip = "Requires the staged 1.0.1 gems, passives and monster varieties.";
        }
    }

    private static readonly Lazy<(Poe2PassiveTree Tree, Poe2Passives Nodes, Poe2Gems Gems,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> Types, IReadOnlyList<Poe2Monsters.LevelStats> Levels)> Data = new(() =>
    {
        string dir = Environment.GetEnvironmentVariable("LE2_STAGE")!;
        return (Poe2PassiveTree.Load(Path.Combine(dir, Poe2PassiveTree.DefaultPath)),
            Poe2Passives.Load(Path.Combine(dir, Poe2Passives.DefaultPath), Path.Combine(dir, Poe2Passives.DefaultPricesPath)),
            Poe2Gems.Load(Path.Combine(dir, Poe2Gems.DefaultPath)),
            Poe2Monsters.Load(Path.Combine(dir, Poe2Monsters.DefaultPath)),
            Poe2Monsters.LoadLevels(Path.Combine(dir, Poe2Monsters.DefaultLevelsPath)));
    });

    private static readonly Lazy<IReadOnlyDictionary<string, Poe2Items.ItemType>> Items = new(() =>
        Poe2Items.Load(Path.Combine(Environment.GetEnvironmentVariable("LE2_STAGE")!, Poe2Items.DefaultPath)));

    private static Session Enter(int[] path, byte player = 7, byte asc = 3, bool missing = false,
        IReadOnlyDictionary<string, Poe2Monsters.Variety>? types = null, int level = 1, Func<int, int, bool>? walkable = null,
        int gem = -1, string? weapon = null, IEnumerable<SavedAscendantLink>? links = null,
        Action<IReadOnlyList<SavedAscendantLink>>? saveLinks = null)
    {
        var data = Data.Value;
        var equipped = weapon is null ? null : Items.Value.Values.First(t => t.Id.EndsWith("/" + weapon, StringComparison.Ordinal));
        var skills = Poe2StartingSkills.For(Poe2Classes.Rows[player], equipped).ToList();
        if (gem >= 0)
            skills.Add(InstanceGemsPoe2.Skill(data.Gems.FindRow(gem)!, 1, 0, InstanceGemsPoe2.HandOf(skills))!);
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(203, 200, 50000, MonsterObjectPoe2.BaseComponents));
        var s = new Session(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 500, EnergyShield: 200, ClassRow: player,
            Experience: (uint)(level - 1), Skills: skills),
            itemTypes: equipped is null ? null : Items.Value,
            items: equipped is null ? null : [new SavedItem(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.MainRow(0)), 0, 0, equipped.Hash, 1)],
            gems: gem < 0 ? null : [Poe2Gems.Encode(gem, 1, 0)],
            levelStarts: [.. Enumerable.Range(0, 100).Select(i => (uint)i)], walkable: walkable,
            monsters: [monster, monster with { Object = monster.Object with { GridX = 205, Life = 30 } },
                monster with { Object = monster.Object with { GridX = 254 } }],
            random: new Random(5), passives: [Poe2Passives.EncodeAscendancy(asc), .. path],
            questFlags: ["HaveAscendancy", "AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4"],
            passiveNodes: data.Nodes, gemTable: data.Gems, gold: 100000)
        {
            AscendancySkillsOn = true,
            MinionOf = (id, level) => missing ? null : Poe2Monsters.InArea([new(id, null, null, 0, 0, 0)],
                types ?? data.Types, level, data.Levels, []).FirstOrDefault()
        };
        s.SetUpPassiveRules(data.Tree, rules: true, ascendancy: true);
        s.SetUpAscendantLinks(links, saveLinks ?? (_ => { }));
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Tick(.1);
        s.Tick(.6);
        return s;
    }

    [LocalCompanionFact]
    public void Active_djinn_grants_register_exact_level_and_command_bars_and_never_substitute_a_missing_actor()
    {
        int[] path = [32705, 10561, 43426, 45602];
        var missing = Enter(path, missing: true);
        Assert.Equal(0, missing.ActiveAscendantGrants);
        Assert.Empty(missing.MinionIds);
        Assert.Empty(missing.Handle(Use(584), 1));
        var s = Enter(path);
        Assert.Equal(4, s.ActiveAscendantGrants);
        uint id = Assert.Single(s.MinionsOf(First + 583));
        Assert.Equal(2, s.MinionLevel(id));
        Assert.Equal("Metadata/Monsters/MarakethWaterDjinn/WaterDjinn", s.MinionVariety(id));
        foreach (uint row in new uint[] { 584, 585, 1111 })
            Assert.Contains(s.PlayerSkills, skill => skill.Id == First + row);
        Assert.DoesNotContain(s.PlayerSkills, skill => skill.Id == First + 583);
        Assert.Empty(Enter([10561]).MinionIds);
    }

    private static IReadOnlyList<byte[]> Order(Session s, int row, double now) =>
        s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0)
            .WStr($"/ascskills order {row}").U8(0).ToArray(), now);

    private static void BreakBubble(Session s)
    {
        Assert.NotEmpty(Order(s, 583, .7));
        s.Tick(3.2);
        _ = s.BossHitPlayer(2, _ => true, (600, 600), 3.3).ToArray();
    }

    [LocalCompanionFact]
    public void Water_burst_is_a_paid_cast_and_refund_removes_the_actor()
    {
        var s = Enter([32705, 10561]);
        Assert.Empty(s.Handle(Use(584), .65));
        BreakBubble(s);
        int mana = s.PlayerMana, before = s.MonsterLife(0);
        Assert.NotEmpty(s.Handle(Use(584), 3.5));
        Assert.True(s.PlayerMana < mana);
        s.Tick(4.1);
        s.Tick(5.6);
        Assert.True(s.MonsterLife(0) < before);
        Assert.Empty(s.Handle(Use(584), 5.7));
        foreach (int node in new[] { 10561, 32705 })
            s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{node:X4}00"), 6);
        Assert.Equal(0, s.ActiveAscendantGrants);
        Assert.Empty(s.MinionsOf(First + 583));
    }

    [LocalCompanionFact]
    public void All_eight_explicit_djinn_orders_can_be_issued_to_their_own_actor()
    {
        foreach (var (node, order, row) in new[] { (32705, 10561, 584), (32705, 43426, 585), (32705, 45602, 1111),
            (13289, 23265, 591), (13289, 25653, 592), (34207, 64591, 587), (34207, 25683, 588), (34207, 14131, 589) })
        {
            var s = Enter([node, order]);
            Assert.Single(s.MinionIds);
            if (row is 584 or 1111) BreakBubble(s);
            Assert.True(s.Handle(Use(row), 3.6).Count > 0, $"command {row}");
            s.Tick(4.2);
            s.Tick(7);
            s.Tick(8);
            Assert.True(s.Handle(Use(row), 8.01).Count == 0 || row == 591, $"cooldown {row}");
        }
    }

    [LocalCompanionFact]
    public void Sand_passive_consumes_one_actual_corpse_and_the_order_explodes_its_beetles()
    {
        var s = Enter([13289, 36109, 23265]);
        Assert.Equal(3, s.ActiveAscendantGrants);
        Assert.Empty(s.MinionsOf(First + 593));
        _ = s.DamageMonsterQuietly(1, 300, .7).ToList();
        s.Tick(1.7);
        Assert.Equal(2, s.MinionsOf(First + 593).Count);
        Assert.NotEmpty(s.Handle(Use(591), 2.1));
        s.Tick(2.6);
        s.Tick(3.6);
        s.Tick(4.8);
        Assert.Empty(s.MinionsOf(First + 593));
        s.Tick(6.7);
        Assert.Empty(s.MinionsOf(First + 593));
    }

    [LocalCompanionFact]
    public void Supplementary_varieties_enable_only_their_real_monster_templates()
    {
        var all = Data.Value.Types.ToDictionary();
        var path = Environment.GetEnvironmentVariable("LE2_COMPANION_ROWS");
        if (File.Exists(path))
            foreach (var (key, type) in Poe2Monsters.Load(path)) all[key] = type;
        string bear = "Metadata/Monsters/CompanionBear/CompanionBearPlayerSummoned";
        var s = Enter([37769, 62743], 8, 2, types: all);
        Assert.Equal(all.ContainsKey(bear) ? 1 : 0, s.ActiveAscendantGrants);
        if (all.ContainsKey(bear)) Assert.Equal(bear, s.MinionVariety(Assert.Single(s.MinionsOf(First + 612))));
        var spirits = Enter([39365, 39411], 6, 2, types: all);
        Assert.Equal(all.Values.Any(v => v.Row == 1095) ? 1 : 0, spirits.ActiveAscendantGrants);
        Assert.Empty(spirits.MinionsOf(First + 607));
        var weapon = Enter([20895, 47184], 6, 3, types: all);
        Assert.Equal(all.Values.Any(v => v.Row == 2611) ? 1 : 0, weapon.ActiveAscendantGrants);
        Assert.Empty(weapon.MinionsOf(First + 625));
        foreach (var (row, first, node, cls, asc) in new[] { (883, 23880, 13174, 1, 1), (1927, 15395, 52006, 3, 2), (3231, 17923, 18826, 10, 3) })
        {
            var linked = Enter([first, node], (byte)cls, (byte)asc, types: all);
            Assert.Equal(all.Values.Any(v => v.Row == row) ? 1 : 0, linked.ActiveAscendantGrants);
            Assert.Empty(linked.MinionIds);
        }
    }

    [LocalCompanionFact]
    public void Real_player_levels_select_the_registered_level_and_cancel_inflight_orders_on_refund()
    {
        foreach (int level in new[] { 1, 3, 16, 51, 84, 90 })
        {
            var s = Enter([34207, 25683], level: level);
            var gem = Data.Value.Gems.Gems.Single(g => g.SkillGemsRow == 586);
            int expected = gem.At(Session.AscendantLevel(gem, level))!.Combat!.MinionLevel;
            Assert.Equal(expected, s.MinionLevel(Assert.Single(s.MinionsOf(First + 586))));
            Assert.NotEmpty(s.Handle(Use(588), 1));
            s.Tick(1.6);
            foreach (int node in new[] { 25683, 34207 })
                s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{node:X4}00"), 1.7);
            Assert.Empty(s.MinionIds);
            Assert.Empty(s.Handle(Use(588), 2));
            int before = s.MonsterLife(0);
            s.Tick(6);
            Assert.Equal(before, s.MonsterLife(0));
        }
    }

    [LocalCompanionFact]
    public void Knight_can_charge_without_squire_after_glory_and_stops_before_walls()
    {
        var s = Enter([60949, 7040], 3, 2, walkable: (x, _) => x < 212);
        Assert.Single(s.PlayerSkills, x => x.Id == First + 1324);
        Assert.Empty(s.Handle(Use(1324), 1));
        s.Tick(199);
        Assert.Equal(99, s.ChariotGlory);
        s.Tick(201);
        Assert.Equal(100, s.ChariotGlory);
        int before = s.MonsterLife(0), mana = s.PlayerMana;
        Assert.NotEmpty(s.Handle(Use(1324), 202));
        s.Tick(203.1);
        s.Tick(204.2);
        Assert.Equal((211, 200), s.Walk.Cell(204.2));
        Assert.True(s.MonsterLife(0) < before);
        Assert.True(s.PlayerMana < mana || s.ChariotGlory < 5);
        Assert.Equal(10, s.ChariotMovement);
        Assert.Empty(s.Handle(Use(1324), 204.3));
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{7040:X4}00"), 205);
        Assert.Equal(0, s.ChariotMovement);
        Assert.Equal(0, s.ChariotGlory);
    }

    [LocalCompanionFact]
    public void Only_known_player_class_tails_and_the_single_squire_timer_are_permitted()
    {
        string[] noTimer = [.. MonsterObjectPoe2.BaseComponents, "DiesAfterTime", "PlayerClass"];
        string[] keeper = [.. noTimer, "StateMachine", "Preload"];
        string[] squire = [.. keeper, "ControlZone", "NPC", "SectorEvents"];
        Assert.True(MonsterObjectPoe2.CanSerialize(noTimer));
        Assert.True(MonsterObjectPoe2.CanSerialize(keeper));
        Assert.False(MonsterObjectPoe2.CanSerialize(squire));
        Assert.False(MonsterObjectPoe2.CanSerialize(squire, 2));
        Assert.False(MonsterObjectPoe2.CanSerialize([.. noTimer, "UnrecognisedComponent"]));
        Assert.False(MonsterObjectPoe2.CanSerialize([.. keeper, "NPC"], 1));
        var sample = new MonsterObjectPoe2(1, 1, 10, squire, SharedStates: ["one"]) { SharedTimers = 1 };
        Assert.Equal(new byte[] { 1, 1, 0, 0, 0, 0, 0, 0, 0 }, sample.StateMachineData());
        Assert.NotEmpty(sample.Blob());
        Assert.Throws<ArgumentException>(() => (sample with { SharedTimers = 0 }).Blob());
        var plain = sample with { Components = [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedTimers = 0 };
        Assert.Equal(new byte[] { 1, 0, 0, 0 }, plain.StateMachineData());
        Assert.NotEmpty(plain.Blob());
    }

    private static IReadOnlyList<byte[]> Link(Session s, int row, int slot, double now) =>
        s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0)
            .WStr($"/ascskills link {row} {slot}").U8(0).ToArray(), now);

    [LocalCompanionFact]
    public void Companion_links_survive_area_changes_and_reject_unowned_or_replaced_gems()
    {
        foreach (var (row, cls, asc, first, node, gem, weapon) in new[]
            { (206, 1, 1, 23880, 13174, 4040, (string?)null),
              (1284, 3, 2, 15395, 52006, 600, "FourOneHandMace1"),
              (1340, 10, 3, 17923, 18826, 526, "FourQuarterstaff1") })
        {
            uint id = First + (uint)row;
            var writes = new List<IReadOnlyList<SavedAscendantLink>>();
            Session Reload(int selected, bool owner = true) =>
                Enter(owner ? [first, node] : [first], (byte)cls, (byte)asc, gem: selected, weapon: weapon,
                    links: writes.LastOrDefault(), saveLinks: writes.Add);
            var s = Reload(gem);
            Assert.Empty(s.MinionsOf(id));
            Link(s, row, 1, 1);
            s.Tick(1.1);
            var actor = Assert.Single(s.MinionsOf(id));
            Link(s, row, 1, 1.2);
            Assert.Equal(actor, Assert.Single(s.MinionsOf(id)));
            Assert.Single(Assert.Single(writes));
            Assert.Empty(Reload(gem, false).MinionsOf(id));
            Assert.Empty(Reload(-1).MinionsOf(id));
            Assert.Empty(Reload(gem == 4040 ? 491 : 4040).MinionsOf(id));
            var next = Reload(gem);
            Assert.Single(next.MinionsOf(id));
            Assert.Equal(s.Gems, next.Gems);
            Link(next, row, 0, 1);
            Assert.Empty(writes.Last());
            Assert.Empty(Reload(gem).MinionsOf(id));
            Link(next, row, 1, 2);
            Assert.Single(writes.Last());
            next.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{node:X4}00"), 3);
            Assert.Empty(writes.Last());
            Assert.Empty(Reload(gem).MinionsOf(id));
        }
    }

    [LocalCompanionFact]
    public void Explicitly_linked_real_skills_require_the_right_source_and_stop_after_unlink()
    {
        foreach (var (row, variety, cls, asc, first, node, gem, weapon) in new[]
            { (206, 883, 1, 1, 23880, 13174, 4040, (string?)null),
              (1284, 1927, 3, 2, 15395, 52006, 600, "FourOneHandMace1"),
              (1340, 3231, 10, 3, 17923, 18826, 526, "FourQuarterstaff1") })
        {
            if (!Data.Value.Types.Values.Any(v => v.Row == variety)) continue;
            var s = Enter([first, node], (byte)cls, (byte)asc, gem: gem, weapon: weapon);
            Assert.Empty(s.MinionsOf(First + (uint)row));
            Assert.NotEmpty(Link(s, row, 2, .7));
            s.Tick(.8);
            Assert.Empty(s.MinionsOf(First + (uint)row));
            var answer = Link(s, row, 1, 1);
            s.Tick(1.1);
            Assert.True(s.MinionsOf(First + (uint)row).Count == 1,
                $"row {row} reply {System.Text.Encoding.UTF8.GetString(answer.Last()).Replace("\0", "")}");
            int life = s.MonsterLife(0);
            for (double t = 1.3; t <= 4.3; t += .2) s.Tick(t);
            Assert.True(s.MonsterLife(0) < life, $"damage from {row}");
            Link(s, row, 0, 4.5);
            Assert.Empty(s.MinionIds);
            life = s.MonsterLife(0);
            s.Tick(8);
            Assert.Equal(life, s.MonsterLife(0));
        }
    }

    [LocalCompanionFact]
    public void A_linked_companion_follows_when_no_target_is_visible()
    {
        if (!Data.Value.Types.Values.Any(v => v.Row == 883)) return;
        var s = Enter([23880, 13174], 1, 1, gem: 4040);
        Link(s, 206, 1, .7);
        s.Tick(.8);
        var actor = Assert.Single(s.MinionsOf(First + 206));
        // Spawn far from all monsters, then move the owner out of leash range.
        Link(s, 206, 0, .9);
        s.Walk.SetCell(300, 300, 1);
        Link(s, 206, 1, 1.1);
        s.Tick(1.2);
        var replacement = Assert.Single(s.MinionsOf(First + 206));
        Assert.NotEqual(actor, replacement);
        s.Walk.SetCell(330, 300, 1.3);
        Assert.Contains(s.Tick(1.7), msg => msg.Length >= 6 &&
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(msg) == InstanceMovementPoe2.DirectionMoveEchoId &&
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(msg.AsSpan(2)) == replacement);
    }

    [LocalCompanionFact]
    public void Dreamers_path_requires_a_living_keeper_and_consumes_it_until_resummon()
    {
        if (!Data.Value.Types.Values.Any(v => v.Row == 3231)) return;
        var s = Enter([17923, 18826, 25779, 41076], 10, 3, gem: 526, weapon: "FourQuarterstaff1");
        Assert.Equal(2, s.ActiveAscendantGrants);
        Assert.Empty(s.Handle(Use(1345), .7));
        Link(s, 1340, 1, .8);
        s.Tick(.9);
        var id = Assert.Single(s.MinionsOf(First + 1340));
        Assert.NotEmpty(s.Handle(Use(1345), 1));
        s.Tick(2);
        Assert.Empty(s.MinionsOf(First + 1340));
        Assert.True(s.MonsterLife(0) < 50000);
        Assert.Empty(s.Handle(Use(1345), 3));
        s.Tick(16);
        Assert.NotEqual(id, Assert.Single(s.MinionsOf(First + 1340)));
    }

    [LocalCompanionFact]
    public void Base_djinn_orders_spend_mana_and_land_without_firing_as_uncommanded_spells()
    {
        foreach (var (owner, row) in new[] { (13289, 590), (34207, 586) })
        {
            var s = Enter([owner]);
            s.Tick(5);
            Assert.Equal(50000, s.MonsterLife(0));
            int mana = s.PlayerMana;
            Assert.NotEmpty(Order(s, row, 6));
            Assert.True(s.PlayerMana < mana);
            s.Tick(7.3);
            s.Tick(11);
            Assert.True(s.MonsterLife(0) < 50000);
        }
    }
}
