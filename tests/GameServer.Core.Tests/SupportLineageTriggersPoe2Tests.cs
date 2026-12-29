using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The skills the lineage supports trigger (InstanceSessionPoe2.LineageTriggers.cs, SupportCharges.cs).
public class SupportLineageTriggersPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    static void Slay(InstanceSessionPoe2 s, int i, double now) => _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), now).Count();

    [Theory]
    [InlineData("Eonyr's Thunder", 0.5, true)]
    [InlineData("Eonyr's Thunder", 30, false)]        // no longer electrocuted
    [InlineData(null, 0.5, false)]
    public void Eonyrs_Thunder_explodes_the_electrocuted_on_death(string? support, double after, bool explodes)
    {
        if (!HitSupports) return;
        var s = Equipped("Lightning Arrow", support, [], Still(230, 200, Many), Still(240, 200, Many), Still(290, 200, Many));
        s.HitStats = s.StunBar = true;
        Tell(s, ("hit_damage_electrocute_multiplier_+%", 100_000_000));
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1);
        s.Handle(Release, 1.02);
        double t = 1.03, held = double.NaN;
        for (; t < 4 && double.IsNaN(held); t += Frame) { s.Tick(t); if (s.MonsterElectrocuted(0, t)) held = t; }
        Assert.Equal(support is not null, !double.IsNaN(held));
        for (double until = t + after; t < until; t += Frame) s.Tick(t);
        double shocked = (double)Member(WornStats.Call(s, "SpellAilmentOf", 0)!, "ShockUntil");
        if (support is not null) Assert.True(shocked <= 1, "a shock");
        var before = Losses(s, 3);
        Slay(s, 0, t);
        double died = t;
        for (; t < died + 0.35; t += Frame) s.Tick(t);
        Assert.Equal(before[1], Losses(s, 3)[1]);                    // explosion_delay_ms 400
        for (; t < died + 1; t += Frame) s.Tick(t);
        var after1 = Losses(s, 3);
        // "15% of Corpse's maximum Life", in 2 metres.
        Assert.InRange(after1[1] - before[1], explodes ? Many * 0.15 * 0.99 : 0, explodes ? Many * 0.15 * 1.01 : 0);
        Assert.Equal(before[2], after1[2]);
        if (explodes) SupportProof.Of(support!, "support_electrocute_lineage_triggers_explosion", "base_lightning_damage_can_electrocute", "never_shock");
    }

    [Theory]
    [InlineData("Xibaqua's Rending")]
    [InlineData(null)]
    public void Xibaquas_Rending_explodes_the_corpses_at_the_landing(string? support)
    {
        if (!HitSupports) return;
        // Corpses beside the landing and out of its 3.5 metres; a living one by the first, none by the other.
        var s = Equipped("Leap Slam", support, [], Still(225, 200, Many), Still(232, 208, Many), Still(300, 200, Many), Still(306, 200, Many));
        Slay(s, 1, 0.5);
        Slay(s, 2, 0.5);
        s.Tick(0.6);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 225, 200), 1);
        s.Handle(Release, 1.02);
        double slam = double.NaN, burst = double.NaN;
        int fire = 0;
        for (double t = 1.03; t < 5; t += Frame)
        {
            int had = s.MonsterLife(0);
            s.Tick(t);
            int lost = had - s.MonsterLife(0);
            if (lost <= 0) continue;
            if (double.IsNaN(slam)) slam = t;
            else if (double.IsNaN(burst)) (burst, fire) = (t, lost);
        }
        output.WriteLine($"{support}: slam {slam:0.###}, burst {burst:0.###}, {fire}");
        Assert.False(double.IsNaN(slam));
        var usable = ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Call(s, "AllCorpses", 5.0)!).Cast<object>().Count();
        if (support is null) { Assert.True(double.IsNaN(burst)); Assert.Equal(2, usable); return; }
        Assert.InRange(burst - slam, 0.35, 0.45);
        Assert.InRange(fire, Many * 0.1 * 0.99, Many * 0.1 * 1.01);  // 10 % of the corpse's maximum life
        Assert.Equal(1, usable);
        Assert.Equal(Many, s.MonsterLife(3));
        SupportProof.Of(support, "support_vaal_lineage_trigger_detonate_on_landing");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Seviras_Devotion_spends_life_for_a_nova_and_its_blood(int level)
    {
        if (!HitSupports) return;
        (int[] Lost, int Spent, IReadOnlyList<GroundEffectInfoPoe2> Blood, int[] Bled) Fight(string? with, int uses = 1)
        {
            var s = Equipped($"Boneshatter:{level}", with, [], Still(205, 200, Many), Still(215, 200, Many), Still(260, 200, Many));
            s.GroundEffectsEnabled = true;
            int life = s.PlayerLife, least = life;
            IReadOnlyList<GroundEffectInfoPoe2> blood = [];
            int[] nova = [];
            double end = 1 + uses * 1.5;
            for (int u = 0; u < uses; u++)
            {
                s.Arrange("tp", 0.99 + u * 1.5, "200", "200");
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 1 + u * 1.5);
                s.Handle(Release, 1.02 + u * 1.5);
                for (double t = 1.03 + u * 1.5; t < 1 + (u + 1) * 1.5; t += Frame)
                {
                    s.Tick(t);
                    least = Math.Min(least, s.PlayerLife);
                    if (blood.Count == 0 && s.GroundEffectsNow is { Count: > 0 } now) (blood, nova) = (now, Losses(s, 3));
                }
            }
            To(s, end, end + 5);
            return (nova.Length > 0 ? nova : Losses(s, 3), life - least, blood, Losses(s, 3));
        }
        var plain = Fight(null);
        var with = Fight("Sevira's Devotion");
        int current = with.Spent * 4;
        output.WriteLine($"{level}: life {with.Spent}; {string.Join(",", plain.Lost)} -> {string.Join(",", with.Lost)}; bled {with.Bled[1] - with.Lost[1]}");
        Assert.Equal(0, plain.Spent);
        Assert.Empty(plain.Blood);
        Assert.True(with.Spent > 0);
        double hit = with.Spent * Share(Effect("TriggeredBloodNovaPlayer"), level);
        Assert.InRange(with.Lost[1] - plain.Lost[1], hit * 0.9 - 2, hit * 1.1 + 2);      // beside the struck enemy, 1 metre off
        Assert.Equal(plain.Lost[2], with.Lost[2]);
        var ground = Assert.Single(with.Blood);
        Assert.Equal("Blood", ground.Type);
        Assert.Equal(InstanceSessionPoe2.AreaCells(16), ground.RadiusCells, 6);
        // 605 a minute for 4 seconds on those that stand in it.
        Assert.InRange(with.Bled[1] - with.Lost[1], 605 / 60.0 * 4 * 0.85, 605 / 60.0 * 4 * 1.15);
        Assert.Equal(with.Spent, Fight("Sevira's Devotion", 2).Spent);                   // a cooldown of 4 s
        Assert.True(current > 0);
        SupportProof.Of("Sevira's Devotion", "support_trigger_blood_nova_on_attack_hit");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Darktongues_Reproach_raises_a_spire_from_the_pinned(int level)
    {
        if (!HitSupports) return;
        int[] Fight(string? with, bool pinned)
        {
            var s = Equipped($"Frostbolt:{level}", with, [], Still(230, 200, Many), Still(238, 200, Many), Still(260, 230, Many));
            s.HitStats = s.StunBar = true;
            if (pinned)
            {
                var held = (System.Collections.IDictionary)Hidden(s, "_pinned")!;
                held[0] = Activator.CreateInstance(held.GetType().GetGenericArguments()[1], 30.0, 0, 0, 0);
            }
            Assert.Equal(pinned, s.MonsterPinned(0, 1));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1);
            s.Handle(Release, 1.02);
            To(s, 1.03, 4);
            return Losses(s, 3);
        }
        var plain = Fight(null, true);
        var spire = Fight("Darktongue's Reproach", true);
        output.WriteLine($"{level}: {string.Join(",", plain)} -> {string.Join(",", spire)}");
        var (least, most) = Effect("TriggeredBoneSpirePlayer").At(level)!.Combat!.Sets![0].Damage["physical"];
        Assert.InRange(spire[0] - plain[0], least, most);
        Assert.InRange(spire[1] - plain[1], least, most);            // within its metre
        Assert.Equal(plain[2], spire[2]);
        Assert.Equal(Fight(null, false), Fight("Darktongue's Reproach", false));
        SupportProof.Of("Darktongue's Reproach", "support_bone_spire_trigger_on_hit");
    }

    [Fact]
    public void Darktongues_Reproach_consumes_the_pin()
    {
        if (!HitSupports) return;
        (bool Pinned, int Told, int Spires) Fight(string? with)
        {
            var s = Equipped("Frostbolt", with, [], Still(230, 200, Many));
            s.HitStats = s.StunBar = true;
            int spires = 0, told = 0;
            s.MonsterTrace = line => { if (line.Contains("lab-hit") && line.Contains("TriggeredBoneSpirePlayer")) spires++; };
            Assert.True(s.Arrange("afflict", 1, "pinned").Result.Ok);
            Assert.True(s.MonsterPinned(0, 1));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 3.8; t += 0.01) told += s.Tick(t).Count(m => (m[0] << 8 | m[1]) == InstanceBuffsPoe2.RemoveBuffId);
            return (s.MonsterPinned(0, 3.8), told, spires);      // it lasts 3 s of its own
        }
        var plain = Fight(null);
        var with = Fight("Darktongue's Reproach");
        // The client is told that the pin is over.
        Assert.True(plain is (true, _, 0) && with is (false, _, 1) && with.Told == plain.Told + 1, $"{plain} -> {with}");
    }

    [Fact]
    public void Darktongues_Reproach_builds_no_pin_itself()
    {
        if (!HitSupports) return;
        double Built(string? with)
        {
            var s = Equipped("Frostbolt", with, [], Still(205, 200, Many));
            s.HitStats = s.StunBar = true;
            Tell(s, ("all_projectile_damage_can_pin", 1));
            UseFirst(s, 1, 2.5);
            return s.MonsterPinShare(0);
        }
        Assert.True(Built(null) > 0);
        Assert.Equal(0, Built("Darktongue's Reproach"));
        SupportProof.Of("Darktongue's Reproach", "cannot_pin");
    }

    // The charge that Boneshatter itself gains, on a target primed for the stun.
    [Fact]
    public void The_charge_a_boneshatter_gains_arms_the_next_attack()
    {
        if (!HitSupports) return;
        int Armed(string? with)
        {
            var s = Equipped("Boneshatter:20", with, [], [Still(205, 200, Many)]);
            s.StunMessages = s.StunBar = true;
            Assert.True(s.Arrange("buildup", 0.9, "stun", "primed").Result.Ok);
            UseFirst(s, 1, 2.5);
            Assert.Equal(1, s.Charges(ChargeTypePoe2.Endurance, 2.5));
            return s.BloodmoonUses;
        }
        Assert.Equal((0, 1), (Armed(null), Armed("Greatwolf's Bane")));
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 6)]
    public void Greatwolfs_Bane_calls_bloodmoon_beams_after_an_endurance_charge(int level, int beams)
    {
        if (!HitSupports) return;
        Poe2Monster[] foes = [Still(205, 200, Many), .. Enumerable.Range(0, 6).Select(k => Still((int)(200 + 46 * Math.Cos(k * Math.Tau / 6)), (int)(200 + 46 * Math.Sin(k * Math.Tau / 6)), Many)), Still(290, 200, Many)];
        (int[] Lost, int Armed, double[] Blood) Fight(string? with, ChargeTypePoe2 type = ChargeTypePoe2.Endurance)
        {
            var s = Equipped($"Boneshatter:{level}", with, [], foes);
            Generate(s, type, 0.6);
            int armed = s.BloodmoonUses;
            UseFirst(s, 1, 2.5);
            To(s, 2.5, 6);
            Assert.Equal(0, s.BloodmoonUses);
            return (Losses(s, foes.Length), armed, [.. Enumerable.Range(0, foes.Length).Select(s.MonsterCorruptedBlood)]);
        }
        var plain = Fight(null);
        var with = Fight("Greatwolf's Bane");
        var more = with.Lost.Zip(plain.Lost, (m, p) => m - p).ToArray();
        output.WriteLine($"{level}: {string.Join(",", more)}; blood {string.Join(",", with.Blood)}");
        Assert.Equal((0, 1), (plain.Armed, with.Armed));
        Assert.Equal(beams, more.Count(m => m > 0));
        Assert.True(more[0] > 0);
        Assert.Equal(0, more[7]);
        double beam = plain.Lost[0] * Share(Effect("TriggeredSevirasWrathBeamPlayer"), level) / Share(GemNamed("Boneshatter"), level);
        Assert.All(more.Where(m => m > 0), m => Assert.InRange(m / beam, 0.95, 1.05));
        // "Inflicts Corrupted Blood on Hit equal to 100% of Damage Dealt".
        for (int i = 0; i < foes.Length; i++) Assert.Equal(more[i], with.Blood[i], 0);
        Assert.Equal(0, Fight("Greatwolf's Bane", ChargeTypePoe2.Frenzy).Armed);
        SupportProof.Of("Greatwolf's Bane", "support_on_endurance_charge_gain_next_X_attacks_trigger_seviras_wrath_beam_on_use");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Morrigans_Insight_takes_the_freeze_for_damage_guard_and_thorns(int level)
    {
        if (!HitSupports) return;
        const string Support = "Mórrigan's Insight";
        (double Hit, bool Frozen, int Guard, int Later, (int, int) Thorns, int Retaliation) Fight(string? with, bool frozen)
        {
            var s = Equipped($"Boneshatter:{level}", with, [], Still(205, 200, Many));
            s.HitStats = s.StunBar = true;
            if (frozen) SkillsEastWorldPoe2.Freeze(s, 0, 60);
            Assert.Equal(frozen, s.IsMonsterFrozen(0, 1));
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 1);
            s.Handle(Release, 1.02);
            double t = 1.03;
            for (; t < 4 && s.MonsterLife(0) == life; t += Frame) s.Tick(t);
            double hit = life - s.MonsterLife(0);
            s.Tick(t);
            int guard = s.PlayerGuard(t);
            var bag = (IReadOnlyDictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", t)!;
            var thorns = (bag.GetValueOrDefault("thorns_minimum_base_cold_damage"), bag.GetValueOrDefault("thorns_maximum_base_cold_damage"));
            int had = s.MonsterLife(0);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "DealThorns", 0, t)!).Count();
            int back = had - s.MonsterLife(0);
            bool still = s.IsMonsterFrozen(0, t);
            To(s, t, t + 8.2);
            Assert.Equal(0, ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", t + 8.2)!).GetValueOrDefault("thorns_minimum_base_cold_damage"));
            return (hit, still, guard, s.PlayerGuard(t + 8.2), thorns, back);
        }
        var plain = Fight(null, true);
        var with = Fight(Support, true);
        var warm = Fight(Support, false);
        output.WriteLine($"{level}: {plain} -> {with}; not frozen {warm}");
        var set = Effect("TriggeredMorrigansInsightPlayer").At(level)!.Combat!.Sets![0];
        Assert.Equal(1.5, with.Hit / plain.Hit, 2);                  // "Consume Freeze on enemies to deal 50% more Damage"
        Assert.Equal((true, false), (plain.Frozen, with.Frozen));
        Assert.Equal((0, 0), (plain.Guard, warm.Guard));
        Assert.Equal(set.Stats["morrigan_ward_gain_X_guard"], with.Guard);
        Assert.Equal(0, with.Later);
        Assert.Equal((set.Damage["cold"].Min, set.Damage["cold"].Max), with.Thorns);
        Assert.InRange(with.Retaliation, set.Damage["cold"].Min, set.Damage["cold"].Max);
        Assert.Equal((0, 0), warm.Thorns);
        SupportProof.Of(Support, "support_morrigans_refuge_damage_+%_final_vs_frozen_enemies", "consume_enemy_freeze_to_trigger_morrigan_ward");
    }

    // The types each may support.
    [Fact]
    public void Lineage_triggers_support_by_their_types()
    {
        if (!HitSupports) return;
        (string Support, string Takes, string Refuses)[] cases =
        [
            ("Eonyr's Thunder", "Lightning Arrow", "Enfeeble"), ("Xibaqua's Rending", "Leap Slam", "Boneshatter"),
            ("Sevira's Devotion", "Boneshatter", "Frostbolt"), ("Darktongue's Reproach", "Frostbolt", "Enfeeble"),
            ("Greatwolf's Bane", "Siphoning Strike", "Frostbolt"), ("Mórrigan's Insight", "Boneshatter", "Enfeeble"),
        ];
        foreach (var (support, takes, refuses) in cases)
            Assert.Equal((support, true, false), (support, Supports(takes, support), Supports(refuses, support)));
    }
}
