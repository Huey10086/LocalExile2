using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ready Stance (build 27491293). Bloodied Blade, Sand Scour and Gladiator's Prowess (type EntersReadiedStance) carry it as their
/// second effect, ReadiedStancePlayer (ActionTypes ReadiedStance 0xbb3f, class 0x14387dcc0): with the key still held when the
/// attack ends, the player channels it until the key is let go or another skill is used. Warcries, marks and skills with
/// active_skill_maintains_readied_stance_state leave it (KeywordPopups ReadyStance).
/// <para>The client knows of it by the buff: readied_stance grants in_readied_stance, blood_stance in_blood_stance, sand_stance
/// in_sand_stance, blood_and_sand_stance both; is_readied is any of them (0x1427cc850). An action asks for is_readied as it starts
/// (0x141d7f0b1), so the buff goes after the 0x1c8 of the skill that breaks the stance. With it the client plays that skill's
/// "…Readied" animation, whose clip the server times too.</para>
/// <para>Blood or Sand Stance: the attack consumed a Frenzy Charge (SkillConsumesFrenzyChargesOnUse; Gladiator's Prowess gives both), or by
/// its own hits: "Blood Stance if it Consumed Parried", "Sand Stance instead if an enemy was Heavy Stunned", each for the gem that can enter that one.</para>
/// Ours: a use within ReadiedStancePostBufferTimeMs (GameConstants, 300 ms) after the key was let go still is one from the
/// stance; a stun ends it.
/// </summary>
public static class ReadyStancePoe2
{
    public const string Effect = "ReadiedStancePlayer";
    public const double PostBufferSeconds = 0.3;

    /// <summary>The gems that carry it, and whether each gives Blood and Sand Stance.</summary>
    public static readonly (string Gem, bool Blood, bool Sand)[] Gems =
        [("ChannelledBloodiedBladePlayer", true, false), ("ChannelledSandScourPlayer", false, true), ("GladiatorsProwessPlayer", true, true)];

    public static string Buff(bool blood, bool sand) => (blood, sand) switch
    {
        (true, true) => "blood_and_sand_stance", (true, false) => "blood_stance", (false, true) => "sand_stance", _ => "readied_stance",
    };
}

public sealed partial class InstanceSessionPoe2
{
    private const string BloodiedBlade = "ChannelledBloodiedBladePlayer";

    internal sealed class ReadyStance(uint skill, uint from, ushort flags, bool blood, bool sand)
    {
        public uint Skill => skill;
        public uint From => from;           // the skill whose key is held
        public ushort Flags => flags;
        public bool Blood => blood;
        public bool Sand => sand;
        public string Buff => ReadyStancePoe2.Buff(blood, sand);
        public double Until = double.PositiveInfinity;
        public bool Interrupted;            // by a skill that leaves it: it goes on when that one ends
    }

    internal ReadyStance? _stance;
    private (uint Skill, int Count) _stanceCharge;      // the Frenzy Charges the last use of a stance's gem consumed
    private (bool Blood, bool Sand) _stanceEarned;      // that use consumed Parried, stunned an enemy heavily
    private bool _usedReadied, _usedBlood, _usedSand;   // the action in progress was started from the stance
    private double _readiedUseAt = double.NegativeInfinity;

    private bool InStance(double now) => _stance is { } s && now < s.Until;

    // A use begins, before its hits are laid out and its action starts (NoteStanceUse, which ends the stance).
    private void BeginUse(double now, uint skillId = 0)
    {
        BeginCoatedUse(skillId, now);
        _usedReadied = InStance(now);
        _readiedArea = _usedReadied ? GemModifiers(_stance!.From).Stat("support_next_skill_used_from_readied_gains_area_of_effect_+%") : 0;
    }

    private int _readiedArea;   // what Cleaving Stance on the stance's skill adds to the area of the use from it

    // Defensive Stance: "When you enter Ready Stance with Supported Skills, gain Guard equal to {1}% of maximum Life plus {0}".
    private IEnumerable<byte[]> GuardOfStance(uint skillId, double now)
    {
        var m = GemModifiers(skillId);
        return GainGuard((int)(_maximumLife * (long)m.Stat("gain_%_of_maximum_life_as_guard_on_entering_readied_stance") / 100) + m.Stat("gain_X_guard_on_entering_readied_stance"),
            m.Stat("entering_readied_stance_guard_duration_X_ms") / 1000.0 * m.DurationMultiplier, now);
    }

    /// <summary>The buff of the stance the player is in, null when in none.</summary>
    public string? StanceBuff(double now) { lock (_lock) return InStance(now) ? _stance!.Buff : null; }

    /// <summary>Whether the player's current action was started from Ready Stance.</summary>
    public bool UsedFromReadied { get { lock (_lock) return _usedReadied; } }

    // A hit of the last use of a stance's gem has consumed Parried, or stunned heavily.
    private void EarnStance(AttackUse use, bool blood = false, bool sand = false)
    {
        if (_hitBy is null && use.SkillId == _stanceCharge.Skill) _stanceEarned = (_stanceEarned.Blood || blood, _stanceEarned.Sand || sand);
    }

    // A held skill's attack is over and its key still down: the stance in place of the next swing. Null: it has none.
    private IEnumerable<byte[]>? EnterStance(HeldUse held, double now)
    {
        if (GemOf(held.SkillId)?.Gem.Effect is not { } effect || !effect.Is("EntersReadiedStance")
            || HandRules.FirstOrDefault(r => r.Reservation == effect.Id) is not { Stance: true } rule || HandSkillOf(rule) is not { } hand) return null;
        bool own = _stanceCharge.Skill == held.SkillId, charged = own && _stanceCharge.Count > 0;
        var (_, blood, sand) = ReadyStancePoe2.Gems.First(g => g.Gem == effect.Id);
        _held = null;
        _stance = new(hand.Id, held.SkillId, held.Flags, (charged || own && _stanceEarned.Blood) && blood, (charged || own && _stanceEarned.Sand) && sand);
        return [.. StanceAction(_stance, held.Aim, now), .. ShowBuff(PlayerId, _stance.Buff, double.PositiveInfinity, now, hand.Id), .. GuardOfStance(held.SkillId, now), .. ChampionsOfStance(_stance.Blood, _stance.Sand, now)];
    }

    private IEnumerable<byte[]> StanceAction(ReadyStance stance, (int X, int Y) aim, double now)
    {
        var (x, y) = Walk.Cell(now);
        stance.Interrupted = false;
        NoteActionTiming(stance.Skill, now, 0);
        return [StartPlayerAction(x, y, x + aim.X, y + aim.Y, stance.Skill, stance.Flags)];
    }

    // The key let go, or the action cut: skills used within the buffer still come from the stance.
    private List<byte[]> LeaveStance(double now, bool finish)
    {
        if (_stance is not { } s || !double.IsPositiveInfinity(s.Until)) return [];
        s.Until = now + ReadyStancePoe2.PostBufferSeconds;
        Schedule(s.Until, t => ReferenceEquals(_stance, s) ? DropStance(t) : []);
        if (!finish || _playerAction?.SkillId != s.Skill) return [];
        var sent = InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence);
        EndPlayerAction(now);
        return [sent];
    }

    internal IEnumerable<byte[]> DropStance(double now)
    {
        if (_stance is not { } s) return [];
        _stance = null;
        return [.. HideBuff(PlayerId, s.Buff, now)];
    }

    // An action starts: whether it comes from the stance, and whether that ends with it.
    private void NoteStanceUse(uint skillId, double now)
    {
        if (_stance?.Skill == skillId) return;
        bool from = InStance(now);
        (_usedReadied, _usedBlood, _usedSand) = (from, from && _stance!.Blood, from && _stance!.Sand);
        ConsumeCoatings(skillId, now);
        AfterCoatedUse(skillId, from, now);
        var effect = GemOf(skillId)?.Gem.Effect;
        if (effect?.Is("EntersReadiedStance") == true)
        {
            int taken = 0;
            if (effect.Is("SkillConsumesFrenzyChargesOnUse")) _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Frenzy, MayTake(skillId, 1), now, out taken));
            _stanceCharge = (skillId, taken);
            _stanceEarned = default;
        }
        if (!from) return;
        if (effect is not null) FireSwords(now);
        if (effect?.Is("ReadiedSkill") == true || skillId == Poe2StartingSkills.WeaponAttackId) _readiedUseAt = now;
        bool stays = effect is not null && (effect.Is("Warcry") || effect.Is("Mark")
            || effect.Id == ShieldParry && GemModifiers(skillId).Stat(Poe2PassiveStats.ParryKeepsStance) != 0
            || (effect.Sets ?? []).Any(s => s.Flags.Contains("active_skill_maintains_readied_stance_state")));
        if (stays && double.IsPositiveInfinity(_stance!.Until)) _stance.Interrupted = true;
        else if (!stays) _stormMessages.AddRange(DropStance(now));
    }

    /// <summary>The Parry a shield grants (ActiveSkills parry, active_skill_index 0x3da in 0x1427cc760).</summary>
    public const string ShieldParry = "ParryPlayer";

    // How often a clone echoes the use: a sword's attack from the stance by its chance, as the client rolls it (0x141d80450).
    private int StanceEchoes(SkillModifiers m, uint sequence) => !_usedReadied || !m.SkillTypes.Contains("Attack") ? 0
        : Poe2ProjectileCount.Rolled(Math.Clamp(m.Stat(Poe2PassiveStats.SwordEcho), 0, 100), sequence, PlayerId, 0);

    // Whom the clones strike (0x141d8069b to 0x141d80aaa): the monsters within 40 cells of the player by their ids, shuffled by the use's own
    // source; the k-th clone takes the k-th of them after leaving out the use's target, which it strikes too when nobody else is there.
    private List<int> CloneTargets(int clones, int? target, uint sequence, (int X, int Y) player, double now)
    {
        var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && InArea(i, player, SpiritSearchCells, now)).OrderBy(MonsterId).ToList();
        if (near.Count == 0) return [];
        var mt = new Poe2TinyMt(sequence, PlayerId);
        for (int k = 0; k < near.Count; k++)
        {
            int other = k + mt.Range(0, near.Count - 1 - k);
            (near[k], near[other]) = (near[other], near[k]);
        }
        int own = target is int t ? near.IndexOf(t) : -1;
        return [.. Enumerable.Range(0, clones).Select(k => near[(own < 0 || k < own ? k : k + 1) % near.Count])];
    }

    // A skill that leaves the stance is over: the client's action is the stance again.
    private IEnumerable<byte[]> StanceTick(double now) =>
        _stance is { Interrupted: true } s && double.IsPositiveInfinity(s.Until) && now >= _attackFreeAt && !PlayerActionInProgress(now)
        && _playerLife > 0 && !PlayerStunBlocks(now) ? StanceAction(s, _actionFacing, now) : [];

    // A clip of the skill used from the stance: its "…Readied" animation where the weapon's stance has one (a warcry's has none).
    private string? ReadiedClip(string? effectId) =>
        effectId is not null && (InStance(observationTime) || _usedReadied) && PlayerClips.Has(ClassRow.ObjectType, effectId + Poe2PlayerClips.ReadiedSuffix, MainHand?.Stance, OffHand?.Stance)
            ? effectId + Poe2PlayerClips.ReadiedSuffix
        : _strikeClip.Suffix is { } suffix && _strikeClip.Effect == effectId && PlayerClips.Has(ClassRow.ObjectType, effectId + suffix, MainHand?.Stance, OffHand?.Stance)
            ? effectId + suffix : effectId;
}
