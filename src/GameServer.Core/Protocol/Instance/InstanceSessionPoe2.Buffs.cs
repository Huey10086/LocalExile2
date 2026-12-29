using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Persistent skills, Spirit, buffs and warcries (PORTING-POE2.md, wave 64).
/// <list type="bullet">
/// <item>Spirit: the player's pool is the sheet's spirit (<see cref="World.Poe2Spirit.Of"/>: the Spirit Draught's 30 from
/// QuestStaticRewards, passives, every kind of gear, the increases), plus <see cref="BonusSpirit"/>. A persistent skill (its level's GrantedEffectsPerLevel
/// Reservation: a herald 30, Skeletal Arsonist 90 per minion) is switched on while it fits, in skill slot order, once the
/// player is in the world and whenever a gem is socketed; the client's switch (C→S 0x67, <see cref="SwitchPersistent"/>)
/// or a use of a persistent buff turns it on and off. One that does not fit then stays off until it is switched on: the
/// client lets no skill be switched on without its Spirit (0x140bdf460). When gear takes Spirit away or a gem's level
/// costs more, the skills are fitted again in slot order: one that no longer fits goes off with its minions, stays chosen
/// and comes on again once it does (the order is ours). The reserved total goes to the client with the pool as spirit
/// (<see cref="SpiritReservedKey"/>) and to each weapon set's pool (<see cref="InstanceCombatPoe2.SpiritReservation"/>):
/// from the pools the client shows what is left and gives its own reasons ("Not enough Spirit").</item>
/// <item>A persistent minion skill reserves Reservation × (its minions − first_X_minions_have_0_base_spirit_reservation):
/// Skeletal Warrior's two are free.</item>
/// <item>Blink and Black Powder Blitz take the place of the dodge roll (InstanceSessionPoe2.Blink.cs). The Heralds: InstanceSessionPoe2.Heralds.cs.</item>
/// <item>Warcries: the monsters within the cry's radius are taunted (they turn on the player); their power (normal 1,
/// magic 2, rare 5) empowers the next attacks, one per warcry_empowers_per_X_monster_power (10) up to the cap, at least
/// one: Infernal Cry adds infernal_cry_exerted_attack_all_damage_%_to_gain_as_fire_% (30 %) to their hits; Seismic Cry
/// hits the area with its secondary physical damage.</item>
/// <item>Buffs shown: through the skill engine's ApplyBuff / RemoveBuff (S→C 0x1eb / 0x1ec, sent when
/// data/poe2/buffs.json has the row; <see cref="BuffMessage"/> and <see cref="BuffRemovedMessage"/> replace them in
/// tests). The effects apply whether or not the buff is shown.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Client stat keys (Stats.datc64 row + 1): base_spirit and spirit (virtual).</summary>
    public static uint BaseSpiritKey => 0x3deau;
    public static uint SpiritKey => 0x3decu;

    /// <summary>The Spirit the player's skills reserve together: spirit_reserved, which the client's spirit_unreserved takes off
    /// spirit (0x142647db0, build 27491293). Not <see cref="SpiritReservationKey"/>: that is one skill's own cost, and every
    /// action reads the player's stats with its skill's. With a herald's 30 there the client took each attack, spell and
    /// dodge roll for one that reserves 30 itself, refused it (0x141c15783, 0x141c1587f) and dropped it without a word, while
    /// the server went on (live 2026-12-25).</summary>
    public static uint SpiritReservedKey => 0x6f77u;

    /// <summary>spirit_reservation (virtual): what one skill reserves.</summary>
    public static uint SpiritReservationKey => 0x3dfeu;

    /// <summary>The player's Spirit as the client reads it: spirit and, of it, spirit_reserved (free Spirit is the one less the
    /// other, 0x14265c2f0 on 1.0.1).</summary>
    public static IReadOnlyList<(uint Key, int Value)> SpiritStats(int maximum, int reserved) =>
        [(SpiritKey, maximum), (SpiritReservedKey, reserved)];

    /// <summary>Spirit added to the player's pool (a test aid: Game_POE2_SPIRIT).</summary>
    public int BonusSpirit { get; set; }

    /// <summary>Replaces the buff message for an object (object id, BuffDefinitions Id, duration in ms, 0 = until
    /// removed), for tests; null (the default) sends K0's S→C 0x1eb through <see cref="ApplyBuff"/>.</summary>
    public Func<uint, string, int, byte[]?>? BuffMessage { get; set; }

    /// <summary>Replaces the message that takes a buff off an object (object id, BuffDefinitions Id); null: K0's 0x1ec.</summary>
    public Func<uint, string, byte[]?>? BuffRemovedMessage { get; set; }

    internal IEnumerable<byte[]> ShowBuff(uint objectId, string? buff, double seconds, double now, uint skillId = 0, ushort action = 0, IReadOnlyList<int>? values = null, int stacks = 1)
    {
        if (buff is null) return [];
        if (BuffMessage is { } make)
            return make(objectId, buff, double.IsPositiveInfinity(seconds) ? 0 : (int)Math.Round(seconds * 1000)) is { } m ? [m] : [];
        return ApplyBuff(objectId, buff, seconds, now, skillId, stacks, values, action: action);
    }

    private IEnumerable<byte[]> HideBuff(uint objectId, string? buff, double now)
    {
        if (buff is null) return [];
        if (BuffRemovedMessage is { } make) return make(objectId, buff) is { } m ? [m] : [];
        return RemoveBuff(objectId, buff);
    }

    /// <summary>The player's Spirit pool.</summary>
    public int SpiritMaximum
    {
        get
        {
            lock (_lock)
                return SpiritMaximumUnlocked();
        }
    }

    /// <summary>The Spirit the active persistent skills reserve.</summary>
    public int SpiritReserved { get { lock (_lock) return _activePersistent.Values.Sum(a => a.Reservation) + SpiritOfTotems; } }

    /// <summary>The active persistent skills' ids.</summary>
    public IReadOnlyList<uint> ActivePersistent { get { lock (_lock) return [.. _activePersistent.Values.Select(a => a.SkillId)]; } }

    // Minions: how many of a minion skill's it has the Spirit for, at most what the player wants.
    // Effect: the skill that went on. Every main hand's own skill has the same skill id, so the id alone does not tell a changed weapon.
    internal sealed record Active(uint SkillId, string Effect, Poe2SkillKinds.Info Info, int Reservation, int Minions = 0)
    {
        public int LifePermyriad { get; init; }      // Atziri's Communion
    }

    // By skill slot. A slot is met once, when its gem comes: its skill goes on then, for every weapon set, if it fits. The
    // ones chosen for the set in hand are on, or off only until their Spirit is back; the others stay off until the player
    // switches them on. Both are saved with the character: the client keeps no choice of its own (its senders of 0x67 are
    // widgets' clicks: 0x140346bb0, 0x140bb4b67, 0x140bda360, 0x140bda6d0, 0x140bdf390, 0x140be3ea0, 0x140be40b0) and takes
    // the list it is sent on entering an area.
    internal readonly SortedDictionary<byte, Active> _activePersistent = [];
    private readonly HashSet<byte> _metPersistent = [];
    private readonly SortedDictionary<byte, InstanceProtocolPoe2.SkillSwitch> _chosenPersistent = [];

    // How many minions the player chose for a slot's skill, per weapon set (0: as many as the skill starts with). Up to 31 are saved.
    private readonly Dictionary<byte, InstanceProtocolPoe2.SkillSwitch> _minionsChosen = [];
    private const int MinionCountBits = 5, MostMinionsSaved = (1 << MinionCountBits) - 1;

    // Whether the player chooses how many: the client's panel has a number only for a skill of the type MultipleReservation without
    // skill_desired_amount_override, and any other is on or off (0x140bf8b10, 0x140bfd120, 0x140bfd240).
    private static bool CountIsChosen(Poe2Gems.Gem gem, Poe2Gems.Combat combat) => gem.Effect.Is("MultipleReservation") && !gem.Effect.Is("ReservesManually")
        && combat.Stat("skill_desired_amount_override") <= 0 && PackSize(combat) <= 0;

    // How many minions of a slot's skill the player wants with a weapon set. The panel's plus asks only whether the next minion's Spirit is
    // free (0x140bda360) and knows no other most, so one that costs nothing could be asked for without end. Ours: past what the skill
    // starts with, or its free ones, only those count that cost something, whatever the client sends.
    private int MinionsWanted(byte slot, (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info) k, int set)
    {
        int own = DesiredMinions(k.Combat);
        // Loyal Pack, "Summon an additional Infernal Hound": 2 allowed, where the skill's own stat says 1.
        if (k.Combat.Stat("infernal_familiar_minion_burn_radius") > 0 && BagStat("number_of_infernal_familiars_allowed") is > 0 and var hounds) return Math.Max(hounds, own);
        if (!CountIsChosen(k.Gem, k.Combat) || _minionsChosen.GetValueOrDefault(slot).At(set) is not (> 0 and var chosen)) return own;
        int free = Math.Max(own, k.Combat.Stat(FreeMinions));
        return chosen <= free || ReservationOf(slot, k, chosen) > ReservationOf(slot, k, free) || LifeReservation(slot, k, chosen) > LifeReservation(slot, k, free) ? chosen : free;
    }

    private const string FreeMinions = "first_X_minions_have_0_base_spirit_reservation";

    // As many of them as `left` Spirit is enough for, one at least, and what they reserve (the client's panel has a reason of
    // its own for fewer: "not enough Spirit to summon desired amount"). That the rest stay out for it is ours.
    // Those that reserve life leave some of it, with what the other skills reserve.
    private (int Minions, int Reservation, int Life) MinionsFor(byte slot, (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info) k, int set, int left)
    {
        if (k.Info.Kind != Poe2SkillKinds.Kind.PersistentMinion) return (0, ReservationOf(slot, k), LifeReservation(slot, k));
        int others = _activePersistent.Where(a => a.Key != slot).Sum(a => a.Value.LifePermyriad);
        for (int n = MinionsWanted(slot, k, set); ; n--)
            if ((ReservationOf(slot, k, n), LifeReservation(slot, k, n)) is var (cost, life) && (cost <= left && (life == 0 || others + life < 10_000) || n <= 1))
                return (n * Math.Max(1, PackSize(k.Combat)), cost, life);   // a pack is one, and costs once
    }

    /// <summary>Gets the whole list of the persistent skills' switches to save after each change: one value per skill slot
    /// with such a skill, slot &lt;&lt; 8 | the weapon sets it is on for (bit n = set n; 0: switched off) | the minions chosen for
    /// each set &lt;&lt; 16, 21 and 26 (0: none chosen), and one per slot whose
    /// skill the player keeps from a weapon set, slot &lt;&lt; 8 | those sets &lt;&lt; 3.</summary>
    public Action<IReadOnlyList<int>>? OnSkillSwitches { get; init; }

    /// <summary>The saved switches (<see cref="OnSkillSwitches"/>). None: an older save, whose skills go on as new gems' do.</summary>
    public IReadOnlyList<int>? SkillSwitches
    {
        init
        {
            foreach (int saved in value ?? [])
            {
                if (saved < 0 || (saved >> 8 & byte.MaxValue) is not (< InstanceGemsPoe2.GemSlotCount and var at)) continue;
                if ((saved >> 3 & InstanceProtocolPoe2.AllWeaponSets) is > 0 and var kept)
                {
                    _keptFromSets[InstanceGemsPoe2.GemSkillId(at)] = (byte)kept;
                    continue;
                }
                if (!_metPersistent.Add((byte)at)) continue;
                if ((saved & 7) != 0) _chosenPersistent[(byte)at] = InstanceProtocolPoe2.SkillSwitch.Of(saved & 7);
                byte Chosen(int set) => (byte)(saved >> 16 + set * MinionCountBits & MostMinionsSaved);
                if (saved >> 16 != 0) _minionsChosen[(byte)at] = new(Chosen(0), Chosen(1), Chosen(2));
            }
            _savedSwitches = CurrentSwitches();
            RecordsWithTheirSets();
        }
    }

    private int[] _savedSwitches = [];

    private int[] CurrentSwitches() =>
        [.. _metPersistent.Where(s => !OfItem(s)).Order().Select(s => s << 8 | _chosenPersistent.GetValueOrDefault(s).Sets
                | Enumerable.Range(0, 3).Sum(set => Math.Min((int)_minionsChosen.GetValueOrDefault(s).At(set), MostMinionsSaved) << 16 + set * MinionCountBits))
            .Concat(_keptFromSets.Select(k => (Slot: InstanceGemsPoe2.SlotOf(k.Key), Sets: k.Value))
                .Where(k => k.Slot < InstanceGemsPoe2.GemSlotCount && !_metPersistent.Contains((byte)k.Slot))
                .Select(k => (int)k.Slot << 8 | k.Sets << 3).Order())];

    // The weapon sets the player keeps a skill from, by skill: the boxes "Used with weapon set N" that are not ticked. A
    // persistent skill's boxes are its switch. A gem's are saved; those of a skill without a gem last until the next area.
    internal readonly Dictionary<uint, byte> _keptFromSets = [];

    private byte WeaponSetsOf(uint skillId) => (byte)(InstanceProtocolPoe2.AllWeaponSets & ~_keptFromSets.GetValueOrDefault(skillId));

    // The client's settings of a skill (C→S 0x67), which it has set in its own list already. That the client keeps to the sets
    // is its part: a use from a set the player took a skill out of is not refused here.
    private IReadOnlyList<byte[]> ConfigureSkill(uint skillId, byte sets, InstanceProtocolPoe2.SkillSwitch set, double now)
    {
        if (!_skillListIds.Contains(skillId)) return [];
        if (SkillKind(skillId) is not { } k || !IsPersistent(k.Info))
        {
            if (sets == InstanceProtocolPoe2.AllWeaponSets) _keptFromSets.Remove(skillId);
            else _keptFromSets[skillId] = (byte)(InstanceProtocolPoe2.AllWeaponSets & ~sets);
            SaveSwitches();
            if (SkillSetSwap) return [.. PassiveSkillRecordsChanged(), .. SwitchPersistent(skillId, set, now)];     // its record names the set it is used with
        }
        return SwitchPersistent(skillId, set, now);
    }

    internal void SaveSwitches()
    {
        var now = CurrentSwitches();
        if (now.SequenceEqual(_savedSwitches)) return;
        _savedSwitches = now;
        OnSkillSwitches?.Invoke(now);
    }

    // Whether a slot's skill is to be on with the weapon set in hand. The weapon's own always is.
    private bool Wanted(byte slot) => OfItem(slot) || !SkillSlotClosed(slot) && _chosenPersistent.GetValueOrDefault(slot).In(_weaponSet);

    // The switch the client's skill list holds for a skill, per weapon set (InstanceProtocolPoe2.SkillList), as last sent
    // or received. A missing one is off.
    private readonly Dictionary<uint, InstanceProtocolPoe2.SkillSwitch> _switchTold = [];
    private double _nextPersistentCheck;

    /// <summary>The Spirit a persistent skill reserves at its level (0 for any other), with <paramref name="socketed"/> for the
    /// skills in its sockets (part of the base: inferred from the stat's name). The client's calculators (0x1427d1280, then
    /// 0x1427d4b20): the base, with what the supports reserve themselves, times their ReservationMultipliers, whole points
    /// only, then the efficiency; a minion skill's is that of one minion (0x140bda82c).</summary>
    public static int Reservation(Poe2SkillKinds.Info info, Poe2Gems.Combat c, double efficiency = 1, int socketed = 0, int? minions = null)
    {
        int Of(int spirit) => Reserved(spirit * c.SupportReservationPermyriad / 10000, efficiency);
        return info.Kind switch
        {
            Poe2SkillKinds.Kind.PersistentMinion =>
                Of(c.Reservation) * Math.Max(0, (minions ?? DesiredMinions(c)) - c.Stat(FreeMinions)) + Of(c.SupportSpirit),   // a minion each
            Poe2SkillKinds.Kind.Persistent or Poe2SkillKinds.Kind.RagingSpirits => Of(c.Reservation + c.SupportSpirit + socketed),
            _ => 0,
        };
    }

    /// <summary>A reservation with its efficiency, a divisor (the client's spirit_reservation, 0x1427d4b20: 100 with 25 and 25 is 67).</summary>
    public static int Reserved(int spirit, double efficiency) => (int)Math.Round(spirit / Math.Max(0.01, efficiency), MidpointRounding.AwayFromZero);

    private static bool IsPersistent(Poe2SkillKinds.Info info) =>
        info.Kind is Poe2SkillKinds.Kind.PersistentMinion or Poe2SkillKinds.Kind.Persistent or Poe2SkillKinds.Kind.RagingSpirits;

    // The socketed persistent skills against the active ones: a gem gone is switched off, a new one on if it fits.
    // The pool and the costs move with the gear and the gems' levels, so the active ones are fitted again first, in slot
    // order: each keeps its place at its cost now while that fits in what the lower slots leave, else it goes off (the
    // player did not switch it off: it comes on again once it fits). One not chosen for the weapon set in hand goes off.
    private IEnumerable<byte[]> PersistentTick(double now)
    {
        if (now < _nextPersistentCheck) yield break;
        _nextPersistentCheck = now + 0.5;
        bool changed = false;
        // Ancestral Bond: what the totems reserve comes off first; when it does not fit any more, the oldest totem goes. That they come before
        // the skills is ours. `left` is never below 0: a skill that costs nothing would go off.
        int pool = SpiritMaximumUnlocked();
        while (SpiritOfTotems > pool)
        {
            foreach (var m in Unsummon(_minions.FindIndex(m => m.TotemRadius > 0), now)) yield return m;
            changed = true;
        }
        int left = pool - SpiritOfTotems;
        foreach (var (slot, active) in _activePersistent.ToList())
        {
            // One sceptre changed directly for another: the old one's skill goes, the new one's comes on below.
            if (SkillKind(active.SkillId) is { } held && held.Gem.Effect.Id != active.Effect)
            {
                foreach (var m in Deactivate(slot, now)) yield return m;
                changed = true;
                continue;
            }
            // Upgraded to a level whose type the data lacks: the minions that stand stay, and the skill ends with the last of them, as no
            // other can rise (ours; the lack is the data's, not the game's).
            // A gem whose requirements are short goes off like one that does not fit (ours; InstanceSessionPoe2.GemRequirements.cs).
            var (minions, cost, ofLife) = Wanted(slot) && !GemUnusable(active.SkillId, now) && SkillKind(active.SkillId) is { } k && IsPersistent(k.Info) && (!LacksType(k.Info, k.Combat) || _minions.Exists(m => m.SkillId == active.SkillId)) && !CompanionsFull(slot, k.Gem, onlyBefore: true) && !OtherWeaponManifested(k.Gem) ? MinionsFor(slot, k, _weaponSet, left) : (0, int.MaxValue, 0);
            if (cost > left)
                foreach (var m in Deactivate(slot, now)) yield return m;
            else
            {
                left -= cost;
                if (cost == active.Reservation && minions == active.Minions && ofLife == active.LifePermyriad) continue;
                _activePersistent[slot] = active with { Reservation = cost, Minions = minions, LifePermyriad = ofLife };
                foreach (var m in KeepMinions(slot, now)) yield return m;
                if (ofLife > active.LifePermyriad) foreach (var m in ReserveLife()) yield return m;
            }
            changed = true;
        }
        // What the worn items grant (a sceptre's warriors, Sylvan's Effigy's wolf) comes after the gems'.
        _metPersistent.RemoveWhere(s => !_gems.ContainsKey(s));
        foreach (byte gone in _chosenPersistent.Keys.Where(s => !_gems.ContainsKey(s)).ToList()) _chosenPersistent.Remove(gone);
        foreach (byte gone in _minionsChosen.Keys.Where(s => !_gems.ContainsKey(s)).ToList()) _minionsChosen.Remove(gone);
        foreach (uint gone in _keptFromSets.Keys.Where(id => InstanceGemsPoe2.SlotOf(id) is var s && s < InstanceGemsPoe2.GemSlotCount && !_gems.ContainsKey((byte)s)).ToList())
            _keptFromSets.Remove(gone);
        foreach (var slot in _gems.Keys.Append(WeaponSkillSlot).Concat(ModSkillSlots).ToList())
        {
            if (_activePersistent.ContainsKey(slot)) continue;
            if (SkillKind(PersistentSkillId(slot)) is not { } k || !IsPersistent(k.Info)) continue;
            if (!CanManifest(k.Gem)) continue;
            if (GemUnusable(PersistentSkillId(slot), now)) { NoteRefused(PersistentSkillId(slot), now, once: true); continue; }
            bool met = !_metPersistent.Add(slot);
            if (met && !Wanted(slot)) continue;
            var sent = Activate(slot, now);
            if (sent is null) { NoteRefused(PersistentSkillId(slot), now, once: true); continue; }
            if (!met && !OfItem(slot)) _chosenPersistent[slot] = InstanceProtocolPoe2.SkillSwitch.On;
            changed = true;
            foreach (var m in sent) yield return m;
        }
        foreach (var m in RenewMinions(now)) yield return m;
        SaveSwitches();
        if (changed) foreach (var m in SpiritMessages()) yield return m;
        foreach (var m in SwitchMessages()) yield return m;
    }

    // The main hand's granted skill among the slots (as SupportsOf's).
    private const byte WeaponSkillSlot = byte.MaxValue;

    // Whether a slot is a worn item's own skill: on as long as it is worn (ours; no switch of it is saved), after every gem slot.
    private static bool OfItem(byte slot) => slot >= FirstModSkillSlot;

    private static uint PersistentSkillId(byte slot) =>
        slot == WeaponSkillSlot ? Poe2StartingSkills.WeaponGrantedSkillId
        : OfItem(slot) ? ModSkillId((byte)(slot - FirstModSkillSlot)) : InstanceGemsPoe2.GemSkillId(slot);

    private IEnumerable<byte[]> SpiritMessages()
    {
        yield return InstanceCombatPoe2.StatsUpdate(PlayerId, SpiritStats(SpiritMaximum, SpiritReserved));
        foreach (var m in CompanionCountMessages()) yield return m;
        for (byte set = 0; set < WeaponSetCount; set++)
            yield return InstanceCombatPoe2.SpiritReservation(PlayerId, set, ReservedIn(set));
    }

    // What the skills chosen for a weapon set reserve. For the set not in hand: the gems' that fit, with the pool and the
    // costs of the one in hand (the client is sent one maximum for both).
    private int ReservedIn(byte set)
    {
        if (set == _weaponSet) return SpiritReserved;
        int maximum = SpiritMaximumUnlocked(), reserved = SpiritOfTotems;   // the totems stay over a swap
        foreach (var (slot, chosen) in _chosenPersistent)
            if (chosen.In(set) && SkillKind(PersistentSkillId(slot)) is { } k && MinionsFor(slot, k, set, maximum - reserved).Reservation is var cost && reserved + cost <= maximum)
                reserved += cost;
        return reserved;
    }

    // A persistent skill's switch as the client's skill list has it: a minion skill's is how many minions, which the client
    // compares with its Actor's (0x1421b0eb0).
    private InstanceProtocolPoe2.SkillSwitch SwitchOf(uint skillId)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (slot >= InstanceGemsPoe2.GemSlotCount || !_chosenPersistent.TryGetValue((byte)slot, out var chosen) || SkillKind(skillId) is not { } k) return default;
        byte In(int set) => (byte)(!chosen.In(set) ? 0 : k.Info.Kind == Poe2SkillKinds.Kind.PersistentMinion ? Math.Min(MinionsWanted((byte)slot, k, set), byte.MaxValue) : 1);
        return new(In(0), In(1), In(2));
    }

    // The skill list's entries whose switch the client has otherwise.
    private IEnumerable<byte[]> SwitchMessages()
    {
        var changed = _skillListIds.Where(id => SwitchOf(id) != _switchTold.GetValueOrDefault(id)).ToList();
        if (changed.Count > 0) yield return SkillListUpdate(changed);
    }

    // The client's switch (C→S 0x67): the skill's whole entry of the list, sent for its other settings too, so only a
    // switch that differs from the last one counts. The choice is per weapon set, and the skill goes on or off as the set in
    // hand has it; one that does not fit is put back in the client's list, whose panel says why.
    private IReadOnlyList<byte[]> SwitchPersistent(uint skillId, InstanceProtocolPoe2.SkillSwitch set, double now)
    {
        var told = _switchTold.GetValueOrDefault(skillId);
        _switchTold[skillId] = set;
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (set == told || slot >= InstanceGemsPoe2.GemSlotCount || SkillKind(skillId) is not { } k || !IsPersistent(k.Info)) return [];
        if (k.Info.Kind == Poe2SkillKinds.Kind.PersistentMinion && set.Sets != 0)
        {
            // A set it is off for keeps its number.
            var kept = _minionsChosen.GetValueOrDefault((byte)slot);
            byte Of(int at) => set.In(at) ? set.At(at) : kept.At(at);
            _minionsChosen[(byte)slot] = new(Of(0), Of(1), Of(2));
        }
        return Choose((byte)slot, set.Sets, now);
    }

    // The player's choice for a slot's persistent skill, by weapon set.
    private List<byte[]> Choose(byte slot, int sets, double now)
    {
        var before = _chosenPersistent.GetValueOrDefault(slot);
        var chosen = InstanceProtocolPoe2.SkillSwitch.Of(sets);
        var sent = new List<byte[]>();
        _metPersistent.Add(slot);
        if (!chosen.In(_weaponSet)) sent.AddRange(Deactivate(slot, now));
        else if (!_activePersistent.ContainsKey(slot))
        {
            if (Activate(slot, now) is { } on) sent.AddRange(on);
            else if (!before.In(_weaponSet)) chosen = before;                               // refused
        }
        bool refitted = false;
        if (_activePersistent.TryGetValue(slot, out var active) && SkillKind(active.SkillId) is { } k
            && MinionsFor(slot, k, _weaponSet, SpiritMaximum - SpiritReserved + active.Reservation) is var fit && fit.Minions != active.Minions)
        {
            _activePersistent[slot] = active with { Reservation = fit.Reservation, Minions = fit.Minions, LifePermyriad = fit.Life };
            sent.AddRange(KeepMinions(slot, now));
            if (fit.Life > active.LifePermyriad) sent.AddRange(ReserveLife());
            refitted = true;
        }
        if (chosen.Sets == 0) _chosenPersistent.Remove(slot);
        else _chosenPersistent[slot] = chosen;
        SaveSwitches();
        if (chosen.Sets != before.Sets || refitted) sent.AddRange(SpiritMessages());
        sent.AddRange(SwitchMessages());
        return sent;
    }

    // What is reserved of the life is gone at once.
    private List<byte[]> ReserveLife()
    {
        if (_playerLife <= LifeKept()) return [];
        _playerLife = LifeKept();
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
    }

    // Seconds between two minions of a skill that rise one after the other.
    // The stat is one of the skill's own set, not of its level (the three packs: 100 ms).
    private static double RiseInterval(Poe2Gems.Gem gem, int level) =>
        SkillCooldownPoe2.SkillStats(gem, level).TryGetValue("skill_minion_summon_delay_interval_ms", out int ms) ? ms / 1000.0 : MinionRiseSeconds;

    // Switches a slot's persistent skill on if available and its Spirit fits.
    private List<byte[]>? Activate(byte slot, double now)
    {
        uint skillId = PersistentSkillId(slot);
        if (SkillKind(skillId) is not { } k || LacksType(k.Info, k.Combat)) return null;
        var (minions, reservation, ofLife) = MinionsFor(slot, k, _weaponSet, SpiritMaximum - SpiritReserved);
        if (SpiritReserved + reservation > SpiritMaximum || CompanionsFull(slot, k.Gem)) return null;
        if (LifeReservedPermyriad() + ofLife >= 10_000) return null;
        _activePersistent[slot] = new(skillId, k.Gem.Effect.Id, k.Info, reservation, minions) { LifePermyriad = ofLife };
        _panelDamageStale = true;
        var sent = new List<byte[]>();
        double each = RiseInterval(k.Gem, k.Level);
        if (k.Info.Kind == Poe2SkillKinds.Kind.PersistentMinion)
            for (int n = 0; n < minions; n++) _resummons.Add((skillId, now + each * n, false));
        if (ofLife > 0) sent.AddRange(ReserveLife());
        sent.AddRange(SwitchedSkillRecord(skillId));
        // With its skill: the client shows a skill as on by the skill buff that names it (0x1420cbaf0).
        sent.AddRange(ShowBuff(PlayerId, k.Info.Buff, double.PositiveInfinity, now, skillId, k.Gem.Effect.Action, stacks: EnergyPercent(skillId) ?? 1));
        if (k.Info.Buff == "herald_of_thunder") sent.AddRange(ThunderSound(ThunderOnSound, now));
        if (DodgeReplacements.ContainsKey(k.Gem.Effect.Id)) sent.AddRange(BuiltUpChanged(now));
        return sent;
    }

    // Brings a skill's minions to the number it keeps: more rise as at the start, the last ones go.
    private List<byte[]> KeepMinions(byte slot, double now)
    {
        var sent = new List<byte[]>();
        if (!_activePersistent.TryGetValue(slot, out var active) || active.Info.Kind != Poe2SkillKinds.Kind.PersistentMinion) return sent;
        int have = _minions.Count(m => m.SkillId == active.SkillId) + _resummons.Count(r => r.SkillId == active.SkillId) + _reviving.Count(dead => dead.SkillId == active.SkillId);
        double each = SkillKind(active.SkillId) is { } kept ? RiseInterval(kept.Gem, kept.Level) : MinionRiseSeconds;
        for (int n = 0; n < active.Minions - have; n++) _resummons.Add((active.SkillId, now + each * n, false));
        // Too many: first those that have not risen yet, then the dead ones, the living last (the order is ours).
        while (have > active.Minions && _resummons.FindLastIndex(r => r.SkillId == active.SkillId && !r.Revived) is >= 0 and var waiting)
        {
            _resummons.RemoveAt(waiting);
            have--;
        }
        while (have > active.Minions)
        {
            if (_reviving.FindLastIndex(dead => dead.SkillId == active.SkillId) is >= 0 and var dead) _reviving.RemoveAt(dead);
            else if (_resummons.FindLastIndex(r => r.SkillId == active.SkillId) is >= 0 and var due) _resummons.RemoveAt(due);
            else break;
            have--;
            // Its place in the list, which was kept for its return.
            _deployed.Remove(_deployed.LastOrDefault(d => d.Value.Waiting && d.Value.SkillId == active.SkillId).Key);
        }
        for (int k = _minions.Count - 1; k >= 0 && have > active.Minions; k--)
            if (_minions[k].SkillId == active.SkillId)
            {
                _minions[k].Persistent = false;
                sent.AddRange(Unsummon(k, now));
                have--;
            }
        return sent;
    }

    // The slots whose gem got another level, quality or support since the last check.
    private readonly HashSet<byte> _changedGems = [];

    // A minion is what its gem was when it was summoned. After a change of the gem the living ones go and as many rise again, as when
    // the skill is switched off and on; the dead ones come back changed anyway. That they are replaced at once and not changed in place
    // is inferred: neither the client nor a source says it. It waits for the next check, which first weighs the skill's new cost.
    internal void GemChanged(byte slot)
    {
        if (_spiritVessel?.Skills.Any(copy => copy.Slot == slot) == true) DismissVessel();
        _changedGems.Add(slot);
        _nextPersistentCheck = 0;
    }

    private List<byte[]> RenewMinions(double now)
    {
        var sent = new List<byte[]>();
        foreach (byte slot in _changedGems)
        {
            if (!_activePersistent.TryGetValue(slot, out var active) || active.Info.Kind != Poe2SkillKinds.Kind.PersistentMinion
                || SkillKind(active.SkillId) is not { Info.Variety: { } variety } k || SkillMinionType(variety, k.Combat) is null) continue;
            for (int m = _minions.Count - 1; m >= 0; m--)
                if (_minions[m].SkillId == active.SkillId)
                {
                    _minions[m].Persistent = false;
                    sent.AddRange(Unsummon(m, now));
                }
            _resummons.RemoveAll(r => r.SkillId == active.SkillId && !r.Revived);     // those still to rise begin anew too
            sent.AddRange(KeepMinions(slot, now));
        }
        _changedGems.Clear();
        return sent;
    }

    // Switches it off: its minions go (without coming back) and its buff.
    private IEnumerable<byte[]> Deactivate(byte slot, double now)
    {
        if (!_activePersistent.Remove(slot, out var active)) yield break;
        _panelDamageStale = true;
        _resummons.RemoveAll(r => r.SkillId == active.SkillId);
        _reviving.RemoveAll(dead => dead.SkillId == active.SkillId);
        for (int k = 0; k < _minions.Count; k++)
            if (_minions[k].SkillId == active.SkillId)
            {
                _minions[k].Persistent = false;
                foreach (var m in Unsummon(k--, now)) yield return m;
            }
        Undeploy(d => d.SkillId == active.SkillId);     // the dead ones that waited
        foreach (var m in SwitchedSkillRecord(active.SkillId)) yield return m;
        foreach (var m in HideBuff(PlayerId, active.Info.Buff, now)) yield return m;
        if (active.Info.Buff == "herald_of_thunder")
            foreach (var m in ThunderSound(ThunderOffSound, now)) yield return m;
        if (DodgeReplacements.ContainsKey(active.Effect))
            foreach (var m in BuiltUpChanged(now)) yield return m;
    }

    // A use of a persistent buff (or Raging Spirits) toggles it, for every weapon set as the panel's own switch does.
    private IEnumerable<byte[]> TogglePersistent(byte slot, double now) =>
        Choose(slot, _activePersistent.ContainsKey(slot) ? 0 : InstanceProtocolPoe2.SkillSwitch.On.Sets, now);

    // By the gem's name alone: every hit and death asks this many times, and a skill's combat values are dear to make.
    private bool PersistentOn(string effectId)
    {
        foreach (byte slot in _activePersistent.Keys)
            if (Poe2SkillKinds.RuleOf(slot == WeaponSkillSlot ? MainHand?.Grants?.Id : OfItem(slot) ? ModSkillOf((byte)(slot - FirstModSkillSlot))?.Gem.Effect.Id : _gems.TryGetValue(slot, out var g) ? g.Gem.Effect.Id : null) == effectId) return true;
        return false;
    }

    /// <summary>Whether each swing of a held attack spends an empowered attack, as a press does (env <c>Game_POE2_HELD_SWINGS_SPEND=0</c>: only the
    /// press did, and every later swing kept what the first one had). The shield's beats are one channel and stay one use.</summary>
    public static bool HeldSwingsSpend { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HELD_SWINGS_SPEND") != "0";

    // A use of any player skill: the elements its hits will have (its gem's tags; Default Attack and Punch physical, the
    // wand's Chaos Bolt chaos) and an empowered attack spent.
    // Raising a shield or parrying deals no damage: only its blow back (`strikes`) is an attack a warcry empowers. 1.0.0c's patch notes
    // (web, several pages): warcries no longer empower attacks that deal no damage.
    private IEnumerable<byte[]> NoteSkillUse(uint skillId, double now, bool strikes = false)
    {
        if (_noteDone) yield break;
        var gem = GemOfSkill(skillId);
        var skill = _player.Skills?.FirstOrDefault(s => s.Id == skillId);
        _playerHitElements = gem is not null ? Poe2SkillKinds.ElementsOfTags(_gemTable.Tags(gem))
            : skill is not null && AttackPoe2.Of(skill) is { Projectile: true } ? Poe2SkillKinds.Element.Chaos : Poe2SkillKinds.Element.Physical;
        bool raises = skillId == Poe2StartingSkills.BlockingSkillId;
        if (raises) gem = BlockingGem;
        // KeywordPopups Warcry: they empower "subsequent Melee Attacks".
        bool melee = gem is null ? skill is not null && AttackPoe2.Of(skill) is { Projectile: false, Ranged: false }
            : IsMelee(gem) && _gemTable.Tags(gem).Contains(Poe2SkillKinds.AttackTag);
        melee &= !raises || strikes;
        // Whispers of the Damned's own text says "subsequent Attacks" instead: any kind, but not the loading of a crossbow.
        bool attack = melee || _empowersAnyAttack && (gem is null ? skill is not null && AttackPoe2.Of(skill) is { } own && (!own.Projectile || own.Ranged)
            : _gemTable.Tags(gem).Contains(Poe2SkillKinds.AttackTag)
                && !Loads(skillId));
        // Seismic Cry empowers Slams, Fortifying Cry shield skills alone.
        attack &= _empowersOnly is not { } only || gem?.Effect.Is(only) == true;
        attack &= !raises || strikes;
        attack &= !(HitDebuffs && gem?.Effect.Flag(0, "cannot_be_empowered_by_warcries") == true);
        // Fortifying Cry's go with a Shield Wall's shattering, not with the use that raises it (WallWaves).
        attack &= !(_empowerWaves && gem?.Effect.Id == ShieldWallEffect);
        _empoweredUse = attack && _empowered > 0;
        if (_empoweredUse) _waveLeft = _empowerWaves;
        if (_empoweredUse) _shockwaved.Clear();
        // Tireless: "Supported Skills have {0}% chance to not count Attacks they Empower".
        bool counts = _empoweredUse && EmpowermentCounts();
        SpendTempered(skillId, melee);
        SpendBurst(skillId, melee, now);
        if (_empoweredUse) (_empowered, _empoweredSkill, _shockwavesLeft) = (_empowered - (counts ? 1 : 0), skillId, _empowerShockwaves?.PerAction ?? 0);
        yield break;
    }

    private bool EmpowermentCounts() => !Roll(GemModifiers(_empoweredBy).Stat("chance_for_exerted_attacks_to_not_reduce_count_%")
        + (Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "chance_for_exerted_attacks_to_not_reduce_count_%") : 0));

    private Poe2Gems.Gem? GemOfSkill(uint skillId)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        return slot < InstanceGemsPoe2.GemSlotCount && _gems.TryGetValue((byte)slot, out var g) ? g.Gem : null;
    }

    private Poe2SkillKinds.Element _playerHitElements = Poe2SkillKinds.Element.Physical;

    // Warcry empowerment: how many attacks are left and how much they gain (Infernal Cry's 30 % as fire, in percent).
    internal int _empowered, _empowerFire;
    private bool _empoweredUse, _empowersAnyAttack;
    private uint _empoweredSkill, _empoweredBy;   // the attack empowered now, and the warcry that empowers

    /// <summary>The empowered attacks left from the last warcry.</summary>
    public int EmpoweredAttacks { get { lock (_lock) return _empowered; } }

    // DamageMonster's adjustment of a hit: the monster's curses for the hit's elements (unless its parts met them already).
    private int AdjustHit(int i, int damage, double now, bool mitigated, ref double factor)
    {
        if (_dotDamage) return damage;      // damage over time has met the resistances already and is no hit
        var elements = _hitSourceSet ? _hitElements : _playerHitElements;
        double more = mitigated ? 1 : MonsterTakenMore(i, elements, now);
        factor *= more;
        return more == 1 ? damage : Math.Max(1, (int)Math.Round(damage * more, MidpointRounding.AwayFromZero));
    }

    // `echo`: how often it echoed before (Echoing Cry), 0 for the cry itself; `place`: its middle, when that is not the player.
    private IEnumerable<byte[]> Warcry(uint skillId, Poe2Gems.Gem gem, Poe2SkillKinds.Info info, Poe2Gems.Combat c, double now, int echo = 0, (int X, int Y)? place = null)
    {
        if (WarcriesInRoar(skillId, gem) is { Count: > 0 } socketed) return RoarTriggers(socketed, now);
        _warcries.Add(now);
        _warcriesAt[skillId] = now;
        if (echo == 0) _stormMessages.AddRange(BlessedByWarcry(now));
        var at = place ?? Walk.Cell(now);
        var modifiers = GemModifiers(skillId);
        double radius = AreaCells(c.Stat("active_skill_base_area_of_effect_radius"), modifiers.RadiusMultiplierWith(EchoArea(modifiers, echo))) + AreaSlack;
        int power = 0;
        var inRange = new List<int>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now) || !InArea(i, at, radius, now)) continue;
            inRange.Add(i);
            power += WholePower(i);
            Provoke(i);         // taunted: it turns on the player
        }
        var sent = new List<byte[]>();
        int broken = BreakIce(modifiers, at, radius, sent, now);
        if (broken > 0) inRange.RemoveAll(i => _monsterLife[i] <= 0);
        // "Warcries count {0}% increased Power": by the text, no calculator reads it.
        power = CountedPower(modifiers, power * Longer("warcry_monster_power_+%"));
        // "Warcries have a minimum of 10 Power": the text's number; the node's value is 20 and no calculator reads it.
        if (S(CombatStatsLocked(now), "warcries_have_minimum_10_power") != 0) power = Math.Max(power, 10);
        // What the stat set alone has: gems.json copies only a few of its stats beside the hits.
        int Of(string stat) => gem.Effect.Stat(c, 0, stat);
        const string Waves = "shielding_cry_an_additional_empowered_attack_per_X_mp";
        int per = c.Stat("warcry_empowers_per_X_monster_power", Of(Waves)), cap = c.Stat("warcry_empowers_per_X_monster_power_mp_cap", Of(Waves + "_mp_cap"));
        // At least one when an enemy counts, by the gem's flag; a warcry without the stat (Lunar Blessing) empowers none.
        int least = gem.Effect.Flag(0, "warcry_minimum_benefit_if_monster_power_present") ? 1 : 0;
        // "Warcries Empower an additional Attack" (0x1427ed8d0). With no monster in range none is empowered, as without it (ours).
        int empowered = power == 0 || per <= 0 ? 0 : Math.Max(least, Math.Min(power, cap > 0 ? cap : power) / per) + S(CombatStatsLocked(now), "warcry_empowers_next_x_melee_attacks");
        empowered += AftermathAttacks(modifiers, broken);
        if (power > 0) empowered += modifiers.Stat(EmpowersMore);     // 0x141d9a290
        // "Warcries have {0}% chance to Empower 3 additional Attacks".
        if (empowered > 0 && Roll(S(CombatStatsLocked(now), "chance_to_gain_3_additional_exerted_attacks_%"))) empowered += 3;
        sent.AddRange(ShatterProtrusions(at, radius, now));
        bool howls = gem.Effect.Sets?[0].Flags.Contains("wolf_warcry_apply_effect_on_freeze") == true;
        if (howls)
        {
            var (howl, empowers) = Howl(skillId, gem, c, inRange, now);
            sent.AddRange(howl);
            inRange.RemoveAll(i => !MonsterTargetable(i, now));     // nothing more is laid on what it killed, or on a boss it beat
            if (!empowers) empowered = 0;
        }
        sent.AddRange(ShatterWall((cell, size) => Distance(cell, at) <= radius + size, now, "cry", 0));
        // Seismic Cry (InstanceSessionPoe2.WarriorCries.cs).
        bool quakes = c.BaseMaximum > 0 && !howls && gem.Effect.Flag(0, CrushingBlow);
        if (quakes)
        {
            var (quake, empowers) = Quake(skillId, gem, c, inRange, now);
            sent.AddRange(quake);
            if (!empowers) empowered = 0;
        }
        // Fortifying Cry: a Shield Wave per 5 Power up to 50, for shield attacks.
        bool waves = Of(Waves) > 0;
        if (gem.Effect.Id is AncestralCry or LunarBlessingEffect) empowered = 0;        // it boosts for a time, not a number of attacks
        empowered += RageOfWarcry(empowered > 0, now, sent);
        if (empowered > 0) _empoweredBy = skillId;
        if (empowered > 0) (_empowersAnyAttack, _empowerCold, _empowerChillsSeconds) = (info.EmpowersAnyAttack, default, 0);
        if (empowered > 0 && howls) sent.AddRange(HowlEmpowers(gem, c, now));
        if (empowered > 0) (_empowerBreaks, _empowerDamage) = (Of(RoarBreaks), RoarGives(skillId)?.GetValueOrDefault(GivesEmpoweredDamage) ?? 0);
        if (power > 0 && Of(RoarRage) is > 0 and var centirage) sent.AddRange(GainRage(power * centirage / 100.0, now));
        if (empowered > 0) _empowerChaos = c.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats?.GetValueOrDefault("dark_whispers_cry_gain_all_damage_%_as_chaos") ?? 0;
        if (empowered > 0)
        {
            int fire = c.Stat("infernal_cry_exerted_attack_all_damage_%_to_gain_as_fire_%", 0);
            (_empowered, _empowerFire) = (empowered, Math.Max(0, fire));
            (_empowersOnly, _empowerWaves) = (quakes ? "Slam" : waves ? "ShieldSkill" : null, waves);
            (_empowerAftershocks, _empowerAftershockMore) = (Of("seismic_cry_slam_skill_additional_aftershocks"), Of("seismic_cry_slam_skill_aftershock_damage_+%_final"));
        }
        if (empowered > 0)
            // The skill's own number in 1.0.0, one of its level in 1.0.1 (5 to 9).
            _empowerShockwaves = gem.Effect.Stat(c, 0, "insulting_cry_max_triggered_shockwaves_per_action") is > 0 and var most ? (skillId, most) : null;
        double lasts = c.Stat("base_skill_effect_duration") / 1000.0;
        if (gem.Effect.Id == LunarBlessingEffect) sent.AddRange(OfferToTheMoon(skillId, gem, c, modifiers, inRange, now));
        if (gem.Effect.Flag(0, "warcries_knock_back_enemies")) sent.AddRange(CryPushes(modifiers, now));
        if (gem.Effect.Id == AncestralCry) sent.AddRange(EmbodyKaom(skillId, Of, modifiers, ref lasts, now));
        sent.AddRange(info.Buff == DestabilisedBuff ? Destabilise(inRange, skillId, lasts, now) : ShowBuff(PlayerId, info.Buff, lasts, now));
        sent.AddRange(FortifyingGuard(gem, c, modifiers, power, now));
        if (c.Stat("warcry_intimidate_for_ms", 0) is int ms and > 0)
            foreach (int i in inRange) sent.AddRange(IntimidateMonster(i, ms / 1000.0, now));
        // "Warcries inflict Blind".
        if (S(CombatStatsLocked(now), "warcries_inflict_blind") != 0)
            foreach (int i in inRange) sent.AddRange(BlindMonster(i, now, skillId));
        // "Warcries Debilitate Enemies": those in range, for the keyword's second (as the stat's id says).
        if (S(CombatStatsLocked(now), "warcries_debilitate_enemies_for_1_second") != 0)
            foreach (int i in inRange) sent.AddRange(DebilitateMonster(i, DebilitateSeconds, now));
        sent.AddRange(LinkFates(inRange, gem, c, now));
        sent.AddRange(FerocityOfWarcry(power, now));
        ShatterPillars(at, radius, now);
        ShatterHammer(at, radius, now);
        WarcryFissures(at, radius, now);
        sent.AddRange(WarcrySupports(skillId, gem, power, now));
        sent.AddRange(Battershout(skillId, modifiers, inRange, now));
        sent.AddRange(WarcryExplodesCorpses(skillId, at, radius, now));
        // A warcry's own damage on the area at once.
        if (c.BaseMaximum > 0 && !howls && !quakes)
            foreach (int i in inRange)
            {
                var rolled = KindRoll(skillId, c, Poe2DamageType.Physical, i, now);
                NoteHitSkill(i, skillId);
                int before = _monsterLife[i];
                var was = LookBefore(i, now);
                sent.AddRange(HitWith(ElementsOf(rolled, Poe2SkillKinds.Element.Physical), null, () => DamageMonster(i, rolled.Sum(r => r.Amount), now)));
                TraceKindHit(i, gem.Effect.Id, Walk.Cell(now), rolled, before, now);
                sent.AddRange(WarcryHit(skillId, i, was, rolled, now));
            }
        CorruptedCry(skillId, inRange);
        // "Recover {0}% of maximum Life when you use a Warcry", cut to a whole number (the client's 0x1427f050a).
        var stats = CombatStatsLocked(now);
        if (S(stats, "restore_life_on_warcry_%") is > 0 and var share && Poe2PassiveStats.LifeRecoveryAllowed(stats))
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * share / 100));
        // "Recover {0}% of maximum Life and Mana when you use a Warcry".
        if (S(stats, "restore_life_and_mana_on_warcry_%") is > 0 and var both)
        {
            if (Poe2PassiveStats.LifeRecoveryAllowed(stats)) sent.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * both / 100));
            sent.AddRange(RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * both / 100));
        }
        if (S(stats, "remove_ignite_on_warcry") != 0) CleansePlayerAilment(PlayerAilmentPoe2.Ignite, now, sent);
        return sent;
    }

    // A monster died of a blow that went `overkill` past its life: what the Heralds make of it (InstanceSessionPoe2.Heralds.cs).
    private void OnMonsterKilled(int i, int overkill, double now)
    {
        PreyKilled(i, now);
        SpiritKill(i, now);
        _stormMessages.AddRange(KillstreakOnKill(i, now));
        _stormMessages.AddRange(ReapersTouchOnKill(i, now));
        CorpseGoes(i, now);                 // where Unearth and the other corpse skills look for its corpse (CorpseCell)
        _monsterStates[i].Walk.Stop(now);   // its drops and what its death sets off come where it died
        ContagionDeath(i, now);             // InstanceSessionPoe2.Spells.cs
        MonsterModsOnDeath(i, now);     // its grounds on death, its auras end (wave 98)
        if (_modHelpers.ContainsKey(i)) Schedule(now, _ => ModHelpersGo(i));
        if (_immuneFrom.ContainsValue(i)) Schedule(now, _ => ImmunityEnds(i));
        _overkill = overkill;
        BloodhoundsOnDeath(i, now);
        _stormMessages.AddRange(ActivatePredatorsMark(i, now));
        MonsterTrace?.Invoke($"lab-death {MonsterId(i)}");
        HeraldsOnDeath(i, now);
        DoomOnDeath(i, now);
        FieryDeathOnDeath(i, now);
        VoltaicDeathOnDeath(i, now);
        PlagueBurstOnDeath(i, now);
        HexBloomOnDeath(i, now);
        GloryOnKill(now);
        CombustionOnDeath(i, now);
        SpreadOverkill(i, overkill, now);
        SoulsOnDeath(now);
        RaiseDominated(i, now);
        WeaponKillExplodes(i, now);
        SpectralFireBursts(i, now);
        ManaRemnantOnKill(i, now);
        LifeRemnantOnKill(i, now);
        RavensOnKill(i);
        CombustOnDeath(i, now);
        KalguurOnKill(i, now);
        MinionsEatSoul(MonsterCell(i, now), now);
        GainModsOfRare(i, now);
        BoastOfKill(i, now);
        GloomExplodes(i, now);
        BloodBoilsPop(i, now);
        BeastDied(i, now);
        RevivedByRare(i, now);              // InstanceSessionPoe2.RevivesMinions.cs
    }

    // The wave 64 work of a frame: persistent skills and Spirit, resummons, raises and explosions, curses, the hound's
    // and Herald of Ash's burning, and the offerings run out.
    private IEnumerable<byte[]> SkillKindsTick(double now)
    {
        if (_pausedAt is not null) yield break;
        foreach (var m in ShieldMovementTick(now)) yield return m;
        foreach (var m in CaptureTick()) yield return m;
        foreach (var m in PersistentTick(now)) yield return m;
        foreach (var m in ResummonTick(now)) yield return m;
        foreach (var m in SquireTick(now)) yield return m;
        foreach (var m in CorpseSkillsTick(now)) yield return m;
        foreach (var m in DefilerTick(now)) yield return m;
        foreach (var m in CurseTick(now)) yield return m;
        foreach (var m in BlasphemyTick(now)) yield return m;
        foreach (var m in CadenceTick(now)) yield return m;
        foreach (var m in ShownResistancesTick(now)) yield return m;
        foreach (var m in HazardTick(now)) yield return m;
        foreach (var m in CorruptedBloodTick(now)) yield return m;
        foreach (var m in StandardsTick(now)) yield return m;
        foreach (var m in BloodGroundTick(now)) yield return m;
        foreach (var m in HoundTick(now)) yield return m;
        foreach (var m in StealthTick(now)) yield return m;
        KillstreakRunsOut(now);
        foreach (var m in BloodOfTheArenaTick(now)) yield return m;
        foreach (var m in HauntTick(now)) yield return m;
        foreach (var m in AscendancyStatesTick(now)) yield return m;
        foreach (var m in OfferingChargesTick(now)) yield return m;
        foreach (var over in _offerings.Where(o => now >= o.Until)) OfferingDied(over, now);
        if (_offerings.RemoveAll(o => now >= o.Until) > 0) ForgetCombatStats();
        foreach (var m in LineageAurasTick(now)) yield return m;
    }
}
