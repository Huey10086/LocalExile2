using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>From how far a melee attack starts at a place on the ground and at an enemy (the client's 0x1421fec50, PORTING-POE2.md "An attack"):
/// Poe2ClientReach.GroundInRange and the walk before it, with the real game data.</summary>
public class GroundWalkPoe2Tests(ITestOutputHelper output)
{
    static object Weapon(InstanceSessionPoe2 s) => AttackPoe2.Of(((PlayerObjectPoe2)Field(s, "_player")!).Skills!.First(k => k.Id == Skill))!;
    static int Reach(InstanceSessionPoe2 s, int dash) => (int)Call(s, "DashingMaximum", Skill, Weapon(s), Call(s, "GemCombat", Skill), dash)!;
    static int StepOf(InstanceSessionPoe2 s) => (int)Call(s, "PlayerMeleeStep", Skill, Call(s, "GemCombat", Skill))!;

    static InstanceSessionPoe2 Made(string id, params Poe2Monster[] monsters)
    {
        var s = InFight(id, 1, 1, monsters);
        s.ClipMoves = false;    // the walk alone
        return s;
    }

    static int After(InstanceSessionPoe2 s, int x, bool reAims = false)
    {
        s.Handle(PresetWorldPoe2.UseAt(Skill, x, 0), 1);
        s.Handle(Release, 1.02);
        for (int i = 3; i < 400; i++)
        {
            double t = 1 + i / 100.0;
            // The cursor stands still on the screen, so the place it names goes ahead with him.
            if (reAims && i % 8 == 0) s.Handle(Convert.FromHexString("01A800" + x.ToString("X8") + 0.ToString("X8") + Skill.ToString("X8")), t);
            s.Tick(t);
        }
        return s.PlayerCellAt(5).X;
    }

    [Theory]
    [InlineData(10, 0, true)]     // within max - 1
    [InlineData(11, 0, false)]
    [InlineData(20, 10, true)]    // the step's distance further out
    [InlineData(21, 10, false)]
    public void The_step_counts_at_the_ground(int away, int step, bool starts) =>
        Assert.Equal(starts, Poe2ClientReach.GroundInRange((100, 100), (100 + away, 100), 11, step: step));

    [Fact]
    public void The_step_needs_an_open_way_and_the_line_only_the_rest()
    {
        static (int, int)? Closed((int X, int Y) from, (int X, int Y) to) => (110, 100);
        Assert.False(Poe2ClientReach.GroundInRange((100, 100), (120, 100), 11, step: 10, wayBlockedAt: Closed));
        Assert.True(Poe2ClientReach.GroundInRange((100, 100), (110, 100), 11, step: 10, wayBlockedAt: Closed));
        Assert.True(Poe2ClientReach.GroundInRange((100, 100), (120, 100), 11, Closed, step: 10, wayBlockedAt: (_, _) => null));
    }

    // Recorded in the real client: aimed at the ground 44 to 61 cells away none of them walks up to it.
    [Theory]
    [InlineData("KillingPalmPlayer", 47)]
    [InlineData("ShatteringPalmPlayer", 47)]
    [InlineData("StaggeringPalmPlayer", 47)]
    [InlineData("HandOfChayulaPlayer", 47)]
    [InlineData("SiphoningStrikePlayer", 50)]
    [InlineData("RakePlayer", 45)]
    [InlineData("ChannelledSandScourPlayer", 44)]
    [InlineData("WorldcutterPlayer", 61)]
    public void He_starts_where_he_stands(string id, int away)
    {
        if (!Ready) return;
        Assert.Equal(200, After(Made(id), away));
    }

    [Theory]
    [InlineData("PrimalStrikesPlayer")]
    [InlineData("FangsOfFrostPlayer")]
    [InlineData("IceStrikePlayer")]
    [InlineData("RakePlayer")]
    [InlineData("RapidAssaultPlayer")]
    [InlineData("BoneshatterPlayer")]
    [InlineData("ArmourBreakerPlayer")]
    [InlineData("EarthquakePlayer")]
    [InlineData("FallingThunderPlayer")]
    [InlineData("EarthshatterPlayer")]
    [InlineData("WhirlingSlashPlayer")]
    public void He_walks_until_the_clients_range_test_holds(string id)
    {
        if (!Ready) return;
        var s = Made(id);
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id);
        int step = StepOf(s), reach = Reach(s, gem.Is("Strike") ? InstanceSessionPoe2.DashRange(gem) : 0), end = After(s, 100);
        output.WriteLine($"{id}: maximum {reach}, step {step}, stops {300 - end} from the place");
        Assert.True(step > 0);
        Assert.InRange(300 - end, reach - 1 + step - 1, reach - 1 + step);
        Assert.Equal(end, After(Made(id), 100, reAims: true));
    }

    // Recorded there on 2026-12-27: with a spear (15), aimed 55 cells away, it walked until it was 13.9 from the place.
    [Fact]
    public void Elemental_Sundering_walks_to_the_hands_distance()
    {
        if (!Ready) return;
        var s = Made("ElementalSunderingPlayer");
        int reach = Reach(s, 0), step = StepOf(s), end = After(s, 55);
        output.WriteLine($"maximum {reach}, step {step}, stops {255 - end} from the place");
        Assert.InRange(255 - end, reach - 2 + step, reach - 1 + step);
        Assert.Equal(200, After(Made("ElementalSunderingPlayer"), 10));
    }

    // Recorded in the real client: aimed 61 cells away it was 59 cells on after two seconds.
    [Theory]
    [InlineData("RollingSlamPlayer")]
    public void He_walks_into_range_and_then_his_clip_carries_him_on(string id)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player")) return;
        int walk = After(Made(id), 61) - 200;
        var s = Made(id);
        s.ClipMoves = true;
        int end = After(s, 61) - 200;
        output.WriteLine($"{id}: walks {walk}, ends {end}");
        Assert.True(walk is >= 20 and <= 52 && end is >= 55 and <= 72 && end - walk > 12, $"walks {walk}, ends {end}");
    }

    // The same at an enemy, its targeting size apart; the dash starts from its range and has nothing of the weapon's.
    [Theory]
    [InlineData("KillingPalmPlayer", 65)]
    [InlineData("PrimalStrikesPlayer", 0)]
    [InlineData("EarthquakePlayer", 0)]
    public void At_an_enemy_he_starts_by_the_same_test(string id, int dash)
    {
        if (!Ready) return;
        var probe = Made(id, Still(320, 200));
        int reach = Reach(probe, dash), size = ((Poe2ClientReach.Body)Call(probe, "MonsterBody", 0)!).TargetingSize, from = reach - 1 + StepOf(probe) + size;
        if (dash > 0) Assert.Equal(dash, reach);
        Assert.True(Starts(200 + from), $"starts not at {from}");
        Assert.False(Starts(200 + from + 2), $"starts at {from + 2}");

        bool Starts(int x)
        {
            var s = Made(id, Still(x, 200));
            var c = s.MonsterCell(0, 1);
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), c.X, c.Y), 1);
            return Field(s, "_approach") is null;
        }
    }
}
