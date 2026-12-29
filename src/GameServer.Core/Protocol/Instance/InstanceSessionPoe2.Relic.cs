using GameServer.Core.World;
using Effect = GameServer.Core.World.Poe2Relics.Effect;

namespace GameServer.Core.Protocol.Instance;

// A one-use transfer from the Twin sentinels to Ashar. Nothing here is a completion
// flag. The receiving session still requires the normal trial admission and saved flags.
public sealed partial class SekhemasCarryPoe2
{
    internal sealed partial record State(string Character, Poe2Relics Relics, int Maximum, int Honour,
        int Choice, bool Avoided, bool Revived, decimal Fraction, int ProtectedHits, int BaseHonour, SekhemasEffects Active);
    private State? _state;
    internal void Store(State state) => Interlocked.Exchange(ref _state, state);
    internal State? Take(string character) =>
        Interlocked.Exchange(ref _state, null) is { } s && s.Character == character ? s : null;
}

public sealed partial class InstanceSessionPoe2
{
    public SekhemasCarryPoe2? SekhemasCarry { get; init; }
    private const string FreeRelic = "SanctumFreeRelicTaken";

    private IReadOnlyList<byte[]> OfferFreeRelic()
    {
        if (!TrialExpeditionsOn || !TrialRoutesOn || !TrialChallengesOn || _area?.Id != "G2_13" ||
            !InWorld || LeavingTo is not null || _playerLife <= 0 || !HasBarya || !FirstTrialAdmission || ClearedFirstFloor ||
            _quests.FlagRow(FreeRelic) is null || _questFlags.Contains(FreeRelic) ||
            Poe2Relics.Roll(_itemTypes, AreaLevel, _random, starter: true) is not { } reward) return [];
        if (_mainInventory.Add(reward.Item, reward.Type.Width, reward.Type.Height, 1) is not { } message)
            return [InstanceShopPoe2.ChatLine("Leave space for a 1x2 relic and visit the altar again.")];
        ItemsChanged();
        return [message, .. SetQuestFlags([FreeRelic]),
            InstanceShopPoe2.ChatLine("Starter relic received. Local altar: magic relics are fitted in bag order at entry.")];
    }

    private IReadOnlyList<byte[]> SekhemasRelicReward((int X, int Y) landing)
    {
        if (!TrialExpeditionsOn || !FirstFloorChallenge || !ClearedFirstFloor ||
            _sekhemas is not { Stage: SekhemasStage.Won, Relics: not null, Rewarded: false } run) return [];
        int extra = RelicStat(Effect.RelicDrop);
        run.Rewarded = true;
        var sent = RemoveRelicLife(run).ToList();
        int count = 1 + extra / 100 + (extra % 100 > 0 && _random.Next(100) < extra % 100 ? 1 : 0);
        for (int n = 0; n < count; n++)
        {
            if (Poe2Relics.Roll(_itemTypes, AreaLevel, _random) is not { } reward) return sent;
            var ground = new WorldItemObjectPoe2(landing.X, landing.Y, reward.Item);
            uint id = _nextItemId++;
            _groundItems[id] = ground;
            sent.Add(InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(WorldItemObjectPoe2.MetadataPath), ground.Blob()));
        }
        sent.Add(InstanceShopPoe2.ChatLine("Relic reward at the altar. Pick it up before leaving."));
        return sent;
    }

    private void CarrySekhemasToAshar()
    {
        if (_area?.Id != Poe2HigherTrials.Twins || _sekhemas is not { Relics: not null, Honour: > 0 } run) return;
        var saved = SaveTrialPools(run, crossingFloor: true);
        CarrySekhemasMarket(saved, false);
        SekhemasCarry?.Store(saved);
        StoreTrialCheckpoint(new TrialSnapshot(Poe2HigherTrials.Ashar, saved, null, 0, 0, null, false, false, false));
    }

    private SekhemasCarryPoe2.State SaveTrialPools(SekhemasRun run, bool crossingFloor) =>
        new(_player.Name, run.Relics!, run.Maximum, run.Honour, run.Choice, run.Avoided, run.Revived,
            run.Fraction, run.ProtectedHits, run.BaseHonour, run.Active.Copy(crossingFloor));

    private IReadOnlyList<byte[]> RestoreTrialPools(SekhemasRun run, SekhemasCarryPoe2.State saved, bool sameFloor)
    {
        run.Relics = saved.Relics;
        run.Choice = saved.Choice;
        run.BaseHonour = saved.BaseHonour;
        run.Active = saved.Active.Copy(crossingFloor: !sameFloor);
        if (!sameFloor)
        {
            StartSekhemasMarket();
            CarrySekhemasMarket(saved, true);
        }
        run.Avoided = saved.Avoided;
        run.Revived = saved.Revived;
        run.Fraction = saved.Fraction;
        run.ProtectedHits = saved.ProtectedHits;
        run.Maximum = saved.Maximum;
        run.Honour = saved.Honour;
        if (run.Rewarded) return [];
        UpdateTrialMonsterLife(run);
        RefreshTrialMovement(run, run.Started);
        return [.. ApplyRelicLife(run), .. TrialEffectMessages(run), HonourLine(run, "Continuing the trial. " + BoonStatus(run))];
    }

    private IReadOnlyList<byte[]> StartHigherHonour(double now)
    {
        if (!TrialExpeditionsOn || !TrialRoutesOn || !TrialChallengesOn || _higherGuardians is not { Count: > 0 } ||
            _sekhemas is not null || !Poe2HigherTrials.IsFloor(_area?.Id)) return [];
        _sekhemas = new(1, Walk.Cell(now), now) { Stage = SekhemasStage.Guardian };
        return StartRelics(_sekhemas);
    }

    private IReadOnlyList<byte[]> StartRelics(SekhemasRun run)
    {
        if (_area?.Id == Poe2HigherTrials.Ashar)
        {
            // A stale town portal and saved progression do not recreate a spent in-memory run.
            var saved = SekhemasCarry?.Take(_player.Name) ??
                (EligibleCheckpoint() is { Area: Poe2HigherTrials.Ashar, BetweenFloors: true } transit ? transit.Pools : null);
            if (saved is null)
                return [InstanceShopPoe2.ChatLine("Trial interrupted. Your ticket is kept. Restart at the twins."),
                    .. AbandonHigherTrial()];
            return RestoreTrialPools(run, saved, sameFloor: false);
        }

        int cleared = _area?.Id switch { Poe2HigherTrials.Zarokh => 3, Poe2HigherTrials.Ashar => 2,
            Poe2HigherTrials.Twins => 1, _ => 0 };
        run.Relics = new();
        if (_replay is { Relic: not null } replay) run.Relics.Place(replay.Relic, cleared);
        foreach (var e in _mainInventory.Items.OrderBy(e => e.Y).ThenBy(e => e.X))
            if (_itemTypesByHash.TryGetValue(e.Item.TypeHash, out var type)) run.Relics.Add(type, e.Item, cleared);

        RefreshTrialMovement(run, run.Started);
        var life = ApplyRelicLife(run);
        // KeywordPopups: Honour. Only count actual final Ward and a live Mind Over Matter keystone.
        // maximum_ward, Stats key 24989 on 1.0 and 24992 on 1.0.1. Do not infer it from an item base.
        int ward = Poe2Build.Is100 ? Math.Max(0, _player.Stats?.FirstOrDefault(p => p.Key == Poe2Build.Stat(24989)).Value ?? 0) : 0;
        bool mind = PassiveModifiers().Any(m => m.Id == "keystone_mana_shield" && m.Value > 0);
        long basis = Math.Max(1L, (long)_maximumLife + _maximumEnergyShield + ward + (mind ? _maximumMana : 0));
        run.BaseHonour = (int)Math.Min(int.MaxValue, basis);
        run.Maximum = run.Honour = (int)Math.Min(int.MaxValue, basis * (100 + run.Relics[Effect.Maximum]) / 100);
        if (UniqueTrialEffect(Flame)) run.Maximum = run.Honour = 1;
        StartSekhemasMarket();
        return [.. life, .. TrialEffectMessages(run), HonourLine(run, $"Local altar: {run.Relics.Count} magic relics. " + BoonStatus(run))];
    }

    // Never derive a new bonus from a pool which already contains it. Equipment changes
    // outside the trial use the sheet's independently computed base values.
    private int SekhemasMaximumLife(int basis) =>
        _sekhemas is not { Relics: not null, Rewarded: false } ? basis :
            (int)Math.Min(int.MaxValue, basis * (100L + RelicStat(Effect.Life)) / 100);

    private int TrialHonourShield(SekhemasRun run) =>
        _shieldAfterPowerCharge && run.BaseHonour != 0 ? run.LastShield : _maximumEnergyShield;

    private IReadOnlyList<byte[]> ApplyRelicLife(SekhemasRun run)
    {
        int scale = 100 + run.LifeAdded;
        int basis = (int)((_maximumLife * 100L + scale - 1) / scale);
        run.LifeAdded = RelicStat(Effect.Life);
        // Consumption of a Power Charge can increase the live pool until Recently expires.
        // Only the underlying shield and the trial multiplier contribute to permanent honour.
        int permanent = TrialHonourShield(run);
        if (run.LastShield != permanent)
            run.BaseShield = (int)Math.Ceiling(permanent / Math.Max(0.01, run.ShieldScale));
        var activeShield = permanent == _maximumEnergyShield ? run.BaseShield :
            (int)Math.Ceiling(_maximumEnergyShield / Math.Max(0.01, run.ShieldScale));
        run.ShieldScale = SekhemasShieldScale();
        run.LastShield = SekhemasMaximumShield(run.BaseShield);
        return RelicLifeChanged(SekhemasMaximumLife(basis), SekhemasMaximumShield(activeShield));
    }

    private IReadOnlyList<byte[]> RemoveRelicLife(SekhemasRun run)
    {
        if (run.Relics is null) return [];
        int scale = 100 + run.LifeAdded;
        int maximum = (int)((_maximumLife * 100L + scale - 1) / scale);
        int shield = run.LastShield == _maximumEnergyShield ? run.BaseShield :
            (int)Math.Ceiling(_maximumEnergyShield / Math.Max(0.01, run.ShieldScale));
        run.LastSpeed = 0;
        SyncWalkSpeed(observationTime);
        UpdateTrialMonsterLife(run);
        return [.. TrialEffectMessages(run), .. RelicLifeChanged(maximum, shield, addShield: false),
            .. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, SprintStats(_sprinting))];
    }

    private IReadOnlyList<byte[]> RelicLifeChanged(int maximum, int shield, bool addShield = true)
    {
        if (_maximumLife == maximum && _maximumEnergyShield == shield) return [];
        _playerLife = (int)Math.Min(maximum, _playerLife + Math.Max(0L, (long)maximum - _maximumLife));
        _playerEnergyShield = (int)Math.Min(shield, _playerEnergyShield + (addShield ? Math.Max(0L, (long)shield - _maximumEnergyShield) : 0));
        _maximumLife = maximum;
        _maximumEnergyShield = shield;
        uint lifeKey = Poe2CharacterStats.MaximumLife, esKey = Poe2CharacterStats.MaximumEnergyShield;
        _player = _player with { Stats = [.. (_player.Stats ?? []).Where(p => p.Key != lifeKey && p.Key != esKey),
            (lifeKey, maximum), (esKey, shield)] };
        return [.. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, SprintStats(_sprinting)),
            InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife),
            InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)];
    }
}
