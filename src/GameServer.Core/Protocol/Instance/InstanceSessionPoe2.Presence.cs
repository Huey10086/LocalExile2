using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// "Allies in your Presence ..." (a sceptre's mods, the client's sceptre_allies_* auras): here the allies are the player's
/// minions, companions and totems within the presence. Each aura gives its ally the plain stat (sceptre_allies_damage:
/// damage_+%), so an increase adds up with the ally's own. What an ally does with it is in InstanceSessionPoe2.Allies.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The presence's radius without modifiers, in radius units (KeywordPopups Presence: "By default this has a 4 metre radius").</summary>
    public const int PresenceRadius = 40;

    // The client's presence_radius (0x1427f1851): the base × the root of the area's increase.
    internal double PresenceReach { get { lock (_lock) return PresenceCells(); } }

    // The living monsters in the presence, and when one last left it. Kept while a node asks for it.
    private readonly HashSet<int> _inPresence = [];
    private readonly Dictionary<int, double> _leftPresenceAt = [];

    private void NotePresence(double now)
    {
        if (!Poe2PassiveStats.Enabled || PassiveStatBag().GetValueOrDefault("critical_hit_damage_+%_against_enemies_exited_your_presence_recently") == 0) { _inPresence.Clear(); return; }
        double reach = PresenceCells();
        var player = Walk.Cell(now);
        for (int i = 0; i < _monsters.Count; i++)
        {
            bool near = MonsterAlive(i) && Distance(MonsterCell(i, now), player) <= reach;
            if (near) { _inPresence.Add(i); _leftPresenceAt.Remove(i); }
            else if (_inPresence.Remove(i)) _leftPresenceAt[i] = now;
        }
    }

    // "You have no Presence while in Stealth": below any distance.
    private double PresenceCells() => _stealthUntil is not null ? -0.001 :
        AreaCells(PresenceRadius * (BagStat("unique_double_presence_radius") != 0 ? 2 : 1)) * Math.Sqrt(Math.Max(0, 100 + PassiveStatBag().GetValueOrDefault("presence_area_+%")) / 100.0);

    // A stat of the player's for its allies, on this one: 0 outside the presence.
    private int PresenceStat(Minion m, string stat, double now) =>
        Poe2PassiveStats.Enabled && PassiveStatBag().GetValueOrDefault(stat) is not 0 and var value
            && Distance(MinionCell(m, now), Walk.Look(now)) <= PresenceCells() ? value : 0;

    // Whose hit is a spell (ActiveSkillTypes of the variety's GrantedEffects: FrostBoltSkeletonMageMinion, ArcSkeletonMageMinion,
    // HealSkeletonClericMinion); every other minion here attacks.
    private static bool CastsSpells(Minion m) => m.Healer || m.Casts || m.Monster.VarietyId.Contains("SkeletonFrostMage", StringComparison.Ordinal)
        || m.Monster.VarietyId.Contains("SkeletonStormMage", StringComparison.Ordinal);

    private static readonly string[] PresenceAddedTypes = ["physical", "fire", "cold", "lightning", "chaos"];

    // "Allies in your Presence deal {0} to {1} added Attack ... Damage", rolled. Ours: the whole of it counts (the damage
    // effectiveness of the minions' attacks is not read) and it keeps the hit's own element.
    private double PresenceAddedDamage(Minion m, double now)
    {
        if (CastsSpells(m)) return 0;
        int low = 0, high = 0;
        foreach (string type in PresenceAddedTypes)
        {
            low += PresenceStat(m, $"allies_in_presence_attack_minimum_added_{type}_damage", now);
            high += PresenceStat(m, $"allies_in_presence_attack_maximum_added_{type}_damage", now);
        }
        var (rallyLow, rallyHigh) = Rally(m, now);
        (low, high) = (low + rallyLow, high + rallyHigh);
        // Watch How I Do It, "Allies in your Presence gain added Attack Damage equal to {0}% of your main hand Weapon's damage": the weapon's
        // own damage, with its local modifiers alone.
        if (PresenceStat(m, "aura_grant_%_base_main_hand_attack_damage_to_nearby_allies", now) is > 0 and var share && MainHand?.Weapon is { } hand)
            (low, high) = (low + hand.MinimumDamage * share / 100, high + hand.MaximumDamage * share / 100);
        return (high <= 0 ? 0 : _random.Next(low, Math.Max(low, high) + 1)) + GrantedWeaponDamage(m);
    }

    // "Rallies for {0}% of Weapon Damage": "Rallying provides Allies in your Presence added Attack damage equal to the Rallied value", each
    // hand's own weapon's, to the nearest whole point (ours).
    private (int Low, int High) Rally(Minion m, double now)
    {
        const string Rallies = "local_aura_grant_%_base_attack_damage_to_nearby_allies";
        int main = MainHandLocal(Rallies), off = OffHandLocal(Rallies);
        if (!Poe2PassiveStats.Enabled || main == 0 && off == 0 || Distance(MinionCell(m, now), Walk.Look(now)) > PresenceCells()) return (0, 0);
        (int Low, int High) Of(int percent, IReadOnlyList<(uint Key, int Value)>? hand)
        {
            int Share(Func<(uint Min, uint Max), uint> end) => (int)Math.Round(InstanceGemsPoe2.DamageKeys.Values.Sum(k => (hand ?? []).FirstOrDefault(s => s.Key == end(k)).Value) * percent / 100.0, MidpointRounding.AwayFromZero);
            return percent == 0 ? (0, 0) : (Share(k => k.Min), Share(k => k.Max));
        }
        var (a, b) = (Of(main, HandOf(_player.Skills).Stats), Of(off, off == 0 || OffHand is not { } other ? null : Poe2StartingSkills.MainHandStats(ClassRow, other)));
        return (a.Low + b.Low, a.High + b.High);
    }

    private double PresenceSpeed(Minion m, double now) =>
        (AllyStat(m, CastsSpells(m) ? "cast_speed_+%" : "attack_speed_+%", now) + AllyStat(m, "skill_speed_+%", now) + UniqueTamedStat(m, "tame_beasts_unique_skill_speed_+%") + (m.Tamed?["attack_and_cast_speed_+%"] ?? 0)) / 100.0;

    private const double PresenceStepSeconds = 1;
    private double _presenceFrom = double.NaN;

    // "Allies in your Presence Regenerate {0} Life per second", and "{0}% of their Maximum Life per second", a second at a time.
    private IEnumerable<byte[]> PresenceTick(double now)
    {
        foreach (var m in AlliesLeechTick(now)) yield return m;
        if (double.IsNaN(_presenceFrom) || _minions.Count == 0) _presenceFrom = now;
        if (now - _presenceFrom < PresenceStepSeconds) yield break;
        double seconds = now - _presenceFrom;
        _presenceFrom = now;
        double own = BaseLifeRegeneration(now);
        foreach (var m in _minions.Where(m => m.Life > 0 && m.Life < m.MaximumLife).ToList())
            // "... equal to {0}% of your maximum Life per second": its mana part has nobody to go to, the server's allies have none.
            if (PresenceStat(m, "allies_in_presence_life_regeneration_rate_per_minute", now)
                + 60.0 * _maximumLife * PresenceStat(m, "allies_in_your_presence_gain_x_life_regen_per_second_equal_to_%_of_your_maximum_life", now) / 100
                + m.MaximumLife * PresenceStat(m, "allies_in_presence_life_regeneration_rate_per_minute_equal_to_their_maximum_life_%", now) / 100.0 + AllyLifeOfYours(m, now) + OfBanner(m, now)
                + Math.Round(own * PresenceStat(m, "total_base_life_regeneration_rate_per_minute_%_granted_to_allies_in_your_presence", now) / 100, MidpointRounding.AwayFromZero) is > 0 and var perMinute)
                if (HealAlly(m, perMinute * seconds / 60 * Math.Max(0, 1 + MinionStat(m, "minion_life_recovery_rate_+%") / 100.0)) is { } healed) yield return healed;
    }

    private double OfBanner(Minion m, double now) => _banner is { } b && InBanner(m, now) ? m.MaximumLife * b.Stats.Where(s => s.Id == BannerRegeneration).Sum(s => s.Value) / 100.0 : 0;

    // The player's "Base Life Regeneration" per minute (0x142650fe0): the flat part and the share of the maximum Life, without what
    // increases the rate. Guiding Palms grant half of it to allies (0x142651130), whose own recovery rate counts for it (0x142651890).
    private double BaseLifeRegeneration(double now)
    {
        if (CombatStatsLocked(now) is not { } s || S(s, "no_life_regeneration") != 0) return 0;
        return S(s, "base_life_regeneration_rate_per_minute") + Math.Round(_maximumLife * S(s, "life_regeneration_rate_per_minute_%") / 100.0, MidpointRounding.AwayFromZero);
    }

    // An ally's life back, in whole points (the rest waits in Minion.Owed).
    private static byte[]? HealAlly(Minion m, double amount)
    {
        m.Owed += amount;
        int whole = (int)m.Owed;
        if (whole <= 0) return null;
        m.Owed -= whole;
        if (m.Life <= 0 || m.Life >= m.MaximumLife || m.DiesAt is not null) return null;
        m.Life = Math.Min(m.MaximumLife, m.Life + whole);
        return InstanceCombatPoe2.LifeUpdate(m.Id, m.Life);
    }
}
