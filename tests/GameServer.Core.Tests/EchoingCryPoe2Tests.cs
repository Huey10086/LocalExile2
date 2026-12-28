using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Core.Accounts;

namespace GameServer.Core.Tests;

// Echoing Cry (InstanceSessionPoe2.WarcrySupports.cs), against the same warcry without it.
public class EchoingCryPoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Echoing_Cry_echoes_twice_over_a_growing_area_with_less_damage()
    {
        if (!HitSupports) return;
        // When each monster loses life, and how much.
        List<(int Monster, double After, int Damage)> Hits(string? support)
        {
            var (s, at) = Crier("Seismic Cry", support, MonsterRarity.Normal, 20, 33, 42);
            int[] life = [.. Enumerable.Range(0, 3).Select(s.MonsterLife)];
            Assert.True(Cries(s, at));
            List<(int, double, int)> hits = [];
            for (double t = at; t < at + 5; t += Frame)
            {
                s.Tick(t);
                for (int i = 0; i < 3; i++) if (s.MonsterLife(i) < life[i]) { hits.Add((i, t - at, life[i] - s.MonsterLife(i))); life[i] = s.MonsterLife(i); }
            }
            return hits;
        }
        // The radius of 40 is 36.8 cells; with half the area 26, then at twice and three times that 36.8 and 45.
        var plain = Hits(null);
        Assert.Equal([0, 1], plain.Select(h => h.Monster));
        var with = Hits("Echoing Cry");
        Assert.Equal([0, 0, 1, 0, 1, 2], with.Select(h => h.Monster));
        foreach (var (hit, after) in with.Zip([0, 1.3, 1.3, 2.6, 2.6, 2.6])) Assert.Equal(after, hit.After, 0.05);
        Assert.All(with, h => Assert.Equal(0.6, h.Damage / (double)plain[0].Damage, 2));
        SupportProof.Of("Echoing Cry", "base_warcry_echo_X_times", "warcry_echo_delay_ms_from_support", "support_echoing_cry_area_of_effect_+%_final",
            "warcry_echo_area_of_effect_+%_final_per_repeat", "support_echoing_cry_damage_+%_final");
    }

    [Fact]
    public void Echoing_Cry_counts_half_the_power_and_waits_for_ten_metres()
    {
        if (!HitSupports) return;
        int Empowers(string? support)
        {
            var (s, at) = Crier("Infernal Cry", support, MonsterRarity.Rare, 5, 6, 7, 8);
            Assert.True(Cries(s, at));
            return s.EmpoweredAttacks;
        }
        int plain = Empowers(null);
        Assert.True(plain is >= 2 and < 5, $"{plain} attacks");
        Assert.Equal(plain / 2, Empowers("Echoing Cry"));

        // Its cooldown is over long before the way is gone.
        var (s, at) = Crier("Infernal Cry", "Echoing Cry", MonsterRarity.Rare, 5);
        Assert.True(Cries(s, at));
        for (double t = at; t < at + 20; t += Frame) s.Tick(t);
        Assert.False(Cries(s, at + 20));
        double back = WalkBy(s, 50, WalkBy(s, -49, at + 20));
        Assert.False(Cries(s, back));
        Assert.True(Cries(s, WalkBy(s, 1, back)));
        SupportProof.Of("Echoing Cry", "support_echoing_cry_warcry_monster_power_+%_final", "skill_unusable_until_moved_X_distance");
    }

    // The client starts no action of the skill before the buffs of its own id and action count as many as the support asks (ActiveSkillRequirements;
    // 0x141c1a360, 0x141c1a540). Without them it takes the use and plays nothing: seen in the real client with Seismic Cry.
    [Fact]
    public void The_client_can_count_the_way_for_the_skill_itself()
    {
        if (!HitSupports) return;
        // Every warcry a gem gives, and an attack with the other support that asks for it.
        var cries = PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Warcry")).Select(g => (Gem: g, Support: "Echoing Cry")).ToList();
        Assert.Contains(cries, c => c.Gem.Name == "Seismic Cry");
        Assert.Contains(cries, c => c.Gem.Name == "Infernal Cry");
        foreach (var (gem, support) in cries.Append((GemNamed("Boneshatter"), "Hit and Run")))
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), [new(gem.Hash, 20, 0), new(GemNamed(support).Hash, 1, 0, 0)], [Still(205, 200, Many, MonsterRarity.Normal)], new Middle(0.5));
            List<byte[]> sent = [];
            for (double t = 0.01; t < 1; t += Frame) sent.AddRange(s.Tick(t));
            var counted = Counted(s, sent);
            // Neither support fits a skill that has a condition already (their ExcludedActiveSkillTypes): Ancestral Cry.
            bool fits = !gem.Effect.Is("HasUsageCondition");
            Assert.True(fits ? counted.Count == 1 && counted[0] == (InstanceGemsPoe2.GemSkillId(0), gem.Effect.Action) : counted.Count == 0, $"{gem.Name}: {string.Join(", ", counted)}");
        }
    }

    // Two such skills: each has its own count.
    [Fact]
    public void Two_cries_that_ask_for_a_way_have_a_count_each()
    {
        if (!HitSupports) return;
        var (seismic, infernal, echo) = (GemNamed("Seismic Cry"), GemNamed("Infernal Cry"), GemNamed("Echoing Cry"));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(seismic),
            [new(seismic.Hash, 20, 0), new(echo.Hash, 1, 0, 0), new(infernal.Hash, 20, 1), new(echo.Hash, 1, 1, 0)], [Still(205, 200, Many, MonsterRarity.Normal)], new Middle(0.5));
        List<byte[]> sent = [];
        for (double t = 0.01; t < 1; t += Frame) sent.AddRange(s.Tick(t));
        Assert.Equal([(InstanceGemsPoe2.GemSkillId(0), seismic.Effect.Action), (InstanceGemsPoe2.GemSkillId(1), infernal.Effect.Action)], Counted(s, sent).Order());
    }

    private static ushort IdOf(byte[] m) => m.Length < 2 ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(m);

    // The skills whose way the client counts after these messages: id and action of each buff it still has.
    private static List<(uint Skill, ushort Action)> Counted(InstanceSessionPoe2 s, IEnumerable<byte[]> sent)
    {
        int row = s.Buffs.Find("skill_instance_unusable_until_moved_X_distance")!.Row;
        Dictionary<ushort, (uint, ushort)> has = [];
        foreach (byte[] m in sent)
        {
            if (IdOf(m) is not (InstanceBuffsPoe2.AddBuffId or InstanceBuffsPoe2.RemoveBuffId) || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != s.PlayerId) continue;
            ushort instance = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13));
            if (IdOf(m) == InstanceBuffsPoe2.RemoveBuffId) has.Remove(instance);
            else if (BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)) == row)
            {
                // After the source, its skill and the u16 of 1.0 the flags: the skill alone, so its action and id follow.
                int at = 13 + 2 + 2 + 4 + 2 + (Poe2Build.Is100 ? 2 : 0);
                Assert.Equal((ushort)InstanceBuffsPoe2.BuffFlags.Skill, BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at)));
                has[instance] = (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at + 4)), BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at + 2)));
            }
        }
        return [.. has.Values];
    }

    // The other damage supports reach a warcry's own hit too (none did).
    [Theory]
    [InlineData("Seismic Cry")]
    [InlineData("Arctic Howl")]
    public void A_warcrys_own_hit_takes_the_damage_of_its_supports(string cry)
    {
        if (!HitSupports) return;
        int Hit(string? support)
        {
            var (s, at) = Crier(cry, support, MonsterRarity.Normal, 5);
            Assert.True(Cries(s, at));
            s.Tick(at + 0.5);
            return Many - s.MonsterLife(0);
        }
        Assert.Equal(0.6, Hit("Echoing Cry") / (double)Hit(null), 2);
    }
}
