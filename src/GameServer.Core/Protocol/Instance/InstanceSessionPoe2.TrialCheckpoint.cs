using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The gateway retains a separate slot for each authenticated character ID. A late
// frame from an old connection cannot overwrite or clear a newer session's run.
public sealed class SekhemasCheckpointPoe2
{
    private ulong _generation;
    private object? _state;
    private bool _inTransit;

    public sealed class Lease
    {
        private readonly SekhemasCheckpointPoe2 _owner;
        private readonly ulong _generation;

        private readonly Action<string>? _persist;

        internal Lease(SekhemasCheckpointPoe2 owner, ulong generation, Action<string>? persist) =>
            (_owner, _generation, _persist) = (owner, generation, persist);
        internal bool Persists => _persist is not null;

        internal object? Read()
        {
            lock (_owner) return _owner._generation == _generation ? _owner._state : null;
        }

        internal void Write(object? value, string? serialized = null, bool inTransit = false)
        {
            lock (_owner)
            {
                if (_owner._generation != _generation) return;
                if (value is null && _owner._state is null) return;
                _owner._state = value;
                _owner._inTransit = inTransit;
            }
            // Release the lease lock before entering the ordered inventory queue. Auth also checks the session.
            if (serialized is not null) _persist?.Invoke(serialized);
        }
    }

    public Lease? Open(ulong generation, string? checkpoint = null, Action<string>? persist = null)
    {
        lock (this)
        {
            if (generation == 0 || generation <= _generation) return null;
            _generation = generation;
            // Auth, not an unacknowledged mutation in a disconnected session, owns the saved run.
            // An unspent rematch request can cross the portal only in the current process.
            if (persist is not null && !_inTransit) _state = string.IsNullOrEmpty(checkpoint) ? null : checkpoint;
            else if (_state is null && !string.IsNullOrEmpty(checkpoint)) _state = checkpoint;
            return new(this, generation, persist);
        }
    }
}

public sealed partial class InstanceSessionPoe2
{
    public SekhemasCheckpointPoe2.Lease? TrialCheckpoint { get; init; }

    // Only the character record can supply a durable checkpoint. New instances still validate
    // the current room roster, admission, actor, consumed tickets and point receipts.
    // Trial of the Sekhemas (PoE2 Wiki): a crash restarts the room but keeps honour loss.
    private sealed record TrialSnapshot(string Area, SekhemasCarryPoe2.State Pools, TrialPath? Path,
        int Cleared, int Room, SekhemasMarket? Wallet, bool Spent, bool Ward, bool Won,
        ZarokhReplay? Replay = null, MarketItem? Drop = null)
    {
        public bool BetweenFloors => Wallet is null;
    }

    private static TrialPath? CopyRoute(TrialPath? path) => path is null ? null :
        new(path.Seed, [.. path.Order], [.. path.Afflictions], [.. path.Redirects]) { Resting = path.Resting };

    private static SekhemasMarket CopyWallet(SekhemasMarket market) => new()
    {
        Water = market.Water, Keys = [.. market.Keys], Room = market.Room, Offer = market.Offer,
        Settled = market.Settled, Kills = [.. market.Kills], Rerolled = market.Rerolled,
        ShrineUsed = market.ShrineUsed,
        Stock = market.Stock?.Select(p => p with { }).ToList(),
        Chests = market.Chests?.Select(p => p is null ? null : p with { }).ToArray()
    };

    private static bool SameWallet(SekhemasMarket left, SekhemasMarket right)
    {
        if (left.Water != right.Water || left.Room != right.Room || left.Offer != right.Offer || left.Settled != right.Settled ||
            left.Rerolled != right.Rerolled || left.ShrineUsed != right.ShrineUsed ||
            left.Kills.Count != right.Kills.Count || !left.Keys.AsSpan().SequenceEqual(right.Keys) ||
            (left.Chests is null) != (right.Chests is null) || left.Stock?.Count != right.Stock?.Count) return false;
        if (left.Stock is not null)
            for (int i = 0; i < left.Stock.Count; i++)
                if (left.Stock[i].Sold != right.Stock![i].Sold) return false;
        return true;
    }

    private bool Unchanged(TrialSnapshot saved, SekhemasRun run, SekhemasMarket market, bool honourToo = true)
    {
        var pool = saved.Pools;
        var active = pool.Active;
        return saved.Room == _roomIndex && saved.Cleared == TrialRoomsCleared &&
            saved.Drop == _zarokhDrop && saved.Replay == _replay &&
            saved.Won == (_higherRoomWon || run.Stage == SekhemasStage.Won) &&
            saved.Path?.Resting == _trialPath?.Resting && saved.Spent == run.Spent && saved.Ward == run.Ward &&
            pool.Maximum == run.Maximum && (!honourToo || pool.Honour == run.Honour && pool.Fraction == run.Fraction) && pool.Choice == run.Choice &&
            pool.Avoided == run.Avoided && pool.Revived == run.Revived &&
            pool.ProtectedHits == run.ProtectedHits && pool.BaseHonour == run.BaseHonour &&
            active.Scythe == run.Active.Scythe && active.Toll == run.Active.Toll &&
            active.Blade == run.Active.Blade && active.Gambled == run.Active.Gambled &&
            active.Rows.SetEquals(run.Active.Rows) && saved.Wallet is { } wallet && SameWallet(wallet, market);
    }

    private TrialSnapshot? _lastTrialSnapshot;

    // Damage over time changes the honour in every frame, and each checkpoint is a write of the whole character by Auth: what
    // changed only the honour is written once a second at most, anything else at once. A lost connection forgets that second.
    private const double HonourCheckpointEvery = 1;
    private double _trialCheckpointAt = double.NegativeInfinity;

    // A charged pass, merchant purchase, guardian clear or chest claim must be
    // committed together with the matching wallet, room and receipt.
    private IReadOnlyList<byte[]> SaveTrialRoom(Func<IReadOnlyList<byte[]>> action) => SaveTrial(() =>
    {
        var result = action();
        CheckpointSekhemas();
        return result;
    });

    private void CheckpointSekhemas()
    {
        if (TrialCheckpoint is null || !_trialEntered || !TrialExpeditionsOn || !TrialChallengesOn ||
            !TrialRoutesOn || !InWorld || LeavingTo is not null ||
            _area?.Id != Floor && !Poe2HigherTrials.IsFloor(_area?.Id)) return;
        if (_playerLife <= 0)
        {
            ForgetTrialCheckpoint();
            return;
        }
        if (_sekhemas is not { Relics: not null, Honour: > 0 } run || _market is not { } market) return;
        if (_area!.Id == Floor && (_questFlags.Contains("AscendancyPoints1") || _questFlags.Contains("AscendancyDevice1Used")))
        {
            ForgetTrialCheckpoint();
            return;
        }
        if (_lastTrialSnapshot is { } saved && Unchanged(saved, run, market)) return;
        if (TrialCheckpoint.Persists && _lastTrialSnapshot is { } last && last.Area == _area.Id && observationTime - _trialCheckpointAt < HonourCheckpointEvery
            && Unchanged(last, run, market, honourToo: false)) return;
        _trialCheckpointAt = observationTime;
        var pools = SaveTrialPools(run, crossingFloor: false);
        _lastTrialSnapshot = new(_area.Id, pools, CopyRoute(_trialPath), TrialRoomsCleared, _roomIndex,
            CopyWallet(market), run.Spent, run.Ward, _higherRoomWon || run.Stage == SekhemasStage.Won, _replay, _zarokhDrop);
        StoreTrialCheckpoint(_lastTrialSnapshot);
    }

    private void ForgetTrialCheckpoint()
    {
        _lastTrialSnapshot = null;
        TrialCheckpoint?.Write(null, "");
    }

    private TrialSnapshot? EligibleCheckpoint()
    {
        if (!TrialRoutesOn || !TrialChallengesOn || !TrialExpeditionsOn || !LaterActsTravel ||
            !InWorld || _playerLife <= 0 || LeavingTo is not null ||
            TrialCheckpoint?.Read() is not TrialSnapshot saved || saved.Pools.Character != _player.Name ||
            saved.Pools.Honour <= 0) return null;
        if (saved.Area == Floor)
        {
            if (!FirstTrialAdmission || !FirstFloorChallenge && _area?.Id != "G2_13") return null;
            if (saved.Won) return ClearedFirstFloor ? saved : null;
            return !ClearedFirstFloor && HasBarya && _questFlags.Contains("QuestSanctumInProgress") ? saved : null;
        }
        return (saved.Replay is not null) == _questFlags.Contains(RepeatActive) &&
            CanAttemptHigher(saved.Area) && _questFlags.Contains(HigherStarted) &&
            (saved.Area == Poe2HigherTrials.Ashar) == _questFlags.Contains(TwinsCleared) ? saved : null;
    }

    private static string ProgressLabel(TrialSnapshot state) => state.Won ? "reward room" :
        state.BetweenFloors ? "next floor" : state.Path?.Resting == true ? $"after {state.Cleared}/8" :
        $"room {state.Cleared + 1}/8";

    private IReadOnlyList<byte[]> ResumeAtTemple(TrialSnapshot saved)
    {
        if (Poe2Areas.ById(saved.Area) is not { } target || LeaveFor(target.Hash) is not { } move)
            return [InstanceShopPoe2.ChatLine("Trial area unavailable. Your pass is kept.")];
        return [InstanceShopPoe2.ChatLine($"Resuming {saved.Area}, {ProgressLabel(saved)}."), move];
    }

    private IReadOnlyList<byte[]>? CheckpointCommand(string action)
    {
        if (_area?.Id != "G2_13" || TrialCheckpoint is null || !TrialExpeditionsOn ||
            !InWorld || LeavingTo is not null || _playerLife <= 0) return null;
        if (action.Equals("resume", StringComparison.OrdinalIgnoreCase))
            return EligibleCheckpoint() is { } saved ? ResumeAtTemple(saved) :
                [InstanceShopPoe2.ChatLine("No active trial checkpoint. Use the Relic Altar.")];
        if (!action.Equals("abandon", StringComparison.OrdinalIgnoreCase) || EligibleCheckpoint() is not { } prior)
            return null;
        var reset = SaveTrial(() => prior.Area == Floor ? FailTrialRoute() : EndHigherTrial());
        return [.. reset, InstanceShopPoe2.ChatLine("Trial checkpoint abandoned. No new charge.")];
    }

    private IReadOnlyList<byte[]>? RestoreTrialRoom(double now)
    {
        if (EligibleCheckpoint() is not { Wallet: { } wallet } saved || _area?.Id != saved.Area) return null;
        bool first = saved.Area == Floor;
        if (!saved.Won || !first)
        {
            // Room identity is its stable slot, not a monster index or a saved world position.
            if (TrialRooms.Count != 7 || (saved.Path is null) != (TrialRooms[0].RouteSeed is null) ||
                saved.Cleared is < 0 or > 7 || saved.Room is < -1 or >= 7 ||
                (saved.Room < 0 && saved.Cleared != 7) ||
                saved.Replay?.Word == Flame && _area.Level < 80)
            {
                // A temporarily different route configuration must not reset a paid attempt.
                if (Poe2Areas.ById("G2_13") is { } temple && LeaveFor(temple.Hash) is { } exit)
                    return [InstanceShopPoe2.ChatLine("Trial layout changed. Restore the prior settings to resume, or /trial abandon."), exit];
                return [InstanceShopPoe2.ChatLine("This layout cannot resume the trial. Checkpoint preserved.")];
            }
        }
        _trialPath = CopyRoute(saved.Path);
        _replay = saved.Replay;
        _zarokhDrop = saved.Drop;
        TrialRoomsCleared = saved.Cleared;
        _roomIndex = saved.Room;
        _market = CopyWallet(wallet);
        var centre = _trialGuardian is int i ? (_monsters[i].Object.GridX, _monsters[i].Object.GridY) : Walk.Cell(now);
        var run = _sekhemas = new(saved.Pools.Maximum, centre, now)
        {
            Stage = first ? SekhemasStage.Choose : SekhemasStage.Guardian,
            Ward = saved.Ward, Spent = saved.Spent, EnteredGuardian = _roomIndex == -1,
            Rewarded = saved.Won && first
        };
        var sent = RestoreTrialPools(run, saved.Pools, sameFloor: true).ToList();
        sent.Add(HonourLine(run, $"Resumed {ProgressLabel(saved)}. Incomplete objectives restart."));
        if (saved.Won)
        {
            // A trusted server snapshot of actual victory. A room count alone never sets
            // this state. The first floor additionally requires its durable kill flags.
            if (first) run.Stage = SekhemasStage.Won;
            else
            {
                foreach (int guard in _higherGuardians!)
                {
                    _monsterLife[guard] = 0;
                    _dormant[guard] = true;
                    _usedCorpses.Add(guard);
                    sent.Add(RemoveWorldObject(MonsterId(guard)));
                }
                _higherGuardians = null;
                _higherRoomWon = true;
            }
            sent.AddRange(TakeInAreaTransition(SekhemasRewardLanding!.Value, now));
            sent.Add(MarketStatus(_market));
            if (saved.Area == Poe2HigherTrials.Zarokh) sent.AddRange(ClaimZarokhLoot());
            sent.Add(InstanceShopPoe2.ChatLine(first ? "Use the ascendancy altar." : "Take the floor portal to continue."));
            return sent;
        }

        if (first) sent.AddRange(ClearTrialFlags("Sanctum-TimerArenaEntered", "Sanctum-TimerArenaCompleted",
            "Sanctum-ExploreEntered", "Sanctum-ExploreCompleted"));
        if (SekhemasApproaching)
        {
            sent.AddRange(TakeInAreaTransition(CurrentRoom.Entry, now));
            if (TrialRoomResting)
            {
                sent.Add(MarketStatus(_market));
                sent.AddRange(TrialPathPreview());
            }
            else sent.AddRange(StartTrialRoom(now));
        }
        else
        {
            sent.AddRange(TakeInAreaTransition(TrialBossEntry!.Value, now));
            if (first) sent.AddRange(GuardianChoices(run));
            else sent.Add(HonourLine(run, "Defeat the guardians. Guardian progress restarted."));
        }
        return sent;
    }
}
