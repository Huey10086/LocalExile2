using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a rare monster's modifiers do to its hits on the player (Agents/docs/poe2-damage-order.md, "What a monster's modifiers
/// do"). The monster's attack is 100 physical before its modifiers, the player has 1000 life and no defences; the numbers are worked out by
/// hand.</summary>
public class MonsterHitModifiersPoe2Tests
{
    const string Brute = "Metadata/Monsters/Test/Brute";

    static readonly Poe2Buffs Buffs = new([.. new[] { "chilled", "shocked", "ignited", "poison", "bleeding", "frozen" }
        .Select((id, i) => new Poe2Buffs.Buff(id, 500 + i, false, null, 0, false, []))]);

    sealed class Fixed(double value) : Random(1) { public override double NextDouble() => value; }

    static InstanceSessionPoe2 World(bool on, int fireResistance, params (string Stat, int Value)[] mods)
    {
        var variety = new Poe2Monsters.Variety(Brute, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 7);
        var m = Poe2MonsterRarity.With(new Poe2Monster(Brute, 1736, 1, new MonsterObjectPoe2(205, 200, 1000, MonsterObjectPoe2.BaseComponents), variety,
            new Poe2Monsters.LevelStats(1, 15, 5, 10, 500, 10, 10), new Poe2Monsters.Attack(100, 100, 1000, 7, 21391, 26777)),
            new(MonsterRarity.Rare, [], [], mods.ToDictionary(x => x.Stat, x => x.Value)));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000), monsters: [m], random: new Random(1),
            passives: fireResistance > 0 ? [1000] : null,
            passiveNodes: new(new Dictionary<ushort, Poe2Passives.Node> { [1000] = new(1000, "test", "Test", [("base_fire_damage_resistance_%", 0, fireResistance)]) }))
        {
            CombatRules = true, PlayerAilments = true, StunMessages = true, Buffs = Buffs, MonsterHitModifiers = on,
            AilmentRandom = new Fixed(0.999), StunRandom = new Fixed(0.4),       // nothing that is not certain
            HitTypes = new([(30, 15)], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Brute] = new(Poe2HitTypes.Physical, null) }),
        };
        s.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static Poe2Monster Monster(InstanceSessionPoe2 s) => ((IReadOnlyList<Poe2Monster>)typeof(InstanceSessionPoe2)
        .GetField("_monsters", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[0];

    // The monster's own attack on the player: what reaches it, and its ailments and stun.
    static int Hit(InstanceSessionPoe2 s, int? rolled = null)
    {
        var attack = Monster(s).Attack!;
        int damage = (int)WornStats.Call(s, "PlayerHitTaken", 0, attack, rolled ?? attack.MaximumDamage, 1.0)!;
        WornStats.Call(s, "AilmentsOnPlayer", 1.0);
        WornStats.Call(s, "StunPlayer", 0, damage, attack, 1.0);
        return damage;
    }

    // 100 with 40 % as extra fire is 140: 100 physical and 40 fire. With 40 % as cold too 180: 100, 40, 40. A hit that is half fire itself:
    // of the 100 before 50 and 50, with 40 more fire 50 and 90.
    [Fact]
    public void Extra_damage_of_a_type_is_of_that_type()
    {
        var gained = Poe2HitTypes.Physical with { Gained = [(Poe2DamageType.Fire, 40)] };
        Assert.Equal([(Poe2DamageType.Physical, 100), (Poe2DamageType.Fire, 40)], gained.Split(140));
        gained = gained with { Gained = [(Poe2DamageType.Fire, 40), (Poe2DamageType.Cold, 40)] };
        Assert.Equal([(Poe2DamageType.Physical, 100), (Poe2DamageType.Fire, 40), (Poe2DamageType.Cold, 40)], gained.Split(180));
        gained = new(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 50, [Poe2DamageType.Fire] = 50 }, new Dictionary<string, int>())
            { Gained = [(Poe2DamageType.Fire, 40)] };
        Assert.Equal([(Poe2DamageType.Physical, 50), (Poe2DamageType.Fire, 90)], gained.Split(140));
    }

    // 75 % fire resistance leaves 10 of the 40: 110. As one physical number it was 140.
    [Theory]
    [InlineData(true, 0, 140)]
    [InlineData(true, 75, 110)]
    [InlineData(false, 75, 140)]
    public void Of_the_Inferno_meets_the_players_fire_resistance(bool on, int resistance, int taken) =>
        Assert.Equal(taken, Hit(World(on, resistance, ("non_skill_base_all_damage_%_to_gain_as_fire", 40))));

    // A physical hit of 100 with "Hits always Ignite" and "All Damage ... Contributes to ... Ignite Magnitudes": 20 % of 100 a second, 20.
    // Without the second there is no fire to ignite with.
    [Theory]
    [InlineData(true, true, 20)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void Of_igniting_burns_with_all_damage(bool on, bool all, double perSecond)
    {
        var s = World(on, 0, ("always_ignite", 1), ("all_damage_can_ignite", all ? 1 : 0));
        Assert.Equal(100, Hit(s));
        Assert.Equal(perSecond, s.PlayerDots(1).GetValueOrDefault("ignite"), 6);
    }

    // The shock is 20 % more damage taken. A chill is the damage against half the life, 500: 100 slow by 20 %, 15 by 3 %, but "at least 10%".
    [Fact]
    public void Shock_and_chill_come_from_all_damage()
    {
        var s = World(true, 0, ("always_shock", 1), ("all_damage_can_shock", 1));
        Hit(s);
        Assert.Equal(0.2, s.PlayerShock(1), 6);
        s = World(true, 0, ("always_shock", 1));                          // no lightning: no shock
        Hit(s);
        Assert.Equal(0, s.PlayerShock(1), 6);
        s = World(true, 0, ("all_damage_can_chill", 1), ("chill_minimum_slow_%", 10));
        Hit(s);
        Assert.Equal(20, s.PlayerChill(1), 6);
        s = World(true, 0, ("all_damage_can_chill", 1), ("chill_minimum_slow_%", 10));
        Hit(s, 15);
        Assert.Equal(10, s.PlayerChill(1), 6);
        s = World(true, 0, ("chill_minimum_slow_%", 10));                 // no cold: no chill
        Hit(s);
        Assert.Equal(0, s.PlayerChill(1), 6);
    }

    [Theory]
    [InlineData("global_poison_on_hit", "poison")]
    [InlineData("global_bleed_on_hit", "bleeding")]
    public void Poison_and_bleeding_on_every_hit(string stat, string dot)
    {
        var s = World(true, 0, (stat, 1));
        Hit(s);
        Assert.True(s.PlayerDots(1).GetValueOrDefault(dot) > 0);
        s = World(false, 0, (stat, 1));
        Hit(s);
        Assert.False(s.PlayerDots(1).ContainsKey(dot));
    }

    // 100 physical melee: x 2 x 1.33 = 266 of 1000, a light stun at 26.6 %; with 100 % increased Stun Buildup 532, 53.2 %. The roll is 40.
    [Theory]
    [InlineData(0, false)]
    [InlineData(100, true)]
    public void Increased_stun_buildup_doubles_its_stun(int increased, bool stuns)
    {
        var s = World(true, 0, ("hit_damage_stun_multiplier_+%", increased));
        s.LightStunScale = false;      // (the chance as it is counted here, without the game's 44 %)
        Hit(s);
        Assert.Equal(stuns, WornStats.Call(s, "PlayerStunBlocks", 1.1));
    }

    // Accuracy 500, "200% increased": 1500.
    [Fact]
    public void Increased_accuracy_counts()
    {
        Assert.Equal(1500, World(true, 0, ("accuracy_rating_+%", 200)).MonsterAccuracy(0, 1));
        Assert.Equal(500, World(false, 0, ("accuracy_rating_+%", 200)).MonsterAccuracy(0, 1));
    }
}
