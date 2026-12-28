using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Deflection (KeywordPopups Deflect: "Deflection Rating provides a chance to Deflect damage from Hits, preventing 40% of the
/// damage from those Hits. Exact chance to Deflect also depends on the attacker's Accuracy"): the client's rating (0x1427f74d0),
/// chance (0x142b94f10) and share (0x1427f8520). It counts with <see cref="CombatRules"/>. Ours: the share comes off what the
/// armour and the resistances left, and a monster without a known accuracy is not deflected.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants BasePercentDamageDeflected (row 103).</summary>
    public const int BaseDamageDeflected = 40;

    /// <summary>deflection_rating, chance_to_deflect_%_estimate with its effective one, and damage_%_deflected on the sheet.</summary>
    public static uint DeflectionKey => Poe2Build.Stat(0x4379);
    public static uint DeflectEstimateKey => Poe2Build.Stat(0x5b05);
    public static uint EffectiveDeflectEstimateKey => Poe2Build.Stat(0x5b06);
    public static uint DamageDeflectedKey => Poe2Build.Stat(0x437d);

    /// <summary>The player's deflection rating (0x1427f74d0): shares of the evasion and the armour, whole each, and the flat
    /// rating, × the increases. Its parts for a state this server does not keep (surrounded, stealth, tribute) are left out.</summary>
    public static int DeflectionRating(Dictionary<string, int> s, int armour, int evasion, bool lifeFlaskRecently, int flat = 0, int missingArmour = 0) =>
        Math.Max(0, (int)((evasion * S(s, "base_deflection_rating_%_of_evasion_rating") / 100
            + armour * S(s, "base_deflection_rating_%_of_armour") / 100 + missingArmour * S(s, "base_deflection_rating_%_of_missing_armour") / 100 + S(s, "additional_deflection_rating") + flat)
            * (100 + S(s, "deflection_rating_+%") + (lifeFlaskRecently ? S(s, "deflection_rating_+%_if_used_life_flask_in_past_8_seconds") : 0)) / 100.0 + 0.5));

    /// <summary>The chance, 0–1, to deflect a hit of an accuracy (0x142b94f10): 1.5 × (1 − A / (A + 0.12 D)), at most 0.95.</summary>
    public static double DeflectChance(int accuracy, int rating) =>
        rating <= 0 ? 0 : Math.Clamp(1.5 * (1 - accuracy / (accuracy + 0.12 * rating)), 0, 0.95);

    /// <summary>The player's deflection rating now.</summary>
    public int PlayerDeflection(double now) { lock (_lock) return DeflectionLocked(now); }

    private int DeflectionLocked(double now)
    {
        var (armour, evasion) = ArmourAndEvasionLocked(now);
        var s = CombatStatsLocked(now);
        // "+{0} to Deflection Rating per 50 missing Energy Shield": each whole 50 (0x1428210c0).
        int flat = Poe2PassiveStats.Enabled ? S(s, "+_deflection_rating_per_50_missing_maximum_energy_shield") * (Math.Max(0, _maximumEnergyShield - _playerEnergyShield) / 50) : 0;
        return DeflectionRating(s, (int)Math.Round(armour), (int)Math.Round(evasion), now - _lifeFlaskAt < 8, flat, MissingArmour(armour, now));
    }

    // The percent of a deflected hit's damage that is prevented (0x1427f8520).
    private int DamageDeflected(double now) => Math.Clamp(BaseDamageDeflected + S(CombatStatsLocked(now), "base_damage_%_deflected")
        + (LastMonsterCritical ? S(CombatStatsLocked(now), "base_damage_%_deflected_vs_crit") : 0)
        + (_magicBarriers > 0 ? S(CombatStatsLocked(now), "base_damage_%_deflected_if_you_have_magic_barrier") : 0)
        + (now - _deflectedAt >= RecentlySeconds ? S(CombatStatsLocked(now), "base_damage_%_deflected_if_you_have_not_deflected_recently") : 0), 0, 100);
    private double _deflectedAt = double.NegativeInfinity;

    private bool _hitDeflected;   // the last hit on the player

    // A hit's damage after a deflection of it, its parts with it. "While Heavily Stunned players cannot Deflect" (KeywordPopups row 60).
    private bool _playerHitDeflected => _hitDeflected;

    private int DeflectHit(int monster, int damage, double now)
    {
        _hitDeflected = false;
        if (!CombatRules || damage <= 0 || monster < 0 || monster >= _monsters.Count || _playerPoise.HeavyStunned(now)) return damage;
        // Without a chance to work out, the client's 0x142757520 asks for neither the accuracy nor the rating.
        bool always = _magicBarriers > 0 || AlwaysDeflects(now);
        double own = DeflectChanceOf(monster, now);
        if (!always && own <= 0) return damage;
        double chance = always ? 1 : WithLuck(own, DeflectLuck(now));
        bool deflected = CombatRandom.NextDouble() < chance;
        _hitDeflected = deflected;
        measure?.Emit("deflect_check", now, MonsterId(monster), PlayerId, new { accuracy = MonsterAccuracy(monster, now), rating = DeflectionLocked(now), chance_percent = 100 * chance, deflected });
        if (!deflected) return damage;
        _hitDeflected = true;
        OnDeflected(now);
        double left = 1 - DamageDeflected(now) / 100.0;
        _deflectedAt = now;
        LoseMagicBarrier(now);
        _playerHitParts = [.. _playerHitParts.Select(p => (p.Type, (int)Math.Round(p.Amount * left, MidpointRounding.AwayFromZero)))];
        return _playerHitParts.Count > 0 ? _playerHitParts.Sum(p => p.Amount) : (int)Math.Round(damage * left, MidpointRounding.AwayFromZero);
    }
}
