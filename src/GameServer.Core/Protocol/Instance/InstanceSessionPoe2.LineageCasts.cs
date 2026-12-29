using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Two lineage supports of spells the player casts:
/// <list type="bullet">
/// <item>Solerai's Spite: "Supported Skills … Consume Ignite on Hit to create Solerai's Sun, which spreads the Consumed Ignite and
/// follows enemies". The Sun is Metadata/Monsters/Anomalies/SoleraisSpiteOrb, whose type's base_speed is 10 (cells a second);</item>
/// <item>Trickster's Shard: "Supported Spells Trigger Fragment Self": a Fractured Mimic "suspended in time at the point of casting the
/// Triggering Spell. If you reach the Limit of Fractured Mimics, they will all finish casting their Spells and disappear".</item>
/// </list>
/// Inferred, because no file names them: while the Sun is on cooldown nothing is consumed (as Elemental Discharge); it goes to the
/// nearest enemy that has not had its ignite, else to the nearest; each enemy gets the ignite once, as strong and as long as it was
/// inflicted; the Mimics cast at once when the last of them is made, each at the place its own spell was aimed at.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Solerai's Spite ----

    /// <summary>Its type's base_speed (Pathfinding, SoleraisSpiteOrb.ot), cells a second.</summary>
    public const double SoleraisSunSpeed = 10;

    private const string SoleraisSunObject = "Metadata/Monsters/Anomalies/SoleraisSpiteOrb";

    internal sealed class SolarSun(string burns, double perSecond, double seconds, double radius, double until, MonsterWalk walk)
    {
        public string Burns => burns;
        public double PerSecond => perSecond;
        public double Seconds => seconds;
        public double Radius => radius;
        public double Until = until;
        public MonsterWalk Walk => walk;
        public uint Id;
        public HashSet<int> Had { get; } = [];
    }

    internal readonly List<SolarSun> _suns = [];

    /// <summary>Where Solerai's Suns are now.</summary>
    public IReadOnlyList<(int X, int Y)> SoleraisSuns { get { lock (_lock) return [.. _suns.Select(s => s.Walk.Cell(observationTime))]; } }

    private IEnumerable<byte[]> SoleraisSpite(uint skillId, SkillModifiers m, int i, (int X, int Y) at, double now)
    {
        if (m.Stat("trigger_solerais_spite_orb_on_hit_vs_ignited_enemies") == 0 || !MonsterAlive(i)
            || _spellDots.Where(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until).MaxBy(d => d.PerSecond) is not { } ignite
            || _gemTable.Triggered("SoleraisSpiteOrbPlayer") is not { } gem || TriggeredSpell(skillId, gem, at, now) is not { } spell
            || !TakeBlast(skillId, gem.Effect.Id, spell.Cast.Combat, now)) return [];
        var part = spell.Def.First;
        double until = now + part.Stat("base_skill_effect_duration", part.DurationMs) / 1000.0 * ModifiersOf(spell.Cast).DurationMultiplier;
        var sun = new SolarSun(ignite.Key, ignite.PerSecond, ignite.Seconds > 0 ? ignite.Seconds : ignite.Until - now, SpellRadius(part.Radius, spell), until,
            new MonsterWalk(at.X, at.Y, SoleraisSunSpeed)) { Id = PlaceSkillObject(SoleraisSunObject, at, now, owner: PlayerId) };
        _spellDots.RemoveAll(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite);
        EndFlammability(i);
        List<byte[]> sent = [.. ShowTriggered(skillId, gem, at), .. HideBuff(MonsterId(i), "ignited", now), .. ScavengeShards(now)];
        _suns.Add(sun);
        return sent;
    }

    private IEnumerable<byte[]> SoleraisSunsTick(double now)
    {
        if (_suns.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var sun in _suns.ToList())
        {
            if (now >= sun.Until)
            {
                _suns.Remove(sun);
                if (sun.Id != 0) sent.Add(RemoveWorldObject(sun.Id));
                continue;
            }
            if (sun.Walk.Tick(now) is { } arrived && sun.Id != 0) sent.Add(SendWalk(sun.Id, sun.Walk, arrived, now));
            var at = sun.Walk.Cell(now);
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && !sun.Had.Contains(i) && InArea(i, at, sun.Radius, now) && sun.Had.Add(i))
                    sent.AddRange(SpellAddDot(i, sun.Burns, sun.PerSecond, now + sun.Seconds, now, "ignited"));
            var goal = Enumerable.Range(0, _monsters.Count).Where(MonsterAlive).OrderBy(i => sun.Had.Contains(i)).ThenBy(i => Distance(MonsterCell(i, now), at))
                .Select(i => ((int X, int Y)?)MonsterCell(i, now)).FirstOrDefault();
            if (goal is not { } to || Distance(at, to) < 1) continue;
            var next = _walkable is { } walkable ? GridPath.Next(walkable, at, to, 1, body: 1) : to;
            if (sun.Walk.Go(next, now, MonsterCorrectionSeconds) is { } order && sun.Id != 0) sent.Add(SendWalk(sun.Id, sun.Walk, order, now));
        }
        return sent;
    }

    // ---- Trickster's Shard ----

    // `Lands`: the spell's work, from the mimic to the place it was aimed at.
    internal sealed record Mimic(uint Skill, double Until, Func<double, IEnumerable<byte[]>> Lands);

    internal readonly List<Mimic> _fractured = [];

    /// <summary>The Fractured Mimics that stand.</summary>
    public int FracturedMimics(double now) { lock (_lock) return _fractured.Count(x => now < x.Until); }

    // A supported spell left the player.
    private void FragmentSelf(SpellCast c, SpellPayload main, (int X, int Y) from, (int X, int Y) at, double now)
    {
        var m = ModifiersOf(c.Cast);
        if (m.Stat("support_tricksters_shard_trigger_fractured_self_on_cast") == 0
            || _gemTable.Triggered("TriggeredFracturedSelfPlayer") is not { } gem || TriggeredSpell(c.SkillId, gem, from, now) is not { } self) return;
        var part = self.Def.First;
        double angle = TriggerRandom.NextDouble() * Math.Tau, far = Math.Sqrt(TriggerRandom.NextDouble()) * AreaCells(part.Radius, ModifiersOf(self.Cast).RadiusMultiplier);
        (int X, int Y) stands = (from.X + (int)Math.Round(far * Math.Cos(angle)), from.Y + (int)Math.Round(far * Math.Sin(angle)));
        if (_playerWalkable?.Invoke(stands.X, stands.Y) == false) stands = from;
        _stormMessages.AddRange(ShowTriggered(c.SkillId, gem, stands));
        _fractured.RemoveAll(x => now >= x.Until);
        var weaker = c with { More = c.More * (1 + m.Stat("skill_used_by_fractured_mimic_spell_damage_+%_final") / 100.0), Cast = c.Cast with { From = stands, Aim = (at.X - stands.X, at.Y - stands.Y) } };
        _fractured.Add(new(c.SkillId, now + part.Stat("base_skill_effect_duration", part.DurationMs) / 1000.0 * ModifiersOf(self.Cast).DurationMultiplier,
            t => SpellLands(weaker, main, stands, at, t)));
        if (_fractured.Count(x => x.Skill == c.SkillId) < Math.Max(1, part.Stat("support_tricksters_shard_maximum_active_mimics") + m.LimitAdded)) return;
        foreach (var x in _fractured.Where(x => x.Skill == c.SkillId).ToList())
        {
            _fractured.Remove(x);
            Schedule(now, x.Lands);
        }
    }
}
