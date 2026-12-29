using System.Text.Json;
using System.Text.Json.Serialization;
using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Only stable IDs, rolls and settled room slots go on disk. Actor IDs, combat timers, positions,
    // click state and pending rematch confirmations never survive a server restart.
    private sealed record TrialFile(int Version, string Area, string Character, int Cleared, int Room,
        bool Spent, bool Ward, bool Won, SavedPools Pools, TrialPath? Path, SavedWallet? Wallet,
        uint? ReplayWord, uint? ReplayRelic, SavedOffer? Prize, SavedOffer? Drop);
    private sealed record SavedPools(int Maximum, int Honour, int Choice, bool Avoided, bool Revived,
        decimal Fraction, int ProtectedHits, int BaseHonour, int Water, int[] Keys, int RelicCount,
        Dictionary<string, int> Relics, int[] Active, int Scythe, int Toll, int Blade, bool Gambled);
    private sealed record SavedWallet(int Water, int[] Keys, int Room, RoomOffer? Offer, int Settled,
        string[] Kills, bool Rerolled, bool ShrineUsed, SavedOffer[]? Stock, SavedOffer?[]? Chests);
    private sealed record SavedOffer(string Name, int Cost, int? Boon, SavedItem? Item, bool Sold);

    private static readonly JsonSerializerOptions TrialJson = new()
    {
        IncludeFields = true, MaxDepth = 24, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private SavedOffer SaveOffer(MarketItem item) => new(item.Name, item.Cost, item.Boon,
        item.Reward is { } reward ? Saved(0, 0, 0, reward) : null, item.Sold);

    private void StoreTrialCheckpoint(TrialSnapshot state)
    {
        if (TrialCheckpoint is not { } lease) return;
        if (!lease.Persists) { lease.Write(state); return; }
        var p = state.Pools;
        var pools = new SavedPools(p.Maximum, p.Honour, p.Choice, p.Avoided, p.Revived, p.Fraction,
            p.ProtectedHits, p.BaseHonour, p.Water, p.Keys, p.Relics.Count, p.Relics.SaveTotals(),
            [.. p.Active.Rows], p.Active.Scythe, p.Active.Toll, p.Active.Blade, p.Active.Gambled);
        var wallet = state.Wallet is { } m ? new SavedWallet(m.Water, m.Keys, m.Room, m.Offer, m.Settled,
            [.. m.Kills], m.Rerolled, m.ShrineUsed, m.Stock?.Select(SaveOffer).ToArray(),
            m.Chests?.Select(x => x is null ? null : SaveOffer(x)).ToArray()) : null;
        var saved = new TrialFile(1, state.Area, p.Character, state.Cleared, state.Room, state.Spent,
            state.Ward, state.Won, pools, state.Path, wallet, state.Replay?.Word, state.Replay?.Relic?.Hash,
            state.Replay?.Prize is { } prize ? SaveOffer(prize) : null, state.Drop is { } drop ? SaveOffer(drop) : null);
        lease.Write(state, JsonSerializer.Serialize(saved, TrialJson));
    }

    private MarketItem RestoreOffer(SavedOffer value)
    {
        if (value is null || value.Name is not { Length: > 0 and <= 512 } || value.Cost is < 0 or > 1000000 ||
            value.Boon is int row && !SekhemasEffectsByRow.ContainsKey(row))
            throw new InvalidDataException("Invalid trial stock.");
        if (value.Item is not { } item)
            return new(value.Name, value.Cost, value.Boon) { Sold = value.Sold };
        if (!_itemTypesByHash.TryGetValue(item.TypeHash, out var type) || item.Stack != 1 ||
            item.Craft is not null || item.Tamed is not null || item.Mods?.Count > 32 ||
            item.Mods?.Any(m => m is null || m.Values is null) == true ||
            item.Implicits?.Any(m => m is null || m.Values is null) == true)
            throw new InvalidDataException("Invalid trial reward.");
        var reward = Restored(type, item);
        if ((byte)reward.Rarity != item.Rarity) throw new InvalidDataException("Trial item no longer available.");
        return new(value.Name, value.Cost, value.Boon, type, reward) { Sold = value.Sold };
    }

    private static bool ValidWallet(int water, int[] keys) =>
        water >= 0 && keys is { Length: 3 } && keys.All(n => n is >= 0 and < 1000000);

    private TrialSnapshot? LoadTrialFile(TrialFile? f)
    {
        if (f is not { Version: 1, Pools: { } p } || f.Character != _player.Name ||
            f.Area != Floor && !Poe2HigherTrials.IsFloor(f.Area) ||
            p.Honour < 1 || p.Honour > p.Maximum || p.BaseHonour < 1 || p.ProtectedHits < 0 ||
            !ValidWallet(p.Water, p.Keys) || p.Active is null || p.Active.Any(r => !SekhemasEffectsByRow.ContainsKey(r)) ||
            f.Cleared is < 0 or > 7 || f.Room is < -1 or > 6 || (f.Room == -1 && f.Cleared != 7) ||
            f.Won && (f.Room != -1 || f.Wallet?.Offer != RoomOffer.Reward) ||
            f.Wallet is null && (f.Area != Poe2HigherTrials.Ashar || f.Path is not null || f.Cleared != 0 || f.Room != 0) ||
            f.ReplayWord.HasValue && f.Area != Poe2HigherTrials.Zarokh) return null;
        if (f.Path is { } path &&
            (path.Order is not { Length: 7 } || !path.Order.Order().SequenceEqual(Enumerable.Range(0, 7)) ||
             path.Afflictions is not { Length: 7 } || path.Afflictions.Any(n => n != -1 && !SekhemasEffectsByRow.ContainsKey(n)) ||
             path.Redirects is not { Length: 7 } || path.Redirects.Any(n => n is < 0 or >= 100) ||
             path.Resting && (f.Room < 0 || f.Cleared == 0) ||
             f.Room >= 0 && (f.Cleared == 7 && !path.Resting || path.Order[f.Cleared - (path.Resting ? 1 : 0)] != f.Room))) return null;
        var effects = new SekhemasEffects { Scythe = p.Scythe, Toll = p.Toll, Blade = p.Blade, Gambled = p.Gambled };
        effects.Rows.UnionWith(p.Active);
        var pools = new SekhemasCarryPoe2.State(f.Character, Poe2Relics.RestoreTotals(p.RelicCount, p.Relics),
            p.Maximum, p.Honour, p.Choice, p.Avoided, p.Revived, p.Fraction, p.ProtectedHits, p.BaseHonour, effects)
            { Water = p.Water, Keys = p.Keys };
        SekhemasMarket? wallet = null;
        if (f.Wallet is { } m)
        {
            if (!ValidWallet(m.Water, m.Keys) || m.Room is < -1 or > 7 || m.Settled is < 0 or > 127 ||
                m.Stock?.Length > 100 || m.Chests is { Length: not 9 } || m.Kills is null ||
                m.Offer is { } offer && (!Enum.IsDefined(offer) || (int)offer != m.Room) ||
                System.Numerics.BitOperations.PopCount((uint)m.Settled) != f.Cleared) return null;
            wallet = new() { Water = m.Water, Keys = m.Keys, Room = m.Room, Offer = m.Offer, Settled = m.Settled,
                Kills = [.. m.Kills], Rerolled = m.Rerolled, ShrineUsed = m.ShrineUsed,
                Stock = m.Stock?.Select(RestoreOffer).ToList(),
                Chests = m.Chests?.Select(x => x is null ? null : RestoreOffer(x)).ToArray() };
        }
        ZarokhReplay? replay = null;
        if (f.ReplayWord is uint word)
        {
            var type = f.ReplayRelic is uint hash ? _itemTypesByHash.GetValueOrDefault(hash) : null;
            if (word != 0 && (!ChallengeRelics.Contains(word) || type?.ClassName != "Relic")) return null;
            replay = new(word, type, f.Prize is null ? null : RestoreOffer(f.Prize));
        }
        return new(f.Area, pools, f.Path, f.Cleared, f.Room, wallet, f.Spent, f.Ward, f.Won, replay,
            f.Drop is null ? null : RestoreOffer(f.Drop));
    }

    private void ReadTrialCheckpoint()
    {
        if (TrialCheckpoint?.Read() is not string raw) return;
        TrialSnapshot? restored = null;
        try
        {
            if (raw.Length <= 65536) restored = LoadTrialFile(JsonSerializer.Deserialize<TrialFile>(raw, TrialJson));
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException or OverflowException)
        {
            // A damaged, obsolete or incomplete snapshot is never evidence of trial completion.
        }
        TrialCheckpoint.Write(restored);
    }
}
