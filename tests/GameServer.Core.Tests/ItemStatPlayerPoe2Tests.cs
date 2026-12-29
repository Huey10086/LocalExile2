using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Stats that only items have and that act on the character: costs and cooldowns of spells, crossbow bolts, chains,
/// armour from mana, the rings' effect, corrupted items, damage taken, warcries, the charms' triggers and the damage types a
/// weapon's base has. Each carrier at its lowest and highest roll, against the same item without it.</summary>
public class ItemStatPlayerPoe2Tests(ITestOutputHelper output)
{
    static SavedItem Worn(Poe2Items.ItemType type, byte? row = null, params SavedMod[] mods) =>
        ItemWorldPoe2.Item(type, mods) with { InventoryId = ItemWorldPoe2.Inventory(row ?? ItemWorldPoe2.RowOf(type)) };

    static SavedGem Gem(string name, byte slot = 0) => new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == name).Hash, 10, slot);

    // Each carrier of the stat; what is measured with and without it, and what the value should make of it.
    void Check(string stat, int least, Func<SavedItem, double> measure, Func<double, int, double> expected, double within = 1e-6)
    {
        var faults = new List<string>();
        int n = 0;
        foreach (var (name, value, with, without) in ItemStatWeaponOnHitPoe2Tests.Carriers(stat))
        {
            n++;
            double plain = measure(without), got = measure(with);
            if (Math.Abs(got - expected(plain, value)) > within) faults.Add($"{name} {value}: {got} instead of {expected(plain, value)} (without it {plain})");
        }
        output.WriteLine($"{n} measured");
        Assert.True(faults.Count == 0, $"{faults.Count} of {n}: {string.Join("\n", faults.Take(20))}");
        Assert.True(n >= least, $"only {n} measured");
    }

    static double Whole(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

    // A mod whose item cannot carry it in the table's row is worn on the mace all the same: these are the player's stats.
    [Fact]
    public void A_spells_cost_and_cooldown()
    {
        if (!ItemWorldPoe2.Ready) return;
        var spell = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Flame Wall");
        var attack = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Lightning Arrow");
        SkillModifiers Of(Poe2Gems.Gem gem, SavedItem item) => SupportsPoe2.Modifiers(gem, [], ItemWorldPoe2.World([item]).CombatStats(1));
        Check("base_spell_mana_cost_efficiency_+%", 12, i => Of(spell, i).CostMultiplier, (plain, v) => plain / (1 + v / 100.0));
        Check("base_spell_mana_cost_efficiency_+%", 12, i => Of(attack, i).CostMultiplier, (plain, _) => plain);
        Check("base_spell_cooldown_speed_+%", 10, i => Of(spell, i).CooldownRecoveryIncrease, (plain, v) => plain + v);
        Check("base_spell_cooldown_speed_+%", 10, i => Of(attack, i).CooldownRecoveryIncrease, (plain, _) => plain);
    }

    [Fact]
    public void Bolts_a_crossbow_loads()
    {
        if (!ItemWorldPoe2.Ready) return;
        var crossbow = ItemWorldPoe2.Types.Values.First(t => t.Name == "Tense Crossbow");
        double Loaded(SavedItem item)
        {
            bool own = item.InventoryId == ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row);
            // The mod is moved from the mace to the crossbow; a crossbow's or a belt's own implicit stays where it is.
            var worn = !own ? new[] { Worn(crossbow), item } : item.TypeHash == ItemWorldPoe2.Plain("One Hand Mace").Hash ? [item with { TypeHash = crossbow.Hash }] : [item];
            var s = ItemWorldPoe2.World(worn, monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: [Gem("Fragmentation Rounds")]);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            s.Handle(PresetWorldPoe2.UseAt(skill, 15, 0), 1);
            s.Tick(1.31);
            return s.LoadedBolts(skill);
        }
        Check("base_number_of_crossbow_bolts", 5, Loaded, (plain, v) => plain + v);
        Check("number_of_crossbow_bolts_+%", 2, Loaded, (plain, v) => Whole(plain * (100 + v) / 100));
    }

    // The chains an arrow has left as it leaves the bow (that it then turns to the next monster: ProjectileContinuationPoe2Tests).
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("local_additional_attack_chain_chance_%")]
    [InlineData("attacks_num_of_additional_chains")]
    public void An_attacks_projectile_chains(string stat)
    {
        if (!ItemWorldPoe2.Ready) return;
        var (bow, mace) = (ItemWorldPoe2.Plain("Bow"), ItemWorldPoe2.Plain("One Hand Mace").Hash);
        int n = 0;
        foreach (var (name, value, with, without) in ItemStatWeaponOnHitPoe2Tests.Carriers(stat))
        {
            if (with.TypeHash != mace && ItemWorldPoe2.Types.Values.First(t => t.Hash == with.TypeHash).ClassName != "Bow") continue;
            (int Left, bool Rolled) Chains(SavedItem item, int use = 1)
            {
                var s = ItemWorldPoe2.World([item.TypeHash == mace ? item with { TypeHash = bow.Hash } : item], monsters: ItemWorldPoe2.Dummies(null, (230, 200)), gems: [Gem("Ice Shot")]);   // Lightning Arrow "cannot Chain" of its own
                // The client's roll, of the action's sequence (Poe2ProjectileCount.ChainsOnceMore): the server's first actions differ in it.
                for (int k = 1; k < use; k++) { s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), 3 * k); s.Handle(Convert.FromHexString("01AC00"), 3 * k + 0.01); for (double t = 3 * k + 0.02; t < 3 * k + 2.9; t += 0.05) s.Tick(t); }
                ushort sequence = (ushort)WornStats.Call(s, "UpcomingSequence", s.PlayerId)!;
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), 3 * use);
                return (s.ArrowChains.Single(), Poe2ProjectileCount.ChainsOnceMore(value, sequence, s.PlayerId));
            }
            n++;
            bool sure = stat.StartsWith("attacks_") || value >= 100;
            Assert.Equal(0, Chains(without).Left);
            if (sure) Assert.Equal(1, Chains(with).Left);
            else foreach (int use in Enumerable.Range(1, 6)) Assert.Equal(Chains(with, use) is { Rolled: true } ? 1 : 0, Chains(with, use).Left);
        }
        output.WriteLine($"{n} measured");
        Assert.True(n >= 1);
    }

    [Fact]
    public void Armour_from_mana_and_stats_per_corrupted_item()
    {
        if (!ItemWorldPoe2.Ready) return;
        int mana = 0;
        Check("mana_%_to_gain_as_armour", 2, i => { var s = ItemWorldPoe2.World([i]); mana = s.Sheet.MaximumMana; return s.PlayerArmour(1); }, (plain, v) => plain + mana * v / 100);

        // The regalia itself corrupted, and a ring: two; an uncorrupted belt does not count.
        SavedItem[] Two(SavedItem i) => [i with { Craft = new(Corrupted: true) }, Worn(ItemWorldPoe2.Plain("Ring")) with { Craft = new(Corrupted: true) }, Worn(ItemWorldPoe2.Plain("Belt"))];
        Check("maximum_life_+%_per_equipped_corrupted_item", 1, i => ItemWorldPoe2.World(Two(i)).Sheet.MaximumLife, (plain, v) => plain * (100 + 2 * v) / 100, 1);
        Check("maximum_life_+%_per_equipped_corrupted_item", 1, i => ItemWorldPoe2.World([i]).Sheet.MaximumLife, (plain, _) => plain);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos })
            Check("all_resistances_%_per_equipped_corrupted_item", 1, i => ItemWorldPoe2.World(Two(i)).PlayerResistance(type, 1), (plain, v) => plain + 2 * v);
    }

    // 30 Strength on the left ring and 50 on the right one.
    [Theory]
    [InlineData("equipped_ring1_effect_of_bonuses_+%", 30)]
    [InlineData("equipped_ring2_effect_of_bonuses_+%", 50)]
    public void The_belt_raises_one_rings_bonuses(string stat, int strength)
    {
        if (!ItemWorldPoe2.Ready) return;
        var (ring, belt) = (ItemWorldPoe2.Plain("Ring"), ItemWorldPoe2.Plain("Belt"));
        Check(stat, 2, i => ItemWorldPoe2.World([i with { TypeHash = belt.Hash, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BeltRow) },
            Worn(ring, Poe2Equipment.Ring1Row, ItemWorldPoe2.With(("additional_strength", 30))),
            Worn(ring, Poe2Equipment.Ring2Row, ItemWorldPoe2.With(("additional_strength", 50)))]).Sheet.Strength, (plain, v) => plain + strength * v / 100);
    }

    [Fact]
    public void Damage_taken()
    {
        if (!ItemWorldPoe2.Ready) return;
        double Taken(SavedItem item, Poe2DamageType type)
        {
            var s = ItemStatWeaponOnHitPoe2Tests.World([item], ItemStatWeaponOnHitPoe2Tests.Level);
            WornStats.Call(s, "PlayerHitTaken", 0, new Poe2Monsters.Attack(1000, 1000, 2000, 7, 21391, 26777), 1000, 1.0);
            return (int)WornStats.Call(s, "HitPart", type)!;
        }
        Assert.Equal(1000, Taken(Worn(ItemWorldPoe2.Plain("One Hand Mace")), Poe2DamageType.Physical));
        Check("base_damage_taken_+%", 1, i => Taken(i, Poe2DamageType.Physical), (plain, v) => plain * (100 + v) / 100);
        Check("physical_damage_taken_%_as_chaos", 2, i => Taken(i, Poe2DamageType.Physical), (plain, v) => plain * (100 - v) / 100);
        Check("physical_damage_taken_%_as_chaos", 2, i => Taken(i, Poe2DamageType.Chaos), (_, v) => 10 * v);
    }

    [Fact]
    public void Elemental_ailments_on_the_player_are_shorter()
    {
        if (!ItemWorldPoe2.Ready) return;
        foreach (string ailment in new[] { "chill", "freeze", "ignite", "shock", "poison", "bleed" })
            Check("self_elemental_status_duration_-%", 2, i => (double)WornStats.Call(ItemWorldPoe2.World([i]), "OnSelf", ailment, 4.0, 1.0)!,
                (plain, v) => ailment is "poison" or "bleed" ? plain : plain * (100 - v) / 100);
    }

    [Fact]
    public void A_warcry_restores_life()
    {
        if (!ItemWorldPoe2.Ready) return;
        double Restored(SavedItem item)
        {
            var s = ItemWorldPoe2.World([item], monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: [Gem("Infernal Cry")]);
            s.Tick(0.5);
            s.SetPools(life: 100, mana: 200);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), 1);
            for (double t = 1; t < 4; t += 1 / 60.0) s.Tick(t);
            return s.PlayerLife;
        }
        int life = ItemWorldPoe2.World([]).Sheet.MaximumLife;
        Check("restore_life_on_warcry_%", 4, Restored, (plain, v) => plain + life * v / 100);
    }

    // Each charm base on its own trigger, and on none of the others.
    [Fact]
    public void Every_charm_is_used_by_its_own_trigger()
    {
        if (!ItemWorldPoe2.Ready) return;
        var triggers = new Dictionary<string, Action<InstanceSessionPoe2>>
        {
            ["local_flask_use_on_affected_by_freeze"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1),
            ["local_flask_use_on_affected_by_bleed"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Bleed, 1),
            ["local_flask_use_on_affected_by_poison"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Poison, 1),
            ["local_flask_use_on_affected_by_ignite"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Ignite, 1),
            ["local_flask_use_on_affected_by_shock"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Shock, 1),
            ["local_flask_use_on_affected_by_slow"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Slow, 1),
            ["local_charm_trigger_when_cursed"] = s => s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 5, [("damage_+%_final_from_enfeeble", -20)], 1).ToList(),
            ["local_flask_use_on_stunned"] = s => s.OnPlayerAilment(PlayerAilmentPoe2.Stun, 1),
            ["local_flask_use_on_fire_damage_taken"] = s => s.OnPlayerDamageTaken(DamageType.Fire, 5, 1),
            ["local_flask_use_on_cold_damage_taken"] = s => s.OnPlayerDamageTaken(DamageType.Cold, 5, 1),
            ["local_flask_use_on_lightning_damage_taken"] = s => s.OnPlayerDamageTaken(DamageType.Lightning, 5, 1),
            ["local_flask_use_on_chaos_damage_taken"] = s => s.OnPlayerDamageTaken(DamageType.Chaos, 5, 1),
        };
        int n = 0;
        foreach (var type in ItemWorldPoe2.Types.Values.Where(t => t.Flask?.Type == 3 && Item.CanSerialize(t.Components)))
            foreach (var mod in type.Implicits ?? [])
                if (triggers.ContainsKey(mod.Stats[0].Id))
                    foreach (var (id, trigger) in triggers)
                    {
                        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, implicits: [new SavedMod(mod.Hash, [1])]) with { InventoryId = 12, X = 2 }]);
                        s.CharmTriggers = true;
                        s.Tick(0.5);
                        int held = s.Flasks.Single().Item.Charges;
                        trigger(s);
                        n++;
                        Assert.True(id == mod.Stats[0].Id == (s.Flasks.Single().Item.Charges < held && s.CharmActive(2, 0, 1.1)), $"{type.Name} on {id}");
                    }
        output.WriteLine($"{n} measured");
        Assert.True(n >= 144, $"only {n} measured");
    }

    // KeywordPopups: "Chill is an Ailment that Slows the afflicted target".
    [Fact]
    public void A_chilling_hit_uses_the_silver_charm()
    {
        if (!ItemWorldPoe2.Ready) return;
        var charm = ItemWorldPoe2.Types.Values.First(t => t.Name == "Silver Charm");
        bool Used(int cold)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(charm, implicits: [new SavedMod(charm.Implicits![0].Hash, [1])]) with { InventoryId = 12, X = 2 }],
                monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
            (s.CharmTriggers, s.PlayerAilments) = (true, true);
            s.Tick(0.5);
            WornStats.Call(s, "PlayerHitTaken", 0, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777), 1, 1.0);
            IReadOnlyList<(Poe2DamageType, int)> parts = [(Poe2DamageType.Cold, cold)];
            WornStats.Set(s, "_playerHitParts", parts);
            WornStats.Set(s, "_playerHitRaw", parts);      // a chill counts the damage before the defences
            WornStats.Call(s, "AilmentsOnPlayer", 1.0);
            return s.CharmActive(2, 0, 1.1);
        }
        int life = ItemWorldPoe2.World([]).Sheet.MaximumLife;
        Assert.True(Used(life / 2));
        Assert.False(Used(1));       // under the least chill
    }

    // BuffDefinitions utility_charm_slow_immunity: "Your speed is unaffected by Slows." The slow itself, and what else it does, stays.
    [Theory]
    [InlineData("maim")]
    [InlineData("hinder")]
    [InlineData("chains")]
    public void A_slow_uses_the_silver_charm_and_does_not_slow_while_it_lasts(string slow)
    {
        if (!ItemWorldPoe2.Ready) return;
        var charm = ItemWorldPoe2.Types.Values.First(t => t.Name == "Silver Charm");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(charm, implicits: [new SavedMod(charm.Implicits![0].Hash, [1])]) with { InventoryId = 12, X = 2 }]);
        s.CharmTriggers = true;
        s.Tick(0.5);
        double speed = s.Walk.Speed;
        int Charges() => s.Flasks.Single().Item.Charges;
        int held = Charges();
        IEnumerable<byte[]> Slow(double at) => slow switch
        {
            "maim" => s.MaimPlayer(at),
            "hinder" => s.HinderPlayer(at, 30),
            _ => s.CursePlayer(InstanceSessionPoe2.TemporalChainsCurse, 30, [("action_speed_+%_final_from_temporal_chains", -30), ("buff_time_passed_+%_other_than_temporal_chains", 0)], at),
        };
        Slow(1).ToList();
        int left = Charges();
        Assert.True(left < held && s.CharmActive(2, 0, 1.1));
        double t = 1;
        for (; s.CharmActive(2, 0, t); t += 0.05)
        {
            s.Tick(t);
            Assert.Equal((0, 0), (s.PlayerActionSlow(t), s.PlayerMovementSlow(t)));
            Assert.Equal(speed, s.Walk.Speed, 3);
            if (slow == "maim") Assert.Equal(-15, WornStats.Call(s, "PlayerDebuffStat", "evasion_rating_+%"));
        }
        if (slow == "maim") Slow(t).ToList();     // its four seconds are hardly more than the charm's; put on again it is not a new one
        s.Tick(t);
        Assert.Equal(-30, s.PlayerActionSlow(t) + s.PlayerMovementSlow(t));
        Assert.Equal(speed * 0.7, s.Walk.Speed, 3);
        Assert.Equal(left, Charges());
    }

    // Fire of half the maximum life is the whole ailment threshold: 1 % for every 5 % of it is 20 %. It stays on a player for 4 s
    // (BaseFlammabilityDurationPlayer), so a second hit after 3 s adds to it and one after 5 s does not.
    [Fact]
    public void Flammability_stays_on_the_player_for_four_seconds()
    {
        Assert.True(ItemWorldPoe2.Ready);
        var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
        s.PlayerAilments = true;
        s.Tick(0.5);
        IReadOnlyList<(Poe2DamageType, int)> parts = [(Poe2DamageType.Fire, s.Sheet.MaximumLife / 2)];
        void Hit(double at)
        {
            WornStats.Call(s, "PlayerHitTaken", 0, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777), 1, at);
            WornStats.Set(s, "_playerHitParts", parts);
            WornStats.Set(s, "_playerHitRaw", parts);
            WornStats.Call(s, "AilmentsOnPlayer", at);
        }
        Hit(1);
        Assert.InRange(s.PlayerFlammability(4.9), 19.5, 20);
        Assert.Equal(0, s.PlayerFlammability(5.1));
        Hit(6);
        Hit(9);
        Assert.InRange(s.PlayerFlammability(9.5), 39, 40);
        Assert.InRange(s.PlayerFlammability(10.5), 19.5, 20);
    }

    // A base that is fire, cold, lightning or chaos in part: the total is the base's, and that part meets the resistance.
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_weapons_base_damage_has_the_types_its_implicit_says()
    {
        if (!ItemWorldPoe2.Ready) return;
        string[] types = ["fire", "cold", "lightning", "chaos"];
        var faults = new List<string>();
        int n = 0;
        foreach (var type in ItemWorldPoe2.Types.Values.Where(t => t.Weapon is not null && t.Id.Contains("/Four") && Item.CanSerialize(t.Components) && ItemWorldPoe2.RowOf(t) != 0xff))
            foreach (var mod in type.Implicits ?? [])
            {
                if (!mod.Stats.Any(s => s.Id.StartsWith("local_weapon_implicit_hidden_")) || type.ClassName is "TrapTool" or "Crossbow" or "Talisman") continue;
                int Of(string id) => mod.Stats.Where(s => s.Id == id).Sum(s => s.Max);
                var item = ItemWorldPoe2.Item(type, implicits: [new SavedMod(mod.Hash, [.. mod.Stats.Select(s => s.Max)])]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
                n++;
                foreach (string resisted in types)
                foreach (string end in new[] { "minimum", "maximum" })
                {
                    var s = ItemStatWeaponOnHitPoe2Tests.World([item], monsterStats: ($"base_{resisted}_damage_resistance_%", 50));
                    WornStats.Set(s, "_random", new ItemWorldPoe2.Always(end == "minimum" ? 0 : 0.999999));
                    int most = end == "minimum" ? type.Weapon!.MinimumDamage : type.Weapon!.MaximumDamage, hidden = types.Sum(t => Of($"local_weapon_implicit_hidden_%_base_damage_is_{t}"));
                    double Part(string t) => most * Of($"local_weapon_implicit_hidden_%_base_damage_is_{t}") / 100 + Of($"local_weapon_implicit_hidden_added_{end}_{t}_damage");
                    double expected = most * (100 - hidden) / 100 + types.Sum(t => Part(t) * (t == resisted ? 0.5 : 1));
                    int actual = ItemWorldPoe2.Attack(s, 1).Damage;
                    expected *= PlainAttackPoe2.Share(type, 100);     // the attack's, by the character's level
                    // Each type's end is rounded, the resisted one is rounded down.
                    if (Math.Abs(actual - expected) > 0.5 * (1 + types.Count(t => Part(t) > 0)) + 1) faults.Add($"{type.Name} against {resisted}, {end}: {actual} instead of {expected}");
                }
            }
        output.WriteLine($"{n} measured");
        Assert.True(faults.Count == 0, $"{faults.Count}: {string.Join("\n", faults.Take(20))}");
        Assert.True(n >= 20, $"only {n} measured");
    }
}
