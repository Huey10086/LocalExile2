namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Executioner's fight as one recording of the official server shows it (one fight of 100 s, 28 Dec 2026, build 1.0.1; PORTING-POE2.md, "The Executioner as
/// recorded"). <c>Game_POE2_EXECUTIONER_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class ExecutionerRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EXECUTIONER_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    // The numbers below: recorded on the official server, 28 Dec, 1.0.1, in one fight.
    static BossScriptPoe2 ExecutionerRecorded => new()
    {
        // She was 73 cells away when it began (the reach of a ProximityTrigger, 75, less her size). His entrance is emerge_01, 11.23 s.
        Intro = new BossIntroPoe2 { TriggerCells = 73, Seconds = 11.233 },
        BarAfterSeconds = 11.253,
        // Recorded: arena_sector_id and am_final_boss_in_fight at 1 in all seven of his state messages, from his creation to his death (BossesAct1.cs, ExecutionerByGuides).
        FixedStates = BossScriptPoe2.EndsArenaSector(),
        // She was up to 98 cells from his place and he fought on. (Ours: that he gives up at all.)
        Arena = new BossArenaPoe2 { RadiusCells = 130, ResetAfterSeconds = 8 },
        Rest = _ => 0,
        WalksToMoves = true,
        Repicks = true,
        // As many as the steps below call in all.
        Adds = [(ExecutionerMinionAxe, ExecutionerWaves.Sum(w => w.Shields)), (ExecutionerMinionAxes, ExecutionerWaves.Sum(w => w.Axes)), (ExecutionerMinionCrossbow, ExecutionerWaves.Sum(w => w.Crossbows))],
        LifeSteps = [.. ExecutionerWaves.Select(w => w.Share)],
        OnLifeStep = (b, step, now) => ExecutionerWaves[step] is var w
            ? b.Session.BalconyHelpersCome(b, [(InstanceSessionPoe2.BalconyKind.Shield, ExecutionerMinionAxe, w.Shields), (InstanceSessionPoe2.BalconyKind.Axes, ExecutionerMinionAxes, w.Axes),
                (InstanceSessionPoe2.BalconyKind.Crossbow, ExecutionerMinionCrossbow, w.Crossbows)], now) : [],
        OnAggro = ExecutionerEnters,
        OnDeath = (b, now) => { b.Session.BalconiesAfterDeath(b, now); return []; },
        // One phase. The second one with two hands was ours: officially he never uses EASExecutionerChangeTo2h (its clip 1h_to_2h_taunt_01 lets the axe hang beside him)
        // and fights on with the same moves to the end. The shares of life from which on he uses some of them are in BossAttackStepsPoe2 and agree with this fight.
        Phases = [new BossPhasePoe2("one") { Moves = ExecutionerRecordedMoves }],
        KillFlags = ["ExecutionerSlain"],
    };

    /// <summary>Who appears at which share of his life. None came at 15, 10 and 5 %.</summary>
    static readonly (double Share, int Shields, int Axes, int Crossbows)[] ExecutionerWaves =
    [
        (0.90, 4, 0, 2), (0.80, 4, 1, 2), (0.70, 2, 3, 0), (0.60, 2, 2, 0), (0.50, 1, 3, 0), (0.45, 2, 1, 0),
        (0.40, 3, 2, 0), (0.35, 2, 2, 0), (0.30, 2, 2, 0), (0.25, 1, 2, 0), (0.20, 2, 2, 0),
    ];

    static IEnumerable<byte[]> ExecutionerEnters(BossContextPoe2 b, double now)
    {
        foreach (var state in (string[])["hidden", "intro_zoom", "intro_pan", "awakened"]) foreach (var m in b.SetState(state, 1)) yield return m;
        // Hidden and unhurtable (the eight stats of his soldiers) until the bar comes; his damage taper begins in that frame too.
        b.Session.MakeUntargetable(b.Index, 11.253, now);
        At(8.18, ("intro_zoom", 0), ("intro_pan", 0));
        At(9.67, ("intro_block", 1));
        b.Schedule(now + 11.253, _ => b.MonsterAlive(b.Index) ? [.. b.TellStance(1), .. b.SetState("hidden", 0), .. b.SetState("low_aggro_sector_deleted", 1)] : []);

        void At(double seconds, params (string State, int Value)[] states) =>
            b.Schedule(now + seconds, _ => b.MonsterAlive(b.Index) ? states.SelectMany(s => b.SetState(s.State, s.Value)).ToList() : []);
    }

    // The weights: the most likely ones for the 98 choices of the fight (he chooses anew every 0.2 s on his way), with the shares of life applied. Those used four
    // times or less are weak: guillotine 4 of 12, trigger slam 3, taunt 5, mega slam 1 begun, leap 1 of 6.
    static readonly BossMovePoe2[] ExecutionerRecordedMoves =
    [
        BossMovePoe2.Melee("MAASExecutionerBoss", weight: 4),
        BossMovePoe2.Melee("MAASExecutionerBossShortRange", weight: 4),
        // He stands still for it, 22, 35 and 52 cells from her. The axe strikes where the clip does, and from its contact on the ground breaks up ahead.
        (BossMovePoe2.Melee("MAASExecutionerBossTriggerSlam", weight: 1, cooldown: 8) with { MaxCells = 60 }).Striking(besides: true,
            new BossPartPoe2("GAExecutionerSlam", "contact") { Drawn = true, Aimed = (1.05, null), ToldAtSelf = true, Told = ExecutionerEvent(0, 1.33245f, ClipEventPoe2.Contact, (-7.00952f, -268.271f, 12.4203f), (-7.00952f, -195.914f, 12.4203f)) }),
        // Three rings after the blow, each farther out.
        BossMovePoe2.Circle("GAExecutionerMegaSlam", radiusCells: 22, delaySeconds: 2.968, weight: 4, cooldown: 12, at: BossAim.Target).Striking(besides: true,
            ExecutionerRing("ExecutionerGATriggered1", "donut1", 3.1215f, 0xdab4), ExecutionerRing("ExecutionerGATriggered2", "donut2", 3.2578f, 0xdab7), ExecutionerRing("ExecutionerGATriggered3", "donut3", 3.4041f, 0xdab6)),
        ExecutionerGuillotine(),
        // Only from far, once from 62 cells. Three parts as he comes down, a stance of its own from there on, and out of it the blow behind him.
        new BossMovePoe2("EAAExecutionerLeapSlam") { Effect = "EAAExecutionerLeapSlam", Shape = BossShape.Nothing, Weight = 2, CooldownSeconds = 8, MinCells = 58, MaxCells = 68, StartsHere = true, FollowUp = "GAExecutionerReverseSlam", Use = ExecutionerLands }
            .Striking(besides: true, ExecutionerLanding("GAExecutioner2H"), ExecutionerLanding("GAExecutionerSlamAxeImpact"), ExecutionerLanding("GAExecutionerSlamAxeMelee")),
        // Weight 0: after the leap only: its clip 1h_reverse_slam_01 stands in stance3 alone, which the landing tells him. The skill does not turn him to her (action_do_not_face_target); it strikes behind him.
        new BossMovePoe2("GAExecutionerReverseSlam")
        {
            Effect = "GAExecutionerReverseSlam", Shape = BossShape.Nothing, Weight = 0, MaxCells = 120, StartsHere = true, InStance = "stance3",
            AimAt = (b, at, player) => b.Keeps<ExecutionerWay>().Way is { } way ? ((int)Math.Round(at.X + way.X * 20), (int)Math.Round(at.Y + way.Y * 20)) : player,
            After = (b, now) => [.. b.TellStance(1, begins: true), .. b.SetState("reverse_slam", 0)],
        }.Striking(besides: true, new BossPartPoe2("GAExecutionerReverseSlam", "contact") { AlongMove = true }, ExecutionerBehind("GAExecutionerSlamAxeImpact"), ExecutionerBehind("GAExecutionerSlamAxeMelee")),
        // It calls nobody: whoever waits on the walls with two axes leaps in at its summon. (He used it only while one waited: 5 of 5.)
        new BossMovePoe2("EAAExecutionerSummonTaunt")
        {
            Effect = "EAAExecutionerSummonTaunt", Shape = BossShape.Nothing, Weight = 2, CooldownSeconds = 9, When = (b, _) => b.Session.BalconyWaits(b),
            Use = (b, cast) =>
            {
                double rate = Math.Max(0.01, b.Session.MonsterActionSpeed(b.Index, cast.Start) * b.Session.MonsterAttackSpeed(b.Index, effect: cast.Move.Effect));
                var goesOn = b.Session.StillActs(b.Index, cast.Start);
                b.Schedule(cast.Start + (b.SkillEventSeconds("EAAExecutionerSummonTaunt", "summon") is [var s, ..] ? s : 2.164) / rate, t => goesOn(t) ? b.Session.BalconyCalled(b, t) : []);
                return [];
            },
        },
        // Never ExecutionerChannelledSlam: it CRASHES the client (ExecutionerByGuides says why).
    ];

    // It falls on the mark, and the mark lies where she was at the clip's guillotine_marker.
    static BossMovePoe2 ExecutionerGuillotine()
    {
        var falls = BossMovePoe2.Circle("EASExecutionerGuillotineDrop", radiusCells: 30, delaySeconds: 3.146, weight: 6, cooldown: 20, at: BossAim.Target, maxCells: 60).Striking(besides: false,
            new BossPartPoe2("GAExecutionerGuillitineDrop", "bonk") { Drawn = true, Aimed = (1.437, null), Told = ExecutionerEvent(6, 3.1458f, 0xf21d) });
        var strikes = falls.Use!;
        return falls with { Use = (b, cast) => [.. strikes(b, cast), .. ExecutionerMark(b, cast)] };
    }

    private sealed class ExecutionerWay { public (double X, double Y)? Way; }

    // The numbers of his clips in GuillotineExecutioner.ao's list and the places of their events, as the messages gave them.
    static ClipEventPoe2 ExecutionerEvent(uint clip, float seconds, ushort name, (float, float, float) place = default, (float, float, float) reference = default) => new(clip, seconds, name, place, reference);

    static BossPartPoe2 ExecutionerRing(string part, string on, float seconds, ushort name) => new(part, on)
        { Drawn = true, Aimed = (1.947, null), Told = ExecutionerEvent(2, seconds, name, (-11.09f, -256.02f, 5.336f)) };

    static BossPartPoe2 ExecutionerLanding(string part) => new(part, "contact")
        { Drawn = true, AlongMove = true, Told = ExecutionerEvent(0x0e, 2.378f, ClipEventPoe2.Contact, (9.7044f, -208.102f, 0), (9.7044f, -185.204f, 0)) };

    static BossPartPoe2 ExecutionerBehind(string part) => new(part, "contact")
        { Drawn = true, AlongMove = true, Told = ExecutionerEvent(0x11, 1.0084f, ClipEventPoe2.Contact, (-28.9413f, 243.56f, 0), (-28.9413f, 205.586f, 0)) };

    static IEnumerable<byte[]> ExecutionerLands(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double dx = cast.At.X - cast.From.X, dy = cast.At.Y - cast.From.Y, length = Math.Sqrt(dx * dx + dy * dy);
        b.Keeps<ExecutionerWay>().Way = length > 0 ? (dx / length, dy / length) : null;
        double rate = Math.Max(0.01, b.Session.MonsterActionSpeed(b.Index, cast.Start) * b.Session.MonsterAttackSpeed(b.Index, effect: cast.Move.Effect));
        var goesOn = b.Session.StillActs(b.Index, cast.Start);
        b.Schedule(cast.Start + (b.SkillEventSeconds("EAAExecutionerLeapSlam", "contact") is [var s, ..] ? s : 2.378) / rate,
            t => goesOn(t) ? [.. b.TellStance(3), .. b.SetState("reverse_slam", 1)] : []);
        return [];
    }

    // Metadata/Effects/ServerResumingEffect stood for 2.71 s (4 of 4). Which .ao it had is not in the recording: this one is the only mark among his files.
    static IEnumerable<byte[]> ExecutionerMark(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double rate = Math.Max(0.01, b.Session.MonsterActionSpeed(b.Index, cast.Start) * b.Session.MonsterAttackSpeed(b.Index, effect: cast.Move.Effect));
        var goesOn = b.Session.StillActs(b.Index, cast.Start);
        b.Schedule(cast.Start + 1.437 / rate, t => goesOn(t)
            ? [b.ShowEffect("Metadata/Effects/Spells/monsters_effects/Act1_FOUR/GuillotineExec/ao/guillotine_drop/guillotine_drop_marker.ao", b.StrikesAt(t), t, 2.71)] : []);
        return [];
    }
}
