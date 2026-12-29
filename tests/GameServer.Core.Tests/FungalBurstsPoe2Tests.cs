using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The fungal mushrooms, the pits of the Rotten Druid's swamp, the medallions and the captured souls against the one recording of the official server that has
/// them (28 Dec 2026, 1.0.1; Agents/docs/poe2-act1-bosses.md). The numbers are the recording's.</summary>
[Collection(SharedState.Name)]
public class FungalBurstsPoe2Tests : SharedState
{
    static string? Data()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "data", "poe2", "monster-varieties.json"))) return Path.Combine(at.FullName, "data", "poe2");
        return null;
    }

    static ushort Code(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    static uint Who(byte[] m) => m.Length > 6 ? BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) : 0;

    static ServerObjectPoe2 Mushroom(int x, int y, bool pit = false) => new(pit ? InstanceSessionPoe2.FungalPit : InstanceSessionPoe2.FungalSpawner, x, y,
        ["Positioned", "StateMachine", "BaseEvents", "Animated"], SharedStates: pit ? [0, 0] : [0]) { StateDefaults = pit ? [("burst", 0), ("hidden", 0)] : [("burst", 0)] };

    sealed class Place(InstanceSessionPoe2 session)
    {
        public readonly InstanceSessionPoe2 S = session;
        public readonly List<(double At, byte[] M)> Sent = [];
        public double Now;
        public void Run(double until) { for (; Now < until; Now += 0.01) foreach (var m in S.Tick(Now)) Sent.Add((Now, m)); }
        // When the n-th object's state went on for the first time.
        public double? Burst(int n) => Sent.Where(m => Code(m.M) == 0x2f9 && Who(m.M) == S.ServerObjectId(n)).Select(m => (double?)m.At).FirstOrDefault();
    }

    static Place? Woods((int X, int Y) her, params ServerObjectPoe2[] objects)
    {
        if (Data() is not { } data) return null;
        var kinds = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"));
        if (!kinds.TryGetValue(InstanceSessionPoe2.FungalDaemon, out var kind)) return null;   // (a data file from before)
        var burst = FungalBurstPoe2.Of(TablesPoe2.Skills(Path.Combine(data, "monster-skills.json")).Find(InstanceSessionPoe2.FungalDaemon), 6);
        Assert.NotNull(burst);
        var level = new Poe2Monsters.LevelStats(6, 100, 10, 10, 10, 10, 10);
        var daemons = Enumerable.Range(0, objects.Length).Select(_ => new Poe2Monster(InstanceSessionPoe2.FungalDaemon, 1, 6, new MonsterObjectPoe2(objects[0].GridX, objects[0].GridY, 100,
            MonsterObjectPoe2.BaseComponents), kind, level, new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1)) { Dormant = true }).ToList();
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: her.X, GridY: her.Y, Life: 10_000), serverObjects: objects, monsters: daemons, random: new Random(1))
        {
            AnimationClips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")), Buffs = Poe2Buffs.Load(Path.Combine(data, "buffs.json")), VoiceLines = Poe2VoiceLines.Empty,
            FungalBurst = burst, GroundEffectsEnabled = true, GroundEffectTable = Poe2GroundEffects.Load(Path.Combine(data, "ground-effects.json")),
        };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return new(s);
    }

    // Seven bursts with her 12.8 to 14.3 cells off.
    [Theory]
    [InlineData(13, true)]
    [InlineData(17, false)]
    public void A_mushroom_bursts_when_she_comes_near(int cells, bool bursts)
    {
        if (Woods((400, 400), Mushroom(400 + cells, 400)) is not { } woods) return;
        woods.Run(1);
        Assert.Equal(bursts, woods.Burst(0) is not null);
    }

    // A neighbour 12 cells on follows after a third of a second, one 16 cells further does not.
    [Fact]
    public void It_sets_off_its_neighbour()
    {
        if (Woods((400, 400), Mushroom(413, 400), Mushroom(425, 400), Mushroom(441, 400)) is not { } woods) return;
        woods.Run(2);
        Assert.InRange(woods.Burst(1)!.Value - woods.Burst(0)!.Value, 0.30, 0.37);
        Assert.Null(woods.Burst(2));
    }

    // The daemon comes at once, its blow is felt 0.9 s after the burst (recorded: 11 of her life at level 6, 9.8 cells off), its ground hurts on; the daemon goes after 4.8 s.
    [Fact]
    public void What_comes_out_of_it_strikes_and_leaves_its_ground()
    {
        if (Woods((400, 400), Mushroom(409, 400)) is not { } woods) return;
        woods.Run(0.8);
        double burst = woods.Burst(0)!.Value;
        uint daemon = woods.S.MonsterId(0);
        Assert.InRange(woods.Sent.First(m => Code(m.M) == InstanceProtocolPoe2.CreateObjectId && Who(m.M) == daemon).At - burst, 0.02, 0.06);
        Assert.Equal(10_000, woods.S.PlayerLife);
        woods.Run(burst + 0.92);
        double lost = 10_000 - woods.S.PlayerLife;
        Assert.InRange(lost, 8, 20);
        woods.Run(burst + 3);
        Assert.True(10_000 - woods.S.PlayerLife > lost, "the ground did nothing");
        woods.Run(burst + 5);
        Assert.Contains(woods.Sent, m => Code(m.M) == 0x2fa && Who(m.M) == daemon && m.At > burst + 4.7);
    }

    // The fourteen pits where they lie, she where she stood; seconds after the first three.
    [Fact]
    public void The_pits_of_the_swamp_go_off_in_the_recorded_order()
    {
        (int X, int Y, double At)[] pits =
        [
            (833, 1160, 0), (839, 1151, 0), (829, 1146, 0), (848, 1159, .266), (822, 1161, .363), (848, 1168, .530), (812, 1152, .631),
            (849, 1178, .733), (803, 1162, .957), (835, 1176, 1.001), (806, 1173, 1.228), (830, 1187, 1.325), (818, 1177, 1.43), (818, 1189, 1.594),
        ];
        if (Woods((820, 1134), [.. pits.Select(p => Mushroom(p.X, p.Y, pit: true))]) is not { } woods) return;
        woods.Run(1);
        Assert.All(Enumerable.Range(0, pits.Length), n => Assert.Null(woods.Burst(n)));
        foreach (var m in woods.S.PitsBurst(1)) woods.Sent.Add((1, m));
        woods.Run(4);
        for (int n = 0; n < pits.Length; n++) Assert.InRange(woods.Burst(n)!.Value - 1, pits[n].At - 0.2, pits[n].At + 0.2);
        // Each is told twice: burst, and hidden a second later.
        Assert.All(Enumerable.Range(0, pits.Length), n => Assert.Equal(2, woods.Sent.Count(m => Code(m.M) == 0x2f9 && Who(m.M) == woods.S.ServerObjectId(n))));
        Assert.Empty(woods.S.PitsBurst(4));
    }

    [Fact]
    public void With_the_switch_off_nothing_bursts()
    {
        bool before = InstanceSessionPoe2.FungalBursts;
        try
        {
            InstanceSessionPoe2.FungalBursts = false;
            if (Woods((400, 400), Mushroom(405, 400)) is not { } woods) return;
            woods.Run(2);
            Assert.Null(woods.Burst(0));
        }
        finally { InstanceSessionPoe2.FungalBursts = before; }
    }

    static (InstanceSessionPoe2 S, Array Life)? Crypt(string boss, int cells, bool medallion)
    {
        if (Data() is not { } data) return null;
        var kinds = TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json"));
        var table = TablesPoe2.Bosses(Path.Combine(data, "bosses.json"));
        var level = new Poe2Monsters.LevelStats(8, 100, 10, 10, 10, 10, 10);
        var attack = new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1);
        Poe2Monster Made(string id, bool dormant) => new(id, 1, 8, new MonsterObjectPoe2(400, 400, dormant ? 50u : 100_000u, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", "spirits"], Skills: table.Find(id) is { } b ? Poe2Bosses.SkillsFor(b, 8, attack) : null),
            kinds[id] with { Components = MonsterObjectPoe2.BaseComponents, SharedStates = null }, level, attack) { Dormant = dormant };
        List<Poe2Monster> monsters = [Made(boss, false), .. Enumerable.Range(0, 7).Select(_ => Made(InstanceSessionPoe2.CapturedSoul, true))];
        string type = boss == Act1BossScripts.Draven ? Act1BossScripts.DravensMedallion : Act1BossScripts.AsiniasMedallion;
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - cells, GridY: 400, Life: 50_000_000), monsters: monsters, random: new Random(1),
            serverObjects: medallion ? [new ServerObjectPoe2(type, 400, 399, ["Positioned", "BaseEvents", "Animated", "StateMachine", "TriggerableBlockage"], SharedStates: [0]) { StateDefaults = [("activated", 0)] }] : [])
        {
            AnimationClips = TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")), BossTable = table, MonsterSkillsEnabled = true, VoiceLines = Poe2VoiceLines.Empty,
            BossMarkers = [new Poe2Areas.PlacedObject(InstanceSessionPoe2.SoulPlace, null, null, 440, 400, 0)],
        };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return (s, (Array)typeof(InstanceSessionPoe2).GetField("_monsterLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!);
    }

    // Recorded: "activated" as she came within 100 cells, the boss's scene 3.76 and 3.36 s later; at 101.6 cells nothing.
    [Theory]
    [InlineData(Act1BossScripts.Draven, 99, 3.75)]
    [InlineData(Act1BossScripts.Asinia, 99, 3.35)]
    [InlineData(Act1BossScripts.Draven, 102, 0)]
    public void The_medallion_starts_the_scene(string boss, int cells, double after)
    {
        if (Crypt(boss, cells, true) is not { } crypt) return;
        var place = new Place(crypt.S);
        place.Run(6);
        if (after == 0) { Assert.Null(place.Burst(0)); return; }
        double activated = place.Burst(0)!.Value;
        Assert.InRange(activated, 0, 0.3);
        double rises = place.Sent.First(m => Code(m.M) == InstanceSkillsPoe2.ActionStartedId && Who(m.M) == crypt.S.MonsterId(0)).At;
        Assert.InRange(rises - activated, after - 0.02, after + 0.15);
    }

    // Recorded: a soul rises at 44 % of his life, walks at him with 7 cells a second and is gone into him from 20.6 cells; the others die with him, 2.7 s later.
    [Fact]
    public void A_captured_soul_walks_into_Draven()
    {
        if (Crypt(Act1BossScripts.Draven, 90, true) is not { } crypt) return;
        var place = new Place(crypt.S);
        var type = crypt.Life.GetType().GetElementType()!;
        void Life(double share) => crypt.Life.SetValue(Convert.ChangeType((int)(100_000 * share), type), 0);
        place.Run(16);
        Life(0.45);
        place.Run(16.5);
        Assert.Empty(crypt.S.Souls);
        Life(0.43);
        place.Run(16.8);
        int soul = Assert.Single(crypt.S.Souls);
        Assert.Equal((440, 400), crypt.S.MonsterCell(soul, 16.8));
        place.Run(40);
        Assert.Empty(crypt.S.Souls);
        Assert.Contains(place.Sent, m => Code(m.M) == 0x2fa && Who(m.M) == crypt.S.MonsterId(soul));
        // At 25 % three more have been due; he dies before they arrive.
        Life(0.25);
        place.Run(40.5);
        int[] rest = [.. crypt.S.Souls];
        Assert.Equal(3, rest.Length);
        foreach (var m in crypt.S.AsPlayer(() => crypt.S.DamageMonster(0, 1_000_000, place.Now, pastShield: true, kill: true))) place.Sent.Add((place.Now, m));
        double died = place.Now;
        place.Run(died + 2.5);
        Assert.Equal(3, crypt.S.Souls.Count);
        place.Run(died + 3);
        Assert.Empty(crypt.S.Souls);
    }
}
