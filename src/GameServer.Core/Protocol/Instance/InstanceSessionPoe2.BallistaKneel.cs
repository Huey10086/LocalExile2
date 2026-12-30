using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Prisoner's ballistas (Solitary Confinement, G4_5_2). From the client's files:
/// <list type="bullet">
/// <item>PrisonerBoss.ot: kneeling makes him collidable "so the ballista bolt can hit it (then it gets removed again)"; "ballista hits,
/// 1 is for first phase to second phase, 2 is for second to third phase"; he dies with a ballista's spear in him.</item>
/// <item>PrisonerBossArenaBallista.ot: "the three different phase change bolts; through the heart, blast off an arm, through the head"
/// (boss_aim_point 1, 2, 3; 0, the chest, is for every other shot).</item>
/// <item>PrisonerBoss.act: the kneel (GSPrisonerKneel) is take_a_knee_start, loop and end; hit he plays shot_01 (from the front) or shot_02
/// (from behind) and goes to stance3, in the second phase arm_regen_01 or _02 and goes to stance4. The end of a kneel nobody shot has the
/// events start_full_heal (0.38 s) and end_full_heal (2.38 s): his life is full again.</item>
/// </list>
/// So a phase that begins at a share of his life (from the web, <see cref="Poe2BossesLate"/>) begins with the kneel, in which he takes no
/// damage, and only a bolt lets him into it; the third one kills him. The files do not say how long he kneels
/// (<see cref="KneelSeconds"/>), nor when a spent lever is up again: with his next kneel here. Both are ours, and so is that the
/// levers do nothing while he stands (leverwarning, the player's own line, is heard then).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How long he waits for the bolt, the 1 s of going down with it (ours: no file has it).</summary>
    public const double KneelSeconds = 10;

    /// <summary>From the ballista's action to its bolt (the event "shoota" of fire_01), and the bolt's speed (Projectiles row 1553: 4000).</summary>
    public const double BoltLeavesAfter = 0.833, BoltCellsPerSecond = 4000 * 23 / 250.0;

    /// <summary>The kneel's end that no bolt cut short: take_a_knee_end_01, with its end_full_heal.</summary>
    public const double KneelEndSeconds = 2.733, FullHealAfter = 2.38;

    // His kneel: the phase it leads to, where he looks, when he gives it up, and whether a bolt has struck.
    private sealed class BallistaKneel
    {
        public required int Next, Attempt;
        public required (int X, int Y) Looks;
        public required double Until;
        public bool Over;
    }

    /// <summary>Whether the i-th boss kneels and waits for a ballista's bolt.</summary>
    public bool BossKneels(int i) { lock (_lock) return _bosses.TryGetValue(i, out var b) && b.Kneel is { Over: false }; }

    private IEnumerable<int> ObjectsOf(string type) =>
        Enumerable.Range(0, _objects.Length).Where(k => string.Equals(_objects[k].TypePath, type, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<byte[]> ObjectState(int k, string state, int value)
    {
        var before = _objects[k];
        if (before.State(state) == value) return [];
        _objects[k] = before.WithState(state, value);
        return InPlaceUpdates(k, before, _objects[k]);
    }

    // The phase's threshold is reached: he goes down and the levers light up. Without a lever in the area (another arena, or the quest
    // objects are off) nobody could end it, so the phase begins as any other.
    private bool Kneels(BossPhasePoe2 phase) => phase.NeedsBallista && ObjectsOf(Poe2QuestObjects.BallistaLever).Any();

    private IEnumerable<byte[]> KneelDown(int i, BossState b, int next, (int X, int Y) player, double now)
    {
        var ctx = Context(i);
        int bolt = BoltOf(b, next);
        var kneel = b.Kneel = new() { Next = next, Attempt = b.Attempt, Looks = player, Until = now + KneelSeconds };
        b.UntargetableUntil = double.PositiveInfinity;
        if (_monsterStates[i].Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), _monsterStates[i].Walk, stop, now);
        foreach (var m in ctx.SetState("kneeling", 1)) yield return m;
        foreach (var m in ctx.SetState("locked_orientation", 1)) yield return m;
        foreach (var m in ctx.Action("GSPrisonerKneel", player, now, KneelSeconds)) yield return m;
        foreach (var m in Levers(ready: true, bolt)) yield return m;
        ctx.Schedule(kneel.Until, t => kneel.Over ? [] : StandUp(i, b, kneel, t).ToList());
    }

    // Which of the three bolts the phase needs (1 to 3).
    private static int BoltOf(BossState b, int next) => b.Script.Phases.Take(next + 1).Count(p => p.NeedsBallista);

    // Ready: the levers up and lit, the ballistas loaded and aimed at the bolt's place. Else the light goes and the aim is the chest again.
    // QuestStates 433 ("Use a Ballista") lasts only as long as the levers are live.
    // The spelling is the one in QuestFlags. Timeout, impact and encounter reset all disarm them here.
    private const string PrisonerKneeling = "Act4SolitaryConfinmentPrisonerKneeling";

    private IEnumerable<byte[]> Levers(bool ready, int bolt = 0)
    {
        foreach (var m in ready ? SetQuestFlags([PrisonerKneeling]) : ClearQuestFlags(PrisonerKneeling)) yield return m;
        foreach (int k in ObjectsOf(Poe2QuestObjects.BallistaLever))
        {
            if (ready) foreach (var m in ObjectState(k, "fired", 0)) yield return m;
            foreach (var m in ObjectState(k, "glowup", ready ? 1 : 0)) yield return m;
        }
        foreach (int k in ObjectsOf(Poe2QuestObjects.ArenaBallista))
        {
            if (ready) foreach (var m in ObjectState(k, "reload", 1)) yield return m;
            foreach (var m in ObjectState(k, "boss_aim_point", bolt)) yield return m;
        }
    }

    // Nobody shot him: he stands up and his life is full again; the phase he was in goes on.
    private IEnumerable<byte[]> StandUp(int i, BossState b, BallistaKneel kneel, double now)
    {
        kneel.Over = true;
        var ctx = Context(i);
        yield return InstanceSkillsPoe2.FinishChannel(MonsterId(i));
        foreach (var m in Levers(ready: false)) yield return m;
        ctx.Busy(now + KneelEndSeconds);
        ctx.Schedule(now + FullHealAfter, t =>
        {
            int full = (int)b.Object.Life;
            _monsterLife[i] = full;
            return [InstanceCombatPoe2.LifeUpdate(MonsterId(i), full)];
        });
        ctx.Schedule(now + KneelEndSeconds, _ =>
        {
            (b.Kneel, b.PendingPhase, b.UntargetableUntil) = (null, null, double.NegativeInfinity);
            return [.. ctx.SetState("kneeling", 0), .. ctx.SetState("locked_orientation", 0)];
        });
    }

    // A click on a lever. While he kneels its ballista (the nearest) shoots; else only the player's warning is heard.
    private IEnumerable<byte[]> PullBallistaLever(int lever, double now)
    {
        if (_objects[lever].State("fired") != 0) yield break;
        var (i, b) = _bosses.FirstOrDefault(x => x.Value.Kneel is { Over: false });
        if (b?.Kneel is not { } kneel)
        {
            foreach (var m in ObjectState(lever, "leverwarning", 1)) yield return m;
            foreach (var m in ObjectState(lever, "leverwarning", 0)) yield return m;
            yield break;
        }
        foreach (var m in ObjectState(lever, "fired", 1)) yield return m;
        foreach (var m in ObjectState(lever, "glowup", 0)) yield return m;
        (int X, int Y) at = (_objects[lever].GridX, _objects[lever].GridY), him = MonsterCell(i, now);
        int ballista = ObjectsOf(Poe2QuestObjects.ArenaBallista).DefaultIfEmpty(-1)
            .MinBy(k => k < 0 ? 0 : Distance((_objects[k].GridX, _objects[k].GridY), at));
        var from = ballista < 0 ? at : (_objects[ballista].GridX, _objects[ballista].GridY);
        Schedule(now + BoltLeavesAfter, t => ballista < 0 ? [] : ObjectState(ballista, "reload", 0).ToList());
        Context(i).Schedule(now + BoltLeavesAfter + Distance(from, him) / BoltCellsPerSecond, t => kneel.Over ? [] : BoltStrikes(i, b, kneel, from, t).ToList());
    }

    private IEnumerable<byte[]> BoltStrikes(int i, BossState b, BallistaKneel kneel, (int X, int Y) from, double now)
    {
        kneel.Over = true;
        (b.Kneel, b.UntargetableUntil) = (null, double.NegativeInfinity);
        var ctx = Context(i);
        var s = _monsterStates[i];
        s.FreeAt = s.NextDecision = now;
        int bolt = BoltOf(b, kneel.Next);
        foreach (var m in ctx.SetState("kneeling", 0)) yield return m;
        foreach (var m in ctx.SetState("locked_orientation", 0)) yield return m;
        foreach (var m in Levers(ready: false)) yield return m;
        if (bolt >= 3)
        {
            // Through the head: it kills him.
            (b.Phase, b.PendingPhase) = (kneel.Next, null);
            foreach (var m in DamageMonster(i, _monsterLife[i] * 10, now, mitigated: true)) yield return m;
            yield break;
        }
        var at = MonsterCell(i, now);
        bool front = (from.X - at.X) * (double)(kneel.Looks.X - at.X) + (from.Y - at.Y) * (double)(kneel.Looks.Y - at.Y) >= 0;
        string side = front ? "Front" : "Back";
        double seconds = bolt == 2 ? ArmRegrows : front ? 3.666 : 4.533;   // arm_regen_01 and _02, shot_01, shot_02
        foreach (var m in ctx.Action($"EASPrisonerBossBallista{side}{bolt}", kneel.Looks, now, seconds)) yield return m;
        if (bolt == 2)
            for (int n = 0; n < ArmRegrowth.Length; n++)
            {
                int state = n + 1;
                ctx.Schedule(now + ArmRegrowth[n], _ => ctx.SetState("arm_regrowth", state).ToList());
            }
        b.LeftCreationStance = true;
        ctx.Schedule(now + seconds, t => [.. ctx.Action($"CTS{bolt + 2}PrisonerBoss{side}", kneel.Looks, t, 0)]);
        foreach (var m in EnterPhase(i, b, kneel.Next, at, kneel.Looks, now, struck: true)) yield return m;
    }

    // arm_regen_01 and arm_regen_02: their length and their events arm_regrowth, the states 1 to 4.
    private const double ArmRegrows = 4.833;
    private static readonly double[] ArmRegrowth = [0.006, 3.614, 4.067, 4.511];
}
