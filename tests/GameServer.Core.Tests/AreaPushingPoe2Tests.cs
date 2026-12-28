using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A monster on its way shoves the player along (InstanceSessionPoe2.AreaPushing.cs), with the real monsters and clips. As recorded once on the official
/// server (27 Dec 2026, 1.0.1; a wolf's lunge): the distance stays at the edge of both sizes, she is neither entered nor thrown back, and the hit lands.</summary>
[Collection(SharedState.Name)]
public sealed class AreaPushingPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public AreaPushingPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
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
            monsters: monsters, random: new Random(1)) { MonsterSkillsEnabled = true, HitTypes = HitTypes.Value, AnimationClips = Clips.Value, MonsterClipMovesOn = true, PlayerBodiesEnabled = true, AreaPushes = on };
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
            .Invoke(s, [0, kit, state, move, s.MonsterCell(0, Began), aim, aim, Began])!;
        _ = sent.Count();
        double ends = (double)Of(State(s, 0), "FreeAt")!;
        Put(State(s, 0), "NextDecision", 1000.0);
        return ends - Began;
    }

    static int Life(InstanceSessionPoe2 s) => (int)Of(s, "_playerLife")!;

    static double Apart(InstanceSessionPoe2 s, double t)
    {
        var (a, b) = (s.MonsterCell(0, t), s.PlayerCellAt(t));
        return Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    }

    // The prowler (body 6, pushiness 60) lunges at a player (4, 30) who stands on its way. "wall": rock four cells behind her.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_lunge_shoves_her_along_at_its_edge(bool on, bool wall)
    {
        if (!Ready) return;
        const int stands = 214;
        var wolf = Monster(Prowler, 200, 200);
        Assert.Equal((6, 60), (wolf.Variety!.Body.Size, wolf.Variety.Pushiness));
        var s = World((stands, 200), on, wall ? (x, _) => x >= stands + 4 : null, wolf);
        if (wall) Put(s, "_playerWalkable", (Func<int, int, bool>)((x, _) => x < stands + 4));
        int before = Life(s);
        double seconds = Uses(s, Approach, (stands, 200)), least = double.PositiveInfinity;
        var her = s.PlayerCellAt(Began);
        var fastest = 0.0;
        for (double t = Began; t < Began + seconds; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count;
            least = Math.Min(least, Apart(s, t));
            var now = s.PlayerCellAt(t);
            fastest = Math.Max(fastest, now.X - her.X);
            Assert.True(now.X >= her.X, "never back towards it");
            her = now;
        }
        var end = s.MonsterCell(0, Began + seconds);
        string all = $"least {least:0.0} she {her} it {end} fastest step {fastest}";
        Assert.True(least >= (on ? 9 : 4), all);       // (off: its clip carries it to her own size, as before)
        Assert.True(Life(s) < before, all);
        if (!on) Assert.Equal((stands, 200), her);
        else if (wall) Assert.InRange(her.X, stands, stands + 3);
        else
        {
            Assert.True(her.X > stands + 1, all);
            Assert.InRange(Apart(s, Began + seconds), 9, 11.5);      // at its edge, not thrown off it
            Assert.True(fastest <= 6, all);
        }
    }

    // A walk's step does the same; one that is hardly more pushy than she is stopped by her.
    [Theory]
    [InlineData(60, true)]
    [InlineData(39, false)]
    public void A_walk_shoves_only_whom_it_outweighs(int pushiness, bool shoves)
    {
        if (!Ready) return;
        var wolf = Monster(Prowler, 200, 200);
        wolf = wolf with { Variety = wolf.Variety! with { Pushiness = pushiness } };
        var s = World((220, 200), true, null, wolf);
        s.MonsterWalkOf(0).Go((260, 200), Began);
        To(s, Began, Began + 1.5);
        var her = s.PlayerCellAt(Began + 1.5);
        Assert.Equal(shoves, her != (220, 200));
        Assert.True(Apart(s, Began + 1.5) >= 9);
    }

    [Fact]
    public void The_area_message_sets_the_bit_only_with_the_switch()
    {
        bool was = AreaInstancePoe2.Pushes;
        try
        {
            AreaInstancePoe2.Pushes = false;
            Assert.Equal("000000", Convert.ToHexString(new AreaInstancePoe2(1, 1, 7, 1).Encode(), 19, 3));
            AreaInstancePoe2.Pushes = true;
            Assert.Equal("000080", Convert.ToHexString(new AreaInstancePoe2(1, 1, 7, 1).Encode(), 19, 3));
        }
        finally { AreaInstancePoe2.Pushes = was; }
    }
}
