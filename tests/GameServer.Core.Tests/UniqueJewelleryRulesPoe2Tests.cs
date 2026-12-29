using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>More lines of unique rings, amulets, belts, flasks and charms (<see cref="UniqueJewelleryPoe2Tests"/>): shattering, the ring
/// slots, wind skills, sprinting, what a flask does while its effect lasts, and the charges flasks and charms pass on.</summary>
[Collection(SharedState.Name)]
public class UniqueJewelleryRulesPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static (InstanceSessionPoe2 S, double At) Fresh(params (string, int)[] stats) => Bench.Enter(Bench.Plain, Stats(stats));
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static void Chill(InstanceSessionPoe2 s, int i, double until)
    {
        object ailment = Call(s, "SpellAilmentOf", i)!;
        ailment.GetType().GetField("ChillUntil")!.SetValue(ailment, until);
    }

    [Theory]
    [InlineData("chills_from_your_hits_cause_shattering", true)]
    [InlineData("shatter_on_kill_vs_bleeding_enemies", false)]
    public void An_ailing_enemy_shatters_as_a_frozen_one(string stat, bool chilled)
    {
        if (Off) return;
        double Neighbour(bool ailing, params (string, int)[] stats)
        {
            var scene = Bench.Scenes["with Herald of Ice"];
            var s = Bench.Strike(scene with
            {
                Targets = [new(Life: 1), new(X: 208)],
                Before = (w, t) =>
                {
                    t = scene.Before!(w, t);
                    if (ailing && chilled) Chill(w, 0, t + 20);
                    if (ailing && !chilled) Call(w, "SpellAddDot", 0, "bleeding", 0.01, t + 20, t, "bleeding");
                    return t;
                },
            }, Stats(stats), null, after: 0.5).Session;
            Assert.Equal(0, s.MonsterLife(0));
            return new Bench.Target().Life - s.MonsterLife(1);
        }
        Assert.Equal((0, 0), (Neighbour(true), Neighbour(false, (stat, 1))));
        Assert.True(Neighbour(true, (stat, 1)) > 0);
    }

    [Fact]
    public void Hits_blind_chilled_enemies()
    {
        if (Off) return;
        bool Blind(bool chilled, params (string, int)[] stats)
        {
            var (s, t, _) = ItemStatUniqueHitsPoe2Tests.Swing([], stats, before: w => { if (chilled) Chill(w, 0, 20); });
            return s.HasBuff(s.MonsterId(0), "blinded", t);
        }
        (string, int) stat = ("blind_chilled_enemies_on_hit_%", 100);
        Assert.Equal((true, false, false), (Blind(true, stat), Blind(true), Blind(false, stat)));
    }

    // Snakepit in one of the ring slots.
    static InstanceSessionPoe2 Snake(byte row)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.All.First(x => x.Name == "Snakepit");
        var ring = ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], u.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])), unique: true, word: u.Word)
            with { InventoryId = ItemWorldPoe2.Inventory(row) };
        return ItemWorldPoe2.World([ring]);
    }

    [Fact]
    public void Snakepit_forks_in_the_left_slot_and_chains_in_the_right()
    {
        if (Off) return;
        (int Forks, int Chains, bool Pierces) Budget(byte row)
        {
            var s = Snake(row);
            // A projectile that would pierce, fork and chain once by its own stats.
            var p = ProjectileContinuationPoe2.Of(null, n => (n is "number_of_chains" or "projectile_base_number_of_targets_to_pierce" ? 1 : 0) + (int)Call(s, "SpellProjectileStat", n)!,
                n => n == "projectiles_fork" || (bool)Call(s, "SpellProjectileFlag", n)!, () => 0);
            return (p.ForksLeft, p.ChainsLeft, p.PiercesLeft > 0);
        }
        Assert.Equal((1, 0, false), Budget(Poe2Equipment.Ring1Row));
        Assert.Equal((0, 2, false), Budget(Poe2Equipment.Ring2Row));
    }

    [Theory]
    [InlineData("ignited", DamageType.Fire)]
    [InlineData("chilled", DamageType.Cold)]
    [InlineData("shocked", DamageType.Lightning)]
    public void Wind_skills_count_as_boosted_by_a_ground(string ground, DamageType type)
    {
        if (Off) return;
        DamageType? Element(double roll, params (string, int)[] stats)
        {
            var (s, _) = Bench.Enter(Bench.Plain with { Roll = roll }, Stats(stats));
            return ((IEnumerable<DamageType>)Call(s, "CountedGrounds")!).Select(t => (DamageType?)t).SingleOrDefault();
        }
        string stat = $"wind_skills_count_as_empowered_by_{ground}_ground";
        Assert.Equal(type, Element(0.99, (stat, 1)));
        Assert.Null(Element(0));
        Assert.Equal((type, null), (Element(0.24, (stat + "_chance_%", 25)), Element(0.26, (stat + "_chance_%", 25))));
    }

    [Fact]
    public void Hits_that_freeze_bleed()
    {
        if (Off) return;
        bool Bleeds(int cold, params (string, int)[] stats)
        {
            var (s, t, _) = ItemStatUniqueHitsPoe2Tests.Swing([], [("attack_minimum_added_cold_damage", (int)Math.Ceiling(cold / PlainAttackPoe2.Grown)), ("attack_maximum_added_cold_damage", (int)Math.Ceiling(cold / PlainAttackPoe2.Grown)), .. stats], chance: 0.999999);
            Assert.Equal(cold > 1000, s.IsMonsterFrozen(0, t));
            return ((System.Collections.IEnumerable)East.Field(s, "_spellDots")!).Cast<object>().Any(d => (string)d.GetType().GetField("Key")!.GetValue(d)! == "bleeding");
        }
        (string, int) stat = ("hits_that_freeze_enemies_always_inflict_bleeding", 1);
        Assert.Equal((true, false, false), (Bleeds(60_000, stat), Bleeds(60_000), Bleeds(1, stat)));
    }

    [Fact]
    public void Sprinting_gives_power_charges_and_rage()
    {
        if (Off) return;
        (int Charges, int Rage) After(double seconds, bool sprints, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(stats));
            Call(s, "JewelleryTick", t);
            for (double end = t + seconds; t < end - 1e-9;)
            {
                t = Math.Min(end, t + 0.05);
                WornStats.Set(s, "_sprinting", sprints);
                Call(s, "JewelleryTick", t);
            }
            return (s.Charges(ChargeTypePoe2.Power, t), s.CurrentRage);
        }
        (string, int) charge = ("gain_a_power_charge_every_x_ms_while_sprinting", 3000), rage = ("gain_x_rage_per_minute_while_sprinting", 120);
        Assert.Equal((0, 0), After(2.9, true, charge));
        Assert.Equal((1, 0), After(3.1, true, charge));
        Assert.Equal((0, 6), After(3.05, true, rage));
        Assert.Equal(((0, 0), (0, 0)), (After(6, false, charge, rage), After(6, true)));
    }

    // A life flask with a mod of Blood of the Warrior in the bar, drunk at 1 s.
    static InstanceSessionPoe2 Drunk(params (string Stat, int Value)[] mods)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.All.First(x => x.Name == "Blood of the Warrior");
        var type = ItemWorldPoe2.Types[u.Base];
        var saved = u.Mods.Where(m => !m.Implicit && m.Stats.Any(s => mods.Any(k => k.Stat == s.Id)))
            .Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => mods.FirstOrDefault(k => k.Stat == s.Id).Value)])).ToList();
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, saved, unique: true, word: u.Word) with { InventoryId = 12, X = 0 }], monsters: ItemWorldPoe2.Dummies(null, (205, 200), (195, 200)));
        s.Tick(0.5);
        s.SetPools(life: 1);
        s.Handle(Convert.FromHexString("008C0000000000"), 1);
        s.Tick(1.1);
        return s;
    }

    static int Struck(InstanceSessionPoe2 s, double t)
    {
        int before = s.PlayerLife + s.PlayerEnergyShield;
        Call(s, "DamagePlayer", new Poe2Monsters.Attack(20, 20, 2000, 7, 21391, 26777), t, 1, false);
        return before - s.PlayerLife - s.PlayerEnergyShield;
    }

    [Fact]
    public void A_flask_gives_rage_and_recoup_while_its_effect_lasts()
    {
        if (Off) return;
        const string OnHit = "local_flask_gain_x_rage_when_hit_during_effect", Keeps = "local_flask_no_inherent_rage_loss_during_effect", Recoups = "local_flask_damage_taken_goes_to_life_over_4_seconds_%_during_effect";
        (int Rage, double Recoup, int Lost) Hit(params (string, int)[] mods)
        {
            var s = Drunk(mods);
            s.SetPools(life: 500);
            int lost = Struck(s, 1.2);
            return (s.CurrentRage, s.RecoupLeft, lost);
        }
        Assert.Equal((0, 0), (Hit().Rage, Hit().Recoup));
        Assert.Equal((3, 5), (Hit((OnHit, 3)).Rage, Hit((OnHit, 5)).Rage));
        var (_, recoup, lost) = Hit((Recoups, 20));
        Assert.True(lost > 0);
        Assert.Equal(lost * 0.2, recoup, 1e-6);

        int Held(params (string, int)[] mods)
        {
            var s = Drunk(mods);
            s.GainRageNow(20, 1.2);
            WornStats.Set(s, "_rageHeldUntil", 1.2);
            Call(s, "RageTick", 1.2);
            Call(s, "RageTick", 2.2);
            return s.CurrentRage;
        }
        Assert.Equal((15, 20), (Held(), Held((Keeps, 1))));
    }

    static Poe2Items.ItemType Flask(string name) => ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Flask is not null);

    // A life flask and a charm that a freeze sets off, both used once in this order; the charges they have then.
    static (int Life, int Charm, InstanceSessionPoe2 S) Used(bool charmLast, bool corrupted, params (string, int)[] stats)
    {
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(Flask("Greater Life Flask")) with { InventoryId = 12, X = 0 },
            ItemWorldPoe2.Item(Flask("Thawing Charm")) with { InventoryId = 12, X = 2, Craft = corrupted ? new SavedCraft(Corrupted: true) : null }]);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.CharmTriggers = true;
        s.Tick(0.5);
        s.SetPools(life: 1);
        void Drinks(double t) => s.Handle(Convert.FromHexString("008C0000000000"), t);
        if (charmLast) { Drinks(1); s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1.1); }
        else { s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1); Drinks(1.1); }
        return (s.Flasks.Single(f => f.X == 0).Item.Charges, s.Flasks.Single(f => f.X == 2).Item.Charges, s);
    }

    [Fact]
    public void Charms_and_life_flasks_share_their_charges()
    {
        if (Off) return;
        int charm = Poe2FlaskRules.UseOf(Flask("Thawing Charm").Flask!, 0, null, null).PerUse, life = Poe2FlaskRules.UseOf(Flask("Greater Life Flask").Flask!, 0, null, null).PerUse;
        var plain = Used(true, false);
        int most = Poe2FlaskRules.UseOf(Flask("Greater Life Flask").Flask!, 0, null, null).MaxCharges;
        foreach (int share in new[] { 10, 25, 50 })
        {
            var given = Used(true, false, ("charm_charges_used_%_granted_to_life_flasks", share));
            Assert.Equal((Math.Min(most, plain.Life + charm * share / 100), plain.Charm), (given.Life, given.Charm));
        }
        Assert.True(plain.Life + charm / 10 < most);   // the smallest share is not cut off at the full flask
        plain = Used(false, false);
        var passed = Used(false, false, ("life_flask_charges_used_%_granted_to_charms", 50));
        Assert.Equal(plain.Life, passed.Life);
        int room = Poe2FlaskRules.UseOf(Flask("Thawing Charm").Flask!, 0, null, null).MaxCharges - plain.Charm;
        Assert.Equal(plain.Charm + Math.Min(room, life / 2), passed.Charm);
    }

    [Fact]
    public void A_corrupted_charm_lasts_longer()
    {
        if (Off) return;
        double seconds = Poe2FlaskRules.UseOf(Flask("Thawing Charm").Flask!, 0, null, null).CharmSeconds;
        bool Active(bool corrupted, double share, params (string, int)[] stats) => Used(true, corrupted, stats).S.CharmActive(2, 0, 1.1 + seconds * share);
        (string, int) stat = ("corrupted_charms_have_+%_duration", 50);
        Assert.Equal((true, false), (Active(true, 1.49, stat), Active(true, 1.51, stat)));
        Assert.Equal((false, false), (Active(false, 1.01, stat), Active(true, 1.01)));
    }

    [Fact]
    public void Minions_regenerate_their_life()
    {
        if (Off) return;
        (int Gained, int Of) After(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Also = "SummonSkeletalWarriorsPlayer", Targets = [new(X: 390)] }, Stats(stats));
            t = Bench.Play(s, t, t + 0.5);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 203, 200), t);
            t = Bench.Play(s, t, t + 2);
            var minion = ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().First();
            var life = minion.GetType().GetField("Life")!;
            int most = Convert.ToInt32(minion.GetType().GetField("MaximumLife")?.GetValue(minion) ?? minion.GetType().GetProperty("MaximumLife")!.GetValue(minion));
            life.SetValue(minion, 1);
            Call(s, "MinionLifeTick", t);
            Call(s, "MinionLifeTick", t + 1);
            return (Convert.ToInt32(life.GetValue(minion)) - 1, most);
        }
        Assert.Equal(0, After().Gained);
        var (gained, of) = After(("minion_life_regeneration_rate_per_minute_%", 600));
        Assert.Equal(of * 0.1, gained, 1.0);
    }

    [Fact]
    public void Melee_hits_deal_the_thorns_too()
    {
        if (Off) return;
        (string, int)[] thorns = [("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 1000)];
        int Hit(double roll, params (string, int)[] stats) => ItemStatUniqueHitsPoe2Tests.Swing([], [.. thorns, .. stats], roll).Damage;
        (string, int) stat = ("melee_attack_deal_thorns_damage_chance_%_on_hit", 25);
        int plain = Hit(0.24);
        Assert.Equal(plain + 1000, Hit(0.24, stat), 1.0);
        Assert.Equal(Hit(0.26), Hit(0.26, stat));
    }

    // Immaculate Adherence. The numbers of the client's own maximum_divinity and maximum_energy_shield (0x14264bac0, 0x142648e70, run on 1.0).
    [Theory]
    [InlineData(400, 0, 0, 0, 0, 400)]
    [InlineData(400, 50, 0, 0, 0, 400)]      // increased energy shield is not in it
    [InlineData(400, 0, 50, 0, 0, 600)]
    [InlineData(400, 0, 0, -50, 1, 200)]
    [InlineData(400, 0, 100, -50, 1, 600)]   // one sum, not two factors
    [InlineData(400, 0, 0, -50, 3, 0)]
    [InlineData(101, 0, 50, 0, 0, 152)]
    [InlineData(101, 0, 49, 0, 0, 150)]
    public void Energy_shield_becomes_divinity(int shield, int increased, int divinity, int perCorrupted, int corrupted, int expected)
    {
        if (Off) return;
        Poe2CharacterStats.Sheet Of(params (string Id, uint Key, int Value)[] more) => Poe2CharacterStats.For(Poe2Classes.Of(CharacterClass.Sorceress), 50,
            [("base_maximum_energy_shield", 0x81, shield), ("maximum_energy_shield_+%", 0, increased), ("maximum_divinity_+%", 0, divinity),
            ("maximum_divinity_+%_per_equipped_corrupted_item", 0, perCorrupted), (Poe2Spirit.CorruptedItems, 0, corrupted), .. more]);
        var (without, with) = (Of(), Of(("convert_100%_energy_shield_to_divinity", 0, 1)));
        Assert.Equal((0, (int)Math.Round(shield * (1 + increased / 100.0), MidpointRounding.AwayFromZero)), (without.MaximumDivinity, without.MaximumEnergyShield));
        Assert.Equal((expected, 0), (with.MaximumDivinity, with.MaximumEnergyShield));
        Assert.Equal(expected != 0, with.Stats.Contains((26007u, expected)));
        Assert.Equal(without.MaximumMana, with.MaximumMana);
    }

    // The amulet itself, with a body armour that has energy shield: worn, corrupted, taken off.
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Immaculate_Adherence_turns_the_worn_energy_shield_into_divinity(int increase)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.All.First(x => x.Name == "Immaculate Adherence");
        var robe = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && t.Armour is { EnergyShield: > 0 } && Item.CanSerialize(t.Components))
            .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();
        var armour = ItemWorldPoe2.Item(robe) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
        var type = ItemWorldPoe2.Types[u.Base];
        SavedItem Amulet(bool corrupted) => ItemWorldPoe2.Item(type, u.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash,
            [.. m.Stats.Select(s => s.Id == "maximum_divinity_+%" ? increase : s.Max)])), unique: true, word: u.Word) with { Craft = new SavedCraft(Corrupted: corrupted) };
        int shield = ItemWorldPoe2.World([armour], CharacterClass.Sorceress).Sheet.MaximumEnergyShield;
        Assert.True(shield > 20, $"{robe.Name}: {shield}");
        foreach (bool corrupted in new[] { false, true })
        {
            var s = ItemWorldPoe2.World([armour, Amulet(corrupted)], CharacterClass.Sorceress);
            Assert.Equal((0, 0), (s.PlayerDivinity, s.MaximumDivinity));
            Assert.True(ItemWorldPoe2.PutOn(s, type.Hash, Poe2Equipment.AmuletRow, 1));
            int expected = (int)Math.Round(shield * (1 + (increase - (corrupted ? 50 : 0)) / 100.0), MidpointRounding.AwayFromZero);
            Assert.Equal((expected, expected, 0), (s.MaximumDivinity, s.PlayerDivinity, s.Sheet.MaximumEnergyShield));
            ItemWorldPoe2.TakeOff(s, Poe2Equipment.AmuletRow, 2);
            Assert.Equal((0, 0, shield), (s.MaximumDivinity, s.PlayerDivinity, s.Sheet.MaximumEnergyShield));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Skills_cost_divinity(int level)
    {
        if (Off) return;
        var s = East.InFight(["VaultingImpactPlayer", "FireballPlayer"], level, 1);
        s.Arrange("mana", 0.02, "off");
        int cost = s.SkillManaCost(InstanceGemsPoe2.GemSkillId(1)), mana = s.PlayerMana, life = s.PlayerLife;
        Assert.True(cost > 0);
        void Pool(int now, int most) { WornStats.Set(s, "_playerDivinity", now); WornStats.Set(s, "_maximumDivinity", most); }
        bool Pays() => (bool)Call(s, "SpendPools", InstanceGemsPoe2.GemSkillId(1), null)!;
        Pool(1000, 1000);
        Assert.True(Pays());
        Assert.Equal((mana - cost, 1000), (s.PlayerMana, s.PlayerDivinity));   // without it the mana pays
        s.BonusPlayerStats["skills_cost_divinity_instead_of_mana_or_life"] = 1;
        mana = s.PlayerMana;
        Assert.True(Pays());
        Assert.Equal((mana, life, 1000 - cost), (s.PlayerMana, s.PlayerLife, s.PlayerDivinity));
        s.BonusPlayerStats["base_skill_cost_life_instead_of_mana_%"] = 100;    // a cost in life goes the same way
        Assert.True(Pays());
        Assert.Equal((mana, life, 1000 - 2 * cost), (s.PlayerMana, s.PlayerLife, s.PlayerDivinity));
        Pool(cost - 1, 1000);
        Assert.False(Pays());
        Assert.Equal((mana, cost - 1), (s.PlayerMana, s.PlayerDivinity));

        // The skill's record: the client shows and checks the cost by it.
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect?.Id == "FireballPlayer");
        Dictionary<uint, int> Record(params (string, int)[] stats) => InstanceGemsPoe2.Skill(gem, level, 0, playerStats: Stats(stats))!.RecordStats!.ToDictionary(x => x.Key, x => x.Value);
        var (own, paid) = (Record(), Record(("skills_cost_divinity_instead_of_mana_or_life", 1)));
        Assert.Equal(own[InstanceGemsPoe2.ManaCostStat], paid[InstanceGemsPoe2.DivinityCostStat]);
        Assert.False(own.ContainsKey(InstanceGemsPoe2.DivinityCostStat) || paid.ContainsKey(InstanceGemsPoe2.ManaCostStat));
    }

    // 800 % of the maximum a minute, GameConstants row 138: of 750 it is 100 a second.
    [Fact]
    public void Divinity_regenerates_800_percent_a_minute()
    {
        if (Off) return;
        int After(double seconds, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(stats));
            WornStats.Set(s, "_maximumDivinity", 750);
            WornStats.Set(s, "_playerDivinity", 100);
            _ = Call(s, "DivinityTick", t);
            for (int i = 1; i <= 10; i++) _ = Call(s, "DivinityTick", t + seconds * i / 10);
            return s.PlayerDivinity;
        }
        Assert.InRange(After(1), 199, 200);
        Assert.InRange(After(3), 399, 400);
        Assert.Equal((750, 100), (After(8), After(3, ("no_divinity_recovery", 1))));
    }

    // Surefooted Sigil: the sprint's speed and benefits for 6 metres of walking.
    [Theory]
    [InlineData(60)]
    [InlineData(30)]
    public void Agility_gives_the_sprints_speed_for_so_many_units(int units)
    {
        if (Off) return;
        var (s, t) = Fresh(("grant_agility_for_X_units_travelled_on_landing", units), ("life_loss_%_per_minute_while_sprinting", 60));
        double plain = s.Walk.Speed;
        Assert.False(s.Agile);
        _ = Call(s, "GainAgility", t);
        Assert.True(s.Agile && !s.Sprinting);
        Assert.Equal(plain * 1.5, s.Walk.Speed, 6);
        for (int i = 1; i <= 40; i++) s.Tick(t + i * 0.05);
        Assert.True(s.Agile);                                   // standing still it lasts
        s.Walk.Turn(1, 0, t += 2);
        double cells = InstanceSessionPoe2.AreaCells(units), ends = t + cells / (plain * 1.5), at = t;
        while (s.Agile && at < t + 20) s.Tick(at += 0.01);
        Assert.InRange(at, ends - 0.011, ends + 0.021);
        Assert.Equal(plain, s.Walk.Speed, 6);
    }

    [Fact]
    public void Skills_that_leap_give_agility_where_they_land()
    {
        if (Off) return;
        (bool Before, bool After) Used(string gem, bool worn)
        {
            var s = East.InFight(gem, 10, 1, East.Still(215, 200));
            if (worn) s.BonusPlayerStats["grant_agility_for_X_units_travelled_on_landing"] = 60;
            East.Use(s, 1, 1.05, x: 15);
            bool before = s.Agile;
            for (double at = 1.1; at < 4; at += 0.05) s.Tick(at);
            return (before, s.Agile);
        }
        foreach (string leap in new[] { "VaultingImpactPlayer", "DisengagePlayer", "EscapeShotPlayer" })
            Assert.Equal($"{leap} (False, True) (False, False)", $"{leap} {Used(leap, true)} {Used(leap, false)}");
        Assert.Equal((false, false), Used("StormWavePlayer", true));   // an attack that does not leap
        Assert.Equal((false, false), Used("WaveOfFrostPlayer", true)); // of type Jumping, but the real client stood still (2026-12-27)
    }

    // Grip of Kulemak. The percents are the client's own (its calculator run with these magnitudes).
    [Theory]
    [InlineData(0, 50)]
    [InlineData(20, 60)]
    [InlineData(25, 63)]
    [InlineData(33, 67)]
    public void Abyssal_Wasting_takes_half_the_life_regeneration_for_six_seconds(int magnitude, int percent)
    {
        if (Off) return;
        double Left(bool worn, double later)
        {
            var (s, t) = worn ? Fresh(("abyssal_wasting_on_hit", 1), ("abyssal_wasting_effect_+%", magnitude)) : Fresh(("abyssal_wasting_effect_+%", magnitude));
            _ = Call(s, "UniqueAfterHit", 0, 100, true, 0u, t);
            return s.WastingFactor(0, t + later);
        }
        Assert.Equal((Math.Round(1 - percent / 100.0, 9), 1.0, 1.0), (Math.Round(Left(true, 5.9), 9), Left(true, 6.1), Left(false, 1)));
    }
}
