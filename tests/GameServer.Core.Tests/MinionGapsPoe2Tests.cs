using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Unearth's larger corpses, how far minions look, Raise Husk, the explosion of Bone Offering's shield, a Command's own critical
/// chance, and what the client reads of a skill's record in methods many skills share: each with and without it, on the real gems.</summary>
public class MinionGapsPoe2Tests
{
    const string Warriors = "SummonSkeletalWarriorsPlayer", Husk = "spells_trigger_raise_husk_when_they_kill_a_nearby_minion";
    const int Big = 10_000_000;
    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    static InstanceSessionPoe2 World(string effect, int level, IReadOnlyList<Poe2Monster> monsters, string[] others, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, [], others);
        (s.BonusSpirit, s.CombatRules, s.GroundEffectsEnabled, s.CombatRandom) = (2000, true, true, new ItemWorldPoe2.Always(0.9999));
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Run(s, 0.1, 1);
        return s;
    }

    static object? Call(InstanceSessionPoe2 s, string method, params object?[] with)
    {
        var m = typeof(InstanceSessionPoe2).GetMethod(method, Any) ?? throw new MissingMethodException(method);
        object?[] all = [.. with, .. m.GetParameters().Skip(with.Length).Select(p => p.IsOut ? null : p.DefaultValue)];
        object? made = m.Invoke(s, all);
        return made is IEnumerable<byte[]> sent ? sent.ToList() : m.GetParameters().Any(p => p.IsOut) ? (made, all[^1]) : made;
    }
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field, Any)!.GetValue(of)!;
    static void Set(object of, string field, object? value) => of.GetType().GetField(field, Any)!.SetValue(of, value);
    static List<object> Minions(InstanceSessionPoe2 s, string variety = "") =>
        [.. Get<IList>(s, "_minions").Cast<object>().Where(m => Get<Poe2Monster>(m, "Monster").VarietyId.Contains(variety))];
    static int Most(object minion) => (int)minion.GetType().GetProperty("MaximumLife")!.GetValue(minion)!;
    static int Lost(InstanceSessionPoe2 s, int i) => Big - s.MonsterLife(i);

    static Poe2Monsters.Variety Body(int pushiness) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], LifeMultiplier: 100) { Pushiness = pushiness };

    // The client's 0x14173b340: three from a pushiness of 80, two from 50, up to number_of_skeletal_constructs_allowed.
    [Theory]
    [InlineData(20, 1)]
    [InlineData(49, 1)]
    [InlineData(50, 2)]
    [InlineData(79, 2)]
    [InlineData(80, 3)]
    public void A_larger_corpse_gives_more_constructs(int pushiness, int constructs)
    {
        if (!Ready) return;
        var body = Body(pushiness);
        var s = World("UnearthPlayer", 1, [Still(214, 200, 100) with { Variety = body }], []);
        Assert.True(s.Arrange("killall", 1).Result.Ok);
        Use(s, 1.2, 3, 60);
        Assert.Equal(constructs, s.MinionsOf(Slot()).Count);
    }

    [Fact]
    public void Many_large_corpses_give_no_more_than_the_limit()
    {
        if (!Ready) return;
        var body = Body(80);
        var s = World("UnearthPlayer", 1, [.. Enumerable.Range(0, 8).Select(i => Still(208 + i, 200, 100) with { Variety = body })], []);
        Assert.True(s.Arrange("killall", 1).Result.Ok);
        Use(s, 1.2, 3, 60);
        int limit = Gem("UnearthPlayer").At(1)!.Combat!.MinionLimit;
        Assert.InRange(limit, 1, 23);
        Assert.Equal(limit, s.MinionsOf(Slot()).Count);
    }

    // MonsterVarieties MaxAgroRange, with Unearth's minion_aggro_radius_+% (300 at level 1).
    [Theory]
    [InlineData(Warriors, 60, 50)]
    [InlineData("SummonSkeletalSnipersPlayer", 80, 50)]
    public void A_minion_looks_as_far_as_its_variety(string effect, double looks, double chases)
    {
        if (!Ready) return;
        var s = World(effect, 1, [], []);
        Assert.Equal((looks, chases), ((double, double))Range(s, Minions(s)[0]));
    }

    [Fact]
    public void Unearths_constructs_look_farther_by_the_gems_stat()
    {
        if (!Ready) return;
        var s = World("UnearthPlayer", 1, [Still(214, 200, 100)], []);
        Assert.True(s.Arrange("killall", 1).Result.Ok);
        Use(s, 1.2, 3, 60);
        int more = (int)Call(s, "MinionGemStat", Slot(), "minion_aggro_radius_+%")!;
        Assert.True(more >= 300);
        double looks = 60 * (1 + more / 100.0);
        Assert.Equal((looks, looks), Range(s, Minions(s)[0]));
    }

    static (double, double) Range(InstanceSessionPoe2 s, object minion)
    {
        var (looks, chases) = ((object?, object?))Call(s, "AggroOf", minion)!;
        return ((double)looks!, (double)chases!);
    }

    static InstanceSessionPoe2 Drains(int trigger, int life, params Poe2Monster[] monsters)
    {
        var s = World("EssenceDrainPlayer", 1, monsters, [Warriors], ("spells_remove_%_of_maximum_life_from_a_nearby_minion", 100), (Husk, trigger));
        typeof(InstanceSessionPoe2).GetField("_maximumLife", Any)!.SetValue(s, 30);
        foreach (var m in Minions(s)) { Set(m, "Life", life); Set(m, "FreeAt", 1000.0); Set(m, "Hit", null); }
        return s;
    }

    [Theory]
    [InlineData(1, 30, 1)]
    [InlineData(0, 30, 0)]
    [InlineData(1, 31, 0)]
    public void A_spell_that_kills_a_minion_raises_a_husk(int trigger, int life, int husks)
    {
        if (!Ready) return;
        var s = Drains(trigger, life);
        Call(s, "SpellDrains", Slot(), 1.0);
        var raised = Minions(s, "PlayerSummonedHusk");
        Assert.Equal(husks, raised.Count);
        if (husks == 0) return;
        Assert.Equal(Gem("RaiseHuskPlayer").At(InstanceSessionPoe2.HuskLevel)!.Combat!.MinionLevel, Get<Poe2Monster>(raised[0], "Monster").Level);
        Assert.Equal(21, Get<double>(raised[0], "Expires"), 3);
    }

    [Fact]
    public void A_husk_loses_6_percent_a_second_and_its_share_more_each_second()
    {
        if (!Ready) return;
        bool is100 = !Protocol.Poe2Build.Is101;
        double more = is100 ? 1.5 : 1.25;       // the gem's decay_rate_increase_+%_final
        var s = Drains(1, 30);
        Call(s, "SpellDrains", Slot(), 1.0);
        var husk = Minions(s, "PlayerSummonedHusk").Single();
        var m = Get<Poe2Monster>(husk, "Monster");
        Set(husk, "Monster", m with { Object = m.Object with { Life = 1000 } });
        Set(husk, "Life", 1000);
        Run(s, 1, 2.1);
        Assert.Equal(940, Get<int>(husk, "Life"));
        Run(s, 2.1, 4.1);
        Assert.InRange(1000 - Get<int>(husk, "Life"), 60 + 60 * more + 60 * more * more - 1, 60 + 60 * more + 60 * more * more + 1);
        Run(s, 4.1, is100 ? 7.2 : 9.2);   // 6 x (1.5^6 - 1) / 0.5 = 125 %; 6 x (1.25^8 - 1) / 0.25 = 119 %
        Assert.Empty(Minions(s, "PlayerSummonedHusk"));
        Assert.Single(s.MinionGasClouds(is100 ? 7.2 : 9.2));
    }

    [Fact]
    public void At_most_ten_husks_stand()
    {
        if (!Ready) return;
        var s = Drains(1, 30);
        for (int i = 0; i < 12; i++) Call(s, "RaiseHusk", (200, 200), 1.0);
        Assert.Equal(10, Minions(s, "PlayerSummonedHusk").Count);
        Assert.Empty(s.MinionGasClouds(1.1));   // those the limit takes away were not killed
    }

    // RaiseHuskTriggeredPoisonCloud: 10 % of its maximum life as Chaos, poisoning as though Hitting, 20 units, 4 seconds.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_killed_husk_leaves_a_poison_cloud(bool killed)
    {
        if (!Ready) return;
        var s = Drains(1, 30, Still(206, 200, Big, level: 1), Still(320, 200, Big, level: 1));
        Call(s, "RaiseHusk", (206, 200), 1.0);
        var husk = Minions(s, "PlayerSummonedHusk").Single();
        var m = Get<Poe2Monster>(husk, "Monster");
        Set(husk, "Monster", m with { Object = m.Object with { Life = 1_000_000 } });
        Set(husk, "Life", 1_000_000);
        Set(husk, "DecayPercent", 0.0);
        Set(husk, "FreeAt", 1000.0);
        int first = Lost(s, 0);
        if (killed) Call(s, "HurtMinion", husk, 1_000_000, 1.1); else Set(husk, "Expires", 1.05);
        if (killed)
        {
            var cloud = Get<IList>(s, "_minionGas")[0]!;
            Assert.Equal((100_000, 100_000), cloud.GetType().GetField("Poison")!.GetValue(cloud));
            Assert.Equal(Poe2SkillKinds.Element.Chaos, cloud.GetType().GetField("Element")!.GetValue(cloud));
        }
        Run(s, 1.1, 2.6);
        Assert.Equal(killed, Lost(s, 0) > first);
        Assert.Equal(0, Lost(s, 1));
        Assert.Equal(killed ? 1 : 0, s.MinionGasClouds(2.6).Count);
        if (!killed) return;
        // A Detonator burns it with the further set's damage, once.
        int before = Lost(s, 0);
        var blast = m.Kit!.DeathCloud!.Damage;
        Assert.True(blast.Min > 0);
        Call(s, "DetonateMinionGas", (206, 200), 5.0, 2.6);
        Assert.InRange(Lost(s, 0) - before, blast.Min, blast.Max);
        Assert.Empty(s.MinionGasClouds(2.7));
    }

    [Fact]
    public void A_husks_cloud_lasts_four_seconds()
    {
        if (!Ready) return;
        var s = Drains(1, 30);
        Call(s, "RaiseHusk", (206, 200), 1.0);
        var husk = Minions(s, "PlayerSummonedHusk").Single();
        Call(s, "HurtMinion", husk, Most(husk), 1.1);
        Run(s, 1.1, 4.9);
        Assert.Single(s.MinionGasClouds(4.9));
        Run(s, 4.9, 5.2);
        Assert.Empty(s.MinionGasClouds(5.2));
    }

    // GSBoneOfferingExplosionMinion: the spike's spell, 24 units round the minion that lost its shield.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Bone_offerings_shield_explodes_when_it_takes_a_large_hit(bool large, bool explodes)
    {
        if (!Ready) return;
        var s = World("BoneOfferingPlayer", 20, [Still(300, 300, Big, level: 1), Still(380, 380, Big, level: 1)], [Warriors]);
        var cast = Use(s, 1, 3, 10).ConvertAll(x => x.Message);
        var ally = Minions(s, "SkeletonWarrior").First();
        // Its shield (bone_offering_hit_absorption, bone_armour.epk) goes with the hit it takes.
        int shield = Poe2Buffs.Load(PresetWorldPoe2.Table("buffs.json")).Find("bone_offering_hit_absorption")!.Row;
        uint wearer = Get<uint>(ally, "Id");
        bool Of(byte[] m, ushort id) => (m[0] << 8 | m[1]) == id && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == wearer;
        Assert.Contains(cast, m => Of(m, InstanceBuffsPoe2.AddBuffId) && (m[15] << 8 | m[16]) == shield);
        foreach (var m in Minions(s)) { Set(m, "FreeAt", 1000.0); Set(m, "Hit", null); }
        Get<object>(ally, "Walk").GetType().GetMethod("Place")!.Invoke(Get<object>(ally, "Walk"), [(300, 302), 3.0]);
        var sent = new List<byte[]>();
        int left = (int)Call(s, "BoneShield", ally, large ? Most(ally) : 1, 3.0, sent)!;
        Assert.Equal(large ? 0 : 1, left);
        Assert.Equal(large, sent.Any(m => Of(m, InstanceBuffsPoe2.RemoveBuffId)));
        var hit = Get<Poe2Monster>(Minions(s, "BoneOfferingSpike").Single(), "Monster").Attack!;
        if (explodes) Assert.InRange(Lost(s, 0), hit.MinimumDamage * 0.9, hit.MaximumDamage);   // less its armour
        else Assert.Equal(0, Lost(s, 0));
        Assert.Equal(0, Lost(s, 1));
        int once = Lost(s, 0);
        Call(s, "BoneShield", ally, Most(ally), 3.1, sent);   // its shield is gone
        if (explodes) Assert.Equal(once, Lost(s, 0));
    }

    [Fact]
    public void Bone_offering_absorbs_a_hit_without_restarting_rapid_recovery()
    {
        if (!Ready) return;
        var s = World("BoneOfferingPlayer", 20, [Still(300, 300, Big, level: 1)], [Warriors]);
        Use(s, 1, 3, 10);
        var m = Minions(s, "SkeletonWarrior").First();
        s.MonsterCriticals = false;
        s.CombatRandom = new ItemWorldPoe2.Always(0);
        Set(m, "DamagedAt", 0.1);
        int life = Get<int>(m, "Life");
        var hit = new Poe2Monsters.Attack(Most(m), Most(m), 1000, 7, 21391, 26777);
        MinionAilmentsPoe2Tests.Swing(s, m, hit, 3.0);
        Assert.Equal(life, Get<int>(m, "Life"));
        Assert.Equal(0.1, Get<double>(m, "DamagedAt"));
        MinionAilmentsPoe2Tests.Swing(s, m, hit, 3.25);
        Assert.True(Get<int>(m, "Life") < life);
        Assert.Equal(3.25, Get<double>(m, "DamagedAt"));
    }

    [Fact]
    public void Bone_offerings_explosion_reaches_24_units()
    {
        if (!Ready) return;
        var s = World("BoneOfferingPlayer", 20, [.. Enumerable.Range(10, 30).Select(d => Still(300 + d, 300, Big, level: 1))], [Warriors]);
        Use(s, 1, 3, 10);
        var ally = Minions(s, "SkeletonWarrior").First();
        foreach (var m in Minions(s)) { Set(m, "FreeAt", 1000.0); Set(m, "Hit", null); }
        Get<object>(ally, "Walk").GetType().GetMethod("Place")!.Invoke(Get<object>(ally, "Walk"), [(300, 300), 3.0]);
        Call(s, "BoneShield", ally, Most(ally), 3.0, new List<byte[]>());
        object body = Call(s, "MonsterBody", 0)!;
        double size = Convert.ToDouble(body.GetType().GetProperty("TargetingSize")!.GetValue(body));
        Assert.Equal((int)(24 * InstanceSessionPoe2.CellsPerAreaUnit + size), Enumerable.Range(10, 30).Where(d => Lost(s, d - 10) > 0).Max());
    }

    // Ice Armour's cold on who hits is of its skill, which has no critical chance; the Frost Mage's own attacks have one.
    [Fact]
    public void Ice_armours_damage_is_never_critical()
    {
        if (!Ready) return;
        int Paid(double roll)
        {
            var s = World("SummonSkeletalFrostMagesPlayer", 1, [Still(300, 300, Big, level: 1)], []);
            s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
            var m = Minions(s)[0];
            Set(m, "IceUntil", 9.0);
            Set(m, "IceDamage", (1000, 1000));
            Set(m, "IceSkill", Get<Poe2Monster>(m, "Monster").Kit!.Command!.Skill);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            Call(s, "IceArmourStrikesBack", m, 0, 1.0);
            return Lost(s, 0);
        }
        Assert.True(Paid(0.9999) > 0);
        Assert.Equal(Paid(0.9999), Paid(0.0001));
    }

    // It pays back in the middle of whatever it does itself, a Command too, which goes on as it was.
    [Fact]
    public void Ice_armours_strike_back_leaves_a_command_as_it_was()
    {
        if (!Ready) return;
        var s = World("SummonSkeletalFrostMagesPlayer", 1, [Still(300, 300, Big, level: 1)], []);
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        var m = Minions(s)[0];
        object skill = Get<Poe2Monster>(m, "Monster").Kit!.Command!.Skill;
        foreach (var (field, value) in new (string, object)[] { ("IceUntil", 9.0), ("IceDamage", (1000, 1000)), ("IceSkill", skill), ("Commanded", true), ("With", skill) }) Set(m, field, value);
        object[] Had() => [.. new[] { "Elements", "OwnTypes", "Commanded", "With" }.Select(f => Get<object>(m, f))];
        var before = Had();
        Call(s, "IceArmourStrikesBack", m, 0, 1.0);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(before, Had());
    }

    // The corpses of the player's own fallen minions count by their size too.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(80, 3)]
    public void An_own_minions_large_corpse_gives_more_constructs(int pushiness, int constructs)
    {
        if (!Ready) return;
        var s = World("UnearthPlayer", 1, [], []);
        Get<IList>(s, "_minionCorpses").Add((90_000u, (214, 200), true, 0u, pushiness));
        Use(s, 1.2, 3, 60);
        Assert.Equal(constructs, s.MinionsOf(Slot()).Count);
    }

    // The explosion's active_skill_hit_damage_stun_multiplier_+%_final 100 and inflict_impale_X_times_on_hit 3, each with and without it.
    [Fact]
    public void The_explosion_stuns_doubly_and_impales_three_times()
    {
        if (!Ready) return;
        (double Stun, IReadOnlyList<double> Impales, int Lost) Explodes(bool stuns, bool impales, bool players = false)
        {
            var s = World("BoneOfferingPlayer", 20, [Still(300, 300, Big, level: 1)], [Warriors],
                players ? [("inflict_impale_X_times_on_hit", 5), ("impale_magnitude_+%", 100)] : []);
            Use(s, 1, 3, 10);
            var ally = Minions(s, "SkeletonWarrior").First();
            foreach (var m in Minions(s)) { Set(m, "FreeAt", 1000.0); Set(m, "Hit", null); }
            var spike = Minions(s, "BoneOfferingSpike").Single();
            var monster = Get<Poe2Monster>(spike, "Monster");
            var own = monster.Kit!.Own!;
            var stats = own.Skill.Stats!.Where(x => (stuns || x.Key != "active_skill_hit_damage_stun_multiplier_+%_final") && (impales || x.Key != "inflict_impale_X_times_on_hit"));
            Set(spike, "Monster", monster with { Kit = monster.Kit with { Own = own with { Skill = own.Skill with { Stats = stats.ToDictionary() } } }, Attack = monster.Attack! with { MinimumDamage = 1000, MaximumDamage = 1000 } });
            Get<object>(ally, "Walk").GetType().GetMethod("Place")!.Invoke(Get<object>(ally, "Walk"), [(300, 302), 3.0]);
            Call(s, "BoneShield", ally, Most(ally), 3.0, new List<byte[]>());
            return (s.MonsterStunShare(0), s.MonsterImpales(0, 3.0), Lost(s, 0));
        }
        var both = Explodes(true, true);
        var plain = Explodes(false, false);
        Assert.True(plain.Stun > 0);
        Assert.Equal(plain.Lost, both.Lost);
        Assert.Equal(2, both.Stun / plain.Stun, 2);
        Assert.Equal(3, both.Impales.Count);
        Assert.All(both.Impales, x => Assert.True(x > 0));
        Assert.Empty(plain.Impales);
        Assert.Equal(both.Impales, Explodes(true, true, players: true).Impales);   // the player's own are not the minion's
    }

    // active_skill_ground_effect_radius_+%_final_per_second 20, at most 80, of 20 units.
    [Fact]
    public void A_husks_cloud_grows_a_fifth_a_second_up_to_four_fifths()
    {
        if (!Ready) return;
        var s = Drains(1, 30);
        s.GroundEffectTable = Poe2GroundEffects.Load(PresetWorldPoe2.Table("ground-effects.json"));
        s.GroundObjects = true;
        Call(s, "RaiseHusk", (206, 200), 1.0);
        var husk = Minions(s, "PlayerSummonedHusk").Single();
        var sent = (List<byte[]>)Call(s, "HurtMinion", husk, Most(husk), 1.0)!;
        double first = s.MinionGasClouds(1.0).Single().Radius;
        Assert.True(first > 0);
        foreach (var (after, factor) in new[] { (1.0, 1.2), (2.5, 1.5), (3.99, 1.798) }) Assert.Equal(first * factor, s.MinionGasClouds(1 + after).Single().Radius, 6);
        var cloud = Get<IList>(s, "_minionGas")[0]!;
        Assert.Equal(20 * 1.8, (double)cloud.GetType().GetMethod("Units")!.Invoke(cloud, [100.0])!, 6);

        // What the client gets: the kind's art, the radius, the four seconds and the growth, counted on by itself.
        var ground = Assert.Single(s.GroundEffectsNow, g => g.Type == InstanceSessionPoe2.GasGround);
        var art = s.GroundEffectTable.Art(InstanceSessionPoe2.GasGround)!;
        Assert.NotNull(ground.ObjectId);
        var blob = new GroundEffectObjectPoe2(206, 200, (ushort)art.Row, first, 4, art.Ao![0], Grows: (20, 80)).Blob();
        Assert.Contains(sent, m => m.AsSpan().IndexOf(blob) >= 0);
        Assert.Contains("toxic_cloud", art.Ao![0]);
        Run(s, 1.0, 5.1);
        Assert.DoesNotContain(s.GroundEffectsNow, g => g.Type == InstanceSessionPoe2.GasGround);
    }

    [Fact]
    public void A_burnt_clouds_object_goes_at_once_and_the_ground_hurts_nobody_itself()
    {
        if (!Ready) return;
        var s = Drains(1, 30, Still(206, 200, Big, level: 1));
        s.GroundEffectTable = Poe2GroundEffects.Load(PresetWorldPoe2.Table("ground-effects.json"));
        s.GroundObjects = true;
        Call(s, "RaiseHusk", (206, 200), 1.0);
        Call(s, "HurtMinion", Minions(s, "PlayerSummonedHusk").Single(), 1_000_000, 1.0);
        var ground = s.GroundEffectsNow.Single(g => g.Type == InstanceSessionPoe2.GasGround);
        var sent = (List<byte[]>)Call(s, "DetonateMinionGas", (206, 200), 5.0, 1.5)!;
        Assert.DoesNotContain(s.GroundEffectsNow, g => g.Type == InstanceSessionPoe2.GasGround);
        Assert.Contains(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(ground.ObjectId!.Value)));
        s = World("EssenceDrainPlayer", 1, [Still(206, 200, Big, level: 1)], []);
        int lost = Lost(s, 0);
        s.LayGround(new GroundSpecPoe2(InstanceSessionPoe2.GasGround, 0, (206, 200), 5, 3, Hostile: false, Dot: []), 20);
        Run(s, 20, 22);
        Assert.Equal(lost, Lost(s, 0));
    }

    [Fact]
    public void A_growing_grounds_object_says_how_it_grows()
    {
        var plain = new GroundEffectObjectPoe2(0, 0, 396, 5, 4).GroundEffectData();
        var grown = new GroundEffectObjectPoe2(0, 0, 396, 5, 4, Grows: (20, 80)).GroundEffectData();
        Assert.Equal("8C01" + "0101" + "00008040" + "0000803F" + "05" + "00" + "00000000", Convert.ToHexString(plain));
        Assert.Equal("8C01" + "1101" + "00008040" + "0000803F" + "05" + "14000000" + "50000000" + "00000000" + "00" + "00000000", Convert.ToHexString(grown));
    }

    // The same through the Command itself: its object is ordered, and the minion's cast lands.
    [Theory]
    [InlineData("SummonSkeletalBrutesPlayer", 0.119, true)]
    [InlineData("SummonSkeletalBrutesPlayer", 0.121, false)]
    [InlineData("SummonSkeletalStormMagesPlayer", 0.099, true)]
    [InlineData("SummonSkeletalStormMagesPlayer", 0.101, false)]
    public void An_ordered_command_strikes_critically_by_its_own_chance(string effect, double roll, bool critical)
    {
        if (!Ready) return;
        int Hits(double at)
        {
            var s = World(effect, 1, [Still(206, 200, Big, level: 1)], [Warriors]);
            s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
            Run(s, 1, 4);
            foreach (var m in Minions(s)) { Set(m, "FreeAt", 1000.0); Set(m, "Hit", null); }
            var warrior = Minions(s, "SkeletonWarrior")[0];
            if (effect.Contains("Storm")) Set(warrior, "Life", 0);
            else s.FreezeMonster(0, 20);
            int before = Lost(s, 0);
            (s.CombatRandom, s.AilmentRandom) = (new ItemWorldPoe2.Always(at), new Random(1));
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.FurtherSkillId(0), s.MonsterId(0), 206, 200), 4);
            s.Handle(Convert.FromHexString("01AC00"), 4.05);
            for (double t = 4; t < 7.9; t += 1 / 30.0)
            {
                foreach (var m in Minions(s)) Set(m, "Hit", null);
                Run(s, t, t + 1 / 30.0);
            }
            return Lost(s, 0) - before;
        }
        int plain = Hits(0.9999), rolled = Hits(roll);
        Assert.True(plain > 0);
        if (critical) Assert.True(rolled > plain * 1.2, $"{rolled} {plain}");
        else Assert.Equal(plain, rolled);
    }

    // A Command that is a spell has its own critical chance: Shattering Roar 12 %, Death Storm 10 %, Ice Armour none; an attack the variety's.
    [Theory]
    [InlineData("SummonSkeletalBrutesPlayer", "ShatteringRoarSkeletalBruteMinion", 12)]
    [InlineData("SummonSkeletalStormMagesPlayer", "DeathStormSkeletonStormMageMinion", 10)]
    [InlineData("SummonSkeletalFrostMagesPlayer", "IceArmourSkeletonMageMinion", 0)]
    [InlineData("SummonSkeletalBrutesPlayer", null, 5)]
    public void A_command_has_its_own_critical_chance(string effect, string? skill, double percent)
    {
        if (!Ready) return;
        bool Criticals(double roll)
        {
            var s = World(effect, 1, [Still(300, 300, Big, level: 1)], []);
            var by = Minions(s)[0];
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
            if (skill is not null) Set(by, "With", Get<Poe2Monster>(by, "Monster").Kit!.Command!.Skill);
            if (skill is not null) Assert.Equal(skill, Get<Poe2MonsterSkills.Skill>(by, "With").Id);
            return (double)Call(s, "AllyCritical", by, 0, 1.0)! > 1;
        }
        if (percent > 0) Assert.True(Criticals(percent / 100 - 0.001));
        Assert.False(Criticals(percent / 100 + 0.001));
    }

    static IReadOnlyDictionary<uint, int> Record(string effect) => InstanceGemsPoe2.Skill(Gem(effect), Gem(effect).Levels[0].GemLevel, 0)!.SkillStats!.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.First().Value);

    // Ice-Tipped Arrows counts what it empowers from its own stat (0x14170e660): without it in the record none.
    [Fact]
    public void Ice_tipped_arrows_record_says_how_many_attacks_it_empowers()
    {
        if (!Ready) return;
        Assert.Equal(4, Record("IceTippedArrowsPlayer")[Protocol.Poe2Build.Stat(0x585b)]);
    }

    // What the client reads in methods many action classes share, from the gem's own data.
    [Theory]
    [InlineData("IceNovaPlayer", "generic_knockback_distance_limit")]
    [InlineData("TempestBellPlayer", "skill_cannot_be_stunned")]
    [InlineData("BladePlungePlayer", "channel_end_duration_as_%_of_use_time")]
    [InlineData("SeismicCryPlayer", "active_skill_area_of_effect_radius")]
    [InlineData("KillingPalmPlayer", "base_melee_dash_range")]
    public void The_record_has_what_shared_methods_read(string effect, string stat)
    {
        if (!Ready) return;
        uint key = GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys[stat]);
        Assert.Contains(stat, Poe2ActionStatReads100.SharedByEffect[effect]);
        Assert.NotEqual(0, Record(effect)[key]);
        // No method of its own reads it: the record had it from nowhere.
        Assert.DoesNotContain(stat, Poe2ActionStatReads100.ByEffect.GetValueOrDefault(effect) ?? []);
    }

    // The finals the client does not make from a record, and the time a leap takes longer the farther it goes.
    [Theory]
    [InlineData("KillingPalmPlayer", 0x4b50, 65)]            // the off hand's dash
    [InlineData("LightningSpearPlayer", 0x1f3c, 1)]          // its projectiles never chain
    [InlineData("LightningSpearPlayer", 0x1f38, 1)]          // nor fork
    [InlineData("DetonatePlayer", 0x6d78, 1)]                // it can ambush
    [InlineData("BonestormPlayer", 0x3de8, 6)]               // its clip lasts six times a step of the channel
    [InlineData("ArcPlayer", 0x1f3c, 0)]
    [InlineData("LeapSlamPlayer", 0x3ea8, 500)]
    [InlineData("MoltenCrashPlayer", 0x3ea8, 300)]
    [InlineData("WyvernDevourPlayer", 0x3ea8, 500)]
    public void The_record_has_the_finals_of_the_gems_own_values(string effect, uint key, int value)
    {
        if (!Ready) return;
        Assert.Equal(value, Record(effect).GetValueOrDefault(Protocol.Poe2Build.Stat(key)));
    }

    // skill_minimum_use_time_ms 500, however fast the attack.
    [Theory]
    [InlineData("EscapeShotPlayer", 0.5)]
    [InlineData("LightningArrowPlayer", 0.1)]
    public void No_use_of_escape_shot_is_shorter_than_half_a_second(string effect, double seconds)
    {
        if (!Ready) return;
        var s = World(effect, 1, [], []);
        double Time(double factor) => (double)Get2(Call(s, "PlayerAttackClock", Slot(), new AttackPoe2(1, 1, 1000, 60, true), new Poe2Gems.Combat(0, 0, []) { ActionTimeMultiplier = factor })!, "Seconds");
        Assert.Equal(seconds, Time(0.1), 2);
        Assert.Equal(1.0, Time(1), 2);
    }
    static object Get2(object of, string property) => of.GetType().GetProperty(property, Any)!.GetValue(of)!;

    // Each skill's record has every one of them once, at the gem's own value.
    [Fact]
    public void Every_shared_read_is_in_its_record_once()
    {
        if (!Ready) return;
        int checkedStats = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && Poe2ActionStatReads100.SharedByEffect.ContainsKey(g.Effect.Id)))
        {
            if (InstanceGemsPoe2.Skill(gem, gem.Levels[0].GemLevel, 0)?.SkillStats is not { } record) continue;
            Assert.Equal(record.Count, record.Select(r => r.Key).Distinct().Count());
            var set = gem.Effect.Sets![0];
            foreach (string stat in Poe2ActionStatReads100.SharedByEffect[gem.Effect.Id].Where(set.Flags.Contains))
            {
                Assert.True(record.Any(r => r.Key == GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys[stat]) && r.Value != 0), $"{gem.Effect.Id} {stat}");
                checkedStats++;
            }
        }
        Assert.True(checkedStats > 100);
    }
}
