using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Corrupted Blood and Armour Break on the player, from monsters' hits: the stats inflict_%_of_damage_as_corrupted_blood_on_hit,
/// apply_X_armour_break_on_hit and armour_break_physical_damage_%_dealt_as_armour_break of monster-hit-types.json.
/// <para>Corrupted Blood by the rule of a monster's (InstanceSessionPoe2.CorruptedBlood.cs, KeywordPopups CorruptedBlood): at most half
/// the maximum life; life lost to damage takes as much of it off and is lost once more, by extra_life_loss_+%_from_corrupted_blood.</para>
/// <para>Armour Break: at 0 armour it is Fully Broken for "4 seconds for players"; the 25 % increased Physical Damage taken from Hits is that
/// of "non-player targets" (KeywordPopups ArmourBreak; GameConstants BasePlayerBrokenArmourDurationMs 4000). "{0}% increased Armour Break taken" is read by no calculator of the client: it scales the amount (inferred). The sheet's
/// armour does not show the break, and neither does the client: how a server hands it over is not traced.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private double _playerBlood, _bloodRemovedAt = double.NaN, _playerArmourBroken, _playerBrokenUntil = double.NegativeInfinity;

    /// <summary>The Corrupted Blood on the player.</summary>
    public double PlayerCorruptedBlood { get { lock (_lock) return _playerBlood; } }

    /// <summary>The armour broken off the player; all of it while it is Fully Broken.</summary>
    public double PlayerArmourBroken(double now) { lock (_lock) return now < _playerBrokenUntil ? double.PositiveInfinity : _playerArmourBroken; }

    internal void InflictPlayerBlood(double amount)
    {
        if (amount > 0 && _playerLife > 0 && S(CombatStatsLocked(observationTime), "cannot_be_inflicted_by_corrupted_blood") == 0)
            _playerBlood = Math.Min(_playerBlood + amount, Math.Max(_playerBlood, _maximumLife / 2.0));
    }

    // The life the player loses besides the `lost` to damage.
    private int PlayerBloodLoss(int lost)
    {
        if (lost <= 0 || _playerBlood <= 0) return 0;
        double removed = Math.Min(lost, _playerBlood);
        _playerBlood -= removed;
        return (int)Math.Round(removed * Math.Max(0, 100 + S(CombatStatsLocked(observationTime), "extra_life_loss_+%_from_corrupted_blood")) / 100.0, MidpointRounding.AwayFromZero);
    }

    // "Remove Corrupted Blood equal to {0}% of your maximum Life per second" (the stat is per minute).
    private void PlayerBloodTick(double now)
    {
        double from = double.IsNaN(_bloodRemovedAt) ? now : _bloodRemovedAt;
        _bloodRemovedAt = now;
        if (_playerLife <= 0) (_playerBlood, _playerArmourBroken, _playerBrokenUntil) = (0, 0, double.NegativeInfinity);
        if (_playerBlood > 0) _playerBlood = Math.Max(0, _playerBlood - _maximumLife * S(CombatStatsLocked(now), "corrupted_blood_%_max_life_removal_per_minute") / 6000.0 * Math.Max(0, now - from));
        if (_playerBrokenUntil > 0 && now >= _playerBrokenUntil) (_playerArmourBroken, _playerBrokenUntil) = (0, double.NegativeInfinity);
    }

    internal void BreakPlayerArmour(double amount, double now, double longer = 1)
    {
        amount *= Math.Max(0, 1 + S(CombatStatsLocked(now), "armour_break_taken_+%") / 100.0);
        if (amount <= 0 || now < _playerBrokenUntil || S(CombatStatsLocked(now), "cannot_be_armour_broken") != 0) return;
        double armour = ArmourAndEvasionLocked(now).Armour;
        if (armour <= 0) return;
        _playerArmourBroken += amount;
        if (_playerArmourBroken < armour) return;
        _playerBrokenUntil = now + PlayerFullyBrokenSeconds * longer;
        if (DivineStrikesOn(now)) ForgetCombatStats();   // a strike used before the next tick has them too
    }

    // What is left of the player's armour.
    private double LessBroken(double armour, double now) => now < _playerBrokenUntil ? 0 : Math.Max(0, armour - _playerArmourBroken);

    private void BloodAndBreakOfHit(Poe2HitTypes.Hit hit, double now)
    {
        InflictPlayerBlood(_playerHitParts.Sum(p => p.Amount) * hit.Stat("inflict_%_of_damage_as_corrupted_blood_on_hit") / 100.0);
        BreakPlayerArmour(hit.Stat("apply_X_armour_break_on_hit") + HitPart(Poe2DamageType.Physical) * (hit.Stat("armour_break_physical_damage_%_dealt_as_armour_break") + (Poe2PassiveStats.Enabled ? S(PassiveStatBag(), StruckBreak) : 0)) / 100.0, now);
    }
}
