using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Galvanic Field (action TeslaSphere, vtable 0x1438bb090, build 27491293; the skill of the Galvanic Wand): the cast gives its buff
/// (galvanic_field_bonus: "You have more chance to Shock. Shocking an enemy will create an Orb"); the next enemy the player shocks takes it
/// and carries an orb that fires a chaining bolt at every galvanic_field_beam_delay_ms for its duration.
/// <para>From the client: only the server's 0x1fb makes the orb (vtable +0x498, 0x141e489d0: a byte 1 and the monster, or 0 and a cell).
/// The client then fires the bolts itself, by the times and radii of the record's second stat set. A bolt looks for the nearest enemy within
/// the area radius of the orb (0x141e48f90, 0x141e495c0), its own carrier among them; it goes on after 0.1 s to the nearest within the
/// secondary radius of the one struck, but for that one and the one before (0x141e49307), as often as it chains. Both radii are compared
/// with grid cells as they are (0x141e4df90). A new orb past virtual_galvanic_field_maximum_number_of_spheres ends the oldest (0x141e48ba0).
/// 0x30e (0x141715e90) puts an orb without a carrier on a cell.</para>
/// <para>Ours: an orb stays where its carrier died; the orbs end when the player dies.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FieldEffect = "GalvanicFieldBuffPlayer", FieldBuff = "galvanic_field_bonus", FieldLimit = "galvanic_field_maximum_number_of_spheres";

    /// <summary>ActionTypes HASH16 of TeslaSphere, Galvanic Field's action id in the client.</summary>
    public const ushort FieldAction = 16531;

    /// <summary>The seconds between a bolt's strikes (0x141e48e8a).</summary>
    public const double FieldChainSeconds = 0.1;

    private sealed class GalvanicField(SpellCast cast, SpellPayload bolt, int carrier, (int X, int Y) cell, double until, double next)
    {
        public SpellCast Cast => cast;
        public SpellPayload Bolt => bolt;
        public int? Carrier { get; set; } = carrier;
        public (int X, int Y) Cell { get; set; } = cell;
        public double Until { get; set; } = until;
        public double Next { get; set; } = next;
    }

    private SpellCast? _fieldReady;
    private readonly List<GalvanicField> _fields = [];

    /// <summary>The orbs of the player's Galvanic Field: the monster that carries each (null: none any more) and its cell (tests, logs).</summary>
    public IReadOnlyList<(int? Carrier, (int X, int Y) Cell)> GalvanicFields { get { lock (_lock) return [.. _fields.Select(f => (f.Carrier, f.Cell))]; } }

    private IEnumerable<byte[]> FieldUse(SkillCastPoe2 cast)
    {
        if (SpellDefOf(cast) is not { } def) return [];
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);
        var (more, area) = SpellSupports(cast);
        var c = new SpellCast(cast, def, more * DrainedMore(cast.SkillId), area) { Way = WayOf(cast.SkillId) };
        Schedule(cast.Start + PlayerContact(FieldEffect, cast.SkillId, cast.Seconds, SpellRelease), t =>
        {
            if (_playerLife <= 0) return [];
            _fieldReady = c;
            return ApplyBuff(PlayerId, FieldBuff, double.PositiveInfinity, t, cast.SkillId);
        }, cancellable: true);
        return [];
    }

    // "Buff grants {0}% more Chance to Shock".
    private double FieldShockChance(double now) => _hitBy is null && _fieldReady is { } ready && HasBuff(PlayerId, FieldBuff, now)
        ? 1 + ready.Def.First.Stat("galvanic_field_shock_chance_+%_final") / 100.0 : 1;

    // The player has shocked the i-th monster: the buff becomes its orb.
    private IEnumerable<byte[]> FieldOnShock(int i, double now)
    {
        if (_hitBy is not null || _fieldReady is not { } c || c.Def.Main is not { } bolt || !HasBuff(PlayerId, FieldBuff, now)) return [];
        _fieldReady = null;
        var mods = ModifiersOf(c.Cast);
        int limit = Math.Max(1, (bolt.Stat(FieldLimit) + mods.LimitAdded) * (mods.Stat("skill_has_double_limit") != 0 ? 2 : 1));
        while (_fields.Count >= limit) _fields.RemoveAt(0);
        _fields.Add(new(c, bolt, i, MonsterCell(i, now), now + bolt.DurationMs / 1000.0, now + FieldDelay(bolt)));
        return
        [
            .. RemoveBuff(PlayerId, FieldBuff),
            InstanceSkillsPoe2.DetachedAction(PlayerId, FieldAction, c.SkillId, c.Cast.Sequence, InstanceSkillsPoe2.FirstDetachedClone, InstanceSkillsPoe2.FieldData(MonsterId(i))),
        ];
    }

    private static double FieldDelay(SpellPayload bolt) => Math.Max(1, bolt.Stat("base_galvanic_field_beam_delay_ms")) / 1000.0;

    private List<byte[]> FieldTick(double now)
    {
        var sent = new List<byte[]>();
        if (_playerLife <= 0) { _fieldReady = null; _fields.Clear(); return sent; }
        foreach (var f in _fields.ToList())
        {
            if (f.Carrier is int carrier)
            {
                f.Cell = MonsterCell(carrier, now);
                if (!MonsterAlive(carrier))
                {
                    f.Carrier = null;
                    sent.Add(InstanceSkillsPoe2.DetachedActionEvent(PlayerId, FieldAction, f.Cast.SkillId, f.Cast.Cast.Sequence, InstanceSkillsPoe2.FirstDetachedClone,
                        InstanceSkillsPoe2.FieldCell(f.Cell.X, f.Cell.Y)));
                }
            }
            for (; f.Next <= now && f.Next <= f.Until; f.Next += FieldDelay(f.Bolt))
                if (SpellNearest(f.Cell, SkillModifiers.Radius(f.Bolt.Radius, f.Cast.Area), [], now, line: true) is int first) sent.AddRange(FieldStrikes(f, first, f.Carrier, f.Cell, 0, now));
            if (now >= f.Until) _fields.Remove(f);
        }
        return sent;
    }

    // One strike of a bolt that comes from the monster `before` (null: the orb's cell), and its way on.
    private IEnumerable<byte[]> FieldStrikes(GalvanicField f, int i, int? before, (int X, int Y) from, int chained, double now)
    {
        var sent = new List<byte[]>(chained == 0 ? SpellHit(f.Cast, f.Bolt, i, from, now) : WithHitConditions(ChainedStrike, 0, () => SpellHit(f.Cast, f.Bolt, i, from, now)));
        var mods = ModifiersOf(f.Cast.Cast);
        if (chained < ProjectileContinuationPoe2.BeamChains(mods, f.Bolt.Chains))
            Schedule(now + FieldChainSeconds, t =>
            {
                var at = MonsterCell(i, t);
                HashSet<int> not = before is int b ? [i, b] : [i];
                return SpellNearest(at, SkillModifiers.Radius(f.Bolt.SecondaryRadius, f.Cast.Area), not, t, line: true) is int next ? FieldStrikes(f, next, i, at, chained + 1, t) : [];
            });
        return sent;
    }
}
