using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The named buffs of single unique weapons and shields (InstanceSessionPoe2.UniqueWeaponBuffs): each with the stat and without it.</summary>
public class UniqueWeaponBuffsPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    // Ancient Rune of Animosity, "Gain 2 Druidic Prowess when you Heavy Stun a Rare or Unique Enemy".
    [Theory]
    [InlineData(MonsterRarity.Normal, 2, 1, 0)]
    [InlineData(MonsterRarity.Magic, 2, 1, 0)]
    [InlineData(MonsterRarity.Rare, 2, 1, 2)]
    [InlineData(MonsterRarity.Unique, 2, 2, 3)]
    [InlineData(MonsterRarity.Unique, 0, 1, 0)]
    public void Heavy_stuns_of_rare_and_unique_enemies_give_druidic_prowess(MonsterRarity rarity, int value, int stuns, int prowess)
    {
        if (Off) return;
        var (s, t) = Bench.Enter(new Bench.Scene("made", Stats(("gain_X_druidic_prowess_on_heavy_stunning_rare_or_unique_enemy", value)), Targets: [new(Rarity: rarity)]));
        for (int k = 0; k < stuns; k++) WornStats.Call(s, "OnMonsterHeavyStunned", 0, t);
        Assert.Equal((prowess, 0), (s.DruidicProwess(t + 9.9), s.DruidicProwess(t + 10.1)));
    }

    [Fact]
    public void Rage_spent_gives_druidic_prowess()
    {
        if (Off) return;
        const string Stat = "gain_druidic_prowess_per_X_rage_spent";
        (InstanceSessionPoe2 S, double At) Of(int spent, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            for (int k = 0; k < spent / 10; k++)
            {
                s.GainRageNow(10, t);
                Assert.True(s.SpendRage(10, t, []));
            }
            return (s, t);
        }
        Assert.Equal(0, Of(40).S.DruidicProwess(Of(40).At));
        var (one, a) = Of(30, (Stat, 20));
        Assert.Equal(1, one.DruidicProwess(a));
        var (s, at) = Of(100, (Stat, 20));
        Assert.Equal((3, 3, 0), (s.DruidicProwess(at), s.DruidicProwess(at + 9.9), s.DruidicProwess(at + 10.1)));
        // 3 Rage for each on a hit with spell damage, and 10 % skill speed for each.
        int Gained(InstanceSessionPoe2 x, double t)
        {
            int before = x.CurrentRage;
            WornStats.Call(x, "ProwessSpellHit", t);
            return x.CurrentRage - before;
        }
        Assert.Equal((9, 3, 0), (Gained(s, at), Gained(one, a), Gained(Of(40).S, at)));
        double Seconds(int spent) => Bench.Strike(Bench.Scenes["plain"] with { Before = (x, t) =>
        {
            for (int k = 0; k < spent / 10; k++) { x.GainRageNow(10, t); x.SpendRage(10, t, []); }
            return t;
        } }, Stats((Stat, 20)), null).Seconds;
        Assert.Equal(Seconds(0) / 1.3, Seconds(60), 0.002);
    }

    [Fact]
    public void Grenades_build_explosive_rhythm_and_then_fervour()
    {
        if (Off) return;
        const string Stat = "gain_stack_of_disorderly_conduct_every_x_grenade_skills_used", Cooldown = "grenade_skill_cooldown_speed_+%";
        var grenade = East.Gem("ExplosiveGrenadePlayer");
        (InstanceSessionPoe2 S, double At) Of(int uses, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            for (int k = 0; k < uses; k++) WornStats.Call(s, "GrenadeUsed", InstanceGemsPoe2.GemSkillId(0), grenade, t);
            return (s, t);
        }
        int Stats_(InstanceSessionPoe2 s, string id) => ((IEnumerable<(string Id, uint Key, int Value)>)WornStats.Call(s, "UniqueBuffModifiers")!).Where(m => m.Id == id).Sum(m => m.Value);
        var (none, n) = Of(12);
        Assert.Equal((0, false), none.GrenadeRhythm(n));
        var (half, h) = Of(6, (Stat, 2));
        Assert.Equal((3, false), half.GrenadeRhythm(h));
        var (nine, i) = Of(9, (Stat, 1));
        Assert.Equal(((9, false), 90), (nine.GrenadeRhythm(i), Stats_(nine, Cooldown)));
        var (s, at) = Of(12, (Stat, 1));
        Assert.Equal((0, true), s.GrenadeRhythm(at));
        Assert.Equal((0, false), s.GrenadeRhythm(at + 10.1));
        s.Tick(at + 0.01);
        // One kind of grenade used recently: 15 % attack speed; one more projectile.
        Assert.Equal((0, 15, 1), (Stats_(s, Cooldown), Stats_(s, "attack_speed_+%"), Stats_(s, "grenade_skill_number_of_additional_projectiles")));
        WornStats.Call(s, "GrenadeUsed", InstanceGemsPoe2.GemSkillId(1), grenade, at + 0.01);
        Assert.Equal(30, Stats_(s, "attack_speed_+%"));
        s.Tick(at + 10.2);
        Assert.Equal((0, 0), (Stats_(s, "attack_speed_+%"), Stats_(s, "grenade_skill_number_of_additional_projectiles")));
    }

    static readonly (string, int)[] Makoto = [("gain_a_stack_of_entropic_wasting_every_x_ms_unless_you_have_perfectly_timed_a_skill_recently", 1000),
        ("remove_all_entropic_wasting_on_perfectly_timing_a_skill", 1), ("base_maximum_life", 100_000)];

    [Fact]
    public void Entropic_wasting_grows_until_a_skill_is_timed_perfectly()
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(Makoto));
        t = Bench.Play(s, t, t + 3.5);
        Assert.InRange(s.EntropicWasting, 3, 4);
        WornStats.Call(s, "PerfectlyTimed", t);
        Assert.Equal(0, s.EntropicWasting);
        t = Bench.Play(s, t, t + 3.5);      // recently: none is gained
        Assert.Equal(0, s.EntropicWasting);
        t = Bench.Play(s, t, t + 15);
        Assert.Equal(10, s.EntropicWasting);
        var (plain, p) = Bench.Enter(Bench.Scenes["plain"]);
        Bench.Play(plain, p, p + 3.5);
        Assert.Equal(0, plain.EntropicWasting);
    }

    [Fact]
    public void Entropic_wasting_deals_chaos_damage_while_not_on_low_life()
    {
        if (Off) return;
        const string Damage = "base_chaos_damage_taken_per_minute_per_entropic_wasting_stack_while_not_on_low_life";
        int Of(bool low, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats([.. Makoto, .. stats]));
            t = Bench.Play(s, t, t + 14);
            Assert.Equal(10, s.EntropicWasting);
            if (low) s.SetPools(life: s.Sheet.MaximumLife / 4);
            else s.SetPools(life: s.Sheet.MaximumLife * 3 / 4);
            t = Bench.Play(s, t, t + 0.5);
            int before = s.PlayerLife;
            double end = Bench.Play(s, t, t + 2);
            return (int)Math.Round((before - s.PlayerLife) * 2 / (end - t));
        }
        // 10 of them at 100 a second, for two seconds, beside what the life regenerates.
        Assert.Equal(2000, Of(false, (Damage, 6000)) - Of(false), 270.0);   // within one of its steps, 0.25 s and a frame
        Assert.Equal(Of(true), Of(true, (Damage, 6000)));
    }

    [Fact]
    public void Being_hit_gives_reckoning_for_the_next_strike()
    {
        if (Off) return;
        const string Stat = "gain_X_reckoning_when_hit";
        (int Had, int Taken, int Left) Of(int hits, string gem, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            for (int k = 0; k < hits; k++) s.WasHit(t);
            int had = s.Reckoning, taken = (int)WornStats.Call(s, "TakeReckoning", Bench.GemOf(gem))!;
            return (had, taken, s.Reckoning);
        }
        string strike = PresetWorldPoe2.Gems.Gems.First(g => g.Is("Strike") && g.Kind == Poe2Gems.SkillKind).Effect.Id;
        Assert.Equal((0, 0, 0), Of(3, strike));
        Assert.Equal((6, 6, 0), Of(3, strike, (Stat, 2)));
        Assert.Equal((10, 10, 0), Of(8, strike, (Stat, 2)));
        Assert.Equal((6, 0, 6), Of(3, "FireballPlayer", (Stat, 2)));
    }

    [Fact]
    public void A_powerful_warcry_makes_shield_skills_critical()
    {
        if (Off) return;
        const string Power = "unique_shield_redblade_banner_warcry_power_threshold", For = "unique_shield_redblade_banner_ferocity_duration_ms";
        (bool Now, bool Late, bool Later, bool Shield, bool Other) Of(int power, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats), "ShieldWallPlayer");
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "FerocityOfWarcry", power, t)!).ToList();
            return (s.RedbladeFerocity(t), s.RedbladeFerocity(t + 7.9), s.RedbladeFerocity(t + 8.1),
                (bool)WornStats.Call(s, "FerocityCrits", InstanceGemsPoe2.GemSkillId(0), t)!, (bool)WornStats.Call(s, "FerocityCrits", Poe2StartingSkills.WeaponAttackId, t)!);
        }
        Assert.Equal((true, true, false, true, false), Of(20, (Power, 20), (For, 8000)));
        Assert.Equal((false, false, false, false, false), Of(19, (Power, 20), (For, 8000)));
        Assert.Equal((false, false, false, false, false), Of(50));
    }
}
