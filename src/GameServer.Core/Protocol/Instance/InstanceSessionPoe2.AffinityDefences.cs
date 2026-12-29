using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The defences among the affinities of Pale Sovereign's Demand (unique-jewels.json) that are no plain sum: recoveries, cures and Guard on
/// what happens to the player. Those that count while a state holds are rows of <see cref="Poe2ConditionalStats"/>. Where a calculator of
/// the 1.0 client (build 27491293) reads the stat, its address stands beside it; the others the client leaves to the server, and they go by
/// their texts. No other item of the client's data has these stats.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>"no more than once every 30 seconds", "for 8 seconds every 8 seconds": from the stats' names and texts.</summary>
    public const double LowLifeRecoveryEverySeconds = 30, LowLifeRecoverySeconds = 10, ArmourGuardSeconds = 8, DeflectRecoverySeconds = 4;

    // "You count as on Full Life while you are on Low Life" (0x142642d30), "... Full Mana while ... Low Mana" (0x142642d80).
    private bool PlayerCountsAsFullLife => _playerLife >= _maximumLife || PlayerOnLowLife && BagStat("you_count_as_full_life_while_on_low_life") != 0;
    private bool PlayerCountsAsFullMana => PlayerOnFullMana || PlayerOnLowMana && BagStat("you_count_as_full_mana_while_on_low_mana") != 0;

    // The lightning damage of hits, for "+5 to Evasion Rating per 50 Lightning Damage taken from Hits Recently" (0x142724e80).
    private readonly List<(double At, int Damage)> _lightningTaken = [];

    private int LightningTakenRecently(double now) => _lightningTaken.Where(l => now - l.At < RecentlySeconds).Sum(l => l.Damage);

    // How much of the pool is missing in whole parts of so many percent (amount_of_missing_10%_mana_chunks and its sister).
    private static int MissingParts(int has, int maximum, int percent) => maximum <= 0 ? 0 : (int)(Math.Max(0L, maximum - has) * 100 / maximum / percent);

    // After a hit that did `damage`, its parts in _playerHitParts.
    private void AffinitiesAfterHit(int damage, double now)
    {
        if (!Poe2PassiveStats.Enabled) return;
        if (damage > 0 && HitPart(Poe2DamageType.Lightning) is > 0 and var lightning && BagStat("evasion_rating_+_per_50_lightning_damage_taken_from_enemy_hits_recently") != 0)
        {
            _lightningTaken.RemoveAll(l => now - l.At >= RecentlySeconds);
            _lightningTaken.Add((now, lightning));
        }
        // "Recover {0}% of the total Evasion Rating on your Equipped Items as Life over 4 seconds when you Deflect a Hit".
        if (_playerHitDeflected && BagStat("recover_%_of_evasion_rating_on_equipped_items_as_life_over_4_seconds_when_you_deflect") is > 0 and var share)
            RecoverLifeOver(ArmourRows().Sum(row => WornDefences(row).Evasion) * share / 100.0, DeflectRecoverySeconds, now);
    }

    private void RecoverLifeOver(double amount, double seconds, double now)
    {
        if (amount <= 0 || !Poe2PassiveStats.LifeRecoveryAllowed(PassiveStatBag())) return;
        if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
        _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.LifePool, Left = amount, PerSecond = amount / seconds });
    }

    private double _lowLifeRecoveredAt = double.NegativeInfinity, _nextArmourGuard = double.NaN;

    // "Remove all Damaging Ailments when you reach Low Life", "Recover {0}% of your maximum Life on reaching Low Life, no more than once every
    // 30 seconds" (over 10 seconds, by the stat's name).
    private List<byte[]> AffinitiesOnLowLife(Dictionary<string, int> s, double now)
    {
        var sent = new List<byte[]>();
        if (S(s, "remove_all_damaging_ailments_when_you_reach_low_life") != 0)
            foreach (var (buff, ailment) in DamagingAilments)
                if (HasBuff(PlayerId, buff, now)) CleansePlayerAilment(ailment, now, sent);
        if (S(s, "recover_%_maximum_life_over_10_seconds_on_reaching_low_life_once_per_30_seconds") is > 0 and var share && now >= _lowLifeRecoveredAt + LowLifeRecoveryEverySeconds)
        {
            _lowLifeRecoveredAt = now;
            RecoverLifeOver(_maximumLife * (double)share / 100, LowLifeRecoverySeconds, now);
        }
        return sent;
    }

    // "Gain {0}% of the total Armour on your Equipped Items as Guard for 8 seconds every 8 seconds". Ours, as the ward's: the first comes
    // eight seconds after the stat does.
    private IEnumerable<byte[]> GuardOfArmourTick(Dictionary<string, int> s, double now)
    {
        if (S(s, "gain_%_of_armour_on_equipped_items_as_guard_for_8_seconds_every_8_seconds") is not (> 0 and var share)) { _nextArmourGuard = double.NaN; return []; }
        if (double.IsNaN(_nextArmourGuard)) _nextArmourGuard = now + ArmourGuardSeconds;
        if (now < _nextArmourGuard) return [];
        _nextArmourGuard = Math.Max(_nextArmourGuard + ArmourGuardSeconds, now);
        return GainGuard((int)(ArmourRows().Sum(row => WornDefences(row).Armour) * (long)share / 100), ArmourGuardSeconds, now);
    }

    internal static readonly (string Buff, PlayerAilmentPoe2 Ailment)[] DamagingAilments =
        [("bleeding", PlayerAilmentPoe2.Bleed), ("ignited", PlayerAilmentPoe2.Ignite), ("poison", PlayerAilmentPoe2.Poison)];

    // "Remove a random Ailment when you start Sprinting", "... when you Dodge Roll if you haven't Dodge Rolled Recently".
    private List<byte[]> CureRandomAilment(string stat, double now)
    {
        var sent = new List<byte[]>();
        if (BagStat(stat) == 0) return sent;
        var on = DamagingAilments.Append(("chilled", PlayerAilmentPoe2.Chill)).Append(("shocked", PlayerAilmentPoe2.Shock)).Append(("frozen", PlayerAilmentPoe2.Freeze))
            .Where(a => HasBuff(PlayerId, a.Item1, now)).ToList();
        if (on.Count > 0) CleansePlayerAilment(on[AilmentRandom.Next(on.Count)].Item2, now, sent);
        return sent;
    }

    // "Cannot be Light Stunned while Attacking" (0x142642ec0 asks for skill_is_attack of the action that goes on).
    private bool AttackingNow(double now) => now < _attackFreeAt && now >= _attackedAt && !_spellsCastAt.Values.Any(at => at > _attackedAt);

    // "... if all Equipped Armour Items grant Evasion Rating (Energy Shield)": none worn is not all (0x14263dc90, 0x1427988c0).
    private bool AllArmourGrants(bool evasion)
    {
        var worn = ArmourRows().Where(row => Equipment[row].Items.Any()).Select(WornDefences).ToList();
        return worn.Count > 0 && worn.All(d => (evasion ? d.Evasion : d.EnergyShield) > 0);
    }

    // "{0}% of Armour also applies to Elemental Damage for each of your Elemental Resistances which is below 50%" (0x1427d7740: of the
    // capped ones).
    private int ArmourSharePerLowResistance(IReadOnlyDictionary<string, int> s, double now) =>
        !Poe2PassiveStats.Enabled || S(s, "x%_of_armour_applies_to_elemental_damage_per_elemental_resistance_below_50%") is not (> 0 and var each) ? 0
            : each * new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning }.Count(t => PlayerResistanceLocked(t, now) < 50);
}
