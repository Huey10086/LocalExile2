using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Profane Ritual (action RitualOfPower, vtable 0x1438bc6f0, build 27491293): "Mark a Corpse with a profane rune, dealing Chaos
/// damage over time to nearby enemies. When the ritual is complete the Corpse is consumed and you gain a Power Charge."
/// <para>From the client: without a corpse the use plays and leaves nothing; the corpse is the one aimed at, else one within 20 cells of the
/// aim (0x141c72440), never one that already carries a ritual's damage (buff ritual_of_power_damage, 0x141c726e0); the ritual runs
/// skill_effect_duration from its release; past ritual_of_power_maximum_number_of_rituals a deployed one ends (0x141c14e90).</para>
/// <para>Ours: a use without a corpse costs nothing (as the other corpse skills); the nearest corpse; a ritual ended by the limit, or
/// whose corpse is gone before its end, gives no charge.</para>
/// <para>The corpse's wisps are the buff's (RitualOfPowerAuraVisual, 0x141b00510): it reads the rune's cell and ground height from the list
/// without a check, so without the area's heights the buff is kept back.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RitualEffect = "ProfaneRitualPlayer";

    private const string RitualBuff = "ritual_of_power_damage";

    /// <summary>The area's ground heights, one a cell, in the client's units (z = height × −7.8125); null when they are not known.</summary>
    public (short[] Cells, int Width, int Height)? GroundHeights { get; set; }

    private int? GroundHeight((int X, int Y) at) => GroundHeights is { } g && at.X >= 0 && at.Y >= 0 && at.X < g.Width && at.Y < g.Height
        ? g.Cells[at.Y * g.Width + at.X] : null;

    /// <summary>How far from the aim a ritual takes a corpse (cells, 0x141c72536).</summary>
    public const double RitualPickCells = 20;

    private Corpse? RitualCorpse(uint? target, (int X, int Y) at, double now)
    {
        var free = AllCorpses(now).Where(c => !_spellGrounds.Any(g => g.Ritual?.Corpse.Id == c.Id)).ToList();
        return free.Find(c => c.Id == target)
            ?? free.Where(c => Distance(c.Cell, at) <= RitualPickCells).MinBy(c => Distance(c.Cell, at));
    }

    // The release: the rune on the corpse.
    private List<byte[]> PlaceRitual(SpellCast c, SpellPayload main, (int X, int Y) at, double radius, double now)
    {
        if (RitualCorpse(c.Cast.Target, at, now) is not { } corpse) return [];
        var stats = SkillStatBag(c.SkillId);   // the limit's calculator: 0x1427632c0
        int limit = (c.Def.First.Stat("ritual_of_power_maximum_number_of_rituals") + stats.GetValueOrDefault("base_limit_+"))
            * (stats.GetValueOrDefault("skill_has_double_limit") != 0 ? 2 : 1);
        double seconds = (main.DurationMs > 0 ? main.DurationMs : c.Def.First.DurationMs) / 1000.0;
        List<byte[]> sent = SpellAddGround(new(corpse.Cell, corpse.Cell, radius, [.. main.Dot.Select(d => (d.Type, d.PerSecond * SpellDotMore(c, d.Type, (int)(seconds * 1000))))],
            now + seconds, $"ground:{c.SkillId}")
            { Ritual = (corpse, c.SkillId), Laid = (c, main), Grown = GrowingRadius(c, main.Radius > 0 ? main.Radius : c.Def.First.Radius) }, limit, now);
        IReadOnlyList<uint>? rune = GroundHeight(corpse.Cell) is int height ? [(uint)corpse.Cell.X, (uint)corpse.Cell.Y, (uint)height] : null;
        sent.AddRange(ApplyBuff(corpse.Id, RitualBuff, seconds, now, c.SkillId, data: rune));
        return sent;
    }

    // The ritual is complete.
    private IEnumerable<byte[]> CompleteRitual(Corpse corpse, uint skillId, double now)
    {
        if (!AllCorpses(now).Any(c => c.Id == corpse.Id)) yield break;
        foreach (var m in ConsumeCorpse(corpse, skillId, now)) yield return m;
        var stats = SkillStatBag(skillId);
        if (CannotGenerate(stats, ChargeTypePoe2.Power)) yield break;
        foreach (var m in GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null, stats)) yield return m;
    }
}
