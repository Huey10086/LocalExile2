using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Zalmarath's height and entrance (PORTING-POE2.md, "A boss off the ground").</summary>
public class ZalmarathPoe2Tests
{
    const string Titan = "Metadata/Monsters/TitanBoss/TitanBoss", Middle = "Metadata/Monsters/TitanBoss/Objects/TitanArenaMiddle";
    const uint BossId = 0x1001;

    static readonly Poe2Bosses Table = Poe2Bosses.Parse("""
        {"bosses": [
         {"id":"Metadata/Monsters/TitanBoss/TitanBoss","row":429,"name":"Zalmarath, the Colossus","areas":[{"area":"G2_7","level":22}],"bar":true,
          "skills":[
           {"effect":1198,"id":"MAASTitanBossSwordOuter","active":"melee","castMs":1000,"levels":[[1,500,600]]},
           {"effect":2735,"id":"CTS1BossFightStart","active":"change_to_stance1","castMs":1000,"levels":[[1,22701,28137]],"starting":true}
          ]}
        ]}
        """);

    // TitanBoss.act: stance2 holds only Idle = emerge_idle_01, the first frame of emerge_01; Emerge is a key of its own.
    static readonly Poe2AnimationClips Clips = new(
        new Dictionary<string, Poe2AnimationClips.Variety>
        {
            [Titan] = new(["Metadata/Monsters/TitanBoss/TitanBoss.ao"], false, true, new Dictionary<string, Poe2AnimationClips.Key>
            {
                ["Emerge"] = new([new Poe2AnimationClips.Entry("emerge_01")]),
            }, Stance: "stance2"),
        },
        new Dictionary<string, Poe2AnimationClips.Rig>
        {
            ["Metadata/Monsters/TitanBoss/TitanBoss.ao"] = new("Art/Models/MONSTERS/TitanBoss/rig.amd", new() { ["emerge_01"] = new(8900, new()) }),
        },
        []);

    // boss_01.arm: "force:mapboss1" in the abyss, TitanArenaMiddle on the platform "1 -296.875".
    [Fact]
    public void He_stands_at_the_height_of_his_arenas_middle()
    {
        IReadOnlyList<Poe2Areas.PlacedObject> room = [new(Middle, null, "boss_01.arm", 3091, 1413, 0, -296.875f)];

        var placed = Table.Place("G2_7", room, [(3170, 1414, 4.72f)], new HashSet<string>())[^1];
        Assert.Equal((Titan, -296.875f), (placed.Type, placed.Height));

        var varieties = new Dictionary<string, Poe2Monsters.Variety> { [Titan] = new(Titan, 429, MonsterObjectPoe2.BaseComponents) };
        var boss = Assert.Single(Poe2Monsters.InArea([placed], varieties, 22, [], [])).Object;
        // Positioned after the two header bytes: x, y, rotation, team, flags0 with bit 2, two flag bytes, -z / 7.8125, z.
        byte[] blob = boss.Blob(), ground = (boss with { Height = null }).Blob();
        Assert.Equal(ground.Length + 8, blob.Length);
        Assert.Equal((0x04, 0), (blob[16], ground[16]));
        Assert.Equal((38, -296.875f), (BitConverter.ToInt32(blob, 19), BitConverter.ToSingle(blob, 23)));
        Assert.Equal(ground[19..], blob[27..]);
    }

    [Fact]
    public void His_fight_starts_with_the_change_of_stance_and_then_his_emerge()
    {
        var variety = new Poe2Monsters.Variety(Titan, 429, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["emerged"],
            AttackSpeed: 6000, MaximumAttackDistance: 80, MovementSpeed: 0, MaxAgroRange: 60, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var level = new Poe2Monsters.LevelStats(22, 20, 10, 10, 0, 0, 0);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000),
            monsters: [new Poe2Monster(Titan, 429, 22, new MonsterObjectPoe2(215, 200, 1000, variety.Components, SharedStates: ["emerged"]), variety, level, Poe2Monsters.AttackOf(variety, level))],
            random: new Random(1)) { BossTable = Table, AnimationClips = Clips };
        s.OverrideBoss(Titan, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [BossMovePoe2.Melee("MAASTitanBossSwordOuter")] }] });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);

        var actions = new List<(double At, uint Skill)>();
        for (double t = 0; t < 12; t += 0.05)
            foreach (var m in s.Tick(t).Where(m => m.AsSpan().StartsWith(InstanceSkillsPoe2.ActionStarted(BossId, 215, 200, 0, 0, 0, 0).AsSpan(0, 6))))
                actions.Add((t, new[] { 0x102u, 0x103u, BossBasicActionsPoe2.SkillId("Emerge")!.Value }.Single(id =>
                    m.AsSpan().IndexOf(new[] { (byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id }) > 6)));

        Assert.Equal([0x103u, 0x20004101u], actions.Take(2).Select(a => a.Skill));
        Assert.Equal(actions[0].At, actions[1].At);
        Assert.Equal(1, s.BossStateValue(0, "emerged"));
        // The clip lasts 8.9 s: no blow before.
        Assert.All(actions.Skip(2), a => Assert.True(a.Skill == 0x102 && a.At >= actions[0].At + 8.9 - 1e-6, $"{a}"));
        Assert.True(actions.Count > 2);
    }
}
