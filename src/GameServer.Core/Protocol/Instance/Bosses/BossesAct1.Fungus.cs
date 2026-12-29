namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Rotten Druid's fight (the Fungus Behemoth of the Grim Tangle) as the one recording of the official server shows it (one fight of 48 s, 28 Dec 2026,
/// build 1.0.1; Agents/docs/poe2-act1-bosses.md, "The Rotten Druid as recorded"). Seen ONCE: his order and what he chooses are that fight's, the moments
/// inside a clip are the clip's own. <c>Game_POE2_FUNGUS_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class FungusRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FUNGUS_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    /// <summary>As recorded on the official server, or the script from the guides.</summary>
    public static BossScriptPoe2 RottenDruidScript => FungusRecordedPoe2.Enabled ? RottenDruidRecorded : RottenDruidByGuides;

    const string FungusBlow = "MeleeAtAnimationSpeedUnique", FungusMortar = "MMSFungusBehemothProjectile", FungusTeleport = "EASFungusBehemothTeleport";

    /// <summary>The middle of his swamp: the arena's room places it.</summary>
    public const string SwampMarker = "Metadata/Monsters/BeehiveBehemoth/Objects/SwampMarker";

    static BossScriptPoe2 RottenDruidRecorded => RottenDruidByGuides with
    {
        // Recorded once: she ran at him and was 16 cells off when he rose; his first step came 2.45 s later. He went on with her 111 cells off.
        Intro = new BossIntroPoe2 { TriggerCells = 16, Seconds = 2.45 },
        Arena = new BossArenaPoe2 { RadiusCells = 130, ResetAfterSeconds = 8 },
        // Recorded: one action after the other, no pause (24 of 24).
        Rest = _ => 0,
        // vinetime: seven in his summon's clip.
        Adds = [(RottenVine, 7)],
        // Recorded: his first action was the walk to her (20 to 13 cells) and the blow; no other blow in the fight.
        Opens = FungusBlow,
        Phases = [new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = FungusRecordedMoves }],
    };

    // The weights put what he took whenever it was ready before the rest; they are ours. The shares of life from which he does it: BossAttackStepsPoe2.
    static BossMovePoe2[] FungusRecordedMoves =>
    [
        BossMovePoe2.Melee(FungusBlow, weight: 3),
        // Recorded twelve times, from 25 to 111 cells: thrown at 0.50 s, all three down at 1.30 s.
        BossMovePoe2.Custom(FungusMortar, (b, cast) => { ThrowsMortars(b, cast, FirstContact(b, cast, 0.505), started: true); return []; }, weight: 3, maxCells: 120),
        // Recorded three times, each time as soon as it was ready (12.7 and 13.3 s apart).
        BossMovePoe2.Custom("EASFungusBehemothBarrage", Barrages, weight: 10_000, cooldown: 12, maxCells: 120),
        // Recorded twice, at 27 and 34 cells; twice more, at 25 and 28, it was ready and he threw instead: no preference. Its clip's contact is at 1.90 s.
        BossMovePoe2.Circle("FungusBehemothWarpEnemiesToSwamp", radiusCells: 26, delaySeconds: 1.8, weight: 3, cooldown: 20, at: BossAim.Self).Tune(max: 36).BurstsPits(),
        // Once each. The summon was cut by a heavy stun before its first vine: the vines' moments are the clip's, their places ours.
        BossMovePoe2.Custom("EASFungusBehemothBackup", CallsVines, weight: 1000, cooldown: 30, maxCells: 120),
        BossMovePoe2.Custom("GPSFungusBehemothTreeTrunk", ThrowsTrunk, weight: 1000, cooldown: 25, maxCells: 120),
        // Twice: right after his first blow with her 22 cells off, and at 22 % life with her 58 off. That he goes away from who is near is read from the first.
        BossMovePoe2.Custom(FungusTeleport, Vanishes, weight: 100, cooldown: 16, maxCells: 25) with { When = CanVanish },
        BossMovePoe2.Custom(FungusTeleport, Vanishes, weight: 1, cooldown: 16, maxCells: 120) with { MinCells = 25, When = CanVanish },
    ];

    // Runs `run` so long after a cast's start (the clip's own seconds, at the speed he acts with), if he still acts then: a heavy stun or his death ends the rest.
    static void At(this BossContextPoe2 b, BossMoveCastPoe2 cast, double seconds, Func<double, IEnumerable<byte[]>> run)
    {
        double rate = b.Session.MonsterActionSpeed(b.Index, cast.Start) * b.Session.MonsterAttackSpeed(b.Index, effect: cast.Move.Effect);
        var goesOn = b.Session.StillActs(b.Index, cast.Start);
        b.Schedule(cast.Start + seconds / (rate > 0 ? rate : 1), t => goesOn(t) ? run(t) : []);
    }

    // Recorded: his first slam set off the swamp's fourteen pits, the first three 0.34 s after its start (InstanceSessionPoe2.PitsBurst); the second found none left.
    static BossMovePoe2 BurstsPits(this BossMovePoe2 m) => m with
    {
        Use = (b, cast) => { b.At(cast, 0.34, t => b.Session.PitsBurst(t)); return m.Use?.Invoke(b, cast) ?? []; },
    };

    static double FirstContact(BossContextPoe2 b, BossMoveCastPoe2 cast, double otherwise) =>
        b.SkillEventSeconds(cast.Move.Effect!, "contact") is [var first, ..] ? first : otherwise;

    // The barrage's nine throws: its clip has nine contacts, 1.30 to 2.50 s.
    static IReadOnlyList<double> NineThrows { get; } = [.. Enumerable.Range(0, 9).Select(n => 1.3 + 0.15 * n)];

    static IEnumerable<byte[]> Barrages(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        foreach (double at in b.SkillEventSeconds(cast.Move.Effect!, "contact") is { Count: > 1 } own ? own : NineThrows) ThrowsMortars(b, cast, at, started: false);
        return [];
    }

    // Recorded over 39 throws, 117 shells: 0.75 to 0.80 s in the air whatever the distance (25 to 111 cells); down in a disc of 15 cells round where she stood when
    // they were thrown (the data's projectile_spread_radius; half of them within 10.3, as spread evenly over it), each shell a hit of its own.
    internal const double FungusShellSeconds = 0.80, FungusShellSpread = 15, FungusShellCells = 6;

    static void ThrowsMortars(BossContextPoe2 b, BossMoveCastPoe2 cast, double at, bool started) => b.At(cast, at, t =>
    {
        var her = b.PlayerCell(t);
        var damage = SpellDamage(b, 4.75);
        for (int k = 0; k < 3; k++)
        {
            double r = FungusShellSpread * Math.Sqrt(b.Random.NextDouble()), angle = 2 * Math.PI * b.Random.NextDouble();
            (int X, int Y) down = ((int)Math.Round(her.X + Math.Cos(angle) * r), (int)Math.Round(her.Y + Math.Sin(angle) * r));
            b.HitCircleLater(FungusMortar, down, FungusShellCells, damage, t + FungusShellSeconds);
        }
        // (Recorded: flags 673, her as the target; the single throw is drawn by its own action.)
        return started || b.SkillData(FungusMortar) is null ? [] : [b.TriggeredAction(FungusMortar, her, atPlayer: true).Message];
    });

    // The trunk: he looks for her until the clip's stop_tracking (3.55 s); recorded: the rock comes down on her at 4.27 s (90 of her 102 life).
    internal const double TrunkLands = 4.27, TrunkAims = 3.546;

    static IEnumerable<byte[]> ThrowsTrunk(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        const string rock = "GSFungusBehemothRockSmash";
        var place = cast.At;
        double aims = b.SkillEventSeconds(cast.Move.Effect!, "stop_tracking") is [.., var last] && last < TrunkLands ? last : TrunkAims;
        b.At(cast, aims, t => { place = b.PlayerCell(t); return []; });
        b.At(cast, TrunkLands, t =>
        {
            var skill = b.SkillData(rock);
            double more = 1 + (skill?.Multiplier ?? 25000) / 10000.0;
            (int, int) damage = ((int)Math.Round(b.Hit.Min * more), (int)Math.Round(b.Hit.Max * more));
            if (!b.HitGeometry(skill, place, place, damage, t)) return b.HitCircle(place, 25, damage, t);
            return TriggeredPartActions ? [b.TriggeredPart(rock, place, place)] : [];
        });
        return [];
    }

    static IEnumerable<byte[]> CallsVines(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        const string vine = "SSMFungusBehemothVine";
        var times = b.SkillEventSeconds(cast.Move.Effect!, "vinetime") is { Count: > 0 } own ? own : [1.7, 2.3, 2.9, 3.5, 4.1, 4.7, 5.3];
        foreach (double at in times) b.At(cast, at, t => b.Summon(RottenVine, 1, b.PlayerCell(t), 6, t, again: true, skill: b.SkillData(vine)));
        return [];
    }

    // ---- His way through the ground ----

    // Recorded twice: he is at the other place 1.28 s after he began (his clip's tele_out: 1.264), 67.4 and 64.7 cells from the swamp's middle, 111 and 77 cells
    // from where he was. The room has no points for it. That it is a ring round the middle and which place of it he takes is ours; he took none nearer than these.
    internal const double SwampRing = 66, LeastVanishCells = 70;

    sealed class FungusFight { public (int X, int Y)? Middle; public bool Looked; }

    static (int X, int Y)? SwampOf(BossContextPoe2 b)
    {
        var fight = b.Keeps<FungusFight>();
        if (!fight.Looked) (fight.Looked, fight.Middle) = (true, b.Markers("/SwampMarker", 80) is [var middle, ..] ? middle : null);
        return fight.Middle;
    }

    // Without the swamp's marker (another arena) he stays above the ground.
    static bool CanVanish(BossContextPoe2 b, double now) => SwampOf(b) is not null;

    static IEnumerable<byte[]> Vanishes(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        if (SwampOf(b) is not { } middle) return [];
        var places = Enumerable.Range(0, 72).Select(n => n * Math.PI / 36)
            .Select(a => (X: (int)Math.Round(middle.X + SwampRing * Math.Cos(a)), Y: (int)Math.Round(middle.Y + SwampRing * Math.Sin(a))))
            .Where(p => b.Walkable(p.X, p.Y) && CellsBetween(p, cast.From) >= LeastVanishCells).ToList();
        if (places.Count == 0) return [];
        var place = places[b.Random.Next(places.Count)];
        double away = b.SkillEventSeconds(FungusTeleport, "tele_out") is [var at, ..] ? at : 1.264;
        b.At(cast, away, t => b.StandAt(place, t));
        return [];
    }
}
