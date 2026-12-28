using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shadow Extraction (build 27491293): "Spin forward, Hitting targets around you twice. Hitting an enemy that is Engulfed in Darkness
/// Consumes the Debuff, manifesting a Shade that backstabs the enemy." It hits at each contact of its clip: two with one weapon,
/// three with two.
/// <para>shadow_extraction.geal: the Shade appears 37 to 47 cells behind the enemy, at least 3 from other Shades, and attacks 650 ms
/// later. The attack (class ShadowExtractionBackstab_, 0x1420381f0: one of three clips by the action's roll) is a strike that dashes to the
/// enemy.</para>
/// <para>KeywordPopups Engulfed in Darkness: Rare enemies can have it consumed one time more, Unique ones two times.</para>
/// Ours: "behind" is on the far side from the player, and it strikes the enemy alone. Open: the way the player spins forward, and the second hit
/// of a Shade with two weapons.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShadowExtraction = "ShadowExtractionPlayer", Backstab = "ShadowExtractionBackstabPlayer", ConsumesEngulfed = "base_consume_engulfed_in_darkness_on_hit";

    /// <summary>shadow_extraction.geal (cells, seconds).</summary>
    public const double BackstabCells = 37, BackstabMoreCells = 10, BackstabDelay = 0.65, BackstabsApart = 3;

    // How often the darkness on a monster was consumed.
    private readonly Dictionary<int, int> _engulfedConsumed = [];

    /// <summary>How often the darkness on an enemy can be consumed.</summary>
    public static int EngulfedUses(MonsterRarity rarity) => ConsumptionsOf(rarity);

    private void SpinExtraction(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double swing, double seconds, double[] contacts, int stun)
    {
        var (min, max) = use.Damage(0);
        for (int k = 0; k < contacts.Length; k++)
            _skillHits.Add(new(swing + contacts[k], from, null, use.Weapon.Range / UnitsPerCell + ReachSlack, false, min, max, stun, null, 0, Use: use, Set: 0,
                Swing: SwingOf(ShadowExtraction, seconds, aim, use.Weapon.Range, k, contacts.Length)));
    }

    // Takes the darkness off a monster once: it explodes and leaves its remnant.
    private IEnumerable<byte[]> ConsumeEngulfed(int i, double now)
    {
        if (!_engulfed.TryGetValue(i, out var on) || now >= on.Until) return [];
        int consumed = _engulfedConsumed.GetValueOrDefault(i) + 1;
        List<byte[]> sent = [];
        if (consumed < EngulfedUses(_monsters[i].Object.Rarity)) _engulfedConsumed[i] = consumed;
        else
        {
            _engulfed.Remove(i);
            _engulfedConsumed.Remove(i);
            if (on.Shown is { } shown) sent.Add(EndEngulf(on.Use, shown.Skill, shown.Sequence, explodes: true));   // its last explosion ends the client's action
            sent.AddRange(RemoveBuff(MonsterId(i), EngulfedBuff));
            sent.AddRange(RemoveBuff(MonsterId(i), BlindBuff));
        }
        return [.. sent, .. ExplodeEngulfed(on.Use, i, now)];
    }

    private IEnumerable<byte[]> ExplodeEngulfed(AttackUse use, int i, double now)
    {
        var cell = MonsterCell(i, now);
        LeaveDarknessRemnant(cell, use.Value(0, "base_remnant_duration_ms") / 1000.0 * use.Modifiers.DurationMultiplier, use.SkillId, now);
        return AttackArea(use, 0, cell, SetRadius(use, 0), now);
    }

    // After an attack's hit on a monster.
    private IEnumerable<byte[]> ExtractShade(AttackUse use, int set, int i, double now)
    {
        if (!use.Has(set, ConsumesEngulfed) || !_engulfed.TryGetValue(i, out var on) || now >= on.Until) return [];
        var sent = ConsumeEngulfed(i, now).ToList();
        if (use.Gem.Effect.Id == ShadowExtraction) sent.AddRange(BackstabWithShade(use.SkillId, i, now));
        return sent;
    }

    private IEnumerable<byte[]> BackstabWithShade(uint skillId, int i, double now)
    {
        (int X, int Y) enemy = MonsterCell(i, now), player = Walk.Cell(now);
        double x = enemy.X - player.X, y = enemy.Y - player.Y, length = Math.Sqrt(x * x + y * y);
        if (length == 0) (x, length) = (1, 1);
        double far = BackstabCells + _random.NextDouble() * BackstabMoreCells;
        (int X, int Y) Behind(double cells) => PlayerMoveEnd(enemy, ((int)Math.Round(x / length * cells), (int)Math.Round(y / length * cells)), cells + 1);
        var cell = Behind(far);
        for (double nearer = far; nearer > BackstabsApart && StandingShades().Any(o => Distance(MinionCell(o, now), cell) < BackstabsApart); nearer--) cell = Behind(nearer);
        var before = StandingShades().LastOrDefault();
        var sent = CreateShade(skillId, cell, now).ToList();
        if (StandingShades().LastOrDefault() is not { } shade || shade == before) return sent;
        Schedule(now + BackstabDelay, t =>
        {
            if (shade.Life <= 0 || !_minions.Contains(shade) || !MonsterAlive(i)) return [];
            var from = MinionCell(shade, t);
            var at = MonsterCell(i, t);
            return ShadeActs(shade, skillId, Backstab, (at.X - from.X, at.Y - from.Y), t, (use, _) => DashEnd(from, at, use), (_, _, _) => [i], MonsterId(i));
        });
        return sent;
    }
}
