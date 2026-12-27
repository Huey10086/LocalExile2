using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Optional local encounter rules for the first room. Use the floor's actual guardian spawn, not its
// moving position. This does not manufacture another area, a trial UI or a client-side honour packet.
public sealed partial class InstanceSessionPoe2
{
    private enum SekhemasStage { Choose, Endure, Reach, Guardian, Won }
    private const int ChooseSeconds = 10, EndureSeconds = 12, ReachSeconds = 25, ArenaRadius = 128, CentreRadius = 16;

    private sealed class SekhemasRun(int maximum, (int X, int Y) centre, double entered)
    {
        public int Maximum = maximum;
        public Poe2Relics? Relics;
        public int Choice, ProtectedHits;
        public SekhemasEffects Active = new();
        public int BaseHonour, BaseShield, LastShield, LifeAdded, LastSpeed;
        public readonly List<double> Chains = [];
        public double PetrifiedUntil, ShieldScale = 1;
        public double ImmuneUntil, LastHit = double.NegativeInfinity;
        public readonly List<byte[]> Changes = [];
        public readonly Dictionary<int, int> OriginalLife = [];
        public bool Avoided, Revived, EnteredGuardian, Rewarded;
        public decimal Fraction;
        public readonly (int X, int Y) Centre = centre;
        public SekhemasStage Stage;
        public double Started = entered;
        public double ReportAfter;
        public int Honour = maximum;
        public int SurchargeRemainder;
        public int Drain;
        public bool Spent;
        public bool Ward;
        public string Objective => Stage == SekhemasStage.Endure ? "Sanctum-TimerArena" : "Sanctum-Explore";
    }

    private SekhemasRun? _sekhemas;
    private bool FirstFloorChallenge => TrialRoutesOn && TrialChallengesOn && _area?.Id == Floor;
    private bool SekhemasChoosing => !SekhemasApproaching && _sekhemas?.Stage == SekhemasStage.Choose;
    private bool SekhemasObjectiveMet => !FirstFloorChallenge || _sekhemas?.Stage == SekhemasStage.Won;
    internal int SekhemasHonour => _sekhemas?.Honour ?? 0;

    // All seven ordinary base sizes share this prefix. A single real relic in the bag at admission
    // contributes a local, non-stacking bonus. Special relics and inferred affix rolls are excluded.
    private bool CarriesSekhemasRelic() => _mainInventory.Items.Any(entry => entry.Item.StackSize == 1 &&
        _itemTypesByHash.TryGetValue(entry.Item.TypeHash, out var t) && t.ClassName == "Relic" &&
        t.Id.StartsWith("Metadata/Items/Relics/SanctumRelic", StringComparison.Ordinal));

    private static byte[] HonourLine(SekhemasRun run, string message) =>
        InstanceShopPoe2.ChatLine($"Honour {run.Honour}/{run.Maximum}. {message}");

    private IReadOnlyList<byte[]> StartSekhemas(double now)
    {
        if (!FirstFloorChallenge || _trialGuardian is not int i || _sekhemas is not null) return [];
        long basis = Math.Max(1L, (long)_maximumLife + _maximumEnergyShield);
        bool relic = !TrialExpeditionsOn && CarriesSekhemasRelic();
        int maximum = (int)Math.Min(int.MaxValue, relic ? basis + basis / 10 : basis);
        var boss = _monsters[i].Object;
        _sekhemas = new(maximum, (boss.GridX, boss.GridY), now);
        return [.. ClearTrialFlags("Sanctum-TimerArenaEntered", "Sanctum-TimerArenaCompleted",
                    "Sanctum-ExploreEntered", "Sanctum-ExploreCompleted"),
                .. (TrialExpeditionsOn ? StartRelics(_sekhemas) : GuardianChoices(_sekhemas, relic))];
    }

    private static IReadOnlyList<byte[]> GuardianChoices(SekhemasRun run, bool relic = false)
    {
        return [HonourLine(run, "Local Sekhemas trial. " + (relic ? "Relic grants +10% maximum honour. " : "") +
                    $"Choose in {ChooseSeconds}s or start 1. /sekhemas status or /trial leave."),
                InstanceShopPoe2.ChatLine($"/sekhemas 1: survive {EndureSeconds}s in the arena (+25% honour loss). " +
                    $"/sekhemas 2: reach the centre in {ReachSeconds}s (lose 1% honour per second).")];
    }

    private IReadOnlyList<byte[]> ResetSekhemas()
    {
        var run = _sekhemas;
        _sekhemas = null;
        return run is null ? [] : RemoveRelicLife(run);
    }

    private bool SekhemasBossLocked(int i) => FirstFloorChallenge && _monsters[i].Placement == SekhemasBossSlot
        && (_trialGuardian != i || _sekhemas?.Stage != SekhemasStage.Guardian);

    private bool SekhemasCanClear(int i, double now)
    {
        if (!FirstFloorChallenge) return true;
        if (_trialGuardian != i || _sekhemas is not { Stage: SekhemasStage.Guardian, Honour: > 0 } run ||
            !HasBarya || _playerLife <= 0 || LeavingTo is not null || _monsterLife[i] != 0) return false;
        run.Stage = SekhemasStage.Won;
        return true;
    }

    private IReadOnlyList<byte[]> SekhemasFailed(string reason) =>
        [.. FailTrialRoute(), InstanceShopPoe2.ChatLine($"Trial failed. {reason} Use /trial leave to return and retry.")];

    private IReadOnlyList<byte[]> ChooseSekhemas(SekhemasRun run, SekhemasStage stage, double now)
    {
        run.Stage = stage;
        run.Started = now;
        return [.. SetQuestFlags([run.Objective + "Entered"]), HonourLine(run, stage == SekhemasStage.Endure
            ? $"Survive {EndureSeconds}s within {ArenaRadius} cells of the centre. Honour loss increased by 25%."
            : $"Reach within {CentreRadius} cells of {run.Centre} in {ReachSeconds}s. Honour drains by 1% each second.")];
    }

    private IReadOnlyList<byte[]> TickSekhemas(double now)
    {
        if (_sekhemas is not { } run || run.Stage == SekhemasStage.Won) return [];
        if (_playerLife <= 0 || LeavingTo is not null || FirstFloorChallenge && !HasBarya) return FailTrialRoute();
        if (run.Relics is not null)
        {
            RefreshTrialMovement(run, now);
            GlowingOrb(run);
            if (run.Changes.Count > 0) return [.. TrialEffectMessages(run), .. TickSekhemasObjective(run, now)];
        }
        return TickSekhemasObjective(run, now);
    }

    private IReadOnlyList<byte[]> TickSekhemasObjective(SekhemasRun run, double now)
    {
        if (SekhemasApproaching) return [];
        if (run.Stage == SekhemasStage.Guardian) return [];
        double elapsed = Math.Max(0, now - run.Started);
        if (run.Stage == SekhemasStage.Choose)
            return elapsed < ChooseSeconds ? [] : ChooseSekhemas(run, SekhemasStage.Endure, now);

        double distance = Distance(Walk.Cell(now), run.Centre);
        if (run.Stage == SekhemasStage.Endure)
        {
            if (distance > ArenaRadius) return SekhemasFailed("You left the arena.");
            if (elapsed < EndureSeconds) return [];
        }
        else
        {
            if (elapsed > ReachSeconds) return SekhemasFailed("Time expired.");
            // Absolute drain at whole seconds. A faster server tick cannot drain extra honour.
            int due = Math.Max(run.Drain, (int)((long)run.Maximum * (int)elapsed / 100));
            if (due > run.Drain && HasSekhemasEffect(42)) return SekhemasFailed("Ghastly Scythe.");
            run.Honour -= due - run.Drain;
            run.Drain = due;
            if (run.Honour <= 0) return HonourDepleted(run);
            if (distance > CentreRadius) return [];
        }

        string completed = run.Objective + "Completed";
        run.Stage = SekhemasStage.Guardian;
        return [.. SetQuestFlags([completed]), HonourLine(run, "Challenge complete. Defeat Rattlecage. " +
            "Choose once: /sekhemas ward protects honour from one hit or /sekhemas spring restores 30%.")];
    }

    // Only hostile post-mitigation damage arrives here. Energy shield absorbs life damage, but hits
    // that cost only energy shield still count. A ward protects honour, never the actual health pool.
    private IReadOnlyList<byte[]> DamageSekhemas(int damage, double now, bool overTime = false, int monster = -1) =>
        DamageSekhemasAfterShield(damage, Math.Min(damage, _playerEnergyShield), now, overTime, monster);

    private IReadOnlyList<byte[]> DamageSekhemasAfterShield(int damage, int shieldLoss, double now, bool overTime = false, int monster = -1)
    {
        if (damage <= 0 || _sekhemas is not { } run || SekhemasChoosing || run.Stage == SekhemasStage.Won) return [];
        // Resolve a lethal hit before thorns can kill the guardian on the same hit.
        int lifeLoss = damage - shieldLoss;
        if (lifeLoss >= _playerLife) return FailTrialRoute();
        if (!overTime && run.Ward)
        {
            run.Ward = false;
            return [HonourLine(run, "Ward consumed.")];
        }
        long loss = damage;
        if (run.Relics is not null) loss = ExpeditionHonourLoss(run, damage, now, monster);
        else if (run.Stage == SekhemasStage.Endure)
        {
            long tax = (long)damage + run.SurchargeRemainder;
            loss += tax / 4;
            run.SurchargeRemainder = (int)(tax % 4);
        }
        bool fatal = loss > 0 && HasSekhemasEffect(42);
        if (fatal || loss >= run.Honour)
        {
            // The caller deducts shield and life after this callback. If failure removes bonus
            // maximum life, let the hit spend those bonus points first, then cap the remainder.
            int before = _playerLife, shield = _playerEnergyShield;
            var messages = fatal ? SekhemasFailed("Ghastly Scythe.") : HonourDepleted(run);
            if (_playerEnergyShield < shield)
                _playerEnergyShield += Math.Min(shield - _playerEnergyShield, shieldLoss);
            if (_playerLife < before)
                _playerLife += Math.Min(before - _playerLife, lifeLoss);
            return messages;
        }
        run.Honour -= (int)loss;
        if (now < run.ReportAfter) return [];
        run.ReportAfter = now + 1;
        return [HonourLine(run, "Use /sekhemas status to check your progress.")];
    }

    private IReadOnlyList<byte[]>? SekhemasChat(string text, double now)
    {
        string line = text.Trim();
        if ((!FirstFloorChallenge && _sekhemas is null) || !(line.Equals("/sekhemas", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("/sekhemas ", StringComparison.OrdinalIgnoreCase))) return null;
        if (_sekhemas is not { } run || run.Stage == SekhemasStage.Won || _playerLife <= 0 || LeavingTo is not null)
            return [InstanceShopPoe2.ChatLine("No active first-floor challenge.")];
        string action = line["/sekhemas".Length..].Trim().ToLowerInvariant();
        if (action == "abandon") return SekhemasFailed("Challenge abandoned.");
        if (run.Relics is not null)
        {
            if (action == "effects") return ListTrialEffects(run);
            if (action == "pact") return [HonourLine(run, "Once during the approach: /sekhemas pact accept grants a random major boon and a major affliction.")];
            if (action == "pact accept") return TrialPact(run);
            if (action == "boon" || action.StartsWith("boon ", StringComparison.Ordinal)) return PickSekhemasBoon(run, action);
            if (SekhemasApproaching) return [HonourLine(run, "Finish the approach. " + BoonStatus(run))];
        }
        if (run.Stage == SekhemasStage.Choose && now - run.Started < ChooseSeconds && action is "1" or "2")
            return ChooseSekhemas(run, action == "1" ? SekhemasStage.Endure : SekhemasStage.Reach, now);
        if (run.Stage == SekhemasStage.Guardian && !run.Spent && action is "spring" or "ward")
        {
            if (action == "spring" && run.Honour == run.Maximum) return [HonourLine(run, "Already at full honour.")];
            if (action == "spring" && RestoreHonour(run, run.Maximum * 3L / 10 + RelicStat(Poe2Relics.Effect.Spring)) == 0)
                return [HonourLine(run, "Cannot restore honour.")];
            run.Spent = true;
            if (action == "ward") run.Ward = true;
            return [HonourLine(run, run.Ward ? "Ward active." : "Spring used.")];
        }
        string status = run.Stage switch
        {
            SekhemasStage.Choose => "/sekhemas 1 to endure or /sekhemas 2 to reach the centre.",
            SekhemasStage.Endure => $"Stay in the arena for {Math.Max(0, Math.Ceiling(run.Started + EndureSeconds - now))}s.",
            SekhemasStage.Reach => $"Reach {run.Centre} in {Math.Max(0, Math.Ceiling(run.Started + ReachSeconds - now))}s.",
            _ => "Defeat Rattlecage. " + (run.Ward ? "Ward active." : run.Spent ? "Boon used." : "Use /sekhemas ward or /sekhemas spring.")
        };
        return [HonourLine(run, status + (run.Relics is null ? "" : " " + BoonStatus(run)))];
    }
}
