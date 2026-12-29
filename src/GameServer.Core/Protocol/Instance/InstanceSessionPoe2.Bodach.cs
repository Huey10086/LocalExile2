using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Vestige of Darkness. The apparition has no client actor here. As with the rune daemon in
// CadigansMasterwork, its spell uses the wearer's level but none of the player's damage modifiers.
public sealed partial class InstanceSessionPoe2
{
    private const string BodachEvery = "the_wendigo_manifests_every_x_seconds";
    private const string BodachFaster = "the_wendigo_manifests_+%_faster_per_enemy_power_in_your_presence";
    private const string BodachJitter = "the_wendigo_manifestation_delay_randomisation_ms";

    // 1.0.1 GrantedEffects 4397..4402, stat sets 4601..4606, GeometryAttack 2668..2673.
    // The six hits have physical damage factors 0.8..1.2, incremental effectiveness 0.06.
    private static readonly (GeometryAttackData Shape, double Base)[] BodachAttacks =
    [
        (Palm(2668, 19, 135), 10), (Palm(2669, 19, 900), 10), (Palm(2670, 19, 700), 10),
        (Palm(2671, 46, 1480), 20),
        (new(2672, 3, 12, 12, 4, 0, 90, 30, 0, true, true, false, ExpandMs: 250, StepMs: 33, Sweep: 2), 15),
        (Palm(2673, 55, 1000), 25),
    ];

    private static GeometryAttackData Palm(int row, int radius, int ms) =>
        new(row, 1, 4, 13, 13, 0, radius, 0, 0, true, true, false, ExpandMs: ms, StepMs: ms);

    private sealed class Apparition(Item helm, double now)
    {
        internal readonly Item Helm = helm;
        internal double Last = now;
        internal double Wait;
    }
    private Apparition? _bodach;

    private void CancelUnequippedBodach()
    {
        if (_bodach is { } b && Equipment[Poe2Equipment.HelmRow].Items.FirstOrDefault()?.Item != b.Helm)
            _bodach = null;
    }

    private void BodachPresence(Dictionary<string, int> stats, double now)
    {
        int every = S(stats, BodachEvery);
        if (every <= 0 || Equipment[Poe2Equipment.HelmRow].Items.FirstOrDefault()?.Item is not { } helm)
        {
            _bodach = null;
            return;
        }

        // No published distribution. Use a symmetric delay and choose uniformly from the six rows.
        double Period() => Math.Max(PresenceAuraStep, every + (2 * _random.NextDouble() - 1) * S(stats, BodachJitter) / 1000.0);
        var b = _bodach ??= new Apparition(helm, now) { Wait = Period() };
        double elapsed = Math.Max(0, now - b.Last);
        b.Last = now;
        var from = Walk.Cell(now);
        double power = 0, nearest = double.PositiveInfinity;
        int target = -1;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now) || !MonsterInPresence(i, now)) continue;
            var cell = MonsterCell(i, now);
            if (!ShotLineClear(from, cell)) continue;
            power += PowerOf(i);
            double distance = Distance(from, cell);
            if (distance < nearest) (target, nearest) = (i, distance);
        }
        if (target < 0) return;
        b.Wait -= elapsed * (1 + power * S(stats, BodachFaster) / 100.0);
        if (b.Wait > 0) return;
        b.Wait = Period();
        var aim = MonsterCell(target, now);
        var (shape, basis) = BodachAttacks[_random.Next(BodachAttacks.Length)];
        var cast = Poe2GeometryAttack.Place(shape, from, aim, (aim.X - from.X, aim.Y - from.Y));
        if (cast is null) return;
        var (low, high) = Poe2MonsterSkills.SpellHit(new(basis, 0.06, 0.8, 1.2), 0, Math.Max(1, _level), scale: 1);
        var hit = new HashSet<int>();
        foreach (var (delay, band) in Poe2GeometryAttack.Steps(cast))
            Schedule(now + delay, t =>
            {
                if (_bodach != b || _playerLife <= 0 || !WornFlag(BodachEvery)) return [];
                var sent = new List<byte[]>();
                var source = (_hitElements, _hitBy, _hitSourceSet);
                (_hitElements, _hitBy, _hitSourceSet) = (Poe2SkillKinds.Element.Physical, null, true);
                try
                {
                    for (int i = 0; i < _monsters.Count; i++)
                    {
                        if (hit.Contains(i) || !MonsterTargetable(i, t)) continue;
                        var cell = MonsterCell(i, t);
                        if (!Poe2GeometryAttack.Contains(cast, cell, MonsterBody(i).TargetingSize, band)
                            || !ShotLineClear(from, cell)) continue;
                        hit.Add(i);
                        int damage = WholeHit(PhysicalHitTaken(i, _random.Next(low, high + 1), t));
                        sent.AddRange(DamageMonster(i, damage, t, mitigated: true));
                    }
                }
                finally { (_hitElements, _hitBy, _hitSourceSet) = source; }
                return sent;
            });
    }
}
