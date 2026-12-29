using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The tormented spirit of the Hunting Grounds against the one recording of the official server that has it (28 Dec 2026, 1.0.1; Agents/docs/poe2-tormented-spirits.md).</summary>
[Collection(SharedState.Name)]
public class TormentedSpiritPoe2Tests : SharedState
{
    const string Plain = "Metadata/Monsters/BrambleMonkey/BrambleMonkey1";

    sealed record Hunt(InstanceSessionPoe2 Session, List<(double At, byte[] Message)> Sent, IReadOnlyList<int> Pack, int Rare, List<string> Flags)
    {
        public double Now;
        public void Run(double until, Action<double>? each = null)
        {
            for (; Now < until; Now += 0.05)
            {
                foreach (var m in Session.Tick(Now)) Sent.Add((Now, m));
                each?.Invoke(Now);
            }
        }
        public void Kill(int i) { foreach (var m in Session.AsPlayer(() => Session.DamageMonster(i, 1_000_000, Now, pastShield: true, kill: true))) Sent.Add((Now, m)); }
        public double? First(ushort code, uint id) => Sent.Where(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == code && s.Message.Length > 6 && BinaryPrimitives.ReadUInt32BigEndian(s.Message.AsSpan(2)) == id).Select(s => (double?)s.At).FirstOrDefault();
    }

    static void Within(double value, double least, double most) => Assert.True(value >= least && value <= most, $"{value:F2} is not in {least} to {most}");

    static string? Data()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, "data", "poe2", "monster-varieties.json"))) return Path.Combine(at.FullName, "data", "poe2");
        return null;
    }

    // She stands at 400; the spirit waits 20 cells on; packs of three stand 60, 160 and 260 cells on, a rare one 685 cells from the spirit, as recorded.
    static Hunt? Begin(params string[] flags) => Begin(flags, []);

    static Hunt? Begin(string[] flags, ServerObjectPoe2[] objects, int linedUp = 0, Func<int, int, bool>? walkable = null)
    {
        if (Data() is not { } data) return null;
        var kinds = Poe2Monsters.Load(Path.Combine(data, "monster-varieties.json"));
        string plain = kinds.ContainsKey(Plain) ? Plain : kinds.Keys.First(k => k.EndsWith("BrambleMonkey1", StringComparison.Ordinal));
        if (!kinds.ContainsKey(InstanceSessionPoe2.SpiritFlees)) return null;     // (a data file from before)
        var level = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        Poe2Monster Made(string id, int x, bool dormant = false, MonsterRarity rarity = MonsterRarity.Normal) => new(id, 1, 10,
            new MonsterObjectPoe2(x, 400, 1000, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }, kinds[id] with { MaxAgroRange = 1, MinAgroRange = 1 }, level, new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1)) { Dormant = dormant };
        List<Poe2Monster> monsters = [.. new[] { 460, 464, 468, 560, 564, 568, 660, 664, 668 }.Select(x => Made(plain, x)), Made(plain, 1105, rarity: MonsterRarity.Rare),
            Made(InstanceSessionPoe2.SpiritFlees, 420, true), Made(InstanceSessionPoe2.SpiritHelper, 420, true), Made(InstanceSessionPoe2.SpiritStag, 420, true)];
        // (behind the rest, so that the numbers above stay: plain ones every 80 cells in the other direction)
        monsters.AddRange(Enumerable.Range(1, linedUp).Select(n => new Poe2Monster(plain, 1, 10, new MonsterObjectPoe2(400, 400 + 80 * n, 1000, MonsterObjectPoe2.BaseComponents),
            kinds[plain] with { MaxAgroRange = 1, MinAgroRange = 1 }, level, new Poe2Monsters.Attack(1, 1, 1000, 10, 1, 1))));
        List<string> had = [.. flags];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400, GridY: 400, Life: 50_000), monsters: monsters, random: new Random(1), questFlags: flags, serverObjects: objects, walkable: walkable,
            onQuestFlags: f => { had.Clear(); had.AddRange(f); })
        {
            AnimationClips = Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json")), Buffs = Poe2Buffs.Load(Path.Combine(data, "buffs.json")), SpiritPlace = (420, 400), VoiceLines = Poe2VoiceLines.Empty,
        };
        s.SightRange = false;       // the rare one stands 700 cells off and is killed there by the test
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return new(s, [], [.. Enumerable.Range(0, 9)], 9, had);
    }

    static void Follows(Hunt h, double t) { if (h.Session.SpiritMonster >= 0 && h.Session.SpiritHost is null) h.Session.Walk.SetCell(h.Session.MonsterCell(h.Session.SpiritMonster, t).X - 30, 400, t); }

    [Fact]
    public void Without_Delwyns_talk_the_spirit_waits()
    {
        if (Begin() is not { } h) return;
        h.Run(20);
        Assert.Equal(-1, h.Session.SpiritMonster);
    }

    // Recorded: it is there 1.56 s after the flag and runs 3.77 s after it, at some 28 cells a second.
    [Fact]
    public void After_his_talk_it_appears_and_runs()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Run(3.6);
        Within(h.First(InstanceProtocolPoe2.CreateObjectId, h.Session.MonsterId(10))!.Value, 1.5, 1.65);
        Assert.Equal(420, h.Session.MonsterCell(10, 3.6).X);
        h.Run(5.0, t => Follows(h, t));
        Within(h.Session.MonsterCell(10, 5.0).X - 420, 20, 45);
    }

    // Recorded: six stops, five of them when she was 52 to 68 cells behind.
    [Fact]
    public void It_waits_for_her()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Run(20);
        int stands = h.Session.MonsterCell(10, 20).X;
        Within(stands - 400, 50, 66);
        h.Session.Walk.SetCell(stands - 30, 400, 20);
        h.Run(21.5);
        Assert.True(h.Session.MonsterCell(10, 21.5).X > stands + 15);
    }

    // Ours: some areas come without a rare monster (seen in two rehearsals: it ran from pack to pack for good), or she has killed them all.
    [Fact]
    public void Without_a_rare_monster_it_enters_another_when_its_time_is_up()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Kill(h.Rare);
        h.Run(90, t => Follows(h, t));
        Assert.NotNull(h.Session.SpiritHost);
        Assert.Contains(h.Session.SpiritHost.Value, h.Pack);
    }

    // Recorded, one hunt: 0.0025 more in each of 30 frames a second while it waits (0.627 after 8.4 s), 0.033 less when she has come, never below 0.
    [Fact]
    public void It_grows_angrier_while_it_waits()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        List<(double At, float Anger)> Told() => [.. h.Sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m.Message) == InstanceGealPoe2.SetVariablesId
                && m.Message.AsSpan(m.Message.Length - 12, 4).SequenceEqual(new byte[] { 0x01, 0x62, 0x8a, 0x76 }) && m.Message[^5] == 0x0c)
            .Select(m => (m.At, BinaryPrimitives.ReadSingleLittleEndian(m.Message.AsSpan(m.Message.Length - 4))))];
        h.Run(12);
        var told = Told();
        double stood = told.First(x => x.Anger > 0).At;
        Assert.All(told.Where(x => x.At < stood), x => Assert.Equal(0, x.Anger));
        Within(told[^1].Anger, (12 - stood) * 0.075 - 0.02, (12 - stood) * 0.075 + 0.02);
        h.Run(12 + told[^1].Anger / 0.99 + 0.5, t => Follows(h, t));
        Assert.Equal(0, Told()[^1].Anger);
    }

    // Recorded, 42 of 42: the step is the kind's experience multiplier and comes with the kill of a touched one; one it never came near gives nothing (18 of 19).
    [Fact]
    public void Its_power_is_the_touched_monsters_killed_before_it_enters_one()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Run(4.5, t => Follows(h, t));
        Assert.Contains(0, h.Session.SpiritTouched);
        Assert.DoesNotContain(8, h.Session.SpiritTouched);
        Assert.Equal(1.2, h.Session.MonsterAttackSpeed(0), 3);
        Assert.Equal(1.0, h.Session.MonsterAttackSpeed(8), 3);
        Assert.Equal(30, h.Session.MonsterResistance(0, Poe2DamageType.Cold, 4.5) - h.Session.MonsterResistance(8, Poe2DamageType.Cold, 4.5));
        h.Kill(8);
        Assert.Equal(0, h.Session.SpiritPower);
        h.Kill(0); h.Kill(1);
        Assert.Equal(140, h.Session.SpiritPower);
    }

    // Recorded: it entered a rare one 40 cells off (after 51 s, 27 of them waiting or slow; here it never waits), which nothing hurt for 2.78 s; from then on a stag every 10.1 s at the least; its host's death ends the hunt.
    [Fact]
    public void It_enters_a_rare_monster_and_calls_the_stag_beside_it()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Run(120, t => { Follows(h, t); if (h.Session.SpiritHost is not null && double.IsNaN(entered)) { entered = t; h.Run(t + 0.5); h.Kill(h.Rare); alive = h.Session.MonsterAliveInWorld(h.Rare); } });
        Within(entered, 24, 31);
        Assert.True(alive);
        Assert.Equal(h.Rare, h.Session.SpiritHost);
        Assert.Contains(InstanceSessionPoe2.HuntSucceeds, h.Flags);
        double first = h.First(InstanceProtocolPoe2.CreateObjectId, h.Session.MonsterId(12))!.Value;
        Within(first - entered, 4.1, 4.5);     // 1.99 + 0.82 + 1.45
        var stags = h.Sent.Where(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceProtocolPoe2.CreateObjectId && BinaryPrimitives.ReadUInt32BigEndian(s.Message.AsSpan(2)) == h.Session.MonsterId(12)).Select(s => s.At).ToList();
        Assert.All(stags.Zip(stags.Skip(1)), p => Within(p.Second - p.First, 10.0, 10.3));
        Assert.DoesNotContain(InstanceSessionPoe2.HuntDone[0], h.Flags);
        h.Kill(h.Rare);
        h.Run(h.Now + 15);
        Assert.Contains(InstanceSessionPoe2.HuntDone[0], h.Flags);
        Assert.False(h.Session.MonsterAliveInWorld(11));
    }

    // Recorded: the helper stands where its host stands, at every moment and not only when it calls. In our game (29 Dec) it was up to 241 cells behind.
    [Fact]
    public void The_helper_stands_on_its_host()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Run(62, t => Follows(h, t));
        int host = h.Session.SpiritHost!.Value;
        h.Session.StandBossAt(host, (1185, 440), h.Now);     // 80 cells on, still in her sight
        int before = h.Sent.Count;
        h.Run(h.Now + 5);
        const int helper = 11;
        Assert.Equal(h.Session.MonsterCell(host, h.Now), h.Session.MonsterCell(helper, h.Now));
        int placed = h.Sent.Skip(before).Count(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceMovementPoe2.TeleportId && BinaryPrimitives.ReadUInt32BigEndian(s.Message.AsSpan(2)) == h.Session.MonsterId(helper));
        Assert.True(placed is >= 148 and <= 153, $"{placed} times in 5 s, she at {h.Session.Walk.Cell(h.Now)}");     // recorded: 1030 in 34 s, 30.3 a second (the test's own steps are 0.05 s)
    }

    // Recorded at each of four stags: parts 0 and 1 once with the clip's contact (S->C 0x1fa), in the frame of the first two strikes. The bytes from the clip's number to the place are the recorded ones.
    [Fact]
    public void The_stag_tells_its_two_parts_at_its_contact()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        h.Run(75, t => Follows(h, t));
        uint stag = h.Session.MonsterId(12);
        List<(double At, byte[] Message)> Of(ushort code) => [.. h.Sent.Where(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == code && s.Message.Length > 17 && BinaryPrimitives.ReadUInt32BigEndian(s.Message.AsSpan(2)) == stag)];
        var (made, parts, strikes) = (Of(InstanceProtocolPoe2.CreateObjectId), Of(InstanceSkillsPoe2.TriggeredAtEventId), Of(InstanceSkillsPoe2.TriggeredActionId));
        Assert.NotEmpty(made);
        Assert.True(parts.Count >= 2);
        Assert.Equal([ActorSkillsPoe2.FirstSkillId, ActorSkillsPoe2.FirstSkillId + 1], parts.Take(2).Select(p => BinaryPrimitives.ReadUInt32BigEndian(p.Message.AsSpan(13))));
        Assert.All(parts.Take(2), p =>
        {
            Within(p.At - made[0].At, 1.80, 1.96);
            Assert.Equal(strikes[0].At, p.At);
            Assert.Contains("000000003FECCCCD9B8D00000000C2A768CF" + new string('0', 36), Convert.ToHexString(p.Message));
        });
    }

    double entered = double.NaN;
    bool alive;

    // Recorded once, in this order: cells from her and the angle to the direction of the host, from the four stags' cells.
    [Fact]
    public void The_stags_stand_where_the_recorded_ones_did()
    {
        if (Begin(InstanceSessionPoe2.HuntBegins) is not { } h) return;
        List<(double Cells, double Degrees)> seen = [];
        bool there = false;
        h.Run(80, t =>
        {
            Follows(h, t);
            bool now = h.Session.MonsterAliveInWorld(12);
            if (now && !there)
            {
                var (stag, host, her) = (h.Session.MonsterCell(12, t), h.Session.MonsterCell(11, t), h.Session.Walk.Cell(t));
                double turn = (Math.Atan2(stag.Y - her.Y, stag.X - her.X) - Math.Atan2(host.Y - her.Y, host.X - her.X)) * 180 / Math.PI;
                seen.Add((Math.Sqrt(Math.Pow(stag.X - her.X, 2) + Math.Pow(stag.Y - her.Y, 2)), Math.IEEERemainder(turn, 360)));
            }
            there = now;
        });
        Assert.True(seen.Count >= 4, $"{seen.Count}");
        foreach (var (was, now) in new[] { (41.4, -32.5), (9.0, -153.0), (44.5, 19.5), (47.9, 124.5) }.Zip(seen))
        {
            Within(now.Cells, was.Item1 - 1, was.Item1 + 1);
            Within(now.Degrees, was.Item2 - 6, was.Item2 + 6);
        }
    }

    // Recorded: 29 and 15 damage of the lightning at level 10.
    [Fact]
    public void The_stags_lightning_hits_as_hard_as_recorded()
    {
        var (least, most) = Act1BossScripts.SpellDamage(10, 3.75, more: 1 / Act1BossScripts.UniqueDamage, minFloat: 0.5, maxFloat: 1.5);
        Within(29, least, most);
    }

    // Recorded: 51 s of flight. In a rehearsal on the real level it ran on for minutes, from one untouched monster to the next.
    [Fact]
    public void After_its_time_it_makes_for_a_rare_one_though_others_are_nearer()
    {
        if (Begin([InstanceSessionPoe2.HuntBegins], [], 60) is not { } h) return;
        bool on = InstanceSessionPoe2.SpiritWay;
        InstanceSessionPoe2.SpiritWay = false;     // (with it on, it makes for the rare one from the start)
        try
        {
        void Beside(double t) { if (h.Session.SpiritMonster >= 0 && h.Session.SpiritHost is null) { var c = h.Session.MonsterCell(h.Session.SpiritMonster, t); h.Session.Walk.SetCell(c.X, c.Y - 20, t); } }
        h.Run(54, Beside);
        Assert.Null(h.Session.SpiritHost);
        int away = h.Session.MonsterCell(h.Session.SpiritMonster, h.Now).Y;
        Assert.True(away > 700, $"it is at {away}");
        h.Run(140, Beside);
        Assert.Equal(h.Rare, h.Session.SpiritHost);
        }
        finally { InstanceSessionPoe2.SpiritWay = on; }
    }

    static readonly string[] HisStates = ["chase_state", "in_maps", "sacred_encounter"];

    // Recorded: he runs to some 18 cells short of her, is set beside her from some 130 cells behind, and says four lines of his own in the hunt.
    [Fact]
    public void Delwyn_runs_behind_her_and_speaks()
    {
        if (Begin([InstanceSessionPoe2.HuntBegins], [new ServerObjectPoe2(Poe2ClientFunctions.Delwyn, 440, 400, ["Positioned", "StateMachine", "BaseEvents"], SharedStates: [0, 0, 0])
            { StateDefaults = [.. HisStates.Select(n => (n, 0))] }]) is not { } h) return;
        List<(double At, int Line)> said = [];
        void Heard() { said.Clear(); said.AddRange(h.Sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m.Message) == InstanceNpcsPoe2.TextAudioId)
            .Select(m => (m.At, (int)BinaryPrimitives.ReadUInt16BigEndian(m.Message.AsSpan(15))))); }
        h.Session.Walk.SetCell(500, 400, 0);
        h.Run(2.7);
        Assert.Equal((440, 400), h.Session.DelwynAt(2.7));
        h.Run(5);
        Within(500 - h.Session.DelwynAt(5)!.Value.X, 17, 24);
        h.Session.Walk.SetCell(700, 400, h.Now);
        h.Run(h.Now + 0.3);
        Within(Math.Abs(700 - h.Session.DelwynAt(h.Now)!.Value.X), 0, 18);
        Heard();
        Assert.Equal([InstanceSessionPoe2.LineStart], said.Select(x => x.Line));
        Within(said[0].At, 1.7, 1.85);
        h.Run(54, t => Follows(h, t));
        Heard();
        Assert.Contains(said, x => x.Line == InstanceSessionPoe2.LineStayOnIt && x.At is > 16.4 and < 16.9);
        h.Run(62, t => Follows(h, t));
        Heard();
        Assert.Equal(InstanceSessionPoe2.LinePrey, said[^1].Line);
    }

    static readonly string[] HisParts = ["Positioned", "Stats", "ObjectMagicProperties", "BaseEvents", "Pathfinding", "Buffs", "Life", "Animated", "Inventories", "Actor", "Monster",
        "Functions", "InteractionAction", "NPC", "MinimapIcon", "StateMachine"];

    // Recorded once, 30 blows: at the monsters on his way, from 19 cells at most, one after 0.98 to 1.19 s; it lands 0.35 to 0.65 s later, on two at most; 14 to 25 damage at level 10.
    [Fact]
    public void Delwyn_strikes_at_the_monsters_on_the_way()
    {
        if (Data() is not { } data) return;
        var him = Poe2ServerObjects.MonsterPart(new Poe2ServerObjects.MonsterVariety(2610), 10, Poe2Monsters.LoadLevels(Path.Combine(data, "default-monster-stats.json")));
        Assert.NotNull(him.Attack);
        Within(him.Attack!.MinimumDamage, 11, 18);
        Within(him.Attack.MaximumDamage, 19, 27);
        if (Begin([InstanceSessionPoe2.HuntBegins], [new ServerObjectPoe2(Poe2ClientFunctions.Delwyn, 420, 400, HisParts, SharedStates: [0, 0, 0])
            { StateDefaults = [.. HisStates.Select(n => (n, 0))], Monster = him }]) is not { } h) return;
        uint id = h.Session.ServerObjectId(0);
        var near = new List<double>();
        var before = Enumerable.Range(0, 3).Select(h.Session.MonsterLife).ToArray();
        h.Run(12, t =>
        {
            if (h.Session.DelwynAt(t) is { } at && h.Sent.Any(s => Math.Abs(s.At - t) < 1e-9 && Started(s.Message))) near.Add(Enumerable.Range(0, 3).Min(i => Math.Abs(h.Session.MonsterCell(i, t).X - at.X)));
        });
        bool Started(byte[] m) => m.Length > 6 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id
            && (BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) & 0x80) != 0;
        var blows = h.Sent.Where(s => Started(s.Message)).Select(s => s.At).ToList();
        Assert.InRange(blows.Count, 5, 10);
        Assert.All(blows.Zip(blows.Skip(1)), p => Within(p.Second - p.First, 1.0, 1.25));
        Assert.All(near, x => Within(x, 0, 19.5));
        Assert.True(Enumerable.Range(0, 3).Sum(i => (int)(before[i] - h.Session.MonsterLife(i))) > 60);
    }

    // Seen in a rehearsal: he stood still for good while she went 400 cells away. A closed spot of 9 by 9 cells round him, she behind a wall with a gap.
    [Fact]
    public void Delwyn_finds_his_way_out_of_a_closed_spot()
    {
        bool Open(int x, int y) => !(Math.Abs(x - 440) <= 4 && Math.Abs(y - 400) <= 4) && !(x == 470 && y != 430 && y != 431 && y != 429);
        if (Begin([InstanceSessionPoe2.HuntBegins], [new ServerObjectPoe2(Poe2ClientFunctions.Delwyn, 440, 400, ["Positioned", "StateMachine", "BaseEvents"], SharedStates: [0, 0, 0])
            { StateDefaults = [.. HisStates.Select(n => (n, 0))] }], walkable: Open) is not { } h) return;
        h.Session.Walk.SetCell(500, 400, 0);
        h.Run(8);
        Within(500 - h.Session.DelwynAt(8)!.Value.X, 5, 30);
    }

    [Fact]
    public void Delwyn_warns_once_when_the_spirit_has_to_wait()
    {
        if (Begin([InstanceSessionPoe2.HuntBegins], [new ServerObjectPoe2(Poe2ClientFunctions.Delwyn, 440, 400, ["Positioned", "StateMachine", "BaseEvents"], SharedStates: [0, 0, 0])
            { StateDefaults = [.. HisStates.Select(n => (n, 0))] }]) is not { } h) return;
        h.Run(30);
        var warned = h.Sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m.Message) == InstanceNpcsPoe2.TextAudioId
            && BinaryPrimitives.ReadUInt16BigEndian(m.Message.AsSpan(15)) == InstanceSessionPoe2.LineGettingAway).ToList();
        Within(Assert.Single(warned).At, 8, 14);
    }
}
