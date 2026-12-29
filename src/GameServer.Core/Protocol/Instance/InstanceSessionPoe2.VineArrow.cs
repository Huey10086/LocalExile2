namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Vine Arrow: "Fire an arrow into the air that lands after a short delay, damaging enemies and causing a plant to spring up at the impact
/// location. The plant sprouts vines that latch onto nearby enemies, Slowing their movement speed and dealing Chaos damage over time. The
/// plant can be Poisoned, causing it to deal more damage." The debuff is the client's vine_arrow_vine_debuff: its chaos damage a minute and
/// its movement speed; one at a time on an enemy (its merge mode), the strongest.
/// <para>Inferred: that a vine latches on within the plant's radius and lets go beyond its secondary radius, and that a poisoned plant deals the
/// damage a second of its poisons, changed by poison_vine_arrow_vine_stored_poison_damage_+%_final, beside its own.
/// An overgrown plant (InstanceSessionPoe2.Thunderstorm.cs) has plant_skill_damage_+%_final_when_wet for all its damage over time and
/// vine_arrow_area_of_effect_+%_final_when_wet for both areas.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VineArrow = "VineArrowPlayer", VineObject = "Metadata/MiscellaneousObjects/PoisonbloomArrow/VineArrowBloom", VineBuff = "vine_arrow_vine_debuff";
    private const int Vines = 1;

    internal sealed class VinePlant(AttackUse use, (int X, int Y) cell, double until) : Poisonable(use, cell)
    {
        public double Until = until;
        public override bool PoisonsStack => true;
        public bool Overgrown;
        public HashSet<int> Holds { get; } = [];
    }

    internal readonly List<VinePlant> _vinePlants = [];
    private readonly Dictionary<int, (int PerMinute, int Slow)> _vined = [];

    /// <summary>Vine Arrow's plants, with the enemies their vines hold.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Until, IReadOnlyList<int> Holds)> VinePlants
    {
        get { lock (_lock) return [.. _vinePlants.Select(p => (p.Cell, p.Until, (IReadOnlyList<int>)[.. p.Holds]))]; }
    }

    /// <summary>The share of its movement speed an enemy held by vines keeps.</summary>
    public double MonsterInVines(int i, double now) => _vined.TryGetValue(i, out var on) ? Math.Max(0, 1 + on.Slow / 100.0 * MonsterSlowShare(i)) : 1;

    private void GrowVines(AttackUse use, (int X, int Y) cell, double now)
    {
        var own = _vinePlants.Where(p => p.Use.SkillId == use.SkillId).ToList();
        foreach (var old in own.Take(own.Count - Math.Max(1, use.Value(0, "number_of_vine_arrow_pod_allowed")) + 1)) DropVines(old);
        bool grown = use.Overgrown || Overgrows(cell, now);
        _vinePlants.Add(new(use, cell, now + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier)
            { Id = PlaceSkillObject(VineObject, cell, now, owner: PlayerId), Overgrown = grown });
        if (grown) _stormMessages.AddRange(PlantOvergrew(use.SkillId, cell, now));
    }

    private void DropVines(VinePlant plant)
    {
        _vinePlants.Remove(plant);
        if (plant.Id != 0) _stormMessages.Add(RemoveWorldObject(plant.Id));
    }

    private IEnumerable<byte[]> VineTick(double now)
    {
        if (_vinePlants.Count == 0 && _vined.Count == 0) return [];
        foreach (var gone in _vinePlants.Where(p => now >= p.Until).ToList()) DropVines(gone);
        var strongest = new Dictionary<int, (double PerSecond, int Slow, uint Skill)>();
        foreach (var p in _vinePlants)
        {
            double Overgrown(string stat) => p.Overgrown ? 1 + p.Use.Value(0, stat) / 100.0 : 1;
            double wide = p.Use.Modifiers.RadiusMultiplier * Math.Sqrt(Overgrown("vine_arrow_area_of_effect_+%_final_when_wet")), near = AreaCells(p.Use.Value(Vines, "active_skill_base_area_of_effect_radius")) * wide,
                far = AreaCells(p.Use.Value(Vines, "active_skill_base_secondary_area_of_effect_radius")) * wide;
            var stats = CombatStatsLocked(now);
            double perSecond = (p.Use.Combat?.Sets?.FirstOrDefault(s => s.Set == Vines)?.Dot.GetValueOrDefault("chaos") ?? 0) / 60.0
                * (1 + (S(stats, "damage_+%") + S(stats, "chaos_damage_+%") + S(stats, "damage_over_time_+%")) / 100.0)
                + p.Rate(now) * Math.Max(0, 1 + p.Use.Value(Vines, "poison_vine_arrow_vine_stored_poison_damage_+%_final") / 100.0);
            perSecond *= Overgrown("plant_skill_damage_+%_final_when_wet");
            int slow = (int)Math.Round(p.Use.Value(Vines, "active_skill_base_slow_debuff_movement_speed_+%_final") * SlowMagnitude(p.Use));
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, p.Cell, p.Holds.Contains(i) ? far : near, now)) { p.Holds.Remove(i); continue; }
                if (p.Holds.Add(i)) Provoke(i);
                if (!strongest.TryGetValue(i, out var held) || perSecond > held.PerSecond) strongest[i] = (perSecond, slow, p.Use.SkillId);
            }
        }
        var sent = new List<byte[]>();
        foreach (int i in _vined.Keys.Where(i => !strongest.ContainsKey(i)).ToList())
        {
            _vined.Remove(i);
            EndVineDot(i, now);
            sent.AddRange(HideBuff(MonsterId(i), VineBuff, now));
        }
        foreach (var (i, held) in strongest)
        {
            var values = ((int)Math.Round(held.PerSecond * 60), held.Slow);
            // Renewed before it runs out, so that it holds as long as the vines do.
            if (_spellDots.FirstOrDefault(d => d.Monster == i && d.Key == VineDot) is not { } on || on.Until < now + VineSeconds / 2 || Math.Abs(on.PerSecond - held.PerSecond) > 1e-6)
            {
                EndVineDot(i, now);   // a weaker one takes the place of a stronger one that ended
                sent.AddRange(SpellAddDot(i, VineDot, held.PerSecond, now + VineSeconds, now));
            }
            if (_vined.TryGetValue(i, out var was) && was == values && HasBuff(MonsterId(i), VineBuff, now + VineSeconds / 2)) continue;
            _vined[i] = values;
            sent.AddRange(ApplyBuff(MonsterId(i), VineBuff, VineSeconds, now, held.Skill, values: [values.Item1, values.Slow]));
        }
        return sent;
    }

    private const string VineDot = "vine_arrow:Chaos";

    // Its damage up to now is still paid with the next tick.
    private void EndVineDot(int i, double now)
    {
        SettleDots(i, VineDot, now);
        foreach (var d in _spellDots.Where(d => d.Monster == i && d.Key == VineDot)) (d.PerSecond, d.Until) = (0, Math.Min(d.Until, now));
    }

    // How long a vine's debuff is given at a time (seconds, ours: it is taken off when the vine lets go).
    private const double VineSeconds = 2;
}
