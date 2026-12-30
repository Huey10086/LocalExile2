using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The skills that allocated passive nodes grant (PassiveSkills GrantedSkill, <see cref="Poe2Passives.Node.GrantedGem"/>):
/// each is a gem of its own inventory (<see cref="InstanceGemsPoe2.AscendancySkillsRow"/>) that comes with the node and goes with
/// it. It takes supports as any skill gem does, but it cannot be moved or cut higher.</summary>
public sealed partial class InstanceSessionPoe2
{
    internal readonly Poe2Inventory _ascendancySkills = new(InstanceGemsPoe2.AscendancySkillsInventoryId, InstanceGemsPoe2.AscendancySkillCount, 1);

    /// <summary>The gems that passive nodes grant, as items; the cell is the slot after <see cref="InstanceGemsPoe2.FirstAscendancySlot"/>.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> AscendancySkills { get { lock (_lock) return [.. _ascendancySkills.Items]; } }

    internal static bool IsGranted(byte slot) => slot >= InstanceGemsPoe2.FirstAscendancySlot;

    // The support sockets of a granted gem at its own level; null for any other gem, and without the table.
    private int? GrantedSockets(byte slot) =>
        IsGranted(slot) && _gems.TryGetValue(slot, out var g) && Poe2ModSkills.Current.SocketsAt(g.Level) is > 0 and var open ? open : null;

    private Poe2Inventory GemInventory(byte slot) => IsGranted(slot) ? _ascendancySkills : _skillSlots;

    private static byte GemCell(byte slot) => IsGranted(slot) ? (byte)(slot - InstanceGemsPoe2.FirstAscendancySlot) : slot;

    // The gem that an item of either gem inventory is (item ids are unique in their inventory only).
    private (Poe2Inventory.Entry Entry, byte Slot)? SlottedGem(uint inventoryId, uint itemId)
    {
        bool granted = inventoryId == _ascendancySkills.InventoryId;
        if ((granted ? _ascendancySkills : _skillSlots).Find(itemId) is not { } entry) return null;
        byte slot = (byte)(entry.X + (granted ? InstanceGemsPoe2.FirstAscendancySlot : 0));
        return _gems.ContainsKey(slot) ? (entry, slot) : null;
    }

    // The gem rows that these allocations grant, each once.
    private List<Poe2Gems.Gem> GrantedGems(IEnumerable<KeyValuePair<ushort, ushort>> allocated)
    {
        var granted = new List<Poe2Gems.Gem>();
        foreach (var (node, choice) in allocated.OrderBy(p => p.Key))
            if (_passiveNodes.Effective(node, _passiveTree.Counting(node, choice, _player.ClassRow, _ascendancyClass).Choice)?.GrantedGem is { } id
                && _gemTable.Gems.FirstOrDefault(g => g.Id == id) is { } gem && granted.All(g => g.Row != gem.Row))
                granted.Add(gem);
        return granted;
    }

    /// <summary>The level a granted gem has: the highest of the 20 a gem reaches by itself whose required level the character has.
    /// Inferred: no table names the rule; a level 88 character's Mirage Deadeye is level 19 in Path of Building.</summary>
    public static int GrantedGemLevel(int characterLevel) =>
        Math.Max(1, Poe2Gems.RegularRequiredLevel.Count(required => required <= characterLevel));

    // Whether the inventory has room for the supports of the granted gems that go when these allocations are all that is left.
    private bool RoomForGrantedSupports(IEnumerable<KeyValuePair<ushort, ushort>> left)
    {
        var stay = GrantedGems(left).Select(g => g.Row).ToHashSet();
        int supports = _gems.Where(g => IsGranted(g.Key) && !stay.Contains(g.Value.Gem.Row))
            .Sum(g => _supports.TryGetValue(g.Key, out var s) ? s.Count : 0);
        return supports == 0 || _mainInventory.CanHold(null, [.. Enumerable.Repeat(((byte)1, (byte)1), supports)]);
    }

    // The granted gems follow the allocated nodes and the character's level. Supports of a gem that goes return to the main
    // inventory; without room for one it stays in the save, in the slot it had, until there is room on entering.
    // entering: the skills go with the player object, so only the items are messages.
    internal List<byte[]> SyncGrantedGems(bool entering = false)
    {
        var messages = new List<byte[]>();
        var wanted = GrantedGems(_passives);
        int level = GrantedGemLevel(_level);
        bool changed = false;
        foreach (byte slot in _gems.Keys.Where(IsGranted).ToList())
        {
            var (gem, had) = _gems[slot];
            if (wanted.RemoveAll(g => g.Row == gem.Row) == 0)
            {
                messages.AddRange(RemoveGranted(slot));
                changed = true;
            }
            else if (had != level && _ascendancySkills.Items.FirstOrDefault(e => e.X == GemCell(slot)) is { } entry)
            {
                _gems[slot] = (gem, level);
                messages.AddRange(RenewSlottedGem(entry.Id, slot));
                if (!entering) GemChanged(slot);
                changed = true;
            }
        }
        var added = new List<GrantedSkillPoe2>();
        foreach (var gem in wanted)
        {
            byte slot = Enumerable.Range(InstanceGemsPoe2.FirstAscendancySlot, InstanceGemsPoe2.AscendancySkillCount)
                .Select(s => (byte)s).FirstOrDefault(s => !_gems.ContainsKey(s));
            if (slot == 0) { PassiveLog?.Invoke($"no cell left for the granted skill {gem.Name}"); continue; }
            OwnKept(slot);
            _gems[slot] = (gem, level);
            if (SocketItem(slot) is { } item) messages.Add(item);
            changed = true;
            if (GemSkill(InstanceGemsPoe2.GemSkillId(slot), HandOf(_player.Skills)) is { } skill) added.Add(WithPanelDamage(skill));
            else PassiveLog?.Invoke($"the granted skill {gem.Name} has no skill record");
        }
        if (added.Count > 0)
        {
            var ids = added.Select(s => s.Id).ToHashSet();
            _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => !ids.Contains(s.Id)), .. added] };
            _clientSkills.UnionWith(ids);
            if (!entering) messages.AddRange([SkillsUpdate(added), SkillListUpdate(ids)]);
        }
        if (changed) GemsAndItemsChanged();
        return messages;
    }

    private List<byte[]> RemoveGranted(byte slot)
    {
        var messages = new List<byte[]>();
        var kept = new List<SavedGem>();
        var sockets = SlotItem(slot).Sockets;
        for (int i = 0; i < sockets.Count; i++)
            if (sockets[i].Gem is { } gem)
            {
                if (_mainInventory.Add(gem, 1, 1, 1) is { } returned) messages.Add(returned);
                else kept.Add(GemsToSave().First(g => g.Slot == slot && g.Socket == i));   // the one in play is before those kept earlier
            }
        _unknownGems = [.. _unknownGems, .. kept];
        if (_ascendancySkills.Items.FirstOrDefault(e => e.X == GemCell(slot)) is { } entry && _ascendancySkills.Remove(entry.Id) is { } removed)
            messages.Add(removed);
        messages.AddRange(LeaveSlot(slot));
        uint skillId = InstanceGemsPoe2.GemSkillId(slot);
        _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => (s.Id & ~FurtherSkill) != skillId)] };
        _clientSkills.Remove(skillId);
        messages.Add(SkillsUpdate([], [skillId]));
        return messages;
    }

    // On entering: the tree is known only after the session was made, so the granted gems join the entering messages here.
    private void EnterWithGrantedGems()
    {
        _gemChanges.AddRange(SyncGrantedGems(entering: true));
        EnterWithSquire();
        ReturnKeptGems();
    }
}
