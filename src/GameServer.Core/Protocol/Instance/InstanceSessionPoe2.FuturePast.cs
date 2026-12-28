namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Future-Past, the skill of the amulet Hinekora's Will (modifier ForesightUnique__1). Its text (future_past.csd): "Grants each of Hindsight,
/// Foresight, and Sight Beyond Sight, in sequence"; Hindsight lasts <c>base_skill_effect_duration</c>; Foresight "lasts until immediately before
/// you are Hit while Dodge Rolling"; Sight Beyond Sight "makes you unable to die" for <c>base_secondary_skill_effect_duration</c>, "Fully recover
/// Life when you gain Sight Beyond Sight". After it Hindsight begins anew, and at one life nothing takes the last one: both inferred.
/// The server gives a roll no hit to avoid of its own, so Foresight's other half (base_dodge_roll_cannot_avoid_damage) changes nothing here.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FuturePastEffect = "FuturePastPlayer", Hindsight = "foresight_downtime", Foresight = "foresight_ready", BeyondSight = "foresight_immortality";

    /// <summary>ActionTypes' HASH16 of Foresight, the skill's action.</summary>
    public const ushort ForesightAction = 60240;

    /// <summary><c>Game_POE2_UNTRIED</c>'s name for the look of the player's past (0x1fb, then 0x30e with a raw 0: a copy of the player stands
    /// where it is for foresight_clone_duration_ms, 0x14172b230; with a 1 the action ends). That it comes with Sight Beyond Sight is inferred.</summary>
    internal const string PastShown = "future_past_clone";

    private string? _sight;         // which of the three the player has
    private double _sightUntil;
    private (uint Skill, ushort Sequence)? _pastAction;

    /// <summary>Which of Future-Past's three buffs the player has (tests).</summary>
    public string? Sight { get { lock (_lock) return _sight; } }

    private double SightSeconds(uint skill, string stat) =>
        SkillStatBag(skill).GetValueOrDefault(stat) / 1000.0 * GemModifiers(skill).DurationMultiplier;

    private IEnumerable<byte[]> SeeNext(string? sight, double seconds, uint skill, double now)
    {
        var sent = new List<byte[]>();
        if (_sight is { } old) sent.AddRange(RemoveBuff(PlayerId, old));
        (_sight, _sightUntil) = (sight, now + seconds);
        if (_pastAction is { } past)
        {
            _pastAction = null;
            sent.Add(InstanceSkillsPoe2.DetachedActionEvent(PlayerId, ForesightAction, past.Skill, past.Sequence, InstanceSkillsPoe2.FirstDetachedClone, [1, 0, 0, 0]));
        }
        if (sight is not null) sent.AddRange(ApplyBuff(PlayerId, sight, seconds, now, skill));
        return sent;
    }

    private IEnumerable<byte[]> FuturePastTick(double now)
    {
        if (!PersistentOn(FuturePastEffect) || SocketedSkill(FuturePastEffect) is not uint skill) return _sight is null ? [] : SeeNext(null, 0, 0, now);
        // BuffDefinitions' CancelOnDeath is set for Foresight only.
        if (_playerLife <= 0) return _sight == Foresight ? SeeNext(null, 0, 0, now) : [];
        if (_sight is null || _sight == BeyondSight && now >= _sightUntil) return SeeNext(Hindsight, SightSeconds(skill, "base_skill_effect_duration"), skill, now);
        return _sight == Hindsight && now >= _sightUntil ? SeeNext(Foresight, double.PositiveInfinity, skill, now) : [];
    }

    // A monster's hit that finds the player rolling, before it takes anything. A blocked hit is a hit too.
    private IEnumerable<byte[]> ForeseenHit(double now)
    {
        if (_sight != Foresight || _playerLife <= 0 || !Rolling(now) || SocketedSkill(FuturePastEffect) is not uint skill) yield break;
        foreach (var m in SeeNext(BeyondSight, SightSeconds(skill, "base_secondary_skill_effect_duration"), skill, now)) yield return m;
        if (!LifeHeld && FillLife(LifeKept(), LifeKept()) > 0) yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        if (!Untried.Contains(PastShown)) yield break;
        var past = (Skill: skill, Sequence: NextActionSequence(PlayerId));
        _pastAction = past;
        yield return InstanceSkillsPoe2.DetachedAction(PlayerId, ForesightAction, past.Skill, past.Sequence, InstanceSkillsPoe2.FirstDetachedClone, []);
        yield return InstanceSkillsPoe2.DetachedActionEvent(PlayerId, ForesightAction, past.Skill, past.Sequence, InstanceSkillsPoe2.FirstDetachedClone, [0, 0, 0, 0]);
    }

    // cannot_die: what is lost leaves one life.
    private int Undying(int loss, double now) => _sight == BeyondSight && now < _sightUntil && _playerLife > 0 ? Math.Min(loss, _playerLife - 1) : loss;
}
