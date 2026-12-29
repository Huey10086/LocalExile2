using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The supports of slams (Agents/docs/poe2-gem-mechanics.md, "Slams"): Aftershock and Tectonic Slams, Fist of War's Ancestral
// Boost, and Jagged Ground with Tectonic and Unstable Ground. Counts, places and times are the 1.0 client's own.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>An aftershock's delay without <c>aftershock_delay_ms</c> (the client's 0x352: 0x141e77fc3 and 0x141e77bd4); the
    /// n-th comes after n of them.</summary>
    public const int AftershockDelayMs = 850;

    /// <summary>The angle to either side and the distance, in percent of the aftershock's own width, of Tectonic Slams' pair
    /// without the skill's own (0x141e77d3e, 0x141e77d64).</summary>
    public const int CascadeAngleDegrees = 30, CascadeSpacingPercent = 80;

    /// <summary>The Ancestral Boost of a skill that is no Strike: "30% more damage and 25% increased area of effect"
    /// (KeywordPopups AncestralBoost; the client's 0x142825dd0 and 0x142825830 multiply both by the boost's effect).</summary>
    public const double AncestralBoostDamage = 0.30, AncestralBoostArea = 25;

    /// <summary>"Jagged Ground Slows the movement speed of enemies in its area by 40%" (KeywordPopups JaggedGround).</summary>
    public const int JaggedGroundSlowPercent = 40;

    // The salt of the client's roll for one more aftershock (0x141e774a3).
    private const uint AftershockSalt = 1;

    private readonly Dictionary<uint, double> _ancestralSlamReady = [];

    // A spell used from the Ready Stance of a skill with Cleaving Stance.
    private SpellCast FromStance(SpellCast c) => _readiedArea == 0 || c.Cast.Triggered || c.Cast.Repeat ? c
        : c with { Area = c.Area * AreaWith(ModifiersOf(c.Cast), _readiedArea) };

    // What a further increase does to a radius that has the supports' increases.
    private static double AreaWith(SkillModifiers m, double more) => 100.0 + Math.Max(-99, m.AreaIncrease) is var increased ? Math.Sqrt((increased + more) / increased) : 1;

    private readonly Dictionary<uint, double> _vampiricReady = [];

    /// <summary>Vampirically Boosted (KeywordPopups VampiricBoost): "deal 30% more Physical damage and Leech 30% of Physical damage as
    /// Life".</summary>
    public const int VampiricMore = 30, VampiricLeech = 3000;

    // Vampirism: "Supported Skills are Vampirically Boosted once every {0} seconds".
    private bool TakeVampiricBoost(uint skillId, SkillModifiers m, double now)
    {
        if (m.Stat("support_vampiric_strikes_empower_after_x_ms") is not (> 0 and var ms) || now < _vampiricReady.GetValueOrDefault(skillId, double.NegativeInfinity)) return false;
        _vampiricReady[skillId] = now + ms / 1000.0;
        m.More.Add(new(VampiricMore, DamageTypeSet.Physical, HitScopePoe2.Any, SupportsPoe2.Conditions.Vampiric));
        m.LifeLeechPermyriad += VampiricLeech;
        return true;
    }

    private bool _channelBoosted;

    // Ancestral Inferno: "Supported Fire Spells are Ancestrally Boosted, no more than once every {0} seconds": the use that finds the
    // time up has it (spell_has_ancestral_damage_boost, 0x141d82323), a held spell all its repeats.
    private SpellCast AncestralSpell(SpellCast c, bool alreadyBoosted)
    {
        if (c.Cast.Triggered) return c;
        var m = ModifiersOf(c.Cast);
        int ms = m.Stat("support_infernal_ancestors_spells_have_ancestral_boost_when_cast_interval_ms"), charges = m.Stat("spells_consume_x_endurance_charges_to_become_ancestrally_boosted");
        bool again = IsChannel(c.Def) && c.Cast.Repeat, blessed = !again && TakeKaomsBlessing(c) && !alreadyBoosted;
        if (IsChannel(c.Def) && !again) _channelBoosted = false;
        if (ms <= 0 && charges <= 0 && !blessed && !(again && _channelBoosted) || c.Cast.Triggered) return c;
        bool boosted = again ? _channelBoosted : ms > 0 && c.Cast.Start >= _ancestralSlamReady.GetValueOrDefault(c.Cast.SkillId, double.NegativeInfinity);
        // Ngamahu's Fire: "Supported Fire Spells consume an Endurance Charge to become Ancestrally Boosted": the charge this use took
        // (ConsumeSupportCharges).
        if (!again && !boosted && charges > 0 && SupportCharges(c.Cast.SkillId, ChargeTypePoe2.Endurance) > 0) boosted = true;
        else if (boosted && !again) _ancestralSlamReady[c.Cast.SkillId] = c.Cast.Start + ms / 1000.0;
        boosted |= blessed;
        if (IsChannel(c.Def)) _channelBoosted = boosted;
        return boosted ? c with { Empowered = true, More = c.More * (1 + AncestralBoostDamage), Area = c.Area * AreaWith(m, AncestralBoostArea) } : c;
    }

    // How much of an Ancestral Boost this use has: Fist of War, "no more than once every {0} seconds", doubled by its third
    // level's double_ancestral_boost_effect. A use that has it starts the time.
    // "The next Attack you use within {0} seconds after Heavy Stunning a Rare or Unique Enemy is Ancestrally Boosted": any attack.
    private double _nextBoostedUntil = double.NegativeInfinity;

    private double TakeAncestralBoost(uint skillId, Poe2Gems.Gem gem, SkillModifiers m, double now) =>
        Math.Max(EmbodiesKaom(now) && gem.Effect.Is("Melee") && gem.Effect.Is("Slam") ? 1 : 0, FistOfWarBoost(skillId, gem, m, now));

    private double FistOfWarBoost(uint skillId, Poe2Gems.Gem gem, SkillModifiers m, double now)
    {
        bool advantage = TakeAdvantage(gem, now);
        if (now < _nextBoostedUntil && gem.Effect.Is("Attack"))
        {
            _nextBoostedUntil = double.NegativeInfinity;
            return m.Stat("double_ancestral_boost_effect") != 0 ? 2 : 1;
        }
        if (!gem.Effect.Is("Slam") || m.Stat("support_ancestral_slam_big_hit_max_count") <= 0) return advantage ? 1 : 0;
        if (now < _ancestralSlamReady.GetValueOrDefault(skillId, double.NegativeInfinity)) return advantage ? 1 : 0;
        _ancestralSlamReady[skillId] = now + m.Stat("ancestral_slam_interval_duration") / 1000.0;
        return m.Stat("double_ancestral_boost_effect") != 0 ? 2 : 1;
    }

    private int _slamsUsed, _slamsWithoutFissures;

    // Titan's, for a slam the player uses: Ancestral Empowerment, "Every second Slam Skill you use yourself is Ancestrally Boosted"
    // (inferred: not a second time where Fist of War boosts it already), and Mountain Splitter, "Every Third Slam skill that doesn't
    // create Fissures which you use yourself causes 3 additional Aftershocks ahead and to each side of the initial area": the client
    // adds num_cascade_aftershocks_every_third_slam to Tectonic Slams' pairs for that use (0x141e78b00).
    private (double Boost, int CascadePairs) CountSlam(Poe2Gems.Gem gem, double boost)
    {
        if (!gem.Effect.Is("Slam")) return (boost, 0);
        var bag = PassiveStatBag();
        bool second = ++_slamsUsed % 2 == 0;
        if (second && boost == 0 && bag.GetValueOrDefault("ancestral_slam_every_other_slam") != 0) boost = 1;
        int pairs = gem.Effect.Is("CreatesFissure") || ++_slamsWithoutFissures % 3 != 0 ? 0 : bag.GetValueOrDefault("num_cascade_aftershocks_every_third_slam");
        return (boost, pairs);
    }

    /// <summary>The aftershocks of one slam's impact, as the client rolls them (0x141e773e0): one for every whole 100 % of the
    /// chance, one more when the rest is over a roll of 0 to 99 seeded with the action's sequence.</summary>
    internal static int Aftershocks(int chance, uint sequence, uint caster) => Poe2ProjectileCount.Rolled(chance, sequence, caster, AftershockSalt);

    // A slam hit the ground at `hit.Centre`: its aftershocks.
    private void AfterSlam(AttackUse use, SkillHit hit, (int X, int Y) player, double now)
    {
        if (!use.Gem.Effect.Is("Slam") || use.Actor is not null) return;
        BlackguardBlades(use, hit, now);
        ConquerorsOnSlam(use, hit.Centre, now);
        var m = use.Modifiers;
        double radius = Math.Max(0, hit.Radius - AreaSlack);
        double delay = (use.Value(0, "aftershock_delay_ms") is > 0 and var own ? own : AftershockDelayMs) / 1000.0;
        if (use.Stages > 0) delay = use.Value(1, "aftershock_delay_ms") / 1000.0;
        int chance = use.TimedSlamChance ?? (m.Stat("slam_aftershock_chance_%") + use.Value(0, "slam_aftershock_chance_%"));
        for (int n = Aftershocks(chance + EmpoweredAftershock(use), use.Sequence, PlayerId) + use.Aftershocks.Count + (use.Stages ?? 0) + SprintAftershocks(use, now); n > 0; n--)
            ScheduleAftershock(use, use.Stages > 0 ? hit with { Radius = ChargedAftershock(use, n - 1) + AreaSlack, Set = use.Count > 1 ? 1 : hit.Set } : hit, hit.Centre, now + n * delay, AgainOf(hit, n));
        // Jagged Ground: "Supported Skills create Jagged Ground lasting {1} seconds when consuming an Endurance Charge", where the
        // slam lands and as wide as it (inferred, as the aftershocks' is).
        if (WithCharge(use.SkillId, ChargeTypePoe2.Endurance, "support_create_jagged_ground_if_consumed_endurance_charge") != 0)
            Schedule(now, t => LayJagged(use, hit.Centre, radius, m.Stat("support_jagged_ground_base_duration_ms") / 1000.0 * GroundDuration(m), t));

        // "{0}% chance for Slam Skills to create Jagged Ground" (0x1427b4aa9), of the default four seconds, as wide as the slam.
        if (Poe2PassiveStats.Enabled && !use.Gem.Effect.Is("CannotCreateJaggedGround") && Chance(S(PassiveStatBag(), "slams_create_jagged_ground_chance_%")))
            Schedule(now, t => LayJagged(use, hit.Centre, radius, JaggedGroundSeconds * GroundDuration(m), t));
        GrowBrambles(use, hit.Centre, radius, now);

        int pairs = m.Stat("number_of_dual_cascade_aftershocks") + use.CascadePairs;
        if (pairs <= 0) return;
        double facing = hit.Centre != player ? Math.Atan2(hit.Centre.Y - player.Y, hit.Centre.X - player.X) : Math.Atan2(use.Aim.Y, use.Aim.X);
        double cascadeDelay = (use.Value(0, "cascade_aftershock_delay_ms") is > 0 and var ms ? ms : AftershockDelayMs) / 1000.0;
        double angle = (use.Value(0, "cascade_aftershock_angle_offset_override") is not 0 and var degrees ? degrees : CascadeAngleDegrees) * Math.PI / 180;
        double spacing = (use.Value(0, "cascade_aftershock_spacing_area_%_override") is not 0 and var percent ? percent : CascadeSpacingPercent) / 100.0;
        double width = 2 * (AftershockRadius(m, radius) + AreaCells(use.Value(0, "cascade_aftershock_additional_offset_distance"))) * spacing;
        for (int k = 0; k < pairs; k++)
            foreach (int side in new[] { 1, -1 })
            {
                var at = (X: hit.Centre.X + (int)Math.Round(Math.Cos(facing + side * angle) * width * (k + 1)),
                    Y: hit.Centre.Y + (int)Math.Round(Math.Sin(facing + side * angle) * width * (k + 1)));
                ScheduleAftershock(use, hit, at, now + (k + 1) * cascadeDelay, AgainOf(hit, -side * (k + 1)));
            }
    }

    // "Slam Skills you use yourself have {0}% increased Aftershock Area of Effect" is in one sum with aftershock_area_of_effect_+%
    // (0x1428009e0); that the sum is a factor of its own beside the skill's area is inferred.
    private double AftershockRadius(SkillModifiers m, double radius) =>
        radius * Math.Sqrt(Math.Max(0, 1 + (BagStat("your_aftershock_area_of_effect_+%") + BagStat("aftershock_area_of_effect_+%")) / 100.0)) * Math.Sqrt(Math.Max(0, 1 + m.Stat("aftershock_area_of_effect_+%_final_from_support_dual_cascade_aftershocks") / 100.0));

    /// <summary>Whether the pieces of a wave's aftershock hit an enemy once together: on unless <c>Game_POE2_WAVE_AFTERSHOCK_ONCE=0</c>.</summary>
    public static bool WaveAftershockOnce { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WAVE_AFTERSHOCK_ONCE") != "0";

    // The slams that run as a wave hit an enemy once, whichever of their pieces reach it (SkillHit.Once), and an aftershock is "the same
    // damage as the initial impact, in the same area": the pieces of the n-th one share a set of their own.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HashSet<int>, Dictionary<int, HashSet<int>>> _waveAgain = [];

    private HashSet<int>? AgainOf(SkillHit hit, int n)
    {
        if (!WaveAftershockOnce || hit.Once is not { } first) return null;
        var each = _waveAgain.GetOrCreateValue(first);
        return each.TryGetValue(n, out var struck) ? struck : each[n] = [];
    }

    // "The Aftershock will deal the same damage as the initial impact, in the same area" (KeywordPopups Aftershock), times what
    // the skill and Tectonic Slams take off.
    private void ScheduleAftershock(AttackUse use, SkillHit hit, (int X, int Y) centre, double at, HashSet<int>? once = null)
    {
        var m = use.Modifiers;
        double more = Math.Max(0, 1 + m.Stat("aftershock_damage_+%_final_from_support_dual_cascade_aftershocks") / 100.0)
            * Math.Max(0, 1 + use.Value(hit.Set, "active_skill_aftershock_damage_+%_final") / 100.0) * (1 + use.Aftershocks.More / 100.0);
        double radius = AftershockRadius(m, Math.Max(0, hit.Radius - AreaSlack));
        var weaker = more == 1 ? use : Weaker(use, more) with { More = use.More * more };
        int Share(int damage) => (int)Math.Round(damage * more, MidpointRounding.AwayFromZero);
        Schedule(at, t =>
        {
            var sent = new List<byte[]>();
            if (_playerLife <= 0) return sent;
            for (int i = 0; i < _monsters.Count; i++)
                if (_monsterLife[i] > 0 && InArea(i, centre, radius + AreaSlack, t) && once?.Add(i) != false)
                    sent.AddRange(HitMonster(i, Share(hit.Minimum), Share(hit.Maximum), hit.Stun, centre, melee: false, t, weaker, hit.Set));
            if (m.Stat("aftershocks_create_jagged_ground") != 0 || AftershockLeavesJagged(use))
                sent.AddRange(LayJagged(use, centre, radius, (m.Stat("support_jagged_ground_base_duration_ms") is > 0 and var ms ? ms : JaggedGroundMs) / 1000.0 * GroundDuration(m), t));
            return sent;
        });
    }

    // ---- Jagged ground -----------------------------------------------------------------------------------------------

    private sealed class OnJagged
    {
        public double Until;
        public int Taken, Slow;
        public bool Shown;
    }

    private readonly Dictionary<int, OnJagged> _onJagged = [];

    private IEnumerable<byte[]> LayJagged(AttackUse use, (int X, int Y) centre, double radius, double seconds, double now, bool scaled = true, string place = "")
    {
        int taken = use.Modifiers.Stat("jagged_ground_enemy_damage_taken_+%") + (Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault("jagged_ground_enemy_damage_taken_+%") : 0);
        if (scaled) seconds *= Longer("jagged_ground_duration_+%");      // jagged_ground_duration_ms
        int slow = Greater(JaggedGroundSlowPercent, "jagged_ground_effect_+%");
        var lasted = LastedFrom(now);
        return AddGround(new("Jagged", 0, centre, radius, seconds, Hostile: false, Dot: [], Key: $"jagged:{use.SkillId}{place}")
        {
            Grows = GroundGrowth(use.Modifiers, 0, 0),
            Stand = (i, t) => StandsOnJagged(i, taken, slow, seconds - lasted(t), t),
        }, now);
    }

    private IEnumerable<byte[]> StandsOnJagged(int i, int taken, int slow, double left, double now)
    {
        if (!_onJagged.TryGetValue(i, out var on)) _onJagged[i] = on = new();
        on.Taken = now < on.Until ? Math.Max(on.Taken, taken) : taken;
        on.Slow = now < on.Until ? Math.Max(on.Slow, slow) : slow;
        on.Until = now + GroundTickSeconds * 1.5;
        Schedule(on.Until, t =>
        {
            if (t < on.Until || !on.Shown) return [];
            on.Shown = false;
            return MonsterAlive(i) ? RemoveBuff(MonsterId(i), "jagged_ground") : [];
        });
        if (on.Shown) return [];
        on.Shown = true;
        return ApplyBuff(MonsterId(i), "jagged_ground", Math.Max(GroundTickSeconds, left), now, values: [-on.Slow]);
    }

    /// <summary>The share of its movement speed a monster on jagged ground keeps.</summary>
    public double MonsterOnJagged(int i, double now) =>
        _onJagged.TryGetValue(i, out var on) && now < on.Until ? 1 - on.Slow / 100.0 * MonsterSlowShare(i) : 1;

    // Unstable Ground: "Enemies in Jagged Ground created by Supported Skills take {0}% increased Damage".
    private double JaggedTaken(int i, double now) => _onJagged.TryGetValue(i, out var on) && now < on.Until ? on.Taken / 100.0 : 0;
}
