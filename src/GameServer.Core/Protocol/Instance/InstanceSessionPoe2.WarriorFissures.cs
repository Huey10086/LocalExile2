using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The fissures of Earthshatter and Volcanic Fissure (1.0, build 27491293; the client's actions SpikeSlam, vtable 0x1438f28e8, and
/// VolcanicSlam, 0x1438552e0, both on the mover 0x141edab90).
/// <list type="bullet">
/// <item>The head runs 150 cells a second (0x141edc720, with <c>volcanic_fissure_speed_+%</c>) and hits what it passes, each once.</item>
/// <item>Earthshatter's runs from the impact to the aimed place (0x141e7ddd0); where it ends a pillar stands. "Warcries performed near
/// the Earthen pillar will cause it to shatter": the further set round it. Its aftershocks are the pillar's too: 0x141e7f090 asks for them
/// where the pillar stands, with the further set and its radius, once the pillar is up; the pillar stays.</item>
/// <item>Volcanic Fissure's runs up to 40 cells on from the aimed place, no longer than 80 times the area (0x141fe7230). Its branches
/// leave it at k / (n + 1) of its length, give or take <see cref="BranchVariancePercent"/>, by 40 to 80 degrees to alternating sides
/// (0x141c24d50, rolled from the action's sequence as the client rolls them) and are as long as it (0x141c245e0). They are the skill's
/// own number_of_branching_fissures and one for every whole 100 of surpassing_chance_%_for_fissures_to_branch, one more by the rest
/// (0x141c24a77, the second roll after the one for a further fissure); so Earthshatter's and Earthrend's can branch too.</item>
/// <item>The chances for an additional fissure (0x141c248b0, asked by both: <see cref="FissureCount"/>) open further ones from the impact, 30
/// degrees apart to either side in turn and 1 to 10 cells longer. Each is an action of its own (vtable +0x780) with its own branches, and each
/// end, a branch's too, raises a pillar that asks for the aftershocks (0x141e7f090). Inferred: each further fissure hits on its own, and
/// the use's aftershocks are those of every pillar.</item>
/// <item>The Molten Fissures and the pillars that may stand are the skill's own number and what adds to its limit (fissure_skills_limit_+,
/// 0x14275dabc), twice that with skill_has_double_limit (0x1427fa730, 0x142760f10).</item>
/// <item>Molten Fissures (KeywordPopups): "Hitting a Molten Fissure with a Slam other than another Molten Fissure causes an Aftershock to
/// propagate along its length, dealing the Fissure's damage again to enemies standing on it. This Aftershock will also spread to
/// other intersecting Molten Fissures. Each Molten Fissure can Aftershock no more than once every 0.5 seconds."</item>
/// <item>The reach to either side is the set's radius ("Deals damage along the fissure's path and in a 1 metre radius"). Volcanic Fissure
/// has none: 10 times the area (the only width the client's mover has, inferred). Inferred too:
/// the lines are straight (the client's waver a little); such an aftershock runs as fast as the fissure; a use's branches count
/// as one fissure with it; "near" the pillar is within the warcry's area; a pillar counts for the quality while it stands.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Earthshatter = "EarthshatterPlayer", VolcanicFissure = "VolcanicFissurePlayer";

    /// <summary>How fast a fissure runs (cells a second), how far beyond the aim and how far in all Volcanic Fissure's goes.</summary>
    public const double FissureCellsPerSecond = 150, FissureBeyondCells = 40, FissureLengthCells = 80, FissureHalfWidth = 10;

    /// <summary>Character.ot's branching_fissure_placement_along_main_fissure_variance_%, _min_branch_angle and _max_branch_angle.</summary>
    public const int BranchVariancePercent = 5, BranchMinAngle = 40, BranchMaxAngle = 80;

    /// <summary>KeywordPopups MoltenFissure: how often one can aftershock.</summary>
    public const double MoltenAftershockSeconds = 0.5;

    // How far a fissure of the set reaches to either side, in cells.
    private static double FissureReach(AttackUse use, int set) =>
        AreaCells(use.Value(set, "active_skill_base_area_of_effect_radius") is > 0 and var own ? own : FissureHalfWidth) * use.Modifiers.RadiusMultiplier;

    // One use's fissure: its lines, and until when it stays.
    internal sealed class FissureOf(AttackUse use, double until)
    {
        public readonly AttackUse Use = use;
        public double Until = until;
        public double Ready = double.NegativeInfinity;
        public double Since;               // when it was made, and its next own aftershock (InstanceSessionPoe2.LateNodes.cs)
        public double? Next;
        public int Set { get; init; }      // whose damage it deals
        public double? Way { get; init; }  // the direction it took from the player (Fury of the Mountain)
        public readonly List<FissureLine> Lines = [];
    }

    // A line something runs along, from Origin (cells from its start) to both ends.
    internal sealed record FissureLine(double X, double Y, double Ux, double Uy, double Length)
    {
        public (int X, int Y) At(double cells) => ((int)Math.Round(X + Ux * cells), (int)Math.Round(Y + Uy * cells));
    }

    private sealed class FissureRun(FissureOf of, FissureLine line, AttackUse use, HashSet<int> struck, double start)
    {
        public readonly FissureOf Of = of;
        public readonly FissureLine Line = line;
        public readonly AttackUse Use = use;
        public readonly HashSet<int> Struck = struck;
        public double Start = start;
        public double Origin, Passed = -1;
        public bool Aftershock;
        public int After { get; init; }     // the aftershocks of the pillar at its end
        public List<(double Share, double Angle)> Branches = [];
    }

    private readonly List<FissureRun> _fissureRuns = [];
    internal readonly List<FissureOf> _moltenFissures = [];
    internal readonly List<(AttackUse Use, (int X, int Y) At, double Until)> _pillars = [];

    /// <summary>The Molten Fissures and the Earthen pillars that stand.</summary>
    public int MoltenFissures(double now) => _moltenFissures.Count(f => now < f.Until);
    public int EarthenPillars(double now) => _pillars.Count(p => now < p.Until);

    /// <summary>Where the branches leave a fissure (share of its length) and by which angle (radians), as the client rolls them.</summary>
    internal static List<(double Share, double Angle)> FissureBranches(int count, uint sequence, uint caster)
    {
        var branches = new List<(double, double)>();
        count = Math.Min(count, 20);
        if (count <= 0) return branches;
        bool turned = new Poe2TinyMt(sequence, 0, caster, 0, 0, 0, 0, 0).Range(0, 1) != 0;
        for (int k = 1; k <= count; k++)
        {
            var roll = new Poe2TinyMt(sequence, 0, caster, (uint)k, 0, 0, 0, 0);
            double share = (100 / (count + 1) * k + roll.Range(-BranchVariancePercent, BranchVariancePercent)) / 100.0;
            double angle = roll.Range(BranchMinAngle, BranchMaxAngle) * Math.PI / 180;
            branches.Add((share, k % 2 == 1 != turned ? -angle : angle));
        }
        return branches;
    }

    /// <summary>How many branches a use's fissure has: its own, and those of the surpassing chance.</summary>
    internal static int BranchCount(int own, int chance, uint sequence, uint caster)
    {
        if (chance <= 0) return own;
        var mt = new Poe2TinyMt(sequence, 0, caster, 0, 0, 0, 0, 0);
        mt.Range(0, 99);        // the roll for a further fissure comes first, whatever its chance
        return own + chance / 100 + (chance % 100 > mt.Range(0, 99) ? 1 : 0);
    }

    private List<(double Share, double Angle)> BranchesOf(AttackUse use) => FissureBranches(BranchCount(use.Value(0, "number_of_branching_fissures") + OvergrownBranches(use),
        use.Value(0, Poe2PassiveStats.FissureBranch) + use.Modifiers.Stat(Poe2PassiveStats.FissureBranch), use.Sequence, PlayerId), use.Sequence, PlayerId);

    // How many of a skill's fissures or pillars may stand.
    private static int StandingLimit(AttackUse use, int own) =>
        Math.Max(1, own + use.Modifiers.LimitAdded) * (use.Modifiers.Stat("skill_has_double_limit") != 0 ? 2 : 1);

    // A slam that sends a fissure out from where it strikes the ground.
    private bool AddFissures(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double reach, double contact)
    {
        if (!HitDebuffs || use.Gem.Effect.Id is not (Earthshatter or VolcanicFissure)) return false;
        bool molten = use.Gem.Effect.Id == VolcanicFissure;
        double far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), grows = use.Modifiers.RadiusMultiplier;
        var (ux, uy) = far > 0 ? (aim.X / far, aim.Y / far) : (1.0, 0.0);
        // The first to the aim, the further ones from the same place, turned to its sides.
        double Runs(double cells) => molten ? Math.Min(cells + FissureBeyondCells, FissureLengthCells * grows) : cells;
        List<(double Ux, double Uy, double Length)> Ways(double length) => FissureTurns(use).Prepend((Turn: 0, Further: 0)).Select(w => (Ux: ux * Math.Cos(w.Turn) - uy * Math.Sin(w.Turn),
            Uy: ux * Math.Sin(w.Turn) + uy * Math.Cos(w.Turn), Length: Runs(length + w.Further))).ToList();
        Schedule(contact, t =>
        {
            double more = 1 + use.Value(0, "earthshatter_damage_+%_final_per_spike") * EarthenPillars(t) / 100.0;
            var branches = BranchesOf(use);
            int aftershocks = Aftershocks(use.Modifiers.Stat("slam_aftershock_chance_%") + use.Value(0, "slam_aftershock_chance_%") + EmpoweredAftershock(use), use.Sequence, PlayerId) + use.Aftershocks.Count;
            double delay = (use.Value(0, "aftershock_delay_ms") is > 0 and var own ? own : AftershockDelayMs) / 1000.0;
            double again = Math.Max(0, 1 + use.Value(0, "active_skill_aftershock_damage_+%_final") / 100.0) * (1 + use.Aftershocks.More / 100.0);
            // From where the clip has carried him by now, still to the aimed place (0x141e7ddd0, 0x141fe7030).
            // An ancestor's stay where it strikes (InstanceSessionPoe2.MetaTotems.cs).
            var stands = use.Actor is null ? Walk.Cell(t) : from;
            double left = far - ((stands.X - from.X) * ux + (stands.Y - from.Y) * uy);
            var start = (X: stands.X + ux * reach, Y: stands.Y + uy * reach);
            foreach (var way in Ways(Math.Max(0, Math.Min(left, MaximumAction(use)) - reach)))
            {
                var line = OpenLine(start.X, start.Y, way.Ux, way.Uy, way.Length);
                var of = new FissureOf(use, t + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier) { Since = t };
                _fissureRuns.Add(new(of, line, Stronger(use, more), [], t) { Branches = [.. branches], After = molten ? 0 : aftershocks });
                for (int n = molten ? aftershocks : 0; n > 0; n--)
                    _fissureRuns.Add(new(of, line, Stronger(use, more * again), [], t + n * delay) { Branches = [.. branches], Aftershock = true });
                if (molten) AddMolten(of, StandingLimit(use, use.Value(0, "volcanic_fissure_base_maximum_number_of_fissures")), t);
            }
            if (!molten) SlamFissures(use, ((int)Math.Round(start.X), (int)Math.Round(start.Y)), FissureReach(use, 0), t);
            return FissuresTick(t);
        }, cancellable: true);
        return true;
    }

    // One more Molten Fissure; the skill's oldest goes when it has as many as it may.
    private void AddMolten(FissureOf of, int limit, double now)
    {
        _moltenFissures.RemoveAll(f => now >= f.Until);
        while (_moltenFissures.Count(f => f.Use.SkillId == of.Use.SkillId) >= Math.Max(1, limit)) _moltenFissures.RemoveAt(_moltenFissures.FindIndex(f => f.Use.SkillId == of.Use.SkillId));
        of.Since = now;
        _moltenFissures.Add(of);
    }

    private static AttackUse Stronger(AttackUse use, double more) => more == 1 ? use : Weaker(use, more) with { More = use.More * more };

    // A line from a place on, as far as no wall stands in its way.
    private FissureLine OpenLine(double x, double y, double ux, double uy, double length)
    {
        var line = new FissureLine(x, y, ux, uy, length);
        return LineBlockedAt(line.At(0), line.At(length)) is { } wall ? line with { Length = Distance(line.At(0), wall) } : line;
    }

    private List<byte[]> FissuresTick(double now)
    {
        var sent = new List<byte[]>();
        MoltenAftershocksTick(now);
        for (int k = 0; k < _fissureRuns.Count; k++)        // a branch that starts joins the end
        {
            var run = _fissureRuns[k];
            if (now < run.Start) continue;
            double speed = FissureCellsPerSecond * (100 + run.Use.Value(0, "volcanic_fissure_speed_+%")) / 100, head = (now - run.Start) * speed;
            var line = run.Line;
            if (run.Passed < 0 && !run.Of.Lines.Contains(line)) run.Of.Lines.Add(line);
            double half = FissureReach(run.Use, run.Of.Set) + AreaSlack;
            bool Under((int X, int Y) cell, double size)
            {
                double along = (cell.X - line.X) * line.Ux + (cell.Y - line.Y) * line.Uy;
                double way = Math.Abs(Math.Clamp(along, 0, line.Length) - run.Origin);
                return way > run.Passed && way <= head && FromLine(cell, line.At(0), line.At(line.Length)) <= half + size;
            }
            var (min, max) = run.Use.Damage(run.Of.Set);
            for (int i = 0; i < _monsters.Count; i++)
                if (_monsterLife[i] > 0 && Under(MonsterCell(i, now), MonsterBody(i).TargetingSize) && run.Struck.Add(i))
                    sent.AddRange(HitMonster(i, min, max, 0, line.At(run.Origin), melee: !run.Aftershock, now, run.Use, run.Of.Set));
            sent.AddRange(HitStanding(run.Use, run.Of.Set, min, max, line.At(run.Origin), Under, projectile: false, now));
            foreach (var (share, angle) in run.Branches.Where(b => b.Share * line.Length <= head).ToList())
            {
                run.Branches.Remove((share, angle));
                var (ux, uy) = (line.Ux * Math.Cos(angle) - line.Uy * Math.Sin(angle), line.Ux * Math.Sin(angle) + line.Uy * Math.Cos(angle));
                double at = share * line.Length;
                var branch = OpenLine(line.X + line.Ux * at, line.Y + line.Uy * at, ux, uy, line.Length * Math.Max(0, 100 + run.Use.Value(0, "branching_fissure_area_of_effect_+%_final")) / 100);
                _fissureRuns.Add(new(run.Of, branch, run.Use, run.Struck, run.Start + at / speed) { Aftershock = run.Aftershock, After = run.After });
            }
            run.Passed = head;
            if (head < Math.Max(run.Origin, line.Length - run.Origin)) continue;
            _fissureRuns.RemoveAt(k--);
            sent.AddRange(FissureEnds(run, now));
            if (!run.Aftershock && run.Of.Use.Gem.Effect.Id == Earthshatter) RaisePillar(run, line.At(line.Length), now);
        }
        return sent;
    }

    // ---- Earthshatter's pillar ----

    private void RaisePillar(FissureRun run, (int X, int Y) at, double now)
    {
        _pillars.RemoveAll(p => now >= p.Until);
        int limit = StandingLimit(run.Of.Use, run.Of.Use.Value(0, "spike_slam_max_spikes"));
        while (_pillars.Count >= limit) _pillars.RemoveAt(0);
        _pillars.Add((run.Of.Use, at, run.Of.Until));
        double Again() => (run.Of.Use.Value(1, "aftershock_delay_ms") is > 0 and var own ? own : AftershockDelayMs) / 1000.0;
        // For the lab's reading tool: the slam's contact, when its pillar stood, and when it strikes again (aftershock n at raised + n * every).
        MonsterTrace?.Invoke(FormattableString.Invariant(
            $"lab-pillar {at.X},{at.Y} raised {now:0.000} slam {run.Of.Since:0.000} use {run.Of.Use.Sequence} aftershocks {run.After} every {Again():0.000}"));
        if (run.After == 0) return;
        var use = Stronger(run.Of.Use, 1 + run.Of.Use.Value(1, "earthshatter_damage_+%_final_per_spike") * _pillars.Count / 100.0);
        var (min, max) = use.Damage(1);
        double delay = Again();
        for (int n = 1; n <= run.After; n++)
            ScheduleAftershock(use, new SkillHit(now, at, null, SetRadius(use, 1) + AreaSlack, Single: false, min, max, 0, null, 0, Set: 1), at, now + n * delay);
    }

    /// <summary>A pillar bursts 50 ms after it was triggered, give or take 10 ms (0x141e7fad7, 0x141e7eb76; the mean here). A cry triggers those near it at
    /// its contact (0x141d9ac48). A pillar triggers its neighbours (0x141e7ec26) only for a skill whose behaviour variation is 0 (0x141e7faeb reads
    /// skill_behaviour_variation); Earthshatter's is 1, and no other skill of the data has this action.</summary>
    public const double PillarBurstSeconds = 0.05;

    // A warcry shatters the pillars near it, no others.
    private void ShatterPillars((int X, int Y) from, double radius, double now)
    {
        _pillars.RemoveAll(p => now >= p.Until);
        int standing = _pillars.Count;
        var triggered = _pillars.Where(p => Distance(p.At, from) <= radius).ToList();
        _pillars.RemoveAll(triggered.Contains);
        foreach (var pillar in triggered)
        {
            MonsterTrace?.Invoke(FormattableString.Invariant(
                $"lab-pillar {pillar.At.X},{pillar.At.Y} shattered {now:0.000} bursts {now + PillarBurstSeconds:0.000} by cry use {pillar.Use.Sequence}"));
            var use = Stronger(pillar.Use, 1 + pillar.Use.Value(1, "earthshatter_damage_+%_final_per_spike") * standing / 100.0);
            Schedule(now + PillarBurstSeconds, t => AttackArea(use, 1, pillar.At, SetRadius(use, 1), t).Concat(HatchStones(use.SkillId, pillar.At, t)));
        }
    }

    // ---- the aftershock of a Molten Fissure ----

    // A slam that is no Molten Fissure itself hit the ground.
    private void SlamFissures(AttackUse slam, (int X, int Y) centre, double radius, double now)
    {
        if (slam.Gem.Effect.Id != VolcanicFissure) ShakeFissures(centre, radius, now);
    }

    // The Molten Fissures in an area aftershock from the place nearest to its centre.
    private void ShakeFissures((int X, int Y) centre, double radius, double now)
    {
        _moltenFissures.RemoveAll(f => now >= f.Until);
        var hit = _moltenFissures.Where(f => now >= f.Ready).SelectMany(f => f.Lines.Select(l => (Of: f, Line: l)))
            .Where(x => FromLine(centre, x.Line.At(0), x.Line.At(x.Line.Length)) <= radius + FissureReach(x.Of.Use, x.Of.Set))
            .Select(x => (x.Of, x.Line, Origin: Math.Clamp((centre.X - x.Line.X) * x.Line.Ux + (centre.Y - x.Line.Y) * x.Line.Uy, 0, x.Line.Length)));
        Propagate([.. hit], now);
    }

    // From where it was struck along each line, and on to the ones that cross it.
    private void Propagate(IReadOnlyList<(FissureOf Of, FissureLine Line, double Origin)> hit, double now)
    {
        var next = new PriorityQueue<(FissureOf Of, FissureLine Line, double Origin), double>(hit.Select(x => (x, now)));
        var (done, struck) = (new HashSet<FissureLine>(ReferenceEqualityComparer.Instance), new Dictionary<FissureOf, HashSet<int>>());
        var open = _moltenFissures.Where(f => now >= f.Ready && now < f.Until).ToList();
        while (next.TryDequeue(out var x, out double at))
        {
            if (!done.Add(x.Line)) continue;
            if (!struck.TryGetValue(x.Of, out var once)) struck[x.Of] = once = [];
            x.Of.Ready = now + MoltenAftershockSeconds;
            double more = Math.Max(0, 1 + x.Of.Use.Value(x.Of.Set, "active_skill_aftershock_damage_+%_final") / 100.0);
            _fissureRuns.Add(new(x.Of, x.Line, Stronger(x.Of.Use, more), once, at) { Origin = x.Origin, Aftershock = true });
            foreach (var other in open)
                foreach (var line in other.Lines)
                    if (!done.Contains(line) && Crossing(x.Line, line) is var (mine, its))
                        next.Enqueue((other, line, its), at + Math.Abs(mine - x.Origin) / FissureCellsPerSecond);
        }
    }

    // How far along each of two lines they cross, null when they do not.
    private static (double A, double B)? Crossing(FissureLine a, FissureLine b)
    {
        double cross = a.Ux * b.Uy - a.Uy * b.Ux;
        if (Math.Abs(cross) < 1e-9) return null;
        double dx = b.X - a.X, dy = b.Y - a.Y, s = (dx * b.Uy - dy * b.Ux) / cross, t = (dx * a.Uy - dy * a.Ux) / cross;
        return s >= -1 && s <= a.Length + 1 && t >= -1 && t <= b.Length + 1 ? (Math.Clamp(s, 0, a.Length), Math.Clamp(t, 0, b.Length)) : null;
    }
}
