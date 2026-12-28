using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private static double SelfDuration(int modifier) => Math.Max(0, 1 + modifier / 100d);

    // Integrate each hit separately over eight seconds, including any final
    // fraction between ticks. Recovery that exceeds a full pool is lost.
    private readonly record struct Recoup(double Life, double Mana, double Last, double End, double Shield = 0);
    private double _recoupShieldFraction;
    private double _lastLandedHit = double.NegativeInfinity;
    private int _dotManaRemainder;

    // Spend only what remained after ES. This is damage, not a skill cost:
    // mana spent taking damage leaves skill payment counters alone.
    private int DamageToMana(int afterShield, double now, bool overTime)
    {
        if (!CombatRules || afterShield <= 0) return 0;
        int share = Math.Clamp(S(CombatStatsLocked(now), "base_damage_removed_from_mana_before_life_%"), 0, 100);
        if (share == 0 || _playerMana == 0) { _dotManaRemainder = 0; return 0; }
        long scaled = (long)afterShield * share + (overTime ? _dotManaRemainder : 0);
        if (overTime) _dotManaRemainder = (int)(scaled % 100);
        int spent = Math.Min(_playerMana, (int)(scaled / 100));
        if (spent == 0) return 0;
        _playerMana -= spent;
        measure?.Emit("pool", now, null, PlayerId, new { pool = "mana", cause = "damage", before = _playerMana + spent,
            after = _playerMana, maximum = _maximumMana });
        return spent;
    }
    private readonly List<Recoup> _recoup = [];

    private void StartRecoup(double life, double mana, double now)
    {
        if (life <= 0 && mana <= 0) return;
        var stats = CombatStatsLocked(now);
        int speed = S(stats, "recoup_speed_+%");
        if (Roll(S(stats, "chance_%_for_life_mana_recoup_speed_+%_from_stat")))
            speed += S(stats, "life_mana_recoup_speed_+%_from_chance");
        if (speed <= -100) return;
        double seconds = 800d / (100 + speed);
        double shield = S(stats, "life_recoup_also_applies_to_energy_shield") != 0 ? life : 0;
        _recoup.Add(new(life / seconds, mana / seconds, now, now + seconds, shield / seconds));
    }

    private void RecoupHit(int damage, double now)
    {
        if (damage <= 0) return;
        _lastLandedHit = now;
        var stats = CombatStatsLocked(now);
        // The stat name still mentions the old four-second duration. Both
        // life and mana recoup use the PoE2 eight-second base.
        int life = S(stats, "damage_taken_goes_to_life_over_4_seconds_%");
        int mana = S(stats, "damage_taken_goes_to_mana_%");
        StartRecoup(damage * (life / 100d), damage * (mana / 100d), now);
    }

    private IEnumerable<byte[]> RecoupTick(double now)
    {
        if (_playerLife == 0) { _recoup.Clear(); _recoupShieldFraction = 0; }
        double life = 0, mana = 0, shield = 0;
        for (int i = _recoup.Count - 1; i >= 0; i--)
        {
            var r = _recoup[i];
            if (now <= r.Last) continue;
            double elapsed = Math.Min(now, r.End) - r.Last;
            life += r.Life * elapsed;
            mana += r.Mana * elapsed;
            shield += r.Shield * elapsed;
            if (now >= r.End) _recoup.RemoveAt(i);
            else _recoup[i] = r with { Last = now };
        }
        if (life > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life)) yield return m;
        if (mana > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
        if (_playerEnergyShield >= _maximumEnergyShield) _recoupShieldFraction = 0;
        else if (shield > 0)
        {
            _recoupShieldFraction += shield;
            int gain = (int)Math.Floor(_recoupShieldFraction + 1e-9);
            if (gain <= 0) yield break;
            _recoupShieldFraction -= gain;
            _playerEnergyShield = Math.Min(_maximumEnergyShield, _playerEnergyShield + gain);
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        }
    }
}
