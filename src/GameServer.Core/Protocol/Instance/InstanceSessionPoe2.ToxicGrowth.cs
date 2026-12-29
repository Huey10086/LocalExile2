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
/// Overgrown ones come from Toxic Domain (InstanceSessionPoe2.ToxicDomain.cs) and as every plant (InstanceSessionPoe2.Thunderstorm.cs).</para>
/// <para>Its object (Poisonbloom.ot) is always an enemy, one cell in size, and "poisons_on_you_do_not_expire" (0x1423251f4). Nothing in it keeps
/// projectiles from colliding (0x141d0b020 asks for enemy_projectiles_do_not_collide_with_you), so an arrow or a spell's projectile poisons it
/// and ends there unless it pierces or forks; none chains from it (InanimateObject.ot). Vine Arrow's plant has that stat: they fly through it, and
/// "poisons_can_stack_infinitely_on_self". Not here: poison from a minion, whose damage is reckoned against an enemy.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ToxicGrowth = "ToxicGrowthPlayer", PustuleObject = "Metadata/MiscellaneousObjects/PoisonbloomArrow/Poisonbloom";

    internal sealed class Pustule(AttackUse use, (int X, int Y) cell, double now) : Poisonable(use, cell)
    {
        public double Clock, Speed = 1, Stored, Last = now;
        public override bool PoisonsStay => true;

        // The monster it is attached to (Toxic Domain), and whether it was planted in a Toxic Bloom.
        public int? On { get; init; }
        public bool Overgrown { get; set; }

        // The set of its burst: Toxic Growth's own impact is the first; the pustules that something triggers have but the one.
        public int Burst => On is null && Use.Gem.Effect.Sets?.Count > 1 ? 1 : 0;
    }

    // An object of a skill that can be poisoned as an enemy is: a pustule, Vine Arrow's plant.
    internal abstract class Poisonable(AttackUse use, (int X, int Y) cell)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; set; } = cell;
        public uint Id { get; init; }
        public List<(double PerSecond, double Until, int Limit)> Poisons = [];

        // Its object's stats: its poisons never end; all of them count.
        public virtual bool PoisonsStay => false;
        public virtual bool PoisonsStack => false;

        public void Poison(double perSecond, double until, int limit, double now)
        {
            Poisons.RemoveAll(x => now >= x.Until);
            Poisons.Add((perSecond, PoisonsStay ? double.PositiveInfinity : until, PoisonsStack ? int.MaxValue : limit));
        }

        // The damage a second of the poisons that count.
        public double Rate(double at)
        {
            var on = Poisons.Where(p => at < p.Until).ToList();
            return on.Count == 0 ? 0 : on.Select(p => p.PerSecond).OrderDescending().Take(on.Max(p => p.Limit)).Sum();
        }
    }

    private const string OvergrownRate = "pustules_grow_as_though_taking_X_additional_poison_damage_per_minute_when_overgrown";

    internal readonly List<Pustule> _pustules = [];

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
        if (use is null) return;
        PoisonObjects(use, set, PoisonablesFor(use.Gem.Effect.Id, covers), now, cloud, seconds, gas, more);
    }

    // What this skill can poison there: not its own, and none that is attached to an enemy.
    private List<Poisonable> PoisonablesFor(string effect, Func<(int X, int Y), bool> covers) => _pustules.Count + _vinePlants.Count == 0 ? []
        : [.. _pustules.Concat<Poisonable>(_vinePlants).Where(p => p is not Pustule { On: int on } || !MonsterAlive(on)).Where(p => p.Use.Gem.Effect.Id != effect && covers(p.Cell))];

    // The pustule a projectile touches in this cell.
    private Pustule? PustuleMet((int X, int Y) cell, int size, ICollection<object> met) => _pustules.Count == 0 ? null
        : _pustules.FirstOrDefault(p => (p.On is not int on || !MonsterAlive(on)) && !met.Contains(p) && Poe2Projectiles.Touches(cell, size, p.Cell, PustuleSize));

    /// <summary>Poisonbloom.ot's object_size, in cells.</summary>
    public const int PustuleSize = 1;

    private void PoisonObjects(AttackUse use, int set, IEnumerable<Poisonable> objects, double now, bool cloud = false, double? seconds = null, bool gas = false, double more = 1)
    {
        int Stat(string s) => use.Value(set, s);
        bool Flag(string f) => use.Has(set, f);
        var (min, max) = use.Damage(set);
        foreach (var p in objects)
        {
            if (!cloud && !Rolled(PoisonChance(Stat, Flag, use.Modifiers, attack: true, now) / 100)) continue;
            int roll = AilmentRandom.Next(min, Math.Max(min, max) + 1);
            var types = AttackDamageTypes(use, set, roll, RollShare(roll, min, max));
            if (types.Physical + types.Chaos <= 0) continue;
            var (perSecond, until, limit, _) = PoisonOf(Stat, Flag, use.Modifiers, (types.Physical + types.Chaos) * more, seconds, now, critical: false, gas);
            p.Poison(perSecond, until, limit, now);
        }
    }

    // A spell's hit on them, its damage as the ice walls take it (SpellDamageToIce); `damage`: a cloud's, which poisons without a hit.
    private void PoisonObjectsBySpell(SpellCast c, SpellPayload part, IReadOnlyList<Poisonable> objects, double now, double? damage = null)
    {
        if (objects.Count == 0 || c.Cast.Caster is not null) return;
        var mods = ModifiersOf(c.Cast);
        int Stat(string s) => SpellStat(part, s);
        bool Flag(string f) => SpellFlag(part, f);
        var hits = damage is null ? (OffenceCalc ? SpellDamageOf(PlayerOffenceLocked(c.Cast, now, part, 0)) : null) ?? part.Hit : [];
        bool all = S(CombatStatsLocked(now), "all_damage_can_poison") != 0;
        foreach (var p in objects)
        {
            if (damage is null && !Rolled(PoisonChance(Stat, Flag, mods, attack: false, now) / 100)) continue;
            double venom = damage ?? hits.Where(h => all || h.Type is Poe2DamageType.Physical or Poe2DamageType.Chaos).Sum(h => Roll((h.Minimum, h.Maximum)) * c.More);
            if (venom <= 0) continue;
            var (perSecond, until, limit, _) = PoisonOf(Stat, Flag, mods, venom, null, now, critical: false, gas: damage is not null);
            p.Poison(perSecond, until, limit, now);
        }
    }
}
