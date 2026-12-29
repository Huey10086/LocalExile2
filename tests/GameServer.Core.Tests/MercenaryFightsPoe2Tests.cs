using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Numbers of the Mercenary's gems that only a fight shows to be used: MercenaryTextPoe2Tests compares some of them with the table
/// alone. The expected values are the texts', at the first and the last level.</summary>
[Collection(SharedState.Name)]
public class MercenaryFightsPoe2Tests
{
    static InstanceSessionPoe2 World(string gem, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = InFight(gem, level, seed, monsters);
        if (gem.Contains("Ammo")) Use(s, 1, 2);
        return s;
    }

    static int[] Struck(IEnumerable<Loss> hits) => [.. hits.Select(h => h.Monster).Distinct().Order()];

    // In a row, so far apart that the cone behind a final target (27 units, 25 cells) reaches no other, also when a faster fragment has pushed
    // that target a few cells on before a slower one comes.
    [Theory]
    [InlineData("HighVelocityRoundsAmmoPlayer", 1, 6, 8)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 20, 6, 8)]
    [InlineData("PermafrostBoltsAmmoPlayer", 1, 2, 36)]
    [InlineData("PermafrostBoltsAmmoPlayer", 20, 4, 36)]
    public void A_bolt_pierces_as_many_enemies_as_the_text_says(string gem, int level, int pierced, int apart)
    {
        if (!Ready || !HasBolts) return;
        Poe2Monster[] row = [.. Enumerable.Range(0, pierced + 3).Select(i => Still(206 + apart * i, 200) with { Variety = ItemWorldPoe2.ZombieBody })];
        // A burst's fragments spread, so the most that one of twelve shots struck.
        int most = Enumerable.Range(1, 12).Max(k => Struck(Use(World(gem, level, k, row), 2, 4, x: 60, monsters: row.Length)).Length);
        Assert.Equal(pierced + 1, most);
    }

    [Theory]
    [InlineData("PermafrostBoltsAmmoPlayer", 1, 0.17)]
    [InlineData("PermafrostBoltsAmmoPlayer", 20, 0.49)]
    [InlineData("IncendiaryShotAmmoPlayer", 1, 0.11)]
    [InlineData("IncendiaryShotAmmoPlayer", 20, 0.40)]
    public void Ten_fragments_strike_one_enemy_each_for_the_texts_share(string gem, int level, double share)
    {
        if (!Ready || !HasBolts) return;
        var w = PresetWorldPoe2.Items[Best(18)].Weapon!;
        double middle = (w.MinimumDamage + w.MaximumDamage) / 2.0;
        // Ten that strike it, each for the share: neither more fragments nor one hit for all of them.
        double all = Mean(k => Use(World(gem, level, k, Still(201, 200)), 2, 3, x: 10, monsters: 1).Sum(l => l.Life));
        Assert.InRange(all / middle, 10 * share * 0.92, 10 * share * 1.08);
    }

    // The cone starts at the final enemy; its length is the text's radius in cells.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Incendiary_Shots_cone_is_two_metres_long(int level)
    {
        if (!Ready || !HasBolts) return;
        // It opens by 220 degrees, so it reaches to the side, where no fragment flies.
        var hits = Enumerable.Range(1, 12).SelectMany(k => Use(World("IncendiaryShotAmmoPlayer", level, k, Still(206, 200), Still(206, 216), Still(206, 176)), 2, 3, x: 6, monsters: 3));
        Assert.Equal([0, 1], Struck(hits));
    }

    // Every grenade leaves at the same share of the same attack time: what differs is the fuse.
    [Theory]
    [InlineData("FlashGrenadePlayer", 0.85)]
    [InlineData("OilGrenadePlayer", 1.6)]
    [InlineData("ToxicGrenadePlayer", 2.0)]
    [InlineData("ShockGrenadePlayer", 2.5)]
    [InlineData("ClusterGrenadePlayer", 2.0)]
    public void A_fuse_is_so_much_shorter_than_Explosive_Grenades_three_seconds(string gem, double fuse)
    {
        if (!Ready || !HasBolts) return;
        foreach (int level in new[] { 1, 20 })
        {
            double Burst(string of) => Use(World(of, level, 1, Still(224, 204)), 2, 7, x: 20, monsters: 1)[0].At;
            Assert.InRange(Burst("ExplosiveGrenadePlayer") - Burst(gem), 3 - fuse - 0.03, 3 - fuse + 0.03);
        }
    }

    // Every fire hit would ignite at this threshold; Rapid Shot's does.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Explosive_Shot_never_ignites(int level)
    {
        if (!Ready || !HasBolts) return;
        double Burns(string gem)
        {
            var s = World(gem, level, 1, Still(220, 200));
            AilmentThreshold(s, 10);
            double most = 0;
            var hits = Use(s, 2, 3, x: 20, monsters: 1, each: t => most = Math.Max(most, s.MonsterFlammability(0, t)));
            Assert.NotEmpty(hits);
            return most;
        }
        Assert.Equal(0, Burns("ExplosiveShotAmmoPlayer"));
        Assert.True(Burns("RapidShotAmmoPlayer") > 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void High_Velocity_Rounds_break_no_armour_whatever_else_would(int level)
    {
        if (!Ready || !HasBolts) return;
        int Broken(string gem)
        {
            var z = Still(220, 200) with { LevelStats = new(60, Many, 10, 10, Accuracy: 0, Evasion: 0, Armour: 5000) };
            var s = InFight(gem, level, 1, z);
            Rearm(s, ItemWorldPoe2.With(("local_apply_X_armour_break_on_hit", 100)));     // "Breaks 100 Armour on Hit"
            Use(s, 1, 2);
            Assert.NotEmpty(Use(s, 2, 3, x: 20, monsters: 1));
            return 5000 - s.MonsterArmour(0, 3);
        }
        var uniques = Poe2Uniques.Current;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;     // the line is a unique weapon's
        try
        {
            Assert.Equal(0, Broken("HighVelocityRoundsAmmoPlayer"));
            Assert.True(Broken("GlacialBoltAmmoPlayer") > 0);
        }
        finally { Poe2Uniques.Current = uniques; }
    }

    // The first crossbow: a weapon whose requirements its wearer does not meet has none of its own lines.
    static void Rearm(InstanceSessionPoe2 s, SavedMod mod)
    {
        var type = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 18 && t.DropLevel == 1 && t.Weapon is not null && t.Id.Contains("/Four", StringComparison.Ordinal)
            && Item.CanSerialize(t.Components)).OrderBy(t => t.Row).First();
        var sent = new List<byte[]>();
        SceneSetup.Undress(s, 0.15, sent);
        var item = Poe2Items.Create(type, 1) with { Rarity = ItemRarity.Rare, Mods = [new ItemMod(ModSection.Explicit, mod.Hash, mod.Values)] };
        Assert.True(SceneSetup.PutOn(s, item, type, (byte)Poe2Equipment.Weapon1Row, sent));
        SceneSetup.Dressed(s, sent);
    }

    // ---- several throws of one use ----

    [Theory]
    [InlineData("OilGrenadePlayer", 1, 3)]
    [InlineData("ShockGrenadePlayer", 1, 3)]
    [InlineData("ToxicGrenadePlayer", 1, 3)]
    [InlineData("ToxicGrenadePlayer", 20, 6)]
    public void Three_throws_spend_three_uses(string gem, int level, int uses)
    {
        if (!Ready || !HasBolts) return;
        var s = Supported([gem], "SupportMultishotPlayer", level, 1, Still(390, 390));
        Use(s, 2, 3.9, x: 20);
        Assert.Equal(uses - 3, s.SkillUsesLeft(Skill, 3.9));
    }

    // ---- the ballistas and Mortar Cannon ----

    static InstanceSessionPoe2 Totem(string gem, int level, params Poe2Monster[] monsters) =>
        gem == "MetaMortarCannonPlayer" ? Supported([gem], "ExplosiveGrenadePlayer", level, 1, monsters) : InFight(gem, level, 1, monsters);

    static object Part(object of, string name)
    {
        const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        return of.GetType().GetField(name, Any)?.GetValue(of) ?? of.GetType().GetProperty(name, Any)!.GetValue(of)!;
    }

    [Theory]
    [InlineData("ArtilleryBallistaPlayer")]
    [InlineData("SiegeBallistaPlayer")]
    [InlineData("MetaMortarCannonPlayer")]
    public void A_totem_has_the_gems_level_and_resistances_and_the_second_takes_the_firsts_place(string gem)
    {
        if (!Ready || !HasBolts) return;
        foreach (var (level, monster, elemental, chaos) in new[] { (1, 2, 0, 0), (20, 40, 75, 35) })
        {
            var s = Totem(gem, level, Still(390, 390));
            Use(s, 1, 2, x: 15);
            uint first = s.MinionIds.Single();
            object totem = ((System.Collections.IList)WornStats.Get(s, "_minions")!)[0]!;
            Assert.Equal(monster, (int)((Poe2Monster)Part(totem, "Monster")).Level);
            int Resists(Poe2DamageType type) => (int)Call(s, "AllyResistance", totem, type, 2.0)!;
            // Beside what its own kind has (AllyBaseResistance).
            int Own(Poe2DamageType type) => (int)typeof(InstanceSessionPoe2).GetMethod("AllyBaseResistance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(null, [totem, type, MonsterRarity.Normal])!;
            foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
                Assert.Equal((type, Math.Min(75, Own(type) + elemental)), (type, Resists(type)));
            Assert.Equal(Math.Min(75, Own(Poe2DamageType.Chaos) + chaos), Resists(Poe2DamageType.Chaos));
            Use(s, 9, 10, x: -15);
            Assert.NotEqual(first, s.MinionIds.Single());
        }
    }

    // The grenade in its socket is at level 1: half of its 10.
    [Theory]
    [InlineData(1, 9 + 10 / 2)]
    [InlineData(20, 60 + 10 / 2)]
    public void Mortar_Cannon_is_placed_once_in_its_own_second_and_the_grenades_five_for_half_the_grenades_mana(int level, int cost)
    {
        if (!Ready || !HasBolts) return;
        var s = Totem("MetaMortarCannonPlayer", level, Still(390, 390));
        s.Arrange("mana", 2, "off");
        s.Tick(2.5);
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseAt(Skill, 15, 0), 2.5);
        Assert.Equal(cost, before - s.PlayerMana);
        s.Handle(Release, 2.52);
        SkillsMercenaryPoe2Tests.To(s, 2.52, 8.4);
        Assert.Equal(0, s.SkillUsesLeft(Skill, 8.4));
        SkillsMercenaryPoe2Tests.To(s, 8.4, 9.5);
        Assert.Equal(1, s.SkillUsesLeft(Skill, 9.5) ?? 1);
    }

    // ---- Cluster Grenade ----

    [Theory]
    [InlineData(1, 0.70)]
    [InlineData(20, 2.86)]
    public void Cluster_Grenade_bursts_two_and_a_half_metres_wide_into_eighteen_small_ones(int level, double share)
    {
        if (!Ready || !HasBolts) return;
        // 25 units are 23 cells: one enemy inside, one outside; the small ones burst after three seconds more.
        var s = InFight("ClusterGrenadePlayer", level, 1, Still(220, 222), Still(220, 171));
        int most = 0;
        var hits = Use(s, 2, 6, x: 20, monsters: 2, each: _ => most = Math.Max(most, s.SmallGrenades.Count));
        Assert.Equal([0], Struck(hits));
        Assert.Equal(18, most);
        // To every side, and as many with a support that adds projectiles.
        Assert.Equal(4, s.SmallGrenades.Select(g => (g.X > 220, g.Y > 200)).Distinct().Count());
        var more = Supported(["ClusterGrenadePlayer"], "SupportMultishotPlayer", level, 1, Still(390, 390));
        most = 0;
        Use(more, 2, 6, x: 20, each: _ => most = Math.Max(most, more.SmallGrenades.Count));
        Assert.Equal(18, most);
        var w = PresetWorldPoe2.Items[Best(18)].Weapon!;
        double hit = Enumerable.Range(1, 40).Average(k => (double)SmallGrenadeHit(level, k)) / ((w.MinimumDamage + w.MaximumDamage) / 2.0);
        Assert.InRange(hit, share * 0.9, share * 1.1);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Cluster_Grenade_consumes_five_Heat_for_half_its_damage_more(int level)
    {
        if (!Ready || !HasBolts) return;
        double Blast(int seed, bool hot)
        {
            var s = InFight(["RapidShotAmmoPlayer", "ClusterGrenadePlayer"], level, seed, Still(225, 200));
            Use(s, 1, 2);
            var rapid = PresetWorldPoe2.Gems.Triggered("RapidShotPlayer")!;
            if (hot) for (int k = 0; k < 5; k++) Call(s, "HeatUp", rapid, rapid.At(level)!.Combat, 3.9);
            Assert.Equal(hot ? 5 : 0, s.Heat(4));
            var lost = Use(s, 4, 7.5, x: 25, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1));
            Assert.Equal(0, s.Heat(4.5));
            return lost[0].Life;
        }
        Assert.InRange(Mean(k => Blast(k, true)) / Mean(k => Blast(k, false)), 1.5 * 0.92, 1.5 * 1.08);
    }

    // The small ones lie up to thirty metres away: the farthest is reached by no other.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_small_grenade_bursts_one_metre_and_forty_wide(int level)
    {
        if (!Ready || !HasBolts) return;
        bool Struck(double cells)
        {
            var s = InFight("ClusterGrenadePlayer", level, 1, Still(390, 390));
            double burst = 0;
            Use(s, 2, 5, x: 20, each: t => { if (burst == 0 && s.SmallGrenades.Count > 0) burst = t; });
            Assert.True(burst > 0);
            var far = s.SmallGrenades.MaxBy(g => Math.Pow(g.X - 220, 2) + Math.Pow(g.Y - 200, 2));
            double way = Math.Atan2(far.Y - 200, far.X - 220);
            Call(s, "PlaceMonster", 0, ((int)Math.Round(far.X + cells * Math.Cos(way)), (int)Math.Round(far.Y + cells * Math.Sin(way))), 5.0);
            int life = (int)s.MonsterLife(0);
            SkillsMercenaryPoe2Tests.To(s, 5, burst + 3.2);
            Assert.Empty(s.SmallGrenades);
            return (int)s.MonsterLife(0) < life;
        }
        // An area finds a body by the size a target has.
        var body = (Poe2ClientReach.Body)Call(InFight("ClusterGrenadePlayer", level, 1, Still(390, 390)), "MonsterBody", 0)!;
        double edge = InstanceSessionPoe2.AreaCells(14) + InstanceSessionPoe2.AreaSlack + body.TargetingSize;
        Assert.True(Struck(edge - 1));
        Assert.False(Struck(edge + 1));
    }

    // ---- what only the client's record has ----

    static int Recorded(string gem, int level, string stat) =>
        Totem(gem, level, Still(390, 390)).PlayerSkills.First(k => k.Id == Skill).RecordStats!.Where(s => s.Key == Poe2ActionStatReads100.Keys[stat]).Select(s => s.Value).SingleOrDefault(-1);

    [Theory]
    [InlineData("ArtilleryBallistaPlayer", "number_of_totems_allowed", 1)]
    [InlineData("MetaMortarCannonPlayer", "number_of_totems_allowed", 1)]
    [InlineData("ClusterGrenadePlayer", "active_skill_secondary_area_of_effect_radius", 24)]
    public void The_record_has_what_the_clients_action_reads(string gem, string stat, int value)
    {
        if (!Ready || !HasBolts) return;
        Assert.Equal((value, value), (Recorded(gem, 1, stat), Recorded(gem, 20, stat)));
    }

    // ---- Permafrost Bolts' cone, Gas Grenade's gas, Explosive Shot's second explosions, Galvanic Rounds, Plasma Blast ----

    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void Permafrost_Bolts_cone_behind_the_final_enemy_is_two_metres_and_seventy_long(int level, int struck)
    {
        if (!Ready || !HasBolts) return;
        // One fragment alone, the straightest, ends at the last enemy it can strike; behind that one is only the cone: 27 units, 24.9 cells.
        int last = 215 + 6 * (struck - 1), whole = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            var s = World("PermafrostBoltsAmmoPlayer", level, seed, [.. Enumerable.Range(0, struck).Select(i => Still(215 + 6 * i, 200) with { Variety = ItemWorldPoe2.ZombieBody }),
                Still(last + 22, 200), Still(last + 29, 200)]);
            Use(s, 2, 2.02, x: 60);
            var flying = (System.Collections.IList)Field(s, "_skillProjectiles")!;
            object straight = flying.Cast<object>().MinBy(p => Math.Abs((double)Part(p, "Uy")))!;
            for (int i = flying.Count - 1; i >= 0; i--) if (flying[i] != straight) flying.RemoveAt(i);
            SkillsMercenaryPoe2Tests.To(s, 2.03, 3.5);
            bool Lost(int i) => s.MonsterLife(i) < Many;
            if (!Enumerable.Range(0, struck).All(Lost)) continue;            // it passed one by
            whole++;
            Assert.Equal((true, false), (Lost(struck), Lost(struck + 1)));
        }
        Assert.True(whole > 0);
    }

    // Poison takes a fifth of its hit's damage each second. The burst's own poison: of the later ones the strongest stays.
    [Theory]
    [InlineData(1, 1.60)]
    [InlineData(20, 7.79)]
    public void The_gas_poisons_for_the_texts_share(int level, double share)
    {
        if (!Ready || !HasBolts) return;
        var w = PresetWorldPoe2.Items[Best(18)].Weapon!;
        double perSecond = Mean(k =>
        {
            var s = InFight("ToxicGrenadePlayer", level, k, Still(225, 200));
            double first = 0;
            Use(s, 1, 5, x: 25, each: _ => { if (first == 0) first = s.MonsterDots(0).Where(d => d.Key.StartsWith(InstanceSessionPoe2.GasPoison)).Sum(d => (double)d.PerSecond); });
            Assert.True(first > 0);
            return first;
        });
        Assert.InRange(perSecond / 0.2 / ((w.MinimumDamage + w.MaximumDamage) / 2.0), share * 0.92, share * 1.08);
    }

    [Theory]
    [InlineData(1, 24)]
    [InlineData(20, 30)]
    public void Explosive_Shots_second_explosion_reaches_as_far_as_the_text_says(int level, int units)
    {
        if (!Ready || !HasBolts) return;
        // The first explosion reaches the one that burns, and not the one behind it.
        int near = (int)InstanceSessionPoe2.AreaCells(units) - 2;
        int Taken(int behind)
        {
            var s = World("ExplosiveShotAmmoPlayer", level, 1, Still(225, 200), Still(225, 200 + near), Still(225, 200 + near + behind));
            var dots = (System.Collections.IList)Field(s, "_spellDots")!;
            var dot = Activator.CreateInstance(dots.GetType().GetGenericArguments()[0])!;
            foreach (var (f, v) in new (string, object)[] { ("Monster", 1), ("Key", "ignite"), ("PerSecond", 1000.0), ("Until", 60.0), ("Due", 60.0) }) dot.GetType().GetField(f)!.SetValue(dot, v);
            dots.Add(dot);
            return Use(s, 2, 2.6, target: 0, monsters: 3).Where(l => l.Monster == 2).Sum(l => l.Life);
        }
        Assert.Equal((500, 0), (Taken(near), Taken(near + 5)));
    }

    // "Projectiles cannot Chain", also with a support that has them chain once more.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Galvanic_Rounds_bolts_never_chain(int level)
    {
        if (!Ready || !HasBolts) return;
        int Chains(string gem)
        {
            var s = Supported([gem], "SupportChainPlayer", level, 1, Still(250, 200));
            Use(s, 1, 2);
            int most = -1;
            Use(s, 2, 2.6, target: 0, each: _ => most = Math.Max(most, s.ArrowChains.DefaultIfEmpty(-1).Max()));
            return most;
        }
        Assert.Equal((1, 0), (Chains("RapidShotAmmoPlayer"), Chains("GalvanicRoundsAmmoPlayer")));
    }

    // The bolt shocks 400 % more often; for its beam 120 % less is added: 3.8 times the damage's own chance.
    [Fact]
    [Trait("Speed", "Slow")]
    public void Galvanic_Rounds_beam_shocks_three_and_eight_tenths_times_as_often()
    {
        if (!Ready || !HasBolts) return;
        var chances = new System.Collections.Concurrent.ConcurrentBag<double>();
        double shocked = Mean(seed =>
        {
            var s = World("GalvanicRoundsAmmoPlayer", 20, seed, Still(225, 200, 600), Still(225, 208, 600));
            Use(s, 2, 2.4, target: 0);
            chances.Add(Math.Min(1, (600 - s.MonsterLife(1)) / (double)s.MonsterAilmentThreshold(1) * 3.8));
            return ShockUntil(s, 1) > 2.4 ? 1 : 0;
        }, 1000);
        double expected = chances.Average();
        Assert.InRange(expected, 0.2, 0.8);
        Assert.InRange(shocked / expected, 0.9, 1.1);
    }

    // The crossbow's own attack time and the two seconds of the charge.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Plasma_Blasts_bolt_leaves_two_seconds_after_the_crossbows_attack_time(int level)
    {
        if (!Ready || !HasBolts) return;
        var s = World("PlasmaBlastAmmoPlayer", level, 1, Still(390, 390));
        int full = s.LoadedBolts(Skill);
        s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Skill), 30, 0), 2);
        double t = 2;
        for (; t < 7 && s.LoadedBolts(Skill) == full; t += 0.01) s.Tick(t);
        Assert.InRange(t - 2, 2 + WeaponMs("PlasmaBlastAmmoPlayer") / 1000.0 - 0.03, 2 + WeaponMs("PlasmaBlastAmmoPlayer") / 1000.0 + 0.05);
    }
}
