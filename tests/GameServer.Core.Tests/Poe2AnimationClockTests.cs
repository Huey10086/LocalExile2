using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The animation clock with clips extracted from Steam build 26744644 (data/poe2/animation-clips.json, written by
/// scripts/re/poe2/animation_clips.py; the numbers below are that file's) and the client's rules (Poe2AnimationClock).</summary>
public class Poe2AnimationClockTests
{
    // Excerpt of data/poe2/animation-clips.json (build 26744644).
    const string Json = """
    {"build":"26744644","animations":{"Melee":[1,false],"Snipe":[63,false],"SpellAreaOfEffect":[37,false],"TakeHit":[5,false]},
     "rigs":{
      "Metadata/Monsters/Hags/Hag1.ao":{"amd":"x","clips":{
        "attack_01":{"length":1500,"events":{"contact":[697]},"patterns":[{"shape":"Cone","direction":"Left","rotation":-0.471,"angle":3.124,"length":0,"width":0,"xScale":1,"offset":[0,0],"localOffset":[0,0],"keys":[[0.425,0],[0.497,1]]}]},
        "spellcast_01":{"length":2666,"events":{"contact":[0]}}}},
      "Metadata/Monsters/Urchins/UrchinSlingOveralls.ao":{"amd":"x","clips":{
        "projectile_01":{"length":1733,"events":{"contact":[896]}}}},
      "Metadata/Monsters/Werewolves/WerewolfProwler.ao":{"amd":"x","clips":{
        "attack_01":{"length":1500,"events":{"contact":[697]},"trail":[631,729]},
        "attack_02":{"length":1500,"events":{"contact":[758]},"trail":[728,818]}}},
      "Metadata/Monsters/FungusZombie/FungusZombieMassPhysics.ao":{"amd":"x","clips":{
        "attack_01":{"length":1366,"trail":[716,824],"patterns":[{"shape":"Cone","direction":"Left","rotation":-0.471,"angle":2.478,"length":0,"width":0,"xScale":1,"offset":[0,0],"localOffset":[0,0],"keys":[[0.514,0],[0.615,1]]}]},
        "attack_02":{"length":1366,"trail":[711,806],"patterns":[{"shape":"Cone","direction":"Right","rotation":0.471,"angle":2.217,"length":0,"width":0,"xScale":1,"offset":[0,0],"localOffset":[0,0],"keys":[[0.536,0],[0.62,1]]}]}}},
      "Metadata/Monsters/Zombies/CourtGuards/CourtGuardZombie01.ao":{"amd":"x","clips":{
        "attack_01":{"length":2500,"trail":[521,611],"patterns":[{"shape":"Circle","direction":"Left","rotation":-0.17453299462795258,"angle":2.862339973449707,"length":98.266,"width":0,"xScale":0.771,"offset":[0,0],"localOffset":[13,0],"keys":[[0.2185789942741394,0],[0.2349729984998703,0.5471699833869934],[0.2677600085735321,1]]}]},
        "attack_02":{"length":2500,"trail":[583,700],"patterns":[{"shape":"Circle","direction":"Right","rotation":-0.26179900765419006,"angle":3.036870002746582,"length":92,"width":0,"xScale":0.87,"offset":[0,0],"localOffset":[-14,0],"keys":[[0.22950799763202667,0],[0.2677600085735321,1]]}]}}},
      "Metadata/Monsters/PitifulFabrications/PlayerSummoned/BoneConstructPlayerSummoned.ao":{"amd":"x","clips":{
        "attack_01":{"length":1166,"patterns":[{"shape":"Rectangle","direction":"Forward","rotation":0,"angle":0,"length":138,"width":46.243,"xScale":1,"offset":[0,-15],"localOffset":[0,0],"keys":[[0.5698,0],[0.5946,1]]}]}}}},
     "varieties":{
      "Metadata/Monsters/Hags/UrchinHag1":{"aos":["Metadata/Monsters/Hags/Hag1.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"}]},"SpellAreaOfEffect":{"pool":[{"clip":"spellcast_01"}]}}},
      "Metadata/Monsters/Urchins/SlingUrchin1":{"aos":["Metadata/Monsters/Urchins/UrchinSlingOveralls.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "skills":{"1732":"Snipe"},"acts":{"Snipe":{"pool":[{"clip":"projectile_01"}]}}},
      "Metadata/Monsters/Werewolves/WerewolfProwler1":{"aos":["Metadata/Monsters/Werewolves/WerewolfProwler.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"},{"clip":"attack_02"}]}}},
      "Metadata/Monsters/FungusZombie/FungusZombieLarge":{"aos":["Metadata/Monsters/FungusZombie/FungusZombieMassPhysics.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"},{"clip":"attack_02"}]}}},
      "Metadata/Monsters/Zombies/CourtGuardZombieAxe":{"aos":["Metadata/Monsters/Zombies/CourtGuards/CourtGuardZombie01.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"},{"clip":"attack_02"}]}}},
      "Metadata/Monsters/SkeletalConstruct/BoneConstructPlayerSummoned":{"aos":["Metadata/Monsters/PitifulFabrications/PlayerSummoned/BoneConstructPlayerSummoned.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"}]}}}}}
    """;

    static readonly Poe2AnimationClips Clips = Poe2AnimationClips.Parse(Json);

    static Poe2AnimationClips.SwingTiming Timed(string variety, string key, bool melee = true, (double, double)? target = null)
    {
        var t = target ?? (0, 6);
        var (timing, gap) = Clips.Swing(variety, key, 0xffff, null, t, t, 1, melee);
        Assert.True(timing is not null, gap);
        return timing!;
    }

    // The generator 0x1421b71f0 / 0x1404eeb30 is PoE1's 0x141e9fa80 family instruction for instruction: the same vectors
    // as tests/GameServer.Gateway.Tests/AnimationVariantSelectorTests.cs.
    [Theory]
    [InlineData(0u, 3762700985u, 711479187u, 552704151u)]
    [InlineData(65535u, 2495494237u, 3990337031u, 162047813u)]
    public void Random_matches_the_native_vectors(uint seed, uint first, uint second, uint third)
    {
        var r = new Poe2AnimationClock.Random(seed);
        Assert.Equal(first, r.NextUInt());
        Assert.Equal(second, r.NextUInt());
        Assert.Equal(third, r.NextUInt());
    }

    [Theory]
    [InlineData(4097u, 3)]
    [InlineData(4098u, 1)]
    [InlineData(4099u, 1)]
    [InlineData(4100u, 3)]
    public void Reservoir_matches_the_native_captures(uint seed, int selected) =>
        Assert.Equal(selected, Poe2AnimationClock.Select(seed, [(1, true), (1, true), (1, true), (1, true)]));

    [Fact]
    public void A_skipped_entry_takes_no_draw()
    {
        // min/max_duration filters (0x141e64630): a skipped entry neither adds weight nor draws.
        Assert.Equal(Poe2AnimationClock.Select(4097, [(1, true), (1, true)]) + 1,
            Poe2AnimationClock.Select(4097, [(1, false), (1, true), (1, true)]));
    }

    [Fact]
    public void Event_clock_follows_the_actor_rules()
    {
        // Linear: a 1500 ms clip in 1.5 s plays its 697 ms contact at 0.697 s; in 1.2 s at 0.5576 s.
        Assert.Equal(0.697, Poe2AnimationClock.EventSeconds(1500, 697, 1.5, false)!.Value, 9);
        Assert.Equal(0.5576, Poe2AnimationClock.EventSeconds(1500, 697, 1.2, false)!.Value, 9);
        // Slower than natural: clamped (slow_animations_go_to_idle) it plays at natural speed, else stretched.
        Assert.Equal(1.099, Poe2AnimationClock.EventSeconds(1766, 1099, 2.4, true)!.Value, 9);
        Assert.Equal(1.099 * 2.4 / 1.766, Poe2AnimationClock.EventSeconds(1766, 1099, 2.4, false)!.Value, 9);
        // Slow span (0x141b8d9b0): L 1, span 0.2..0.4, T 2: P = min(8·0.2, 2 − 1 + 0.2) = 1.2, outside rate 0.8/0.8.
        Assert.Equal(0.1, Poe2AnimationClock.EventSeconds(1000, 100, 2, false, 200, 400)!.Value, 9);
        Assert.Equal(0.2 + 1.2, Poe2AnimationClock.EventSeconds(1000, 400, 2, false, 200, 400)!.Value, 9);
        // max_slow_time caps the span instead of 8·E: P = 0.5, the 0.2 s before it at 0.8 / (2 − 0.5).
        Assert.Equal(0.2 * 1.5 / 0.8 + 0.5, Poe2AnimationClock.EventSeconds(1000, 400, 2, false, 200, 400, maxSlowSeconds: 0.5)!.Value, 9);
    }

    [Fact]
    public void Contact_events_time_the_measured_swings()
    {
        // Live 2026-11-30 (scripts/re/frida/poe2-hit-timing.js, logs/hit-timing-session1): UrchinHag1's melee contact
        // fired 697-698 ms into the action, SlingUrchin1's Snipe 885-903 ms, WerewolfProwler1's melee 689-694 ms.
        Assert.Equal(0.697, Timed("Metadata/Monsters/Hags/UrchinHag1", "Melee").ContactSeconds, 9);
        Assert.Equal(1.5, Timed("Metadata/Monsters/Hags/UrchinHag1", "Melee").DurationSeconds, 9);
        Assert.Equal(0.896, Timed("Metadata/Monsters/Urchins/SlingUrchin1", "Snipe", melee: false).ContactSeconds, 9);
        Assert.Equal(1.733, Timed("Metadata/Monsters/Urchins/SlingUrchin1", "Snipe", melee: false).DurationSeconds, 9);
        Assert.Equal(0, Timed("Metadata/Monsters/Hags/UrchinHag1", "SpellAreaOfEffect", melee: false).ContactSeconds, 9);
        // The seed 0xffff (the server's 0x1c8 sequence) picks attack_01 of the werewolf's pair (contact 697).
        var wolf = Timed("Metadata/Monsters/Werewolves/WerewolfProwler1", "Melee");
        Assert.Equal(("attack_01", 0.697), (wolf.Clip, wolf.ContactSeconds));
        Assert.Equal("Snipe", Clips.KeyOf("Metadata/Monsters/Urchins/SlingUrchin1", 1732));
    }

    [Fact]
    public void A_circle_sweep_times_a_rotting_guard()
    {
        // attack_01 (Left, rotation −10°, 164°, local_offset 13 units): the centre moves trunc(13·0.092) = 1 cell aside,
        // the target 6 cells ahead lies at 0.5033 of the sweep, 0.2337 of the clip: 584 ms (its trail 521..611 ms).
        var guard = Timed("Metadata/Monsters/Zombies/CourtGuardZombieAxe", "Melee");
        Assert.Equal(("attack_01", "sweep"), (guard.Clip, guard.Source));
        Assert.Equal(0.584, guard.ContactSeconds, 3);
        Assert.Equal(2.5, guard.DurationSeconds, 9);
        var pattern = Clips.ClipOf("Metadata/Monsters/Zombies/CourtGuards/CourtGuardZombie01.ao", "attack_01")!.Patterns![0];
        Assert.Equal(0.5033, Poe2AnimationClock.SweepProgress(pattern, (0, 6), (0, 6))!.Value, 4);
        // A target behind the swing is never covered.
        Assert.Null(Poe2AnimationClock.SweepProgress(pattern, (0, 6), (0, -6)));
    }

    [Fact]
    public void A_cone_sweep_times_a_fungal_zombie()
    {
        // attack_01 (Cone Left, rotation −27°, 142°): the arc starts 98° left of the target straight ahead, which it
        // reaches at 0.690 of the sweep, 0.5837 of the clip: 797 ms (its melee trail 716..824 ms).
        var zombie = Clips.Swing("Metadata/Monsters/FungusZombie/FungusZombieLarge", "Melee", 0xffff, null, (0, 6), (0, 6), 1, true);
        Assert.True(zombie.Timing is not null, zombie.Gap);
        Assert.Equal(("attack_01", "sweep"), (zombie.Timing!.Clip, zombie.Timing.Source));
        Assert.Equal(0.797, zombie.Timing.ContactSeconds, 3);
        var left = Clips.ClipOf("Metadata/Monsters/FungusZombie/FungusZombieMassPhysics.ao", "attack_01")!.Patterns![0];
        Assert.Equal((0.471 + 2.478 / 2) / 2.478, Poe2AnimationClock.SweepProgress(left, (0, 6), (0, 6))!.Value, 9);
        // attack_02 (Right, rotation +27°, 127°) starts at c + h, 27° + 63.5° from straight ahead: (63.5° + 27°) / 127°.
        var right = Clips.ClipOf("Metadata/Monsters/FungusZombie/FungusZombieMassPhysics.ao", "attack_02")!.Patterns![0];
        Assert.Equal((2.217 / 2 + 0.471) / 2.217, Poe2AnimationClock.SweepProgress(right, (0, 6), (0, 6))!.Value, 9);
    }

    [Fact]
    public void The_offset_turns_with_the_arc_and_the_local_offset_with_the_facing()
    {
        // 0x141a2ede0 / 0x141a19ad0: offset (+0xbc) by the centre angle c = rotation + facing, local_offset (+0xb4) by the
        // facing b. Rotation 90°, a half turn of arc, facing (0, 6): c = 270°, b = 180°.
        static Poe2AnimationClips.Pattern P(string shape, double[] offset, double[] local) =>
            new(shape, "Left", Math.PI / 2, Math.PI, 100, 0, 1, offset, local, [[0, 0], [1, 1]]);
        // The offset (100, 0) turned by c is (0, −100): 9 cells behind (trunc for the circle, floor(x + 0.5) for the cone),
        // so the target straight ahead lies at the arc's start (its bearing 180° = c − 90°).
        Assert.Equal(0, Poe2AnimationClock.SweepProgress(P("Circle", [100, 0], [0, 0]), (0, 6), (0, 6)));
        Assert.Equal(0, Poe2AnimationClock.SweepProgress(P("Cone", [100, 0], [0, 0]), (0, 6), (0, 6)));
        // The local_offset (100, 0) turned by b is (−100, 0): the centre 9 cells aside, the target off the arc.
        Assert.Null(Poe2AnimationClock.SweepProgress(P("Circle", [0, 0], [100, 0]), (0, 6), (0, 6)));
        Assert.Null(Poe2AnimationClock.SweepProgress(P("Cone", [0, 0], [100, 0]), (0, 6), (0, 6)));
    }

    [Fact]
    public void Unported_patterns_are_gaps()
    {
        Assert.Null(Clips.Swing("Metadata/Monsters/Nobody", "Melee", 0xffff, null, (0, 6), (0, 6), 1, true).Timing);
        var crescent = new Poe2AnimationClips.Pattern("Crescent", "Left", 0, 1, 100, 20, 1, [0, 0], [0, 0], [[0, 0], [1, 1]]);
        Assert.Contains("Crescent/Left", Poe2AnimationClock.Unported(crescent));
    }

    // Build 27491293, 0x141d59870: a rectangle 20 cells long and 10 wide, facing +y, lies from y 0.5 to 20.5; Left it is moved from x 5.5
    // to -4.5, Right the other way. The player's square of 3 cells round x 0 is touched at x 3 or -3. Worked out by hand.
    [Fact]
    public void A_sideways_rectangle_goes_across_its_width()
    {
        static double? At(string direction, double x, double y) => Poe2AnimationClock.SweepProgress(
            new("Rectangle", direction, 0, 0, 217.3913, 108.69565, 1, [0, 0], [0, 0], [[0, 0], [1, 1]]), (0, 6), (x, y));
        Assert.Equal(0.25, At("Left", 0, 10)!.Value, 3);
        Assert.Equal(0.15, At("Right", 0, 10)!.Value, 3);
        Assert.Equal(0.75, At("Left", -5, 10)!.Value, 3);
        Assert.Null(At("Left", 0, 30));
        Assert.Null(At("Left", 0, -10));
        Assert.Null(At("Left", 12, 10));
    }

    // 0x141d593a1: every call of a forward cone takes its whole sector, so its first strikes.
    [Fact]
    public void A_forward_cone_strikes_its_whole_sector_at_once()
    {
        var cone = new Poe2AnimationClips.Pattern("Cone", "Forward", 0, Math.PI / 2, 100, 0, 1, [0, 0], [0, 0], [[0, 0], [1, 1]]);
        Assert.Null(Poe2AnimationClock.Unported(cone));
        Assert.Equal(0, Poe2AnimationClock.SweepProgress(cone, (0, 6), (0, 6)));
        Assert.Equal(0, Poe2AnimationClock.SweepProgress(cone, (0, 6), (4, 6)));
        Assert.Null(Poe2AnimationClock.SweepProgress(cone, (0, 6), (6, 2)));
        Assert.Null(Poe2AnimationClock.SweepProgress(cone, (0, 6), (0, -6)));
    }

    // The game's own clips that had no time: the blow is where the clip shows it, not at half the action.
    [Fact]
    public void Blows_without_a_contact_are_timed_by_what_the_clip_shows()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var clips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        Poe2AnimationClips.SwingTiming Of(string variety, string key, double cells, bool near = false)
        {
            var (t, gap) = clips.Swing("Metadata/Monsters/" + variety, key, 1, null, (0, cells), (0, cells), 1, true, near: near);
            Assert.True(t is not null, gap);
            return t!;
        }
        // The scythe hand's sideways cut: from 0.442 to 0.450 of 1500 ms.
        var cut = Of("LeagueExpeditionNew/ScytheHand/ExpeditionScytheHand_", "Melee", 7);
        Assert.Equal("sweep", cut.Source);
        Assert.InRange(cut.ContactSeconds, 0.662, 0.676);
        // Events that are the blow by their names: the peck at 806 or 807 ms, the flicker at 679.
        Assert.InRange(Of("Bird2/MutantBird2Map", "Melee", 6).ContactSeconds, 0.806, 0.807);
        Assert.Equal(0.679, Of("TumourMonsters/Spiders/BabyTumourSpiderUndercroftRARE", "BossAttack1", 6).ContactSeconds, 6);
        Assert.Equal(2.079, Of("RootSerpent/RootSerpent", "DoubleSlam", 8).ContactSeconds, 6);
        // The cold cleave's arc lies round a place 8 cells ahead: it misses who stands nearer, and is timed by where it comes nearest.
        const string zealot = "VaalMonsters/Zealots/VaalZealotKnifestickCold";
        Assert.EndsWith(Poe2AnimationClips.NotCovered, clips.Swing("Metadata/Monsters/" + zealot, "Cleave", 1, null, (0, 3), (0, 3), 1, true).Gap);
        var cleave = Of(zealot, "Cleave", 3, near: true);
        Assert.Equal("near", cleave.Source);
        Assert.Empty(cleave.SweepsSeconds);
        Assert.InRange(cleave.ContactSeconds, 0.709, 0.911);
    }

    [Fact]
    public void A_starfishs_hind_arms_do_not_strike_ahead()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var clips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        bool Ahead(string variety, string key) => clips.StrikesAhead("Metadata/Monsters/" + variety, key, 1, null, 20, 1, new(1, 5, Poe2ClientReach.Player));
        Assert.False(Ahead("GiantStarfish/GiantStarfish_", "SpellBuffFire"));
        Assert.False(Ahead("GiantStarfish/GiantStarfish_", "SpellBuffChaos"));
        Assert.True(Ahead("GiantStarfish/GiantStarfish_", "SpellBuffCold"));
        Assert.False(Ahead("RootSerpent/RootSerpent", "GroundSlam"));
        Assert.True(Ahead("RootSerpent/RootSerpent", "DoubleSlam"));
        Assert.True(Ahead("VaalMonsters/Zealots/VaalZealotKnifestickCold", "Cleave"));
        Assert.True(clips.PlaysNothing("Metadata/Monsters/GiantStarfish/GiantStarfish_", "OffFrenzy"));
        Assert.False(clips.PlaysNothing("Metadata/Monsters/RootSerpent/RootSerpent", "GroundSlam"));
    }

    // Build 27491293, 0x141d634a0 / 0x141d77270: a Forward circle is a ring whose outer radius is the whole cells of p x R, and it
    // strikes a target at distance d once that radius + 3 (the player's targeting size) is d. Worked out by hand.
    [Fact]
    public void A_forward_circle_grows_until_it_touches_the_target()
    {
        static Poe2AnimationClips.Pattern Ring(double angle, double length, double across = 1, double width = 0) =>
            new("Circle", "Forward", 0, angle, length, width, across, [0, 0], [0, 0], [[0, 0], [1, 1]]);
        static double? At(Poe2AnimationClips.Pattern p, double x, double y) => Poe2AnimationClock.SweepProgress(p, (0, 6), (x, y));
        // Thrax's stomp: 152.047 units / 10.869565 = 13.98833 cells, all round.
        var stomp = Ring(Math.Tau, 152.047);
        Assert.Equal(0, At(stomp, 0, 2));                       // within the 3 cells from the start
        Assert.Equal(7 / 13.98833, At(stomp, 0, 10)!.Value, 5);  // 10 - 3 = 7 cells
        Assert.Equal(7 / 13.98833, At(stomp, 0, -10)!.Value, 5); // behind it too
        Assert.Equal(7 / 13.98833, At(stomp, 6, 8)!.Value, 5);   // 6, 8: 10 cells away as well
        Assert.Equal(13 / 13.98833, At(stomp, 16, 0)!.Value, 5); // 13 whole cells + 3
        Assert.Null(At(stomp, 17, 0));
        // Half a ring: ahead, not behind.
        Assert.NotNull(At(Ring(Math.PI, 152.047), 1, 10));
        Assert.Null(At(Ring(Math.PI, 152.047), 1, -10));
        // Doryani's Triumph: 220 units = 20.24 cells ahead, 0.557 of that across: 11.27368.
        var oval = Ring(Math.Tau, 220, across: 0.557);
        Assert.Equal(7 / 20.24, At(oval, 0, 10)!.Value, 5);
        Assert.Equal(7 / 11.27368, At(oval, 10, 0)!.Value, 5);
        Assert.Null(At(oval, 15, 0));                           // 11 + 3 = 14 cells at most
        // With a width of 108.69565 units the ring starts 10 cells out: 2 away is inside the hole (10 - 3 = 7), 8 is not.
        Assert.Null(At(Ring(Math.Tau, 217.3913, width: 108.69565), 0, 2));
        Assert.NotNull(At(Ring(Math.Tau, 217.3913, width: 108.69565), 0, 12));
    }

    // Thrax's stomp in the game data: 109.19 units = 10.0455 cells, its centre 117 units = 10 whole cells ahead. A player 16 cells
    // away is 6 from it: 3 / 10.0455 = 0.298641 of the ring, whose keys run from 0.415301 to 0.483180 of the clip: 0.435573 of
    // 2100 ms = 915 ms.
    [Fact]
    public void Thraxs_stomp_is_timed_by_its_ring()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var clips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        var timing = Enumerable.Range(1, 60).Select(n => clips.Swing("Metadata/Monsters/CyclopsMiniBoss/CyclopsBoss_", "Melee", (ushort)n, null, (0, 16), (0, 16), 1, true))
            .Select(s => { Assert.True(s.Timing is not null, s.Gap); return s.Timing!; }).First(t => t.Clip == "stomp_01");
        Assert.Equal("sweep", timing.Source);
        Assert.Equal(0.915, timing.ContactSeconds, 6);
    }

    [Fact]
    public void A_forward_rectangle_times_the_bone_construct()
    {
        // attack_01 (138 units, 46.243 wide, offset (0, -15) units turned by c: 15 units, 1.38 cells, further ahead):
        // R = 138 / 10.87 = 12.70 cells (above the size + 3 floor), the segment starts at the cell centre + 1.38 cells and
        // touches the player's square (3 cells round (0, 6)) when its tip reaches y = 3.
        var (timing, gap) = Clips.Swing("Metadata/Monsters/SkeletalConstruct/BoneConstructPlayerSummoned", "Melee", 0xffff, null,
            (0, 6), (0, 6), 1, true);
        Assert.True(timing is not null, gap);
        Assert.Equal("sweep", timing!.Source);
        double range = 138 / Poe2AnimationClock.UnitsPerCell, start = 0.5 + 15 * Poe2AnimationClock.CellsPerUnit;
        double progress = (3 - start) / range;
        Assert.Equal(Math.Round(1166 * (0.5698 + progress * (0.5946 - 0.5698))) / 1000, timing.ContactSeconds, 9);
    }

    [Fact]
    public void The_melee_range_follows_the_pattern_the_scale_and_the_body_floor()
    {
        // use_melee_pattern_range (Monster.ot): the pattern's length / 10.87, times the actor scale
        // (scale_melee_range_to_actor_scale), at least size + 4 - 3 + 2 against the player (0x141a19050).
        Assert.Equal(138 / Poe2AnimationClock.UnitsPerCell * 1.2,
            Poe2AnimationClock.MeleeRange(138, new(1.2, 2, Poe2ClientReach.Player)), 4);
        Assert.Equal(5, Poe2AnimationClock.MeleeRange(20, new(1, 2, Poe2ClientReach.Player)));
        // No floor against a target whose body is its targeting size (a monster).
        Assert.Equal(20 / Poe2AnimationClock.UnitsPerCell, Poe2AnimationClock.MeleeRange(20, new(1, 2, Poe2ClientReach.Body.Monster(3))), 4);
    }

    [Fact]
    public void The_swing_faces_the_target_scaled_to_the_attack_distance()
    {
        // 0x141a15a20 / 0x14016cb70: (3, 7) scaled to 9 / |(3, 7)| = 1.1818 and rounded: (4, 8), 26.6 degrees where the
        // exact direction is 23.2.
        Assert.Equal((4.0, 8.0), Poe2AnimationClock.SwingFacing((3, 7), 9));
        Assert.Equal((-9.0, 0.0), Poe2AnimationClock.SwingFacing((-4, 0), 9));
        Assert.Equal((0.0, 0.0), Poe2AnimationClock.SwingFacing((0, 0), 9));
    }

    [Fact]
    public void A_cone_with_a_width_moves_its_apex_back()
    {
        // 0x141a19ad0: R = 80.925 / 10.87 = 7.445 (TwigMonster attack_01, scale 1 here), h = 62.5 degrees,
        // R sin h = 6.604, m = min(28.902 x 0.092, 5.604) = 2.659, R' = R / (1 - m / 6.604) = 12.46: the apex 5.0 cells
        // behind. A target 6 cells ahead is still at the middle of the sweep: straight ahead stays straight ahead.
        var wide = new Poe2AnimationClips.Pattern("Cone", "Left", 0, 2.1816599369049072, 80.92500305175781, 28.902000427246094, 1,
            [0, 0], [0, 0], [[0, 0], [1, 1]]);
        Assert.Null(Poe2AnimationClock.Unported(wide));
        Assert.Equal(0.5, Poe2AnimationClock.SweepProgress(wide, (0, 6), (0, 6))!.Value, 6);
        // Off to the side the moved apex changes the bearing: 3 cells aside of the line 6 ahead is seen from the apex
        // floor(-5.0 + 0.5) cells behind, not from the monster's cell.
        double range = 80.92500305175781 / Poe2AnimationClock.UnitsPerCell, h = 2.1816599369049072 / 2, side = range * Math.Sin(h);
        double back = range / (1 - Math.Min(28.902000427246094 * Poe2AnimationClock.CellsPerUnit, side - 1) / side) - range;
        double apex = Math.Floor(-back + 0.5);
        // The angle narrows with it: from the moved apex the sides still end where the cone's own end, 62.5 degrees aside at the range.
        double narrow = Math.Atan2(side, range * Math.Cos(h) + back);
        Assert.InRange(narrow, 0.6, 0.7);
        double fromLeft = narrow + Math.Atan2(3, 6 - apex);
        Assert.Equal(fromLeft / (2 * narrow), Poe2AnimationClock.SweepProgress(wide, (0, 6), (-3, 6))!.Value, 6);
        // So nobody behind is struck, nor beside the actor further out than the width.
        foreach (var aside in new[] { (0, -1), (0, -4), (0, -5), (0, -8), (6, 0), (-6, 0), (4, -3) })
        {
            Assert.Null(Poe2AnimationClock.SweepProgress(wide, (0, 6), aside));
            Assert.False(Poe2PlayerSwing.Covers(wide, (0, 6), aside, 7, 0));
        }
        Assert.True(Poe2PlayerSwing.Covers(wide, (0, 6), (2, 6), 7, 0));
    }

    [Fact]
    public void The_action_sequence_picks_the_clip()
    {
        // The client seeds its clip choice with the 0x1c8's sequence (0x141e64460): GGG-style sequences 0x8001, 0x8002, …
        // play both of the werewolf's swings, each timed by its own contact.
        var clips = Enumerable.Range(1, 16).Select(n => Clips.Swing("Metadata/Monsters/Werewolves/WerewolfProwler1", "Melee",
            (ushort)(0x8000 | n), null, (0, 6), (0, 6), 1, true).Timing!).ToList();
        Assert.Equal(["attack_01", "attack_02"], clips.Select(c => c.Clip).Distinct().Order());
        foreach (var c in clips)
            Assert.Equal(c.Clip == "attack_01" ? 0.697 : 0.758, c.ContactSeconds, 9);
        for (int n = 1; n <= 16; n++)
            Assert.Equal(Poe2AnimationClock.Select((uint)(0x8000 | n), [(1, true), (1, true)]) == 0 ? "attack_01" : "attack_02",
                clips[n - 1].Clip);
    }

    [Fact]
    public void Coverage_counts_the_gaps()
    {
        // Every entry of a pool counts (any can play): the zombie, the guard and the bone construct (its Forward
        // rectangle) by their sweeps, the hag and the werewolf by contacts.
        var (n, sweep, contact, gaps) = Clips.MeleeCoverage();
        Assert.Equal((5, 3, 2), (n, sweep, contact));
        Assert.Equal(0, gaps.Values.Sum());
    }

    [Fact]
    public void Action_clock_retimes_a_swing()
    {
        var clock = new ActionClock(10, 1);
        Assert.Equal(10.697, clock.Deadline(0.697), 9);
        clock.SetRate(10.3, 0.5);          // chilled at 0.3 s: the rest at half speed
        Assert.Equal(10.3 + 0.397 / 0.5, clock.Deadline(0.697), 9);
        clock.SetRate(10.5, 0);            // frozen
        Assert.Equal(double.PositiveInfinity, clock.Deadline(0.697));
        clock.SetRate(11.5, 1);
        Assert.Equal(11.5 + 0.697 - 0.4, clock.Deadline(0.697), 9);
    }

    [Fact]
    public void The_ranged_larva_times_its_mortar_by_its_stance2_clip()
    {
        // animation_clips.py with the variety's Stance (MonsterVarieties: "stance2"): SpellProjectile exists only in that
        // stance block of HuhuGrubLarvaeLarge.act; the file carries the stance and the merged keys.
        var clips = Poe2AnimationClips.Parse("""
        {"build":"26744644","animations":{"SpellProjectile":[31,false]},
         "rigs":{"Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeBig.ao":{"amd":"Art/Models/MONSTERS/HuhuGrub/rig.amd","clips":{
           "static_spell_projectile_01":{"length":1300,"events":{"contact":[666]}}}}},
         "varieties":{"Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1":{"aos":["Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeBig.ao"],
           "stance":"stance2","skills":{"5610":"SpellProjectile"},"slowToIdle":false,"usesAnimationLength":true,
           "acts":{"SpellProjectile":{"pool":[{"clip":"static_spell_projectile_01"}]}}}}}
        """);

        Assert.Equal("SpellProjectile", clips.KeyOf("Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1", 5610));
        var (timing, gap) = clips.Swing("Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1", "SpellProjectile", 0x8001, null,
            (0, 17), (0, 17), 1.3, false);
        Assert.True(timing is not null, gap);
        Assert.Equal(("static_spell_projectile_01", 0.666, 1.3), (timing!.Clip, timing.ContactSeconds, timing.DurationSeconds));
    }

    [Fact]
    public void Two_contacts_at_one_time_stay_two_in_the_order_of_the_clip()
    {
        const string one = "\"contact\":[896]";
        Assert.Contains(one, Json);
        foreach (var (events, seconds) in new[] { ("[896,896,929]", new[] { 0.896, 0.896, 0.929 }), ("[896,929,929]", [0.896, 0.929, 0.929]) })
        {
            var clips = Poe2AnimationClips.Parse(Json.Replace(one, "\"contact\":" + events));
            var t = clips.Swing("Metadata/Monsters/Urchins/SlingUrchin1", "Snipe", 0xffff, null, (0, 6), (0, 6), 1, false).Timing!;
            Assert.Equal(seconds, t.ContactsSeconds.Select(c => Math.Round(c, 9)));
            Assert.Equal(seconds[0], t.ContactSeconds, 9);
        }
    }

    [Fact]
    public void Turning_actor_and_target_together_changes_no_contact()
    {
        foreach (string shape in new[] { "Circle", "Cone" })
        {
            var p = new Poe2AnimationClips.Pattern(shape, "Left", -0.3, 2.6, 100, 0, 1, [0, 0], [20, -10], [[0, 0], [1, 1]]);
            (double X, double Y) Turned((double X, double Y) v, int quarters) { for (; quarters > 0; quarters--) v = (-v.Y, v.X); return v; }
            foreach (var target in new (double, double)[] { (0, 6), (3, 5), (-3, 5), (2, 6) })
            {
                double? straight = Poe2AnimationClock.SweepProgress(p, (0, 6), target);
                Assert.NotNull(straight);
                for (int q = 1; q < 4; q++) Assert.Equal(straight.Value, Poe2AnimationClock.SweepProgress(p, Turned((0, 6), q), Turned(target, q))!.Value, 6);
            }
            // The facing held and the target alone turned: another moment of the sweep or none.
            Assert.NotEqual(Poe2AnimationClock.SweepProgress(p, (0, 6), (0, 6)), Poe2AnimationClock.SweepProgress(p, (0, 6), (4, 4)));
            // The local offset is turned with the facing once: without it the contact comes at another moment.
            Assert.NotEqual(Poe2AnimationClock.SweepProgress(p, (0, 6), (3, 5)), Poe2AnimationClock.SweepProgress(p with { LocalOffset = [0, 0] }, (0, 6), (3, 5)));
        }
    }
}
