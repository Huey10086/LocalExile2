using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The monsters' critical hits on the player: the chance (MonsterVarieties.AttackCrit, or the spell's SpellCritChance)
/// and Monster.ot's bonus of 30 %. Expected numbers by hand.</summary>
public class MonsterCriticalsPoe2Tests
{
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";

    // Always rolls the same.
    sealed class Fixed(double roll) : SteadyRandom(0)
    {
        public override double NextDouble() => roll;
        public override int Next(int max) => (int)(roll * max);
        public override int Next(int min, int max) => min + (int)(roll * (max - min));
    }

    static readonly Dictionary<Poe2DamageType, int> Physical = new() { [Poe2DamageType.Physical] = 100 };
    static readonly Dictionary<string, int> None = [];

    // One zombie beside the player that deals 100, its attacks critical in 5 of 100; "Bolt" is a spell of 7 %, "Orb" one without.
    internal static InstanceSessionPoe2 Session(double roll, string? effect = null)
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000,
            MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var attack = new Poe2Monsters.Attack(100, 100, 2000, 7, 21391, 26777) { Effect = effect };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000),
            monsters: [new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents), variety,
                new Poe2Monsters.LevelStats(2, 20, 10, 10, Accuracy: 100000, Evasion: 0, Armour: 0), attack)], random: new Random(1))
        {
            CombatRules = true, CombatRandom = new Fixed(roll),
            HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Zombie] = new(new("Swing", Physical, None) { Attack = true }, null, Critical: 500) },
                new Dictionary<string, Poe2HitTypes.Hit> { ["Bolt"] = new("Bolt", Physical, None) { Critical = 700 }, ["Orb"] = new("Orb", Physical, None) }),
        };
        session.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static int FirstHit(InstanceSessionPoe2 session)
    {
        int life = session.PlayerLife;
        for (double t = 0; t < 6 && session.PlayerLife == life; t += 0.05) session.Tick(t);
        return life - session.PlayerLife;
    }

    [Theory]
    [InlineData(null, 0.049, 130)]     // the swing: 5 %; 100 x 1.3
    [InlineData(null, 0.051, 100)]
    [InlineData("Bolt", 0.069, 130)]   // the spell's own 7 %, not the zombie's 5 %
    [InlineData("Bolt", 0.071, 100)]
    [InlineData("Orb", 0.0, 100)]      // a spell without a chance never scores one
    public void A_hit_is_critical_at_the_attackers_or_the_spells_chance(string? effect, double roll, int damage) =>
        Assert.Equal(damage, FirstHit(Session(roll, effect)));

    // These rolls in turn, and the last one on.
    sealed class InTurn(params double[] rolls) : Random(0)
    {
        int _next;
        public override double NextDouble() => rolls[Math.Min(_next++, rolls.Length - 1)];
    }

    // A coin's "Enemy Critical Hit Chance against you is Unlucky": both of two rolls have to be one.
    [Theory]
    [InlineData(false, 0.01, 0.9, true)]
    [InlineData(true, 0.01, 0.9, false)]
    [InlineData(true, 0.9, 0.01, false)]
    [InlineData(true, 0.01, 0.01, true)]
    public void Unlucky_critical_hits_need_two_rolls(bool unlucky, double first, double second, bool critical)
    {
        var session = Session(0);
        if (unlucky) session.BonusPlayerStats["critical_chance_vs_self_is_unlucky"] = 1;
        session.CombatRandom = new InTurn(first, second);
        WornStats.Call(session, "MonsterCritical", 0, new Poe2Monsters.Attack(100, 100, 2000, 7, 21391, 26777), 100, 0.0);
        Assert.Equal(critical, session.LastMonsterCritical);
    }

    [Fact]
    public void What_the_player_has_against_critical_hits_counts()
    {
        var attack = new Poe2Monsters.Attack(100, 100, 2000, 7, 21391, 26777);
        var session = Session(0);
        // "Hits have 25% reduced Critical Hit Chance against you": 5 % x 0.75 = 3.75 %.
        session.BonusPlayerStats["base_enemy_critical_strike_chance_+%_against_self"] = -25;
        Assert.Equal(375, session.MonsterCriticalChance(0, attack, 0));
        // "You take no Extra Damage from Critical Hits": it is one, and deals 100.
        session.BonusPlayerStats["self_take_no_extra_damage_from_critical_strikes"] = 1;
        Assert.Equal(100, FirstHit(session));
        Assert.True(session.LastMonsterCritical);
    }

    // "Hits against you have {0}% reduced Critical Damage Bonus": the bonus of 30 % is lowered by the share, never below none.
    [Theory]
    [InlineData(20, 124)]
    [InlineData(50, 115)]
    [InlineData(150, 100)]
    public void Reduced_critical_damage_bonus_against_the_player(int reduced, int damage)
    {
        var session = Session(0);
        session.BonusPlayerStats["base_self_critical_strike_multiplier_-%"] = reduced;
        Assert.Equal(damage, FirstHit(session));
        var plain = Session(0.5);
        plain.BonusPlayerStats["base_self_critical_strike_multiplier_-%"] = reduced;
        Assert.Equal(100, FirstHit(plain));
    }

    // "Hits against you have 40% reduced Critical Damage Bonus": 30 % x 0.6 = 18 %; from 100 % on there is none.
    [Theory]
    [InlineData(40, 118)]
    [InlineData(100, 100)]
    [InlineData(130, 100)]
    public void A_reduced_bonus_against_the_player_counts(int reduced, int damage)
    {
        var session = Session(0);
        session.BonusPlayerStats["base_self_critical_strike_multiplier_-%"] = reduced;
        Assert.Equal(damage, FirstHit(session));
        Assert.True(session.LastMonsterCritical);
    }

    [Fact]
    public void Switched_off_no_monster_scores_one()
    {
        var session = Session(0);
        session.MonsterCriticals = false;
        Assert.Equal(100, FirstHit(session));
    }

    // The client's tables, build 27491293: AttackCrit of two varieties and the crone's nova.
    [Fact]
    public void The_data_has_the_chances()
    {
        if (!PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100) return;
        var hits = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        Assert.Equal(500, hits.CriticalChance("Metadata/Monsters/Act2/ForsakenSon", ranged: false));
        Assert.Equal(1000, hits.CriticalChance("Metadata/Monsters/Conquerors/Bosses/ShakariConquerorsBoss", ranged: false));
        Assert.Equal(700, hits.CriticalChance("Metadata/Monsters/Act2/ForsakenSon", ranged: false, "GSCarrionCroneIceNova"));
    }
}
