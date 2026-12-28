using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Weaknesses (KeywordPopups Weakness, RevealWeakness; build 27491293), revealed on Rare and Unique enemies by the Amazon's Predatory
/// Instinct and by The Master's Reach: parts of an enemy's life that "occupy a total of 45% of the enemy's maximum Life (but in random segments)". "While the enemy's
/// current Life is within a highlighted segment ... they are considered to have an Open Weakness", and then "take 20% more damage from you";
/// Predatory Instinct has 25% more against them, In for the Kill speed while one is in the Presence.
/// <para>From the web (poe2wiki, Open Weakness): three or four segments. Ours: either as likely, all of an enemy's equally long, none over
/// another, anywhere on the bar. Inferred: the two "more" multiply, and hold for hits, as the other ones against a kind of enemy do.</para>
/// The client is told of them only with Game_POE2_UNTRIED=weaknesses (<see cref="InstanceTasksPoe2.AddWeaknesses"/>): no client was sent them.
/// Not here: Weaknesses that are inflicted.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const int RevealedWeaknessPercent = 45, OpenWeaknessMorePercent = 20;
    private const string RevealsWeakness = "bloodlust_reveal_weakness", WeaknessGives = "in_for_the_kill";

    private readonly Dictionary<int, (float From, float To)[]> _weaknesses = [];

    /// <summary>What lays out the segments: its own rolls, so that the damage rolls do not move.</summary>
    public Random WeaknessRandom { get; set; } = new(845);

    /// <summary>The revealed segments of the i-th monster, as shares of its maximum life; none before the first look at it.</summary>
    public IReadOnlyList<(float From, float To)> WeaknessesOf(int i) { lock (_lock) return _weaknesses.GetValueOrDefault(i) ?? []; }

    private static bool Reveals(Dictionary<string, int> stats) => S(stats, RevealsWeakness) != 0 || S(stats, "unique_reveal_weakness") != 0;

    private bool OpenWeakness(int i, int? life = null)
    {
        if (!_weaknesses.TryGetValue(i, out var segments) || SpellMaximumLife(i) is not (> 0 and var most)) return false;
        double at = (life ?? _monsterLife[i]) / (double)most;
        return at > 0 && segments.Any(s => at >= s.From && at <= s.To);
    }

    private double OpenWeaknessMore(int i, Dictionary<string, int> stats) => !Reveals(stats) || _hitBy is not null || !OpenWeakness(i) ? 1
        : (1 + OpenWeaknessMorePercent / 100.0) * (1 + S(stats, "damage_+%_final_against_bloodlusting_enemies") / 100.0);

    // The Master's Reach: "Eat a Soul when you Hit an enemy with an Open Weakness", by the life it had before the hit.
    private IEnumerable<byte[]> SoulOfWeakness(int i, int before, Dictionary<string, int> stats, double now) =>
        S(stats, "gain_soul_eater_when_hitting_a_rare_or_unique_enemy_that_has_open_weakness") != 0 && OpenWeakness(i, before) ? EatSouls(1, now) : [];

    // "{0}% of damage taken from enemies with an Open Weakness Recouped as Life", beside what else is recouped (0 to 100 % of its own: the text's).
    private void WeaknessRecoups(int monster, int damage, double now)
    {
        if (damage <= 0 || monster < 0 || !Poe2PassiveStats.Enabled || BagStat("recoup_%_of_damage_taken_from_enemies_with_open_weakness_as_life") is not (> 0 and var share) || !OpenWeakness(monster)) return;
        double amount = damage * share / 100.0, seconds = Poe2PassiveStats.Recoup(PassiveStatBag(), life: true).Seconds;
        if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
        _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.LifePool, Left = amount, PerSecond = amount / seconds });
    }

    private static (float From, float To)[] LayWeaknesses(Random random)
    {
        int count = 3 + random.Next(2);
        double length = RevealedWeaknessPercent / 100.0 / count, free = 1 - RevealedWeaknessPercent / 100.0;
        // Where each begins in the bar without the ones before it.
        double[] gaps = [.. Enumerable.Range(0, count).Select(_ => random.NextDouble() * free).Order()];
        return [.. gaps.Select((g, k) => ((float)(g + k * length), (float)(g + (k + 1) * length)))];
    }

    private IEnumerable<byte[]> WeaknessTick(double now)
    {
        bool reveals = Poe2PassiveStats.Enabled && Reveals(PassiveStatBag());
        if (!reveals && _spiritStats.GetValueOrDefault(WeaknessGives) is null) return [];
        var sent = new List<byte[]>();
        bool near = false;
        for (int i = 0; reveals && i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !MonsterRareOrUnique(i)) continue;
            if (!_weaknesses.ContainsKey(i))
            {
                _weaknesses[i] = LayWeaknesses(WeaknessRandom);
                if (Untried.Contains(WeaknessesShown)) sent.Add(InstanceTasksPoe2.AddWeaknesses(MonsterId(i), _weaknesses[i]));
            }
            near |= InPresence(i, now) && OpenWeakness(i);
        }
        int walk = near && _playerLife > 0 ? BagStat("movement_speed_+%_against_bloodlusting_enemies") : 0, speed = near && _playerLife > 0 ? BagStat("skill_speed_+%_against_bloodlusting_enemies") : 0;
        sent.AddRange(walk == 0 && speed == 0 ? GiveSpiritStats(WeaknessGives, now)
            : GiveSpiritStats(WeaknessGives, now, ("base_movement_velocity_+%", 173, walk), ("skill_speed_+%", Poe2Build.Stat(19624), speed)));
        return sent;
    }
}
