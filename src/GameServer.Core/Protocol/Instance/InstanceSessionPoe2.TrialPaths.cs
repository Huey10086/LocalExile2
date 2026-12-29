using GameServer.Core.World;
using Effect = GameServer.Core.World.Poe2Relics.Effect;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

// Local branching mode. The room roster and the placement IDs never move. Only the order of
// visits changes. Each choice spends one of the remaining rooms and never creates new rewards.
public sealed partial class InstanceSessionPoe2
{
    private sealed class TrialPath(uint seed, int[] order, int[] afflictions, int[] redirects)
    {
        public readonly uint Seed = seed;
        public readonly int[] Order = order;
        public readonly int[] Afflictions = afflictions;
        public readonly int[] Redirects = redirects;
        public bool Resting;
    }

    private TrialPath? _trialPath;
    internal int TrialRoomsCleared { get; private set; }
    internal int CurrentTrialRoomIndex => _roomIndex;
    internal bool TrialRoomResting => SekhemasApproaching && _trialPath is { Resting: true };
    private bool TrialRoomActive => _playerLife > 0 && LeavingTo is null && _sekhemas is { Honour: > 0 } &&
        (_area?.Id == Floor ? HasBarya : _higherGuardians is not null);
    internal IReadOnlyList<int> TrialPathOptions => TrialRoomResting
        ? [.. _trialPath!.Order.Skip(TrialRoomsCleared).Take(2)] : [];

    private TrialPath NewTrialPath(uint seed)
    {
        // Use a separate stream. Attack rolls, loot and the number of map previews must not
        // affect the room order. All floors start in their validated entry room.
        int floor = _area!.Id[^1] - '0';
        var rng = new Random(unchecked((int)(seed ^ (0x9E3779B9u * (uint)floor))));
        int[] order = [.. Enumerable.Range(0, TrialRooms.Count)];
        rng.Shuffle(order.AsSpan(1));
        var redirects = order.Select(_ => rng.Next(100)).ToArray();
        int[] risks = [.. Enumerable.Repeat(-1, order.Length)];
        int[] candidates = SekhemasPool(false);
        rng.Shuffle(candidates.AsSpan());
        // Two marked rooms, not a curse at every door. Reveal effects can show both in advance.
        if (candidates.Length > 0) risks[order[rng.Next(1, 3)]] = candidates[0];
        if (candidates.Length > 1) risks[order[rng.Next(4, order.Length)]] = candidates[1];
        return new(seed, order, risks, redirects);
    }

    private static string EncounterLabel(string kind) => kind switch
    {
        "endure" => "Hourglass", "reach" => "Escape", "ritual" => "Ritual", "lair" => "Chalice",
        "gauntlet" => "Gauntlet", _ => kind
    };

    private IReadOnlyList<byte[]> TrialPathPreview()
    {
        if (_trialPath is not { } path || !SekhemasApproaching) return [];
        int first = TrialRoomsCleared + (path.Resting ? 0 : 1);
        int remaining = path.Order.Length - first;
        string hint = !path.Resting ? "Preview. Finish your current room first."
            : remaining > 1 ? "Choose /trial left or /trial right."
            : remaining == 1 ? "Last challenge. Use /trial next." : "Boss ahead. Use /trial next.";
        var lines = new List<byte[]> { InstanceShopPoe2.ChatLine($"Route {path.Seed}. {hint}") };
        bool reveal = HasSekhemasEffect(59);
        int depth = 1 + RelicStat(Effect.Reveal) + (HasSekhemasEffect(29) ? 1 : 0) - (HasSekhemasEffect(28) ? 1 : 0);
        int visible = reveal ? remaining : depth < 1 || HasSekhemasEffect(38) ? 0 : Math.Min(remaining, depth + 1);
        if (UniqueTrialEffect(Burden)) visible = 0;
        for (int i = 0; i < Math.Max(visible, Math.Min(remaining, 2)); i++)
        {
            int slot = path.Order[first + i], risk = path.Afflictions[slot];
            string label = i switch { 0 => "Left", 1 => "Right", _ => $"Ahead {i}" };
            if (i >= visible)
            {
                lines.Add(InstanceShopPoe2.ChatLine($"{label}: unknown room."));
                continue;
            }
            var room = TrialRooms[slot];
            string type = reveal || !HasSekhemasEffect(39) ? EncounterLabel(room.Kind) : "Unknown encounter";
            string reward = reveal || !HasSekhemasEffect(40) ? SekhemasRoomReward(slot, room.Kind) : "Unknown reward";
            string penalty = !reveal && HasSekhemasEffect(41) ? "Unknown affliction"
                : risk < 0 ? "No affliction" : SekhemasEffectName(risk);
            lines.Add(InstanceShopPoe2.ChatLine($"{label}: {type} | {reward} | {penalty}"));
        }
        return lines;
    }

    private IReadOnlyList<byte[]>? TrialPathChat(string argument, double now)
    {
        if (_trialPath is not { } path || !SekhemasApproaching) return null;
        string action = argument.Trim().ToLowerInvariant();
        if (action is not ("left" or "right" or "next" or "status" or "route")) return null;
        if (!TrialRoomActive) return FailTrialRoute();
        if (action == "route") return TrialPathPreview();
        if (!path.Resting)
            return action is "left" or "right" ? [RoomHint(now)] : null;
        int remaining = path.Order.Length - TrialRoomsCleared;
        if (action == "status" || action == "next" && remaining > 1 || action == "right" && remaining < 2)
            return TrialPathPreview();
        path.Resting = false;
        if (remaining == 0) return TravelToTrialRoom(TrialRooms.Count, now);

        int next = TrialRoomsCleared;
        bool right = action == "right";
        var sent = new List<byte[]>();
        if (remaining > 1 && HasSekhemasEffect(57) && path.Redirects[next] < 33)
        {
            right = !right;
            sent.Add(InstanceShopPoe2.ChatLine("Deceptive Mirror changed the destination."));
        }
        if (right) (path.Order[next], path.Order[next + 1]) = (path.Order[next + 1], path.Order[next]);
        int slot = path.Order[next];
        if (path.Afflictions[slot] is int risk and >= 0)
        {
            bool gained = GrantSekhemasEffect(risk);
            if (_sekhemas is { } run) sent.AddRange(TrialEffectMessages(run));
            sent.Add(InstanceShopPoe2.ChatLine(gained && HasSekhemasEffect(risk)
                ? $"Affliction: {SekhemasEffectName(risk)}." : "Affliction avoided, replaced or already active."));
            if (!SekhemasApproaching) return sent;
            if (!TrialRoomActive) return [.. sent, .. FailTrialRoute()];
        }
        sent.AddRange(TravelToTrialRoom(slot, now));
        return sent;
    }

    // Server-local pressure zones at extracted hazard markers. There is no invented trap packet:
    // warn on entry, allow time to sidestep, then use the existing environmental damage path.
    private Cell? _trialTrap;
    private double _trialTrapAt;

    private void ResetTrialTrap()
    {
        _trialTrap = null;
        _trialTrapAt = 0;
    }

    private IReadOnlyList<byte[]> TickTrialTrap(double now)
    {
        var traps = CurrentRoom.Traps;
        if (traps.Count == 0 || HasSekhemasEffect(32)) { ResetTrialTrap(); return []; }
        var at = Walk.Cell(now);
        const int reach = 9;
        bool InRange(Cell trap) => Distance(trap, at) <= reach &&
            (_playerWalkable is null || GridPath.Clear(_playerWalkable, trap, at));
        double interval = (HasSekhemasEffect(6) ? 0.7 : 1.0) * (HasSekhemasEffect(60) ? 1.5 : 1.0);
        if (_trialTrap is not { } live || !InRange(live))
        {
            ResetTrialTrap();
            foreach (var trap in traps)
            {
                if (!InRange(trap)) continue;
                _trialTrap = trap;
                _trialTrapAt = now + interval;
                return [InstanceShopPoe2.ChatLine($"Trap at {trap}! Move more than {reach} cells away.")];
            }
            return [];
        }
        if (now < _trialTrapAt) return [];
        _trialTrapAt = now + interval * 2;
        long scale = 100L + RelicStat(Effect.TrapDamage) + (HasSekhemasEffect(3) ? 100 : 0)
            - (HasSekhemasEffect(82) ? 50 : 0);
        if (scale <= 0) return [];
        // Base pulse and intervals are local tuning. Modifier values match SanctumPersistentEffects.
        long pulse = Math.Max(1L, _maximumLife * 6L / 100) * scale / 100;
        int damage = (int)Math.Clamp(pulse * (HasSekhemasEffect(2) ? 3 : 1), 1, int.MaxValue);
        var sent = GroundDamagePlayer(damage, now).ToList();
        if (_playerLife <= 0 && SekhemasApproaching) sent.AddRange(FailTrialRoute());
        return sent;
    }
}
