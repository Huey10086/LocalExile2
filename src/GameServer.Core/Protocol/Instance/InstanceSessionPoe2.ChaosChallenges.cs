using Trial = GameServer.Core.World.Poe2ChaosTrial;

namespace GameServer.Core.Protocol.Instance;

// Local campaign variant. Choices, numbers and time limits are deliberately server-side
// rules. No Ultimatum window, room-selection packet or official modifier scaling is implied.
public sealed partial class InstanceSessionPoe2
{
    private enum ChaosRisk { Fury = 1, Bulwark, Ruin, Deadline, Boundary, Erosion }
    private const int RuinLimit = 7, WaveSeconds = 120, BoundaryRadius = 60, BoundaryGrace = 5;

    // One session owns an attempt. A reconnect reuses the unspent key, never a partially cleared wave.
    private sealed class ChaosRun
    {
        internal readonly HashSet<ChaosRisk> Chosen = [];
        internal int Ruin;
        internal double End;
        internal double? OutsideSince;
        internal bool Warned;
        internal double NextErosion;
    }

    private ChaosRun? _chaosRun;
    private bool ChaosChallengesCompleted => TrialRoutesOn && _chaosRoster is { } roster &&
        _chaosWave == roster.Length && _chaosRun?.Chosen.Count == roster.Length &&
        (!ChaosExpedition || _chaosObjectives?.Completed == 3);

    // Keep choice numbers stable. Each round introduces one new option and removes the
    // previously chosen one, so resending the previous answer cannot start another fight.
    private IEnumerable<ChaosRisk> ChaosOffers(ChaosRun run) =>
        Enum.GetValues<ChaosRisk>().Where(risk => (int)risk <= 3 + _chaosWave && !run.Chosen.Contains(risk));

    private static string ChaosRiskText(ChaosRisk risk) => risk switch
    {
        ChaosRisk.Fury => "Fury: enemy hits deal 25% more",
        ChaosRisk.Bulwark => "Bulwark: enemies take 20% less damage",
        ChaosRisk.Ruin => $"Ruin: fail after {RuinLimit} damaging enemy hits total",
        ChaosRisk.Deadline => $"Deadline: {WaveSeconds}s per fight",
        ChaosRisk.Boundary => $"Boundary: stay within {BoundaryRadius} cells of arena centre ({BoundaryGrace}s grace)",
        ChaosRisk.Erosion => "Erosion: lose 2% of max life every 5s",
        _ => throw new ArgumentOutOfRangeException(nameof(risk))
    };

    private IReadOnlyList<byte[]> ChaosChoices(ChaosRun run)
    {
        var choices = ChaosOffers(run).Select(r => $"/chaos {(int)r} {ChaosRiskText(r)}");
        return [InstanceShopPoe2.ChatLine($"Local Trial of Chaos {_chaosWave + 1}/{_chaosRoster!.Length}: choose one. " +
            "Effects carry over. /chaos status or /chaos abandon"),
            InstanceShopPoe2.ChatLine(string.Join(" | ", choices))];
    }

    private byte[] ChaosClearMessage() => InstanceShopPoe2.ChatLine(
        _questFlags.Contains("AscendancyPoints1") && _questFlags.Contains("HaveAscendancy")
            ? ChaosRewardPending
                ? "Trial of Chaos cleared. Open the reward chest or take the exit to claim your second pair of points."
                : "Trial of Chaos cleared. Take the exit to claim your second pair of points."
            : "Trial of Chaos cleared. Earn your first pair at the Sekhemas altar, then return here and take the exit.");

    private IReadOnlyList<byte[]>? ChaosTrialChat(string text, double now)
    {
        if (!TrialRoutesOn || !TrialChallengesOn || _area?.Id != Trial.Arena) return null;
        var line = text.Trim();
        if (!line.Equals("/chaos", StringComparison.OrdinalIgnoreCase) &&
            !line.StartsWith("/chaos ", StringComparison.OrdinalIgnoreCase)) return null;
        if (CampaignDevice(AscendancyTrialPoe2.Chaos) is null) return [];
        var argument = line[6..].Trim();
        if (ChaosExpedition && _chaosRoster is null && ChaosRooms is { } rooms)
        {
            if (argument.Equals("return", StringComparison.OrdinalIgnoreCase))
                return TakeInAreaTransition(rooms.Entrance, now);
            if (ChaosRewardPending && !_questFlags.Contains(Trial.Running) && ChaosRoomsReady)
            {
                if (argument.Equals("reward", StringComparison.OrdinalIgnoreCase)) return ChaosTreasury(now);
                return [InstanceShopPoe2.ChatLine("Use /chaos reward to return to your unclaimed Vaal Orb or /chaos return for the entrance.")];
            }
        }
        if (ChaosClaimed) return [];
        if (_questFlags.Contains(Trial.Cleared)) return [ChaosClearMessage()];
        if (_chaosRun is not { } run || _chaosRoster is null) return [];
        if (!HasChaosKey || !_questFlags.Contains(Trial.Running)) return FailChaosTrial();
        if (argument.Equals("abandon", StringComparison.OrdinalIgnoreCase)) return ChaosDefeat("Abandoned");
        if (run.Chosen.Count == _chaosWave)
        {
            foreach (var risk in ChaosOffers(run))
            {
                if (argument != ((int)risk).ToString()) continue;
                run.Chosen.Add(risk);
                run.End = now + WaveSeconds;
                run.NextErosion = now + 5;
                run.OutsideSince = null;
                run.Warned = false;
                return [InstanceShopPoe2.ChatLine(ChaosRiskText(risk)), .. NextChaosWave(now)];
            }
        }
        var active = run.Chosen.Count == 0 ? "none" : string.Join(", ", run.Chosen);
        var status = $"Local Trial of Chaos {_chaosWave + 1}/{_chaosRoster.Length}. Active: {active}.";
        if (_chaosObjectives is { } objectives && run.Chosen.Count > _chaosWave)
            status += " " + ChaosGoal(objectives, now);
        if (run.Chosen.Contains(ChaosRisk.Ruin)) status += $" Ruin {run.Ruin}/{RuinLimit}.";
        if (run.Chosen.Contains(ChaosRisk.Deadline) && run.Chosen.Count > _chaosWave)
            status += $" {Math.Max(0, Math.Ceiling(run.End - now))}s left.";
        return run.Chosen.Count == _chaosWave
            ? [InstanceShopPoe2.ChatLine(status), .. ChaosChoices(run)] : [InstanceShopPoe2.ChatLine(status)];
    }

    private bool ChaosRiskApplies(int monster, ChaosRisk risk) =>
        _chaosRun is { } run && run.Chosen.Count == _chaosWave + 1 &&
        (ChaosExpedition ? ChaosExpeditionEnemy(monster) : _chaosRoster![_chaosWave] == monster) && run.Chosen.Contains(risk);

    private int ChaosBossDamage(int monster, int damage) =>
        damage > 0 && ChaosRiskApplies(monster, ChaosRisk.Bulwark) ? Math.Max(1, (int)(damage * 4L / 5)) : damage;

    private int ChaosIncomingDamage(int monster, int damage) =>
        damage > 0 && ChaosRiskApplies(monster, ChaosRisk.Fury) ? (int)Math.Min(int.MaxValue, damage * 5L / 4) : damage;

    // The combat hook runs only after evasion, blocks and mitigation. No ground damage or missed attacks.
    private IReadOnlyList<byte[]> ChaosTrialHit(int monster, double now, int lifeDamage)
    {
        // A lethal blow must end this attempt before thorns can kill the last boss.
        if (_chaosRun is not { } run) return [];
        if (lifeDamage >= _playerLife) return FailChaosTrial();
        if (run.Chosen.Count > _chaosWave && ChaosTimeOrBoundaryFailure(run, now) is { } failure)
            return ChaosDefeat(failure);
        if (!ChaosRiskApplies(monster, ChaosRisk.Ruin)) return [];
        int stacks = ++run.Ruin;
        if (stacks < RuinLimit) return [InstanceShopPoe2.ChatLine($"Ruin {stacks}/{RuinLimit}")];
        return [.. ChaosDefeat("Ruin reached its limit"), .. SetQuestFlags(["UltimatumFailedFromRuin"])];
    }

    private string? ChaosTimeOrBoundaryFailure(ChaosRun run, double now)
    {
        if (run.Chosen.Contains(ChaosRisk.Deadline) && now >= run.End) return "Time expired";
        if (!run.Chosen.Contains(ChaosRisk.Boundary)) return null;
        var spawn = _monsters[_chaosRoster![_chaosWave]].Object;
        var centre = ChaosExpedition ? ChaosRooms!.Centre(_chaosWave) : (spawn.GridX, spawn.GridY);
        if (Distance(Walk.Cell(now), centre) <= BoundaryRadius) run.OutsideSince = null;
        else run.OutsideSince ??= now;
        return now - run.OutsideSince >= BoundaryGrace ? "Outside the arena too long" : null;
    }

    private IReadOnlyList<byte[]> ChaosTrialTick(double now)
    {
        if (_chaosRun is not { } run) return [];
        if (_playerLife <= 0 || LeavingTo is not null) return FailChaosTrial();
        if (run.Chosen.Count == _chaosWave) return [];
        bool outside = run.OutsideSince.HasValue;
        if (ChaosTimeOrBoundaryFailure(run, now) is { } failure) return ChaosDefeat(failure);
        if (_chaosObjectives is { } objectives)
        {
            if (ChaosObjectiveTick(objectives, now) is { Count: > 0 } objective) return objective;
            if (run.Chosen.Contains(ChaosRisk.Erosion) && now >= run.NextErosion)
            {
                run.NextErosion += 5;
                var damage = GroundDamagePlayer(Math.Max(1, _maximumLife / 50), now).ToList();
                if (_playerLife <= 0) damage.AddRange(FailChaosTrial());
                return damage;
            }
        }
        if (!outside && run.OutsideSince.HasValue)
            return [InstanceShopPoe2.ChatLine($"Return to the arena within {BoundaryGrace}s!")];
        if (outside && !run.OutsideSince.HasValue) return [InstanceShopPoe2.ChatLine("Back inside the arena.")];
        if (!run.Warned && run.Chosen.Contains(ChaosRisk.Deadline) && run.End - now <= 15)
        {
            run.Warned = true;
            return [InstanceShopPoe2.ChatLine($"Trial: {Math.Ceiling(run.End - now)}s left!")];
        }
        return [];
    }

    private IReadOnlyList<byte[]> ChaosDefeat(string reason) =>
        [.. FailChaosTrial(), InstanceShopPoe2.ChatLine($"{reason}. Trial ended. Your key is intact. " +
            (ChaosExpedition ? "Use /chaos return and exit to retry." : "Exit and re-enter to retry."))];
}
