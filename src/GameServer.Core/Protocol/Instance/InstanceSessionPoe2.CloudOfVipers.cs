using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Cloud of Vipers: "Supports Skills that create Poisonous gas clouds, causing them to be riddled with vipers that periodically bite enemies, damaging and
/// Slowing them". Its skill (CloudOfVipersAttackPlayer, CloudOfVipersSpellPlayer) has Entangle's vine in other words: a viper each
/// cloud_of_vipers_apply_vipers_every_X_ms, cloud_of_vipers_maximum_number_of_vipers_allowed on an enemy, each a slow of its own for
/// cloud_of_vipers_vine_duration_ms, drawn by the same buff class (EntangleVine).
/// </summary>
/// <remarks>Inferred, as for the vines: a viper takes the enemy in the cloud with the fewest of them, the nearest to the middle first, bites once, as it
/// attaches, and their slows add up. Inferred: the first comes one interval after the cloud; a viper holds on for its time also outside.</remarks>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is told of the vipers: on unless <c>Game_POE2_CLOUD_OF_VIPERS=0</c>. Not seen in the real client yet.</summary>
    public bool CloudOfVipersShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLOUD_OF_VIPERS") != "0";

    /// <summary>SkillArtVariations' row `cloud_of_vipers`.</summary>
    private const uint VipersArt = 963;

    /// <summary>The vipers that hold the monster.</summary>
    public int VipersOn(int i) { lock (_lock) return _vines.Count(v => v.Monster == i && v.Viper); }

    // The vipers of a gas cloud that has just come: `radius` is null when it is gone.
    private void RiddleWithVipers(uint skillId, SkillModifiers m, (int X, int Y) at, Func<double, double?> radius, double now)
    {
        if (m.Stat("poison_clouds_trigger_cloud_of_vipers") == 0 || Matching(m, "CloudOfVipersAttackPlayer", "CloudOfVipersSpellPlayer") is not { } gem
            || Ready(skillId, gem, at, now) is not { } vipers || !Take(vipers, now)) return;
        double every = vipers.Stat("cloud_of_vipers_apply_vipers_every_X_ms") / 1000.0, lasts = vipers.Stat("cloud_of_vipers_vine_duration_ms") / 1000.0;
        int most = vipers.Stat("cloud_of_vipers_maximum_number_of_vipers_allowed"), slow = vipers.Stat("cloud_of_vipers_base_movement_speed_+%_final_per_applied_stack");
        if (every > 0) Schedule(now + every, Bite);

        IEnumerable<byte[]> Bite(double t)
        {
            var sent = new List<byte[]>();
            if (radius(t) is not { } reach) return sent;
            Schedule(t + every, Bite);
            int Has(int i) => _vines.Count(v => v.Monster == i && v.Viper && t < v.Until);
            var bitten = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, at, reach, t) && Has(i) < most)
                .OrderBy(Has).ThenBy(i => Distance(MonsterCell(i, t), at)).Cast<int?>().FirstOrDefault();
            if (bitten is not { } k) return sent;
            Attach(k, (at.X, at.Y), double.PositiveInfinity, lasts, slow, "cloud_of_vipers_attached_viper", VipersArt, skillId, sent, t, viper: true);
            sent.AddRange(vipers.Hit(k, at, t));
            return sent;
        }
    }
}
