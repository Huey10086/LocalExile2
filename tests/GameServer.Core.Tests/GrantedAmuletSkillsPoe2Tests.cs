using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Jewellery = GameServer.Core.Tests.UniqueJewelleryPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The skills of unique amulets and belts that no gem has (InstanceSessionPoe2.AmuletSkills.cs), each used through its item.</summary>
[Collection(SharedState.Name)]
public class GrantedAmuletSkillsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static readonly uint OnAmulet = InstanceSessionPoe2.ModSkillId(Poe2Equipment.AmuletRow);

    static SavedItem Unique(string name, int itemLevel, params SavedMod[] mods)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var unique = ItemWorldPoe2.Uniques.ByName(name)!;
        var type = ItemWorldPoe2.Types[unique.Base];
        return ItemWorldPoe2.Item(type, mods, unique: true, word: unique.Word) with { ItemLevel = (byte)itemLevel, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    // Modifiers that only a unique has are not in the general table.
    static SavedMod Grants(string id)
    {
        var mod = ItemWorldPoe2.Uniques.All.SelectMany(u => u.Mods).First(m => m.Id == id);
        return new(mod.Hash, [.. mod.Stats.Select(x => x.Max)]);
    }

    // The attacks stay withheld until the real client has seen them (ItemAttacks).
    static Restored Opened()
    {
        var before = InstanceSessionPoe2.UntriedDefault;
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("all");
        return new(() => InstanceSessionPoe2.UntriedDefault = before);
    }

    sealed class Restored(Action back) : IDisposable { public void Dispose() => back(); }

    static InstanceSessionPoe2 World(params SavedItem[] items)
    {
        var s = ItemWorldPoe2.World(items, CharacterClass.Sorceress, ItemWorldPoe2.Dummies(null, (215, 200), (260, 200)), roll: 0.5);
        s.DebuffRandom = new ItemWorldPoe2.Always(0.5);
        s.Tick(0.5);
        return s;
    }

    static void Cast(InstanceSessionPoe2 s, double at) => s.Handle(PresetWorldPoe2.UseOn(OnAmulet, s.MonsterId(0), 215, 200), at);
    static void Release(InstanceSessionPoe2 s, double at) => s.Handle(Convert.FromHexString("01AC00"), at);
    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t <= to + 1e-9; t += 1 / 60.0) s.Tick(t); }

    // Item level 1 gives gem level 1 (300 %), 35 level 9 (340 %): self_sacrifice_recover_%_of_sacrificed_life_as_energy_shield.
    [Theory]
    [InlineData(1, 300)]
    [InlineData(35, 340)]
    public void Self_sacrifice_gives_a_fifth_of_the_life_for_energy_shield(int itemLevel, int percent)
    {
        if (Off) return;
        var s = World(Unique("Ligurium Talisman", itemLevel, Grants("UniqueGrantsSkillLiguriumSelfSacrifice1")));
        WornStats.Set(s, "_maximumEnergyShield", 5000);     // room for all of it
        WornStats.Set(s, "_lastHitAt", 100.0);     // no recharge beside it
        WornStats.Set(s, "_playerEnergyShield", 0);
        int most = s.PlayerLife, lost = most * 20 / 100;
        Cast(s, 1);
        Release(s, 1.01);
        double at = 1;
        while (s.PlayerLife == most && at < 4) s.Tick(at += 1 / 60.0);
        Assert.Equal(most - lost, s.PlayerLife);
        int from = s.PlayerEnergyShield;
        Run(s, at, at + 2);
        Assert.InRange(s.PlayerEnergyShield - from, lost * percent / 200.0 - 2, lost * percent / 200.0 + 2);
        Run(s, at + 2, at + 3.9);
        Assert.InRange(s.PlayerEnergyShield - from, lost * percent / 100.0 * 0.97 - 2, lost * percent / 100.0);
    }

    // The animals' attacks of the three amulets: they ask for a talisman in hand (gems.json: weapon class 26),
    // turn the player into the animal and hit, and go with the amulet.
    [Theory]
    [InlineData("Nighthowl", "UniqueWerewolfShred1", Poe2ShapeShiftForm.Wolf)]
    [InlineData("Dreadroar", "UniqueBearMaul1", Poe2ShapeShiftForm.Bear)]
    [InlineData("Fellflight", "UniqueWyvernRend1", Poe2ShapeShiftForm.Wyvern)]
    public void An_animals_attack_of_an_amulet_turns_the_player_and_hits(string name, string mod, Poe2ShapeShiftForm form)
    {
        if (Off) return;
        using var opened = Opened();
        var hand = ItemWorldPoe2.Types.Values.Where(t => t.Wieldable == 26 && Poe2Items.IsGeneralGearBase(t)).MinBy(t => t.Row)!;
        var talisman = ItemWorldPoe2.Item(hand, []) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(hand)) };
        var s = World(Unique(name, 60, Grants(mod)), talisman);
        // Neither the mod nor the skill has ignore_talisman_inherent_form_restriction: the talisman has to be of the form.
        s.Handle([0x03, 0x23, 0x00, 0, (byte)(form == Poe2ShapeShiftForm.Bear ? 0 : form == Poe2ShapeShiftForm.Wolf ? 1 : 2)], 0.9);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        int life = s.MonsterLife(0);
        Cast(s, 1);
        Release(s, 1.01);
        Run(s, 1, 3);
        Assert.Equal(form, s.Form);
        Assert.True(s.MonsterLife(0) < life);

        var bare = World(Unique(name, 60, Grants(mod)), talisman);
        ItemWorldPoe2.TakeOff(bare, Poe2Equipment.AmuletRow, 0.6);
        life = bare.MonsterLife(0);
        Cast(bare, 1);
        Release(bare, 1.01);
        Run(bare, 1, 3);
        Assert.Equal((Poe2ShapeShiftForm.Human, life), (bare.Form, bare.MonsterLife(0)));
    }

    // Soaring Midnight's shield pierces and flies back through all it struck (projectiles_return, returning_projectiles_always_pierce).
    [Theory]
    [InlineData("Siegebreaker", "UniqueGrantsSkillBunkerbuster1", Poe2Equipment.BeltRow, 1)]
    [InlineData("Nightfall", "UniqueSoaringMidnightSkill1", Poe2Equipment.Offhand1Row, 2)]
    public void A_belts_and_a_shields_skill_hits_and_goes_with_the_item(string name, string mod, byte row, int hits)
    {
        if (Off) return;
        using var opened = Opened();
        int Hits(bool off)
        {
            var s = World(Unique(name, 80, Grants(mod)));
            if (off) ItemWorldPoe2.TakeOff(s, row, 0.6);
            int life = s.MonsterLife(0), count = 0;
            s.Handle(PresetWorldPoe2.UseOn(InstanceSessionPoe2.ModSkillId(row), s.MonsterId(0), 215, 200), 1);
            Release(s, 1.01);
            for (double t = 1; t < 6; t += 1 / 60.0)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < life) count++;
                life = s.MonsterLife(0);
            }
            return count;
        }
        Assert.Equal(hits, Hits(false));
        Assert.Equal(0, Hits(true));
    }

    [Fact]
    public void Self_sacrifice_leaves_one_life()
    {
        if (Off) return;
        var s = World(Unique("Ligurium Talisman", 35, Grants("UniqueGrantsSkillLiguriumSelfSacrifice1")));
        s.SetPools(life: 3);
        Cast(s, 1);
        Release(s, 1.01);
        Run(s, 1, 2.2);
        Assert.Equal(1, s.PlayerLife);
    }

    [Fact]
    public void Empower_medallion_raises_the_amulets_bonuses_by_half_a_stage()
    {
        if (Off) return;
        const string Critical = "critical_strike_chance_+%";
        var s = World(Unique("Rondel of Fragility", 14, Grants("UniqueGrantsEmpoweredMedallion1"), Grants("UniqueCriticalStrikeChance10")));
        int Now(double at) => s.CombatStats(at).GetValueOrDefault(Critical);
        int plain = Now(0.9);
        Assert.Equal(15, plain);     // its own line at the most
        var seen = new List<int>();
        Cast(s, 1);
        double t = 1;
        for (; t < 6; t += 1 / 60.0)
        {
            s.Tick(t);
            if (Now(t) - plain is var more && (seen.Count == 0 || seen[^1] != more)) seen.Add(more);
        }
        Release(s, t);
        Assert.Equal([0, 7, 15, 22, 30], seen);     // 50 % of 15 a stage in whole points, four stages at most
        Run(s, t, t + 7);
        Assert.Equal(plain + 30, Now(t + 7));
        Run(s, t + 7, t + 9);
        Assert.Equal(plain, Now(t + 9));
    }

    [Fact]
    public void Blazing_glare_answers_a_hit_and_blinds_once_a_second()
    {
        if (Off) return;
        using var opened = Opened();
        (int Near, int Far, bool Blind) Hit(InstanceSessionPoe2 s, double at)
        {
            int near = s.MonsterLife(0), far = s.MonsterLife(1);
            Assert.True(Jewellery.Struck(s, at, 5, 5) > 0);
            s.Tick(at + 0.02);
            return (near - s.MonsterLife(0), far - s.MonsterLife(1), s.MonsterBlinded(0, at + 0.02));
        }
        var with = World(Unique("Solerai's Radiance", 45, Grants("UniqueGrantsBlazingGlareSkill1")));
        var first = Hit(with, 1);
        Assert.True(first.Near > 0);
        Assert.Equal((0, true), (first.Far, first.Blind));
        Assert.True(Hit(with, 1.5).Near == 0);      // cooldown 1 s
        Assert.True(Hit(with, 2.2).Near > 0);
        Assert.Equal((0, 0, false), Hit(World(Unique("Solerai's Radiance", 45)), 1));
    }

    // Gem level 1: 57 or so energy shield, 15 % of spell damage as cold for 10 seconds, four moonbeams (GrantedEffectStatSetsPerLevel 23013, 25216).
    [Fact]
    public void Blessing_of_lunaris_costs_energy_shield_and_calls_moonbeams_on_a_cold_spells_hit()
    {
        if (Off) return;
        using var opened = Opened();
        const string Gain = "non_skill_base_all_damage_%_to_gain_as_cold_with_spells";
        var item = Unique("The Everlasting Gaze", 1, Grants("UniqueGrantsBlessingOfLunaris1"));
        var s = World(item);
        int cost = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == InstanceSessionPoe2.BlessingEffect).At(1)!.Combat!.EnergyShield;
        Assert.True(cost > 0);
        WornStats.Set(s, "_playerEnergyShield", cost - 1);
        Cast(s, 1);
        Release(s, 1.01);
        Run(s, 1, 2.5);
        Assert.Equal(0, s.CombatStats(2.5).GetValueOrDefault(Gain));     // too little of it: no use
        WornStats.Set(s, "_playerEnergyShield", cost);
        Cast(s, 3);
        Assert.Equal(0, s.PlayerEnergyShield);
        Release(s, 3.01);
        Run(s, 3, 4.5);
        Assert.Equal(15, s.CombatStats(4.5).GetValueOrDefault(Gain));
        int near = s.MonsterLife(0);
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "CallMoonbeams", 0, 0u, 4.6)!) { }
        Run(s, 4.6, 5.5);
        Assert.Equal(near, s.MonsterLife(0));
        var falls = new List<double>();
        for (double t = 5.5; t < 9; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < near) { falls.Add(t - 4.6); near = s.MonsterLife(0); }
        }
        Assert.Equal(3, falls.Count);     // one of the four falls on the other enemy
        Assert.InRange(falls[0], 0.95, 0.97);
        Run(s, 9, 15);
        Assert.Equal(0, s.CombatStats(15).GetValueOrDefault(Gain));
    }
}
