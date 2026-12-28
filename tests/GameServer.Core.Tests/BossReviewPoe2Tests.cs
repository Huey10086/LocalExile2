using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the review of the bosses found (27 Dec 2026): a move chained on a miss after each way to hit, the action a boss's own
/// projectile names, and a daemon out when its boss is beaten. With the real data where the case needs it.</summary>
[Collection(SharedState.Name)]
public sealed class BossReviewPoe2Tests : SharedState
{
    public BossReviewPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    const string Geonor = "Metadata/Monsters/Baron/BaronBossHumanForm", Beira = "Metadata/Monsters/Hags/UrchinHagBoss", Jamanra = "Metadata/Monsters/PerennialKingHumanBoss",
        Charge = "TCBaronBossHumanImpale", Cleave = "MASBaronBossBackwardsChargeCleave", Made = "Metadata/Monsters/GuillotineExecutioner/GuillotineExecutioner";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Lazy<Poe2Bosses> Bosses = new(() => Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);
    static bool HasCharge => Ready && Clips.Value.TableCharges.ContainsKey(Bosses.Value.Find(Geonor)!.Skills.Single(s => s.Id == Charge).SkillId.ToString());

    static BossMovePoe2 MoveOf(string boss, string effect) => InstanceSessionPoe2.BossScripts.Find(boss)!.Phases[0].Moves.First(m => m.Effect == effect);

    static Poe2Monster Real(string id, int x, bool dormant = false)
    {
        var v = Varieties.Value[id];
        var attack = Poe2Monsters.AttackOf(v, Level);
        return new(id, v.Row, 30, new MonsterObjectPoe2(x, 200, 100_000, v.Components, SharedStates: v.SharedStates,
            Skills: Bosses.Value.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 30, attack) : null), v, Level, attack, Poe2Monsters.RangedOf(v, Level)) { Dormant = dormant };
    }

    static InstanceSessionPoe2 World(Poe2Bosses table, Poe2AnimationClips clips, BossScriptPoe2 script, params Poe2Monster[] monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(3)) { BossTable = table, AnimationClips = clips, LaserSpots = true };
        s.OverrideBoss(monsters[0].VarietyId, script);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static BossScriptPoe2 Does(params BossMovePoe2[] moves) => new() { Phases = [new BossPhasePoe2("one") { Moves = moves }] };

    static List<(double T, byte[] M)> Run(InstanceSessionPoe2 s, double from, double to, Action<double>? each = null)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < to; t += 0.02)
        {
            sent.AddRange(s.Tick(t).Select(m => (t, m)));
            each?.Invoke(t);
        }
        return sent;
    }

    static bool Is(byte[] m, ushort id) => BinaryPrimitives.ReadUInt16BigEndian(m) == id;
    static int Actions(IEnumerable<(double T, byte[] M)> sent, InstanceSessionPoe2 s) =>
        sent.Count(x => Is(x.M, InstanceSkillsPoe2.ActionStartedId) && BinaryPrimitives.ReadUInt32BigEndian(x.M.AsSpan(2)) == s.MonsterId(0));

    // "If he misses, he will follow up with a Frost Cleave" (web:poe2wiki.net/wiki/Count_Geonor). The player who steps out of the charge's way
    // stands beside him again when it is over, within the cleave's reach.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Geonor_cleaves_only_after_a_charge_that_missed(bool dodged, int actions)
    {
        if (!HasCharge) return;
        var s = World(Bosses.Value, Clips.Value, Does(MoveOf(Geonor, Charge) with { CooldownSeconds = 1000 }, MoveOf(Geonor, Cleave)), Real(Geonor, 245));
        bool away = false, back = false;
        var sent = Run(s, 0, 9, t =>
        {
            var state = ((Array)WornStats.Get(s, "_monsterStates")!).GetValue(0)!;
            if (!dodged || back || state.GetType().GetField("ClipMove")!.GetValue(state) is not { } run) return;
            if (!away) { s.Walk.Place(200, 280, t); away = true; }
            if (run.GetType().GetField("Done")!.GetValue(run) is not true) return;
            s.Walk.Place(s.MonsterCell(0, t).X + 9, s.MonsterCell(0, t).Y, t);
            back = true;
        });
        Assert.Equal((dodged, dodged), (away, back));
        if (!dodged) Assert.True(s.PlayerLife < 50_000_000, "the charge did not reach him");
        Assert.Equal(actions, Actions(sent, s));
    }

    // A charge whose script calls it a melee strikes too: the hit is of the cast the boss holds, though it is aimed at the player's cell then.
    [Fact]
    public void A_table_charge_with_a_melee_hit_strikes()
    {
        if (!HasCharge) return;
        var s = World(Bosses.Value, Clips.Value, Does(BossMovePoe2.Melee(Charge) with { MinCells = 15, MaxCells = 55, CooldownSeconds = 1000 }), Real(Geonor, 245));
        bool stepped = false;
        Run(s, 0, 9, t =>
        {
            var state = ((Array)WornStats.Get(s, "_monsterStates")!).GetValue(0)!;
            if (stepped || state.GetType().GetField("ClipMove")!.GetValue(state) is null) return;
            s.Walk.Place(200, 202, t);       // still in its way
            stepped = true;
        });
        Assert.True(stepped);
        Assert.True(s.PlayerLife < 50_000_000);
    }

    // A slam in a circle of 22 round its own cell, as a geometry skill, and the same boss's plain skills.
    static readonly Poe2Bosses Table = Poe2Bosses.Parse("{\"bosses\":[{\"id\":\"" + Made + """
        ","row":1,"name":"Boss","areas":[{"area":"G1_1","level":5}],"killFlag":null,"bar":true,"skills":[
         {"effect":1199,"id":"Melee","active":"melee","castMs":1000,"levels":[[1,500,600]]},
         {"effect":1,"id":"Slam","active":"geometry_attack","castMs":1000,"levels":[[1,500,600]],"animation":"GroundSlam",
          "geometry":{"row":1685,"shape":1,"origin":3,"from":3,"to":3,"ahead":0,"radius":22,"width":0,"arc":0,"areaScales":true,"lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":0,"stepMs":0,"sweep":1}},
         {"effect":2,"id":"Plain","active":"empty_action_attack","castMs":1000,"levels":[[1,500,600]]},
         {"effect":3,"id":"Blow","active":"melee","castMs":1000,"levels":[[1,500,600]]}]}]}
        """);

    [Theory]
    [InlineData(BossShape.Melee, "Blow")]
    [InlineData(BossShape.Circle, "Plain")]
    [InlineData(BossShape.Cone, "Plain")]
    [InlineData(BossShape.Line, "Plain")]
    [InlineData(BossShape.Circle, "Slam")]
    public void Nothing_follows_a_hit_of_any_shape_that_is_chained_on_a_miss(BossShape shape, string effect)
    {
        var v = new Poe2Monsters.Variety(Made, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"],
            AttackSpeed: 1500, MaximumAttackDistance: 12, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60, AttackEffect: 1, AttackLevels: [[1, 500, 600]]);
        var attack = new Poe2Monsters.Attack(1000, 1000, 1500, 12, 500, 600);
        var boss = new Poe2Monster(Made, 1, 5, new MonsterObjectPoe2(209, 200, 100_000, v.Components, SharedStates: v.SharedStates!, Skills: Poe2Bosses.SkillsFor(Table.Find(Made)!, 5, attack)),
            v, new Poe2Monsters.LevelStats(5, 40, 10, 10, 0, 0, 0), attack);
        var move = new BossMovePoe2(effect) { Effect = effect, Shape = shape, RadiusCells = 20, WidthCells = 6, AngleDegrees = 40, DelaySeconds = 0.5, CooldownSeconds = 1000, FollowUp = "Melee", FollowUpOnMiss = true };
        var s = World(Table, Poe2AnimationClips.Empty, Does(move, BossMovePoe2.Melee("Melee", weight: 0)), boss);
        var sent = Run(s, 0, 5);
        Assert.True(s.PlayerLife < 50_000_000, "the move did not reach him");
        Assert.Equal(1, Actions(sent, s));
    }

    // Her spear is a triggered action of her own (0x1f9), and its projectile flies by the client's rule: the hit names that action, not the
    // barrage whose clip lets it go (PORTING-POE2.md: the client's projectile belongs to the action that made it).
    [Fact]
    public void Beiras_spears_name_the_action_that_threw_them()
    {
        if (!Ready) return;
        var she = Real(Beira, 230);
        Assert.NotNull(she.Ranged!.Projectile!.Volley);
        var s = World(Bosses.Value, Clips.Value, Does(MoveOf(Beira, "HagBossIceSpearBarrage") with { CooldownSeconds = 1000 }), she);
        var flown = new List<ushort>();
        s.MonsterVolleyReleased = (sequence, _) => flown.Add(sequence);
        var sent = Run(s, 0, 9);
        var thrown = sent.Where(x => Is(x.M, InstanceSkillsPoe2.TriggeredActionId)).Select(x => BinaryPrimitives.ReadUInt16BigEndian(x.M.AsSpan(17))).ToList();
        Assert.Equal(5, thrown.Count);
        Assert.Equal(thrown, flown);
        var hits = sent.Where(x => Is(x.M, InstanceSkillsPoe2.ActionHitId) && x.M[15] == 0x31).ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, x => Assert.Contains(BinaryPrimitives.ReadUInt16BigEndian(x.M.AsSpan(16)), thrown));
        Assert.All(hits, x => Assert.Equal(InstanceSkillsPoe2.FirstDetachedClone, x.M[18]));
    }

    // The storm flies for 23 s; he is beaten 2 s after it came.
    [Fact]
    public void Jamanras_storm_goes_when_he_is_beaten()
    {
        if (!Ready) return;
        const string effect = "MDPerennialKingObsidianBall";
        string storm = DaemonPathPoe2.Needs(effect).Single().Variety;
        var s = World(Bosses.Value, Clips.Value, Does(MoveOf(Jamanra, effect) with { CooldownSeconds = 1000 }) with { CannotDie = true }, Real(Jamanra, 212), Real(storm, 220, dormant: true));
        double t = 0;
        for (; t < 12 && !s.IsDaemon(1); t += 0.02) s.Tick(t);
        Assert.True(s.IsDaemon(1), "no storm came");
        Run(s, t, t + 2);
        Assert.True(s.IsDaemon(1));
        SetLife(s, 0, 5);
        var sent = ((IEnumerable<byte[]>)Call(s, "DamageMonster", 0, 100_000, t + 2, 500)!).ToList();
        Assert.Equal(1, s.MonsterLife(0));
        sent.AddRange(Run(s, t + 2, t + 30).Select(x => x.M));
        Assert.False(s.IsDaemon(1));
        Assert.True(s.IsDormant(1));
        Assert.Single(sent, m => m.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(s.MonsterId(1))));
    }
}
