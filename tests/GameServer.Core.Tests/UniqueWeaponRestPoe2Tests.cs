using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Unique weapons' lines about Corrupted Blood, desecrated modifiers and the monsters' own modifiers.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponRestPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static double Inflict(InstanceSessionPoe2 s, double amount) => (double)WornStats.Call(s, "InflictCorruptedBlood", 0, amount)!;
    static int Hurt(InstanceSessionPoe2 s, int damage, double at, bool hit = true)
    {
        int before = s.MonsterLife(0);
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", 0, damage, at, 0, true, hit, false, false)!) { }
        return before - s.MonsterLife(0);
    }

    // ---- Corrupted Blood ----

    [Theory]
    [InlineData(200)]
    [InlineData(150)]
    public void A_block_inflicts_corrupted_blood_by_the_players_life(int percent)
    {
        if (Off) return;
        double Of(int value)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(("apply_%_of_maximum_life_as_corrupted_blood_on_block", value), ("base_maximum_life", 1000)));
            WornStats.Call(s, "Blocked", 0, 100, t);
            int life = (int)East.Field(s, "_maximumLife")!;
            Assert.True(life > 1000);
            return s.MonsterCorruptedBlood(0) / life;
        }
        Assert.Equal(0, Of(0));
        Assert.Equal(percent / 100.0, Of(percent), 0.001);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void Parried_deals_a_share_of_the_corrupted_blood(int percent)
    {
        if (Off) return;
        (int Lost, double Left) Of(int value, double blood)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(("on_parry_hit_target_for_%_corrupted_blood_as_phys_damage", value)));
            if (blood > 0) Assert.Equal(blood, Inflict(s, blood));
            int before = s.MonsterLife(0);
            East.Parry(s, 0, t);
            return (before - s.MonsterLife(0), s.MonsterCorruptedBlood(0));
        }
        Assert.Equal((0, 10_000), Of(0, 10_000));
        Assert.Equal(0, Of(percent, 0).Lost);
        // The hit, and as much again for the blood it removes.
        Assert.Equal((2 * 100 * percent, 10_000 - 100 * percent), Of(percent, 10_000));
    }

    [Fact]
    public void Blood_that_hits_removed_recently_regenerates_life()
    {
        if (Off) return;
        const string Stat = "life_regeneration_per_minute_per_10_corrupted_blood_removed_by_hits_recently", Regenerates = "base_life_regeneration_rate_per_minute";
        int Of(int value, bool hit = true, double later = 0.1)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats((Stat, value)));
            int before = s.CombatStats(t).GetValueOrDefault(Regenerates);
            Inflict(s, 1000);
            Hurt(s, 505, t, hit);
            Assert.Equal(495, s.MonsterCorruptedBlood(0));
            return s.CombatStats(t + later).GetValueOrDefault(Regenerates) - before;
        }
        Assert.Equal(0, Of(0));
        Assert.Equal(50 * 20, Of(20));
        Assert.Equal(50 * 30, Of(30));
        Assert.Equal(0, Of(20, hit: false));
        Assert.Equal((50 * 20, 0), (Of(20, later: 3.9), Of(20, later: 4.1)));
    }

    // ---- Monsters recovering life ----

    [Fact]
    public void A_monster_regenerates_until_an_impale_was_extracted_from_it()
    {
        if (Off) return;
        var regrowth = Poe2MonsterRarity.Load(ItemWorldPoe2.Table("monster-mods.json")).Affixes.First(a => a.Id == "MonsterLifeRegenerationRatePercentage1");
        double Regained(bool mod, int value = 0, int impales = 0, double seconds = 10)
        {
            var dummy = ItemWorldPoe2.Dummies(null, (205, 200))[0];
            var stats = mod ? regrowth.Stats.ToDictionary(s => s.Stat, s => s.Min) : [];
            var s = ItemWorldPoe2.World([], monsters: [dummy with { Object = dummy.Object with { Life = 10_000 }, Rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Magic, [], [], stats) }]);
            s.BonusPlayerStats["enemies_from_which_you_have_extracted_an_impale_cannot_recover_life"] = value;
            s.Tick(1);
            var on = (Dictionary<int, List<(double Stored, double Until, GameServer.Core.World.DamageType Type)>>)East.Field(s, "_impales")!;
            on[0] = [.. Enumerable.Range(0, impales).Select(_ => (10.0, 60.0, GameServer.Core.World.DamageType.Physical))];
            WornStats.Call(s, "ExtractImpale", 0, Poe2StartingSkills.WeaponAttackId, 1.0, new List<byte[]>(), 0);
            s.SetMonsterLife(0, 5000);
            for (double t = 1; t < 1 + seconds; t += 0.05) s.Tick(t);
            return s.MonsterLife(0) - 5000;
        }
        Assert.Equal(0, Regained(false));
        Assert.Equal(200 * 10, Regained(true), 101.0);      // 2 % of 10,000 a second, looked at twice a second
        Assert.Equal(5000, Regained(true, seconds: 30));    // and no more than it had
        Assert.Equal(0, Regained(true, value: 1, impales: 1));
        Assert.Equal(200 * 10, Regained(true, value: 1), 101.0);
        Assert.Equal(200 * 10, Regained(true, impales: 1), 101.0);
    }

    // ---- The Unborn Lich ----

    static Poe2Items.ItemType TypeOf(Item item) => ItemWorldPoe2.Types.Values.First(t => t.Hash == item.TypeHash);

    [Fact]
    public void The_unborn_lich_comes_with_four_desecrated_modifiers_and_keeps_them()
    {
        if (Off) return;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        var seen = new HashSet<string>();
        int suffixes = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var item = ItemWorldPoe2.Uniques.Create("The Unborn Lich", ItemWorldPoe2.Types, new Random(seed), 65)!;
            var rolled = item.Mods.Where(m => m.Desecrated).ToList();
            var rows = rolled.Select(m => ItemWorldPoe2.Mods.ByHash(m.Hash)!).ToList();
            // A skill, a special prefix, a suffix of the liches', and either of theirs.
            Assert.Equal(["prefix", "prefix", "suffix"], rows.Take(3).Select(r => r.Kind));
            suffixes += rows[3].Kind == "suffix" ? 1 : 0;
            Assert.Equal([true, true, false, false], rows.Select(r => r.Id.StartsWith("UniqueKulemak", StringComparison.Ordinal)));
            Assert.Equal([true, false, false, false], rows.Select(r => ItemWorldPoe2.ModSkills.Of(r.Hash) is not null));
            Assert.All(rows.Skip(1), r => Assert.NotEmpty(r.Stats));
            var families = rows.SelectMany(r => r.Families).ToList();
            Assert.Equal(families.Count, families.Distinct().Count());
            seen.UnionWith(rows.Select(r => r.Id));
            var back = ItemWorldPoe2.Uniques.Restore(Poe2Items.Create(TypeOf(item), 1, new Random(1)), item.NameWords[0], item.Mods, true)!;
            Assert.Equal(item.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => (m.Hash, m.Flags, string.Join(",", m.Values))),
                back.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => (m.Hash, m.Flags, string.Join(",", m.Values))));
        }
        Assert.InRange(suffixes, 1, 199);
        Assert.Equal(4 + 6 + 14, seen.Count);
        // Another unique has none, and does not take one from a save.
        var other = ItemWorldPoe2.Uniques.Create("Lifesprig", ItemWorldPoe2.Types, new Random(1), 65)!;
        Assert.DoesNotContain(other.Mods, m => m.Desecrated);
        var chaos = ItemWorldPoe2.Mods.ById("UniqueKulemakChaosDamageAndExplosion_1")!;
        Assert.False(ItemWorldPoe2.Uniques.Owns(other.NameWords[0], new ItemMod(ModSection.Explicit, chaos.Hash, [100, 5])));
    }

    [Theory]
    [InlineData(60, 160, 8)]
    [InlineData(80, 180, 9)]
    public void Desecrated_modifiers_are_that_much_stronger(int effect, int chaos, int explode)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var lich = ItemWorldPoe2.Uniques.ByName("The Unborn Lich")!;
        var type = ItemWorldPoe2.Types[lich.Base];
        (int Chaos, int Explode) Of(int value)
        {
            var item = ItemWorldPoe2.Item(type, [ItemWorldPoe2.With(("unveiled_mod_effect_+%", value)),
                ItemWorldPoe2.Mod("UniqueKulemakChaosDamageAndExplosion_1", 100, 5)], unique: true, word: lich.Word) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
            var s = ItemWorldPoe2.World([item], @class: CharacterClass.Sorceress);
            Assert.Single(s.Worn[Poe2Equipment.Weapon1Row]);
            var stats = s.CombatStats(1);
            return (stats.GetValueOrDefault("chaos_damage_+%"), stats.GetValueOrDefault("explode_enemies_for_25%_life_as_chaos_on_kill_chance_%"));
        }
        var plain = Of(0);
        Assert.Equal((100, 5), (plain.Chaos, plain.Explode));
        var with = Of(effect);
        Assert.Equal((chaos, explode), (with.Chaos, with.Explode));
    }

    // ---- The Flesh Poppet ----

    [Fact]
    public void Turning_into_an_animal_copies_a_modifier_from_each_enemy_near()
    {
        if (Off) return;
        const int Human = -1, Bear = 0, Wolf = 1;
        const string Stat = "gain_a_modifier_from_enemies_in_presence_when_shapeshifting_ms";
        var table = Poe2MonsterRarity.Load(ItemWorldPoe2.Table("monster-mods.json"));
        Poe2MonsterRarity.Mod Affix(string id) => table.Affixes.First(a => a.Id == id);
        var dummies = ItemWorldPoe2.Dummies(null, (205, 200), (207, 200), (210, 200), (390, 200));
        Poe2Monster With(int i, params string[] ids) => dummies[i] with
        {
            Rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = [.. ids.Select(Affix)] },
        };
        (InstanceSessionPoe2 S, Action<int, double> Turn) Enter(int ms)
        {
            // The third only calls a daemon, the fourth is far away.
            var s = ItemWorldPoe2.World([], monsters: [With(0, "MonsterCriticalStrikeChance1"), With(1, "MonsterFlameBeacons1", "MonsterChaosResistance1"),
                With(2, "MonsterFlameBeacons1"), With(3, "MonsterIncreasedAccuracy1")],
                gems: [.. new[] { "BearMaulPlayer", "WolfPouncePlayer" }.Select((g, i) => new SavedGem(Bench.GemOf(g).Hash, 1, (byte)i))]);
            s.BonusPlayerStats[Stat] = ms;
            return (s, (gem, now) =>
            {
                var before = s.Form;
                WornStats.Call(s, "NoteForm", gem < 0 ? Poe2StartingSkills.PunchId : InstanceGemsPoe2.GemSkillId(gem), now);
                Assert.NotEqual(before, s.Form);
            });
        }
        (int Critical, int Chaos, int Accuracy) Read(InstanceSessionPoe2 s, double now)
        {
            s.Tick(now);
            var stats = s.CombatStats(now);
            return (stats.GetValueOrDefault("critical_strike_chance_+%"), stats.GetValueOrDefault("base_chaos_damage_resistance_%"), stats.GetValueOrDefault("accuracy_rating_+%"));
        }
        var (none, turnNone) = Enter(0);
        var plain = Read(none, 1);
        turnNone(Bear, 1);
        Assert.Empty(none.CopiedModifiers);

        var (s, turn) = Enter(30_000);
        turn(Bear, 1);
        Assert.Equal(["MonsterCriticalStrikeChance1", "MonsterChaosResistance1"], s.CopiedModifiers);
        Assert.Equal((plain.Critical + 300, plain.Chaos + 50, plain.Accuracy), Read(s, 1.1));
        turn(Human, 5);
        Assert.Equal(2, s.CopiedModifiers.Count);
        Read(s, 30.9);
        Assert.Equal(2, s.CopiedModifiers.Count);
        Assert.Equal(plain, Read(s, 31.1));
        Assert.Empty(s.CopiedModifiers);
        // The next change takes them again instead of adding to them.
        turn(Wolf, 40);
        turn(Bear, 41);
        Assert.Equal(2, s.CopiedModifiers.Count);
    }
}
