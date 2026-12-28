using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The skills that unique boots and Lightning Coil trigger (InstanceSessionPoe2.ItemTriggers.cs), at the first level an item gives and at level 20
/// (item level 90), with the item and without it.</summary>
[Collection(SharedState.Name)]
public class ItemTriggersPoe2Tests : SharedState
{
    // What an item grants or triggers and no client has seen is closed unless Game_POE2_UNTRIED names it; these tests open it.
    public ItemTriggersPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(",", InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;

    static Poe2Monster Still(int x, uint life = 10_000_000) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };

    // The unique with every line of its own at the highest roll.
    static SavedItem Whole(string unique, int itemLevel)
    {
        var own = ItemWorldPoe2.Uniques.ByName(unique)!;
        var type = ItemWorldPoe2.Types[own.Base];
        return ItemWorldPoe2.Item(type, own.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(x => x.Max)])), unique: true, word: own.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static InstanceSessionPoe2 Fight(SavedItem? boots, params Poe2Monster[] monsters)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var staff = ItemWorldPoe2.Item(ItemWorldPoe2.Types[East.Best(East.Gem("VaultingImpactPlayer").Weapons![0])]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };
        var s = ItemWorldPoe2.World(boots is null ? [staff] : [staff, boots], CharacterClass.Monk, monsters, gems: [new(East.Gem("VaultingImpactPlayer").Hash, 1, 0)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);      // nothing critical
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    [Fact]
    public void A_trigger_that_no_client_has_seen_stays_off_until_it_is_opened()
    {
        if (Off) return;
        int Pressure()
        {
            var s = Fight(Whole("Kaom's Roots", 90));
            Run(s, 0.11, 2);
            return s.CrushingPressure;
        }
        Assert.True(Pressure() > 0);
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
        Assert.Equal(0, Pressure());
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.01) s.Tick(t); }

    // The damage of one hit: the level's own, times its multiplier.
    static (double Low, double High) Damage(string effect, int level)
    {
        var set = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!.Sets![0];
        double share = 1 + set.Multiplier / 10000.0;
        return (set.Weapon!.Values.Sum(v => v.Min) * share, set.Weapon.Values.Sum(v => v.Max) * share);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Mountains_Wake_of_Kaoms_Roots_takes_the_pressure_of_standing(int itemLevel, int level)
    {
        if (Off) return;
        var none = Fight(null, Still(205));
        Run(none, 0.1, 5);
        Assert.Equal(0, none.CrushingPressure);

        var (low, high) = Damage("TriggeredMountainsWakePlayer", level);
        var s = Fight(Whole("Kaom's Roots", itemLevel), Still(205), Still(400));
        Run(s, 0.11, 2.12);
        Assert.InRange(s.CrushingPressure, 7, 8);        // one each 0.25 s
        Run(s, 2.12, 6);
        Assert.Equal(15, s.CrushingPressure);
        Assert.Equal(10_000_000, s.MonsterLife(0));
        s.Handle(Convert.FromHexString("00630080B400000000"), 6);
        double t = 6;
        while (s.CrushingPressure == 15 && t < 7) s.Tick(t += 0.01);
        Assert.InRange(t, 6.19, 6.25);                   // one each 0.2 s
        Assert.InRange(10_000_000 - s.MonsterLife(0), low - 1, high + 1);
        Run(s, t, 7.02);
        Assert.InRange(s.CrushingPressure, 10, 11);
        Run(s, 7.02, 9.5);
        Assert.Equal(0, s.CrushingPressure);
        int left = s.MonsterLife(0);
        Assert.Equal(10_000_000, s.MonsterLife(1));      // the player has not come so far
        Run(s, 9.5, 10);
        Assert.Equal(left, s.MonsterLife(0));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Thunderous_Impact_of_Thunderstep_comes_where_a_leap_lands(int itemLevel, int level)
    {
        if (Off) return;
        var (low, high) = Damage("TriggeredThunderousImpactPlayer", level);
        // One slam at the player: what it takes from the nearest, how many times, and the farthest it reaches.
        (int Lost, int Reach) Landed(bool worn, bool sprinted)
        {
            var s = Fight(worn ? Whole("Thunderstep", itemLevel) : null, [.. Enumerable.Range(0, 30).Select(k => Still(205 + k))]);
            Run(s, 0.11, 1);
            if (sprinted) WornStats.Set(s, "_sprintedAt", 0.5);
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "ThunderousLanding", 1.0)!) { }
            Run(s, 1.01, 4);
            return (10_000_000 - s.MonsterLife(0), Enumerable.Range(0, 30).Where(k => s.MonsterLife(k) < 10_000_000).Select(k => 205 + k).DefaultIfEmpty(0).Max());
        }
        Assert.Equal((0, 0), Landed(false, true));
        var plain = Landed(true, false);
        Assert.InRange(plain.Lost, low - 1, high + 1);
        var after = Landed(true, true);
        var at = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "TriggeredThunderousImpactPlayer").At(level)!.Combat!.Sets![0].Stats;
        int more = at["slam_aftershocks_+_if_sprinted_recently"];
        Assert.InRange(after.Lost, (1 + more) * (low - 1), (1 + more) * (high + 1));
        double wider = InstanceSessionPoe2.AreaCells(22) * (Math.Sqrt(1 + at["skill_area_of_effect_+%_final_if_sprinted_recently"] / 100.0) - 1);
        Assert.InRange(after.Reach - plain.Reach, wider - 1.5, wider + 1.5);
    }

    [Fact]
    public void Vaulting_Impact_lands_with_Thunderous_Impact()
    {
        if (Off) return;
        // Far to the side of where the staff strikes, within the 22 units of the landing: only Thunderous Impact takes from it.
        int Taken(bool worn)
        {
            var s = Fight(worn ? Whole("Thunderstep", 90) : null, Still(215));
            Run(s, 0.11, 1);
            East.Use(s, 1, 1.05, x: 15);
            Run(s, 1.1, 4);
            return 10_000_000 - s.MonsterLife(0);
        }
        var (low, high) = Damage("TriggeredThunderousImpactPlayer", 20);
        int alone = Taken(false);
        Assert.InRange(Taken(true) - alone, low - 1, high + 1);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Valakos_Charge_of_Lightning_Coil_answers_so_much_lightning_damage(int itemLevel, int level)
    {
        if (Off) return;
        const int Full = 10_000_000;
        var sets = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "ValakosChargePlayer").At(level)!.Combat!.Sets!;
        int threshold = sets[0].Stats["cast_on_damage_taken_threshold"], struck = 1 + sets[1].Stats["number_of_chains"];
        var (low, high) = sets[1].Damage["lightning"];
        InstanceSessionPoe2 Coil(bool worn, params int[] cells)
        {
            var s = Fight(worn ? Whole("Lightning Coil", itemLevel) : null, [.. cells.Select(x => Still(x))]);
            s.StunBar = true;
            Run(s, 0.11, 1);
            return s;
        }
        int[] Lost(InstanceSessionPoe2 s, int count) => [.. Enumerable.Range(0, count).Select(i => Full - s.MonsterLife(i))];
        int[] row = [.. Enumerable.Range(1, 9).Select(k => 200 + 10 * k)];

        var none = Coil(false, row);
        none.OnPlayerDamageTaken(DamageType.Lightning, 10 * threshold, 1);
        Run(none, 1, 2);
        Assert.All(Lost(none, row.Length), lost => Assert.Equal(0, lost));

        var s = Coil(true, row);
        s.OnPlayerDamageTaken(DamageType.Fire, 10 * threshold, 1);      // lightning alone counts
        s.OnPlayerDamageTaken(DamageType.Lightning, threshold - 1, 1);
        Run(s, 1, 2);
        Assert.Equal(threshold - 1, s.ValakosCharge);
        Assert.All(Lost(s, row.Length), lost => Assert.Equal(0, lost));
        s.OnPlayerDamageTaken(DamageType.Lightning, 1, 2);
        s.Tick(2.01);
        Assert.Equal(0, s.ValakosCharge);
        var once = Lost(s, row.Length);
        Assert.All(once.Take(struck), lost => Assert.InRange(lost, low, high));
        Assert.All(once.Skip(struck), lost => Assert.Equal(0, lost));
        var ailments = WornStats.Call(s, "SpellAilmentOf", 0)!;
        Assert.True((double)ailments.GetType().GetField("ShockUntil")!.GetValue(ailments)! <= 2);   // never_shock
        Assert.True(s.MonsterBars(0).Electrocute > 0 || s.MonsterElectrocuted(0, 2.02));

        // Full again at once: it waits for the second of the cooldown.
        s.OnPlayerDamageTaken(DamageType.Lightning, threshold, 2.1);
        Run(s, 2.1, 2.95);
        Assert.Equal(once, Lost(s, row.Length));
        Run(s, 2.95, 3.1);
        Assert.InRange(s.MonsterLife(0), Full - 2 * high, Full - 2 * low);

        // It chains over 40 units, 36.8 cells: farther than a chain without a distance of its own.
        var wide = Coil(true, 210, 244, 300);
        wide.OnPlayerDamageTaken(DamageType.Lightning, threshold, 1);
        Run(wide, 1, 1.1);
        Assert.Equal((true, true, false), (wide.MonsterLife(0) < Full, wide.MonsterLife(1) < Full, wide.MonsterLife(2) < Full));
    }

    // Corpsewade: "Trigger Decompose every 1.2 metres travelled": 12 units, 11.04 cells. The cloud of a corpse of 100,000 life poisons as a
    // hit of 10,000 chaos: a fifth of it a second. Its radius of 16 units (14.7 cells) grows by a fifth a second to 80 %.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Decompose_of_Corpsewade_turns_a_corpse_into_gas_after_twelve_units(int itemLevel, int level)
    {
        if (Off) return;
        const int Full = 10_000_000;
        // The corpse 20 cells ahead; one enemy 8 cells from it, one 24, one far away.
        InstanceSessionPoe2 Walks(bool worn, bool dead)
        {
            var s = Fight(worn ? Whole("Corpsewade", itemLevel) : null, Still(220, 100_000), Still(228), Still(244), Still(330));
            if (dead) WornStats.SetMonsterLife(s, 0, 0);
            Run(s, 0.11, 1);
            Assert.Empty(s.CorpseClouds(1));                         // not by standing
            s.Handle(Convert.FromHexString("00630080B400000000"), 1);
            return s;
        }
        static int Corpses(InstanceSessionPoe2 s, double t) => ((System.Collections.ICollection)WornStats.Call(s, "AllCorpses", t)!).Count;

        var none = Walks(false, true);
        Run(none, 1, 2);
        Assert.Equal((0, 1), (none.CorpseClouds(2).Count, Corpses(none, 2)));
        var alive = Walks(true, false);
        Run(alive, 1, 2);
        Assert.Empty(alive.CorpseClouds(2));

        var s = Walks(true, true);
        double t = 1;
        while (Corpses(s, t) == 1 && t < 3) s.Tick(t += 0.01);
        Assert.InRange(s.PlayerCellAt(t).X - 200, 10, 13);
        s.Handle(Convert.FromHexString("0063000000000000"), t);      // it stands still from here
        double used = t;
        while (s.CorpseClouds(t).Count == 0 && t < used + 1) s.Tick(t += 0.01);
        Assert.InRange(t - used, 0.39, 0.42);                        // explosion_delay_ms
        var (cell, radius) = Assert.Single(s.CorpseClouds(t));
        Assert.Equal((220, 200), cell);
        Assert.Equal(InstanceSessionPoe2.AreaCells(16), radius, 1);
        double from = t;
        Run(s, from, from + 0.3);
        int first = s.MonsterLife(1);
        Run(s, from + 0.3, from + 2.3);
        Assert.InRange(first - s.MonsterLife(1), 3800, 4200);
        Assert.Equal((Full, Full), (s.MonsterLife(2), s.MonsterLife(3)));
        Assert.Equal(InstanceSessionPoe2.AreaCells(16) * 1.46, s.CorpseClouds(from + 2.3)[0].Radius, 1);
        Run(s, from + 2.3, from + 3.9);
        Assert.True(s.MonsterLife(2) < Full);                        // it has grown to this one
        Run(s, from + 3.9, from + 4.1);
        Assert.Empty(s.CorpseClouds(from + 4.1));
        Assert.Equal(Full, s.MonsterLife(3));

        // A Detonator sets it off: one hit of the level's fire damage over the whole cloud.
        var (low, high) = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "CorpsewadeCorpseCloudPlayer").At(level)!.Combat!.Sets![1].Damage["fire"];
        var lit = Walks(true, true);
        t = 1;
        while (lit.CorpseClouds(t).Count == 0 && t < 3) lit.Tick(t += 0.01);
        int before = lit.MonsterLife(1);
        _ = WornStats.Call(lit, "DetonateAround", (228, 200), 1.0, t);
        Assert.InRange(before - lit.MonsterLife(1), low, high);
        Assert.Equal((Full, Full), (lit.MonsterLife(2), lit.MonsterLife(3)));
        Assert.Empty(lit.CorpseClouds(t));
    }
}
