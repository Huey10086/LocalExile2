using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Executioner's fight against the one recording of the official server (28 Dec 2026, 1.0.1): who comes at which share of his life, where they wait and what
/// brings them down, his moves and their parts. The room here is made up: 24 places on the walls 90 cells from its middle, 26 to land on within 45.</summary>
[Collection(SharedState.Name)]
public class ExecutionerRecordedPoe2Tests : IDisposable
{
    const string Shield = Act1BossScripts.ExecutionerMinionAxe, Axes = Act1BossScripts.ExecutionerMinionAxes, Crossbow = Act1BossScripts.ExecutionerMinionCrossbow;
    const string Taunt = "EAAExecutionerSummonTaunt", Leap = "ExecutionerMinionLeapSlam", Places = "Metadata/Monsters/GuillotineExecutioner/Objects/";
    const int Life = 1_000_000;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly (int X, int Y) Centre = (400, 400);

    readonly (bool Recorded, bool Stance, bool Event, bool Repick, bool Pushes, bool NoGlide) _before = (ExecutionerRecordedPoe2.Enabled, InstanceSessionPoe2.StanceMessages, BossPartsPoe2.TellsEvent,
        InstanceSessionPoe2.BossesRepick, InstanceSessionPoe2.PlayerKnockback, InstanceSessionPoe2.BossesKeepFromGliding);
    public void Dispose() => (ExecutionerRecordedPoe2.Enabled, InstanceSessionPoe2.StanceMessages, BossPartsPoe2.TellsEvent, InstanceSessionPoe2.BossesRepick, InstanceSessionPoe2.PlayerKnockback, InstanceSessionPoe2.BossesKeepFromGliding) = _before;

    static (int X, int Y) Round(double cells, int n, int of) => ((int)Math.Round(Centre.X + cells * Math.Cos(n * 2 * Math.PI / of)), (int)Math.Round(Centre.Y + cells * Math.Sin(n * 2 * Math.PI / of)));
    static readonly (int X, int Y)[] Walls = [.. Enumerable.Range(0, 24).Select(n => Round(90, n, 24))], Far = [.. Enumerable.Range(0, 11).Select(n => Round(100, n, 11))],
        Landings = [.. Enumerable.Range(0, 13).Select(n => Round(45, n, 13)), .. Enumerable.Range(0, 13).Select(n => Round(20, n, 13))];
    static double Cells((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    static uint Object(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));

    sealed class World
    {
        public required InstanceSessionPoe2 Session;
        public required IReadOnlyList<Poe2Monster> Monsters;
        public List<(double At, int Who, byte[] M)> Sent { get; } = [];
        public double T = -0.02;

        public int Of(uint id) => Enumerable.Range(0, Monsters.Count).FirstOrDefault(i => Session.MonsterId(i) == id, -1);
        public void Run(double seconds, Action<double>? each = null)
        {
            for (double end = T + seconds; T < end - 1e-9;)
            {
                T += 0.02;
                Take(Session.Tick(T));
                each?.Invoke(T);
            }
        }
        public void Take(IEnumerable<byte[]> sent) { foreach (var m in sent) Sent.Add((T, m.Length >= 6 ? Of(Object(m)) : -1, m)); }
        public void LifeTo(double share) => Take(Session.DamageMonsterQuietly(0, Session.MonsterLife(0) - (int)(share * Life), T).ToList());
        public List<int> Came(string variety) => [.. Sent.Where(s => Id(s.M) == 0x2f7 && s.Who > 0 && Monsters[s.Who].VarietyId == variety).Select(s => s.Who)];
        public string? Skill(int who, byte[] m)
        {
            uint skill = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7));
            return who == 0 ? Bosses.Value!.Find(Act1BossScripts.Executioner)!.Skills.FirstOrDefault(x => Bosses.Value.Find(Act1BossScripts.Executioner)!.SkillId(x.Id) == skill)?.Id
                : Monsters[who].Kit?.SkillIds.FirstOrDefault(x => x.Value == skill).Key;
        }
        public List<(double At, int Who, string? Skill)> Acts => [.. Sent.Where(s => s.Who >= 0 && Id(s.M) == InstanceSkillsPoe2.ActionStartedId).Select(s => (s.At, s.Who, Skill(s.Who, s.M)))];
    }

    static string Table(string file) => PresetWorldPoe2.Table(file);
    static readonly Lazy<Poe2Bosses?> Bosses = new(() => File.Exists(Table("bosses.json")) ? Poe2Bosses.Load(Table("bosses.json")) : null);
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(Table("animation-clips.json")));
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(Table("monster-skills.json")));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Kinds = new(() => Poe2Monsters.Load(Table("monster-varieties.json")));

    // Null without the game's data (or with one from before the helpers with two axes were in it).
    static World? Room((int X, int Y) player, int seed = 1, Func<BossScriptPoe2, BossScriptPoe2>? with = null, bool places = true, bool tapers = false, bool read = false)
    {
        InstanceSessionPoe2.PlayerKnockback = false;
        if (Bosses.Value is not { } table || !File.Exists(Table("animation-clips.json")) || !File.Exists(Table("monster-skills.json")) || !Kinds.Value.ContainsKey(Axes)) return null;
        var level = new Poe2Monsters.LevelStats(13, 100, 10, 10, 10, 10, 10);
        Poe2Monster Made(string id, bool dormant)
        {
            var kind = Kinds.Value[id];
            var attack = new Poe2Monsters.Attack(10, 10, 1000, kind.MaximumAttackDistance, 1, 1);
            var made = new Poe2Monster(id, 1, 13, new MonsterObjectPoe2(Centre.X, Centre.Y, (uint)(id == Act1BossScripts.Executioner ? Life : 1000), [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: kind.SharedStates, Skills: table.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 13, attack) : null), kind with { Components = MonsterObjectPoe2.BaseComponents }, level, attack) { Dormant = dormant };
            return dormant ? Kits.Value.Equip(made, clips: Clips.Value) ?? made : made;
        }
        var script = Act1BossScripts.ExecutionerScript;
        List<Poe2Monster> monsters = [Made(Act1BossScripts.Executioner, false), .. script.Adds.SelectMany(a => Enumerable.Repeat(a.Variety, a.Count)).Select(v => Made(v, true))];
        Poe2Areas.PlacedObject At(string type, (int X, int Y) p) => new(Places + type, null, null, p.X, p.Y, 0);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(seed), area: read ? Poe2Areas.ById("G1_13_2") : null)
        {
            Buffs = File.Exists(Table("buffs.json")) ? Poe2Buffs.Load(Table("buffs.json")) : Poe2Buffs.Empty,
            BossTapers = tapers,     // off where a scene sets his life with a blow of that size as soon as he can be hit
            AreaPushes = false, AnimationClips = Clips.Value, BossTable = table, MonsterSkillsEnabled = true, VoiceLines = Poe2VoiceLines.Empty,
            BossMarkers = !places ? [] : InstanceSessionPoe2.BossPlaces([.. Walls.Select(p => At("MeleeMercSpawner", p)), .. Far.Select(p => At("RangedMercSpawner", p)), .. Landings.Select(p => At("ExecutionerBossTargetMarkerSerialized", p)),
                new("Metadata/Terrain/Anything", null, null, 1, 1, 0)]),
        };
        s.OverrideBoss(Act1BossScripts.Executioner, with?.Invoke(script) ?? script);
        var w = new World { Session = s, Monsters = monsters };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return w;
    }

    // He does nothing of his own: only the soldiers.
    static BossScriptPoe2 Still(BossScriptPoe2 s) => s with { Immobile = true, Phases = [new BossPhasePoe2("one") { Moves = [] }] };
    static BossScriptPoe2 Only(BossScriptPoe2 s, params string[] moves) => s with { Phases = [s.Phases[0] with { Moves = [.. s.Phases[0].Moves.Where(m => moves.Contains(m.Effect)).Select(m => m with { OpensBelow = 1 })] }] };

    [Fact]
    public void The_stance_message_is_the_recorded_one()
    {
        // (The object's number is made up; the form is that of all 48 of the recording.)
        Assert.Equal(Convert.FromHexString("01DA" + "00001234" + "00000000" + "00" + "0000" + "04"), InstanceSkillsPoe2.SetStance(0x1234, 5));
    }

    [Fact]
    public void A_part_names_the_event_that_set_it_off()
    {
        var m = InstanceSkillsPoe2.TriggeredAtEvent(0x1234, 0x106, 7, new(6, 3.1458f, 0xf21d, (1, 2, 3), (4, 5, 6)), 100, 200);
        Assert.Equal("01FA0000123400000000000000" + "00000106" + "0007" + "0281" + "00000000" + "00000006" + "404954CA" + "F21D" + "3F8000004000000040400000" + "4080000040A0000040C00000" + "0000",
            Convert.ToHexString(m)[..122]);
        var with = InstanceSkillsPoe2.TriggeredAtEvent(0x1234, 0x106, 7, new(6, 3.1458f, 0xf21d), 100, 200, 0x99);
        Assert.Equal("02A1" + "00000000" + "00000099", Convert.ToHexString(with)[38..58]);
    }

    [Fact]
    public void He_has_one_phase_and_never_two_hands()
    {
        var script = Act1BossScripts.ExecutionerScript;
        var phase = Assert.Single(script.Phases);
        Assert.DoesNotContain(phase.Moves, m => m.Effect is "EASExecutionerChangeTo2h" or "GAExecutioner2H" or "ExecutionerChannelledSlam");
        Assert.Equal([0.9, 0.8, 0.7, 0.6, 0.5, 0.45, 0.4, 0.35, 0.3, 0.25, 0.2], script.LifeSteps);
        Assert.Equal([(Shield, 25), (Axes, 20), (Crossbow, 4)], script.Adds.Select(a => (a.Variety, a.Count)));
        ExecutionerRecordedPoe2.Enabled = false;
        Assert.Equal(2, Act1BossScripts.ExecutionerScript.Phases.Count);
    }

    [Fact]
    public void The_taper_waits_for_the_end_of_his_entrance_with_the_bar()
    {
        // Recorded: fight 6458.116, the hidden buff and the bar's stats 6469.369.
        if (Room((400, 340), with: Still, tapers: true) is not { } w) return;
        double from = double.NaN;
        w.Run(13, t => { if (double.IsNaN(from) && w.Session.BossTaper(0, t) < 1) from = t; });
        double began = w.Acts.First(a => a.Who == 0).At;
        Assert.InRange(from - began, 11.25, 11.31);
        Assert.InRange(w.Session.BossTaper(0, from), 0.25, 0.27);
    }

    [Fact]
    public void At_each_share_of_his_life_the_recorded_soldiers_appear_on_the_walls()
    {
        if (Room((400, 340), with: Still) is not { } w) return;
        w.Run(13);
        Assert.Empty(w.Came(Shield));
        (double Share, int S, int A, int X)[] steps = [(0.90, 4, 0, 2), (0.80, 4, 1, 2), (0.70, 2, 3, 0), (0.60, 2, 2, 0), (0.50, 1, 3, 0), (0.45, 2, 1, 0), (0.40, 3, 2, 0), (0.35, 2, 2, 0), (0.30, 2, 2, 0), (0.25, 1, 2, 0), (0.20, 2, 2, 0)];
        foreach (var (share, shields, axes, bows) in steps)
        {
            w.LifeTo(share + 0.001);
            w.Run(0.6);
            var before = (w.Came(Shield).Count, w.Came(Axes).Count, w.Came(Crossbow).Count);
            w.LifeTo(share);
            double at = w.T;
            w.Run(0.6);
            Assert.Equal((before.Item1 + shields, before.Item2 + axes, before.Item3 + bows), (w.Came(Shield).Count, w.Came(Axes).Count, w.Came(Crossbow).Count));
            foreach (var s in w.Sent.Where(s => s.At > at && Id(s.M) == 0x2f7 && s.Who > 0)) Assert.InRange(s.At - at, 0.02, 0.56);
        }
        w.LifeTo(0.01);
        w.Run(1);
        Assert.Equal(49, w.Came(Shield).Count + w.Came(Axes).Count + w.Came(Crossbow).Count);
    }

    // The fields as the client's reader and its own writer have them (1.0.1); the values are made up.
    [Theory]
    [InlineData(0, "01" + "4200")]
    [InlineData(2, "03" + "4200" + "02")]
    public void The_running_action_in_the_record_is_what_the_client_reads(byte stance, string clip)
    {
        var w = new BlobWriter();
        new ActingPoe2(0x20004101, 0x84c2, 0x1234, 899, 2236, 0x0880, ActingPoe2.EmergeRow, EmergeDelay: 0).Write(w, stance);
        Assert.Equal("01410020" + "C284" + "FFFFFFFF" + "34120000" + "83030000" + "BC080000" + "8008" + "000000000000000000000000" + "000000" + "00000000" + "00" + "00"
            + clip + "00" + "66050000" + "00000000", Convert.ToHexString(w.ToArray()));
        var o = new MonsterObjectPoe2(899, 2236, 100, [.. MonsterObjectPoe2.BaseComponents]) { Stance = stance };
        Assert.Equal(w.ToArray().Length, (o with { Acting = new(0x20004101, 1, 1, 1, 1, 0, 66, EmergeDelay: 0) }).Blob().Length - o.Blob().Length);
    }

    // Officially none of the 49 had a 0x1c8 for its rise; it is in the record they are created with.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_soldiers_are_created_rising(bool on)
    {
        bool before = InstanceSessionPoe2.BornActingOn;
        InstanceSessionPoe2.BornActingOn = on;
        try
        {
            if (Room((400, 340), with: Still) is not { } w) return;
            w.Run(13);
            w.LifeTo(0.8);
            w.Run(1.0);
            var came = w.Came(Shield).Concat(w.Came(Axes)).ToList();
            Assert.NotEmpty(came);
            byte[] rise = Convert.FromHexString("01410020");
            foreach (int k in came)
            {
                Assert.Equal(on, w.Sent.First(s => s.Who == k && Id(s.M) == 0x2f7).M.AsSpan().IndexOf(rise) >= 0);
                Assert.Equal(on ? 0 : 1, w.Sent.Count(s => s.Who == k && Id(s.M) == 0x1c8 && s.M.AsSpan().IndexOf(Convert.FromHexString("20004101")) >= 0));
            }
        }
        finally { InstanceSessionPoe2.BornActingOn = before; }
    }

    // Officially the leap's five messages belong to the soldier's own update, in the frame in which its rise ends.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_leap_is_told_within_the_soldiers_own_update(bool on)
    {
        bool before = InstanceSessionPoe2.LeapsWithinUpdate;
        InstanceSessionPoe2.LeapsWithinUpdate = on;
        try
        {
            if (Room((400, 340), with: Still) is not { } w) return;
            w.Run(13);
            w.LifeTo(0.8);
            w.Run(3);
            Assert.NotEmpty(w.Came(Shield));
            foreach (int k in w.Came(Shield))
            {
                double came = w.Sent.First(s => s.Who == k && Id(s.M) == 0x2f7).At, leap = w.Acts.First(a => a.Who == k && a.Skill == Leap).At;
                if (on) Assert.InRange(leap - came, 1.0, 1.045);
                string self = Convert.ToHexString(w.Sent.First(s => s.Who == k && Id(s.M) == 0x2f7).M.AsSpan(2, 4)), none = "00000000000000";
                Assert.Equal([(0x1c8, on ? self + "0A0000" : none), (0x1da, on ? self + "0A0008" : none), (0x1ec, on ? self + "0A0008" : none), (0x1d3, on ? self + "0A0008" : none), (0x1ca, on ? self + "0A0009" : none)],
                    w.Sent.Where(s => s.Who == k && s.At == leap).Select(s => ((int)Id(s.M), Convert.ToHexString(s.M.AsSpan(6, 7)))));
            }
        }
        finally { InstanceSessionPoe2.LeapsWithinUpdate = before; }
    }

    // Officially (28 Dec) no message gives them the buff they lose as they leap: it stands in the record they are created with, as number 2.
    [Fact]
    public void They_come_with_the_hidden_buff_and_lose_it_as_they_leap()
    {
        if (!File.Exists(Table("buffs.json"))) return;
        if (Room((400, 340), with: Still) is not { } w) return;
        w.Run(13);
        w.LifeTo(0.8);
        w.Run(3);
        ushort row = (ushort)Poe2Buffs.Load(Table("buffs.json")).Find("hidden_monster")!.Row;
        byte[] buff = [1, 0, 2, 0, 2, (byte)row, (byte)(row >> 8)];
        Assert.All(w.Came(Shield).Concat(w.Came(Axes)).Concat(w.Came(Crossbow)), k => Assert.True(w.Sent.First(s => s.Who == k && Id(s.M) == 0x2f7).M.AsSpan().IndexOf(buff) > 0));
        Assert.NotEmpty(w.Came(Shield));
        foreach (int k in w.Came(Shield))
        {
            var lost = Assert.Single(w.Sent, s => s.Who == k && Id(s.M) == InstanceBuffsPoe2.RemoveBuffId);
            Assert.Equal(w.Acts.First(a => a.Who == k && a.Skill == Leap).At, lost.At);
            Assert.Equal("0002", Convert.ToHexString(lost.M.AsSpan(lost.M.Length - 2)));
        }
        Assert.DoesNotContain(w.Sent, s => w.Came(Axes).Concat(w.Came(Crossbow)).Contains(s.Who) && Id(s.M) == InstanceBuffsPoe2.RemoveBuffId);
        Assert.DoesNotContain(w.Sent, s => s.Who > 0 && Id(s.M) == InstanceBuffsPoe2.AddBuffId);
    }

    // Nobody can hurt them while they have it, and nobody keeps it: whichever way one comes down, it loses it in the frame of its leap and can be hurt from then on.
    [Fact]
    public void Whoever_comes_down_from_the_wall_can_be_hurt()
    {
        if (!File.Exists(Table("buffs.json"))) return;
        if (Room((400, 340), with: s => Only(s, Taunt)) is not { } w) return;
        var helpers = new HashSet<int>();
        void Check()
        {
            foreach (string kind in new[] { Shield, Axes, Crossbow }) helpers.UnionWith(w.Came(kind));
            foreach (int k in helpers.Where(k => w.Session.MonsterLife(k) > 0))
            {
                bool has = !w.Sent.Any(s => s.Who == k && Id(s.M) == InstanceBuffsPoe2.RemoveBuffId);
                Assert.Equal(has, w.Session.OnBalcony(k));
                int life = w.Session.MonsterLife(k);
                w.Take(w.Session.DamageMonsterQuietly(k, 1, w.T).ToList());
                Assert.Equal(has ? life : life - 1, w.Session.MonsterLife(k));
            }
        }
        w.Run(13);
        w.LifeTo(0.7);
        for (int n = 0; n < 40; n++) { w.Run(0.5); Check(); }
        Assert.NotEmpty(w.Came(Crossbow));
        w.Take(w.Session.DamageMonsterQuietly(0, Life, w.T).ToList());
        w.Run(25);
        Check();
        Assert.All(helpers, k => Assert.False(w.Session.OnBalcony(k)));
        foreach (int k in helpers)
            Assert.Equal(w.Acts.First(a => a.Who == k && a.Skill == Leap).At, Assert.Single(w.Sent, s => s.Who == k && Id(s.M) == InstanceBuffsPoe2.RemoveBuffId).At);
    }

    // With a shield: up for its clip, then down by itself. With two axes: it stays up there until he calls.
    [Fact]
    public void Those_with_a_shield_leap_in_and_those_with_axes_wait()
    {
        if (Room((400, 340), with: Still) is not { } w) return;
        w.Run(13);
        w.LifeTo(0.8);
        w.Run(0.6);
        foreach (int k in w.Came(Shield).Concat(w.Came(Axes)))
        {
            Assert.True(w.Session.OnBalcony(k));
            Assert.Contains(w.Session.MonsterCell(k, w.T), Walls);
            int life = w.Session.MonsterLife(k);
            w.Take(w.Session.DamageMonsterQuietly(k, 500, w.T).ToList());
            Assert.Equal(life, w.Session.MonsterLife(k));
        }
        w.Run(20);
        Assert.All(w.Came(Shield), k => Assert.False(w.Session.OnBalcony(k)));
        Assert.All(w.Came(Axes), k => Assert.True(w.Session.OnBalcony(k)));
        foreach (int k in w.Came(Shield))
        {
            double came = w.Sent.First(s => s.Who == k && Id(s.M) == 0x2f7).At;
            var leap = w.Acts.First(a => a.Who == k && a.Skill == Leap);
            Assert.InRange(leap.At - came, 0.9, 1.15);
            // In the leap's frame, after it: the stance with its weapons in hand, then it can be hurt.
            var frame = w.Sent.Where(s => s.Who == k && s.At == leap.At).Select(s => (Id(s.M), s.M[^1])).ToList();
            int action = frame.FindIndex(f => f.Item1 == InstanceSkillsPoe2.ActionStartedId), stance = frame.FindIndex(f => f.Item1 == InstanceSkillsPoe2.SetStanceId);
            Assert.True(stance > action && frame[stance].Item2 == 4 && frame.FindIndex(f => f.Item1 == InstanceCombatPoe2.StatsUpdateId) > stance, string.Join(", ", frame));
            int life = w.Session.MonsterLife(k);
            w.Take(w.Session.DamageMonsterQuietly(k, 10, w.T).ToList());
            Assert.Equal(life - 10, w.Session.MonsterLife(k));
        }
        // It cheers meanwhile, every 3.7 s.
        foreach (int k in w.Came(Axes))
        {
            var cheers = w.Acts.Where(a => a.Who == k && a.Skill == "EASInfectedMercArenaTaunt").Select(a => a.At).ToList();
            Assert.True(cheers.Count >= 4);
            Assert.All(cheers.Zip(cheers.Skip(1)), p => Assert.InRange(p.Second - p.First, 3.65, 3.8));
        }
    }

    [Fact]
    public void His_taunt_brings_all_who_wait_with_axes_and_calls_nobody()
    {
        if (Room((400, 340), with: s => Only(s, Taunt)) is not { } w) return;
        w.Run(13);
        Assert.DoesNotContain(w.Acts, a => a.Skill == Taunt);      // nobody waits
        w.LifeTo(0.7);
        w.Run(0.6);
        int came = w.Came(Axes).Count + w.Came(Shield).Count + w.Came(Crossbow).Count;
        Assert.Equal(4, w.Came(Axes).Count);
        w.Run(8);
        double taunt = w.Acts.First(a => a.Skill == Taunt).At;
        var leaps = w.Acts.Where(a => a.Skill == Leap && w.Came(Axes).Contains(a.Who)).ToList();
        Assert.Equal(4, leaps.Count);
        // At its summon, 2.164 s; one in the middle of its cheering when that is over.
        Assert.All(leaps, l => Assert.InRange(l.At - taunt, 2.1, 4.2));
        Assert.Equal(came, w.Came(Axes).Count + w.Came(Shield).Count + w.Came(Crossbow).Count);
        Assert.All(leaps, l => Assert.Contains(w.Sent, s => s.Who == l.Who && s.At == l.At && Id(s.M) == InstanceSkillsPoe2.SetStanceId && s.M[^1] == 3));
        w.Run(2);
        Assert.All(leaps, l => Assert.False(w.Session.OnBalcony(l.Who)));
    }

    [Fact]
    public void Those_with_crossbows_shoot_from_the_wall_and_come_down_after_his_death()
    {
        if (Room((405, 400), with: Still) is not { } w) return;       // (within 108 cells of every place)
        w.Run(13);
        w.LifeTo(0.9);
        w.Run(12);
        var bows = w.Came(Crossbow);
        Assert.Equal(2, bows.Count);
        Assert.Contains(w.Acts, a => bows.Contains(a.Who) && a.Skill == "GTInfectedMercIncendiaryBolt");
        Assert.All(bows, k => Assert.True(w.Session.OnBalcony(k)));
        w.LifeTo(0);
        double dead = w.T;
        w.Run(4.9);
        Assert.All(bows, k => Assert.True(w.Session.OnBalcony(k)));
        w.Run(4);
        Assert.All(bows, k => Assert.False(w.Session.OnBalcony(k)));
        Assert.All(bows, k => Assert.InRange(w.Acts.First(a => a.Who == k && a.Skill == Leap).At - dead, 4.98, 8.1));
    }

    [Fact]
    public void A_room_without_the_places_still_gets_them()
    {
        if (Room((400, 340), with: Still, places: false) is not { } w) return;
        w.Run(13);
        w.LifeTo(0.9);
        w.Run(1);
        Assert.Equal(6, w.Came(Shield).Count + w.Came(Crossbow).Count);
    }

    // Recorded: 22, 35 and 52 cells from her, and he did not move first.
    [Theory]
    [InlineData(22)]
    [InlineData(35)]
    [InlineData(52)]
    public void He_stands_still_for_the_trigger_slam(int cells)
    {
        if (Room((400 + cells, 400), with: s => Only(s, "MAASExecutionerBossTriggerSlam")) is not { } w) return;
        (int X, int Y)? from = null;
        w.Run(14, t => { if (from is null && w.Acts.Any(a => a.Who == 0 && a.Skill == "MAASExecutionerBossTriggerSlam")) from = w.Session.MonsterCell(0, t); });
        Assert.NotNull(from);
        Assert.InRange(Cells(Centre, from.Value), 0, 1.5);
        double at = w.Acts.First(a => a.Who == 0 && a.Skill == "MAASExecutionerBossTriggerSlam").At;
        Assert.Contains(w.Sent, s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.TriggeredAtEventId && s.At - at is > 1.3 and < 1.42);
    }

    [Fact]
    public void Three_rings_follow_the_mega_slam()
    {
        if (Room((432, 400), with: s => Only(s, "GAExecutionerMegaSlam")) is not { } w) return;
        w.Run(20);
        double at = w.Acts.First(a => a.Who == 0 && a.Skill == "GAExecutionerMegaSlam").At;
        var rings = w.Sent.Where(s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.TriggeredAtEventId && s.At > at && s.At < at + 4).Select(s => s.At - at).ToList();
        Assert.Equal(3, rings.Count);
        foreach (var (ring, recorded) in rings.Zip([3.103, 3.238, 3.401])) Assert.InRange(ring, recorded - 0.07, recorded + 0.07);
    }

    [Fact]
    public void The_guillotine_falls_where_its_mark_lies()
    {
        if (Room((430, 400), with: s => Only(s, "EASExecutionerGuillotineDrop")) is not { } w) return;
        w.Run(20);
        double at = w.Acts.First(a => a.Who == 0 && a.Skill == "EASExecutionerGuillotineDrop").At;
        var mark = w.Sent.First(s => s.At > at && Id(s.M) == 0x2f7);
        Assert.InRange(mark.At - at, 1.4, 1.5);
        Assert.InRange(w.Sent.First(s => s.Who == 0 && s.At > at && Id(s.M) == InstanceSkillsPoe2.TriggeredAtEventId).At - at, 3.1, 3.2);
    }

    // The leap, his stance from its landing on, then the blow behind him, and back.
    [Fact]
    public void After_the_leap_he_strikes_behind_himself()
    {
        if (Room((462, 400), with: s => Only(s, "EAAExecutionerLeapSlam", "GAExecutionerReverseSlam")) is not { } w) return;
        w.Run(20);
        var flags = w.Sent.Where(s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.ActionStartedId && w.Skill(0, s.M) is "EAAExecutionerLeapSlam" or "GAExecutionerReverseSlam").ToList();
        Assert.True(flags.Count >= 2, string.Join(", ", w.Acts));
        Assert.All(flags, s => Assert.Equal(1, s.M[14] & 1));
        double leap = w.Acts.First(a => a.Who == 0 && a.Skill == "EAAExecutionerLeapSlam").At, back = w.Acts.First(a => a.Who == 0 && a.Skill == "GAExecutionerReverseSlam").At;
        Assert.InRange(back - leap, 2.4, 3.6);
        var stances = w.Sent.Where(s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.SetStanceId && s.At > leap + 0.1 && s.At < back + 1).Select(s => (s.At, s.M[^1])).ToList();
        Assert.Equal([(byte)2, (byte)0], stances.Select(s => s.Item2));
        Assert.InRange(stances[0].At - leap, 2.33, 2.45);
        Assert.Equal(back, stances[1].At);
        Assert.Equal(3, w.Sent.Count(s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.TriggeredAtEventId && s.At > leap && s.At < back));
        Assert.Equal(2, w.Sent.Count(s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.TriggeredAtEventId && s.At > back && s.At < back + 1.2));
    }

    // Recorded: a helper's leap from the wall has flags 0 and is told to begin in its own frame (0x1ca). Ours (0x408, without it) left every one with a shield or two axes on the wall in our client.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_helpers_leap_from_the_wall_begins_in_its_own_frame(bool on)
    {
        bool before = InstanceSessionPoe2.BeginsAfterStance;
        InstanceSessionPoe2.BeginsAfterStance = on;
        try
        {
            if (Room((400, 340), with: Still) is not { } w) return;
            w.Run(12);
            w.LifeTo(0.65);
            w.Run(12);
            var leaps = w.Sent.Where(s => s.Who > 0 && Id(s.M) == InstanceSkillsPoe2.ActionStartedId && w.Skill(s.Who, s.M) == Leap).ToList();
            Assert.NotEmpty(leaps);
            Assert.All(leaps, l => Assert.Equal(on ? 0 : InstanceSessionPoe2.MonsterActionFlags, BinaryPrimitives.ReadUInt16BigEndian(l.M.AsSpan(13))));
            Assert.All(leaps, l => Assert.Equal(on, w.Sent.Any(s => s.Who == l.Who && s.At == l.At && Id(s.M) == InstanceSkillsPoe2.ActionBeginsId)));
        }
        finally { InstanceSessionPoe2.BeginsAfterStance = before; }
    }

    // Recorded (6501.183): order, stance, 0x1ca. In our client an order followed by a stance without it never began (0 of 88, this blow among them).
    [Fact]
    public void The_blow_behind_him_begins_after_his_stance_has_gone_back()
    {
        if (Room((462, 400), with: s => Only(s, "EAAExecutionerLeapSlam", "GAExecutionerReverseSlam")) is not { } w) return;
        w.Run(20);
        var back = w.Acts.First(a => a.Who == 0 && a.Skill == "GAExecutionerReverseSlam");
        ushort[] told = [InstanceSkillsPoe2.ActionStartedId, InstanceSkillsPoe2.SetStanceId, InstanceSkillsPoe2.ActionBeginsId];
        Assert.Equal(told, w.Sent.Where(s => s.Who == 0 && s.At == back.At && told.Contains(Id(s.M))).Select(s => Id(s.M)));
    }

    // The official server sends no 0x1e0 in the whole fight; ours sent one after nearly every attack that moves him, and he slid in his idle clip.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void He_is_never_glided_to_the_servers_cell(bool on)
    {
        InstanceSessionPoe2.BossesKeepFromGliding = on;
        if (Room((430, 400), with: s => Only(s, "MAASExecutionerBoss")) is not { } w) return;
        w.Run(40);
        var attacks = w.Acts.Where(a => a.Who == 0 && a.Skill == "MAASExecutionerBoss").ToList();
        Assert.True(attacks.Count >= 5, string.Join(", ", w.Acts));
        Assert.Equal(on, !w.Sent.Any(s => s.Who == 0 && Id(s.M) == 0x1e0));
    }

    // Recorded: the order of the blow behind him comes in the frame the leap's clip ends (2.767 s). One that came while a glide ran did not play on the client.
    [Fact]
    public void The_blow_behind_him_is_ordered_as_the_leap_ends_with_no_glide_before_it()
    {
        if (Room((462, 400), with: s => Only(s, "EAAExecutionerLeapSlam", "GAExecutionerReverseSlam")) is not { } w) return;
        w.Run(20);
        double leap = w.Acts.First(a => a.Who == 0 && a.Skill == "EAAExecutionerLeapSlam").At, back = w.Acts.First(a => a.Who == 0 && a.Skill == "GAExecutionerReverseSlam").At;
        Assert.InRange(back - leap, 2.76, 2.82);
        Assert.DoesNotContain(w.Sent, s => s.Who == 0 && Id(s.M) == 0x1e0);
    }

    [Fact]
    public void Nothing_hurts_him_before_the_end_of_his_entrance()
    {
        if (Room((400, 340), with: Still) is not { } w) return;
        w.Run(11);
        w.LifeTo(0.5);
        Assert.Equal(Life, w.Session.MonsterLife(0));
        w.Run(0.5);
        w.LifeTo(0.95);
        Assert.InRange(w.Session.MonsterLife(0), 1, Life - 1);
    }

    // The blow's clip is in stance3 only: a client that is not told the stance has none for it, and he must not begin it.
    [Fact]
    public void Without_the_stance_message_there_is_no_blow_behind_him()
    {
        InstanceSessionPoe2.StanceMessages = false;
        if (Room((462, 400), with: s => Only(s, "EAAExecutionerLeapSlam", "GAExecutionerReverseSlam")) is not { } w) return;
        w.Run(20);
        Assert.Contains(w.Acts, a => a.Who == 0 && a.Skill == "EAAExecutionerLeapSlam");
        Assert.DoesNotContain(w.Acts, a => a.Who == 0 && a.Skill == "GAExecutionerReverseSlam");
    }

    [Fact]
    public void His_bar_comes_with_the_end_of_his_entrance()
    {
        if (Room((400, 340), with: Still) is not { } w) return;
        w.Run(13);
        var stance = Assert.Single(w.Sent, s => s.Who == 0 && Id(s.M) == InstanceSkillsPoe2.SetStanceId);
        double start = w.Sent.First(s => s.Who == 0 && Id(s.M) == 0x2f9).At;
        Assert.InRange(stance.At - start, 11.22, 11.3);
    }
}
