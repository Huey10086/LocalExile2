using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// What the lab's gem run of 26 Dec 2026 left without a cause: the uses that held up every later animation of the player.
public partial class SkillSurveyPoe2Tests
{
    static bool StartsAnAction(IEnumerable<byte[]> sent) => sent.Any(m => m.Length > 1 && m[0] == 0x01 && m[1] == 0xC8);

    // An action no clip plays has no end in the client, and all later ones wait behind it.
    [Fact]
    public void No_persistent_gem_without_a_clip_starts_an_action()
    {
        if (!HitSupports || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var acts = new List<string>();
        int tried = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && g.Effect.Is("Persistent") && !g.Name.Contains("DNT") && !g.Name.Contains(':') && g.Levels.Count > 0).DistinctBy(g => g.Name))
        {
            var s = Equipped(gem.Name, null, []);
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.BonusPlayerStats["base_spirit"] = 2000;
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            if ((bool)WornStats.Call(s, "CannotPlay", GemNamed(gem.Name).Effect)! is false) continue;
            tried++;
            // On herself, as the client names it for a switch, on a monster and at the ground.
            if (StartsAnAction(s.Handle(PresetWorldPoe2.UseOn(skill, s.PlayerId, 200, 200), 1))
                | StartsAnAction(s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 205, 200), 2))
                | StartsAnAction(s.Handle(PresetWorldPoe2.UseAt(skill, 10, 0), 3))) acts.Add(gem.Name);
        }
        Assert.True(tried > 60, $"{tried} gems tried");
        Assert.True(acts.Count == 0, string.Join(", ", acts));
    }

    // The Command of a skeleton gem is a skill of its own with a clip of its own.
    [Theory]
    [InlineData("Skeletal Storm Mage")]
    [InlineData("Skeletal Sniper")]
    [InlineData("Skeletal Brute")]
    public void A_Command_still_has_its_action(string gem)
    {
        if (!HitSupports || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var s = Equipped(gem, null, []);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusPlayerStats["base_spirit"] = 2000;
        for (double t = 0.5; t < 3; t += Frame) s.Tick(t);
        Assert.True(StartsAnAction(s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.FurtherSkillId(0), s.MonsterId(0), 205, 200), 3)));
    }
}

public class GemsUnknownPoe2Tests
{
    // The client names the player herself as the target of an attack that goes round her.
    [Theory]
    [InlineData("BladeConduitPlayer", 9)]
    [InlineData("BladeConduitPlayer", 20)]
    [InlineData("SandblastPlayer", 13)]
    [InlineData("SandblastPlayer", 20)]
    public void An_attack_used_on_herself_strikes_round_her_as_one_at_the_ground_does(string gem, int level)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        (double Life, bool Acts, bool Again) Of(bool herself)
        {
            var s = SkillsWestWorldPoe2.Fight(gem, level, [SkillsWestWorldPoe2.Still(213, 200, 100_000_000)], CharacterClass.Duelist);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            s.FillGlory(0.9);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            byte[] use = herself ? PresetWorldPoe2.UseOn(skill, s.PlayerId, 200, 200) : PresetWorldPoe2.UseAt(skill, 0, 0);
            bool acts = s.Handle(use, 1).Any(m => m[0] == 0x01 && m[1] == 0xC8);
            s.Handle(Convert.FromHexString("01AC00"), 1.05);
            for (double t = 1.05; t < 4; t += 1 / 30.0) s.Tick(t);
            return (100_000_000 - s.MonsterLife(0), acts, s.Handle(use, 4).Any(m => m[0] == 0x01 && m[1] == 0xC8));
        }
        var (ground, self) = (Of(false), Of(true));
        Assert.True(ground.Life > 0 && ground.Acts, $"{ground}");
        Assert.Equal(ground, self);
        Assert.False(self.Again);           // its cooldown, or the Glory it spent
    }

    // Five starts for one held key, four of them queued in the client: that was before the skill was built (lab, 26 Dec 2026).
    [Fact]
    public void A_held_Duplicity_is_one_action()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var s = SkillsWestWorldPoe2.Fight("DuplicityPlayer", 9, [SkillsWestWorldPoe2.Still(206, 194, 100_000_000)], CharacterClass.Shadow);
        int starts = s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, -10), 1).Count(m => m[0] == 0x01 && m[1] == 0xC8);
        for (double t = 1.02; t < 5; t += 1 / 30.0) starts += s.Tick(t).Count(m => m[0] == 0x01 && m[1] == 0xC8 && m[2] == (byte)(s.PlayerId >> 24) && m[3] == (byte)(s.PlayerId >> 16) && m[4] == (byte)(s.PlayerId >> 8) && m[5] == (byte)s.PlayerId);
        Assert.Equal(1, starts);
    }

    // As the lab used it: at the ground, let go early, late and in time. Who stands in the mace's reach is struck; the lab's three
    // enemies stood 8 cells and more away, and without the fourth none was.
    [Theory]
    [InlineData(0.77)]
    [InlineData(1.21)]
    [InlineData(2.5)]
    public void Perfect_Strike_at_the_ground_strikes_who_stands_in_reach(double held)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var s = WarriorWorldPoe2.Fight("PerfectStrikePlayer", 5, 0, [SkillsWestWorldPoe2.Still(206, 194, 100_000_000), SkillsWestWorldPoe2.Still(209, 197, 100_000_000), SkillsWestWorldPoe2.Still(210, 192, 100_000_000), SkillsWestWorldPoe2.Still(203, 197, 100_000_000)]);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, -10), 1);
        for (double t = 1.02; t < 1 + held; t += 1 / 30.0) s.Tick(t);
        s.Handle(Convert.FromHexString("01AC00"), 1 + held);
        for (double t = 1 + held; t < 6 + held; t += 1 / 30.0) s.Tick(t);
        Assert.True(s.MonsterLife(3) < 100_000_000);
    }

    // An Invocation's use triggers its spells; the use itself has no clip.
    [Theory]
    [InlineData("MetaElementalInvocationPlayer")]
    [InlineData("MetaBarrierInvocationPlayer")]
    public void An_Invocation_invokes_without_an_action_of_its_own(string gem)
    {
        if (!PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100 || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var s = TriggerGemsPoe2Tests.Fight(gem);
        s.PlayerClips = PresetWorldPoe2.Clips;
        uint meta = InstanceGemsPoe2.GemSkillId(1);
        ((System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_energy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[meta]
            = (PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == gem).Hash, 15000.0);
        double before = s.EnergyOf(meta);
        Assert.True(before > 0);
        var sent = s.Handle(PresetWorldPoe2.UseOn(meta, s.MonsterId(0), 205, 200), 1.1);
        Assert.True(s.EnergyOf(meta) < before);
        Assert.Contains(sent, m => m[0] == 0x01 && m[1] == 0xf9);
        Assert.DoesNotContain(sent, m => m[0] == 0x01 && m[1] == 0xC8);
    }
}
