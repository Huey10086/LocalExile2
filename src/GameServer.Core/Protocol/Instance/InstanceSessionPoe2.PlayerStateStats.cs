using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What holds for the player now, as stats of the player (S→C 0x1d3). The client (build 27491293) works none of its virtual stats out for
/// the player, and takes none from a buff's flags: a rule that reads one has 0 until the server says otherwise. So every value here is the
/// one the client's own calculator would give. After each message and each frame they are all looked at once, and only what differs from the
/// last word goes out, so a gain, a loss, a timer's end and a death need no word of their own.
/// <para>A name that the worn items and passives give as well is in the sheet's list too, and any update of the sheet would put the sum in
/// the state's place: these keys always go out with the state's value (<see cref="WithStateStats"/>), which counts the sum in.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the player's states are sent (Game_POE2_PLAYER_STATE_STATS=0 takes them all back).</summary>
    public static bool PlayerStateStats { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_STATE_STATS") != "0";

    /// <summary>current_removable_{endurance,frenzy,power}_charges.</summary>
    public static uint RemovableEnduranceStat => 0x1f01u;
    public static uint RemovableFrenzyStat => 0x1f02u;
    public static uint RemovablePowerStat => 0x1f03u;

    /// <summary>cannot_shapeshift: the client drops the change into an animal's form (0x142217170).
    /// cannot_shapeshift_for_x_seconds_after_reverting: on turning human it bars the animals' forms for so many seconds (0x142219330).</summary>
    public static uint CannotShapeshiftStat => 0x5d30u;
    public static uint NoShapeshiftAfterRevertingStat => 0x5d2fu;

    /// <summary>in_stealth; skills_are_used_from_stealth, which is that or base_skills_count_as_used_from_stealth: a skill begun without it
    /// is no Ambush to the client (0x141d7e4f5), and one begun without it by a player that can_be_in_stealth is marked as used outside
    /// (0x141d7e5d7); stealth_undetectable, with which no monster's detection grows (0x1423e0379).</summary>
    public static uint InStealthStat => 0x6d72u;
    public static uint CanBeInStealthStat => 0x7087u;
    public static uint UsedFromStealthStat => 0x6d74u;
    public static uint StealthUndetectableStat => 0x6d7eu;

    /// <summary>virtual_spend_life_for_costs_from_child_instead_of_mana, which is keystone_blood_magic (0x1427a87a0): what a totem's or
    /// another child's skill costs its owner (0x1421ef786).
    /// virtual_next_spell_you_cast_yourself_ignores_upfront_skill_costs (0x140e09104, 0x141c1e6b5). The client counts it for a spell alone; as
    /// the player's stat it holds for every skill here, so an attack that he cannot pay for is asked for and refused (ours).</summary>
    public static uint LifeForChildsCostStat => 0x6ebeu;
    public static uint NextSpellFreeStat => 0x7555u;

    /// <summary>virtual_ignore_shapeshift_talisman_requirement: the stat of that name, or keystone_feral with a martial melee weapon in the
    /// main hand (0x1427b6af0); an animal's skill needs no talisman then (0x14229c706).</summary>
    public static uint NoTalismanNeededStat => 0x6f27u;

    /// <summary>virtual_cannot_block: cannot_block, a heavy stun, or no energy shield with cannot_block_while_no_energy_shield (0x141d87772).
    /// is_immobilised: a heavy stun, a freeze, you_count_as_immobilised (0x1427f9dc0; nothing here pins or electrocutes a player).</summary>
    public static uint VirtualCannotBlockStat => 0x2ae0u;
    public static uint IsImmobilisedStat => 0x4555u;

    /// <summary>heavy_stun_does_not_decay (Refutation's buff) and do_not_decay_heavy_stun_while_sprinting: the client lets the player's heavy
    /// stun bar sink by itself but for these (0x1422154fe).</summary>
    public static uint HeavyStunStaysStat => 0x564fu;
    public static uint HeavyStunStaysInSprintStat => 0x69bau;

    /// <summary>slams_always_ancestral_slam (0x141e73269) and strikes_are_ancestrally_boosted (0x141d5357a), as the buffs
    /// next_attack_is_ancestrally_boosted (the first alone) and next_attack_is_ancestrally_boosted_from_ancestral_advantage (both) grant them.</summary>
    public static uint SlamsBoostedStat => 0x4757u;
    public static uint StrikesBoostedStat => 0x5103u;

    // virtual_cannot_block but for the stuns, which PlayerStunBlocks has: neither a chance (1.0.1 0x1426508a6) nor a raised shield or a
    // parry (0x141d98952) blocks then.
    private bool CannotBlock(Dictionary<string, int> s) => S(s, "cannot_block") != 0 || _playerEnergyShield <= 0 && S(s, "cannot_block_while_no_energy_shield") != 0;

    internal static readonly (uint Key, Func<InstanceSessionPoe2, double, int> Value)[] StateStats =
    [
        (RemovableEnduranceStat, (s, now) => s.RemovableCharges(ChargeTypePoe2.Endurance, now)),
        (RemovableFrenzyStat, (s, now) => s.RemovableCharges(ChargeTypePoe2.Frenzy, now)),
        (RemovablePowerStat, (s, now) => s.RemovableCharges(ChargeTypePoe2.Power, now)),
        (CannotShapeshiftStat, (s, now) => Flag(s.CannotShapeshift(now))),
        (NoShapeshiftAfterRevertingStat, (s, _) => Math.Max(0, s.BagStat(NoShapeshiftAfterReverting))),
        (InStealthStat, (s, _) => Flag(s._stealthUntil is not null)),
        (CanBeInStealthStat, (s, _) => Flag(s._hasGainedStealth || s.BagStat("can_stealth") != 0 || s.BagStat("has_gained_stealth") != 0)),
        (UsedFromStealthStat, (s, _) => Flag(s._stealthUntil is not null || s.CountsAsFromStealth)),
        (LifeForChildsCostStat, (s, _) => Flag(s.Keystone(Poe2PassiveStats.BloodMagic))),
        (NextSpellFreeStat, (s, now) => Flag(s.NextSpellIsFree(now))),
        (NoTalismanNeededStat, (s, _) => Flag(s.BagStat("ignore_shapeshift_talisman_requirement") != 0
            || s.FeralWith(s.MainHandBase?.Wieldable ?? 0))),
        (VirtualCannotBlockStat, (s, _) => Flag(s.CannotBlock(s.PassiveStatBag()) || s._heavyStunShown.ContainsKey(s.PlayerId))),
        (IsImmobilisedStat, (s, now) => Flag(s._heavyStunShown.ContainsKey(s.PlayerId) || now < s._playerFrozenUntil || s.BagStat("you_count_as_immobilised") != 0)),
        (HeavyStunStaysStat, (s, now) => Flag(s.Refuting(now) || s.BagStat("heavy_stun_does_not_decay") != 0)),
        (HeavyStunStaysInSprintStat, (s, _) => Flag(s.BagStat("do_not_decay_heavy_stun_while_sprinting") != 0)),
        (SlamsBoostedStat, (s, now) => Flag(now < s._nextBoostedUntil || s.HasAdvantage(now))),
        (StrikesBoostedStat, (s, now) => Flag(s.HasAdvantage(now))),
        (ActionSpeedStat, (s, now) => now < s._playerImprisonedUntil ? -100 : s.SpeedTold ? s.PlayerActionSlow(now) : 0),
        (ImprisonedStat, (s, now) => now < s._playerImprisonedUntil ? 100 : 0),
        (NoChannelStat, (s, now) => now < s._playerImprisonedUntil ? int.MinValue : 0),
        (StealthUndetectableStat, (s, now) => Flag(now < s._undetectedUntil || s.BagStat("stealth_undetectable") != 0)),
    ];

    private readonly Dictionary<uint, int> _statesTold = [];

    // The charges less the minimum that cannot go; none with cannot_consume_power_frenzy_endurance_charges. The client takes Raise Zombie
    // without a corpse only with a power charge here (0x141d88880), and a skill past its cooldown is no "cooldown" to it while there is a
    // charge that bypasses it (0x140196f30).
    private int RemovableCharges(ChargeTypePoe2 type, double now) => _charges.Count(type, now) is var count && count == 0
        || BagStat("cannot_consume_power_frenzy_endurance_charges") != 0 ? 0 : Math.Max(0, count - BagStat($"minimum_{SkillChargesPoe2.Word(type)}s"));

    private List<byte[]> StateStatsChanged(double now)
    {
        if (!InWorld || LeavingTo is not null || !PlayerStateStats && _statesTold.Count == 0) return [];
        List<(uint Key, int Value)> changed = [];
        foreach (var (key, value) in StateStats)
        {
            if (!_statesTold.TryGetValue(key, out int told)) _statesTold[key] = told = OfSheet(key);
            int state = PlayerStateStats ? value(this, now) : OfSheet(key);
            if (state == told) continue;
            _statesTold[key] = state;
            changed.Add((key, state));
        }
        if (!PlayerStateStats) _statesTold.Clear();
        return changed.Count == 0 ? [] : [.. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, changed)];

        int OfSheet(uint key) => (_player.Stats ?? []).LastOrDefault(s => s.Key == key).Value;
    }

    // An update of the sheet with the states' own values.
    private IReadOnlyList<(uint Key, int Value)> WithStateStats(IReadOnlyList<(uint Key, int Value)> stats) => _statesTold.Count == 0 ? stats :
        [.. stats.Where(s => !_statesTold.ContainsKey(s.Key)), .. _statesTold.Where(t => t.Value != 0 || stats.Any(s => s.Key == t.Key)).Select(t => (t.Key, t.Value))];
}
