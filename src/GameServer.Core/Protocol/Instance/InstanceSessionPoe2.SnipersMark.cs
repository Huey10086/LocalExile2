namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Sniper's Mark: "The next Critical Hit the target receives Activates the Mark, Consuming it to deal extra damage and grant you a
/// Frenzy Charge": that hit has enemy_additional_critical_strike_multiplier_against_self more of critical damage bonus. "with higher
/// Rarity monsters granting additional Charges": how many is in no stat the client has, so a monster of any rarity gives one here.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SnipersMark = "SnipersMarkPlayer";

    // The critical damage bonus (percent) of a hit on the marked monster.
    private int SnipersMarkBonus(int i, double now) => MarkedBy(i, SnipersMark, now) && SocketedSkill(SnipersMark) is uint skill
        ? (int)Math.Round(SkillStatBag(skill).GetValueOrDefault("enemy_additional_critical_strike_multiplier_against_self") * MarkEffectMore(i, SnipersMark, now)) : 0;

    // A critical hit landed on the i-th monster.
    private void ActivateSnipersMark(int i, double now)
    {
        if (!MarkedBy(i, SnipersMark, now) || SocketedSkill(SnipersMark) is not uint skill) return;
        _stormMessages.AddRange(GainSkillCharges(skill, ChargeTypePoe2.Frenzy, 1, now));
        _stormMessages.AddRange(MarkActivated(skill, i, now));
        if (SkillStatBag(skill).GetValueOrDefault("marks_avoid_consumption_when_first_activated") == 0 || !_markSpared.Add(i)) _stormMessages.AddRange(DropMark(i, now, SnipersMark));
    }
}
