using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 monsters chasing and hitting the player, and the player's death (PORTING-POE2.md, wave 23).</summary>
public class MonsterAiPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    const uint Zombie = 0x1001;

    // The player (life 58) at (200, 200), one zombie at (x, 200): aggro range 40 cells, 7 cells/s, reach 7 (+2), a
    // swing of 2 s that deals damage..damage.
    static InstanceSessionPoe2 InWorld(int x, int damage = 10, int aggro = 40, uint energyShield = 0)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: aggro);
        var attack = new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(x, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, EnergyShield: energyShield,
            Skills: WarriorSkills), monsters: [zombie], random: new Random(1));
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);    // the monsters act from time 0
        return session;
    }

    [Fact]
    public void The_energy_shield_takes_a_hit_before_life()
    {
        var session = InWorld(205, damage: 14, energyShield: 10);
        session.Tick(0);

        var hit = session.Tick(1);

        Assert.Equal([ZombieHit, InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 0, InstanceCombatPoe2.EnergyShieldPool),
            InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 54)], hit);
        Assert.Equal((0, 54), (session.PlayerEnergyShield, session.PlayerLife));
    }

    // The zombie's n-th action: each carries its own sequence (InstanceSessionPoe2.ActionSequence).
    static byte[] Swing(int x, int n = 1) => InstanceSessionPoe2.Decided(Zombie, InstanceSkillsPoe2.ActionStarted(Zombie, x, 200, 200, 200, ActorSkillsPoe2.FirstSkillId,
        InstanceSessionPoe2.AttackOrderFlags, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.ActionSequence(2 * n - 1), InstanceSessionPoe2.OrderLast));      // (each order counts two on)

    /// <summary>A melee swing at the player: its order (0x1c8) and its begin (0x1ca), nothing else (the action hit goes with the damage unless
    /// InstanceSessionPoe2.MonsterHitSync); the action returned.</summary>
    internal static byte[] SwingAtPlayer(IReadOnlyList<byte[]> sent)
    {
        Assert.Equal(2, sent.Count);
        Assert.Equal(InstanceSessionPoe2.OrderBegins(BinaryPrimitives.ReadUInt32BigEndian(sent[0].AsSpan(2)), inItsFrame: true), sent[1]);
        return sent[0];
    }

    // The zombie's melee hit on the player at (205, 200): its action hit, applied at once (no sequence).
    static readonly byte[] ZombieHit = InstanceSkillsPoe2.ActionHit(Zombie, InstanceSessionPoe2.DefaultPlayerId,
        InstanceSkillsPoe2.MeleeHitFlags, InstanceSkillsPoe2.HitAngle(-5, 0),
        // With the animation clock the melee hit carries its swing's action sequence (kind 0x11, PoE1's 0x1af kind 3): the
        // zombie's first action.
        sequence: Poe2AnimationClips.Enabled ? InstanceSessionPoe2.ActionSequence(1) : null);

    [Fact]
    public void A_melee_hit_on_the_player_sends_its_action_hit_before_the_damage()
    {
        var session = InWorld(205);
        session.Tick(0);

        // The action hit plays the hit's sound and flinch on the player (live 2026-11-30: without it, none).
        Assert.Equal([ZombieHit, InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 48)], session.Tick(1));
    }

    [Fact]
    public void A_monster_out_of_its_aggro_range_stays_put()
    {
        var session = InWorld(260);

        Assert.Empty(session.Tick(0));
        Assert.Empty(session.Tick(5));
    }

    [Fact]
    public void A_swing_hits_at_its_contact_when_the_data_has_one()
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieAxe", 1735,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2505, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40,
            AttackLevels: [[1, 21391, 26777]], ContactMs: 600);
        var attack = Poe2Monsters.AttackOf(variety, new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0))!;
        Assert.Equal(600, attack.ContactMs);
        var zombie = new Poe2Monster(variety.Id, 1735, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            monsters: [zombie], random: new Random(1));
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);

        session.Tick(0);                                          // the swing starts
        Assert.DoesNotContain(session.Tick(0.59), m => m[0] == 0x01 && m[1] == 0xcf);
        Assert.Contains(session.Tick(0.61), m => m[0] == 0x01 && m[1] == 0xcf);   // the hit: 0x1cf on the player
        Assert.Equal(0, Poe2Monsters.AttackOf(variety with { ContactMs = 3000 }, new Poe2Monsters.LevelStats(2, 20, 10, 10, 0, 0, 0))!.ContactMs);
    }

    [Fact]
    public void A_monster_in_range_walks_to_the_edge_of_its_reach()
    {
        var session = InWorld(230);
        session.ChaseByOrder = false;

        var chase = session.Tick(0);

        // 30 cells away, reach 9: it stops 8 cells from the player, 22 cells at 7 cells/s; it walks west from its cell.
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(Zombie, -180, 0, 230, 200), chase.Single());
        Assert.Equal((219, 200), session.MonsterCell(0, 11.0 / 7));
        // Still walking to the same place: the move again from where the estimate is (a correction for the client; 15 cells are left, 163 × 0.092).
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(Zombie, -163, 0, 223, 200), session.Tick(1).Single());
        Assert.Empty(session.Tick(1.1));   // not before the next correction is due
    }

    [Fact]
    public void In_reach_it_swings_and_its_hit_takes_the_players_life()
    {
        var session = InWorld(205);
        session.ChaseByOrder = true;

        Assert.Equal(Swing(205), SwingAtPlayer(session.Tick(0)));
        Assert.Empty(session.Tick(0.9));
        Assert.Equal([ZombieHit, InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 48)], session.Tick(1));
        Assert.Equal(48, session.PlayerLife);
        Assert.Empty(session.Tick(1.9));   // the swing lasts 2 s
        Assert.Equal(Swing(205, 2), SwingAtPlayer(session.Tick(2)));
    }

    [Fact]
    public void At_zero_life_the_player_is_dead_and_the_monsters_stop()
    {
        var session = InWorld(205, damage: 60);

        session.Tick(0);
        var killed = session.Tick(1);
        var walk = session.Handle(Convert.FromHexString("0063000000000000"), 1.5);

        Assert.Equal([ZombieHit, InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 0), InstanceCombatPoe2.DeathScreen()], killed);
        Assert.Equal("006D0000", Convert.ToHexString(killed[2]));
        Assert.Equal(0, session.PlayerLife);
        Assert.Empty(walk);
        Assert.Empty(session.Tick(5));
    }

    [Fact]
    public void Resurrect_at_checkpoint_revives_the_player_where_it_entered()
    {
        var session = InWorld(205, damage: 60);
        session.ChaseByOrder = true;
        session.Tick(0);
        session.Tick(1);

        var revive = session.Handle(Convert.FromHexString("006C0000"), 3);

        Assert.Equal([InstanceCombatPoe2.DeathScreen(InstanceCombatPoe2.HideDeathScreen),
            InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 58),
            InstanceMovementPoe2.Teleport(InstanceSessionPoe2.DefaultPlayerId, 200, 200)], revive);
        Assert.Equal("006D0008", Convert.ToHexString(revive[0]));
        Assert.Equal("01DD" + "00001000" + "00000000" + "00" + "0000" + "000000C8" + "000000C8" + "7FFFFFFF" + "00000000",
            Convert.ToHexString(revive[2]));
        Assert.Equal(58, session.PlayerLife);
        Assert.Empty(session.Tick(4));                        // calm for the arrival time
        Assert.Equal(Swing(205, 2), SwingAtPlayer(session.Tick(5)));
    }

    // The checkpoint's own rule: the area is as it was entered, so the zombie that chased the player is not beside it.
    [Fact]
    public void Resurrect_at_checkpoint_sends_a_living_monster_back_to_its_place()
    {
        var session = InWorld(230, damage: 60);
        double t = 0;
        while (session.PlayerLife > 0 && t < 20) session.Tick(t += .1);
        Assert.Equal(0, session.PlayerLife);
        Assert.NotEqual((230, 200), session.MonsterCell(0, t));

        var revive = session.Handle(Convert.FromHexString("006C0000"), t + 1);

        Assert.Contains(revive, m => m.SequenceEqual(InstanceMovementPoe2.Teleport(Zombie, 230, 200)));
        Assert.Equal((230, 200), session.MonsterCell(0, t + 1.5));
    }

    [Fact]
    public void Monsters_wait_for_the_client_to_load_and_while_it_is_paused()
    {
        var session = InWorld(205);
        session.ChaseByOrder = true;

        Assert.Empty(session.Tick(-0.1));
        session.Handle(Convert.FromHexString("01FF0001"), 0);     // pause
        Assert.Empty(session.Tick(5));
        session.Handle(Convert.FromHexString("01FF0000"), 5);     // resume

        Assert.Equal(Swing(205), SwingAtPlayer(session.Tick(5)));
    }

    [Fact]
    public void A_hit_from_the_player_provokes_a_monster_beyond_its_aggro_range()
    {
        var session = InWorld(230, aggro: 5);
        session.ChaseByOrder = false;
        var punch = Convert.FromHexString("01A500000001020400FF08000010010000" + "00E6" + "000000C8");

        Assert.Empty(session.Tick(0));
        session.Handle(punch, 0.1);
        session.Handle(InstanceCombatPoe2Tests.Release, 0.1);   // the client lets go at once
        var chase = session.Tick(0.3);

        // The player is on his way to it, still out of its reach.
        Assert.InRange(session.Walk.Cell(0.3).X, 205, 210);
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(Zombie, -163, 0, 230, 200), chase.Single());
    }

    static byte[] WalkTo(int dx) => Convert.FromHexString(dx > 0 ? "00630080B400000000" : dx < 0 ? "006300BF4C00000000" : "0063000000000000");

    [Theory]
    [InlineData(0.5, 6)]
    [InlineData(0.99, 3)]
    public void A_swing_paused_before_its_contact_hits_once_after_the_pause(double from, double pause)
    {
        List<double> Losses(bool paused)
        {
            var session = InWorld(205);
            var lost = new List<double>();
            int life = 58;
            void At(double t) { if (session.PlayerLife < life) lost.Add(Math.Round(t, 2)); life = session.PlayerLife; }
            for (int k = 0; k <= 40 * (3.5 + (paused ? pause : 0)); k++)
            {
                double t = k * 0.025;
                if (paused && Math.Abs(t - from) < 0.0126) session.Handle(Convert.FromHexString("01FF0001"), t);
                if (paused && Math.Abs(t - from - pause) < 0.0126) { session.Handle(Convert.FromHexString("01FF0000"), t); Assert.Empty(lost); }
                session.Tick(t);
                At(t);
            }
            return lost;
        }
        Assert.Equal([1, 3], Losses(false));
        var held = Losses(true);
        Assert.True(held.Count is 1 or 2, string.Join(' ', held));
        Assert.All(held, t => Assert.True(t >= from + pause));
        if (held.Count == 2) Assert.InRange(held[1] - held[0], 1.9, 2.1);                 // a swing of its own, not the same one again
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.1)]
    public void Two_hits_across_the_last_of_the_energy_shield_overflow_once(double apart)
    {
        var session = InWorld(260, energyShield: 20);
        var fixedHit = new Poe2Monsters.Attack(14, 14, 2000, 7, 21391, 26777);
        WornStats.Call(session, "DamagePlayer", fixedHit, 0.1, -1, false);
        Assert.Equal((6, 58), (session.PlayerEnergyShield, session.PlayerLife));
        WornStats.Call(session, "DamagePlayer", fixedHit, 0.1 + apart, -1, false);
        Assert.Equal((0, 50), (session.PlayerEnergyShield, session.PlayerLife));
        WornStats.Call(session, "DamagePlayer", fixedHit, 0.1 + 2 * apart, -1, false);
        Assert.Equal((0, 36), (session.PlayerEnergyShield, session.PlayerLife));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_monster_hit_from_afar_never_lets_go_and_an_untouched_one_waits_for_its_range(bool hit)
    {
        var skills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch));
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 20);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5800, Mana: 500, Skills: skills),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(240, 200, 20000, MonsterObjectPoe2.BaseComponents), variety, null, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777))], random: new Random(1)) { ChaseGivesUp = false, SightRange = false };     // (that one lets go: ChaseOrdersPoe2Tests; and 300 cells are out of sight: SightPoe2Tests)
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        if (hit)
        {
            session.Handle(Convert.FromHexString("01A500" + skills[0].Id.ToString("X8") + "0400FF08" + Zombie.ToString("X8") + 240.ToString("X8") + 200.ToString("X8")), 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0.01);
        }
        double t = 0;
        while (t < 1.5) session.Tick(t += 0.05);
        Assert.Equal(hit, session.MonsterLife(0) < 20000);
        // Whether the monster comes nearer within four seconds, longer than a swing, with the player so many cells west of it.
        bool Chases(int away)
        {
            var from = session.MonsterCell(0, t);
            session.Walk.Place(from.X - away, 200, t);
            for (int k = 0; k < 80; k++) session.Tick(t += 0.05);
            return session.MonsterCell(0, t).X < from.X - 5;
        }
        Assert.Equal(hit, Chases(40));
        Assert.Equal([hit, hit, hit], new[] { 60, 300, 25 }.Select(Chases));      // no distance ends it, and the way back needs no second hit
        Assert.True(Chases(19));                                                 // now the untouched one has seen the player too
        Assert.Equal([true, true, true], new[] { 60, 300, 25 }.Select(Chases));  // and keeps on as well
    }
}
