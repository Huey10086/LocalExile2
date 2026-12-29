using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The part of a boss's move that deals its hit, shown. The client draws the art of a GeometryAttack row (its MiscAnimated list, row +0x04) at the
/// contact of the action that runs that row, and an empty action runs none: without a message of its own the part's hit lands and nothing is seen.
/// So the boss runs the part as a triggered action (S→C 0x1f9) where and when it strikes, and it strikes in the
/// part's own shape; an object that only the server can create (a SpawnObject row) is created there (<c>Game_POE2_BOSS_SHOWN_PARTS=0</c>: not). Which part a move fires is inferred from the ids
/// (<see cref="Poe2BossesLate.TriggeredBy"/>, <see cref="PartOf"/>): the client's data has no such link.
/// </summary>
public static class BossShownPartsPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_SHOWN_PARTS") != "0";

    /// <summary>Parts that the ids' words do not give, or give wrong. The Sentinel's foot strikes with its impact, 12 cells round it, and the ...Wave runs out from
    /// it in a narrow cone beside who stands before him. The Arena Beast's ...FissureDamage is one crack at himself, the blast of 5 cells at the target is ...FissureExplosion.
    /// Inferred, from the shapes and the names.</summary>
    static readonly Dictionary<string, string> Named = new(StringComparer.Ordinal)
    {
        ["EAAMarakethSentinelUnarmedBossFootSlam"] = "GASMarakethSentinelUnarmedBossFootSlamImpact",
        // (The game's data misspells the part.)
        ["EASExecutionerGuillotineDrop"] = "GAExecutionerGuillitineDrop",
        ["EASArenaBeastBossFissureSlams"] = "GAArenaBeastBossFissureExplosion",
    };

    /// <summary>The triggers whose part also goes off where she stands, and the strike there is one she sees (ours: a boss's blow has no reason to miss who
    /// stands still). True: at the points of the row too; they are drawn by lot or lie in a ring round her, and by the data alone may all spare her. False: only
    /// there, as the row names no such part and its points are places of something else (Hartlin's ghosts with their cannons on an arc round her, the
    /// spider's crystals, the bone walls), which is not built.</summary>
    static readonly Dictionary<string, bool> AtHerToo = new(StringComparer.Ordinal)
    {
        ["GTAoDP1_CloneBoltArea"] = true,
        ["GTBloodKnightBloodFall"] = true,
        ["GTChaosGodOwlBossLightningCascade"] = true,
        ["GTSerpentClanBossDeceleratingProjectiles"] = true,
        ["GTTwilightOverlordRockStorm"] = true,
        ["GTCaptainHartlinGhostCannonBarrage"] = false,
        ["GTCyclopsSpiderSpawnVerisium"] = false,
        ["GTIgnagdukBoneWall1"] = false,
        ["GTIgnagdukBoneWall2"] = false,
    };

    /// <summary>Whether a trigger's part goes off at its row's points, and whether at the aim.</summary>
    internal static (bool AtPoints, bool AtAim) Places(string? effect) => effect is not null && AtHerToo.TryGetValue(effect, out bool points) ? (points, true) : (true, false);

    /// <summary>The part whose hit a move deals, when the move's own action does not run it: the one its script names, else the one its words name;
    /// null when the move strikes with its own skill, or no part fits.</summary>
    public static Poe2Bosses.Skill? Of(Poe2Bosses.Boss boss, BossMovePoe2 move)
    {
        if (boss.Skills.FirstOrDefault(s => s.Id == move.Effect) is not { GeometryShape: null } own) return null;
        // (A trigger's row names its part: a fact of the data. The client only marks its points, the part is the server's to send.)
        if (own.Trigger is { HasPart: true } trigger && boss.Skills.FirstOrDefault(s => s.Id == trigger.EffectId) is { GeometryShape: not null } fired) return fired;
        if (move.Shown is null && Named.TryGetValue(own.Id, out var other) && boss.Skills.FirstOrDefault(s => s.Id == other) is { GeometryShape: not null } known) return known;
        if ((move.Shown ?? (move.HitGuessed ? null : move.HitEffect)) is { } named) return named == own.Id ? null : boss.Skills.FirstOrDefault(s => s.Id == named);
        return own.Active.StartsWith("empty_action", StringComparison.Ordinal) || own.Active.StartsWith("dash_to_target", StringComparison.Ordinal) ? PartOf(boss, own) : null;
    }

    static readonly string[] Plain = ["boss", "skill", "standalone", "random", "the", "map", "trigger"];

    static readonly System.Text.RegularExpressions.Regex Kind = new("^(MAAS|CGE|EAS|EAA|EDS|EDA|MPS|MPA|MMS|SSM|SSS|DTT|CTS[0-9]|GCS|GCA|GPA|GPS|GA|GS|GT|LG|EG|SO|MD|TB)(?=[A-Z])|(EAA|EAS)$");

    static HashSet<string> Words(string id) => [.. Poe2BossesLate.Words(Kind.Replace(id, "")).Where(w => w.Length > 1 && !Plain.Contains(w))];

    /// <summary>The shaped part (a skill without an animation key) that has every word of the action's id but the boss's own name, the one with the
    /// fewest others: CrowbellDoubleSlamEAA fires CrowbellDoubleSlamTriggerGA1. Null when none has them all.</summary>
    public static Poe2Bosses.Skill? PartOf(Poe2Bosses.Boss boss, Poe2Bosses.Skill action)
    {
        var all = boss.Skills.Select(s => (Skill: s, Words: Words(s.Id))).ToList();
        var name = all.SelectMany(s => s.Words).GroupBy(w => w).Where(g => g.Count() * 2 > all.Count).Select(g => g.Key).ToHashSet();
        var own = Words(action.Id).Except(name).ToList();
        return own.Count == 0 ? null : all.Where(s => s.Skill.Animation is null && s.Skill.GeometryShape is not null && own.All(s.Words.Contains))
            .OrderBy(s => s.Words.Count).ThenBy(s => s.Skill.Id, StringComparer.Ordinal).Select(s => s.Skill).FirstOrDefault();
    }

    /// <summary>The part of the n-th blow: ...GA2 after ...GA1, when the boss has it.</summary>
    internal static Poe2Bosses.Skill Blow(Poe2Bosses.Boss boss, Poe2Bosses.Skill part, int n) =>
        n > 0 && part.Id.EndsWith('1') && boss.Skills.FirstOrDefault(s => s.Id == $"{part.Id[..^1]}{n + 1}") is { GeometryShape: not null } next ? next : part;

    /// <summary>The King in the Mists' vine cascade (GeometryTrigger row 535) names no part: small vines at each of its waves, the big one at the last
    /// (inferred: the art of ...Big is vine_cascade_final).</summary>
    internal static Poe2Bosses.Skill Wave(Poe2Bosses.Boss boss, Poe2Bosses.Skill part, bool last) =>
        last && part.Id == "GAVoodooKingVineCascadeSmall" && boss.Skills.FirstOrDefault(s => s.Id == "GAVoodooKingVineCascadeBig") is { GeometryShape: not null } big ? big : part;
}

public sealed partial class InstanceSessionPoe2
{
    // The part of a move that the server has to send (BossShownPartsPoe2), of a move that strikes by the engine or by a late boss's spell. Not the
    // snakes' barrage: it bites at the six places of its clip (DaemonPaths), while the part's one circle, round him, would have him use it only near him.
    private static World.Poe2Bosses.Skill? ShownPart(BossState b, BossMovePoe2 move) =>
        BossShownPartsPoe2.Enabled && b.Data is { } data && !move.Harmless && move.Effect != DaemonPathPoe2.Barrage
        && (move.Use is null && move.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line or BossShape.Melee || move.SpellHit is not null)
        ? BossShownPartsPoe2.Of(data, move) : null;

    // An action that strikes away from where he stands: one that carries him there (the server does not move him with it), or the Rust King's swords, which
    // rain down on her. The part's shape begins at him or his clip's contact and would miss her from where he stops: the script's own circle at the aim stays.
    private static bool Leaps(World.Poe2Bosses.Skill? own) => own is { Active: "dash_to_target" or "minotaur_burrow" } or { Animation: "LeapSlam" or "DodgeForward" }
        or { Id: "RustKingSwordRainEAA" };

    // A trigger: its part goes off at each of its points, and strikes there, once in all. False when the move is none, or
    // the server cannot place its points.
    private bool FiresAtPoints(int i, BossState b, BossMoveCastPoe2 cast)
    {
        if (ShownPart(b, cast.Move) is not { GeometryShape: not null } part || SkillOf(b, cast.Move) is not { Trigger: { Supported: true } trigger }) return false;
        var ctx = Context(i);
        if ((cast.Move.SpellHit is { } spell ? spell(ctx) : cast.Damage) is not { } damage) return false;
        bool struck = false;
        GeometryTriggerRun? run = null;
        var (atPoints, atAim) = BossShownPartsPoe2.Places(cast.Move.Effect);
        bool Once(double _) { bool first = !struck; struck = true; return first; }
        if (atAim)
            ctx.Schedule(cast.HitAt, t =>
            {
                if (!MonsterAlive(i) || !b.Fighting) return [];
                ctx.HitGeometry(part, cast.From, cast.AimNow, damage, t, takes: Once);
                return [BossTriggeredPart(i, part.Id, cast.AimNow)];
            });
        for (int w = 0; atPoints && w < trigger.Waves; w++)
        {
            int wave = w;
            if (trigger.Mode == 3 && w >= cast.HitTimes.Count) break;
            double at = (trigger.Mode == 3 ? cast.HitTimes[w] : cast.HitAt) + trigger.WaveSeconds(w) + trigger.DelayMs / 1000.0;
            ctx.Schedule(at, t =>
            {
                if (!MonsterAlive(i) || !b.Fighting) return [];
                run ??= new GeometryTriggerRun(trigger, cast.From, cast.AimNow, (cast.AimNow.X - cast.From.X, cast.AimNow.Y - cast.From.Y), ctx.Random);
                var sent = new List<byte[]>();
                foreach (var point in run.Wave(wave, q => ctx.StraightWay(run.Origin, q)))
                {
                    var skill = BossShownPartsPoe2.Wave(b.Data!, part, wave == trigger.Waves - 1);
                    ctx.HitGeometry(skill, cast.From, point, damage, t, takes: cast.Move.EachPointStrikes ? null : Once);
                    sent.Add(BossTriggeredPart(i, skill.Id, point));
                }
                return sent;
            });
        }
        return true;
    }

    // Sends the part of a move at each of its hits. A shot's is sent by who fires it (ShownShot).
    // A move whose own skill is a SpawnObject row stands its object up where it strikes (Jamanra's portal), for the object's own clip.
    private void ShowPart(int i, BossState b, BossMoveCastPoe2 cast)
    {
        if (BossShownPartsPoe2.Enabled && SkillOf(b, cast.Move)?.Spawn is { ServerSpawns: true, Objects.Length: > 0 } spawn && spawn.Objects.All(o => o.ClipMs is > 0))
        {
            var world = Context(i);
            world.Schedule(cast.HitAt, t => MonsterAlive(i) && b.Fighting ? Act1BossScripts.SpawnAt(world, spawn, cast.AimNow, 0, null, t) : []);
        }
        if (ShownPart(b, cast.Move) is not { GeometryShape: not null } part) return;
        var ctx = Context(i);
        for (int n = 0; n < cast.HitTimes.Count; n++)
        {
            int blow = n;
            ctx.Schedule(cast.HitTimes[n], t => MonsterAlive(i) && b.Fighting
                ? [BossTriggeredPart(i, BossShownPartsPoe2.Blow(b.Data!, part, blow).Id, cast.Body?.Landing ?? cast.AimNow)] : []);
        }
    }

    /// <summary>The triggered action that shows a shot of a part, and its sequence, which the shot's hit names; null when the shot is the move's own
    /// or the switch is off.</summary>
    internal (byte[] Message, ushort Sequence)? ShownShot(int i, BossMovePoe2 move, (int X, int Y) at) =>
        _bosses.TryGetValue(i, out var b) && BossShownPartsPoe2.Enabled && !move.HitGuessed && move.HitEffect is { } part && part != move.Effect
        && b.Data?.Skills.Any(s => s.Id == part) == true ? BossTriggeredAction(i, part, at, atPlayer: true) : null;
}
