using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // A geometry_trigger is a placement action. The hit belongs to its single triggered part.
    // Do not project a part's radius onto the parent or start the part on the client.
    private static bool SpectreWavePart(Minion m, MonsterMove move, out GeometryTriggerData trigger, out GeometrySkill shape)
    {
        trigger = null!;
        shape = null!;
        if (!Poe2Build.Is101 || !Poe2GeometryAttack.HitsEnabled ||
            move is not { Kind: MonsterMoveKind.Area, Active: "geometry_trigger", Geometry: null,
                Released: null, Damage.Max: > 0, HitEffect: { } hit } ||
            m.Monster.Kit?.Rows is not { } rows ||
            rows.FirstOrDefault(s => s.Effect == move.Row && s.Id == move.Effect) is not
            { Parts: [var only], Trigger: { Supported: true, Mode: 2, Waves: > 0, DurationMs: > 0 } data } ||
            only != hit || data.EffectId != hit ||
            rows.FirstOrDefault(s => s.Id == hit && s.Effect == data.Effect && s.Role == "part") is not
            { GeometryShape: { Data.Origin: 4 } part } ||
            (move.Effect, hit, data.Row, part.Data.Row) is not
            (("GTCountessDreamAngelHolyBeams", "GSCountessDreamAngelHolyBeamSmall", 863, 3163) or
             ("GTFallenKaruiArcherJadeRain", "GAFallenKaruiArcherJadeRainSingle", 619, 2073) or
             ("GTRootedRootCascade", "GSRootedRootCascade", 466, 1365))) return false;
        (trigger, shape) = (data, part);
        return true;
    }

    // Origin 3 is a locator on the rig. Translate the generator once, keeping the caster
    // and facing for the child's placement. Origin 2 is the caster and 4 the target, even
    // when the clip also names a contact position (Jade Rain).
    internal static GeometryTriggerRun SpectreWaveRun(GeometryTriggerData trigger, (int X, int Y) from,
        (int X, int Y) aim, StrikePlace? contact, double scale, Random random)
    {
        var facing = (aim.X - from.X, aim.Y - from.Y);
        var origin = trigger.Origin == 3 && contact is { } spot
            ? Poe2GeometryAttack.ContactCell(from, facing, spot, scale) : from;
        return new GeometryTriggerRun(trigger, origin, aim, facing, random);
    }

    // Mode 2 releases its waves at the first clip contact. The child shape's own delay,
    // growth, and per-target hit list apply independently at each generated point.
    private void SpectreWaves(Minion m, GeometryTriggerData trigger, GeometrySkill part,
        (int X, int Y) aim, StrikePlace? contact, double start, double scale, double speed, Func<IEnumerable<int>, double, List<byte[]>> hits)
    {
        var from = MinionCell(m, start);
        var facing = (aim.X - from.X, aim.Y - from.Y);
        var run = SpectreWaveRun(trigger, from, aim, contact, scale, _random);
        var shape = part.WithMoreArea(AllyAreaModifier(m, start));
        for (int w = 0; w < trigger.Waves; w++)
        {
            double due = start + trigger.WaveSeconds(w) + trigger.DelayMs / 1000.0;
            foreach (var point in run.Wave(w, q => StraightWay(run.Origin, q)))
            {
                if (shape.Place(from, point, scale, facing: facing) is not { } cast) continue;
                var struck = new HashSet<int>();
                foreach (var (after, band) in Poe2GeometryAttack.Steps(cast, speed))
                    Schedule(due + after, t => hits([.. Enumerable.Range(0, _monsters.Count).Where(i =>
                        MonsterAlive(i) && Poe2GeometryAttack.Contains(cast, MonsterCell(i, t), MonsterBody(i).TargetingSize, band)
                        && struck.Add(i))], t));
            }
        }
    }
}
