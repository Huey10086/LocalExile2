using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The attacks that are others from Ready Stance: they strike with a further stat set, at that set's own speed
/// (supplementary_stat_container_attack_speed_+%_final), in their "…Readied" clip.
/// <list type="bullet">
/// <item><b>Charged Slash</b> (class LightningAssault 0x143895e80) spins: its clip's three hits, five with two swords, all round the
/// player, and in the clip's unleashed_slow_zone (0x141d4eb90) the projectiles of its third set, one after the other, each a
/// share of the full turn on from the last (0x141d4efe0), the first where the player aims.</item>
/// <item><b>Haemorrhage</b> and <b>Perforate</b> begin with their final strike
/// (active_skill_skips_to_final_strike_when_used_from_readied_stance), the set statset_index_for_final_animation_combo_index names.</item>
/// </list>
/// Not here: the charge the spin takes from a buried blade charged for a second and what it fires then (0x141d4f680), what
/// Blood and Sand Stance add. Perforate's drill and Haemorrhage's wounds: InstanceSessionPoe2.BloodyStrikes.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ChargedSlash = "ChargedSlashPlayer", SetSpeed = "supplementary_stat_container_attack_speed_+%_final";

    // The stat set an attack strikes with from Ready Stance; 0: its usual one.
    private static int ReadiedSet(Poe2Gems.Effect effect) => effect.Id == ChargedSlash ? 1
        : effect.Sets is [var main, ..] && main.Flags.Contains("active_skill_skips_to_final_strike_when_used_from_readied_stance")
            ? main.Stats.GetValueOrDefault("statset_index_for_final_animation_combo_index") : 0;

    // What that set's speed makes of the attack's time.
    private double ReadiedTime(uint skillId)
    {
        if (!(InStance(observationTime) || _usedReadied && _playerAction?.SkillId == skillId) || GemOf(skillId)?.Gem.Effect is not { } effect || ReadiedSet(effect) is not (> 0 and var set)) return 1;
        double Speed(int s) => 1 + effect.Stat(null, s, SetSpeed) / 100.0;
        return Speed(0) / Speed(set);
    }

    // The hand's reach with a further set's melee_range_+; the main set's is in the record's distance already.
    private static int SetRange(AttackUse use, int set) =>
        use.Weapon.Range + use.Value(set, "melee_range_+") - use.Value(0, "melee_range_+");

    private void SpinSlash(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double swing, double seconds, double[] contacts)
    {
        const int Slash = 1, Beam = 2;
        var (min, max) = use.Damage(Slash);
        double reach = SetRange(use, Slash) / UnitsPerCell + ReachSlack;
        for (int k = 0; k < contacts.Length; k++)
            _skillHits.Add(new(swing + contacts[k], from, null, reach, false, min, max, 0, null, 0, Use: use, Set: Slash,
                Swing: SwingOf(ChargedSlash, seconds, aim, SetRange(use, Slash), k, contacts.Length)));
        int beams = use.Value(Beam, "base_number_of_projectiles") + use.Modifiers.AdditionalProjectiles;
        if (beams <= 0 || PlayerClips.Repeats(ClassRow.ObjectType, ReadiedClip(ChargedSlash)!, MainHand?.Stance, OffHand?.Stance, seconds, beams, slowed: false).Timing is not { } zone) return;
        var (low, high) = use.Damage(Beam);
        int chains = use.Value(Beam, "number_of_chains");
        double first = Math.Atan2(aim.Y, aim.X);
        for (int k = 0; k < beams; k++)
        {
            double turn = first - 2 * Math.PI * k / beams;
            var (x, y) = (Math.Cos(turn), Math.Sin(turn));
            var continuation = AttackContinuation(use, new Poe2Gems.Hit(0, 0, 1, 0, chains), swing);
            _skillProjectiles.Add(new SkillProjectile
            {
                Ux = x, Uy = y, Release = swing + zone.Shots[k], Length = AttackPoe2.RangedAttackRange, Use = use, Set = Beam,
                ChainsLeft = chains, Minimum = low, Maximum = high, VolleyIndex = k, VolleyCount = beams,
                AimCell = (from.X + (int)Math.Round(x * 100), from.Y + (int)Math.Round(y * 100)), UseFrom = from,
                CellsPerSecond = AttackProjectileSpeed(ChargedSlash) * SpeedFactor(use.Modifiers),
                Continuation = continuation, Hits = continuation?.Hits ?? new(),
            });
        }
    }
}
