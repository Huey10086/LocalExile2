using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Toxic Growth: "Fire a rain of Toxic Pustules into the air. The Pustules deal damage on impact, then Detonate after a delay. They can also
/// be Poisoned, causing them to Detonate faster and more violently." How one grows is the client's own (0x141e01f20, 0x141e02210, 0x141e02370):
/// its clock runs at 1 and one hundredth more for each toxic_pustule_duration_expires_1%_faster_per_x_poison_millidamage_taken it has taken;
/// the damage taken counts up to toxic_pustule_poison_damage_taken_for_max_damage_and_area_bonus, and its burst's base radius grows by that
/// share of toxic_pustule_max_additional_burst_base_radius_+ in whole units.
/// <para>Inferred: that its damage grows by the same share of toxic_pustule_max_burst_damage_+%_final_from_stored_poison, that one over the
/// limit goes without a burst, that a pustule has the strongest poisons as an enemy has, and that Toxic Growth does not poison its own.
/// One attached to an enemy takes what that enemy takes from poison ("Damage the enemy takes from Poison while the Pustule is attached").
/// Overgrown ones come from Toxic Domain (InstanceSessionPoe2.ToxicDomain.cs) and as every plant (InstanceSessionPoe2.Thunderstorm.cs). Not here: poison from a spell, a minion or an arrow that only flies through one.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ToxicGrowth = "ToxicGrowthPlayer", PustuleObject = "Metadata/MiscellaneousObjects/PoisonbloomArrow/Poisonbloom";

    private sealed class Pustule(AttackUse use, (int X, int Y) cell, double now) : Poisonable(use, cell)
    {
        public double Clock, Speed = 1, Stored, Last = now;

        // The monster it is attached to (Toxic Domain), and whether it was planted in a Toxic Bloom.
        public int? On { get; init; }
        public bool Overgrown { get; set; }

        // The set of its burst: Toxic Growth's own impact is the first; the pustules that something triggers have but the one.
        public int Burst => On is null && Use.Gem.Effect.Sets?.Count > 1 ? 1 : 0;
    }

    // An object of a skill that can be poisoned as an enemy is: a pustule, Vine Arrow's plant.
    private abstract class Poisonable(AttackUse use, (int X, int Y) cell)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; set; } = cell;
        public uint Id { get; init; }
        public List<(double PerSecond, double Until, int Limit)> Poisons = [];

        // The damage a second of the poisons that count.
        public double Rate(double at)
        {
            var on = Poisons.Where(p => at < p.Until).ToList();
            return on.Count == 0 ? 0 : on.Select(p => p.PerSecond).OrderDescending().Take(on.Max(p => p.Limit)).Sum();
        }
    }

    private const string OvergrownRate = "pustules_grow_as_though_taking_X_additional_poison_damage_per_minute_when_overgrown";

    private readonly List<Pustule> _pustules = [];

    /// <summary>The pustules, with the poison damage each has taken.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Stored)> Pustules { get { lock (_lock) return [.. _pustules.Select(p => (p.Cell, p.Stored))]; } }

    private void GrowPustule(AttackUse use, (int X, int Y) cell, double now)
    {
        var own = _pustules.Where(p => p.On is null && p.Use.SkillId == use.SkillId).ToList();
        foreach (var old in own.Take(own.Count - Math.Max(1, use.Value(0, "number_of_poisonbloom_arrow_bloom_allowed")) + 1)) DropPustule(old);
        bool grown = _inBloom || use.Overgrown || Overgrows(cell, now);
        _pustules.Add(new(use, cell, now) { Id = PlaceSkillObject(PustuleObject, cell, now, owner: PlayerId), Overgrown = grown });
        if (grown) _stormMessages.AddRange(PlantOvergrew(use.SkillId, cell, now));
    }

    private void DropPustule(Pustule pustule)
    {
        _pustules.Remove(pustule);
        if (pustule.Id != 0) _stormMessages.Add(RemoveWorldObject(pustule.Id));
    }

    private IEnumerable<byte[]> PustuleTick(double now)
    {
        foreach (var p in _pustules.ToList())
        {
            double dt = now - p.Last;
            if (dt <= 0) continue;
            if (p.On is int on && MonsterAlive(on)) p.Cell = MonsterCell(on, now);
            int most = p.Use.Value(0, "toxic_pustule_poison_damage_taken_for_max_damage_and_area_bonus"), faster = p.Use.Value(0, "toxic_pustule_duration_expires_1%_faster_per_x_poison_millidamage_taken");
            double from = p.Last, poison = p.On is int held && MonsterAlive(held)
                ? _spellDots.Where(d => d.Monster == held && from < d.Until && IsPoisonKey(d.Key)).Sum(d => d.PerSecond * DotTaken(d, now)) : p.Rate(from);
            double taken = (poison + (p.Overgrown ? p.Use.Value(0, OvergrownRate) / 60.0 : 0)) * dt;
            p.Last = now;
            if (faster > 0) p.Speed += taken * 10 / faster;
            if ((int)p.Stored < most) p.Stored += taken;
            p.Clock += p.Speed * dt;
            if (p.Clock < p.Use.Value(0, "base_skill_detonation_time") / 1000.0) continue;
            DropPustule(p);
            if (p.On is int bare && MonsterAlive(bare)) foreach (var m in RemoveBuff(MonsterId(bare), AttachedPustuleBuff)) yield return m;
            int stored = Math.Min(most, (int)p.Stored), added = most <= 0 ? 0 : p.Use.Value(0, "toxic_pustule_max_additional_burst_base_radius_+") * stored / most;
            double share = most <= 0 ? 0 : (double)stored / most;
            var use = Weaker(p.Use, 1 + share * p.Use.Value(0, "toxic_pustule_max_burst_damage_+%_final_from_stored_poison") / 100.0);
            double radius = AreaCells(use.Value(p.Burst, "active_skill_base_area_of_effect_radius") + added) * use.Modifiers.RadiusMultiplier;
            foreach (var m in AttackArea(use, p.Burst, p.Cell, radius, now)) yield return m;
        }
    }

    // A hit, or a cloud that poisons without one (`cloud`: how long its poison lasts, null as ever), covers these cells.
    private void PoisonPustules(AttackUse? use, int set, Func<(int X, int Y), bool> covers, double now, bool cloud = false, double? seconds = null, bool gas = false, double more = 1)
    {
        if (_pustules.Count + _vinePlants.Count == 0 || use is null) return;
        int Stat(string s) => use.Value(set, s);
        bool Flag(string f) => use.Has(set, f);
        var (min, max) = use.Damage(set);
        foreach (var p in _pustules.Concat<Poisonable>(_vinePlants).Where(p => p is not Pustule { On: int on } || !MonsterAlive(on)).Where(p => p.Use.Gem.Effect.Id != use.Gem.Effect.Id && covers(p.Cell)))
        {
            if (!cloud && !Rolled(PoisonChance(Stat, Flag, use.Modifiers, attack: true, now) / 100)) continue;
            int roll = AilmentRandom.Next(min, Math.Max(min, max) + 1);
            var types = AttackDamageTypes(use, set, roll, RollShare(roll, min, max));
            if (types.Physical + types.Chaos <= 0) continue;
            var (perSecond, until, limit, _) = PoisonOf(Stat, Flag, use.Modifiers, (types.Physical + types.Chaos) * more, seconds, now, critical: false, gas);
            p.Poisons.RemoveAll(x => now >= x.Until);
            p.Poisons.Add((perSecond, until, limit));
        }
    }
}
