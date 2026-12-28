using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>A character's gems between its save, which names each by its item hash (<see cref="SavedGem"/>), and the session,
/// which has them by the row of the loaded gem table (<see cref="Poe2Gems.Encode"/>). It reads every form a save has had:
/// gems alone; with a skill gem's quality as that gem again in <see cref="Poe2Gems.QualitySocket"/>, its level the quality;
/// and with the gem's item (<see cref="SavedGem.Item"/>), the only form still written. Lists of rows from before are named by
/// <see cref="Poe2GemRows055"/> first.</summary>
public static class Poe2SavedGems
{
    /// <summary>Which gems are in play: in each slot the first skill gem the table has, in each of its sockets the first gem of its own
    /// that fits. The others are kept, to be saved again; a support of another gem than the slot's then names it
    /// (<see cref="SavedGem.Host"/>), or it could not be told from that one's.</summary>
    public static (IReadOnlyList<SavedGem> InPlay, IReadOnlyList<SavedGem> Kept) Split(Poe2Gems table, IEnumerable<SavedGem> saved)
    {
        var all = saved.ToList();
        var skills = all.Where(g => g.Socket is null).ToLookup(g => g.Slot);
        var taken = new HashSet<(int Slot, int Socket)>();
        List<SavedGem> inPlay = [], kept = [];
        foreach (var g in all)
        {
            var main = g.Slot is >= 0 and < InstanceGemsPoe2.GemSlotCount ? skills[g.Slot].FirstOrDefault(s => table.FindHash(s.TypeHash) is not null) : null;
            var owner = g.Socket is null ? g
                : g.Socket == Poe2Gems.QualitySocket ? skills[g.Slot].FirstOrDefault(s => s.TypeHash == g.TypeHash)
                : g.Host is { } host ? skills[g.Slot].LastOrDefault(s => s.TypeHash == host) : skills[g.Slot].FirstOrDefault();
            bool Fits(int socket) => socket == Poe2Gems.QualitySocket || socket is >= 0 and < InstanceGemsPoe2.MaximumSupportSockets
                && table.FindHash(g.TypeHash) is { } gem && (gem.Kind == Poe2Gems.SupportKind || table.FindHash(main!.TypeHash)!.Effect.Is("Meta"));
            if (main is not null && ReferenceEquals(owner, main) && (g.Socket is not { } at || Fits(at) && taken.Add((g.Slot, at)))) inPlay.Add(g);
            else if (g.Host is null && g.Socket is not (null or Poe2Gems.QualitySocket) && main is not null && !ReferenceEquals(owner, main)) kept.Add(g with { Host = owner!.TypeHash });
            else kept.Add(g);
        }
        return (inPlay, kept);
    }

    /// <summary>The session's list: the gems in play. The others go to <paramref name="unknown"/> (<see cref="Split"/>).</summary>
    public static IReadOnlyList<int> ToRows(Poe2Gems table, IEnumerable<SavedGem> saved, out IReadOnlyList<SavedGem> unknown)
    {
        var rows = new List<int>();
        (var inPlay, unknown) = Split(table, saved);
        foreach (var g in inPlay)
            if (g.Socket == Poe2Gems.QualitySocket) rows.Add(Poe2Gems.EncodeQuality(g.Level, g.Slot));
            else
            {
                int row = table.FindHash(g.TypeHash)!.Row;
                rows.Add(g.Socket is int socket ? Poe2Gems.EncodeSupport(row, g.Level, g.Slot, socket) : Poe2Gems.Encode(row, g.Level, g.Slot));
                if (g.Socket is null && g.Item?.Craft?.Quality is > 0 and var quality) rows.Add(Poe2Gems.EncodeQuality(quality, g.Slot));
            }
        return rows;
    }
}
