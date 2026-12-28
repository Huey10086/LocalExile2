using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The supports whose "more" asks for a state of the player or of the skill's use (InstanceSessionPoe2.SupportState.cs), each in a
// fight against the same fight without the support or without the state.
public class SupportStatePoe2Tests : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Burgeon I", 2.5, 20)]
    [InlineData("Burgeon I", 5.5, 40)]
    [InlineData("Burgeon II", 1.5, 20)]
    [InlineData("Burgeon II", 3.5, 40)]
    public void Burgeon_grows_with_the_whole_seconds_channelled(string support, double seconds, int more)
    {
        if (!HitSupports) return;
        double plain = Hit(Equipped("Flameblast", null, []), 0.5, held: seconds), grown = Hit(Equipped("Flameblast", support, []), 0.5, held: seconds);
        Assert.True(plain > 200, $"{plain}");
        Assert.Equal(1 + more / 100.0, grown / plain, 2);
        SupportProof.Of(support, more == 40 ? "support_channelling_damage_cap" : "support_chanelling_damage_+%_final_per_second_channelling");
    }

    [Fact]
    public void Charge_Inhibitor_deals_more_with_a_charge_and_keeps_it()
    {
        if (!HitSupports) return;
        double Fight(string skill, string? support, bool charged, out int left)
        {
            var s = Equipped(skill, support, []);
            if (charged) s.GainCharges(ChargeTypePoe2.Power, 2, 0.45);
            double hit = Hit(s, 0.5);
            left = ((SkillChargesPoe2)Hidden(s, "_charges")!).Count(ChargeTypePoe2.Power, 0.6);
            return hit;
        }
        double plain = Fight("Ice Nova", null, true, out _);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(1.15, Fight("Ice Nova", "Charge Inhibitor", true, out _) / plain, 2);
        Assert.Equal(1, Fight("Ice Nova", "Charge Inhibitor", false, out _) / plain, 2);
        int LeftByBarrage(string? support)
        {
            var s = Equipped("Barrage", support, []);
            s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.45);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 0.5);
            To(s, 0.5, 2);
            return ((SkillChargesPoe2)Hidden(s, "_charges")!).Count(ChargeTypePoe2.Frenzy, 2);
        }
        Assert.Equal((0, 2), (LeftByBarrage(null), LeftByBarrage("Charge Inhibitor")));
        SupportProof.Of("Charge Inhibitor", "support_charge_inhibitor_damage_+%_final_if_you_have_charge", "cannot_consume_power_frenzy_endurance_charges");
    }

    [Theory]
    [InlineData("Stoicism I", 4)]
    [InlineData("Stoicism II", 5)]
    public void Stoicism_grows_each_second_to_20_percent_and_a_roll_ends_it(string support, int each)
    {
        if (!HitSupports) return;
        double At(string? with, double when, bool roll)
        {
            var s = Equipped("Mace Strike", with, []);
            To(s, 0.5, when);
            if (roll) WornStats.Set(s, "_noFearFrom", when);
            return Hit(s, when);
        }
        double plain = At(null, 3.1, false);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(1 + 3 * each / 100.0, At(support, 3.1, false) / plain, 2);
        Assert.Equal(1.2, At(support, 12, false) / plain, 2);
        Assert.Equal(1, At(support, 12, true) / plain, 2);
        SupportProof.Of(support, "support_no_fear_damage_+%_final_per_second_up_to_30%", "skill_using_no_fear");
    }

    [Fact]
    public void A_dodge_roll_takes_the_time_of_Stoicism()
    {
        if (!HitSupports) return;
        var s = Equipped("Mace Strike", "Stoicism I", []);
        To(s, 0.5, 6);
        var row = Poe2StartingSkills.DodgeRollId;
        s.Handle(PresetWorldPoe2.UseAt(row, 20, 0), 6);
        Assert.Equal(6, (double)Hidden(s, "_noFearFrom")!, 2);
    }

    [Fact]
    public void Rising_Tempest_counts_the_elements_of_the_skills_used()
    {
        if (!HitSupports) return;
        double Last(string? support, int others, double wait = 0)
        {
            var s = Equipped("Ice Nova", support, ["Fireball", "Arc"]);
            double t = 0.5;
            for (byte k = 1; k <= others; k++, t += 2) { Hit(s, t, k); To(s, t + 1.6, t + 2); }
            To(s, t, t + wait);
            return Hit(s, t + wait);
        }
        double plain = Last(null, 0);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(1.12, Last("Rising Tempest", 0) / plain, 2);
        Assert.Equal(1.36, Last("Rising Tempest", 2) / plain, 2);
        Assert.Equal(1.12, Last("Rising Tempest", 2, 9) / plain, 2);
        SupportProof.Of("Rising Tempest", "support_elemental_damage_+%_final_per_different_elemental_skill_used_in_the_past_8_seconds");
    }

    [Theory]
    [InlineData("Fresh Clip", 1, 8)]
    [InlineData("Rapid Clip", 2, 4)]
    public void A_clip_counts_the_bolts_reloaded(string support, int each, int seconds)
    {
        if (!HitSupports) return;
        const string Rounds = "Armour Piercing Rounds";
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        double Shot(string? with, double wait, out int bolts)
        {
            var s = Equipped(Rounds, with, []);
            Hit(s, 0.5, held: 0.02);   // loads; nothing flies
            bolts = s.LoadedBolts(skill);
            double loaded = (double)Hidden(s, "_attackFreeAt")!;
            To(s, 3.6, loaded + wait);
            return Hit(s, loaded + wait);
        }
        double plain = Shot(null, 3.6, out int n);
        Assert.True(plain > 50 && n > 1, $"{plain} {n}");
        Assert.InRange(Shot(support, 3.6 - (seconds == 4 ? 0.2 : 0), out _), plain * (1 + each * n / 100.0) - 1, plain * (1 + each * n / 100.0) + 1);   // whole damage
        Assert.Equal(1, Shot(support, seconds + 1, out _) / plain, 2);
        SupportProof.Of(support, $"support_damage_+%_final_per_crossbow_bolt_reloaded_in_past_{seconds}_seconds");
    }

    [Theory]
    [InlineData("Profanity", 0, 1, 0)]
    [InlineData("Profanity", 3, 1.3, 1)]
    [InlineData("Pervasive Profanity", 3, 1.15, 3)]
    [InlineData("Pervasive Profanity", 12, 1.5, 10)]   // "up to 10"
    public void Profanity_consumes_corpses_for_chaos_damage(string support, int corpses, double more, int consumed)
    {
        if (!HitSupports) return;
        int most = Math.Max(3, corpses);
        double Fight(string? with, out int left)
        {
            var s = Equipped("Chaos Bolt", with, [], [Still(205, 200, Many), .. Enumerable.Range(0, most).Select(k => Still(195 - 3 * (k / 6), 191 + 3 * (k % 6), 100))]);
            for (int k = 1; k <= corpses; k++) WornStats.Call(s, "DamageMonster", k, 1_000, 0.45, 0, false, true, false);
            double hit = Hit(s, 0.5);
            left = Enumerable.Range(1, most).Count(k => (bool)WornStats.Call(s, "UsableCorpse", k)!);
            return hit;
        }
        double plain = Fight(null, out int all), dealt = Fight(support, out int left);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal((corpses, corpses - consumed), (all, left));
        Assert.Equal(more, dealt / plain, 2);
        if (consumed > 0)
            SupportProof.Of(support, support == "Profanity" ? "support_chaos_damage_+%_final_if_corpse_consumed_on_use" : "support_chaos_damage_+%_final_per_corpse_consumed_on_use",
                "skill_consume_up_to_X_corpses_on_use");
    }

    [Theory]
    [InlineData(55, 1)]    // 5.98 m
    [InlineData(40, 0)]    // 4.35 m
    public void Profanity_reaches_five_metres(int cells, int left)
    {
        if (!HitSupports) return;
        foreach (string support in new[] { "Profanity", "Pervasive Profanity" })
        {
            var s = Equipped("Chaos Bolt", support, [], Still(205, 200, Many), Still(200, 200 - cells, 100));
            WornStats.Call(s, "DamageMonster", 1, 1_000, 0.45, 0, false, true, false);
            Hit(s, 0.5);
            Assert.Equal(left == 1, (bool)WornStats.Call(s, "UsableCorpse", 1)!);
            SupportProof.Of(support, "skill_consume_corpse_within_X_units_on_use");
        }
    }

    [Fact]
    public void Find_Weakness_makes_critical_hits_likelier_for_eight_seconds()
    {
        if (!HitSupports) return;
        var s = Equipped("Mace Strike", "Find Weakness", []);
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        double chance = s.PlayerAttackCriticalChance(skill, 0.5);
        Assert.InRange(chance, 1, 50);
        s.CombatRandom = new Middle((chance + 4.5) / 100);   // critical only with the five more
        double first = Hit(s, 0.5);
        Assert.False(s.LastAttackCritical);
        Assert.Equal(5, s.MonsterCriticalWeakness(0, 1.5));
        To(s, 3, 4);
        double second = Hit(s, 4);
        Assert.True(s.LastAttackCritical, $"{first} {second}");
        Assert.True(second > first * 1.5, $"{first} {second}");
        To(s, 5, 12);
        Assert.Equal(0, s.MonsterCriticalWeakness(0, 12));   // the second hit found it wounded
        Hit(s, 12);
        Assert.False(s.LastAttackCritical);
        SupportProof.Of("Find Weakness", "apply_X_stacks_of_critical_weakness_on_hit_vs_enemies_on_full_life");
        for (int n = 0; n < 3; n++) WornStats.Call(s, "WeakenToCriticals", 0, 5, skill, 20.0);
        Assert.Equal(10, s.MonsterCriticalWeakness(0, 20));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Find_Weakness_lays_nothing_on_a_boss_that_one_hit_beats(bool beaten)
    {
        if (!HitSupports) return;
        var s = BossBeatenPoe2Tests.Boss(Equipped("Mace Strike", "Find Weakness", [], Still(205, 200, beaten ? 5 : Many)), beaten: false);
        Hit(s, 0.5);
        Assert.Equal((beaten, beaten ? 0 : 5), (s.MonsterLife(0) == 1, s.MonsterCriticalWeakness(0, 1.5)));
    }

    // A gem attack's cooldown: by single clicks and with the key held, on a monster and at the ground.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void An_attack_waits_for_its_cooldown(bool held, bool onMonster)
    {
        if (!HitSupports) return;
        uint grenade = InstanceGemsPoe2.GemSkillId(1);
        var s = Equipped("Armour Piercing Rounds", null, ["Flash Grenade"]);
        List<double> thrown = [];
        double last = 0;
        void Note(double t)
        {
            if (s.LastPlayerAction is { } a && a.SkillId == grenade && a.Start != last) { last = a.Start; thrown.Add(t); }
        }
        byte[] use = onMonster ? PresetWorldPoe2.UseOn(grenade, s.MonsterId(0), 205, 200) : PresetWorldPoe2.UseAt(grenade, 5, 0);
        if (held) s.Handle(use, 1);
        for (double t = 1; t < 13; t += Frame)
        {
            if (!held) { s.Handle(use, t); Note(t); s.Handle(Release, t + 0.001); }
            s.Tick(t + 0.002);
            Note(t);
        }
        Assert.Equal(3, thrown.Count);                         // 5 s each: at 1, 6 and 11
        Assert.InRange(thrown[1] - thrown[0], 4.9, 5.15);
        Assert.InRange(thrown[2] - thrown[1], 4.9, 5.15);
    }

    // A Spirit gem's (InstanceSessionPoe2.ShardScavenger.cs), here for the crossbow: 7 s between two at level 1, 6.05 s at level 20.
    [Theory]
    [Trait("Confirms", "ShardScavengerPlayer")]
    [InlineData("Shard Scavenger", 1, 7.0, true)]
    [InlineData("Shard Scavenger", 20, 6.05, true)]
    [InlineData("Berserk", 20, 6.05, false)]
    public void A_consumed_freeze_reloads_gives_a_grenade_back_and_saves_bolts(string spirit, int level, double cooldown, bool saved)
    {
        if (!HitSupports) return;
        uint rounds = InstanceGemsPoe2.GemSkillId(0), grenade = InstanceGemsPoe2.GemSkillId(2);
        var s = Equipped("Armour Piercing Rounds", null, [$"{spirit}:{level}", "Flash Grenade"]);
        void Consume(double at)
        {
            s.FreezeMonster(0, at + 1);
            WornStats.Call(s, "ConsumeFreeze", 0, at);
            Assert.False(s.IsMonsterFrozen(0, at));
        }
        Hit(s, 1);                                             // loads
        int full = s.LoadedBolts(rounds);
        Assert.True(full > 8, $"{full}");
        for (int n = 0; n < 3; n++) Hit(s, 5 + 4 * n);
        Assert.Equal(full - 3, s.LoadedBolts(rounds));
        Hit(s, 17, slot: 2);
        double thrown = s.CooldownEnds(grenade)!.Value;
        Assert.True(thrown > 20.25, $"{thrown}");
        Consume(20.2);
        Assert.Equal(saved ? full : full - 3, s.LoadedBolts(rounds));
        Assert.Equal(saved ? null : thrown, s.CooldownEnds(grenade));
        Hit(s, 20.3);                                          // within the 3 s
        Assert.Equal(saved ? full : full - 4, s.LoadedBolts(rounds));
        Hit(s, 24);                                            // and after them
        int left = s.LoadedBolts(rounds);
        Assert.Equal(saved ? full - 1 : full - 5, left);
        Consume(20.1 + cooldown);                                           // too soon
        Assert.Equal(left, s.LoadedBolts(rounds));
        Consume(20.4 + cooldown);
        Assert.Equal(saved ? full : full - 5, s.LoadedBolts(rounds));
    }
}
