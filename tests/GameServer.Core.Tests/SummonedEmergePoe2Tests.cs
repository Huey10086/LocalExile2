using System.Buffers.Binary;
using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A summoned monster whose type has an Emerge plays it as it appears and cannot act until it is over
/// (PORTING-POE2.md, "Summoned monsters rise"); one without appears as before.</summary>
[Collection(SharedState.Name)]
public class SummonedEmergePoe2Tests : IDisposable
{
    const string Drowned = "Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedUnarmedHighAggroRangeMiller";
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public SummonedEmergePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    static string Table(string name) => PresetWorldPoe2.Table(name);
    static bool HasEmerges => File.Exists(Table("animation-clips.json")) && File.ReadAllText(Table("animation-clips.json")).Contains("\"emergeMs\":", StringComparison.Ordinal);
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(Table("animation-clips.json")));
    static readonly Lazy<Dictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in new[] { "monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json" })
            if (File.Exists(Table(file))) foreach (var (id, v) in Poe2Monsters.Load(Table(file))) all.TryAdd(id, v);
        return all;
    });
    static readonly Poe2Monsters.LevelStats[] Levels = [.. Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100 + l * 10, 1, 0, 0, 0, 0))];

    static InstanceSessionPoe2? With(string variety, int seed = 1, Poe2MonsterEmerge.Entry? emerge = null, (int X, int Y)? obelisk = null)
    {
        var made = Poe2Monsters.InArea([new(variety, null, null, 206, 200, 0)], Varieties.Value, 10, Levels, []).SingleOrDefault();
        if (made is null) return null;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made with { Dormant = true, Emerge = emerge ?? made.Emerge, ObeliskSoldier = obelisk }], random: new Random(seed)) { AnimationClips = Clips.Value };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // The id of an action start's skill (seven bytes before its end).
    static uint? ActionOf(byte[] m) => m.Length > 14 && m[0] == 0x01 && m[1] == 0xc8 ? BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) : null;

    // Recorded on the official server (2026-12-27, 1.0.1): of the Devourer's 59 grubs each lay hidden 0.12 to 0.61 s, then 30 rose in 0.6 s, 29 in 1.0 s.
    [Fact]
    public void A_summoned_grub_lies_hidden_for_a_moment_and_rises_with_either_clip()
    {
        const string grub = "Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeEmergeSummoned1_";
        if (!HasEmerges || !File.Exists(Table("monster-emerge.json")) || Poe2MonsterEmerge.Load(Table("monster-emerge.json")).Find(grub) is not { } entry) return;
        List<double> hidden = [], rises = [];
        for (int seed = 1; seed <= 40; seed++)
        {
            if (With(grub, seed, entry) is not { } session) return;
            static bool Acts(byte[] m) => m.Length > 14 && m[0] == 0x01 && m[1] == 0xc8;
            var sent = session.WakeDormant(0, (206, 200), 1).ToList();
            Assert.Contains(sent, m => m[0] == 0x02 && m[1] == 0xf7);
            Assert.DoesNotContain(sent, Acts);
            double up = 0;
            for (double t = 1; t < 2 && up == 0; t += 0.01) if (session.Tick(t).Any(Acts)) up = t;
            hidden.Add(up - 1);
            rises.Add((((System.Collections.IList)WornStats.Get(session, "_monsterStates")!)[0] is { } state ? (double)state.GetType().GetField("FreeAt")!.GetValue(state)! : 0) - up);
        }
        Assert.InRange(hidden.Min(), 0.1, 0.2);
        Assert.InRange(hidden.Max(), 0.5, 0.62);
        Assert.InRange(rises.Count(r => Math.Abs(r - 0.6) < 0.05), 8, 32);
        Assert.Equal(40, rises.Count(r => Math.Abs(r - 0.6) < 0.05) + rises.Count(r => Math.Abs(r - 1.0) < 0.05));
    }

    [Fact]
    public void Every_summoned_monster_with_an_emerge_plays_it_and_no_other_does()
    {
        if (!HasEmerges) return;
        uint emerge = BossBasicActionsPoe2.SkillId("Emerge")!.Value;
        var wrong = new List<string>();
        int rises = 0, plain = 0;
        foreach (string id in JsonNode.Parse(File.ReadAllText(Table("animation-clips.json")))!["varieties"]!.AsObject().Select(v => v.Key))
        {
            if (With(id) is not { } session) continue;
            var sent = session.WakeDormant(0, (206, 200), 1).ToList();
            int created = sent.FindIndex(m => m[0] == 0x02 && m[1] == 0xf7), action = sent.FindIndex(m => ActionOf(m) == emerge);
            bool has = Clips.Value.VarietyOf(id)!.EmergeMs is not null;
            if (has) rises++; else plain++;
            // (The bosses' own table has a few whose clip only the table's reader found.)
            if (has ? created < 0 || action <= created : action >= 0 && !BossBasicActionsPoe2.Declares(id, "Emerge")) wrong.Add($"{id}: created {created}, emerge {action}");
        }
        Assert.True(rises > 100 && plain > 300, $"{rises} rise, {plain} do not");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // Made for stance2 (axe and shield) and created in it, so its first action after its Emerge is a strike. In the default stance the client played the
    // Taunt's looping clip, which never ends.
    [Fact]
    public void The_executioners_axe_helper_is_created_in_its_stance()
    {
        if (!HasEmerges || With(Act1BossScripts.ExecutionerMinionAxe) is not { } session) return;
        double up = Clips.Value.VarietyOf(Act1BossScripts.ExecutionerMinionAxe)!.EmergeMs!.Value / 1000.0;
        var sent = session.WakeDormant(0, (206, 200), 1).ToList();
        Assert.Contains(sent, m => m[0] == 0x02 && m[1] == 0xf7 && HasStance(m, 1));
        var actions = sent.Select(ActionOf).OfType<uint>().Select(a => (At: 1.0, Id: a)).ToList();
        for (double t = 1.01; t < 1 + up + 6 && actions.Count < 2; t += 0.01) actions.AddRange(session.Tick(t).Select(ActionOf).OfType<uint>().Select(a => (t, a)));
        Assert.Equal(BossBasicActionsPoe2.SkillId("Emerge")!.Value, actions[0].Id);
        Assert.True(actions.Count == 2 && actions[1].Id != BossBasicActionsPoe2.SkillId("ChangeToStance2")!.Value && actions[1].At > 1 + 0.9 * up, string.Join(", ", actions));
    }

    sealed class Untold : IDisposable
    {
        readonly bool _was = InstanceSessionPoe2.CreationStanceTold;
        public Untold() => InstanceSessionPoe2.CreationStanceTold = false;
        public void Dispose() => InstanceSessionPoe2.CreationStanceTold = _was;
    }

    // Told to it by an action where its creation does not: that one has no clip and is over at once, but the client begins no other in the first 0.03 s
    // of one. So the next goes into the first client's frame that begins after them.
    [Fact]
    public void The_first_action_after_a_stance_change_waits_for_the_clients_frame()
    {
        if (!HasEmerges || With(Act1BossScripts.ExecutionerMinionAxe) is not { } session) return;
        using var told = new Untold();
        var clock = new Poe2FrameClock(1);
        session.FramesReach = () => clock.WorldEnd;
        session.WakeDormant(0, (206, 200), 1).ToList();
        List<(double Begins, uint Id)> actions = [];
        for (double t = 1.033; t < 12 && actions.Count(a => a.Id != BossBasicActionsPoe2.SkillId("Emerge")!.Value) < 2; t += 0.033)
        {
            actions.AddRange(session.Tick(t).Select(ActionOf).OfType<uint>().Select(a => (clock.WorldEnd, a)));
            clock.End(t);
        }
        int stance = actions.FindIndex(a => a.Id == BossBasicActionsPoe2.SkillId("ChangeToStance2")!.Value);
        Assert.InRange(stance, 0, actions.Count - 2);
        Assert.InRange(actions[stance + 1].Begins - actions[stance].Begins, InstanceSessionPoe2.ActionStartLockout, 0.066 + 1e-6);
    }

    // Made for a waiting stance that a ChangeToStance1 clip ends (asleep, at prayer, on patrol): created in it, up when they turn on her, and only then at her.
    [Theory]
    [InlineData("BaneSapling")]
    [InlineData("BloodBatherSwordPraying")]
    [InlineData("VaalZealotDaggersColdPatrol")]
    [InlineData("RockSlider")]
    public void A_waiting_monster_gets_up_before_it_strikes(string kind)
    {
        if (!HasEmerges || Varieties.Value.Keys.FirstOrDefault(k => k.EndsWith("/" + kind, StringComparison.Ordinal)) is not { } id || Clips.Value.VarietyOf(id) is not { StanceNumber: byte number } v || With(id) is not { } session) return;
        double up = Clips.Value.KeyLengthMs(id, "ChangeToStance1")!.Value / 1000.0;
        var sent = session.WakeDormant(0, (206, 200), 1).ToList();
        Assert.Contains(sent, m => m[0] == 0x02 && m[1] == 0xf7 && HasStance(m, number));
        List<(double At, uint Id)> actions = [];
        for (double t = 1.01; t < 1 + up + 8 && actions.Count < 2; t += 0.01) actions.AddRange(session.Tick(t).Select(ActionOf).OfType<uint>().Select(a => (t, a)));
        Assert.Equal(BossBasicActionsPoe2.SkillId("ChangeToStance1")!.Value, actions[0].Id);
        Assert.InRange(actions[0].At, 1, 2.5);
        Assert.True(actions.Count == 1 || actions[1].At >= actions[0].At + up * 0.95, $"{up}: {string.Join(", ", actions)}");
    }

    // Recorded there: seven of seven stood frozen until she was within 30 cells, then came out for 3.7 s, their stance's clip (the default one has none).
    [Theory]
    [InlineData(31, false)]
    [InlineData(29, true)]
    public void A_golem_in_the_wall_comes_out_within_thirty_cells(int cells, bool comes)
    {
        if (!HasEmerges || Poe2Monsters.InArea([new(Poe2RoomSpawners.MudGolem, null, null, 200 + cells, 200, 0)], Varieties.Value, 3, Levels, []).SingleOrDefault() is not { } made
            || Clips.Value.VarietyOf(Poe2RoomSpawners.MudGolem) is null) return;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made with { Emerge = Poe2RoomSpawners.Wait, WaitStance = ("stance2", 1), RisesAt = 30 }], random: new Random(1)) { AnimationClips = Clips.Value };
        var sent = session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds).ToList();
        Assert.Contains(sent, m => m[0] == 0x02 && m[1] == 0xf7 && HasStance(m, 1));
        List<(double At, uint Id)> actions = [];
        for (double t = 0; t < 6; t += 0.01) actions.AddRange(session.Tick(t).Select(ActionOf).OfType<uint>().Select(a => (t, a)));
        if (!comes) { Assert.Empty(actions); return; }
        Assert.Equal(BossBasicActionsPoe2.SkillId("ChangeToStance1")!.Value, actions[0].Id);
        Assert.True(actions.Count == 1 || actions[1].At - actions[0].At >= 3.6, string.Join(", ", actions));
    }

    // From the client's data: the scarab is busy for its Emerge clip's time.
    [Theory]
    [InlineData(Poe2RoomSpawners.SmallScarabSpawner, 0, 0.833)]
    public void One_out_of_its_spawner_is_busy_for_as_long_as_it_comes_out(string spawner, byte stance, double busy)
    {
        var spawned = Poe2RoomSpawners.In([new(spawner, null, null, 225, 200, 0)]);
        if (!HasEmerges || !File.Exists(Table("monster-skills.json")) || Clips.Value.VarietyOf(spawned[0].Monster.Type) is null
            || Poe2Monsters.InArea([spawned[0].Monster], Varieties.Value, 10, Levels, []).SingleOrDefault() is not { } made) return;
        var waiting = Assert.Single(Poe2RoomSpawners.Waiting(spawned, [Poe2MonsterSkills.Load(Table("monster-skills.json")).Equip(made, clips: Clips.Value)!]));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [waiting], random: new Random(1)) { AnimationClips = Clips.Value, MonsterSkillsEnabled = true };
        var entered = session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds).ToList();
        Assert.DoesNotContain(entered, m => m[0] == 0x02 && m[1] == 0xf7 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == session.MonsterId(0));
        List<(double At, byte[] M)> sent = [];
        for (double t = 0; t < 6; t += 0.01) sent.AddRange(session.Tick(t).Select(m => (t, m)));

        var created = Assert.Single(sent, x => x.M[0] == 0x02 && x.M[1] == 0xf7 && BinaryPrimitives.ReadUInt32BigEndian(x.M.AsSpan(2)) == session.MonsterId(0));
        Assert.Equal(stance != 0, HasStance(created.M, 1));
        var actions = sent.Where(x => ActionOf(x.M) is not null).Select(x => (x.At, Id: ActionOf(x.M)!.Value)).ToList();
        Assert.Equal((created.At, waiting.Emerge!.ActionId), actions[0]);
        Assert.True(actions.Count == 1 || actions[1].At - actions[0].At >= busy - 0.011, string.Join(", ", actions));
    }

    // The Actor's 14 bytes with flag 4 and the stance after them (1.0.1: 0x14254465f).
    private static bool HasStance(byte[] create, byte stance)
    {
        byte[] part = [0x04, 0, .. new byte[12], stance, 0xff, .. new byte[8]];     // the stance, no weapon state, its two timers
        return create.AsSpan().IndexOf(part) >= 0;
    }

    // Recorded on the official server (2026-12-27, 1.0.1): the soldiers of the Rust King and of the obelisks rose with stance4's clip, 1.0 s long, the
    // obelisks' after 0.3 s, and not with the default stance's (1.3 s): they are created in it.
    [Theory]
    [InlineData("Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierOneHandSwordShieldBoss_", 0)]
    [InlineData("Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierOneHandSwordQuest", 0.3)]
    [InlineData("Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierBowQuest", 0.3)]
    public void A_soldier_rises_in_the_stance_it_is_made_for(string id, double hidden)
    {
        if (!HasEmerges || With(id, obelisk: hidden > 0 ? (300, 300) : null) is not { } session) return;
        var sent = session.WakeDormant(0, (206, 200), 1).ToList();
        Assert.Contains(sent, m => m[0] == 0x02 && m[1] == 0xf7 && HasStance(m, 3));
        var actions = sent.Select(ActionOf).OfType<uint>().Select(a => (At: 1.0, Id: a)).ToList();
        for (double t = 1.01; t < 4; t += 0.01) actions.AddRange(session.Tick(t).Select(ActionOf).OfType<uint>().Select(a => (t, a)));
        Assert.Equal(BossBasicActionsPoe2.SkillId("Emerge")!.Value, actions[0].Id);
        Assert.InRange(actions[0].At, 1 + hidden, 1 + hidden + 0.015);
        double strikes = actions.Count > 1 ? actions[1].At : 4;
        Assert.InRange(strikes, 2 + hidden, 4);
    }

    // An action outside a boss's moves (a stance, a phase's effect) ends his walk: recorded, the Miller's rage, 31 cells apart at its end.
    [Fact]
    public void A_basic_action_ends_the_walk()
    {
        if (!HasEmerges || With(Act1BossScripts.ExecutionerMinionAxe) is not { } session) return;
        session.WakeDormant(0, (260, 200), 1).ToList();
        double t = 1;
        while (t < 8 && session.MonsterCell(0, t) == (260, 200)) session.Tick(t += 0.03);
        Assert.NotEqual((260, 200), session.MonsterCell(0, t));
        Assert.Equal(2, session.PlayBasicAction(0, "ChangeToStance2", t, 2).Count());
        var stands = session.MonsterCell(0, t);
        for (double end = t + 1.9; t < end; t += 0.03) session.Tick(t);
        Assert.Equal(stands, session.MonsterCell(0, t));
    }

    [Fact]
    public void The_millers_drowned_strike_only_when_they_are_out_of_the_ground()
    {
        if (!HasEmerges || With(Drowned) is not { } session) return;
        double up = Clips.Value.VarietyOf(Drowned)!.EmergeMs!.Value / 1000.0;
        Assert.InRange(up, 1, 8);
        session.WakeDormant(0, (206, 200), 1).ToList();
        double? first = null;
        for (double t = 1; t < 1 + up + 3 && first is null; t += 0.03)
            if (session.Tick(t).Any(m => ActionOf(m) is not null || m[0] == 0x00 && m[1] == 0x64)) first = t;
        Assert.NotNull(first);
        Assert.InRange(first.Value, 1 + up, 1 + up + 1);
    }
}
