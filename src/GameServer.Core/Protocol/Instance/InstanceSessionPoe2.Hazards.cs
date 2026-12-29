using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's hazards (KeywordPopups Hazard: "damage or otherwise hinder enemies that get too close, destroying the Hazard in the
/// process"), and what the Infiltrator makes of them:
/// <list type="bullet">
/// <item><b>Dart Traps</b> (Target: The Lord's Labyrinth): "Trigger Dart Traps when one of your Hazards detonate": four darts "in a
/// cross pattern" that maim and poison, by its own cooldown and uses.</item>
/// <item><b>Izaro's Prototype</b>: a totem that "holds your Hazards in stasis, preventing them from being triggered by enemies. It
/// periodically releases a Pulse, triggering and Rearming the Hazards", which then deal izaros_prototype_triggered_hazards_damage_+%_final.</item>
/// <item><b>Leave No Trace</b>: "Non-Persistent Area Fire Skills are Detonators" (0x14282f010) and what a Detonator detonates deals more.</item>
/// </list>
/// Thrown traps (InstanceSessionPoe2.Traps.cs) are hazards too (is_hazard). Inferred: the prototype holds those its Pulse reaches, and
/// their time stands still meanwhile; the cross lies along the grid's axes.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <param name="Use">Null for a spell's, which has <see cref="Bursts"/> instead.</param>
    internal sealed record Hazard((int X, int Y) At, double Until, AttackUse? Use, double Radius)
    {
        /// <summary>The stat set that goes off, over <see cref="Radius"/>.</summary>
        public int Set { get; init; }

        /// <summary>What goes off, with the share of its damage.</summary>
        public Func<Hazard, double, double, IEnumerable<byte[]>>? Bursts { get; init; }

        /// <summary>The skill it is counted with.</summary>
        public string Skill { get; init; } = Use?.Gem.Effect.Id ?? "";

        /// <summary>Until when it deals less, and by how many percent.</summary>
        public double WeakUntil { get; init; }
        public int Weak { get; init; }

        /// <summary>How near an enemy has to come: the area it damages when nothing else is known.</summary>
        public double Reach { get; init; } = Radius;
        public double ArmedAt = double.NegativeInfinity;

        /// <summary>When its skill's contact laid it, for the lab's log; 0 when that is not kept.</summary>
        public double LaidAt { get; set; }

        /// <summary>A plant's (Brambleslam's brambles), which can become overgrown (InstanceSessionPoe2.Thunderstorm.cs): what it deals more then, in percent.</summary>
        public int WetMore { get; init; }
        public bool Overgrown;

        /// <summary>From being set off until it goes off.</summary>
        public double Fuse { get; init; }
        public double Until = Until;

        /// <summary>A skill's own hazard (LayHazard): the arming and the duration, which a rearmed one has again; 0 when it has none.</summary>
        public double Arming { get; init; }
        public double Lasts { get; init; }

        /// <summary>Delayed Reaction: it goes off at the end of its duration, and an enemy sets it off only the moment it is armed.</summary>
        public bool EndsSetOff { get; init; }
        public bool Checked { get; init; }

        /// <summary>The action the client was told of, and its clone of it: the seeds of the rearming.</summary>
        public ushort Sequence { get; init; } = NoActionSequence;
        public byte Index { get; init; }
        public uint Rearmed { get; init; }
        public int Rearm { get; init; }
    }

    // The chance of a hazard to rearm, the player's own in it (Poe2PassiveStats.SkillStats).
    private static int RearmChance(SkillModifiers m) => m.Stat(Poe2PassiveStats.HazardRearm);

    // Whether a hazard that was set off stays (0x141ed1150): surely from 100 % of what is left of the chance, else by the client's
    // own roll of 0 to 99, seeded with the action and how often it has rearmed; each time takes 100 off it.
    private bool Rearms(Hazard h) => h.Rearm > 99
        || h.Rearm > 0 && new Poe2TinyMt(h.Sequence, h.Index, PlayerId, h.Rearmed, 0, 0, 0, 0).Range(0, 99) < h.Rearm;
    internal readonly List<Hazard> _hazards = [];
    private readonly List<byte[]> _hazardMessages = [];
    private double _hazardsTicked;

    /// <summary>Where the player's hazards lie (thrown traps: <see cref="Traps"/>).</summary>
    public IReadOnlyList<(int X, int Y)> Hazards { get { lock (_lock) return [.. _hazards.Select(h => h.At)]; } }

    private IEnumerable<byte[]> HazardTick(double now)
    {
        double passed = Math.Max(0, now - _hazardsTicked);
        _hazardsTicked = now;
        var sent = new List<byte[]>(_hazardMessages);
        _hazardMessages.Clear();
        sent.AddRange(PrototypeTick(now));
        for (int k = _hazards.Count - 1; k >= 0; k--)
        {
            var h = _hazards[k];
            if (InStasis(h.At, now)) { h.Until += passed; continue; }
            bool ends = now >= h.Until, late = h.EndsSetOff && h.Checked;
            if (ends && !h.EndsSetOff) { _hazards.RemoveAt(k); continue; }
            if (now < h.ArmedAt) continue;
            int under = ends || late ? -1 : Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, h.At, h.Reach, now)).FirstOrDefault(-1);
            if (!ends && under < 0)
            {
                if (h.EndsSetOff && !h.Checked) _hazards[k] = h with { Checked = true };
                continue;
            }
            if (Rearms(h))
            {
                double armed = now + h.Fuse + (h.Arming > 0 ? h.Arming : TrapsPoe2.ArmingSeconds /* ours: as long as a trap's */);
                _hazards[k] = h with { Rearm = h.Rearm - 100, Rearmed = h.Rearmed + 1, ArmedAt = armed, Until = h.Lasts > 0 ? armed + h.Lasts : h.Until, Checked = false };
            }
            else _hazards.RemoveAt(k);
            sent.AddRange(SetOff(h, now, under: under));
        }
        return sent;
    }

    private IEnumerable<byte[]> SetOff(Hazard h, double now, double share = 1, int under = -1)
    {
        // For the lab's reading tool: when it was laid and armed, what came how near to set it off (0: nothing did), and when it bursts.
        MonsterTrace?.Invoke(FormattableString.Invariant(
            $"lab-hazard {h.At.X},{h.At.Y} set {now:0.000} bursts {now + h.Fuse:0.000} laid {h.LaidAt:0.000} armed {Math.Max(0, h.ArmedAt):0.000} again {h.Rearmed} under {(under < 0 ? 0 : MonsterId(under))} within {h.Reach + (under < 0 ? 0 : MonsterBody(under).TargetingSize):0.0} of {h.Skill} use {h.Sequence}"));
        _hazardsTriggered.Add(now);
        if (now < h.WeakUntil) share *= Math.Max(0, 100 + h.Weak) / 100.0;
        if (h.Overgrown) share *= 1 + h.WetMore / 100.0;
        ReleaseDarts(h.At, now);
        if (h.Fuse <= 0) return Burst(now);
        Schedule(now + h.Fuse, Burst);
        return [];

        IEnumerable<byte[]> Burst(double t) => h.Bursts is { } bursts ? WithHitConditions(HazardOnly, 0, () => bursts(h, share, t))
            : h.Use is { } use ? AttackArea(share == 1 ? use : Weaker(use, share) with { More = use.More * share }, h.Set, h.At, h.Radius, t) : [];
    }

    // ---- Dart Traps ----

    private const string DartEffect = "ReleaseDartsPlayer";

    // One of the player's hazards went off at the cell.
    private void ReleaseDarts((int X, int Y) cell, double now)
    {
        if (SocketedSkill(DartEffect) is not uint skill || GemOf(skill) is not { } g || AttackCast(skill, now) is not { } cast || !CooldownReady(cast, now)
            || TriggeredUse(skill, g.Gem, now) is not { } use) return;
        StartCooldown(cast with { Start = now, Triggered = true });
        int count = use.Value(0, "base_number_of_projectiles") + use.Modifiers.AdditionalProjectiles;
        var (min, max) = use.Damage(0);
        var together = new VolleyHitsPoe2();
        for (int k = 0; k < count; k++)
        {
            double angle = 2 * Math.PI * k / count;
            var continuation = AttackContinuation(use, new Poe2Gems.Hit(0, 0, 1, 0, 0), now)?.Join(together);
            _skillProjectiles.Add(new SkillProjectile
            {
                X = cell.X, Y = cell.Y, Ux = Math.Cos(angle), Uy = Math.Sin(angle), Release = now, Length = AttackPoe2.RangedAttackRange, FromPlayer = false, Use = use, Set = 0,
                Minimum = min, Maximum = max, CollisionRadius = Poe2Spells.BaseProjectileCollisionRadius, CellsPerSecond = AttackProjectileSpeed(DartEffect) * SpeedFactor(use.Modifiers),
                Continuation = continuation, Hits = continuation?.Hits ?? together.For(use.Has(0, VolleyHitsPoe2.ShotgunFlag)),
            });
        }
        _stormMessages.AddRange(ShowTriggered(skill, g.Gem, cell));
    }

    // ---- Izaro's Prototype ----

    internal const string PrototypeEffect = "IzarosPrototypePlayer";
    private const string PulseEffect = "IzarosPrototypePulsePlayer";
    private readonly Dictionary<uint, double> _prototypePulse = [];   // each one's next Pulse

    private IEnumerable<Minion> Prototypes => _minions.Where(m => _prototypePulse.ContainsKey(m.Id) && m.Life > 0);

    private double PulseReach(uint skill) => _gemTable?.Triggered(PulseEffect) is { Effect.Sets: [var main, ..] }
        ? AreaCells(main.Stats.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * GemModifiers(skill).RadiusMultiplier : 0;

    private double PulseSeconds() => _gemTable?.Triggered(PulseEffect) is { Effect.Sets: [var main, ..] }
        ? RepeatSeconds(main.Stats.ToDictionary(s => s.Key, s => s.Value)) : double.PositiveInfinity;

    private bool InStasis((int X, int Y) cell, double now) => _prototypePulse.Count > 0 && Prototypes.Any(p => now < p.Expires && Distance(cell, MinionCell(p, now)) <= PulseReach(p.SkillId));

    // The totem comes up: it has no attack of its own, only the Pulse.
    private IEnumerable<byte[]> PlacePrototype(uint skillId, (int X, int Y) cell, double now)
    {
        if (_playerLife <= 0 || SkillKind(skillId) is not { Info.Variety: { } variety } kind || SkillMinionType(variety, kind.Combat) is not { } type) return [];
        var m = GemModifiers(skillId);
        var set = kind.Gem.Effect.Sets is [var main, ..] ? main : null;
        double seconds = (set?.Stats.GetValueOrDefault("base_totem_duration") is > 0 and var ms ? ms : DefaultTotemMs) / 1000.0
            * Math.Max(0, 100 + TotemStat(m, "totem_duration_+%") + m.DurationIncrease) / 100.0 * m.DurationMore;
        uint made = 0;
        var sent = SpawnMinion(type with { Attack = null }, cell, seconds, skillId, Math.Max(1, kind.Combat.MinionLimit) * TotemLimitFactor, now,
            t => { (t.TotemRadius, t.TotemRange, t.Supports) = (1, 0, m); made = t.Id; }, totem: true).ToList();
        if (made != 0) _prototypePulse[made] = now + PulseSeconds();
        _totemAt = now;
        return sent;
    }

    private IEnumerable<byte[]> PrototypeTick(double now)
    {
        if (_prototypePulse.Count == 0) return [];
        foreach (uint gone in _prototypePulse.Keys.Where(id => !_minions.Any(m => m.Id == id && m.Life > 0)).ToList()) _prototypePulse.Remove(gone);
        var sent = new List<byte[]>();
        foreach (var p in Prototypes.Where(p => now >= _prototypePulse[p.Id]).ToList())
        {
            _prototypePulse[p.Id] += Math.Max(0.1, PulseSeconds());
            if (_gemTable?.Triggered(PulseEffect) is not { Effect.Sets: [var main, ..] } pulse) continue;
            double share = 1 + main.Stats.GetValueOrDefault("izaros_prototype_triggered_hazards_damage_+%_final") / 100.0, reach = PulseReach(p.SkillId);
            var at = MinionCell(p, now);
            sent.AddRange(ShowTriggered(p.SkillId, pulse, at));
            foreach (var h in _hazards.Where(h => now >= h.ArmedAt && Distance(h.At, at) <= reach).ToList()) sent.AddRange(SetOff(h, now, share));
            foreach (var trap in _traps.Where(t => now >= t.ArmedAt && Distance(t.Cell, at) <= reach).ToList()) sent.AddRange(Detonate(trap, now, share: share));
        }
        return sent;
    }

    // ---- Detonators ----

    /// <summary>skill_is_detonator_skill (0x14282f010): the skill's own type, or with Leave No Trace every area fire skill that does not persist.</summary>
    private bool IsDetonator(Poe2Gems.Gem? gem) => gem is not null && (gem.Is("Detonator")
        || BagStat("non_persistent_area_fire_skills_are_detonators") != 0 && gem.Is("Area") && gem.Is("Fire") && !gem.Is("Persistent"));

    /// <summary>The use as a Detonator set it off: "Skills detonated by Detonators deal {0}% more Damage".</summary>
    private AttackUse ByDetonator(AttackUse use) => BagStat("ascendancy_infiltrator_damage_+%_final_if_detonated_by_detonator") is not 0 and var more
        ? Weaker(use, 1 + more / 100.0) with { More = use.More * (1 + more / 100.0) } : use;
}
