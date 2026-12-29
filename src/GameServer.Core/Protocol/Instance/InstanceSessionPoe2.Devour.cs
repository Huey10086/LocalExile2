using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Devour: "devour a Corpse or Cullable enemy, and additional nearby Corpses. For each enemy or corpse devoured, you regenerate life
/// and gain a Power Charge. If the target is far enough away, you will leap to them and damage nearby enemies where you land."
/// The client's action (vtable 0x143852c98) starts only on such a target (0x141ebf6b0), and takes the variant, the landing and
/// the time from its start (0x141ebf810, 0x141ec0b80, 0x141d85fa0). Open: the clip's own times (player-clips.json has no wyvern
/// stance, so all of it comes at the attack's usual contact), what the leap turns into over blocked ground, repeating it while held.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string DevourEffect = "WyvernDevourPlayer";

    /// <summary>In cells: the farthest target (59.8 before the distance is cut to whole cells), where the leap begins, where it
    /// takes the far variant, and how far before the target it ends (70 units).</summary>
    public const double DevourRange = 59.8, DevourLeapFrom = 30, DevourFarFrom = 50, DevourStopsBefore = 70 * 0.092;

    // What was eaten and still gives life: From goes on as it is paid.
    private readonly List<(double From, double Until, double PerSecond)> _devoured = [];

    private IReadOnlyList<byte[]> UseDevour(Poe2Gems.Gem gem, UseSkillPoe2 use, double now)
    {
        if (AttackRefused(use.SkillId, now) || _player.Skills?.FirstOrDefault(s => s.Id == use.SkillId) is not { } record
            || AttackPoe2.Of(record) is not { } weapon || TriggeredUse(use.SkillId, gem, now) is not { } attack) return [];
        var from = Walk.Cell(now);
        var aim = AimOf(use, now);
        int? enemy = use.TargetId is uint id && MonsterIndex(id) is int m && InCullRange(m) ? m : null;
        var corpse = enemy is null ? PickCorpse(use.TargetId, (from.X + aim.X, from.Y + aim.Y), now) : null;
        if (enemy is null && corpse is null) return [];
        var target = enemy is int e ? MonsterCell(e, now) : corpse!.Cell;
        double far = Distance(from, target);
        if ((int)far > DevourRange || !SpendMana(use.SkillId, out var spent)) return [];

        bool leaps = far >= DevourLeapFrom;
        var landing = far > DevourStopsBefore ? Toward(target, (from.X - target.X, from.Y - target.Y), DevourStopsBefore) : from;
        int speed = !leaps ? attack.Value(0, "wyvern_devour_near_target_attack_speed_+%_final")
            : far >= DevourFarFrom ? attack.Value(0, "wyvern_devour_far_target_attack_speed_+%_final") : 0;
        // The near or far speed divides the way's time too (0x141ec0b80), not the times that come after the speed (0x141d863a0); 1.0's added attack time is in the base (AttacksPoe2.WithAddedTime).
        double after = FormChangeMs(use.SkillId) / 1000.0;
        double seconds = (PlayerAttackClock(use.SkillId, weapon, attack.Combat).Seconds - after
            + WayTime(attack, Distance(from, DevourStop(from, target, far)), Math.Round(DevourRange))) / (1 + speed / 100.0) + after;
        CancelAttack(now);
        if (enemy is int provoked) Provoke(provoked);
        var action = BeginCast(use.SkillId, seconds, now);
        Schedule(action.Start + seconds * ContactPoint, t => Devour(attack, enemy, corpse, target, leaps ? landing : null, t), cancellable: true);
        // What is eaten, not what was clicked: the client's action does not start on a healthy enemy beside the corpse (1.0.1: 0x141ed0100).
        return [StartPlayerAction(from.X, from.Y, target.X, target.Y, use.SkillId, use.Flags, enemy is int k ? MonsterId(k) : corpse!.Id), .. spent, .. GainTailwind(use.SkillId, now)];
    }

    // Where the client's action ends, a leap or not: 70 units before the target, so behind her when it is nearer (0x141ebf810).
    private static (int X, int Y) DevourStop((int X, int Y) from, (int X, int Y) target, double far) => far == 0 ? from
        : (target.X + (int)Math.Round((from.X - target.X) / far * DevourStopsBefore), target.Y + (int)Math.Round((from.Y - target.Y) / far * DevourStopsBefore));

    private IEnumerable<byte[]> Devour(AttackUse use, int? enemy, Corpse? corpse, (int X, int Y) target, (int X, int Y)? landing, double now)
    {
        var sent = new List<byte[]>();
        if (landing is { } cell)
        {
            CarryPlayer(use.Way, cell, now);
            sent.AddRange(AttackArea(use, 0, cell, SetRadius(use, 0), now));
        }
        int devoured = 0;
        if (enemy is int m)
        {
            // The slam may have killed it: it is devoured all the same.
            if (MonsterAlive(m)) sent.AddRange(DamageMonster(m, _monsterLife[m], now, mitigated: true, pastShield: true, kill: true));
            if (UsableCorpse(m)) sent.AddRange(Eat(AllCorpses(now).First(c => c.Index == m)));
            else devoured++;        // a unique leaves no corpse to take
        }
        else if (AllCorpses(now).Find(c => c.Id == corpse!.Id) is { } still) sent.AddRange(Eat(still));
        if (devoured == 0) return sent;
        double near = SetRadius(use, 0);
        foreach (var more in AllCorpses(now).Where(c => Distance(c.Cell, target) <= near).OrderBy(c => Distance(c.Cell, target))
            .Take(use.Value(0, "wyvern_devour_max_extra_corpses_to_consume")).ToList()) sent.AddRange(Eat(more));
        _devoured.Add((now, now + 1, devoured * use.Value(0, "wyvern_devour_life_restoration")));
        sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, devoured, now, CombatStatsLocked(now)));
        return sent;

        IEnumerable<byte[]> Eat(Corpse c)
        {
            devoured++;
            foreach (var message in ConsumeCorpse(c, use.SkillId, now)) yield return message;
            if (Roll(use.Value(0, "wyvern_devour_flask_charm_charge_gain_chance_%")))
                foreach (var message in FlaskChargesOnKill(_monsters[c.Index].Rolled?.Rarity ?? _monsters[c.Index].Object.Rarity, PlayerStatBag(), SkillStatBag(use.SkillId)))
                    yield return message;
        }
    }

    // "Regenerates {0} life per enemy or Corpse consumed over 1 second": what comes a second between the two times. The bite falls
    // between two ticks, after the tick's regeneration: what is due since then comes with the next one.
    private double DevouredLife(double from, double now)
    {
        if (_devoured.Count == 0 || now <= from) return 0;
        double life = 0;
        for (int i = 0; i < _devoured.Count; i++)
        {
            var d = _devoured[i];
            double until = Math.Min(now, d.Until);
            if (until <= d.From) continue;
            life += d.PerSecond * (until - d.From);
            _devoured[i] = d with { From = until };
        }
        _devoured.RemoveAll(d => d.Until <= now);
        return life / (now - from);
    }
}
