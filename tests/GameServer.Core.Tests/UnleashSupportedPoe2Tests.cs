using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Unleash with a support in the staff that grants it: the skill of a base has its sockets with the table of those skills.</summary>
[Collection(SharedState.Name)]
public class UnleashSupportedPoe2Tests : SharedState
{
    const uint Granted = Poe2StartingSkills.WeaponGrantedSkillId;

    static InstanceSessionPoe2 World(string support)
    {
        Poe2GrantedSkillItems.Current = new(PresetWorldPoe2.Items, PresetWorldPoe2.Gems);
        var gem = PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == support);
        var staff = UnleashPoe2Tests.World("IceNovaPlayer").SavedItems.Single(i => i.TypeHash == PresetWorldPoe2.Items[UnleashPoe2Tests.Roaring].Hash);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, [new(Gem("IceNovaPlayer").Hash, 1, 0)], [Still(204, 200, 100_000_000, level: 1)],
            random: new ItemWorldPoe2.Always(0.9999), items: [staff with { Craft = (staff.Craft ?? new()) with
            { InherentSupports = new Dictionary<int, SavedItem> { [0] = new(0, 0, 0, gem.Hash, 1, GemExperience: 1) } } }]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        // The staff is put on anew, as its skill comes with that.
        s.Arrange("wear", 0.01, UnleashPoe2Tests.Chiming);
        s.Arrange("wear", 0.02, "restore");
        s.Arrange("free", 0.03);
        (s.CombatRules, s.CombatRandom) = (true, new ItemWorldPoe2.Always(0.9999));
        return s;
    }

    // "Supported Skills which Empower a specific number of other Skills Empower 2 additional other Skills".
    [Fact]
    public void Olroths_Conviction_makes_the_next_three_spells_repeat()
    {
        if (!SkillsWestWorldPoe2.Ready || !PresetWorldPoe2.Clips.HasRepeatZones) return;
        var s = World("SupportOlrothsConvictionPlayer");
        Assert.True(UnleashPoe2Tests.Unleash(s, 1, 2));
        for (int k = 0; k < 3; k++)
        {
            Assert.Equal(2, s.ReadiedSpellRepeats(2 + k * 1.2));
            Assert.Null(s.CooldownEnds(Granted));
            Assert.Equal(3, UnleashPoe2Tests.Hits(s, 2 + k * 1.2, 3.2 + k * 1.2).Count);
        }
        Assert.Equal(0, s.ReadiedSpellRepeats(5.6));
        Assert.NotNull(s.CooldownEnds(Granted));
        Assert.Single(UnleashPoe2Tests.Hits(s, 5.6, 8));
    }
}
