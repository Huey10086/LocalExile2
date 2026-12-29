using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skills that the Conquerors' modifiers trigger (InstanceSessionPoe2.ConquerorTriggers.cs): what sets each off, its damage beside the
/// weapon's own hit, its cooldown and what it costs, each also without the modifier.</summary>
[Collection(SharedState.Name)]
public class ConquerorTriggersPoe2Tests : SharedState
{
    // No client has seen them: closed unless Game_POE2_UNTRIED names them; these tests open them.
    public ConquerorTriggersPoe2Tests() => InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(",", InstanceSessionPoe2.ItemSkillsUnseen));

    static bool Off => !ItemWorldPoe2.Ready || ItemWorldPoe2.Mods.ById(Ice) is null;

    const string Ice = "ConquerorsGrantsTriggerIceFragmentsOnHitVsFrozenEnemy1", Flesh = "ConquerorsGrantsTriggerFleshChunksOnKill1",
        Blade = "ConquerorsGrantsTriggerImpalingBladeOnHeavyStun1", Discharge = "ConquerorsGrantsTriggerElementalDischargeOnConsumeIgnite1",
        Pustule = "ConquerorsGrantsTriggerToxicPustuleOnPoison1", Growth = "ConquerorsGrantsTriggerAcceleratedGrowthOnDrench1",
        Engulf = "ConquerorsDaggerEngulfInDarknessChaosSkills1", Beam = "ConquerorsGrantsSpendPowerChargeToTriggerMoonbeamOnHit1",
        Crater = "ConquerorsGrantsSpendEnduranceChargeToTriggerCraterOnSlamLanding1", Decompose = "ConquerorsBootsDecompose1";

    // The modifier on a plain item of the class, at item level 90: skills of level 20. Every roll of damage is the middle one, nothing is critical.
    static InstanceSessionPoe2 World(string? mod, string className, IReadOnlyList<(int X, int Y)> at, string? gem = null)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var type = ItemWorldPoe2.Plain(className);
        var item = ItemWorldPoe2.Item(type, mod is null ? [] : [mod == Decompose ? ItemWorldPoe2.Mod(mod, 1, 0) : ItemWorldPoe2.Mod(mod, 1)]) with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
        var s = ItemWorldPoe2.World([item], monsters: ItemWorldPoe2.Dummies(null, [.. at]), roll: 0.5,
            gems: gem is null ? null : [new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == gem).Hash, 20, 0)]);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.TriggerRandom = new ItemWorldPoe2.Always(0.2);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.9);
        return s;
    }

    static double Run(InstanceSessionPoe2 s, double from, double to) { double t = from; for (; t < to; t += 0.01) s.Tick(t); return t; }

    // The hit of the weapon alone, which the skills' shares are of: its own attack deals more at level 100.
    static double Plain(string className) => ItemWorldPoe2.Attack(World(null, className, [(205, 200)]), 1).Damage / PlainAttackPoe2.Share(ItemWorldPoe2.Plain(className), 100);

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);

    static double Share(string effect) => 1 + Gem(effect).At(20)!.Combat!.Sets![0].Multiplier / 10000.0;

    static void Close(double expected, int actual) => Assert.InRange(actual, expected * 0.98 - 2, expected * 1.02 + 2);

    [Fact]
    public void Ice_Fragments_come_from_a_hit_on_a_frozen_enemy()
    {
        if (Off) return;
        double plain = Plain("Warstaff");
        foreach (var (mod, frozen) in new[] { (Ice, true), (Ice, false), (null, true) })
        {
            var s = World(mod, "Warstaff", [(205, 200)]);
            if (frozen) s.FreezeMonster(0, 1.9);
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
            Assert.Equal(plain * PlainAttackPoe2.Share(ItemWorldPoe2.Plain("Warstaff"), 100), damage, 1e-6);
            bool comes = mod is not null && frozen;
            Assert.Equal(comes ? 5 : 0, s.FragmentsWaiting.Count);
            int life = s.MonsterLife(0);
            Run(s, 1 + seconds, 1 + seconds + 2.4);
            Assert.Equal(life, s.MonsterLife(0));
            Run(s, 1 + seconds + 2.4, 1 + seconds + 2.6);
            Close(comes ? plain * Share("TriggeredIceFragmentsOnHitPlayer") : 0, life - s.MonsterLife(0));       // one of the five
        }
    }

    [Fact]
    public void Flesh_Chunks_come_from_a_kill()
    {
        if (Off) return;
        const string Class = "Two Hand Sword";
        double plain = Plain(Class);
        foreach (string? mod in new[] { Flesh, null })
        {
            var s = World(mod, Class, [(205, 200), (196, 200)]);      // struck, and behind the player
            s.SetMonsterLife(0, 1);
            int life = s.MonsterLife(1);
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            Assert.Equal((0, life), (s.MonsterLife(0), s.MonsterLife(1)));
            Assert.Equal(mod is null ? 0 : 1, s.FragmentsWaiting.Count);
            Run(s, t, t + 1.6);
            Close(mod is null ? 0 : plain * Share("TriggeredFleshChunksOnKillPlayer"), life - s.MonsterLife(1));
        }
    }

    [Fact]
    public void An_Impaling_Blade_comes_from_a_heavy_stun_once_in_five_seconds()
    {
        if (Off) return;
        const string Class = "Dagger";
        double plain = Plain(Class);
        foreach (string? mod in new[] { Blade, null })
        {
            var s = World(mod, Class, [(205, 200), (300, 200)]);
            int whole = s.MonsterLife(1);
            int Stun(double at)
            {
                int life = s.MonsterLife(0);
                WornStats.Call(s, "OnMonsterHeavyStunned", 0, at);
                Run(s, at, at + 0.1);
                return life - s.MonsterLife(0);
            }
            double blow = mod is null ? 0 : plain * Share("TriggeredImpalingBladeOnStunPlayer");
            Close(blow, Stun(1));
            ItemWorldPoe2.Attack(s, 3);                                 // the blade's own hit was the last: a stun by it would set off none
            Assert.Equal(0, Stun(5.9));
            Close(blow, Stun(6.1));
            Assert.Equal(whole, s.MonsterLife(1));
        }
    }

    [Fact]
    public void An_Elemental_Discharge_of_fire_comes_from_a_consumed_ignite()
    {
        if (Off) return;
        var fire = Gem("TriggeredElementalDischargeOnConsumeIgnitePlayer").At(20)!.Combat!.Sets![0].Damage!["fire"];
        foreach (string? mod in new[] { Discharge, null })
        {
            var s = World(mod, "Wand", [(205, 200), (212, 200), (260, 200)]);
            int[] life = [.. Enumerable.Range(0, 3).Select(s.MonsterLife)];
            WornStats.Call(s, "ConsumeAilment", 0, InfusionPoe2.Cold, 1.0);
            Run(s, 1, 1.1);
            Assert.Equal(life[0], s.MonsterLife(0));                    // Freeze and Shock do not
            WornStats.Call(s, "ConsumeAilment", 0, InfusionPoe2.Fire, 1.2);
            Run(s, 1.2, 1.3);
            for (int i = 0; i < 2; i++) Assert.InRange(life[i] - s.MonsterLife(i), mod is null ? 0 : fire.Min, mod is null ? 0 : fire.Max);
            Assert.Equal(life[2], s.MonsterLife(2));
            int after = s.MonsterLife(1);
            WornStats.Call(s, "ConsumeAilment", 0, InfusionPoe2.Fire, 1.9);     // a second between two
            Run(s, 1.9, 2);
            Assert.Equal(after, s.MonsterLife(1));
        }
    }

    [Fact]
    public void A_Toxic_Pustule_grows_where_an_enemy_is_poisoned()
    {
        if (Off) return;
        const string Class = "Dagger";
        double plain = Plain(Class);
        foreach (var (mod, poisons) in new[] { (Pustule, true), (Pustule, false), (null, true) })
        {
            var s = World(mod, Class, [(205, 200), (196, 200)]);      // struck, and behind the player
            if (poisons) s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            bool grows = mod is not null && poisons;
            Assert.Equal(grows ? [(205, 200)] : Array.Empty<(int, int)>(), s.Pustules.Select(p => p.Cell));
            int life = s.MonsterLife(1);
            t = Run(s, t, t + 14.8);
            Assert.Equal(life, s.MonsterLife(1));
            while (t < 17.5 && s.MonsterLife(1) == life) s.Tick(t += 0.01);
            Close(grows ? plain * Share("TriggeredToxicPustuleOnPoisonPlayer") : 0, life - s.MonsterLife(1));
            Assert.Empty(s.Pustules);
        }
    }

    [Fact]
    public void Accelerated_Growth_comes_from_drenching_an_enemy()
    {
        if (Off) return;
        const string Storm = "ThunderstormPlayer";
        foreach (string? mod in new[] { Growth, null })
        {
            var s = World(mod, "Staff", [(212, 200), (400, 200)], Storm);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 212, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            var flowers = new HashSet<double>();
            for (double t = 1.02; t < 6; t += 0.01) { s.Tick(t); foreach (var f in s.ExplosiveFlowers) flowers.Add(f.At); }
            Assert.True(s.DrenchedOf(0, 4) != default);
            Assert.Equal(mod is null ? 0 : 1, flowers.Count);           // one enemy, wet once
        }
    }

    [Fact]
    public void Chaos_skills_engulf_in_darkness()
    {
        if (Off) return;
        var gems = PresetWorldPoe2.Gems.Gems;
        string chaos = gems.First(g => g.Is("Chaos") && g.Is("Spell") && g.Is("Hit")).Effect.Id, cold = gems.First(g => g.Is("Cold") && !g.Is("Chaos") && g.Is("Spell") && g.Is("Hit")).Effect.Id;
        foreach (var (mod, gem) in new[] { (Engulf, chaos), (Engulf, cold), (null, chaos) })
        {
            var s = World(mod, "Dagger", [(205, 200)], gem);
            WornStats.Call(s, "ConquerorsOnHit", 0, 100, InstanceGemsPoe2.GemSkillId(0), false, 1.0);
            Assert.Equal(mod is not null && gem == chaos, s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, 1));
        }
    }

    [Fact]
    public void Moonbeams_come_for_a_Power_Charge()
    {
        if (Off) return;
        const string Class = "Warstaff";
        double plain = Plain(Class);
        foreach (var (mod, charges) in new[] { (Beam, 2), (Beam, 0), (null, 2) })
        {
            var s = World(mod, Class, [(205, 200), (240, 200), (330, 200)]);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, 0.95);
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            bool comes = mod is not null && charges > 0;
            Assert.Equal(comes ? charges - 1 : charges, s.Charges(ChargeTypePoe2.Power, t));
            int[] life = [.. Enumerable.Range(0, 3).Select(s.MonsterLife)];
            Run(s, t, t + 0.9);
            Assert.Equal(life[0], s.MonsterLife(0));
            Run(s, t + 0.9, t + 1.3);
            double beam = comes ? plain * Share("TriggeredMoonbeamFromPowerChargePlayer") : 0;
            Close(beam, life[0] - s.MonsterLife(0));
            Close(beam, life[1] - s.MonsterLife(1));
            Assert.Equal(life[2], s.MonsterLife(2));                    // beyond six metres
        }
    }

    [Fact]
    public void A_Crater_opens_for_an_Endurance_Charge_where_a_slam_lands()
    {
        if (Off) return;
        foreach (var (mod, charges) in new[] { (Crater, 1), (Crater, 0), (null, 1) })
        {
            var s = World(mod, "Two Hand Mace", [(212, 200)], "RollingSlamPlayer");
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Endurance, charges, 0.95);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 212, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.02);
            int most = 0;
            for (double t = 1.02; t < 6; t += 0.01) { s.Tick(t); most = Math.Max(most, ((System.Collections.ICollection)WornStats.Get(s, "_fissures")!).Count); }
            bool opens = mod is not null && charges > 0;
            Assert.Equal(opens ? 3 : 0, most);
            Assert.Equal(opens ? 0 : charges, s.Charges(ChargeTypePoe2.Endurance, 6));
        }
    }

    [Fact]
    public void The_boots_have_Corpsewades_Decompose()
    {
        if (Off) return;
        uint id = InstanceSessionPoe2.ItemSkillId(Array.FindIndex(InstanceSessionPoe2.ItemSkills.All, k => k.Effect == InstanceSessionPoe2.DecomposeEffect));
        Assert.Contains(World(Decompose, "Boots", [(205, 200)]).PlayerSkills, k => k.Id == id);
        Assert.DoesNotContain(World(null, "Boots", [(205, 200)]).PlayerSkills, k => k.Id == id);
    }

    // Every mark that activates counts, not the Voltaic alone.
    [Theory]
    [InlineData("VoltaicMarkPlayer", "OnElectrocuted")]
    [InlineData("FreezingMarkPlayer", "OnMarkedFrozen")]
    [InlineData("SnipersMarkPlayer", "ActivateSnipersMark")]
    [InlineData("BloodhoundsMarkPlayer", "ActivateBloodhounds")]
    [InlineData("AssassinsMarkPlayer", "ActivateAssassinsMark")]
    public void Fidelio_plays_Curtain_Call_when_a_mark_activates(string mark, string activates)
    {
        if (Off) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var own = ItemWorldPoe2.Uniques.ByName("Fidelio")!;
        foreach (var (worn, marked) in new[] { (true, true), (true, false), (false, true) })
        {
            var helm = ItemWorldPoe2.Item(ItemWorldPoe2.Types[own.Base], worn ? [new(own.Mods[0].Hash, [1, 1])] : [], unique: worn, word: worn ? own.Word : null)
                with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.HelmRow) };
            var s = ItemWorldPoe2.World([helm], monsters: ItemWorldPoe2.Dummies(null, (205, 200), (230, 200), (290, 200)), roll: 0.5,
                gems: [new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == mark).Hash, 20, 0)]);
            s.Arrange("mana", 0.01, "on");
            s.BonusPlayerStats["gain_onslaught_for_x_seconds_when_your_marks_activate"] = 4;
            if (marked) s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 1);
            Run(s, 1, 4);
            Assert.Equal(marked, s.MonsterDebuffs(0, 4).Count > 0);
            if (WornStats.Call(s, activates, 0, 4.0) is IEnumerable<byte[]> sent) Assert.Equal(marked, sent.Count() > 0);
            Assert.Equal(marked, s.HasBuff(s.PlayerId, "onslaught", 4.1));
            bool plays = worn && marked;
            Assert.Equal(plays, s.InStealth);
            var shades = s.Shades(4.1);
            Assert.Equal(plays ? [(200, 200)] : Array.Empty<(int, int)>(), shades.Select(x => x.Cell));
            if (plays) Assert.Equal(Gem("CurtainCallPlayer").Effect.Stat(Gem("CurtainCallPlayer").At(20)!.Combat!, 0, "skill_shade_base_maximum_life"), shades[0].Life);
            Assert.Equal([plays, plays, false], Enumerable.Range(0, 3).Select(i => s.HasBuff(s.MonsterId(i), "blinded", 4.1)));
        }
    }

    // "Grants Skill": there with the item, and as the switch leaves it.
    [Theory]
    [InlineData("ConquerorsAmuletUnleash1", "Amulet", false)]
    [InlineData("ConquerorsAmuletSigilOfPower1", "Amulet", true)]
    [InlineData("ConquerorsAmuletImpurty1", "Amulet", false)]
    [InlineData("ConquerorsBeltPurityOfFire1", "Belt", false)]
    [InlineData("ConquerorsBeltPurityOfIce1", "Belt", false)]
    [InlineData("ConquerorsBeltPurityOfLightning1", "Belt", false)]
    [InlineData("ConquerorsBodyArmourHeartOfIce1", "Body Armour", false)]
    [InlineData("ConquerorsBodyArmourWitheringPresence1", "Body Armour", false)]
    public void The_modifiers_that_grant_a_skill_give_it(string mod, string className, bool closedToo)
    {
        if (Off) return;
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(string.Join(",", [.. InstanceSessionPoe2.ItemSkillsUnseen, "UnleashPlayer"]));
        int Skills(string? with) => World(with, className, [(205, 200)]).PlayerSkills.Count;
        Assert.Equal(Skills(null) + 1, Skills(mod));
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
        Assert.Equal(Skills(null) + (closedToo ? 1 : 0), Skills(mod));
    }

    // Closed, the modifier does nothing and names no skill; open, no two skills of the list share an id.
    [Fact]
    public void They_stay_closed_until_they_are_opened()
    {
        if (Off) return;
        var open = World(Ice, "Warstaff", [(205, 200)]).PlayerSkills.Select(k => k.Id).ToList();
        Assert.Equal(open.Count, open.Distinct().Count());
        InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
        var s = World(Ice, "Warstaff", [(205, 200)]);
        Assert.Equal(open.Count - 1, s.PlayerSkills.Count());
        s.FreezeMonster(0, 1.9);
        ItemWorldPoe2.Attack(s, 1);
        Assert.Empty(s.FragmentsWaiting);
    }
}
