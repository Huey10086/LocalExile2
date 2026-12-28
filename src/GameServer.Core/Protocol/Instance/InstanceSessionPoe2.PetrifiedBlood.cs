using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Reins of the Lord: "Gain Corrupted Blood equal to Life you lose" and "When Corrupted Blood reaches half your maximum Life, remove it to
/// gain Petrified Blood".
/// <para>The client's change of life (0x1421e9b20, over time 0x1421eb6e0) asks for the first at every loss, whatever its cause, and hands the
/// whole of it on: also a cost, a sacrifice and what Corrupted Blood itself takes.</para>
/// <para>Petrified Blood (KeywordPopups PetrifiedBlood): "a Buff which lasts for 10 seconds. It grants additional Armour equal to your
/// Unreserved maximum Life, and prevents 20% of the Life Loss that results from taking Hit damage, then causes you to lose 150% of the Life
/// Loss prevented this way over the next 4 seconds." The armour is of the base, under its increases (0x14272973d). This server reserves no
/// life, so the unreserved maximum is the maximum.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string PetrifiedBuff = "petrified_blood", PetrifiedPrevents = "petrified_blood_%_life_loss_from_hit_to_prevent",
        PetrifiedLoses = "petrified_blood_%_prevented_life_loss_to_lose_over_time", ArmourOfLife = "gain_armour_equal_to_%_unreserved_maximum_life";

    /// <summary>How long Petrified Blood lasts.</summary>
    public const double PetrifiedSeconds = 10;

    // After every loss of life, with what was lost.
    private void LostLife(int lost)
    {
        if (lost > 0 && _playerLife > 0 && S(CombatStatsLocked(observationTime), "gain_corrupted_blood_equal_to_life_you_lose") != 0) InflictPlayerBlood(lost);
    }

    private IEnumerable<byte[]> PetrifyTick(double now)
    {
        if (_playerBlood <= 0 || _playerLife <= 0 || _playerBlood < _maximumLife / 2.0
            || S(CombatStatsLocked(now), "remove_corrupted_blood_when_corrupted_blood_reaches_maximum_to_gain_petrified_blood") == 0) return [];
        _playerBlood = 0;
        return GrantSupportBuff(0, PetrifiedBuff, PetrifiedSeconds, now, (PetrifiedLoses, Poe2Build.Stat(0x3216), 150), (PetrifiedPrevents, Poe2Build.Stat(0x31d4), 20), (ArmourOfLife, Poe2Build.Stat(0x7307), 100));
    }
}
