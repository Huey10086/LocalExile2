using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a hit does to the player's pools by the client's own help texts (KeywordPopups rows 5, 72, 90, 253), and
/// that a monster's area skill, its death blast and a boss's move hit with their own damage types.</summary>
public class DefencesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> Skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    const string Brute = "Metadata/Monsters/Test/Brute", Blast = "TestBlast", Zombie = "Metadata/Monsters/FungusZombie/FungusZombieMedium";
    static readonly Poe2Items.ItemType Shield = new("Metadata/Items/Armours/Shields/Test", 2492, "Test Shield", 0x01020304, 2, 3, 1, 1,
        ["Base", "Mods", "Armour"], ItemClass: 26, Armour: new(0, 0, 0), ClassName: "Shield", Block: 100);

    static Poe2HitTypes.Hit Hit(params (Poe2DamageType Type, int Share)[] types) =>
        new("Test", types.ToDictionary(t => t.Type, t => t.Share), new Dictionary<string, int>());

    static readonly Poe2Buffs Buffs = new([new("chilled", 1, false, 3, 1, true, ["action_speed_+%_final_from_chill"])]);

    // The player at (200, 200), a monster beside it for each swing time (ms), which hits after half of it.
    static InstanceSessionPoe2 Fight(int damage, Poe2HitTypes.Hit hit, uint life, uint shield, int[]? swings = null, bool block = false,
        string? keystone = null, params (string Stat, int Value)[] worn)
    {
        var monsters = (swings ?? [2000]).Select(swing => new Poe2Monster(Brute, 1736, 2,
            new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            new Poe2Monsters.Variety(Brute, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: swing, MaximumAttackDistance: 7,
                MovementSpeed: 7, MaxAgroRange: 40), null, new Poe2Monsters.Attack(damage, damage, swing, 7, 21391, 26777))).ToList();
        List<(string, uint, int)> passive = [];
        if (block) passive.Add(("additional_maximum_block_%", 0, 50));
        if (keystone is not null) passive.Add((keystone, 0, 1));
        passive.AddRange(worn.Select(w => (w.Stat, 0u, w.Value)));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life, EnergyShield: shield, Skills: Skills),
            monsters: monsters, random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Shield.Id] = Shield },
            items: block ? [new SavedItem(4, 0, 0, Shield.Hash, 1)] : [], passives: passive.Count > 0 ? [1000] : null,
            passiveNodes: new(new Dictionary<ushort, Poe2Passives.Node> { [1000] = new(1000, "test", "Test", [.. passive]) }))
        {
            CombatRules = true, PlayerAilments = true, StunMessages = true, Buffs = Buffs, AilmentRandom = new Random(5),
            HitTypes = new([(30, 15)], new Dictionary<string, Poe2HitTypes.VarietyHits> { [Brute] = new(hit, null) }),
        };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<byte[]>();
        for (double t = from; t <= to + 1e-9; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    [Theory]
    [InlineData(100, 40, 100)]   // 20 chaos takes 40, 20 other takes 20
    [InlineData(50, 0, 90)]      // the chaos takes 40, the other damage the last 10
    [InlineData(30, 0, 75)]      // the chaos alone empties it: 15 of its 20 absorbed
    [InlineData(0, 0, 60)]
    public void Chaos_damage_removes_twice_its_value_from_the_energy_shield(uint shield, int shieldAfter, int lifeAfter)
    {
        var s = Fight(40, Hit((Poe2DamageType.Chaos, 50), (Poe2DamageType.Physical, 50)), 100, shield);
        Run(s, 0, 1.2);
        Assert.Equal((shieldAfter, lifeAfter), (s.PlayerEnergyShield, s.PlayerLife));
    }

    // By hand, 1200 armour against a hit of 800, half physical, half lightning, that always shocks and bleeds. First: 400 x (1 - 1200 /
    // (1200 + 10 x 400)) = 307.7, and 400: 708. Then the shock's 20 % on what the armour left (KeywordPopups Premitigation: damage taken
    // comes after the mitigation): 308 x 1.2 + 400 x 1.2 = 370 + 480 = 850, not 864 as from a hit of 960 before the armour. The
    // bleeding stays 30 % of the 400 before the defences, 120 a second, and takes the shock while it lasts: 144.
    [Fact]
    public void A_shock_raises_what_the_armour_left_and_not_the_base_of_a_bleeding()
    {
        var hit = new Poe2HitTypes.Hit("Test", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 50, [Poe2DamageType.Lightning] = 50 },
            new Dictionary<string, int> { ["shock_chance_+%"] = 1_000_000, ["base_chance_to_inflict_bleeding_%"] = 100 });
        var s = Fight(800, hit, 9000, 0, worn: ("base_physical_damage_reduction_rating", 1200));
        var losses = new List<int>();
        int life = s.PlayerLife;
        double bled = 0;
        for (double t = 0; t < 3.2; t += 0.01)
        {
            s.Tick(t);
            int lost = life - s.PlayerLife;
            if (lost > 300) losses.Add(lost);
            else if (losses.Count == 1 && t < 2.5) bled += lost;
            life = s.PlayerLife;
        }
        Assert.Equal([708, 850], losses.Select(l => l == 709 || l == 851 ? l - 1 : l));
        Assert.Equal(120, s.PlayerDots(3.2)["bleeding"], 6);
        Assert.InRange(bled / 144, 1.2, 1.6);       // the 1.5 seconds and less, in ticks
    }

    // By hand, a cold hit of 1000 on 5000 life (a threshold of 2500) and 75 % cold resistance: the chill by the 1000 before it, 40 %
    // (by the 250 left it were 10 % and none at all, the least being 30); the freeze by the 250 left: 250 x 2 / 5000 = 10 %.
    [Fact]
    public void A_chill_on_the_player_counts_the_damage_before_the_resistance_and_a_freeze_what_it_left()
    {
        var s = Fight(1000, Hit((Poe2DamageType.Cold, 100)), 5000, 0, worn: ("base_cold_damage_resistance_%", 75));
        Run(s, 0, 1.2);
        Assert.Equal(4750, s.PlayerLife);
        Assert.Equal(40, s.PlayerChill(1.2), 6);
        Assert.Equal(0.1, s.PlayerFreezeShare, 6);
    }

    // Official, 28 Dec, 1.0.1: 76 cold damage on a threshold of 101 slowed by 75, more than the 50 a monster's chill stops at.
    [Fact]
    public void A_chill_on_the_player_does_not_stop_at_50()
    {
        var s = Fight(1880, Hit((Poe2DamageType.Cold, 100)), 5000, 0, worn: ("base_cold_damage_resistance_%", 75));   // 1880 of 2500: 75.2
        Run(s, 0, 1.2);
        Assert.Equal(75, s.PlayerChill(1.2), 6);
    }

    [Fact]
    public void A_pause_takes_nothing_off_the_players_freeze_bar()
    {
        double After(double paused)
        {
            var s = Fight(1000, Hit((Poe2DamageType.Cold, 100)), 5000, 0, worn: ("base_cold_damage_resistance_%", 75));
            Run(s, 0, 1.2);
            Assert.Equal(0.1, s.PlayerFreezeShare, 6);
            if (paused > 0) PauseTimersPoe2Tests.Pause(s, 1.2, 1.2 + paused);
            Run(s, 1.2 + paused, 3.5 + paused);          // the second hit
            return s.PlayerFreezeShare;
        }
        Assert.True(After(0) > 0.15, $"{After(0)}");
        Assert.Equal(After(0), After(60), 3);
    }

    [Theory]
    [InlineData(Poe2DamageType.Chaos, 2)]
    [InlineData(Poe2DamageType.Fire, 1)]
    public void Chaos_ground_removes_twice_its_damage_from_the_energy_shield(Poe2DamageType type, int times)
    {
        var s = Fight(1, Hit((Poe2DamageType.Physical, 100)), 100, 100, [100_000]);
        s.GroundEffectsEnabled = true;
        s.LayGround(new GroundSpecPoe2("CausticCloud", 0, (200, 200), 10, 60, Hostile: true, Dot: [(type, 10)]), 0);
        Run(s, 0, 2.1);
        Assert.Equal(100, s.PlayerLife);
        Assert.InRange(100 - s.PlayerEnergyShield, 17 * times, 21 * times);
    }

    [Fact]
    public void Damage_that_takes_only_life_does_not_put_off_the_recharge()
    {
        // A hit of 40 every 2 s from 1 s on: the first empties the shield, so it recharges from 5 s on.
        var s = Fight(40, Hit((Poe2DamageType.Physical, 100)), 5000, 20);
        Run(s, 0, 4.9);
        Assert.Equal(0, s.PlayerEnergyShield);
        Run(s, 4.95, 6.9);
        Assert.InRange(s.PlayerEnergyShield, 3, 5);      // 12.5 % of 20 a second
        Run(s, 6.95, 7.2);
        Assert.InRange(s.PlayerEnergyShield, 0, 1);      // the hit at 7 s takes it again
    }

    [Fact]
    public void Eternal_Youths_life_recharge_is_put_off_by_the_loss_of_life()
    {
        var s = Fight(40, Hit((Poe2DamageType.Physical, 100)), 5000, 0, keystone: Poe2PassiveStats.EternalYouth);
        Run(s, 0, 6.9);
        Assert.Equal(5000 - 3 * 40, s.PlayerLife);
    }

    [Fact]
    public void A_blocked_hit_still_stuns_and_a_stunned_player_does_not_block()
    {
        // Two monsters, their hits 0.1 s apart. The first is blocked: no damage, its stun.
        var s = Fight(30, Hit((Poe2DamageType.Physical, 100)), 100, 0, [2000, 2200], block: true);
        int life = s.PlayerLife;
        Run(s, 0, 1.05);
        Assert.Equal(life, s.PlayerLife);
        Assert.True(s.PlayerStunned(1.05));        Run(s, 1.1, 1.45);
        Assert.Equal(life - 30, s.PlayerLife);
    }

    [Fact]
    public void A_blocked_hit_too_small_to_stun_does_nothing()
    {
        var s = Fight(3, Hit((Poe2DamageType.Physical, 100)), 100, 0, block: true);
        int life = s.PlayerLife;
        Run(s, 0, 1.2);
        Assert.Equal(life, s.PlayerLife);
        Assert.False(s.PlayerStunned(1.05));    }

    // ---- The skill's own damage types ---------------------------------------------------------------------------------

    static Poe2HitTypes Types(params string[] chaosSkills) => new([(30, 15)], new Dictionary<string, Poe2HitTypes.VarietyHits>(),
        chaosSkills.ToDictionary(e => e, _ => Hit((Poe2DamageType.Chaos, 100))));

    // C→S 0x1a5: the weapon attack (the punch, 0x102) on object 0x1001 at its cell (205, 200).
    static readonly byte[] Punch = Convert.FromHexString("01A500000001020400FF08000010010000" + "00CD" + "000000C8");

    [Theory]
    [InlineData(false, 40)]
    [InlineData(true, 80)]
    public void A_death_blast_hits_with_its_skills_damage_types(bool chaos, int lost)
    {
        var kit = new MonsterKit(Zombie, false, null, false, false, 0, [], [new MonsterDeathEffect(Blast, 0x104, 20, (40, 40), null)], [], null, null);
        var zombie = new Poe2Monster(Zombie, 260, 2, new MonsterObjectPoe2(205, 200, 1, MonsterObjectPoe2.BaseComponents)) { Kit = kit };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, EnergyShield: 100, Skills: Skills),
            monsters: [zombie], random: new Random(1)) { CombatRules = true, MonsterSkillsEnabled = true, HitTypes = chaos ? Types(Blast) : Types() };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        s.Handle(Punch, 0);
        s.Handle(InstanceCombatPoe2Tests.Release, 0);
        Run(s, 0.05, 3);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal((100 - lost, 100), (s.PlayerEnergyShield, s.PlayerLife));
    }

    [Fact]
    public void A_bosss_move_hits_with_its_skills_damage_types()
    {
        const string boss = "Metadata/Monsters/Test/Boss";
            int Lost(BossMovePoe2 move, params string[] chaos)
        {
            var table = Poe2Bosses.Parse($$"""
                {"bosses":[{"id":"{{boss}}","row":1,"name":"Boss","areas":[{"area":"G1_1","level":5}],"killFlag":null,"bar":true,"skills":[
                 {"effect":1,"id":"Melee","active":"melee","castMs":1000,"levels":[[1,500,600]]},
                 {"effect":2,"id":"Slam","active":"slam","castMs":1000,"levels":[[1,501,601]]}]}]}
                """);
            string[] states = ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"];
            var v = new Poe2Monsters.Variety(boss, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
                AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
            var level = new Poe2Monsters.LevelStats(5, 40, 60, 10, 0, 0, 0);
            var attack = Poe2Monsters.AttackOf(v, level)!;
            var monster = new Poe2Monster(boss, 1, 5, new MonsterObjectPoe2(212, 200, 100_000, v.Components, SharedStates: states,
                Skills: Poe2Bosses.SkillsFor(table.Find(boss)!, 5, attack)), v, level, attack);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, EnergyShield: 100_000, Skills: Skills),
                monsters: [monster], random: new Random(3)) { BossTable = table, CombatRules = true, HitTypes = Types(chaos) };
            s.OverrideBoss(boss, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 1000 }] }] });
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            Run(s, 0, 4);
            Assert.Equal(100, s.PlayerLife);
            return 100_000 - s.PlayerEnergyShield;
        }
        var circle = BossMovePoe2.Circle("Slam", 20, 0.5);
        int plain = Lost(circle);
        Assert.True(plain > 0);
        Assert.Equal(2 * plain, Lost(circle, "Slam"));
        Assert.Equal(2 * plain, Lost(circle with { HitEffect = "SlamPart" }, "SlamPart"));
        Assert.Equal(plain, Lost(circle, "Melee"));                              // another skill's types are not the move's

        // A shot in the air when the move is over still has them.
        var shot = BossMovePoe2.Projectile("Slam", speedCells: 20);
        int shotPlain = Lost(shot);
        Assert.True(shotPlain > 0);
        Assert.Equal(2 * shotPlain, Lost(shot, "Slam"));

        // A script's own hits: scheduled ones, and a part's.
        BossMovePoe2 Scripted(string? part) => new("Script")
        {
            Effect = "Slam", MaxCells = 60, Shape = BossShape.Custom,
            Use = (b, cast) =>
            {
                IEnumerable<byte[]> Hits() { b.Schedule(cast.HitAt, t => b.HitCircle((200, 200), 5, (50, 50), t)); return []; }
                return part is null ? Hits() : b.HitAs(part, Hits);
            },
        };
        Assert.Equal(50, Lost(Scripted(null)));
        Assert.Equal(100, Lost(Scripted(null), "Slam"));
        Assert.Equal(100, Lost(Scripted("SlamPart"), "SlamPart"));
    }

    [Fact]
    public void The_hit_types_file_gives_each_skills_hit_with_the_varietys_mods()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {"levels":[{"level":1,"poise":40,"ailment":20}],
                 "varieties":{"A":{"poise":0,"melee":{"effect":"Bite","types":{"physical":100},"stats":{"global_poison_on_hit":1}},"mods":{"global_poison_on_hit":1}}},
                 "effects":{"Spit":{"types":{"chaos":100},"stats":{"base_chance_to_poison_on_hit_%":20}}}}
                """);
            var types = Poe2HitTypes.Load(path);
            Assert.Equal([Poe2DamageType.Physical], types.HitOf("A", ranged: false).Types.Keys);
            Assert.Equal([Poe2DamageType.Physical], types.HitOf("A", false, "Unknown").Types.Keys);
            var spit = types.HitOf("A", false, "Spit");
            Assert.Equal([Poe2DamageType.Chaos], spit.Types.Keys);
            Assert.Equal((1, 20), (spit.Stats["global_poison_on_hit"], spit.Stats["base_chance_to_poison_on_hit_%"]));
            Assert.Equal([Poe2DamageType.Chaos], types.HitOf("B", false, "Spit").Types.Keys);
        }
        finally { File.Delete(path); }
    }

    // ---- Leech --------------------------------------------------------------------------------------------------------

    const ushort LeechMod = 1835;
    static Poe2Items.ItemType Sword(int attackMs) => new("Metadata/Items/Weapons/TestSword", 1, "Test Sword", 0x0A0B0C0D, 2, 4, 1, 1, ["Base", "Mods"],
        ItemClass: 12, Weapon: new(100, 100, attackMs, 13, 0), Attack: new(400, 400), Wieldable: 5, ClassName: "One Hand Sword",
        Implicits: [new("SwordImplicitLocalLifeLeech1", LeechMod, [new("local_life_leech_from_physical_damage_permyriad", 800, 1200)])]);

    static readonly byte[] Strike = Convert.FromHexString($"01A500{Poe2StartingSkills.WeaponAttackId:X8}0400FF08000010010000" + "00CD" + "000000C8");

    // A player with part of its life burned off and the leeching sword in its main hand, beside a monster that does nothing.
    static InstanceSessionPoe2 Leeching(int attackMs = 800, bool worn = true, int passive = 0, int resistance = 0, int rareResistance = 0,
        MonsterRarity rarity = MonsterRarity.Normal)
    {
        var sword = Sword(attackMs);
        var stats = new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0, resistance, rareResistance);
        var target = new Poe2Monster(Brute, 1736, 2, new MonsterObjectPoe2(205, 200, 100_000, MonsterObjectPoe2.BaseComponents), LevelStats: stats)
            { Rolled = new(rarity, [], [], new Dictionary<string, int>()) };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000,
            Skills: worn ? Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior), sword) : Skills), monsters: [target],
            random: new Random(1), itemTypes: new Dictionary<string, Poe2Items.ItemType> { [sword.Id] = sword },
            items: worn ? [new SavedItem(3, 0, 0, sword.Hash, 1, Implicits: [new(LeechMod, [1000])])] : [], passives: [1000],
            passiveNodes: new(new Dictionary<ushort, Poe2Passives.Node> { [1000] = new(1000, "test", "Test",
                [("critical_strike_chance_+%", 0, -100), ("base_maximum_life", 0, 5000),
                 ("base_life_leech_from_physical_attack_damage_permyriad", 0, passive)]) }))
        { CombatRules = true, GroundEffectsEnabled = true, CombatRandom = new Random(1) };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        s.LayGround(new GroundSpecPoe2("BurningGround", 0, (200, 200), 10, 1, Hostile: true, Dot: [(Poe2DamageType.Physical, 600)]), 0);
        Run(s, 0, 2);
        return s;
    }

    // One strike: what it dealt and what is to be leeched right after it.
    static (int Dealt, double Leech, double At) One(InstanceSessionPoe2 s, bool punch = false)
    {
        int before = s.MonsterLife(0);
        s.Handle(punch ? Punch : Strike, 2.05);
        s.Handle(InstanceCombatPoe2Tests.Release, 2.05);
        for (double t = 2.06; t < 5; t += 0.01)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < before) return (before - s.MonsterLife(0), s.LeechLeft.Life, t);
        }
        throw new InvalidOperationException("nothing was hit");
    }

    [Fact]
    public void A_weapons_own_leech_and_the_passives_give_their_share_of_the_hit()
    {
        Assert.Equal(0, One(Leeching(worn: false), punch: true).Leech);
        var sword = One(Leeching());
        Assert.Equal(sword.Dealt * 0.10, sword.Leech, 0);
        var both = One(Leeching(passive: 500));
        Assert.Equal(both.Dealt * 0.15, both.Leech, 0);
        Assert.InRange(sword.Leech, 9, 13);      // the sword's own 100
        var fist = One(Leeching(worn: false, passive: 10_000), punch: true);
        Assert.Equal(fist.Dealt, fist.Leech, 6);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 0.5)]
    [InlineData(MonsterRarity.Magic, 0.5)]
    [InlineData(MonsterRarity.Rare, 0.2)]
    [InlineData(MonsterRarity.Unique, 0.2)]
    public void A_monsters_leech_resistance_reduces_the_leech(MonsterRarity rarity, double left)
    {
        var hit = One(Leeching(passive: 9000, resistance: 5000, rareResistance: 8000, rarity: rarity));
        Assert.Equal(hit.Dealt * left, hit.Leech, 0);
    }

    [Fact]
    public void A_leech_gives_its_amount_over_one_second()
    {
        var s = Leeching(passive: 9000);
        int life = s.PlayerLife;
        var (dealt, _, at) = One(s);
        Run(s, at + 0.05, at + 0.5);
        Assert.InRange(s.PlayerLife - life, 0.4 * dealt, 0.6 * dealt);
        Run(s, at + 0.55, at + 1.1);
        Assert.InRange(s.PlayerLife - life, dealt - 1, dealt);
        Assert.Equal(0, s.LeechLeft.Life);
    }

    [Fact]
    public void Only_one_leech_recovers_life_at_a_time()
    {
        // Strikes of 100 every 0.25 s, held for 3 s: 10 % of each over a second, one of them at a time.
        var s = Leeching(attackMs: 250);
        int life = s.PlayerLife, target = s.MonsterLife(0);
        s.Handle(Strike, 2.05);
        Run(s, 2.1, 5.1);
        s.Handle(InstanceCombatPoe2Tests.Release, 5.1);
        Assert.True(target - s.MonsterLife(0) >= 800, $"only {target - s.MonsterLife(0)} dealt");
        Assert.InRange(s.PlayerLife - life, 22, 32);
    }
}
