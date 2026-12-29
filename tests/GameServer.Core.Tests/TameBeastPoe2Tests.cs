using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Tame Beast from its real gem: which monsters it takes, the gem it becomes, what that saves, and the companion.</summary>
[Collection(SharedState.Name)]
public sealed partial class TameBeastPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public TameBeastPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));
    static readonly Lazy<Dictionary<ushort, Poe2Monsters.Variety>> Beasts = new(() => Poe2Monsters.Beasts(Varieties.Value));
    static readonly Lazy<Poe2MonsterRarity.Table> Mods = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));

    static bool Ready => SkillsWestWorldPoe2.Ready && Beasts.Value.Count > 0;

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
    static uint Skill => InstanceGemsPoe2.GemSkillId(0);

    // Some beast with an attack; the same every time.
    static Poe2Monsters.Variety Beast => Varieties.Value.Values.Where(v => v.Beast != 0 && v.TamedAs is null
        && PresetWorldPoe2.Minion(v.Id, 60)?.Attack is not null).OrderBy(v => v.Id, StringComparer.Ordinal).First();

    // The modifier with this stat at the value, and its other stats at 0.
    static ItemMod Mod(string stat, int value)
    {
        var mod = Mods.Value.Affixes.First(m => m.Stats.Any(x => x.Stat == stat));
        return new(ModSection.Explicit, mod.Hash, [.. mod.Stats.Select(x => x.Stat == stat ? value : 0)]);
    }

    static Poe2Monster Wild(string variety, MonsterRarity rarity, params ItemMod[] mods)
    {
        var m = Poe2Monsters.InArea([new(variety, null, null, 208, 200, 0)], Varieties.Value, 60, Levels.Value, []).First();
        return rarity == MonsterRarity.Normal ? m : Poe2MonsterRarity.With(m, Poe2MonsterRarity.Create(Mods.Value, rarity, mods, []));
    }

    static InstanceSessionPoe2 World(IReadOnlyList<SavedGem> gems, params Poe2Monster[] monsters)
    {
        // TamedAs and MonsterMods are init only, and the shared world has no place for them.
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, gems, monsters);
        typeof(InstanceSessionPoe2).GetProperty("TamedAs")!.SetValue(s, (Func<ushort, Poe2Monsters.Variety?>)(h => Beasts.Value.GetValueOrDefault(h)));
        typeof(InstanceSessionPoe2).GetProperty("MonsterMods")!.SetValue(s, Mods.Value);
        return s;
    }

    static InstanceSessionPoe2 Tamer(params Poe2Monster[] monsters) => World([new(Gem("TameBeastPlayer").Hash, 20, 0)], monsters);

    static void Kill(InstanceSessionPoe2 s, double at) => SkillsEastWorldPoe2.Call(s, "DamageMonster", 0, 1_000_000_000, at);

    static uint Slotted(InstanceSessionPoe2 s) => s.SavedGems.Single(g => g.Slot == 0).TypeHash;

    // The gem after a beast with these modifiers was caught.
    static SavedGem Caught(params ItemMod[] mods)
    {
        var s = Tamer(Wild(Beast.Id, MonsterRarity.Rare, mods));
        SkillsWestWorldPoe2.Use(s, 1, 3, 8, target: 0);
        Kill(s, 3);
        SkillsWestWorldPoe2.Run(s, 3.05, 3.2);
        return s.SavedGems.Single(g => g.Slot == 0);
    }

    static object Companion(InstanceSessionPoe2 s) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;

    [Theory]
    [InlineData(true, MonsterRarity.Rare, 3, true)]
    [InlineData(true, MonsterRarity.Magic, 3, false)]
    [InlineData(true, MonsterRarity.Rare, 30, false)]    // the wisps are gone: 8 s and 0.2 s a level
    [InlineData(false, MonsterRarity.Rare, 3, false)]
    public void A_rare_beast_that_dies_in_the_wisps_is_in_the_gem(bool beast, MonsterRarity rarity, double dies, bool caught)
    {
        if (!Ready) return;
        string variety = beast ? Beast.Id : Varieties.Value.Values.Where(v => v.Beast == 0 && v.Id.Contains("Zombie")).OrderBy(v => v.Id, StringComparer.Ordinal).First().Id;
        var s = Tamer(Wild(variety, rarity));
        SkillsWestWorldPoe2.Use(s, 1, dies, 8, target: 0);
        Kill(s, dies);
        SkillsWestWorldPoe2.Run(s, dies + 0.05, dies + 0.2);
        Assert.Equal(Gem(caught ? "SummonBeastPlayer" : "TameBeastPlayer").Hash, Slotted(s));
        var saved = s.SavedGems.Single(g => g.Slot == 0);
        Assert.Equal(20, saved.Level);
        Assert.Equal(caught ? Beast.Beast : null, saved.Item?.Tamed?.Monster);
    }

    [Fact]
    public void Without_the_skill_a_dead_beast_changes_nothing()
    {
        if (!Ready) return;
        var s = Tamer(Wild(Beast.Id, MonsterRarity.Rare));
        Kill(s, 1);
        SkillsWestWorldPoe2.Run(s, 1.05, 1.3);
        Assert.Equal(Gem("TameBeastPlayer").Hash, Slotted(s));
    }

    [Fact]
    public void The_saved_gem_summons_the_beast_and_it_fights()
    {
        if (!Ready) return;
        var s = World([Caught()], SkillsWestWorldPoe2.Still(208, 200, 10_000_000));
        SkillsWestWorldPoe2.Run(s, 1, 12);
        Assert.Equal(Beast.Id, s.MinionVariety(Assert.Single(s.MinionsOf(Skill))));
        Assert.True(s.MonsterLife(0) < 10_000_000, "it did not hit the monster");
    }

    // 0x142b57210 and 0x140330050: sqrt(experience / 100) in hundredths, times 30, of the maximum Spirit, rounded up.
    [Theory]
    [InlineData(100, 3000)]
    [InlineData(200, 4230)]
    [InlineData(1200, 10_000)]
    public void The_share_of_Spirit_is_the_clients(int experience, int permyriad) =>
        Assert.Equal(permyriad, InstanceSessionPoe2.TamedReservationPermyriad(experience));

    [Fact]
    public void It_reserves_its_share_and_an_empty_gem_nothing()
    {
        if (!Ready) return;
        var s = World([Caught()]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        int share = InstanceSessionPoe2.TamedReservationPermyriad(Beast.ExperienceMultiplier);
        Assert.Equal((share * s.SpiritMaximum + 9_999) / 10_000, s.SpiritReserved);
        // Its gem is on or off: a number of the client's brings no second one.
        s.Handle(Convert.FromHexString($"006700{Skill:X8}0000000000000000070A0A0A" + new string('0', 96)), 2);
        SkillsWestWorldPoe2.Run(s, 2, 8);
        Assert.Single(s.MinionIds);
        var empty = World([new(Gem("SummonBeastPlayer").Hash, 20, 0)]);
        SkillsWestWorldPoe2.Run(empty, 1, 2);
        Assert.Equal((0, 0), (empty.SpiritReserved, empty.MinionIds.Count));
    }

    [Fact]
    public void It_keeps_the_first_four_modifiers()
    {
        if (!Ready) return;
        ItemMod[] five = [Mod("base_fire_damage_resistance_%", 30), Mod("base_cold_damage_resistance_%", 30), Mod("critical_strike_chance_+%", 100),
            Mod("accuracy_rating_+%", 50), Mod("base_chaos_damage_resistance_%", 40)];
        var gem = Caught(five);
        Assert.Equal(five.Select(m => m.Hash), gem.Item!.Tamed!.Mods.Select(m => m.Hash));
        var s = World([gem]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        var kept = (Poe2MonsterRarity.Rolled)Companion(s).GetType().GetField("Tamed")!.GetValue(Companion(s))!;
        Assert.Equal((30, 30, 0), (kept["base_fire_damage_resistance_%"], kept["base_cold_damage_resistance_%"], kept["base_chaos_damage_resistance_%"]));
    }

    // Not the life of a rare monster, eight times as much (monster_no_life_es_scaling_from_rarity).
    [Fact]
    public void Its_life_is_that_of_its_kind()
    {
        if (!Ready) return;
        var s = World([Caught()]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        var kind = PresetWorldPoe2.Minion(Beast.Id, (byte)((Poe2Monster)Companion(s).GetType().GetField("Monster")!.GetValue(Companion(s))!).Level)!;
        Assert.InRange(s.MinionLife(s.MinionIds[0])!.Value / (double)kind.Object.Life, 0.5, 2);
    }

    [Fact]
    public void Its_attack_speed_modifier_makes_it_faster()
    {
        if (!Ready) return;
        double Speed(params ItemMod[] mods)
        {
            var s = World([Caught(mods)]);
            SkillsWestWorldPoe2.Run(s, 1, 2);
            return (double)SkillsEastWorldPoe2.Call(s, "MinionSpeedMore", Companion(s), 2.0)!;
        }
        var quick = Mods.Value.Affixes.First(m => m.Stats.Any(x => x.Stat == "attack_and_cast_speed_+%"));
        Assert.True(Speed(new ItemMod(ModSection.Explicit, quick.Hash, [.. quick.Stats.Select(x => x.Max)])) > Speed());
    }

    // Catch a real modifier, reload its gem, and give the companion a purely physical hit far from its target.
    static (InstanceSessionPoe2 World, object Beast) Reloaded(params ItemMod[] mods)
    {
        var target = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(400, 200, 10_000_000, MonsterObjectPoe2.BaseComponents))
        {
            LevelStats = new(60, 1000, 0, 0, 0, 0, 100),
            Rolled = new(MonsterRarity.Magic, [], [], new Dictionary<string, int> { ["base_fire_damage_resistance_%"] = 50 }),
        };
        var s = World([Caught(mods)], target);
        s.CombatRules = s.MonsterHitModifiers = true;
        s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(0.9999);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        var m = Companion(s);
        m.GetType().GetField("Casting")!.SetValue(m, new DamagePoe2(1000, 0, 0, 0, 0));
        return (s, m);
    }

    [Theory]
    [InlineData("fire", DamageType.Fire)]
    [InlineData("cold", DamageType.Cold)]
    [InlineData("lightning", DamageType.Lightning)]
    [InlineData("chaos", DamageType.Chaos)]
    public void Extra_damage_keeps_its_type_after_capture(string stat, DamageType type)
    {
        if (!Ready) return;
        var (s, m) = Reloaded(Mod("non_skill_base_all_damage_%_to_gain_as_" + stat, 40));
        var parts = (DamagePoe2)WornStats.Call(s, "MinionParts", m, 1000d, 2.1)!;
        Assert.Equal(1000, parts.Physical, 6);
        Assert.Equal(400, parts[type], 6);
        Assert.Equal(1400, parts.Total, 6);
    }

    [Fact]
    public void A_beasts_extra_fire_is_mitigated_once_as_fire()
    {
        if (!Ready) return;
        (int Damage, double Multiplier) Dealt(params ItemMod[] mods)
        {
            var (s, m) = Reloaded(mods);
            int before = s.MonsterLife(0);
            var multiplier = (double)WornStats.Call(s, "MinionDamageMoreOn", m, 0, 2.1)!;
            WornStats.Call(s, "MinionDamagesMonster", m, 0, 1000, 2.1);
            return (before - s.MonsterLife(0), multiplier);
        }
        var plain = Dealt();
        var extra = Dealt(Mod("non_skill_base_all_damage_%_to_gain_as_fire", 40));
        Assert.Equal(plain.Multiplier, extra.Multiplier);
        // 40% of the companion's scaled hit, then 50% fire resistance. Its physical hit sees the same armour.
        Assert.Equal(1000 * plain.Multiplier * 0.4 * 0.5, extra.Damage - plain.Damage, 1.0);
    }

    [Theory]
    [InlineData("global_poison_on_hit", "poison")]
    [InlineData("global_bleed_on_hit", "bleeding")]
    [InlineData("always_ignite", "ignited")]
    [InlineData("always_shock", "shocked")]
    [InlineData("all_damage_can_chill", "chilled")]
    [InlineData("armour_break_physical_damage_%_dealt_as_armour_break", "broken")]
    public void A_kept_modifier_reaches_a_physical_hit_and_only_while_enabled(string stat, string effect)
    {
        if (!Ready) return;
        var row = Mods.Value.Affixes.First(a => a.Stats.Any(v => v.Stat == stat));
        var mod = new ItemMod(ModSection.Explicit, row.Hash, [.. row.Stats.Select(v => v.Max)]);
        foreach (bool enabled in new[] { false, true })
        {
            var (s, m) = Reloaded(mod);
            s.MonsterHitModifiers = enabled;
            var hit = new DamagePoe2(100, 0, 0, 0, 0);
            WornStats.Call(s, "AllyAilments", m, 0, hit, hit, 2.1);
            Assert.Equal(enabled, effect switch
            {
                "shocked" => s.MonsterShockFactor(0, 2.2) > 1,
                "chilled" => s.MonsterChillSlow(0, 2.2) >= 0.1,
                "broken" => s.MonsterArmourFullyBroken(0, 2.2),
                _ => s.HasBuff(s.MonsterId(0), effect, 2.2),
            });
        }
    }

    [Fact]
    public void The_fifth_modifier_does_not_affect_the_beasts_hits()
    {
        if (!Ready) return;
        var (s, m) = Reloaded(Mod("base_fire_damage_resistance_%", 30), Mod("base_cold_damage_resistance_%", 30),
            Mod("critical_strike_chance_+%", 100), Mod("accuracy_rating_+%", 50), Mod("global_bleed_on_hit", 1));
        var hit = new DamagePoe2(100, 0, 0, 0, 0);
        WornStats.Call(s, "AllyAilments", m, 0, hit, hit, 2.1);
        Assert.False(s.HasBuff(s.MonsterId(0), "bleeding", 2.2));
    }

    [Fact]
    public void A_captured_beast_keeps_its_projectiles_and_area_without_increasing_a_fixed_volley()
    {
        if (!Ready) return;
        var (s, beast) = Reloaded(Mod("number_of_additional_projectiles", 4), Mod("rare_monster_mod_area_of_effect_+%_final", 100));
        var (plain, other) = Reloaded();
        double Reach(InstanceSessionPoe2 world, object m) => (double)WornStats.Call(world, "MinionReach", m)!;
        Assert.Equal(1.41, Reach(s, beast) / Reach(plain, other), 6);

        int Count(object m, params string[] flags)
        {
            var volley = Poe2MonsterVolley.Of(new Dictionary<string, int> { ["base_number_of_projectiles"] = 1 },
                flags, ["Attack", "Projectile"], 2250, 2, useTarget: false)!;
            return ((Poe2MonsterVolley)typeof(InstanceSessionPoe2).GetMethod("TamedVolley",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [m, volley])!).Count;
        }
        Assert.Equal(1, Count(other, "base_is_projectile"));
        Assert.Equal(5, Count(beast, "base_is_projectile"));
        Assert.Equal(1, Count(beast, "base_is_projectile", "number_of_projectiles_cannot_be_modified"));

        var retained = (Poe2MonsterRarity.Rolled)beast.GetType().GetField("Tamed")!.GetValue(beast)!;
        uint Key(string id) => Poe2SkillStatKeys.ByName[id];
        var stats = Poe2MonsterRarity.WithSkillModifiers([new(0x103, 1, 1,
            SkillStats: [(Key("skill_fires_projectiles"), 1), (Key("virtual_base_number_of_projectiles"), 1)])], retained)![0].SkillStats!;
        Assert.Contains((Key("unscaled_number_of_additional_projectiles"), 4), stats);
        Assert.Contains((Key("total_skill_area_of_effect_radius_+%_including_final"), 41), stats);
    }

    static ItemMod Affix(string id)
    {
        var row = Mods.Value.Affixes.First(a => a.Id == id);
        return new(ModSection.Explicit, row.Hash, [.. row.Stats.Select(v => v.Max)]);
    }

    [Theory]
    [InlineData("MonsterPhysicalDamageAura1", "physical_damage_+%", 40)]
    [InlineData("MonsterResistanceAura1", "base_resist_all_elements_%", 35)]
    [InlineData("MonsterEnergyShieldAura1", "base_maximum_life_%_to_gain_as_total_energy_shield", 30)]
    [InlineData("MonsterIncreasedSpeedAura1", "attack_and_cast_speed_+%", 25)]
    [InlineData("MonsterIncreasedSpeedAura1", "base_movement_velocity_+%", 25)]
    public void Retained_auras_reach_nearby_minions_without_counting_twice(string mod, string stat, int expected)
    {
        if (!Ready) return;
        var (s, owner) = Reloaded(Affix(mod));
        var source = (InstanceSessionPoe2.Minion)owner;
        var ally = (InstanceSessionPoe2.Minion)Reloaded().Beast;
        int Bonus(object target) => (int)WornStats.Call(s, "AllyStat", target, stat, 2.1)!;
        source.Walk.Place((200, 200), 2.1);
        ally.Walk.Place((400, 200), 2.1);
        var original = ally.Tamed;
        int baseline = Bonus(ally);   // e.g. the rare beast's innate movement speed, before the aura
        ally.Walk.Place((201, 200), 2.1);
        Assert.Equal(expected, Bonus(source) - baseline);
        Assert.Equal(expected, Bonus(ally) - baseline);
        ally.Tamed = source.Tamed;
        Assert.Equal(expected, Bonus(ally) - baseline);
        ally.Tamed = original;
        ally.Walk.Place((400, 200), 2.1);
        Assert.Equal(baseline, Bonus(ally));
        ally.Walk.Place((201, 200), 2.1);
        source.Life = 0;
        Assert.Equal(baseline, Bonus(ally));
    }

    [Theory]
    [InlineData("Burning", "IgnitedGround")]
    [InlineData("Chilled", "ChilledGround")]
    [InlineData("Shocked", "ShockedGround")]
    public void Tamed_trails_and_death_grounds_are_friendly(string name, string ground)
    {
        if (!Ready) return;
        var (s, owner) = Reloaded(Affix($"Monster{name}GroundOnDeath1"), Affix($"Monster{name}GroundTrail1"));
        var m = (InstanceSessionPoe2.Minion)owner;
        s.GroundEffectsEnabled = true;
        m.TamedTrail = null;
        m.Walk.Place((200, 200), 2.1);
        SkillsEastWorldPoe2.Call(s, "TamedGrounds", m, false, 2.1);
        m.Walk.Place((210, 200), 2.2);
        SkillsEastWorldPoe2.Call(s, "TamedGrounds", m, false, 2.2);
        Assert.Empty(s.GroundEffectsNow);
        SkillsEastWorldPoe2.Call(s, "TamedGrounds", m, false, 2.7);
        Assert.Equal((200d, 200d), Assert.Single(s.GroundEffectsNow).Centre);
        m.Life = 0;
        SkillsEastWorldPoe2.Call(s, "Unsummon", 0, 3d);
        Assert.Equal(2, s.GroundEffectsNow.Count);
        Assert.All(s.GroundEffectsNow, g => { Assert.Equal(ground, g.Type); Assert.False(g.Hostile); });
        Assert.Equal(9d, Assert.Single(s.GroundEffectsNow, g => g.Centre.X == 210).Ends);
    }

    // ---- The Natural Order ----

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void The_Natural_Order_takes_a_unique_beast(int stat, bool caught)
    {
        if (!Ready) return;
        var s = Tamer(Wild(Beast.Id, MonsterRarity.Unique));
        s.BonusPlayerStats["tame_beast_can_target_unique_beasts"] = stat;
        SkillsWestWorldPoe2.Use(s, 1, 3, 8, target: 0);
        Kill(s, 3);
        SkillsWestWorldPoe2.Run(s, 3.05, 3.2);
        Assert.Equal(caught ? (byte?)MonsterRarity.Unique : null, s.SavedGems.Single(g => g.Slot == 0).Item?.Tamed?.Rarity);
    }

    // The caught gem in a slot, with another beast of this rarity in it.
    static SavedGem Holding(SavedGem gem, int slot, Poe2Monsters.Variety beast, MonsterRarity rarity) =>
        gem with { Slot = slot, Item = gem.Item! with { Tamed = new(beast.Beast, (byte)rarity, []) } };

    [Theory]
    [InlineData(MonsterRarity.Unique, MonsterRarity.Unique, 1)]
    [InlineData(MonsterRarity.Unique, MonsterRarity.Rare, 2)]
    [InlineData(MonsterRarity.Rare, MonsterRarity.Rare, 2)]
    public void Only_one_unique_beast_is_out(MonsterRarity first, MonsterRarity second, int beasts)
    {
        if (!Ready) return;
        var gem = Caught();
        var two = Varieties.Value.Values.Where(v => v.Beast != 0 && v.TamedAs is null && v.ExperienceMultiplier <= 100 && PresetWorldPoe2.Minion(v.Id, 60)?.Attack is not null)
            .OrderBy(v => v.Id, StringComparer.Ordinal).Take(2).ToList();
        var s = World([Holding(gem, 0, two[0], first), Holding(gem, 1, two[1], second)]);
        s.BonusPlayerStats["can_have_unlimited_companions"] = 1;
        SkillsWestWorldPoe2.Run(s, 1, 3);
        Assert.Equal(beasts, s.MinionIds.Count);
    }

    [Theory]
    [InlineData(MonsterRarity.Unique, 1.3)]
    [InlineData(MonsterRarity.Rare, 1)]
    public void A_unique_beast_moves_faster(MonsterRarity rarity, double more)
    {
        if (!Ready) return;
        double Speed(int stat)
        {
            var s = World([Holding(Caught(), 0, Beast, rarity)]);
            s.BonusPlayerStats["tame_beasts_unique_movement_velocity_+%"] = stat;
            SkillsWestWorldPoe2.Run(s, 1, 2);
            return (double)SkillsEastWorldPoe2.Call(s, "AllyMoveSpeed", Companion(s), 2.0)!;
        }
        Assert.Equal(more, Speed(30) / Speed(0), 6);
    }

    // The node gives 0 of these two; a value tells that they are read.
    [Fact]
    public void A_unique_beasts_damage_and_speed_stats_count()
    {
        if (!Ready) return;
        (double Damage, double Speed) Of(MonsterRarity rarity, int stat)
        {
            var s = World([Holding(Caught(), 0, Beast, rarity)]);
            s.BonusPlayerStats["tame_beasts_unique_damage_+%_final"] = s.BonusPlayerStats["tame_beasts_unique_skill_speed_+%"] = stat;
            SkillsWestWorldPoe2.Run(s, 1, 2);
            return ((double)SkillsEastWorldPoe2.Call(s, "CompanionDamageMore", Companion(s))!, (double)SkillsEastWorldPoe2.Call(s, "PresenceSpeed", Companion(s), 2.0)!);
        }
        var (none, unique, rare) = (Of(MonsterRarity.Unique, 0), Of(MonsterRarity.Unique, 20), Of(MonsterRarity.Rare, 20));
        Assert.Equal((1.2, 0.2), (Math.Round(unique.Damage / none.Damage, 6), Math.Round(unique.Speed - none.Speed, 6)));
        Assert.Equal((none.Damage, none.Speed), rare);
    }
}
