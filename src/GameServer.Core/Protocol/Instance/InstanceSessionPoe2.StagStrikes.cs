using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Primal Strikes (1.0): "The first two attacks conjure a charging Wildwood spirit if they Hit a Shocked enemy and refresh Shock
/// duration. The third attack is a large swipe that inflicts Elemental Exposure, and can Consume Shock to conjure a stampede of
/// spirits." By the client's action (build 27491293): a stag's way is the wave set's area radius long and its secondary radius wide
/// to each side, and covered in <see cref="StagSeconds"/>; what stands on it is struck when the stag gets there (0x141f00600,
/// 0x141f008a0). A stampede sends two stags at a time, <c>primal_strikes_stag_volley_delay_ms</c> apart, each pair one
/// <c>primal_strikes_stag_volley_spacing</c> farther out to the sides (0x141efff7a). Inferred: they run from the player towards the
/// monster struck, a stampede strikes a monster once, and a use conjures one. The client is not told of them yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string StagStrikes = "PrimalStrikesPlayer", StagFinal = "PrimalStrikesFinalPlayer";
    private const int StagSet = 3;

    /// <summary>How long a stag runs (0x3f153f7d at 0x141f00739).</summary>
    public const double StagSeconds = 0.583;

    private double _stampedeAt = double.NegativeInfinity;

    private IEnumerable<byte[]> StagStrike(AttackUse use, int set, int i, double now)
    {
        if (use.Count <= StagSet || set >= StagSet || use.Id(0) != StagStrikes) return [];
        if (use.Id(set) == StagFinal)
            return MonsterTargetable(i, now) ? ExposeMonster(i, ExposureSeconds, now, use.Value(set, "all_exposure_on_hit_magnitude"), skillId: use.SkillId) : [];
        var a = SpellAilmentOf(i);
        if (now >= a.ShockUntil) return [];
        RunStags(use, i, use.Value(0, "primal_strikes_number_of_stags"), stampede: false, now);
        if (!MonsterTargetable(i, now)) return [];
        double Lasts(double whole) => now + (whole > 0 ? whole : ShockSeconds);
        // Each shock has an end and a time of its own: all that are still on are refreshed.
        a.Shocks.RemoveAll(s => now >= s.Until);
        for (int k = 0; k < a.Shocks.Count; k++) a.Shocks[k] = a.Shocks[k] with { Until = Math.Max(a.Shocks[k].Until, Lasts(a.Shocks[k].For)) };
        a.ShockUntil = a.Shocks.Count > 0 ? a.Shocks.Max(s => s.Until) : Math.Max(a.ShockUntil, Lasts(a.ShockFor));
        FollowShock(i, a, use.SkillId, now);
        return ShowShock(i, now, use.SkillId);
    }

    private void Stampede(AttackUse use, int i, double now)
    {
        if (_stampedeAt == now || use.Count <= StagSet) return;
        _stampedeAt = now;
        double more = 1 + use.Value(0, "primal_strikes_stag_stampede_damage_+%_final") / 100.0;
        RunStags(Weaker(use, more) with { More = more }, i, use.Own(2, "primal_strikes_number_of_stags") ?? 0, stampede: true, now);
    }

    private void RunStags(AttackUse use, int i, int count, bool stampede, double now)
    {
        var from = Walk.Cell(now);
        var to = MonsterCell(i, now);
        double dx = to.X - from.X, dy = to.Y - from.Y, far = Math.Sqrt(dx * dx + dy * dy);
        var (ux, uy) = far > 0 ? (dx / far, dy / far) : (1.0, 0.0);
        double more = use.Modifiers.RadiusMultiplier, length = AreaCells(use.Value(StagSet, "active_skill_base_area_of_effect_radius"), more),
            half = AreaCells(use.Value(StagSet, "active_skill_base_secondary_area_of_effect_radius"), more);
        double delay = use.Value(0, "primal_strikes_stag_volley_delay_ms") / 1000.0;
        int spacing = use.Value(0, "primal_strikes_stag_volley_spacing");
        var struck = new HashSet<int>();
        for (int n = 0; n < count; n++)
        {
            double aside = stampede ? spacing * (n / 2 + 1) * (n % 2 == 0 ? -1 : 1) : 0;
            (double X, double Y) start = (from.X - uy * aside, from.Y + ux * aside);
            Schedule(now + (stampede ? n / 2 * delay : 0), t =>
            {
                for (int m = 0; m < _monsters.Count; m++)
                {
                    if (_monsterLife[m] <= 0) continue;
                    var at = MonsterCell(m, t);
                    double px = at.X - start.X, py = at.Y - start.Y, along = px * ux + py * uy, size = MonsterBody(m).TargetingSize;
                    if (along < -size || along > length + size || Math.Abs(py * ux - px * uy) > half + size) continue;
                    int one = m;
                    Schedule(t + StagSeconds * Math.Clamp(along / length, 0, 1), when =>
                    {
                        if (_monsterLife[one] <= 0 || !struck.Add(one)) return [];
                        var (min, max) = use.Damage(StagSet);
                        return HitMonster(one, min, max, 0, ((int)Math.Round(start.X), (int)Math.Round(start.Y)), melee: false, when, use, StagSet);
                    });
                }
                return [];
            });
        }
    }
}
