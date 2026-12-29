using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the lightning bow skills leave on a monster and set off (ActiveSkills texts and gems.json, build 27491293):
/// <list type="bullet">
/// <item>Electrocuting Arrow attaches a rod to what it hits (buff electrocuting_arrow_debuff, for the skill's duration):
/// all lightning damage then builds up electrocution, and the skill's own hits gain
/// electrocuting_arrow_%_damage_gained_as_extra_lightning_on_debuffed_target. It goes when the monster is electrocuted.</item>
/// <item>Voltaic Mark: more electrocution build-up on the marked monster (thaumaturgist_mark_hit_damage_electrocute_multiplier_+%).
/// When it is electrocuted the mark activates: a buff of base_secondary_skill_effect_duration that gains
/// thaumaturgist_mark_damage_buff_damage_%_to_gain_as_lightning, and the mark is consumed, but not the first time with
/// Eternal Mark (marks_avoid_consumption_when_first_activated). Marking another monster ends the buff.</item>
/// <item>Herald of Thunder: a shocked monster killed by an attack hit that is not a herald's makes the next
/// herald_of_thunder_storm_max_hits attack hits release bolts on all the monsters round the one struck (the on-kill
/// set's radius, damage and flags).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ArrowRodBuff = "electrocuting_arrow_debuff", ArrowRodExtra = "electrocuting_arrow_%_damage_gained_as_extra_lightning_on_debuffed_target",
        MarkBuff = "voltaic_mark_damage_buff", MarkEffect = "VoltaicMarkPlayer", ThunderEffect = "HeraldOfThunderPlayer", ThunderBuff = "herald_of_thunder_active";

    // Monsters whose mark has activated once (Eternal Mark).
    private readonly HashSet<int> _markSpared = [];

    private int _thunderHits;

    /// <summary>The attack hits left that release Herald of Thunder's bolts.</summary>
    public int ThunderHits { get { lock (_lock) return _thunderHits; } }

    private bool ArrowRodOn(int i, double now) => HasBuff(MonsterId(i), ArrowRodBuff, now);

    // What the rod's gem gives (its quality), kept with the rod.
    private readonly Dictionary<int, int> _arrowRodGain = [];

    // "Hits against targets with attached Rods gain {0}% of Damage as extra Lightning Damage": every attack's, not the arrow's own alone
    // (the client's buff for it is electrocuting_arrow_damage_%_to_gain_as_lightning_with_attacks, its stat on the monster
    // attackers_gain_all_damage_%_as_lightning). Whether a spell's hit counts too the two disagree about: open, not given.
    private int ArrowRodGain(int i, double now) => ArrowRodOn(i, now) ? _arrowRodGain.GetValueOrDefault(i) : 0;

    // After an attack's hit on a monster still alive: the rod of an Electrocuting Arrow.
    private IEnumerable<byte[]> AttachArrowRod(AttackUse use, int set, int i, double now)
    {
        if (set != 0 || use.Gem.Effect.Id != "ElectrocutingArrowPlayer") return [];
        _arrowRodGain[i] = use.Own(0, ArrowRodExtra) ?? 0;
        return ApplyBuff(MonsterId(i), ArrowRodBuff,
            use.Value(set, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, now, use.SkillId);
    }

    private bool MarkedBy(int i, string effectId, double now) => DebuffsOn(i, now).Any(d => d.EffectId == effectId);

    private uint? SocketedSkill(string effectId) =>
        _gems.Where(g => Poe2SkillKinds.RuleOf(g.Value.Gem.Effect.Id) == effectId).Select(g => (uint?)InstanceGemsPoe2.GemSkillId(g.Key))
            .OrderByDescending(id => _activePersistent.ContainsKey((byte)InstanceGemsPoe2.SlotOf(id!.Value))).FirstOrDefault() is { } ofGem
            && (_activePersistent.ContainsKey((byte)InstanceGemsPoe2.SlotOf(ofGem)) || !PersistentOn(effectId)) ? ofGem
        // A mark in Called Shots' socket.
        : (Poe2SkillKinds.Of(effectId)?.Kind != Poe2SkillKinds.Kind.Mark ? (uint?)null
            : _socketedSkills.Keys.Where(id => SocketedGemOf(id)?.Gem.Effect.Id == effectId).Select(id => (uint?)id).FirstOrDefault())
        ?? (MainHand?.Grants?.Id == effectId ? (uint?)Poe2StartingSkills.WeaponGrantedSkillId : null)
        ?? ModSkillPlaces.Where(place => ModSkillOf(place) is { } own && Poe2SkillKinds.RuleOf(own.Gem.Effect.Id) == effectId).Select(place => (uint?)ModSkillId(place)).FirstOrDefault();

    // The factor of the electrocution a hit builds up on the monster: its mark's. The player's own is in the hit's stats (Poe2HitStats);
    // here only without them, or it would count twice.
    private double ElectrocuteBuildup(int i, double now)
    {
        double more = HitStats ? 1 : 1 + PassiveStatBag().GetValueOrDefault("hit_damage_electrocute_multiplier_+%") / 100.0;
        if (MarkedBy(i, MarkEffect, now) && SocketedSkill(MarkEffect) is uint skill)
            more *= 1 + SkillStatBag(skill).GetValueOrDefault("thaumaturgist_mark_hit_damage_electrocute_multiplier_+%") * MarkEffectMore(i, MarkEffect, now) / 100.0;
        return more;
    }

    /// <summary>For tests: the monster is electrocuted now, and the factor of the electrocution a hit builds up.</summary>
    internal IReadOnlyList<byte[]> ElectrocuteForTest(int i, double now) { lock (_lock) return [.. OnElectrocuted(i, now)]; }

    internal double ElectrocuteBuildupForTest(int i, double now) { lock (_lock) return ElectrocuteBuildup(i, now); }

    // The monster was electrocuted: its arrow rod goes, its mark activates.
    private IEnumerable<byte[]> OnElectrocuted(int i, double now)
    {
        var sent = new List<byte[]>();
        sent.AddRange(RemoveBuff(MonsterId(i), ArrowRodBuff));
        sent.AddRange(CombatFrenzyCharge(now));
        sent.AddRange(ActivateVoltaicMark(i, now));
        return sent;
    }

    private IEnumerable<byte[]> ActivateVoltaicMark(int i, double now)
    {
        var sent = new List<byte[]>();
        if (!MarkedBy(i, MarkEffect, now) || SocketedSkill(MarkEffect) is not uint skill) return sent;
        var stats = SkillStatBag(skill);
        double seconds = BuffSeconds(MarkBuff, stats.GetValueOrDefault("base_secondary_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier);
        _markGain = (int)Math.Round(stats.GetValueOrDefault("thaumaturgist_mark_damage_buff_damage_%_to_gain_as_lightning") * MarkEffectMore(i, MarkEffect, now), MidpointRounding.AwayFromZero);
        _markActivatedBy = i;
        sent.AddRange(ApplyBuff(PlayerId, MarkBuff, seconds, now, skill, real: true));
        ForgetCombatStats();
        sent.AddRange(MarkActivated(skill, i, now));
        if (stats.GetValueOrDefault("marks_avoid_consumption_when_first_activated") != 0 && _markSpared.Add(i)) return sent;
        sent.AddRange(DropMark(i, now));
        return sent;
    }

    private IEnumerable<byte[]> DropMark(int i, double now, string effectId = MarkEffect)
    {
        _markSpared.Remove(i);
        if (!_debuffs.TryGetValue(i, out var list) || list.RemoveAll(d => d.EffectId == effectId) == 0) return [];
        return [.. HideBuff(MonsterId(i), Poe2SkillKinds.Of(effectId)?.Buff, now), .. OnMarkConsumed(i, now), .. CallMarkAgain(effectId, i, now)];
    }

    // The damage the mark's buff gains as lightning now (a stat of the player while it lasts), as it was when the mark
    // activated: read from the gem here, the gem's level would ask for the player's stats again, without end.
    private int _markGain;

    // The monster whose mark activated last.
    private int _markActivatedBy = -1;

    private int MarkGain(double now) => _markGain > 0 && HasBuff(PlayerId, MarkBuff, now) ? _markGain : 0;

    // An attack's hit killed a shocked monster: Herald of Thunder is ready.
    private IEnumerable<byte[]> ArmThunder(double now)
    {
        if (!PersistentOn(ThunderEffect) || SocketedSkill(ThunderEffect) is not uint skill) return [];
        _thunderHits = SkillStatBag(skill).GetValueOrDefault("herald_of_thunder_storm_max_hits");
        if (_thunderHits <= 0) return [];
        bool ready = HasBuff(PlayerId, ThunderBuff, now);
        return [.. ApplyBuff(PlayerId, ThunderBuff, double.PositiveInfinity, now, skill, stacks: _thunderHits), .. ready ? [] : ThunderSound(ThunderReadySound, now)];
    }

    // An attack hit with the herald ready: bolts on the monsters round the one struck.
    private IEnumerable<byte[]> ReleaseThunder((int X, int Y) at, double now)
    {
        if (_thunderHits <= 0 || SocketedSkill(ThunderEffect) is not uint skill || HeraldUse(ThunderEffect, now) is not { } bolts) return [];
        var sent = new List<byte[]>();
        _thunderHits--;
        sent.AddRange(_thunderHits == 0 ? RemoveBuff(PlayerId, ThunderBuff)
            : ApplyBuff(PlayerId, ThunderBuff, double.PositiveInfinity, now, skill, stacks: _thunderHits));
        if (bolts.Count < 2) return sent;
        double radius = SetRadius(bolts, 1);
        if (OneThunderBolt) sent.AddRange(ShowEffect(ThunderBoltModel, at, now));
        else for (int i = 0; i < _monsters.Count; i++)
            if (_monsterLife[i] > 0 && InArea(i, at, radius + AreaSlack, now)) sent.AddRange(ShowEffect(ThunderBoltModel, MonsterCell(i, now), now));
        sent.AddRange(AttackArea(bolts, 1, at, radius, now));
        return sent;
    }
}
