using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The supports of the stun, the armour break, Withered, slows and accuracy in a fight, each against the same fight without it
// (InstanceSessionPoe2.SupportHits.cs).
public class SupportHitsPoe2Tests : SkillSurveyKitPoe2
{
    public static TheoryData<string, int> StunSupports()
    {
        var data = new TheoryData<string, int>();
        foreach (var (name, value) in new[] { ("Brink I", 30), ("Brink II", 50), ("Overpowering Fury", -50),
                     ("Stun I", 50), ("Stun II", 70), ("Relentless Stun", 300) }) data.Add(name, value);
        return data;
    }

    [Theory]
    [MemberData(nameof(StunSupports))]
    // Not with Boneshatter: "Cannot cause Stun Buildup" (its cannot_heavy_stun).
    public void A_support_of_the_stun_builds_it_up_by_its_amount(string support, int more)
    {
        if (!HitSupports) return;
        (double Stun, double Damage) Share(string? with)
        {
            var s = Armed("Armour Breaker", with, 100_000);
            Assert.False(double.IsNaN(Strike(s, 0.5, 3, _ => s.MonsterLife(0) < 100_000)));
            return (s.MonsterStunShare(0), 100_000 - s.MonsterLife(0));
        }
        var plain = Share(null);
        Assert.True(plain.Stun > 0.0001, $"{plain}");
        var with = Share(support);
        // Relentless Stun's hit deals half, and stuns as four of that half.
        double damage = support == "Relentless Stun" ? 0.5 : 1;
        Assert.Equal(damage, with.Damage / plain.Damage, 2);
        Assert.Equal(1 + more / 100.0, with.Stun / with.Damage / (plain.Stun / plain.Damage), 3);
        if (support.Contains("Stun")) SupportProof.Of(support, "support_overpower_hit_damage_stun_multiplier_+%_final");
        else SupportProof.Of(support, GemNamed(support).Name == "Overpowering Fury" ? "support_fury_hit_damage_stun_multiplier_+%_final" : "support_brink_hit_damage_stun_multiplier_+%_final");
    }

    [Theory]
    [InlineData("Brink I")]
    [InlineData("Brink II")]
    public void Brink_fills_the_stun_bar_but_another_hit_must_stun(string brink)
    {
        if (!HitSupports) return;
        (bool Heavy, InstanceSessionPoe2 World, double At) Fight(string? support)
        {
            var s = Armed("Armour Breaker", support, 20_000);
            bool heavy = false;
            double t = 0.5;
            for (int n = 0; n < 120 && !heavy; n++, t += 1.2)
            {
                s.LeaveMonsterLife(0, 20_000);
                Strike(s, t, t + 1.2, at => heavy |= s.MonsterHeavyStunned(0, at));
            }
            return (heavy, s, t);
        }
        Assert.True(Fight(null).Heavy, "without it the bar fills");
        var (stunned, world, when) = Fight(brink);
        Assert.False(stunned);
        Assert.InRange(world.MonsterStunShare(0), 0.999, 1);
        WornStats.Call(world, "NoteHitSkill", 0, 0u);   // a hit of no supported skill
        WornStats.Call(world, "DamageMonster", 0, 500, when, 0, false, true, false);
        Assert.True(world.MonsterHeavyStunned(0, when));
        SupportProof.Of(brink, "cannot_cause_stun_but_allow_stun_buildup");
    }

    [Theory]
    [InlineData("Enduring Impact I", MonsterRarity.Normal, 0.099, 1)]
    [InlineData("Enduring Impact I", MonsterRarity.Normal, 0.101, 0)]
    [InlineData("Enduring Impact I", MonsterRarity.Unique, 0.999, 2)]
    [InlineData("Enduring Impact II", MonsterRarity.Normal, 0.149, 1)]
    [InlineData("Enduring Impact II", MonsterRarity.Normal, 0.151, 0)]
    [InlineData("Enduring Impact II", MonsterRarity.Unique, 0.999, 3)]
    public void Enduring_Impact_gives_charges_by_the_power_of_what_it_stuns(string support, MonsterRarity rarity, double roll, int charges)
    {
        if (!HitSupports) return;
        int After(string? with, bool heavily)
        {
            var s = Armed("Armour Breaker", with, rarity: rarity);       // Boneshatter gives charges of its own
            s.ChargeRandom = new Middle(roll);
            if (heavily) NearlyStunned(s);
            double hit = Strike(s, 0.5, 2);
            Assert.Equal(heavily, s.MonsterHeavyStunned(0, hit + 0.1));
            return s.Charges(ChargeTypePoe2.Endurance, 2);
        }
        Assert.Equal((0, 0, charges), (After(null, true), After(support, false), After(support, true)));
        SupportProof.Of(support, "surpassing_chance_x%_to_gain_endurance_charge_per_monster_power_on_heavy_stun");
    }

    [Theory]
    [InlineData("Retaliate I", 35, 0)]
    [InlineData("Retaliate II", 40, 1)]
    public void Retaliate_deals_more_and_stuns_more_with_stun_buildup(string support, int more, int stun)
    {
        if (!HitSupports) return;
        const int Life = 1_000_000;
        // `bar`: the share of the player's bar at the use; `late`: only when the swing is under way.
        (double Damage, double Stun, double Bar) Hit(string? with, double bar, bool late = false)
        {
            var s = Armed("Armour Breaker", with, Life);
            double threshold = s.PlayerStunThreshold(0.5), filled = double.NaN;
            void Fill(double at)
            {
                var own = (StunPoe2.Poise)typeof(InstanceSessionPoe2).GetField("_playerPoise", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
                (own.Buildup, own.LastHit, filled) = (threshold * bar, at, at);
            }
            if (!late) Fill(0.5);
            double hit = Strike(s, 0.5, 3, t => { if (late && double.IsNaN(filled)) Fill(t); return s.MonsterLife(0) < Life; });
            Assert.False(double.IsNaN(hit));
            return (Life - s.MonsterLife(0), s.MonsterStunShare(0), (double)WornStats.Call(s, "OwnStunBuildup", hit)!);
        }
        var plain = Hit(null, 0.5);
        var without = Hit(support, 0);
        var half = Hit(support, 0.5);
        var late = Hit(support, 0.5, late: true);
        Assert.Equal(plain.Damage, without.Damage);
        Assert.Equal(plain.Damage, late.Damage);
        Assert.InRange(half.Bar, 0.3, 0.5);
        Assert.Equal(1 + more / 100.0, half.Damage / plain.Damage, (1 + more / 100.0) / plain.Damage);     // both hits are rounded down: less than a point each
        Assert.Equal(1, without.Stun / plain.Stun, 3);
        Assert.Equal(1 + half.Bar * stun, half.Stun / half.Damage / (plain.Stun / plain.Damage), 2);
        SupportProof.Of(support, ["support_max_attack_damage_+%_final_if_current_poise_is_nonzero",
            .. stun > 0 ? new[] { "support_hit_damage_stun_multiplier_+%_final_from_current_poise" } : []]);
    }

    [Fact]
    public void Practical_Magic_gives_spells_more_damage_for_eight_seconds_after_a_heavy_stun()
    {
        if (!HitSupports) return;
        const string Stat = "spell_damage_+%_final_from_stunning_magic";
        var s = Armed("Boneshatter", "Practical Magic");
        Assert.Equal(0, s.PassiveStatBag().GetValueOrDefault(Stat));
        double light = Strike(s, 0.5, 2);
        Assert.False(double.IsNaN(light));
        Assert.Equal(0, s.PassiveStatBag().GetValueOrDefault(Stat));   // no heavy stun, no buff
        NearlyStunned(s);
        double hit = Strike(s, 2, 4, t => s.MonsterHeavyStunned(0, t));
        double from = hit, until;
        while (s.PassiveStatBag().GetValueOrDefault(Stat) == 0 && from < hit + 0.2) s.Tick(from += 0.01);
        Assert.Equal(15, s.PassiveStatBag()[Stat]);
        for (until = from; s.PassiveStatBag().GetValueOrDefault(Stat) != 0 && until < from + 20; until += 0.02) s.Tick(until);
        Assert.Equal(8, until - from, 1);

        // What it is worth to a spell.
        double Spell(int value)
        {
            var arc = Armed("Arc", null);
            arc.BonusPlayerStats[Stat] = value;
            Assert.False(double.IsNaN(Strike(arc, 0.5, 3, _ => arc.MonsterLife(0) < Many)));
            return Many - arc.MonsterLife(0);
        }
        Assert.Equal(1.15, Spell(15) / Spell(0), 2);
        SupportProof.Of("Practical Magic", "support_stunning_magic_grant_spell_damage_+%_final_buff_on_heavy_stunning", "support_stunning_magic_buff_duration_ms");
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 1, "support_stunforged_gain_X_forged_in_flame_on_striking_anvil_enemy")]
    [InlineData(MonsterRarity.Magic, 1, "support_stunforged_gain_X_forged_in_flame_on_striking_anvil_enemy")]
    [InlineData(MonsterRarity.Rare, 2, "support_stunforged_gain_X_forged_in_flame_on_striking_rare_anvil_enemy")]
    [InlineData(MonsterRarity.Unique, 3, "support_stunforged_gain_X_forged_in_flame_on_striking_unique_anvil_enemy")]
    public void Stunforged_enemies_grant_Forged_in_Flame_for_slams(MonsterRarity rarity, int grants, string stat)
    {
        if (!HitSupports) return;
        // The heavy stun without the support grants nothing, and neither does the supported strike without one.
        var plain = Armed("Boneshatter", null, rarity: rarity);
        NearlyStunned(plain);
        Assert.True(plain.MonsterHeavyStunned(0, Strike(plain, 0.5, 2) + 0.05));
        Assert.Equal(0, plain.ForgedInFlame);

        var s = Armed("Boneshatter", "Stunforged", rarity: rarity);
        s.BonusPlayerStats["attack_speed_+%"] = 100;   // the second blow 0.6 s after the first: past the half second, within the two of the stun
        Strike(s, 0.5, 2);
        Assert.Equal(0, s.ForgedInFlame);
        NearlyStunned(s);
        double stun = Strike(s, 2, 5, t => s.ForgedInFlame > 0);
        double now = stun + 0.1;
        Assert.True(s.MonsterHeavyStunned(0, now));
        Assert.Equal(grants, s.ForgedInFlame);

        // The next strike of the held key grants again.
        double swing = Strike(s, now, stun + 2, t => s.ForgedInFlame > grants);
        Assert.True(s.MonsterHeavyStunned(0, swing));
        Assert.Equal(2 * grants, s.ForgedInFlame);
        double last = now;
        while (s.ForgedInFlame == 2 * grants && last < stun + 2.5) { last += 0.01; Grant(InstanceGemsPoe2.GemSkillId(0), last); }
        Assert.InRange(last - swing, 0.45, 0.55);
        // Another strike has its own half second.
        int had = s.ForgedInFlame;
        Grant(InstanceGemsPoe2.GemSkillId(1), last);
        Assert.Equal(Math.Min(10, had + grants), s.ForgedInFlame);
        for (uint strike = 2; strike < 14; strike++) Grant(InstanceGemsPoe2.GemSkillId((int)strike), last);
        Assert.Equal(10, s.ForgedInFlame);
        void Grant(uint strike, double at) { if (s.MonsterHeavyStunned(0, at)) WornStats.Call(s, "StunforgedGrant", 0, strike, at); }

        // Blows faster than the half second: the one 0.4 s after the stun hits, and grants nothing.
        var fast = Armed("Boneshatter", "Stunforged", rarity: rarity);
        fast.BonusPlayerStats["attack_speed_+%"] = 200;
        Strike(fast, 0.5, 2);
        NearlyStunned(fast);
        double first = Strike(fast, 2, 5, t => fast.ForgedInFlame > 0);
        double next = Strike(fast, first + 0.1, first + 0.49);
        Assert.InRange(next - first, 0.3, 0.49);
        Assert.True(fast.MonsterHeavyStunned(0, next));
        Assert.Equal(grants, fast.ForgedInFlame);
        SupportProof.Of("Stunforged", stat, "support_stunforged_forged_in_flame_base_gain_cooldown_ms");
    }

    [Fact]
    public void A_slam_spends_one_Forged_in_Flame_for_a_quarter_of_its_damage_as_fire()
    {
        if (!HitSupports) return;
        (int Damage, int Left) Slam(int stacks, string skill)
        {
            var s = Armed(skill, null);
            WornStats.Set(s, "_forgedInFlame", stacks);
            Assert.False(double.IsNaN(Strike(s, 0.5, 3)));
            return (Many - s.MonsterLife(0), s.ForgedInFlame);
        }
        var (plain, one, three) = (Slam(0, "Rolling Slam"), Slam(1, "Rolling Slam"), Slam(3, "Rolling Slam"));
        Assert.Equal((0, 0, 2), (plain.Left, one.Left, three.Left));
        Assert.Equal(1.25, one.Damage / (double)plain.Damage, 2);
        Assert.Equal(one.Damage, three.Damage);
        // A strike spends none.
        Assert.Equal((Slam(0, "Boneshatter").Damage, 3), Slam(3, "Boneshatter"));
    }

    [Fact]
    public void Punch_Through_makes_the_next_arrow_deal_more_to_what_it_knocked_back()
    {
        if (!HitSupports) return;
        var plain = Armed("Armour Breaker", null);
        Assert.False(double.IsNaN(Strike(plain, 0.5, 2)));
        Assert.Equal(0, plain.MonsterEasyTarget(0));
        var s = Armed("Armour Breaker", "Punch Through");
        Strike(s, 0.5, 2);
        Assert.Equal(15, s.MonsterEasyTarget(0));
        int first = Many - s.MonsterLife(0), before = s.MonsterLife(0);
        Strike(s, 2, 4);    // a melee hit leaves it and deals no more
        Assert.Equal((first, 15), (before - s.MonsterLife(0), s.MonsterEasyTarget(0)));
        // One that does not knock back does not set it.
        var none = Armed("Boneshatter", "Punch Through");
        Assert.False(double.IsNaN(Strike(none, 0.5, 2)));
        Assert.Equal(0, none.MonsterEasyTarget(0));

        // The arrow takes it, the one after deals as before.
        (int First, int Second, int Left) Shots(int percent)
        {
            var bow = Armed("Lightning Arrow", null);
            if (percent > 0) WornStats.Set(bow, "_easyTargets", new Dictionary<int, int> { [0] = percent });
            int Shot(double at)
            {
                int life = bow.MonsterLife(0), after = life;
                Strike(bow, at, at + 2, _ => (after = bow.MonsterLife(0)) < life);
                return life - after;
            }
            return (Shot(0.5), Shot(3.5), bow.MonsterEasyTarget(0));
        }
        var (usual, easy) = (Shots(0), Shots(15));
        Assert.Equal(1.15, easy.First / (double)usual.First, 2);
        Assert.Equal((usual.Second, 0), (easy.Second, easy.Left));
        SupportProof.Of("Punch Through", "apply_attack_projectile_weakness_%_on_knockback");
    }

    [Fact]
    public void Compound_Fracture_aggravates_the_bleeding_of_a_heavily_stunned_enemy()
    {
        if (!HitSupports) return;
        // One hit that bleeds and, `heavily`, stuns; a second, that does not bleed, and what the bleeding deals in the two seconds after it.
        double Bleeding(string? with, bool heavily)
        {
            var s = Armed("Armour Breaker", with);
            s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
            if (heavily) NearlyStunned(s);
            double hit = Strike(s, 0.5, 1.5);
            Assert.False(double.IsNaN(hit));
            s.BonusPlayerStats.Remove("base_chance_to_inflict_bleeding_%");
            WornStats.Call(s, "ForgetCombatStats");
            int before = s.MonsterLife(0), last = before, biggest = 0;
            double second = double.NaN;
            Strike(s, 1.5, 4, t =>
            {
                if (last - s.MonsterLife(0) is var lost && lost > biggest) (biggest, second) = (lost, t);
                last = s.MonsterLife(0);
                return false;
            });
            Assert.Equal(heavily, s.MonsterHeavyStunned(0, second));
            int left = s.MonsterLife(0);
            for (double t = 4; t < 6; t += Frame) s.Tick(t);
            return left - s.MonsterLife(0);
        }
        double plain = Bleeding(null, true);
        Assert.True(plain > 50, $"{plain}");
        Assert.Equal(1, Bleeding("Compound Fracture", false) / plain, 2);
        Assert.Equal(2, Bleeding("Compound Fracture", true) / plain, 1);
        SupportProof.Of("Compound Fracture", "support_rupture_aggravate_bleeding_on_hitting_heavy_stunned_enemy");
    }

    // A bleeding that comes after the aggravated one is not aggravated; only the stronger of them deals its damage.
    [Fact]
    public void A_later_bleeding_is_not_aggravated()
    {
        if (!HitSupports) return;
        double Loses(double first, double later)
        {
            var s = Armed("Armour Breaker", null);
            s.BleedMonster(0, first, 20, 0.5);
            WornStats.Call(s, "AggravateBleeding", 0);
            if (later > 0) s.BleedMonster(0, later, 20, 0.5);
            int life = s.MonsterLife(0);
            for (double t = 0.5; t < 5.5; t += Frame) s.Tick(t);
            return (life - s.MonsterLife(0)) / 5.0;
        }
        Assert.Equal(200, Loses(100, 0), 10.0);
        Assert.Equal(200, Loses(100, 150), 10.0);
        Assert.Equal(300, Loses(100, 300), 15.0);
    }

    // Two aggravated ones of the same strength: one of them deals its damage, not neither.
    [Fact]
    public void Two_equal_aggravated_bleedings_deal_the_damage_of_one()
    {
        if (!HitSupports) return;
        var s = Armed("Armour Breaker", null);
        for (int k = 0; k < 2; k++)
        {
            s.BleedMonster(0, 100, 20, 0.5);
            WornStats.Call(s, "AggravateBleeding", 0);
        }
        int life = s.MonsterLife(0);
        for (double t = 0.5; t < 5.5; t += Frame) s.Tick(t);
        Assert.Equal(200, (life - s.MonsterLife(0)) / 5.0, 10.0);
    }

    [Theory]
    [InlineData("Vanguard I", 10, 10)]
    [InlineData("Vanguard II", 10, 15)]
    public void Vanguard_guards_when_its_skill_stuns(string support, int light, int heavy)
    {
        if (HitSupports) VanguardGuards(support, 1, light, heavy);
    }

    [Theory]
    [InlineData("Armour Demolisher I", 1.5)]
    [InlineData("Armour Demolisher II", 1.7)]
    public void Armour_Demolisher_breaks_more(string support, double more)
    {
        if (!HitSupports) return;
        int Broken(string? with)
        {
            var s = Armed("Armour Breaker", with, armour: 1_000_000);
            Assert.False(double.IsNaN(Strike(s, 0.5, 3)));
            return 1_000_000 - s.MonsterArmour(0, 3);
        }
        int plain = Broken(null);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(more, Broken(support) / (double)plain, 2);
        SupportProof.Of(support, "support_increased_armour_break_armour_break_amount_+%_final");
    }

    [Theory]
    [InlineData("Open Wound")]
    [InlineData("Open Wound II")]
    public void Open_Wound_makes_the_bleeding_take_more_physical_damage(string support)
    {
        if (!HitSupports) return;
        (double First, double Then, int Taken, double Until) Fight(string? with)
        {
            var s = Armed("Armour Breaker", with);
            s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
            double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) < Many);
            int first = Many - s.MonsterLife(0), taken = s.MonsterPhysicalTaken(0, hit);
            // The bleeding alone, for its next five seconds.
            for (double t = hit + Frame; t < hit + 5; t += Frame) s.Tick(t);
            double then = Many - first - s.MonsterLife(0), end = hit;
            while (s.MonsterPhysicalTaken(0, end) > 0) end += 0.01;
            return (first, then, taken, end - hit);
        }
        var plain = Fight(null);
        var wound = Fight(support);
        Assert.True(plain.Then > 100, $"{plain}");
        Assert.Equal(plain.First, wound.First);
        Assert.Equal((0, 15), (plain.Taken, wound.Taken));
        Assert.Equal(1.15, wound.Then / plain.Then, 2);
        Assert.Equal(8 * (support == "Open Wound II" ? 1.15 : 1), wound.Until, 1);

        // And a hit of another source: 1000 physical damage on the bleeding one.
        var world = Armed("Armour Breaker", support);
        world.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
        double at = Strike(world, 0.5, 3, _ => world.MonsterLife(0) < Many);
        Assert.Equal(1.15, world.MonsterTakenMore(0, Poe2SkillKinds.Element.Physical, at), 6);
        SupportProof.Of(support, "support_physical_damage_taken_while_bleeding_+%");
    }

    [Fact]
    public void Corrosion_breaks_armour_with_a_share_of_the_poison()
    {
        if (!HitSupports) return;
        (int Broken, int Poison) Fight(string? with, MonsterRarity rarity)
        {
            var s = Armed("Mace Strike", with, rarity: rarity, armour: 10_000_000);
            s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
            s.BonusPlayerStats["base_poison_effect_+%"] = 900;
            Strike(s, 0.5, 3, _ => s.MonsterLife(0) < Many);
            int first = s.MonsterLife(0), whole = s.MonsterArmour(0, 3);
            for (double t = 3; t < 8; t += Frame) s.Tick(t);
            return (whole - s.MonsterArmour(0, 8), first - s.MonsterLife(0));
        }
        var (broken, poison) = Fight("Corrosion", MonsterRarity.Unique);
        Assert.True(poison > 300, $"{poison}");
        Assert.InRange(broken / (0.3 * poison), 0.98, 1.001);
        // "Players Break 3 times Armour against Normal Monsters".
        (broken, poison) = Fight("Corrosion", MonsterRarity.Normal);
        Assert.InRange(broken / (0.9 * poison), 0.98, 1.001);
        Assert.Equal(0, Fight(null, MonsterRarity.Unique).Broken);
        SupportProof.Of("Corrosion", "armour_break_for_%_of_poison_damage_over_poison_duration");
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Heightened Accuracy I")]
    [InlineData("Heightened Accuracy II")]
    public void Heightened_Accuracy_hits_as_often_as_its_accuracy_says(string support)
    {
        if (!HitSupports) return;
        const int Uses = 60, Evasion = 12_000;
        double Hits(string? with, int evasion, bool full)
        {
            var s = Armed("Mace Strike", with, evasion: evasion);
            int hits = 0;
            for (int n = 0; n < Uses; n++)
            {
                if (full) s.LeaveMonsterLife(0, Many);
                else if (n == 0) s.LeaveMonsterLife(0, Many - 10);
                if (!double.IsNaN(Strike(s, 0.5 + n * 2, 2.4 + n * 2))) hits++;
            }
            return hits / (double)Uses;
        }
        double plain = Armed("Mace Strike", null).PlayerAccuracy(0.5);
        double Chance(double accuracy) => Poe2OffenceCalc.HitChance((int)accuracy, Evasion);
        double without = Hits(null, Evasion, false), with = Hits(support, Evasion, false);
        Assert.InRange(without, Chance(plain) - 0.06, Chance(plain) + 0.06);
        Assert.InRange(with, Chance(plain * 1.5) - 0.06, Chance(plain * 1.5) + 0.06);
        Assert.True(with > without + 0.04, $"{without} {with}");
        // The rating itself: the share of the hits alone would not tell 50% from 75%.
        Assert.Equal(1.5, Armed("Mace Strike", support).GemModifiers(First).AccuracyMore, 6);
        SupportProof.Of(support, "support_additional_accurary_rating_+%_final");
        if (support != "Heightened Accuracy II") return;
        Assert.Equal(1, Hits(support, 10_000_000, true));
        Assert.InRange(Hits("Heightened Accuracy I", 10_000_000, true), 0, 0.2);
        SupportProof.Of(support, "cannot_miss_against_full_life_enemies");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.999)]
    public void Withering_Touch_withers_by_the_share_of_the_ailment_threshold(double share)
    {
        if (!HitSupports) return;
        const int Life = 3_000;   // without the levels' table the threshold is the life
        var s = Armed("Chaos Bolt", "Withering Touch", Life, share: share);
        double hit = Strike(s, 0.5, 4, _ => s.MonsterLife(0) < Life);
        double chance = 175.0 * (Life - s.MonsterLife(0)) / s.MonsterAilmentThreshold(0);
        var bolt = GemNamed("Chaos Bolt");      // inflicts some of its own with each hit, for as long
        int own = bolt.Effect.Stat(bolt.At(bolt.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel))!.Combat!, 0, "apply_x_wither_on_hit");
        int expected = own + (int)(chance / 100) + (share * 100 < chance % 100 ? 1 : 0);
        Assert.InRange(chance, 1, 900);
        Assert.Equal(expected, s.MonsterWithered(0, hit));
        if (expected > 0)
        {
            Assert.Equal(expected, s.MonsterWithered(0, hit + 3.95));
            Assert.Equal(0, s.MonsterWithered(0, hit + 4.05));
            SupportProof.Of("Withering Touch", "withered_on_hit_chance_%_for_every_100%_target_ailment_threshold_dealt_as_chaos_damage", "support_withered_base_duration_ms");
        }
        // Three times the threshold: 525 %, five of them and the rest as a chance.
        var m = s.GemModifiers(InstanceGemsPoe2.GemSkillId(0));
        WornStats.Call(s, "WitherOnHit", InstanceGemsPoe2.GemSkillId(0), m, 0, 3 * s.MonsterAilmentThreshold(0), 20.0);
        Assert.Equal(share == 0 ? 6 : 5, s.MonsterWithered(0, 20));
        SupportProof.Of("Withering Touch", "wither_on_hit_chance_rollovercapped");
    }

    [Fact]
    public void Intense_Agony_deals_more_when_inflicted_on_full_life()
    {
        if (!HitSupports) return;
        double Rate(string skill, string? with, bool full)
        {
            var s = Armed(skill, with);
            if (!full) s.LeaveMonsterLife(0, Many - 1);
            for (double t = 0.5; t < 0.55; t += Frame) s.Tick(t);
            double rate = 0;
            Strike(s, 0.6, 4, _ => (rate = s.MonsterSpellDot(0)) > 0);
            return rate;
        }
        foreach (string skill in new[] { "Contagion", "Essence Drain" })
        {
            double plain = Rate(skill, null, true);
            Assert.True(plain > 1, $"{skill} {plain}");
            Assert.Equal(1.5, Rate(skill, "Intense Agony", true) / plain, 2);
            Assert.Equal(1, Rate(skill, "Intense Agony", false) / plain, 2);
        }
        SupportProof.Of("Intense Agony", "support_chaotic_assassination_damage_over_time_+%_final_against_full_life_enemies");
    }

    [Fact]
    public void Slow_Potency_slows_more()
    {
        if (!HitSupports) return;
        double Chill(string? with, int life)
        {
            var s = Armed("Ice Nova", with, life);
            double slow = 0;
            Strike(s, 0.5, 3, t => (slow = s.MonsterChillSlow(0, t)) > 0);
            return slow;
        }
        // A life (the ailment threshold here) whose chill the support does not lift over the most a chill slows (50 %).
        int life = Enumerable.Range(1, 60).Select(k => k * 1_000).FirstOrDefault(l => Chill(null, l) is >= 0.3 and < 0.43);
        Assert.NotEqual(0, life);
        Assert.Equal(1.15, Chill("Slow Potency", life) / Chill(null, life), 2);

        double Curse(string? with)
        {
            var s = Armed("Temporal Chains", with);
            double speed = 1;
            Strike(s, 0.5, 5, t => (speed = s.MonsterActionSpeed(0, t)) < 1);
            return 1 - speed;
        }
        double chains = Curse(null);
        Assert.True(chains > 0.1, $"{chains}");
        // The curse's value is a whole percent, as the client works it out (0x1428183a0 and its kin).
        Assert.Equal(Math.Round(115 * chains, MidpointRounding.AwayFromZero), 100 * Curse("Slow Potency"), 6);
        SupportProof.Of("Slow Potency", "base_debuff_slow_magnitude_+%");
    }

    [Theory]
    [InlineData("Steadfast I", 1)]
    [InlineData("Steadfast II", 2)]
    public void Steadfast_lifts_the_thresholds_while_its_skill_is_channelled(string support, double ailment)
    {
        if (!HitSupports) return;
        var s = Armed("Flameblast", support);
        double stun = s.PlayerStunThreshold(0.45), other = s.PlayerAilmentThreshold(0.45);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 0.5);
        for (double t = 0.51; t < 0.9; t += Frame) s.Tick(t);
        Assert.Equal(1.5, s.PlayerStunThreshold(0.89) / stun, 6);
        Assert.Equal(ailment, s.PlayerAilmentThreshold(0.89) / other, 6);
        s.Handle(Release, 0.9);
        for (double t = 0.91; t < 3; t += Frame) s.Tick(t);
        Assert.Equal(1, s.PlayerStunThreshold(2.99) / stun, 6);
        Assert.Equal(1, s.PlayerAilmentThreshold(2.99) / other, 6);
        SupportProof.Of(support, [.. new[] { "support_steadfast_stun_threshold_+%_final_while_channelling" }, .. ailment > 1 ? new[] { "support_steadfast_ailment_threshold_+%_final_while_channelling" } : []]);
    }
}
