using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The Unleashed's Runic Bindings and Torchoak Step's totems (InstanceSessionPoe2.UniqueArmourForms.cs), by the amounts of
/// the items' texts and KeywordPopups.</summary>
[Collection(SharedState.Name)]
public class UniqueArmourFormsPoe2Tests : SharedState
{
    const string Binding = "gain_runic_binding_stack_on_damaging_spell_hit_once_per_second", Bound = "runic_binding", Unbound = "runic_fury";

    const uint MainInventory = 1;

    static uint Gem => InstanceGemsPoe2.GemSkillId(0);

    static void Bind(InstanceSessionPoe2 s, int times, double from)
    {
        for (int k = 0; k < times; k++) WornStats.Call(s, "BindOnSpellHit", from + 0.5 * k + 1e-6 * k);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void A_spells_hit_gives_a_runic_binding(int worn, int stacks)
    {
        if (Off) return;
        var s = UniqueArmourUnarmedPoe2Tests.World(gem: "IceNovaPlayer", stats: [(Binding, worn)]);
        Assert.True(UniqueArmourUnarmedPoe2Tests.Hit(s, Gem) > 0);
        Assert.Equal(stacks, s.WornStacks(Bound));
    }

    [Fact]
    public void Bindings_come_every_half_second_up_to_ten_and_last_ten_seconds()
    {
        if (Off) return;
        var s = UniqueArmourUnarmedPoe2Tests.World(stats: [(Binding, 1)]);
        WornStats.Call(s, "BindOnSpellHit", 1.0);
        WornStats.Call(s, "BindOnSpellHit", 1.4);
        Assert.Equal(1, s.WornStacks(Bound));
        WornStats.Call(s, "BindOnSpellHit", 1.5);
        Assert.Equal(2, s.WornStacks(Bound));
        Bind(s, 12, 2);
        Assert.Equal(10, s.WornStacks(Bound));
        double last = 2 + 0.5 * 11;
        s.Tick(last + 9.9);
        Assert.Equal(10, s.WornStacks(Bound));
        s.Tick(last + 10.1);
        Assert.Equal(0, s.WornStacks(Bound));
    }

    [Fact]
    public void Each_binding_lowers_spell_damage_and_the_cost_efficiency()
    {
        if (Off) return;
        int Deals(int bindings)
        {
            var s = UniqueArmourUnarmedPoe2Tests.World(gem: "IceNovaPlayer", stats: [(Binding, 1), ("spell_damage_+%", 100)]);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            var before = s.CombatStats(0.9);
            int efficiency = before.GetValueOrDefault("base_skill_cost_efficiency_+%");
            WornStats.Call(s, "SetBindings", bindings, 0.95);
            Assert.Equal(efficiency - 2 * bindings, s.CombatStats(0.96).GetValueOrDefault("base_skill_cost_efficiency_+%"));
            return UniqueArmourUnarmedPoe2Tests.Hit(s, Gem);
        }
        double plain = Deals(0);
        Assert.InRange(Deals(5) / plain, 0.75 - 1.5 / plain, 0.75 + 1.5 / plain);
    }

    [Fact]
    public void An_animal_form_turns_bindings_into_unbound_potential()
    {
        if (Off) return;
        var s = SkillsWestWorldPoe2.Fight("BearMaulPlayer", 1, [SkillsWestWorldPoe2.Still(212, 200)], CharacterClass.Druid, null, "VolcanoPlayer");
        s.BonusPlayerStats[Binding] = 1;
        s.Tick(0.5);
        WornStats.Call(s, "SetBindings", 3, 0.9);
        var before = s.CombatStats(0.95);
        SkillsWestWorldPoe2.Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal((0, 3), (s.WornStacks(Bound), s.WornStacks(Unbound)));
        var with = s.CombatStats(2.5);
        int More(string stat) => with.GetValueOrDefault(stat) - before.GetValueOrDefault(stat);
        Assert.Equal((60, 30, 30), (More("damage_+%"), More("physical_damage_reduction_rating_+%"), More("maximum_energy_shield_+%")));
        // No Binding while an animal.
        WornStats.Call(s, "BindOnSpellHit", 2.6);
        Assert.Equal(0, s.WornStacks(Bound));
        // One less every five seconds.
        double lost = 2.5;
        for (; lost < 8 && s.WornStacks(Unbound) == 3; lost += 0.01) s.Tick(lost);
        Assert.Equal(2, s.WornStacks(Unbound));
        double next = lost;
        for (; next < lost + 7 && s.WornStacks(Unbound) == 2; next += 0.01) s.Tick(next);
        Assert.Equal((1, 5.0), (s.WornStacks(Unbound), Math.Round(next - lost, 1)));
        // A human skill ends it.
        SkillsWestWorldPoe2.Use(s, next, next + 2, 40, hold: 0.6, slot: 1);
        Assert.Equal((Poe2ShapeShiftForm.Human, 0), (s.Form, s.WornStacks(Unbound)));
    }

    // A Lineage Support that three spells take, held over a spell while `copies` others have it: whether the socket takes it.
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(1, 0, false)]
    [InlineData(1, 2, true)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]
    public void Copies_of_a_lineage_support_are_limited_across_the_skills(int copies, int more, bool goes)
    {
        if (Off) return;
        Poe2Gems.Gem[] spells = [.. new[] { "IceNovaPlayer", "SparkPlayer", "FireballPlayer", "FrostboltPlayer" }.Select(PlayerStatBenchPoe2.GemOf)];
        var lineage = PresetWorldPoe2.Gems.Gems.Where(g => g.SupportData?.Lineage == true).OrderBy(g => g.Row)
            .First(g => spells.All(spell => SupportsPoe2.Compatible(spell, [(g, 1)]).Count == 1));
        var s = ItemWorldPoe2.World([new SavedItem(MainInventory, 0, 0, lineage.Hash, 1)],
            gems: [.. spells.Select((g, slot) => new SavedGem(g.Hash, 1, slot)), .. Enumerable.Range(1, copies).Select(slot => new SavedGem(lineage.Hash, 1, slot, 0))]);
        s.BonusPlayerStats["lineage_support_gem_limit_+"] = more;
        s.Tick(0.5);
        s.Handle(Convert.FromHexString("002A00" + MainInventory.ToString("X8") + s.MainInventory.Single(e => e.Item.TypeHash == lineage.Hash).Id.ToString("X8") + "000000"), 0.6);
        Assert.Equal(lineage.Hash, s.Held!.Item.TypeHash);
        var spell = s.SkillSlots.Single(e => e.Item.TypeHash == spells[0].Hash);
        s.Handle(Convert.FromHexString("003900" + InstanceGemsPoe2.SkillSlotsInventoryId.ToString("X8") + spell.Id.ToString("X8") + "00000000FF0000"), 0.7);
        Assert.Equal(goes, s.Held is null);
        Assert.Equal(goes, s.SkillSlots.Single(e => e.Item.TypeHash == spells[0].Hash).Item.Sockets[0].Gem is not null);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(10, 900)]
    public void Enemies_in_the_presence_have_life_reserved(int percent, int left)
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([], monsters: [.. new[] { 205, 600 }.Select(x => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(x, 200, 1000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal }))]);
        s.BonusPlayerStats["unique_blood_price_enemies_in_presence_have_at_least_%_life_reserved"] = percent;
        for (double t = 0.5; t < 2; t += 1 / 30.0) s.Tick(t);
        Assert.Equal((left, 1000), (s.MonsterLife(0), s.MonsterLife(1)));
        Assert.True((bool)WornStats.Call(s, "AtFullLife", 0)!);
        WornStats.SetMonsterLife(s, 0, 500);
        for (double t = 2; t < 3; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(500, s.MonsterLife(0));
        Assert.False((bool)WornStats.Call(s, "AtFullLife", 0)!);
    }

    // The life that comes back in three seconds, a use tried first or not, and the charges it took.
    static (int Life, int Charges) Drinks(int worn, bool drink, params (string, int)[] stats)
    {
        var flask = ItemWorldPoe2.Types.Values.First(f => f.Name == "Greater Life Flask" && f.Flask is not null);
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(flask, []) with { InventoryId = 12 }]);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.BonusPlayerStats["non_unique_life_flasks_always_applied_with_no_instant_recovery_only_to_you"] = worn;
        s.Tick(0.5);
        s.SetPools(life: 500, mana: 200);
        int life = s.PlayerLife, charges = s.Flasks.Single().Item.Charges;
        if (drink) s.Handle(Convert.FromHexString("007000" + 12.ToString("X8") + s.Flasks.Single().Id.ToString("X8")), 0.5);
        for (double t = 0.5; t < 3.5 + 1e-6; t += 0.05) s.Tick(t);
        return (s.PlayerLife - life, charges - s.Flasks.Single().Item.Charges);
    }

    [Fact]
    public void Life_flasks_apply_their_effect_constantly_and_cannot_be_used()
    {
        if (Off) return;
        var flask = ItemWorldPoe2.Types.Values.First(f => f.Name == "Greater Life Flask" && f.Flask is not null).Flask!;
        double three = 150 * 3 / (flask.RecoveryTenths / 10.0);
        int plain = Drinks(0, false).Life;                          // what life regeneration gives by itself
        Assert.True(Drinks(0, true).Charges > 0);
        foreach (bool drink in new[] { false, true })
        {
            var (life, charges) = Drinks(1, drink);
            Assert.Equal((three, 0), (life - plain, charges), (x, y) => Math.Abs(x.Item1 - y.Item1) <= 2 && x.Item2 == y.Item2);
        }
        // Not at once with "Life Recovery from Flasks is instant", but all of it at the flask's rate.
        Assert.InRange(Drinks(1, false, ("life_flask_recovery_is_instant", 1)).Life - plain, three - 2, three + 2);
        // Reverie's own "less Life Flask Recovery".
        Assert.InRange(Drinks(1, false, ("unique_body_armour_life_flask_life_recovery_+%_final", -60)).Life - plain, three * 0.4 - 2, three * 0.4 + 2);
    }

    // Runic Influx: 40 % less from hits falls to 10 % in ten seconds and rises again; damage over time the other way round.
    [Theory]
    [InlineData(0.0, 40, 10)]
    [InlineData(5.0, 25, 25)]
    [InlineData(10.0, 10, 40)]
    [InlineData(15.0, 25, 25)]
    [InlineData(20.0, 40, 10)]
    public void Runic_influx_goes_back_and_forth_between_hits_and_damage_over_time(double after, int hits, int overTime)
    {
        if (Off) return;
        const string influx = "has_alternating_damage_taken_+%_final";
        var with = Arena(stats: [(influx, 1), ("life_regeneration_rate_+%", -100)]);
        var without = Arena(stats: [("life_regeneration_rate_+%", -100)]);
        double at = 0.9 + after;                                    // Arena's first tick, at 0.9, starts it
        for (double t = 1; t < at; t += 0.25) { with.Tick(t); without.Tick(t); }
        with.Tick(at);
        without.Tick(at);
        Assert.Equal(Struck(without, at: at).Life * (100 - hits) / 100.0, Struck(with, at: at).Life, 1.0);
        Assert.Equal((1 - hits / 100.0, 1 - overTime / 100.0), ((double)WornStats.Call(with, "InfluxTaken", at, true)!, (double)WornStats.Call(with, "InfluxTaken", at, false)!));
        Assert.Equal(1.0, (double)WornStats.Call(without, "InfluxTaken", at, false)!);
    }

    [Fact]
    public void Damage_over_time_is_less_under_runic_influx()
    {
        if (Off) return;
        int Burnt(int worn)
        {
            var s = Arena(stats: [("has_alternating_damage_taken_+%_final", worn), ("life_regeneration_rate_+%", -100)]);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AddPlayerDot", "ignite", 1000.0, 1.0, false, "ignited", 0.9)!).ToList();
            int life = s.PlayerLife;
            for (double t = 0.9; t < 2.2; t += 1 / 30.0) s.Tick(t);
            return life - s.PlayerLife;
        }
        int plain = Burnt(0);
        Assert.InRange(plain, 990, 1000);
        // 10 % less at first, 13 % less after the second: 11.5 % in the middle.
        Assert.InRange(Burnt(1) / (double)plain, 0.88, 0.89);
    }

    [Theory]
    [InlineData(false, 50, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 50, 50)]
    [InlineData(true, 100, 100)]
    public void Corrupted_gems_cost_life_for_a_part_of_their_mana(bool corrupted, int percent, int share)
    {
        if (Off) return;
        var gem = PlayerStatBenchPoe2.GemOf("IceNovaPlayer");
        var item = new SavedItem(InstanceGemsPoe2.SkillSlotsInventoryId, 0, 0, gem.Hash, 1, Craft: new SavedCraft(Corrupted: corrupted));
        var s = ItemWorldPoe2.World([], gems: [new SavedGem(gem.Hash, 1, 0, null, item)]);
        Assert.Equal(corrupted, s.SkillSlots.Single().Item.Corrupted);
        s.BonusPlayerStats[Poe2PassiveStats.CorruptedLifeCost] = percent;
        s.Tick(0.5);
        s.SetPools(life: 500, mana: 200);
        int mana = gem.At(1)!.Combat!.Mana;
        Assert.True((bool)WornStats.Call(s, "SpendPools", Gem, null!)!);
        Assert.Equal((mana * (100 - share) / 100, (int)Math.Round(mana * share / 100.0, MidpointRounding.AwayFromZero)), (200 - (int)Field(s, "_playerMana"), 500 - s.PlayerLife));
    }

    static Item Unique(string name, out Poe2Items.ItemType type)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var made = ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new ItemWorldPoe2.Always(0.5), 80)!;
        type = ItemWorldPoe2.Types.Values.Single(t => t.Hash == made.TypeHash);
        return made with { Identified = true };
    }

    static Poe2Crafting.Context Craft => new(ItemWorldPoe2.Mods, new ItemWorldPoe2.Always(0.9))
    {
        Data = Poe2CraftingData.Load(ItemWorldPoe2.Table("crafting.json")), TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id), Uniques = ItemWorldPoe2.Uniques,
    };

    [Theory]
    [InlineData("Glimpse of Chaos", true)]
    [InlineData("Keeper of the Arc", false)]
    public void Only_an_item_that_says_so_can_be_modified_while_corrupted(string name, bool can)
    {
        if (Off) return;
        var item = Unique(name, out var type);
        foreach (string currency in new[] { Poe2Crafting.DivineOrb, Poe2Crafting.ArmourersScrap })
        {
            Assert.NotNull(Poe2Crafting.Apply(currency, item, type, Craft));
            var made = Poe2Crafting.Apply(currency, item with { Corrupted = true }, type, Craft);
            Assert.Equal(can, made is not null);
            if (can) Assert.True(made!.Item.Corrupted);
            Assert.Null(Poe2Crafting.Apply(currency, item with { Corrupted = true, Mirrored = true }, type, Craft));
            Assert.Null(Poe2Crafting.Apply(currency, item with { Corrupted = true, Sanctified = true }, type, Craft));
        }
    }

    [Theory]
    [InlineData("Atziri's Splendour", false)]
    [InlineData("Keeper of the Arc", true)]
    public void Only_soul_cores_go_into_an_item_that_says_so(string name, bool runes)
    {
        if (Off) return;
        var item = Unique(name, out var type) with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] };
        Assert.NotNull(Poe2Crafting.Apply("Metadata/Items/SoulCores/SoulCoreChaos", item, type, Craft));
        Assert.Equal(runes, Poe2Crafting.Apply("Metadata/Items/SoulCores/RuneFire", item, type, Craft) is not null);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    public void Wayfarer_counts_the_waypoints(int waypoints)
    {
        if (Off) return;
        (double Armour, double Evasion, int Fire, int Chaos, InstanceSessionPoe2 S) Worn(int keystone)
        {
            var s = ItemWorldPoe2.World([]);
            s.BonusPlayerStats["keystone_wayfarer"] = keystone;
            s.BonusPlayerStats["physical_damage_reduction_rating_+%"] = s.BonusPlayerStats["evasion_rating_+%"] = 100;
            for (int k = 0; k < waypoints; k++) ((HashSet<string>)Field(s, "_waypoints")).Add($"area{k}");
            s.Tick(0.5);
            return (s.PlayerArmour(0.6), s.PlayerEvasion(0.6), s.PlayerResistance(Poe2DamageType.Fire, 0.6), s.PlayerResistance(Poe2DamageType.Chaos, 0.6), s);
        }
        var (with, without) = (Worn(1), Worn(0));
        // The armour takes its increases, the evasion does not (0x142728221).
        Assert.Equal((10.0 * waypoints, 5.0 * waypoints, waypoints, 0),
            (Math.Round(with.Armour - without.Armour, 6), Math.Round(with.Evasion - without.Evasion, 6), with.Fire - without.Fire, with.Chaos - without.Chaos));
        // One more: at once in the numbers, and told to the client, which counts by itself.
        ((HashSet<string>)Field(with.S, "_waypoints")).Add("another");
        var sent = ((IEnumerable<byte[]>)WornStats.Call(with.S, "WaypointsCounted")!).ToList();
        Assert.Equal(with.Armour + 10, with.S.PlayerArmour(0.7), 6);
        Assert.NotEmpty(sent);
        Assert.Contains((Protocol.Poe2Build.Stat(0x6b93), waypoints + 1), ((PlayerObjectPoe2)Field(with.S, "_player")).Stats!);
        Assert.Empty((IEnumerable<byte[]>)WornStats.Call(without.S, "WaypointsCounted")!);
    }

    // A totem with a monster beside it, and when it stands.
    static (InstanceSessionPoe2 S, uint Totem, double At) Totem(int monsterAt, params (string, int)[] stats)
    {
        var s = MinionCostSupportsPoe2Tests.TotemWorld(null, monsterAt);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        double at = MinionCostSupportsPoe2Tests.Place(s, 0.2);
        return (s, s.MinionIds.Single(), at);
    }

    static object Field(InstanceSessionPoe2 s, string name) => typeof(InstanceSessionPoe2).GetField(name, Private | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
    const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic;
    static (int X, int Y) CellOf(InstanceSessionPoe2 s, uint minion, double now) =>
        ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", Private | System.Reflection.BindingFlags.Static)!.Invoke(null, [WornStats.Call(s, "FindMinion", minion), now])!;

    [Theory]
    [InlineData(160)]
    [InlineData(200)]
    public void Totems_ignite_what_is_within_two_metres_by_their_life(int percent)
    {
        if (Off) return;
        double Burns(int away, int worn)
        {
            var (probe, id, _) = Totem(400);
            int x = CellOf(probe, id, 1).X + away;
            var (s, _, at) = Totem(x, ("unique_torchoak_step_totems_ignite_for_%_max_life", worn));
            for (double t = at; t < at + 0.6; t += 1 / 30.0) s.Tick(t);
            return s.MonsterDots(0).Where(d => d.Key == "ignite").Sum(d => d.PerSecond) / s.MinionLife(s.MinionIds.Single())!.Value;
        }
        Assert.Equal(percent / 100.0 * 0.2, Burns(10, percent), 0.001);   // an ignite burns for a fifth of the fire damage a second
        Assert.Equal(0, Burns(10, 0));
        Assert.Equal(0, Burns(40, percent));
    }

    [Theory]
    [InlineData(80)]
    [InlineData(100)]
    public void Totems_strike_back_with_fire_by_their_life(int percent)
    {
        if (Off) return;
        (int Lost, int Life) Struck(int worn)
        {
            var (s, id, at) = Totem(400, ("totems_gain_fire_thorns_damage_equal_to_x%_of_maximum_life", worn));
            int life = s.MonsterLife(0), full = s.MinionLife(id)!.Value;
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = new ItemWorldPoe2.Always(0);     // the totem does not evade
            var state = ((System.Collections.IList)Field(s, "_monsterStates"))[0]!;
            var from = state.GetType().GetField("SwingFrom")!;
            from.SetValue(state, CellOf(s, id, at));
            var hit = (IEnumerable<byte[]>)WornStats.Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(100, 100, 1000, 10, 0, 0), id, at)!;
            _ = hit.ToList();
            return (life - s.MonsterLife(0), full);
        }
        var (lost, of) = Struck(percent);
        Assert.Equal(of * percent / 100.0, lost, 1.0);
        Assert.Equal(0, Struck(0).Lost);
    }
}
