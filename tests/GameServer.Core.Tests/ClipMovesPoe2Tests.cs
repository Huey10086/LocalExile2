using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The player moved by the clips of his attacks (InstanceSessionPoe2.MoveEnds.cs, MoveByClip), with the real game data.</summary>
public class ClipMovesPoe2Tests(ITestOutputHelper output)
{
    const double UnitsPerCell = 250 / 23.0;
    const string Snipe = "SnipePlayer", Rake = "RakePlayer", Primal = "PrimalStrikesPlayer", Vault = "VaultingImpactPlayer";

    static bool HasEnds => Has(PresetWorldPoe2.Clips.HasMoveEnds, "player-clips.json does not say how the client takes the movements: run scripts/re/poe2/player_clips.py");

    static InstanceSessionPoe2 Fight(string id, int level, bool moves, params Poe2Monster[] monsters)
    {
        var s = InFight(id, level, 1, monsters);
        s.ClipMoves = s.AllGlides = moves;
        return s;
    }

    // Where the player ends after one use at second 1, held for as long as said.
    static (int X, int Y) After(InstanceSessionPoe2 s, int? target, int x, double held = 0.02, double until = 6)
    {
        if (target is int t0) { var c = s.MonsterCell(t0, 1); s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(t0), c.X, c.Y), 1); }
        else s.Handle(PresetWorldPoe2.UseAt(Skill, x, 0), 1);
        bool let = false;
        for (double t = 1.01; t < until; t += 0.01)
        {
            if (!let && t >= 1 + held) { s.Handle(Release, t); let = true; }
            s.Tick(t);
        }
        return s.PlayerCellAt(until);
    }

    static int Reach(InstanceSessionPoe2 s) => (int)Call(s, "ActionMaximum", Skill, Weapon(s), Call(s, "GemCombat", Skill))!;
    static int Beyond(InstanceSessionPoe2 s) => (int)Call(s, "StepsBeyond", Skill, Weapon(s), Call(s, "GemCombat", Skill))!;
    static int StepOf(InstanceSessionPoe2 s) => (int)Call(s, "PlayerMeleeStep", Skill, Call(s, "GemCombat", Skill))!;
    static AttackPoe2 Weapon(InstanceSessionPoe2 s) => AttackPoe2.Of(((PlayerObjectPoe2)Field(s, "_player")!).Skills!.First(k => k.Id == Skill))!;

    // Every attack skill whose clip moves the player: what the clip adds to where he ends is the clip's own way, to a cell and a half a
    // stretch (its ends are whole cells), or the client's step.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_player_ends_where_the_clip_of_his_attack_takes_him(int level)
    {
        if (!Ready || !HasEnds) return;
        var wrong = new List<string>();
        int seen = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Attack") && !g.Effect.SkillName!.Contains("DNT")).DistinctBy(g => g.Effect.Id))
        {
            string id = gem.Effect.Id;
            if (gem.At(level) is null || Open.ContainsKey(id)) continue;
            InstanceSessionPoe2 on, off;
            try { (on, off) = (Fight(id, level, true), Fight(id, level, false)); }
            catch (Exception e) when (e is InvalidOperationException or NullReferenceException) { continue; }   // no weapon of its kind here
            if (Weapon(on) is not { } weapon || Movement(on, id) is not { Moves: { Length: > 0 } moves } || moves.Any(m => m.Leaps)) continue;
            seen++;
            var (with, without) = (After(on, null, 60), After(off, null, 60));
            double moved = with.X - without.X, far = 260 - without.X, wanted;
            if (moves[0].End == Poe2PlayerClips.MoveEnd.Step)
            {
                wanted = 0;
                foreach (var _ in moves.Where(m => m.End == Poe2PlayerClips.MoveEnd.Step)) wanted += Poe2MoveEnd.Step(far - wanted, Beyond(on), StepOf(on), 0);
            }
            else if (AttacksPoe2.ShapeOf(gem, null) == AttackShapePoe2.Leap || id == Vault || id == "ThunderousLeapPlayer") wanted = -moves[^1].Y / UnitsPerCell;   // the jump to the landing is the action's
            else if (id == Rake) wanted = 17;       // the clip's way and its dash: tested below
            else wanted = moves.Sum(m => -m.Y) / UnitsPerCell;
            output.WriteLine($"{id}: {moved:+0;-0;0} cells ({moves[0].End}, wanted {wanted:0.0})");
            if (Math.Abs(moved - wanted) > 1.5 || with.Y != without.Y) wrong.Add($"{id}: moved {moved}, wanted {wanted:0.0} ({moves[0].End})");
        }
        Assert.True(seen > 15, $"only {seen} skills");
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    // Recorded in the real client on 2026-12-27 with a mace: at a place 61 cells away Earthshatter and Volcanic Fissure stand still, for the gem's own
    // 50 cells count into the range within which no step is made. Farther away they step.
    [Theory]
    [InlineData("EarthshatterPlayer", 55, false)]
    [InlineData("EarthshatterPlayer", 74, true)]
    [InlineData("VolcanicFissurePlayer", 55, false)]
    [InlineData("VolcanicFissurePlayer", 74, true)]
    [InlineData("ArmourBreakerPlayer", 8, false)]
    [InlineData("EarthquakePlayer", 8, false)]
    [InlineData("EarthquakePlayer", 25, true)]
    public void At_the_ground_he_steps_only_out_of_the_step_s_range(string id, int away, bool steps)
    {
        if (!Ready || !HasEnds) return;
        var s = Fight(id, 1, true);
        int step = StepOf(s), end = After(s, null, away).X - 200;
        Assert.True(steps ? Math.Abs(end - step) <= 1 : end == 0, $"goes {end}, step {step}, none within {Beyond(s)}");
    }

    // The same at a monster 60 cells away, which the player walks up to: every strike whose clip steps ends at the client's distance.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Every_strike_steps_to_its_monster_as_far_as_the_client_does(int level)
    {
        if (!Ready || !HasEnds) return;
        var wrong = new List<string>();
        int steps = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Attack") && !g.Effect.SkillName!.Contains("DNT")).DistinctBy(g => g.Effect.Id))
        {
            string id = gem.Effect.Id;
            if (gem.At(level) is null || Open.ContainsKey(id) || InstanceSessionPoe2.DashRange(gem) > 0) continue;   // a dash brings those into reach
            InstanceSessionPoe2 on, off;
            try { (on, off) = (Fight(id, level, true, Still(260, 200)), Fight(id, level, false, Still(260, 200))); }
            catch (Exception e) when (e is InvalidOperationException or NullReferenceException) { continue; }
            if (Weapon(on) is not { } weapon || Movement(on, id) is not { Moves: [{ End: Poe2PlayerClips.MoveEnd.Step }, ..] }) continue;
            int reach = Reach(on), step = StepOf(on), size = ((Poe2ClientReach.Body)Call(on, "MonsterBody", 0)!).TargetingSize;
            var (with, without) = (After(on, 0, 0), After(off, 0, 0));
            double far = 260 - without.X, moved = with.X - without.X, wanted = Poe2MoveEnd.Step(far, Beyond(on), step, size);
            if (wanted > 0) steps++;
            wanted = Math.Min(wanted, Math.Max(0, far - reach + 1));   // it ends in the first cell nearer than the reach
            output.WriteLine($"{id}: {moved:+0;-0;0} cells at a monster {far} away (reach {reach} + {size}, step {step}, wanted {wanted:0.0})");
            if (Math.Abs(moved - wanted) > 1.5) wrong.Add($"{id}: moved {moved}, wanted {wanted:0.0} (reach {reach} + {size}, step {step}, {far} away)");
        }
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.True(steps > 5, $"only {steps} skills stepped");
    }

    // Every attack skill whose clip carries the player along, at a place 60 cells away: as far as the client goes.
    [Theory]
    [InParts(5)]
    [Trait("Speed", "Slow")]
    public void The_player_is_carried_as_far_as_the_clip_of_his_attack_does(int part, int parts)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        var wrong = new List<string>();
        var seen = new Dictionary<int, int> { [1] = 0, [20] = 0 };
        // At its first level and at the 20th.
        foreach (var (gem, level) in InPartsAttribute.Of(PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Attack") && !g.Effect.SkillName!.Contains("DNT")).DistinctBy(g => g.Effect.Id)
            .SelectMany(g => new[] { 1, 20 }.Select(level => (Gem: g, Level: level))), part, parts))
        {
            string id = gem.Effect.Id;
            if (gem.At(level) is null || Open.ContainsKey(id) || OwnWay.ContainsKey(id)) continue;
            InstanceSessionPoe2 on, off;
            try { (on, off) = (Fight(id, level, true), Fight(id, level, false)); }
            catch (Exception e) when (e is InvalidOperationException or NullReferenceException) { continue; }
            var main = Call(on, "get_MainHand");
            var hand = (byte?)Call(on, "get_OffHand")?.GetType().GetProperty("Stance")!.GetValue(Call(on, "get_OffHand"));
            string of = ((GameServer.Core.Accounts.Poe2Classes.Row)Call(on, "get_ClassRow")!).ObjectType;
            var (with, without) = (After(on, null, 60), After(off, null, 60));
            if (on.LastPlayerAction is not { Seconds: var seconds }) { output.WriteLine($"{id}: not used here (its combo, charges or Glory are missing)"); continue; }
            var glides = PresetWorldPoe2.Clips.Glides(of, id, (byte?)main?.GetType().GetProperty("Stance")!.GetValue(main), hand, seconds);
            if (glides.Length == 0) continue;
            seen[level]++;
            // Without the clip Rolling Slam has a roll of the server's own after its walk into range, which the clip's takes the place of.
            if (id == "RollingSlamPlayer") without = (260 - (Reach(off) - 1 + StepOf(off)), without.Y);
            if (id == "WhirlingAssaultPlayer") without = (200, without.Y);     // so has the whirl its 50 cells
            double moved = with.X - without.X, wanted = glides.Sum(g => (g.Way.Back ? -1 : 1) * Poe2MoveEnd.Glide(g, null, 0));
            // These two came walking, for the place is out of their range: their moving clip, else the glide starts at the walk's speed and falls to its own.
            if (PresetWorldPoe2.Clips.Glides(of, id + Poe2PlayerClips.MovingSuffix, (byte?)main?.GetType().GetProperty("Stance")!.GetValue(main), hand, seconds) is { Length: > 0 } goes && on.SlamMovingClip)
                wanted = goes.Sum(g => Poe2MoveEnd.Glide(g, null, 0));
            else if (id is "RollingSlamPlayer" or "FallingThunderPlayer")
                wanted += glides.Sum(g => Math.Max(0, (double)Call(on, "get__walkSpeed")! * (g.To - g.From) - Poe2MoveEnd.Glide(g, null, 0)) * Poe2MoveEnd.Weight(g.Way.Curve, 1));
            output.WriteLine($"{id} at {level}: {moved:+0;-0;0} cells over {seconds:0.00} s, wanted {wanted:+0;-0;0}, without {without.X - 200}");
            if (Math.Abs(moved - wanted) > 1.5 || with.Y != without.Y) wrong.Add($"{id} at {level}: moved {moved}, wanted {wanted}, without the clip {without.X - 200}");
        }
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        if (InPartsAttribute.Together(nameof(The_player_is_carried_as_far_as_the_clip_of_his_attack_does), part, parts, seen[1], seen[20]) is { } all) Assert.All(all, n => Assert.True(n > 2, $"only {n} skills"));
    }

    // Recorded in the real client on 2026-12-26: it rolled 12.7 cells in 0.7 s at a place 14 cells away, and as far at one 1.4 cells away.
    [Theory]
    [InlineData(14, 0)]
    [InlineData(2, 0)]
    [InlineData(14, 30)]
    public void Rolling_slam_rolls_as_far_as_the_clip_however_near_its_place_and_slams_there(int away, int first)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        // Also without the clips of all the others. What stands at the place is hit, also when he rolls past it.
        var s = InFight("RollingSlamPlayer", 1, 1, Still(200 + away, 200));
        s.ClipMoves = true;
        Assert.True(s.AllGlides);
        s.AllGlides = false;
        if (first > 0) After(s, null, first, until: 4);
        int from = first > 0 ? s.PlayerCellAt(4).X : 200;
        double at = first > 0 ? 4 : 1;
        s.Handle(PresetWorldPoe2.UseAt(Skill, away, 0), at);
        s.Handle(Release, at + 0.02);
        Assert.True(s.LastPlayerAction is { });
        double seconds = s.LastPlayerAction!.Value.Seconds;
        var main = Call(s, "get_MainHand");
        var hand = (byte?)Call(s, "get_OffHand")?.GetType().GetProperty("Stance")!.GetValue(Call(s, "get_OffHand"));
        var glide = Assert.Single(PresetWorldPoe2.Clips.Glides(((GameServer.Core.Accounts.Poe2Classes.Row)Call(s, "get_ClassRow")!).ObjectType, "RollingSlamPlayer",
            (byte?)main?.GetType().GetProperty("Stance")!.GetValue(main), hand, seconds));
        for (double t = at + 0.03; t < at + 4; t += 0.01) s.Tick(t);
        double moved = s.PlayerCellAt(at + 4).X - from;
        output.WriteLine($"{seconds:0.00} s, {moved} cells");
        Assert.InRange(moved, Poe2MoveEnd.Glide(glide, null, 0) - 1, Poe2MoveEnd.Glide(glide, null, 0) + 1);
        Assert.True(moved > 8);
        if (first == 0) Assert.True(SkillsWestWorldPoe2.Lost(s, 0) > 0);
    }

    // Recorded in our own lab on 29 Dec, 1.0.1: 17 Rolling Slams with WASD from a stand. At places up to 17.7 cells away the client played the plain clip, from
    // 20.4 on DoubleSlamMoving, which carried her 46 to 47 cells in 1.9 s and 22 of them before the first slam; the server had 8 there, up to 20 cells behind.
    [Theory]
    [InlineData("RollingSlamPlayer", 11, false)]
    [InlineData("RollingSlamPlayer", 17, false)]
    [InlineData("RollingSlamPlayer", 21, true)]
    [InlineData("RollingSlamPlayer", 34, true)]
    [InlineData("RollingSlamPlayer", 90, true)]
    public void From_a_stand_Rolling_Slam_plays_its_moving_clip_at_a_place_beyond_its_distance(string id, int away, bool moving)
    {
        if (!Ready) return;
        (int Moved, double Seconds, byte? Stance, string Of) Roll(bool on)
        {
            var s = InFight(id, 1, 1, Still(200, 330));
            s.ClipMoves = s.AllGlides = true;
            s.SlamMovingClip = on;
            s.Handle([0, 0x62, 0, 1], 0.5);     // WASD: nothing walks her into reach
            s.Handle(PresetWorldPoe2.UseAt(Skill, away, 0), 1);
            s.Handle(Release, 1.02);
            var main = Call(s, "get_MainHand");
            double seconds = s.LastPlayerAction!.Value.Seconds;
            for (double t = 1.03; t < 6; t += 0.01) s.Tick(t);
            return (s.PlayerCellAt(6).X - 200, seconds, (byte?)main?.GetType().GetProperty("Stance")!.GetValue(main), ((GameServer.Core.Accounts.Poe2Classes.Row)Call(s, "get_ClassRow")!).ObjectType);
        }
        var (with, without) = (Roll(true), Roll(false));
        if (!Has(PresetWorldPoe2.Clips.Has(with.Of, id + Poe2PlayerClips.MovingSuffix, with.Stance, null), "player-clips.json lacks the slams' moving clips: run scripts/re/poe2/player_clips.py")) return;
        int Way(string clip) => Poe2MoveEnd.Glide(Assert.Single(PresetWorldPoe2.Clips.Glides(with.Of, clip, with.Stance, null, with.Seconds)), null, 0);
        output.WriteLine($"{away} away: {with.Moved} cells, without {without.Moved}; the clips say {Way(id)} and {Way(id + Poe2PlayerClips.MovingSuffix)} in {with.Seconds:0.00} s");
        Assert.InRange(with.Moved, Way(moving ? id + Poe2PlayerClips.MovingSuffix : id) - 1, Way(moving ? id + Poe2PlayerClips.MovingSuffix : id) + 1);
        Assert.InRange(without.Moved, Way(id) - 1, Way(id) + 1);
        Assert.True(Way(id + Poe2PlayerClips.MovingSuffix) > Way(id) + 3);
    }

    [Fact]
    public void The_client_rolls_13_cells_in_a_Rolling_Slam_of_seven_tenths_of_a_second()
    {
        // The clip of a use that short: 267.95 units in 1250 ms.
        Assert.Equal(13, Poe2MoveEnd.Glide(new(0, 0.7, 1.25 / 0.7, new(0, 1250, 267.95, Poe2PlayerClips.GlideEnd.DontPlace, 0, false, [(0, 1), (0.37114, 0), (1, 0)])), null, 0));
    }

    // Carried by code of their own on this server, each with what is open.
    static readonly Dictionary<string, string> OwnWay = new()
    {
        ["SpiralVolleyPlayer"] = "he turns once round on the way: SkillsEastSpiralVolleyPoe2Tests",
        ["WaveOfFrostPlayer"] = "the clip goes 24 cells back, the real client none: tested below",
    };

    [Fact]
    public void A_glide_goes_the_way_of_its_clip_up_to_its_end()
    {
        Poe2PlayerClips.Carried With(Poe2PlayerClips.GlideEnd end, double rate = 1, int cells = 0) => new(0, 1, rate, new(0, 1000, 225, end, cells, false, [(0, 1), (1, 0)]));
        Assert.Equal(20, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.DontPlace), 5, 10));
        Assert.Equal(10, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.DontPlace, rate: 2), 5, 10));
        Assert.Equal(20, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.DontPlace, rate: 0.5), 5, 10));
        // Cross Slash of 0.64 s, whose glide has no curve: 25 cells per axis in the real client (2026-12-27), of its clip's 29.
        Assert.Equal(35, Poe2MoveEnd.Glide(new(0, 0.64, 0.75 / 0.64, new(0, 750, 450, Poe2PlayerClips.GlideEnd.DontPlace, 0, true, [])), null, 0));
        Assert.Equal(20, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.ThreatRange), null, 10));
        Assert.Equal(12, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.ThreatRange), 18, 10));
        Assert.Equal(6, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.MaximumActionDistance), 7, 10));   // a third at least
        Assert.Equal(13, Poe2MoveEnd.Glide(With(Poe2PlayerClips.GlideEnd.Specified, cells: 5), 18, 10));
        Assert.Equal(0.75, Poe2MoveEnd.Share([(0, 1), (1, 0)], 0.5), 9);
        Assert.Equal(1, Poe2MoveEnd.Share([(0, 1), (0.5, 0), (1, 0)], 0.6), 9);
        Assert.Equal(0.5, Poe2MoveEnd.Share([], 0.5), 9);
    }

    // Not moved by the clip on this server, each with its reason.
    static readonly Dictionary<string, string> Open = new()
    {
        ["StarbornOnslaughtPlayer"] = "its action leaps to the target while the clip goes 36.8 cells back: its class's code is not read",
        ["WorldcutterPlayer"] = "a channel: tested below",
        ["StormhuntPlayer"] = "a channel of a wolf, withheld until the client is seen with it: its 6.4 cells back are not built (open)",
        ["WyvernDevourPlayer"] = "to a corpse, and there is none here: DevourPoe2Tests",
        ["LeapSlamPlayer"] = "its landing is the action's", ["DisengagePlayer"] = "JumpsPoe2Tests", ["EscapeShotPlayer"] = "JumpsPoe2Tests",
        ["GatheringStormPlayer"] = "a dash follows the channel: tested below", [Snipe] = "a channel: tested below", ["DetonatingArrowPlayer"] = "a channel: tested below", ["PerfectSquallPlayer"] = "a channel: tested below",
        ["ShieldChargePlayer"] = "its run is its action's, the end clip follows it: WarriorShieldsPoe2Tests", ["StampedePlayer"] = "its run and end are its own",
    };

    static (Poe2PlayerClips.Stretch[] Moves, double? DodgesUntil)? Movement(InstanceSessionPoe2 s, string id)
    {
        var main = Call(s, "get_MainHand");
        int? stance = (byte?)main?.GetType().GetProperty("Stance")!.GetValue(main);
        string of = ((GameServer.Core.Accounts.Poe2Classes.Row)Call(s, "get_ClassRow")!).ObjectType;
        return PresetWorldPoe2.Clips.Movement(of, id, stance, null, 1);
    }

    // The channels go back over their clip: 49.2 units (Snipe, Detonating Arrow, Perfect Squall).
    [Theory]
    [InlineData(Snipe, 1)]
    [InlineData(Snipe, 20)]
    [InlineData("DetonatingArrowPlayer", 1)]
    [InlineData("DetonatingArrowPlayer", 20)]
    [InlineData("PerfectSquallPlayer", 1)]
    [InlineData("PerfectSquallPlayer", 20)]
    public void A_drawn_bow_steps_back(string id, int level)
    {
        if (!Ready || !HasEnds) return;
        Assert.InRange(200 - After(Fight(id, level, true), null, 60, held: 8, until: 9).X, 49.236 / UnitsPerCell - 1, 49.236 / UnitsPerCell + 1);
        Assert.InRange(200 - After(Fight(id, level, true), null, 60).X, 0, 49.236 / UnitsPerCell - 1);   // let go at once: a part of it
        Assert.Equal(200, After(Fight(id, level, false), null, 60, held: 8, until: 9).X);
    }

    // The real client on 2026-12-27 in two uses, at 45 degrees: 1, 2 and 3 cells back per axis 0.23, 0.37 and 0.53 s after the use, there until it
    // is let go, and ahead again to where he stood. The clip's root goes 48.2 units.
    [Fact]
    public void Worldcutter_leans_back_early_in_its_channel_and_strikes_ahead_again()
    {
        if (!Ready || !HasEnds || !Has(PresetWorldPoe2.Clips.HasMoveCourses, "player-clips.json does not say how a clip's movement goes: run scripts/re/poe2/player_clips.py")) return;
        var s = Fight("WorldcutterPlayer", 1, true);
        Dictionary<int, int> at = [];
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        for (int ms = 10; ms <= 5000; ms += 10)
        {
            if (ms == 2000) s.Handle(Release, 3);
            s.Tick(1 + ms / 1000.0);
            at[ms] = s.PlayerCellAt(1 + ms / 1000.0).X;
        }
        Assert.InRange(at[330], 197, 198);
        Assert.InRange(at[700], 195, 196);
        Assert.Equal(at[700], at[1990]);
        Assert.InRange(at[5000], 199, 201);
        Assert.InRange(200 - After(Fight("WorldcutterPlayer", 1, false), null, 40, held: 2, until: 5).X, 0, 0);
    }

    // Gathering Storm goes back 212.7 units as it charges; the dash then starts there and goes its whole range, past the place he aimed at (the real
    // client on 2026-12-27, at the ground and at a monster 11 cells away);
    // its end clip goes on 66.8 units from there.
    [Theory]
    [InlineData(1, 40)]
    [InlineData(20, 40)]
    [InlineData(1, 90)]
    public void Gathering_Storm_dashes_from_where_its_charge_took_him(int level, int aim)
    {
        if (!Ready || !HasEnds) return;
        var s = Fight("GatheringStormPlayer", level, true);
        int stood = 200;
        s.Handle(PresetWorldPoe2.UseAt(Skill, aim, 0), 1);
        bool let = false;
        for (double t = 1.01; t < 9; t += 0.01)
        {
            if (!let && t >= 5) { stood = s.PlayerCellAt(t).X; s.Handle(Release, t); let = true; }
            s.Tick(t);
        }
        Assert.InRange(200 - stood, 212.729 / UnitsPerCell - 1, 212.729 / UnitsPerCell + 1);
        int most = Data("GatheringStormPlayer", level, 0, "base_melee_dash_range");
        double ends = stood + most + 66.752 / UnitsPerCell;
        Assert.InRange(s.PlayerCellAt(9).X, ends - 1, ends + 1);
    }

    // The real client on 2026-12-27, let go after 0.38 s: 1.9 cells back per axis at 0.17 s, 4.1 at 0.27 and 7.1 at 0.38 of a charge of 1.35 s, as its
    // clip's root goes. Evenly it would have been 1.7, 2.8 and 3.9, and the dash started that far ahead.
    [Fact]
    public void Gathering_Storm_draws_back_at_the_pace_of_its_clips_root()
    {
        if (!Ready || !HasEnds) return;
        var s = Fight("GatheringStormPlayer", 1, true);
        if (Movement(s, "GatheringStormPlayer") is not { Moves: [{ Course: not null }, ..] })
        {
            Assert.Fail("player-clips.json has no course for Gathering Storm's charge: run scripts/re/poe2/player_clips.py");
            return;
        }
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        s.Tick(1.01);
        var move = Field(s, "_backflip")!;
        double lasts = (double)move.GetType().GetProperty("End")!.GetValue(move)! - 1;
        int Back(double share) { double t = 1 + share * lasts; s.Tick(t); return 200 - s.PlayerCellAt(t).X; }
        int[] back = [.. new[] { 0.05, 0.125, 0.2, 0.28, 0.7 }.Select(Back)];
        int[] root = [0, 3, 6, 10, 20];
        Assert.True(back.Zip(root).All(p => Math.Abs(p.First - p.Second) <= 1), $"{string.Join(' ', back)} instead of {string.Join(' ', root)}, a charge of {lasts} s");
    }

    // The clip's way back is no way: the client steps towards the target, and only when that is out of the strike's own reach.
    [Theory]
    [InlineData(Primal)]
    [InlineData("FangsOfFrostPlayer")]
    [InlineData("MeleeSpearOffHandPlayer")]
    public void A_strike_steps_to_a_monster_out_of_its_reach_and_no_further(string id)
    {
        if (!Ready || !HasEnds || PresetWorldPoe2.Gems.Gems.All(g => g.Effect.Id != id)) return;
        var probe = Fight(id, 1, true, Still(230, 200));
        int reach = Reach(probe), size = ((Poe2ClientReach.Body)Call(probe, "MonsterBody", 0)!).TargetingSize;
        Assert.True(StepOf(probe) > 0);
        Assert.Equal(200, After(Fight(id, 1, true, Still(200 + Beyond(probe) + size, 200)), 0, 0).X);
        var at = After(Fight(id, 1, true, Still(260, 200)), 0, 0);
        var before = After(Fight(id, 1, false, Still(260, 200)), 0, 0);
        Assert.True(at.X > before.X);
        Assert.InRange(260 - at.X, reach - 2, reach + size + 1);
    }

    // A held swing at nothing from standing: the client plays the weapon's stepping clip each time. With the server's cell left behind, its aim
    // came within reach after two swings and the steps stopped (live 2026-12-28).
    [Theory]
    [InlineData(CharacterClass.Duelist, PlayerInputPoe2.Gamepad, 4)]
    [InlineData(CharacterClass.Warrior, PlayerInputPoe2.Gamepad, 4)]
    [InlineData(CharacterClass.Duelist, PlayerInputPoe2.Wasd, 40)]
    public void A_held_weapon_strike_at_nothing_steps_on_with_every_swing(CharacterClass of, byte device, byte aim)
    {
        if (!Ready || !HasGlidingClips) return;
        var row = Poe2Classes.Of(of);
        var weapon = Poe2Items.StartingWeapon(PresetWorldPoe2.Items, row.Index);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 50, ClassRow: row.Index,
            Skills: Poe2StartingSkills.For(row, weapon, gems: PresetWorldPoe2.Gems)), objectType: row.ObjectType, itemTypes: PresetWorldPoe2.Items,
            weapon: weapon, gemTable: PresetWorldPoe2.Gems) { ClientDevice = device, WaitForClient = false, PlayerClips = PresetWorldPoe2.Clips };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Handle([0, 0x62, 0, 1], 0);
        s.Tick(0.1);
        uint skill = Poe2StartingSkills.WeaponAttackId;
        s.Handle([0x01, 0xa5, 0, (byte)(skill >> 24), (byte)(skill >> 16), (byte)(skill >> 8), (byte)skill, 4, 0,
            device == PlayerInputPoe2.Gamepad ? (byte)1 : (byte)0xff, 0, 0, 0, 0, aim, 0, 0, 0, 0], 1);
        var cells = new List<int> { 200 };
        for (int i = 1; i <= 400; i++)
            if (s.Tick(1 + i / 100.0).Any(m => m[0] == 0x01 && m[1] == 0xc8)) cells.Add(s.Walk.Cell(1 + i / 100.0).X);
        Assert.InRange(cells.Count, 5, 9);
        Assert.All(cells.Zip(cells.Skip(1)), c => Assert.InRange(c.Second - c.First, 12, 18));
    }

    static bool HasGlidingClips => Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py");

    // Filmed on 2026-12-27: 8 uses of 8 at a place 48 cells away ended one step behind where he had walked to.
    [Fact]
    public void Rapid_Assault_makes_no_second_step_at_the_ground()
    {
        if (!Ready || !HasEnds) return;
        const string id = "RapidAssaultPlayer";
        InstanceSessionPoe2 on = Fight(id, 1, true), off = Fight(id, 1, false);
        Assert.Equal(2, Movement(on, id)!.Value.Moves.Count(m => m.End == Poe2PlayerClips.MoveEnd.Step));
        Assert.InRange(After(on, null, 48).X - After(off, null, 48).X, StepOf(on) - 1.5, StepOf(on) + 1.5);
    }

    // Filmed on 2026-12-27 with a monster 45 cells away: he goes back at once from where he stands.
    [Theory]
    [InlineData("WingBlastPlayer")]
    [InlineData("WolfCrossSlashPlayer")]
    [InlineData("DisengagePlayer")]
    public void An_attack_that_goes_back_walks_up_to_nobody_first(string id)
    {
        if (!Ready || !HasEnds || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        InstanceSessionPoe2 s = Fight(id, 1, true, Still(245, 200));
        int most = 200;
        var c = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), c.X, c.Y), 1);
        s.Handle(Release, 1.02);
        for (double t = 1.03; t < 5; t += 0.01) { s.Tick(t); most = Math.Max(most, s.PlayerCellAt(t).X); }
        Assert.Equal(200, most);
        Assert.InRange(s.PlayerCellAt(5).X, 140, 185);
    }

    // Filmed on 2026-12-27: five uses, at the ground 61 cells away and at monsters 11 and 45 away, and he never left his cell.
    [Theory]
    [InlineData(null)]
    [InlineData(11)]
    [InlineData(45)]
    public void Wave_of_Frost_leaves_him_where_he_stands(int? away)
    {
        if (!Ready) return;
        InstanceSessionPoe2 s = Fight("WaveOfFrostPlayer", 1, true, Still(200 + (away ?? 150), 200));
        s.Handle(away is { } cells ? PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 200 + cells, 200) : PresetWorldPoe2.UseAt(Skill, 61, 0), 1);
        s.Handle(Release, 1.02);
        Assert.NotNull(s.LastPlayerAction);
        for (double t = 1.03; t < 5; t += 0.01) { s.Tick(t); Assert.Equal((200, 200), s.PlayerCellAt(t)); }
    }

    // Filmed on 2026-12-27: 17 cells at a place 45 away, there at the contact, and then no further.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rake_dashes_17_cells_at_the_ground(int level)
    {
        if (!Ready || !HasEnds) return;
        var s = Fight(Rake, level, true);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 45, 0), 1);
        s.Handle(Release, 1.02);
        double seconds = s.LastPlayerAction!.Value.Seconds, there = 0;
        for (double t = 1.03; t < 4; t += 0.01) { s.Tick(t); if (there == 0 && s.PlayerCellAt(t).X >= 216) there = t - 1; }
        Assert.InRange(s.PlayerCellAt(4).X, 216, 218);
        Assert.InRange(there / seconds, 0.3, 0.75);
    }

    // Filmed on 2026-12-27: aimed 61 cells away he walks into reach before he whirls.
    [Fact]
    public void Whirling_Blades_walks_into_reach_first()
    {
        if (!Ready) return;
        InstanceSessionPoe2 off = Fight("WhirlingBladesPlayer", 1, false);
        Assert.InRange(260 - After(off, null, 60).X, Reach(off) - 1.5, Reach(off) + 1.5);
    }

    // Filmed on 2026-12-27: let go at once at a place 52 cells away, he went 75, its dash range.
    [Fact]
    public void Gathering_Storm_dashes_past_the_place_aimed_at()
    {
        if (!Ready) return;
        Assert.InRange(After(Fight("GatheringStormPlayer", 1, false), null, 30).X, 274, 276);
    }

    // The real client crossed those 75 cells in the last 0.2 s before the blow (2026-12-27), so he is seen on the way.
    [Fact]
    public void Gathering_Storm_crosses_its_dash()
    {
        if (!Ready || !HasEnds) return;
        var s = Fight("GatheringStormPlayer", 1, true);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 40, 0), 1);
        s.Handle(Release, 1.02);
        int last = 200, most = 0, between = 0;
        for (double t = 1.03; t < 4; t += 0.01)
        {
            s.Tick(t);
            int x = s.PlayerCellAt(t).X;
            most = Math.Max(most, x - last);
            if (x is > 215 and < 260) between++;
            last = x;
        }
        Assert.True(last > 265);
        Assert.InRange(most, 1, 12);
        Assert.InRange(between, 5, 40);
    }

    // The curve of a slam's glide begins at the speed of the walk he comes out of, so it takes him further than from a stand.
    [Theory]
    [InlineData("RollingSlamPlayer")]
    [InlineData("FallingThunderPlayer")]
    public void Out_of_a_walk_a_slam_glides_further(string id)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        double Way(int aimed) => After(Fight(id, 1, true), null, aimed).X - After(Fight(id, 1, false), null, aimed).X;
        double stood = Way(10), walked = Way(80);
        output.WriteLine($"{id}: {stood} cells from a stand, {walked} out of a walk");
        Assert.InRange(walked, stood + 3, stood + 20);
    }

    // The client reads the slam's place from the cell he stands on at the contact (0x1420fe960): with the clip's glide the farthest monster it strikes is
    // farther by what the glide has carried him until then. Each stands alone, beyond the glide's end, so that no body is in his way.
    [Theory]
    [InlineData("SunderPlayer")]
    [InlineData("FallingThunderPlayer")]
    public void A_slam_strikes_from_where_the_clip_has_carried_him(string id)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        int Farthest(bool glides)
        {
            int far = 0;
            for (int x = 230; x <= 330; x += 2)
            {
                var s = Fight(id, 1, glides, Still(x, 200));
                int whole = s.MonsterLife(0);
                After(s, null, 10, until: 5);
                if (s.MonsterLife(0) < whole) far = x;
            }
            return far;
        }
        var (stood, carried) = (Farthest(false), Farthest(true));
        output.WriteLine($"{id}: strikes as far as {stood - 200} cells from a stand, {carried - 200} with its glide");
        Assert.True(stood > 0, "it struck nobody");
        Assert.InRange(carried - stood, 4, 22);
    }

    // Filmed on 2026-12-27: Molten Blast and Sand Scour went on evenly until their action's end (within 0.5 and 1.7 cells), where the clip's curve would have
    // had them there after half to two thirds of it.
    [Theory]
    [InlineData("MoltenBlastPlayer")]
    [InlineData("ChannelledSandScourPlayer")]
    public void A_glide_whose_curve_ends_early_goes_on_to_the_actions_end(string id)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py")) return;
        var s = Fight(id, 1, true);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 20, 0), 1);
        s.Handle(Release, 1.02);
        List<(double At, double Gone)> way = [];
        for (double t = 1.03; t < 5; t += 0.01) { s.Tick(t); way.Add((t, Math.Abs(s.PlayerCellAt(t).X - 200))); }
        double all = way[^1].Gone, ends = way.First(w => w.Gone >= all).At - 1;
        Assert.True(all > 6, $"{all} cells");
        output.WriteLine($"{id}: {all} cells in {ends:0.00} s");
        // Evenly, or by the course of the clip's root where the data has it: then a longer slow end, and more than half the way in half the time.
        bool course = PresetWorldPoe2.Clips.HasCourses;
        Assert.InRange(way.First(w => w.At - 1 >= ends / 2).Gone / all, course ? 0.45 : 0.38, course ? 0.8 : 0.62);
        Assert.True(ends > 0.5, $"{ends} s");
    }

    [Fact]
    public void A_glide_follows_the_course_of_its_clips_root()
    {
        double[] slowThenFast = [0, 0.1, 0.5, 0.45, 1];     // it turns back for a moment: he waits
        Assert.Equal(0.05, Poe2MoveEnd.Course(slowThenFast, 0.125), 9);
        Assert.Equal(0.3, Poe2MoveEnd.Course(slowThenFast, 0.375), 9);
        Assert.Equal(0.5, Poe2MoveEnd.Course(slowThenFast, 0.7), 9);
        Assert.Equal(1, Poe2MoveEnd.Course(slowThenFast, 1), 9);
        Assert.Equal(0, Poe2MoveEnd.Course(slowThenFast, 0), 9);
    }

    [Fact]
    public void The_weight_of_a_curve_is_its_area()
    {
        Assert.Equal(0.5, Poe2MoveEnd.Weight([(0, 1), (1, 0)], 1), 9);
        Assert.Equal(0.375, Poe2MoveEnd.Weight([(0, 1), (1, 0)], 0.5), 9);
        Assert.Equal(0.25, Poe2MoveEnd.Weight([(0, 1), (0.5, 0), (1, 0)], 1), 9);
        Assert.Equal(0, Poe2MoveEnd.Weight([], 1), 9);
    }

    // Rake's 80 units: not through a wall, and not into a monster that stands before him.
    [Fact]
    public void Walls_and_monsters_stop_the_way()
    {
        if (!Ready || !HasEnds) return;
        int free = After(Fight(Rake, 1, true), null, 5).X - After(Fight(Rake, 1, false), null, 5).X;
        Assert.InRange(free, 6, 8);
        var before = Fight(Rake, 1, true, Still(206, 200));
        int apart = Poe2ClientReach.Player.Size + ((Poe2ClientReach.Body)Call(before, "MonsterBody", 0)!).Size;   // the nearest cell that is not in its body
        Assert.Equal(Math.Max(200, 206 - apart), After(before, null, 5).X);
        var behind = Fight(Snipe, 1, true, Still(194, 200));
        Assert.Equal(Math.Min(200, 194 + apart), After(behind, null, 60, held: 8, until: 9).X);
    }

    // It lands as far before the strike as its clip's contact is ahead of it, 206 units, and the clip then runs on 149.8. The real client, whose strike
    // reaches 56 cells, stood 50.9 from its start in the end (2026-12-27).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Vaulting_Impact_runs_on_after_its_landing(int level)
    {
        if (!Ready || !HasEnds) return;
        var s = Fight(Vault, level, true);
        double lands = 230 - 206 / UnitsPerCell;
        Assert.InRange(After(s, null, 30).X - lands, 149.792 / UnitsPerCell - 1.5, 149.792 / UnitsPerCell + 1.5);
        Assert.InRange(After(Fight(Vault, level, false), null, 30).X, lands - 1, lands + 1);
    }

    // A new use ends the movement of the last one's clip where it is.
    [Fact]
    public void A_new_use_ends_the_way()
    {
        if (!Ready || !HasEnds) return;
        var s = InFight([Snipe, "EscapeShotPlayer"], 1, 1);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 60, 0), 1);
        for (double t = 1.01; t < 1.5; t += 0.01) s.Tick(t);
        int then = s.PlayerCellAt(1.5).X;
        Call(s, "CancelAttack", 1.5, true);
        s.Handle(Release, 1.5);
        for (double t = 1.5; t < 5; t += 0.01) s.Tick(t);
        Assert.Equal(then, s.PlayerCellAt(5).X);
    }

    [Fact]
    public void The_step_is_three_quarters_of_the_reach_short_of_the_target()
    {
        Assert.Equal(0, Poe2MoveEnd.Step(14, 11, 10, 3));
        Assert.Equal(15 - 0.75 * 14, Poe2MoveEnd.Step(15, 11, 10, 3), 9);
        Assert.Equal(10, Poe2MoveEnd.Step(24, 11, 10, 3), 9);
        Assert.Equal(0, Poe2MoveEnd.Step(24, 11, 0, 3));
    }
}
