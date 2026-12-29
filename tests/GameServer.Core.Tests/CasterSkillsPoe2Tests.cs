using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Sorceress' and the Witch's skill gems in fights, each text of theirs at the first and the last gem level (the
/// marks of scripts/re/poe2/skill_checks_caster.json). The same seed gives the same rolls, so two fights that differ in one thing
/// differ by what that does.</summary>
public class CasterSkillsPoe2Tests
{
    const double Cells = InstanceSessionPoe2.CellsPerRadiusUnit;

    static InstanceSessionPoe2 Cast(string effect, int level, params Poe2Monster[] monsters) => With([], effect, level, monsters);

    // With the rules the game is played with: resistances and ailments by the client's numbers, and the build-up bars.
    static InstanceSessionPoe2 With(string[] others, string effect, int level, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Sorceress, [], others);
        (s.CombatRules, s.StunBar, s.HitTypes) = (true, true, HitTypes.Value);
        return s;
    }

    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static Poe2Gems.LevelSet Set(string effect, int level, int set = 0) => Gem(effect).At(level)!.Combat!.Sets!.First(s => s.Set == set);
    static void Kill(InstanceSessionPoe2 s, int i, double now) => _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), now).Count();

    // ---- Frost Bomb ----

    // "Initially applies 30% Elemental Exposure and 2% Exposure per pulse, up to a maximum of 50%"; "Exposure duration is 8
    // seconds"; "Pulse and explosion radius" 2.4 m, 3.1 m at level 20; the client's bomb pulses at 0 s, then 0.2 s x 1.1^n apart.
    [Theory]
    [InlineData(1, 24)]
    [InlineData(20, 31)]
    public void Frost_bomb_exposes_more_with_each_pulse(int level, int radius)
    {
        if (!Ready) return;
        int inside = (int)(radius * Cells) - 1, outside = (int)(radius * Cells) + 12;
        var s = Cast("FrostBombPlayer", level, Still(240 + inside, 200, level: 1), Still(240 + outside, 200, level: 1),
            Still(240, 200, rarity: MonsterRarity.Magic, level: 1), Still(240, 204, rarity: MonsterRarity.Rare, level: 1),
            Still(240, 196, rarity: MonsterRarity.Unique, level: 1));
        var seen = new List<(double At, int Percent)>();
        double burst = 0, placed = 0;
        Use(s, 1, 1.1, 40);
        for (double t = 1.1; t < 7; t += 1 / 30.0)
        {
            Run(s, t, t + 0.001);
            int e = s.MonsterExposure(0, Poe2DamageType.Fire, t);
            if (e > 0 && placed == 0) placed = t;
            if (e > 0 && (seen.Count == 0 || seen[^1].Percent != e)) seen.Add((t, e));
            if (burst == 0 && Lost(s, 0) > 0) burst = t;
        }
        Assert.Equal([30, 32, 34, 36, 38, 40, 42, 44, 46, 48, 50], seen.Select(x => x.Percent));
        Assert.InRange(burst - placed, 3.95, 4.05);                       // "Detonation Time" 4 s
        Assert.InRange(seen[1].At - placed, 0.16, 0.24);
        Assert.InRange(seen[^1].At - placed, 3.13, 3.24);                 // 0.2 x (1.1^10 - 1) / 0.1
        Assert.Equal(0, s.MonsterExposure(1, Poe2DamageType.Fire, 6));
        Assert.Equal(0, Lost(s, 1));
        // KeywordPopups Exposure: 15, 30 and 50 % less on magic, rare and unique monsters.
        Assert.Equal((43, 35, 25), (s.MonsterExposure(2, Poe2DamageType.Fire, 6), s.MonsterExposure(3, Poe2DamageType.Fire, 6), s.MonsterExposure(4, Poe2DamageType.Fire, 6)));
        double last = placed + 0.2 * (Math.Pow(1.1, 11) - 1) / 0.1;
        Assert.Equal((50, 0), (s.MonsterExposure(0, Poe2DamageType.Fire, last + 7.9), s.MonsterExposure(0, Poe2DamageType.Fire, last + 8.1)));
    }

    // Exposure lowers fire, cold and lightning resistance, not chaos; at level 1 "Cannot apply Exposure to enemies of level higher
    // than 20": the same burst deals 50 % more where it applied.
    [Fact]
    public void Exposure_adds_its_percent_to_elemental_hits_up_to_the_level_limit()
    {
        if (!Ready) return;
        double Burst(int level, int monster, out InstanceSessionPoe2 s)
        {
            s = Cast("FrostBombPlayer", level, Still(240, 200, level: monster));
            Use(s, 1, 6.5, 40);
            return Lost(s, 0);
        }
        double low = Burst(1, 20, out var with), high = Burst(1, 21, out var without);
        Assert.Equal((50, 0), (with.MonsterExposure(0, Poe2DamageType.Fire, 6.5), without.MonsterExposure(0, Poe2DamageType.Fire, 6.5)));
        Assert.InRange(low / high, 1.5 - 0.6 / high, 1.5 + 0.6 / high);
        foreach (var e in new[] { Poe2SkillKinds.Element.Fire, Poe2SkillKinds.Element.Cold, Poe2SkillKinds.Element.Lightning })
            Assert.Equal(without.MonsterTakenMore(0, e, 6.5) + 0.5, with.MonsterTakenMore(0, e, 6.5), 6);
        Assert.Equal(without.MonsterTakenMore(0, Poe2SkillKinds.Element.Chaos, 6.5), with.MonsterTakenMore(0, Poe2SkillKinds.Element.Chaos, 6.5), 6);
        Burst(20, 90, out var last);                                      // no limit from level 100 on
        Assert.Equal(50, last.MonsterExposure(0, Poe2DamageType.Fire, 6.5));
    }

    // "{0}% increased Exposure Effect" of worn items counts for the bomb's own 50 % too, once.
    [Theory]
    [InlineData(0, 50)]
    [InlineData(20, 60)]
    public void A_worn_items_exposure_effect_counts_for_the_bomb(int effect, int percent)
    {
        if (!Ready) return;
        var s = Cast("FrostBombPlayer", 1, Still(240, 200, level: 1));
        s.BonusPlayerStats["exposure_effect_+%"] = effect;
        Use(s, 1, 6.5, 40);
        Assert.Equal(percent, s.MonsterExposure(0, Poe2DamageType.Fire, 6.5));
    }

    // "Chills Enemies as though dealing 300% more damage".
    [Theory]
    [InlineData(1, 5)]
    [InlineData(20, 40)]
    public void Frost_bomb_chills_as_four_times_its_damage(int level, int monster)
    {
        if (!Ready) return;
        var s = Cast("FrostBombPlayer", level, Still(240, 200, level: monster));
        Use(s, 1, 6.5, 40);
        double exposure = 1 + s.MonsterExposure(0, Poe2DamageType.Fire, 6.5) / 100.0, cold = Lost(s, 0) / exposure;
        double four = Poe2CombatRules.ChillEffect(4 * cold, s.MonsterAilmentThreshold(0));
        double slow = s.MonsterChillSlow(0, 6.5) * 100;
        Assert.InRange(slow, four * 0.96, four * 1.04);
        Assert.InRange(slow, 30, 50);
        Assert.True(Poe2CombatRules.ChillEffect(cold, s.MonsterAilmentThreshold(0)) < slow - 1);
    }

    // ---- Ice Nova ----

    // "Knocking Back enemies based on how close they are to you": 50 % more at the caster, 90 % less 20 cells off, by the square
    // of the distance (the client's 0x141d0b960).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_nova_knocks_the_near_back_further(int level)
    {
        if (!Ready) return;
        Assert.Equal((50, 15, -90), (InstanceSessionPoe2.GenericKnockbackPercent(50, -90, 20, 1, 0, 0),
            InstanceSessionPoe2.GenericKnockbackPercent(50, -90, 20, 1, 10, 0), InstanceSessionPoe2.GenericKnockbackPercent(50, -90, 20, 1, 0, 20)));
        int[] at = [5, -10, 17];
        var s = Cast("IceNovaPlayer", level, Still(200 + at[0], 200), Still(200, 200 + at[1]), Still(200, 200 + at[2]), Still(200 - (int)(32 * Cells) - 12, 200));
        Use(s, 1, 3, 30);
        for (int i = 0; i < 3; i++)
        {
            Assert.True(Lost(s, i) > 0);
            var (x, y) = s.MonsterCell(i, 3);
            double pushed = Math.Abs(x - 200) + Math.Abs(y - 200) - Math.Abs(at[i]);
            double cells = Poe2Knockback.Cells(InstanceSessionPoe2.GenericKnockbackPercent(50, -90, 20, 1, at[i], 0));
            Assert.InRange(pushed, cells - 1, cells + 1);
        }
        Assert.Equal(0, Lost(s, 3));
    }

    // "{0}% more Magnitude of Chill inflicted": 100 % at level 1, 157 % at level 20, on a monster of the level at which the chill lies
    // between the least and the most there is.
    [Theory]
    [InlineData(1, 100)]
    [InlineData(20, 157)]
    public void Ice_nova_chills_more(int level, int more)
    {
        if (!Ready) return;
        int compared = 0;
        for (int monster = 1; monster <= 90; monster += 3)
        {
            var s = Cast("IceNovaPlayer", level, Still(210, 200, level: monster));
            Use(s, 1, 3, 30);
            double expected = Poe2CombatRules.ChillEffect(Lost(s, 0), s.MonsterAilmentThreshold(0), 1 + more / 100.0),
                plain = Poe2CombatRules.ChillEffect(Lost(s, 0), s.MonsterAilmentThreshold(0));
            if (expected < Poe2AilmentConstants.ChillMinimumEffect + 1 || expected - plain < 1) continue;
            Assert.Equal(expected, s.MonsterChillSlow(0, 3) * 100, 6);
            compared++;
        }
        Assert.True(compared > 0, "no monster level shows the difference");
    }

    // "Casting Ice Nova targeting near a Frostbolt Projectile will cause it to originate from the Frostbolt instead of you".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_nova_starts_from_the_frostbolt_it_is_aimed_at(int level)
    {
        if (!Ready) return;
        double Far(bool bolt, int aim)
        {
            var s = With(["FrostboltPlayer"], "IceNovaPlayer", level, Still(250, 222));
            if (bolt) Use(s, 1, 2.2, 100, slot: 1);
            double before = Lost(s, 0);
            Use(s, 2.2, 3.6, aim);
            return Lost(s, 0) - before;
        }
        Assert.Equal(0, Far(false, 70));
        Assert.True(Far(true, 70) > 0);
        Assert.Equal(0, Far(true, 3));                                    // aimed at the player's feet: the player is nearer
    }

    // "Consumes a Cold Infusion if possible": the infused set's damage over the wider radius (its set is the action's own then, as
    // Spark's and Comet's are; that it takes the plain one's place is read from that).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_nova_with_a_cold_infusion_blasts_harder_and_wider(int level)
    {
        if (!Ready) return;
        double[] Dealt(bool infused)
        {
            var s = Cast("IceNovaPlayer", level, Still(210, 200), Still(200 + (int)(32 * Cells) + 10, 200));
            if (infused) _ = s.GainInfusion(InfusionPoe2.Cold, 1, 0.9).Count();
            Use(s, 1, 3, 30);
            return [Lost(s, 0), Lost(s, 1)];
        }
        var (min, max) = Set("IceNovaPlayer", level, 2).Damage["cold"];
        double[] plain = Dealt(false), wide = Dealt(true);
        Assert.Equal(0, plain[1]);
        Assert.True(plain[0] > 0 && wide[1] >= min);
        Assert.InRange(wide[0], min, max * 2);
    }

    // ---- Spark ----

    // "Fires 4 Projectiles" (9 at level 20), "Projectile duration is 2 seconds", "Projectiles fired at the same time can Hit the same
    // target no more than once per second": with a monster in every cell across its way (they have no body: a spark strikes the one whose cell it enters) one volley strikes it at most twice in its 2 s.
    [Theory]
    [InlineData(1, 4)]
    [InlineData(20, 9)]
    public void Sparks_of_one_cast_hit_a_target_once_a_second(int level, int sparks)
    {
        if (!Ready) return;
        var s = Cast("SparkPlayer", level, [.. Enumerable.Range(0, 90).Select(k => Still(212, 156 + k))]);
        var (min, max) = Set("SparkPlayer", level).Damage["lightning"];
        var hits = Enumerable.Range(0, 90).Select(_ => new List<double>()).ToArray();
        var had = new double[90];
        Use(s, 1, 1.1, 12);
        for (double t = 1.1; t < 5; t += 1 / 30.0)
        {
            Run(s, t, t + 0.001);
            for (int i = 0; i < 90; i++)
            {
                if (Lost(s, i) == had[i]) continue;
                hits[i].Add(t);
                Assert.InRange(Lost(s, i) - had[i], min, max * 2.5);
                had[i] = Lost(s, i);
            }
        }
        Assert.Equal(sparks, s.LastSparks.Count);
        Assert.All(s.LastSparks, k => Assert.InRange(k.Flight.End, 0.1, 2.01));
        Assert.InRange(hits.Sum(h => h.Count), 1, sparks);               // none pierces
        Assert.All(hits, h => Assert.InRange(h.Count, 0, 2));
    }

    // A cast looks up to two seconds ahead for whom its sparks strike: the player stays where it walked to, whether or not the
    // monster searches its path round the player's body then.
    [Fact]
    public void Sparks_at_a_walking_monster_leave_the_player_where_it_walked()
    {
        if (!Ready) return;
        List<(int X, int Y)> Cells(bool searches)
        {
            var s = Cast("SparkPlayer", 1, Still(260, 200));
            s.MonsterClientPathEnabled = searches;
            var open = new byte[460 * 460];
            Array.Fill(open, (byte)5);
            s.WalkArea = Poe2Pathfinder.Area.FromGrid(open, 460, 460);
            s.MonsterWalkOf(0).Go((330, 200), 1);
            s.Walk.Turn(-1, 0, 1);
            var cells = new List<(int X, int Y)>();
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1.1);
            for (double t = 1.1 + 1 / 30.0; t < 2.5; t += 1 / 30.0)
            {
                if (cells.Count == 1) s.Handle(Release, t);
                s.Tick(t);
                cells.Add(s.Walk.Cell(t));
            }
            Assert.NotEmpty(s.LastSparks);
            return cells;
        }
        Assert.Equal(Cells(false), Cells(true));
    }

    // ---- Contagion ----

    // Its damage by level, "Spread radius is 1.7 metres", "100% more Damage for each time it has spread, up to 300%".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Contagion_deals_more_with_each_spread(int level)
    {
        if (!Ready) return;
        int step = (int)(17 * Cells) - 1;
        double rate = Set("ContagionPlayer", level).Dot["chaos"] / 60.0;
        var s = Cast("ContagionPlayer", level, [.. Enumerable.Range(0, 7).Select(k => Still(215 + k * step, 200)), Still(215, 200 + (int)(17 * Cells) + 12)]);
        Use(s, 1, 2.2, 15, target: 0);
        for (int k = 0; k < 6; k++)
        {
            double now = 2.2 + 0.2 * k;
            Assert.InRange(s.MonsterSpellDot(k), rate * Math.Min(4, 1 + k) - 0.6, rate * Math.Min(4, 1 + k) + 0.6);
            Assert.Equal(0, s.MonsterSpellDot(k + 1));
            Kill(s, k, now);
            Run(s, now, now + 0.2);
        }
        Assert.Equal(0, s.MonsterSpellDot(7));
    }

    // "it spreads itself, Curses, and other Chaos damage over time Debuffs on the target to nearby enemies. Each Poison Spread this
    // way is spread to one target in range, other spread Debuffs are spread to all targets".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Contagion_takes_curses_essence_drain_and_a_poison_along(int level)
    {
        if (!Ready) return;
        double Rate(string effect, int set, int at) => Set(effect, at, set).Dot["chaos"] / 60.0;
        var s = With(["EssenceDrainPlayer", "DespairPlayer"], "ContagionPlayer", level, Still(215, 200, level: 1), Still(219, 204, level: 1), Still(211, 206, level: 1));
        Use(s, 1, 2.2, 15, slot: 1, target: 0);
        double drained = Rate("EssenceDrainPlayer", 1, 1), contagion = Rate("ContagionPlayer", 0, level);
        Assert.InRange(s.MonsterSpellDot(0), drained - 0.6, drained + 0.6);
        s.PoisonMonster(0, 7, 6, 2.2);
        Use(s, 2.2, 3.4, 15, target: 0);
        Kill(s, 0, 3.4);
        Run(s, 3.4, 3.6);
        double[] on = [s.MonsterSpellDot(1), s.MonsterSpellDot(2)];
        Assert.InRange(on.Max(), 2 * contagion + drained + 7 - 1, 2 * contagion + drained + 7 + 1);
        // 1.0.0 spreads a poison to one, 1.0.1 to three of those in reach.
        double least = 2 * contagion + drained + 7;
        Assert.InRange(on.Min(), least - 1, least + 1);

        // The curse goes over too, where only the one that dies had it.
        s = With(["EssenceDrainPlayer", "DespairPlayer"], "ContagionPlayer", level, Still(240, 200, level: 1), Still(251, 200, level: 1));
        Use(s, 1, 4, 27, slot: 2);
        Assert.Equal(["DespairPlayer"], s.MonsterDebuffs(0, 4));
        Assert.Empty(s.MonsterDebuffs(1, 4));
        Use(s, 4, 5.4, 40, target: 0);
        Kill(s, 0, 5.4);
        Run(s, 5.4, 5.6);
        Assert.Equal(["DespairPlayer"], s.MonsterDebuffs(1, 5.6));
    }

    // ---- the curses ----

    // "Curse applies after 1.5 second delay", its radius, "Curse duration", the level limit and what it does, by level.
    [Theory]
    [InlineData("EnfeeblePlayer", 1, 15, 8, -20)]
    [InlineData("EnfeeblePlayer", 20, 31, 9, -29)]
    [InlineData("TemporalChainsPlayer", 1, 15, 8, -40)]
    [InlineData("TemporalChainsPlayer", 20, 31, 9, -59)]
    [InlineData("ElementalWeaknessPlayer", 1, 15, 8, -40)]
    [InlineData("ElementalWeaknessPlayer", 20, 31, 9, -59)]
    [InlineData("DespairPlayer", 1, 15, 8, -35)]
    [InlineData("DespairPlayer", 20, 31, 9, -49)]
    [InlineData("VulnerabilityPlayer", 1, 15, 8, 16)]
    [InlineData("VulnerabilityPlayer", 20, 31, 9, 19210)]
    public void A_curse_lands_late_on_its_area_for_its_time(string effect, int level, int radius, int seconds, int amount)
    {
        if (!Ready) return;
        int inside = (int)(radius * Cells) - 1, outside = (int)(radius * Cells) + 12;
        var s = Cast(effect, level, Still(240, 200, level: 20) with { LevelStats = new(20, 1000, 0, 0, 0, 0, 50_000) }, Still(240 + inside, 200, level: 20), Still(240 + outside, 200, level: 20), Still(240, 204, level: 21));
        double landed = 0, ended = 0, released = 1 + Gem(effect).Effect.CastMs / 1000.0;
        Use(s, 1, 1.1, 40);
        for (double t = 1.1; t < 14; t += 1 / 30.0)
        {
            Run(s, t, t + 0.001);
            bool on = s.MonsterDebuffs(0, t).Count > 0;
            if (on && landed == 0) landed = t;
            if (!on && landed > 0 && ended == 0) ended = t;
            if (!on || t < landed + 1 || t > landed + 1.04) continue;
            Assert.Equal([effect], s.MonsterDebuffs(1, t));
            Assert.Empty(s.MonsterDebuffs(2, t));
            Assert.Equal(level == 20 ? 1 : 0, s.MonsterDebuffs(3, t).Count);
            double Taken(Poe2SkillKinds.Element e) => s.MonsterTakenMore(0, e, t) - s.MonsterTakenMore(2, e, t);
            double elemental = effect == "ElementalWeaknessPlayer" ? -amount / 100.0 : 0;
            Assert.Equal(elemental, Taken(Poe2SkillKinds.Element.Fire), 6);
            Assert.Equal(elemental, Taken(Poe2SkillKinds.Element.Lightning), 6);
            Assert.Equal(effect == "DespairPlayer" ? -amount / 100.0 : 0, Taken(Poe2SkillKinds.Element.Chaos), 6);
            Assert.Equal(effect == "EnfeeblePlayer" ? 1 + amount / 100.0 : 1, s.MonsterDamageMore(0, t), 6);
            Assert.Equal(effect == "TemporalChainsPlayer" ? 1 + amount / 100.0 : 1, s.MonsterActionSpeed(0, t), 6);
            Assert.Equal(effect == "VulnerabilityPlayer" ? amount : 0, s.CursedArmour(0, t));
            // Off the armour once, for a spell's physical part as for an attack's.
            int armour = s.MonsterArmour(0, t);
            double hits = 1000 * (1 - Poe2CombatRules.ArmourReduction(Math.Max(0, armour - (effect == "VulnerabilityPlayer" ? amount : 0)), 1000, Poe2CombatRules.MonsterMaxPhysicalReduction));
            Assert.Equal(hits, (double)WornStats.Call(s, "PhysicalHitTaken", 0, 1000.0, t)!, 6);
            var parts = DamagePoe2.From(e => e == DamageType.Physical ? 1000 : 0);
            Assert.Equal(hits, ((DamagePoe2)WornStats.Call(s, "MitigateAttack", 0, 0u, Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("AttackRoll", System.Reflection.BindingFlags.NonPublic)!, 1000, 0.0, null, false), parts, t, false)!).Physical, 6);
        }
        Assert.InRange(landed, 1.5 + 1, 1.5 + released + 0.05);
        Assert.InRange(ended - landed, seconds - 0.05, seconds + 0.05);
    }

    // Temporal Chains: "Curse makes other effects on targets expire 25% slower".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Temporal_chains_keeps_other_effects_on_longer(int level)
    {
        if (!Ready) return;
        double Poisoned(bool cursed)
        {
            var s = Cast("TemporalChainsPlayer", level, Still(240, 200, level: 1));
            if (cursed) Use(s, 1, 4, 40); else Run(s, 1, 4);
            s.PoisonMonster(0, 60, 3, 4);
            for (double t = 4; t < 12; t += 1 / 30.0) { Run(s, t, t + 0.001); if (s.MonsterSpellDot(0) == 0) return t - 4; }
            return 99;
        }
        double plain = Poisoned(false), slowed = Poisoned(true);
        Assert.InRange(plain, 2.95, 3.3);
        Assert.InRange(slowed, 3.95, 4.3);                                // 3 s / 0.75
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Temporal_chains_keeps_an_electrocution_on_longer(int level)
    {
        if (!Ready) return;
        double Held(bool cursed)
        {
            var s = Cast("TemporalChainsPlayer", level, Still(240, 200, level: 1));
            if (cursed) Use(s, 1, 4, 40); else Run(s, 1, 4);
            _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "Electrocute", 0, 4.0)!).Count();
            for (double t = 4; t < 14; t += 1 / 30.0) { Run(s, t, t + 0.001); if (!s.MonsterElectrocuted(0, t)) return t - 4; }
            return 99;
        }
        Assert.InRange(Held(false), 4.95, 5.1);
        Assert.InRange(Held(true), 6.6, 6.8);                             // 5 s / 0.75
    }

    // ---- Fireball, Essence Drain, Living Bomb ----

    // "Explosion radius is 1.7 metres", at every level; the explosion deals the projectile's damage.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fireball_bursts_on_impact(int level)
    {
        if (!Ready) return;
        int radius = (int)(17 * Cells);
        var s = Cast("FireballPlayer", level, Still(240, 200, level: 1), Still(240, 200 + radius - 3, level: 1), Still(240, 200 - radius - 12, level: 1));
        Use(s, 1, 2.6, 40);
        var (min, max) = Set("FireballPlayer", level).Damage["fire"];
        Assert.InRange(Lost(s, 1), min, max * 2.3);                      // one hit, critical or not, and an ignite's first moments
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0, Lost(s, 2));
    }

    // "Fire a Projectile that applies a powerful Chaos damage over time debuff to enemies it hits"; "Debuff duration is 4 seconds".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Essence_drain_drains_for_four_seconds(int level)
    {
        if (!Ready) return;
        var s = Cast("EssenceDrainPlayer", level, Still(230, 200, level: 1), Still(250, 200, level: 1));
        double rate = Set("EssenceDrainPlayer", level, 1).Dot["chaos"] / 60.0, began = 0, ended = 0, after = 0;
        Use(s, 1, 1.1, 30);
        for (double t = 1.1; t < 8; t += 1 / 30.0)
        {
            Run(s, t, t + 0.001);
            double now = s.MonsterSpellDot(0);
            if (now > 0 && began == 0) { (began, after) = (t, Lost(s, 0)); Assert.InRange(now, rate - 0.6, rate + 0.6); }
            if (now == 0 && began > 0 && ended == 0) ended = t;
        }
        var (min, max) = Set("EssenceDrainPlayer", level).Damage["chaos"];
        Assert.InRange(after, min, max * 2.1 + rate / 10);
        Assert.InRange(ended - began, 3.9, 4.1);
        Assert.InRange(Lost(s, 0) - after, rate * 3.8 - 2, rate * 4.1 + 2);
        Assert.Equal(0, Lost(s, 1));                                      // it does not pierce
    }

    // BuffDefinitions "Essence Drain" (siphon_damage): on the monster it drains, and on those Contagion takes it to.
    [Fact]
    public void Essence_drains_debuff_is_shown_and_spreads_with_contagion()
    {
        if (!Ready) return;
        int row = Poe2Buffs.Load(PresetWorldPoe2.Table("buffs.json")).Find("siphon_damage")!.Row;
        List<uint> On(IEnumerable<(double At, byte[] Message)> sent) => [.. sent.Select(x => x.Message)
            .Where(m => (m[0] << 8 | m[1]) == InstanceBuffsPoe2.AddBuffId && (m[15] << 8 | m[16]) == row)
            .Select(m => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))).Distinct()];
        var s = With(["EssenceDrainPlayer"], "ContagionPlayer", 1, Still(215, 200, level: 1), Still(219, 204, level: 1), Still(211, 206, level: 1));
        Assert.Equal([s.MonsterId(0)], On(Use(s, 1, 2.2, 15, slot: 1, target: 0)));
        Assert.Empty(On(Use(s, 2.2, 3.4, 15, target: 0)));
        Kill(s, 0, 3.4);
        Assert.Equal([s.MonsterId(1), s.MonsterId(2)], On(Run(s, 3.4, 3.6)).Order());
    }

    // 466 chaos a minute at level 1 is 7.77 a second; 80 % spell, 40 % chaos and 50 % hit damage make 1 + 0.8 + 0.4 = 2.2 of it: 17.1.
    [Fact]
    public void Essence_drain_drains_with_the_players_increases()
    {
        if (!Ready) return;
        Assert.Equal(466, Set("EssenceDrainPlayer", 1, 1).Dot["chaos"]);
        var s = Cast("EssenceDrainPlayer", 1, Still(230, 200, level: 60));
        foreach (var (stat, value) in new[] { ("spell_damage_+%", 80), ("chaos_damage_+%", 40), ("hit_damage_+%", 50) }) s.BonusPlayerStats[stat] = value;
        Use(s, 1, 1.1, 30);
        double drain = 0;
        for (double t = 1.1; t < 4 && drain == 0; t += 1 / 30.0)
        {
            Run(s, t, t + 0.001);
            drain = s.MonsterSpellDot(0);
        }
        Assert.InRange(drain, 17.0, 17.2);
    }

    // The data of the events of detached actions (0x30e), or with `starts` of the actions themselves (0x1fb), after the 24 bytes before it.
    static List<byte[]> Events(IEnumerable<(double At, byte[] Message)> sent, bool starts = false) => [.. sent.Select(m => m.Message)
        .Where(m => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m) == (starts ? InstanceSkillsPoe2.DetachedActionId : InstanceSkillsPoe2.DetachedActionEventId))
        .Select(m => m[24..])];

    // "Dealing enough damage to the enemy, or killing it outright, causes the seed to explode, dealing damage in an area and
    // leaving behind a Fire Infusion Remnant"; "damage equal to 200% of its Ailment Threshold"; "Seed duration is 15 seconds".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Living_bomb_waits_for_twice_the_ailment_threshold(int level)
    {
        if (!Ready) return;
        var (min, max) = Set("LivingBombPlayer", level).Damage["fire"];
        InstanceSessionPoe2 Planted()
        {
            var s = Cast("LivingBombPlayer", level, Still(240, 200, level: 1), Still(240, 200 + (int)(25 * Cells) - 1, level: 1), Still(240, 200 - (int)(25 * Cells) - 12, level: 1));
            Use(s, 1, 3, 40, target: 0);
            Assert.Equal(0, Lost(s, 1));
            return s;
        }
        var s = Planted();
        int enough = (int)Math.Ceiling(2 * s.MonsterAilmentThreshold(0));
        _ = s.DamageMonsterQuietly(0, enough - 1, 3).Count();
        Run(s, 3, 3.5);
        Assert.Equal(0, Lost(s, 1));
        _ = s.DamageMonsterQuietly(0, 1, 3.5).Count();
        var burst = Events(Run(s, 3.5, 3.6));
        Assert.InRange(Lost(s, 1), min, max * 2.3);
        Assert.Equal(0, Lost(s, 2));
        Assert.Empty(Assert.Single(burst));                               // the client's bomb bursts by an event without data

        s = Planted();
        Kill(s, 0, 3);
        Run(s, 3, 3.1);
        Assert.InRange(Lost(s, 1), min, max * 2.3);

        s = Planted();                                                    // 15 s after the cast it is gone, by the client's own clock
        Assert.Empty(Events(Run(s, 3, 17)));
        Kill(s, 0, 17);
        Run(s, 17, 17.1);
        Assert.Equal(0, Lost(s, 1));
    }

    // ---- Bone Cage and Pin ----

    // "Raise a ring of bone spikes around you. The spikes are destroyed when enemies touch them, damaging and Pinning those
    // enemies": radius 1.8 m, each spike 1 m; the client strikes each enemy once a ring, and none that no spike reaches.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Bone_cage_strikes_who_touches_its_ring_once(int level)
    {
        if (!Ready) return;
        Assert.Equal(22, InstanceSessionPoe2.SpikeCount(18 * Cells));     // 2 pi x 18 cells, one every 5
        double max = Set("BoneCagePlayer", level).Damage["physical"].Max;
        var s = Cast("BoneCagePlayer", level, Still(217, 200, level: 60), Still(200, 183, level: 60), Still(203, 200, level: 60), Still(240, 200, level: 60));
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        Use(s, 1, 5, 30);
        Assert.InRange(Lost(s, 0), 1, max * 1.6);
        Assert.InRange(Lost(s, 1), 1, max * 1.6);
        Assert.Equal((0, 0), (Lost(s, 2), Lost(s, 3)));
    }

    // "Cage duration is 1.6 seconds": an enemy that comes to it in that time is struck, later none.
    [Theory]
    [InlineData(1, 1.4, true)]
    [InlineData(20, 1.4, true)]
    [InlineData(1, 2.1, false)]
    [InlineData(20, 2.1, false)]
    public void Bone_cage_stands_for_its_duration(int level, double after, bool struck)
    {
        if (!Ready) return;
        var s = Cast("BoneCagePlayer", level, Still(217, 200, level: 60), Still(260, 200, level: 60));
        double placed = 0, t = 1.1;
        Use(s, 1, 1.1, 30);
        for (; placed == 0 || t < placed + after; t += 1 / 30.0) { Run(s, t, t + 0.001); if (placed == 0 && Lost(s, 0) > 0) placed = t; }
        s.PlaceMonster(1, (200, 217), t);
        Run(s, t, t + 1);
        Assert.Equal(struck, Lost(s, 1) > 0);
    }

    // "Pins as though dealing 50% more damage", at GameConstants' PinDamageScale 4.2 against the threshold; pinned for 3 seconds it
    // cannot be moved nor evade.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 20)]
    public void A_bone_cage_pins(int level, int monster)
    {
        if (!Ready) return;
        var s = Cast("BoneCagePlayer", level, Still(217, 200, level: 60), Still(217, 200, level: monster));
        double pinned = 0, free = 0;
        int evasion = s.MonsterEvasion(1, 1);
        Use(s, 1, 1.1, 30);
        for (double t = 1.1; t < 8; t += 1 / 60.0)
        {
            Run(s, t, t + 0.001);
            if (s.MonsterPinned(1, t) && pinned == 0)
            {
                pinned = t;
                Assert.Equal(0, s.MonsterEvasion(1, t));
                Assert.True(s.MonsterStunned(1, t));
            }
            if (pinned > 0 && free == 0 && !s.MonsterPinned(1, t)) free = t;
        }
        Assert.True(pinned > 0);
        Assert.InRange(free - pinned, 2.95, 3.05);
        Assert.Equal(evasion, s.MonsterEvasion(1, 8));
        // The strong one's bar: its physical damage x 1.5 x 4.2 of its threshold (before it falls off).
        var strong = Cast("BoneCagePlayer", level, Still(217, 200, level: 60));
        Use(strong, 1, 2.6, 30);
        double expected = Lost(strong, 0) * 1.5 * Poe2AilmentConstants.PinDamageScale / HitTypes.Value.PoiseThreshold(60);
        if (expected < 1) Assert.InRange(strong.MonsterPinShare(0), expected * 0.99, expected * 1.35);   // the armour comes off the life, not off the bar
    }

    // "increased Pin buildup" is a factor of its own beside the cage's "as though dealing 50% more damage", each once.
    [Fact]
    public void The_players_pin_buildup_multiplies_the_bone_cages_own()
    {
        if (!Ready) return;
        (double Share, double Lost) Built(int increase)
        {
            var s = Cast("BoneCagePlayer", 1, Still(217, 200, level: 60));
            if (increase != 0) s.BonusPlayerStats["hit_damage_pin_multiplier_+%"] = increase;
            double most = 0;
            Use(s, 1, 1.1, 30);
            for (double t = 1.1; t < 2.6; t += 1 / 60.0) { Run(s, t, t + 0.001); most = Math.Max(most, s.MonsterPinShare(0)); }
            return (most, Lost(s, 0));
        }
        var (plain, more) = (Built(0), Built(50));
        double own = plain.Lost * 1.5 * Poe2AilmentConstants.PinDamageScale / HitTypes.Value.PoiseThreshold(60);
        Assert.Equal(plain.Lost, more.Lost);
        Assert.InRange(plain.Share, own * 0.99, own * 1.35);              // the armour comes off the life, not off the bar
        Assert.Equal(1.5, more.Share / plain.Share, 6);
    }

    // ---- Frost Darts ----

    // "Projectiles that Hit a Chilled or Frozen target create chunks of ice that deal additional damage on impacting the ground":
    // "Each dart creates 2 ice chunks", 5 to 17 away, 0.8 m round; a Cold Infusion: "Explosion radius is 1.8 metres".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frost_darts_break_on_the_chilled_and_explode_infused(int level)
    {
        if (!Ready) return;
        (double Struck, double Beside, int Round) Darts(bool chilled, bool infused)
        {
            var round = Enumerable.Range(0, 12).Select(k => Still(240 + (int)Math.Round(20 * Math.Cos((k + 0.5) * Math.Tau / 12)), 200 + (int)Math.Round(20 * Math.Sin((k + 0.5) * Math.Tau / 12)), level: 60));
            var s = With(["FrostBombPlayer"], "FrostDartsPlayer", level, [Still(240, 200, level: 1), Still(240, 214, level: 60), .. round]);
            if (chilled) Use(s, 1, 6.2, 40, slot: 1); else Run(s, 1, 6.2);
            double at = 6.2;
            // The bomb's own infusion goes with darts of its own first.
            if (chilled && !infused) { Use(s, 6.2, 8, 40); at = 8; }
            if (chilled) Assert.True(s.MonsterChillSlow(0, at) > 0);
            var before = Enumerable.Range(0, 14).Select(i => Lost(s, i)).ToArray();
            if (infused) _ = s.GainInfusion(InfusionPoe2.Cold, 1, 6.2).Count();
            Assert.Equal(infused ? 1 : 0, s.Infusions(InfusionPoe2.Cold));
            Use(s, at, at + 1.8, 40);
            return (Lost(s, 0) - before[0], Lost(s, 1) - before[1], Enumerable.Range(2, 12).Count(i => Lost(s, i) > before[i]));
        }
        var plain = Darts(false, false);
        var (min, max) = Set("FrostDartsPlayer", level).Damage["cold"];
        Assert.InRange(plain.Struck, min, 3 * max * 2.1);
        Assert.Equal((0, 0), (plain.Beside, plain.Round));
        var cold = Darts(true, false);
        Assert.True(cold.Round + (cold.Beside > 0 ? 1 : 0) > 0);
        var infused = Darts(false, true);
        Assert.True(infused.Beside > 0);
        Assert.True(infused.Struck > plain.Struck);
    }

    // ---- Unearth and the summoned skeletons ----

    // "Raise spikes of bone from the earth in front of you, damaging enemies": "Cone length is 6 metres", bone_cone_angle 40 in
    // all. "The bones of Corpses ... are reassembled into short-lived Bone Construct Undead Minions": "Bone Construct duration is
    // 15 seconds", at most 8 at gem level 1 and 20 at level 20, of the gem's minion level.
    [Theory]
    [InlineData(1, 8, 2)]
    [InlineData(20, 20, 40)]
    public void Unearth_strikes_a_cone_and_raises_the_dead(int level, int limit, int minions)
    {
        if (!Ready) return;
        double length = 60 * Cells;
        int near = (int)length - 6, past = (int)length + 12;
        var s = Cast("UnearthPlayer", level, [Still(200 + near, 200, level: 60), Still(200 + past, 200, level: 60),
            Still(230, 200 + 8, level: 60), Still(230, 200 + 25, level: 60), .. Enumerable.Range(0, 25).Select(k => Still(215 + k, 196 + k % 8, level: 1))]);
        for (int i = 4; i < 29; i++) Kill(s, i, 0.5);
        double t = 1.1;
        Use(s, 1, t, 40);
        for (; t < 3 && Lost(s, 0) == 0; t += 1 / 30.0) Run(s, t, t + 0.001);   // before the constructs join in
        double max = Set("UnearthPlayer", level).Damage["physical"].Max;
        Assert.InRange(Lost(s, 0), 1, max * 2.5);
        Assert.InRange(Lost(s, 2), 1, max * 2.5);
        Assert.Equal((0, 0), (Lost(s, 1), Lost(s, 3)));
        Run(s, t, 3);
        Assert.Equal(limit, s.MinionIds.Count);
        Assert.All(s.MinionIds, id => Assert.Equal(minions, s.MinionLevel(id)));
        Run(s, 3, 15.8);
        Assert.Equal(limit, s.MinionIds.Count);
        Run(s, 15.8, 17.5);
        Assert.Empty(s.MinionIds);
    }

    // The skeletons a gem summons: of its minion level, and they fight by themselves from afar.
    [Theory]
    [InlineData("SummonSkeletalSnipersPlayer", 1, 2)]
    [InlineData("SummonSkeletalSnipersPlayer", 20, 40)]
    [InlineData("SummonSkeletalArsonistsPlayer", 1, 2)]
    [InlineData("SummonSkeletalArsonistsPlayer", 20, 40)]
    public void Skeletons_come_at_the_gems_level_and_shoot(string effect, int level, int minions)
    {
        if (!Ready) return;
        var s = Cast(effect, level, Still(225, 200, level: 1));
        Use(s, 1, 12, 20);
        Assert.NotEmpty(s.MinionIds);
        Assert.All(s.MinionIds, id => Assert.Equal(minions, s.MinionLevel(id)));
        Assert.True(Lost(s, 0) > 0);
    }

    // ---- Snap ----

    // Each ailment gives the blast its element and its own damage: cold from a frozen, lightning from a shocked, fire from an
    // ignited enemy; it is consumed, and the blast reaches 1.6 metres.
    [Theory]
    [InlineData(1, "frozen", "cold", 0)]
    [InlineData(20, "frozen", "cold", 0)]
    [InlineData(1, "shocked", "lightning", 1)]
    [InlineData(20, "shocked", "lightning", 1)]
    public void Snap_blasts_with_the_ailments_element(int level, string ailment, string element, int set)
    {
        if (!Ready) return;
        int radius = (int)(16 * Cells);
        var s = Cast("SnapPlayer", level, Still(230, 200, level: 1), Still(230, 200 + radius - 1, level: 1), Still(230, 200 - radius - 12, level: 1));
        InfusionsPoe2Tests.Afflict(s, 0, ailment == "frozen" ? "FrozenUntil" : "ShockUntil", 9);
        Use(s, 1, 2.2, 30, target: 0);
        var (min, max) = Set("SnapPlayer", level, set).Damage[element];
        Assert.InRange(Lost(s, 1), min, max * 2.3);
        Assert.Equal(0, Lost(s, 2));
        Assert.False(s.IsMonsterFrozen(0, 2.2));
        Assert.Equal(1, s.MonsterShockFactor(0, 2.2));
        Assert.Equal(1, s.Infusions(element == "cold" ? InfusionPoe2.Cold : InfusionPoe2.Lightning) + s.Remnants.Count);
    }

    // ---- Frostflame Nova ----

    // "While the wave doesn't deal damage, the ice latches onto Ignited enemies, refreshing the duration of their active Ignite and rapidly
    // Freezing them but preventing them from being Ignited further until the Ignite expires"; "Hits enemies every 0.5 seconds until affected
    // Ignite expires"; the stronger the ignite, the more it freezes.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frostflame_nova_refreshes_an_ignite_and_freezes_by_its_strength(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 After(double share, double until)
        {
            var s = Cast("FrostflameNovaPlayer", level, Still(215, 200), Still(215, 210));
            if (share > 0) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SpellAddDot", 0, "ignite", s.MonsterAilmentThreshold(0) * share, 5.1, 0.1, "ignited")!).Count();
            Run(s, 0.1, 0.99);
            typeof(InstanceSessionPoe2).GetField("_playerWard", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, 500);
            Use(s, 1, until, 10);
            return s;
        }
        var (min, max) = Set("FrostflameNovaPlayer", level, 1).Damage["cold"];
        // No ignite, no ice; and never one for the enemy beside.
        Assert.Equal((0, 0), (Lost(After(0, 4), 0), Lost(After(0.001, 4), 1)));
        // The ignite of 5 s began at 0.1 s. The wave comes after 1 s and refreshes it: its hits go on past 5.1 s, and end with it.
        double Hits(double until) => Lost(After(0.0000001, until), 0);
        Assert.True(Hits(9) > Hits(5.2));
        Assert.InRange(Hits(9), 9 * min, 11 * max * 2.3);
        Assert.Equal(Hits(9), Hits(12));
        // 1 % of the threshold a second: 10 % more freeze build-up. So the ignite with which a hit of that damage fills the bar, the
        // poise of the monster's level: one too weak for three of the highest critical hits, and one with which the lowest hit does.
        double Fills(double hit) => (HitTypes.Value.PoiseThreshold(60) / (hit * Poe2AilmentConstants.FreezeDamageScale) - 1) / 10;
        Assert.False(After(0.0000001, 3).IsMonsterFrozen(0, 3));
        Assert.False(After(Fills(3 * max * 2.3), 2.6).IsMonsterFrozen(0, 2.6));
        Assert.True(After(Fills(min) * 1.01, 2.6).IsMonsterFrozen(0, 2.6));
    }

    // ---- Raise Zombie ----

    // "Zombies created from Power Charges are Empowered and also create two additional non-empowered Zombies": the empowered one
    // hits, takes and walks by the gem's values, the plain ones and one from a corpse do not.
    [Theory]
    [InlineData(1, 2.0)]
    [InlineData(20, 3.53)]
    public void Raise_zombie_from_a_power_charge_gives_an_empowered_and_two_plain_ones(int level, double more)
    {
        if (!Ready) return;
        var s = Cast("RaiseZombiePlayer", level, Still(230, 200, level: 1));
        s.GainCharges(ChargeTypePoe2.Power, 2, 0.5);
        Use(s, 1, 2.5, 15);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Power, 2.5));
        var zombies = s.MinionsOf(Slot());
        Assert.Equal(3, zombies.Count);
        double Hit(uint id)
        {
            double before = s.MonsterLife(0);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "MinionDamagesMonster", WornStats.Call(s, "FindMinion", id), 0, 1000, 2.5)!).Count();
            return before - s.MonsterLife(0);
        }
        Assert.Equal(Hit(zombies[1]) * more, Hit(zombies[0]), 1.0);
        Assert.Equal(Hit(zombies[1]), Hit(zombies[2]), 1.0);
        Assert.Equal((more, 0.7, 1.25), s.MinionFactors(zombies[0]));
        Assert.All(zombies.Skip(1), z => Assert.Equal((1, 1, 1), s.MinionFactors(z)));
    }

    // A corpse in reach is used first and the charge kept; with neither the cast plays and raises nothing.
    [Fact]
    public void Raise_zombie_takes_a_corpse_before_a_charge_and_nothing_without_both()
    {
        if (!Ready) return;
        var s = Cast("RaiseZombiePlayer", 1, Still(215, 200, level: 1));
        Kill(s, 0, 0.4);
        s.GainCharges(ChargeTypePoe2.Power, 1, 0.5);
        Use(s, 1, 2.5, 15);
        Assert.Equal((1, 1), (s.Charges(ChargeTypePoe2.Power, 2.5), s.MinionsOf(Slot()).Count));
        Assert.Equal((1, 1, 1), s.MinionFactors(s.MinionsOf(Slot())[0]));
        s = Cast("RaiseZombiePlayer", 1, Still(290, 200, level: 1));
        Use(s, 1, 2.5, 15);
        Assert.Empty(s.MinionsOf(Slot()));
    }

    // The client begins none of these without what it needs, so a cast here would only hold the player and take her mana.
    [Theory]
    [InlineData("RaiseZombiePlayer")]
    [InlineData("ProfaneRitualPlayer")]
    [InlineData("PainOfferingPlayer")]
    [InlineData("BoneOfferingPlayer")]
    [InlineData("SoulOfferingPlayer")]
    [InlineData("BindSpectrePlayer")]
    public void A_use_without_its_corpse_or_skeleton_is_refused(string effect)
    {
        if (!Ready) return;
        var s = Cast(effect, 1, Still(290, 200, level: 1));
        double mana = s.PlayerMana;
        Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), 1));
        Assert.Equal(mana, s.PlayerMana);
    }

    // ---- Lightning Conduit ----

    // 10 % more damage for each 5 % the target's shock adds, on top of the shock itself. The shock of 4 % is no whole step and
    // brings the same extra bolts, so the same rolls are compared.
    [Theory]
    [InlineData(1, 0.1, 1.2)]
    [InlineData(1, 0.2, 1.4)]
    [InlineData(20, 0.1, 1.2)]
    [InlineData(20, 0.2, 1.4)]
    public void Lightning_conduit_hits_shocked_enemies_harder(int level, double shock, double more)
    {
        if (!Ready) return;
        double Loss(double by)
        {
            var s = Cast("LightningConduitPlayer", level, Still(230, 200, level: 1));
            Shock(s, 0, by);
            Use(s, 1, 4.5, 30);
            Assert.Equal(1 + by, s.MonsterShockFactor(0, 4.5), 6);        // it stays
            return Lost(s, 0);
        }
        double none = Loss(0.04), with = Loss(shock), expected = more * (1 + shock) / 1.04;
        Assert.InRange(with / none, expected * (1 - 3 / none), expected * (1 + 3 / none));
    }

    // "Additional bolts if a Shocked enemy is in the target area", "distributed among the targets hit": 1 at level 1, 2 at 20.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 2)]
    public void Lightning_conduit_adds_bolts_with_a_shocked_enemy_in_its_area(int level, int extra)
    {
        if (!Ready) return;
        int[] Strikes(int shocked)
        {
            var s = Cast("LightningConduitPlayer", level, Still(230, 200, level: 1), Still(245, 200, level: 1), Still(150, 200, level: 1));
            if (shocked >= 0) Shock(s, shocked, 0.2);
            var sent = Use(s, 1, 4.5, 30);
            // Each bolt past the one an enemy that the client's cast draws itself is an action of its own at that enemy.
            Assert.Equal(shocked == 1 ? Enumerable.Range(0, extra).Select(i => InstanceSkillsPoe2.TargetData(s.MonsterId(i))) : [], Events(sent, starts: true));
            return [.. Enumerable.Range(0, 3).Select(i => sent.Count(m => m.Message.AsSpan().StartsWith(InstanceCombatPoe2.LifeUpdate(s.MonsterId(i), 1).AsSpan(0, 6))))];
        }
        Assert.Equal([1, 1, 0], Strikes(-1));
        Assert.Equal([1, 1, 0], Strikes(2));                              // behind the player: not in the area
        Assert.Equal(extra == 1 ? [2, 1, 0] : [2, 2, 0], Strikes(1));
    }

    // ---- Eye of Winter ----

    // "Fires 20 Shard Projectiles per second", each 75 degrees on from the one before; the Eye itself hits nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eye_of_winter_throws_shards_all_round_and_its_first_hit_is_five_times_as_hard(int level)
    {
        if (!Ready) return;
        Assert.Equal(-75, InstanceSessionPoe2.EyeShardTurn(1, 20) * 180 / Math.PI, 6);
        var s = Cast("EyeOfWinterPlayer", level, Still(245, 212, life: 100_000_000, level: 1), Still(245, 188, life: 100_000_000, level: 1), Still(180, 200, life: 100_000_000, level: 1));
        var seen = new List<(double At, double Lost)>[3];
        for (int i = 0; i < 3; i++) seen[i] = [];
        Use(s, 1, 1.1, 40);
        double[] before = [0, 0, 0];
        for (double t = 1.1; t < 9; t += 1 / 60.0)
        {
            Run(s, t, t + 0.001);
            for (int i = 0; i < 3; i++)
                if (Lost(s, i, 100_000_000) is var lost && lost > before[i]) { seen[i].Add((t, lost - before[i])); before[i] = lost; }
        }
        var (min, max) = Set("EyeOfWinterPlayer", level).Damage["cold"];
        foreach (var hits in seen)                                         // ahead on both sides and behind the player
        {
            Assert.True(hits.Count > 1, $"{hits.Count} hit");
            Assert.InRange(hits[0].Lost, 5 * min * 0.9 - 1, 5 * max * 2.3 + 1);
            Assert.All(hits.Skip(1), h => Assert.InRange(h.Lost, min * 0.9 - 1, 2 * (max * 2.3 + 1)));
        }
    }

    // "Gains 50% of damage as damage of the corresponding Type when passing over an Elemental Ground Effect or Orb", each type once.
    // Chilled ground gives the sum (cold leaves no ignite or shock behind that adds to it), all of them the first hit.
    // At level 1 the hit is 1, and its half is rounded to a whole point.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eye_of_winter_gains_half_its_damage_from_each_kind_of_ground(int level)
    {
        if (!Ready) return;
        (double Total, double First) Damage(params string[] grounds)
        {
            var s = Cast("EyeOfWinterPlayer", level, Still(300, 200, life: 100_000_000, level: 1));
            s.GroundEffectsEnabled = true;
            foreach (string g in grounds) s.LayGround(new(g, 0, (225, 200), 8, 20, false, Key: g + Guid.NewGuid()), 0.5);
            Use(s, 1, 1.1, 40);
            double first = 0;
            for (double t = 1.1; t < 9; t += 1 / 60.0)
            {
                Run(s, t, t + 0.001);
                if (first == 0) first = Lost(s, 0, 100_000_000);
            }
            return (Lost(s, 0, 100_000_000), first);
        }
        var none = Damage();
        var cold = Damage("ChilledGround");
        Assert.True(none.First > 0);
        Assert.InRange(cold.Total / none.Total, level == 1 ? 1.2 : 1.45, level == 1 ? 2.1 : 1.55);
        Assert.Equal(cold, Damage("ChilledGround", "ChilledGround"));
        foreach (string ground in new[] { "IgnitedGround", "ShockedGround" })
        {
            Assert.InRange(Damage(ground).First / none.First, level == 1 ? 1.5 : 1.3, level == 1 ? 2 : 1.75);
            Assert.InRange(Damage(ground, "ChilledGround").First / none.First, level == 1 ? 2 : 1.7, level == 1 ? 3 : 2.4);
        }
    }

    // An Orb of Storms on its way: lightning. The orb itself reaches no monster.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Eye_of_winter_gains_lightning_from_an_orb_it_passes(int level)
    {
        if (!Ready) return;
        double Total(bool orb)
        {
            var s = With(["OrbOfStormsPlayer"], "EyeOfWinterPlayer", level, Still(300, 200, life: 100_000_000, level: 1));
            if (orb) Use(s, 1, 3, 25, slot: 1);
            else Run(s, 1, 3);
            Assert.Equal(orb ? 1 : 0, s.SpellOrbs.Count(o => Math.Abs(o.Y - 200) <= 2 && o.X is > 212 and < 240));
            Assert.Equal(0, Lost(s, 0, 100_000_000));
            Use(s, 3, 11, 40);
            return Lost(s, 0, 100_000_000);
        }
        double none = Total(false), with = Total(true);
        Assert.InRange(with / none, level == 1 ? 1.2 : 1.4, level == 1 ? 2.1 : 1.6);
    }

    static void Shock(InstanceSessionPoe2 s, int i, double by)
    {
        InfusionsPoe2Tests.Afflict(s, i, "ShockUntil", 9);
        object a = WornStats.Call(s, "SpellAilmentOf", i)!;
        a.GetType().GetField("Shock")!.SetValue(a, by);
    }

    // "Can also be cast on a Frostbolt to create a larger cold blast": 3.2 metres instead of 1.6, for the cold set's damage; the bolt
    // is used up. Aimed further from the bolt than 24 cells it finds nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Snap_blasts_wider_from_a_frostbolt(int level)
    {
        if (!Ready) return;
        int wide = (int)(32 * Cells), narrow = (int)(16 * Cells);
        (double Near, double Far, int Bolts, double Behind) Run(bool snap, int off)
        {
            // The bolt's own way is free: the enemies stand beside it, and one at its end.
            var probe = With(["FrostboltPlayer"], "SnapPlayer", level, Still(420, 420, level: 1));
            Use(probe, 1, 1.7, 100, slot: 1);
            var at = probe.Frostbolts(2.45).Single();
            var end = at;
            for (double t = 2.45; t < 6; t += 1 / 30.0) { SkillsWestWorldPoe2.Run(probe, t, t + 0.001); if (probe.Frostbolts(t) is [var now]) end = now; }
            Assert.True(end.X > at.X + wide + 6, $"the bolt ends at {end}, {at} at the blast");
            var s = With(["FrostboltPlayer"], "SnapPlayer", level, Still(at.X, 200 + narrow + 6, level: 1), Still(at.X, 200 - wide - 12, level: 1), Still(end.X - 3, 200, level: 1));
            Use(s, 1, 1.7, 100, slot: 1);
            if (snap) Use(s, 1.7, 2.8, at.X - 200, off);
            else SkillsWestWorldPoe2.Run(s, 1.7, 2.8);
            int bolts = s.Frostbolts(2.8).Count;
            SkillsWestWorldPoe2.Run(s, 2.8, 6);
            return (Lost(s, 0), Lost(s, 1), bolts, Lost(s, 2));
        }
        var (min, max) = Set("SnapPlayer", level).Damage["cold"];
        var blast = Run(true, 0);
        Assert.InRange(blast.Near, min, max * 2.3);
        Assert.Equal((0, 0, 0), (blast.Far, blast.Bolts, blast.Behind));
        var plain = Run(false, 0);
        Assert.Equal((0, 1), (plain.Near, plain.Bolts));
        Assert.True(plain.Behind > 0);                                    // where the bolt would have gone
        Assert.Equal((0, 1), (Run(true, 60).Near, Run(true, 60).Bolts));
    }

    // "Can also be used on Ball Lightning Projectiles": the ball is gone, the explosion comes there, the player too, with an infusion and
    // no shocked ground.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lightning_warp_goes_to_a_ball_lightning(int level)
    {
        if (!Ready) return;
        var probe = With(["BallLightningPlayer"], "LightningWarpPlayer", level, Still(420, 420, level: 1));
        Use(probe, 1, 2.2, 100, slot: 1);
        var at = probe.BallLightnings(2.7).Single();
        int radius = (int)(30 * Cells);       // active_skill_base_area_of_effect_radius
        // Out of the ball's own reach on its way, and in the explosion's.
        var s = With(["BallLightningPlayer"], "LightningWarpPlayer", level, Still(at.X, 200 + radius - 2, level: 1), Still(at.X, 200 - radius - 12, level: 1));
        s.GroundEffectsEnabled = true;
        Use(s, 1, 2.2, 100, slot: 1);
        double before = Lost(s, 0);
        var ends = Events(Use(s, 2.2, 3.2, at.X - 200));
        Assert.Empty(s.BallLightnings(3.2));
        byte[] end = Assert.Single(ends);                                 // the client's ball ends there
        Assert.Equal(9, end.Length);
        Assert.InRange((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(1)), at.X - 12, at.X + 12);
        Assert.True(Lost(s, 0) > before);
        Assert.Equal(0, Lost(s, 1));
        Assert.InRange(s.PlayerCellAt(3.2).X, at.X - 12, at.X + 12);
        Assert.Equal(1, s.Infusions(InfusionPoe2.Lightning) + s.Remnants.Count);
        Assert.DoesNotContain(s.GroundEffectsNow, g => g.Type == "ShockedGround");
        double after = Lost(s, 0);
        Run(s, 3.2, 6);
        Assert.Equal(after, Lost(s, 0));                                  // no ball any more to strike it
    }
}
