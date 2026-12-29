using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // A granted skill's gem with the sockets of its level, and how many of them count.
    private Item Socketed(Item innate) => _gemTable.FindHash(innate.TypeHash) is { } gem ? Poe2ModSkills.Current.Socketed(innate, gem.ItemLevel(innate.GemExperience)) : innate;
    private int OpenSockets(Item innate) => _gemTable.FindHash(innate.TypeHash) is { } gem ? Poe2ModSkills.Current.Open(innate, gem.ItemLevel(innate.GemExperience)) : innate.Sockets.Count;

    private IEnumerable<(Poe2Gems.Gem Gem, int Level)> InherentSupports(Item innate) => NestedGems(innate).Values;

    // The gems that count in a granted skill's sockets, by socket: supports, and what a meta skill takes, that with its quality.
    private SortedList<int, (Poe2Gems.Gem Gem, int Level)> NestedGems(Item innate)
    {
        var skill = _gemTable.FindHash(innate.TypeHash);
        var gems = new SortedList<int, (Poe2Gems.Gem Gem, int Level)>();
        for (int i = 0; i < Math.Min(innate.Sockets.Count, OpenSockets(innate)); i++)
            if (innate.Sockets[i].Gem is { } nested && _gemTable.FindHash(nested.TypeHash) is { } gem && (gem.Kind == Poe2Gems.SupportKind || skill is not null && SocketsInto(skill, gem)))
                gems[i] = (gem.Kind == Poe2Gems.SupportKind ? gem : AtQuality(gem, nested), ItemGemLevel(gem, nested));
        return gems;
    }

    private static int ItemGemLevel(Poe2Gems.Gem gem, Item item) =>
        gem.Kind == Poe2Gems.SupportKind ? gem.SupportLevel(item.GemExperience) : gem.ItemLevel(item.GemExperience);

    // The index is the granted skill's among the item's (Echo's Reflection, the modifiers': Poe2ModSkills, or the base's: Poe2GrantedSkillItems). Never fall back to the weapon's jewel sockets or grid moves
    // on an invalid index, wrong item, stale host id, or an unsupported grant.
    private IReadOnlyList<byte[]> SocketInherentSupport(InstanceGemsPoe2.SocketClick click, NewSupport? cut = null)
    {
        var inventory = IsBag(click.InventoryId) ? _mainInventory : EquipmentOf(click.InventoryId);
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
                || support.Kind != Poe2Gems.SupportKind && !(SocketsInto(skill, support) && MeetsGemRequirements(support, ItemGemLevel(support, made.Item)))
                || slots.Any(s => s.Gem?.TypeHash == made.Item.TypeHash)) return [];
            int level = ItemGemLevel(support, made.Item);
            var inside = InherentSupports(innate).ToList();
            if (support.At(level) is not { StatSetRows.Count: > 0 }
                || support.Kind == Poe2Gems.SupportKind && (!inside.Select(s => s.Gem).Where(g => g.Kind != Poe2Gems.SupportKind).Prepend(skill)      // a meta skill's support it or a skill in it
                        .Any(g => SupportsPoe2.Taken(g, [.. inside.Where(s => s.Gem.Kind == Poe2Gems.SupportKind), (support, level)]).Any(s => s.Gem.Row == support.Row))
                    || SupportRefused(support, inside.Select(s => s.Gem)) is not null)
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
