using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What Archon of Undeath and Elemental Archon do for the player's minions (KeywordPopups rows 624 and 626).</summary>
public class MinionArchonPoe2Tests
{
    const string Warriors = "SummonSkeletalWarriorsPlayer", FrostMages = "SummonSkeletalFrostMagesPlayer";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static InstanceSessionPoe2 World(string effect, int level, string[] others, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, level, [], CharacterClass.Witch, [], others);
        (s.BonusSpirit, s.CombatRules, s.CombatRandom) = (2000, true, new ItemWorldPoe2.Always(0.9999));
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Arrange("mana", 0.01, "off");
        Run(s, 0.1, 1);
        return s;
    }

    static object? Call(InstanceSessionPoe2 s, string method, params object?[] with)
    {
        var m = typeof(InstanceSessionPoe2).GetMethod(method, Any) ?? throw new MissingMethodException(method);
        object? made = m.Invoke(s, [.. with, .. m.GetParameters().Skip(with.Length).Select(p => p.DefaultValue)]);
        return made is IEnumerable<byte[]> sent ? sent.ToList() : made;
    }

    static IList Minions(InstanceSessionPoe2 s) => (IList)SkillsEastWorldPoe2.Field(s, "_minions")!;
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field, Any)!.GetValue(of)!;
    static void Gain(InstanceSessionPoe2 s, double now)
    {
        Call(s, "GainArchon", InstanceSessionPoe2.UndeathArchon, now);
        Assert.Equal(InstanceSessionPoe2.UndeathArchon, s.Archon(now + 0.01));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Undead_minions_deal_a_quarter_more_and_obey_twice_as_often(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalBrutesPlayer", level, []);
        object m = Minions(s)[0]!;
        double Deals(double at) => (double)Call(s, "MinionDamageMoreOn", m, -1, at)!;
        double Waits() => (double)Call(s, "CommandCooldown", m, Get<Poe2Monster>(m, "Monster").Kit!.Command!)!;
        var (deals, waits) = (Deals(1), Waits());
        Gain(s, 1);
        Assert.Equal((1.25, 0.5), (Math.Round(Deals(1.1) / deals, 6), Math.Round(Waits() / waits, 6)));
        Run(s, 1.1, 11.2);                                                      // ten seconds
        Assert.Equal((deals, waits), (Deals(11.2), Waits()));
    }

    [Theory]
    [InlineData(false, 0, 2)]
    [InlineData(true, 0, 4)]
    [InlineData(true, 1, 6)]    // twice the limit with what is added to it
    public void Temporary_minions_have_twice_the_limit(bool archon, int added, int stand)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [], ("temporary_minion_limit_+", added));
        if (archon) Gain(s, 1);
        var type = Get<Poe2Monster>(Minions(s)[0]!, "Monster");
        for (int k = 0; k < 8; k++) Call(s, "SpawnMinion", type, (204 + 3 * k, 200), 20.0, 0x7777u, 2, 1.1);
        Assert.Equal(stand, s.MinionsOf(0x7777u).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_fallen_undead_are_revived_when_it_is_gained(bool archon)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, []);
        int whole = Minions(s).Count;
        Call(s, "Unsummon", 0, 1.0);
        Assert.Equal(whole - 1, Minions(s).Count);
        if (archon) Gain(s, 1.1);
        Run(s, 1.1, 1.5);
        Assert.Equal(archon ? whole : whole - 1, Minions(s).Count);
    }

    [Theory]
    [InlineData("chance_%_to_gain_archon_of_undeath_when_you_create_an_offering", 100, true)]
    [InlineData("chance_%_to_gain_archon_of_undeath_when_you_create_an_offering", 0, false)]
    public void An_offering_gives_it(string stat, int chance, bool gained)
    {
        if (!Ready) return;
        var s = World("BoneOfferingPlayer", 1, [Warriors], (stat, chance));
        Use(s, 1, 2.5, 5);
        Assert.Equal(gained ? InstanceSessionPoe2.UndeathArchon : null, s.Archon(2.5));
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(0, false)]
    public void A_used_command_gives_it_and_a_plain_order_does_not(int chance, bool gained)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalReaversPlayer", 20, [], ("chance_%_to_gain_archon_of_undeath_on_using_command_skill", chance));
        Use(s, 1, 2, 5);
        Assert.Null(s.Archon(2));
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.FurtherSkillId(0), Get<uint>(Minions(s)[0]!, "Id"), 203, 200), 4);
        s.Handle(Convert.FromHexString("01AC00"), 4.05);
        Run(s, 4.05, 6);
        Assert.Equal(gained ? InstanceSessionPoe2.UndeathArchon : null, s.Archon(6));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void Puppet_master_stands_still_during_it(int stat, int stacks)
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [], ("puppet_master_does_not_expire_while_you_have_archon_of_undeath", stat));
        Call(s, "GainPuppets", 100, 1.0);
        double lasts = ((List<double>)SkillsEastWorldPoe2.Field(s, "_puppets")!)[0] - 1;
        Assert.InRange(lasts, 1, 9.5);
        Gain(s, 1);
        Run(s, 1, 10.9);
        Assert.Equal(stacks, s.PuppetStacks(10.9));
        Run(s, 10.9, 11.3 + lasts);
        Assert.Equal(0, s.PuppetStacks(11.3 + lasts));
    }

    [Fact]
    public void A_pause_counts_once_for_a_held_puppet_master()
    {
        if (!Ready) return;
        var s = World(Warriors, 1, [], ("puppet_master_does_not_expire_while_you_have_archon_of_undeath", 1));
        Call(s, "GainPuppets", 100, 1.0);
        double lasts = ((List<double>)SkillsEastWorldPoe2.Field(s, "_puppets")!)[0] - 1;
        Gain(s, 1);
        Run(s, 1, 5);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 5);
        Run(s, 5, 25);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 25);
        Run(s, 25, 30.9 + lasts);                                               // the Archon until 31, then the stack's own time
        Assert.Equal(1, s.PuppetStacks(s.GameTime(30.9 + lasts)));
        Run(s, 30.9 + lasts, 31.3 + lasts);
        Assert.Equal(0, s.PuppetStacks(s.GameTime(31.3 + lasts)));
    }

    // Lord of the Squall: "Minions gain Elemental Archon for 5 seconds when they Revive".
    [Theory]
    [InlineData(FrostMages, 5000, 1250, 0)]
    [InlineData(FrostMages, 0, 1000, 300)]
    [InlineData(Warriors, 5000, 0, 1300)]    // it attacks
    public void Revived_minions_cast_with_elemental_archon(string effect, int ms, double cold, double rest)
    {
        if (!Ready) return;
        var s = World(effect, 20, [], ("grant_elemental_archon_to_minions_for_x_ms_when_they_revive", ms), ("minions_have_unholy_might", 1));
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        int whole = Minions(s).Count;
        Call(s, "Unsummon", 0, 1.0);
        Run(s, 1, 9.2);
        Assert.Equal(whole, Minions(s).Count);
        object back = Minions(s).Cast<object>().Single(m => Get<double>(m, "RevivedAt") > 1);
        double at = Get<double>(back, "RevivedAt");
        Assert.Equal(ms > 0, s.BuffsOn(Get<uint>(back, "Id")).Contains(InstanceSessionPoe2.ElementalArchon));
        DamagePoe2 Parts(double now) => (DamagePoe2)Call(s, "MinionParts", back, 1000.0, now)!;
        Assert.Equal((cold, rest), (Math.Round(Parts(at + 0.1).Cold, 6), Math.Round(Parts(at + 0.1).Total - Parts(at + 0.1).Cold, 6)));
        Assert.Equal(1300, Parts(at + 5.1).Total, 6);
    }

    // ---- Gigantic: "20% more Maximum Life, 20% more Damage and 20% increased size" ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_revived_minion_is_gigantic_for_four_seconds(int level)
    {
        if (!Ready) return;
        (double Life, double Damage) At(int stat, double after)
        {
            var s = World(Warriors, level, [], ("minions_are_gigantic_if_have_revived_recently", stat));
            Call(s, "Unsummon", 0, 1.0);
            Run(s, 1, 9.2);
            object back = Minions(s).Cast<object>().Single(m => Get<double>(m, "RevivedAt") > 1);
            double at = Get<double>(back, "RevivedAt");
            Run(s, 9.2, at + after);
            Assert.Equal((int)back.GetType().GetProperty("MaximumLife")!.GetValue(back)!, Get<int>(back, "Life"));
            return (Get<int>(back, "Life"), Get<double>(back, "SupportDamageMore"));
        }
        var (with, without, later) = (At(1, 3.9), At(0, 3.9), At(1, 4.1));
        Assert.Equal((Math.Round(without.Life * 1.2, MidpointRounding.AwayFromZero), without.Damage * 1.2), with);
        Assert.Equal(without, later);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1.2)]
    public void Gigantic_minions_are_sent_a_fifth_larger(int stat, double more)
    {
        if (!Ready) return;
        (int Life, bool Larger) Of(int v)
        {
            var s = World(Warriors, 1, [], ("minions_are_gigantic", v));
            object m = Minions(s)[0]!;
            var type = Get<Poe2Monster>(m, "Monster");
            var sent = (List<byte[]>)Call(s, "SpawnMinion", PresetWorldPoe2.Minion(type.VarietyId, type.Level)!, (210, 200), 20.0, 0x7777u, 9, 1.0)!;
            byte[] size = [.. InstanceCombatPoe2.StatsUpdate(1, [(Poe2MonsterRarity.ActorScaleKey, 20)]).Skip(InstanceCombatPoe2.StatsUpdate(1, []).Length)];
            return (Get<int>(m, "Life"), sent.Any(b => b.AsSpan().IndexOf(size) >= 0));
        }
        Assert.Equal((Math.Round(Of(0).Life * more, MidpointRounding.AwayFromZero), stat > 0), (Of(stat).Life, Of(stat).Larger));
    }
}
