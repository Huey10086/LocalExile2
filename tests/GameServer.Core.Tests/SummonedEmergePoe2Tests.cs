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

    static InstanceSessionPoe2? With(string variety)
    {
        var made = Poe2Monsters.InArea([new(variety, null, null, 206, 200, 0)], Varieties.Value, 10, Levels, []).SingleOrDefault();
        if (made is null) return null;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made with { Dormant = true }], random: new Random(1)) { AnimationClips = Clips.Value };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // The id of an action start's skill (seven bytes before its end).
    static uint? ActionOf(byte[] m) => m.Length > 14 && m[0] == 0x01 && m[1] == 0xc8 ? BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) : null;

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

    // Made for stance2 (axe and shield): told after its Emerge. In the default stance the client plays the Taunt's looping clip, which never ends.
    [Fact]
    public void The_executioners_axe_helper_is_put_into_its_stance()
    {
        if (!HasEmerges || With(Act1BossScripts.ExecutionerMinionAxe) is not { } session) return;
        var sent = session.WakeDormant(0, (206, 200), 1).ToList();
        uint[] actions = [.. sent.Select(ActionOf).OfType<uint>()];
        Assert.Equal([BossBasicActionsPoe2.SkillId("Emerge")!.Value, BossBasicActionsPoe2.SkillId("ChangeToStance2")!.Value], actions);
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
