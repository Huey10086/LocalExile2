using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The keystones of Undying Hate (1.0). Sacrifice of Blood: "Regenerate 1 Life per second per 16 Life spent in the past 4 seconds",
/// 60 a minute for every whole 16 (total_base_life_regeneration_rate_per_minute 0x14264dbf0, run with life_spent_recently), before the
/// increases of life regeneration; its dearer skills are in <see cref="Poe2PassiveStats.Costs"/>. Spent is what skills cost.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const double LifeSpentSeconds = 4;
    private readonly List<(double At, int Life)> _lifeSpent = [];

    private void SpentLife(int life, double now)
    {
        if (Keystone(Poe2PassiveStats.TecrodsBrutality)) _lifeSpent.Add((now, life));
    }

    private int SpentLifeRegeneration(IReadOnlyDictionary<string, int> s, double now)
    {
        if (_lifeSpent.Count == 0) return 0;
        _lifeSpent.RemoveAll(l => now - l.At >= LifeSpentSeconds);
        return S(s, Poe2PassiveStats.TecrodsBrutality) != 0 ? _lifeSpent.Sum(l => l.Life) / 16 * 60 : 0;
    }
}
