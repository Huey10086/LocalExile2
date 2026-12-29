using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Ordinary monsters whose action's clip moves them (InstanceSessionPoe2.MonsterClipMoves.cs), with the real monsters and clips.</summary>
[Collection(SharedState.Name)]
public sealed class MonsterClipMovesPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public MonsterClipMovesPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string SpearWoman = "Metadata/Monsters/Mutewind/MutewindWomanSpearCorroded__", Leap = "EmptyActionMutewindBanditLeap";
    const string Prowler = "Metadata/Monsters/Werewolves/WerewolfProwler1", Approach = "MeleeAtAnimationSpeed2";
    const string Priest = "Metadata/Monsters/UndeadMarakethPriest/UndeadMarakethPriest", Wraith = "Metadata/Monsters/Wraith/WraithSpookyCold";
    const double Began = 4, UnitsPerCell = 250.0 / 23;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
        new[] { "monster-varieties.json", "monster-varieties-later.json" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table(f))).DistinctBy(v => v.Key).ToDictionary());
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);
    static bool Ready => SkillsWestWorldPoe2.Ready;

    static object? Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from);
    static void Put(object to, string field, object? value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static object State(InstanceSessionPoe2 s, int i) => ((IList)Of(s, "_monsterStates")!)[i]!;

    static Poe2Monster Monster(string id, int x, int y)
    {
        var variety = Varieties.Value[id];
        var m = new Poe2Monster(id, 1736, 30, new MonsterObjectPoe2(x, y, 100_000, variety.Components), variety, Level,
            Poe2Monsters.AttackOf(variety, Level), Poe2Monsters.RangedOf(variety, Level));
        return m with { Kit = Poe2MonsterSkills.Build(Kits.Value.Find(id), m) };
    }

    // The monster, which decides nothing by itself, and the player on open ground but where `closed`.
    static InstanceSessionPoe2 World((int X, int Y) player, bool on, Func<int, int, bool>? closed, params Poe2Monster[] monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(1)) { MonsterSkillsEnabled = true, HitTypes = HitTypes.Value, AnimationClips = Clips.Value, MonsterClipMovesOn = on, PlayerBodiesEnabled = true };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (x, y) => closed?.Invoke(x, y) == true ? 0 : 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        for (int i = 0; i < monsters.Length; i++) Put(State(s, i), "NextDecision", 1000.0);
        To(s, 0.1, Began);
        return s;
    }

    static void To(InstanceSessionPoe2 s, double from, double until)
    {
        for (double t = from; t < until - 1e-9; t += 1 / 30.0) _ = s.Tick(t).Count;
        _ = s.Tick(until).Count;
    }

    // One use of a skill of its kit; how long the action lasts.
    static double Uses(InstanceSessionPoe2 s, string effect, (int X, int Y) aim)
    {
        object kit = typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == "KitOf").Invoke(s, [0])!;
        object state = typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == "KitStateOf").Invoke(s, [0])!;
        var move = ((MonsterKit)kit).Moves.First(x => x.Effect == effect);
        var sent = (IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethods(Any).First(m => m.Name == "KitUse")
            .Invoke(s, [0, kit, state, move, s.MonsterCell(0, Began), aim, aim, Began, false])!;
        _ = sent.Count();
        double ends = (double)Of(State(s, 0), "FreeAt")!;
        Put(State(s, 0), "NextDecision", 1000.0);
        return ends - Began;
    }

    static int Life(InstanceSessionPoe2 s) => (int)Of(s, "_playerLife")!;

    // The spear woman's leap: 443 units in its first 672 ms, the blow at 736 ms.
    [Fact]
    public void It_goes_its_clips_way()
    {
        if (!Ready) return;
        var s = World((200, 400), true, null, Monster(SpearWoman, 200, 200));
        double seconds = Uses(s, Leap, (240, 200));
        var clip = Clips.Value.PlayedClip(SpearWoman, "HeavyStrike", (ushort)Of(State(s, 0), "SwingSequence")!, null, seconds)!.Value.Clip;
        var way = Assert.Single(clip.Moves!);
        double each = seconds / clip.Length;
        double Carried(double ms)
        {
            if (ms >= way.To) return way.Path[^1][1] / UnitsPerCell;
            int k = Array.FindIndex(way.Path, p => p[0] > ms);
            var (a, b) = (way.Path[k - 1], way.Path[k]);
            return (a[1] + (b[1] - a[1]) * (ms - a[0]) / (b[0] - a[0])) / UnitsPerCell;
        }
        Assert.Equal((200, 200), s.MonsterCell(0, Began));
        double t = Began;
        foreach (double ms in new[] { 150.0, 336, 500, 672, 900 })
        {
            To(s, t, Began + ms * each);
            t = Began + ms * each;
            var at = s.MonsterCell(0, t);
            Assert.Equal(200, at.Y);
            Assert.InRange(at.X - 200 - Carried(ms), -2, 2);
        }
        Assert.Equal((241, 200), s.MonsterCell(0, Began + 5));

        var still = World((200, 400), false, null, Monster(SpearWoman, 200, 200));
        Uses(still, Leap, (240, 200));
        To(still, Began, Began + 3);
        Assert.Equal((200, 200), still.MonsterCell(0, Began + 3));
    }

    // The leap's shape starts at the spear's tip (7.7 cells ahead) and runs on over 55 cells: a player 75 cells from its start is struck
    // only from where it lands, 41 cells on, and one 104 cells off only with the tip counted from there too.
    [Theory]
    [InlineData(true, 275)]
    [InlineData(true, 304)]
    [InlineData(false, 275)]
    public void Its_hit_lands_from_where_it_is_by_then(bool on, int stands)
    {
        if (!Ready) return;
        var s = World((stands, 200), on, null, Monster(SpearWoman, 200, 200));
        int before = Life(s);
        double seconds = Uses(s, Leap, (stands, 200));
        To(s, Began, Began + 0.6);
        Assert.Equal(before, Life(s));
        To(s, Began + 0.6, Began + seconds + 0.5);
        Assert.Equal(on, Life(s) < before);
    }

    // Clips the simple moves miss, on an ordinary monster. A root motion alone: 200 units (18.4 cells) in the clip's second, at an even pace. A
    // vector of 200 units after a turn to the target: the player has gone a quarter round it, so it goes there and not along its first aim.
    [Theory]
    [InlineData("root", true, 18, 0)]
    [InlineData("root", false, 0, 0)]
    [InlineData("turn", true, 0, 18)]
    [InlineData("turn", false, 18, 0)]
    public void The_bosses_rule_takes_what_the_simple_moves_miss(string kind, bool on, int x, int y)
    {
        if (!Ready) return;
        const string Rig = "Metadata/Monsters/Test/Test.ao";
        string clip = kind == "root" ? "\"root\":[0,50,100,150,200]"
            : "\"moves\":[{\"from\":500,\"to\":1000,\"mode\":\"Everything\",\"path\":[[500,0],[1000,200]]}],\"turns\":[{\"at\":0,\"end\":400,\"kind\":\"update\",\"data\":[0,0,1]}]";
        var clips = Poe2AnimationClips.Parse("{\"animations\":{\"Melee\":[1,false]},\"fallbacks\":{},\"gaps\":[],\"rigs\":{\"" + Rig + "\":{\"amd\":\"t.amd\",\"clips\":{\"go\":{\"length\":1000,"
            + clip + "}}}},\"varieties\":{\"" + Priest + "\":{\"aos\":[\"" + Rig + "\"],\"skills\":{},\"slowToIdle\":false,\"usesAnimationLength\":true,\"acts\":{\"Melee\":{\"pool\":[{\"clip\":\"go\"}]}}}}}");
        var s = World((240, 200), true, null, Monster(Priest, 200, 200));
        (s.AnimationClips, s.MonsterClipRule) = (clips, on);
        double scale = (Varieties.Value[Priest].ModelSizeMultiplier is > 0 and var size ? size : 100) / 100.0;
        const ushort Sequence = 0x8001;
        Put(State(s, 0), "SwingSequence", Sequence);
        typeof(InstanceSessionPoe2).GetMethod("StartClipMove", Any)!.Invoke(s, [0, "Melee", (200, 200), (240, 200), 1000, Sequence, 1.0, Began, false, false]);
        typeof(InstanceSessionPoe2).GetMethod("MonsterClipMoves", Any)!.Invoke(s, [0, "Melee", 1.0, (200, 200), (240, 200), Sequence, (Func<double, double>)(_ => 1), Began, null]);
        if (kind == "turn") s.Walk.Place(200, 240, Began);
        To(s, Began, Began + 1.5);
        var at = s.MonsterCell(0, Began + 1.5);
        Assert.InRange(at.X - 200, x * scale - 2, x * scale + 2);
        Assert.InRange(at.Y - 200, y * scale - 2, y * scale + 2);
    }

    // Everything stops it: a wall, and the player's body.
    [Fact]
    public void A_wall_and_a_body_stop_it()
    {
        if (!Ready) return;
        var walled = World((200, 400), true, (x, _) => x is > 220 and < 224, Monster(SpearWoman, 200, 200));
        Uses(walled, Leap, (240, 200));
        To(walled, Began, Began + 3);
        Assert.InRange(walled.MonsterCell(0, Began + 3).X, 210, 220);

        // The player's body (4 cells) stops one whose pushiness is not more than 9 above the player's 30. The Spear Woman's is 40: this leap stays on the ground (its clip has no
        // leave_ground), so she shoves the player aside and goes her whole way, by the client's rule; seen on the official server (28 Dec 2026) of a Rhoa's charge, with 40 too.
        var spear = Monster(SpearWoman, 200, 200);
        Assert.Equal(40, spear.Variety!.Pushiness);
        foreach (var (pushiness, least, most) in new[] { (39, 215, 221), (40, 236, 246) })
        {
            var s = World((225, 200), true, null, spear with { Variety = spear.Variety with { Pushiness = pushiness } });
            Uses(s, Leap, (225, 200));
            To(s, Began, Began + 3);
            Assert.InRange(s.MonsterCell(0, Began + 3).X, least, most);
        }

        var crowd = World((200, 400), true, null, Monster(SpearWoman, 200, 200), Monster(Priest, 215, 200));
        Uses(crowd, Leap, (240, 200));
        To(crowd, Began, Began + 3);
        Assert.InRange(crowd.MonsterCell(0, Began + 3).X, 206, 213);
    }

    [Fact]
    public void Frozen_it_waits_and_a_knock_back_ends_it()
    {
        if (!Ready) return;
        var s = World((200, 400), true, null, Monster(SpearWoman, 200, 200));
        Uses(s, Leap, (240, 200));
        To(s, Began, Began + 0.3);
        s.FreezeMonster(0, Began + 1.3);
        To(s, Began + 0.3, Began + 0.4);
        var held = s.MonsterCell(0, Began + 0.4);
        Assert.InRange(held.X, 201, 235);
        To(s, Began + 0.4, Began + 1.3);
        Assert.Equal(held, s.MonsterCell(0, Began + 1.3));
        To(s, Began + 1.3, Began + 3);
        Assert.InRange(s.MonsterCell(0, Began + 3).X, 239, 242);

        var pushed = World((200, 400), true, null, Monster(SpearWoman, 200, 200));
        Uses(pushed, Leap, (240, 200));
        To(pushed, Began, Began + 0.3);
        // 4 cells by her pushiness back from there, and no further on.
        int back = -Poe2Knockback.Offset(InstanceSkillsPoe2.HitAngle(-1, 0), 0, Monster(SpearWoman, 200, 200).Variety!.Pushiness).X;
        Assert.InRange(back, 1, 6);
        var from = pushed.MonsterCell(0, Began + 0.3);
        typeof(InstanceSessionPoe2).GetMethod("PushMonster", Any)!.Invoke(pushed, [0, InstanceSkillsPoe2.HitAngle(-1, 0), (short)0, Began + 0.3]);
        To(pushed, Began + 0.3, Began + 3);
        Assert.InRange(pushed.MonsterCell(0, Began + 3).X, from.X - back - 1, from.X - back);
    }

    // A Prowler's approaching attack: 13.8 cells, and its circle is taken from where it stands then.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_sweep_that_goes_with_it_strikes_from_its_new_place(bool on)
    {
        if (!Ready) return;
        var s = World((222, 200), on, null, Monster(Prowler, 200, 200));
        int before = Life(s);
        double seconds = Uses(s, Approach, (222, 200));
        To(s, Began, Began + seconds + 0.5);
        if (on) Assert.InRange(s.MonsterCell(0, Began + 3).X, 210, 218);
        Assert.Equal(on, Life(s) < before);
    }

    // The everyday swing of a monster of its own accord: 11.5 cells towards its foe, stopped by its body.
    [Fact]
    public void An_everyday_swing_moves_it_too()
    {
        if (!Ready) return;
        var priest = Monster(Priest, 200, 200);
        int reach = priest.Variety!.MaximumAttackDistance;
        var s = World((200 + reach, 200), true, null, priest);
        int before = Life(s);
        Put(State(s, 0), "NextDecision", Began);
        double? moved = null;
        for (double t = Began; t < Began + 4; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count;
            if (moved is null && Of(State(s, 0), "MovesIn") is not null) moved = t;
        }
        Assert.NotNull(moved);
        Assert.True(Life(s) < before);
        // Never into the player's body.
        Assert.True(200 + reach - s.MonsterCell(0, Began + 4).X >= 4);
    }

    // A swing soon after the last one goes on with its `then` chain (0.6 s after its end, whatever is done meanwhile), a later one begins again.
    [Theory]
    [InlineData(2, 0.0, "0 1 0 1")]
    [InlineData(2, 0.55, "0 1 0 1")]
    [InlineData(2, 0.65, "0 0 0 0")]
    [InlineData(3, 0.3, "0 1 2 0")]
    [InlineData(1, 0.0, "0 0 0 0")]
    public void A_swing_goes_on_with_its_chain(int parts, double pause, string wanted)
    {
        if (!Ready || !Poe2AnimationClips.ThenFirstPart || !Poe2AnimationClips.ThenNextPart) return;
        const string Rig = "Metadata/Monsters/Test/Test.ao";
        string then = string.Join(",", Enumerable.Range(1, parts - 1).Select(n => "[{\"clip\":\"go" + n + "\"}]"));
        var clips = Poe2AnimationClips.Parse("{\"animations\":{\"Melee\":[1,false],\"Throw\":[56,false]},\"fallbacks\":{},\"gaps\":[],\"rigs\":{\"" + Rig + "\":{\"amd\":\"t.amd\",\"clips\":{"
            + string.Join(",", Enumerable.Range(0, 3).Select(n => "\"go" + n + "\":{\"length\":" + (1000 + 100 * n) + ",\"events\":{\"contact\":[" + (400 + 100 * n) + "]}}"))
            + ",\"other\":{\"length\":200}}}},\"varieties\":{\"" + Priest + "\":{\"aos\":[\"" + Rig + "\"],\"skills\":{},\"slowToIdle\":false,\"usesAnimationLength\":true,\"acts\":{\"Melee\":{\"pool\":[{\"clip\":\"go0\"}],\"then\":["
            + then + "]},\"Throw\":{\"pool\":[{\"clip\":\"other\"}]}}}}}");
        var s = World((240, 200), true, null, Monster(Priest, 200, 200));
        s.AnimationClips = clips;
        string? Take(string key, double at, ushort sequence)
        {
            Put(State(s, 0), "SwingSequence", sequence);
            return (string?)typeof(InstanceSessionPoe2).GetMethod("TakeChainPart", Any)!.Invoke(s, [0, key, at]);
        }
        void Ends(double at) => typeof(InstanceSessionPoe2).GetMethod("ChainEnds", Any)!.Invoke(s, [0, at]);
        var played = new List<string>();
        double t = Began;
        for (ushort n = 0; n < 4; n++)
        {
            string key = Take("Melee", t, (ushort)(0x8001 + 2 * n))!;
            var swing = clips.Swing(Priest, key, 0x8001, null, (0, 6), (0, 6), 1, true).Timing!;
            played.Add(swing.Clip[^1..]);
            t += swing.DurationSeconds;
            Ends(t);
            // An action of another key in the pause leaves the chain alone.
            if (pause > 0.2) { Assert.Equal("Throw", Take("Throw", t, (ushort)(0x8002 + 2 * n))); Ends(t + 0.2); }
            t += pause;
        }
        Assert.Equal(wanted, string.Join(" ", played));
    }

    // A dash without a leap in its clip goes the clip's own way, 98 cells through bodies up to a wall, not to its target's cell.
    [Fact]
    public void A_wraiths_dash_goes_past_its_target()
    {
        if (!Ready) return;
        var s = World((230, 200), true, (x, _) => x > 330, Monster(Wraith, 200, 200));
        Uses(s, "GraveyardGhostDashToTarget", (230, 200));
        To(s, Began, Began + 3);
        Assert.InRange(s.MonsterCell(0, Began + 3).X, 295, 300);
    }
}
