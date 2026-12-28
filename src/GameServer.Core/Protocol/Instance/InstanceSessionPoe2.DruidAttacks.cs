using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the bear's Furious Slam and Rampage do with Rage and the wyvern's Rend with a Power Charge, by the 1.0 client (build 27491293).
/// <list type="bullet">
/// <item>Furious Slam (class table 0x143841b00): "causing a pair of shockwaves", one at each of its clip's two contacts. As the action
/// starts it asks whether bear_slam_spend_X_rage_for_stronger_slam is there (0x141f269d0); the first contact then pays it, takes the
/// second stat set for itself and the other contact, and leaves the jagged ground (0x141f26d40, 0x141f270aa).</item>
/// <item>Rampage: its Rage a minute is not owed for channelled_skill_suppress_ongoing_rage_cost_for_first_X_ms, and with
/// skill_cannot_gain_rage_during_use the player gains none meanwhile.</item>
/// <item>Rend (class table 0x1437e4bb8): whether the buff wyvern_devour_empowered is on is asked as the action starts (0x141ec1f46); with it
/// the swing is the second stat set's and its clip WyvernEmpoweredSwipe's. So the use that spends the charge is a plain one, unless the
/// buff was there before it (inferred: the client starts the action before the server can give it the buff).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Furious Slam ----

    private const string FuriousSlam = "FuriousSlamPlayer", RageForStronger = "bear_slam_spend_X_rage_for_stronger_slam";

    /// <summary>When the two shockwaves come, as shares of the action: the contacts of the bear's clip slam_double_01 (1307 and 1461 of its
    /// 1866 ms). Its clips while it stands have others (0.585 and 0.668), and when it stands is not decoded.</summary>
    internal static readonly double[] FuriousContacts = [1307 / 1866.0, 1461 / 1866.0];

    // Both at the same place: what lies between the hands' two contacts is not read (ours).
    private void SlamFuriously(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double[]? contacts, double swing, double seconds, int stun)
    {
        int cost = use.Value(0, RageForStronger);
        bool enraged = use.Count > 1 && cost > 0 && _rage >= cost;
        int set = enraged ? 1 : 0;
        var (min, max) = use.Damage(set);
        var centre = Ahead(from, aim, SlamReach(use, SlamClip(FuriousSlam), seconds));
        for (int k = 0; k < FuriousContacts.Length; k++)
            _skillHits.Add(new(contacts is { Length: 2 } at ? swing + at[k] : swing + seconds * FuriousContacts[k], centre, null, SetRadius(use, set) + AreaSlack,
                false, min, max, stun, null, 0, Use: use, Set: set) { Leads = true, Rage = enraged && k == 0 ? cost : 0 });
    }

    // What the first contact of an enraged slam does before it hits.
    private IEnumerable<byte[]> Enrage(SkillHit hit, double now)
    {
        if (hit is not { Rage: > 0, Use: { } use }) return [];
        var sent = new List<byte[]>();
        SpendRage(Math.Min(hit.Rage, _rage), now, sent);
        if (use.Has(hit.Set, "can_create_jagged_ground") && !use.Gem.Effect.Is("CannotCreateJaggedGround"))
            sent.AddRange(LayJagged(use, hit.Centre, SetRadius(use, hit.Set), use.Value(hit.Set, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier, now));
        return sent;
    }

    // ---- Rampage ----

    private const string RageFreeMs = "channelled_skill_suppress_ongoing_rage_cost_for_first_X_ms";

    // For how long the channel owes no Rage.
    private double RageFreeSeconds(uint skillId) => SkillStatBag(skillId).GetValueOrDefault(RageFreeMs) / 1000.0;

    // "Cannot gain Rage while using this Skill". That regeneration is a gain, too, is inferred (as the loss it holds off).
    private bool ChannelBarsRage => _runningCost is { } run && SkillStatBag(run.Skill).GetValueOrDefault("skill_cannot_gain_rage_during_use") != 0;

    // ---- Rend ----

    private const string Rend = "WyvernRendPlayer", RendBuff = "wyvern_devour_empowered", RendGain = "wyvern_devour_base_all_damage_%_to_gain_as_lightning";

    /// <summary>Until when Rend's buff lasts, if it does. It is no buff that goes with the form (its row has no RemoveWhenReverting, which
    /// Savage Fury's has), so it stays in another form and with another weapon set.</summary>
    public double RendEmpoweredUntil { get { lock (_lock) return _djinnBuffUntil.GetValueOrDefault(RendBuff, double.NegativeInfinity); } }

    // The stat set the swing has in the first one's place, and the key of its clip.
    private int EmpoweredSet(Poe2Gems.Gem gem, double now) =>
        HitDebuffs && gem.Effect.Id == Rend && gem.Effect.Sets is { Count: > 1 } && now < _djinnBuffUntil.GetValueOrDefault(RendBuff, double.NegativeInfinity) ? 1 : 0;

    // Its clip WyvernEmpoweredSwipe, whose patterns are the "much larger area"; the plain one's until player-clips.json has it.
    private string EmpoweredClip(string effectId) =>
        PlayerClips.Has(ClassRow.ObjectType, effectId + "|empowered", MainHand?.Stance, OffHand?.Stance) ? effectId + "|empowered" : effectId;

    // "Consumes a Power Charge if possible to grant you a Buff": one at each use, whether the buff is there or not.
    private void EmpowerRend(AttackUse use, double now)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != Rend || ConsumesNoCharges(use.SkillId)) return;
        _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Power, 1, now, out int taken, use.Modifiers.Stat(KeepsCharges)));
        if (taken == 0) return;
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        _stormMessages.AddRange(GrantFor(RendBuff, seconds, now, use.SkillId, ("non_skill_base_all_damage_%_to_gain_as_lightning", Poe2Build.Stat(0x442b), use.Value(0, RendGain))));
    }
}
