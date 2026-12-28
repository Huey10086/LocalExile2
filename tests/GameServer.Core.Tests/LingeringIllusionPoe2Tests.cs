using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SpiritKitPoe2;

namespace GameServer.Core.Tests;

/// <summary>Lingering Illusion (InstanceSessionPoe2.LingeringIllusion.cs).</summary>
[Collection(SharedState.Name)]
public class LingeringIllusionPoe2Tests : SharedState
{
    [Theory]
    [Trait("Confirms", "LingeringIllusionPlayer")]
    [InlineData(1, 0.0)]
    [InlineData(20, 0.76)]
    public void A_dodge_roll_leaves_an_illusion_whose_destruction_drops_a_power_charge(int level, double another)
    {
        if (!Ready) return;
        var s = Illusionist(level);
        Assert.Empty(s.Illusions);
        Roll(s, 2);
        var (id, life) = Assert.Single(s.Illusions);
        Assert.Equal(Math.Max(1, (int)typeof(InstanceSessionPoe2).GetField("_maximumLife", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)! / 100), life);
        HitIllusion(s, id, life - 1, 2.5);
        Assert.Equal(1, Assert.Single(s.Illusions).Life);
        Assert.Empty(s.Remnants);
        HitIllusion(s, id, 1000, 2.6);
        Assert.Empty(s.Illusions);
        Assert.InRange(s.Remnants.Count, 1, another > 0 ? 2 : 1);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 2.6));
        int left = s.Remnants.Count;
        Roll(s, 2.9, 3);                                         // back over it
        Run(s, 2.96, 3.8);
        Assert.Equal(left, s.Charges(ChargeTypePoe2.Power, 3.8));

        while (s.Illusions.Count > 0) HitIllusion(s, s.Illusions[0].Id, 1000, 3.9);
        Clear();
        int remnants = 0;                                         // the chance for another one
        for (int n = 0; n < 400; n++)
        {
            WornStats.Call(s, "LeaveIllusion", (250, 200), 4.0);
            HitIllusion(s, s.Illusions[0].Id, 1000, 4);
            remnants += s.Remnants.Count;
            Clear();
        }
        Assert.InRange(remnants / 400.0, 1 + another - 0.08 * Math.Sign(another), 1 + another + 0.08 * Math.Sign(another));

        void Clear() => ((System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_remnants", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!).Clear();
    }

    [Fact]
    [Trait("Confirms", "LingeringIllusionPlayer")]
    public void An_illusion_nobody_destroys_goes_after_three_seconds_and_leaves_nothing()
    {
        if (!Ready) return;
        var s = Illusionist(20);
        Roll(s, 2);
        Run(s, 2, 4.9);
        Assert.Single(s.Illusions);
        Run(s, 4.9, 5.2);
        Assert.Empty(s.Illusions);
        Assert.Empty(s.Remnants);
        var without = Illusionist(20, on: false);
        Roll(without, 2);
        Assert.Empty(without.Illusions);
    }

    [Fact]
    public void The_client_is_told_of_the_power_charges_remnant()
    {
        if (!Ready) return;
        var s = Illusionist(1);
        s.RemnantsShown = true;
        Roll(s, 2);
        var client = new SpiritKitPoe2.RemnantClient(s.PlayerId);
        HitIllusion(s, s.Illusions[0].Id, 1000, 2.5);
        client.Read(SkillsWestWorldPoe2.Run(s, 2.5, 2.6).Select(m => m.Message));
        Assert.Equal(2u, Assert.Single(client.Tasks[0x279f]).Extra);         // the task of charges, a Power Charge
        Assert.Equal(s.Remnants, client.All);
    }

    [Fact]
    [Trait("Confirms", "LingeringIllusionPlayer")]
    public void The_client_is_told_which_object_the_illusion_is_after_it_has_the_object()
    {
        if (!Ready) return;
        (List<byte[]> Sent, uint Illusion, uint Player) Left()
        {
            var s = Illusionist(1);
            var sent = s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -3, 0), 2).ToList();
            sent.AddRange(s.Tick(2.06));
            return (sent, Assert.Single(s.Illusions).Id, s.PlayerId);
        }
        static bool Is(byte[] m, ushort id) => m.Length > 6 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m) == id;
        bool before = InstanceSessionPoe2.IllusionLookShown;
        Assert.Equal(Environment.GetEnvironmentVariable("Game_POE2_ILLUSION_LOOK") != "0", before);
        try
        {
            InstanceSessionPoe2.IllusionLookShown = false;
            Assert.DoesNotContain(Left().Sent, m => Is(m, InstanceSkillsPoe2.DetachedActionId));
            InstanceSessionPoe2.IllusionLookShown = true;
            var (sent, illusion, player) = Left();
            int told = sent.FindIndex(m => Is(m, InstanceSkillsPoe2.DetachedActionId));
            Assert.True(told > 0);
            byte[] message = sent[told];
            uint skill = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(message.AsSpan(15));
            Assert.True(InstanceGemsPoe2.IsFurtherSkill(skill));
            // The second effect's action, its skill, and the copy's id as it lies in memory.
            Assert.Equal(InstanceSkillsPoe2.DetachedAction(player, (ushort)PresetWorldPoe2.Gems.Triggered("LingeringIllusionSpawnPlayer")!.Effect.Action, skill,
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(19)), 0, BitConverter.GetBytes(illusion)), message);
            // The object is there first, and the player has the skill.
            var idBytes = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(idBytes, illusion);
            Assert.InRange(sent.FindIndex(m => m.AsSpan().IndexOf(idBytes) >= 0), 0, told - 1);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(idBytes, skill);   // a component's own bytes
            Assert.InRange(sent.FindIndex(m => m.AsSpan().IndexOf(idBytes) >= 0), 0, told - 1);
        }
        finally { InstanceSessionPoe2.IllusionLookShown = before; }
    }
}
