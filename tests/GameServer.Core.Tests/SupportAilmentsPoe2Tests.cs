using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Supports that act on ailments, and those that change what a projectile or a grenade does.
public class SupportAilmentsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // Of many uses: how often the arrow forked, chained or pierced, and that each use does only one of them.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Snipe")]
    [InlineData("Essence Drain")]
    public void Gambleshot_forks_chains_or_pierces(string skill)
    {
        if (!HitSupports) return;
        (int Fork, int Chain, int Pierce) Budget(uint sequence, string? with)
        {
            var gem = GemNamed(skill);
            var m = with is null ? new SkillModifiers() : SupportsPoe2.Modifiers(gem, [(GemNamed(with), 1)], null);
            var s = Leveled(skill, with, 1, Still(215, 200, Many));
            var c = ProjectileContinuationPoe2.Of(m, _ => 0, _ => false, () => 99, null, (Func<int>)WornStats.Call(s, "Gamble", sequence)!);
            return (c.ForksLeft, c.ChainsLeft, c.PiercesLeft);
        }
        var all = Enumerable.Range(1, 300).Select(k => Budget((uint)k, "Gambleshot")).ToList();
        Assert.All(all, b => Assert.Equal(1, b.Fork + b.Chain + b.Pierce));
        Assert.InRange(all.Count(b => b.Fork == 1), 70, 130);
        Assert.InRange(all.Count(b => b.Chain == 1), 70, 130);
        Assert.InRange(all.Count(b => b.Pierce == 1), 70, 130);
        Assert.Equal((0, 0, 0), Budget(1, null));
        // In the fight: some of the uses reach the monsters aside of or behind the first, none does without it.
        int[] Fight(string? with)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(215, 200, Many), Still(227, 212, Many), Still(227, 188, Many), Still(240, 200, Many)));
            double at = 0.5;
            for (int k = 0; k < 12; k++, at += 3)
            {
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), at);
                s.Handle(Release, at + 0.02);
                To(s, at + 0.03, at + 3);
            }
            return [.. Enumerable.Range(0, 4).Select(i => Many - s.MonsterLife(i))];
        }
        var (plain, gambled) = (Fight(null), Fight("Gambleshot"));
        Assert.Equal((0, 0, 0), (plain[1], plain[2], plain[3]));
        Assert.True(plain[0] > 0 && gambled[1] + gambled[2] > 0 && gambled[3] > 0, string.Join(", ", gambled));
        SupportProof.Of("Gambleshot", "projectile_randomly_fork_chain_or_pierce");
    }

    [Fact]
    public void Inferno_starts_the_ignite_anew_on_a_critical_hit()
    {
        if (!HitSupports) return;
        // The burn's end after a second hit two seconds after the first; the hits ignite only the first time.
        double Ends(string? with, double roll, bool critical)
        {
            var s = WithMana(Leveled("Fireball", with, 1, Still(205, 200, Many)));
            SkillsEastWorldPoe2.Call(s, "SpellAddDot", 0, "ignite", 1.0, 4.0, 0.0, "ignited");
            foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!) d.GetType().GetField("Seconds")!.SetValue(d, 4.0);
            Put(s, "_random", new Middle(0.999));
            s.AilmentRandom = new Percent(roll);
            s.CombatRandom = new Middle(critical ? 0 : 0.999);
            Lost(s, 2, 1);
            foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!)
                if ((string)d.GetType().GetField("Key")!.GetValue(d)! == "ignite") return (double)d.GetType().GetField("Until")!.GetValue(d)!;
            return 0;
        }
        Assert.Equal(4, Ends(null, 0.19, true), 3);
        Assert.InRange(Ends("Inferno", 0.19, true), 6, 7);
        Assert.Equal(4, Ends("Inferno", 0.21, true), 3);
        Assert.Equal(4, Ends("Inferno", 0.19, false), 3);
        SupportProof.Of("Inferno", "refresh_ignite_duration_on_critical_strike_chance_%");
    }

    [Fact]
    public void Prolonged_Electrocution_lasts_longer_and_leaves_Jolts()
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 Held(string? with)
        {
            var s = WithMana(Leveled("Lightning Bolt", with, 1, Still(205, 200, Many)));
            SkillsEastWorldPoe2.Call(s, "Electrocute", 0, 0.5, First);
            return s;
        }
        var (plain, with) = (Held(null), Held("Prolonged Electrocution"));
        double until = Poe2AilmentConstants.ElectrocuteSeconds, longer = until * 1.25;
        Assert.True(plain.MonsterElectrocuted(0, 0.5 + until - 0.01) && !plain.MonsterElectrocuted(0, 0.5 + until + 0.01));
        Assert.True(with.MonsterElectrocuted(0, 0.5 + longer - 0.01) && !with.MonsterElectrocuted(0, 0.5 + longer + 0.01));
        Assert.Equal(0, plain.MonsterJolts(0, 4));
        Assert.Equal([0, 1, 3, 6, 6, 0], new[] { 1.4, 1.6, 3.6, 6.6, 0.5 + 2 * longer - 0.01, 0.5 + 2 * longer + 0.01 }.Select(t => with.MonsterJolts(0, t)));
        // Three of them: 15 % more lightning damage taken, and no more of another type.
        double Taken(InstanceSessionPoe2 s, Poe2DamageType type) => (double)SkillsEastWorldPoe2.Call(s, "RulesTaken", 0, type, 3.6, true)!;
        Assert.Equal(1.15, Taken(with, Poe2DamageType.Lightning) / Taken(plain, Poe2DamageType.Lightning), 6);
        Assert.Equal(1, Taken(with, Poe2DamageType.Fire) / Taken(plain, Poe2DamageType.Fire), 6);
        To(with, 0.51, 3.6);
        Assert.Contains(with.BuffsOn(with.MonsterId(0)), b => b == "jolt_debuff");
        To(with, 3.6, 14);
        Assert.DoesNotContain(with.BuffsOn(with.MonsterId(0)), b => b == "jolt_debuff");
        SupportProof.Of("Prolonged Electrocution", "targets_electrocuted_by_you_gain_1_jolt_per_second", "active_skill_electrocute_duration_+%_final", "jolt_lightning_damage_taken_+%_per_stack");
    }

    [Fact]
    public void Chaotic_Freeze_lets_chaos_hits_freeze_what_the_debuff_is_on()
    {
        if (!HitSupports) return;
        bool Freezes(string? with, bool debuff)
        {
            var s = WithMana(Leveled("Essence Drain", with, 1, Still(205, 200, 4_000)));
            if (debuff) SkillsEastWorldPoe2.Call(s, "SpellAddDot", 0, $"{First}:Chaos", 1.0, 20.0, 0.45);
            for (int k = 0; k < 40 && s.MonsterLife(0) > 0; k++)
            {
                SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", Slot(3), (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0,
                    new List<(Poe2DamageType, int)> { (Poe2DamageType.Chaos, 1_000) }, 1 + k * 0.1, false);
                if (s.IsMonsterFrozen(0, 1 + k * 0.1 + 0.01)) return true;
            }
            return false;
        }
        Assert.False(Freezes(null, true));
        Assert.False(Freezes("Chaotic Freeze", false));
        Assert.True(Freezes("Chaotic Freeze", true));
        SupportProof.Of("Chaotic Freeze", "support_chaotic_freeze_dots_allow_enemies_to_be_frozen_by_chaos_damage");
    }

    // The same by real uses, against the game's own thresholds: Contagion with the support lies on a monster of level 20, two or three hits of
    // Essence Drain freeze it (each more than 138 x 2.1 of 542). Without the support, or without its debuff there, none does.
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void Essence_Drain_freezes_what_a_Contagion_with_Chaotic_Freeze_is_on(bool supported, bool infected, bool freezes)
    {
        if (!HitSupports) return;
        List<SavedGem> gems = [new(GemNamed("Contagion").Hash, 20, 0), new(GemNamed("Essence Drain").Hash, 20, 1)];
        if (supported) gems.Add(new(GemNamed("Chaotic Freeze").Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(220, 200, Many) with { Level = 20 }]);
        (s.CombatRules, s.StunBar, s.CombatRandom, s.PlayerClips) = (true, true, new Middle(0.5), PresetWorldPoe2.Clips);
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        s.Arrange("mana", 0.01, "on");
        if (infected) SkillsWestWorldPoe2.Use(s, 1, 2, 20);
        bool frozen = false;
        int life = s.MonsterLife(0);
        for (int k = 0; k < 3; k++)
        {
            SkillsWestWorldPoe2.Use(s, 2 + k, 3 + k, 20, slot: 1);
            frozen |= s.IsMonsterFrozen(0, 3 + k);
        }
        Assert.True(life - s.MonsterLife(0) > 3 * 138, $"it lost {life - s.MonsterLife(0)}");
        Assert.True(frozen == freezes, $"frozen {frozen}, wanted {freezes}");
    }

    // ---- grenades and bolts ----

    // "Grenades fired by Supported Skills deal {0}% more Damage for each Second they've been stationary, up to a maximum of {1}%"
    // (grenade_hit_damage_+%_final_per_500_ms_stopped_up_to_cap 10, ..._cap 40): each lies for its
    // fuse less the flight, in whole seconds; with twice the fuse the Explosive Grenade lies for five and reaches the cap.
    [Theory]
    [InlineData("Explosive Grenade")]
    [InlineData("Flash Grenade")]
    [InlineData("Gas Grenade")]
    public void A_grenade_that_lies_still_hits_harder(string skill)
    {
        if (!HitSupports) return;
        (int First, double At) Burst(string? with, int longer = 0)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(215, 200, Many)));
            if (longer > 0) s.BonusPlayerStats["grenade_fuse_duration_+%"] = longer;
            s.PlayerClips = PresetWorldPoe2.Clips;
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 9; t += Frame)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < life) return (life - s.MonsterLife(0), t);
            }
            return (0, 0);
        }
        var (alone, at) = Burst(null);
        var (lain, _) = Burst("Adhesive Grenades II");
        output.WriteLine($"{skill}: {alone} at {at}, {lain}");
        Assert.True(alone > 0);
        var effect = GemNamed(skill).Effect;
        double lies = effect.Sets![0].Stats["base_skill_detonation_time"] / 1000.0 - 15 / InstanceSessionPoe2.AttackProjectileSpeed(effect.Id);
        Assert.Equal(1 + Math.Min(40, 10 * (int)lies) / 100.0, lain / (double)alone, 0.02);
        if (skill != "Explosive Grenade") return;
        Assert.Equal(1.4, Burst("Adhesive Grenades II", 100).First / (double)Burst(null, 100).First, 0.02);
        SupportProof.Of("Adhesive Grenades II", "grenade_hit_damage_+%_final_per_500_ms_stopped_up_to_cap", "grenade_hit_damage_+%_final_per_500_ms_stopped_cap");
    }

    [Theory]
    [InlineData("Explosive Grenade")]
    [InlineData("Gas Grenade")]
    public void Payload_sets_half_of_the_grenades_off_again(string skill)
    {
        if (!HitSupports) return;
        // The hits on the monster at the landing place, by time.
        List<(double At, int Lost)> Throw(string? with, uint more)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(215, 200, Many)));
            s.PlayerClips = PresetWorldPoe2.Clips;
            var hits = new List<(double, int)>();
            double at = 0.5 + more;
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < at + 8; t += Frame)
            {
                s.Tick(t);
                if (life - s.MonsterLife(0) > 0) hits.Add((t, life - s.MonsterLife(0)));
                life = s.MonsterLife(0);
            }
            return hits;
        }
        var once = Throw(null, 0);
        Assert.NotEmpty(once);
        // What the draw says for the use's sequence is what happens.
        var s0 = Leveled(skill, "Payload", 1, Still(215, 200, Many));
        var twice = Throw("Payload", 0);
        output.WriteLine(string.Join("; ", once) + " | " + string.Join("; ", twice));
        uint chance = (uint)GemNamed("Payload").SupportData!.At(1)!.Stats["grenade_skill_%_chance_to_explode_twice"];
        ushort sequence = (ushort)SkillsEastWorldPoe2.Call(s0, "UpcomingSequence", s0.PlayerId)!;
        bool again = new Poe2TinyMt(sequence, 0, s0.PlayerId, 0, 0, 0, 0, 0).Below(100) < chance;
        if (skill == "Explosive Grenade")
        {
            Assert.Equal(again ? 2 : 1, twice.Count);
            Assert.Equal(once[0].Lost, twice[0].Lost);
            if (again) Assert.Equal(0.5, twice[1].At - twice[0].At, 0.05);
        }
        int[] rolls = [.. Enumerable.Range(1, 400).Select(k => (int)new Poe2TinyMt((uint)k, 0, s0.PlayerId, 0, 0, 0, 0, 0).Below(100))];
        Assert.InRange(rolls.Count(r => r < chance), 170, 230);
        // "Supported Skills have 70% less Cooldown Recovery Rate" (base_cooldown_speed_+% -70): the use is back later.
        double Back(string? with)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(215, 200, Many)));
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 2);
            return s.CooldownEnds(First)!.Value;
        }
        double spent = Back(null), slow = Back("Payload"), own = GemNamed(skill).Levels[0].Combat!.CooldownMs / 1000.0;
        output.WriteLine($"cooldown {own}: {spent} {slow}");
        Assert.Equal(own / 0.3 - own, slow - spent, 0.05);
        if (skill == "Explosive Grenade") SupportProof.Of("Payload", "grenade_skill_%_chance_to_explode_twice", "base_cooldown_speed_+%");
    }

    [Fact]
    public void Streamlined_Rounds_shoots_faster_and_weaker_and_loads_longer()
    {
        if (!HitSupports) return;
        (int Lost, double Shot, double Load, int Bolts) Shoot(string? with)
        {
            var s = WithMana(Leveled("Armour Piercing Rounds", with, 1, Still(215, 200, Many)));
            double Free() => (double)Hidden(s, "_attackFreeAt")!;
            double load = Reloads(s), at = 0.5 + 3 + load + 0.1;
            int bolts = s.LoadedBolts(First), life = s.MonsterLife(0);
            To(s, at - 0.04, at);
            s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(First), s.MonsterId(0), 215, 200), at);
            double shot = Free() - at;
            s.Handle(Release, at + 0.01);
            To(s, at + 0.02, at + 2);
            return (life - s.MonsterLife(0), shot, load, bolts);
        }
        var (plain, with) = (Shoot(null), Shoot("Streamlined Rounds"));
        Assert.True(plain.Lost > 0);
        Assert.Equal(plain.Bolts + 5, with.Bolts);
        Assert.Equal(0.5, with.Lost / (double)plain.Lost, 0.02);
        Assert.Equal(1.5, plain.Shot / with.Shot, 0.02);
        Assert.Equal(1.5 * 0.7, plain.Load / with.Load, 0.02);      // the more of attack speed loads faster too (0x142711c53)
        SupportProof.Of("Streamlined Rounds", "support_double_barrel_number_of_crossbow_bolts_+", "support_auto_shotgun_attack_speed_+%_final",
            "support_auto_shotgun_damage_+%_final", "support_auto_shotgun_reload_speed_+%_final");
    }

    // ---- Neural Overload, Stormfire, Wildfire, Immolate ----

    [Theory]
    [InlineData(MonsterRarity.Normal)]
    [InlineData(MonsterRarity.Unique)]
    public void Neural_Overload_electrocutes_the_primed(MonsterRarity rarity)
    {
        if (!HitSupports) return;
        bool Hit(string? with, double share)
        {
            var one = Still(205, 200, Many);
            one = one with { Object = one.Object with { Rarity = rarity } };
            var s = WithMana(Leveled("Lightning Bolt", with, 1, one));
            s.StunBar = true;
            double threshold = (double)SkillsEastWorldPoe2.Call(s, "MonsterBarThreshold", 0)!;
            var bars = (System.Collections.IDictionary)Hidden(s, "_electrocuteBars")!;
            SkillsEastWorldPoe2.Call(s, "BarColdLightning", 0, 0, 1, 0.0, true, 0.0, First, 0.49);     // makes the bar
            object made = bars[0]!;
            var add = made.GetType().GetMethod("Add")!;
            add.Invoke(made, [threshold * share, threshold, 0.49, 1.0]);
            Assert.Equal(share >= StunPoe2.PrimedShare(rarity), s.MonsterPrimedForElectrocution(0, 0.49));
            foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
                s.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, 1) }, 0.5, false)!) { }
            return s.MonsterElectrocuted(0, 0.51);
        }
        double primed = StunPoe2.PrimedShare(rarity);
        Assert.True(Hit("Neural Overload", primed + 0.02));
        Assert.False(Hit("Neural Overload", primed - 0.02));
        Assert.False(Hit(null, primed + 0.02));
        SupportProof.Of("Neural Overload", "active_skill_can_overload", "active_skill_show_overload_range");
    }

    [Fact]
    public void Stormfire_adds_lightning_to_the_ignite_of_the_shocked()
    {
        if (!HitSupports) return;
        // What an ignite of 1,000 a second takes in two seconds from a monster shocked by the skill, by its lightning resistance.
        int Burnt(string? with, bool shocked)
        {
            var s = WithMana(Leveled("Lightning Bolt", with, 1, Still(205, 200, Many)));
            if (shocked) SkillsEastWorldPoe2.Call(s, "NoteStormfire", 0, s.GemModifiers(First), 5.0, 0.5);
            foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "SpellAddDot", 0, "ignite", 1_000.0, 4.5, 0.5, "ignited")!) { }
            return Many - s.MonsterLife(0) + LostWhile(s, 0.51, 2.6);
        }
        int plain = Burnt(null, true);
        Assert.True(plain > 0);
        Assert.Equal(plain, Burnt("Stormfire", false));
        Assert.Equal(1.25, Burnt("Stormfire", true) / (double)plain, 0.01);
        // The skill's own shock does it: a hit of the size of the monster's threshold shocks it for certain.
        var hit = WithMana(Leveled("Lightning Bolt", "Stormfire", 1, Still(205, 200, Many)));
        Put(hit, "_random", new Middle(0));
        foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(hit, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
            hit.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Lightning, Many) }, 0.5, false)!) { }
        Assert.Single((System.Collections.IDictionary)Hidden(hit, "_stormfire")!);
        SupportProof.Of("Stormfire", "support_stormfire_targets_shocked_by_this_take_%_of_damage_from_ignite_as_lightning_damage");
    }

    static int LostWhile(InstanceSessionPoe2 s, double from, double to)
    {
        int life = s.MonsterLife(0);
        To(s, from, to);
        return life - s.MonsterLife(0);
    }

    [Fact]
    public void Wildfire_spreads_the_ignite_to_who_stays_near()
    {
        if (!HitSupports) return;
        // One ignited, one a metre beside it, one four metres off; the ignited since second 0.5.
        (bool[] Burns, double[] Rates) World(string? with, double at)
        {
            var s = WithMana(Leveled("Fireball", with, 1, Still(215, 200, Many), Still(215, 209, Many), Still(215, 240, Many)));
            Put(s, "_random", new Middle(0));
            foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
                s.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, Many) }, 0.5, false)!) { }
            To(s, 0.51, at);
            var rates = new double[3];
            foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!)
                rates[(int)d.GetType().GetField("Monster")!.GetValue(d)!] = (double)d.GetType().GetField("PerSecond")!.GetValue(d)!;
            return ([.. Enumerable.Range(0, 3).Select(i => s.BuffsOn(s.MonsterId(i)).Contains("ignited"))], rates);
        }
        Assert.Equal([true, false, false], World(null, 2).Burns);
        Assert.Equal([true, false, false], World("Wildfire", 0.9).Burns);
        var spread = World("Wildfire", 1.4);
        Assert.Equal([true, true, false], spread.Burns);
        Assert.Equal(spread.Rates[0], spread.Rates[1]);
        SupportProof.Of("Wildfire", "support_ignite_proliferation_radius");
    }

    [Fact]
    public void Immolate_burns_the_ignited_harder_and_ignites_none()
    {
        if (!HitSupports) return;
        int Hit(string? with, bool ignited, string skill = "Mace Strike")
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
            if (ignited) foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "ApplyBuff", s.MonsterId(0), "ignited", 9.0, 0.49)!) { }
            return Lost(s, 0.5, 1.5);
        }
        int plain = Hit(null, true);
        Assert.Equal(1.3, Hit("Immolate", true) / (double)plain, 0.02);
        Assert.Equal(Hit(null, false), Hit("Immolate", false));
        bool Ignites(string? with)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Still(205, 200, Many)));
            Put(s, "_random", new Middle(0));
            foreach (var _ in (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
                s.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, Many) }, 0.5, true)!) { }
            return s.BuffsOn(s.MonsterId(0)).Contains("ignited");
        }
        Assert.True(Ignites(null));
        Assert.False(Ignites("Immolate"));
        SupportProof.Of("Immolate", "non_skill_base_all_damage_%_to_gain_as_fire_with_attacks_vs_burning_enemies", "never_ignite");
    }

    // ---- Combustion, Tear, Acute Affliction, Decay ----

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    public void Combustion_adds_fire_to_the_attacks_after_a_kill_of_an_ignited(int level)
    {
        if (!HitSupports) return;
        // The first monster is ignited by the skill and dies; then the fire added to attacks, soon after and past the eight seconds.
        (int Least, int Most, int Later) Kill(string? with, bool ignites)
        {
            var s = WithMana(Leveled("Mace Strike", with, level, Still(205, 200, Many), Still(260, 200, Many)));
            if (ignites)
            {
                Put(s, "_random", new Middle(0));
                SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
                    s.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, Many) }, 0.5, true);
                Assert.Contains("ignited", s.BuffsOn(s.MonsterId(0)));
            }
            ((int[])Hidden(s, "_monsterLife")!)[0] = 1;
            SkillsEastWorldPoe2.Call(s, "DamageMonster", 0, 10, 0.6);
            int Added(string which) => ((Dictionary<string, int>)SkillsEastWorldPoe2.Call(s, "CombatStatsLocked", 0.0)!).GetValueOrDefault($"attack_{which}_added_fire_damage");
            To(s, 0.61, 8.5);
            var (least, most) = (Added("minimum"), Added("maximum"));
            To(s, 8.5, 8.8);
            return (least, most, Added("maximum"));
        }
        var none = Kill(null, true);
        var fire = GemNamed("Combustion").At(level)!.Combat!.Sets![0].Damage["fire"];
        Assert.Equal((none.Least + fire.Min, none.Most + fire.Max, none.Later), Kill("Combustion", true));
        Assert.Equal(none, Kill("Combustion", false));
        SupportProof.At("Combustion", level, "support_fiery_demise_base_buff_duration");
    }

    [Fact]
    public void Tear_has_the_effects_of_a_kill_twice_on_the_bleeding()
    {
        if (!HitSupports) return;
        int Mana(string? with, bool bleeds, double roll, bool hit = true)
        {
            var s = Leveled("Mace Strike", with, 1, Still(205, 200, Many), Still(260, 200, Many));
            s.BonusPlayerStats["base_mana_gained_on_enemy_death"] = 7;
            s.ChargeRandom = new Percent(roll);
            Lost(s, 0.5, 1.5);                              // the skill that struck it last
            if (bleeds) SkillsEastWorldPoe2.Call(s, "ApplyBuff", s.MonsterId(0), "bleeding", 9.0, 2.0);
            ((int[])Hidden(s, "_monsterLife")!)[0] = 1;
            Put(s, "_playerMana", 1);
            SkillsEastWorldPoe2.Call(s, "DamageMonster", 0, 10, 2.1, 0, false, hit);
            return (int)Hidden(s, "_playerMana")! - 1;
        }
        int once = Mana(null, true, 0.49);
        Assert.True(once >= 7);
        Assert.Equal(2 * once, Mana("Tear", true, 0.49));
        Assert.Equal(once, Mana("Tear", true, 0.51));
        Assert.Equal(once, Mana("Tear", false, 0.49));
        Assert.Equal(once, Mana("Tear", true, 0.49, hit: false));       // no killing blow
        SupportProof.Of("Tear", "on_kill_effect_occur_twice_chance_%_vs_bleeding_enemies");
    }

    [Fact]
    public void Acute_Affliction_strengthens_what_lasts_under_a_second()
    {
        if (!HitSupports) return;
        // The burning circle's damage a second and how long it lies: 2 s, 1.3 s with Compressed Duration II, 0.91 s with both.
        (double PerSecond, double Seconds) Circle(params string[] with)
        {
            // The ritual is laid on a corpse.
            var s = WithMana(EquippedWith("Profane Ritual", with, 1, Still(205, 200, 10)));
            _ = s.DamageMonsterQuietly(0, 10, 0.49).Count();
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 6; t += Frame)
            {
                s.Tick(t);
                foreach (object g in (System.Collections.IEnumerable)Hidden(s, "_spellGrounds")!)
                {
                    var dot = (IReadOnlyList<(Poe2DamageType Type, double PerSecond)>)g.GetType().GetProperty("Dot")!.GetValue(g)!;
                    return (dot[0].PerSecond, (double)g.GetType().GetProperty("Until")!.GetValue(g)! - t);
                }
            }
            return default;
        }
        var (plain, shorter, acute, both) = (Circle(), Circle("Compressed Duration II"), Circle("Acute Affliction"), Circle("Compressed Duration II", "Acute Affliction"));
        Assert.Equal(2, plain.Seconds, 0.05);
        Assert.Equal(0.7, acute.Seconds / plain.Seconds, 0.03);
        Assert.Equal(1, acute.PerSecond / plain.PerSecond, 3);
        Assert.Equal(1.5, both.PerSecond / shorter.PerSecond, 3);
        Assert.InRange(both.Seconds, 0.85, 0.95);
        // The ignite, bleeding and poison of a supported hit last 30 % less, and are no stronger for it.
        foreach (var a in new[] { AilmentPoe2.Ignite, AilmentPoe2.Bleed, AilmentPoe2.Poison })
            Assert.Equal(0.7, SupportsPoe2.Modifiers(GemNamed("Mace Strike"), [(GemNamed("Acute Affliction"), 1)], null).AilmentDurationOf(a), 6);
        double Burns(string? with)
        {
            var s = WithMana(Leveled("Fireball", with, 1, Still(205, 200, Many)));
            Put(s, "_random", new Middle(0));
            SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
                s.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, Many) }, 0.5, false);
            foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!) return (double)d.GetType().GetField("Until")!.GetValue(d)! - 0.5;
            return 0;
        }
        Assert.Equal(0.7, Burns("Acute Affliction") / Burns(null), 3);
        SupportProof.Of("Acute Affliction", "support_swift_affliction_skill_effect_and_damaging_ailment_duration_+%_final",
            "support_swift_affliction_non_ailment_damage_over_time_+%_final_if_duration_below_1_second");
    }

    [Fact]
    public void Decay_doubles_the_decay_and_takes_a_quarter_of_the_damage()
    {
        if (!HitSupports) return;
        (double Decay, int Lost) Two(string? with)
        {
            var s = WithMana(Leveled("Contagion", with, 1, Still(205, 200, Many)));
            Lost(s, 0.5, 1.5);
            double before = s.MonsterDecay(0);
            int lost = LostWhile(s, 2, 4);
            return (s.MonsterDecay(0) - before, lost);
        }
        var (plain, with) = (Two(null), Two("Decay"));
        Assert.True(plain.Decay > 0 && plain.Lost > 0);
        Assert.Equal(2, with.Decay / plain.Decay, 0.01);
        Assert.Equal(0.75, with.Lost / (double)plain.Lost, 0.01);
        SupportProof.Of("Decay", "support_decay_decay_inflicted_+%_final", "support_decay_damage_+%_final");
    }

    // ---- Refraction ----

    [Theory]
    [InlineData("Refraction I", 20, 15)]
    [InlineData("Refraction II", 30, 20)]
    public void Refraction_plates_who_stands_at_the_banner(string support, int armour, int evasion)
    {
        if (!HitSupports || !InstanceSessionPoe2.GloryEnabled) return;
        // Beside the banner and far from it: the armour's share against the elements, the evasion and the deflection rating, and what is
        // left of a fire and of a chaos hit of 1,000 after armour and resistance.
        (int Share, double Armour, double Evasion, int Deflection, int Fire, int Chaos) Stand(string? with, bool inside)
        {
            var unique = Still(205, 200, Many);
            unique = unique with { Object = unique.Object with { Rarity = MonsterRarity.Unique } };
            List<Accounts.SavedGem> gems = [new(GemNamed("War Banner").Hash, 20, 0)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, Accounts.CharacterClass.Warrior, gems, [unique], new Middle());
            WithMana(s);
            s.CombatRules = true;
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1_000;
            s.BonusPlayerStats["base_evasion_rating"] = 1_000;
            To(s, 0.02, 2);
            double at = 2;
            for (int k = 0; k < 40; k++, at += 0.6) { SkillsEastWorldPoe2.Call(s, "GainGlory", 0, at); To(s, at, at + 0.6); }
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(0), 0, 0), at);
            To(s, at, at + 1);
            Assert.True(s.WarBanner is not null, $"glory {s.GloryOf("WarBannerReservationPlayer")} on {string.Join(",", s.BuffsOn(s.PlayerId))}");
            if (!inside) { s.Arrange("tp", at + 1, "330", "200"); To(s, at + 1, at + 2); }
            at += 2;
            var stats = (Dictionary<string, int>)SkillsEastWorldPoe2.Call(s, "CombatStatsLocked", at)!;
            var (armour, evasion) = ((double, double))SkillsEastWorldPoe2.Call(s, "ArmourAndEvasionLocked", at)!;
            int Left(Poe2DamageType type) => (int)SkillsEastWorldPoe2.Call(s, "MitigatePart", type, 1_000, at)!;
            return (stats.GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"), armour, evasion, s.PlayerDeflection(at), Left(Poe2DamageType.Fire), Left(Poe2DamageType.Chaos));
        }
        var (plain, with) = (Stand(null, true), Stand(support, true));
        output.WriteLine($"{plain} {with}");
        Assert.Equal((0, 0), (plain.Share, plain.Deflection));
        Assert.Equal(armour, with.Share);
        Assert.Equal(with.Evasion * evasion / 100, with.Deflection, 1.0);
        Assert.True(with.Deflection > 100);
        Assert.Equal(1 - Poe2CombatRules.ArmourReduction(with.Armour * armour / 100, 1_000), with.Fire / (double)plain.Fire, 0.002);
        Assert.Equal(plain.Chaos, with.Chaos);
        var away = Stand(support, false);
        Assert.Equal((0, 0, plain.Fire), (away.Share, away.Deflection, away.Fire));
        SupportProof.Of(support, "support_tempered_valour_%_armour_to_apply_to_elemental_damage", "support_tempered_valour_deflection_rating_%_of_evasion_rating");
    }

    // ---- the spectral projectiles ----

    [Theory]
    [InlineData("Spectral Volley", 3.0, 0.1, 5, 0.8, 1.0)]
    [InlineData("Spectral Staggershot", 2.0, 0.75, 10, 0.7, 1.0)]
    [InlineData("Spectral Twinshot", 0.35, 0.1, 1, 0.7, 0.7)]
    public void Spectral_projectiles_gather_and_fire_one_after_another(string support, double after, double apart, int most, double spectral, double own)
    {
        if (!HitSupports) return;
        // `shots` attacks, one a second (every 0.3 s for what fires sooner): each loss of the monster with its time.
        List<(double At, int Lost)> Shoot(string? with, int shots, double every)
        {
            var s = WithMana(Leveled("Lightning Arrow", with, 1, Still(215, 200, Many)));
            Put(s, "_random", new Middle(0.999));              // no shock
            var hits = new List<(double, int)>();
            int life = s.MonsterLife(0);
            for (double t = 0.5, next = 0.5, end = 0.5 + shots * every + after + most * apart + 2; t < end; t += 0.01)
            {
                if (shots > 0 && t >= next - 1e-6)
                {
                    s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), t);
                    s.Handle(Release, t + 0.001);
                    (next, shots) = (next + every, shots - 1);
                }
                s.Tick(t + 0.002);
                if (life - s.MonsterLife(0) is > 0 and var lost) hits.Add((t, lost));
                life = s.MonsterLife(0);
            }
            return hits;
        }
        double every = 1.2;
        int uses = most + (most > 1 ? 1 : 0);                    // one more than it holds
        var plain = Shoot(null, uses, every);
        var with = Shoot(support, uses, every);
        output.WriteLine(string.Join(" ", plain) + " | " + string.Join(" ", with));
        Assert.Equal(uses, plain.Count);
        Assert.Equal(uses + most, with.Count);
        Assert.All(with.Take(uses), h => Assert.Equal(own, h.Lost / (double)plain[0].Lost, 0.02));
        Assert.All(with.Skip(uses), h => Assert.Equal(spectral, h.Lost / (double)plain[0].Lost, 0.02));
        Assert.Equal(after, with[uses].At - with[uses - 1].At, 0.05);
        for (int k = uses + 1; k < with.Count; k++) Assert.Equal(apart, with[k].At - with[k - 1].At, 0.05);
        SupportProof.Of(support, "skill_has_spectral_arrows", "support_spectral_arrows_damage_+%_final_with_spectral_projectiles",
            "support_spectral_arrows_damage_+%_final_with_non_spectral_projectiles", "support_spectral_arrows_base_duration_ms",
            "support_spectral_arrows_delay_between_projectiles_ms", "support_spectral_arrows_maximum_spectral_arrows");
    }

    // ---- Alignment ----

    [Theory]
    [InlineData("Alignment I", 1.3)]
    [InlineData("Alignment II", 1.4)]
    public void Alignment_rewards_the_shot_in_the_indicated_direction(string support, double more)
    {
        if (!HitSupports) return;
        // A shot at a monster 40 cells off, `turned` degrees from the indicated direction: its loss, and the direction before and after.
        (int Lost, (int X, int Y) Before, (int X, int Y)? Soon, (int X, int Y)? Later) Shot(string? with, int turned)
        {
            var look = Leveled("Lightning Arrow", support, 1, Still(300, 300, Many));
            To(look, 0.5, 2);
            (int X, int Y) = look.AlignmentWay(2)!.Value;
            double angle = Math.Atan2(Y, X) + turned * Math.PI / 180;
            int x = 200 + (int)Math.Round(40 * Math.Cos(angle)), y = 200 + (int)Math.Round(40 * Math.Sin(angle));
            // With a zombie's body: one without any is touched in its own cell alone, which an arrow looked at every half cell can step past.
            var s = WithMana(Leveled("Lightning Arrow", with, 1, Still(x, y, Many) with { Variety = ItemWorldPoe2.ZombieBody }));
            Put(s, "_random", new Middle(0.999));
            To(s, 0.5, 2);
            var before = s.AlignmentWay(2);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), x, y), 2);
            s.Handle(Release, 2.01);
            var soon = s.AlignmentWay(2.95);
            To(s, 2.02, 5);
            return (Many - s.MonsterLife(0), before ?? default, soon, s.AlignmentWay(5));
        }
        var (plain, hit, off) = (Shot(null, 0), Shot(support, 0), Shot(support, 60));
        output.WriteLine($"{plain} {hit} {off}");
        Assert.Null(plain.Later);
        Assert.Contains(hit.Before, new[] { (0, 1), (1, 0), (0, -1), (-1, 0) });
        Assert.Equal(more, hit.Lost / (double)plain.Lost, 0.02);
        Assert.Null(hit.Soon);                                  // the next one needs a second
        Assert.NotNull(hit.Later);
        Assert.NotEqual(hit.Before, hit.Later!.Value);
        Assert.Equal(1, off.Lost / (double)plain.Lost, 0.02);
        Assert.Equal((off.Before, off.Before), (off.Soon!.Value, off.Later!.Value));
        Assert.Equal(more, Shot(support, 35).Lost / (double)plain.Lost, 0.02);     // within the 40 degrees
        SupportProof.Of(support, "support_called_shots_enable_directional_buff", "support_called_shots_projectile_damage_+%_final_when_matching_direction",
            "called_shot_aiming_delay_ms", "called_shot_angle_allowance_degs");
    }

    // ---- Astral Projection and Cursed Ground ----

    [Theory]
    [InlineData("Ice Nova", 0)]
    [InlineData("Bone Cage", 17)]
    [InlineData("Seismic Cry", 0)]
    public void Astral_Projection_puts_a_nova_at_the_target(string nova, int off)
    {
        if (!HitSupports) return;
        // One monster beside the player and one 80 cells off, each `off` cells from a nova's middle.
        (int Near, int Far) Cast(string? with)
        {
            var s = WithMana(Leveled(nova, with, 1, Still(200 + off, 200, Many), Still(280 + off, 200, Many)));
            s.CombatRules = true;
            s.Handle(PresetWorldPoe2.UseAt(First, 80, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 4);
            return (Many - s.MonsterLife(0), Many - s.MonsterLife(1));
        }
        var (plain, with) = (Cast(null), Cast("Astral Projection"));
        output.WriteLine($"{plain} {with}");
        Assert.True(plain.Near > 0 && plain.Far == 0, $"{plain}");
        Assert.Equal((0, plain.Near), (with.Near, with.Far));
        SupportProof.Of("Astral Projection", "nova_skills_cast_at_target_location");
    }

    [Fact]
    public void Cursed_Ground_curses_who_stands_on_it()
    {
        if (!HitSupports) return;
        var level = GemNamed("Enfeeble").At(20)!.Combat!;
        double delay = level.Stat("curse_delay_duration_ms", 0) / 1000.0, lasts = level.Stat("base_skill_effect_duration", 0) / 1000.0;
        InstanceSessionPoe2 World(string? with) => WithMana(Leveled("Enfeeble", with, 1, Still(205, 200, Many), Still(260, 200, Many)));
        double Cast(InstanceSessionPoe2 s, double at, int x)
        {
            s.Handle(PresetWorldPoe2.UseAt(First, x - 200, 0), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < at + 6; t += 0.01) { s.Tick(t); if (s.CurseZones > 0 || s.MonsterDebuffs(0, t).Count > 0) return t; }
            throw new InvalidOperationException("no curse");
        }
        bool Cursed(InstanceSessionPoe2 s, int i, double now) => s.MonsterDebuffs(i, now).Count > 0;
        // Without the support a curse stays on who goes, and none who comes later has it.
        var plain = World(null);
        double landed = Cast(plain, 0.5, 205);
        Assert.Equal(0, plain.CurseZones);
        plain.PlaceMonster(0, (260, 200), landed); plain.PlaceMonster(1, (205, 200), landed);
        To(plain, landed + 0.01, landed + 1);
        Assert.Equal((true, false), (Cursed(plain, 0, landed + 1), Cursed(plain, 1, landed + 1)));
        var s = World("Cursed Ground");
        double lies = Cast(s, 0.5, 205);
        Assert.Equal(landed, lies, 0.02);
        Assert.Equal((1, true, false), (s.CurseZones, Cursed(s, 0, lies + 0.01), Cursed(s, 1, lies + 0.01)));
        Assert.True(s.MonsterDamageMore(0, lies + 0.01) < 0.999);
        s.PlaceMonster(0, (260, 200), lies + 0.01); s.PlaceMonster(1, (205, 200), lies + 0.01);
        To(s, lies + 0.02, lies + 1);
        Assert.Equal((false, true), (Cursed(s, 0, lies + 1), Cursed(s, 1, lies + 1)));
        To(s, lies + 1, lies + lasts - 0.1);
        Assert.True(Cursed(s, 1, lies + lasts - 0.1));
        To(s, lies + lasts - 0.1, lies + lasts + 0.1);
        Assert.Equal((0, false), (s.CurseZones, Cursed(s, 1, lies + lasts + 0.1)));
        // Two areas at most: the third takes the first one's place, and who stood there is free.
        var three = World("Cursed Ground");
        double now = Cast(three, 0.5, 205);
        foreach (int x in new[] { 240, 280 })
        {
            three.Handle(PresetWorldPoe2.UseAt(First, x - 200, 0), now + 0.1);
            three.Handle(Release, now + 0.12);
            To(three, now + 0.13, now + 0.1 + delay + 1);
            now += 0.1 + delay + 1;
            output.WriteLine($"{now}: {three.CurseZones} {Cursed(three, 0, now)}");
            Assert.Equal((2, x == 240), (three.CurseZones, Cursed(three, 0, now)));
        }
        SupportProof.Of("Cursed Ground", "curse_apply_as_curse_zone", "maximum_curse_zones_allowed");
    }

    [Theory]
    [InlineData("Enfeeble", "enfeeble_aoe_doom.ao")]
    [InlineData("Despair", "despair_aoe_doom.ao")]
    public void Cursed_Ground_is_drawn_while_it_lies(string curse, string model)
    {
        if (!HitSupports || !SkillObjectPoe2.Enabled) return;
        var level = GemNamed(curse).At(20)!.Combat!;
        double delay = level.Stat("curse_delay_duration_ms", 0) / 1000.0;
        float scale = level.Stat("active_skill_base_area_of_effect_radius", 0) / (300 * 0.092f);
        uint type = InstanceEntities.ObjectTypeHash(InstanceSessionPoe2.CurseZoneObject);
        var log = new List<(double At, byte[] Message)>();
        double landed = 0;
        static uint Word(byte[] m, int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at));
        List<(double At, byte[] Message)> Zones() =>
            [.. log.Where(l => (l.Message[0] << 8 | l.Message[1]) == InstanceProtocolPoe2.CreateObjectId && Word(l.Message, 13) == type)];
        void Use(InstanceSessionPoe2 s, double at)
        {
            log.AddRange(s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), at).Select(m => (at, m)));
            log.AddRange(s.Handle(Release, at + 0.02).Select(m => (at, m)));
            for (double t = at + 0.03; t < at + 3; t += 0.01)
            {
                log.AddRange(s.Tick(t).Select(m => (t, m)));
                if (landed == 0 && s.CurseZones > 0) landed = t;
            }
        }
        // An ordinary curse leaves no area, so no object.
        Use(WithMana(Leveled(curse, null, 1, Still(205, 200, Many))), 0.5);
        Assert.Empty(Zones());

        log.Clear();
        var s = WithMana(Leveled(curse, "Cursed Ground", 1, Still(205, 200, Many)));
        Use(s, 0.5);
        var (at, made) = Assert.Single(Zones());
        output.WriteLine($"made {at}, landed {landed}, delay {delay}, scale {scale}");
        Assert.Equal(landed - Math.Min(delay, InstanceSessionPoe2.CurseZoneContact), at, 0.03);
        bool Holds(byte[] part) => made.AsSpan().IndexOf(part) >= 0;
        Assert.True(Holds(System.Text.Encoding.Unicode.GetBytes(model)), "its model");
        Assert.True(Holds([.. BitConverter.GetBytes(InstanceGealPoe2.NameHash(InstanceSessionPoe2.PersistentZone)), 0, 1, 0x0b, 1, 0, 0, 0]), "its variable");
        Assert.True(Holds(BitConverter.GetBytes(scale)), "its size");
        // Two at most: with the third the first dies, and it is taken away a second later.
        Use(s, 4); Use(s, 7);
        var ids = Zones().Select(z => Word(z.Message, 2)).ToList();
        Assert.Equal((3, 2), (ids.Count, s.CurseZones));
        double Dies(uint id) => log.Where(l => l.Message.SequenceEqual(InstanceCombatPoe2.LifeUpdate(id, 0))).Select(l => l.At).DefaultIfEmpty(-1).First();
        double Goes(uint id) => log.Where(l => l.Message.SequenceEqual(InstanceProtocolPoe2.RemoveObject(id))).Select(l => l.At).DefaultIfEmpty(-1).First();
        output.WriteLine(string.Join(", ", ids.Select(id => $"{id}: {Dies(id):0.00} {Goes(id):0.00}")));
        Assert.True(Dies(ids[0]) > 7);
        Assert.Equal(Dies(ids[0]) + InstanceSessionPoe2.CurseZoneGoneSeconds, Goes(ids[0]), 0.03);
        Assert.Equal((-1, -1), (Dies(ids[2]), Goes(ids[2])));
    }

    // Their cost multiplier (GrantedEffectsPerLevel CostMultiplier) has nothing to raise: what they take costs no mana, and reserves spirit,
    // which has a multiplier of its own (ReservationMultiplier, 100 for them).
    [Theory]
    [InlineData("Boundless Energy I")]
    [InlineData("Boundless Energy II")]
    [InlineData("Energy Capacitor")]
    [InlineData("Energy Retention")]
    public void The_cost_of_a_meta_skill_stays_the_same_with_its_support(string support)
    {
        if (!HitSupports) return;
        var data = GemNamed(support).SupportData!.At(1)!;
        Assert.True(data.CostMultiplier > 100);
        Assert.Equal(100, data.ReservationMultiplier);
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && SupportsPoe2.CanSupport(GemNamed(support).SupportData!, (g.Effect.Types ?? []).ToHashSet(), null)))
        {
            var (plain, with) = (InstanceGemsPoe2.SupportedCombat(gem, 20, [])!, InstanceGemsPoe2.SupportedCombat(gem, 20, [(GemNamed(support), 1)])!);
            Assert.Equal((0, 0, plain.Spirit), (plain.Mana, with.Mana, with.Spirit));
            seen++;
        }
        Assert.True(seen > 0);
        SupportProof.Of(support, SupportProof.Cost);
    }
}
