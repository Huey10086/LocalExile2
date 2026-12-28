using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Fragments of Divinity, which The Ordained makes: "Create a Fragment of Divinity in your Presence every 4 seconds"; "Divine
/// Fragments last 10 seconds" (KeywordPopups DivineFragment). Righteous Descent consumes one "near you or the targeted location ... when
/// you leap to become Empowered, dealing more damage and granting life and mana recovery. This skill does not use up its Cooldown when
/// empowered" (ActiveSkills): its second stat set. Ours: a fragment lies anywhere in the Presence, and "near" is the skill's own area.</summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string RighteousDescent = "RighteousDescentPlayer", FragmentStat = "manifest_a_fragment_of_divinity_in_your_presence_every_4_seconds";
    // MiscAnimated DivineFragment.
    private const string FragmentModel = "Metadata/Effects/Spells/supports/ChallengersAscent/Fragment.ao";
    private const double FragmentEverySeconds = 4, FragmentSeconds = 10, FragmentRecoverySeconds = 2;

    private readonly List<(uint Id, (int X, int Y) Cell, double Until)> _divineFragments = [];
    private double _nextFragment = double.NaN;

    /// <summary>The Fragments of Divinity that lie at <paramref name="now"/>.</summary>
    public IReadOnlyList<(int X, int Y)> DivineFragments(double now) { lock (_lock) return [.. _divineFragments.Where(f => now < f.Until).Select(f => f.Cell)]; }

    private IEnumerable<byte[]> FragmentTick(Dictionary<string, int> s, double now)
    {
        _divineFragments.RemoveAll(f => now >= f.Until);
        if (S(s, FragmentStat) == 0 || _playerLife <= 0) { _nextFragment = double.NaN; yield break; }
        if (double.IsNaN(_nextFragment)) _nextFragment = now + FragmentEverySeconds;
        if (now < _nextFragment) yield break;
        _nextFragment += FragmentEverySeconds;
        var at = Walk.Cell(now);
        for (int tries = 0; tries < 20; tries++)
        {
            double angle = _random.NextDouble() * 2 * Math.PI, far = PresenceCells() * Math.Sqrt(_random.NextDouble());
            var cell = ((int)(at.X + Math.Cos(angle) * far), (int)(at.Y + Math.Sin(angle) * far));
            if (_walkable is { } walkable && !walkable(cell.Item1, cell.Item2)) continue;
            var body = new ServerObjectPoe2(ReleasedEffectType, cell.Item1, cell.Item2, ["Positioned", "BaseEvents", "Animated"], Model: FragmentModel);
            var (id, create) = SpawnObject(ReleasedEffectType, body.Blob(), now, FragmentSeconds);
            _divineFragments.Add((id, cell, now + FragmentSeconds));
            yield return create;
            break;
        }
    }

    // The fragment that a Righteous Descent from here to there consumes: the nearest to either.
    private bool TakeFragment(Poe2Gems.Gem gem, Poe2Gems.Combat? combat, (int X, int Y) from, (int X, int Y) to, double now)
    {
        if (gem.Effect.Id != RighteousDescent || _divineFragments.Count == 0) return false;
        double Far((int X, int Y) cell) => Math.Min(Distance(cell, from), Distance(cell, to));
        double near = AreaCells(gem.Effect.Stat(combat, 0, "active_skill_base_area_of_effect_radius"));
        var close = _divineFragments.Where(f => now < f.Until && Far(f.Cell) <= near).OrderBy(f => Far(f.Cell)).ToList();
        if (close.Count == 0) return false;
        _divineFragments.Remove(close[0]);
        _removals.RemoveAll(r => r.Id == close[0].Id);
        _removals.Add((now, close[0].Id));
        void Recover(byte pool, int most, string stat)
        {
            double amount = most * gem.Effect.Stat(combat, 1, stat) / 100.0;
            if (amount <= 0) return;
            if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
            _recoup.Add(new Recoup { Pool = pool, Left = amount, PerSecond = amount / FragmentRecoverySeconds });
        }
        if (Poe2PassiveStats.LifeRecoveryAllowed(CombatStatsLocked(now))) Recover(InstanceCombatPoe2.LifePool, _maximumLife, "recover_%_of_life_over_2_seconds_when_consuming_a_divine_fragment");
        Recover(InstanceCombatPoe2.ManaPool, _maximumMana, "recover_%_of_mana_over_2_seconds_when_consuming_a_divine_fragment");
        return true;
    }
}
