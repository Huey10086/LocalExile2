using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The heavy stun's own way (PORTING-POE2.md): the client's reaction clip moves the player, the server follows it.</summary>
public sealed class StunFallPoe2Tests
{
    const double Cell = 250.0 / 23, Stun = 1;      // world units; when the blow lands

    // Three seconds, as long as the stun: a stagger 125 units back and a fall 250 ahead, both over after half of the time.
    static readonly Poe2PlayerClips Clips = Poe2PlayerClips.Parse($$"""
        {
          "animations": {"HeavyStun": [250, false], "HeavyStunForward": [252, false]}, "effects": {}, "stances": [],
          "classes": {"{{Poe2Classes.Of(CharacterClass.Warrior).ObjectType}}": "StrFour.act"},
          "characters": {"StrFour.act": {"Unarmed": {"HeavyStun": 0, "HeavyStunForward": 1} } },
          "chains": [[[{"clip": "base|stagger"}]], [[{"clip": "sprint|fall"}]]],
          "clips": {
            "base|stagger": {"length": 3000, "root": [0, -50, -100, -125, -125, -125, -125]},
            "sprint|fall": {"length": 3000, "root": [0, 100, 200, 250, 250, 250, 250]}
          }
        }
        """);

    // The one monster stands ten cells west of her.
    static InstanceSessionPoe2 InWorld(Func<int, int, bool>? open = null)
    {
        open ??= (_, _) => true;
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 1);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000, ClassRow: Poe2Classes.Of(CharacterClass.Warrior).Index,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: open, random: new Random(1),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(190, 200, 20, MonsterObjectPoe2.BaseComponents), variety, null,
                new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777))])
            { StunMessages = true, WalkRecords = true, PlayerHeavyStunnableOverride = true, PlayerClips = Clips };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Walk.ByRecords = true;      // her client has shown on an earlier key that it repeats a held direction
        return s;
    }

    static byte[] Move(int dx, int dy, (int X, int Y) cell)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { dx, dy, cell.X, cell.Y }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    static void Hit(InstanceSessionPoe2 s, int damage) =>
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777), Stun, 0, true)!).ToList();

    // She taps the way she is to face, and stands.
    static InstanceSessionPoe2 Standing(int dx, Func<int, int, bool>? open = null, double before = Stun)
    {
        var s = InWorld(open);
        s.Handle(Move(dx, 0, (200, 200)), 0.1);
        s.Handle(Move(0, 0, (200, 200)), 0.12);
        s.Tick(before);
        return s;
    }

    static (int X, int Y) At(InstanceSessionPoe2 s, double after)
    {
        for (double t = 0.05; t < after; t += 0.05) s.Tick(Stun + t);
        s.Tick(Stun + after);
        return s.Walk.Cell(Stun + after);
    }

    static void Went((int X, int Y) from, (int X, int Y) to, double units)
    {
        Assert.Equal(from.Y, to.Y);
        Assert.InRange(to.X - from.X, units / Cell - 1, units / Cell + 1);
    }

    [Fact]
    public void Struck_from_the_front_she_staggers_back_as_the_clip_does()
    {
        var s = Standing(-180);
        var from = s.Walk.Cell(Stun);
        Hit(s, 700);
        Assert.True(s.PlayerHeavyStunned(Stun + 0.1));
        Went(from, At(s, 0.5), 50);
        Went(from, At(s, 1), 100);
        Went(from, At(s, 1.6), 125);
        Went(from, At(s, 2.9), 125);
        Went(from, At(s, 3.5), 125);        // and stays there afterwards
    }

    [Fact]
    public void Struck_from_behind_she_falls_ahead()
    {
        var s = Standing(180);
        var from = s.Walk.Cell(Stun);
        Hit(s, 700);
        Went(from, At(s, 0.5), 100);
        Went(from, At(s, 2.9), 250);
    }

    [Fact]
    public void Out_of_a_walk_she_falls_ahead_and_then_walks_on()
    {
        var s = InWorld();
        s.Handle(Move(180, 0, (200, 200)), 0.5);
        s.Tick(Stun);
        var from = s.Walk.Cell(Stun);
        Hit(s, 700);
        Went(from, At(s, 0.5), 100);
        Went(from, At(s, 2.9), 250);
        Assert.InRange(At(s, 3.5).X - from.X, 250 / Cell + 10, 250 / Cell + 25);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_light_stun_in_mid_roll_ends_the_roll_where_it_is(bool ends)
    {
        const double Pressed = Stun - 0.3;
        var s = Standing(180, before: Pressed);
        (s.StunEndsRoll, s.PlayerHeavyStunnableOverride, s.StunRandom) = (ends, false, new ItemWorldPoe2.Always(0));
        Assert.NotEmpty(s.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.DodgeRollId.ToString("X8") + "0400FF00" + "00000014" + "00000000"), Pressed));
        for (double t = Pressed; t < Stun; t += 0.05) s.Tick(t);
        s.Tick(Stun);
        var struck = s.Walk.Cell(Stun);
        Assert.InRange(struck.X, 205, 235);       // on her way
        Hit(s, 450);
        Assert.True(s.PlayerStunned(Stun + 0.1));
        Assert.False(s.PlayerHeavyStunned(Stun + 0.1));
        int further = At(s, 1.2).X - struck.X;
        if (ends) Assert.Equal(0, further);
        else Assert.InRange(further, 10, 45);
    }

    [Fact]
    public void An_action_has_turned_her_to_its_aim()
    {
        var s = InWorld();
        s.Handle(Move(180, 0, (200, 200)), 0.1);
        s.Handle(Move(0, 0, (200, 200)), 0.12);
        s.Tick(0.95);
        Assert.NotEmpty(s.Handle(Convert.FromHexString("01A500" + ActorSkillsPoe2.FirstSkillId.ToString("X8") + "0400FF00" + "FFFFFFFB" + "00000000"), 0.95));
        s.Tick(Stun);
        var from = s.Walk.Cell(Stun);
        Hit(s, 700);
        Went(from, At(s, 2.9), 125);        // back from the monster she struck at; ahead it would be 250
    }

    [Theory]
    [InlineData(-180, 205)]
    [InlineData(180, 209)]
    public void A_wall_ends_the_way(int facing, int wall)
    {
        var s = Standing(facing, (x, _) => x < wall);
        Hit(s, 700);
        Assert.Equal((wall - 1, s.Walk.Cell(Stun).Y), At(s, 2.9));
        Assert.Equal((wall - 1, 200), At(s, 3.5));
    }

    [Fact]
    public void A_light_stun_moves_her_nowhere()
    {
        var s = Standing(-180);
        s.PlayerHeavyStunnableOverride = false;
        var from = s.Walk.Cell(Stun);
        Hit(s, 700);
        Assert.True(s.PlayerStunned(Stun + 0.1));
        Assert.False(s.PlayerHeavyStunned(Stun + 0.1));
        Assert.Equal(from, At(s, 0.3));
        Assert.Equal(from, At(s, 1));
    }

    // Recorded: her client walked on for some 50 ms and stood 5 to 7 cells ahead for the whole of the stun.
    [Fact]
    public void A_light_stun_out_of_a_walk_takes_the_steps_her_client_still_made()
    {
        var s = InWorld();
        s.PlayerHeavyStunnableOverride = false;
        s.Handle(Move(180, 0, (200, 200)), 0.5);
        s.Tick(Stun);
        var from = s.Walk.Cell(Stun);
        int lead = (int)(s.Walk.Speed * InstanceSessionPoe2.ClientTrailSeconds);
        Assert.True(lead > 1);
        var seen = new List<InstanceSessionPoe2.WalkRecord>();
        s.WalkRecordSeen = seen.Add;
        Hit(s, 700);
        Assert.True(s.PlayerStunned(Stun + 0.06));
        Assert.False(s.PlayerHeavyStunned(Stun + 0.06));
        s.Handle(Move(180, 0, (from.X + lead, from.Y)), Stun + 0.06);
        Assert.Equal((from.X + lead, from.Y), s.Walk.Cell(Stun + 0.06));
        s.Handle(Move(180, 0, (from.X + lead + 4, from.Y)), Stun + 0.1);        // further than she can have come
        s.Handle(Move(180, 0, (from.X + lead, from.Y + 6)), Stun + 0.12);       // beside her way
        Assert.Equal((from.X + lead, from.Y), s.Walk.Cell(Stun + 0.12));
        Assert.Equal([InstanceSessionPoe2.WalkRecordResult.Taken, InstanceSessionPoe2.WalkRecordResult.Held, InstanceSessionPoe2.WalkRecordResult.Held],
            seen.Select(r => r.Result));
    }

    [Fact]
    public void Her_clients_cells_on_that_way_are_taken_and_no_others()
    {
        var s = Standing(-180);
        var from = s.Walk.Cell(Stun);
        var seen = new List<InstanceSessionPoe2.WalkRecord>();
        s.WalkRecordSeen = seen.Add;
        Hit(s, 700);
        s.Handle(Move(127, 127, from), Stun + 0.01);       // the key goes down in the stun
        // The client's frames, a message's time behind; it comes to rest two cells before the clip's end.
        for (double t = 0.05; t < 2.95; t += 0.05)
        {
            s.Tick(Stun + t - 0.02);
            int gone = (int)Math.Min(9, 100 * (t - 0.05) / Cell);
            s.Handle(Move(127, 127, (from.X + gone, from.Y)), Stun + t);
            Assert.Equal((from.X + gone, from.Y), s.Walk.Cell(Stun + t));
        }
        Assert.All(seen, r => Assert.Equal(InstanceSessionPoe2.WalkRecordResult.Taken, r.Result));

        s.Handle(Move(127, 127, (from.X + 5, from.Y + 9)), Stun + 2.96);       // beside it
        s.Handle(Move(127, 127, (from.X + 20, from.Y)), Stun + 2.97);          // further than the clip goes
        Assert.Equal((from.X + 9, from.Y), s.Walk.Cell(Stun + 2.97));
        Assert.Equal([InstanceSessionPoe2.WalkRecordResult.Held, InstanceSessionPoe2.WalkRecordResult.Held], seen[^2..].Select(r => r.Result));
    }
}
