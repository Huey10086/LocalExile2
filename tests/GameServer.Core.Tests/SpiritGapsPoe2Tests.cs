using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the audit of the Spirit gems could take away from their data without a test that noticed: flags, cooldowns, critical
/// chances, limits.</summary>
public class SpiritGapsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    // ---- Heralds ----

    // All of it is cold, so armour takes nothing; evasion counts for nothing; it chills and never freezes.
    [Theory]
    [Trait("Confirms", "HeraldOfIcePlayer")]
    [InlineData(1, 0.70)]
    [InlineData(20, 2.86)]
    public void Herald_of_Ices_explosion_is_cold_never_misses_and_never_freezes(int level, double share)
    {
        if (!Ready) return;
        const int Life = 2_000_000_000, Hits = 200;
        // The third one's life is twice a middle explosion: a slow of half, above the least of 30 %.
        var (least, greatest) = Fight("ArmourBreakerPlayer", 1, "HeraldOfIcePlayer", level).MainHandRange();
        uint weak = (uint)((least + greatest) * share);
        var s = Fight("ArmourBreakerPlayer", 1, "HeraldOfIcePlayer", level, monsters: [Still(200, 1000), Hard(205, Life, 1_000_000, 1_000_000), Still(206, weak)]);
        s.StunBar = s.CombatRules = true;
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.99);           // no critical hits
        bool chilled = false;
        for (int k = 0; k < Hits; k++)
        {
            s.LeaveMonsterLife(2, (int)weak);
            int before = s.MonsterLife(1);
            Each(WornStats.Call(s, "HeraldExplodes", "HeraldOfIcePlayer", (205, 200), 0.0, 1.0 + k * 0.01));
            Assert.True(s.MonsterLife(1) < before);
            chilled |= s.HasBuff(s.MonsterId(2), "chilled", 1.0 + k * 0.01);
            Assert.False(s.IsMonsterFrozen(2, 1.0 + k * 0.01));
        }
        Assert.True(chilled);
        Assert.Equal(0, s.MonsterBars(2).Freeze);
        var (low, high) = s.MainHandRange();
        Assert.InRange((Life - s.MonsterLife(1)) / (double)Hits / ((low + high) / 2.0 * share), 0.95, 1.05);
    }

    [Theory]
    [Trait("Confirms", "HeraldOfBloodPlayer")]
    [InlineData(1, 4, 6)]
    [InlineData(20, 107, 160)]
    public void Herald_of_Bloods_explosion_never_misses_and_never_bleeds(int level, int low, int high)
    {
        if (!Ready) return;
        var s = With(Fight("ArmourBreakerPlayer", 1, "HeraldOfBloodPlayer", level, monsters: [Hard(205, 1_000_000_000, 0, 1_000_000)]), ("base_chance_to_inflict_bleeding_%", 100));
        s.CombatRules = true;
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.99);
        for (int k = 0; k < 100; k++)
        {
            int before = s.MonsterLife(0);
            Each(WornStats.Call(s, "HeraldExplodes", "HeraldOfBloodPlayer", (205, 200), 0.0, 1.0 + k * 0.01));
            Assert.InRange(before - s.MonsterLife(0), low, high);
        }
        Assert.Equal(0, s.MonsterSpellDot(0));

        // The chance is a real one: the mace's own hit bleeds with it.
        s = With(Fight("ArmourBreakerPlayer", 1, "HeraldOfBloodPlayer", level), ("base_chance_to_inflict_bleeding_%", 100));
        Use(s, Slot(0), 1);
        Assert.True(s.MonsterSpellDot(0) > 0);
    }

    // ---- Arctic Armour ----

    [Theory]
    [Trait("Confirms", "ArcticArmourPlayer")]
    [InlineData(1, 2)]
    [InlineData(20, 5)]
    public void Arctic_Armour_answers_once_a_quarter_of_a_second(int level, int stages)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "ArcticArmourPlayer", level);
        Run(s, 1, 8);
        Assert.Equal(stages, s.ArcticArmourStages);
        int Answered(double at) { int before = s.MonsterLife(0); Each(WornStats.Call(s, "ArcticArmourBurst", 0, at)); return before - s.MonsterLife(0); }
        Assert.True(Answered(8) > 0);
        Assert.Equal(0, Answered(8.24));
        Assert.Equal(stages - 1, s.ArcticArmourStages);
        Assert.True(Answered(8.26) > 0);
        Assert.Equal(stages - 2, s.ArcticArmourStages);
        if (stages == 2) Assert.Equal(0, Answered(9));                       // no stage, no answer
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ArcticArmourPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Arctic_Armours_answer_freezes_chills_and_is_critical_by_its_own_numbers(int level)
    {
        if (!Ready) return;
        var data = Gem("ArcticArmourPlayer");
        var cold = data.At(level)!.Combat!.Sets!.First(x => x.Damage.Count > 0).Damage["cold"];
        var s = Fight("ArmourBreakerPlayer", 1, "ArcticArmourPlayer", level, monsters: Still(205, 100_000_000));
        s.StunMessages = true;
        s.CombatRules = true;
        int Answer(double at)
        {
            WornStats.Set(s, "_arcticStages", 1);
            WornStats.Set(s, "_arcticReady", 0.0);
            int before = s.MonsterLife(0);
            Each(WornStats.Call(s, "ArcticArmourBurst", 0, at));
            return before - s.MonsterLife(0);
        }
        // Eleven in a hundred are critical.
        const int Hits = 4000;
        int critical = 0;
        for (int k = 0; k < Hits; k++) if (Answer(2) > cold.Max) critical++;
        double spread = 4 * Math.Sqrt(0.11 * 0.89 / Hits);
        if (level == 20) Assert.InRange(critical / (double)Hits, 0.11 - spread, 0.11 + spread);
        output.WriteLine($"{critical} critical of {Hits}");

        // Three times the freeze build-up and four times the chill of the same damage by a spell without either. The enemy's life is such
        // that a hit is about a tenth of its ailment threshold: four tenths of a slow, and none at all without (30 % is the least).
        double perLife = s.MonsterAilmentThreshold(0) / 100_000_000;
        uint life = (uint)((cold.Min + cold.Max) / 2.0 / 0.1 / perLife);
        InstanceSessionPoe2 Fresh()
        {
            var t = Fight("ArmourBreakerPlayer", 1, "ArcticArmourPlayer", level, monsters: Still(205, life));
            t.StunBar = t.StunMessages = t.CombatRules = true;           // the bar keeps the freeze build-up
            t.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.5);
            return t;
        }
        var burst = Fresh();
        WornStats.Set(burst, "_arcticStages", 1);
        Each(WornStats.Call(burst, "ArcticArmourBurst", 0, 2.0));
        int dealt = (int)life - burst.MonsterLife(0);
        Assert.InRange(dealt, cold.Min, cold.Max);
        var plain = Fresh();
        plain.ColdAilments(Slot(1), new Dictionary<string, int>(), 0, dealt, 2);
        output.WriteLine($"dealt {dealt} of {life}, threshold {plain.MonsterAilmentThreshold(0)}, freeze {plain.MonsterBars(0).Freeze} {burst.MonsterBars(0).Freeze}, chill {plain.MonsterChillSlow(0, 2)} {burst.MonsterChillSlow(0, 2)}");
        Assert.True(plain.MonsterBars(0).Freeze > 0);
        Assert.Equal(3, burst.MonsterBars(0).Freeze / plain.MonsterBars(0).Freeze, 2);
        Assert.Equal(4 * dealt / plain.MonsterAilmentThreshold(0), burst.MonsterChillSlow(0, 2), 0.02);
        Assert.Equal(0, plain.MonsterChillSlow(0, 2));
    }

    // ---- Briarpatch ----

    [Theory]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData(1, 9)]
    [InlineData(20, 256)]
    public void Thorny_ground_reaches_three_metres_takes_the_thorns_modifiers_and_only_one_is_there(int level, int stored)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Grown(params (string, int)[] stats)
        {
            var s = With(Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", level, monsters: [Still(200, 100_000_000), .. Enumerable.Range(206, 45).Select(x => Still(x, 100_000_000))]), stats);
            s.GroundEffectsEnabled = true;
            s.CombatRules = true;
            s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.99);
            DealtPhysical(s, 1_000_000, 1);
            Each(WornStats.Call(s, "GrowBriar", (200, 200), 1.0));
            Run(s, 1, 1.6);                                                 // past the ground's first tick
            return s;
        }
        var plain = Grown();
        int lost = 100_000_000 - plain.MonsterLife(0);
        Assert.InRange(lost, stored - 1, stored + 1);
        int reach = Enumerable.Range(1, 45).Where(i => plain.MonsterLife(i) < 100_000_000).Select(i => 5 + i).DefaultIfEmpty(0).Max();
        Assert.InRange(reach - 30 * Unit, 0, 4);
        Assert.InRange((100_000_000 - Grown(("thorns_damage_+%", 100)).MonsterLife(0)) / (double)lost, 1.9, 2.1);

        // A second one, once the eight seconds do not hold it back, takes the place of the first.
        WornStats.Set(plain, "_briarReady", 0.0);
        DealtPhysical(plain, 1_000_000, 2);
        Each(WornStats.Call(plain, "GrowBriar", (230, 200), 2.0));
        Assert.Equal((230.0, 200.0), Assert.Single(plain.GroundEffectsNow, g => g.Type == "Briarpatch").Centre);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "BriarpatchPlayer")]
    [InlineData(1, 9)]
    [InlineData(20, 256)]
    public void Thorny_ground_is_critical_ten_times_in_a_hundred(int level, int stored)
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, "BriarpatchPlayer", level);
        s.GroundEffectsEnabled = true;
        s.CombatRules = true;
        const int Patches = 1500;
        int critical = 0;
        for (int k = 0; k < Patches; k++)
        {
            double at = 1 + k * 0.6;
            WornStats.Set(s, "_briarReady", 0.0);
            DealtPhysical(s, 1_000_000, at);
            int before = s.MonsterLife(0);
            Each(WornStats.Call(s, "GrowBriar", (205, 200), at));
            Run(s, at, at + 0.55);
            int lost = before - s.MonsterLife(0);
            Assert.True(lost >= stored - 1, $"{lost}");
            if (lost > stored * 1.5) critical++;
        }
        double spread = 4 * Math.Sqrt(0.1 * 0.9 / Patches);
        output.WriteLine($"{critical} critical of {Patches}");
        Assert.InRange(critical / (double)Patches, 0.1 - spread, 0.1 + spread);
    }

    // ---- Invocations: a cooldown of 0.2 s, one use, less with cooldown recovery ----

    [Theory]
    [Trait("Confirms", "MetaElementalInvocationPlayer")]
    [InlineData("MetaElementalInvocationPlayer", 1)]
    [InlineData("MetaElementalInvocationPlayer", 20)]
    [Trait("Confirms", "MetaBarrierInvocationPlayer")]
    [InlineData("MetaBarrierInvocationPlayer", 1)]
    [InlineData("MetaBarrierInvocationPlayer", 20)]
    [Trait("Confirms", "MetaReapersInvocationPlayer")]
    [InlineData("MetaReapersInvocationPlayer", 1)]
    [InlineData("MetaReapersInvocationPlayer", 20)]
    public void An_Invocation_can_be_used_again_after_a_fifth_of_a_second(string gem, int level)
    {
        if (!Ready) return;
        foreach (int recovery in new[] { 0, 100 })
        {
            var s = With(Fight("ArmourBreakerPlayer", 1, gem, level, socketed: "IceNovaPlayer"), ("base_cooldown_speed_+%", recovery));
            bool Invokes(double t)
            {
                if (gem == "MetaBarrierInvocationPlayer") WornStats.Call(s, "GainBarrierEnergy", 100_000, 0, t);
                else Gain(s, gem == "MetaReapersInvocationPlayer" ? "EnergyOnMeleeKill" : "EnergyOnFreeze", 1000, t);
                double held = s.EnergyOf(Slot(1));
                Assert.Equal(500, held);
                s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), t);
                return s.EnergyOf(Slot(1)) < held;
            }
            double wait = 0.2 / (1 + recovery / 100.0);
            Assert.True(Invokes(2));
            Assert.False(Invokes(2 + wait - 0.02));
            Assert.True(Invokes(2 + wait + 0.02));
            Assert.False(Invokes(2 + 2 * wait));                // one use: none was saved up
        }
    }

    // ---- Blink: the nearest place less than 15 cells from where it ends (the client's ring < radius, 0x141cc4858), else as far as the player gets on foot ----

    [Theory]
    [Trait("Confirms", "BlinkReservationPlayer")]
    [InlineData(1, 40)]
    [InlineData(20, 49)]
    public void Blink_looks_for_a_place_less_than_fifteen_from_its_end(int level, int way)
    {
        if (!Ready) return;
        int Ends(int free)                                      // from 220 on, `free` is the first cell to stand on
        {
            var s = Blinker(level);
            WornStats.Set(s, "_playerWalkable", (Func<int, int, bool>)((x, _) => x < 220 || x >= free));
            s.ShotGrid = ([.. Enumerable.Repeat((byte)5, 400 * 400)], 400, 400);
            return Blink(s, 30, 0, 1).X;
        }
        Assert.Equal(200 + way + 14, Ends(200 + way + 14));
        Assert.Equal(219, Ends(200 + way + 15));
    }

    // ---- Plague Bearer: "Poisons you inflict with this Skill can stack infinitely" ----

    [Theory]
    [Trait("Confirms", "PlagueBearerPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_poisons_of_Plague_Bearers_novas_all_deal_their_damage(int level)
    {
        if (!Ready) return;
        int Burned(int novas)
        {
            // Poisons of ten times the time: the first one's lasts through four novas (a second each, no spells: no cast speed).
            var s = With(Fight("ArmourBreakerPlayer", 1, "PlagueBearerPlayer", level), ("base_poison_duration_+%", 900));
            double at = 1;
            for (int k = 0; k < novas; k++)
            {
                WornStats.Set(s, "_plague", 60.0);
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 5, 0), at);
                s.Handle(Convert.FromHexString("01AC00"), at + 0.02);
                for (double end = at + 1.2; s.PlagueStored > 0 && at < end; at += 1 / 30.0) s.Tick(at);
                Assert.Equal(0, s.PlagueStored);
                Run(s, at, at + 0.8);
                at += 0.8;
            }
            int before = s.MonsterLife(0);
            Run(s, at, at + 1);
            return before - s.MonsterLife(0);
        }
        int one = Burned(1);
        Assert.True(one > 0);
        Assert.InRange(Burned(4) / (double)one, 3.7, 4.3);
    }

    // ---- Spirits of Solerai: 60 % more chance to ignite ----

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "SpiritsOfSoleraiPlayer")]
    [InlineData(1, 2)]
    [InlineData(20, 54)]
    public void Spiritfire_ignites_six_tenths_more_often(int level, int middle)
    {
        if (!Ready) return;
        const int Casts = 6000;
        // A life that makes a middle hit's share of the threshold a tenth: 20 x 0.1 x 1.6 = 3.2 % for each cast.
        var s = Fight("FlameWallPlayer", 1, "SpiritsOfSoleraiPlayer", level, monsters: Still(400, 100_000_000));
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), -5, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.1);
        for (double t = 1.1; t < 3 && Spirits(s) == 0; t += 1 / 30.0) s.Tick(t);
        var spirit = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)
            .Cast<object>().First();
        double threshold = s.MonsterAilmentThreshold(0);
        output.WriteLine($"threshold {threshold}");
        s.CombatRules = true;
        int ignited = 0;
        for (int k = 0; k < Casts; k++)
        {
            double at = 10 + k * 20.0;                          // the flammability of the cast before is over
            Each(WornStats.Call(s, "Spiritfire", spirit, 0, (395, 200), at));
            if (s.HasBuff(s.MonsterId(0), "ignited", at)) { ignited++; Each(WornStats.Call(s, "RemoveBuff", s.MonsterId(0), "ignited")); }
        }
        output.WriteLine($"{ignited} of {Casts}, middle {middle}");
        double chance = middle / threshold * 20 / 100 * 1.6 * (0.93 + 0.07 * 2);
        double spread = 4 * Math.Sqrt(chance / Casts);
        Assert.InRange(ignited / (double)Casts, chance - spread, chance + spread);
    }

    // ---- Raging Spirits: "Fire Area Spells summon a Spirit per 1.5 metres of radius" ----

    [Theory]
    [Trait("Confirms", "RagingSpiritsPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_fire_area_spell_calls_a_spirit_for_each_fifteen_of_its_radius(int level)
    {
        if (!Ready) return;
        // Solar Orb's 25 make one; 29.6 with 40 % more area still one; 30.6 with 50 % two.
        int Spirits(int area)
        {
            var s = With(Fight("SolarOrbPlayer", 1, "RagingSpiritsPlayer", level, monsters: Still(500, 1000)), ("base_skill_area_of_effect_+%", area));
            Run(s, 1, 1.2);
            s.Handle(PresetWorldPoe2.UseAt(Slot(0), 30, 0), 1.2);
            s.Handle(Convert.FromHexString("01AC00"), 1.25);
            int most = 0;
            for (double t = 1.25; t < 4; t += 1 / 30.0) { s.Tick(t); most = Math.Max(most, s.MinionIds.Count); }
            return most;
        }
        Assert.Equal((1, 1, 2), (Spirits(0), Spirits(40), Spirits(50)));
    }

    // ---- "cooldown recovery modifiers also apply to the repeat interval" ----

    [Theory]
    [Trait("Confirms", "GhostDancePlayer")]
    [InlineData("GhostDancePlayer", 1, 12)]
    [InlineData("GhostDancePlayer", 20, 10.1)]
    [Trait("Confirms", "ArcaneParryPlayer")]
    [InlineData("ArcaneParryPlayer", 1, 4)]
    [InlineData("ArcaneParryPlayer", 20, 4)]
    [Trait("Confirms", "MagmaBarrierPlayer")]
    [InlineData("MagmaBarrierPlayer", 1, 4)]
    [InlineData("MagmaBarrierPlayer", 20, 4)]
    [Trait("Confirms", "TimeOfNeedPlayer")]
    [InlineData("TimeOfNeedPlayer", 1, 10)]
    [InlineData("TimeOfNeedPlayer", 20, 8.1)]
    public void Cooldown_recovery_shortens_the_interval_of_a_gem(string gem, int level, double every)
    {
        if (!Ready) return;
        foreach (int recovery in new[] { 0, 100 })
        {
            // The gem is taken on again with the recovery there from its start.
            var s = With(Fight("ArmourBreakerPlayer", 1, gem, level), ("base_cooldown_speed_+%", recovery), ("base_maximum_life", 5000));
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            foreach (string next in new[] { "_nextGhostShroud", "_nextBlessing" }) WornStats.Set(s, next, 0.0);
            ((Dictionary<string, double>)typeof(InstanceSessionPoe2).GetField("_imbuedAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Clear();
            WornStats.Set(s, "_playerLife", 100);
            foreach (var _ in s.ApplyBuff(s.PlayerId, "chilled", 60, 1)) { }
            bool Came(double t) => gem == "GhostDancePlayer" ? s.GhostShrouds > 0 : gem == "TimeOfNeedPlayer" ? !s.HasBuff(s.PlayerId, "chilled", t) : s.Imbued(gem, t);
            double came = 0;
            for (double t = 1; t < 16 && came == 0; t += 1 / 30.0) { s.Tick(t); if (Came(t)) came = t - 1; }
            Assert.InRange(came, every / (1 + recovery / 100.0) - 0.05, every / (1 + recovery / 100.0) + 0.1);
        }
    }

    // ---- the second skills of Convalescence and Grim Feast: mana, the time of the action, the cooldown ----

    // How long the action takes that the player has just begun.
    static double Acts(InstanceSessionPoe2 s, double at) =>
        Field<double>(s, "_attackFreeAt") - at;

    [Theory]
    [Trait("Confirms", "ConvalescencePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Convalescence_costs_twenty_mana_and_half_a_second(int level)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "ConvalescencePlayer", level);
        s.Arrange("wear", 0.02, PresetWorldPoe2.Items.Values.Where(t => t.Armour?.EnergyShield > 100).OrderBy(t => t.Row).First().Id);
        Run(s, 1, 1.9);
        Assert.True(Field<int>(s, "_maximumEnergyShield") > 100);
        WornStats.Set(s, "_playerEnergyShield", 0);
        bool Uses(double at) => s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), -3, 0), at).Any(m => m[0] == 1 && m[1] == 0xc8);
        s.Arrange("mana", 1.9, "off");
        WornStats.Set(s, "_playerMana", 19);
        Assert.False(Uses(2));
        Assert.Equal(19, s.PlayerMana);
        WornStats.Set(s, "_playerMana", 25);
        Assert.True(Uses(2));
        Assert.Equal(5, s.PlayerMana);
        Assert.Equal(0.5, Acts(s, 2), 6);
    }

    [Theory]
    [Trait("Confirms", "GrimFeastPlayer")]
    [InlineData(1, "Skeletal Frost Mage", 1)]
    [InlineData(20, "Skeletal Warrior", 20)]
    public void Grim_Resurrection_takes_four_tenths_of_a_second_and_comes_again_after_one(int level, string minion, int minionLevel)
    {
        if (!Ready) return;
        var s = Warriors(level, warriors: minionLevel, minion: minion);
        s.BonusPlayerStats["presence_area_+%"] = -100;                       // no remnants of their own
        int all = s.MinionsOf(Slot(0)).Count;
        void Falls(double at) { Dies(s, at); WornStats.Call(s, "StoreGrimLife", 100_000.0, at); Assert.Equal(all - 1, s.MinionsOf(Slot(0)).Count); }
        Falls(3);
        Assert.True(Resurrects(s, 3));
        Assert.Equal(0.4, Acts(s, 3), 6);
        double back = 0;
        for (double t = 3.05; t < 3.8 && back == 0; t += 1 / 30.0) { s.Tick(t); if (s.MinionsOf(Slot(0)).Count == all) back = t; }
        Assert.InRange(back, 3.05, 3.8);
        Falls(3.85);
        Assert.False(Resurrects(s, 3.9));                                    // SkillCooldownsPoe2.Grace takes it 0.05 s early
        Run(s, 3.9, 4.02);
        Assert.True(Resurrects(s, 4.02));
    }
}
