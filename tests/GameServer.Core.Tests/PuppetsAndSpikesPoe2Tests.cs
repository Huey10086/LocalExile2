using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Puppet Master's stacks and the offerings' spikes.</summary>
public class PuppetsAndSpikesPoe2Tests
{
    const string Warriors = "SummonSkeletalWarriorsPlayer";
    const int Big = 10_000_000;

    static InstanceSessionPoe2 World(string effect, int level, IReadOnlyList<Poe2Monster> monsters, string[] others, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, [], others);
        s.BonusSpirit = 2000;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Run(s, 0.1, 1);
        return s;
    }

    static IList Minions(InstanceSessionPoe2 s) => (IList)SkillsEastWorldPoe2.Field(s, "_minions")!;
    static T Get<T>(object from, string field) => (T)from.GetType().GetField(field)!.GetValue(from)!;
    static void Revive(InstanceSessionPoe2 s, double now) => SkillsEastWorldPoe2.Call(s, "OnMinionRevived", now);

    [Theory]
    [InlineData(300, 0, 0, 0, 3)]
    [InlineData(900, 0, 0, 0, 5)]
    [InlineData(900, 2, 0, 0, 7)]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(300, 0, 50, 0, 3)]
    [InlineData(300, 0, 0, 50, 3)]
    public void Puppet_master_stacks_and_what_they_give(int chance, int more, int effect, int longer, int stacks)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [], [], ("surpassing_chance_%_to_gain_1_puppeteer_stack_when_one_of_your_minions_is_revived", chance),
            ("max_puppet_master_stacks_+", more), ("puppet_master_effect_+%", effect), ("puppet_master_duration_+%", longer));
        var m = Minions(s)[0]!;
        double Call(string method, params object[] with) => (double)SkillsEastWorldPoe2.Call(s, method, with)!;
        double damage = Call("MinionDamageMoreOn", m, -1, 1.0), speed = Call("MinionSpeedMore", m, 1.0), walk = Call("AllyMoveSpeed", m, 1.0);
        m.GetType().GetField("Commanded")!.SetValue(m, true);
        Revive(s, 1);
        double worth = stacks * (1 + effect / 100.0), seconds = 8 * (1 + longer / 100.0);
        Assert.Equal(stacks, s.PuppetStacks(1.1));
        Assert.Equal(damage * (1 + worth * 0.10), Call("MinionDamageMoreOn", m, -1, 1.1), 6);
        Assert.Equal(speed + worth * 0.03, Call("MinionSpeedMore", m, 1.1), 6);
        Assert.Equal(walk + worth * 0.02, Call("AllyMoveSpeed", m, 1.1), 6);
        Assert.Equal(stacks, s.PuppetStacks(1 + seconds - 0.1));
        Assert.Equal(0, s.PuppetStacks(1 + seconds + 0.1));
    }

    [Theory]
    [InlineData("PainOfferingPlayer", 1)]
    [InlineData("PainOfferingPlayer", 20)]
    [InlineData("BoneOfferingPlayer", 20)]
    [InlineData("SoulOfferingPlayer", 20)]
    public void An_offerings_spike_can_be_killed_and_its_buff_goes(string offering, int level)
    {
        if (!Ready) return;
        double Life(params (string, int)[] stats)
        {
            var s = World(offering, level, [], [Warriors], stats);
            Use(s, 1, 3, 10);
            var spike = Minions(s).Cast<object>().Single(m => m.GetType().GetField("Spike")!.GetValue(m) is not null);
            Assert.Single((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!);
            int life = (int)spike.GetType().GetProperty("MaximumLife")!.GetValue(spike)!;
            SkillsEastWorldPoe2.Call(s, "HurtMinion", spike, life, 3.0);
            Assert.Empty((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!);
            Assert.Equal(0, s.OfferedSpellDamage(3.1));
            return life;
        }
        Assert.InRange(Life(("offering_life_+%", 50)) / Life(), 1.49, 1.51);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void A_minion_revives_when_an_offering_expires(int stat, bool revived)
    {
        if (!Ready) return;
        var s = World("PainOfferingPlayer", 1, [], [Warriors], ("revive_random_persistent_minion_on_offering_expiration", stat));
        Use(s, 1, 3, 10);
        // The Reviving timer far away, so that only the offering brings the skeleton back.
        typeof(InstanceSessionPoe2).GetField("_reviveAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, 1000.0);
        int before = s.MinionsOf(Slot(1)).Count;
        Run(s, 3, 9);
        Assert.Equal(before + (revived ? 1 : 0), s.MinionsOf(Slot(1)).Count);
    }

    // The client impales the skeleton itself, once 0x1fb names it and the spike (BoneOffering's 0x14173b450); with life 0 it would only fall.
    [Theory]
    [InlineData("PainOfferingPlayer", false)]
    [InlineData("BoneOfferingPlayer", false)]
    [InlineData("SoulOfferingPlayer", false)]
    [InlineData("PainOfferingPlayer", true)]
    public void The_client_shows_the_skeleton_on_the_spike_until_that_goes(string offering, bool killed)
    {
        if (!Ready) return;
        var s = World(offering, 1, [], [Warriors]);
        var before = Minions(s).Cast<object>().Select(Id).ToHashSet();
        var sent = Use(s, 1, 1.05, 10).ConvertAll(x => x.Message);
        Assert.DoesNotContain(sent, Is(InstanceSkillsPoe2.DetachedActionId));      // the cast has not come to its contact
        sent = Run(s, 1.05, 3).ConvertAll(x => x.Message);
        var spike = Minions(s).Cast<object>().Single(m => m.GetType().GetField("Spike")!.GetValue(m) is not null);
        uint skeleton = before.Except(Minions(s).Cast<object>().Select(Id)).Single();
        var shown = Assert.Single(sent, Is(InstanceSkillsPoe2.DetachedActionId));
        Assert.Equal(InstanceSkillsPoe2.OfferingData(skeleton, Id(spike)), shown[^9..]);
        Assert.DoesNotContain(sent, m => m.AsSpan().SequenceEqual(InstanceCombatPoe2.LifeUpdate(skeleton, 0)));
        Assert.Empty((IList)SkillsEastWorldPoe2.Field(s, "_minionCorpses")!);

        if (killed) sent = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "HurtMinion", spike, 1_000_000, 3.0)!).ToList();
        else
        {
            Assert.DoesNotContain(Run(s, 3, 6).ConvertAll(x => x.Message), Is(InstanceSkillsPoe2.ActionDataId));
            sent = Run(s, 6, 12).ConvertAll(x => x.Message);
        }
        int ends = sent.FindIndex(m => Is(InstanceSkillsPoe2.ActionDataId)(m)), falls = sent.FindIndex(m => m.AsSpan().SequenceEqual(InstanceCombatPoe2.LifeUpdate(skeleton, 0)));
        Assert.InRange(ends, 0, falls - 1);
        Assert.Equal(shown[13..22], sent[ends][13..22]);                            // the same action, skill, sequence and clone
        Assert.Single((IList)SkillsEastWorldPoe2.Field(s, "_minionCorpses")!);
    }

    static uint Id(object minion) => (uint)(minion.GetType().GetField("Id")?.GetValue(minion) ?? minion.GetType().GetProperty("Id")!.GetValue(minion))!;
    static Predicate<byte[]> Is(ushort id) => m => m.Length > 1 && (m[0] << 8 | m[1]) == id;
}
