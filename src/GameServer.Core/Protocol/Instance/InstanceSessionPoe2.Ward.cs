using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Runic Ward (1.0): the player's last line. KeywordPopups row 704: "If you take damage that would cause your Life to reach 0 while
/// you have Runic Ward, you will drop to 1 Life and your Runic Ward will take the remaining damage. You will still die if you do not
/// have enough Runic Ward to absorb the remaining damage. Runic Ward does not protect against Life loss that is not caused by taking
/// damage. Runic Ward constantly regenerates at a default rate of 5% per second." So the energy shield and the life go first, and
/// being hit does not stop its regeneration. The client holds it in the Life component's pool +0x330 (built at 0x1421e790e from
/// maximum_ward, ward_recovery_per_minute and cannot_recover_ward), pool 4 of S→C LifeUpdate (jump table of 0x1421f11f0).
/// A skill's cost in ward is with the other costs (InstanceSessionPoe2.Flasks.cs, SkillModifiers.WardCost). Not here: the ward of
/// monsters.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants row 127, BaseWardRegenerationPercentPerMinute.</summary>
    public const int BaseWardRegenerationPercentPerMinute = 300;

    /// <summary>KeywordPopups row 782: low is 35 % of the maximum or less.</summary>
    public const double LowWardFraction = 0.35;

    internal int _playerWard, _maximumWard;
    private double _wardFrom = double.NaN, _wardFraction;

    public int PlayerWard { get { lock (_lock) return _playerWard; } }
    public int MaximumWard { get { lock (_lock) return _maximumWard; } }

    private byte[] WardUpdate() => InstanceCombatPoe2.LifeUpdate(PlayerId, _playerWard, InstanceCombatPoe2.WardPool);

    // What a falling maximum could not take from the pool because it was empty before: the next rise gives that much less. Without it a
    // swap to a set with less and back filled the pool for nothing. Gone when the pool is full. Ours: the client only shows the pool.
    internal int _shieldOwed, _wardOwed;

    // A pool after its maximum went `from` → `to`: it moves by the change, down to 0 and up to `most`.
    internal static int MovedPool(int pool, int from, int to, int most, ref int owed)
    {
        if (from > 0 && pool >= from) owed = 0;
        int change = to - from;
        if (change > 0)
        {
            int back = Math.Min(owed, change);
            owed -= back;
            change -= back;
        }
        int moved = pool + change;
        if (moved < 0) (owed, moved) = (owed - moved, 0);
        return Math.Min(moved, most);
    }

    // A pool that has filled up owes nothing; one with no maximum is not full (its source is in the other weapon set).
    private void ForgiveFullPools()
    {
        if (_maximumEnergyShield > 0 && _playerEnergyShield >= _maximumEnergyShield) _shieldOwed = 0;
        if (_maximumWard > 0 && _playerWard >= _maximumWard) _wardOwed = 0;
    }

    // The maximum of a new sheet: what is in the pool moves with it, as the energy shield's does.
    private IEnumerable<byte[]> MoveWard(Poe2CharacterStats.Sheet sheet)
    {
        int before = _playerWard, maximum = _maximumWard;
        // What has overflowed stays above the new maximum as it was above the old one.
        int above = Math.Max(0, _playerWard - _maximumWard);
        _playerWard = MovedPool(_playerWard, _maximumWard, sheet.MaximumWard, sheet.MaximumWard <= 0 ? 0 : sheet.MaximumWard + above, ref _wardOwed);
        _maximumWard = sheet.MaximumWard;
        if (_maximumWard != maximum) _passiveStatBag.All = null;   // it holds the maximum: costs and damage by it
        return _playerWard != before || _maximumWard != maximum ? [WardUpdate()] : [];
    }

    // A use's cost in ward: false, and nothing taken, when there is too little.
    private bool SpendWard(int cost, uint skillId, List<byte[]> sent)
    {
        if (cost <= 0) return true;
        if (_playerWard < cost) return false;
        _playerWard -= cost;
        measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "ward", cause = "cost", before = _playerWard + cost,
            after = _playerWard, maximum = _maximumWard, cost }, skillId);
        sent.Add(WardUpdate());
        GloryOfWard(cost, observationTime);
        return true;
    }

    private readonly Dictionary<uint, int> _attackWard = [];

    // "Attacks spend {0}% of your maximum Runic Ward if possible to gain that much added Physical damage", at each use; with too little
    // ward the attack goes without.
    private void AttackSpendsWard(uint skillId, List<byte[]> sent)
    {
        _attackWard.Remove(skillId);
        if (S(PassiveStatBag(), "attack_spend_x%_maximum_ward_for_added_physical_damage") is not (> 0 and var share)) return;
        bool attack = GemOf(skillId) is { } g ? g.Gem.Effect.Is("Attack") : _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } record && AttackPoe2.Of(record) is not null;
        int amount = (int)(_maximumWard * (long)share / 100);
        if (attack && amount > 0 && SpendWard(amount, skillId, sent)) _attackWard[skillId] = amount;
    }

    // The cost in ward and what the supports make of it, for the calculators ("added Physical Damage equal to {0}% of Ward Cost").
    private static void AddWardCost(Dictionary<string, int> t, int ward, SkillModifiers m)
    {
        if (ward <= 0) return;
        t["ward_cost"] = ward;
        foreach (string id in new[] { "added_physical_damage_%_ward_cost", "added_cold_damage_%_ward_cost" })
            if (m.Stat(id) is not 0 and var share) t[id] = t.GetValueOrDefault(id) + share;
    }

    internal IEnumerable<byte[]> FillWard()
    {
        (_playerWard, _wardOwed) = (_maximumWard, 0);
        return _maximumWard > 0 ? [WardUpdate()] : [];
    }

    // Damage about to be taken from life: what would leave less than 1 goes to the ward, as far as it reaches.
    private IEnumerable<byte[]> WardTakes(ref int toLife, double now)
    {
        if (_playerWard <= 0 || toLife < _playerLife || S(CombatStatsLocked(now), "damage_cannot_be_taken_from_ward") != 0) return [];
        int taken = Math.Min(_playerWard, toLife - (_playerLife - 1)), before = _playerWard;
        toLife -= taken;
        _playerWard -= taken;
        measure?.Emit("pool", now, null, PlayerId, new { pool = "ward", cause = "damage", before, after = _playerWard, maximum = _maximumWard });
        return [WardUpdate()];
    }

    /// <summary>KeywordPopups row 313: "Recovery which Overflows its maximum can be recovered up to 1.5 times that maximum."</summary>
    public const double OverflowFactor = 1.5;

    // How far recovery fills the ward ("Runic Ward recovery can Overflow maximum Runic Ward").
    private int WardCap(double now, bool overflows = false) => _maximumWard > 0 && (overflows || S(CombatStatsLocked(now), "ward_can_overcap") != 0) ? (int)(_maximumWard * OverflowFactor) : _maximumWard;

    // What comes back: whole points, the fractions kept.
    private IEnumerable<byte[]> RecoverWard(double amount, double now, [System.Runtime.CompilerServices.CallerMemberName] string cause = "", bool overflows = false)
    {
        if (amount <= 0 || _playerLife <= 0 || WardCap(now, overflows) is var cap && _playerWard >= cap || S(CombatStatsLocked(now), "cannot_recover_ward") != 0) return [];
        double kept = _wardFraction + amount;
        int give = (int)Math.Floor(kept + 1e-9), before = _playerWard;
        _wardFraction = kept - give;
        if (give <= 0) return [];
        _playerWard = Math.Min(cap, _playerWard + give);
        if (_playerWard == cap) _wardFraction = 0;
        measure?.Emit("pool", now, null, PlayerId, new { pool = "ward", cause, before, after = _playerWard, maximum = _maximumWard });
        return [WardUpdate()];
    }

    /// <summary>The regeneration a minute, by the client's total_ward_recovery_per_minute_from_regeneration (0x142657f80): (the
    /// maximum × (the constant + base_ward_regeneration_per_minute_%) + the flat) × (1 + the increases) × (2 when doubled), to nearest.</summary>
    internal int WardPerMinute(double now)
    {
        if (_maximumWard <= 0) return 0;
        var s = CombatStatsLocked(now);
        if (S(s, "cannot_recover_ward") != 0) return 0;
        double value = (_maximumWard * (BaseWardRegenerationPercentPerMinute + S(s, "base_ward_regeneration_per_minute_%")) / 100.0 + S(s, "base_ward_regeneration_per_minute"))
            * Math.Max(0, 1 + S(s, "ward_regeneration_rate_+%") / 100.0) * (S(s, "ward_regeneration_rate_is_doubled") != 0 ? 2 : 1);
        if (S(s, "recover_ward_as_well_as_mana_from_mana_regeneration") != 0) value += 60.0 * _maximumMana * ManaRegenPerSecond * ManaRegenFactor(now);
        return (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    // "1% increased Energy Shield Recharge Rate per {0} maximum Runic Ward": the value is the divisor, whole steps.
    private int RechargePerWard(Dictionary<string, int> s) => S(s, "energy_shield_recharge_rate_+%_per_X_maximum_ward") is > 0 and var per ? _maximumWard / per : 0;

    private IEnumerable<byte[]> WardTick(double now)
    {
        double from = double.IsNaN(_wardFrom) ? now : _wardFrom;
        _wardFrom = now;
        double seconds = Math.Max(0, now - from);
        return
        [
            .. _playerWard >= WardCap(now) ? [] : RecoverWard(seconds * WardPerMinute(now) / 60.0, now),
            .. GuardOfWardTick(now), .. LifeLostWithoutWard(seconds, now),
        ];
    }

    private double _nextWardGuard = double.NaN, _wardlessLoss;

    // "Every 4 seconds, gain Guard equal to {0}% of maximum Runic Ward for 2 seconds". Ours: the first comes four seconds after the
    // stat does.
    private IEnumerable<byte[]> GuardOfWardTick(double now)
    {
        int share = S(CombatStatsLocked(now), "gain_guard_%_of_max_ward_for_2s_every_4s");
        if (share <= 0) { _nextWardGuard = double.NaN; return []; }
        if (double.IsNaN(_nextWardGuard)) _nextWardGuard = now + 4;
        if (now < _nextWardGuard || _playerLife <= 0) return [];
        _nextWardGuard = Math.Max(_nextWardGuard + 4, now);
        return GainGuard((int)(_maximumWard * (long)share / 100), 2, now);
    }

    // Uhtred's Chalice: "Lose {0}% Life per second while you have no Runic Ward during Effect" (the value is a minute's). Of the
    // maximum, as the life regeneration's percent a minute is. Ours: it leaves the last point, as Berserk's loss does.
    private IEnumerable<byte[]> LifeLostWithoutWard(double seconds, double now)
    {
        int perMinute = _playerWard > 0 || _playerLife <= 1 || LifeHeld || InScene(now) ? 0 : _recoveries.Where(r => r.Start is not null).Sum(r => r.WardlessLifeLoss);
        if (perMinute <= 0) { _wardlessLoss = 0; return []; }
        _wardlessLoss += seconds * _maximumLife * perMinute / 6000.0;
        int lost = Math.Min((int)_wardlessLoss, _playerLife - 1);
        if (lost <= 0) return [];
        _wardlessLoss -= lost;
        _playerLife -= lost;
        LostLife(lost);
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "no ward", before = _playerLife + lost, after = _playerLife, maximum = _maximumLife, lost });
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
    }

    // Olroth's Resolve, when a flask's effect has ended: "Lose {0}% of current Runic Ward when Effect ends to gain {1}% of that amount
    // as Guard for {2} seconds".
    private IEnumerable<byte[]> WardWhenFlaskEnds(Recovery r, double now)
    {
        if (r.WardLostAtEnd <= 0 || _playerLife <= 0 || (int)(_playerWard * (long)r.WardLostAtEnd / 100) is not (> 0 and var lost)) return [];
        _playerWard -= lost;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "ward", cause = "flask end", before = _playerWard + lost, after = _playerWard, maximum = _maximumWard, lost });
        return [WardUpdate(), .. GainGuard((int)(lost * (long)r.GuardOfLostWard / 100), r.GuardSeconds, now)];
    }
}
