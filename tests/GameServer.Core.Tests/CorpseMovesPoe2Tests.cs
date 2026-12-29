using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Corpses that go the way of their death clip (InstanceSessionPoe2.CorpseMoves.cs), with the real monsters and clips.</summary>
[Collection(SharedState.Name)]
public sealed class CorpseMovesPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public CorpseMovesPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    // Death: one clip, 150 units back (13.8 cells) up to a wall. The cultist's has three clips to choose from.
    const string Hyena = "Metadata/Monsters/HyenaMonster/HyenaMonster", Cultist = "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxe";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const double Died = 2;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
        new[] { "monster-varieties.json", "monster-varieties-later.json" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table(f))).DistinctBy(v => v.Key).ToDictionary());
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100, 100, 10, 1000, 10, 10);
    static bool Ready => SkillsWestWorldPoe2.Ready;

    static object State(InstanceSessionPoe2 s) => ((IList)s.GetType().GetField("_monsterStates", Any)!.GetValue(s)!)[0]!;
    static void Put(InstanceSessionPoe2 s, string field, object? value) => State(s).GetType().GetField(field, Any)!.SetValue(State(s), value);

    // A monster at (300, 300) that faces along x and decides nothing by itself; the player far off.
    static InstanceSessionPoe2 World(string id, bool on, Func<int, int, bool>? closed = null)
    {
        var variety = Varieties.Value[id];
        var monster = new Poe2Monster(id, 1, 30, new MonsterObjectPoe2(300, 300, 100, variety.Components, Rotation: (float)(Math.PI / 2)), variety, Level,
            Poe2Monsters.AttackOf(variety, Level), Poe2Monsters.RangedOf(variety, Level));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 100, GridY: 100, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(1)) { AnimationClips = Clips.Value, CorpseMovesOn = on, SightRange = false };     // he stands out of sight
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (x, y) => closed?.Invoke(x, y) == true ? 0 : 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        Put(s, "NextDecision", 1000.0);
        for (double t = 0.1; t < Died; t += 0.1) _ = s.Tick(t).Count;
        return s;
    }

    static void Kill(InstanceSessionPoe2 s) => _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), Died).Count();

    // Where a skill that asks for corpses finds it.
    static (int X, int Y) Searched(InstanceSessionPoe2 s, double now)
    {
        var all = (IEnumerable)typeof(InstanceSessionPoe2).GetMethod("AllCorpses", Any)!.Invoke(s, [now])!;
        object corpse = Assert.Single(all.Cast<object>());
        return ((int, int))corpse.GetType().GetProperty("Cell")!.GetValue(corpse)!;
    }

    // The client's death handler (1.0.0 0x142222720): the blow's direction less the facing, plus half a turn, in quarters round 0, 90, 180 and 270 degrees.
    [Theory]
    [InlineData(-1, 0, "DeathBackward")]    // it faces along +x: struck from the front
    [InlineData(1, 0, "DeathForward")]      // from behind
    [InlineData(0, -1, "DeathRight")]
    [InlineData(0, 1, "DeathLeft")]
    public void A_body_falls_the_way_the_blow_goes(int dx, int dy, string row) =>
        Assert.Equal(row, InstanceSessionPoe2.DeathRow(InstanceSkillsPoe2.HitAngle(dx, dy), 0));

    [Theory]
    [InlineData(77u)]
    [InlineData(4311u)]
    [InlineData(70_000u)]
    public void A_killing_blow_goes_behind_the_death_it_causes(uint monster)
    {
        byte[] early = InstanceSkillsPoe2.ActionHit(1, monster, 0x20, 9), blow = InstanceSkillsPoe2.ActionHit(1, monster, 0x20, 7, sequence: null),
            other = InstanceSkillsPoe2.ActionHit(1, monster + 1, 0x20, 7), waits = InstanceSkillsPoe2.ActionHit(1, monster, 0x20, 7, 5, applyNow: false),
            hurt = InstanceCombatPoe2.LifeUpdate(monster, 300), death = InstanceCombatPoe2.LifeUpdate(monster, 0), mana = InstanceCombatPoe2.LifeUpdate(monster, 0, 1);
        Assert.Equal(monster, InstanceSkillsPoe2.PlayedNowOn(blow));
        Assert.Null(InstanceSkillsPoe2.PlayedNowOn(waits));
        Assert.Equal((byte)7, InstanceSkillsPoe2.AngleOf(blow));
        Assert.Equal((byte)9, InstanceSkillsPoe2.AngleOf(early));

        Assert.Equal([early, hurt, other, death, blow], InstanceSessionPoe2.BlowsAfterDeaths([early, hurt, blow, other, death]));
        byte[][][] same = [[blow, hurt], [blow, mana], [waits, death], [other, death], [death, blow]];
        foreach (var batch in same) Assert.Same(batch, InstanceSessionPoe2.BlowsAfterDeaths(batch));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_corpse_skill_finds_the_body_where_the_death_clip_has_carried_it(bool on)
    {
        if (!Ready) return;
        var s = World(Hyena, on);
        Kill(s);
        Assert.Equal((300, 300), Searched(s, Died));
        var (x, y) = Searched(s, Died + 2);
        Assert.Equal(300, y);
        if (on) Assert.InRange(300 - x, 12, 17);        // backwards: 13.8 cells times its size
        else Assert.Equal(300, x);
        Assert.Equal((300, 300), s.MonsterCell(0, Died + 2));      // its drops and what its death sets off stay
    }

    [Fact]
    public void The_body_is_on_its_way_while_the_clip_plays_and_a_wall_stops_it()
    {
        if (!Ready) return;
        var free = World(Hyena, true);
        Kill(free);
        Assert.InRange(300 - Searched(free, Died + 0.25).X, 3, 12);
        var walled = World(Hyena, true, (x, _) => x <= 294);
        Kill(walled);
        Assert.InRange(300 - Searched(walled, Died + 2).X, 3, 5);
    }

    [Fact]
    public void A_monster_that_explodes_corpses_looks_where_the_body_lies()
    {
        if (!Ready) return;
        var blast = new CorpseBlast(2, 21, 14, 2, 0);
        int? Near(InstanceSessionPoe2 s) => (int?)typeof(InstanceSessionPoe2).GetMethod("CorpseNear", Any)!.Invoke(s, [(280, 300), (280, 300), 60.0, blast, Died + 2]);
        var (moved, stays) = (World(Hyena, true), World(Hyena, false));
        Kill(moved);
        Kill(stays);
        Assert.Equal(0, Near(moved));       // 20 cells from the place of the death, 6 from the body: its radius is 14
        Assert.Null(Near(stays));
    }

    [Fact]
    public void A_death_the_client_draws_a_clip_for_is_not_followed()
    {
        if (!Ready) return;
        Assert.Null(Clips.Value.OnlyClip(Cultist, "Death", null));
        Assert.NotNull(Clips.Value.OnlyClip(Hyena, "Death", null));
        var s = World(Cultist, true);
        Kill(s);
        Assert.Equal((300, 300), Searched(s, Died + 2));
    }

    [Fact]
    public void It_falls_away_from_the_last_way_it_turned()
    {
        if (!Ready) return;
        var s = World(Hyena, true);
        Put(s, "Facing", Math.PI / 2);
        Kill(s);
        var (x, y) = Searched(s, Died + 2);
        Assert.Equal(300, x);
        Assert.InRange(300 - y, 12, 17);
    }

    // The client could pick a clip by the side of the blow or by the pose of a heavy stun; with our messages it always plays Death (measured).
    [Theory]
    [InlineData(-1, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(1, 0, true)]
    public void Struck_dead_from_any_side_or_in_a_heavy_stun_it_plays_the_same_death(int dx, int dy, bool stunned)
    {
        if (!Ready) return;
        var s = World(Hyena, true);
        if (stunned)
        {
            var poise = (StunPoe2.Poise)typeof(InstanceSessionPoe2).GetMethod("PoiseOf", Any)!.Invoke(s, [0])!;
            (poise.Heavy, poise.StunnedUntil) = (true, Died + 1);
        }
        typeof(InstanceSessionPoe2).GetMethod("TrackHit", Any)!.Invoke(s, [InstanceSkillsPoe2.ActionHit(1, 4096, 0, InstanceSkillsPoe2.HitAngle(dx * 10, dy * 10)), 0, Died]);
        Kill(s);
        var (x, y) = Searched(s, Died + 2);
        Assert.Equal(300, y);
        Assert.InRange(300 - x, 12, 17);
    }
}
