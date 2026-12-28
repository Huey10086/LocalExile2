using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Tame Beast from its real gem: which monsters it takes, the gem it becomes, what that saves, and the companion.</summary>
[Collection(SharedState.Name)]
public sealed class TameBeastPoe2Tests : IDisposable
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
