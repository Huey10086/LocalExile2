using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>From how far the Warrior's blows are struck and how he walks while he strikes them. The player stands at (200, 200).</summary>
public class WarriorPacePoe2Tests
{
    // melee_conditional_step_distance and attack_maximum_action_distance_+: he walks to the enemy until the hands' distance, the gem's own
    // and the step reach it (Poe2ClientReach). Earthshatter's and Volcanic Fissure's classes have 80 cells instead (0x1415e3940, 0x141fe8000), the step
    // among them: the range test takes the longest distance less the step and adds the step again.
    [Theory]
    [InlineData("ArmourBreakerPlayer", 17, 0)]
    [InlineData("BoneshatterPlayer", 17, 0)]
    [InlineData("EarthquakePlayer", 14, 0)]
    [InlineData("EarthshatterPlayer", 14, 50, 80)]
    [InlineData("VolcanicFissurePlayer", 14, 50, 80)]
    [InlineData("RollingSlamPlayer", 15, 20)]
    public void The_blow_is_struck_from_as_far_as_its_step_and_its_reach(string effect, int step, int added, int? own = null)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            var s = Fight(effect, level, 0, [Still(320, 200)]);
            // Rolling Slam's class takes the gem's own 20 without the hands' (0x141e95a10).
            int hand = effect == "RollingSlamPlayer" ? 0 : AttackPoe2.Of(s.PlayerSkills.First(k => k.Id == Slot()))!.Range;
            var body = (Poe2ClientReach.Body)WornStats.Call(s, "MonsterBody", 0)!;
            int shortened = Poe2ClientReach.MeleeStepDistance(step, AttacksPoe2.SpeedPercent(Gem(effect).At(level)!.Combat));
            double reach = Poe2ClientReach.Reach(own - shortened ?? Poe2ClientReach.PlayerMeleeMaximumDistance(hand, added), Poe2ClientReach.Player, body, shortened);
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 320, 200), 1);
            var way = SkillsEastWorldPoe2.Field(s, "_approach");
            Assert.NotNull(way);
            var stop = ((int X, int Y))way.GetType().GetProperty("Stop")!.GetValue(way)!;
            Assert.Equal(200, stop.Y);
            Assert.InRange(320 - stop.X, reach - 2, reach);
        }
    }

    // movement_speed_+%_final_while_performing_action, 160 % a second towards it, and free from the middle of the action on
    // (Poe2ActionPace), in an attack of half the speed.
    [Theory]
    [InlineData("ForgeHammerPlayer", -70)]
    [InlineData("HammerOfTheGodsPlayer", -70)]
    [InlineData("MoltenForgeFallPlayer", -50)]
    public void He_walks_on_at_the_pace_of_the_blow(string effect, int less)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            var s = Fight(effect, level, 0, [Still(212, 200)]);
            s.FillGlory(1);
            s.BonusPlayerStats["attack_speed_+%"] = -50;
            WornStats.Call(s, "ForgetCombatStats");
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
            var (_, start, seconds) = s.LastPlayerAction!.Value;
            var pace = s.Walk.Pace!;
            double middle = start + seconds / 2, low = 1 + less / 100.0;
            Assert.True(seconds > 1.2, $"{seconds}");
            Assert.Equal(1 - 1.6 * 0.1, pace.At(start + 0.1), 2);
            Assert.Equal(low, pace.At(middle - 0.01), 2);
            // Molten Forge's contact is at 543 of its clip's 1000 ms, just after the middle: a contact sets the share he is going to (0x141d7be90).
            Assert.Equal(effect == "MoltenForgeFallPlayer" ? 1 : low + 1.6 * 0.1, pace.At(middle + 0.1), 2);
        }
    }
}
