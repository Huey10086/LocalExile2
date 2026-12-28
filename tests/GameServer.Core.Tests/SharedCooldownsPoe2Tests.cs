using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Moves of one cooldown group (GrantedEffectsPerLevel CooldownGroup) share their cooldown, those of a monster's kit and a boss's.</summary>
[Collection(SharedState.Name)]
public sealed class SharedCooldownsPoe2Tests : SharedState
{
    const string Id = "Metadata/Monsters/Test/TwoSlams";
    static readonly Poe2Monsters.LevelStats Level = new(10, 100, 10, 10, 10, 10, 10);

    static Poe2Monster Monster(string groups)
    {
        var variety = new Poe2Monsters.Variety(Id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 6,
            MovementSpeed: 10, MaxAgroRange: 60, AttackEffect: 1195, AttackLevels: [[1, 21391, 26777]]);
        var table = Poe2MonsterSkills.Parse($$"""
        {"monsters": [{"id":"{{Id}}","name":"Two Slams","tags":["melee"],"skills":[
          {"effect":1195,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"role":"move"},
          {"effect":7001,"id":"SlamLeft","active":"execute_geal","castMs":1000,"levels":[[1,1,1]],"cooldownMs":6000,"role":"move"{{groups.Split('|')[0]}}},
          {"effect":7002,"id":"SlamRight","active":"execute_geal","castMs":1000,"levels":[[1,1,1]],"cooldownMs":6000,"role":"move"{{groups.Split('|')[1]}}}]}]}
        """);
        var m = new Poe2Monster(Id, 260, 10, new MonsterObjectPoe2(204, 200, 100, MonsterObjectPoe2.BaseComponents), variety, Level,
            Poe2Monsters.AttackOf(variety, Level), null);
        return m with { Kit = Poe2MonsterSkills.Build(table.Find(Id), m) };
    }

    static InstanceSessionPoe2 World(Poe2Monster m, BossScriptPoe2? boss = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [m], random: new Random(1)) { MonsterSkillsEnabled = true };
        if (boss is not null) s.OverrideBoss(Id, boss);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static List<(double At, uint Skill)> Actions(InstanceSessionPoe2 s, double seconds)
    {
        var all = new List<(double, uint)>();
        for (double t = 0; t <= seconds; t += 0.05)
            all.AddRange(s.Tick(t).Where(x => BinaryPrimitives.ReadUInt16BigEndian(x) == InstanceSkillsPoe2.ActionStartedId)
                .Select(x => (t, BinaryPrimitives.ReadUInt32BigEndian(x.AsSpan(x.Length - 7)))));
        return all;
    }

    [Theory]
    [InlineData(",\"cooldownGroup\":2|,\"cooldownGroup\":2", true, true)]
    [InlineData(",\"cooldownGroup\":2|,\"cooldownGroup\":2", false, false)]
    [InlineData(",\"cooldownGroup\":2|,\"cooldownGroup\":3", true, false)]
    [InlineData("|", true, false)]        // a file written before the groups
    public void A_use_starts_the_cooldown_of_the_other_moves_of_its_group(string groups, bool on, bool shared)
    {
        bool was = InstanceSessionPoe2.SharedCooldowns;
        try
        {
            InstanceSessionPoe2.SharedCooldowns = on;
            var m = Monster(groups);
            var slams = m.Kit!.Moves.Where(x => x.Effect.StartsWith("Slam", StringComparison.Ordinal)).Select(x => x.SkillId).ToHashSet();
            Assert.Equal(2, slams.Count);
            var at = Actions(World(m), 40).Where(a => slams.Contains(a.Skill)).Select(a => a.At).ToList();
            Assert.True(at.Count >= 5, $"{at.Count} slams");
            Assert.Equal(shared, at.Zip(at.Skip(1)).All(p => p.Second - p.First >= 6 - 1e-6));
        }
        finally { InstanceSessionPoe2.SharedCooldowns = was; }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void A_boss_shares_them_too(bool on, bool shared)
    {
        bool was = InstanceSessionPoe2.SharedCooldowns;
        try
        {
            InstanceSessionPoe2.SharedCooldowns = on;
            BossMovePoe2 Move(string name) => BossMovePoe2.Circle(name, 10, 0.5, cooldown: 6) with { ActionSeconds = 1, CooldownGroup = 2 };
            var s = World(Monster("|") with { Kit = null }, new BossScriptPoe2 { Phases = [new("one") { Moves = [Move("SlamLeft"), Move("SlamRight")] }] });
            Assert.True(s.IsBoss(0));
            var at = Actions(s, 40).Select(a => a.At).ToList();
            Assert.True(at.Count >= 5, $"{at.Count} moves");
            Assert.Equal(shared, at.Zip(at.Skip(1)).All(p => p.Second - p.First >= 6 - 1e-6));
        }
        finally { InstanceSessionPoe2.SharedCooldowns = was; }
    }
}
