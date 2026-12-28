namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// One burning piece of Flame Wall (1.0, build 27491293): SkillArtVariations flame_wall → MiscObjectsArtVariations 9 →
/// MiscObjects 91. The client's action draws only the cast's flash; the fire that stays is these objects. Their type
/// (<c>Firewall.ot</c> over <c>AnomolyBase.ot</c>) starts its animation when it is made (the lightning loop with
/// <c>infused</c>), ends it when its life is 0 and is gone 1.33 s after that.
/// </summary>
/// <param name="Owner">The caster, the state <c>parent_gameobject_id</c>.</param>
/// <param name="Sequence">The cast's action, <c>firewall_action_id</c>.</param>
public sealed record FlameWallPiecePoe2(int GridX, int GridY, uint Owner, ushort Sequence, bool Infused)
{
    public const string TypePath = "Metadata/Monsters/Anomalies/Firewall";

    /// <summary>How long the type's end animation stays (its on_death: Delay( 1.35, { Delete(); } )).</summary>
    public const double EndSeconds = 1.35;

    public byte[] Blob() => new SkillObjectPoe2(TypePath, GridX, GridY)
    {
        States = new Dictionary<string, int>
        {
            ["parent_gameobject_id"] = (int)Owner, ["firewall_action_id"] = Sequence,
            ["firewall_detach_id"] = InstanceSkillsPoe2.FirstDetachedClone, ["infused"] = Infused ? 1 : 0,
        },
    }.Blob();

    /// <summary>
    /// Where the pieces of a wall stand, as the client's action lays them out (0x141e1d040), in the order they come up (from
    /// the middle to both sides, 0x141e1ce30): length / 12 + 3 of them, length / (n + 1) apart across the aim, each up to 3
    /// cells before or behind the line, which bends back to the caster by up to 0.15 of the length at its ends.
    /// </summary>
    /// <param name="length">virtual_wall_maximum_length × the skill's area, whole cells.</param>
    /// <param name="jitter">A roll of 0 to 1 per piece.</param>
    public static IReadOnlyList<(int X, int Y)> Layout((int X, int Y) caster, (int X, int Y) centre, int length, Func<double> jitter)
    {
        // The client rounds each vector to whole cells (0x1401d67a0, 0x1401d6700), so the pieces stand a whole step apart.
        static int Round(double v) => (int)Math.Floor(v + 0.5);
        static (int X, int Y) Times((int X, int Y) v, double by) => (Round(v.X * by), Round(v.Y * by));
        static (int X, int Y) Long((int X, int Y) v, double by) =>
            v == (0, 0) ? v : Times(v, by / Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y));
        int n = length / 12 + 3;
        (int X, int Y) aim = (centre.X - caster.X, centre.Y - caster.Y);
        var bend = Long(aim, length * 0.15);
        var step = Long((-aim.Y, aim.X), (double)length / (n + 1));
        var start = Long(step, -0.5 * length);
        var line = new List<(int X, int Y)>();
        for (int i = 1; i <= n; i++)
        {
            var back = Times(bend, 2 * Math.Abs((i - n / 2 - 1) / (double)n));
            var off = Long(bend, jitter() * 6 - 3);
            line.Add((centre.X + start.X + step.X * i + off.X - back.X, centre.Y + start.Y + step.Y * i + off.Y - back.Y));
        }
        var order = new List<(int X, int Y)>();
        for (int k = 0; k < n; k++)
        {
            int at = n / 2 + (k % 2 == 1 ? -(k + 1) / 2 : k / 2);
            if (at >= 0 && at < n) order.Add(line[at]);
        }
        return order;
    }

    /// <summary>The pieces of a wall in a circle round the aim (Fortress, 0x141e1d5c1), one after the other from the caster's facing on.</summary>
    public static IReadOnlyList<(int X, int Y)> Circle((int X, int Y) caster, (int X, int Y) centre, int length)
    {
        int n = length / 12 + 3;
        double radius = length / (2 * Math.PI), facing = Math.Atan2(centre.Y - caster.Y, centre.X - caster.X);
        return [.. Enumerable.Range(0, n).Select(i => facing - i * 2 * Math.PI / n)
            .Select(a => (centre.X + (int)Math.Round(radius * Math.Cos(a)), centre.Y + (int)Math.Round(radius * Math.Sin(a))))];
    }

    /// <summary>The pieces of a wall along a fissure (Ahn's Citadel), as many as of the other forms, one after the other from its start on.</summary>
    public static IReadOnlyList<(int X, int Y)> Line((double X, double Y) from, (double X, double Y) to, int length)
    {
        int n = length / 12 + 3;
        return [.. Enumerable.Range(0, n).Select(i => i / (double)(n - 1)).Select(p => ((int)Math.Round(from.X + (to.X - from.X) * p), (int)Math.Round(from.Y + (to.Y - from.Y) * p)))];
    }

    /// <summary>The time between two pieces (0x141e1c570: 0.033 s, without the art's own time).</summary>
    public const double PieceSeconds = 0.033;
}

/// <summary>Flame Wall's burning pieces: made as the wall comes up, ended with it.</summary>
public sealed partial class InstanceSessionPoe2
{
    // The pieces of a wall that has just been put down, one after the other while it stands.
    private void PlaceFlameWall(SpellGround wall, SpellCast c, (int X, int Y) from, (double X, double Y) centre, int length, double now)
    {
        if (!Poe2Build.Is100 || c.Def.EffectId != "FlameWallPlayer") return;
        (int X, int Y) middle = ((int)Math.Round(centre.X), (int)Math.Round(centre.Y));
        var cells = wall.Fissure ? FlameWallPiecePoe2.Line(wall.A, wall.B, length) : wall.Circle > 0 ? FlameWallPiecePoe2.Circle(from, middle, length) : FlameWallPiecePoe2.Layout(from, middle, length, _random.NextDouble);
        FlameWallGate? gate = null;
        if (FlameWallAddedPoe2.Of(c.Cast, c.With(InfusionPoe2.Lightning)) is { } added)
        {
            _flameGates.RemoveAll(g => g.Until < now - FlameGateKeptSeconds);
            _flameGates.Add(wall.Gate = gate = new(added, wall.Until));
        }
        for (int k = 0; k < cells.Count; k++)
        {
            var (x, y) = cells[k];
            Schedule(now + k * FlameWallPiecePoe2.PieceSeconds, at =>
            {
                if (!_spellGrounds.Contains(wall)) return [];
                var (id, create) = SpawnObject(FlameWallPiecePoe2.TypePath,
                    new FlameWallPiecePoe2(x, y, PlayerId, c.Cast.Sequence, c.With(InfusionPoe2.Lightning)).Blob(), at);
                wall.Pieces.Add(id);
                gate?.Pieces.Add(((x, y), at));
                return [create];
            });
        }
    }

    // A wall goes out: its pieces burn down and go.
    private IEnumerable<byte[]> EndSpellGround(SpellGround wall, double now)
    {
        _spellGrounds.Remove(wall);
        if (wall.Gate is { } gate) gate.Until = Math.Min(gate.Until, now);
        if (wall.Ritual is { } ritual) foreach (var m in RemoveBuff(ritual.Corpse.Id, RitualBuff)) yield return m;
        foreach (uint id in wall.Pieces)
        {
            _removals.Add((now + FlameWallPiecePoe2.EndSeconds, id));
            yield return InstanceCombatPoe2.LifeUpdate(id, 0);
        }
    }
}
