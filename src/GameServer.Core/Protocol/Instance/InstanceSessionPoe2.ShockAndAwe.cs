using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shock and Awe (gems.json, the skill's text and its buff fulgurating_strikes, build 27491293): with its Glory, attacks get added
/// lightning damage for its duration, and each melee hit sets off ChargedArcBoltsPlayer: one bolt that chains, with a cooldown
/// that stores three uses and a chain range of its own (base_chain_range 35 of charged_blade_bolts.geal, for the usual 60). The
/// buff grants all_hits_from_attacks_charge_buried_blades, too.
/// <para>Inferred: that the bolt starts at the player and hits the struck enemy first (its flags name the contact position and
/// direction, and check_for_targets_between_initiator_and_projectile_source), and that the added damage which the client's levels 1
/// and 2 name as the skill's own is the buff's, as from level 3 on.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShockAndAweKey = "shock_and_awe", AweBuff = "fulgurating_strikes", ChargedBolts = "ChargedArcBoltsPlayer";

    /// <summary>charged_blade_bolts.geal, base_chain_range (cells).</summary>
    public const int ChargedBoltsChainRange = 35;

    private (uint Skill, double Until, int Minimum, int Maximum) _awe;
    private double _chargedBoltsFull;      // when all their uses are back

    /// <summary>Until when Shock and Awe lasts.</summary>
    public double ShockAndAweUntil => _awe.Until;

    private (int Minimum, int Maximum) AweLightning(double now) => now < _awe.Until ? (_awe.Minimum, _awe.Maximum) : default;

    private IEnumerable<byte[]> ShockAndAwe(SkillCastPoe2 cast)
    {
        Schedule(CastContact(cast), t =>
        {
            if (cast.Gem is not { } gem) return [];
            int Of(string stat) => gem.Effect.Stat(cast.Combat, 0, stat);
            var own = cast.Combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Damage.GetValueOrDefault("lightning") ?? default;
            double seconds = Of("base_skill_effect_duration") / 1000.0 * GemModifiers(cast.SkillId).DurationMultiplier;
            _awe = (cast.SkillId, t + seconds, Of("skill_buff_minimum_added_attack_lightning_damage_to_grant") + own.Min,
                Of("skill_buff_maximum_added_attack_lightning_damage_to_grant") + own.Max);
            return ApplyBuff(PlayerId, AweBuff, seconds, t, cast.SkillId);
        }, cancellable: true);
        return [];
    }

    // After a melee hit of the player's.
    private IEnumerable<byte[]> FireChargedBolts(int i, double now)
    {
        if (!HitDebuffs || now >= _awe.Until || _gemTable.Triggered(ChargedBolts) is not { } gem || TriggeredUse(_awe.Skill, gem, now) is not { } use
            || use.Combat is not { Hits: [var hit, ..] } combat) yield break;
        double each = combat.CooldownMs / 1000.0, full = Math.Max(now, _chargedBoltsFull);
        if (full - now > each * (Math.Max(1, combat.Uses) - 1) + 1e-9) yield break;
        _chargedBoltsFull = full + each;
        var from = Walk.Cell(now);
        var to = MonsterCell(i, now);
        double far = Distance(from, to);
        foreach (var m in ShowTriggered(_awe.Skill, gem, to)) yield return m;
        var (min, max) = use.Damage(0);
        var continuation = AttackContinuation(use, hit, now, ChargedBoltsChainRange);
        _skillProjectiles.Add(new SkillProjectile
        {
            X = from.X, Y = from.Y, Ux = far > 0 ? (to.X - from.X) / far : 1, Uy = far > 0 ? (to.Y - from.Y) / far : 0, Release = now, Length = use.Flight((0, 0)).Length,
            FromPlayer = false, Minimum = min, Maximum = max, Use = use, Set = 0, ChainsLeft = hit.Chains, Continuation = continuation, Hits = continuation?.Hits ?? new(),
            CellsPerSecond = (ProjectileGeometry ? AttackProjectileSpeed(ChargedBolts) : ProjectileCellsPerSecond) * ProjectileSpeedFactor(_awe.Skill),
        });
    }
}
