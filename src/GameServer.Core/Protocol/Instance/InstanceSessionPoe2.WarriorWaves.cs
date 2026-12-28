using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Sunder (1.0, build 27491293; the client's action NewSunder, vtable 0x143868b68): "a roiling fissure that damages enemies in a
/// sequence of areas in front of you. A number of enemies hit by the wave will release a shockwave, damaging other enemies."
/// <list type="bullet">
/// <item>The first area lies 7 cells ahead of the player (0x141eea1f0); each further one 135 ms later (0x141eea550, with
/// <c>sunder_wave_delay_+%</c>) and 12, 14, 16 ... cells on (0x141eea7b0: 10 to begin with and 2 more before each step), its radius
/// <c>sunder_wave_radius_+_per_step</c> greater. The step grows with the area as the radius does (0x141eeb660). A wall ends it.</item>
/// <item>An area is a square across the way, its side twice the radius (0x141eeab80, 0x141ef12d0: from the centre less the radius
/// to the centre plus it, half the width to either side).</item>
/// <item>Up to <c>sunder_shockwave_limit_per_cascade</c> of the monsters in each area, drawn by lot, release a shockwave of the
/// further set.</item>
/// <item>Inferred: one use's waves hit a monster once (the areas overlap; no calculation of the client's says it), several
/// shockwaves can each hit the same one, and none hits the monster it comes from ("other enemies").</item>
/// </list>
/// Sundered Armour (KeywordPopups SunderedArmour): given by a hit on a fully broken armour, the magnitude more physical damage taken from
/// hits on top of the broken armour's, as long as a broken armour lasts, begun anew by each such hit; meanwhile no armour breaks.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SunderEffect = "SunderPlayer", SunderedBuff = "sundered_armour";

    /// <summary>The time between two waves, the first one's distance and what the steps begin with and grow by (cells).</summary>
    public const double SunderWaveSeconds = 0.135;
    public const int SunderFirstCells = 7, SunderStepCells = 10, SunderStepGrowth = 2;

    private bool AddSunder(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != SunderEffect) return false;
        // Further fissures go as every skill's (FissureTurns), each with waves of its own (inferred).
        foreach (var way in FissureAims(use, aim)) AddSunderWay(use, from, way, contact);
        return true;
    }

    private void AddSunderWay(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        double grows = use.Modifiers.RadiusMultiplier, radius = use.Value(0, "active_skill_base_area_of_effect_radius"), far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        var (ux, uy) = far > 0 ? (aim.X / far, aim.Y / far) : (1.0, 0.0);
        double wait = SunderWaveSeconds * Math.Max(1, 100 + use.Value(0, "sunder_wave_delay_+%")) / 100;
        var (min, max) = use.Damage(0);
        var struck = new HashSet<int>();
        (double X, double Y) at = (from.X + ux * SunderFirstCells, from.Y + uy * SunderFirstCells);
        for (int k = 0, step = SunderStepCells; k < Math.Max(1, use.Value(0, "sunder_wave_max_steps")); k++)
        {
            var cell = (X: (int)Math.Round(at.X), Y: (int)Math.Round(at.Y));
            if (k > 0)
            {
                step += SunderStepGrowth;
                (double X, double Y) next = (at.X + ux * step * grows, at.Y + uy * step * grows);
                var end = (X: (int)Math.Round(next.X), Y: (int)Math.Round(next.Y));
                if (WaveBlocked(cell, end)) break;
                (at, cell) = (next, end);
                radius += use.Value(0, "sunder_wave_radius_+_per_step");
            }
            _skillHits.Add(new(contact + k * wait, cell, null, AreaCells(radius) * grows + AreaSlack, false, min, max, 0, null, 0, contact, use) { Square = (ux, uy), Once = struck });
        }
    }

    // Whether a wall stands between two cells.
    private bool WaveBlocked((int X, int Y) from, (int X, int Y) to) => LineBlockedAt(from, to) is not null;

    // Whether a square of this half side, turned along (ux, uy), reaches the cell or a body of the size on it.
    internal static bool InSquare((int X, int Y) cell, (int X, int Y) centre, (double X, double Y) way, double half, double size)
    {
        double dx = cell.X - centre.X, dy = cell.Y - centre.Y;
        double along = Math.Max(0, Math.Abs(dx * way.X + dy * way.Y) - half), across = Math.Max(0, Math.Abs(dx * way.Y - dy * way.X) - half);
        return along * along + across * across <= size * size;
    }

    // The shockwaves of the monsters one wave hit.
    private IEnumerable<byte[]> SunderShockwaves(AttackUse use, SkillHit hit, IReadOnlyList<int> struck, double now)
    {
        if (hit.Once is null || use.Count < 2 || use.Gem.Effect.Id != SunderEffect || struck.Count == 0) yield break;
        double radius = AreaCells(use.Value(1, "active_skill_base_secondary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier + AreaSlack;
        var (min, max) = use.Damage(1);
        var sources = struck.ToArray();
        _random.Shuffle(sources);
        // Where they stood at the hit: a shockwave may push the next one's monster off.
        foreach (var (source, centre) in sources.Take(use.Value(0, "sunder_shockwave_limit_per_cascade")).Select(i => (i, MonsterCell(i, now))).ToList())
        {
            for (int i = 0; i < _monsters.Count; i++)
                if (i != source && _monsterLife[i] > 0 && InArea(i, centre, radius, now))
                    foreach (var m in HitMonster(i, min, max, 0, centre, melee: false, now, use, 1)) yield return m;
            foreach (var m in HitStanding(use, 1, min, max, centre, (cell, size) => Distance(cell, centre) <= radius + size, projectile: false, now)) yield return m;
        }
    }

    // ---- Sundered Armour ----

    private readonly Dictionary<int, (double Until, int Percent)> _sundered = [];

    /// <summary>Whether the i-th monster's armour is sundered.</summary>
    public bool MonsterSundered(int i, double now) => _sundered.TryGetValue(i, out var s) && now < s.Until;

    // Its part of the damage taken (percent), with the effect of a fully broken armour's debuff.
    private double SunderedTaken(int i, double now) => MonsterSundered(i, now) ? _sundered[i].Percent * BrokenArmourTaken() / FullyBrokenPhysicalTaken : 0;

    // A landed hit of a set that sunders.
    private IEnumerable<byte[]> SunderArmour(AttackUse use, int set, int i, double now)
    {
        if (!HitDebuffs || use.Value(set, "sunder_armor_break_extra_magnitude") is not (> 0 and var percent) || !MonsterArmourFullyBroken(i, now)) return [];
        return SunderArmour(i, percent, use.SkillId, now);
    }

    // Sundered Armour of a magnitude (percent more physical damage taken from hits), whatever inflicts it. KeywordPopups SunderedArmour: it
    // "has the same duration as Fully Broken Armour, and the duration is refreshed when applied": both run on together.
    private IEnumerable<byte[]> SunderArmour(int i, int percent, uint skillId, double now)
    {
        double seconds = BrokenArmourSeconds();
        _sundered[i] = (now + seconds, percent);
        return [.. RenewFullyBroken(i, skillId, now), .. ApplyBuff(MonsterId(i), SunderedBuff, seconds, now, skillId)];
    }

    // Sundered and Riven Armour start the time of the Fully Broken Armour anew (KeywordPopups SunderedArmour, RivenArmour).
    private IEnumerable<byte[]> RenewFullyBroken(int i, uint skillId, double now)
    {
        double seconds = BrokenArmourSeconds();
        _armourFullyBrokenUntil[i] = now + seconds;
        return ApplyBuff(MonsterId(i), FullyBrokenBuff, seconds, now, skillId);
    }
}
