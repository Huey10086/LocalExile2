using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The character's equipment (PORTING-POE2.md, wave 40, written without a live test): the equipment inventories
/// (<see cref="Poe2Equipment"/>), what moving an item in or out of them changes (the model, the hands, the skills that
/// use the main hand, the defences on the character sheet), and the starting weapon, given only to a character whose save
/// holds no equipment and no item of its type. Attribute and level requirements are not checked.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private Dictionary<byte, Poe2Inventory>? _equipment;
    private readonly List<byte[]> _equipmentChanges = [];
    private Poe2Items.ItemType? _startingWeapon;

    // A grant uses the hand's actor id, which even a different item can reuse. A hold or
    // a queued press must stay with its original source, including a swap to the same base.
    private (Item? Main, Item? Off) _pressSources;

    private (Item? Main, Item? Off) ActiveHandSources() =>
        (Equipment[Poe2Equipment.MainRow(_weaponSet)].Items.FirstOrDefault()?.Item,
         Equipment[Poe2Equipment.OffRow(_weaponSet)].Items.FirstOrDefault()?.Item);

    private void ForgetReplacedWeaponPresses()
    {
        var sources = ActiveHandSources();
        bool mainChanged = !ReferenceEquals(_pressSources.Main, sources.Main);
        bool offChanged = !ReferenceEquals(_pressSources.Off, sources.Off);
        _pressSources = sources;
        if (!mainChanged && !offChanged) return;

        bool Replaced(uint id) => id switch
        {
            Poe2StartingSkills.WeaponGrantedSkillId or Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.PunchId => mainChanged,
            Poe2StartingSkills.OffHandGrantedSkillId => offChanged,
            _ => false,
        };
        if (_held is { } held && Replaced(held.SkillId)) _held = null;
        if (_heldCast is { } cast && Replaced(cast.SkillId)) _heldCast = null;
        if (_queuedUse is { } queued && Replaced(queued.Use.SkillId)) DropQueuedUse(queued, observationTime);
    }

    // A craft or a swap between two copies of the same base can change the attack's values.
    private (uint? Main, uint? Off, Poe2Items.WeaponValues? Weapon, bool Reflection, int SwordLevels, Item? InherentSkill,
        Poe2Items.WeaponValues? OffWeapon, (string? Effect, Item? Gem) Blocking, byte Set, int Triggers, (bool, int, int)? Unarmed, int UnarmedRange, int Form) _handsWorn;

    private (uint? Main, uint? Off, Poe2Items.WeaponValues? Weapon, bool Reflection, int SwordLevels, Item? InherentSkill,
        Poe2Items.WeaponValues? OffWeapon, (string? Effect, Item? Gem) Blocking, byte Set, int Triggers, (bool, int, int)? Unarmed, int UnarmedRange, int Form) EquippedHands()
    {
        var main = MainHand;
        int swordLevels = main?.Wieldable is 3 or 8 ? MainHandLocal("sword_skill_gem_level_+") : 0;
        return (main?.Hash, OffHand?.Hash, main?.Weapon, HasReflection, swordLevels, MainHandInventory.Items.FirstOrDefault()?.Item.InherentSkill,
            OffHandWeapon?.Weapon, (BlockingEffect(), BlockingItem?.InherentSkill), _weaponSet, unchecked((((ItemSkillsHeld() * 31 + ModSkillsHeld()) * 31 + (main?.Grants?.Levels[0][0] ?? 0)) * 31 + BlockingSkillLevel) * 31 + ThrowLevel), FacebreakerDamage(), UnarmedRange, TalismanForm);   // the set: its number is in the skills' source byte
    }

    // The Actor's hand records as last sent (0x324): the active set, weapon set I's hands, weapon set II's.
    private (byte, (byte, byte), (byte, byte), (byte, byte))? _recordsSent;
    private bool _usesExplicitStance;

    // The active weapon set (0 = I, 1 = II; wave 48), from the save; _onWeaponSet gets each new one to save.
    internal byte _weaponSet;
    private Action<byte>? _onWeaponSet;

    /// <summary>The active weapon set: 0 (I) or 1 (II).</summary>
    public byte WeaponSet { get { lock (_lock) return _weaponSet; } }

    /// <summary>Whether an equipment change also sends the model's look (the Inventories update). On by default
    /// (Gateway: Game_POE2_EQUIP_LOOK=0 turns it off); the Buffer Underflow once blamed on it was the update going to the
    /// wrong component (InstanceEquipmentPoe2.InventoriesComponent, live 2026-11-29).</summary>
    public bool SendEquipmentLook { get; set; } = true;

    /// <summary>Whether the look update also carries the hands. The Gateway turns it on by default (Game_POE2_HAND_LOOK=0
    /// turns it off): live 2026-11-29 the hands draw and clear per slot once the component indexes were fixed; before,
    /// a hand record hid both hands. The property's own default (off) is for tests that build a session directly.</summary>
    public bool SendHandLooks { get; set; }

    // The rows' inventories; weapon set I's main hand is _weapon1.
    internal Dictionary<byte, Poe2Inventory> Equipment => _equipment ??= Poe2Equipment.Rows.ToDictionary(row => row,
        row => row == Poe2Equipment.Weapon1Row ? _weapon1 : new Poe2Inventory(InstanceInventoriesPoe2.InventoryId(row),
            InstanceInventoriesPoe2.PlayerDefaults[row].Width, InstanceInventoriesPoe2.PlayerDefaults[row].Height));

    /// <summary>What is worn, by Inventories row (an empty list for an empty row).</summary>
    public IReadOnlyDictionary<byte, IReadOnlyList<Poe2Inventory.Entry>> Worn
    {
        get { lock (_lock) return Equipment.ToDictionary(e => e.Key, e => (IReadOnlyList<Poe2Inventory.Entry>)[.. e.Value.Items]); }
    }

    /// <summary>The player's Actor skills as the client has them now.</summary>
    public IReadOnlyList<GrantedSkillPoe2> PlayerSkills { get { lock (_lock) return _player.Skills ?? []; } }

    /// <summary>The player's object as it is created now.</summary>
    public PlayerObjectPoe2 PlayerObject { get { lock (_lock) return _player; } }

    // The equipment row of an inventory id, or null.
    internal byte? EquipmentRowOf(uint inventoryId) =>
        Equipment.FirstOrDefault(e => e.Value.InventoryId == inventoryId) is { Value: not null } found ? found.Key : null;

    private Poe2Inventory? EquipmentOf(uint inventoryId) => EquipmentRowOf(inventoryId) is byte row ? Equipment[row] : null;

    // The type of what a row holds, or null.
    internal Poe2Items.ItemType? WornType(byte row) =>
        Equipment[row].Items.FirstOrDefault() is { } e ? _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) : null;

    // The active weapon set's hands: what the Actor's records, the skills and the stats use.
    // The main hand with its own weapon values (wave 70): the local mods' added damage, increased physical damage and
    // quality, attack speed, critical chance and reach (Poe2ItemProperties.Weapon) in place of the base's WeaponTypes, so
    // the sheet's main hand stats and every attack that uses the weapon take them. Preserve the damage types for
    // supports and skill tooltips, including when a socket swap changes the element but leaves the totals unchanged.
    internal Poe2Items.ItemType? MainHand => WithSkillLevel(EffectiveWeapon(Poe2Equipment.MainRow(_weaponSet)));

    // The main hand's base type: what is asked for every hit (its kind) does not work the item's values out.
    private Poe2Items.ItemType? MainHandBase => WornType(Poe2Equipment.MainRow(_weaponSet));

    private Poe2Items.ItemType? EffectiveWeapon(byte row)
    {
        if (Equipment[row].Items.FirstOrDefault() is not { } worn || UnmetRows().Contains(row) || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type)
            return null;
        var (item, uniques, plain) = (worn.Item, Poe2Uniques.Current, type);
        // Items are never changed, only put in place of one another: the values stay with the item.
        if (_weaponsKept.TryGetValue(row, out var kept) && ReferenceEquals(kept.Item, item) && ReferenceEquals(kept.Type, type) && ReferenceEquals(kept.Uniques, uniques)
            && kept.Nodes == Poe2PassiveStats.Enabled)
        {
            if (KeptCheck.Now) KeptCheck.Same("weapon", kept.Made, Weapon());
            return kept.Made;
        }
        var made = Weapon();
        _weaponsKept[row] = (item, plain, uniques, Poe2PassiveStats.Enabled, made);
        return made;

        Poe2Items.ItemType Weapon()
        {
            if (NoAmmo(type) && GrenadeAttack is { Levels: [{ StatSetRows: [var set, ..] } first, ..] }) type = type with { Attack = new(first.EffectsPerLevelRow, set, Projectile: true) };
            if (type.Weapon is not { } v || Poe2ItemProperties.Weapon(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) is not { } w) return type;
            return type with
            {
                Weapon = v with
                {
                    MinimumDamage = w.TotalMinimum, MaximumDamage = w.TotalMaximum, AttackMs = w.AttackMs, Range = w.Range, Critical = w.Critical,
                    ReloadMs = w.ReloadMs,
                    DamageByType = w.TotalMinimum != w.PhysicalMinimum || w.TotalMaximum != w.PhysicalMaximum ? w : null,
                },
            };
        }
    }

    private readonly Dictionary<byte, (Item Item, Poe2Items.ItemType Type, Poe2Uniques Uniques, bool Nodes, Poe2Items.ItemType Made)> _weaponsKept = [];

    // "Cannot load or fire Ammunition" (Trarthan Cannon): its own attack is the grenade launcher's, at its first level as every weapon's.
    private static bool NoAmmo(Poe2Items.ItemType? type) =>
        Poe2PassiveStats.Enabled && type?.Implicits?.Any(m => m.Stats.Any(s => s.Id == "local_crossbow_no_ammo_skills_and_give_alternate_grenade_default_attack")) == true;

    private Poe2Gems.Gem? GrenadeAttack => _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == "MeleeGrenadeLauncherPlayer");

    private Poe2Items.ItemType? OffHand => WornType(Poe2Equipment.OffRow(_weaponSet));

    // The off hand with its own weapon values (as MainHand): what a dual-wielded attack is timed with (its attack
    // speed), null for an empty off hand. A shield or a focus has no weapon values (Poe2StartingSkills.OffHandStats).
    private Poe2Items.ItemType? OffHandWeapon => EffectiveWeapon(Poe2Equipment.OffRow(_weaponSet));
    private Poe2Inventory MainHandInventory => Equipment[Poe2Equipment.MainRow(_weaponSet)];

    // The rows whose items count now: every equipment row but the inactive weapon set's and those of items whose requirements the
    // character does not meet any more.
    internal IEnumerable<byte> ActiveRows
    {
        get
        {
            var unmet = UnmetRows();
            return RowsInUse.Where(row => !unmet.Contains(row));
        }
    }

    // Three with Manifold Master ("Gain a Third Weapon Set"). Read from the passives alone: the rest of the stats depends on the set in hand.
    private int WeaponSetCount => PassiveModifiers().Any(m => m.Id == "enable_third_weapon_set" && m.Value != 0) ? 3 : Poe2Equipment.WeaponSets;

    // Unfurled Finger, "+1 Ring Slot". Without it a ring that lies there counts for nothing, as in the client (0x14211a320).
    // Of the allocated nodes themselves: the sum of the nodes' stats asks for the rows in use.
    private bool ThirdRing => NodesGive("enable_ring_slot_3") != 0;

    private IEnumerable<byte> RowsInUse => Poe2Equipment.Rows.Where(row => row == Poe2Equipment.Ring3Row ? Equipment[row].Items.Count > 0 && ThirdRing
        : Poe2Equipment.SetOf(row) is not byte set || set == _weaponSet);

    private HashSet<byte> _unmetRows = [];
    private (int Level, byte Set, int Passives, int Quests, int Bonus, Poe2CraftingData Limits)? _unmetOf;
    private Item?[] _unmetWorn = [];

    /// <summary>
    /// The worn items whose requirements the character no longer meets: they give nothing until it does again. An item's own
    /// attributes count for itself and for the others, as in the client's check, which compares with the character's totals
    /// (0x14210bef0, of an item its stats already count). Ours, no official recording shows it: of items that hold each other
    /// up, as many stay in use as together meet their requirements.
    /// </summary>
    internal HashSet<byte> UnmetRows()
    {
        var of = (_level, _weaponSet, _passives.Count, _questFlags.Count, BonusPlayerStats.Count, CraftingData);
        if (_unmetOf == of && WornAsChecked()) return _unmetRows;
        _unmetRows = [];
        (_unmetOf, _unmetWorn) = (of, [.. Poe2Equipment.Rows.Select(row => Equipment[row].Items.FirstOrDefault()?.Item)]);   // first: the stats below ask again
        // More of a limited augment than a character can have: these items give nothing either.
        var over = Poe2Crafting.OverLimit([.. _unmetWorn.OfType<Item>()], CraftingData, hash => _itemTypesByHash.GetValueOrDefault(hash)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        if (over.Count > 0) _unmetRows.UnionWith(RowsInUse.Where(row => Equipment[row].Items.FirstOrDefault()?.Item is { } item && over.Contains(item)));
        while (true)
        {
            (_combatStats, _passiveStatBag, _gemLevelStats, _sheet) = (null, default, null, null);
            ForgetSumsOfSet();
            var stats = PlayerStatBag();
            // One sheet for all of them: with one for each item this check was the most of what a swap of the weapons cost.
            var now = WithOneSheet(() => RowsInUse.Where(row => !_unmetRows.Contains(row) && Equipment[row].Items.FirstOrDefault()?.Item is { } item
                && WornType(row) is { } type && !MeetsRequirements(item, type, stats, row)).ToList());
            if (now.Count == 0) return _unmetRows;
            _unmetRows.UnionWith(now);
        }
    }

    // Asked for many thousand times a second: without an enumerator or a closure.
    private bool WornAsChecked()
    {
        if (_unmetWorn.Length != Poe2Equipment.Rows.Length) return false;
        for (int i = 0; i < _unmetWorn.Length; i++)
            if (!ReferenceEquals(Equipment[Poe2Equipment.Rows[i]].Items is { Count: > 0 } items ? items[0].Item : null, _unmetWorn[i])) return false;
        return true;
    }

    // Whether an item fits the row and the pair of hands it makes is one some keystone allows, whatever the character meets.
    internal bool MayStayWorn(Poe2Items.ItemType type, byte row) =>
        Poe2Equipment.Fits(type, row) && Poe2Equipment.SetOf(row) switch
        {
            byte set when row == Poe2Equipment.MainRow(set) => Poe2Equipment.Together(type, WornType(Poe2Equipment.OffRow(set)), Poe2Equipment.EveryException),
            byte set => Poe2Equipment.Together(WornType(Poe2Equipment.MainRow(set)), type, Poe2Equipment.EveryException),
            _ => true,
        };

    // A saved item back in its equipment row (0xde on entering); false when it does not belong there or the row is taken.
    // What was worn stays worn, whatever its requirements; a pair of hands that no keystone allows does not.
    private bool RestoreWorn(Item item, Poe2Items.ItemType type, uint inventoryId)
    {
        if (EquipmentRowOf(inventoryId) is not byte row || Equipment[row].Items.Count > 0 || !MayStayWorn(type, row)) return false;
        if (Equipment[row].Restore(item, type.Width, type.Height, 0, 0) is not { } change) return false;
        _equipmentChanges.Add(change);
        return true;
    }

    // After the saved items (InitItems): the starting weapon goes to the main hand of a new character (one whose items were
    // never saved: an empty hand in a save is the player's own doing, and the weapon may be in the stash); then, when
    // the equipment is not what the Gateway built the player for (its class's weapon in the main hand and nothing else),
    // the player's look, skills, stats and energy shield are made again for what is worn.
    private void InitEquipment(IEnumerable<SavedItem>? items, byte weaponSet, Action<byte>? onWeaponSet)
    {
        bool newCharacter = items is null;
        _weaponSet = weaponSet < WeaponSetCount ? weaponSet : (byte)0;
        _onWeaponSet = onWeaponSet;
        _player = _player with { WeaponSet = _weaponSet };
        if (_startingWeapon is { } weapon && !FirstWeaponWaits(items) && newCharacter
            && _weapon1.Add(Poe2Items.Create(weapon), weapon.Width, weapon.Height, 1) is { } given)
        {
            _equipmentChanges.Insert(0, given);
            // Characters.StartWeapons lists the Shadow's Glass Shank twice: one in each hand.
            if (Poe2Items.StartingWeapons(weapon, ClassRow.Index) > 1
                && Equipment[Poe2Equipment.Offhand1Row].Add(Poe2Items.Create(weapon), weapon.Width, weapon.Height, 1) is { } second)
                _equipmentChanges.Insert(1, second);
        }
        if (WrapGloves() is { } wrapped) _equipmentChanges.Add(wrapped);
        _pressSources = ActiveHandSources();
        _handsWorn = EquippedHands();
        _player = _player with { WeaponSetStats = HandWieldables() };
        // Also for a player left as the Gateway built it: a starting bow comes with its arrow and quiver.
        if (WornLooks(empty: false) is { Count: > 0 } looks) _player = _player with { Visible = looks };
        _lookSlots = SlotsOf(_player.Visible ?? []);
        _clientSkills.UnionWith((_player.Skills ?? []).Select(sk => sk.Id));
        bool asBuilt = Equipment.All(e => e.Key == Poe2Equipment.Weapon1Row || e.Value.Items.Count == 0)
            && !_handsWorn.Reflection && _handsWorn.InherentSkill is null && _handsWorn.SwordLevels == 0
            && _handsWorn.Main == _startingWeapon?.Hash && _handsWorn.Weapon == _startingWeapon?.Weapon
            && !EquipmentModifiers().Any(m => m.Key == 0) && !WornGemLevels().Any() && _weaponSet == 0 && CharmSlots() == 0   // no mod the sheet counts
            && MainHand?.Grants?.Levels[0][0] == _startingWeapon?.Grants?.Levels[0][0]
            && (MainHandBase?.Wieldable != Poe2Items.TalismanWieldable || TalismanForm == 0)
            && ThrowGem is null && ModSkillPlaces.All(place => ModSkillOf(place) is null);   // the builder does not know the skill a spear gives
        if (asBuilt) return;
        _recordsBeforeGems = true;
        var sheet = CurrentSheet();
        var hand = HandStatsOf();
        var replaced = new HashSet<uint>([.. sheet.Stats.Select(s => s.Key), .. HandKeys, .. DefenceKeys]);
        _player = _player with
        {
            Visible = WornLooks(empty: false),
            Skills = HandSkills(),
            Stats = [.. (_player.Stats ?? []).Where(s => !replaced.Contains(s.Key)), .. sheet.Stats, .. hand],
            EnergyShield = (uint)sheet.MaximumEnergyShield,
            // The worn mods' life and mana (wave 42); the pools start full (InitMonsters, InitFlasks).
            Life = (uint)Math.Max(1, sheet.MaximumLife), Mana = (uint)Math.Max(0, sheet.MaximumMana),
        };
        _clientSkills.UnionWith((_player.Skills ?? []).Select(sk => sk.Id));
        (_maximumLife, _maximumMana, _maximumEnergyShield, _maximumWard) = (Math.Max(1, sheet.MaximumLife), Math.Max(0, sheet.MaximumMana), sheet.MaximumEnergyShield, sheet.MaximumWard);
        _playerDivinity = _maximumDivinity = sheet.MaximumDivinity;
    }

    // The equipment as the save keeps it.
    internal IEnumerable<SavedItem> SaveEquipment() =>
        Equipment.Values.SelectMany(inv => inv.Items.Select(e => Saved(inv.InventoryId, e)));   // with rarity and mods

    private IEnumerable<byte[]> EquipmentMessages() => _equipmentChanges;

    // The look of every equipment row: the worn items, and with `empty` an empty record for each empty row (what takes an
    // item off the model).
    // With `empty`, an empty record for each row that just became empty (live 2026-11-29: an empty record for every empty
    // row hid what was worn, and the off hand's took the wand off the model too), sent before the worn items.
    private IReadOnlyList<VisibleItem> WornLooks(bool empty, bool hands = false)
    {
        // Dressed in the worn cosmetics when they are drawn (wave 94, InstanceSessionPoe2.CosmeticLooks.cs), then the
        // quivers and arrows in their own slots (Poe2QuiverLooks), as the client orders it.
        // In an update (`empty`) the hands go out only with SendHandLooks (on in the Gateway). Before the component indexes
        // were fixed, an empty hand record hid both hands live (2026-11-29); with them fixed the hands clear per slot.
        var looks = _quiverLooks.Place(DressLooks(
        [
            .. Poe2Equipment.Rows.Where(row => Poe2Equipment.VisualSlot(row) != Poe2Equipment.NotShown).Where(row => !empty || SendHandLooks || row is not (Poe2Equipment.Weapon1Row or Poe2Equipment.Offhand1Row))
                .Select(row => WornType(row) is { } type
                    ? Poe2Equipment.Visible(type, row) with { VisualIdentity = WornVisual(row, type) }
                    : null)
                .Where(v => v is not null).Select(v => v!),
        ], update: empty));
        if (!empty) return looks;
        // By visual slot, not by row: a quiver fills a slot of its own, and a bow two more than its row's.
        var filled = SlotsOf(looks);
        var emptied = _lookSlots.Where(slot => !filled.Contains(slot)
            && (SendHandLooks || slot is not (CharacterPreviewPoe2.Weapon1 or CharacterPreviewPoe2.Offhand1))).Order().ToList();
        _lookSlots = filled;
        return [.. emptied.Select(VisibleItem.Empty), .. looks];
    }

    // The slots an item is shown in; the cosmetic-only ones empty themselves (DressLooks).
    private static HashSet<byte> SlotsOf(IEnumerable<VisibleItem> looks) =>
        [.. looks.Where(v => v is { VisualIdentity: not 0, Type: not 0 } && !Poe2CosmeticLooks.CosmeticOnlySlots.Contains(v.Slot)).Select(v => v.Slot)];

    // The arrows of the quivers' and bows' looks, and the slots both go in.
    private readonly Poe2QuiverLooks _quiverLooks;

    // The worn item's own ItemVisualIdentity (a unique's art, from poe2db): the base type's is its only fallback.
    private ushort WornVisual(byte row, Poe2Items.ItemType type) =>
        Equipment[row].Items.FirstOrDefault() is { Item.VisualIdentity: not 0 and var art } ? art : type.VisualIdentity;

    // The visual slots the client's model last showed an item in.
    private HashSet<byte> _lookSlots = [];

    // Skill ids known to the Actor after the most recent addition or removal.
    internal readonly HashSet<uint> _clientSkills = [];

    // num_socketed_runes: those in the worn items.
    private int SocketedRunes() => WornItems().Sum(item => item?.Sockets.Count(s => s.Gem is { } g && _itemTypesByHash.GetValueOrDefault(g.TypeHash)?.Socketable?.Type == "Rune") ?? 0) + (TattooSockets ? _tattoos.Items.Count : 0);

    // "Gain maximum Runic Ward equal to {0}% of this Weapon's maximum damage": of all its types together, cut to a whole number (ours).
    private int WardOfWeapon(Item worn, Poe2Items.ItemType type, byte row) =>
        type.Weapon is not null && WeaponLocal(row, "local_socketable_%_maximum_weapon_damage_to_gain_as_maximum_ward") is > 0 and var share
            && Poe2ItemProperties.Weapon(worn, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) is { } own ? own.TotalMaximum * share / 100 : 0;

    // The modifiers the worn armour pieces give the character sheet (CurrentSheet): their base armour, evasion and energy
    // shield, which the sheet sends as the final armour (0xeb), evasion rating (0x114) and maximum energy shield.
    private IEnumerable<(string Id, uint Key, int Value)> EquipmentModifiers()
    {
        // Each worn piece's defences with its local mods and quality (Poe2ItemProperties.Defences, wave 70), a worn
        // sceptre's Spirit ("Cannot gain Spirit from Equipment" takes it too: base_spirit_from_equipment), and what the
        // Spirit pool counts (Poe2Spirit.Of).
        int armour = 0, evasion = 0, shield = 0, ward = 0, spirit = 0, movement = 0, idols = 0, corrupted = 0;
        var uniques = Poe2Uniques.Current;
        foreach (var row in ActiveRows)
            if (Equipment[row].Items.FirstOrDefault() is { } worn && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } wornType)
            {
                var (a, e, es) = Poe2ItemProperties.Defences(worn.Item, wornType, _modTable, uniques, _itemTypesByHash);
                if (Poe2PassiveStats.Enabled) e = StalkingPanther(row, e);
                (armour, evasion, shield) = (armour + a, evasion + e, shield + es);
                ward += Poe2ItemProperties.Ward(worn.Item, wornType, _modTable, uniques, _itemTypesByHash);
                ward += WardOfWeapon(worn.Item, wornType, row);
                spirit += Poe2ItemProperties.Spirit(worn.Item, wornType, _modTable, uniques, _itemTypesByHash);
                movement += wornType.Armour?.MovementPercent ?? 0;
                if (worn.Item.Corrupted) corrupted++;
                idols += worn.Item.Sockets.Count(s => s.Gem is { } g && _itemTypesByHash.GetValueOrDefault(g.TypeHash)?.Socketable?.Type == "Idol");
                if (row == Poe2Equipment.HelmRow && a != 0) yield return (Poe2CharacterStats.HelmetArmour, 0, a);
                if (row == Poe2Equipment.BodyArmourRow)
                {
                    if (a != 0) yield return (Poe2CharacterStats.BodyArmourArmour, 0, a);
                    if (e != 0) yield return (Poe2Spirit.BodyArmourEvasion, 0, e);
                    if (es != 0) yield return (Poe2Spirit.BodyArmourEnergyShield, 0, es);
                    // Crimson Power, "additional maximum Life equal to {0}% of the Item Energy Shield on Equipped Body Armour".
                    if (es != 0 && NodeStat("gain_%_life_from_body_es") is var share and not 0) yield return ("base_maximum_life", 0, es * share / 100);
                }
            }
        if (armour != 0) yield return ("armour", Poe2CharacterStats.Armour, armour);
        if (evasion != 0) yield return ("evasion_rating", Poe2CharacterStats.EvasionRating, evasion);
        if (shield != 0) yield return ("base_maximum_energy_shield", 0x81, shield);
        if (ward != 0) yield return (Poe2CharacterStats.BaseWardStat, 0, ward);
        if (spirit != 0) yield return ("base_spirit_from_equipment", 0, spirit);
        if (idols != 0) yield return (Poe2Spirit.SocketedIdols, 0, idols);
        if (corrupted != 0) yield return (Poe2Spirit.CorruptedItems, 0, corrupted);
        if (CharmSlots() - _flasks.Items.Count(i => i.X >= FirstCharmSlot) is > 0 and var empty) yield return (Poe2Spirit.EmptyCharmSlots, 0, empty);
        if (movement != 0 && !IgnoresArmourMovement(SheetStatBag())) yield return (Poe2CharacterStats.ArmourMovementStat, 0, movement);
        // Every global stat of the worn items under its own name: the sheet, its keystone rules (Poe2PassiveStats.SheetOf) and
        // the Spirit pool take what they read. Key 0: what they do not read is not sent.
        foreach (var (id, value) in WornGlobalStats()) yield return (id, 0, value);
    }

    // The global stats of the worn items (the local ones are the items' own), with what one item's stat does to the others':
    // "increased bonuses gained from left / right Equipped Ring" raises that ring's stats, each cut to a whole number (ours, as the
    // client does for socketed augments), and "for each Corrupted Item Equipped" counts the worn corrupted items
    // (the chaos damage by them is a condition of the damage: Poe2OffenceConditions100).
    private List<(string Id, int Value)> WornGlobalStats()
    {
        var all = new List<(byte Row, string Id, int Value)>();
        int corrupted = 0, idols = 0, otherAugments = 0, runes = 0;
        var nodes = PassiveModifiers().ToList();   // once: each death and each hit after a change asks for this sum
        bool bonded = nodes.Any(m => m.Id == Poe2ItemProperties.GainsBonded && m.Value != 0);
        foreach (var row in ActiveRows)
            if (Equipment[row].Items.FirstOrDefault() is { } worn && _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } type)
            {
                foreach (var socket in worn.Item.Sockets)
                    if (socket.Gem is { } gem && _itemTypesByHash.GetValueOrDefault(gem.TypeHash)?.Socketable?.Type is { } kind)
                        { if (kind == "Idol") idols++; else otherAugments++; if (kind == "Rune") runes++; }
                if (worn.Item.Corrupted) corrupted++;
                var (item, of) = (worn.Item, type);
                if (row is Poe2Equipment.Ring1Row or Poe2Equipment.Ring2Row or Poe2Equipment.Ring3Row)
                {
                    if (RingOf(row) is not { } ring) continue;
                    (item, of) = ring;
                }
                var stats = WornStats(row, item, of, bonded).ToList();
                foreach (var (id, v) in stats)
                    if (!id.StartsWith("local_", StringComparison.Ordinal)) all.Add((row, id, v));
                    // "-{0} to all Attributes per Level": as the client works it out, for each level after the first.
                    else if (id == "local_all_attributes_-_per_level" && _level > 1) all.Add((row, "additional_all_attributes", -v * (_level - 1)));
                    else if (id == "local_item_additional_skill_slots") all.Add((row, AdditionalSlotStat, v));
                    else if (PerFilledSocket.TryGetValue(id, out string? each)) all.Add((row, each, v * worn.Item.Sockets.Count(s => s.Gem is not null)));
                if (Poe2PassiveStats.Enabled) all.AddRange(LegacyStats(stats).Select(s => (row, s.Id, s.Value)));
            }
        foreach (var (id, v) in TattooStats(bonded)) all.Add((TattooRow, id, v));
        if (TattooSockets) (runes, otherAugments) = (runes + _tattoos.Items.Count, otherAugments + _tattoos.Items.Count);
        if (Poe2PassiveStats.Enabled && all.Any(s => s.Id == WildwoodPerCharm && s.Value != 0))
            all.AddRange(CharmBonuses().SelectMany(e => e.Stats).Select(s => (Poe2Equipment.BodyArmourRow, s.Key, s.Value)));
        if (Poe2PassiveStats.Enabled && (all.Any(s => s.Id == BoarPossesses && s.Value != 0) ? "Boar" : _charmSpirit ?? _drawnSpirit) is { } spirit)
            all.AddRange(SpiritsOfTheAzmeri[spirit].Select(s => (Poe2Equipment.BodyArmourRow, s.Stat, s.Value)));
        int left = all.Where(s => s.Id == "equipped_ring1_effect_of_bonuses_+%").Sum(s => s.Value),
            right = all.Where(s => s.Id == "equipped_ring2_effect_of_bonuses_+%").Sum(s => s.Value);
        // "Increased bonuses gained from Equipped Amulet": Empower Medallion's.
        int amulet = MedallionEffect + all.Where(s => s.Id == AmuletBonuses).Sum(s => s.Value) + nodes.Where(m => m.Id == AmuletBonuses).Sum(m => m.Value);
        // "Increased bonuses gained from Equipped Quiver": a jewel's or a node's, or an item's.
        int Both(string stat) => nodes.Where(m => m.Id == stat).Sum(m => m.Value) + all.Where(s => s.Id == stat).Sum(s => s.Value);
        int quiver = Both("quiver_mod_effect_+%"), focus = Both("focus_mod_effect_+%");
        // Mystic Attunement, "increased bonuses gained from Equipped Rings and Amulets": one sum with a ring's own.
        int jewellery = nodes.Where(m => m.Id == "equipped_jewellery_effect_of_bonuses_+%").Sum(m => m.Value);
        var sum = new List<(string, int)>(all.Count);
        foreach (var (row, id, v) in all)
        {
            int more = row == Poe2Equipment.Ring1Row ? left + jewellery : row == Poe2Equipment.Ring2Row ? right + jewellery : row == Poe2Equipment.Ring3Row ? jewellery : row == Poe2Equipment.AmuletRow ? amulet + jewellery
                : row is Poe2Equipment.Offhand1Row or Poe2Equipment.Offhand2Row or Poe2Equipment.Offhand3Row && OffHand?.ClassName == "Quiver" ? quiver
                : row is Poe2Equipment.Offhand1Row or Poe2Equipment.Offhand2Row or Poe2Equipment.Offhand3Row && OffHand?.ClassName == "Focus" ? focus : 0;
            sum.Add((id, v + v * more / 100));
            if (corrupted > 0 && PerCorruptedItem.TryGetValue(id, out var per)) sum.AddRange(per.Select(s => (s, v * corrupted)));
        }
        // Idolatry: by the Idols and by the other Augments in the equipment.
        if (idols > 0 && Both("reservation_efficiency_+%_of_skills_per_socketed_idol") is not 0 and var efficiency) sum.Add(("base_reservation_efficiency_+%", efficiency * idols));
        if (otherAugments > 0 && Both("resist_all_elements_%_per_socketed_non_idol_augment") is not 0 and var resisted) sum.Add(("base_resist_all_elements_%", resisted * otherAugments));
        // num_socketed_runes (0x1427241f8).
        if (runes > 0 && Both("resist_all_elements_%_per_socketed_rune") is not 0 and var perRune) sum.Add(("base_resist_all_elements_%", perRune * runes));
        return sum;
    }

    // "+{0} to Spirit per Socket filled" and the thirteen others of Morior Invictus: the item's own sockets, each filled one the value.
    // Which of the player's stats each goes to is read from its name and text (inferred).
    private static readonly IReadOnlyDictionary<string, string> PerFilledSocket = new Dictionary<string, string>
    {
        ["local_spirit_+_per_rune_or_soul_core"] = "base_spirit_from_equipment",
        ["local_maximum_life_+%_per_rune_or_soul_core"] = "maximum_life_+%",
        ["local_maximum_mana_+%_per_rune_or_soul_core"] = "maximum_mana_+%",
        ["local_global_armour_evasion_energy_shield_+%_per_rune_or_soul_core"] = "global_armour_evasion_energy_shield_+%",
        ["local_item_found_rarity_+%_per_rune_or_soul_core"] = "base_item_found_rarity_+%",
        ["local_resist_all_elements_+%_per_rune_or_soul_core"] = "base_resist_all_elements_%",
        ["local_all_attributes_+%_per_rune_or_soul_core"] = "all_attributes_+%",
        ["local_base_maximum_life_+_per_rune_or_soul_core"] = "base_maximum_life",
        ["local_base_maximum_mana_+_per_rune_or_soul_core"] = "base_maximum_mana",
        ["local_base_chaos_damage_resistance_%_per_rune_or_soul_core"] = "base_chaos_damage_resistance_%",
        ["local_all_attributes_+_per_rune_or_soul_core"] = "additional_all_attributes",
        ["local_stun_threshold_+_per_rune_or_soul_core"] = "stun_threshold_+",
        ["local_base_life_regeneration_rate_per_minute_+_per_rune_or_soul_core"] = "base_life_regeneration_rate_per_minute",
        ["local_base_self_critical_strike_multiplier_-%_per_rune_or_soul_core"] = "base_self_critical_strike_multiplier_-%",
    };

    private static readonly IReadOnlyDictionary<string, string[]> PerCorruptedItem = new Dictionary<string, string[]>
    {
        ["maximum_life_+%_per_equipped_corrupted_item"] = ["maximum_life_+%"],
        ["all_resistances_%_per_equipped_corrupted_item"] = ["base_resist_all_elements_%", "base_chaos_damage_resistance_%"],
    };

    // "Ignore all Movement Penalties from Armour", or with 100 tribute (the client's 0x14263dba0).
    private static bool IgnoresArmourMovement(Dictionary<string, int> stats) =>
        S(stats, "ignore_armour_movement_penalties") != 0
        || (S(stats, "ignore_armour_movement_penalties_if_you_have_at_least_100_tribute") != 0 && S(stats, "base_tribute") >= 100);

    // The stat keys a main hand's values use, the defences and the walk speed: an update after an equipment change sends each, 0 for one
    // the new equipment no longer gives.
    private static readonly uint[] HandKeys =
        [.. Poe2StartingSkills.WeaponStats(1, 1, 1000, 1).Select(s => s.Key), Poe2StartingSkills.MainHandTotalBaseAttackDurationMs,
            Poe2StartingSkills.MainHandWeaponType, MaceAttacksUnarmedKey, .. Shown.Keys, .. Poe2StartingSkills.OffHandKeys,
            .. InstanceGemsPoe2.DamageKeys.Where(d => d.Key != DamageType.Physical).SelectMany(d => new[] { d.Value.Min, d.Value.Max })];
    private static readonly uint[] DefenceKeys = [Poe2CharacterStats.Armour, Poe2CharacterStats.EvasionRating, Poe2CharacterStats.MaximumEnergyShield,
        BaseSpiritKey, SpiritKey, Poe2CharacterStats.MovementVelocityPermyriad,
        Poe2CharacterStats.CharmSlots, Poe2CharacterStats.LightRadius, Poe2CharacterStats.MaximumWard, Poe2CharacterStats.WardRecoveryPerMinute];

    // InitEquipment made the skills' records, before InitGems had the gems.
    private bool _recordsBeforeGems;

    // The player's skills for the main hand worn: the attack (Punch unarmed, Default Attack with a weapon), the dodge roll,
    // the weapon's own attack and the skill it grants (Poe2StartingSkills.For), the socketed gems' skills with the new hand
    // (InstanceGemsPoe2.Skill), and any other skill as it is.
    private IReadOnlyList<GrantedSkillPoe2> HandSkills() => RecordsTogether(MakeHandSkills);

    private IReadOnlyList<GrantedSkillPoe2> MakeHandSkills()
    {
        IReadOnlyList<GrantedSkillPoe2> starting = [.. Poe2StartingSkills.For(ClassRow, MainHand, OffHandWeapon, _gemTable, _weaponSet, OffHand?.Wieldable ?? 0, TalismanForm, _level).Select(WithUnarmed).Select(WithPlainSpeed)];
        var hand = HandOf(starting);
        var reflection = ReflectionGrant(hand);
        var blocking = BlockingGrant(hand);
        var thrown = ThrowGrant(hand);
        if (SupportsOf(byte.MaxValue).Count > 0 && WeaponSkillRecord(hand) is { } supported) starting = [.. starting.Select(s => s.Id == supported.Id ? supported : s)];
        var startingIds = new HashSet<uint> { Poe2StartingSkills.PunchId, Poe2StartingSkills.DodgeRollId, Poe2StartingSkills.WeaponAttackId,
            Poe2StartingSkills.WeaponGrantedSkillId, Poe2StartingSkills.BlockingSkillId };
        startingIds.UnionWith(Enumerable.Range(0, ItemSkills.All.Length).Select(ItemSkillId));
        return WithPanelDamage(
        [
            .. starting,
            .. reflection is not null ? new[] { reflection } : [],
            .. thrown is not null ? new[] { thrown } : [],
            .. blocking is not null ? new[] { blocking } : [],
            .. ItemSkillGrants(hand),
            .. ModSkillGrants(hand),
            .. (_player.Skills ?? []).Where(s => !startingIds.Contains(s.Id) && ModSkillRow(s.Id) is null && (!IsFurtherOfItem(s.Id) || HandSkillOf(s.Id) is not null))
                .Select(s => InstanceGemsPoe2.IsGemSkill(s.Id) ? GemSkill(s.Id, hand) ?? s with { Stats = hand.Stats, HandStats = hand.Stats, Source = hand.Source } : s),
        ]);
    }

    // An item went into or out of an equipment row: the Actor's hands (0x324), the skills whose record changed (an Actor
    // update removing them, then one adding them again: an update's removals run after its additions, 0x14219bbd0), what
    // the model wears with every skill's weapon check run again (0x2f9 to Inventories), the skill bar's entries for the
    // changed skills (0x66: a merge, or the full list for a new one), and the stats (0x1d3, with the energy shield pool
    // when its maximum moved).
    internal IReadOnlyList<byte[]> EquipmentChanged()
    {
        // Armour, rings and the like leave the hands and skills as they are: only the stats go out. (Live 2026-11-29 an
        // armour change sent a skill removal and addition too, and the client stopped on "Buffer Underflow".)
        ForgetCombatStats();   // wave 104
        if (_holyLinks.Count > 0 && !HasGrant(Poe2Equipment.HelmRow, Holyflame)) _holyLinks.Clear();
        CancelUnequippedBodach();
        ForgetUnequippedCompanions();
        if (WrapGloves() is { } wrapped) return [wrapped, .. EquipmentChanged()];
        var forms = NewTalismanForms();   // before any stats go out: EquipmentStatsMessages
        ForgetReplacedWeaponPresses();
        var hands = EquippedHands();
        if (hands == _handsWorn)
        {
            WeaponModsChanged(); // same wand base, possibly a different spell damage roll
            _player = _player with { Visible = WornLooks(empty: false) };
            var statsOnly = new List<byte[]>(forms);
            // A change in the inactive weapon set: its hand record only.
            if (HandRecords() is { } records) statsOnly.Add(records);
            if (SendEquipmentLook) statsOnly.Add(InstanceEquipmentPoe2.Worn(PlayerId, WornLooks(empty: true), []));
            statsOnly.AddRange(EquipmentStatsMessages());
            // A ring's attack speed or "+N to Level of all ... Skills" is in the gem skills' records.
            statsOnly.AddRange(PassiveSkillRecordsChanged());
            return statsOnly;
        }
        _handsWorn = hands;
        GemsAtQuality();
        var messages = new List<byte[]>([.. forms, HandRecords(always: true)!]);
        var before = (_player.Skills ?? []).ToDictionary(s => s.Id);
        var after = HandSkills();
        var changed = after.Where(s => !before.TryGetValue(s.Id, out var old) || !SameRecord(old, s)).ToList();
        var gone = before.Keys.Where(id => after.All(s => s.Id != id)).ToList();
        _player = _player with { Skills = after, Visible = WornLooks(empty: false) };
        WeaponModsChanged();
        if (!hands.Reflection) messages.AddRange(DismissReflection());
        // One update: the changed skills as additions (an added id that exists replaces that skill) and the skills now
        // gone as removals (the wand's Chaos Bolt leaves the bar with the wand). The "Buffer Underflow" once blamed on a
        // removal was the update going to the wrong component (InstanceEquipmentPoe2.InventoriesComponent).
        if (changed.Count > 0 || gone.Count > 0) messages.Add(SkillsUpdate(changed, gone));
        // The look (the Inventories update) goes out with SendEquipmentLook (on by default; the Buffer Underflow it was
        // once suspected of was the update going to the wrong component).
        // Every skill the client holds is checked again against the new hands, the ones the server dropped too (they stay
        // on the client, live 2026-11-29: Chaos Bolt stayed lit with the wand off); both hands are drawn again.
        _clientSkills.ExceptWith(gone);
        _clientSkills.UnionWith(after.Select(s => s.Id));
        if (SendEquipmentLook) messages.Add(InstanceEquipmentPoe2.Worn(PlayerId, WornLooks(empty: true, hands: true), HeldByClient(_clientSkills)));
        // A skill that is gone keeps its place on the skill bar (the client keeps the skill, greyed), but for the left button,
        // which bare hands need (PutHandSkillOnBar): the wand's Chaos Bolt
        // was missing from the bar after the wand came off and went back on (live 2026-11-29).
        // A skill new to the client's list (the first time a weapon's skill comes) needs the full list (SkillListUpdate).
        // Only when the hands' own skill came or went: a weapon for one with the same skill id leaves the bar alone.
        var moved = WeaponSkillOf(after) != WeaponSkillOf(before.Values) ? PutHandSkillOnBar(after) : [];
        if (moved.Count > 0) SaveSkillBar();
        if (changed.Count + moved.Count > 0) messages.Add(SkillListUpdate(changed.Select(s => s.Id).Concat(moved)));
        messages.AddRange(EquipmentStatsMessages());
        return messages;
    }

    // What each weapon set's hands hold, for that set's stat list (1.0 only: the stats are new there).
    private IReadOnlyList<IReadOnlyList<(uint Key, int Value)>>? HandWieldables() => [.. Enumerable.Range(0, WeaponSetCount).Select(set => (IReadOnlyList<(uint Key, int Value)>)[.. Poe2Equipment.WieldableStats(
            WornType(Poe2Equipment.MainRow((byte)set)), WornType(Poe2Equipment.OffRow((byte)set))),
            .. SetForm(set) is not Poe2ShapeShiftForm.Human and var form ? [(TalismanFormStat, (int)form)] : Array.Empty<(uint, int)>()])];

    // The client judges each skill by the talisman's form as its record or the look comes: a new form goes out before them.
    private IReadOnlyList<byte[]> NewTalismanForms()
    {
        static IEnumerable<int> Forms(PlayerObjectPoe2 p) => (p.WeaponSetStats ?? []).Select(set => set.FirstOrDefault(s => s.Key == TalismanFormStat).Value);
        var before = Forms(_player).ToList();
        _player = _player with { WeaponSetStats = HandWieldables() };
        return Forms(_player).SequenceEqual(before) ? [] : [.. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [], _player.WeaponSetStats, _weaponSet)];
    }

    // The skill a weapon gives: its own attack (Mace Strike, Bow Shot ...), else the spell it grants (a wand's).
    private static uint? WeaponSkillOf(IEnumerable<GrantedSkillPoe2> skills)
    {
        var ids = skills.Select(s => s.Id).ToHashSet();
        return ids.Contains(Poe2StartingSkills.WeaponAttackId) ? Poe2StartingSkills.WeaponAttackId
            : ids.Contains(Poe2StartingSkills.WeaponGrantedSkillId) ? Poe2StartingSkills.WeaponGrantedSkillId : null;
    }

    // The hands' own skill gets a key without the player choosing it: a weapon's that of the last weapon's skill when it is
    // gone, else the left mouse button (slot 0) when nothing or Punch is on it; bare hands' Punch the left button when nothing
    // or a weapon's skill now gone is on it (the weapon's other keys wait for it). The client fills no slot itself: only the
    // picker and a gamepad tutorial bind (0x1424f8140, build 27491293), every other slot comes from the server's skill list.
    // Which slot the official server takes is not known; the left button is ours. The skills whose slots changed.
    // On client 1.0.1 the left button moves and the first bar has the attack on more keys (HandSlots): all of them follow the
    // hands, and a hand's skill on no key at all gets the right button.
    private IReadOnlyList<uint> PutHandSkillOnBar(IReadOnlyList<GrantedSkillPoe2> skills)
    {
        var ids = skills.Select(s => s.Id).ToHashSet();
        bool Lost(uint id) => id is Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.WeaponGrantedSkillId && !ids.Contains(id);
        uint left = _slots.GetValueOrDefault((byte)0);
        bool Free(uint skill) => !_slots.ContainsValue(skill);
        var moved = new List<uint>();
        void Set(byte slot, uint skill)
        {
            if (_slots.TryGetValue(slot, out uint old)) moved.Add(old);
            _slots[slot] = skill;
            moved.Add(skill);
        }
        if (WeaponSkillOf(skills) is { } own)
        {
            foreach (byte slot in _slots.Where(s => Lost(s.Value)).Select(s => s.Key).ToList()) Set(slot, own);
            foreach (byte slot in HandSlots.Where(s => _slots.GetValueOrDefault(s) == Poe2StartingSkills.PunchId).ToList()) Set(slot, own);
            if (Free(own) && EmptyHandSlot() is { } key) Set(key, own);
        }
        else if (ids.Contains(Poe2StartingSkills.PunchId))
        {
            foreach (byte slot in HandSlots.Where(s => Lost(_slots.GetValueOrDefault(s))).ToList()) Set(slot, Poe2StartingSkills.PunchId);
            if (Free(Poe2StartingSkills.PunchId) && EmptyHandSlot() is { } key) Set(key, Poe2StartingSkills.PunchId);
        }
        return moved;
    }

    // The keys that follow the hands: the left button, and on 1.0.1 the right one and the gamepad's X and RT (DefaultSkillBar).
    private static readonly byte[] HandSlots = [0, 2, PadSlot(PadButton.RT), PadSlot(PadButton.X)];

    // The mouse button free for the hands' skill on 1.0.1: the right one, else the left.
    private byte? EmptyHandSlot() => !_slots.ContainsKey(2) ? (byte)2 : !_slots.ContainsKey(0) ? (byte)0 : null;

    // A weapon set's hand types for the Actor's records: an empty main hand is a bare one (Unarmed), what the client puts there
    // itself (Punch needs it).
    internal (byte, byte) HandTypes(byte set)
    {
        var main = WornType(Poe2Equipment.MainRow(set));
        return (main is null ? InstanceSkillsPoe2.UnarmedType : Poe2Equipment.HandType(main),
            Poe2Equipment.HandType(WornType(Poe2Equipment.OffRow(set))));
    }

    private (byte Main, byte Off) ThirdHands() => WeaponSetCount > 2 ? HandTypes(2) : (InstanceSkillsPoe2.NoWeaponType, InstanceSkillsPoe2.NoWeaponType);

    // The hand records of an actor with the player's hands: the player, the Reflection, the Mirage.
    private byte[] WeaponRecordsOf(uint actor, string? stance = null) =>
        InstanceSkillsPoe2.WeaponRecords(actor, HandTypes(0), HandTypes(1), ThirdHands(),
            activeStance: stance, active: _weaponSet);

    // The weapon the skills are used with, with the active set's source byte (InstanceGemsPoe2.HandOf).
    internal InstanceGemsPoe2.Hand HandOf(IReadOnlyList<GrantedSkillPoe2>? skills) =>
        InstanceGemsPoe2.HandOf(skills, _weaponSet) with { Palm = HollowPalm ? _passiveNodes.FlatPhysicalDamage : null };

    // The Actor's hand records (0x324) when they or the active set differ from what was sent, or with `always`.
    private byte[]? HandRecords(bool always = false)
    {
        var records = (_weaponSet, HandTypes(0), HandTypes(1), ThirdHands());
        if (!always && records == _recordsSent) return null;
        // On 1.0 an empty name leaves the last explicit stance in place even with the refresh bit.
        // The Warrior's default stance lacks DoubleSlam. Both mace classes need the
        // ItemClasses.ItemStance name, including the off-hand suffix, on the first draw.
        // Stance(null, null) is "Unarmed" in every player ACT in build 27491293.
        bool sword = InstanceSkillsPoe2.UsesSwordStance(HandTypes(_weaponSet));
        var main = WornType(Poe2Equipment.MainRow(_weaponSet));
        bool mace = main is { Wieldable: 5 or 10, Stance: not null };
        _usesExplicitStance |= sword || mace;
        string? stance = null;
        if (_usesExplicitStance && !sword)
        {
            var off = OffHand;
            stance = main is { Stance: null } || off is { Stance: null } ? "default"
                : PlayerClips.Stance(main?.Stance, off?.Stance) ?? "default";
        }
        _recordsSent = records;
        return WeaponRecordsOf(PlayerId, stance);
    }

    // C→S 0xfe: the swap to a weapon set. The Stats component's active set (0x1d5), then what an equipment change of the
    // hands sends (the hand records, the skills made again for its main hand and with its source byte, the
    // look with every skill's weapon check, the skill bar, the stats), and 0xff, which ends the client's wait. A set
    // already active or out of range gets the active set again (a client outside lockstep has switched by itself).
    private IReadOnlyList<byte[]> SwapWeaponSet(byte set)
    {
        if (set >= WeaponSetCount || set == _weaponSet)
            return [InstanceEquipmentPoe2.ActiveWeaponSet(PlayerId, _weaponSet), InstanceEquipmentPoe2.WeaponSetAnswered()];
        NoteWeaponSetPassives();   // wave 101
        _weaponSet = set;
        // Martial Master, "Skills can build and retain Combo regardless of Weapon Set".
        if (BagStat("share_combo_across_weapon_sets_and_weapon_types") == 0) foreach (uint combo in _combo.Keys.ToList()) LoseCombo(combo);
        _player = _player with { WeaponSet = set };
        _onWeaponSet?.Invoke(set);
        if (measure is not null) MeasureLoadout();
        var messages = new List<byte[]> { InstanceEquipmentPoe2.ActiveWeaponSet(PlayerId, set) };
        messages.AddRange(WithOneSheet<List<byte[]>>(() => [.. EquipmentChanged(), .. WeaponSetPassiveStats()]));
        messages.Add(InstanceEquipmentPoe2.WeaponSetAnswered());
        return messages;
    }

    // The sheet with the new defences and the main hand's values, every hand and defence key sent (0 when gone), and the
    // energy shield moved by the change of its maximum, as a passive change does.
    private IEnumerable<byte[]> EquipmentStatsMessages()
    {
        int spiritBefore = SpiritMaximumUnlocked();
        var sheet = CurrentSheet();
        var stats = new Dictionary<uint, int>();
        foreach (uint key in HandKeys.Concat(DefenceKeys)) stats[key] = 0;
        foreach (var (key, value) in sheet.Stats.Concat(HandStatsOf())) stats[key] = value;
        _player = _player with { Stats = [.. (_player.Stats ?? []).Where(s => !stats.ContainsKey(s.Key)), .. stats.Where(s => s.Value != 0).Select(s => (s.Key, s.Value))] };
        // The worn mods' life and mana move the maximums as a passive does (not refilled; wave 42).
        (_maximumLife, _maximumMana) = (sheet.MaximumLife, sheet.MaximumMana);
        _playerLife = Math.Min(_playerLife, LifeStaying());
        _playerMana = Math.Min(_playerMana, ManaKept());
        int shield = _playerEnergyShield;
        _playerEnergyShield = MovedPool(_playerEnergyShield, _maximumEnergyShield, sheet.MaximumEnergyShield, Math.Max(sheet.MaximumEnergyShield, _shieldOverflows ? _playerEnergyShield : 0), ref _shieldOwed);
        _maximumEnergyShield = sheet.MaximumEnergyShield;
        var ward = MoveWard(sheet).Concat(MoveDivinity(sheet)).ToList();
        // The whole stat list, not just the keys that moved: live 2026-11-29 the changed keys alone left the gems' attribute
        // check without intelligence ("requires 9, you have 20") and the shield's maximum where it was (43/10), as if the
        // update replaced the list. The keys now gone go out as 0 after it.
        foreach (var m in SheetUpdate(
            [.. _player.Stats ?? [], .. stats.Where(s => s.Value == 0).Select(s => (s.Key, s.Value))])) yield return m;
        // Each pool again after the stats, as a level-up does: live 2026-11-29 a ring's +10 life (and earlier armour's
        // energy shield, 43/10) reached the maximum only on the next entry, with the stats update alone.
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
        if (_maximumEnergyShield > 0 || _playerEnergyShield != shield)
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        foreach (var m in ward) yield return m;
        // Gear moves the pool: its total and reservation as the persistent skills send them (the stats above hold the
        // sheet's Spirit, without BonusSpirit).
        if (spiritBefore != SpiritMaximumUnlocked() || BonusSpirit != 0) foreach (var m in SpiritMessages()) yield return m;
        foreach (var m in SprintStatsAgain()) yield return m;
        _nextPersistentCheck = 0;   // the active skills against the new pool and costs on the next frame (PersistentTick)
    }

    // The Spirit pool as SpiritMaximum computes it (none with Embrace the Night), for callers that already hold the lock.
    internal int SpiritMaximumUnlocked() => SpiritMaximumWith(PassiveStatBag());

    private int SpiritMaximumWith(Dictionary<string, int> stats) => Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(stats, Poe2PassiveStats.EmbraceTheNight) ? 0
        : BonusSpirit + (_player.Stats ?? []).Where(s => s.Key == SpiritKey).Sum(s => s.Value);

    private static bool SameRecord(GrantedSkillPoe2 a, GrantedSkillPoe2 b)
    {
        var x = new BlobWriter();
        var y = new BlobWriter();
        ActorSkillsPoe2.WriteRecord(x, a);
        ActorSkillsPoe2.WriteRecord(y, b);
        return x.ToArray().AsSpan().SequenceEqual(y.ToArray()) && a.Spell == b.Spell;
    }

    // Whether the held item may go into an equipment row now: its kind fits the row, the character meets its
    // requirements, and the hands may hold the pair (Poe2Equipment.Together). A weapon goes in the off hand beside
    // another only: the client's rule for an empty main hand is not known.
    internal bool CanWear(Item item, Poe2Items.ItemType type, byte row)
    {
        if (!Poe2Equipment.Fits(type, row) || row == Poe2Equipment.Ring3Row && !ThirdRing) return false;
        // Smith's Masterwork, "Can only use a Normal Body Armour".
        if (row == Poe2Equipment.BodyArmourRow && item.Rarity != ItemRarity.Normal && Keystone(OnlyNormalBodyArmour)) return false;
        var stats = PlayerStatBag();
        // "Can't use Body Armour": not beside the item, nor the item beside one (the latter inferred).
        if (row == Poe2Equipment.BodyArmourRow && S(stats, NoBodyArmour) != 0
            || Equipment[Poe2Equipment.BodyArmourRow].Items.Count > 0 && WornStats(row, item, type, bonded: false).Any(s => s.Id == NoBodyArmour && s.Value != 0)) return false;
        if (!MeetsRequirements(item, type, stats, row)) return false;
        // "Can only be wielded in the Main Hand" (0x1421407ca).
        if (row is Poe2Equipment.Offhand1Row or Poe2Equipment.Offhand2Row && Poe2ItemProperties.Stats(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash)
            .Any(s => s.Id == "local_can_only_be_wielded_in_main_hand" && s.Value != 0)) return false;
        if (Poe2Equipment.SetOf(row) is not byte set) return true;
        if (set >= WeaponSetCount) return false;
        byte mainRow = Poe2Equipment.MainRow(set), offRow = Poe2Equipment.OffRow(set);
        if (row == mainRow) return Poe2Equipment.Together(type, WornType(offRow), stats, Unique(Equipment[offRow].Items.FirstOrDefault()?.Item));
        return WornType(mainRow) is { } main ? Poe2Equipment.Together(main, type, stats, Unique(item))
            : Poe2Equipment.KindOf(type) is Poe2Equipment.Kind.Offhand or Poe2Equipment.Kind.Quiver;

        static bool Unique(Item? i) => i?.Rarity == ItemRarity.Unique;
    }

    // The client's check before an item is put on (ClientStrings LevelRequirementError, StrRequirementError ...): the level
    // the item says, and its attributes after the character's own requirement stats (0x1429186a0).
    private bool MeetsRequirements(Item item, Poe2Items.ItemType type, Dictionary<string, int> stats, byte row)
    {
        if (_level < (Poe2ItemProperties.LevelOverride(item, type, _modTable, Poe2Uniques.Current) ?? item.RequiredLevel ?? 0)) return false;
        if (S(stats, "global_no_attribute_requirements") != 0 || S(stats, "global_equipment_no_attribute_requirements") != 0) return true;
        bool weapon = type.Weapon is not null;
        int percent = 100 + S(stats, "global_equipment_attribute_requirements_+%") + S(stats, "global_item_attribute_requirements_+%")
            + (weapon ? S(stats, "global_weapon_attribute_requirements_+%") : 0);
        int times = weapon && S(stats, Poe2PassiveStats.GiantsBlood) != 0 ? 3 : 1;
        int Of(int value) => (int)Math.Max(0, Math.Round(value * percent * times / 100.0, MidpointRounding.AwayFromZero));
        var needs = Poe2ItemProperties.Requirements(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash);
        var sheet = CurrentSheet();
        // What else satisfies an attribute, in the client's order (0x14210c9d0).
        int needStrength = Of(needs.Strength), needDexterity = Of(needs.Dexterity), needIntelligence = Of(needs.Intelligence);
        bool strength = sheet.Strength >= needStrength, dexterity = sheet.Dexterity >= needDexterity, intelligence = sheet.Intelligence >= needIntelligence;
        bool melee = weapon && type.ClassName is not ("Bow" or "Crossbow" or "Wand" or "Sceptre" or "Staff");
        if (type.ClassName == "Gloves" && S(stats, "ignore_attribute_requirements_for_gloves") != 0) return true;
        if (melee && S(stats, "strength_can_satisfy_dexterity_and_intelligence_requirements_of_melee_weapons_and_skills") != 0)
            (dexterity, intelligence) = (dexterity || sheet.Strength >= needDexterity, intelligence || sheet.Strength >= needIntelligence);
        if (melee && S(stats, "dexterity_can_satisfy_strength_and_intelligence_requirements_of_melee_weapons_and_skills") != 0)
            (strength, intelligence) = (strength || sheet.Dexterity >= needStrength, intelligence || sheet.Dexterity >= needIntelligence);
        if (melee && S(stats, "ignore_strength_requirements_of_melee_weapons_and_skills") != 0) strength = true;
        if (weapon && Poe2Equipment.SetOf(row) is byte hand && row == Poe2Equipment.MainRow(hand) && S(stats, "ignore_strength_requirements_of_weapons_equipped_in_main_hand") != 0)
            strength = true;
        if (S(stats, "can_fulfill_dexterity_requirements_with_intelligence") != 0) dexterity |= sheet.Intelligence >= needDexterity;
        return strength && dexterity && intelligence;
    }

    /// <summary>The Actor's weapon records on entering (0x324 after the skill list), when either set holds anything.</summary>
    private IEnumerable<byte[]> EnterWeaponRecords()
    {
        if (Poe2Equipment.Rows.Any(row => Poe2Equipment.SetOf(row) is not null && WornType(row) is not null))
            yield return HandRecords(always: true)!;
    }
}
