using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The jumps back of Escape Shot and Disengage (InstanceSessionPoe2.MoveEnds.cs, JumpByClip), with the real game data.</summary>
public class JumpsPoe2Tests
{
    const string Escape = "EscapeShotPlayer", Disengage = "DisengagePlayer";
    const double UnitsPerCell = 250 / 23.0;

    static bool HasMoves => Has(PresetWorldPoe2.Clips.HasMoves, "player-clips.json has no movements: run scripts/re/poe2/player_clips.py");

    // Where the player is at each hundredth after a use at second 1, ahead of where he stood (he faces +x).
    // size: that of the enemy's body.
    static List<(double At, int X, int Y)> Jump(string id, int level, int x = 60, int size = 0)
    {
        var enemy = Still(200 + x, 200);
        var s = InFight(id, level, 1, size == 0 ? enemy : enemy with { Variety = new(enemy.VarietyId, enemy.Row, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: size) });
        var way = new List<(double, int, int)>();
        Use(s, 1, 4, x: x, each: t => { var c = s.PlayerCellAt(t); way.Add((t, c.X - 200, c.Y - 200)); });
        return way;
    }

    // The clip's move event: 540 units backwards (5.4 metres), however close the aim is.
    [Theory]
    [InlineData(1, 60)]
    [InlineData(20, 60)]
    [InlineData(1, 5)]
    public void Escape_Shot_leaps_five_metres_and_forty_centimetres_back(int level, int aim)
    {
        if (!Ready || !HasMoves) return;
        var way = Jump(Escape, level, aim);
        Assert.InRange(way[^1].X, -540 / UnitsPerCell - 1, -540 / UnitsPerCell + 1);
        Assert.All(way, w => Assert.InRange(w.Y, -1, 1));
        Assert.Contains(way, w => w.X is < -20 and > -30);                             // it takes its time
    }

    // The rig clip's own movement times the events' 1.275: 460.9 units of its longest clip, 482.1 of the shorter ones.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Disengage_leaps_back_as_far_as_its_clip_moves(int level)
    {
        if (!Ready || !HasMoves) return;
        Assert.InRange(Jump(Disengage, level)[^1].X, -482.1 / UnitsPerCell - 1.5, -460.9 / UnitsPerCell + 1.5);
    }

    // Beside an enemy its first stretch, on the ground, does not start (0x142336a30); the leap after it does. In the real client he still stood where he
    // began as it struck a Viper Legionnaire 4.2 cells away.
    [Fact]
    public void Beside_an_enemy_Disengage_only_leaps()
    {
        if (!Ready || !HasMoves) return;
        List<(double At, int X, int Y)> beside = Jump(Disengage, 1, 4, size: 5), apart = Jump(Disengage, 1);
        double leaves = apart.First(w => w.X <= -4).At;
        Assert.InRange(beside.Last(w => w.At <= leaves).X, -1, 0);
        Assert.InRange(beside[^1].X, apart[^1].X + 3, -25);
    }

    // "You rupture the earth in front of you": all in a cone of 68 degrees, from where he is at the contact.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Disengage_strikes_all_in_the_cone_before_it(int level)
    {
        if (!Ready || !HasMoves) return;
        var s = InFight(Disengage, level, 1, Still(206, 200), Still(214, 206), Still(214, 194), Still(203, 216), Still(203, 184), Still(180, 200), Still(270, 200));
        var struck = Use(s, 1, 2, target: 0, monsters: 7).Select(l => l.Monster).Distinct().Order();
        Assert.Equal([0, 1, 2], struck);
    }

    // The clip's dodge event: 500 of 833 ms, 483 of 666 or 400 of 500.
    [Fact]
    public void Strikes_miss_until_Disengages_clip_lands()
    {
        if (!Ready || !HasMoves) return;
        var s = InFight(Disengage, 1, 1, Still(206, 200));
        s.CombatRules = false;
        double last = 0, ends = 0;
        Use(s, 1, 3, target: 0, each: t =>
        {
            if (ends == 0) ends = (double)Field(s, "_attackFreeAt")!;
            int life = s.PlayerLife;
            Call(s, "DamagePlayer", new Poe2Monsters.Attack(1, 1, 1000, 6, 0, 0), t, 0);
            if (s.PlayerLife == life) last = t;
        });
        double share = (last - 1) / (ends - 1);
        Assert.Contains(new[] { 500 / 833.0, 483 / 666.0, 400 / 500.0 }, of => Math.Abs(of - share) < 0.03);
    }

    [Fact]
    public void Strikes_do_not_miss_during_Escape_Shot()
    {
        if (!Ready || !HasMoves) return;
        var s = InFight(Escape, 1, 1, Still(230, 200));
        s.CombatRules = false;
        Use(s, 1, 1.3, target: 0);
        int life = s.PlayerLife;
        Call(s, "DamagePlayer", new Poe2Monsters.Attack(20, 20, 1000, 6, 0, 0), 1.3, 0);
        Assert.True(s.PlayerLife < life);
    }

    // "on landing": where the clip's movement has taken him, not where he leapt from.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Crater_opens_where_Disengage_lands(int level)
    {
        if (!Ready || !HasMoves) return;
        var s = Supported([Disengage], "SupportCraterPlayer", level, 1, Still(206, 200));
        var from = new HashSet<(int X, int Y)>();
        Use(s, 1, 4, target: 0, each: _ =>
        {
            foreach (var f in (System.Collections.IEnumerable)Field(s, "_fissures")!) from.Add(((int, int))f.GetType().GetProperty("From")!.GetValue(f)!);
        });
        Assert.Equal(s.PlayerCellAt(4), Assert.Single(from));
        Assert.True(s.PlayerCellAt(4).X < 165);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Holy_Descents_ground_lies_where_Escape_Shot_lands(int level)
    {
        if (!Ready || !HasMoves) return;
        var s = Supported([Escape], "SupportHolyDescentPlayer", level, 1, Still(230, 200));
        Use(s, 1, 2.5, target: 0);
        var (x, y) = s.PlayerCellAt(2.5);
        Assert.Equal(((double)x, (double)y), Assert.Single(s.GroundEffectsNow, g => g.Type == "Consecration").Centre);
        Assert.True(x < 160);
    }
}
