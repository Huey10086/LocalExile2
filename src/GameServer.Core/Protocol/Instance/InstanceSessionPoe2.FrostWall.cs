using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Frost Wall (action FrostWallNew, vtable 0x143745fa8, build 27491293): "Create a wall of Ice Crystals which holds back enemies. The
/// Crystals explode if sufficiently damaged, or if pushed hard enough, damaging nearby enemies. Consumes a Lightning Infusion if possible
/// to add another Lightning explosion if destroyed."
/// <para>From the data: the wall's length and the crystals' life by level, their 8 seconds, wall_expand_delay_ms, the explosion's radius,
/// the infused set's own damage and radius; the crystals' type FrostWall.ot over FrostWallBase.ot (object_size 4, blocking).</para>
/// <para>Ours: the client's action lays out no crystals (the server's objects are the wall), so their places are inferred from the old
/// action FrostWall (0x141ced860), which takes one wall_expand_delay_ms per 14 of the length: a crystal in the middle and one more on each
/// side at every step, 7 apart, 5 at 28 and 9 at 56. The length counts grid cells and grows with the area, and Fortress lays the crystals
/// round the aim, both as the client's Flame Wall does (0x141e1d040, 0x141e1d5ae). An explosion breaks no other crystal, and one whose time is up goes without.</para>
/// <para>A crystal dies of any push (FrostWallBase.ot actor_dies_on_push, asked by the client at 0x14222d590). A large monster pushes it
/// (<see cref="Poe2Bodies.PushesIceCrystals"/>; KeywordPopups IceCrystals: "Ice Crystals will block the movement of smaller monsters, while
/// larger monsters will destroy Ice Crystals in their path") and is let through; what breaks in its first half second by "something other than you"
/// deals ice_crystals_damage_+%_final_for_first_500_ms_when_not_killed_by_self. A hit of the player's that knocks back breaks it too; that
/// it must move the crystal by a whole cell, with its pushiness of 40, is ours. "Skills which Consume Freeze will instantly shatter Ice Crystals".</para>
/// <para>Not here: a monster standing where one comes up, Spark and Ball Lightning against them.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FrostWallEffect = "FrostWallPlayer";
    public const string FrostWallObject = "Metadata/MiscellaneousObjects/FrostWall/FrostWall";

    /// <summary>The length of wall per step of its growth (0x141ceda41: the length / 14, whole).</summary>
    public const int FrostWallStep = 14;

    private sealed class IceSegment(SpellCast cast, (int X, int Y) cell, double from, double until, double life)
    {
        public SpellCast Cast => cast;
        public (int X, int Y) Cell => cell;
        public double From => from;
        public double Until => until;
        public double Full { get; } = life;
        public double Left { get; set; } = life;
        public uint Id { get; set; }
    }

    private readonly List<IceSegment> _iceWall = [];
    private bool _iceBursts;

    /// <summary>The crystals of the player's Frost Walls: where, from when until when, and the life left.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double From, double Until, double Left)> FrostWallCrystals
    {
        get { lock (_lock) return [.. _iceWall.Select(o => (o.Cell, o.From, o.Until, o.Left))]; }
    }

    /// <summary>Leaves the crystal at a cell this much life (tests).</summary>
    internal void LeaveFrostWallLife(int x, int y, double life)
    {
        lock (_lock) foreach (var o in _iceWall.Where(o => o.Cell == (x, y))) o.Left = life;
    }

    /// <summary>Breaks the crystal at a cell, as the player's hit or as a monster's push (tests).</summary>
    internal void BreakFrostWallCrystal(int x, int y, bool byOther, double now)
    {
        lock (_lock) if (_iceWall.FirstOrDefault(o => o.Cell == (x, y)) is { } o) _ = StrikeIce(o, double.MaxValue, now, byOther).Count();
    }

    private void PlaceFrostWall(SpellCast c, (int X, int Y) from, double now)
    {
        var def = c.Def;
        var stats = SkillStatBag(c.SkillId);
        double aim = Math.Sqrt((double)c.Aim.X * c.Aim.X + (double)c.Aim.Y * c.Aim.Y);
        (double X, double Y) dir = aim == 0 ? (1, 0) : (c.Aim.X / aim, c.Aim.Y / aim);
        double far = Math.Min(aim, SpellActionRange(def));
        (double X, double Y) centre = (from.X + dir.X * far, from.Y + dir.Y * far);
        int length = (int)((int)(stats.GetValueOrDefault("wall_maximum_length") * Math.Max(0, 100 + ModifiersOf(c.Cast).Stat("wall_maximum_length_+%")) / 100.0) * c.Area);
        int steps = length / FrostWallStep;
        double apart = steps == 0 ? 0 : length / 2.0 / steps, delay = stats.GetValueOrDefault("wall_expand_delay_ms") / 1000.0;
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * ModifiersOf(c.Cast).DurationMultiplier;
        double life = stats.GetValueOrDefault(CrystalLife)
            * (100 + stats.GetValueOrDefault("ice_crystal_maximum_life_+%") + CrystalLifeIncrease(now)) / 100.0
            * (100 + ModifiersOf(c.Cast).Stat("support_glacier_ice_crystal_maximum_life_+%_final")) / 100.0;
        // Fortress: as many crystals to the length, round the aim from the caster's facing on.
        double circle = ModifiersOf(c.Cast).Stat("wall_is_created_in_a_circle_instead") != 0 ? length / (2 * Math.PI) : 0;
        int round = Math.Max(1, 2 * steps);
        if (circle > 0) centre = (from.X + (double)c.Aim.X, from.Y + (double)c.Aim.Y);
        // Ahn's Citadel: as long, but from the aim on, away from the caster (0x141e1d43b); that it runs straight is inferred, as for
        // Flame Wall (InstanceSessionPoe2.Spells.cs, SpellWall).
        bool fissure = circle <= 0 && ModifiersOf(c.Cast).Stat("wall_is_created_along_a_fissure_instead") != 0;
        for (int k = 0; k <= (fissure ? 2 * steps : steps); k++)
            foreach (int side in fissure || k == 0 || circle > 0 && 2 * k == round ? new[] { 1 } : [1, -1])
            {
                double turn = Math.Atan2(dir.Y, dir.X) + side * k * 2 * Math.PI / round;
                (int X, int Y) cell = circle > 0 ? ((int)Math.Round(centre.X + circle * Math.Cos(turn)), (int)Math.Round(centre.Y + circle * Math.Sin(turn)))
                    : fissure ? ((int)Math.Round(centre.X + dir.X * apart * k), (int)Math.Round(centre.Y + dir.Y * apart * k))
                    : ((int)Math.Round(centre.X - dir.Y * apart * k * side), (int)Math.Round(centre.Y + dir.X * apart * k * side));
                if (_walkable?.Invoke(cell.X, cell.Y) == false) continue;
                var segment = new IceSegment(c, cell, now + k * delay, now + seconds, life);
                _iceWall.Add(segment);
                Schedule(segment.From, t =>
                {
                    if (_iceWall.Contains(segment)) segment.Id = PlaceSkillObject(FrostWallObject, cell, t, owner: PlayerId);
                    return [];
                });
            }
    }

    private void FrostWallTick(double now)
    {
        foreach (var o in _iceWall.Where(o => now >= o.Until).ToList())
        {
            _iceWall.Remove(o);
            if (o.Id != 0) _stormMessages.Add(RemoveWorldObject(o.Id));
        }
    }

    // The crystal at a cell (within `reach` of its edge).
    private IceSegment? IceAt((int X, int Y) cell, double reach, double t) =>
        _iceWall.Count == 0 ? null : _iceWall.FirstOrDefault(o => t >= o.From && t < o.Until && Distance(o.Cell, cell) <= CrystalSize + reach);

    // The clock of the last tick: what walks asks for the ground without a time.
    private double _iceClock;
    // The ground without the crystals, for the monsters that break them.
    private Func<int, int, bool>? _openGround;
    private Func<int, int, bool>? WithIceWalls(Func<int, int, bool>? open)
    {
        _openGround = open;
        return open is null ? null : (x, y) => open(x, y) && (_iceWall.Count == 0 || IceAt((x, y), 0, _iceClock) is null);
    }

    // A hit of the player's over an area.
    private List<byte[]> HitIceWall(Func<(int X, int Y), double, bool> covers, Func<double> damage, double now, bool shatters = false,
        Func<(int X, int Y), bool>? pushed = null)
    {
        var sent = new List<byte[]>();
        if (_iceWall.Count == 0 || _iceBursts) return sent;
        foreach (var o in _iceWall.Where(o => now >= o.From && now < o.Until && covers(o.Cell, CrystalSize)).ToList())
            sent.AddRange(StrikeIce(o, shatters || pushed?.Invoke(o.Cell) == true ? double.MaxValue : damage(), now));
        return sent;
    }

    // Whether a hit's knockback of this percent moves a crystal.
    private static bool PushesIce(short? percent) => percent is short p && Poe2Knockback.Cells(p, Poe2Bodies.IceCrystalPushiness) >= 1;

    private bool SpellPushesIce(SpellCast c, SpellPayload part, (int X, int Y) cell, (int X, int Y) from) => _iceWall.Count > 0
        && PushesIce(KnockbackPercent(s => SpellStat(part, s), SpellFlag(part, "global_knockback") || SkillStatBag(c.SkillId).GetValueOrDefault("global_knockback") != 0,
            ModifiersOf(c.Cast), cell, (from.X, from.Y), radius: c.Area));

    private bool AttackPushesIce(AttackUse? use, int set, (int X, int Y) cell, (double X, double Y) from) => use is not null && _iceWall.Count > 0
        && PushesIce(KnockbackPercent(s => use.Value(set, s), use.Has(set, "global_knockback"), use.Modifiers, cell, from, use.KnockbackMore));

    // The attacks that shatter a crystal whatever its life: by the client's flag, or because they consume Freeze.
    private bool ShattersIce(AttackUse? use) => use is not null
        && (ConsumesFreeze(use.SkillId) || use.Has(0, "destroy_frost_wall_segment_on_hit") || use.Own(0, FreezeEater) is not null || Shatters(use, 0));

    // The game's own skill type for it.
    private bool ConsumesFreeze(uint skillId) => _iceWall.Count > 0 && GemOf(skillId)?.Gem.Effect.Is("SkillConsumesFreeze") == true;

    private bool BreaksIce(int i) => Poe2Bodies.PushesIceCrystals(_monsters[i].Variety?.Pushiness ?? 0);

    // The crystals as bodies in the way of a monster that cannot push them.
    private IEnumerable<Poe2Pathfinder.Body> IceBefore(int i, double t) => _iceWall.Count == 0 || BreaksIce(i) ? []
        : _iceWall.Where(o => t >= o.From && t < o.Until).Select(o => new Poe2Pathfinder.Body(o.Cell.X, o.Cell.Y, (int)CrystalSize));

    // The ground a monster's way is looked for on: one that breaks crystals walks at them.
    private Func<int, int, bool> GroundOf(int i, Func<int, int, bool> walkable) => RoundWall(i, _iceWall.Count > 0 && BreaksIce(i) ? _openGround ?? walkable : walkable);

    // The large monsters that walk into a crystal.
    private IEnumerable<byte[]> MonstersBreakIceWall(double now)
    {
        if (_iceWall.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var o in _iceWall.Where(o => now >= o.From && now < o.Until).ToList())
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !BreaksIce(i)) continue;
                var cell = MonsterCell(i, now);
                if (cell == MonsterCell(i, now - 0.1) || !Poe2Bodies.Blocks(cell, MonsterBody(i).Size, new(o.Cell.X, o.Cell.Y, (int)CrystalSize))) continue;
                sent.AddRange(StrikeIce(o, double.MaxValue, now, byOther: true));
                break;
            }
        return sent;
    }

    // A spell's hit on a crystal, which has no resistances.
    private double SpellDamageToIce(SpellCast c, SpellPayload part, double now)
    {
        var hits = (OffenceCalc ? SpellDamageOf(PlayerOffenceLocked(c.Cast, now, part, 0)) : null) ?? part.Hit;
        return hits.Sum(h => Roll((h.Minimum, h.Maximum)) * c.More);
    }

    private IEnumerable<byte[]> StrikeIce(IceSegment o, double damage, double now, bool byOther = false)
    {
        if (damage <= 0 || !_iceWall.Contains(o)) return [];
        o.Left -= damage;
        if (o.Left > 0) return [];
        _iceWall.Remove(o);
        if (o.Id != 0)
        {
            _stormMessages.Add(InstanceCombatPoe2.LifeUpdate(o.Id, 0));
            _removals.Add((now + CrystalShatterSeconds, o.Id));
        }
        var c = o.Cast;
        if (byOther && now < o.From + 0.5)
            c = c with { More = c.More * Math.Max(0, 1 + SkillStatBag(c.SkillId).GetValueOrDefault("ice_crystals_damage_+%_final_for_first_500_ms_when_not_killed_by_self") / 100.0) };
        var sent = new List<byte[]>();
        _iceBursts = true;
        try
        {
            sent.AddRange(SpellHitArea(c, c.Def.Main!, o.Cell, SpellRadius(c.Def.Main!.Radius, c), now));
            if (c.With(InfusionPoe2.Lightning) && PartOf(c, "FrostWallInfusedPlayer") is { } bolt)
                sent.AddRange(SpellHitArea(c, bolt, o.Cell, SpellRadius(bolt.SecondaryRadius, c), now));
        }
        finally { _iceBursts = false; }
        sent.AddRange(CrystalDestroyed(o.Full, now));   // Verglas
        return sent;
    }
}
