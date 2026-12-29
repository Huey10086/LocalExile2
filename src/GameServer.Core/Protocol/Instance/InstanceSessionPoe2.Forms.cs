using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's animal form (<see cref="Poe2ShapeShiftForms"/>). The client changes it by itself when the action of a skill of
/// another form starts; the server keeps the same state from the same actions and counts what the form gives. A new area's
/// session begins in human form (ours: a form carried into an area is not decoded).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private Poe2ShapeShiftForm _form;
    private double _formSince, _turnedAnimalAt = double.NegativeInfinity, _revertedAt = double.NegativeInfinity;

    private double _markUsedAt = double.NegativeInfinity;

    /// <summary>The form the player is in.</summary>
    public Poe2ShapeShiftForm Form { get { lock (_lock) return _form; } }

    /// <summary>Raised under the session's lock after the form changed: the old one, the new one, the time. What a handler
    /// wants sent it returns.</summary>
    internal event Func<Poe2ShapeShiftForm, Poe2ShapeShiftForm, double, IEnumerable<byte[]>>? FormChanged;

    /// <summary>
    /// C→S 0x323 (wire 0x351 on 1.0.1, built by 0x14250e620 from the bear, wolf and wyvern buttons on a weapon set's panel, body
    /// 0x14217aca0): u8 route, u8 weapon set, u8 row of CharacterShapeShiftBasicSkills: the form whose basic attack the talisman of that
    /// set has. The client has stored it already (+0x7cc0 + 16 × set) and starts each area with the three rows of enter area.
    /// </summary>
    public const ushort ChooseTalismanFormId = 0x323;

    /// <summary>The rows of a character who never chose (ours; the official server's are not known).</summary>
    internal static readonly byte[] FirstTalismanForms = [0, 1, 2];

    private byte[] _talismanForms = [.. FirstTalismanForms];

    // Of the talisman in hand.
    private int TalismanForm => MainHandBase?.Wieldable == Poe2Items.TalismanWieldable ? _talismanForms[_weaponSet] : 0;

    /// <summary>weapon_set_inherent_shapeshift_form, in each weapon set's own list: the form (ShapeShiftForms' number: 1, 2 or 4) of the
    /// talisman in that set, none without one. "Talismans allow you to use Shapeshifting Skills associated with the Talisman's current form"
    /// (KeywordPopups 119). The client's weapon check looks the form up and refuses an animal's skill of another (1.0.1: 0x1422b6020), but
    /// for a skill with <see cref="AnyTalismanForm"/>; nothing in the client sets the stat.</summary>
    public static uint TalismanFormStat => 0x5d8eu;
    private const string AnyTalismanForm = "ignore_talisman_inherent_form_restriction";

    /// <summary>Whether a talisman takes only its form's skills (env <c>Game_POE2_TALISMAN_FORMS</c>; on unless "0").</summary>
    public static bool TalismanForms { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TALISMAN_FORMS") != "0";

    // The form of the talisman in a weapon set; human without one.
    private Poe2ShapeShiftForm SetForm(int set) =>
        TalismanForms && WornType(Poe2Equipment.MainRow((byte)set))?.Wieldable == Poe2Items.TalismanWieldable
        && _gemTable.FormAttack(_talismanForms[set]) is { } attack ? (Poe2ShapeShiftForm)attack.Effect.Form : Poe2ShapeShiftForm.Human;

    // Whether a weapon set's talisman, if it holds one, takes a skill of that animal.
    private bool TalismanTakes(Poe2Gems.Gem gem, int set) =>
        SetForm(set) is var held && (held == Poe2ShapeShiftForm.Human || Poe2ShapeShiftForms.Of(gem.Effect) is not { } wanted
            || wanted == Poe2ShapeShiftForm.Human || wanted == held
            || BagStat(AnyTalismanForm) != 0 || (gem.Effect.Sets ?? []).Any(s => s.Flags.Contains(AnyTalismanForm)));

    /// <summary>The weapon set and the row of a C→S <see cref="ChooseTalismanFormId"/>; null for any other message.</summary>
    public static (byte Set, byte Row)? ReadTalismanForm(ReadOnlySpan<byte> m) =>
        m.Length >= 5 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m) == ChooseTalismanFormId ? (m[3], m[4]) : null;

    // The basic attack of the talisman in hand is another skill now: its record goes out as after a change of weapon.
    private IReadOnlyList<byte[]> ChooseTalismanForm(byte set, byte row)
    {
        if (set >= _talismanForms.Length || row >= FirstTalismanForms.Length || _talismanForms[set] == row) return [];
        _talismanForms[set] = row;
        SaveSkillBar();
        return SetForm(set) != Poe2ShapeShiftForm.Human || set == _weaponSet && EquippedHands() != _handsWorn ? EquipmentChanged() : [];
    }

    // For a scene that is set up: the talisman in hand takes the form of the first of these gems that has an animal's.
    internal IReadOnlyList<byte[]> ChooseTalismanFormOf(IEnumerable<Poe2Gems.Gem> gems) =>
        SetForm(_weaponSet) != Poe2ShapeShiftForm.Human && gems.Select(g => (int)g.Effect.Form).FirstOrDefault(f => f is 1 or 2 or 4) is > 0 and var form
            && Array.FindIndex(FirstTalismanForms, r => _gemTable.FormAttack(r)?.Effect.Form == form) is >= 0 and var row
            ? ChooseTalismanForm(_weaponSet, (byte)row) : [];

    private const int BoonMaximum = 80, BoonSeconds = 8;
    private (int SpellDamage, double Until) _boon;

    // "Gain {0}% of Damage as Extra Damage of a random Element while Shapeshifted": one element for each use (inferred).
    private void GainAsRandomElement(Dictionary<string, int> bag)
    {
        if (!Poe2PassiveStats.Enabled) return;
        // One sum, as the client's (0x142661390), with "{0}% ... per Rune Socketed in Equipped Items".
        int gain = bag.GetValueOrDefault("is_shapeshifted") == 0 ? 0 : bag.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_random_element_while_shapeshifted");
        if (bag.GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_random_element_per_socketed_rune") is not 0 and var each) gain += each * SocketedRunes();
        if (gain <= 0) return;
        string into = "non_skill_base_all_damage_%_to_gain_as_" + _random.Next(3) switch { 0 => "fire", 1 => "cold", _ => "lightning" };
        bag[into] = bag.GetValueOrDefault(into) + gain;
    }

    // The thorns a form gives of the maximum life (virtual_thorns_total_minimum_base_physical_damage, 0x14267e0b0).
    private void AddFormThorns(Dictionary<string, int> bag)
    {
        if (!Poe2PassiveStats.Enabled || !Shapeshifted
            || bag.GetValueOrDefault("gain_physical_thorns_damage_equal_to_x%_of_maximum_life_while_shapeshifted") is not (> 0 and var percent)) return;
        int thorns = _maximumLife * percent / 100;
        foreach (string end in new[] { "thorns_minimum_base_physical_damage", "thorns_maximum_base_physical_damage" })
            bag[end] = bag.GetValueOrDefault(end) + thorns;
    }

    private bool Shapeshifted => _form != Poe2ShapeShiftForm.Human;
    private bool TurnedAnimalRecently(double now) => now - _turnedAnimalAt < Poe2ShapeShiftForms.RecentlySeconds;

    // The form the skill's action puts the player in: a gem's by its types, the weapon's own attacks human; null: as it is
    // (the dodge roll, picking up, talking).
    private Poe2ShapeShiftForm? FormFor(uint skillId) =>
        GemOf(skillId) is { } g ? g.Gem.Effect.Id == SavageFrenzy ? null : Poe2ShapeShiftForms.Of(g.Gem.Effect)   // InstanceSessionPoe2.SavageFury.cs
        : skillId is Poe2StartingSkills.PunchId or Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.WeaponGrantedSkillId ? Poe2ShapeShiftForm.Human : null;

    private bool ChangesForm(uint skillId) => FormFor(skillId) is { } wanted && wanted != _form;

    internal const string NoShapeshiftAfterReverting = "cannot_shapeshift_for_x_seconds_after_reverting";

    // The stat, or the buff that has it as its flag.
    private bool CannotShapeshift(double now) => PassiveStatBag().GetValueOrDefault("cannot_shapeshift") != 0 || HasBuff(PlayerId, "cannot_shapeshift", now);

    // The client does not use a skill of an animal form then (0x142217170), nor for so long after turning human (0x142219330). Inferred: in
    // an animal's form already, only another animal's is refused by the second.
    private bool FormRefused(uint skillId, double now) =>
        FormFor(skillId) is { } wanted && wanted != Poe2ShapeShiftForm.Human
        && (CannotShapeshift(now) || GemOf(skillId) is { } g && !TalismanTakes(g.Gem, _weaponSet) || wanted != _form && now - _revertedAt < PassiveStatBag().GetValueOrDefault(NoShapeshiftAfterReverting));

    // What the use takes longer when it has to change the form first (use_time_+_ms_if_shapeshift_required, added after the
    // speed: 0x141d863a0): Maul 0.3 s, Furious Slam 0.4 s.
    private int FormChangeMs(uint skillId) => ChangesForm(skillId) ? SkillStatBag(skillId).GetValueOrDefault("use_time_+_ms_if_shapeshift_required") : 0;

    // The player's action of the skill starts.
    private void NoteForm(uint skillId, double now)
    {
        DemonUses(skillId, now);
        if (FormFor(skillId) is not { } wanted || wanted == _form) return;
        var before = _form;
        int held = before == Poe2ShapeShiftForm.Human ? 0 : (int)(now - _formSince + 1e-6);
        (_form, _formSince) = (wanted, now);
        if (wanted != Poe2ShapeShiftForm.Human) _turnedAnimalAt = now;
        else _revertedAt = now;
        if (wanted != Poe2ShapeShiftForm.Human)
        {
            BeginComposure(skillId, now);
            CopyModifiers(now);
        }
        ForgetCombatStats();
        if (wanted == Poe2ShapeShiftForm.Human && Poe2PassiveStats.Enabled)
        {
            var nodes = PassiveStatBag();
            // "Consume all Rage when Shapeshifting to Human form to recover {0}% of maximum life per Rage Consumed".
            if (nodes.GetValueOrDefault("consume_rage_when_reverting_to_recover_x%_maximum_life_per_rage") is > 0 and var perRage && _rage is > 0 and var rage && SpendRage(rage, now, _stormMessages)
                && Poe2PassiveStats.LifeRecoveryAllowed(nodes)) _stormMessages.AddRange(RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * perRage * rage / 100.0));
            // "When you Shapeshift to Human form, gain {0}% increased Spell Damage per second you were Shapeshifted, up to a
            // maximum of 80%, for 8 seconds". Whole seconds, as the client counts them in the form (inferred).
            if (nodes.GetValueOrDefault("gain_spell_damage_+%_for_each_second_shapeshifted_capped_when_reverting_for_duration") is > 0 and var each)
                _boon = (Math.Min(BoonMaximum, each * held), now + BoonSeconds);
            // "Gain Arcane Surge when you Shapeshift to Human form after being Shapeshifted for at least {0} seconds".
            if (nodes.GetValueOrDefault("gain_arcane_surge_on_reverting_if_you_were_shapeshifted_x_seconds") is > 0 and var least && held >= least)
                _stormMessages.AddRange(GrantArcaneSurge(0, ArcaneSurgeSeconds, now));
        }
        if (wanted == Poe2ShapeShiftForm.Human) _stormMessages.AddRange(EndFrenzy(now));
        _stormMessages.AddRange(BuiltUpChanged(now));
        _stormMessages.AddRange(BindingsOnForm(wanted, now));
        foreach (Func<Poe2ShapeShiftForm, Poe2ShapeShiftForm, double, IEnumerable<byte[]>> on in FormChanged?.GetInvocationList() ?? [])
            _stormMessages.AddRange(on(before, wanted, now));
    }

    // A wolf's walk, among the stats the player has built up: the sheet has the final speed.
    private bool WolfWalks => _form == Poe2ShapeShiftForm.Wolf && !_sprinting;

    // The sprint began or ended.
    private IEnumerable<byte[]> WolfSprintChanged(double now) => _form == Poe2ShapeShiftForm.Wolf ? [.. BuiltUpChanged(now)] : [];

    // An endurance charge for each 15 Rage a bear spends; what is left over counts on (ours: also after another form).
    private int _bearRageSpent;

    private IEnumerable<byte[]> BearSpentRage(int amount, double now)
    {
        if (_form != Poe2ShapeShiftForm.Bear) return [];
        int charges = Math.DivRem(_bearRageSpent + amount, Poe2ShapeShiftForms.BearRagePerEnduranceCharge, out _bearRageSpent);
        return charges > 0 ? GainChargesWithStats(ChargeTypePoe2.Endurance, charges, now, CombatStatsLocked(now)) : [];
    }

    private void AddFormStates(Dictionary<string, int> t, double now)
    {
        if (Shapeshifted)
        {
            t["is_shapeshifted"] = 1;
            t["number_of_seconds_in_current_shapeshift_form"] = (int)(now - _formSince + 1e-6);
        }
        if (TurnedAnimalRecently(now)) t["have_shapeshifted_to_animal_recently"] = 1;
        if (now - _revertedAt < Poe2ShapeShiftForms.RecentlySeconds) t["have_reverted_recently"] = 1;
    }
}
