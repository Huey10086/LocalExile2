using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // A granted skill's gem with the sockets of its level, and how many of them count.
    private Item Socketed(Item innate) => _gemTable.FindHash(innate.TypeHash) is { } gem ? Poe2ModSkills.Current.Socketed(innate, gem.ItemLevel(innate.GemExperience)) : innate;
    private int OpenSockets(Item innate) => _gemTable.FindHash(innate.TypeHash) is { } gem ? Poe2ModSkills.Current.Open(innate, gem.ItemLevel(innate.GemExperience)) : innate.Sockets.Count;

    private IEnumerable<(Poe2Gems.Gem Gem, int Level)> InherentSupports(Item innate)
    {
        var skill = _gemTable.FindHash(innate.TypeHash);
        foreach (var socket in innate.Sockets.Take(OpenSockets(innate)))
            if (socket.Gem is { } nested && _gemTable.FindHash(nested.TypeHash) is { } gem && (gem.Kind == Poe2Gems.SupportKind || skill is not null && SocketsInto(skill, gem)))
                yield return (gem, ItemGemLevel(gem, nested));
    }

    private static int ItemGemLevel(Poe2Gems.Gem gem, Item item) =>
        gem.Kind == Poe2Gems.SupportKind ? gem.SupportLevel(item.GemExperience) : gem.ItemLevel(item.GemExperience);

    // The index is the granted skill's among the item's (Echo's Reflection, the modifiers': Poe2ModSkills, or the base's: Poe2GrantedSkillItems). Never fall back to the weapon's jewel sockets or grid moves
    // on an invalid index, wrong item, stale host id, or an unsupported grant.
    private IReadOnlyList<byte[]> SocketInherentSupport(InstanceGemsPoe2.SocketClick click, NewSupport? cut = null)
    {
        var inventory = click.InventoryId == _mainInventory.InventoryId ? _mainInventory : EquipmentOf(click.InventoryId);
        if (inventory?.Find(click.ItemId) is not { } host || !host.Item.Identified
            || host.Item.SentSkills.ElementAtOrDefault(click.InherentSkill) is not { } innate
            || _gemTable.FindHash(innate.TypeHash) is not { } skill) return [];
        var slots = innate.Sockets.ToArray();
        // A support just cut without a chosen socket takes the first empty one (-1: none).
        int index = cut is not null && click.Socket == InstanceGemsPoe2.Absent ? Array.FindIndex(slots, s => s.IsEmpty)
            : click.Socket < slots.Length ? (int)click.Socket : -1;
        if (index < 0) return [];
        byte[] cursor;
        if (click.Place)
        {
            if (!slots[index].IsEmpty || index >= OpenSockets(innate) || (cut ?? HeldSupport()) is not { } made
                || made.Item.StackSize != 1 || !made.Item.Components.Contains("SkillGem")
                || _gemTable.FindHash(made.Item.TypeHash) is not { } support
                || support.Kind != Poe2Gems.SupportKind && !SocketsInto(skill, support)
                || slots.Any(s => s.Gem?.TypeHash == made.Item.TypeHash)) return [];
            int level = ItemGemLevel(support, made.Item);
            if (support.At(level) is not { StatSetRows.Count: > 0 }
                || support.Kind == Poe2Gems.SupportKind && (!SupportsPoe2.Taken(skill, [.. InherentSupports(innate), (support, level)]).Any(s => s.Gem.Row == support.Row)
                    || SupportRefused(support, InherentSupports(innate).Select(s => s.Gem)) is not null)
                || made.Take() is not { } removed) return [];
            cursor = removed;
            slots[index] = slots[index] with { Gem = made.Item };
        }
        else
        {
            if (slots[index].Gem is not { } support || _cursor.Items.Count != 0
                || _cursor.Add(support, 1, 1, 1) is not { } added) return [];
            cursor = added;
            slots[index] = slots[index] with { Gem = null };
        }
        var updated = host.Item with { InherentSkills = [.. host.Item.SentSkills.Select((s, i) => i == click.InherentSkill ? Socketed(innate with { Sockets = slots }) : s)], Foresight = 0 };
        var change = inventory.Replace(host.Id, updated)!;
        ItemsChanged();
        return EquipmentOf(click.InventoryId) is not null ? [cursor, change, .. EquipmentChanged()] : [cursor, change];
    }
}
