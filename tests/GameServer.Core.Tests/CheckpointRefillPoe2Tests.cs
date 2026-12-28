using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a checkpoint and a waypoint do for the player: reaching one refills life, mana, flasks and charms
/// (KeywordPopups rows 259 and 261), and Resurrect at Checkpoint brings the killed monsters back (Tips row 2).</summary>
public class CheckpointRefillPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Resurrect = Convert.FromHexString("006C0000");
    static readonly byte[] Pause = Convert.FromHexString("01FF0001"), Resume = Convert.FromHexString("01FF0000");
    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000");
    static readonly byte[] DrinkLife = Convert.FromHexString("008C0000000000");
    const uint Player = InstanceSessionPoe2.DefaultPlayerId;

    static readonly Poe2Items.ItemType LifeFlask = new(Poe2Items.LesserLifeFlask, 2623, "Lesser Life Flask", 2593649162, 1, 2, 1, 36521,
        ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: new(1, 1, 0, 300, 60, 10));

    const string WaypointPath = "Metadata/MiscellaneousObjects/Waypoint";

    static ServerObjectPoe2 Object(string path, int x, int y = 200) => new(path, x, y, ["Positioned", "BaseEvents"]);

    const string CampaignBossPath = ServerObjectPoe2.CheckpointPath + "Boss", MapBossPath = "Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Endgame_Boss";

    // A checkpoint by its state, as those beside the ordinary one are, and with the area map's boss mark for the map boss's.
    static ServerObjectPoe2 BossCheckpoint(string path, int x) => Object(path, x) with
        { SharedStates = [0], StateDefaults = [("checkpoint_state", 0)], IsBossCheckpoint = path == MapBossPath };

    static Poe2Monster Zombie(int x, int damage, MonsterRarity rarity = MonsterRarity.Normal, bool killed = false, int aggro = 10)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: aggro);
        return new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(x, 200, 20, MonsterObjectPoe2.BaseComponents) { Rarity = rarity },
            variety, null, new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777)) { Killed = killed };
    }

    static InstanceSessionPoe2 InWorld(Poe2Monster[] monsters, params ServerObjectPoe2[] objects)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, EnergyShield: 5,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkSpeed: 10, monsters: monsters, random: new Random(1), startingFlasks: true, serverObjects: objects,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [LifeFlask.Id] = LifeFlask }, area: new Poe2Areas.Area("G1_2", 1, 1, []));
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    [Theory]
    [InlineData(ServerObjectPoe2.CheckpointPath, 240, false)]
    [InlineData(WaypointPath, 260, true)]
    [InlineData(MapBossPath, 240, true)]
    [InlineData(CampaignBossPath, 240, false)]
    public void Reaching_a_checkpoint_or_a_waypoint_refills_life_mana_and_flasks(string path, int x, bool energyShield)
    {
        var session = InWorld([Zombie(205, 40)], path is MapBossPath or CampaignBossPath ? BossCheckpoint(path, x) : Object(path, x));
        session.Tick(0);
        session.Tick(1);                                            // hit for 40
        session.Handle(DrinkLife, 1);
        Assert.InRange(session.PlayerLife, 1, 30);
        Assert.Equal(50, Assert.Single(session.Flasks).Item.Charges);
        session.KillMonster(0, 1);
        typeof(InstanceSessionPoe2).GetField("_playerMana", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(session, 1);
        Assert.True(session.PlayerEnergyShield < 5);

        session.Handle(WalkEast, 1);
        var sent = Enumerable.Range(11, 40).SelectMany(i => session.Tick(i * 0.1)).ToList();

        Assert.Contains(InstanceCombatPoe2.LifeUpdate(Player, 58), sent);
        Assert.Equal(58, session.PlayerLife);
        Assert.Equal(60, Assert.Single(session.Flasks).Item.Charges);
        Assert.Contains(InstanceCombatPoe2.LifeUpdate(Player, 48, InstanceCombatPoe2.ManaPool), sent);
        // The energy shield by the waypoint and the map boss's checkpoint only (Tips row 1).
        Assert.Equal(energyShield, sent.Any(m => m.AsSpan().SequenceEqual(InstanceCombatPoe2.LifeUpdate(Player, 5, InstanceCombatPoe2.EnergyShieldPool))));
    }

    [Fact]
    public void Standing_at_a_checkpoint_refills_only_once()
    {
        var session = InWorld([Zombie(205, 40)], Object(ServerObjectPoe2.CheckpointPath, 206));
        session.Tick(0);
        session.Tick(1);

        Assert.InRange(session.PlayerLife, 1, 30);
    }

    [Fact]
    public void Resurrect_at_checkpoint_brings_the_killed_monsters_back()
    {
        var session = InWorld([Zombie(205, 500), Zombie(260, 1), Zombie(270, 1, MonsterRarity.Unique), Zombie(280, 1, killed: true)]);
        session.KillMonster(1, 0);
        session.KillMonster(2, 0);
        Assert.Equal([20, 0, 0, 0], Enumerable.Range(0, 4).Select(session.MonsterLife));
        session.Tick(0);
        session.Tick(1);
        Assert.Equal(0, session.PlayerLife);

        var sent = session.Handle(Resurrect, 3).ToList();

        Assert.Equal([20, 20, 0, 20], Enumerable.Range(0, 4).Select(session.MonsterLife));   // a unique one stays dead
        int Created(int i) => sent.FindIndex(m => m[0] == 0x02 && m[1] == 0xf7 && m.AsSpan(2, 4).SequenceEqual(Convert.FromHexString(session.MonsterId(i).ToString("X8"))));
        int Removed(int i) => sent.FindIndex(m => m.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(session.MonsterId(i))));
        // The corpse goes, then the monster is created; one killed on an earlier visit has no corpse here.
        Assert.True(Removed(1) >= 0 && Created(1) > Removed(1));
        Assert.True(Created(3) >= 0 && Removed(3) < 0);
        Assert.True(Created(0) < 0 && Created(2) < 0 && Removed(2) < 0);
        Assert.Equal((260, 200), session.MonsterCell(1, 3));
    }

    // Both halves of "respawning all enemies" in one fight: the living one walks back to its place, the killed one stands
    // in its own again, each told to the client in its own way and only once.
    [Fact]
    public void Resurrect_at_checkpoint_puts_the_living_and_the_killed_in_their_places()
    {
        var session = InWorld([Zombie(230, 60, aggro: 40), Zombie(260, 1)]);
        session.KillMonster(1, 0);
        double t = 0;
        while (session.PlayerLife > 0 && t < 20) session.Tick(t += .1);
        Assert.Equal(0, session.PlayerLife);
        Assert.NotEqual((230, 200), session.MonsterCell(0, t));

        var sent = session.Handle(Resurrect, t + 1).ToList();

        int Count(byte[] message) => sent.Count(m => m.AsSpan().SequenceEqual(message));
        Assert.Equal((1, 0), (Count(InstanceMovementPoe2.Teleport(session.MonsterId(0), 230, 200)), Count(InstanceProtocolPoe2.RemoveObject(session.MonsterId(0)))));
        Assert.Equal((0, 1), (Count(InstanceMovementPoe2.Teleport(session.MonsterId(1), 260, 200)), Count(InstanceProtocolPoe2.RemoveObject(session.MonsterId(1)))));
        Assert.Equal([20, 20], Enumerable.Range(0, 2).Select(session.MonsterLife));
        Assert.Equal([(230, 200), (260, 200)], Enumerable.Range(0, 2).Select(i => session.MonsterCell(i, t + 1.5)));
    }

    [Fact]
    public void Resurrect_at_checkpoint_ends_the_damage_over_time_on_a_living_monster()
    {
        var session = InWorld([Zombie(205, 500)]);
        session.Tick(0);
        session.Tick(1);
        Assert.Equal(0, session.PlayerLife);
        WornStats.Call(session, "SpellAddDot", 0, "poison:0", 2.0, 60.0, 1.0, "poison", null, null);
        for (int i = 11; i <= 30; i++) session.Tick(i * 0.1);
        Assert.InRange(session.MonsterLife(0), 14, 18);

        session.Handle(Resurrect, 3);
        for (int i = 31; i <= 60; i++) session.Tick(i * 0.1);

        Assert.Equal((20, 0.0), (session.MonsterLife(0), session.MonsterSpellDot(0)));
    }

    [Fact]
    public void Respawn_at_checkpoint_in_the_escape_menu_serves_a_living_player()
    {
        var session = InWorld([Zombie(205, 1)], Object(ServerObjectPoe2.CheckpointPath, 240, 206));
        session.KillMonster(0, 0);
        session.Handle(WalkEast, 0);
        for (int i = 1; i <= 60; i++) session.Tick(i * 0.1);        // past the checkpoint, which it lights
        var away = session.Walk.Cell(6);
        Assert.InRange(away.X, 250, 1000);

        Assert.Empty(session.Handle(Resurrect, 6));                 // refused while the game runs (ClientStrings row 8645)
        Assert.Equal((away, 0), (session.Walk.Cell(6), session.MonsterLife(0)));

        session.Handle(Pause, 6);
        var sent = session.Handle(Resurrect, 66).ToList();
        session.Handle(Resume, 66);

        var at = session.Walk.Cell(session.GameTime(66));
        Assert.InRange(at.X, 234, 246);
        Assert.Contains(InstanceMovementPoe2.Teleport(Player, at.X, at.Y), sent);
        Assert.DoesNotContain(InstanceCombatPoe2.DeathScreen(InstanceCombatPoe2.HideDeathScreen), sent);
        Assert.Equal((58, 20), (session.PlayerLife, session.MonsterLife(0)));
        Assert.Equal(at, session.Walk.Cell(68));                    // it no longer walks
    }

    [Fact]
    public void A_respawn_ends_the_walk_to_what_was_clicked()
    {
        InstanceSessionPoe2 Clicked()
        {
            var session = InWorld([], Object(ServerObjectPoe2.CheckpointPath, 260));
            session.Handle(Convert.FromHexString("01A500" + "2000C266" + "0400FF08" + "00001001" + "00000104" + "000000C8"), 0);
            session.Tick(0.1);
            return session;
        }
        static bool MapOpens(InstanceSessionPoe2 session, double from) => Enumerable.Range(0, 100).SelectMany(i => session.Tick(from + i * 0.1)).ToList()
            .Any(m => m.AsSpan().SequenceEqual(InstanceCheckpointsPoe2.OpenMap(0x1001, 1)));
        Assert.True(MapOpens(Clicked(), 0.2));                      // left alone, the player walks up to it and uses it

        var respawned = Clicked();
        respawned.Handle(Pause, 0.2);
        respawned.Handle(Resurrect, 0.2);
        respawned.Handle(Resume, 0.2);

        Assert.False(MapOpens(respawned, 0.2));
        Assert.Equal((200, 200), respawned.Walk.Cell(11));
    }

    [Fact]
    public void A_respawn_comes_back_to_the_waypoint_or_checkpoint_reached_last()
    {
        IReadOnlyList<int> saved = [];
        InstanceSessionPoe2 Session(int x, params int[] lit)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: 200, Life: 58), walkSpeed: 10, random: new Random(1),
                serverObjects: [Object(ServerObjectPoe2.CheckpointPath, 240, 206), Object(WaypointPath, 300, 206)],
                checkpoints: lit, onCheckpoints: list => saved = list, area: new Poe2Areas.Area("G1_2", 1, 1, []));
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            return session;
        }
        static int RespawnX(InstanceSessionPoe2 session, double now)
        {
            session.Handle(Pause, now);
            session.Handle(Resurrect, now);
            session.Handle(Resume, now);
            return session.Walk.Cell(now).X;
        }

        var there = Session(200);
        there.Handle(WalkEast, 0);
        for (int i = 1; i <= 60; i++) there.Tick(i * 0.1);          // past the checkpoint
        Assert.Equal([0], saved);
        for (int i = 61; i <= 140; i++) there.Tick(i * 0.1);        // and past the waypoint
        Assert.Equal([0, InstanceSessionPoe2.WaypointLastMark], saved);
        Assert.Equal([0], there.ActivatedCheckpoints);
        Assert.InRange(RespawnX(there, 14), 292, 308);

        // The next visit, away from both, knows it; a list saved without the mark means the checkpoint, as before.
        Assert.InRange(RespawnX(Session(500, [.. saved]), 0), 292, 308);
        Assert.InRange(RespawnX(Session(500, 0), 0), 232, 248);

        // The same checkpoint reached again counts again.
        var back = Session(240, 0, InstanceSessionPoe2.WaypointLastMark);
        back.Tick(0);
        Assert.Equal([0], saved);
        Assert.InRange(RespawnX(back, 0), 232, 248);
    }

    [Fact]
    public void The_monsters_do_not_wait_out_the_menus_pause_after_a_respawn()
    {
        var session = InWorld([Zombie(205, 40)]);
        session.Handle(Pause, 0);
        session.Handle(Resurrect, 60);
        session.Handle(Resume, 60);

        for (int i = 0; i <= 100; i++) session.Tick(60 + i * 0.1);

        Assert.True(session.PlayerLife < 58);
    }

    [Fact]
    public void A_monster_killed_on_an_earlier_visit_is_not_in_the_world()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), monsters: [Zombie(205, 1, killed: true), Zombie(260, 1)]);

        var sent = session.Handle(AreaGenerated, 0);

        bool Created(int i) => sent.Any(m => m[0] == 0x02 && m[1] == 0xf7 && m.AsSpan(2, 4).SequenceEqual(Convert.FromHexString(session.MonsterId(i).ToString("X8"))));
        Assert.False(Created(0));
        Assert.True(Created(1));
        Assert.Equal((0, 20), (session.MonsterLife(0), session.MonsterLife(1)));
        Assert.True(session.MonsterDead(0));
    }
}

static class CheckpointRefillKills
{
    /// <summary>The i-th monster dies of damage over time.</summary>
    public static void KillMonster(this InstanceSessionPoe2 session, int i, double now) => _ = session.DamageMonsterQuietly(i, 1000, now).ToList();
}
