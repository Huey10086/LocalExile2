namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The charges a gem's own skill needs (build 27491293): <c>active_skill_requires_X_frenzy_charges</c>, <c>_power_</c>,
/// <c>_endurance_</c> and <c>_power_or_endurance_charges</c> of its effect. A use with fewer is refused. Read from the stats' names;
/// the client's own reader of them is not read (it sends the use without charges all the same: lab, Echoing Strikes).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Echoing Strikes has no server code, and the plain action the server answered with ended the client (0x141cab309:
    /// the copy it makes of the running action, 0x141c2ace0, has no component at +0x4a0). Seen without a Frenzy Charge; whether it
    /// holds with one is not known, so the skill is refused until it is built.</summary>
    internal const string EchoingStrikesEffect = "EchoingStrikesPlayer";

    /// <summary>Skills that hung the real client. Cluster Grenade (lab, prep-10): the client makes the small grenades itself from the
    /// second stat set, which our record left empty, so that each small one started another Cluster Grenade and its memory grew without
    /// end. The melee grenade launcher's grenade has the same projectile: a precaution, not seen. The record fills the set now
    /// (<see cref="World.Poe2FurtherSetStats"/>), which no real client has been sent: they stay refused until the lab has cast them, and
    /// open only by their own name (<see cref="HangRefused"/>).</summary>
    internal static readonly string[] HangsTheClient = ["ClusterGrenadePlayer", "MeleeGrenadeLauncherPlayer"];

    /// <summary>Whether the skills of <see cref="HangsTheClient"/> and <see cref="UntriedSkills"/> are refused. Only the tests
    /// of their server code switch it off, there is no client there; the lab opens the untried ones with <see cref="Untried"/>.</summary>
    internal bool RefusesClientEnders { get; set; } = true;

    private static readonly (string Stat, ChargeTypePoe2[] Types)[] ChargeNeeds =
    [
        ("active_skill_requires_X_endurance_charges", [ChargeTypePoe2.Endurance]),
        ("active_skill_requires_X_frenzy_charges", [ChargeTypePoe2.Frenzy]),
        ("active_skill_requires_X_power_charges", [ChargeTypePoe2.Power]),
        ("active_skill_requires_X_power_or_endurance_charges", [ChargeTypePoe2.Power, ChargeTypePoe2.Endurance]),
    ];

    /// <summary>Whether a skill of <see cref="HangsTheClient"/> is refused: open only when <c>Game_POE2_UNTRIED</c> names it (its
    /// <c>all</c> does not) and the further sets are filled.</summary>
    internal static bool HangRefused(string effect, IReadOnlySet<string> untried, bool setsFilled) =>
        HangsTheClient.Contains(effect) && !(setsFilled && untried.Contains(effect));

    // Whether a skill is refused because it could end the client, whatever gives it: a gem, a passive, an item's
    // modifier or the weapon itself (a Roaring Staff's Unleash, the only one of the listed skills that an item base grants).
    private bool ClientEnderRefused(uint skillId) =>
        Poe2Build.Is100 && CastEffect(skillId)?.Id is { } effect
            && (UntriedSkillRefused(effect) || RefusesClientEnders && HangRefused(effect, Untried, World.Poe2FurtherSetStats.Enabled));

    private bool ChargesRefused(uint skillId, double now) => ClientEnderRefused(skillId) || MissingCharges(skillId, now);

    private bool MissingCharges(uint skillId, double now)
    {
        if (!Poe2Build.Is100 || GemOf(skillId) is not { } g) return false;
        if (g.Gem.Effect.Id == PinnacleOfPowerEffect && _charges.Count(ChargeTypePoe2.Power, now) == 0) return true;   // HasUsageCondition: nothing to consume
        if (SkillSlotClosed(InstanceGemsPoe2.SlotOf(skillId))) return true;
        // Ancestral Bond: "No cost or Charge requirement for placing Totems".
        if (g.Gem.Is("SummonsTotem") && Keystone(AncestralBond)) return false;
        if (g.Gem.Effect.Id == BloodRage && _rage <= 0) return true;   // "Consumes Rage"
        foreach (var set in g.Gem.Effect.Sets ?? [])
            foreach (var (stat, types) in ChargeNeeds)
                if (set.Stats.TryGetValue(stat, out int needed) && types.Sum(t => _charges.Count(t, now)) < needed) return true;
        return false;
    }
}
