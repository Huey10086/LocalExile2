using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A support put to a minion gem that is out already ("gems": one support after the other with the same
/// skill): the minions that stand have it as those of a gem that had it from the start.</summary>
public class MinionSupportScenesPoe2Tests
{
    const string Snipers = "SummonSkeletalSnipersPlayer";
    const double Frame = 1 / 30.0;
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static string Support(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SupportKind).Effect.Id;

    static InstanceSessionPoe2 World()
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [], [Still(230, 200, 10_000_000, level: 1)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.AilmentRandom = new ItemWorldPoe2.Always(0.5);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static double Run(InstanceSessionPoe2 s, double from, double to) { double t = from; for (; t < to; t += Frame) s.Tick(t); return t; }

    static double Put(InstanceSessionPoe2 s, double at, string skill, int level, params string[] supports)
    {
        var put = s.Arrange("gems", at, [skill, level.ToString(), .. supports.Select(Support)]).Result;
        Assert.True(put.Ok, put.Text);
        return Run(s, at, at + 3);
    }

    // The poison a second that the cloud of one Command holds on the target.
    static double Poison(InstanceSessionPoe2 s, double at)
    {
        uint command = s.PlayerObject.Skills!.Single(k => k.Id == InstanceGemsPoe2.FurtherSkillId(0)).Id;
        s.Handle(PresetWorldPoe2.UseOn(command, s.MonsterId(0), 230, 200), at);
        s.Handle(Release, at + 0.05);
        double most = 0;
        for (double t = at + 0.06; t < at + 5; t += Frame)
        {
            s.Tick(t);
            most = Math.Max(most, ((IList)typeof(InstanceSessionPoe2).GetField("_spellDots", Any)!.GetValue(s)!).Cast<object>()
                .Sum(d => (double)(d.GetType().GetProperty("PerSecond", Any)?.GetValue(d) ?? d.GetType().GetField("PerSecond", Any)!.GetValue(d)!)));
        }
        return most;
    }

    [Theory]
    [InlineData("Feeding Frenzy I", 1.30)]
    [InlineData("Feeding Frenzy II", 1.35)]
    [InlineData("Meat Shield I", 0.65)]
    [InlineData("Meat Shield II", 0.60)]
    [InlineData("Muster", 1.07)]
    [InlineData("Bidding I", 1.20)]
    [InlineData("Bidding II", 1.30)]
    [InlineData("Hulking Minions", 1.20)]
    [InlineData("Brutus' Brain", 0)]
    public void A_support_put_to_snipers_that_are_out_changes_the_poison_of_their_gas(string support, double times)
    {
        if (!Ready) return;
        var s = World();
        double t = Put(s, 0.1, Snipers, 1);
        double plain = Poison(s, t);
        Assert.True(plain > 0);
        t = Put(s, t + 15, Snipers, 1, support);                    // the first cloud and its poison are gone
        Assert.InRange(Poison(s, t) / plain, times - 0.02, times + 0.02);
        t = Put(s, t + 15, Snipers, 1);
        Assert.InRange(Poison(s, t) / plain, 0.98, 1.02);           // and it goes with the support
    }

    // The lab's scene of 28 December: a skeleton and an offering on it. Without the Spirit for the skeleton there is none to impale and
    // the use is not answered, which was all that went wrong there.
    [Theory]
    [InlineData("BoneOfferingPlayer", 11)]
    [InlineData("PainOfferingPlayer", 5)]
    [InlineData("SoulOfferingPlayer", 13)]
    public void An_offering_is_answered_with_and_without_each_support_as_long_as_a_skeleton_stands(string offering, int level)
    {
        if (!Ready) return;
        foreach (string? support in new[] { null, "Sacrificial Offering", "Guatelitzi's Ablation", "Danse Macabre", "Kulemak's Dominion" })
            foreach (bool spirit in new[] { true, false })
            {
                var s = World();
                if (!spirit) s.BonusSpirit = 0;
                string[] args = [offering, level.ToString(), .. support is null ? Array.Empty<string>() : [Support(support)], "+", Snipers, "1"];
                var put = s.Arrange("gems", 0.1, args).Result;
                Assert.True(put.Ok, put.Text);
                double t = Run(s, 0.1, 4);
                Assert.Equal(spirit, s.MinionIds.Count > 0);
                uint skill = InstanceGemsPoe2.GemSkillId((byte)s.SavedGems.Where(g => g.Socket is null).Min(g => g.Slot));
                var sent = s.Handle(PresetWorldPoe2.UseOn(skill, 0, 230, 200), t);
                Assert.Equal(spirit, sent.Count > 0);
                Run(s, t + 0.05, t + 2);
                Assert.Equal(spirit, s.MinionIds.Any(m => Of<object?>(Minion(s, m), "Spike") is not null));
            }
    }

    static object Minion(InstanceSessionPoe2 s, uint id) => WornStats.Call(s, "FindMinion", id)!;
    static T Of<T>(object o, string name) => (T)(o.GetType().GetField(name, Any)?.GetValue(o) ?? o.GetType().GetProperty(name, Any)!.GetValue(o))!;

    // What a minion took from its gem and its supports.
    static string Taken(InstanceSessionPoe2 s, uint id)
    {
        var m = Minion(s, id);
        var stats = Of<SkillModifiers>(m, "Supports").Stats.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key} {x.Value}");
        return FormattableString.Invariant($"{Of<Poe2Monster>(m, "Monster").Level} {Of<int>(m, "MaximumLife")} {s.MinionFactors(id)} {string.Join(", ", stats)}");
    }

    public static TheoryData<string> Skills() => [.. PresetWorldPoe2.Ready ? PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind
        && Poe2SkillKinds.Of(g.Effect.Id) is { Kind: Poe2SkillKinds.Kind.PersistentMinion, Variety: not null }).Select(g => g.Effect.Id).Distinct() : [Snipers]];

    // Every support of minions the gem takes, and another level of the gem: put to it while its minions are out, and there from the start.
    [Theory]
    [MemberData(nameof(Skills))]
    public void Minions_that_are_out_take_every_support_as_those_summoned_with_it(string skill)
    {
        if (!Ready) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == skill);
        var supports = PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SupportKind && g.SupportData is not null
            && (g.Effect.Sets ?? []).Any(set => set.Stats.Keys.Concat(set.Flags).Any(k => k.Contains("minion", StringComparison.Ordinal) || k.Contains("last_gasp", StringComparison.Ordinal)))
            && SupportsPoe2.Compatible(gem, [(g, 1)]).Any()).ToList();
        uint[] Out(InstanceSessionPoe2 s) => [.. s.MinionsOf(InstanceGemsPoe2.GemSkillId(0))];
        var live = World();
        if (!live.Arrange("gems", 0.1, gem.Id, "1").Result.Ok) return;
        double t = Run(live, 0.1, 4);
        if (Out(live).Length == 0) return;                          // it needs more than its gem (a weapon to manifest)
        foreach (var support in supports)
        {
            if (!live.Arrange("gems", t, gem.Id, "1", support.Effect.Id).Result.Ok) continue;
            t = Run(live, t, t + 4);
            var made = World();
            Assert.True(made.Arrange("gems", 0.1, gem.Id, "1", support.Effect.Id).Result.Ok);
            Run(made, 0.1, 4);
            Assert.Equal((support.Name, string.Join("; ", Out(made).Select(id => Taken(made, id)))), (support.Name, string.Join("; ", Out(live).Select(id => Taken(live, id)))));
        }
        var before = Out(live);
        Assert.True(live.Arrange("gems", t, gem.Id, "1").Result.Ok);
        t = Run(live, t, t + 4);
        before = Out(live);
        Assert.True(live.Arrange("gems", t, gem.Id, "1").Result.Ok);
        Run(live, t, t + 4);
        Assert.Equal(before, Out(live));                             // nothing changed: the same ones stand
    }

    // "die 4 seconds after their Life is reduced to 0", put to a sniper that is out.
    [Fact]
    public void Last_Gasp_put_to_a_sniper_that_is_out_keeps_it_four_seconds()
    {
        if (!Ready) return;
        double Dies(params string[] supports)
        {
            var s = World();
            double t = Put(s, 0.1, Snipers, 1), hit = t = Put(s, t, Snipers, 1, supports);
            uint id = Assert.Single(s.MinionIds);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "HurtMinion", Minion(s, id), 1_000_000, t)!).ToList();
            while (s.MinionIds.Contains(id) && t < hit + 8) s.Tick(t += Frame);
            return t - hit;
        }
        Assert.InRange(Dies(), 0, 0.1);
        Assert.InRange(Dies("Last Gasp"), 3.95, 4.1);
    }

    // It reserves 130 % of the skill's Spirit, so a sniper of 90 needs 117; where there is that much it stands a fifth larger.
    [Theory]
    [InlineData(116, false)]
    [InlineData(117, true)]
    public void Hulking_Minions_needs_its_spirit_and_makes_a_larger_sniper(int spirit, bool stands)
    {
        if (!Ready) return;
        var s = World();
        double t = Put(s, 0.1, Snipers, 1);
        s.BonusSpirit += spirit - s.SpiritMaximum;
        Assert.Equal((90, spirit), (s.SpiritReserved, s.SpiritMaximum));
        uint before = Assert.Single(s.MinionIds);
        var sent = s.Arrange("gems", t, Snipers, "1", Support("Hulking Minions")).Sent.ToList();
        for (double end = t + 3; t < end; t += Frame) sent.AddRange(s.Tick(t));
        Assert.Equal(stands ? 1 : 0, s.MinionIds.Count);
        if (!stands) return;
        Assert.NotEqual(before, s.MinionIds[0]);
        Assert.Contains(sent, m => m is [0x02, 0xf7, ..] && Convert.ToHexString(m).Contains(Larger, StringComparison.Ordinal));
    }

    // actor_scale_+% 20 as a new object's stats have it.
    static string Larger
    {
        get
        {
            var plain = new MonsterObjectPoe2(1, 1, 10, MonsterObjectPoe2.BaseComponents);
            string a = Convert.ToHexString(plain.Blob()), b = Convert.ToHexString((plain with { ExtraStats = [(Poe2MonsterRarity.ActorScaleKey, 20)] }).Blob());
            int from = Enumerable.Range(0, a.Length).First(k => a[k] != b[k]), added = b.Length - a.Length;
            return b.Substring(from / 2 * 2 + 2, Math.Max(4, added - 2));
        }
    }
}
