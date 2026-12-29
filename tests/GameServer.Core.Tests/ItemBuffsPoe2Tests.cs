using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The persistent buffs that unique armour grants (InstanceSessionPoe2.ItemBuffs.cs, ModSkills.cs), on while the item is worn: at
/// the first level an item gives and at level 20 (item level 90), with the item and without it.</summary>
[Collection(SharedState.Name)]
public class ItemBuffsPoe2Tests : SharedState
{
    // What an item grants or triggers and no client has seen is closed unless Game_POE2_UNTRIED names it; these tests open it.
    public ItemBuffsPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(",", InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;

    static Poe2Monster Still(int x, uint life, int y = 200) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };
    static readonly Poe2Monster Next = Still(196, 1_000_000), Distant = Still(260, 1_000_000);

    static SavedItem Granting(string unique, string effect, int itemLevel, bool grants = true)
    {
        var own = ItemWorldPoe2.Uniques.ByName(unique)!;
        var type = ItemWorldPoe2.Types[own.Base];
        var grant = own.Mods.Single(m => ItemWorldPoe2.ModSkills.Of(m.Hash)?.Effect == effect);
        return ItemWorldPoe2.Item(type, grants ? [new SavedMod(grant.Hash, [.. grant.Stats.Select(x => x.Max)])] : [], unique: true, word: own.Word)
            with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static string Mace => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static SavedItem Held => ItemWorldPoe2.Item(ItemWorldPoe2.Types[Mace]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) };

    // A mace, Armour Breaker in slot 0, and the item (none: null).
    static InstanceSessionPoe2 Fight(SavedItem? item, params Poe2Monster[] monsters)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var s = ItemWorldPoe2.World(item is null ? [Held] : [Held, item], monsters: monsters,
            gems: [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Armour Breaker" && g.Kind == Poe2Gems.SkillKind).Hash, 20, 0)]);
        s.BonusSpirit = 1000;
        s.GroundEffectsEnabled = s.StunBar = true;
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static void Strike(InstanceSessionPoe2 s, double at, double until, int i = 0, int y = 200)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(i), 205, y), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, until);
    }

    static int Value(string effect, int level, int set, string stat)
    {
        var at = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!;
        return at.Sets!.Single(s => s.Set == set).Stats.GetValueOrDefault(stat);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Herald_of_Ash_of_the_Coming_Calamity_ignites_by_the_overkill(int itemLevel, int level)
    {
        if (Off) return;
        double Rate(bool worn, out int overkill)
        {
            var s = Fight(worn ? Granting("The Coming Calamity", "UniqueHeraldOfAshPlayer", itemLevel) : null, Still(205, 1), Next, Distant);
            Strike(s, 1, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            overkill = s.LastOverkill;
            Assert.Equal(0, s.MonsterSpellDot(2));
            return s.MonsterSpellDot(1);
        }
        Assert.Equal(0, Rate(false, out _));
        double rate = Rate(true, out int over);
        int share = Value("UniqueHeraldOfAshPlayer", level, 1, "herald_of_ash_%_overkill_damage_as_fire_attack_damage");
        Assert.True(share > 0);
        // An ignite deals 20 % of the damage a second.
        Assert.InRange(rate, Math.Round(over * share / 100.0) * 0.2 - 1, Math.Round(over * share / 100.0) * 0.2 + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Herald_of_Ice_of_the_Coming_Calamity_explodes_a_shattered_enemy(int itemLevel)
    {
        if (Off) return;
        int Hurt(bool worn, bool frozen)
        {
            var s = Fight(worn ? Granting("The Coming Calamity", "UniqueHeraldOfIcePlayer", itemLevel) : null, Still(205, 1), Next, Distant);
            if (frozen) s.FreezeMonster(0, 10);
            Strike(s, 1, 2.5);
            Assert.Equal(1_000_000, s.MonsterLife(2));
            return 1_000_000 - s.MonsterLife(1);
        }
        Assert.Equal((0, 0), (Hurt(true, frozen: false), Hurt(false, frozen: true)));
        var weapon = Fight(null, Next);
        var (low, high) = weapon.MainHandRange();
        double share = 1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "UniqueHeraldOfIcePlayer").At(itemLevel == 1 ? 1 : 20)!.Combat!.Hits[0].Multiplier / 10_000.0;
        Assert.InRange(Hurt(true, frozen: true), low * share - 1, high * share * (1 + weapon.PlayerAttackCriticalBonus(1) / 100.0) + 1);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Herald_of_Thunder_of_the_Coming_Calamity_releases_bolts_after_a_shocked_kill(int itemLevel, int level)
    {
        if (Off) return;
        int Hurt(bool worn, bool shocked)
        {
            var s = Fight(worn ? Granting("The Coming Calamity", "UniqueHeraldOfThunderPlayer", itemLevel) : null, Still(205, 1), Still(205, 1_000_000, 202), Still(196, 1_000_000, 202));
            if (shocked) s.ShockMonster(0, 10);
            Strike(s, 1, 2.5);
            for (int k = 0; k < 5; k++) Strike(s, 3 + 2 * k, 5 + 2 * k, 1, 202);
            return 1_000_000 - s.MonsterLife(2);
        }
        Assert.Equal((0, 0), (Hurt(true, shocked: false), Hurt(false, shocked: true)));
        var (low, high) = Fight(null, Next).MainHandRange();
        int bolts = Value("UniqueHeraldOfThunderPlayer", level, 0, "herald_of_thunder_storm_max_hits");
        double share = 1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "UniqueHeraldOfThunderPlayer").At(level)!.Combat!.Hits[0].Multiplier / 10_000.0;
        Assert.InRange(Hurt(true, shocked: true), bolts * low * share - bolts, bolts * high * share * 2 + bolts);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Herald_of_the_Royal_Queen_explodes_what_lost_blood(int itemLevel, int level)
    {
        if (Off) return;
        int Hurt(bool worn, bool bleeding)
        {
            var s = Fight(worn ? Granting("Atziri's Acuity", "UniqueAtziriHeraldPlayer", itemLevel) : null, Still(205, 100_000), Next, Distant);
            if (bleeding) s.BleedMonster(0, 10_000, 4, 1);
            Run(s, 1, 6);
            s.LeaveMonsterLife(0, 1);
            Strike(s, 6, 8);
            Assert.Equal((0, 1_000_000), (s.MonsterLife(0), s.MonsterLife(2)));
            return 1_000_000 - s.MonsterLife(1);
        }
        Assert.Equal((0, 0), (Hurt(true, bleeding: false), Hurt(false, bleeding: true)));
        int share = Value("UniqueAtziriHeraldPlayer", level, 1, "skill_herald_bleeding_enemies_explode_for_%_blood_loss_as_unscalable_physical_damage");
        Assert.True(share > 0);
        Assert.InRange(Hurt(true, bleeding: true), 400 * share - 5 * share, 400 * share + 5 * share);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Withering_Presence_of_Cospris_Will_withers_at_its_own_pace(int itemLevel, int level)
    {
        if (Off) return;
        double every = Value("UniqueWitheringPresencePlayer", level, 0, "skill_withering_presence_frequency_ms") / 1000.0;
        var s = Fight(Granting("Cospri's Will", "UniqueWitheringPresencePlayer", itemLevel), Still(205, 1_000_000), Still(300, 1_000_000));
        // The first after one interval; each lasts six seconds.
        Run(s, 1, 12);
        int held = (int)(6 / every);
        Assert.InRange(s.MonsterWithered(0, 12), held, held + 1);
        Assert.Equal(0, s.MonsterWithered(1, 12));
        var without = Fight(null, Still(205, 1_000_000));
        Run(without, 1, 12);
        Assert.Equal(0, without.MonsterWithered(0, 12));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Impurity_of_Duskblight_gives_its_chaos_resistance(int itemLevel, int level)
    {
        if (Off) return;
        int Resistance(bool worn) => Fight(worn ? Granting("Duskblight", "ImpurityPlayer", itemLevel) : null).CombatStats(1).GetValueOrDefault("base_chaos_damage_resistance_%");
        Assert.Equal(Value("ImpurityPlayer", level, 0, "base_skill_buff_chaos_damage_resistance_%_to_apply"), Resistance(true) - Resistance(false));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Sirens_Scales_drain_mana_and_take_from_physical_and_cold_hits(int itemLevel, int level)
    {
        if (Off) return;
        int less = -Value("SirensScalesPlayer", level, 0, "skill_physical_damage_taken_+");
        Assert.True(less > 0);
        var item = Granting("Nightscale", "SirensScalesPlayer", itemLevel);
        int Taken(Poe2DamageType type, bool worn)
        {
            (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
            return UniqueArmourHitsPoe2Tests.Struck(UniqueArmourHitsPoe2Tests.Arena(type, item: Granting("Nightscale", "SirensScalesPlayer", itemLevel, grants: worn))).Life;
        }
        Assert.Equal((less, less, 0), (Taken(Poe2DamageType.Physical, false) - Taken(Poe2DamageType.Physical, true),
            Taken(Poe2DamageType.Cold, false) - Taken(Poe2DamageType.Cold, true), Taken(Poe2DamageType.Fire, false) - Taken(Poe2DamageType.Fire, true)));
        // The mana a second later, without the regeneration there would be below the maximum.
        double Lost(bool worn)
        {
            var s = Fight(worn ? item : null);
            s.BonusPlayerStats["no_inherent_mana_regeneration"] = 1;
            WornStats.Call(s, "ForgetCombatStats");
            int from = s.PlayerMana;
            Run(s, 1, 11);
            return from - s.PlayerMana;
        }
        Assert.Equal(0, Lost(false));
        Assert.Equal(Value("SirensScalesPlayer", level, 0, "skill_mana_degeneration_per_minute") / 6.0, Lost(true), 2.0);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Bastion_of_Light_charges_while_standing_still(int itemLevel, int level)
    {
        if (Off) return;
        const string Speed = "base_movement_velocity_+%", Life = "base_life_regeneration_rate_per_minute", Immune = "base_immune_to_elemental_ailments";
        var s = Fight(Granting("Obern's Bastion", "BastionOfLightPlayer", itemLevel));
        var plain = Fight(null).CombatStats(1);
        int Of(double t, string stat) => s.CombatStats(t).GetValueOrDefault(stat) - plain.GetValueOrDefault(stat);
        // Half of it a second, from when the character stands: before two seconds nothing.
        Run(s, 1, 1.8);
        Assert.Equal((0, 0), (Of(1.8, Speed), Of(1.8, Life)));
        Run(s, 1.8, 3);
        Assert.Equal((Value("BastionOfLightPlayer", level, 0, "base_skill_buff_movement_speed_+%_to_apply"), Value("BastionOfLightPlayer", level, 0, "base_skill_buff_life_regeneration_rate_per_minute_to_apply"), 1, 1),
            (Of(3, Speed), Of(3, Life), Of(3, Immune), Of(3, "cannot_be_light_stunned")));
        Assert.True((bool)WornStats.Call(s, "OnConsecratedGround", (200, 200), 3.0)!);
        Assert.False((bool)WornStats.Call(s, "OnConsecratedGround", (240, 200), 3.0)!);
        // Off with the item: nothing new, and what there is ends after its eight seconds.
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BootsRow, 3);
        Run(s, 3, 12);
        Assert.Equal((0, 0, 0), (Of(12, Speed), Of(12, Life), Of(12, Immune)));
    }

    static int Second(string effect, int level, string stat) => SkillCooldownPoe2.SkillStats(PresetWorldPoe2.Gems.Triggered(effect)!, level).GetValueOrDefault(stat);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Serpent_Bearer_of_Quatls_Molt_releases_the_venom_of_a_sprint(int itemLevel, int level)
    {
        if (Off) return;
        int perMinute = Value("SerpentBearerPlayer", level, 0, "serpent_bearer_gains_venom_per_minute"), most = Value("SerpentBearerPlayer", level, 0, "serpent_bearer_maximum_stored_poison_damage");
        (int Stored, int Dealt, bool Poisoned) Sprint(bool worn, double seconds)
        {
            var s = Fight(worn ? Granting("Quatl's Molt", "SerpentBearerPlayer", itemLevel) : null, Next, Distant);
            Assert.Equal(0, s.VenomStored);              // none while standing
            WornStats.Set(s, "_sprinting", true);
            Run(s, 1, 1 + seconds);
            int stored = s.VenomStored;
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "EndSprint", 1 + seconds)!) { }
            Assert.Equal((0, 1_000_000), (s.VenomStored, s.MonsterLife(1)));
            return (stored, 1_000_000 - s.MonsterLife(0), s.BuffsOn(s.MonsterId(0)).Contains("poison"));
        }
        Assert.Equal((0, 0, false), Sprint(false, 1));
        var one = Sprint(true, 1);
        Assert.InRange(one.Stored, Math.Floor(perMinute / 60.0 * 0.93), perMinute / 60.0 * 1.04);
        Assert.InRange(one.Dealt, one.Stored - 1, one.Stored + 1);
        Assert.True(one.Poisoned);
        var full = Sprint(true, 8);
        Assert.Equal(most, full.Stored);
        Assert.InRange(full.Dealt, most - 1, most + 1);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Stone_Ward_of_the_Titanrot_Cataphract_turns_prevented_damage_into_guard(int itemLevel, int level)
    {
        if (Off) return;
        int most = Value("StoneWardPlayer", level, 0, "stone_ward_maximum_stored_mitigated_physical_damage");
        double seconds = Second("StoneWardActivePlayer", level, "stone_ward_guard_duration_ms") / 1000.0;
        uint use = InstanceSessionPoe2.ModSkillId(Poe2Equipment.BodyArmourRow) | 1u << 12;
        var s = Fight(Granting("Titanrot Cataphract", "StoneWardPlayer", itemLevel));
        void Store(int prevented, double at) => WornStats.Call(s, "StoreInStoneWard", prevented, at);
        void Use(double at) { s.Handle(PresetWorldPoe2.UseAt(use, 0, 0), at); Run(s, at, at + 1); }
        Use(1);
        Assert.Equal(0, s.PlayerGuard(2));               // nothing stored
        Store(100, 2);
        Assert.Equal(30, s.StoneWardStored);             // 30 %
        Store(100_000, 2);
        Assert.Equal(most, s.StoneWardStored);
        Use(2);
        Assert.Equal((0, most), (s.StoneWardStored, s.PlayerGuard(3)));
        Store(100, 3);
        Assert.Equal(0, s.StoneWardStored);              // none while the guard is there
        Run(s, 3, 3 + seconds);
        Assert.Equal(0, s.PlayerGuard(3 + seconds));
        Store(100, 3 + seconds);
        Assert.Equal(30, s.StoneWardStored);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BodyArmourRow, 10);
        Run(s, 10, 10.2);
        Assert.Equal(0, s.StoneWardStored);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == use);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Arctic_Tomb_of_Icetomb_builds_up_armour_and_breaks_in_a_burst_of_cold(int itemLevel, int level)
    {
        if (Off) return;
        double every = Value("ArcticTombPlayer", level, 0, "arctic_tomb_stages_gained_every_x_ms") / 1000.0;
        InstanceSessionPoe2 With(bool grants)
        {
            var s = Fight(Granting("Icetomb", "ArcticTombPlayer", itemLevel, grants), Next, Distant);
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1000;
            WornStats.Call(s, "ForgetCombatStats");
            return s;
        }
        var bare = With(false);
        double plain = bare.PlayerArmour(1);
        Run(bare, 1, 20);
        var s = With(true);
        double third = 0.1 + 3 * every + 0.1;            // on since 0.1
        Assert.True(third > 1 && s.ArcticTombStages == (int)(0.9 / every), $"{every} {s.ArcticTombStages}");
        Run(s, 1, third);
        Assert.Equal(3, s.ArcticTombStages);
        Assert.Equal(plain * 1.3, s.PlayerArmour(third), 1.0);
        Run(s, third, 20);
        Assert.Equal(10, s.ArcticTombStages);            // the most
        Assert.Equal(plain * 2, s.PlayerArmour(20), 1.0);
        int low = Second("TriggeredArcticTombPlayer", level, "arctic_tomb_minimum_added_cold_damage_per_stage"), high = Second("TriggeredArcticTombPlayer", level, "arctic_tomb_maximum_added_cold_damage_per_stage");
        s.WasHit(20);
        Run(s, 20, 20.2);
        Assert.Equal(0, s.ArcticTombStages);
        Assert.Equal(plain, s.PlayerArmour(20.2), 1.0);
        Assert.InRange(1_000_000 - s.MonsterLife(0), 10 * low - 1, 10 * high * 2 + 1);    // twice as a critical hit
        Assert.Equal(1_000_000, s.MonsterLife(1));       // 60 cells off, the burst has a radius of 16 units x sqrt(6)
        bare.WasHit(20);
        Run(bare, 20, 20.2);
        Assert.Equal((0, 1_000_000), (bare.ArcticTombStages, bare.MonsterLife(0)));
    }

    static (int Low, int High) Fire(string effect, int level)
    {
        var combat = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!;
        var hit = Poe2Spells.Resolve(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).Effect, combat, any: true)!.First.Hit.Single(h => h.Type == Poe2DamageType.Fire);
        return (hit.Minimum, hit.Maximum);
    }

    static double Ignite(InstanceSessionPoe2 s, int i) => s.MonsterDots(i).Where(d => d.Key == "ignite").Sum(d => d.PerSecond);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Radiance_of_Radiant_Grief_ignites_around_by_the_light_radius(int itemLevel, int level)
    {
        if (Off) return;
        var (low, high) = Fire("RadiancePlayer", level);
        double[] Burns(bool worn, int light)
        {
            var s = Fight(worn ? Granting("Radiant Grief", "RadiancePlayer", itemLevel) : null, Still(215, 1_000_000), Still(230, 1_000_000), Still(260, 1_000_000));
            s.BonusPlayerStats["light_radius_+%"] = light;
            WornStats.Call(s, "ForgetCombatStats");
            Run(s, 1, 3);
            return [Ignite(s, 0), Ignite(s, 1), Ignite(s, 2)];
        }
        Assert.Equal([0, 0, 0], Burns(false, 100));
        var plain = Burns(true, 0);                      // 24 units: 22 cells
        Assert.InRange(plain[0], low * 0.2 - 0.2, high * 0.2 + 0.2);   // an ignite burns for a fifth of the damage a second
        Assert.Equal((0, 0), (plain[1], plain[2]));
        var bright = Burns(true, 100);                   // twice the area: 31 cells
        Assert.InRange(bright[1], low * 0.2 - 0.2, high * 0.2 + 0.2);
        Assert.Equal(0, bright[2]);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Flamewalker_of_Birth_of_Fury_leaves_ignited_ground_whose_ignites_spread(int itemLevel, int level)
    {
        if (Off) return;
        var (low, high) = Fire("FlamewalkerPlayer", level);
        InstanceSessionPoe2 Walked(bool worn, out double at)
        {
            // One stands on the way, one 18 cells from it, one 18 further, one far off. The ground ignites at 50 % Flammability: a hit of the
            // whole Ailment Threshold gives 20 %, so a few of its ticks do that to a monster of about the damage's life.
            uint life = (uint)high;
            var s = Fight(worn ? Granting("Birth of Fury", "FlamewalkerPlayer", itemLevel) : null, Still(230, life, 205), Still(230, life, 221), Still(230, life, 237), Still(230, life, 280));
            s.Handle(Convert.FromHexString("00630080B400000000"), 1);
            Run(s, 1, 2.5);
            s.Handle(Convert.FromHexString("0063000000000000"), 2.5);
            Run(s, 2.5, at = 5.5);
            return s;
        }
        Assert.Empty(Walked(false, out _).GroundEffectsNow);
        var s = Walked(true, out double now);
        Assert.NotEmpty(s.GroundEffectsNow);
        Assert.All(s.GroundEffectsNow, g => Assert.Equal(("IgnitedGround", false), (g.Type, g.Hostile)));
        Assert.All(s.GroundEffectsNow, g => Assert.Equal(20, g.RadiusCells, 1.5));
        double own = Ignite(s, 0);
        Assert.InRange(own, low * 0.2 - 0.2, high * 0.2 + 0.2);
        Assert.Equal((own, own, 0), (Ignite(s, 1), Ignite(s, 2), Ignite(s, 3)));    // from the first to the second, from that to the third
        Run(s, now, 9);
        Assert.Empty(s.GroundEffectsNow);                // six seconds
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Frostflame_of_the_Blueflame_Bracers_latches_onto_the_ignited(int itemLevel, int level)
    {
        if (Off) return;
        const double Now = 1;
        (int Lost, double Ice, double Again) Ignited(bool worn, int fire)
        {
            var s = Fight(worn ? Granting("Blueflame Bracers", "FrostflameReservationPlayer", itemLevel) : null, Still(205, 100_000));
            void Burn(int damage, double at)
            {
                foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "ApplyHitAilments", 0u, (Func<string, int>)(_ => 0), (Func<string, bool>)(f => f == "always_ignite"), new SkillModifiers(), 0,
                    (IReadOnlyList<(Poe2DamageType, int)>)[(Poe2DamageType.Fire, damage)], at, false)!) { }
            }
            Burn(fire, Now);
            int before = s.MonsterLife(0);
            s.Tick(Now + 0.001);
            int lost = before - s.MonsterLife(0);
            double ice = ((System.Collections.IDictionary)SkillsEastWorldPoe2.Field(s, "_freezeBars")!)[0] is { } bar ? (double)bar.GetType().GetField("Value")!.GetValue(bar)! : 0;
            Burn(4 * fire, Now + 0.002);
            return (lost, ice, Ignite(s, 0));
        }
        var none = Ignited(false, 5000);
        Assert.Equal(0, none.Ice);
        Assert.InRange(none.Lost, 0, 1);                 // of the ignite
        Assert.Equal(4000, none.Again, 1.0);               // the stronger ignite takes over
        var cold = PresetWorldPoe2.Gems.Triggered("TriggeredFrostflamePlayer")!.At(level)!.Combat!;
        var weak = Ignited(true, 5000);
        Assert.InRange(weak.Lost, 2, 2 * Poe2Spells.Resolve(PresetWorldPoe2.Gems.Triggered("TriggeredFrostflamePlayer")!.Effect, cold)!.First.Hit.Single().Maximum + 1);
        Assert.Equal(1000, weak.Again, 1.0);               // no further ignite until it expires
        Assert.True(weak.Ice > 0);
        // 5 % more for each percent of the threshold (its life, 100,000) the ignite deals a second: 1 % and 10 %.
        Assert.Equal(1.5 / 1.05, Ignited(true, 50_000).Ice / weak.Ice, 0.02);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(90, 20)]
    public void Crackling_Palm_of_Thunderfist_calls_bolts_on_unarmed_hits(int itemLevel, int level)
    {
        if (Off) return;
        int[] Struck(bool worn, bool armed)
        {
            (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
            var s = ItemWorldPoe2.World([.. worn ? new[] { Granting("Thunderfist", "CracklingPalmPlayer", itemLevel) } : [], .. armed ? new[] { Held } : []], monsters: [Still(205, 1_000_000), Still(196, 1_000_000), Still(235, 1_000_000)]);
            s.BonusSpirit = 1000;
            Run(s, 0.1, 1);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.PunchId, s.MonsterId(0), 205, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.1);
            Run(s, 1.1, 2.5);
            return [1_000_000 - s.MonsterLife(0), 1_000_000 - s.MonsterLife(1), 1_000_000 - s.MonsterLife(2)];
        }
        var plain = Struck(false, false);
        Assert.True(plain[0] > 0 && plain[1] == 0);
        var bolts = Struck(true, false);
        Assert.Equal(0, Struck(true, true)[1]);          // not with a weapon in hand
        Assert.True(bolts[0] > plain[0] && bolts[1] > 0, string.Join(' ', bolts));
        // The bolt: 25 % (level 1) to 73 % (level 20) of the unarmed damage (2 to 9 at most) and its own lightning.
        int most = level == 1 ? 20 : 539;
        Assert.InRange(bolts[1], 1, most + 10);
        Assert.Equal(0, bolts[2]);                       // 1.4 metres around the enemy hit
    }

    // Each skill a unique helmet, body armour, glove or boot grants plays, or is named here with what its unique still lacks.
    [Fact]
    public void Every_skill_unique_armour_grants_plays_or_is_named_here()
    {
        if (Off) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var refused = ItemWorldPoe2.Uniques.All.Where(u => ItemWorldPoe2.RowOf(ItemWorldPoe2.Types[u.Base]) is Poe2Equipment.HelmRow or Poe2Equipment.BodyArmourRow or Poe2Equipment.GlovesRow or Poe2Equipment.BootsRow)
            .SelectMany(u => u.Mods).Select(m => ItemWorldPoe2.ModSkills.Of(m.Hash)).OfType<Poe2ModSkills.Grant>().Where(g => !g.Plays && !InstanceSessionPoe2.ItemSkills.All.Any(k => k.Effect == g.Effect)).Select(g => g.Effect).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.True(Refused.SequenceEqual(refused), string.Join(" ", refused));
    }

    // "a Life Remnant every 3 seconds on hitting", 11 life each at level 1 and 410 at level 20, taken by who stands at it.
    [Theory]
    [InlineData(1, 11)]
    [InlineData(90, 410)]
    public void Life_Remnants_of_the_Covenant_restore_life(int itemLevel, int gain)
    {
        if (Off) return;
        string seen = "";
        int Restored(bool worn)
        {
            var s = Fight(worn ? Granting("The Covenant", "LifeRemnantsPlayer", itemLevel) : null, Still(202, 1_000_000));
            s.CombatRules = true;                  // a remnant is taken up with them, as the server is played
            WornStats.Set(s, "_playerLife", 100);
            int before = s.MonsterLife(0);
            Strike(s, 1, 2.5);
            seen += $"player {s.Walk.Cell(2.5)}, monster {s.MonsterCell(0, 2.5)}, remnants {string.Join(' ', s.Remnants)}, ";
            if (s.Remnants is [var cell, ..]) s.Walk.SetCell(cell.X, cell.Y, 2.5);      // whoever stands at it takes it
            Run(s, 2.5, 2.7);
            seen += $"worn {worn}: life {s.PlayerLife} of {WornStats.Get(s, "_maximumLife")}, dealt {before - s.MonsterLife(0)}, on {WornStats.Call(s, "PersistentOn", "LifeRemnantsPlayer")}, left {s.Remnants.Count}, skills {string.Join(',', s.PlayerSkills.Select(k => k.Id.ToString("x")))}; ";
            return s.PlayerLife - 100;
        }
        int without = Restored(false);
        Assert.True(Restored(true) - without is var more && more >= gain - 5 && more <= gain + 5, seen);        // regeneration has its share of both
    }

    // "Mist Raven": one; "Werewolf Pack": 2 at level 1, 4 at level 20, each of the monster level of the skill's level.
    [Theory]
    [InlineData("The Auspex", "SummonMistRavenPlayer", 1, 1, 1)]
    [InlineData("The Auspex", "SummonMistRavenPlayer", 90, 20, 1)]
    [InlineData("Alpha's Howl", "WerewolfPackPlayer", 1, 1, 2)]
    [InlineData("Alpha's Howl", "WerewolfPackPlayer", 90, 20, 4)]
    public void Companions_of_unique_armour_come_and_go_with_it(string unique, string effect, int itemLevel, int level, int count)
    {
        if (Off) return;
        MonsterObjectPoe2.AllowNoDataExtras = true;     // as the server is played
        var worn = Granting(unique, effect, itemLevel);
        byte row = ItemWorldPoe2.RowOf(ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName(unique)!.Base]);
        uint skill = InstanceSessionPoe2.ModSkillId(row);
        var s = Fight(worn, Still(400, 1_000_000));
        Run(s, 1, 9);
        var companions = s.MinionsOf(skill);
        Assert.Equal(count, companions.Count);
        int monster = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!.MinionLevel;
        Assert.All(companions, m => Assert.Equal((monster, Poe2SkillKinds.Of(effect)!.Variety), (s.MinionLevel(m), s.MinionVariety(m))));
        ItemWorldPoe2.TakeOff(s, row, 9);
        Run(s, 9, 11);
        Assert.Empty(s.MinionsOf(skill));
    }

    // Idle Hands: a puppet every 16 s at level 1, 14.1 s at level 20, 20 % more often for each spell it may cast.
    static InstanceSessionPoe2 IdleHands(int itemLevel, string[] spells, bool worn = true, params Poe2Monster[] monsters)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var s = ItemWorldPoe2.World(worn ? [Held, Granting("Idle Hands", "IdleHandsPlayer", itemLevel)] : [Held], monsters: monsters,
            gems: [.. spells.Select((n, slot) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == n && g.Kind == Poe2Gems.SkillKind).Hash, 20, (byte)slot))]);
        s.BonusSpirit = 1000;
        WornStats.Set(s, "_random", new Random(7));
        s.Tick(0.1);
        return s;
    }

    [Theory]
    [InlineData(1, 1, 16.0)]
    [InlineData(90, 20, 14.1)]
    public void Idle_Hands_creates_a_puppet_by_its_interval_and_the_spells(int itemLevel, int level, double seconds)
    {
        if (Off) return;
        Assert.Equal(seconds * 1000, Value("IdleHandsPlayer", level, 0, "base_cooldown_modifiable_repeat_interval_ms"));
        foreach (string[] spells in new string[][] { ["Fireball"], ["Fireball", "Arc", "Comet"] })
        {
            var s = IdleHands(itemLevel, spells, true, Still(215, 1_000_000));
            double every = seconds / (1 + 0.2 * spells.Length);
            Run(s, 0.1, every - 0.2);
            Assert.Equal((0, 1_000_000), (s.PuppetsCreated, s.MonsterLife(0)));
            Run(s, every - 0.2, every + 0.4);
            Assert.Equal((1, 1), (s.PuppetsCreated, s.IdleHandsSpells(every + 0.4)));
            Run(s, every + 0.4, 2 * every - 0.2);
            Assert.Equal(1, s.PuppetsCreated);
            Assert.True(s.MonsterLife(0) < 1_000_000);
            Assert.Equal(s.Sheet.MaximumMana, s.PlayerMana);       // the puppet casts it, not you
            Run(s, 2 * every - 0.2, 2 * every + 0.4);
            Assert.Equal(2, s.PuppetsCreated);
        }
    }

    [Fact]
    public void Idle_Hands_casts_only_damaging_spells_without_a_cooldown_at_an_enemy()
    {
        if (Off) return;
        // A cooldown, a curse, an attack; and not without the item.
        var none = IdleHands(90, ["Frost Wall", "Enfeeble", "Armour Breaker"], true, Still(215, 1_000_000));
        Run(none, 0.1, 40);
        var bare = IdleHands(90, ["Fireball"], false, Still(215, 1_000_000));
        Run(bare, 0.1, 40);
        Assert.Equal((0, 0), (none.PuppetsCreated, bare.PuppetsCreated));
        Assert.Equal((1_000_000, 1_000_000), (none.MonsterLife(0), bare.MonsterLife(0)));
        // Nobody near: the puppet waits.
        var alone = IdleHands(90, ["Fireball"], true, Still(400, 1_000_000));
        Run(alone, 0.1, 40);
        Assert.Equal(0, alone.PuppetsCreated);
    }

    [Fact]
    public void Each_different_spell_of_the_puppets_gives_three_percent_skill_speed_for_twenty_seconds()
    {
        if (Off) return;
        var s = IdleHands(90, ["Fireball", "Arc"], true, Still(215, 100_000_000));
        double Speed() => 1 / (double)WornStats.Call(s, "CastSeconds", InstanceGemsPoe2.GemSkillId(0), WornStats.Call(s, "GemCombat", InstanceGemsPoe2.GemSkillId(0)))!;
        double plain = Speed(), last = 0;
        int most = 0, made = 0;
        double t = 0.1;
        for (; t < 90; t += 1 / 30.0)
        {
            s.Tick(t);
            if (s.PuppetsCreated != made) (made, last) = (s.PuppetsCreated, t);
            int now = s.IdleHandsSpells(t);
            if (now > most) { most = now; Assert.Equal(1 + 0.03 * now, Speed() / plain, 0.005); }
        }
        Assert.Equal(2, most);
        // Taken off, all of it goes.
        ItemWorldPoe2.TakeOff(s, ItemWorldPoe2.RowOf(ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("Idle Hands")!.Base]), t);
        Run(s, t, t + 1);
        Assert.Equal(0, s.IdleHandsSpells(t + 1));
        Assert.Equal(plain, Speed(), 0.0001);
        Assert.Equal(made, s.PuppetsCreated);
    }

    // Enduring Legacy: the socketed banners' auras around you, weaker and smaller by the skill's level, for 60 Spirit each.
    static SavedItem Banner(string name, int level = 20)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind != Poe2Gems.SupportKind);
        return new(1, 5, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(level));
    }

    static InstanceSessionPoe2 Formation(int itemLevel, bool worn, params string[] banners)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var armour = Granting("The Fallen Formation", "EnduringLegacyReservationPlayer", itemLevel) with
            { Craft = new(InherentSupports: banners.Select((b, i) => (b, i)).ToDictionary(b => b.i, b => Banner(b.b))) };
        var s = ItemWorldPoe2.World(worn ? [Held, armour] : [Held], monsters: [Still(400, 1_000_000)],
            gems: [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Warrior" && g.Kind != Poe2Gems.SupportKind).Hash, 20, 0)]);
        s.BonusSpirit = 1000;
        Run(s, 0.1, 4);
        return s;
    }

    static int BuiltUp(InstanceSessionPoe2 s, string stat) =>
        ((IEnumerable<(string Id, uint Key, int Value)>)WornStats.Call(s, "BuiltUpModifiers")!).Where(m => m.Id == stat).Sum(m => m.Value);

    [Theory]
    [InlineData(1, 1, 0.31, 0.40)]
    [InlineData(90, 20, 0.50, 0.59)]
    public void Enduring_Legacy_of_the_Fallen_Formation_carries_the_auras_of_its_banners(int itemLevel, int level, double magnitude, double area)
    {
        if (Off) return;
        var meta = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EnduringLegacyReservationPlayer").At(level)!.Combat!.Meta;
        Assert.Equal(((int)Math.Round(magnitude * 100) - 100, (int)Math.Round(area * 100) - 100), (meta["enduring_legacy_aura_effect_+%_final"], meta["enduring_legacy_banner_area_of_effect_+%_final"]));
        int Of(int whole) => (int)Math.Round(whole * magnitude, MidpointRounding.AwayFromZero);
        var (bare, empty, with) = (Formation(itemLevel, false), Formation(itemLevel, true), Formation(itemLevel, true, "War Banner", "Defiance Banner"));
        Assert.Equal((0, 120), (empty.SpiritReserved - bare.SpiritReserved, with.SpiritReserved - bare.SpiritReserved));
        foreach (var none in new[] { bare, empty })
            Assert.Equal((0, 0, 0, 0, 0), (none.CarriedBanners.Count, BuiltUp(none, "attack_speed_+%"), BuiltUp(none, "accuracy_rating_+%"), BuiltUp(none, "armour_evasion_+%_final_from_defiance_banner"), BuiltUp(none, "base_movement_velocity_+%")));
        Assert.Equal((Of(25), Of(50), Of(30), Of(30)),
            (BuiltUp(with, "attack_speed_+%"), BuiltUp(with, "accuracy_rating_+%"), BuiltUp(with, "armour_evasion_+%_final_from_defiance_banner"), BuiltUp(with, "base_movement_velocity_+%")));
        Assert.Equal(1 + Of(25) / 100.0, Convert.ToDouble(typeof(InstanceSessionPoe2).GetProperty("BannerAttackMore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(with)), 6);
        // The radius of a banner of level 20 is 61 units; the area's share makes its root.
        double reach = InstanceSessionPoe2.AreaCells(61, Math.Sqrt(area));
        Assert.Equal([("WarBannerReservationPlayer", reach), ("DefianceBannerReservationPlayer", reach)], with.CarriedBanners);
        // An ally beside you.
        object minion = WornStats.Call(with, "FindMinion", with.MinionIds[0])!, other = WornStats.Call(empty, "FindMinion", empty.MinionIds[0])!;
        foreach (string stat in new[] { "accuracy_rating_+%", "armour_evasion_+%_final_from_defiance_banner" })
            Assert.Equal((0, Of(stat[0] == 'a' && stat[1] == 'c' ? 50 : 30)), ((int)WornStats.Call(empty, "AllyStat", other, stat, 4.0)!, (int)WornStats.Call(with, "AllyStat", minion, stat, 4.0)!));
        Assert.Equal(1 + Of(25) / 100.0, (double)WornStats.Call(with, "AllyDamageMore", minion, 4.0)!, 6);
        // Taken off, they go.
        ItemWorldPoe2.TakeOff(with, Poe2Equipment.BodyArmourRow, 4);
        Run(with, 4, 5);
        Assert.Equal((0, 0, bare.SpiritReserved), (with.CarriedBanners.Count, BuiltUp(with, "attack_speed_+%"), with.SpiritReserved));
    }

    [Fact]
    public void Banners_go_into_Enduring_Legacys_sockets_by_hand_and_stay_when_saved()
    {
        if (Off) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var armour = Granting("The Fallen Formation", "EnduringLegacyReservationPlayer", 90);
        InstanceSessionPoe2 With(params SavedItem[] items)
        {
            var s = ItemWorldPoe2.World([Held, .. items], monsters: [Still(400, 1_000_000)]);
            s.BonusSpirit = 1000;
            Run(s, 0.1, 1);
            return s;
        }
        // The gem to the cursor, then into the first socket of the worn armour's first skill.
        InstanceSessionPoe2 Put(SavedItem gem, out bool taken)
        {
            var s = With(armour, gem);
            s.Handle(Convert.FromHexString("002A0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == gem.TypeHash).Id.ToString("X8") + "000000"), 1);
            string host = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow).ToString("X8") + s.Worn[Poe2Equipment.BodyArmourRow].Single().Id.ToString("X8") + "00000000";
            taken = s.Handle(Convert.FromHexString("003900" + host + "007F7F"), 1).Count > 0;
            Run(s, 1, 2);
            return s;
        }
        Put(Banner("Fireball"), out bool fire);
        Assert.False(fire);                                             // it takes banners alone
        var s = Put(Banner("Dread Banner"), out bool banner);
        Assert.True(banner);
        Assert.Null(s.Held);
        var again = With(System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(s.SavedItems))!.Single(i => i.Rarity == (byte)ItemRarity.Unique));
        foreach (var at in new[] { s, again })
        {
            Assert.Equal("DreadBannerReservationPlayer", Assert.Single(at.CarriedBanners).Reservation);
            Assert.Equal((30, 2, 15), (BuiltUp(at, "ailment_threshold_+%_final_from_dread_banner"), BuiltUp(at, "additional_maximum_all_elemental_resistances_%"), BuiltUp(at, "generate_x_charges_for_any_flask_per_minute")));
        }
    }

    // Svalinn's Cast on Block with a spell in its socket: the gem's test (CastOnBlockPoe2Tests) from the shield.
    static InstanceSessionPoe2 Shield(params SavedItem[] inside)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var s = ItemWorldPoe2.World([Held, Granting("Svalinn", "MetaCastOnBlockPlayer", 60) with { Craft = new(InherentSupports: inside.Select((g, i) => (g, i)).ToDictionary(x => x.i, x => x.g)) }],
            monsters: [Still(220, 1_000_000)]);
        s.BonusSpirit = 1000;
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 2);
        return s;
    }

    static readonly uint OnShield = InstanceSessionPoe2.ModSkillId(Poe2Equipment.Offhand1Row);

    static void Block(InstanceSessionPoe2 s, double now) => _ = ((IEnumerable<byte[]>)WornStats.Call(s, "Blocked", 0, 100, now)!).Count();

    static int BlocksUntilItCasts(InstanceSessionPoe2 s)
    {
        for (int blocks = 1; blocks < 200; blocks++)
        {
            Block(s, 2 + blocks * 0.01);
            if (s.EnergyOf(OnShield) == 0) return blocks;
        }
        return 0;
    }

    [Fact]
    [Trait("Confirms", "MetaCastOnBlockPlayer")]
    public void Svalinns_Cast_on_Block_triggers_the_spell_in_its_socket()
    {
        if (Off) return;
        var s = Shield(Banner("Comet", 1));
        Assert.Equal(0, s.EnergyOf(OnShield));
        Assert.True(BlocksUntilItCasts(s) > 1);
        Run(s, 2.6, 6);
        Assert.True(s.MonsterLife(0) < 1_000_000);

        // Without a spell it gathers none and does nothing.
        var empty = Shield();
        Block(empty, 2);
        Run(empty, 2.6, 6);
        Assert.Equal((0.0, 1_000_000), (empty.EnergyOf(OnShield), empty.MonsterLife(0)));

        // Taken off, no spell comes.
        var off = Shield(Banner("Comet", 1));
        ItemWorldPoe2.TakeOff(off, Poe2Equipment.Offhand1Row, 2);
        Run(off, 2, 2.5);
        for (int i = 0; i < 100; i++) Block(off, 2.5 + i * 0.01);
        Run(off, 3.5, 7);
        Assert.Equal((0.0, 1_000_000), (off.EnergyOf(OnShield), off.MonsterLife(0)));
    }

    // The level and the quality of the gem inside count, and a support beside it.
    [Fact]
    public void A_spell_in_Svalinn_has_its_gems_level_quality_and_supports()
    {
        if (Off) return;
        uint inside = InstanceGemsPoe2.SocketedIn(OnShield, 0);
        (int Level, int Quality, int Supports) Of(InstanceSessionPoe2 s)
        {
            var g = ((Poe2Gems.Gem Gem, int Level, byte Slot))WornStats.Call(s, "GemOf", inside)!;
            return (g.Level, g.Gem.Quality, ((System.Collections.ICollection)WornStats.Call(s, "SupportsOf", g.Slot)!).Count);
        }
        Assert.Equal((1, 0, 1), Of(Shield(Banner("Comet", 1))));
        var support = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name.StartsWith("Magnified Area", StringComparison.Ordinal));
        Assert.Equal((12, 20, 2), Of(Shield(Banner("Comet", 12) with { Craft = new(Quality: 20) }, new(1, 5, 0, support.Hash, 1))));
    }

    [Fact]
    public void Spells_go_into_Svalinns_sockets_by_hand_and_stay_when_saved()
    {
        if (Off) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        InstanceSessionPoe2 With(params SavedItem[] items)
        {
            var s = ItemWorldPoe2.World([Held, .. items], monsters: [Still(220, 1_000_000)]);
            s.BonusSpirit = 1000;
            s.Arrange("mana", 0.01, "on");
            Run(s, 0.1, 1);
            return s;
        }
        InstanceSessionPoe2 Put(SavedItem gem, out bool taken)
        {
            var s = With(Granting("Svalinn", "MetaCastOnBlockPlayer", 60), gem);
            s.Handle(Convert.FromHexString("002A0000000001" + s.MainInventory.Single(e => e.Item.TypeHash == gem.TypeHash).Id.ToString("X8") + "000000"), 1);
            string host = ItemWorldPoe2.Inventory(Poe2Equipment.Offhand1Row).ToString("X8") + s.Worn[Poe2Equipment.Offhand1Row].Single().Id.ToString("X8") + "00000000";
            taken = s.Handle(Convert.FromHexString("003900" + host + "007F7F"), 1).Count > 0;
            Run(s, 1, 2);
            return s;
        }
        foreach (string other in new[] { "War Banner", "Cast on Critical", "Armour Breaker" })
        {
            Put(Banner(other, 1), out bool wrong);
            Assert.False(wrong, other);
        }
        var s = Put(Banner("Comet", 1), out bool comet);
        Assert.True(comet);
        Assert.Null(s.Held);
        var again = With(System.Text.Json.JsonSerializer.Deserialize<SavedItem[]>(System.Text.Json.JsonSerializer.Serialize(s.SavedItems))!.Single(i => i.Rarity == (byte)ItemRarity.Unique));
        foreach (var at in new[] { s, again }) Assert.True(BlocksUntilItCasts(at) > 1);
    }

    // Spellslinger of an amulet's modifier, with a spell in its socket.
    static InstanceSessionPoe2 Slinger(string inside)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var type = ItemWorldPoe2.Plain("Amulet");
        var s = ItemWorldPoe2.World([Held, ItemWorldPoe2.Item(type, [ItemWorldPoe2.Mod("ConquerorsAmuletSpellslinger1")]) with { ItemLevel = 65, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow),
            Craft = new(InherentSupports: new Dictionary<int, SavedItem> { [0] = Banner(inside, 1) }) }], monsters: [Still(210, 1_000_000)],
            gems: [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Spark" && g.Kind != Poe2Gems.SupportKind).Hash, 1, 0)]);
        s.BonusSpirit = 1000;
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 3);
        return s;
    }

    static readonly uint OnAmulet = InstanceSessionPoe2.ModSkillId(Poe2Equipment.AmuletRow);

    [Fact]
    public void Spellslinger_of_an_item_invokes_the_spell_in_its_socket()
    {
        if (Off) return;
        var s = Slinger("Ice Nova");
        double t = 3;
        for (int n = 0; n < 40; n++, t += 1.5)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 210, 200), t);
            Run(s, t, t + 1.4);
        }
        double had = s.EnergyOf(OnAmulet);
        Assert.True(had > 0);
        Run(s, t, t + 3);
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(OnAmulet, s.MonsterId(0), 210, 200), t + 3);
        Run(s, t + 3, t + 4);
        Assert.True(s.MonsterLife(0) < before);
        Assert.True(s.EnergyOf(OnAmulet) < had);
    }

    // What no client has been sent stays closed until the switch names it; "all" and a name open it.
    [Fact]
    public void An_unseen_skill_of_an_item_plays_only_when_it_is_opened()
    {
        if (Off) return;
        // What an item sets off by a stat has no grant of its own.
        var grants = InstanceSessionPoe2.ItemSkillsUnseen.Select(e => ItemWorldPoe2.ModSkills.All.FirstOrDefault(g => g.Effect == e)).OfType<Poe2ModSkills.Grant>().ToList();
        Assert.True(grants.Count > 20);
        Assert.All(grants, g => Assert.True(g.Plays || InstanceSessionPoe2.ItemSkills.All.Any(k => k.Effect == g.Effect), g.Effect));
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
        Assert.All(grants, g => Assert.False(g.Plays, g.Effect));
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all,RadiancePlayer");
        Assert.Equal(["RadiancePlayer"], grants.Where(g => g.Plays).Select(g => g.Effect));
        Assert.Superset(InstanceSessionPoe2.ItemSkillsUnseen.ToHashSet(), InstanceSessionPoe2.UntriedFrom("all").ToHashSet());
    }

    // Idle Hands and Briarpatch are the names of a skill gem too.
    [Fact]
    public void Every_unique_armours_base_is_worn()
    {
        if (Off) return;
        var armour = ItemWorldPoe2.Uniques.All.Where(u => u.Base.Contains("/Armours/") || u.Name is "Idle Hands" or "Briarpatch").ToList();
        Assert.True(armour.Count > 200);
        Assert.All(armour, u => Assert.Contains("/Armours/", u.Base));
        Assert.All(armour, u => Assert.True(ItemWorldPoe2.Types.ContainsKey(u.Base) && ItemWorldPoe2.RowOf(ItemWorldPoe2.Types[u.Base]) != 0xff, u.Name));
        Assert.Equal(("Sectioned Bracers", "Laced Boots"), (ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("Idle Hands")!.Base].Name, ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("Briarpatch")!.Base].Name));
    }

    // What unique armour grants and the server does not play yet.
    static readonly string[] Refused =
    [
        "AncientGiftsPlayer", "BeetleSwarmPlayer",
        "BonespearFieldPlayer", "DancingMiragesPlayer",
        "OakswornFlamePlayer", "PowerLeylinesPlayer", "SacredGroundPlayer", "ShadowIllusionPlayer",
        "SpiritVesselPlayer",
    ];
}
