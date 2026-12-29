using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Lundara's Gale: "Supported Storm Skills Trigger Gale every {0} second", and "Modifiers to Cooldown Recovery Rate of Supported Skills also
/// apply to Gale Trigger frequency" (0x142795720). Gale "fires multiple twisters over a short time, which move forward erratically, repeatedly
/// Hitting enemies … extra damage of Elements matching Elemental Ground Surfaces they pass over, or which have already boosted the Triggering
/// storm". The client's action (build 27491293):
/// <list type="bullet">
/// <item>the twisters go out to all sides, 360 / their number apart, in an order it rolls (0x141fac380), one every
/// twister_projectiles_nova_randomly_over_x_ms / their number, the first at once (0x141faaea0);</item>
/// <item>one flies at its Projectiles row's 750 (hurricane has Twister's art), in legs of 0.6 to 1.2 seconds, each with 400 to 800 of
/// acceleration to the side, one side after the other (0x141fac9c0);</item>
/// <item>all of them share when a target may be hit again, twister_hit_interval_ms (0x141fab424).</item>
/// </list>
/// Inferred: the first Gale comes one interval after the storm began; the element of the storm is that of the first elemental ground it touched,
/// which only a storm that interacts with such ground takes (Tornado). Ours: which rolls each twister's path is made from, so its bends are the
/// client's kind and not its very ones, and a wall turns it back as a mirror does.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Metadata/Projectiles/Twister's ProjectileSpeed, units a second (the client's hurricane and twister have the same ProjectileArt).</summary>
    public const double GaleTwisterSpeed = 750;
    private const double GaleStep = 1 / 60.0;       // the client looks whom it touches once a frame

    // Which further skill of the gem Gale is (beside Crater, Brambleslam and Stomping Ground).
    private const int GaleSkill = 5;

    /// <summary>A leg of a twister's way: from when, where, how fast and its acceleration (cells and seconds).</summary>
    public readonly record struct TwisterLeg(double From, double Seconds, double X, double Y, double Vx, double Vy, double Ax, double Ay)
    {
        public (double X, double Y) At(double t) => (X + (Vx + Ax * (t - From) / 2) * (t - From), Y + (Vy + Ay * (t - From) / 2) * (t - From));
    }

    /// <summary>The way the client makes for a twister (0x141fac9c0): it goes to one side and back to the other, and on the whole straight on.</summary>
    public static List<TwisterLeg> TwisterWay(Poe2TinyMt rolls, (double X, double Y) from, double angle, double speed, double seconds, double start = 0)
    {
        double ux = Math.Cos(angle), uy = Math.Sin(angle), side = rolls.Range(0, 1) != 0 ? 1 : -1;
        var legs = new List<TwisterLeg>();
        for (double t = 0; t < seconds;)
        {
            side = -side;
            double push = side * rolls.Uniform(400, 800) / UnitsPerCell, lasts = rolls.Uniform(0.6f, 1.2f);
            double ax = -uy * push, ay = ux * push;
            var (x, y) = legs.Count == 0 ? from : legs[^1].At(legs[^1].From + legs[^1].Seconds);
            var (vx, vy) = legs.Count == 0 ? (ux * speed - ax * lasts / 2, uy * speed - ay * lasts / 2)
                : (legs[^1].Vx + legs[^1].Ax * legs[^1].Seconds, legs[^1].Vy + legs[^1].Ay * legs[^1].Seconds);
            legs.Add(new(start + t, lasts, x, y, vx, vy, ax, ay));
            t += lasts;
        }
        return legs;
    }

    internal sealed class GaleTwister(SpellCast spell, SpellPayload part, double radius, List<TwisterLeg> legs, double start, double until, Dictionary<int, double> struck, Poe2TinyMt rolls)
    {
        public SpellCast Spell => spell;
        public SpellPayload Part => part;
        public double Radius => radius;
        public List<TwisterLeg> Legs = legs;
        public double Start = start, Until = until;
        public Dictionary<int, double> Struck => struck;
        public Poe2TinyMt Rolls => rolls;
        public double Last = start;
        public Poe2DamageType? Element;
        public (double X, double Y) At(double t) => (Legs.LastOrDefault(l => l.From <= t) is { Seconds: > 0 } leg ? leg : Legs[0]).At(t);
    }

    private sealed class GaleClock(double next) { public double Next = next; public Poe2DamageType? Element; }

    private readonly Dictionary<object, GaleClock> _galeStorms = [];
    internal readonly List<GaleTwister> _galeTwisters = [];

    /// <summary>The twisters of Lundara's Gale that fly: where they are, and the element they have.</summary>
    public IReadOnlyList<(double X, double Y, Poe2DamageType? Element)> GaleTwisters { get { lock (_lock) return [.. _galeTwisters.Where(t => t.Start <= observationTime).Select(t => { var (x, y) = t.At(observationTime); return (x, y, t.Element); })]; } }

    private IEnumerable<byte[]> GaleTick(double now)
    {
        if (_spellStorms.Count == 0 && _spellGrounds.Count == 0 && _galeStorms.Count == 0 && _galeTwisters.Count == 0) return [];
        var sent = new List<byte[]>();
        var storms = _spellStorms.Select(s => ((object)s, s.SkillId, At: s.Centre(now), Radius: s.Radius(now)))
            .Concat(_spellGrounds.Where(g => g.Storm && now < g.Until && uint.TryParse(g.Key.Split(':')[^1], out _))
                .Select(g => ((object)g, uint.Parse(g.Key.Split(':')[^1]), At: ((int)Math.Round(g.A.X), (int)Math.Round(g.A.Y)), Radius: g.Grown?.Invoke(now) ?? g.Radius))).ToList();
        foreach (var gone in _galeStorms.Keys.Where(k => !storms.Any(s => ReferenceEquals(s.Item1, k))).ToList()) _galeStorms.Remove(gone);
        foreach (var (key, skill, at, radius) in storms)
        {
            var m = GemModifiers(skill);
            if (m.Stat("support_lundaras_gale_base_repeat_interval_ms") is not (> 0 and var ms)) continue;
            int faster = m.Stat("support_lundaras_gale_cooldown_recovery_modifiers_also_apply_to_repeat_interval") != 0 ? m.CooldownRecoveryIncrease + PlayerCooldownRecovery() : 0;
            double each = Math.Max(1, (int)(ms / Math.Max(0.01, (100 + faster) / 100.0) + 0.5)) / 1000.0;
            if (!_galeStorms.TryGetValue(key, out var clock)) _galeStorms[key] = clock = new(now + each);
            if (GemOf(skill)?.Gem.Effect.Is("InteractsWithElementalGround") == true) clock.Element ??= ElementOfGround(at, radius, now);
            for (; now >= clock.Next - 1e-6; clock.Next += each) sent.AddRange(Gale(skill, at, clock.Element, now));
        }
        foreach (var t in _galeTwisters.ToList())
        {
            for (double end = Math.Min(now, t.Until); t.Last < end - 1e-9;)
            {
                double from = t.Last;
                t.Last = Math.Min(end, t.Last + GaleStep);
                var (x, y) = t.At(t.Last);
                (int X, int Y) cell = ((int)Math.Round(x), (int)Math.Round(y));
                if (_walkable?.Invoke(cell.X, cell.Y) == false)
                {
                    TurnBack(t, from);
                    continue;
                }
                t.Element ??= ElementOfGround(cell, t.Radius, t.Last);
                for (int i = 0; i < _monsters.Count; i++)
                {
                    if (!MonsterAlive(i) || t.Struck.TryGetValue(i, out double again) && t.Last < again - 1e-9 || !InArea(i, cell, t.Radius, t.Last)) continue;
                    t.Struck[i] = t.Last + t.Part.Stat("twister_hit_interval_ms") / 1000.0;
                    sent.AddRange(SpellHit(t.Spell, t.Element is { } e ? GainedAs(t.Part, e, t.Part.Stat("twister_gain_%_elemental_damage_of_corresponding_type")) : t.Part, i, cell, t.Last, projectile: true));
                }
            }
            if (now >= t.Until) _galeTwisters.Remove(t);
        }
        return sent;
    }

    private IEnumerable<byte[]> Gale(uint skillId, (int X, int Y) at, Poe2DamageType? element, double now)
    {
        if (_gemTable.Triggered("TriggeredLundarasGalePlayer") is not { } gem || TriggeredSpell(skillId, gem, at, now) is not { } spell || spell.Def.Main is not { } part) return [];
        var m = ModifiersOf(spell.Cast);
        ushort sequence = spell.Cast.Sequence;
        int count = Math.Max(1, part.Stat("base_number_of_projectiles") + m.AdditionalProjectiles);
        double over = part.Stat("twister_projectiles_nova_randomly_over_x_ms") / 1000.0, lasts = part.Stat("base_skill_effect_duration", part.DurationMs) / 1000.0 * m.DurationMultiplier;
        int[] ways = [.. Enumerable.Range(0, count).Select(k => k * (360 / count))];
        var rolls = new Poe2TinyMt(sequence, 0, PlayerId, 0, 0, 0, 0, 0);
        for (int k = 0; k < count; k++)
        {
            int other = k + rolls.Range(0, count - 1 - k);
            (ways[k], ways[other]) = (ways[other], ways[k]);
        }
        var struck = new Dictionary<int, double>();
        for (int k = 0; k < count; k++)
        {
            double start = now + k * over / count;
            var own = new Poe2TinyMt(sequence, (uint)(2 + k), PlayerId, 0, 0, 0, 0, 0);
            var legs = TwisterWay(own, at, ways[k] * Math.PI / 180, GaleTwisterSpeed / UnitsPerCell * SpeedFactor(m), lasts, start);
            _galeTwisters.Add(new(spell, part, SpellRadius(part.Radius, spell), legs, start, start + lasts, struck, own) { Element = element });
        }
        return ShowSupportAction(skillId, gem, GaleSkill, sequence, at);
    }

    private void TurnBack(GaleTwister t, double at)
    {
        var leg = t.Legs.LastOrDefault(l => l.From <= at) is { Seconds: > 0 } flown ? flown : t.Legs[0];
        var (x, y) = leg.At(at);
        double vx = leg.Vx + leg.Ax * (at - leg.From), vy = leg.Vy + leg.Ay * (at - leg.From), by = GaleStep * 2;
        bool Free(double a, double b) => _walkable?.Invoke((int)Math.Round(a), (int)Math.Round(b)) != false;
        bool across = Free(x - vx * by, y + vy * by), along = Free(x + vx * by, y - vy * by);
        if (across || !along) vx = -vx;
        if (!across) vy = -vy;
        double speed = GaleTwisterSpeed / UnitsPerCell * SpeedFactor(ModifiersOf(t.Spell.Cast));
        t.Legs = TwisterWay(t.Rolls, (x, y), Math.Atan2(vy, vx), speed, t.Until - at, at);
    }

    // The element of an elemental ground surface that this area touches.
    private Poe2DamageType? ElementOfGround((int X, int Y) cell, double radius, double now) =>
        _grounds.Where(g => now < g.Ends && Math.Sqrt(Math.Pow(g.Spec.Centre.X - cell.X, 2) + Math.Pow(g.Spec.Centre.Y - cell.Y, 2)) < g.Spec.RadiusCells + radius)
            .Select(g => g.Spec.Type switch { "IgnitedGround" => Poe2DamageType.Fire, "ChilledGround" => Poe2DamageType.Cold, "ShockedGround" => Poe2DamageType.Lightning, _ => (Poe2DamageType?)null })
            .FirstOrDefault(e => e is not null);

    // A part with a share of its damage gained as the element: of all of it, so of what its supports add too.
    private static SpellPayload GainedAs(SpellPayload part, Poe2DamageType element, int percent)
    {
        string stat = $"active_skill_base_all_damage_%_to_gain_as_{element.ToString().ToLowerInvariant()}";
        return part with { Stats = new Dictionary<string, int>(part.Stats) { [stat] = part.Stats.GetValueOrDefault(stat) + percent } };
    }
}
