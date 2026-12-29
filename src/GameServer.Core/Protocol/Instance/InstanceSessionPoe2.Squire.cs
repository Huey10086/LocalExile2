using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Squire (<see cref="Poe2Squire"/>). Being summoned, dying and coming back are any persistent companion's
/// (InstanceSessionPoe2.MinionSkills.cs). Here:
/// <list type="bullet">
/// <item><b>His equipment</b>: always loaded and saved, and shown to the client and moved only with the switch. An item needs his level
/// and his attributes. It stays, saved and untouched, while the node is not allocated (ours: no rule of the game's was found).</item>
/// <item><b>His values</b>: all attributes from his gem's level, 25 more to each attribute for every socketed gem that requires it,
/// twice that for a gem of one attribute; the worn items' global stats count for him and not for the player (inferred); an item
/// whose requirements he no longer meets gives nothing, as the player's (ours).</item>
/// <item><b>His life</b>: the minion's of his type and level with the items' flat life. Increases of it are Toughness.</item>
/// <item><b>The client</b>: it finds his object by the variable <c>mercenary</c>, and then reads his life and attributes from that; while
/// he is not there, the panel reads them from the minion entry of the player's skill record.</item>
/// </list>
/// How he fights is in InstanceSessionPoe2.SquireFights.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private readonly Dictionary<byte, Poe2Inventory> _squireGear = Poe2Squire.Rows.ToDictionary(row => row,
        row => new Poe2Inventory(InstanceInventoriesPoe2.InventoryId(row), InstanceInventoriesPoe2.PlayerDefaults[row].Width, InstanceInventoriesPoe2.PlayerDefaults[row].Height));

    /// <summary>What the Squire wears, by Inventories row (an empty list for an empty row).</summary>
    public IReadOnlyDictionary<byte, IReadOnlyList<Poe2Inventory.Entry>> SquireWorn
    {
        get { lock (_lock) return _squireGear.ToDictionary(e => e.Key, e => (IReadOnlyList<Poe2Inventory.Entry>)[.. e.Value.Items]); }
    }

    // ---- his equipment ----

    private byte? SquireRowOf(uint inventoryId)
    {
        foreach (var (row, inventory) in _squireGear) if (inventory.InventoryId == inventoryId) return row;
        return null;
    }

    // For a click: only while he is there to wear it.
    private Poe2Inventory? SquireGearOf(uint inventoryId) =>
        SquireRowOf(inventoryId) is byte row && SquireSlot() is not null ? _squireGear[row] : null;

    // A saved item back in its row; false when it does not belong there or the row is taken (it then goes the way of any other item).
    private bool RestoreSquires(Item item, Poe2Items.ItemType type, uint inventoryId)
    {
        if (SquireRowOf(inventoryId) is not byte row || _squireGear[row].Items.Count > 0 || !Poe2Squire.Fits(type, row)
            || _squireGear[row].Restore(item, type.Width, type.Height, 0, 0) is not { } change) return false;
        if (Poe2Squire.Enabled) _equipmentChanges.Add(change);
        return true;
    }

    private IEnumerable<SavedItem> SaveSquires() => Poe2Squire.Rows.SelectMany(row => _squireGear[row].Items.Select(e => Saved(_squireGear[row].InventoryId, e)));

    private Poe2Items.ItemType? SquireWears(byte row) =>
        _squireGear[row].Items.FirstOrDefault() is { } e ? _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) : null;

    // That the hands go together as a player's without a keystone is inferred.
    private bool SquireCanWear(Item item, Poe2Items.ItemType type, byte row)
    {
        if (!Poe2Squire.Fits(type, row) || SquireSlot() is not byte slot || !MakeSquire(slot).Meets(item, type, _modTable)) return false;
        return row switch
        {
            Poe2Squire.WeaponRow => Poe2Equipment.Together(type, SquireWears(Poe2Squire.OffhandRow)),
            Poe2Squire.OffhandRow => SquireWears(Poe2Squire.WeaponRow) is { } main ? Poe2Equipment.Together(main, type)
                : Poe2Equipment.KindOf(type) == Poe2Equipment.Kind.Offhand,
            _ => true,
        };
    }

    // ---- his values ----

    private sealed record Squire(int Level, int Strength, int Dexterity, int Intelligence, IReadOnlyDictionary<string, int> Gear, int Armour, int Evasion, int EnergyShield)
    {
        public bool Meets(Item item, Poe2Items.ItemType type, Poe2ModTable mods)
        {
            var needs = Poe2ItemProperties.Requirements(item, type, mods, Poe2Uniques.Current);
            return Level >= (item.RequiredLevel ?? 0) && Strength >= needs.Strength && Dexterity >= needs.Dexterity && Intelligence >= needs.Intelligence;
        }

        public int Of(string stat) => Gear.GetValueOrDefault(stat);

        // His skills, made when first asked for; From: the worn items, the gems in his sockets and his gem's level.
        public IReadOnlyList<SquireSkill>? Skills { get; set; }
        public required IReadOnlyList<object> From { get; init; }

        public bool Same(Squire o) => (Level, Strength, Dexterity, Intelligence, Armour, Evasion, EnergyShield) == (o.Level, o.Strength, o.Dexterity, o.Intelligence, o.Armour, o.Evasion, o.EnergyShield)
            && From.SequenceEqual(o.From) && Gear.Count == o.Gear.Count && Gear.All(e => o.Gear.TryGetValue(e.Key, out int v) && v == e.Value);
    }

    // level, mercenary_companion_level_equals_player_level_minus_1 and life_unreserved.
    internal const uint LevelKey = 1;
    internal static uint LevelBelowThePlayersKey => Poe2Build.Stat(LevelBelow100);
    internal static uint LifeUnreservedKey => Poe2Build.Stat(LifeUnreserved100);
    private const uint LevelBelow100 = 0x6b5a, LifeUnreserved100 = 0x2620;

    private Squire? _squire;
    private double _nextSquire;
    private uint _squireTold;                                   // the object the client's `mercenary` names
    private IReadOnlyList<(uint Key, int Value)> _squireEntry = [];

    // The slot of his gem, while he can be summoned.
    private byte? SquireSlot()
    {
        if (Poe2Squire.Enabled) foreach (var (slot, g) in _gems) if (g.Gem.Effect.Id == Poe2Squire.Effect) return slot;
        return null;
    }

    private bool IsSquire(uint skillId) => InstanceGemsPoe2.SlotOf(skillId) is < InstanceGemsPoe2.GemSlotCount and var slot
        && _gems.TryGetValue((byte)slot, out var g) && g.Gem.Effect.Id == Poe2Squire.Effect;

    private static bool IsSquire(Minion m) => m.Monster.VarietyId == Poe2Squire.Variety;

    private Squire? SquireNow() => _squire ??= SquireSlot() is byte slot ? MakeSquire(slot) : null;

    // His check of a skill gem for his socket: "Can only use Melee Attacks, Warcries and Marks", the player's level and his own attributes.
    private bool SquireMeetsGem(byte slot, Poe2Gems.Gem gem, int level)
    {
        if (!gem.Is("Warcry") && !gem.Is("Mark") && !(gem.Is("Melee") && gem.Is("Attack"))) return false;
        int needed = gem.AskedLevel(level);
        if (_level < needed) return false;
        var he = MakeSquire(slot, gem);
        int Of(int share) => Poe2Gems.RequiredAttribute(needed, share);
        return he.Strength >= Of(gem.Strength) && he.Dexterity >= Of(gem.Dexterity) && he.Intelligence >= Of(gem.Intelligence);
    }

    // `also`: a gem that is about to be socketed.
    private Squire MakeSquire(byte slot, Poe2Gems.Gem? also = null)
    {
        var (gem, own) = _gems[slot];
        var level = gem.At(EquippedLevel(gem, own, slot))?.Combat;
        int all = gem.Effect.Stat(level, 0, "additional_all_attributes"), each = gem.Effect.Stat(level, 0, "mercenary_companion_attributes_per_socketed_gem_of_attribute");
        var (strength, dexterity, intelligence) = (all, all, all);
        foreach (var socketed in SupportsOf(slot).Select(s => s.Gem).Concat(also is null ? [] : [also]))
        {
            int kinds = (socketed.Strength > 0 ? 1 : 0) + (socketed.Dexterity > 0 ? 1 : 0) + (socketed.Intelligence > 0 ? 1 : 0), adds = kinds == 1 ? each * 2 : each;
            if (socketed.Strength > 0) strength += adds;
            if (socketed.Dexterity > 0) dexterity += adds;
            if (socketed.Intelligence > 0) intelligence += adds;
        }
        var worn = Poe2Squire.Rows.Where(row => SquireWears(row) is not null).ToHashSet();
        while (true)
        {
            var gear = new Dictionary<string, int>(StringComparer.Ordinal);
            int armour = 0, evasion = 0, shield = 0;
            foreach (byte row in worn)
            {
                var (item, type) = (_squireGear[row].Items[0].Item, SquireWears(row)!);
                foreach (var (id, value) in Poe2ItemProperties.Stats(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash))
                    if (!id.StartsWith("local_", StringComparison.Ordinal)) gear[id] = gear.GetValueOrDefault(id) + value;
                var (a, e, es) = Poe2ItemProperties.Defences(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash);
                (armour, evasion, shield) = (armour + a, evasion + e, shield + es);
            }
            var (s, d, i) = Poe2CharacterStats.AttributesOf(gear, strength, dexterity, intelligence);
            var made = new Squire(Poe2Squire.LevelAt(_level), s, d, i, gear, armour, evasion, shield)
            {
                From = [.. Poe2Squire.Rows.SelectMany(row => _squireGear[row].Items.Select(e => (object)e.Item)), .. SupportsOf(slot).Select(g => (object)(g.Gem, g.Level)), EquippedLevel(gem, own, slot)],
            };
            if (worn.RemoveWhere(row => !made.Meets(_squireGear[row].Items[0].Item, SquireWears(row)!, _modTable)) == 0) return made;
        }
    }

    // His type with what he wears: the items' flat life joins his own before any "more" (0x54ba is the client's whole base life).
    private Poe2Monster SquireType(Poe2Monster type) =>
        SquireNow() is not { } squire ? type : type with
        {
            Attack = SquireArms(squire).Attack,
            Object = type.Object with
            {
                Life = (uint)Math.Max(1, type.Object.Life + squire.Of("base_maximum_life")), Skills = SquireArms(squire).Records, Held = SquireLook(),
                ExtraStats = [.. type.Object.ExtraStats, .. AttributesTold(squire)],
            },
        };

    // Once he is out (the player's variable `mercenary`) the client takes his attributes from his own object's Stats and no longer from
    // the skill's record: the panel (0x140549ec0, 0x140f24850: 0x232, 0x238, 0x235) and what an item or a gem asks of him (0x141a2cf20,
    // 0x14214c790), which is compared with the stats for requirements, as the player's. Without them the panel showed 0 for all
    // three and the client let him wear nothing (live 2026-12-29). His level there is `level` less one, and 0 without
    // mercenary_companion_level_equals_player_level_minus_1 (0x140549f4e): so `level` is the player's.
    private static IReadOnlyList<(uint Key, int Value)> AttributesTold(Squire he) =>
    [
        (LevelKey, he.Level + 1), (LevelBelowThePlayersKey, 1),
        (Poe2CharacterStats.Strength, he.Strength), (Poe2CharacterStats.Dexterity, he.Dexterity), (Poe2CharacterStats.Intelligence, he.Intelligence),
        (Poe2CharacterStats.StrengthForRequirements, he.Strength), (Poe2CharacterStats.DexterityForRequirements, he.Dexterity),
        (Poe2CharacterStats.IntelligenceForRequirements, he.Intelligence),
        (Poe2CharacterStats.StrengthForGemRequirements, he.Strength), (Poe2CharacterStats.DexterityForGemRequirements, he.Dexterity),
        (Poe2CharacterStats.IntelligenceForGemRequirements, he.Intelligence),
    ];

    // The final defences of his panel, as the player's sheet gets its own (InstanceSessionPoe2.SheetDefences.cs): the client derives none of them,
    // and showed 0 % for each resistance (live 2026-12-29). They are the numbers a hit on him is reckoned with.
    private IEnumerable<(uint Key, int Value)> SquireDefencesTold(Minion m, double now)
    {
        foreach (var (type, keys) in ResistanceKeys)
        {
            var (uncapped, maximum) = AllyResistanceSums(m, type, now);
            yield return (keys.Capped, Poe2CombatRules.CappedResistance(uncapped, maximum));
            yield return (keys.Uncapped, uncapped);
            yield return (keys.Maximum, Math.Min(Poe2CombatRules.AbsoluteMaxResistance, maximum));
        }
        yield return (Poe2CharacterStats.Armour, (int)Math.Round(AllyArmour(m, now), MidpointRounding.AwayFromZero));
        yield return (Poe2CharacterStats.EvasionRating, (int)Math.Round(AllyEvasion(m, now), MidpointRounding.AwayFromZero));
        int block = SquireBlock(m);
        yield return (BlockKey, block);
        foreach (uint key in BlockShownKeys) yield return (key, block);
    }

    // His increased maximum life, which is Toughness: the player's for its minions and companions, and his items'.
    private double SquireTaken(Minion m) => !IsSquire(m) || SquireNow() is not { } squire ? 1 : Poe2Squire.DamageTaken(squire.Of("maximum_life_+%")
        + (int)Math.Round((MinionIncrease("minion_maximum_life_+%") - 1) * 100) + CompanionStat(m, "companion_maximum_life_+%"));

    // His chance to block, whole percents, by the player's rule: his shield's own with what his items add, at most 50.
    private int SquireBlock(Minion m)
    {
        if (!IsSquire(m) || SquireNow() is not { } squire || squire.Of("cannot_block") != 0) return 0;
        int own = SquireHand(Poe2Squire.OffhandRow) is { Weapon: null } type
            ? Poe2ItemProperties.Block(_squireGear[Poe2Squire.OffhandRow].Items[0].Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) : 0;
        return Poe2CombatRules.BlockChance(own + squire.Of("additional_block_%"), squire.Of("block_chance_+%"), squire.Of("additional_maximum_block_%"));
    }

    // What his items and his gem's flag minion_elemental_resistance_30% add to a resistance.
    private int SquireResistance(Minion m, Poe2DamageType type)
    {
        if (!IsSquire(m) || SquireNow() is not { } squire) return 0;
        string own = type switch
        {
            Poe2DamageType.Fire => "base_fire_damage_resistance_%", Poe2DamageType.Cold => "base_cold_damage_resistance_%",
            Poe2DamageType.Lightning => "base_lightning_damage_resistance_%", _ => "base_chaos_damage_resistance_%",
        };
        bool elemental = type != Poe2DamageType.Chaos;
        return squire.Of(own) + (elemental ? squire.Of("base_resist_all_elements_%") + (GemOf(m.SkillId)?.Gem.Effect.Flag(0, "minion_elemental_resistance_30%") == true ? 30 : 0) : 0)
            + ResistancePairs.Where(p => p.First == type || p.Second == type).Sum(p => squire.Of(p.Stat));
    }

    private double SquireArmour(Minion m) => IsSquire(m) && SquireNow() is { } squire ? squire.Armour * Math.Max(0, 1 + squire.Of("physical_damage_reduction_rating_+%") / 100.0) : 0;
    private double SquireEvasion(Minion m) => IsSquire(m) && SquireNow() is { } squire ? squire.Evasion * Math.Max(0, 1 + squire.Of("evasion_rating_+%") / 100.0) : 0;
    private double SquireShield(Minion m) => IsSquire(m) && SquireNow() is { } squire
        ? (squire.EnergyShield + squire.Of("base_maximum_energy_shield")) * Math.Max(0, 1 + squire.Of("maximum_energy_shield_+%") / 100.0) : 0;

    // ---- the client and the changes while he is out ----

    // The minion entry of his skill's record: the client builds it on the values of his type and level, and his panel reads his life
    // and his attributes from it.
    private GrantedSkillPoe2 WithSquire(GrantedSkillPoe2 skill)
    {
        if (!Poe2Squire.Enabled || !IsSquire(skill.Id) || SquireNow() is not { } squire
            || SkillKind(skill.Id) is not { Info.Variety: { } variety } kind || SkillMinionType(variety, kind.Combat) is not { } type) return skill;
        int life = _minions.Find(m => m.SkillId == skill.Id)?.MaximumLife ?? (int)SquireType(type).Object.Life;
        return skill with
        {
            Minions = [[(Poe2CharacterStats.MaximumLife, life), (Poe2CharacterStats.Strength, squire.Strength),
                (Poe2CharacterStats.Intelligence, squire.Intelligence), (Poe2CharacterStats.Dexterity, squire.Dexterity),
                (LifeUnreservedKey, life)]],        // the life beside the maximum while he is not there (0x140f2567f); 0 without it
        };
    }

    // The record of a saved gem was made before the session: with his values from the start.
    private void EnterWithSquire()
    {
        if (SquireSlot() is byte slot && GemSkill(InstanceGemsPoe2.GemSkillId(slot), HandOf(_player.Skills)) is { Minions: [var entry] } skill)
            (_player, _squireEntry) = (_player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skill.Id), skill] }, entry);
    }

    /// <summary>How often his values are worked out again (seconds; ours).</summary>
    public const double SquireStepSeconds = 0.25;

    private IEnumerable<byte[]> SquireTick(double now)
    {
        if (now < _nextSquire) yield break;
        _nextSquire = now + SquireStepSeconds;
        if (SquireSlot() is not byte slot) { (_squire, _squireEntry, _squireTold) = (null, [], 0); yield break; }
        var before = _squire;
        double had = before?.Of("base_maximum_life") ?? 0;
        var squire = MakeSquire(slot);
        bool same = before is not null && squire.Same(before);
        if (same) squire = before!;
        _squire = squire;
        uint skillId = InstanceGemsPoe2.GemSkillId(slot);
        if (_minions.Find(m => m.SkillId == skillId) is { Life: > 0 } out_)
        {
            if (out_.Monster.Level != squire.Level)
                foreach (var m in SquireGrows(out_, now)) yield return m;
            else if (squire.Of("base_maximum_life") - had is not 0 and var change)
                foreach (var m in SquireLife(out_, change)) yield return m;
            if (!same && _minions.Find(m => m.SkillId == skillId) is { } armed)
            {
                foreach (var m in SquireLearns(armed, squire)) yield return m;
                foreach (var m in SquireRearms(armed, squire)) yield return m;
            }
        }
        if (_minions.Find(m => m.SkillId == skillId) is { } there && there.Id != _squireTold)
        {
            _squireTold = there.Id;
            yield return InstanceGealPoe2.SetValues(there.Id, ("mercenary_owner", InstanceGealPoe2.Value.Object(PlayerId)));
            yield return InstanceGealPoe2.SetValues(PlayerId, ("mercenary", InstanceGealPoe2.Value.Object(there.Id)));
        }
        if (GemSkill(skillId, HandOf(_player.Skills)) is { Minions: [var entry] } skill && !entry.SequenceEqual(_squireEntry))
        {
            _squireEntry = entry;
            _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skillId), skill] };
            yield return InstanceGemsPoe2.ActorSkills(PlayerId, [skill]);
        }
    }

    // A gem or an item of other attributes: his object has the new ones.
    private static IEnumerable<byte[]> SquireLearns(Minion m, Squire he)
    {
        var told = AttributesTold(he);
        if (told.All(t => m.Monster.Object.ExtraStats.Contains(t))) return [];
        m.Monster = m.Monster with
        {
            Object = m.Monster.Object with { ExtraStats = [.. m.Monster.Object.ExtraStats.Where(s => told.All(t => t.Key != s.Key)), .. told] },
        };
        return InstanceCombatPoe2.StatsUpdate(m.Id, m.Monster.Object.WeaponSets, told);
    }

    // An item with life put on or taken off: his maximum follows, and what he has lost stays lost (ours).
    private static List<byte[]> SquireLife(Minion m, double flat)
    {
        int before = m.MaximumLife, maximum = (int)Math.Max(1, Math.Round(before + flat * m.LifeMore, MidpointRounding.AwayFromZero));
        m.Monster = m.Monster with { Object = m.Monster.Object with { Life = (uint)maximum } };
        m.Life = Math.Clamp(m.Life + maximum - before, 1, maximum);
        return [.. InstanceCombatPoe2.StatsUpdate(m.Id, m.Monster.Object.WeaponSets, [(Poe2CharacterStats.MaximumLife, maximum)]), InstanceCombatPoe2.LifeUpdate(m.Id, m.Life)];
    }

    // The player is of another level, and his is part of his object's type: he is made again where he stands, with the same share of
    // his life (ours).
    private List<byte[]> SquireGrows(Minion m, double now)
    {
        double share = (double)m.Life / m.MaximumLife;
        var cell = MinionCell(m, now);
        _minions.Remove(m);
        foreach (var (number, d) in _deployed.Where(d => d.Value.ObjectId == m.Id).ToList()) _deployed[number] = d with { Waiting = true };
        List<byte[]> sent = [RemoveWorldObject(m.Id)];
        _resummons.Add((m.SkillId, now, false));
        sent.AddRange(ResummonTick(now, cell));
        if (share < 1 && _minions.Find(o => o.SkillId == m.SkillId) is { } grown)
        {
            grown.Life = (int)Math.Clamp(Math.Round(grown.MaximumLife * share), 1, grown.MaximumLife);
            sent.Add(InstanceCombatPoe2.LifeUpdate(grown.Id, grown.Life));
        }
        return sent;
    }
}
