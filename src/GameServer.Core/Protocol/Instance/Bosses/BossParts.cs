using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// One part of a boss's move: a skill of its own (a GrantedEffects Id without an animation key) that the move's clip sets off at a
/// named event. The client's data names no such link; the event's name and the part's say it ("dash_stab" and ...DashStab,
/// "geotrigger1" and ...TriggerGA1), so a pairing is inferred, its time and its shape are not.
/// </summary>
/// <param name="Effect">The part.</param>
/// <param name="Event">The clip's event that sets it off, at each of its times.</param>
public sealed record BossPartPoe2(string Effect, string? Event = null)
{
    /// <summary>Its times (seconds from the action's start at the clip's own rate) when the caller knows the clip; else
    /// <see cref="Event"/>'s in the clip of the boss's creation stance.</summary>
    public IReadOnlyList<double>? Seconds { get; init; }

    /// <summary>Where on the boss each of the times is, for a shape that starts at the event (origin 3); null: where the clip has
    /// <see cref="Event"/> (with <see cref="BossPartsPoe2.EventPlaces"/>), else the boss's own cell.</summary>
    public IReadOnlyList<StrikePlace?>? Places { get; init; }

    /// <summary>What it deals; null: the boss's attack hit times the part's own BaseMultiplier.</summary>
    public Func<BossContextPoe2, (int Min, int Max)?>? Damage { get; init; }

    /// <summary>The skill whose damage types and block rule its hit has when that is not the part's own.</summary>
    public string? Rule { get; init; }

    /// <summary>The part goes where something the clip made before stands: the event that made it (seconds, as <see cref="Seconds"/>) and, when the clip
    /// says so, where on the boss; without a place it was made at the player. Null: aimed when the part goes off.</summary>
    public (double Seconds, StrikePlace? Place)? Aimed { get; init; }

    /// <summary>All the times of the part together hit a player once in so many seconds at most; 0: each of them hits.</summary>
    public double GapSeconds { get; init; }

    /// <summary>The art of the blow is the part's own, not the clip's: it is sent with <c>Game_POE2_BOSS_SHOWN_PARTS=1</c> too.</summary>
    public bool Drawn { get; init; }

    /// <summary>It strikes along the way the move itself was aimed, not at where she is when it goes off (a blow behind him, one at the end of a leap past her).</summary>
    public bool AlongMove { get; init; }

    /// <summary>The event as S→C 0x1fa names it, by which the client places the part's art; null: a plain 0x1f9.</summary>
    public ClipEventPoe2? Told { get; init; }

    /// <summary>The cell told with <see cref="Told"/> is his own, not the event's place.</summary>
    public bool ToldAtSelf { get; init; }

    /// <summary>A projectile's or shell's area without a shape of its own (cells).</summary>
    public double RadiusCells { get; init; } = 2.5;
}

/// <summary>
/// The moves whose damage is dealt by several parts (<see cref="BossPartPoe2"/>): each at its event, in its own shape
/// (<see cref="BossContextPoe2.HitGeometry"/>), with its own damage, types and block rule, sent to the client as a triggered action
/// of the boss (S→C 0x1f9, as Beira's parts), which draws it. A part that is a GeometryTrigger places its own part at its points.
/// Off unless <c>Game_POE2_BOSS_PARTS=1</c>: the blows of <see cref="Striking"/> (Jamanra's) would be sent besides the clip that shows them.
/// </summary>
public static class BossPartsPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_PARTS") == "1";

    /// <summary>Whether a part whose shape starts at its event does so where the clip has that (env <c>Game_POE2_PART_PLACES</c>, on unless "0").</summary>
    public static bool EventPlaces { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PART_PLACES") != "0";

    /// <summary>Whether such a part's 0x1f9 names that place as the action's start (flag 0x2000; env <c>Game_POE2_PART_START=1</c>). Off: the client
    /// has not been seen with it.</summary>
    public static bool SendsStart { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PART_START") == "1";

    // A shape with a point at the event of its action.
    static bool StartsAtEvent(Poe2Bosses.Skill skill) => skill is { Trigger: null, GeometryShape.Data: { } g } && (g.Origin == 3 || g.From == 3 || g.To == 3);

    /// <summary>The move with its parts; the move as it was with the switch off, and in a fight whose data has none of them.</summary>
    public static BossMovePoe2 WithParts(this BossMovePoe2 m, params IReadOnlyList<BossPartPoe2> parts) => !Enabled || parts.Count == 0 ? m : m with
    {
        // The damage is the parts' own (none of the boss's attack multiplied for the whole move).
        Shape = BossShape.Nothing, HitPerContact = false,
        Use = (b, cast) => Play(b, cast, parts) ? [] : Act1BossScripts.AsBefore(b, cast, m),
    };

    /// <summary>The move with parts that strike whether the switch is on or not: their hits need no message of their own, the clip shows
    /// the blow; with the switch on each is sent as a triggered action besides. Only shapes (a shot or a shell would not be seen).
    /// <paramref name="besides"/>: the move's own hit stays.</summary>
    public static BossMovePoe2 Striking(this BossMovePoe2 m, bool besides, params IReadOnlyList<BossPartPoe2> parts) => m with
    {
        Shape = besides ? m.Shape : BossShape.Nothing, HitPerContact = besides && m.HitPerContact,
        Use = (b, cast) =>
        {
            bool played = Play(b, cast, parts);
            return besides ? m.Use?.Invoke(b, cast) ?? [] : played ? [] : Act1BossScripts.AsBefore(b, cast, m);
        },
    };

    // Schedules every part there is data for; false when there is none.
    static bool Play(BossContextPoe2 b, BossMoveCastPoe2 cast, IReadOnlyList<BossPartPoe2> parts)
    {
        double rate = b.Session.MonsterActionSpeed(b.Index, cast.Start) * b.Session.MonsterAttackSpeed(b.Index, effect: cast.Move.Effect);
        var goesOn = b.Session.StillActs(b.Index, cast.Start);
        bool any = false;
        foreach (var part in parts)
        {
            if (b.SkillData(part.Effect) is not { } skill || !Plays(b, skill) || !Enabled && skill.GeometryShape is null) continue;
            (int X, int Y)? made = null;
            if (part.Aimed is { } aimed)
                b.Schedule(cast.Start + aimed.Seconds / (rate > 0 ? rate : 1), t =>
                {
                    made = aimed.Place is { } spot ? OnBoss(b, b.Cell(t), b.StrikesAt(t), spot) : b.StrikesAt(t);
                    return [];
                });
            double last = double.NegativeInfinity;
            Func<double, bool>? takes = part.GapSeconds > 0 ? t => { if (t - last < part.GapSeconds) return false; last = t; return true; } : null;
            var times = part.Seconds ?? (part.Event is { } name && cast.Move.Effect is { } own ? b.SkillEventSeconds(own, name) : null);
            var spots = part.Places ?? (EventPlaces && StartsAtEvent(skill) && part.Event is { } at && cast.Move.Effect is { } from ? b.SkillEventPlaces(from, at)?.Select(p => b.Session.PartStrikesAt(b.Index, cast.Move, skill, p)).ToList() : null);
            for (int n = 0; n < (times?.Count ?? 0); n++)
            {
                any = true;
                int occurrence = n;
                b.Schedule(cast.Start + times![n] / (rate > 0 ? rate : 1), t => goesOn(t)
                    ? Fire(b, part, skill, occurrence, spots is not null && occurrence < spots.Count ? spots[occurrence] : null, t, part.AlongMove ? Along(b.Cell(t), cast) : made, takes) : []);
            }
        }
        return any;
    }

    static (int X, int Y) Along((int X, int Y) from, BossMoveCastPoe2 cast)
    {
        var to = cast.FacesNow ?? cast.At;
        double dx = to.X - cast.From.X, dy = to.Y - cast.From.Y, length = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
        return ((int)Math.Round(from.X + dx / length * 30), (int)Math.Round(from.Y + dy / length * 30));
    }

    /// <summary>Whether a part that has its event's name is told with it (S→C 0x1fa; env <c>Game_POE2_PART_EVENT</c>, on unless "0": a plain 0x1f9).</summary>
    public static bool TellsEvent { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PART_EVENT") != "0";

    /// <summary>Whether the server can play the part: a shape it tests, a projectile, a shell, or a trigger of one of these.</summary>
    public static bool Plays(BossContextPoe2 b, Poe2Bosses.Skill skill) => skill.Trigger is { } trigger
        ? trigger is { Supported: true, HasPart: true } && b.SkillData(trigger.Effect) is { Trigger: null } inner && Plays(b, inner)
        : skill.GeometryShape is not null || IsShell(skill) || IsShot(skill);

    static bool IsShell(Poe2Bosses.Skill s) => s.Active.Contains("mortar", StringComparison.Ordinal);

    static bool IsShot(Poe2Bosses.Skill s) => s.Active.StartsWith("monster_projectile", StringComparison.Ordinal);

    // A part goes off now. It is aimed at where the player is then (inferred, as Beira's spears: the clips turn the boss to its target between
    // their events); a shape of its own that grows leaves time to walk out of it.
    static IEnumerable<byte[]> Fire(BossContextPoe2 b, BossPartPoe2 part, Poe2Bosses.Skill skill, int occurrence, StrikePlace? place, double now,
        (int X, int Y)? made = null, Func<double, bool>? takes = null)
    {
        var (from, at) = (b.Cell(now), made ?? b.StrikesAt(now));
        // One that starts at its action's target (origin 4) has that where the event is on the boss, when the clip says where (inferred: the
        // Vermin Lord's tail strikes behind him as he turns); else at the player.
        if (made is null && place is { } spot && skill.GeometryShape is { Data.Origin: 4 })
            at = OnBoss(b, from, at, spot);
        if (Poe2BossesLate.AtTarget.Contains(part.Effect)) from = at;
        if (skill.Trigger is not { } trigger) return Strike(b, part, skill, from, at, place, now, takes);
        var inner = b.SkillData(trigger.Effect)!;
        var sent = new List<byte[]>();
        var run = new GeometryTriggerRun(trigger, from, at, (at.X - from.X, at.Y - from.Y), b.Random);
        for (int w = 0; w < trigger.Waves; w++)
        {
            if (trigger.Mode == 3 && w != occurrence) continue;   // a wave a contact
            double wait = trigger.WaveSeconds(w) + trigger.DelayMs / 1000.0;
            foreach (var point in run.Wave(w, q => b.StraightWay(run.Origin, q)))
                if (wait <= 0) sent.AddRange(Strike(b, part, inner, from, point, null, now));
                else b.Schedule(now + wait, t => b.MonsterAlive(b.Index) ? Strike(b, part, inner, b.Cell(t), point, null, t) : []);
        }
        return sent;
    }

    // The cell of a place on the boss's model, as it stands there and faces.
    internal static (int X, int Y) OnBoss(BossContextPoe2 b, (int X, int Y) from, (int X, int Y) to, StrikePlace spot) => Poe2GeometryAttack.ContactCell(from, (to.X - from.X, to.Y - from.Y), spot,
        b.Monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1);

    static List<byte[]> Strike(BossContextPoe2 b, BossPartPoe2 part, Poe2Bosses.Skill skill, (int X, int Y) from, (int X, int Y) at,
        StrikePlace? place, double now, Func<double, bool>? takes = null)
    {
        var damage = part.Damage is { } own ? own(b) : AttackHit(b, skill);
        if (IsShot(skill))
        {
            var (message, sequence) = b.TriggeredAction(skill.Id, at, atPlayer: true);
            if (damage is { } shot) b.HitAs(skill.Id, () => { b.Shoot(skill.Id, at, 80, part.RadiusCells, Poe2Monsters.BaseShotCells, shot, now, sequence); return []; });
            return [message];
        }
        if (damage is { } hit)
        {
            if (IsShell(skill))
            {
                double flight = Math.Sqrt(Math.Pow(at.X - from.X, 2) + Math.Pow(at.Y - from.Y, 2)) / Poe2MonsterSkills.MortarCellsPerSecond;
                b.HitAs(skill.Id, () => { b.Schedule(now + flight, t => b.HitCircle(at, part.RadiusCells, hit, t)); return []; });
            }
            else b.HitGeometry(skill, from, at, hit, now, contactAt: Poe2GeometryAttack.AtOwnCell(skill.Id) ? null : place, rule: part.Rule, takes: takes);
        }
        if (part is { Drawn: true, Told: { } told } && TellsEvent && BossShownPartsPoe2.Enabled)
            return [b.PartAtEvent(skill.Id, told, part.ToldAtSelf ? from : place is { } there ? OnBoss(b, from, at, there) : at)];
        return Enabled || part.Drawn && BossShownPartsPoe2.Enabled ? [b.TriggeredPart(skill.Id, at, SendsStart && place is { } start && StartsAtEvent(skill) ? OnBoss(b, from, at, start) : null)] : [];
    }

    static (int Min, int Max)? AttackHit(BossContextPoe2 b, Poe2Bosses.Skill skill)
    {
        double more = 1 + skill.Multiplier / 10000.0;
        var (min, max) = b.Hit;
        return more <= 0 ? null : (Math.Max(1, (int)Math.Round(min * more)), Math.Max(1, (int)Math.Round(max * more)));
    }
}
