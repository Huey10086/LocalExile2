using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A boss whose entrance clip moves its object comes where the clip takes him: the Queen of Filth out of her pool.</summary>
[Collection(SharedState.Name)]
public class IntroClipMovesPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Boss = "Metadata/Monsters/Test/Bather";

    static readonly Poe2Bosses Table = Poe2Bosses.Parse("{\"bosses\":[{\"id\":\"" + Boss + """
        ","row":1,"name":"Boss","areas":[{"area":"G1_1","level":5}],"killFlag":null,"bar":true,"skills":[
         {"effect":1199,"id":"Melee","active":"melee","castMs":1000,"levels":[[1,500,600]]},
         {"effect":3323,"id":"CTS1BossFightStart","active":"change_to_stance1","castMs":1000,"levels":[[1,1,1]],"starting":true}]}]}
        """);

    // 230 units (21.16 cells) with nothing in the way, then 230 up to a wall.
    static readonly Poe2AnimationClips Clips = Poe2AnimationClips.Parse("""
        {"animations":{},"fallbacks":{},"gaps":[],
         "rigs":{"b.ao":{"amd":"b.amd","clips":{"emerge":{"length":4000,"events":{},"moves":[
           {"from":1000,"to":2000,"mode":"Nothing","path":[[1000,0],[2000,230]]},{"from":2000,"to":3000,"mode":"Everything","path":[[2000,0],[3000,230]]}]}}}},
         "varieties":{"
        """.TrimEnd() + Boss + """
        ":{"aos":["b.ao"],"stance":"stance2","stances":{"stance2":["ChangeToStance1"]},"skills":{},"slowToIdle":false,"usesAnimationLength":true,
          "acts":{"ChangeToStance1":{"pool":[{"clip":"emerge"}]}}}}}
        """);

    // The boss at (200, 200) in water that ends at x = 215; a wall from x = 230 on. A rotation of 90 degrees looks along x.
    static InstanceSessionPoe2 Fight(bool on)
    {
        var v = new Poe2Monsters.Variety(Boss, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"], AttackSpeed: 1500, MaximumAttackDistance: 6,
            MovementSpeed: 17, ObjectSize: 3, MaxAgroRange: 200, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var attack = new Poe2Monsters.Attack(1000, 1000, 1500, 6, 500, 600);
        var monster = new Poe2Monster(Boss, 1, 5, new MonsterObjectPoe2(200, 200, 100000, v.Components, (float)(Math.PI / 2), SharedStates: v.SharedStates!,
            Skills: Poe2Bosses.SkillsFor(Table.Find(Boss)!, 5, attack)), v, new Poe2Monsters.LevelStats(5, 40, 10, 10, 0, 0, 0), attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 224, GridY: 260, Life: 500000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: (x, _) => x is >= 215 and < 230, monsters: [monster], random: new Random(3))
            { BossTable = Table, AnimationClips = Clips, IntroClipMoves = on };
        session.OverrideBoss(Boss, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [] }] });
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static (int X, int Y) After(InstanceSessionPoe2 s, double seconds)
    {
        for (int k = 0; k <= seconds * 100; k++) _ = s.Tick(k * 0.01).Count();
        return s.MonsterCell(0, seconds);
    }

    [Fact]
    public void The_entrance_carries_him_out_of_the_water_and_up_to_the_wall()
    {
        Assert.Equal((200, 200), After(Fight(true), 0.9));
        Assert.Equal((221, 200), After(Fight(true), 2.02));     // over the water, which nobody walks on
        var end = After(Fight(true), 3.5);
        Assert.InRange(end.X, 224, 229);
        Assert.Equal(200, end.Y);
    }

    /// <summary>Every boss of the data whose entrance carries him: it ends, and then he fights who stands beside the place it took him to.</summary>
    [Fact]
    public void After_it_every_boss_of_the_data_fights()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        string In(string file) => Path.Combine(root, "data", "poe2", file);
        if (!File.Exists(In("bosses-late.json")) || !File.Exists(In("animation-clips.json"))) return;
        var (table, clips, late) = (Poe2Bosses.Load(In("bosses.json")), Poe2AnimationClips.Load(In("animation-clips.json")), Poe2BossesLate.Load(In("bosses-late.json")));
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var (report, idle, seen) = (new List<string>(), new List<string>(), new HashSet<string>());
        foreach (string file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, known) in File.Exists(In(file)) ? Poe2Monsters.Load(In(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                if (table.Find(id) is not { } boss || !seen.Add(id) || BossBasicActionsPoe2.StanceNumber(clips.VarietyOf(id)?.Stance) is not > 1
                    || clips.KeyLengthMs(id, "ChangeToStance1") is not { } ms) continue;
                var v = known with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                var attack = new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1);
                var states = new[] { "boss_life_bar", "disable_life_bar", "first_aggro", "dead" };
                var monster = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(600, 600, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
                    Skills: Poe2Bosses.SkillsFor(boss, 10, attack)), v, levels[9], attack);
                var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 600, GridY: 640, Life: 500_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                    monsters: [monster], random: new Random(3)) { AnimationClips = clips, BossTable = table };
                if (InstanceSessionPoe2.BossScripts.Find(id) is null)
                    s.OverrideBoss(id, late.TryGetValue(id, out var record) && InstanceSessionPoe2.LateScript(record, levels) is { } made ? made : BossScriptPoe2.FromData(boss));
                s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
                double over = ms / 1000.0 + 2;
                for (double t = 0; t < over; t += 0.05) _ = s.Tick(t).Count();
                var at = s.MonsterCell(0, over);
                if (at == (600, 600)) continue;
                s.Walk.Place(at.X, at.Y + 12, over);
                double? began = null;
                for (double t = over; t < over + 15 && began is null; t += 0.05) if (s.Tick(t).Any(m => m[0] == 0x01 && m[1] == 0xc8)) began = t - over;
                report.Add($"{boss.Name} ({id.Split('/')[^1]}): ({at.X - 600}, {at.Y - 600}), acts after {began:0.0}");
                if (began is null) idle.Add(report[^1]);
            }
        if (Environment.GetEnvironmentVariable("LE2_INTRO_REPORT") is { Length: > 0 } path) File.WriteAllLines(path, report);
        Assert.True(report.Count > 10, $"{report.Count} carried: {string.Join("; ", report)}");
        foreach (string name in (string[])["MedvedBoss", "IgnagdukBogWitch", "QueenofFilfthBoss_", "PrisonerBoss", "YamaBoss", "RatKing"]) Assert.Contains(report, r => r.Contains($"({name})", StringComparison.Ordinal));
        Assert.True(idle.Count == 0, "stands idle after his entrance: " + string.Join("; ", idle));
    }

    [Fact]
    public void Switched_off_he_stays_where_he_was_created() => Assert.Equal((200, 200), After(Fight(false), 3.5));
}
