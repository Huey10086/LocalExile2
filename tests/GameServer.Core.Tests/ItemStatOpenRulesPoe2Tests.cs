using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Stats of rare and desecrated items that stood open: what each does in play, by the client's numbers where it has them.</summary>
[Collection(SharedState.Name)]
public class ItemStatOpenRulesPoe2Tests : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;

    static InstanceSessionPoe2 World(IReadOnlyList<Poe2Monster> monsters, params (string Id, int Value)[] stats)
    {
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Plain("One Hand Mace")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }], monsters: monsters, roll: 0.5);
        foreach (var (id, value) in stats) s.BonusPlayerStats[id] = value;
        return s;
    }

    // A quarter of the slain one's 100 million, on the enemy within the two metres, not on the one beyond.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(40, 0)]
    [InlineData(60, 25_000_000)]
    public void The_slain_explode_for_a_quarter_of_their_life_as_chaos_by_the_chance(int chance, int lost)
    {
        if (Off) return;
        var s = World(ItemWorldPoe2.Dummies(null, (205, 200), (195, 200), (260, 200)), ("explode_enemies_for_25%_life_as_chaos_on_kill_chance_%", chance));
        int whole = s.MonsterLife(1);
        WornStats.SetMonsterLife(s, 0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        for (double t = 1.02; t < 3; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal((lost, 0), (whole - s.MonsterLife(1), whole - s.MonsterLife(2)));
    }

    // 0x1427d9940, 0x1427d9ab0: one sum with the part by the mana, on the 30 % of the buff, the rest cut off.
    [Theory]
    [InlineData(0, 30)]
    [InlineData(28, 38)]
    [InlineData(56, 46)]
    public void Unholy_Might_grows_by_its_magnitude(int magnitude, int chaos)
    {
        if (Off) return;
        Assert.Equal(30, InstanceSessionPoe2.UnholyMightPercent);
        var s = World(ItemWorldPoe2.Dummies(null, (205, 200)), ("have_unholy_might", 1), ("base_unholy_might_granted_magnitude_+%", magnitude));
        s.Tick(1);
        Assert.Equal(chaos, s.CombatStats(1).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_chaos"));
    }

    // Base 5 a use, divided by what both efficiencies say together.
    [Theory]
    [InlineData(0, 5)]
    [InlineData(25, 4)]
    [InlineData(60, 3)]
    public void A_use_costs_less_Rage_by_its_efficiency(int efficiency, int cost)
    {
        if (Off) return;
        var s = World([], ("natures_sustenance_added_rage_cost", 5), ("base_rage_cost_efficiency_+%", efficiency));
        Assert.Equal(cost, WornStats.Call(s, "AddedRageCost", Poe2StartingSkills.WeaponAttackId));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Corrupted_Blood_stays_off_a_player_who_cannot_have_it(int immune, bool bleeds)
    {
        if (Off) return;
        var s = World([], ("cannot_be_inflicted_by_corrupted_blood", immune));
        s.InflictPlayerBlood(100);
        Assert.Equal(bleeds ? 100 : 0, s.PlayerCorruptedBlood);
    }

    // A monster that regenerates 2 % a second for four seconds, with the debuff at half and at 60 %.
    [Theory]
    [InlineData(false, 0, 1)]
    [InlineData(true, 0, 0.5)]
    [InlineData(true, 20, 0.4)]
    public void Abyssal_Wasting_slows_a_monsters_regeneration_by_its_effect(bool wasted, int effect, double left)
    {
        if (Off) return;
        // The regeneration comes in steps, so what is left of it is measured against the same seconds without the debuff.
        Assert.Equal(left, Regained(wasted, effect) / Regained(false, 0), 0.001);
    }

    static Poe2Uniques.UniqueMod Rolled(string unique, string mod)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        Poe2UniqueJewels.Current = Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json"));
        return Poe2UniqueJewels.Current.RollsOf(unique).SelectMany(r => r.Mods).Single(m => m.Id == mod);
    }

    // Morior Invictus, "+12 to Spirit per Socket filled": with two and with four runes in its sockets, beside what the runes give.
    [Theory]
    [InlineData("UniqueSpiritPerSocketable1", "base_spirit_from_equipment")]
    [InlineData("UniqueMaximumLifePerSocketable1", "maximum_life_+%")]
    [InlineData("UniqueMaximumManaPerSocketable1", "maximum_mana_+%")]
    [InlineData("UniqueGlobalDefencesPerSocketable1", "global_armour_evasion_energy_shield_+%")]
    [InlineData("UniqueItemRarityPerSocketable1", "base_item_found_rarity_+%")]
    [InlineData("UniqueAllResistancesPerSocketable1", "base_resist_all_elements_%")]
    [InlineData("UniquePercentAllAttributesPerSocketable1", "all_attributes_+%")]
    [InlineData("UniqueBaseLifePerSocketable1", "base_maximum_life")]
    [InlineData("UniqueBaseManaPerSocketable1", "base_maximum_mana")]
    [InlineData("UniqueChaosResistancePerSocketable1", "base_chaos_damage_resistance_%")]
    [InlineData("UniqueAllAttributesPerSocketable1", "additional_all_attributes")]
    [InlineData("UniqueStunThresholdPerSocketable1", "stun_threshold_+")]
    [InlineData("UniqueLifeRegenerationPerSocketable1", "base_life_regeneration_rate_per_minute")]
    [InlineData("UniqueReducedExtraDamageFromCritsPerSocketable1", "base_self_critical_strike_multiplier_-%")]
    public void Morior_Invictus_gives_its_bonus_for_each_socket_filled(string id, string stat)
    {
        if (Off) return;
        var mod = Rolled("Morior Invictus", id);
        var unique = ItemWorldPoe2.Uniques.All.Single(u => u.Name == "Morior Invictus");
        uint rune = ItemWorldPoe2.Types.Values.Where(t => t.Socketable?.Type == "Rune").OrderBy(t => t.Row).First().Hash;
        int value = mod.Stats[0].Max;
        InstanceSessionPoe2 With(bool has, int filled) => ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Types[unique.Base], has ? [new SavedMod(mod.Hash, [value])] : [],
            unique: true, word: unique.Word, sockets: [.. Enumerable.Range(0, 4).Select(k => k < filled ? rune : 0u)]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }]);
        foreach (int filled in new[] { 0, 2, 4 })
        {
            var (with, without) = (With(true, filled), With(false, filled));
            Assert.Equal(value * filled, with.PlayerStatBag().GetValueOrDefault(stat) - without.PlayerStatBag().GetValueOrDefault(stat));
            if (stat == "base_maximum_life") Assert.Equal(value * filled, with.Sheet.MaximumLife - without.Sheet.MaximumLife);
        }
    }

    static InstanceSessionPoe2 Charmed(params SavedMod[] mods)
    {
        var rite = ItemWorldPoe2.Uniques.All.Single(u => u.Name == "Rite of Passage");
        var frozen = ItemWorldPoe2.Types.Values.First(t => t.Name == "Thawing Charm");
        var stunned = ItemWorldPoe2.Types.Values.First(t => t.Name == "Stone Charm");
        SavedMod[] Own(Poe2Items.ItemType t) => [.. (t.Implicits ?? []).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))];
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(frozen, mods, Own(frozen), unique: mods.Length > 0, word: mods.Length > 0 ? rite.Word : null) with { InventoryId = 12, X = 2 },
            ItemWorldPoe2.Item(stunned, [], Own(stunned)) with { InventoryId = 12, X = 3 }], roll: 0.2);
        (s.CharmTriggers, s.PlayerAilments) = (true, true);
        s.Tick(0.5);
        return s;
    }

    [Theory]
    [InlineData("Owl")]
    [InlineData("Serpent")]
    [InlineData("Primate")]
    [InlineData("Bear")]
    [InlineData("Boar")]
    [InlineData("Ox")]
    [InlineData("Wolf")]
    [InlineData("Stag")]
    [InlineData("Cat")]
    public void Rite_of_Passages_charm_calls_its_spirit_for_so_many_seconds(string spirit)
    {
        if (Off) return;
        var s = Charmed(new SavedMod(Rolled("Rite of Passage", $"UniqueCharm{spirit}Possess1").Hash, [12]));
        var before = s.CombatStats(0.9).ToDictionary();
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        Assert.Equal(spirit, s.PossessedBy);
        foreach (double at in new[] { 1.5, 12.9 })
        {
            s.Tick(at);
            foreach (var (stat, value) in InstanceSessionPoe2.SpiritsOfTheAzmeri[spirit]) Assert.Equal(value, s.CombatStats(at).GetValueOrDefault(stat) - before.GetValueOrDefault(stat));
        }
        s.Tick(13.1);
        Assert.Null(s.PossessedBy);
        foreach (var (stat, _) in InstanceSessionPoe2.SpiritsOfTheAzmeri[spirit]) Assert.Equal(before.GetValueOrDefault(stat), s.CombatStats(13.1).GetValueOrDefault(stat));
    }

    // Atziri's Soul Cores, each in the class it is made for; another one leaves some items as they are.
    [Theory]
    [InlineData("Atziri's Soul Core of Devotion", "Helmet")]
    [InlineData("Atziri's Soul Core of Vitality", "Body Armour")]
    [InlineData("Atziri's Soul Core of Alacrity", "Gloves")]
    [InlineData("Atziri's Soul Core of Inoculation", "Boots")]
    public void A_Vaal_Orb_always_changes_an_item_with_Atziris_Soul_Core(string core, string kind)
    {
        if (Off) return;
        var type = ItemWorldPoe2.Plain(kind);
        var guest = ItemWorldPoe2.Types.Values.Single(t => t.Name == core);
        var rune = ItemWorldPoe2.Types.Values.Where(t => t.Socketable?.Type == "Rune").OrderBy(t => t.Row).First();
        int Unchanged(Poe2Items.ItemType socketed)
        {
            int same = 0;
            var item = Poe2Items.Create(type, random: new Random(1)) with { ItemLevel = 80, Rarity = ItemRarity.Rare };
            item = item with { Sockets = [new ItemSocket(default, Poe2Items.Create(socketed, random: new Random(1)))] };
            while (item.Mods.Count(m => m.Section == ModSection.Explicit) < 4) item = item with { Mods = [.. item.Mods, ItemWorldPoe2.Mods.RollAffix(item, type, new Random(item.Mods.Count))!] };
            string Told(Item i) => $"{i.Quality} {i.Sockets.Count} " + string.Join(" ", i.Mods.Select(m => m.Hash + ":" + string.Join("/", m.Values)));
            for (int seed = 0; seed < 100; seed++)
            {
                var context = new Poe2Crafting.Context(ItemWorldPoe2.Mods, new Random(seed)) { TypeByHash = hash => ItemWorldPoe2.Types.Values.FirstOrDefault(t => t.Hash == hash) };
                var made = Poe2Crafting.Corrupt(item, type, context)!.Item;
                Assert.True(made.Corrupted);
                if (Told(made) == Told(item)) same++;
            }
            return same;
        }
        Assert.Equal(0, Unchanged(guest));
        Assert.InRange(Unchanged(rune), 10, 60);
    }

    // Heart of the Well; the roll is 20.
    [Theory]
    [InlineData(0, false)]
    [InlineData(20, false)]
    [InlineData(21, true)]
    public void A_charm_may_use_another_without_its_charges(int chance, bool other)
    {
        if (Off) return;
        var s = Charmed();
        s.BonusPlayerStats["charms_%_chance_on_use_to_use_another_charm_without_consuming_charges"] = chance;
        int Charges(byte x) => s.Flasks.Single(e => e.X == x).Item.Charges;
        var (first, second) = (Charges(2), Charges(3));
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        Assert.Equal((true, other), (s.CharmActive(2, 0, 1.1), s.CharmActive(3, 0, 1.1)));
        Assert.True(Charges(2) < first);
        Assert.Equal(second, Charges(3));
    }

    // Heart of the Well, "15% of Leech is Instant": of 1000 leeched so much comes with the next tick, the rest over the second.
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(100)]
    public void A_part_of_leech_is_instant(int percent)
    {
        if (Off) return;
        var s = World([], ("leech_%_is_instant", percent));
        WornStats.Set(s, "_maximumLife", 20_000);
        s.SetPools(life: 5_000);
        s.Tick(1);
        int before = s.PlayerLife;
        foreach (var _ in (IEnumerable)WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 1000.0, false, 0)!) { }
        s.Tick(1.001);
        Assert.InRange(s.PlayerLife - before, percent * 10, percent * 10 + 3);
        Assert.Equal(1000 - percent * 10, s.LeechLeft.Life, 2.0);
    }

    static double Regained(bool wasted, int effect)
    {
        IReadOnlyList<Poe2Monster> foes = [.. ItemWorldPoe2.Dummies(null, (260, 200)).Select(m => m with { Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["life_regeneration_rate_per_minute_%"] = 120 }) })];
        var s = World(foes, ("abyssal_wasting_on_hit", wasted ? 1 : 0), ("abyssal_wasting_effect_+%", effect));
        s.Tick(1);
        int whole = s.MonsterLife(0);
        WornStats.SetMonsterLife(s, 0, whole / 2);
        foreach (var _ in (IEnumerable)WornStats.Call(s, "UniqueAfterHit", 0, 100, true, 0u, 1.0)!) { }
        for (double t = 1; t <= 5; t += 1 / 30.0) s.Tick(t);
        double regained = (s.MonsterLife(0) - whole / 2) / (double)whole;
        Assert.InRange(regained, 0.02, 0.08);
        return regained;
    }
}
