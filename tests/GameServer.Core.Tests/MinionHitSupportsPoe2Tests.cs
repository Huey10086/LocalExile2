using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Supports of a minion gem that say nothing of minions change the minions' own skills (InstanceSessionPoe2.MinionHitSupports.cs),
/// each by the amount of its text, at the gem's first and last level.</summary>
public class MinionHitSupportsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
    static readonly Lazy<Poe2HitTypes> Types = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static Poe2Monster Still(int x, int y, uint life = 10_000_000) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };

    static InstanceSessionPoe2 World(string skill, string? support, int level, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(skill).Hash, level, 0)];
        foreach (string one in support?.Split(" + ") ?? []) gems.Add(new(Gem(one).Hash, 1, 0, gems.Count - 1));   // each its own socket
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters.Length > 0 ? monsters : [Still(400, 200)]);
        (s.CombatRules, s.HitTypes, s.BonusSpirit, s.CombatRandom) = (true, Types.Value, 2000, new ItemWorldPoe2.Always(0.9999));
        for (double t = 0.1; t < 1; t += 1 / 30.0) s.Tick(t);
        Assert.NotEmpty(s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)));
        return s;
    }

    static object Minion(InstanceSessionPoe2 s) => WornStats.Call(s, "FindMinion", s.MinionsOf(InstanceGemsPoe2.GemSkillId(0))[0])!;
    static double Of(InstanceSessionPoe2 s, string method, params object[] with) => Convert.ToDouble(SkillsEastWorldPoe2.Call(s, method, with));

    static double Deals(InstanceSessionPoe2 s, double now = 1)
    {
        int before = s.MonsterLife(0);
        WornStats.Call(s, "MinionDamagesMonster", Minion(s), 0, 1000, now);
        return before - s.MonsterLife(0);
    }

    [Theory]
    [InlineData("Blindside", 11.5, 2.15)]
    [InlineData("Leverage", 15, 2)]
    public void A_minion_checks_its_own_critical_support_against_the_victim(string support, double chance, double multiplier)
    {
        if (!Ready) return;
        var s = World("Skeletal Warrior", support, 1);
        var minion = Minion(s);
        double Critical(double roll, double now)
        {
            s.CombatRandom = new ItemWorldPoe2.Always(roll / 100);
            return (double)WornStats.Call(s, "AllyCritical", minion, 0, now, 1000, 0)!;
        }
        Assert.Equal(1, Critical(10.1, 1));
        if (support == "Blindside") Assert.NotEmpty(s.BlindMonster(0, 1.1));
        else s.FreezeMonster(0, 3);
        Assert.Equal(multiplier, Critical(chance - 0.01, 1.2), 6);
        Assert.Equal(1, Critical(chance + 0.01, 1.3));
        Assert.Equal(1, Critical(10.1, 20));
    }

    [Fact]
    public void Fire_penetration_II_ignores_fire_resistance_for_a_minions_fire_hit_only()
    {
        if (!Ready) return;
        var target = Still(400, 200) with
        {
            Rolled = new(MonsterRarity.Magic, [], [], new Dictionary<string, int>
            {
                ["base_fire_damage_resistance_%"] = 40, ["base_cold_damage_resistance_%"] = 40,
            }),
        };
        int Dealt(string? support, DamagePoe2 parts)
        {
            var s = World("Skeletal Warrior", support, 1, target);
            var minion = Minion(s);
            minion.GetType().GetField("Casting")!.SetValue(minion, parts);
            int before = s.MonsterLife(0);
            WornStats.Call(s, "MinionDamagesMonster", minion, 0, 1000, 1d);
            return before - s.MonsterLife(0);
        }
        var fire = new DamagePoe2(0, 1000, 0, 0, 0);
        Assert.Equal(600, Dealt(null, fire));
        Assert.Equal(1000, Dealt("Fire Penetration II", fire));
        Assert.Equal(600, Dealt("Fire Penetration II", new(0, 0, 1000, 0, 0)));
    }

    [Fact]
    public void Shock_Conduction_II_on_a_minion_still_needs_damage_that_can_shock()
    {
        if (!Ready) return;
        bool Shocked(double until, bool lightning)
        {
            var s = World("Skeletal Warrior", "Shock Conduction II", 1);
            s.DrenchForTest(0, until, 50, 50);
            var hit = new DamagePoe2(1, 0, 0, lightning ? 1 : 0, 0);
            s.AilmentRandom = new ItemWorldPoe2.Always(0.99);
            WornStats.Call(s, "AllyAilments", Minion(s), 0, hit, hit, 1.1);
            return s.MonsterShockFactor(0, 1.2) > 1;
        }
        Assert.False(Shocked(1, true));
        Assert.False(Shocked(4, false));
        Assert.True(Shocked(4, true));
    }

    [Fact]
    public void Poison_III_on_a_minion_checks_for_bleeding_before_its_hit()
    {
        if (!Ready) return;
        double Poison(bool bleeding)
        {
            var s = World("Skeletal Warrior", "Poison III", 1);
            if (bleeding) WornStats.Call(s, "SpellAddDot", 0, "bleeding", 10d, 4d, 1d, "bleeding");
            double before = s.MonsterSpellDot(0);
            var hit = new DamagePoe2(1000, 0, 0, 0, 0);
            s.AilmentRandom = new ItemWorldPoe2.Always(0);
            WornStats.Call(s, "AllyAilments", Minion(s), 0, hit, hit, 1.1);
            return s.MonsterSpellDot(0) - before;
        }
        var plain = Poison(false);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.2, Poison(true), 6);
    }

    // Holy Descent's Consecrated Ground: "You and Allies standing on your Consecrated Ground Regenerate 5% of their maximum Life per second".
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 0.05)]
    [InlineData(true, true, 0)]
    public void A_minion_on_consecrated_ground_regenerates(bool ground, bool elsewhere, double share)
    {
        if (!Ready) return;
        var s = World("Skeletal Warrior", null, 1);
        s.GroundEffectsEnabled = true;
        object minion = Minion(s);
        var life = minion.GetType().GetField("Life")!;
        double t = 1, maximum = Convert.ToDouble(minion.GetType().GetProperty("MaximumLife")!.GetValue(minion));
        var at = ((int X, int Y))typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [minion, t])!;
        if (ground) s.LayGround(new("Consecration", 0, (at.X + (elsewhere ? 60 : 0), at.Y), 25, 10, Hostile: false), t);
        life.SetValue(minion, Convert.ChangeType(maximum / 2, life.FieldType));
        double before = Convert.ToDouble(life.GetValue(minion));
        for (; t < 3; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(share * 2 * maximum, Convert.ToDouble(life.GetValue(minion)) - before, maximum * 0.02);
    }

    // "Gain 25% of Damage as Extra Physical Damage"; "35% less Damage"; "30% more Area Damage" (a bomb, not an arrow); "40% more
    // Damage against Enemies on Low Life".
    [Theory]
    [InlineData("Skeletal Sniper", "Multishot I", 0.65)]
    [InlineData("Skeletal Sniper", "Concentrated Area", 1)]
    [InlineData("Skeletal Arsonist", "Concentrated Area", 1.3)]
    [InlineData("Skeletal Warrior", "Execute I", 1)]
    [InlineData("Skeletal Sniper", "Brutality I", 1.25)]
    public void A_minions_hit_has_the_supports_damage(string skill, string support, double factor)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            Assert.Equal(factor, Deals(World(skill, support, level)) / Deals(World(skill, null, level)), 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Execute_counts_the_monsters_low_life(int level)
    {
        if (!Ready) return;
        double Low(string? support)
        {
            var s = World("Skeletal Warrior", support, level);
            _ = s.DamageMonsterQuietly(0, 7_000_000, 1).Count();
            return Deals(s);
        }
        Assert.Equal(1.4, Low("Execute I") / Low(null), 2);
    }

    // "15% increased Attack Speed", "15% increased Cast Speed", Multishot's "20% less Skill Speed"; each only for its kind of skill.
    [Theory]
    [InlineData("Skeletal Warrior", "Rapid Attacks I", 1.15)]
    [InlineData("Skeletal Frost Mage", "Rapid Casting I", 1.15)]
    [InlineData("Skeletal Sniper", "Multishot I", 0.8)]
    public void A_minions_skill_has_the_supports_speed(string skill, string support, double factor)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var (s, plain) = (World(skill, support, level), World(skill, null, level));
            Assert.Equal(factor, Of(s, "MinionSpeedMore", Minion(s), 1.0) / Of(plain, "MinionSpeedMore", Minion(plain), 1.0), 6);
        }
    }

    // "+75% to Critical Damage Bonus", "20% less Critical Hit Chance": 4 % for 175 % more instead of 5 % for 100 %.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Supercritical_changes_a_minions_critical_hits(int level)
    {
        if (!Ready) return;
        double Hit(double roll)
        {
            var s = World("Skeletal Warrior", "Supercritical", level);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            return Deals(s);
        }
        double plain = Hit(0.9999);
        Assert.Equal(2.75, Hit(0.0398) / plain, 2);
        Assert.Equal(1, Hit(0.0402) / plain, 2);
    }

    // Pinpoint Critical's "30% less Critical Damage Bonus", Overextend's "30% more": of a minion's 100 %.
    [Theory]
    [InlineData("Pinpoint Critical", 1.7)]
    [InlineData("Supercritical + Pinpoint Critical", 1 + 1.75 * 0.7)]
    public void A_minions_critical_hits_have_the_supports_more(string support, double factor)
    {
        if (!Ready) return;
        double Hit(double roll) { var s = World("Skeletal Warrior", support, 20); s.CombatRandom = new ItemWorldPoe2.Always(roll); return Deals(s); }
        Assert.Equal(factor, Hit(0.001) / Hit(0.9999), 0.01);
    }

    // "50% less Area of Effect": 70 % of the radius, in whole percents as the client has it.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Concentrated_area_makes_a_bomb_smaller(int level)
    {
        if (!Ready) return;
        var (s, plain) = (World("Skeletal Arsonist", "Concentrated Area", level), World("Skeletal Arsonist", null, level));
        Assert.Equal(0.70, Of(s, "MinionReach", Minion(s)) / Of(plain, "MinionReach", Minion(plain)), 6);
    }

    // Two additional arrows: the three fan out from one shot, each strikes its own monster once; without the support one is struck,
    // and three arrows on one monster are one hit.
    [Theory]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void Multishot_gives_a_sniper_two_more_arrows(int level, bool alone)
    {
        if (!Ready) return;
        int[] Struck(string? support)
        {
            var monsters = Enumerable.Range(0, alone ? 1 : 9).Select(k => Still(225, 200 + (alone ? 0 : (k - 4) * 5))).ToArray();
            var s = World("Skeletal Sniper", support, level, Still(400, 200));
            s = World("Skeletal Sniper", support, level, monsters.Select(m => m with { Object = m.Object with { GridX = 900 } }).ToArray());
            for (int i = 0; i < monsters.Length; i++) s.PlaceMonster(i, (monsters[i].Object.GridX, monsters[i].Object.GridY), 1);
            var minion = Minion(s);
            ((MonsterWalk)minion.GetType().GetField("Walk")!.GetValue(minion)!).Place((200, 200), 1);
            Assert.True((bool)SkillsEastWorldPoe2.Call(s, "MinionVolley", minion, ((Poe2Monster)minion.GetType().GetField("Monster")!.GetValue(minion)!).Attack!, (200, 200), (225, 200), 1.0)! == (support is not null));
            minion.GetType().GetField("FreeAt")!.SetValue(minion, 100.0);       // no shot of its own meanwhile
            var hits = new int[monsters.Length];
            for (double t = 1; t < 2.5; t += 1 / 60.0)
            {
                var before = hits.Select((_, i) => s.MonsterLife(i)).ToArray();
                s.Tick(t);
                for (int i = 0; i < hits.Length; i++) if (s.MonsterLife(i) < before[i]) hits[i]++;
            }
            return hits;
        }
        var with = Struck("Multishot I");
        Assert.Equal(alone ? 1 : 3, with.Sum());
        Assert.All(with, n => Assert.InRange(n, 0, 1));
        Assert.Equal(0, Struck(null).Sum());                                    // a single arrow lands by its own way
    }

    // Arrows on their way when a boss goes away: he stops them, and none reports a hit on him.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_volley_on_its_way_when_a_boss_goes_away_strikes_nothing(bool away)
    {
        if (!Ready) return;
        var s = World("Skeletal Sniper", "Multishot I", 20, Still(400, 200));
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, Phases = [new("one") { Moves = [] }] });
        WornStats.Call(s, "ArriveBosses");
        s.PlaceMonster(0, (225, 200), 1);
        foreach (uint id in s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)))        // no shot of their own meanwhile
        {
            var other = WornStats.Call(s, "FindMinion", id)!;
            other.GetType().GetField("FreeAt")!.SetValue(other, 100.0);
            other.GetType().GetField("Hit")!.SetValue(other, null);
        }
        var minion = Minion(s);
        ((MonsterWalk)minion.GetType().GetField("Walk")!.GetValue(minion)!).Place((200, 200), 1);
        int life = s.MonsterLife(0);
        Assert.True((bool)WornStats.Call(s, "MinionVolley", minion, ((Poe2Monster)minion.GetType().GetField("Monster")!.GetValue(minion)!).Attack!, (200, 200), (225, 200), 1.0)!);
        if (away) s.MakeUntargetable(0, 2, 1);
        var sent = new List<byte[]>();
        for (double t = 1; t < 2.5; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        Assert.Equal(!away, sent.Any(m => m[0] == 0x01 && m[1] == 0xcd));
        Assert.Equal(!away, s.MonsterLife(0) < life);
    }

    // The whole shot: the sniper aims by itself, and more than one monster is hurt by it. They have no variety and so no body: an arrow
    // strikes the one whose cell it enters, so they stand side by side.
    [Fact]
    public void A_sniper_with_multishot_hurts_more_than_one_at_a_time()
    {
        if (!Ready) return;
        int Hurt(string? support)
        {
            var s = World("Skeletal Sniper", support, 20, [.. Enumerable.Range(0, 41).Select(k => Still(235, 180 + k))]);
            for (double t = 1; t < 6; t += 1 / 60.0)
            {
                s.Tick(t);
                if (Enumerable.Range(0, 41).Any(i => s.MonsterLife(i) < 10_000_000)) { for (double u = t; u < t + 0.3; u += 1 / 60.0) s.Tick(u); break; }
            }
            return Enumerable.Range(0, 41).Count(i => s.MonsterLife(i) < 10_000_000);
        }
        Assert.Equal(1, Hurt(null));
        Assert.InRange(Hurt("Multishot I"), 2, 3);
    }

    static void Set(object of, string field, object? value) => of.GetType().GetField(field)!.SetValue(of, value);

    // What each monster of the row loses to one shot or beam of 1000 at the first one, by the minion at (200, 200).
    static double[] Shot(string skill, string? support, int level, params (int X, int Y)[] at)
    {
        var s = World(skill, support, level, [.. at.Select(_ => Still(900, 200))]);
        for (int i = 0; i < at.Length; i++) s.PlaceMonster(i, at[i], 1);
        object minion = Minion(s);
        ((MonsterWalk)minion.GetType().GetField("Walk")!.GetValue(minion)!).Place((200, 200), 1);
        var type = (Poe2Monster)minion.GetType().GetField("Monster")!.GetValue(minion)!;
        type = type with { Attack = type.Attack! with { MinimumDamage = 1000, MaximumDamage = 1000 } };
        Set(minion, "Monster", type);
        Set(minion, "FreeAt", 100.0);
        Set(minion, "HitTarget", 0);
        bool volley = (bool)SkillsEastWorldPoe2.Call(s, "MinionVolley", minion, type.Attack!, (200, 200), at[0], 1.0)!;
        Set(minion, "Hit", volley ? null : 1.0);
        for (double t = 1; t < 3; t += 1 / 60.0) s.Tick(t);
        double plain = Deals(World(skill, null, level));
        return [.. at.Select((_, i) => Math.Round((10_000_000 - s.MonsterLife(i)) / plain, 2))];
    }

    // Pierce I: "Projectiles have 100% chance to Pierce", "20% less Projectile Damage" after it. Fork: two at 45 degrees to either side,
    // 30 % less. Chain I: "Chain an additional time", 30 % less.
    [Theory]
    [InlineData("Skeletal Sniper", null, new[] { 1.0, 0, 0, 0, 0 })]
    [InlineData("Skeletal Sniper", "Pierce I", new[] { 1, 0.8, 0, 0, 0 })]
    [InlineData("Skeletal Frost Mage", "Pierce I", new[] { 1, 0.8, 0, 0, 0 })]
    [InlineData("Skeletal Sniper", "Fork", new[] { 1, 0, 0, 0.7, 0.7 })]
    [InlineData("Skeletal Frost Mage", "Fork", new[] { 1, 0, 0, 0.7, 0.7 })]
    public void A_minions_projectile_goes_on_as_its_supports_say(string skill, string? support, double[] shares)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            Assert.Equal(shares, Shot(skill, support, level, (220, 200), (230, 200), (240, 200), (230, 210), (230, 190)));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("Chain I", 1)]
    [InlineData("Chain II", 2)]
    public void A_minions_projectile_chains(string? support, int chains)
    {
        if (!Ready) return;
        double after = support == "Chain II" ? 0.5 : 0.7;
        foreach (int level in new[] { 1, 20 })
        {
            // Two in the chaining distance (60), beside its way, and one too far.
            var lost = Shot("Skeletal Sniper", support, level, (220, 200), (220, 225), (220, 175), (220, 330));
            Assert.Equal((1.0, 0.0), (lost[0], lost[3]));
            Assert.Equal(chains, lost.Skip(1).Count(l => l == after));
            Assert.Equal(chains, lost.Skip(1).Count(l => l > 0));
        }
    }

    // The Storm Mage's Arc: number_of_chains 2, each to the nearest within arc_chain_distance (35 units), and no projectile.
    [Theory]
    [InlineData(null, new[] { 1.0, 1, 1, 0, 0 })]
    [InlineData("Chain I", new[] { 1, 0.7, 0.7, 0.7, 0 })]
    public void A_storm_mages_arc_chains(string? support, double[] shares)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
            Assert.Equal(shares, Shot("Skeletal Storm Mage", support, level, (220, 200), (240, 200), (240, 220), (240, 240), (240, 285)));
    }

    // "Leech 12% of Physical Attack Damage as Life": the minion's own life, over a second; not for its spells.
    [Theory]
    [InlineData("Skeletal Warrior", "Life Leech I", 0.12, 0)]
    [InlineData("Skeletal Warrior", null, 0, 0)]
    [InlineData("Skeletal Warrior", null, 0.08, 800)]
    [InlineData("Skeletal Warrior", "Life Leech I", 0.20, 800)]
    [InlineData("Skeletal Storm Mage", null, 0, 800)]
    public void A_minion_leeches_for_itself(string skill, string? support, double share, int fromSceptre)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = World(skill, support, level);
            s.BonusPlayerStats["minion_base_life_leech_from_physical_attack_damage_permyriad"] = fromSceptre;
            object minion = Minion(s);
            var type = (Poe2Monster)minion.GetType().GetField("Monster")!.GetValue(minion)!;
            Set(minion, "Monster", type with { Object = type.Object with { Life = 1_000_000 } });
            Set(minion, "Life", 1000);
            Set(minion, "FreeAt", 100.0);
            Set(minion, "Hit", null);
            double dealt = Deals(s);
            int Life() => (int)minion.GetType().GetField("Life")!.GetValue(minion)!;
            for (double t = 1; t < 1.5; t += 1 / 60.0) s.Tick(t);
            Assert.InRange(Life() - 1000, share * dealt * 0.4, share * dealt * 0.6);
            for (double t = 1.5; t < 3; t += 1 / 60.0) s.Tick(t);
            Assert.Equal(1000 + share * dealt, Life(), 1.01);
        }
    }

    // Culling Strike I kills a rare monster at or under 10 % of its life, no normal one; Life Drain: 12 % of the minion's life over four seconds.
    [Theory]
    [InlineData("Culling Strike I", MonsterRarity.Rare, 0.099, true)]
    [InlineData("Culling Strike I", MonsterRarity.Rare, 0.11, false)]
    [InlineData("Culling Strike I", MonsterRarity.Normal, 0.099, false)]
    [InlineData(null, MonsterRarity.Rare, 0.099, false)]
    public void A_minions_hit_culls(string? support, MonsterRarity rarity, double share, bool dies)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var enemy = Still(400, 200);
            var s = World("Skeletal Warrior", support, level, enemy with { Object = enemy.Object with { Rarity = rarity } });
            _ = s.DamageMonsterQuietly(0, (int)(10_000_000 * (1 - share)), 1).Count();
            Deals(s);
            Assert.Equal(dies, s.MonsterLife(0) == 0);
        }
    }

    // Life Drain: "Recover 12% of maximum Life over four seconds when Supported Skills Cull an Enemy".
    [Theory]
    [InlineData("Culling Strike I + Life Drain", 0.12)]
    [InlineData("Culling Strike I", 0)]
    public void A_minion_recovers_when_it_culls(string support, double share)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var enemy = Still(400, 200);
            var s = World("Skeletal Warrior", support, level, enemy with { Object = enemy.Object with { Rarity = MonsterRarity.Rare } });
            object minion = Minion(s);
            var type = (Poe2Monster)minion.GetType().GetField("Monster")!.GetValue(minion)!;
            Set(minion, "Monster", type with { Object = type.Object with { Life = 100_000 } });
            Set(minion, "Life", 1000);
            _ = s.DamageMonsterQuietly(0, 9_500_000, 1).Count();
            Deals(s);
            int Life() => (int)minion.GetType().GetField("Life")!.GetValue(minion)!;
            for (double t = 1; t < 3; t += 1 / 60.0) s.Tick(t);
            Assert.InRange(Life() - 1000, share * 45_000, share * 55_000);
            for (double t = 3; t < 6; t += 1 / 60.0) s.Tick(t);
            Assert.Equal(1000 + share * 100_000, Life(), 1.01);
        }
    }
}
