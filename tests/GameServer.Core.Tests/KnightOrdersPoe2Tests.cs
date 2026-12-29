using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Skeletal Knight's cleave and shield bash with the game's own data: they land at the same moment whichever form their order has
/// (InstanceSessionPoe2.OrderForms.cs).</summary>
[Collection(SharedState.Name)]
public class KnightOrdersPoe2Tests : SharedState
{
    const string Knight = "Metadata/Monsters/SkeletalKnight/SkeletalKnight";

    // Every use of the skill: when it began, and when she first lost life before its next order.
    static List<(double Began, double? Struck, int Flags)> Uses(string effect, bool recorded)
    {
        InstanceSessionPoe2.OrdersAsRecorded = recorded;
        var level = new Poe2Monsters.LevelStats(8, 100_000, 100, 10, 1000, 10, 10);
        var v = new[] { "monster-varieties.json", "monster-varieties-later.json" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table(f))).First(x => x.Key == Knight).Value;
        var m = new Poe2Monster(Knight, v.Row, 8, new MonsterObjectPoe2(209, 200, 100_000, v.Components), v, level, Poe2Monsters.AttackOf(v, level), Poe2Monsters.RangedOf(v, level));
        m = m with { Kit = Poe2MonsterSkills.Build(Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).Find(Knight), m) };
        uint skill = m.Kit!.Moves.First(x => x.Effect == effect).SkillId;
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [m], random: new Random(1))
        {
            MonsterSkillsEnabled = true, ChaseByOrder = true, AnimationClips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")),
            HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")),
        };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var uses = new List<(double Began, double? Struck, int Flags)>();
        uint current = 0;
        int life = s.PlayerLife;
        for (int k = 0; k < 1200; k++)
        {
            double t = k / 60.0;
            foreach (byte[] b in s.Tick(t))
                if (b is [0x01, 0xc8, ..] && BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(2)) == s.MonsterId(0))
                {
                    current = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(b.Length - 7));
                    if (current == skill) uses.Add((t, null, b[13] << 8 | b[14]));
                }
            if (s.PlayerLife < life && current == skill && uses[^1].Struck is null) uses[^1] = uses[^1] with { Struck = t };
            life = s.PlayerLife;
        }
        return uses;
    }

    [Theory]
    // Official server, 28 Dec 2026, 1.0.1: two cleaves struck, 0.994 and 1.076 s after their begin. Ours is told up to two frames before the contact (QueuedHitLeadSeconds).
    [InlineData("SkeletalKnightCleave", 0.93, 1.10)]
    [InlineData("GASkeletalKnightShieldBash", 1.10, 1.23)]      // not in that recording: its clip's contact (1.164 s), read in the client
    public void A_knights_blow_lands_at_its_moment_in_either_form(string effect, double from, double to)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        bool was = InstanceSessionPoe2.OrdersAsRecorded;
        try
        {
            var before = Uses(effect, false);
            var after = Uses(effect, true);
            Assert.NotEmpty(after);
            Assert.All(before, u => Assert.NotEqual(0, u.Flags & 0x400));
            Assert.All(after, u => Assert.Equal(0x80, u.Flags));
            Assert.Equal(before.Select(u => (u.Began, u.Struck)), after.Select(u => (u.Began, u.Struck)));
            var struck = after.Where(u => u.Struck is not null).Select(u => u.Struck!.Value - u.Began).ToList();
            Assert.True(struck.Count > 0, $"{after.Count} uses, none struck");
            Assert.All(struck, d => Assert.InRange(d, from, to));
        }
        finally { InstanceSessionPoe2.OrdersAsRecorded = was; }
    }
}
