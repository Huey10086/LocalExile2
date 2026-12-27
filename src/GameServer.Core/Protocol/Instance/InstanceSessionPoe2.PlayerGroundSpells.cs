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
                return [];
            }
            _consecrations.RemoveAll(c => c.Until <= now);
            if (_consecrations.Count >= 8) _consecrations.RemoveAt(0);
            _consecrations.Add(circle);
            return AddGround(new("Consecration", 0, at, radius, duration, false, Key: "StaffConsecratePlayer"), now);
        });
        return [];
    }

    // Only skill mana actually paid while standing in the circle can advance it.
    private void SigilPayment(int mana, double now)
    {
        if (_sigil is not { } s || mana <= 0 || _maximumMana <= 0 || now < s.NextStage ||
            !s.Inside(Walk.Cell(now), now) || s.Stages >= s.Cast.Stat("circle_of_power_max_stages")) return;
        long cost = (long)s.Cast.Stat("base_circle_of_power_mana_%_spend_per_upgrade") * _maximumMana;
        if (cost <= 0) return;
        s.Spent += mana;
        if (100L * s.Spent < cost) return;
        s.Spent = 0;
        s.Stages++;
        s.NextStage = now + s.Cast.Stat("circle_of_power_minimum_time_between_stage_increases_ms", fallback: 1000) / 1000d;
    }

    private int SigilStat(string id, double now) =>
        _sigil is { } s && s.Inside(Walk.Cell(now), now) ? s.Stages * s.Cast.Stat(id) : 0;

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
