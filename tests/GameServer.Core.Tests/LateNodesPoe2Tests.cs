using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The nodes of InstanceSessionPoe2.LateNodes.cs, each against the same fight without it. The player stands at (200, 200).</summary>
[Collection(SharedState.Name)]
public class LateNodesPoe2Tests : SharedState
{
    const string Volcanic = "VolcanicFissurePlayer", Earthshatter = "EarthshatterPlayer", Cry = "InfernalCryPlayer";

    // ---- Molten Fissures ----

    // Volcanic Fissure's aftershocks: 70 % less damage, 40 % less in client 1.0.1.
    static double Aftershock => Protocol.Poe2Build.Is101 ? 0.6 : 0.3;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Cataclysm_aftershocks_a_molten_fissure_every_four_seconds(int level)
    {
        if (!Ready) return;
        List<(double At, int Monster, double Life)> Blows(int value)
        {
            var s = Fight(Volcanic, level, 0, [Still(215, 200)]);
            s.BonusPlayerStats["molten_fissures_aftershock_every_4_seconds"] = value;
            var hits = Hits(s, 1, 16, 1, aim: (20, 0));
            Assert.Equal(0, s.MoltenFissures(16));
            return hits;
        }
        var plain = Assert.Single(Blows(0));
        var with = Blows(1);
        // Twelve seconds of life: at 4 and 8, the one at 12 finds it gone.
        Assert.Equal(3, with.Count);
        Assert.Equal(plain.Life, with[0].Life);
        double first = with[1].At - with[0].At;
        Assert.InRange(first, 3.8, 4.1);        // the blow is up to a tenth of a second behind the slam
        Assert.InRange(with[2].At - with[1].At, 3.95, 4.05);
        Assert.All(with.Skip(1), h => Assert.InRange(h.Life / plain.Life, Aftershock - 0.01, Aftershock + 0.01));
    }

    [Theory]
    [InlineData(20, 1)]     // the fissure begins beside the player
    [InlineData(20, 0)]
    public void Kaoms_Roar_aftershocks_the_molten_fissures_a_warcry_reaches(int aim, int value)
    {
        if (!Ready) return;
        var s = Fight(Volcanic, 1, 0, [Still(215, 200)], others: (Cry, 1));
        s.BonusPlayerStats["warcries_cause_molten_fissures_to_aftershock"] = value;
        double blow = Assert.Single(Hits(s, 1, 3, 1, aim: (aim, 0))).Life;
        var roar = Hits(s, 3, 5, 1, slot: 1, aim: (1, 0));
        if (value == 0) { Assert.Empty(roar); return; }
        Assert.InRange(Assert.Single(roar).Life / blow, Aftershock - 0.01, Aftershock + 0.01);
        // Out of the warcry's reach (36 cells) nothing happens.
        s.Walk.Place(100, 200, 5);
        Assert.Empty(Hits(s, 5.1, 7, 1, slot: 1, aim: (1, 0)));
    }

    [Theory]
    [InlineData(Volcanic, true, 20)]
    [InlineData(Volcanic, true, 40)]
    [InlineData(Volcanic, false, 20)]
    [InlineData(Earthshatter, true, 20)]
    public void Despoliation_leaves_jagged_ground_at_the_end_of_an_empowered_fissure(string effect, bool empowered, int radius)
    {
        if (!Ready) return;
        foreach (int value in new[] { 0, radius })
        {
            var s = Fight(effect, 1, 0, [Still(225, 200)], others: (Cry, 1));
            s.BonusPlayerStats["empowered_attack_fissures_create_jagged_ground_base_radius"] = value;
            if (empowered) { Hits(s, 1, 3, 1, slot: 1, aim: (1, 0)); Assert.True(s.EmpoweredAttacks > 0); }
            Assert.NotEmpty(Hits(s, 3, 4.5, 1, aim: (30, 0)));
            var grounds = s.GroundEffectsNow.Where(g => g.Type == "Jagged").ToList();
            if (value == 0 || !empowered) { Assert.Empty(grounds); continue; }
            // Earthshatter's ends where it is aimed, Volcanic Fissure's 40 cells on; its two branches end beside it.
            Assert.Equal(effect == Volcanic ? 3 : 1, grounds.Count);
            var ground = grounds[0];
            Assert.All(grounds, g => Assert.Equal(ground.RadiusCells, g.RadiusCells));
            Assert.Equal(effect == Volcanic ? 270 : 230, ground.Centre.X, 2.0);
            Assert.Equal(200, ground.Centre.Y, 2.0);
            Assert.Equal(radius * InstanceSessionPoe2.CellsPerAreaUnit, ground.RadiusCells, 0.01);
            Hits(s, 4.5, 9, 1);
            Assert.DoesNotContain(s.GroundEffectsNow, g => g.Type == "Jagged");
        }
    }

    // ---- Vampiric Boost ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Vial_of_Tainted_Blood_boosts_the_next_strike_after_a_life_flask(int value)
    {
        if (!Ready) return;
        double[] Blows(bool flask)
        {
            var s = Fight("BoneshatterPlayer", 1, 0, [Still(205, 200)]);
            s.BonusPlayerStats["next_strike_is_vampirically_boosted_after_using_life_flask"] = value;
            if (flask) Assert.Equal(value != 0, ((IEnumerable<byte[]>)WornStats.Call(s, "LifeFlaskBoosts", 0.5)!).Any());
            double first = Hits(s, 1, 2.5, 1, target: 0).Sum(h => h.Life);
            return [first, Hits(s, 3, 4.5, 1, target: 0).Sum(h => h.Life)];
        }
        double[] without = Blows(false), with = Blows(true);
        Assert.True(without[0] > 0);
        Assert.Equal(value == 0 ? 1 : 1.3, with[0] / without[0], 0.005);
        Assert.Equal(1, with[1] / without[1], 0.005);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_life_flask_drunk_gives_the_boost_to_one_strike(int value)
    {
        if (!Ready) return;
        var flask = ItemWorldPoe2.Item(ItemWorldPoe2.Types["Metadata/Items/Flasks/FourFlaskLife1"]) with { InventoryId = 12, X = 0 };
        var s = ItemWorldPoe2.World([flask], monsters: ItemWorldPoe2.Dummies(null, (203, 200)), roll: 0.999);
        s.BonusPlayerStats["next_strike_is_vampirically_boosted_after_using_life_flask"] = value;
        s.Tick(0.5);
        bool Takes(string kind, double at) => (bool)WornStats.Call(s, "TakeVampiricBoost",
            PresetWorldPoe2.Gems.Gems.First(g => g.Is("Strike") == (kind == "Strike") && g.Is("Attack")), at)!;
        Assert.False(Takes("Strike", 0.6));
        s.Handle(Convert.FromHexString("008C0000000000"), 1);
        Assert.False(Takes("other", 1.1));
        Assert.Equal(value != 0, Takes("Strike", 30));      // it waits
        Assert.False(Takes("Strike", 30.1));
    }

    // ---- Life regeneration ----

    const int Full = 1_000_000, Hurt = 100_000;

    // A monster that regenerates 10 % of its life a second.
    static Poe2Monster Healing(int x, int armour = 0, int level = 60)
    {
        var m = Still(x, 200, Full, level: level).With(armour);
        return m with { Rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["life_regeneration_rate_per_minute_%"] = 600 }) };
    }

    // What the monster regenerates in a second, as a share of what it does by itself.
    static double Regenerated(InstanceSessionPoe2 s, double at, int i = 0)
    {
        // The session gives it twice a second: up to date at both ends.
        void Settle(double t) => _ = ((IEnumerable<byte[]>)WornStats.Call(s, "MonsterRegenTick", t)!).Count();
        s.Tick(at);
        Settle(at);
        WornStats.SetMonsterLife(s, i, Hurt);
        for (double t = at + 0.05; t < at + 1 - 1e-9; t += 0.05) s.Tick(t);
        Settle(at + 1);
        return (s.MonsterLife(i) - Hurt) / (0.1 * Full);
    }

    static void Is(double expected, double actual) => Assert.Equal(expected, actual, 0.005);

    [Theory]
    [InlineData(-50, 0.5)]
    [InlineData(-100, 0)]       // Whispers of the Flesh's
    public void Fated_End_takes_from_the_regeneration_of_the_cursed(int value, double left)
    {
        if (!Ready) return;
        foreach (var (cursed, node, expected) in new[] { (false, value, 1.0), (true, 0, 1.0), (true, value, left) })
        {
            var s = SkillsWestWorldPoe2.Fight("DespairPlayer", 1, [Healing(215, level: 1)], CharacterClass.Witch, []);
            s.BonusPlayerStats["enemies_cursed_by_you_have_life_regeneration_rate_+%"] = node;
            // A curse of the first level takes no monster of a high one.
            if (cursed) { Use(s, 1, 4, 15); Assert.Equal(["DespairPlayer"], s.MonsterDebuffs(0, 4)); }
            Is(expected, Regenerated(s, 4));
        }
    }

    [Theory]
    [InlineData(-75, 0.25)]
    [InlineData(-30, 0.7)]
    public void Heartstopping_Presence_takes_from_the_regeneration_in_the_presence(int value, double left)
    {
        if (!Ready) return;
        double[] Both(int node)
        {
            var s = Fight("BoneshatterPlayer", 1, 0, [Healing(210), Healing(330)]);
            s.BonusPlayerStats["enemies_in_presence_life_regeneration_+%"] = node;
            return [Regenerated(s, 1), Regenerated(s, 3, 1)];
        }
        double[] without = Both(0), with = Both(value);
        Is(1, without[0]); Is(1, without[1]);
        Is(left, with[0]); Is(1, with[1]);
    }

    [Theory]
    [InlineData("SummonSkeletalWarriorsPlayer", true, 0.25)]
    [InlineData("SummonSkeletalWarriorsPlayer", false, 1)]
    public void Necrotic_Touch_takes_from_the_regeneration_after_an_undead_minions_critical_hit(string effect, bool critical, double left)
    {
        if (!Ready) return;
        foreach (int value in new[] { 0, -75 })
        {
            var s = SkillsWestWorldPoe2.Fight(effect, 1, [Healing(330)], CharacterClass.Witch, []);
            s.CombatRules = true;
            s.BonusPlayerStats["minion_critical_hits_apply_life_regeneration_rate_+%_for_4_seconds"] = value;
            Run(s, 0.1, 3);
            var minion = WornStats.Call(s, "FindMinion", s.MinionsOf(Slot())[0])!;
            s.CombatRandom = new ItemWorldPoe2.Always(critical ? 0 : 0.9999);
            Assert.Equal(critical, (double)WornStats.Call(s, "AllyCritical", minion, 0, 3.0, null, 0)! > 1);
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            Is(value == 0 ? 1 : left, Regenerated(s, 3));
            Is(1, Regenerated(s, 7));       // four seconds after it
        }
    }

    // Carved Tenacity, "Enemies you Critically Hit get 100% reduced Life Regeneration Rate for 4 seconds".
    [Theory]
    [InlineData(-100, true, 0)]
    [InlineData(-40, true, 0.6)]
    [InlineData(-100, false, 1)]
    [InlineData(0, true, 1)]
    public void The_players_critical_hits_take_from_the_regeneration(int value, bool critical, double left)
    {
        if (!Ready) return;
        var s = Bench.World(new("a target", new Dictionary<string, int> { ["critical_hits_apply_life_regeneration_rate_+%_for_4_seconds"] = value,
            ["critical_strike_chance_+%"] = critical ? 1_000_000 : -1000 }, Weapon: Bench.BaseOf(5), Targets: [new()]));
        double t = Bench.Play(s, 0.1, 1);
        var (damage, seconds) = ItemWorldPoe2.Attack(s, t);
        Assert.Equal((true, critical), (damage > 0, s.LastAttackCritical));
        Is(left, s.RegenerationFactor(0, t + seconds + 0.1));
        Is(1, s.RegenerationFactor(0, t + seconds + 4.1));
    }

    [Theory]
    [InlineData("SummonSkeletalWarriorsPlayer", 0.25)]
    [InlineData("SummonAzmerianWolfPlayer", 1)]
    public void Necrotic_Touch_is_for_undead_minions_only(string effect, double left)
    {
        if (!Ready) return;
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        MonsterObjectPoe2.AllowNoDataExtras = true;
        try
        {
            var s = Bench.World(new("a minion", new Dictionary<string, int> { ["minion_critical_hits_apply_life_regeneration_rate_+%_for_4_seconds"] = -75 },
                Also: effect, Targets: [new(Armour: 1)], Before: (s, t) => Bench.Play(s, t, 3)));
            s.CombatRandom = new ItemWorldPoe2.Always(0);
            var minion = ((System.Collections.IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
            Assert.True((double)WornStats.Call(s, "AllyCritical", minion, 0, 3.0, null, 0)! > 1);
            Is(left, s.RegenerationFactor(0, 3));
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }
    }

    [Theory]
    [InlineData(1, 0.8)]
    [InlineData(3, 0.4)]
    [InlineData(6, 0)]
    public void Lasting_Anguish_takes_from_the_regeneration_for_each_impale_extracted(int impales, double left)
    {
        if (!Ready) return;
        foreach (int value in new[] { 0, -20 })
        {
            var s = Fight("BoneshatterPlayer", 1, 0, [Healing(215), Healing(230)]);
            s.BonusPlayerStats["enemies_from_which_you_extract_impale_life_regeneration_rate_+%_for_8_seconds_per_impale_extracted"] = value;
            _ = s.ImpaleMonster(0, 1000, impales, 0, 1).Count();
            Is(1, Regenerated(s, 1));       // to have them on is not enough
            WornStats.Call(s, "TakeImpales", 0, impales, 0u, 2.0, new List<byte[]>());
            Is(value == 0 ? 1 : left, Regenerated(s, 2));
            Is(1, Regenerated(s, 4, 1));
            Is(value == 0 ? 1 : left, Regenerated(s, 8.9));
            Is(1, Regenerated(s, 10));
        }
    }

    [Fact]
    public void Punctured_Lung_stops_the_regeneration_of_the_fully_armour_broken()
    {
        if (!Ready) return;
        foreach (var (node, broken, expected) in new[] { (1, 0, 1.0), (1, 100, 1.0), (0, 1000, 1.0), (1, 1000, 0.0) })
        {
            var s = Fight("BoneshatterPlayer", 1, 0, [Healing(215, armour: 1000)], rules: true);
            s.BonusPlayerStats["broken_armour_enemies_cannot_regenerate_life"] = node;
            int armour = s.MonsterArmour(0, 1);
            if (broken > 0) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "BreakArmour", Slot(), 0, armour * broken / 1000, 1.0, broken == 1000)!).Count();
            Assert.Equal(broken == 1000, s.MonsterArmourFullyBroken(0, 1));
            Is(expected, Regenerated(s, 1));
        }
    }

    // One sum, as the monster's own stat is.
    [Fact]
    public void What_takes_from_the_regeneration_is_added_up()
    {
        if (!Ready) return;
        var s = Fight("BoneshatterPlayer", 1, 0, [Healing(210)]);
        s.BonusPlayerStats["enemies_in_presence_life_regeneration_+%"] = -30;
        s.BonusPlayerStats["enemies_from_which_you_extract_impale_life_regeneration_rate_+%_for_8_seconds_per_impale_extracted"] = -20;
        _ = s.ImpaleMonster(0, 1000, 1, 0, 1).Count();
        WornStats.Call(s, "TakeImpales", 0, 1, 0u, 1.0, new List<byte[]>());
        Is(0.5, Regenerated(s, 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_fissure_skills_duration_keeps_a_molten_fissure_longer(int level)
    {
        if (!Ready) return;
        double Stays(int value)
        {
            var s = Fight(Volcanic, level, 0, [Still(215, 200)]);
            s.BonusPlayerStats["fissure_skill_duration_+%"] = value;
            double contact = Assert.Single(Hits(s, 1, 3, 1, aim: (20, 0))).At, t = 3;
            while (s.MoltenFissures(t) > 0) t += 0.05;
            return t - contact;
        }
        Assert.Equal(1.25, Stays(25) / Stays(0), 0.02);
    }

    // ---- The quiver ----

    // The quiver's 40 Dexterity, and nothing of the bow's or the ring's.
    [Theory]
    [InlineData(61356, 6)]
    [InlineData(30341, 20)]
    public void A_node_raises_a_quivers_bonuses(int node, int percent)
    {
        if (!Ready) return;
        static SavedItem On(string type, byte row, params SavedMod[] mods) => ItemWorldPoe2.Item(ItemWorldPoe2.Plain(type), mods) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        static int Dexterity(ushort? node, bool quiver) => ItemWorldPoe2.World([On("Bow", Poe2Equipment.Weapon1Row), On("Ring", Poe2Equipment.Ring1Row, ItemWorldPoe2.With(("additional_dexterity", 30))),
            .. quiver ? new[] { On("Quiver", Poe2Equipment.Offhand1Row, ItemWorldPoe2.With(("additional_dexterity", 40))) } : []], node: node).Sheet.Dexterity;
        Assert.Equal(40 * percent / 100, Dexterity((ushort)node, true) - Dexterity(null, true));
        Assert.Equal(0, Dexterity((ushort)node, false) - Dexterity(null, false));
    }
}
