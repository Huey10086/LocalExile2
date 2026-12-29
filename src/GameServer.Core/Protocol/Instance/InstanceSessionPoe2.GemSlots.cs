using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Finished skill and spirit gems moved by hand between the inventory and the skill slots (inventory 63): the
/// grid's pick up and place, which the client sends for the slots too (1.0's wire 0x2f and 0x31).</summary>
public sealed partial class InstanceSessionPoe2
{
    // The gem of a slot goes to the empty cursor with its supports, and its skill leaves the character. The bar keeps the
    // slot's skill id: a gem put back there is on its key again.
    private IReadOnlyList<byte[]> TakeGem(uint itemId)
    {
        if (_cursor.Items.Count > 0 || _skillSlots.Find(itemId) is not { } entry || !_gems.ContainsKey(entry.X)) return [];
        byte slot = entry.X;
        uint skillId = InstanceGemsPoe2.GemSkillId(slot);
        var item = SlotItem(slot);
        if (_skillSlots.Remove(entry.Id) is not { } removed) return [];
        var messages = new List<byte[]> { removed };
        if (_cursor.Add(item, 1, 1, 1) is { } held) messages.Add(held);
        messages.AddRange(LeaveSlot(slot));
        _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skillId)] };
        _clientSkills.Remove(skillId);
        messages.Add(SkillsUpdate([], [skillId]));
        messages.AddRange(SupportColoursChanged());
        GemsAndItemsChanged();
        return messages;
    }

    // The held gem goes into a slot; a gem there comes to the cursor with its supports. The client's own check
    // (0x142139840, case 0x14213a350, build 27491293) refuses a support, a slot that is not open, a gem whose
    // requirements the character does not meet, and one that another slot already holds; two tamed beasts may be in (0x14053658b leaves them out).
    private IReadOnlyList<byte[]> PlaceGem(InstanceItemsPoe2.Place place)
    {
        if (_cursor.Items.FirstOrDefault() is not { } held || place.Y != 0 || place.X >= OpenSkillSlots) return [];
        if (_gemTable.FindHash(held.Item.TypeHash) is not { } gem || gem.Kind == Poe2Gems.SupportKind) return [];
        byte slot = (byte)place.X;
        int level = gem.ItemLevel(held.Item.GemExperience);
        if (_gems.Any(g => g.Key != slot && g.Value.Gem.Row == gem.Row && gem.Effect.Id is not (TamedBeastEffect or SpectreEffect)) || !MeetsGemRequirements(gem, level)) return [];
        if (InstanceGemsPoe2.Skill(gem, EquippedLevel(gem, level), slot, HandOf(_player.Skills), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is null) return [];

        var supports = new SortedList<int, (Poe2Gems.Gem Gem, int Level)>();
        for (int i = 0; i < held.Item.Sockets.Count; i++)
            if (held.Item.Sockets[i].Gem is { } nested && _gemTable.FindHash(nested.TypeHash) is { } inner && (inner.Kind == Poe2Gems.SupportKind || gem.Effect.Is("Meta")))
                supports[i] = (inner.As(nested), LevelOf(inner, nested));
        // A socketed gem that a slot cannot use, or the server's data does not have, would be lost: the whole gem stays in the hand.
        if (held.Item.KeptSupports is not null || held.Item.HasUnresolvedSocket || supports.Count != held.Item.Sockets.Count(s => s.Gem is not null) || held.Item.Sockets.Count > InstanceGemsPoe2.MaximumSupportSockets) return [];
        var displaced = _gems.ContainsKey(slot) ? SlotItem(slot) : null;
        var messages = new List<byte[]>();
        messages.AddRange(LeaveSlot(slot));
        _gems[slot] = (gem.As(held.Item, AddedGemQuality()), level);
        EnterSlot(slot);
        if (supports.Count > 0) _supports[slot] = supports;
        _gemItems[slot] = held.Item;
        if (_skillSlots.Place(SlotItem(slot), 1, 1, slot, 0, 1) is { } done) messages.Add(done.Change);
        if (_cursor.Remove(held.Id) is { } gone) messages.Add(gone);
        if (displaced is not null && _cursor.Add(displaced, 1, 1, 1) is { } swapped) messages.Add(swapped);
        if (GemSkill(InstanceGemsPoe2.GemSkillId(slot), HandOf(_player.Skills)) is { } made)
        {
            var skill = WithPanelDamage(made);
            _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skill.Id), skill] };
            _clientSkills.Add(skill.Id);
            messages.Add(SkillsUpdate([skill]));
            messages.Add(SkillListUpdate([skill.Id]));
        }
        messages.AddRange(SupportsCounted());
        messages.AddRange(SupportColoursChanged());
        GemsAndItemsChanged();
        return messages;
    }

    // The gem that was in a slot last.
    private readonly Dictionary<byte, int> _leftSlot = [];

    // Cooldowns and loaded bolts are kept by skill id, which is the slot's: another gem in it does not wait for the last one's (the client sends its use at
    // once). The same gem put back goes on with its own.
    internal void EnterSlot(byte slot)
    {
        if (!_leftSlot.Remove(slot, out int left) || !_gems.TryGetValue(slot, out var g) || g.Gem.Row == left) return;
        foreach (uint skill in _skillCooldowns.Skills.Where(id => InstanceGemsPoe2.SlotOf(id & 0xffff0000) == slot).ToList()) _skillCooldowns.Clear(skill);
        Unload(slot);
    }

    // The slot's gem goes: an action of its skill ends, its persistent buff and minions too.
    internal List<byte[]> LeaveSlot(byte slot)
    {
        OwnKept(slot);
        if (_gems.TryGetValue(slot, out var leaves)) _leftSlot[slot] = leaves.Gem.Row;
        if (!_gems.Remove(slot)) return [];
        if (_spiritVessel?.Skills.Any(copy => copy.Slot == slot) == true) DismissVessel();
        _supports.Remove(slot);
        _gemItems.Remove(slot);
        uint skillId = InstanceGemsPoe2.GemSkillId(slot);
        CancelAttack(observationTime);
        _approach = null;
        if (_held?.SkillId == skillId) _held = null;
        _metPersistent.Remove(slot);
        _chosenPersistent.Remove(slot);
        _switchTold.Remove(skillId);
        SaveSwitches();
        if (!_activePersistent.ContainsKey(slot)) return [];
        return [.. Deactivate(slot, observationTime), .. SpiritMessages()];
    }

    /// <summary>The skill slots open now: every character's, and "Grants 1 additional Skill Slot" of the tree and the worn items, at
    /// most three more (<see cref="InstanceGemsPoe2.AdditionalSkillSlots"/>).</summary>
    public int OpenSkillSlots => InstanceGemsPoe2.OpenSkillSlotCount + AdditionalSkillSlots;

    private const string AdditionalSlotStat = "num_additional_skill_slots";

    private int AdditionalSkillSlots => Poe2PassiveStats.Enabled ? Math.Clamp(S(PassiveStatBag(), AdditionalSlotStat), 0, 3) : 0;

    // A slot whose item came off keeps its gem; the client shows the skill as disabled, and it cannot be used (ours: a persistent
    // one goes off).
    private bool SkillSlotClosed(uint slot) => slot < InstanceGemsPoe2.SkillSlotCount && slot >= OpenSkillSlots;

    // The client's check of a gem (0x14210b480): the character level its level asks for, then its attributes against the
    // character's for gem requirements (0x142918920, changed by the stats of 0x1429186a0). A support asks for no attribute of it; its level is
    // asked at the use (GemUnusable, InstanceSessionPoe2.GemRequirements.cs).
    private bool MeetsGemRequirements(Poe2Gems.Gem gem, int level)
    {
        int needed = gem.AskedLevel(level);
        if (_level < needed) return false;
        var stats = PlayerStatBag();
        if (S(stats, "global_no_attribute_requirements") != 0 || S(stats, "global_skill_gems_no_attribute_requirements") != 0) return true;
        int percent = 100 + S(stats, "global_gem_attribute_requirements_+%") + S(stats, "global_item_attribute_requirements_+%");
        int Of(int share) => (int)Math.Max(0, Math.Round(Poe2Gems.RequiredAttribute(needed, share) * percent / 100.0, MidpointRounding.AwayFromZero));
        var sheet = CurrentSheet();
        int needStrength = Of(gem.Strength), needDexterity = Of(gem.Dexterity), needIntelligence = Of(gem.Intelligence);
        bool strength = sheet.ForGems.Strength >= needStrength;
        bool dexterity = sheet.ForGems.Dexterity >= needDexterity;
        bool intelligence = sheet.ForGems.Intelligence >= needIntelligence;
        // "... of Melee Weapons and Melee Skills" (Jarngreipr), as for the weapons (MeetsRequirements). Inferred: a melee skill is a gem
        // whose skill has the type Melee.
        if (IsMelee(gem))
        {
            if (S(stats, "strength_can_satisfy_dexterity_and_intelligence_requirements_of_melee_weapons_and_skills") != 0)
                (dexterity, intelligence) = (dexterity || sheet.Strength >= needDexterity, intelligence || sheet.Strength >= needIntelligence);
            if (S(stats, "dexterity_can_satisfy_strength_and_intelligence_requirements_of_melee_weapons_and_skills") != 0)
                (strength, intelligence) = (strength || sheet.Dexterity >= needStrength, intelligence || sheet.Dexterity >= needIntelligence);
            if (S(stats, "ignore_strength_requirements_of_melee_weapons_and_skills") != 0) strength = true;
        }
        return strength && dexterity && intelligence;
    }
}
