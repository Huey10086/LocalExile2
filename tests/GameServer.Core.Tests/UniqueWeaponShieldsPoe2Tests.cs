using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Raised unique shields, Sacrificial Flames, corrupted spell gems, ballista totems and sacrificed minions' arrows.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponShieldsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static uint Slot(int k) => InstanceGemsPoe2.GemSkillId(k);

    static SavedItem Of(string unique, params (string Stat, int Value)[] local)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        return Low.Worn(type, local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }
    static void Release(InstanceSessionPoe2 s, double at) => s.Handle(Convert.FromHexString("01AC00"), at);

    // Before the player, further off before them, behind them.
    static InstanceSessionPoe2 Shielded(SavedItem shield, MonsterRarity rarity, params (int X, int Y)[] cells)
    {
        var s = ItemWorldPoe2.World([shield], monsters: [.. ItemWorldPoe2.Dummies(null, cells).Select(m => m with { Object = m.Object with { Rarity = rarity } })], roll: 0.5);
        s.Tick(0.5);
        return s;
    }

    [Fact]
    public void The_window_exposes_those_before_it_while_raised()
    {
        if (Off) return;
        double cell = InstanceSessionPoe2.AreaCells(30);
        InstanceSessionPoe2 With(int on) => Shielded(Of("Window to Paradise", ("unique_shield_window_of_paradise_apply_elemental_exposure_while_raised", on)), MonsterRarity.Normal,
            (200 + (int)(cell * 0.6), 200), (200 + (int)(cell * 2) + 10, 200), (200 - (int)(cell * 0.6), 200));
        int Has(InstanceSessionPoe2 s, int i, double at) => s.MonsterExposure(i, Poe2DamageType.Fire, at);
        var s = With(1);
        Play(s, 0.6, 1);
        Assert.Equal(0, Has(s, 0, 1));                              // not raised
        East.Raise(s, 205, 200, 1);
        Play(s, 1.01, 3);
        Assert.Equal((30, 0, 0), (Has(s, 0, 3), Has(s, 1, 3), Has(s, 2, 3)));
        Assert.Equal((30, 30), (s.MonsterExposure(0, Poe2DamageType.Cold, 3), s.MonsterExposure(0, Poe2DamageType.Lightning, 3)));
        Release(s, 3);
        Play(s, 3.01, 3.5);
        Assert.Equal((30, 0), (Has(s, 0, 6.6), Has(s, 0, 7.1)));    // four seconds from the last of them
        var without = With(0);
        East.Raise(without, 205, 200, 1);
        Play(without, 1.01, 3);
        Assert.Equal(0, Has(without, 0, 3));
    }

    [Fact]
    public void The_runefathers_challenge_adds_power_and_gives_boasts()
    {
        if (Off) return;
        const string Raised = "apply_ancients_challenge_in_front_facing_radius_on_raise_shield", Most = "runefathers_boast_maximum_stacks";
        double near = InstanceSessionPoe2.AreaCells(60) * 0.6;
        InstanceSessionPoe2 With(int units, int most, MonsterRarity rarity = MonsterRarity.Normal) =>
            Shielded(Of("Eyes of the Runefather", (Raised, units), (Most, most)), rarity, (200 + (int)near, 200), (200 - (int)near, 200), (200 + (int)near, 203));
        double Power(InstanceSessionPoe2 s, int i) => (double)WornStats.Call(s, "PowerOf", i)!;
        var s = With(60, 10_000);
        Assert.Equal(1, Power(s, 0));
        East.Raise(s, 205, 200, 1);
        Assert.Equal((true, false, true), (s.MonsterChallenged(0), s.MonsterChallenged(1), s.MonsterChallenged(2)));
        Assert.Equal((6.0, 1.0), (Power(s, 0), Power(s, 1)));
        // "no more than once every 2 seconds": the one behind is not reached by a second raise at once, but by one later.
        Release(s, 1.1); Play(s, 1.11, 1.9);
        East.Raise(s, 195, 200, 2.0);
        Assert.False(s.MonsterChallenged(1));
        Release(s, 2.1); Play(s, 2.11, 3.4);
        East.Raise(s, 195, 200, 3.5);
        Assert.True(s.MonsterChallenged(1));

        int Bag(string id) => ((Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", 4.0)!).GetValueOrDefault(id);
        int Shown(uint key) => (int)WornStats.Call(s, "SheetStat", key)!;
        var (armour, evasion, shown) = (Bag("base_physical_damage_reduction_rating"), Bag("base_evasion_rating"), Shown(111));
        WornStats.Call(s, "OnMonsterKilled", 0, 0, 4.0);
        Assert.Equal(6, s.RunefathersBoasts);
        WornStats.Call(s, "OnMonsterKilled", 2, 0, 4.0);
        Assert.Equal(12, s.RunefathersBoasts);
        Assert.Equal((armour + 12, evasion + 12, shown + 12), (Bag("base_physical_damage_reduction_rating"), Bag("base_evasion_rating"), Shown(111)));
        Assert.Equal(12, Bag("stun_threshold_+"));
        WornStats.Call(s, "OnPlayerDeath");
        Assert.Equal(0, s.RunefathersBoasts);

        // Without the challenge no boast; the limit holds; a unique enemy's Power is 20 and 5.
        var none = With(0, 10_000);
        East.Raise(none, 205, 200, 1);
        WornStats.Call(none, "OnMonsterKilled", 0, 0, 2.0);
        Assert.Equal(0, none.RunefathersBoasts);
        var unique = With(60, 10, MonsterRarity.Unique);
        East.Raise(unique, 205, 200, 1);
        Assert.Equal(25, Power(unique, 0));
        WornStats.Call(unique, "OnMonsterKilled", 0, 0, 2.0);
        Assert.Equal(10, unique.RunefathersBoasts);
    }

    [Fact]
    public void The_shields_own_hits_challenge()
    {
        if (Off) return;
        bool Of_(int on, uint skill)
        {
            var s = Shielded(Of("Eyes of the Runefather", ("off_hand_apply_ancients_challenge_on_hit", on)), MonsterRarity.Normal, (205, 200));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "UniqueAfterHit", 0, 100_000_000, true, skill, 1.0, false, false)!).ToList();
            return s.MonsterChallenged(0);
        }
        Assert.Equal((true, false, false), (Of_(1, Poe2StartingSkills.BlockingSkillId), Of_(1, Poe2StartingSkills.WeaponAttackId), Of_(0, Poe2StartingSkills.BlockingSkillId)));
    }

    [Fact]
    public void Sacrificial_flames_give_fire_damage_and_frenzy_charges()
    {
        if (Off) return;
        const string Gain = "non_skill_base_all_damage_%_to_gain_as_fire_per_sacrificial_flame", Every = "gain_frenzy_charge_every_x_ms_at_maximum_sacrificial_flame";
        InstanceSessionPoe2 With(int flames, params (string, int)[] local)
        {
            var s = ItemWorldPoe2.World([Of("Oro's Sacrifice", local)], monsters: ItemWorldPoe2.Dummies(null, (205, 200)), roll: 0.5);
            s.Tick(0.5);
            for (int k = 0; k < flames; k++) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "GainFlame", Bench.GemOf("InfernalStepPlayer"), 1.0)!).ToList();
            return s;
        }
        double Hit(int flames, int gain) => ItemWorldPoe2.Attack(With(flames, (Gain, gain)), 1).Damage;
        double plain = Hit(0, 12);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.12, Hit(1, 12), plain * 0.01 + 1);
        Assert.Equal(plain * 1.36, Hit(3, 12), plain * 0.01 + 2);     // its own type and the fire it gains, each rounded down
        Assert.Equal(plain, Hit(3, 0));
        Assert.Equal(3, With(5).SacrificialFlames);

        int Charges(int flames, double until)
        {
            var s = With(flames, (Every, 1000));
            Play(s, 1.01, until);
            return s.Charges(ChargeTypePoe2.Frenzy, until);
        }
        Assert.Equal((0, 1, 2), (Charges(3, 1.9), Charges(3, 2.2), Charges(3, 3.2)));
        Assert.Equal(0, Charges(2, 5));
        var last = With(3);
        Play(last, 1.01, 12.9);
        Assert.Equal(3, last.SacrificialFlames);
        Play(last, 12.9, 13.1);
        Assert.Equal(0, last.SacrificialFlames);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public void Corrupted_spell_gems_have_more_levels(int level)
    {
        if (Off) return;
        int Level(string gem, bool corrupted, int more)
        {
            var g = Bench.GemOf(gem);
            var item = new SavedItem(0, 0, 0, g.Hash, 1, GemExperience: g.ItemExperience(level), Craft: new(Corrupted: corrupted, GemSockets: 2));
            var s = ItemWorldPoe2.World([Of("Atziri's Rule", ("corrupted_spell_skill_gem_level_+", more))], gems: [new SavedGem(g.Hash, level, 0, Item: item)]);
            return s.GemLevelInUse(0);
        }
        Assert.Equal((level + 4, level, level), (Level("SparkPlayer", true, 4), Level("SparkPlayer", false, 4), Level("SparkPlayer", true, 0)));
        Assert.Equal(level, Level("LightningArrowPlayer", true, 4));
    }

    [Fact]
    public void A_ballista_is_placed_up_to_the_limit()
    {
        if (Off) return;
        if (Poe2SkillKinds.Of("SiegeBallistaPlayer") is null) return;     // the ballistas themselves come with another change
        const string All = "when_placing_a_ballista_totem_place_totems_equal_to_your_max_totem_count";
        int Placed(int all, bool bond, int spirit = 300)
        {
            List<(string, int)> local = [(All, all), ("base_spirit_from_equipment", spirit)];
            if (bond) local.Add(("keystone_ancestral_bond", 1));
            var s = ItemWorldPoe2.World([Of("Ancestral Arbalest", [.. local])], CharacterClass.Mercenary, gems: [new SavedGem(Bench.GemOf("SiegeBallistaPlayer").Hash, 1, 0)]);
            s.Arrange("mana", 0, "on");
            s.Tick(0.5);
            s.Handle(PresetWorldPoe2.UseAt(Slot(0), 10, 0), 1);
            Release(s, 1.05);
            Play(s, 1.06, 4);
            return s.MinionIds.Count;
        }
        Assert.Equal((1, 2), (Placed(0, true), Placed(1, true)));       // Ancestral Bond doubles the limit of one
        Assert.Equal(1, Placed(1, false));
        Assert.Equal(1, Placed(1, true, spirit: 80));                   // 75 Spirit each
    }

    [Fact]
    public void Arrows_for_a_minion_pin()
    {
        if (Off) return;
        const string Pins = "sacrificed_minion_bow_attacks_are_pinning", Arrows = "sacrifice_minion_to_fire_X_additional_arrows", Physical = "sacrificed_minion_bow_attacks_gain_%_of_damage_as_extra_physical";
        string bow = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 6 && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        double Share(int pins, bool dead) => Bench.Strike(Bench.Scenes["plain"] with
        {
            Weapon = bow, Before = (s, t) => { if (dead) WornStats.Call(s, "ReviveLater", Slot(1), 1000, t); return t; },
        }, new Dictionary<string, int> { [Pins] = pins, [Arrows] = 2, [Physical] = 30 }, "LightningArrowPlayer").Session.MonsterPinShare(0);
        Assert.True(Share(1, true) > 0);
        Assert.Equal((0, 0), (Share(0, true), Share(1, false)));
    }
}
