using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Rain of Steel (build 27491293, action 0x77a0, client class SwordRain; sword_rain.geal). At the contact (0x141c8cda0) every sword gets
/// its cell in a wedge of sword_storm_spawn_wedge_angle whose tip lies half the area radius short of the aim, towards the player:
/// 0x142599730 cuts it into ceil(sqrt(count)) columns and as many rows as that needs, and rolls a place in each field, with a TinyMT
/// over (sequence, 0, caster, 0, 0, 0, 0, 0). The first falls rain_start_delay after the contact, the last ones rain_duration later, both
/// divided by 1 + arrow_rain_fall_speed_+% (0x141c119a0; <see cref="Poe2RainFall"/>: attack and arrow speed) and never shorter than 20 % of the
/// attack's time; each needs sword_fall_duration to come down. An impact hits the
/// tertiary radius and triggers Buried Blade.
/// Ours: the order they fall in (nearest first); a sword on a cell nobody can stand on leaves no blade.
/// </summary>
public static class RainOfSteelPoe2
{
    public const string Effect = "RainOfSteelPlayer";
    public const double StartSeconds = 0.3, RainSeconds = 0.5, FallSeconds = 0.1, LeastShareOfAttack = 0.2;

    /// <summary>The swords' cells, nearest to <paramref name="from"/> first.</summary>
    public static IReadOnlyList<(int X, int Y)> Cells((int X, int Y) from, (int X, int Y) target, int count, int radius, int secondary, int angle, ushort sequence, uint caster)
    {
        if (count <= 0) return [];
        // Aimed at the own cell the client takes the way the player faces; here a fixed one.
        (int X, int Y) way = target == from ? (20, 0) : (target.X - from.X, target.Y - from.Y);
        float length = MathF.Sqrt(way.X * way.X + way.Y * way.Y), dx = way.X / length, dy = way.Y / length;
        float back = radius * 0.5f / length;
        (int X, int Y) tip = (target.X + Round(-way.X * back), target.Y + Round(-way.Y * back));
        float tan = MathF.Tan(angle * 0.0174533f * 0.5f);
        int columns = (int)Math.Ceiling(Math.Sqrt(count)), rows = (int)MathF.Ceiling((float)count / columns);
        var mt = new Poe2TinyMt(sequence, 0, caster, 0, 0, 0, 0, 0);
        float Unit() => mt.Next() / 4294967296f;
        var cells = new List<(int X, int Y)>();
        var order = new int[columns];
        for (int row = 0; row < rows && cells.Count < count; row++)
        {
            for (int c = 0; c < columns; c++) order[c] = c;
            // std::shuffle (0x14259a200).
            for (int c = 1; c < columns; c++)
            {
                int other = (int)mt.Below((uint)c + 1);
                (order[c], order[other]) = (order[other], order[c]);
            }
            foreach (int column in order)
            {
                if (cells.Count == count) break;
                float far = radius * ((Unit() + row) / rows);
                float side = ((Unit() + column) / columns - 0.5f) * (2 * far * tan + secondary);
                cells.Add((Round(tip.X + far * dx + side * dy), Round(tip.Y + far * dy - side * dx)));
            }
        }
        return [.. cells.OrderBy(c => (c.X - from.X) * dx + (c.Y - from.Y) * dy)];
    }

    private static int Round(float v) => (int)MathF.Floor(v + 0.5f);
}

public sealed partial class InstanceSessionPoe2
{
    private void RainSteel(AttackUse use, (int X, int Y) from, (int X, int Y) aim, int projectiles, double seconds, double contact)
    {
        int Area(string name) => (int)(use.Value(0, name) * use.Modifiers.RadiusMultiplier);
        int count = AttackProjectileCount(use.SkillId, projectiles, use.Sequence);
        var cells = RainOfSteelPoe2.Cells(from, (from.X + aim.X, from.Y + aim.Y), count, Area("active_skill_base_area_of_effect_radius"),
            Area("active_skill_base_secondary_area_of_effect_radius"), use.Value(0, "sword_storm_spawn_wedge_angle"), use.Sequence, PlayerId);
        double pace = 1 / Poe2RainFall.Factor(RainFallSpeed(use)), least = seconds * RainOfSteelPoe2.LeastShareOfAttack;
        double first = contact + Math.Max(least, RainOfSteelPoe2.StartSeconds * pace) + RainOfSteelPoe2.FallSeconds,
            between = Math.Max(least, RainOfSteelPoe2.RainSeconds * pace) / Math.Max(1, count);
        double radius = AreaCells(use.Value(0, "active_skill_base_tertiary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        for (int k = 0; k < cells.Count; k++)
        {
            var (cell, lands) = (cells[k], first + k * between);
            // In the air from the contact on: the next use takes none back.
            ScheduleAction(contact, _ => Schedule(lands, t =>
            {
                List<byte[]> sent = [.. AttackArea(use, 0, cell, radius, t)];
                if (_walkable?.Invoke(cell.X, cell.Y) != false) sent.AddRange(TriggerBlade(use.SkillId, use.Gem.Effect.Id, cell, t));
                return sent;
            }), cancellable: true);
        }
    }
}
