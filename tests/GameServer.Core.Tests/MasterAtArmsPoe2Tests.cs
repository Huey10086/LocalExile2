using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Master at Arms' nodes (InstanceSessionPoe2.WeaponMasteries.cs), each in play with the node and without it.</summary>
public class MasterAtArmsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);

    static Bench.Scene Of(params (string Stat, int Value)[] stats) => new("made", stats.ToDictionary(s => s.Stat, s => s.Value));

    static (InstanceSessionPoe2 Session, double At) Enter(Bench.Scene scene, string? gem, params int[] nodes)
    {
        var (s, t) = Bench.Enter(scene, null, gem, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static Bench.Use Strike(Bench.Scene scene, string? gem, params int[] nodes) => Bench.Strike(scene, null, gem, nodes: [.. nodes.Select(n => (ushort)n)]);

    static string Mace => Bench.BaseOf(5);

    static List<byte[]> Call(InstanceSessionPoe2 s, string method, params object?[] with) => [.. (IEnumerable<byte[]>)WornStats.Call(s, method, with)!];

    static void Hit(InstanceSessionPoe2 s, int i, double t, params (Poe2DamageType, int)[] rolled)
    {
        Func<string, int> none = _ => 0;
        Func<string, bool> no = _ => false;
        Call(s, "ApplyHitAilments", Poe2StartingSkills.WeaponAttackId, none, no, new SkillModifiers(), i, rolled.ToList(), t, true);
    }

    // ---- Traditions of Combat ----

    [Fact]
    public void Bait_and_Switch_deflects_the_first_hit_of_four_seconds_and_gives_a_frenzy_charge()
    {
        if (!Ready) return;
        const int damage = 1000;
        (int Taken, int Charges) After(double since, params int[] nodes)
        {
            var (s, t) = Enter(Of(), null, nodes);
            if (since >= 0) { s.WasHit(t); t = Bench.Play(s, t, t + since); }
            int left = (int)WornStats.Call(s, "DeflectHit", 0, damage, t)!;
            t = Bench.Play(s, t, t + 0.1);
            return (damage - left, s.Charges(ChargeTypePoe2.Frenzy, t));
        }
        Assert.Equal((0, 0), After(-1));
        Assert.Equal((400, 1), After(-1, 25284));   // "preventing 40% of the damage"
        Assert.Equal((0, 0), After(3.5, 25284));
        Assert.Equal((400, 1), After(4.1, 25284));

        // A second deflection within four seconds of the charge gives none.
        var (p, at) = Enter(Of(), null, 25284);
        for (int k = 0; k < 2; k++) { WornStats.Call(p, "DeflectHit", 0, damage, at); at = Bench.Play(p, at, at + 1); }
        Assert.Equal(1, p.Charges(ChargeTypePoe2.Frenzy, at));
        at = Bench.Play(p, at, at + 2.5);
        WornStats.Call(p, "DeflectHit", 0, damage, at);
        Assert.Equal(2, p.Charges(ChargeTypePoe2.Frenzy, Bench.Play(p, at, at + 0.1)));
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(20, 0.9)]    // 0.5 % for each Rage
    [InlineData(30, 0.85)]
    public void Restraint_spreads_the_life_a_hit_takes_by_the_rage(int rage, double share)
    {
        if (!Ready) return;
        const int damage = 1000;
        var (s, t) = Enter(Of(("base_maximum_life", 20_000)), null, 60964);
        if (rage > 0) s.GainRageNow(rage, t);
        Assert.Equal((int)Math.Round(damage * (1 - share)), WornStats.Call(s, "SpreadLifeLoss", damage, t));
        if (rage == 0) return;
        int before = s.PlayerLife;
        t = Bench.Play(s, t, t + 2);
        Assert.InRange(before - s.PlayerLife, damage * (1 - share) * 0.4, damage * (1 - share) * 0.6);
        Bench.Play(s, t, t + 2.2);
        Assert.InRange(before - s.PlayerLife, damage * (1 - share) - 2, damage * (1 - share) + 1);
        var (plain, at) = Enter(Of(("base_maximum_life", 20_000)), null);
        plain.GainRageNow(rage, at);
        Assert.Equal(0, WornStats.Call(plain, "SpreadLifeLoss", damage, at));
    }

    [Fact]
    public void Restraint_holds_back_half_of_the_life_loss_at_most()
    {
        if (!Ready) return;
        var (s, t) = Enter(Of(("maximum_rage", 200)), null, 60964);
        s.GainRageNow(200, t);
        Assert.Equal(500, WornStats.Call(s, "SpreadLifeLoss", 1000, t));
    }

    // "30% less effects of Rage": 30 Rage are 30 % more attack damage, with it 21 %.
    [Fact]
    public void Restraint_weakens_the_rage()
    {
        if (!Ready) return;
        double Blow(int rage, params int[] nodes) => Strike(Of(("critical_strike_chance_+%", -1000), ("attack_minimum_added_physical_damage", 5000), ("attack_maximum_added_physical_damage", 5000))
            with { Weapon = Mace, Before = (s, t) => { if (rage > 0) s.GainRageNow(rage, t); return t; } }, null, nodes).Hit;
        double none = Blow(0);
        Assert.Equal(none, Blow(0, 60964), none * 0.001);
        Assert.Equal(1.30, Blow(30) / none, 0.005);
        Assert.Equal(1.21, Blow(30, 60964) / none, 0.005);
    }

    // ---- the Redblade, the Mutewind, the Brinerot ----

    [Fact]
    public void From_the_Ashes_spreads_ignites_to_enemies_within_a_metre_and_a_half_for_half_a_second()
    {
        if (!Ready) return;
        double[] Burning(double seconds, params int[] nodes)
        {
            // 15 units and the body: the third stands two metres on.
            var (s, t) = Enter(Of(("ignite_chance_+%", 1_000_000)) with { Targets = [new(300, 200), new(312, 200), new(300, 240)] }, null, nodes);
            Hit(s, 0, t, (Poe2DamageType.Fire, 1_000_000));
            Bench.Play(s, t, t + seconds);
            return [s.MonsterSpellDot(0), s.MonsterSpellDot(1), s.MonsterSpellDot(2)];
        }
        var early = Burning(0.45, 29066);
        Assert.True(early[0] > 0 && early[1] == 0, string.Join(' ', early));
        var spread = Burning(1.2, 29066);
        Assert.Equal(spread[0], spread[1], 0.001);
        Assert.Equal(0, spread[2]);
        Assert.Equal(0, Burning(3)[1]);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 1)]
    [InlineData(MonsterRarity.Rare, 2)]
    [InlineData(MonsterRarity.Unique, 3)]
    public void One_with_Winter_lets_a_freeze_be_consumed_once_more(MonsterRarity rarity, int times)
    {
        if (!Ready) return;
        int Times(params int[] nodes)
        {
            var (s, t) = Enter(Of() with { Targets = [new(Rarity: rarity)] }, null, nodes);
            s.FreezeMonster(0, t + 4);
            int n = 0;
            while (s.IsMonsterFrozen(0, t) && n < 9) { Call(s, "ConsumeFreeze", 0, t); n++; }
            return n;
        }
        Assert.Equal(times, Times());
        Assert.Equal(times + 1, Times(54987));
    }

    [Theory]
    [InlineData(MonsterRarity.Rare)]
    [InlineData(MonsterRarity.Unique)]
    public void All_that_consumes_a_freeze_shares_its_count_and_the_last_one_makes_immune_for_a_second(MonsterRarity rarity)
    {
        if (!Ready) return;
        var (s, t) = Enter(Of() with { Targets = [new(Rarity: rarity)] }, null);
        s.FreezeMonster(0, t + 60);
        void Cold(double at) => Hit(s, 0, at, (Poe2DamageType.Cold, (int)(s.MonsterAilmentThreshold(0) * 100)));
        for (int n = InstanceSessionPoe2.ConsumptionsOf(rarity); n > 0; n--)
        {
            Assert.True(s.IsMonsterFrozen(0, t));
            Assert.Equal(n, s.FreezeConsumptionsLeft(0, t));
            if (n % 2 == 0) Call(s, "ConsumeAilment", 0, InfusionPoe2.Cold, t);
            else Call(s, "ConsumeFreeze", 0, t);
        }
        Assert.False(s.IsMonsterFrozen(0, t));
        Cold(t + 0.9);
        Assert.False(s.IsMonsterFrozen(0, t + 0.9));
        for (double at = t + 1.01; at < t + 1.3 && !s.IsMonsterFrozen(0, at); at += 0.05) Cold(at);
        Assert.True(s.IsMonsterFrozen(0, t + 1.31));
        Assert.Equal(InstanceSessionPoe2.ConsumptionsOf(rarity), s.FreezeConsumptionsLeft(0, t + 1.31));   // a new freeze counts anew
    }

    [Fact]
    public void The_Storm_Lord_electrocutes_with_lightning_and_shocks_only_so()
    {
        if (!Ready) return;
        (bool Electrocuted, bool Shocked) After(int percent, params int[] nodes)
        {
            var (s, t) = Enter(Of(("shock_chance_+%", 1_000_000)), null, nodes);
            Hit(s, 0, t, (Poe2DamageType.Lightning, (int)(s.MonsterAilmentThreshold(0) * percent / 100)));
            return (s.MonsterElectrocuted(0, t), s.HasBuff(s.MonsterId(0), "shocked", t));
        }
        Assert.Equal((false, true), After(10));
        Assert.Equal((false, true), After(2000));
        Assert.Equal((false, false), After(1, 9029));      // builds up, no shock of its own
        Assert.Equal((true, true), After(2000, 9029));
    }

    // ---- Weapon Masteries ----

    [Fact]
    [Trait("Speed", "Slow")]
    public void Conviction_rolls_physical_damage_twice()
    {
        if (!Ready) return;
        // A wide range: 0 to 100,000 beside the mace's own. The mean of the better of two rolls stands at two thirds.
        double Mean(bool fire, params int[] nodes)
        {
            string type = fire ? "fire" : "physical";
            double sum = 0;
            const int n = 60;
            for (int k = 0; k < n; k++)
            {
                int seed = k;
                var scene = Of(NoCrit, ($"attack_maximum_added_{type}_damage", 100_000)) with { Weapon = Mace };
                var (s, t) = Bench.Enter(scene, null, null, [.. nodes.Select(x => (ushort)x)]);
                typeof(InstanceSessionPoe2).GetField("_random", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, new Random(seed * 7919 + 1));
                int life = s.MonsterLife(0);
                s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
                for (double end = t + 3; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 0.05);
                sum += life - s.MonsterLife(0);
            }
            return sum / n;
        }
        double plain = Mean(false), lucky = Mean(false, 13437);
        Assert.InRange(lucky / plain, 1.2, 1.5);    // 2/3 against 1/2
        Assert.Equal(1, Mean(true, 13437) / Mean(true), 0.02);
    }

    [Fact]
    public void Conviction_leeches_a_fifth_of_the_blood_loss_on_a_killing_blow()
    {
        if (!Ready) return;
        double Leeched(bool blow, params int[] nodes)
        {
            var (s, t) = Enter(Of(("base_maximum_life", 5000)) with { Targets = [new(Life: 10_000)] }, null, nodes);
            var blood = (Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_bloodLoss", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            s.SetMonsterLife(0, 100);
            blood[0] = 5000;
            s.SetPools(life: 1000);
            Call(s, "DamageMonster", 0, 200, t, 0, true, blow, false, false);
            Assert.Equal(0, s.MonsterLife(0));
            int before = s.PlayerLife;
            Bench.Play(s, t, t + 1.5);
            return s.PlayerLife - before;
        }
        double plain = Leeched(true);
        Assert.InRange(Leeched(true, 13437) - plain, 980, 1020);
        Assert.InRange(Leeched(false, 13437) - plain, -20, 20);   // damage over time deals no Killing Blow
    }

    [Fact]
    public void Determination_intimidates_the_presence_on_a_kill()
    {
        if (!Ready) return;
        bool[] Intimidated(params int[] nodes)
        {
            var (s, t) = Enter(Of() with { Targets = [new(Life: 100), new(215, 200), new(200, 260)] }, null, nodes);
            Call(s, "DamageMonster", 0, 200, t, 0, true, true, false, false);
            Assert.True(!s.MonsterIntimidated(1, t + 4.1));
            return [s.MonsterIntimidated(1, t + 3.9), s.MonsterIntimidated(2, t + 0.1)];
        }
        Assert.Equal([false, false], Intimidated());
        Assert.Equal([true, false], Intimidated(46444));
    }

    [Fact]
    public void Pinpoint_makes_ignites_last_a_fifth_longer()
    {
        if (!Ready) return;
        double Lasts(params int[] nodes)
        {
            var (s, t) = Enter(Of(("ignite_chance_+%", 1_000_000)), null, nodes);
            Hit(s, 0, t, (Poe2DamageType.Fire, 1_000_000));
            double from = t;
            while (s.MonsterSpellDot(0) > 0 && t < from + 20) t = Bench.Play(s, t, t + 0.05);
            return t - from;
        }
        double plain = Lasts();
        Assert.Equal(5, plain, 0.1);
        Assert.Equal(6, Lasts(49122), 0.1);
    }

    [Fact]
    public void Ruin_makes_strikes_splash_a_metre_and_a_half()
    {
        if (!Ready) return;
        // Behind the one struck, out of the strike's own reach; the last beyond the splash.
        int[] Lost(string? gem, params int[] nodes)
        {
            var s = Strike(Of(NoCrit) with { Weapon = Mace, Targets = [new(206, 200), new(219, 200), new(206, 240)] }, gem, nodes).Session;
            return [.. Enumerable.Range(0, 3).Select(i => 100_000_000 - s.MonsterLife(i))];
        }
        var plain = Lost(null);
        Assert.True(plain[0] > 0 && plain[1] == 0 && plain[2] == 0, string.Join(' ', plain));
        var splash = Lost(null, 32805);
        Assert.True(splash[0] > 0 && splash[1] > 0 && splash[2] == 0, string.Join(' ', splash));
        Assert.InRange(splash[1] / (double)splash[0], 0.4, 2.5);     // the same damage, rolled anew
    }

    // Two strikes one after the other: what each took of the monster, and what the first gave back as life.
    static (int First, int Second, int Life) Twice(Bench.Scene scene, Action<InstanceSessionPoe2, double>? before, params int[] nodes)
    {
        var (s, t) = Enter(scene, null, nodes);
        before?.Invoke(s, t);
        s.SetPools(life: 1000);
        int[] lost = [0, 0];
        int gained = 0;
        for (int k = 0; k < 2; k++)
        {
            int life = s.MonsterLife(0), own = s.PlayerLife;
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            for (double end = t + 3; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 0.05);
            lost[k] = life - s.MonsterLife(0);
            t = Bench.Play(s, t, t + 1.2);
            if (k == 0) gained = s.PlayerLife - own;
        }
        return (lost[0], lost[1], gained);
    }

    [Fact]
    public void Determination_boosts_a_strike_every_six_seconds()
    {
        if (!Ready) return;
        var scene = Of(NoCrit, ("base_maximum_life", 1_000_000), ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)) with { Weapon = Mace };
        var plain = Twice(scene, null);
        var boosted = Twice(scene, null, 46444);
        Assert.Equal(1.3, boosted.First / (double)plain.First, 0.002);
        Assert.Equal(plain.Second, boosted.Second);     // two seconds later
        Assert.InRange((boosted.Life - plain.Life) / (boosted.First * 0.3), 0.98, 1.02);
        // Six seconds after the first.
        var (s, t) = Enter(scene, null, 46444);
        bool Takes(double at) => (bool)WornStats.Call(s, "TakeVampiricBoost", PresetWorldPoe2.Gems.Gems.First(g => g.Is("Strike")), at)!;
        Assert.True(Takes(t));
        Assert.False(Takes(t + 5.9));
        Assert.True(Takes(t + 6));
        Assert.False((bool)WornStats.Call(s, "TakeVampiricBoost", PresetWorldPoe2.Gems.Gems.First(g => g.Is("Slam") && !g.Is("Strike")), t + 30)!);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Malice_makes_empowered_attacks_impale(bool empowered, int impales)
    {
        if (!Ready) return;
        int Impales(params int[] nodes)
        {
            var (s, t) = Enter(Of(NoCrit) with { Weapon = Mace }, null, nodes);
            if (empowered) WornStats.Set(s, "_empowered", 1);
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            for (double end = t + 3; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 0.05);
            return s.MonsterImpales(0, t).Count;
        }
        Assert.Equal(0, Impales());
        Assert.Equal(impales, Impales(8478));
    }

    [Fact]
    public void Malice_gives_ambushing_hits_corrupted_blood()
    {
        if (!Ready) return;
        (double Blood, int Lost) After(bool hidden, params int[] nodes)
        {
            var (s, t) = Enter(Of(NoCrit) with { Weapon = Mace }, null, nodes);
            if (hidden) s.EnterStealth(t).Count();
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            for (double end = t + 3; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 0.05);
            return (s.MonsterCorruptedBlood(0), life - s.MonsterLife(0));
        }
        Assert.Equal(0, After(true).Blood);
        Assert.Equal(0, After(false, 8478).Blood);
        var (blood, lost) = After(true, 8478);
        Assert.True(lost > 0);
        Assert.Equal(lost * 0.3, blood, 0.001);
    }

    // Determination's Vampiric Boost makes the strike Boosted, and "Boosted skills are considered Empowered" (KeywordPopups Boosted).
    [Theory]
    [InlineData(21982)]     // 15% increased Damage with Empowered Attacks
    [InlineData(40321)]     // 15% increased Damage with Boosted Skills
    public void A_vampirically_boosted_strike_is_an_empowered_one(int node)
    {
        if (!Ready) return;
        const string Gem = "BoneshatterPlayer";
        // So strong that whole points of damage do not show in the ratio (the bare mace: 33 to 29).
        var scene = Of(NoCrit, ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)) with { Weapon = Mace };
        Assert.Equal(1, (double)Strike(scene, Gem, node).Hit / Strike(scene, Gem).Hit, 0.001);
        Assert.Equal(1.15, (double)Strike(scene, Gem, 46444, node).Hit / Strike(scene, Gem, 46444).Hit, 0.01);
    }

    [Fact]
    public void Karui_Artefacts_adds_fifteen_percent_of_an_attacks_life_cost()
    {
        if (!Ready) return;
        const string Gem = "BoneshatterPlayer";
        var scene = Of(NoCrit, ("base_maximum_life", 100_000), ("base_skill_cost_life_instead_of_mana_%", 100), ("base_life_cost_+%", 100_000)) with { Weapon = Mace };
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == Gem);
        double cost = Poe2PassiveStats.Costs(scene.Stats, gem.At(20)!.Combat!, gem.Effect.Types).Life;
        Assert.True(cost > 5000, $"{cost}");
        double more = Strike(scene, Gem, 49874).Hit - Strike(scene, Gem).Hit;
        // As much as that many points of added physical damage.
        int points = (int)Math.Round(cost * 0.15);
        var added = Of(scene.Stats!.Select(s => (s.Key, s.Value)).Append(("attack_minimum_added_physical_damage", points)).Append(("attack_maximum_added_physical_damage", points)).ToArray()) with { Weapon = Mace };
        Assert.Equal(Strike(added, Gem).Hit - Strike(scene, Gem).Hit, more, cost * 0.002);
        // Without a life cost there is nothing to add.
        var mana = Of(NoCrit, ("base_maximum_mana", 100_000)) with { Weapon = Mace };
        Assert.Equal(Strike(mana, Gem).Hit, Strike(mana, Gem, 49874).Hit);
    }

    [Fact]
    public void Conviction_performs_a_final_strike_twice()
    {
        if (!Ready) return;
        int[] Parts(params int[] nodes)
        {
            var (s, t) = Enter(Of(NoCrit) with { Weapon = Bench.BaseOf(16), Class = CharacterClass.Monk }, "IceStrikePlayer", nodes);
            s.PlayerClips = PresetWorldPoe2.Clips;
            var seen = new List<int>();
            for (int k = 0; k < 8; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
                Assert.NotNull(s.LastPlayerAction);
                t = Bench.Play(s, t, t + s.LastPlayerAction!.Value.Seconds);
                seen.Add(s.ComboPart);
            }
            return [.. seen];
        }
        var plain = Parts();
        int last = plain.Max();
        Assert.True(last >= 1, string.Join(' ', plain));
        Assert.Equal(Enumerable.Range(0, 8).Select(k => (k + 1) % (last + 1)), plain);      // the part that is next
        Assert.Equal(Enumerable.Range(0, 8).Select(k => Math.Min((k + 1) % (last + 2), last)), Parts(13437));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Bombardment_repeats_a_fifth_of_the_repeatable_attacks_as_the_client_rolls()
    {
        if (!Ready || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        int[] Shots(string gem, params int[] nodes)
        {
            var (s, t) = Enter(Of(NoCrit) with { Weapon = Bench.BaseOf(6), Class = CharacterClass.Ranger, Targets = [new(230, 200)] }, gem, nodes);
            s.PlayerClips = PresetWorldPoe2.Clips;
            var shots = new List<int>();
            for (int k = 0; k < 60; k++)
            {
                int hits = 0, life = s.MonsterLife(0);
                ushort sequence = (ushort)WornStats.Call(s, "UpcomingSequence", s.PlayerId)!;
                bool rolled = Poe2ProjectileCount.Rolled(20, sequence, s.PlayerId, InstanceSessionPoe2.RepeatChanceSalt) > 0;
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                for (double end = t + 3; t < end;)
                {
                    s.Tick(t += 1 / 60.0);
                    if (s.MonsterLife(0) is var left && left != life) (hits, life) = (hits + 1, left);
                }
                Assert.Equal(nodes.Length > 0 && rolled ? 2 : 1, hits);
                shots.Add(hits);
            }
            return [.. shots];
        }
        Assert.All(Shots("MeleeBowPlayer"), n => Assert.Equal(1, n));
        Assert.InRange(Shots("MeleeBowPlayer", 18378).Count(n => n == 2), 5, 20);
    }

    // ---- Pit Fighter ----

    [Theory]
    [Trait("Confirms", "WeaponmasterBloodLossReservationPlayer")]
    [InlineData(1, 11, 25)]
    [InlineData(90, 20, 35)]
    public void Blood_of_the_Arena_makes_hits_cause_blood_loss_and_leeches_it(int level, int consumed, int killed)
    {
        if (!Ready) return;
        // Two hits' leech: what a blow of 100,000 physical causes, consumed whole, and the same on a kill.
        (double Blood, double Consumed, double Killed) Of(bool node)
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, node ? [Poe2Passives.Encode(30726, 49529), Poe2Passives.EncodeAscendancy(1)] : [Poe2Passives.EncodeAscendancy(1)], level,
                monsters: [.. Enumerable.Range(0, 2).Select(k => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                    new MonsterObjectPoe2(206 + 60 * k, 200, 1_000_000, MonsterObjectPoe2.BaseComponents)))]);
            s.CombatRules = true;
            s.Tick(0.1);
            s.Tick(0.2);
            var blood = new double[2];
            for (int i = 0; i < 2; i++)
            {
                // A hit all of whose damage is physical.
                WornStats.Set(s, "_bloodShare", WornStats.Call(s, "HitBloodShare", 1.0)!);
                Call(s, "DamageMonster", i, 100_000, 0.3, 0, true, true, false, false);
                blood[i] = s.MonsterBloodLoss(i);
            }
            double Leeched(Action act)
            {
                ((System.Collections.IList)WornStats.Get(s, "_leech")!).Clear();   // leeches run side by side, the largest counts
                act();
                return s.LeechLeft.Life;
            }
            double taken = Leeched(() => WornStats.Call(s, "ConsumeBloodLoss", 0, 100.0));
            Assert.Equal(0, s.MonsterBloodLoss(0));
            double kill = Leeched(() => Call(s, "OnKillingBlow", 1, 0.3));
            return (blood[0], taken, kill);
        }
        Assert.Equal((0.0, 0.0, 0.0), Of(false));
        var with = Of(true);
        Assert.Equal(20_000, with.Blood, 0.001);
        Assert.Equal(20_000 * consumed / 100.0, with.Consumed, 1);
        Assert.Equal(20_000 * killed / 100.0, with.Killed, 1);
    }

    [Theory]
    [InlineData("Mace Strike", true)]
    [InlineData("Bone Cage", true)]
    [InlineData("Ice Nova", false)]
    public void Blood_of_the_Arena_counts_the_physical_hits_of_attacks_and_spells(string skill, bool physical)
    {
        if (!Ready) return;
        (int Dealt, double Blood) Of(bool node)
        {
            var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == skill);
            var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, node ? [Poe2Passives.Encode(30726, 49529), Poe2Passives.EncodeAscendancy(1)] : [Poe2Passives.EncodeAscendancy(1)], 90,
                [new SavedGem(gem.Hash, 20, 0)], [new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                    new MonsterObjectPoe2(skill == "Bone Cage" ? 217 : 204, 200, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) }]);
            s.CombatRules = true;
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            s.BonusPlayerStats["global_always_hit"] = 1;
            if (gem.Weapons is { Count: > 0 } w) Assert.True(s.Arrange("wear", 0.01, PlayerStatBenchPoe2.BaseOf(w[0])).Result.Ok);
            s.Arrange("mana", 0.01, "on");
            s.Tick(0.1);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), skill == "Bone Cage" ? 217 : 204, 200), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            for (double t = 1.02; t < 3; t += 0.01) s.Tick(t);
            return (100_000_000 - s.MonsterLife(0), s.MonsterBloodLoss(0));
        }
        var (without, with) = (Of(false), Of(true));
        Assert.True(without.Dealt > 0 && with.Dealt > 0);
        Assert.Equal(0, without.Blood);
        if (physical) Assert.Equal(0.2 * with.Dealt, with.Blood, 1.0);
        else Assert.Equal(0, with.Blood);
    }

    [Fact]
    public void Blood_of_the_Arena_draws_no_more_than_the_life_that_is_missing()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, [Poe2Passives.Encode(30726, 49529), Poe2Passives.EncodeAscendancy(1)], 90, monsters:
            [new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(206, 200, 1_000_000, MonsterObjectPoe2.BaseComponents))]);
        s.Tick(0.1);
        s.Tick(0.2);
        void Lose(int before)
        {
            WornStats.Set(s, "_bloodShare", 5.0);
            WornStats.Call(s, "LoseBlood", 0, before, 0.3);
        }
        Lose(1_000_000);
        Assert.Equal(0, s.MonsterBloodLoss(0));
        s.LeaveMonsterLife(0, 1_000_000 - 50);
        Lose(1_000_000);
        Assert.Equal(50, s.MonsterBloodLoss(0));
    }
}
