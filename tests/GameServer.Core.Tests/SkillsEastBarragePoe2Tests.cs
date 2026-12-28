using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Barrage at its first and last level (InstanceSessionPoe2.Barrage.cs; its waiting time and weapons: BarragePoe2Tests).</summary>
public class SkillsEastBarragePoe2Tests
{
    const string Barrage = "BarragePlayer", Arrow = "ElectrocutingArrowPlayer";      // the first gem says which weapon is held: a bow
    const uint Bow = Poe2StartingSkills.WeaponAttackId;

    static readonly uint Readying = InstanceGemsPoe2.GemSkillId(1);

    static bool Repeats => Has(PresetWorldPoe2.Clips.HasRepeatZones, "player-clips.json has no repeat zones: run scripts/re/poe2/player_clips.py");

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 3)]
    [InlineData(20, 3)]
    public void The_next_shot_repeats_for_half_and_once_more_for_each_frenzy_charge(int level, int charges)
    {
        if (!Repeats) return;
        var s = InFight([Arrow, Barrage], level, MiddleDice, Still(225, 200));
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.5);
        Assert.Equal(charges, s.Charges(ChargeTypePoe2.Frenzy, 0.6));
        Use(s, 1, 1.9, skill: Readying);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1.9));
        var hits = Use(s, 2, 5, target: 0, monsters: 1, skill: Bow);
        Assert.Equal(1 + 2 + charges, hits.Count);
        Assert.All(hits.Skip(1), h => Assert.InRange(h.Life / (double)hits[0].Life, 0.49, 0.51));
    }

    [Fact]
    public void Its_cooldown_takes_a_smaller_share_of_the_attacks_time_at_its_last_level()
    {
        if (!Repeats) return;
        // What the readied attack adds to the 2 seconds: 600 % of its time at level 1, 410 % at level 20.
        double Added(int level)
        {
            var s = InFight([Arrow, Barrage], level, 1, Still(225, 200));
            Use(s, 1, 1.9, skill: Readying);
            Use(s, 2, 2.1, target: 0, skill: Bow);
            return s.CooldownEnds(Readying)!.Value - 2 - 2;
        }
        double first = Added(1);
        Assert.True(first > 1, $"{first}");
        Assert.Equal(410 / 600.0, Added(20) / first, 2);
    }
}
