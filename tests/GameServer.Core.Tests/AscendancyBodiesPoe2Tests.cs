using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ascendancy nodes about the character itself: armour, evasion, Spirit, attributes, leech, banners, flasks and charms.
/// Each in play with the node and without it.</summary>
public class AscendancyBodiesPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    static Bench.Scene Of(params (string Stat, int Value)[] stats) => new("made", stats.ToDictionary(s => s.Stat, s => s.Value));

    static (InstanceSessionPoe2 Session, double At) Enter(Bench.Scene scene, params int[] nodes)
    {
        var (s, t) = Bench.Enter(scene, null, null, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    // What one unavoidable hit of a type takes of the pools together.
    static int Taken(InstanceSessionPoe2 s, int raw, Poe2DamageType type, double at)
    {
        WornStats.Set(s, "_playerHitKind", new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()));
        int before = s.PlayerLife + s.PlayerEnergyShield;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(raw, raw, 1000, 7, 21391, 26777), at, 0, false);
        return before - s.PlayerLife - s.PlayerEnergyShield;
    }

    static double Left(double armour, double raw) => 1 - armour / (armour + 10 * raw);

    [Fact]
    public void Sacred_Rituals_adds_three_fifths_of_the_energy_shield_to_the_armour_of_a_physical_hit()
    {
        if (!Ready) return;
        var scene = Of(("base_maximum_energy_shield", 5000), ("base_maximum_life", 5000), ("base_physical_damage_reduction_rating", 1000));
        var ((plain, t), (with, _)) = (Enter(scene), Enter(scene, 56857));
        int shield = with.PlayerEnergyShield;
        double armour = with.PlayerArmour(t);
        Assert.Equal(plain.PlayerArmour(t), armour);
        Assert.Equal(1000 * Left(armour, 1000), Taken(plain, 1000, Poe2DamageType.Physical, t), 1.01);
        Assert.Equal(1000 * Left(armour + shield * 0.6, 1000), Taken(with, 1000, Poe2DamageType.Physical, t), 1.01);
    }

    [Fact]
    public void Protect_me_from_Harm_counts_a_quarter_less_evasion_as_armour_too()
    {
        if (!Ready) return;
        var scene = Of(("base_maximum_life", 5000), ("base_physical_damage_reduction_rating", 1000), ("base_evasion_rating", 4000));
        var ((plain, t), (with, _)) = (Enter(scene), Enter(scene, 65173));
        Assert.Equal(plain.PlayerEvasion(t) * 0.75, with.PlayerEvasion(t), 1.01);
        Assert.Equal(1000 * Left(plain.PlayerArmour(t), 1000), Taken(plain, 1000, Poe2DamageType.Physical, t), 1.01);
        Assert.Equal(1000 * Left(with.PlayerArmour(t) + with.PlayerEvasion(t), 1000), Taken(with, 1000, Poe2DamageType.Physical, t), 1.01);
    }

    [Theory]
    [InlineData(Poe2DamageType.Physical, false)]
    [InlineData(Poe2DamageType.Fire, true)]
    [InlineData(Poe2DamageType.Cold, true)]
    [InlineData(Poe2DamageType.Lightning, true)]
    [InlineData(Poe2DamageType.Chaos, false)]
    public void Sustainable_Practices_takes_elemental_hits_with_three_fifths_of_the_evasion(Poe2DamageType type, bool elemental)
    {
        if (!Ready) return;
        // As a brute's own hit, whose types the session reads itself.
        double Hit(params int[] nodes)
        {
            var scene = Of(("base_maximum_life", 5000), ("base_evasion_rating", 4000)) with { Foe = new Bench.Foe(1000, type, SwingMs: 3000) };
            var (s, t) = Enter(scene, nodes);
            for (double end = t + 200; t < end; )
            {
                int before = s.PlayerLife + s.PlayerEnergyShield;
                t = Bench.Play(s, t, t + 1 / 30.0);
                if (before - s.PlayerLife - s.PlayerEnergyShield is > 100 and var lost) return lost;
            }
            return double.NaN;
        }
        double evasion = Enter(Of(("base_evasion_rating", 4000)), 40) is var (w, at) ? w.PlayerEvasion(at) : 0;
        double plain = Hit(), with = Hit(40);
        Assert.Equal(elemental ? plain * Left(evasion * 0.6, 1000) : plain, with, 1.51);
    }

    [Fact]
    public void Enhanced_Effectiveness_doubles_what_a_fifth_less_attributes_give()
    {
        if (!Ready) return;
        var (plain, with) = (Enter(Bench.Plain).Session.Sheet, Enter(Bench.Plain, 58591).Session.Sheet);
        Assert.Equal(plain.Strength * 0.8, with.Strength, 1.0);
        Assert.Equal(plain.Dexterity * 0.8, with.Dexterity, 1.0);
        Assert.Equal(plain.Intelligence * 0.8, with.Intelligence, 1.0);
        // "2 Life for each Strength, 2 Mana for each Intelligence" (KeywordPopups).
        Assert.Equal(plain.MaximumLife - 2 * plain.Strength + 4 * with.Strength, with.MaximumLife, 1.01);
        Assert.Equal(plain.MaximumMana - 2 * plain.Intelligence + 4 * with.Intelligence, with.MaximumMana, 1.01);
    }

    [Fact]
    public void Sacred_Flow_gives_forty_spirit_for_each_empty_charm_slot()
    {
        if (!Ready) return;
        var scene = Of(("num_charm_slots", 2));
        var ((plain, _), (with, _)) = (Enter(scene), Enter(scene, 16204));
        int slots = Convert.ToInt32(WornStats.Call(with, "CharmSlots")), empty = slots - with.Flasks.Count(f => f.X >= 2);
        Assert.InRange(empty, 1, 6);
        Assert.Equal(plain.Sheet.Spirit + 40 * empty, with.Sheet.Spirit);
    }

    static SavedItem Worn(byte row, string type, params (string Mod, int Value)[] mods) => new(row + 1u, 0, 0, PresetWorldPoe2.Items[type].Hash, 1,
        Rarity: (byte)(mods.Length == 0 ? ItemRarity.Normal : ItemRarity.Magic), RequiredLevel: 1,
        Mods: mods.Length == 0 ? null : [.. mods.Select(m => new SavedMod(PresetWorldPoe2.Mods.Mods.First(x => x.Id == m.Mod).Hash, [m.Value]))]);

    [Fact]
    public void Lead_me_through_Grace_takes_spirit_from_the_body_armour_only()
    {
        if (!Ready) return;
        // A vest and an amulet with 30 Spirit of its own.
        var mod = PresetWorldPoe2.Mods.Mods.First(m => m.Id == "IncreasedSpirit1");
        var vest = PresetWorldPoe2.Items["Metadata/Items/Armours/BodyArmours/FourBodyDexInt3"];
        SavedItem[] items = [Worn(Poe2Equipment.BodyArmourRow, vest.Id), Worn(Poe2Equipment.AmuletRow, "Metadata/Items/Amulets/FourAmulet1", (mod.Id, 30))];
        int Spirit(int[] nodes, params SavedItem[] worn)
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Monk, nodes, 90, items: worn);
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;   // the vest gives nothing to one who cannot wear it
            WornStats.Call(s, "ForgetCombatStats");
            return s.Sheet.Spirit;
        }
        int bare = Spirit([]);
        Assert.Equal(bare + 30, Spirit([], items));
        var own = PresetWorldPoe2.WithTree(CharacterClass.Monk, [], 90, items: items);
        var worn = own.Worn[Poe2Equipment.BodyArmourRow][0].Item;
        var defences = Poe2ItemProperties.Defences(worn, vest, PresetWorldPoe2.Mods, Poe2Uniques.Current, null);
        Assert.True(defences.Evasion >= 20 && defences.EnergyShield >= 8, $"{defences}");
        Assert.Equal(bare + defences.Evasion / 20 + defences.EnergyShield / 8, Spirit([8143], items));
    }

    // Leech of a tenth of a mace's hits, with these added damages: under the 40,000 of a hit that leech counts, by the attack's share.
    static double Leeched(int[] nodes, params string[] added)
    {
        List<(string, int)> stats = [("base_life_leech_from_physical_attack_damage_permyriad", 1000), ("base_mana_leech_from_physical_attack_damage_permyriad", 0), ("critical_strike_chance_+%", -1000)];
        foreach (string type in added.Distinct())
            foreach (string end in new[] { "minimum", "maximum" }) stats.Add(($"attack_{end}_added_{type}_damage", (int)(20_000 / PlainAttackPoe2.Grown) * added.Count(a => a == type)));
        return Bench.Strike(Of([.. stats]) with { Weapon = Bench.BaseOf(5), Before = (s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 2); return t; } }, null, null, after: 0.05, nodes: [.. nodes.Select(n => (ushort)n)]).Session.LeechLeft.Life;
    }

    [Theory]
    [InlineData(25781, "chaos", true)]
    [InlineData(25781, "fire", false)]
    [InlineData(3065, "fire", true)]
    [InlineData(3065, "cold", true)]
    [InlineData(3065, "lightning", true)]
    [InlineData(3065, "chaos", false)]
    [InlineData(1718, "fire", true)]
    [InlineData(1718, "cold", false)]
    public void Life_leeches_from_the_damage_the_node_names(int node, string type, bool counts)
    {
        if (!Ready) return;
        double physical = Leeched([], "physical");
        Assert.True(physical > 100);
        Assert.Equal(physical, Leeched([], "physical", type), 1.01);                                                             // without the node only the physical part
        Assert.Equal(counts ? Leeched([], "physical", "physical") : physical, Leeched([node], "physical", type), physical * 0.003);
    }

    [Theory]
    [InlineData(30474, 1.15, 1)]
    [InlineData(42845, 1.16, 1)]
    [InlineData(3731, 1, 1.25)]
    public void Banner_nodes_widen_and_lengthen_the_banner(int node, double area, double time)
    {
        if (!Ready) return;
        (double Radius, double Seconds) Placed(params int[] nodes)
        {
            var (s, t) = Enter(Bench.Scenes["with War Banner"] with { Targets = [new Bench.Target(Rarity: MonsterRarity.Unique)] }, nodes);
            for (int k = 0; k < 12; k++) { WornStats.Call(s, "GainGlory", 0, t); t = Bench.Play(s, t, t + 0.5); }
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), t);
            for (double end = t + 3; t < end && s.WarBanner is null;) t = Bench.Play(s, t, t + 0.01);
            return s.WarBanner is { } b ? (b.Radius, b.Until - t) : default;
        }
        var (plain, with) = (Placed(), Placed(node));
        Assert.True(plain is { Radius: > 0, Seconds: > 0 });
        Assert.Equal(Math.Sqrt(area), with.Radius / plain.Radius, 0.02);
        Assert.Equal(time, with.Seconds / plain.Seconds, 0.01);
    }

    [Theory]
    [InlineData(37972, 1.15)]
    [InlineData(60859, 1.15)]
    [InlineData(4891, 1.2)]
    public void Charm_nodes_give_more_charges_a_kill(int node, double more)
    {
        if (!Ready) return;
        // The whole charges an empty charm has after forty kills of half a charge each.
        int Gained(params int[] nodes)
        {
            var charm = PresetWorldPoe2.Items["Metadata/Items/Flasks/FourCharm1"];
            var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, nodes, 90, monsters: [new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents))], items: [new SavedItem(InstanceFlasksPoe2.FlaskInventoryId, 2, 0, charm.Hash, 1)]);
            var bar = (Poe2Inventory)typeof(InstanceSessionPoe2).GetField("_flasks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            var entry = s.Flasks.Single(f => f.X == 2);
            Assert.NotNull(bar.Replace(entry.Id, entry.Item with { Charges = 0 }));
            for (int k = 0; k < 40; k++) WornStats.Call(s, "KillRewards", 0, 1.0 + k);
            return s.Flasks.Single(f => f.X == 2).Item.Charges;
        }
        Assert.Equal(20, Gained());
        Assert.Equal((int)Math.Round(20 * more), Gained(node));
    }

    [Fact]
    public void Intricate_Sigils_opens_another_charm_slot()
    {
        if (!Ready) return;
        int Slots(params int[] nodes) => Convert.ToInt32(WornStats.Call(Enter(Of(("num_charm_slots", 1)), nodes).Session, "CharmSlots"));
        Assert.Equal(Slots() + 1, Slots(4891));
    }

    [Fact]
    public void Druidic_Champion_raises_spells_by_a_percent_for_two_rage()
    {
        if (!Ready) return;
        double Hit(int rage, params int[] nodes) => Bench.Strike(Of(("spell_minimum_added_fire_damage", 10_000), ("spell_maximum_added_fire_damage", 10_000), ("critical_strike_chance_+%", -1000))
            with { Before = (s, t) => { if (rage > 0) s.GainRageNow(rage, t); return t; } }, null, "FireballPlayer", nodes: [.. nodes.Select(n => (ushort)n)]).Hit;
        Assert.Equal(Hit(0), Hit(0, 56933));
        Assert.Equal(1.10, Hit(20, 56933) / Hit(20), 0.001);
        Assert.Equal(1.05, Hit(11, 56933) / Hit(11), 0.001);
    }

    [Fact]
    public void Enduring_Elixirs_keeps_a_life_flask_running_at_full_life()
    {
        if (!Ready) return;
        // What the flask gives back in the second after half the life was lost, itself used with only `missing` life missing.
        double Back(int? missing, params int[] nodes)
        {
            var (s, t) = Enter(Of(("base_maximum_life", 5000)), nodes);
            if (missing is int few) s.SetPools(life: s.Sheet.MaximumLife - few);
            else s.SetPools(life: s.Sheet.MaximumLife / 2);
            s.Handle(Convert.FromHexString("008C0000000000"), t);
            t = Bench.Play(s, t, t + 1);
            if (missing is not null) Assert.Equal(s.Sheet.MaximumLife, s.PlayerLife);      // full again after the first moment
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            int before = s.PlayerLife;
            Bench.Play(s, t, t + 1);
            return s.PlayerLife - before;
        }
        double running = Back(null);
        Assert.True(running > 5);
        Assert.Equal(0, Back(5));
        Assert.Equal(running, Back(5, 41619), 1.01);
    }

    [Fact]
    public void Whoever_Pays_Best_gives_banners_five_glory_a_second_and_twice_the_store()
    {
        if (!Ready) return;
        var ((plain, t), (with, _)) = (Enter(Bench.Scenes["with War Banner"]), Enter(Bench.Scenes["with War Banner"], 10371));
        double had = with.Glory;
        double at = Bench.Play(with, t, t + 4);
        Bench.Play(plain, t, t + 4);
        Assert.Equal((0, had + 20), (plain.Glory, with.Glory));
        at = Bench.Play(with, at, at + 50);
        Assert.Equal(200, with.Glory);
        with.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
        for (double end = at + 0.9; at < end && with.WarBanner is null;) at = Bench.Play(with, at, at + 0.01);
        Assert.NotNull(with.WarBanner);
        Assert.InRange(with.Glory, 100, 105);           // one use costs what it did
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Vaal_Artefacts_aggravates_bleeding_at_one_attack_hit_in_ten()
    {
        if (!Ready) return;
        // A target that stands still bleeds as one that moves once it is aggravated.
        int Aggravated(params int[] nodes) => Enumerable.Range(0, 100).Count(roll =>
        {
            var (s, t) = Enter(Bench.Scenes["a bleeding target, with a mace"], nodes);
            s.ChargeRandom = new Rolls(roll);
            WornStats.Call(s, "RollAggravation", 0);
            var dots = (System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_spellDots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            return dots.Cast<object>().Any(d => (string)d.GetType().GetField("Key")!.GetValue(d)! == "bleeding" && (bool)d.GetType().GetField("Aggravated")!.GetValue(d)!);
        });
        Assert.Equal(0, Aggravated());
        Assert.Equal(10, Aggravated(1718));
    }

    sealed class Rolls(int roll) : SteadyRandom(1) { public override int Next(int b) => roll; }

    [Fact]
    public void Vaal_Artefacts_lowers_what_weapons_ask_by_three_tenths()
    {
        if (!Ready) return;
        // The heaviest mace, and the least strength with which it may be held.
        var mace = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();
        var item = Poe2Items.Create(mace) with { RequiredLevel = 1 };
        bool Holds(int strength, params int[] nodes)
        {
            var (s, _) = Enter(Of(("base_strength", strength)), nodes);
            return (bool)WornStats.Call(s, "MeetsRequirements", item, mace, s.PassiveStatBag(), Poe2Equipment.Weapon1Row)!;
        }
        int Least(params int[] nodes)
        {
            int no = -1, yes = 400;
            while (yes - no > 1) { int at = (no + yes) / 2; if (Holds(at, nodes)) yes = at; else no = at; }
            return yes;
        }
        int own = Enter(Bench.Plain).Session.Sheet.Strength;
        double plain = own + Least(), with = own + Least(1718);
        Assert.True(plain > own + 1);
        Assert.Equal(plain * 0.7, with, 1.01);
    }
}
