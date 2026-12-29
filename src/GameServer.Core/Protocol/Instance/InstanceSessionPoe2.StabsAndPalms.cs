using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What three low level melee skills do beside their hits (client build 27491293; the rules are the gems' texts, KeywordPopups
/// and the stats named here):
/// <list type="bullet">
/// <item>Vaulting Impact: Broken Stance (buff <c>vaulting_impact_dazed_debuff</c>) on a Dazed enemy, a share of the hit's
/// physical damage before mitigation that the next attack hits add, for as long as the Daze, which it renews.</item>
/// <item>Rapid Assault: six stabs at its clip's six contacts, the last one the final set's; it leaves a spearhead, which maims
/// and which a hit of a Detonator skill explodes.</item>
/// <item>Staggering Palm: a Crushing Blow, further strikes at Primed enemies after a Heavy Stun, and Staggering Force
/// (<c>wind_palm_buff</c>), with which quarterstaff attacks also fire a projectile.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Broken Stance ----

    public const string BrokenStanceBuff = "vaulting_impact_dazed_debuff";
    private const string BreaksStanceSet = "VaultingImpactDazedPlayer";

    private readonly Dictionary<int, (double Damage, double Until, int Hits, uint Skill)> _brokenStance = [];

    /// <summary>What Broken Stance adds to an attack's hit on the i-th monster, 0 without it.</summary>
    public double MonsterBrokenStance(int i, double now) => _brokenStance.TryGetValue(i, out var b) && now < b.Until && b.Hits > 0 ? b.Damage : 0;

    // A hit that took the extra damage: broken_stance_hit_limit of them, the client counts them on the debuff.
    private IEnumerable<byte[]> SpendStance(int i, double now)
    {
        var b = _brokenStance[i];
        if (b.Hits <= 1)
        {
            _brokenStance.Remove(i);
            return RemoveBuff(MonsterId(i), BrokenStanceBuff);
        }
        _brokenStance[i] = b with { Hits = b.Hits - 1 };
        return ApplyBuff(MonsterId(i), BrokenStanceBuff, b.Until - now, now, b.Skill, b.Hits - 1, [(int)Math.Round(b.Damage)]);
    }

    // The slam's own hit gives the magnitude: the further set has one row for all levels, so its damage share is not used. A new
    // Broken Stance takes the old one's place (inferred, as Riven Armour's).
    private IEnumerable<byte[]> BreakStance(AttackUse use, int set, int i, double physical, double now)
    {
        if (set != 0 || use.Count < 2 || use.Id(1) != BreaksStanceSet || !MonsterDazed(i, now)) yield break;
        double stored = physical * use.Value(1, "exploit_debuff_attack_damage_to_convert_to_magnitude_%") / 100
            * Math.Max(0, 1 + S(PassiveStatBag(), "broken_stance_magnitude_+%") / 100.0);
        int hits = use.Value(1, "broken_stance_hit_limit");
        if (stored <= 0 || hits <= 0) yield break;
        _brokenStance.Remove(i);
        foreach (var m in DazeMonster(i, now, use.SkillId)) yield return m;
        _brokenStance[i] = (stored, now + DazeSeconds, hits, use.SkillId);
        foreach (var m in ApplyBuff(MonsterId(i), BrokenStanceBuff, DazeSeconds, now, use.SkillId, hits, [(int)Math.Round(stored)])) yield return m;
    }

    // ---- Rapid Assault ----

    private const string FinalStab = "RapidAssaultFinalHitPlayer", SpearheadBuff = "attached_spear_mine";

    /// <summary>"Perform a series of six rapid stabs."</summary>
    public const int RapidStabs = 6;

    private static bool StabsRapidly(AttackUse use) => HitDebuffs && use.Count > 2 && use.Id(1) == FinalStab;

    private readonly Dictionary<int, List<(AttackUse Use, double Until)>> _spearheads = [];

    /// <summary>The spearheads stuck in the i-th monster.</summary>
    public int MonsterSpearheads(int i, double now) => _spearheads.TryGetValue(i, out var stuck) ? stuck.Count(s => now < s.Until) : 0;

    // "Leaves a spearhead stuck in the target, Maiming them for a duration": at most rapid_assault_attached_spear_limit in each
    // target, the oldest goes first.
    private IEnumerable<byte[]> StickSpearhead(AttackUse use, int set, int i, double now)
    {
        if (set != 1 || !StabsRapidly(use)) return [];
        double seconds = use.Value(1, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        if (!_spearheads.TryGetValue(i, out var stuck)) _spearheads[i] = stuck = [];
        stuck.RemoveAll(s => now >= s.Until);
        // Its quality: a chance of one more (0x141ee826b).
        for (int k = DebuffRolled(use.Value(1, "rapid_assault_%_chance_to_attach_additional_spear")) ? 2 : 1; k > 0; k--) stuck.Add((use, now + seconds));
        while (stuck.Count > use.Value(1, "rapid_assault_attached_spear_limit")) stuck.RemoveAt(0);
        return MaimMonster(use, i, seconds, now).Concat(ApplyBuff(MonsterId(i), SpearheadBuff, seconds, now, use.SkillId, stuck.Count));
    }

    // "Detonator Skills will cause the stuck spearheads to explode": those in the monster that such a skill hits (inferred: the
    // text does not say what the skill has to do to it).
    private IEnumerable<byte[]> DetonateSpearheads(Poe2Gems.Gem? by, int i, double now)
    {
        if (IsDetonator(by)) foreach (var m in DetonateBrands(i, now)) yield return m;
        if (IsDetonator(by)) foreach (var m in ExplodeSpearheads(i, now)) yield return m;
    }

    private IEnumerable<byte[]> ExplodeSpearheads(int i, double now)
    {
        if (!_spearheads.Remove(i, out var stuck)) yield break;
        var cell = MonsterCell(i, now);
        foreach (var m in RemoveBuff(MonsterId(i), SpearheadBuff)) yield return m;
        foreach (var (use, until) in stuck)
            if (now < until)
                foreach (var m in AttackArea(ByDetonator(use), 2, cell, SetRadius(use, 2), now)) yield return m;
    }

    // ---- Staggering Palm ----

    private const string StaggeringPalm = "StaggeringPalmPlayer", PalmProjectile = "StaggeringPalmProjectilePlayer", StaggeringForceBuff = "wind_palm_buff";

    // Whether the hit in progress is a Crushing Blow, and whether it stunned heavily (InstanceSessionPoe2.Stun.cs).
    private bool _hitStunnedHeavily;

    private (uint Skill, double Until) _staggeringForce;
    private (uint Skill, ushort? Sequence, double At) _palmFired;

    /// <summary>Until when the player's quarterstaff attacks also fire projectiles.</summary>
    public double StaggeringForceUntil => _staggeringForce.Until;

    // "Heavy Stunning an enemy with this Skill grants you a Buff ...; Heavy Stunning additional enemies adds to the Buff's
    // duration", up to staggering_palm_buff_max_duration_ms from now.
    private IEnumerable<byte[]> AfterPalmStun(AttackUse use, int set, int i, double now)
    {
        if (use.Gem.Effect.Id != StaggeringPalm) return [];
        double left = Math.Max(0, _staggeringForce.Until - now) + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        left = Math.Min(left, use.Value(0, "staggering_palm_buff_max_duration_ms") / 1000.0);
        _staggeringForce = (use.SkillId, now + left);
        // The next Primed enemy in reach of the dash, an attack's time later (ours, as Killing Palm's): "Dashes and Strikes additional valid targets".
        if (!use.Has(0, "skill_can_flicker")) return ApplyBuff(PlayerId, StaggeringForceBuff, left, now, use.SkillId);
        var from = Walk.Cell(now);
        int range = DashRange(use.Gem);
        int next = Enumerable.Range(0, _monsters.Count).Where(k => k != i && !_swingMeets.Contains(k) && MonsterAlive(k) && MonsterPrimedForStun(k) && Distance(from, MonsterCell(k, now)) <= range)
            .OrderBy(k => Distance(from, MonsterCell(k, now))).DefaultIfEmpty(-1).First();
        if (next >= 0)
        {
            var (min, max) = use.Damage(0);
            var cell = MonsterCell(next, now);
            double at = now + Math.Max(0.05, use.Seconds);
            _skillHits.Add(new(at, cell, next, StrikeRadius + StrikeSlack, true, min, max, 0, DashEnd(from, cell, use), range, Use: use, Set: 0));
            _attackFreeAt = Math.Max(_attackFreeAt, at);
        }
        return ApplyBuff(PlayerId, StaggeringForceBuff, left, now, use.SkillId);
    }

    // triggered_by_staggering_palm_on_hit_with_other_skill: once an attack, from the player at the enemy it struck (which way is
    // inferred: the data has no aim).
    private IEnumerable<byte[]> FirePalm(uint skillId, ushort? sequence, int i, double now)
    {
        var (palm, until) = _staggeringForce;
        if (!HitDebuffs || now >= until || skillId == palm || _palmFired == (skillId, sequence, now) || sequence is not null && (_palmFired.Skill, _palmFired.Sequence) == (skillId, sequence)
            || SecondEffect(palm, PalmProjectile) is not { } gem || !AttacksPoe2.WeaponAllows(gem, WieldedClass()) || TriggeredUse(palm, gem, now) is not { } use) yield break;
        _palmFired = (skillId, sequence, now);
        var from = Walk.Cell(now);
        var to = MonsterCell(i, now);
        double far = Distance(from, to);
        if (far == 0) yield break;
        foreach (var m in ShowTriggered(palm, gem, to)) yield return m;
        var (min, max) = use.Damage(0);
        // One in the data; how more of them would spread is ours, as Falling Thunder's.
        int count = use.Value(0, "base_number_of_projectiles");
        double facing = Math.Atan2(to.Y - from.Y, to.X - from.X);
        for (int k = 0; k < count; k++)
        {
            double a = facing + (count == 1 ? 0 : (k / (count - 1.0) - 0.5) * AttackFollowUpsPoe2.ConeDegrees * Math.PI / 180);
            _skillProjectiles.Add(new SkillProjectile
            {
                X = from.X, Y = from.Y, Ux = Math.Cos(a), Uy = Math.Sin(a), Release = now, Length = use.Flight((0, 0)).Length, FromPlayer = false,
                Minimum = min, Maximum = max, Use = use, Set = 0, PierceLeft = use.Has(0, "always_pierce") ? int.MaxValue : 0,
                CellsPerSecond = ProjectileGeometry ? AttackProjectileSpeed(PalmProjectile) : ProjectileCellsPerSecond,
            });
        }
    }
}
