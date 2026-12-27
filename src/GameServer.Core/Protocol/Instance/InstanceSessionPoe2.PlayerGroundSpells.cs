namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private sealed record PlayerCircle(SkillCastPoe2 Cast, (int X, int Y) At, double Radius, double Until)
    {
        public int Stages = 1;
        public double NextStage;
        public long Spent;
        public bool Inside((int X, int Y) cell, double now) => now < Until && Distance(cell, At) <= Radius;
    }

    private PlayerCircle? _sigil;
    private readonly List<PlayerCircle> _consecrations = [];

    private IEnumerable<byte[]> PlacePlayerCircle(SkillCastPoe2 cast)
    {
        if (cast.Gem is null || cast.Effect is null) return [];
        double radius = cast.RadiusCells();
        double duration = cast.DurationSeconds() * (cast.ResolvedSupports?.DurationMultiplier ?? 1);
        if (duration <= 0 || radius <= 0) return [];
        bool weapon = cast.SkillId == Poe2StartingSkills.WeaponGrantedSkillId;
        var item = weapon ? MainHandInventory.Items.FirstOrDefault()?.Item : null;
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0 || weapon && (item is null || !ReferenceEquals(MainHandInventory.Items.FirstOrDefault()?.Item, item))) return [];
            var at = Walk.Cell(now);
            var circle = new PlayerCircle(cast, at, radius, now + duration);
            if (cast.Effect.Id != "StaffConsecratePlayer")
            {
                _sigil = circle;
                return RefreshRestoration(now);
            }
            _consecrations.RemoveAll(c => c.Until <= now);
            if (_consecrations.Count >= 8) _consecrations.RemoveAt(0);
            _consecrations.Add(circle);
            return AddGround(new("Consecration", 0, at, radius, duration, false, Key: "StaffConsecratePlayer"), now);
        });
        return [];
    }

    // Only skill mana actually paid while standing in the circle can advance it.
    private bool SigilPayment(int mana, double now)
    {
        if (_sigil is not { } s || mana <= 0 || _maximumMana <= 0 || now < s.NextStage ||
            !s.Inside(Walk.Cell(now), now) || s.Stages >= s.Cast.Stat("circle_of_power_max_stages")) return false;
        long cost = (long)s.Cast.Stat("base_circle_of_power_mana_%_spend_per_upgrade") * _maximumMana;
        if (cost <= 0) return false;
        s.Spent += mana;
        if (100L * s.Spent < cost) return false;
        s.Spent = 0;
        s.Stages++;
        s.NextStage = now + s.Cast.Stat("circle_of_power_minimum_time_between_stage_increases_ms", fallback: 1000) / 1000d;
        return true;
    }

    private int SigilStat(string id, double now) =>
        _sigil is { } s && s.Inside(Walk.Cell(now), now) ? s.Stages * s.Cast.Stat(id) : 0;

    // Keep the unmodified pool separate from the sheet. The player object may supply
    // a different starting value. Never invert a rounded percentage on exit or re-entry.
    private int _restorationPercent, _restorationBonus;
    private int UnboostedShield => _maximumEnergyShield - _restorationBonus;

    private int RestoredShield(int basis) =>
        (int)Math.Min(int.MaxValue, basis * (100L + _restorationPercent) / 100);

    private IReadOnlyList<byte[]> RefreshRestoration(double now)
    {
        int percent = Math.Max(0, SigilStat("sacred_ground_armour_evasion_energy_shield_+%_final_per_stage", now));
        if (_sigil?.Until <= now) _sigil = null;
        if (percent == _restorationPercent) return [];
        _restorationPercent = percent;
        int basis = UnboostedShield, previous = _maximumEnergyShield;
        _maximumEnergyShield = RestoredShield(basis);
        _restorationBonus = _maximumEnergyShield - basis;
        if (previous == _maximumEnergyShield && !CombatRules) return [];
        // A larger capacity does not heal. Only remove excess when the cap falls,
        // preserving an existing overcharge from Meditate.
        if (_maximumEnergyShield < previous && _playerEnergyShield > _maximumEnergyShield)
            _playerEnergyShield = _maximumEnergyShield + Math.Max(0, _playerEnergyShield - previous);
        var stats = new Dictionary<uint, int>();
        foreach (var (key, value) in _player.Stats ?? []) stats[key] = value;
        if (CombatRules && Poe2Build.Is100)
        {
            var sheet = CurrentSheet();
            foreach (var (key, value) in sheet.Stats) stats[key] = value;
        }
        stats[Poe2CharacterStats.MaximumEnergyShield] = _maximumEnergyShield;
        _player = _player with { Stats = [.. stats.Select(p => (p.Key, p.Value))] };
        return [.. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, SprintStats(_sprinting)),
            InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)];
    }

    private double RestorationDefence(double now) =>
        1 + SigilStat("sacred_ground_armour_evasion_energy_shield_+%_final_per_stage", now) / 100d;

    // Overlapping consecrations use the strongest local effect, not the sum of their rolls.
    private double ConsecrationEffect(double now)
    {
        double best = 0;
        foreach (var circle in _consecrations)
            if (circle.Inside(Walk.Cell(now), now))
                best = Math.Max(best, 1 + circle.Cast.Stat("consecrated_ground_effect_+%") / 100d);
        return best;
    }
}
