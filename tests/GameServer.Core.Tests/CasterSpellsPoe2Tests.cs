using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Sorceress and Witch spells at their gem's first and last level: the damage, reach, time and count their data names,
/// each beside a monster just out of reach.</summary>
public class CasterSpellsPoe2Tests
{
    const double Cells = 0.92;            // cells per unit of a radius stat
    const int Big = 100_000_000;

    static InstanceSessionPoe2 With(string[] others, string effect, int level, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Sorceress, [], others);
        (s.CombatRules, s.StunBar) = (true, true);
        return s;
    }

    static InstanceSessionPoe2 Cast(string effect, int level, params Poe2Monster[] monsters) => With([], effect, level, monsters);
    static Poe2Monster Dummy(int x, int y = 200, int life = Big) => Still(x, y, life, level: 1);
    static (int Min, int Max) Damage(string effect, int level, string type, int set = 0) => Gem(effect).At(level)!.Combat!.Sets!.First(s => s.Set == set).Damage[type];

    // What each monster loses, by the time it loses it.
    static List<(double At, double Lost)>[] Watch(InstanceSessionPoe2 s, int monsters, double from, double until, int life = Big)
    {
        var seen = Enumerable.Range(0, monsters).Select(_ => new List<(double, double)>()).ToArray();
        var before = Enumerable.Range(0, monsters).Select(i => Lost(s, i, life)).ToArray();
        for (double t = from; t < until; t += 1 / 60.0)
        {
            Run(s, t, t + 0.001);
            for (int i = 0; i < monsters; i++)
                if (Lost(s, i, life) is var lost && lost > before[i]) { seen[i].Add((t, lost - before[i])); before[i] = lost; }
        }
        return seen;
    }

    // A hit of the range, a critical one twice as much.
    static void InDamage(double lost, (int Min, int Max) d, double more = 1) => Assert.InRange(lost, d.Min * more * 0.97 - 1, d.Max * more * 2.06 + 1);

    // "50% increased Magnitude of Shock inflicted": 20 % becomes 30 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Arc_hits_in_its_range_and_shocks_half_as_hard_again(int level)
    {
        if (!Ready) return;
        var s = Cast("ArcPlayer", level, Dummy(220));
        Use(s, 1, 3, 20, target: 0);
        InDamage(Lost(s, 0, Big), Damage("ArcPlayer", level, "lightning"));
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));   // the threshold of its level, not its life
        double t = 3;
        for (; t < 90 && s.MonsterAlive(0) && s.MonsterShockFactor(0, t) <= 1; t += 1.5) Use(s, t, t + 1.5, 20, target: 0);
        Assert.True(s.MonsterAlive(0));
        Assert.Equal(1.3, s.MonsterShockFactor(0, t), 3);
    }

    // "Fire a slow-moving Piercing Projectile ... explodes on colliding with terrain": explosion radius 2.4 metres.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frostbolt_pierces_and_explodes_at_a_wall(int level)
    {
        if (!Ready) return;
        int near = (int)(24 * Cells) - 1, far = (int)(24 * Cells) + 8;
        var s = Cast("FrostboltPlayer", level, Dummy(215), Dummy(225), Dummy(249, 200 + near), Dummy(249, 200 - far));
        WornStats.Set(s, "_walkable", (Func<int, int, bool>)((x, _) => x < 250));
        Use(s, 1, 1.1, 40);
        var seen = Watch(s, 4, 1.1, 8);
        foreach (int i in new[] { 0, 1 }) InDamage(Assert.Single(seen[i]).Lost, Damage("FrostboltPlayer", level, "cold"));
        InDamage(Assert.Single(seen[2]).Lost, Damage("FrostboltPlayer", level, "cold", 1));
        Assert.Empty(seen[3]);
        Assert.True(seen[2][0].At > seen[1][0].At);
    }

    // A bolt every 4 seconds for 12 seconds, chaining 3 and 5 times; "Limit 1 Orb of Storms".
    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void Orb_of_storms_fires_a_chaining_bolt_every_four_seconds(int level, int chains)
    {
        if (!Ready) return;
        var s = Cast("OrbOfStormsPlayer", level, [.. Enumerable.Range(0, 12).Select(k => Dummy(225 + 5 * (k / 2), k % 2 == 0 ? 205 : 195))]);
        Use(s, 1, 1.1, 25);
        var seen = Watch(s, 12, 1.1, 16);
        double[] bolts = [.. seen.SelectMany(x => x).Select(x => Math.Round(x.At, 1)).Distinct().Order()];
        Assert.InRange(bolts.Length, 3, 4);
        // The times as seen, a sixtieth of a second apart, not the rounded ones.
        double[] at = [.. bolts.Select(b => seen.SelectMany(x => x).Where(x => Math.Round(x.At, 1) == b).Min(x => x.At))];
        Assert.All(at.Zip(at.Skip(1)), p => Assert.InRange(p.Second - p.First, 3.95, 4.05));
        Assert.All(bolts, b => Assert.Equal(1 + chains, seen.Count(m => m.Any(h => Math.Round(h.At, 1) == b))));
        foreach (var (_, lost) in seen.SelectMany(x => x)) InDamage(lost, Damage("OrbOfStormsPlayer", level, "lightning"), 1);
        Use(s, 20, 21.5, 25);
        Use(s, 21.5, 23, 25);
        Assert.Single(s.SpellOrbs);
    }

    // "Can accumulate up to 6 Embers", 10 at level 20; each deals 5 % more than the one before it; explosion radius 0.9 metres.
    // A Lightning Infusion adds beams that chain on. The struck enemy takes the projectile and the explosion, which has the
    // projectile's damage (its stat set ignores none of the first's stats, as Frostbolt's does).
    [Theory]
    [InlineData(1, 6)]
    [InlineData(20, 10)]
    public void Embers_gather_up_to_the_limit_and_burst(int level, int limit)
    {
        if (!Ready) return;
        List<(double At, double Lost)>[] Fly(int casts, bool infused = false, bool alone = false)
        {
            var s = Cast("EmberFusilladePlayer", level, [.. new[] { Dummy(230), Dummy(230, 207), Dummy(230, 222) }.Take(alone ? 1 : 3)]);
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            if (infused) _ = s.GainInfusion(InfusionPoe2.Lightning, 1, 0.9).Count();
            double t = 1;
            for (int k = 0; k < casts; k++, t += 0.45) Use(s, t, t + 0.45, 30, target: 0);
            return Watch(s, alone ? 1 : 3, t, t + 5);
        }
        var range = Damage("EmberFusilladePlayer", level, "fire");
        var one = Fly(1);
        InDamage(Assert.Single(one[0]).Lost, range, 2);
        InDamage(Assert.Single(one[1]).Lost, range);                       // 7 cells beside it
        Assert.Empty(one[2]);
        Assert.All(Fly(1, infused: true)[2], h => InDamage(h.Lost, Damage("EmberFusilladePlayer", level, "lightning", 2)));
        Assert.NotEmpty(Fly(1, infused: true)[2]);
        var many = Fly(limit + 3, alone: true)[0];
        Assert.Equal(limit, many.Count);
        double plain = 2 * limit * (range.Min + range.Max) / 2.0, growth = 1 + 0.05 * (limit - 1) / 2;
        Assert.InRange(many.Sum(h => h.Lost) / plain, growth * 0.9, growth * 1.1);
    }

    // Impact radius 2.8 metres, 0.55 s after the cast.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Comet_strikes_its_radius(int level)
    {
        if (!Ready) return;
        int near = (int)(28 * Cells), far = near + 8;
        var s = Cast("CometPlayer", level, Dummy(260), Dummy(260, 200 + near), Dummy(260, 200 - far));
        Use(s, 1, 6, 60);
        InDamage(Lost(s, 0, Big), Damage("CometPlayer", level, "cold"));
        InDamage(Lost(s, 1, Big), Damage("CometPlayer", level, "cold"));
        Assert.Equal(0, Lost(s, 2, Big));
    }

    // Bolts within 3 metres for 6 seconds, one every 0.2 s; "Limit 1 Firestorms".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Firestorm_rains_for_six_seconds_within_its_radius(int level)
    {
        if (!Ready) return;
        var s = Cast("FirestormPlayer", level, Dummy(240), Dummy(240, 200 + (int)(40 * Cells) + 8));
        Use(s, 1, 1.1, 40);
        var seen = Watch(s, 2, 1.1, 14);
        Assert.Empty(seen[1]);
        Assert.InRange(seen[0][^1].At - seen[0][0].At, 3.5, 6.5);
        Assert.True(seen[0].Count >= 4);
        InDamage(seen[0][0].Lost, Damage("FirestormPlayer", level, "fire"));
        Use(s, 20, 22, 40);
        Use(s, 22, 24, 40);
        Assert.Single(s.SpellStorms);
    }

    // "Detonate a Curse on every enemy in an area ... removing the Curse": three times the damage and twice the area with half its time gone.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hexblast_bursts_each_curse_and_more_when_it_is_half_over(int level)
    {
        if (!Ready) return;
        (double Near, double Far, double Again) Blast(double at)
        {
            var s = With(["EnfeeblePlayer"], "HexblastPlayer", level, Dummy(240), Dummy(290), Dummy(310));
            Use(s, 1, 4, 40, slot: 1);
            s.PlaceMonster(1, (240, 216), 4);                              // inside 20 units
            s.PlaceMonster(2, (240, 176), 4);                              // outside them, inside those of twice the area
            Use(s, at, at + 2, 40, target: 0);
            var (near, far) = (Lost(s, 1, Big), Lost(s, 2, Big));
            Use(s, at + 2, at + 4, 40, target: 0);
            return (near, far, Lost(s, 1, Big) - near);                    // no curse is left
        }
        double seconds = Gem("EnfeeblePlayer").At(1)!.Combat!.Stat("base_skill_effect_duration") / 1000.0;
        var early = Blast(4);
        var late = Blast(3 + seconds * 0.75);
        InDamage(early.Near, Damage("HexblastPlayer", level, "chaos"));
        InDamage(late.Near, Damage("HexblastPlayer", level, "chaos"), 3);
        Assert.Equal((0, 0), (early.Far, early.Again));
        Assert.True(late.Far > 0);
        Assert.Equal(0, late.Again);
    }

    // Explosion radius 3 metres; Shocked Ground for 8 seconds; the debuff waits 6 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_warp_bursts_a_dying_enemy_and_shocks_the_ground(int level)
    {
        if (!Ready) return;
        int near = (int)(30 * Cells), far = near + 8;
        var s = Cast("LightningWarpPlayer", level, Dummy(240, life: 100_000), Dummy(240, 200 + near), Dummy(240, 200 - far));
        s.GroundEffectsEnabled = true;
        Use(s, 1, 3, 40, target: 0);
        Assert.Equal((0, 0), (Lost(s, 0, 100_000), Lost(s, 1, Big)));
        Assert.Equal((200, 200), s.PlayerCellAt(3));
        _ = s.DamageMonsterQuietly(0, 75_000, 3).Count();
        Run(s, 3, 3.1);
        Assert.False(s.MonsterAlive(0));
        Assert.Equal((240, 200), s.PlayerCellAt(3.1));      // "You will teleport to this enemy"
        InDamage(Lost(s, 1, Big), Damage("LightningWarpPlayer", level, "lightning"));
        Assert.Equal(0, Lost(s, 2, Big));
        Run(s, 3.1, 10.9);
        Assert.Equal(["ShockedGround"], s.GroundEffectsNow.Select(g => g.Type));
        Run(s, 10.9, 11.3);
        Assert.Empty(s.GroundEffectsNow);
    }

    // Explosion radius 2.6 metres: the gem's fire damage and 5 % (10.7 % at level 20) of the corpse's life as physical.
    [Theory]
    [InlineData(1, 0.05)]
    [InlineData(20, 0.107)]
    public void Detonate_dead_adds_a_share_of_the_corpses_life(int level, double share)
    {
        if (!Ready) return;
        int near = (int)(26 * Cells) - 1, far = near + 9;
        double Blast(int life, out double outside)
        {
            var s = Cast("DetonateDeadPlayer", level, Dummy(230, life: life), Dummy(230, 200 + near), Dummy(230, 200 - far));
            _ = s.DamageMonsterQuietly(0, life, 0.5).Count();
            Use(s, 1, 3, 30);
            outside = Lost(s, 2, Big);
            return Lost(s, 1, Big);
        }
        double small = Blast(10, out double none), large = Blast(100_010, out _);
        Assert.Equal(0, none);
        InDamage(small, Damage("DetonateDeadPlayer", level, "fire"));
        Assert.InRange(large - small, 100_000 * share * 0.97, 100_000 * share * 1.03);
    }

    // ---- Impale and Bonestorm ----

    static double Attack(InstanceSessionPoe2 s, double at)
    {
        double before = Lost(s, 0, Big);
        for (double t = at; t < at + 6 && Lost(s, 0, Big) == before; t += 1.5) Use(s, t, t + 1.5, 4, slot: 0, target: 0);
        return Lost(s, 0, Big) - before;
    }

    // "stores 30% of the Pre-mitigation Physical Hit damage"; "Each Extracting Hit Extracts a single Impale, prioritising stronger ones".
    [Fact]
    public void An_attack_takes_the_strongest_impale_and_adds_what_it_stores()
    {
        if (!Ready) return;
        double Hit(double[] physical, out int left)
        {
            var s = Fight("ArmourBreakerPlayer", 1, [Dummy(204)]);
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            foreach (double p in physical) _ = s.ImpaleMonster(0, p, 1, 0, 0.5).Count();
            Assert.Equal(physical.Select(p => p * 0.3), s.MonsterImpales(0, 0.6));
            double lost = Attack(s, 1);
            left = s.MonsterImpales(0, 20).Count;
            return lost;
        }
        double plain = Hit([], out _);
        Assert.True(plain > 0);
        Assert.Equal(plain + 30_000, Hit([10_000, 100_000, 20_000], out int left), 1.0);
        Assert.Equal(2, left);
    }

    [Fact]
    public void Twenty_impales_stay_and_a_spell_takes_none()
    {
        if (!Ready) return;
        var s = Cast("ArcPlayer", 1, Dummy(215));
        _ = s.ImpaleMonster(0, 1000, 25, 0, 0.5).Count();
        Assert.Equal(20, s.MonsterImpales(0, 1).Count);
        Use(s, 1, 4, 15, target: 0);
        Assert.InRange(Lost(s, 0, Big), 1, 299);
        Assert.Equal(20, s.MonsterImpales(0, 4).Count);
    }

    // "Extracting Impale from a Poisoned target ... Physical damage equal to 20% of the stored damage to the target and all other
    // targets within 1.5 metres".
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_poisoned_target_erupts(bool poisoned)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, [Dummy(204), Dummy(204, 212), Dummy(204, 224)]);
        _ = s.ImpaleMonster(0, 100_000, 1, 0, 0.5).Count();
        if (poisoned) _ = s.ApplyBuff(s.MonsterId(0), "poison", 30, 0.5).Count();
        Attack(s, 1);
        Assert.Empty(s.MonsterImpales(0, 20));
        Assert.Equal(poisoned, Lost(s, 1, Big) >= 6000);
        Assert.True(Lost(s, 2, Big) < 6000);
    }

    static InstanceSessionPoe2 Storm(int level, params Poe2Monster[] monsters)
    {
        var s = Cast("BonestormPlayer", level, monsters);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    // "Can fire up to 20 Projectiles"; each adds a hit and an explosion, and both Impale at three times the magnitude.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Bonestorm_gathers_spikes_and_each_impales(int level)
    {
        if (!Ready) return;
        var s = Storm(level, Dummy(240));
        Use(s, 1, 1.9, 40, hold: 10);
        int some = s.BoneSpikes;
        Assert.InRange(some, 2, 8);
        Assert.Equal(0, Lost(s, 0, Big));                                  // nothing flies before it is let go
        s = Storm(level, Dummy(240));
        Use(s, 1, 6.05, 40, hold: 5);
        var seen = Watch(s, 1, 6.05, 9)[0];
        Assert.Equal(0, s.BoneSpikes);
        var (hit, blast) = (Damage("BonestormPlayer", level, "physical"), Damage("BonestormPlayer", level, "physical", 1));
        Assert.InRange(seen.Sum(x => x.Lost), 20 * hit.Min, 20 * (hit.Max + blast.Max) + 20);
        var stored = s.MonsterImpales(0, 9);
        Assert.Equal(20, stored.Count);
        Assert.All(stored, x => Assert.InRange(x, blast.Min * 0.9 - 0.5, hit.Max * 0.9 + 0.5));   // 30 % x 3
    }

    // Explosion radius 0.5 metres, 0.7 more with a Power Charge, 40 % more area for each further one; the charges are consumed.
    [Fact]
    public void Bonestorm_bursts_wider_with_power_charges()
    {
        if (!Ready) return;
        int Reached(int charges)
        {
            var s = Storm(1, [Dummy(240), .. Enumerable.Range(1, 9).Select(k => Dummy(240, 200 + 2 * k + 2))]);
            WornStats.Set(s, "_walkable", (Func<int, int, bool>)((_, _) => true));
            if (charges > 0) _ = s.GainCharges(ChargeTypePoe2.Power, charges, 0.9).Count();
            Use(s, 1, 4, 40, hold: 0.3, target: 0);
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 4));
            return Enumerable.Range(0, 10).Count(i => Lost(s, i, Big) > 0);
        }
        int none = Reached(0), one = Reached(1), three = Reached(3);
        Assert.True(none < one && one < three, $"{none} {one} {three}");
    }

    // The ranks of the client's line: every spike its own place, a whole share of the 40 cells apart.
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(20)]
    public void Bonestorms_spikes_share_out_the_line(int count)
    {
        var offsets = BonestormPoe2.Offsets(17, 0x1234, count, 40);
        Assert.Equal(Enumerable.Range(0, count).Select(k => k * (40 / count)), offsets.Order());
        Assert.Equal(offsets, BonestormPoe2.Offsets(17, 0x1234, count, 40));
    }

    // ---- the offerings ----

    const double Offers = 6, After = 7.5;

    // Skeletal Warriors summoned (two), then the offering on one of them; the others are left.
    static InstanceSessionPoe2 Offered(string offering, int level, bool offer, params Poe2Monster[] monsters)
    {
        var s = With(["SummonSkeletalWarriorsPlayer", "CometPlayer"], offering, level, monsters);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.BonusSpirit = 1000;
        Use(s, 0.1, Offers, 5, slot: 1);
        int skeletons = s.MinionIds.Count;
        Assert.True(skeletons >= 2, $"{skeletons} skeletons");
        if (offer) Use(s, Offers, After, 5);
        Assert.Equal((skeletons - (offer ? 1 : 0), offer ? 1 : 0), (Skeletons(s).Count, s.MinionIds.Count - Skeletons(s).Count));   // and its spike
        return s;
    }

    static List<int> Skeletons(InstanceSessionPoe2 s) => [.. Enumerable.Range(0, s.MinionIds.Count).Where(k => !s.MinionVariety(s.MinionIds[k])!.Contains("OfferingSpike"))];

    static System.Reflection.FieldInfo Field(object of, string name) => of.GetType().GetField(name,
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;

    static object Of(InstanceSessionPoe2 s, string list, int k) => ((System.Collections.IList)Field(s, list).GetValue(s)!)[k]!;
    static object MinionOf(InstanceSessionPoe2 s, int k) => Of(s, "_minions", k);

    // "Buff grants you {0}% increased Spell damage", while the spike is there: 6 seconds.
    [Theory]
    [InlineData(1, 20)]
    [InlineData(20, 77)]
    public void Soul_offering_raises_the_players_spell_damage(int level, int increase)
    {
        if (!Ready) return;
        double Comet(bool offer, double at)
        {
            var s = Offered("SoulOfferingPlayer", level, offer, Dummy(400, 400));
            Run(s, After, at);
            while (Skeletons(s) is [var first, ..]) WornStats.Call(s, "Unsummon", first, at);   // only the spell hits
            s.PlaceMonster(0, (240, 200), at);
            WornStats.Set(s, "_random", new Random(7));
            Use(s, at, at + 3, 40, slot: 2, target: 0);
            return Lost(s, 0, Big);
        }
        double without = Comet(false, After);
        Assert.True(without > 0);
        Assert.InRange(Comet(true, After) / without, 1 + increase / 100.0 - 0.05, 1 + increase / 100.0 + 0.05);
        Assert.Equal(Comet(false, 14), Comet(true, 14));                   // the spike is gone
    }

    // "Aura grants Minions {0}% increased Attack and Cast Speed", "increased damage", within 6 metres.
    [Theory]
    [InlineData(1, 20, 20)]
    [InlineData(20, 29, 58)]
    public void Pain_offering_drives_the_minions_round_it(int level, int speed, int damage)
    {
        if (!Ready) return;
        (double Lost, double Hit, double Speed) Fought(bool offer)
        {
            var s = Offered("PainOfferingPlayer", level, offer, Dummy(400, 400));
            while (Skeletons(s) is [_, .., var last]) WornStats.Call(s, "Unsummon", last, After);
            var one = MinionOf(s, 0);
            var factors = ((double)WornStats.Call(s, "MinionDamageMore", one, After)!, (double)WornStats.Call(s, "MinionSpeedMore", one, After)!);
            s.PlaceMonster(0, (225, 200), After);
            Run(s, After, After + 4);
            return (Lost(s, 0, Big), factors.Item1, factors.Item2);
        }
        var (with, without) = (Fought(true), Fought(false));
        Assert.Equal(1 + damage / 100.0, with.Hit / without.Hit, 3);
        Assert.Equal(1 + speed / 100.0, with.Speed / without.Speed, 3);
        Assert.True(without.Lost > 0 && with.Lost > without.Lost, $"{without.Lost} {with.Lost}");
    }

    // "Minions take {0}% less damage from Hits while shielded", "Absorbs first Hit dealing over 5% of Minion's maximum life",
    // "Damage reduction lingers for 3 seconds after Shield is lost".
    [Theory]
    [InlineData(1, 0.85)]
    [InlineData(20, 0.75)]
    public void Bone_offering_shields_until_it_absorbs_a_hit(int level, double takes)
    {
        if (!Ready) return;
        var s = Offered("BoneOfferingPlayer", level, true, Dummy(400, 400));
        uint id = s.MinionIds[0];
        int life = s.MinionLife(id)!.Value;
        // Chaos damage: the minion's armour (InstanceSessionPoe2.Allies.cs) takes nothing of it.
        var chaos = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Chaos] = 100 }, new Dictionary<string, int>());
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Dummy(400, 400).VarietyId] = new(chaos, chaos) });
        double Struck(double share, double at)
        {
            int before = s.MinionLife(id)!.Value, blow = (int)Math.Round(life * share);
            var state = Of(s, "_monsterStates", 0);
            Field(state, "SwingFrom").SetValue(state, typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [MinionOf(s, 0), at]));
            WornStats.Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(blow, blow, 1000, 10, 0, 0), id, at);
            return (before - s.MinionLife(id)!.Value) / (double)blow;
        }
        double unit = 1.0 / Math.Max(1, life * 0.04);                      // whole points of life
        Assert.InRange(Struck(0.04, After), takes - unit, takes + unit);
        Assert.Equal(0, Struck(0.5, After + 0.1));
        Assert.InRange(Struck(0.2, After + 0.2), takes - unit, takes + unit);
        Assert.InRange(Struck(0.2, After + 3.2), 1 - unit, 1 + unit);      // the offering still lasts, this minion's shield does not
    }

    // ---- Decay ----

    // Contagion, Essence Drain and Profane Ritual put Decay on; damage increases do not change how much.
    [Theory]
    [InlineData("ContagionPlayer", 1)]
    [InlineData("ContagionPlayer", 20)]
    [InlineData("EssenceDrainPlayer", 1)]
    [InlineData("EssenceDrainPlayer", 20)]
    public void Chaos_over_time_puts_decay_on(string effect, int level)
    {
        if (!Ready) return;
        double perSecond = Gem(effect).At(level)!.Combat!.Sets!.Max(x => x.Stats.GetValueOrDefault("base_decay_to_inflict_per_minute")) / 60.0;
        Assert.True(perSecond > 0);
        foreach (int increase in new[] { 0, 100 })
        {
            var s = Cast(effect, level, Dummy(220));
            s.BonusPlayerStats["damage_+%"] = increase;
            Use(s, 1, 2.5, 20, target: 0);
            double before = s.MonsterDecay(0);
            Assert.True(before > 0);
            Run(s, 2.5, 4.5);
            Assert.InRange((s.MonsterDecay(0) - before) / 2, perSecond * 0.85, perSecond * 1.15);
        }
    }

    // "Removes {0} Decay from targets per second", "Deals +{0} Chaos damage per second if target has Decay"; cone 3.8 metres.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Soul_extraction_feeds_on_decay(int level)
    {
        if (!Ready) return;
        var combat = Gem("SoulExtractionPlayer").At(level)!.Combat!.Sets![0];
        double own = combat.Dot["chaos"] / 60.0, more = combat.Stats["base_chaos_damage_to_deal_per_minute_if_target_has_decay"] / 60.0,
            takes = combat.Stats["base_decay_to_consume_per_minute"] / 60.0;
        (double Lost, double Left) Channel(double decay)
        {
            var s = Cast("SoulExtractionPlayer", level, Dummy(220), Dummy(180), Dummy(200 + (int)(38 * Cells) + 10));
            if (decay > 0) ((Dictionary<int, double>)Field(s, "_decay").GetValue(s)!)[0] = decay;
            Use(s, 1, 3, 20, hold: 10);
            double before = Lost(s, 0, Big);
            Run(s, 3, 7);
            Assert.Equal((0, 0), (Lost(s, 1, Big), Lost(s, 2, Big)));
            return ((Lost(s, 0, Big) - before) / 4, s.MonsterDecay(0));
        }
        var (without, with) = (Channel(0), Channel(takes * 1000));
        Assert.InRange(without.Lost, own * 0.9 - 0.3, own * 1.1 + 0.3);
        Assert.InRange(with.Lost, (own + more) * 0.9, (own + more) * 1.1);
        Assert.InRange((takes * 1000 - with.Left) / takes, 5, 6.2);        // seconds of removing it, of the 6 held
        Assert.Equal(without.Lost, Channel(takes).Lost, own * 0.1 + 0.3);  // used up in the first second
    }

    // The client draws the cracks from the buff decay_tracker (row 3339) and the stat current_decay (row 27462 + 1) on the monster.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_client_is_told_the_decay_on_a_monster(int level)
    {
        if (!Ready) return;
        static byte[] Told(uint id, int value) => InstanceCombatPoe2.StatsUpdate(id, [(Protocol.Poe2Build.Stat(0x6b47), value)]);
        var s = Cast("SoulExtractionPlayer", level, Dummy(220), Dummy(180));
        double takes = Gem("SoulExtractionPlayer").At(level)!.Combat!.Sets![0].Stats["base_decay_to_consume_per_minute"] / 60.0;
        ((Dictionary<int, double>)Field(s, "_decay").GetValue(s)!)[0] = takes * 1.5;
        var sent = new List<byte[]>();
        void For(double from, double to) { for (double t = from; t < to; t += 0.05) sent.AddRange(s.Tick(t)); }
        Use(s, 1, 1.05, 20, hold: 10);
        For(1.05, 2);
        Assert.True(s.HasBuff(s.MonsterId(0), "decay_tracker", 2));
        Assert.Contains(Told(s.MonsterId(0), (int)Math.Round(s.MonsterDecay(0))), sent);
        For(2, 5);
        Assert.Equal(0, s.MonsterDecay(0));
        Assert.False(s.HasBuff(s.MonsterId(0), "decay_tracker", 5));
        Assert.Single(sent, m => m.AsSpan().SequenceEqual(Told(s.MonsterId(0), 0)));
        Assert.DoesNotContain(Told(s.MonsterId(1), 0), sent);
        Assert.False(s.HasBuff(s.MonsterId(1), "decay_tracker", 5));
    }

    // 5 % slower for each second in the cone, up to 30 %, until its damage over time is over.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Soul_extraction_slows_more_the_longer_it_lasts(int level)
    {
        if (!Ready) return;
        var s = Cast("SoulExtractionPlayer", level, Dummy(220), Dummy(180));
        Use(s, 1, 3, 20, hold: 12);
        double early = s.MonsterMoveSpeed(0, 3);
        Run(s, 3, 5);
        Assert.Equal(0.1, early - s.MonsterMoveSpeed(0, 5), 3);
        Assert.InRange(early, 0.9, 0.95);
        Run(s, 5, 11);
        Assert.Equal((0.7, 1), (Math.Round(s.MonsterMoveSpeed(0, 11), 6), s.MonsterMoveSpeed(1, 11)));
        Assert.Equal(1, s.MonsterMoveSpeed(0, 16));
    }

    // "Limit" of 10 explosions: twelve cursed enemies in its area, two keep their curse.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hexblast_bursts_ten_curses_at_most(int level)
    {
        if (!Ready) return;
        var s = With(["EnfeeblePlayer"], "HexblastPlayer", level, [.. Enumerable.Range(0, 12).Select(i => Dummy(238 + i % 4, 199 + i / 4))]);
        Use(s, 1, 4, 40, slot: 1);
        Assert.Equal(12, Enumerable.Range(0, 12).Count(i => s.MonsterDebuffs(i, 4).Count > 0));
        Use(s, 4, 6, 40, target: 0);
        Assert.Equal(2, Enumerable.Range(0, 12).Count(i => s.MonsterDebuffs(i, 5.5).Count > 0));
    }

    // ---- Profane Ritual ----

    // Without a corpse nothing happens; with one the ritual burns within its radius for 2 seconds, puts its Decay on, takes the
    // corpse and gives a Power Charge.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Profane_ritual_burns_round_a_corpse_and_gives_a_power_charge(int level)
    {
        if (!Ready) return;
        var set = Gem("ProfaneRitualPlayer").At(level)!.Combat!.Sets![0];
        double chaos = set.Dot["chaos"] / 60.0, decay = set.Stats["base_decay_to_inflict_per_minute"] / 60.0;
        int near = (int)(22 * Cells) - 1;
        foreach (bool corpse in new[] { false, true })
        {
            var s = Cast("ProfaneRitualPlayer", level, Dummy(230, life: 10), Dummy(230, 200 + near), Dummy(230, 200 - near - 9));
            if (corpse) _ = s.DamageMonsterQuietly(0, 10, 0.5).Count();
            s.Arrange("mana", 0, "off");
            double before = s.PlayerMana;
            Use(s, 1, 1.02, 30);
            Assert.True(corpse == s.PlayerMana < before, $"mana {before} -> {s.PlayerMana}, corpse {corpse}");
            Run(s, 1.02, 2.5);
            Assert.Equal((corpse ? 1 : 0, 0), (s.SpellGroundEffects, s.Charges(ChargeTypePoe2.Power, 2.5)));
            Run(s, 2.5, 6);
            Assert.Equal(corpse ? 1 : 0, s.Charges(ChargeTypePoe2.Power, 6));
            Assert.Equal(0, Lost(s, 2, Big));
            Assert.True(corpse == ((HashSet<int>)Field(s, "_usedCorpses").GetValue(s)!).Contains(0), "the corpse is used");
            if (!corpse) { Assert.Equal((0, 0.0), (Lost(s, 1, Big), s.MonsterDecay(1))); continue; }
            Assert.InRange(Lost(s, 1, Big), chaos * 2 * 0.93 - 1, chaos * 2 * 1.07 + 1);
            Assert.InRange(s.MonsterDecay(1), decay * 2 * 0.93, decay * 2 * 1.07);
        }
    }

    // RitualOfPowerAuraVisual (0x141b00510) reads the rune's cell and ground height from the list, unchecked: without the heights no buff.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_rituals_corpse_carries_its_buff_with_the_ground_height(bool known)
    {
        if (!Ready) return;
        var s = Cast("ProfaneRitualPlayer", 1, Dummy(230, life: 10));
        if (known)
        {
            var ground = new short[600 * 600];
            ground[200 * 600 + 230] = -12;
            s.GroundHeights = (ground, 600, 600);
        }
        int row = Poe2Buffs.Load(PresetWorldPoe2.Table("buffs.json")).Find("ritual_of_power_damage")!.Row;
        _ = s.DamageMonsterQuietly(0, 10, 0.5).Count();
        var placed = Added(Use(s, 1, 2, 30), row);
        if (!known) { Assert.Empty(placed); return; }
        Assert.Equal(InstanceBuffsPoe2.AddBuff(0, 0, 0, data: [230, 200, unchecked((uint)-12)])[^16..], Assert.Single(placed)[^16..]);
        Assert.Contains(Run(s, 2, 6), x => IsRemoval(x.Message));
    }

    static List<byte[]> Added(IEnumerable<(double At, byte[] Message)> sent, int row) =>
        [.. sent.Select(x => x.Message).Where(m => (m[0] << 8 | m[1]) == InstanceBuffsPoe2.AddBuffId && (m[15] << 8 | m[16]) == row)];
    static bool IsRemoval(byte[] m) => (m[0] << 8 | m[1]) == InstanceBuffsPoe2.RemoveBuffId;

    // One ritual to a corpse, five at a time; the sixth ends the first, which gives nothing.
    [Fact]
    public void Profane_rituals_take_a_corpse_each_and_five_at_a_time()
    {
        if (!Ready) return;
        var s = Cast("ProfaneRitualPlayer", 1, [.. Enumerable.Range(0, 6).Select(k => Dummy(215 + 5 * k, life: 10))]);
        s.BonusPlayerStats["skill_effect_duration_+%"] = 1000;
        for (int k = 0; k < 6; k++) _ = s.DamageMonsterQuietly(k, 10, 0.5).Count();
        for (int k = 0; k < 5; k++)
        {
            Use(s, 1 + 1.5 * k, 2.5 + 1.5 * k, 15);
            Assert.Equal(k + 1, s.SpellGroundEffects);
        }
        Use(s, 8.5, 10, 15 + 5 * 5);
        Assert.Equal(5, s.SpellGroundEffects);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 10));
    }

    // "{0}% chance to not destroy Corpses when Consuming them": the corpse stays for the next one, the charge comes all the same.
    [Theory]
    [InlineData("ProfaneRitualPlayer")]
    [InlineData("DetonateDeadPlayer")]
    public void A_corpse_may_outlast_its_use(string effect)
    {
        if (!Ready) return;
        foreach (int chance in new[] { 0, 100 })
        {
            var s = Cast(effect, 1, Dummy(230, life: 10), Dummy(236));
            s.BonusPlayerStats["base_chance_to_not_consume_corpse_%"] = chance;
            _ = s.DamageMonsterQuietly(0, 10, 0.5).Count();
            Use(s, 1, 6, 30);
            double once = Lost(s, 1, Big);
            Assert.True(once > 0);
            Use(s, 6, 11, 30);
            Assert.Equal(chance == 100, Lost(s, 1, Big) > once);
            if (effect == "ProfaneRitualPlayer") Assert.Equal(chance == 100 ? 2 : 1, s.Charges(ChargeTypePoe2.Power, 11));
        }
    }

    // ---- Skeletal Cleric ----

    // Two warriors, and a Cleric beside them or not; every warrior with room for a heal.
    static InstanceSessionPoe2 Tended(int level, bool cleric)
    {
        var s = With(["SummonSkeletalWarriorsPlayer"], cleric ? "SummonSkeletalClericsPlayer" : "CometPlayer", level, Still(400, 400));
        s.BonusSpirit = 1000;
        Run(s, 0.1, 4);
        Assert.Equal(cleric ? 3 : 2, s.MinionIds.Count);
        foreach (int k in Warriors(s))
        {
            var m = MinionOf(s, k);
            var monster = (Poe2Monster)Field(m, "Monster").GetValue(m)!;
            Field(m, "Monster").SetValue(m, monster with { Object = monster.Object with { Life = 1_000_000 } });
            Field(m, "Life").SetValue(m, 1_000_000);
        }
        return s;
    }

    static (int X, int Y) CellOf(InstanceSessionPoe2 s, int k, double t) => ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static |
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s, [MinionOf(s, k), t])!;

    static List<int> Warriors(InstanceSessionPoe2 s) =>
        [.. Enumerable.Range(0, s.MinionIds.Count).Where(k => s.MinionVariety((uint)Field(MinionOf(s, k), "Id").GetValue(MinionOf(s, k))!)!.Contains("Warrior"))];

    // HealSkeletonClericMinion: life regeneration for 4 seconds, 776 a minute for a Cleric of level 2, 27 456 for one of level 40.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_cleric_regenerates_a_hurt_minions_life_for_four_seconds(int level)
    {
        if (!Ready) return;
        using var kits = System.Text.Json.JsonDocument.Parse(File.ReadAllText(PresetWorldPoe2.Table("monster-skills.json")));
        var heal = kits.RootElement.GetProperty("monsters").EnumerateArray().SelectMany(m => m.GetProperty("skills").EnumerateArray())
            .First(x => x.GetProperty("id").GetString() == "HealSkeletonClericMinion");
        int perMinute = heal.GetProperty("byLevel").GetProperty("skeletal_cleric_grants_base_life_regeneration_rate_per_minute")[level - 1][1].GetInt32();
        foreach (bool cleric in new[] { false, true })
        {
            var s = Tended(level, cleric);
            var m = MinionOf(s, Warriors(s)[0]);
            Field(m, "Life").SetValue(m, 1000);
            Field(m, "DamagedAt").SetValue(m, 4.0);   // The injury at t=4 also starts the eight-second delay.
            double t = 4, until = 0;
            for (; t < 12 && (until == 0 || t < until + 0.05); t += 0.05)
            {
                s.Tick(t);
                if (until == 0 && (double)Field(m, "HealUntil").GetValue(m)! is > 0 and var ends) until = ends;
            }
            int gained = (int)Field(m, "Life").GetValue(m)! - 1000;
            if (!cleric) Assert.Equal(0, gained);
            else Assert.InRange(gained, perMinute * 4 / 60.0 - 1.01, perMinute * 4 / 60.0 + 0.01);
        }
    }

    // ResurrectSkeletonClericMinion: a fallen Skeleton at a time, every 5 seconds; without a Cleric the first is back after 8 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_cleric_revives_fallen_skeletons_where_they_fell(int level)
    {
        if (!Ready) return;
        (List<double> Back, List<double> Away) Fall(bool cleric)
        {
            var s = Tended(level, cleric);
            var fell = new List<(int X, int Y)>();
            foreach (int k in Warriors(s))
            {
                var m = MinionOf(s, k);
                fell.Add(CellOf(s, k, 4));
                Field(m, "Life").SetValue(m, 0);
            }
            var (back, away) = (new List<double>(), new List<double>());
            int have = 0;
            for (double t = 4.05; t < 20; t += 0.05)
            {
                s.Tick(t);
                var now = Warriors(s);
                for (; have < now.Count; have++)
                {
                    back.Add(t - 4);
                    var cell = CellOf(s, now[have], t);
                    away.Add(fell.Min(f => Math.Sqrt((f.X - cell.X) * (f.X - cell.X) + (f.Y - cell.Y) * (f.Y - cell.Y))));
                }
            }
            return (back, away);
        }
        var (alone, tended) = (Fall(false).Back, Fall(true));
        Assert.Equal(2, alone.Count);
        Assert.True(alone[0] > 8);
        Assert.Equal(2, tended.Back.Count);
        Assert.InRange(tended.Back[0], 0.1, 2.5);
        Assert.True(tended.Back[1] - tended.Back[0] is > 4.5 and < 7, string.Join(" ", tended.Back) + " alone " + string.Join(" ", alone) + " away " + string.Join(" ", tended.Away));
        Assert.All(tended.Away, d => Assert.True(d < 1));
    }
}
