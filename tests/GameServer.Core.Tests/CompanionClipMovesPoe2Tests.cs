using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Where a companion stands while the client moves it by its action's clip or a leap (InstanceSessionPoe2.ClipMoves.cs), with the
/// real clips: the ways are their root motion (animation-clips.json).</summary>
[Collection(SharedState.Name)]
public class CompanionClipMovesPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public CompanionClipMovesPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Wolf = "SummonAzmerianWolfPlayer", Raven = "SummonMistRavenPlayer", Bear = Poe2SkillKinds.WildProtector, Pack = "WolfPackPlayer";
    const string Dash = "WolfPackleaderDashAttack", Lunge = "WolfPackleaderLungeBite", WolfLeap = "WolfLeapAttackMinion", BearLeap = "CompanionBearLeap";
    const int Big = 100_000_000;
    const double Began = 4, UnitsPerCell = 250.0 / 23;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));

    static object Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from)!;
    static void Put(object to, string field, object? value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static List<object> Minions(InstanceSessionPoe2 s) => [.. ((IList)Of(s, "_minions")).Cast<object>()];
    static object Call(InstanceSessionPoe2 s, string method, params object?[] given) =>
        typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == method && m.GetParameters().Length == given.Length).Invoke(s, given)!;
    static (int X, int Y) At(InstanceSessionPoe2 s, object m, double now) => ((int, int))Call(s, "MinionCell", m, now);
    // It stands, with a body of 3 cells.
    const int Body = 3;
    static Poe2Monster Foe(int x, int y = 200) => Still(x, y, Big, level: 1) with { Variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: Body) };
    static int Lost(InstanceSessionPoe2 s, int i) => Big - s.MonsterLife(i);
    static MonsterWalk WalkOf(object minion) => (MonsterWalk)Of(minion, "Walk");
    static void Hold(InstanceSessionPoe2 s) { foreach (var m in Minions(s)) { Put(m, "FreeAt", 1000.0); Put(m, "Hit", null); } }
    static void To(InstanceSessionPoe2 s, double from, double until)
    {
        for (double t = from; t < until - 1e-9; t += 1 / 30.0) { Hold(s); Run(s, t, Math.Min(until, t + 1 / 30.0)); }
    }

    // One companion at (200, 220), the player at (200, 200) out of its way, all others gone; open ground but where `closed`.
    static (InstanceSessionPoe2 S, object M) World(string effect, Func<int, int, bool>? closed, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, 20, monsters, CharacterClass.Witch, [], []);
        (s.BonusSpirit, s.CombatRules, s.CombatRandom, s.HitTypes, s.AnimationClips) = (2000, true, new ItemWorldPoe2.Always(0.9999), HitTypes.Value, Clips.Value);
        s.AilmentRandom = new ItemWorldPoe2.Always(0.9999);
        s.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => closed?.Invoke(x, y) == true ? 0 : 255);
        Run(s, 0.1, 0.2);
        To(s, 0.2, Began);
        Hold(s);
        var m = Minions(s)[0];
        foreach (var other in Minions(s).Skip(1)) WalkOf(other).Place((40, 40), Began);
        WalkOf(m).Place((200, 220), Began);
        return (s, m);
    }

    static double Uses(InstanceSessionPoe2 s, object m, string skill)
    {
        var monster = (Poe2Monster)Of(m, "Monster");
        Call(s, "CompanionUses", m, monster.Kit!.CompanionMoves.First(o => o.Skill.Id == skill), monster.Attack!, 0, (200, 220), Began);
        return (double)Of(m, "ActionEnds") - Began;
    }

    static Poe2AnimationClips.Clip ClipOf(string rig, string clip) => Clips.Value.ClipOf(rig, clip)!;
    const string WolfRig = "Metadata/Monsters/UniqueItemMonsters/AzmerianPackleaderMinion/PackleaderWolfMinion.ao";

    // The cells its clip has carried it at a time of the clip (ms), all moves together.
    static double Carried(Poe2AnimationClips.Clip clip, double ms, double scale = 1) => clip.Moves!.Sum(move =>
    {
        var p = move.Path;
        if (ms <= p[0][0]) return 0;
        for (int k = 1; k < p.Length; k++)
            if (ms <= p[k][0]) return p[k - 1][1] + (p[k][1] - p[k - 1][1]) * (ms - p[k - 1][0]) / (p[k][0] - p[k - 1][0]);
        return p[^1][1];
    }) * scale / UnitsPerCell;

    [Fact]
    public void The_clips_hold_the_clients_ways()
    {
        if (!Ready) return;
        var dash = Assert.Single(ClipOf(WolfRig, "leap_left_01").Moves!);
        Assert.Equal(("Everything", 0, 932, true, 10), (dash.Mode, dash.From, dash.To, dash.Turns, dash.Push));
        Assert.Equal(791.07, dash.Path[^1][1], 2);
        Assert.Equal(406.63, Assert.Single(ClipOf(WolfRig, "leap_attack_01").Moves!).Path[^1][1], 2);
        Assert.Null(ClipOf("Metadata/Monsters/Mounts/Rhoa/RhoaMountPlayerSummoned.ao", "attack_01").Moves);
    }

    // The enemy steps aside at once: the clip's whole way, 791 and 407 units.
    [Theory]
    [InlineData(Dash, "leap_left_01")]
    [InlineData(Lunge, "leap_attack_01")]
    public void It_goes_its_clips_way(string skill, string clip)
    {
        if (!Ready) return;
        var (s, m) = World(Wolf, null, Foe(245, 220));
        double seconds = Uses(s, m, skill);
        Put(((IList)Of(s, "_monsterStates"))[0]!, "Walk", new MonsterWalk(245, 300, 1));
        var way = ClipOf(WolfRig, clip);
        double t = Began;
        foreach (double part in new[] { 0.0, 0.25, 0.5, 0.7, 1.0 })
        {
            double at = Began + seconds * part;
            To(s, t, at);
            t = at;
            var cell = At(s, m, at);
            Assert.Equal(220, cell.Y);
            Assert.InRange(cell.X - 200 - Math.Max(0, Carried(way, way.Length * part)), -2.5, 2.5);
        }
        To(s, t, t + 1);
        Assert.Equal(200 + (int)Math.Round(Carried(way, way.Length)), At(s, m, t + 1).X);
        Assert.Equal(0, Lost(s, 0));
    }

    [Theory]
    [InlineData(Dash)]
    [InlineData(Lunge)]
    public void It_stops_at_its_enemys_body_and_hits_there(string skill)
    {
        if (!Ready) return;
        var (s, m) = World(Wolf, null, Foe(230, 220));
        double seconds = Uses(s, m, skill);
        To(s, Began, Began + 0.05);
        Assert.InRange(At(s, m, Began + 0.05).X, 200, 201);
        Assert.Equal(0, Lost(s, 0));
        To(s, Began + 0.05, Began + seconds + 0.5);
        Assert.InRange(At(s, m, 10).X, 221, 230 - Body);
        Assert.True(Lost(s, 0) > 0);
    }

    [Fact]
    public void A_wall_ends_the_dash_and_it_hits_nothing_behind()
    {
        if (!Ready) return;
        // Open up to 220: the walk layer's values fall towards the wall, and the wolf needs its object size (4) + 1.
        var (s, m) = World(Wolf, null, Foe(240, 220));
        s.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, _) => x is > 220 and < 226 ? 0 : x <= 220 ? Math.Min(255, 221 - x) : 255);
        double seconds = Uses(s, m, Dash);
        To(s, Began, Began + seconds + 0.5);
        Assert.Equal((216, 220), At(s, m, 10));
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    public void Another_monster_in_the_way_stops_it_short()
    {
        if (!Ready) return;
        var (s, m) = World(Wolf, null, Foe(240, 220), Foe(218, 220));
        double seconds = Uses(s, m, Dash);
        To(s, Began, Began + seconds + 0.5);
        Assert.InRange(At(s, m, 10).X, 208, 217);
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    public void A_body_beside_it_holds_it_until_it_is_gone()
    {
        if (!Ready) return;
        var (s, m) = World(Wolf, null, Foe(245, 220), Foe(203, 220));
        double seconds = Uses(s, m, Dash);
        To(s, Began, Began + seconds * 0.5);
        Assert.Equal((200, 220), At(s, m, Began + seconds * 0.5));
        Put(((IList)Of(s, "_monsterStates"))[1]!, "Walk", new MonsterWalk(203, 300, 1));
        Put(((IList)Of(s, "_monsterStates"))[0]!, "Walk", new MonsterWalk(245, 300, 1));
        To(s, Began + seconds * 0.5, Began + seconds + 0.5);
        // What the clip had left then.
        var way = ClipOf(WolfRig, "leap_left_01");
        Assert.InRange(At(s, m, 10).X - 200 - (Carried(way, way.Length) - Carried(way, way.Length * 0.5)), -4, 1);
    }

    [Theory]
    [InlineData(Pack, WolfLeap)]
    [InlineData(Bear, BearLeap)]
    public void A_leap_flies_to_its_enemys_cell_and_hits_as_it_lands(string effect, string skill)
    {
        if (!Ready) return;
        var (s, m) = World(effect, null, Foe(230, 220), Foe(218, 220));     // it flies over the second one
        Uses(s, m, skill);
        double landed = 0, half = 0;
        for (double t = Began; t < Began + 2; t += 1 / 60.0)
        {
            Hold(s);
            Run(s, t, t + 1 / 60.0);
            int x = At(s, m, t + 1 / 60.0).X;
            if (half == 0 && x >= 215) half = t;
            if (x < 230) Assert.Equal(0, Lost(s, 0));
            else if (landed == 0) landed = t;
        }
        Assert.InRange((half - Began) / (landed - Began), 0.35, 0.65);
        Assert.Equal((230, 220), At(s, m, 6));
        Assert.True(Lost(s, 0) > 0);
    }

    // A leap goes over a gap in the walk layer and ends before a wall in the projectile layer.
    [Theory]
    [InlineData(Pack, WolfLeap)]
    [InlineData(Bear, BearLeap)]
    public void A_leap_ends_before_a_wall(string effect, string skill)
    {
        if (!Ready) return;
        var (s, m) = World(effect, (x, _) => x > 220, Foe(230, 220));
        Uses(s, m, skill);
        To(s, Began, Began + 2);
        Assert.Equal((220, 220), At(s, m, 6));
    }

    // The raven's attack takes it past its enemy: 133, 1000 and 133 units ahead at 70 % of the size; walls alone stop it.
    [Fact]
    public void The_ravens_attack_flies_past_and_hits()
    {
        if (!Ready) return;
        var (s, m) = World(Raven, null, Foe(204, 220));
        Put(m, "FreeAt", 0.0);
        Put(m, "NextDecision", 0.0);
        foreach (var o in ((Poe2Monster)Of(m, "Monster")).Kit!.CompanionMoves) ((Dictionary<uint, double>)Of(m, "MovesReady"))[o.SkillId] = 1000;
        foreach (var msg in ((IEnumerable<byte[]>)Call(s, "DecideMinion", m, (200, 200), Began, -1))) { }
        double ends = (double)Of(m, "FreeAt");
        Assert.True(ends > Began);
        for (double t = Began; t < ends - 1 / 30.0; t += 1 / 30.0) Run(s, t, t + 1 / 30.0);
        Assert.InRange(At(s, m, ends).X, 200 + 1266 * 0.7 / UnitsPerCell - 3, 200 + 1266 * 0.7 / UnitsPerCell + 1);
        Assert.True(Lost(s, 0) > 0);
    }

    // global_knockback: 4 x 22 / 14 cells away from the bear, three times that right under its leap; the roar hits nobody.
    [Theory]
    [InlineData("CompanionBearSlam", 210, 216)]
    [InlineData("CompanionBearWarcry", 210, 210)]
    public void The_bears_slam_knocks_back(string skill, int from, int to)
    {
        if (!Ready) return;
        var (s, m) = World(Bear, null, Foe(from, 220));
        Uses(s, m, skill);
        To(s, Began, Began + 3);
        Assert.Equal((to, 220), s.MonsterCell(0, Began + 3));
        Assert.Equal(skill == "CompanionBearSlam", Lost(s, 0) > 0);
    }

    [Fact]
    public void The_bears_leap_knocks_back_hardest_where_it_lands()
    {
        if (!Ready) return;
        double Moved(int beside)
        {
            var (s, m) = World(Bear, null, Foe(230, 220), Foe(230, 220 + beside));
            Uses(s, m, BearLeap);
            To(s, Began, Began + 3);
            Assert.True(Lost(s, 1) > 0);
            return s.MonsterCell(1, Began + 3).Y - (220 + beside);
        }
        // Its impact all round (radius 25 units): 200 % more at none of the 25 cells, 90 % less at all of them, by the square.
        double Cells(double d) => 4 * 22 / 14.0 * (3 - 2.9 * d * d / 625);
        Assert.InRange(Moved(8), Cells(8) - 1, Cells(8) + 1);
        Assert.InRange(Moved(16), Cells(16) - 1, Cells(16) + 1);
    }
}
