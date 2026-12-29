using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The skills unique weapons trigger (InstanceSessionPoe2.UniqueWeaponTriggers) and what they change in how skills are used
/// (InstanceSessionPoe2.UniqueWeaponSkills): each with the stat and without it.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponSkillsPoe2Tests : SharedState
{
    // What the weapons trigger is off until a client has shown it.
    public UniqueWeaponSkillsPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(',', InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static void Set(InstanceSessionPoe2 s, string field, object value) =>
        typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, value);

    // The unique's own base with this one mod of its, asking for `level`.
    static SavedItem Of(string unique, int level, params (string Stat, int Value)[] local)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        return Low.Worn(type, local) with { ItemLevel = (byte)level, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    // A base with its own implicit.
    static SavedItem Base(string name, string stat, int value)
    {
        var type = ItemWorldPoe2.Base(name);
        var own = type.Implicits!.First(m => m.Stats.Any(s => s.Id == stat));
        return ItemWorldPoe2.Item(type, implicits: [new SavedMod(own.Hash, [.. own.Stats.Select(s => s.Id == stat ? value : s.Max)])]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static InstanceSessionPoe2 World(SavedItem item, IReadOnlyList<Poe2Monster> monsters, CharacterClass @class = CharacterClass.Warrior, IReadOnlyList<SavedGem>? gems = null)
    {
        var s = ItemWorldPoe2.World([item], @class, monsters, gems, roll: 0.5);
        s.DebuffRandom = new ItemWorldPoe2.Always(0);
        return s;
    }

    static IReadOnlyList<Poe2Monster> Rare(MonsterRarity rarity) => [.. ItemWorldPoe2.Dummies(null, (205, 200)).Select(m => m with { Object = m.Object with { Rarity = rarity } })];

    static List<(double At, int Loss)> Losses(InstanceSessionPoe2 s, double from, double to, int i = 0)
    {
        var seen = new List<(double, int)>();
        int life = s.MonsterLife(i);
        for (double t = from; t <= to; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(i) is var now && now != life) { seen.Add((t, life - now)); life = now; }
        }
        return seen;
    }

    // ---- At a block ----

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void A_block_curses_with_enfeeble_at_the_bucklers_item_level(int itemLevel)
    {
        if (Off) return;
        const string Stat = "curse_on_block_enfeeble_chance_%";
        var curse = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EnfeeblePlayer").At(InstanceSessionPoe2.GrantedGemLevel(itemLevel))!.Combat!;
        int percent = curse.Stat("base_skill_buff_damage_+%_final_to_apply"), limit = curse.Stat("skill_curses_cannot_apply_to_targets_above_level");
        Assert.True(percent <= -20);
        double After(int chance, int monster)
        {
            var s = World(Of("Rondel de Ezo", itemLevel, (Stat, chance)), [.. ItemWorldPoe2.Dummies(null, (205, 200), (206, 200)).Select(m => m with { Level = (byte)monster })]);
            WornStats.Call(s, "Blocked", 0, 100, 1.0);
            Assert.Equal(1, s.MonsterDamageMore(1, 1.1));
            return s.MonsterDamageMore(0, 1.1);
        }
        int highest = limit > 0 ? limit : 100;
        Assert.Equal(1 + percent / 100.0, After(100, highest), 0.0001);
        Assert.Equal(1, After(0, highest));
        // "Can Curse Enemies up to Level N".
        if (limit > 0) Assert.Equal(1, After(100, limit + 1));
    }

    // ---- Triggered skills ----

    [Theory]
    [InlineData(1, 1)]
    [InlineData(45, 11)]
    public void The_anchor_falls_on_a_heavy_stunned_rare_enemy(int required, int level)
    {
        if (Off) return;
        const string Stat = "trigger_anchor_drop_on_heavy_stunning_rare_or_unique_enemy";
        double share = 1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "AnchorDropPlayer").At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;
        List<(double At, int Loss)> Of_(MonsterRarity rarity, int on, out int plain, out bool crushed)
        {
            var s = World(Of("Tidebreaker", required, (Stat, on)), Rare(rarity));
            plain = ItemWorldPoe2.Attack(s, 1).Damage;
            Losses(s, 3, 3.9);
            WornStats.Call(s, "OnMonsterHeavyStunned", 0, 4.0);
            WornStats.Call(s, "OnMonsterHeavyStunned", 0, 4.5);     // within its cooldown of 2 s
            var seen = Losses(s, 4, 7);
            crushed = s.MonsterCrushed(0, 5.6);
            return seen;
        }
        var fell = Of_(MonsterRarity.Rare, 1, out int hit, out bool crush);
        var (at, loss) = Assert.Single(fell);
        Assert.Equal(5.5, at, 0.03);
        Assert.Equal(share, loss / (hit / PlainAttackPoe2.Grown), share * 0.02);     // of the weapon, not of its own attack
        Assert.True(crush);
        Assert.Single(Of_(MonsterRarity.Unique, 1, out _, out _));
        Assert.Empty(Of_(MonsterRarity.Normal, 1, out _, out bool none));
        Assert.False(none);
        Assert.Empty(Of_(MonsterRarity.Rare, 0, out _, out _));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(45, 11)]
    public void Molten_shower_comes_by_the_chance_for_strength(int required, int level)
    {
        if (Off) return;
        const string Stat = "local_%_chance_to_trigger_molten_shower_on_hit_with_this_weapon_per_25_strength";
        double share = 1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "TriggeredMoltenShowerPlayer").At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;
        double Dealt(int per, int strength, double roll)
        {
            var monsters = ItemWorldPoe2.Dummies(null, (205, 200));
            int own = World(Of("Brutus' Lead Sprinkler", required), monsters).Sheet.Strength;
            var s = World(Of("Brutus' Lead Sprinkler", required, (Stat, per), ("additional_strength", strength - own)), monsters);
            s.MaimRandom = new ItemWorldPoe2.Always(roll);
            Assert.Equal(strength, s.Sheet.Strength);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), 1);
            return Losses(s, 1, 2.2).Sum(l => (double)l.Loss);
        }
        double plain = Dealt(0, 100, 0.1);
        Assert.True(plain > 0);
        // 100 strength: 4 times 5 % = 20 %. All four land 5 units from the enemy, within their radius of 10.
        Assert.Equal((1 + 4 * share / PlainAttackPoe2.Grown) * plain, Dealt(5, 100, 0.19), Math.Max(0.05 * plain, 8));     // each of the four has two types, physical and fire, each rounded down: less than a point
        Assert.Equal(1, Dealt(5, 100, 0.21) / plain, 0.001);
        Assert.Equal(1, Dealt(5, 99, 0.16) / plain, 0.001);        // 99: three whole 25s, 15 %
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(49, 12)]
    public void Eternal_screams_hit_the_pinned_until_they_are_free(int required, int level)
    {
        if (Off) return;
        const string Stat = "trigger_eternal_screams_on_applying_pin";
        var (low, high) = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EternalScreamsPlayer").At(level)!.Combat!.Sets![0].Damage.Values.First();
        List<(double At, int Loss)> Screams(int on)
        {
            var s = World(Of("Screamcatcher", required, (Stat, on)), ItemWorldPoe2.Dummies(null, (205, 200)), CharacterClass.Sorceress);
            s.Tick(1);
            var held = (System.Collections.IDictionary)East.Field(s, "_pinned")!;
            held[0] = Activator.CreateInstance(held.GetType().GetGenericArguments()[1], System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                null, [2.7, 0, 0, 0], null);
            WornStats.Call(s, "ScreamAtPinned", 0, 1.0);
            return Losses(s, 1, 5);
        }
        var seen = Screams(1);
        Assert.Equal(3, seen.Count);
        Assert.All(seen, (l, k) => Assert.Equal(1.5 + 0.5 * k, l.At, 0.03));
        Assert.All(seen, l => Assert.InRange(l.Loss, low, high * 1.3));     // the class's intelligence gives no spell damage; a wide top for the staff's
        Assert.Empty(Screams(0));
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(45, 11, false)]
    [InlineData(45, 11, true)]
    public void Crystals_of_the_blood_moon_take_their_share_of_the_bleeding(int required, int level, bool defaults)
    {
        if (Off) return;
        if (defaults) InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(null);
        const string Stat = "trigger_blood_moon_crystals_on_hitting_bleeding_frozen_enemy";
        int permille = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "TriggeredBloodMoonCrystalPlayer").At(level)!.Combat!.Sets![0].Stats
            ["triggered_blood_moon_crystals_physical_damage_equal_to_x_permilliage_of_remaining_bleed_damage"];
        (int Waiting, int Dealt) Of_(int on, bool frozen, double bleeding)
        {
            var s = World(Of("Shattered Moon", required, (Stat, on)), ItemWorldPoe2.Dummies(null, (205, 200)), CharacterClass.Sorceress);
            s.Tick(1);
            if (bleeding > 0) WornStats.Call(s, "SpellAddDot", 0, "bleeding", bleeding, 6.0, 1.0);
            WornStats.Call(s, "CrystalsOnHit", 0u, 0, frozen, 1.0);
            int waiting = s.WaitingCrystals, life = s.MonsterLife(0);
            Losses(s, 1, 2.45);
            Assert.Equal(waiting, s.WaitingCrystals);
            Losses(s, 2.45, 7);
            Assert.Equal(0, s.WaitingCrystals);
            return (waiting, life - s.MonsterLife(0));
        }
        var (_, bled) = Of_(0, true, 1000);
        var (four, with) = Of_(1, true, 1000);
        Assert.Equal(4, four);
        Assert.Equal(5000 * permille / 1000.0, with - bled, 5);      // 5 s of 1000 were left; one of the four hits
        Assert.Equal(0, Of_(1, false, 1000).Waiting);
        Assert.Equal((0, 0), Of_(1, true, 0));
    }

    [Fact]
    public void A_triggered_skill_is_in_the_list_while_the_weapon_is_held()
    {
        if (Off) return;
        var item = Of("Tidebreaker", 45, ("trigger_anchor_drop_on_heavy_stunning_rare_or_unique_enemy", 1));
        var s = World(item with { InventoryId = ItemWorldPoe2.Main }, Rare(MonsterRarity.Rare));
        bool Has() => s.PlayerSkills.Any(k => k.Id == InstanceSessionPoe2.ItemSkillId(0));
        Assert.False(Has());
        Assert.True(ItemWorldPoe2.PutOn(s, item.TypeHash, Poe2Equipment.Weapon1Row, 1));
        Assert.True(Has());
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 2);
        Assert.False(Has());
    }

    // ---- Ancestral Boosts ----

    static List<SavedGem> Gem(string effect, int slot = 0) => [new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect && g.Kind == Poe2Gems.SkillKind).Hash, 1, slot)];
    static readonly uint First = InstanceGemsPoe2.GemSkillId(0);

    [Fact]
    public void A_boosted_strike_is_echoed_twice_for_half()
    {
        if (Off) return;
        List<double> Of_(int ms)
        {
            var s = World(Base("Seaglass Spear", "local_weapon_implicit_strikes_are_ancestral_boosted_once_every_x_ms", ms), ItemWorldPoe2.Dummies(null, (205, 200), (205, 215), (205, 185)), CharacterClass.Huntress, Gem("PrimalStrikesPlayer"));
            EnoughMana(s);
            var dealt = new List<double>();
            foreach (double at in new[] { 1.0, 4.0, 8.0 })      // a pause begins the sequence anew
            {
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
                int Left() => s.MonsterLife(0) + s.MonsterLife(1) + s.MonsterLife(2);
                int before = Left();
                for (double t = at + 0.05; t <= at + 2.5; t += 1 / 60.0) s.Tick(t);
                dealt.Add(before - Left());
            }
            return dealt;
        }
        var (plain, with) = (Of_(0), Of_(5000));
        Assert.True(plain[0] > 0);
        Assert.Equal(2, with[0] / plain[0], 0.02);      // 1 + twice a half, of all three monsters together: the two others stand out of the strike's own reach
        Assert.Equal(1, with[1] / plain[1], 0.001);     // 3 of the 5 seconds later
        Assert.Equal(2, with[2] / plain[2], 0.02);
    }

    static void EnoughMana(InstanceSessionPoe2 s) => s.Arrange("mana", 0.01, "on");

    [Fact]
    public void Every_second_slam_and_strike_in_another_form_is_boosted()
    {
        if (Off) return;
        const string Stat = "ancestral_slam_strike_every_other_strike_or_slam_while_shapeshifted";
        var gems = PresetWorldPoe2.Gems.Gems;
        var (slam, strike) = (gems.First(g => g.Effect.Id == "EarthquakePlayer"), gems.First(g => g.Effect.Id == "BoneshatterPlayer"));
        List<bool> Of_(int on, bool shifted)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats((Stat, on)));
            if (shifted) Set(s, "_form", Poe2ShapeShiftForm.Wolf);
            return [.. new[] { slam, strike, slam, strike, slam }.Select(g => (bool)WornStats.Call(s, "UniqueBoosts", g, t)!)];
        }
        Assert.Equal([false, false, true, true, false], Of_(1, true));
        Assert.DoesNotContain(true, Of_(1, false));
        Assert.DoesNotContain(true, Of_(0, true));
    }

    [Fact]
    public void Fire_spells_after_a_fire_infusion_are_boosted()
    {
        if (Off) return;
        const string Stat = "next_X_fire_spells_are_ancestrally_boosted_after_gaining_a_fire_infusion";
        ((double More, double Area) First, (double, double) Second, (double, double) Third) Of_(int spells, InfusionPoe2 type, string gem = "FireballPlayer")
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats((Stat, spells)), gem);
            WornStats.Call(s, "GainInfusion", type, 1, t);
            (double, double) Take() => ((double, double))WornStats.Call(s, "TakeSpellBoost", InstanceGemsPoe2.GemSkillId(0), 0, t)!;
            return (Take(), Take(), Take());
        }
        var with = Of_(2, InfusionPoe2.Fire);
        Assert.Equal(1.3, with.First.More, 6);
        Assert.Equal(Math.Sqrt(1.25), with.First.Area, 6);
        Assert.Equal((with.First, (1.0, 1.0)), (with.Second, with.Third));
        Assert.Equal((1.0, 1.0), Of_(2, InfusionPoe2.Cold).First);
        Assert.Equal((1.0, 1.0), Of_(0, InfusionPoe2.Fire).First);
        Assert.Equal((1.0, 1.0), Of_(2, InfusionPoe2.Fire, "SparkPlayer").First);
        // And in a cast.
        double Hit(int spells) => Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.5, Before = (s, t) => { WornStats.Call(s, "GainInfusion", InfusionPoe2.Fire, 1, t); return t; } },
            Stats((Stat, spells), ("critical_strike_chance_+%", -100)), "FireballPlayer") is var use && use.Hit > 0 ? use.Session.BoostedFireSpells : -1;
        Assert.Equal((1, 0), ((int)Hit(2), (int)Hit(0)));
    }

    // ---- Final strikes ----

    static List<int> Parts(InstanceSessionPoe2 s, int uses)
    {
        var seen = new List<int>();
        double t = 1;
        for (int k = 0; k < uses; k++)
        {
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), t);
            seen.Add(s.ComboPart);
            double end = (((uint, int, double End)?)East.Field(s, "_comboStrike"))!.Value.End;
            for (; t < end; t += 1 / 60.0) s.Tick(t);
            t = end + 0.01;
        }
        return seen;
    }

    [Theory]
    [InlineData("Forked Spear")]
    [InlineData(null)]
    public void The_final_strike_comes_twice(string? spear)
    {
        if (Off) return;
        var item = spear is null ? ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Spear")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) } : Base(spear, "repeat_last_step_of_combo_attack", 1);
        var s = World(item, ItemWorldPoe2.Dummies(null, (205, 200)), CharacterClass.Huntress, Gem("PrimalStrikesPlayer"));
        EnoughMana(s);
        var parts = Parts(s, 9);
        int last = parts.Max();
        Assert.True(last > 0);
        int[] once = [.. Enumerable.Range(0, last + 1), .. spear is null ? Array.Empty<int>() : [last]];
        Assert.Equal(Enumerable.Range(0, 9).Select(k => once[k % once.Length]), parts);
    }

    [Fact]
    public void Finality_lasts_by_the_combo_and_makes_every_strike_the_final_one()
    {
        if (Off) return;
        InstanceSessionPoe2 Of_(int ms)
        {
            var s = World(ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Warstaff")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }, ItemWorldPoe2.Dummies(null, (205, 200)), CharacterClass.Monk, Gem("TempestFlurryPlayer"));
            s.BonusPlayerStats["gain_finality_for_x_ms_per_combo_lost_using_skills"] = ms;
            EnoughMana(s);
            s.Tick(0.5);
            WornStats.Call(s, "ComboSpent", 4, 1.0);
            return s;
        }
        var (with, without) = (Of_(500), Of_(0));
        Assert.True(with.Finality(2.99));
        Assert.False(with.Finality(3.01));
        Assert.False(without.Finality(1.01));
        double Chance(InstanceSessionPoe2 s, bool final) { Set(s, "_hitFinal", final); return s.PlayerAttackCriticalChance(First, 1.5, (int)WornStats.Call(s, "FinalStrikeCritical", 1.5)!); }
        Assert.Equal(2, Chance(with, true) / Chance(with, false), 0.001);
        Assert.Equal(1, Chance(without, true) / Chance(without, false), 0.001);
        Assert.Equal([3, 3], Parts(with, 9).Take(2));
        Assert.Equal([0, 1, 2, 3, 0], Parts(without, 5));
    }

    [Fact]
    public void Empowered_slams_have_their_own_aftershock_chance()
    {
        if (Off) return;
        double Dealt(int chance, bool empowered)
        {
            var s = World(Base("Marching Mace", "empowered_slam_aftershock_chance_%", chance), ItemWorldPoe2.Dummies(null, (205, 200)), gems: Gem("EarthshatterPlayer"));
            EnoughMana(s);
            // So strong that whole points of damage do not show in the ratios (the bare mace: 76 to 25).
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 10_000;
            s.Tick(0.5);
            if (empowered) { Set(s, "_empoweredBy", First); Set(s, "_empowered", 1); }
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.05);
            return Losses(s, 1.05, 7).Sum(l => (double)l.Loss);
        }
        double plain = Dealt(0, true);
        Assert.True(plain > 0);
        // Earthshatter's aftershocks are its further set's, the pillar's (client: 0x141e7f090).
        double each = WarriorWorldPoe2.Share("EarthshatterPlayer", 1, 1) / WarriorWorldPoe2.Share("EarthshatterPlayer", 1, 0);
        Assert.Equal(1 + each, Dealt(100, true) / plain, 0.05);
        Assert.Equal(1 + 2 * each, Dealt(200, true) / plain, 0.1);
        Assert.Equal(1, Dealt(100, false) / Dealt(0, false), 0.001);
    }

    // ---- What a shot takes and gains ----

    [Fact]
    public void Archmage_counts_for_attacks_too()
    {
        if (Off) return;
        const string Gain = "non_skill_base_all_damage_%_to_gain_as_lightning_with_non_channelling_spells";
        double Hit(int gain, int attacks) => Bench.Strike(Bench.Scenes["with a bow"] with { Roll = 0.5 }, Stats((Gain, gain), ("archmage_affects_attacks", attacks), ("critical_strike_chance_+%", -100)), "LightningArrowPlayer").Hit;
        double plain = Hit(0, 1);
        Assert.True(plain > 0);
        Assert.InRange(Hit(50, 1), 1.5 * plain - 2, 1.5 * (plain + 2));     // each of its two types, physical and lightning, is rounded down
        Assert.Equal(1, Hit(50, 0) / plain, 0.001);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void Bow_attacks_take_a_tenth_of_the_life_flask_for_physical_damage(int percent)
    {
        if (Off) return;
        (double Hit, int Charges) Of_(int share, int charges)
        {
            int left = 0;
            var use = Bench.Strike(Bench.Scenes["with a bow"] with { Roll = 0.5, Before = (s, t) => { Fill(s, charges); return t; } }, Stats(("consume_%_of_maximum_life_flask_charges_on_bow_attack", share),
                ("bow_attacks_deal_added_physical_damage_equal_to_x%_of_life_flask_recovery_amount", percent * 10), ("critical_strike_chance_+%", -100)), "LightningArrowPlayer");
            left = Life(use.Session).Item.Charges;
            return (use.Hit, left);
        }
        Poe2Inventory.Entry Life(InstanceSessionPoe2 s) => ((Poe2Inventory)East.Field(s, "_flasks")!).Items.OrderBy(e => e.X).First(e => FlaskOf(e.Item) is { } f && Poe2FlaskRules.KindOf(f) == Poe2FlaskRules.Kind.Life);
        Poe2Items.FlaskValues? FlaskOf(Item item) => PresetWorldPoe2.Items.Values.FirstOrDefault(t => t.Hash == item.TypeHash)?.Flask;
        void Fill(InstanceSessionPoe2 s, int charges) { var e = Life(s); ((Poe2Inventory)East.Field(s, "_flasks")!).Replace(e.Id, e.Item with { Charges = charges }); }
        var probe = Life(Bench.World(Bench.Scenes["with a bow"]));
        var flask = FlaskOf(probe.Item)!;
        int tenth = Math.Max(1, flask.MaxCharges / 10);
        var plain = Of_(0, 20);
        var with = Of_(10, 20);
        Assert.Equal((20, 20 - tenth), (plain.Charges, with.Charges));
        var none = Of_(10, 0);
        Assert.Equal((plain.Hit, 0), (none.Hit, none.Charges));
        // The added damage meets the skill's multiplier as the weapon's own does: twice the percent, twice the gain.
        int added = Poe2FlaskRules.OwnValues(flask, probe.Item.Quality, null).Life * percent * 10 / 100;
        double weapon = Bench.Strike(Bench.Scenes["with a bow"] with { Roll = 0.5 }, Stats(("attack_minimum_added_physical_damage", added), ("attack_maximum_added_physical_damage", added), ("critical_strike_chance_+%", -100)), "LightningArrowPlayer").Hit;
        Assert.Equal(weapon, with.Hit, 1.0);
        Assert.True(with.Hit > plain.Hit);
    }

    [Fact]
    public void Bow_attacks_repeat_while_no_enemy_is_near()
    {
        if (Off || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        int Hits_(int times, int distance)
        {
            var s = World(Of("Lioneye's Glare", 1, ("unique_bow_attacks_repeat_x_times_when_no_enemies_in_your_presence", times)), ItemWorldPoe2.Dummies(null, (200 + distance, 200)), CharacterClass.Ranger, Gem("ElectrocutingArrowPlayer"));
            EnoughMana(s);
            s.Tick(0.5);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 200 + distance, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.05);
            return Losses(s, 1.05, 5).Count;
        }
        int one = Hits_(0, 60);
        Assert.True(one > 0);
        Assert.Equal(3 * one, Hits_(2, 60));
        Assert.Equal(Hits_(0, 10), Hits_(2, 10));
    }

    [Fact]
    public void Ammunition_not_in_use_is_overloaded_by_a_bolt_a_second()
    {
        if (Off) return;
        Assert.Equal((1, 3, 7, 15), (InstanceSessionPoe2.Overloaded(1), InstanceSessionPoe2.Overloaded(2), InstanceSessionPoe2.Overloaded(5), InstanceSessionPoe2.Overloaded(10)));
        (int Used, int First, int Many, int Most) Of_(int ms)
        {
            List<SavedGem> gems = [.. Gem("FragmentationRoundsAmmoPlayer"), .. Gem("StormblastBoltsAmmoPlayer", 1)];
            var s = World(Of("Penance", 1, ("inactive_crossbow_ammo_skills_overload_a_bolt_every_X_ms", ms)), ItemWorldPoe2.Dummies(null, (225, 200)), CharacterClass.Mercenary, gems);
            uint other = InstanceGemsPoe2.GemSkillId(1);
            s.Handle(PresetWorldPoe2.UseAt(First, 15, 0), 0.5);
            s.Handle(Convert.FromHexString("01AC00"), 0.51);
            s.Tick(1);
            int used = s.LoadedBolts(First);
            Losses(s, 1, 2.1);
            int one = s.LoadedBolts(other);
            Losses(s, 2.1, 4.1);
            int three = s.LoadedBolts(other);
            Losses(s, 4.1, 60);
            Assert.Equal(used, s.LoadedBolts(First));
            return (used, one, three, s.LoadedBolts(other));
        }
        var with = Of_(1000);
        Assert.Equal((1, 3), (with.First, with.Many));
        var shot = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "StormblastBoltsAmmoPlayer").At(1)!.Combat!.Shot!;
        Assert.Equal(InstanceSessionPoe2.Overloaded(shot.Bolts), with.Most);
        Assert.Equal((0, 0, 0), (Of_(0).First, Of_(0).Many, Of_(0).Most));
    }

    // ---- Hand of Weeping Black ----

    [Fact]
    public void Zombies_rise_empowered_for_ever_for_a_fifth_of_life_and_shield()
    {
        if (Off) return;
        (int Zombies, int Later, bool Empowered, int Paid, double Fifth) Of_(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats), "RaiseZombiePlayer");
            int life = s.PlayerLife + s.PlayerEnergyShield;
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 8, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            int paid = 0, zombies = 0;
            bool empowered = false;
            for (double at = t; at < t + 3; at += 1 / 30.0)
            {
                s.Tick(at);
                if (s.MinionIds.Count > zombies) { zombies = s.MinionIds.Count; paid = life - s.PlayerLife - s.PlayerEnergyShield; empowered = s.MinionFactors(s.MinionIds[0]).Hit > 1; }
            }
            Bench.Play(s, t + 3, t + 40);
            return (zombies, s.MinionIds.Count, empowered, paid, life / 5.0);
        }
        const string Free = "raise_zombie_does_not_consume_corpse_or_power_charge";
        Assert.Equal(0, Of_().Zombies);
        var free = Of_((Free, 1));
        // As from a Power Charge: an empowered one and two plain ones.
        Assert.Equal((3, 0, true, 0), (free.Zombies, free.Later, free.Empowered, free.Paid));
        var all = Of_((Free, 1), ("raised_zombies_are_always_empowered", 1), ("raised_zombies_have_infinite_duration", 1), ("raise_zombie_self_physical_damage_%_of_maximum_life_and_energy_shield", 20));
        Assert.Equal((3, 3, true), (all.Zombies, all.Later, all.Empowered));
        Assert.Equal(all.Fifth, all.Paid, 3.0);
    }
}
