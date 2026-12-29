using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blood Rage: "Overcome the fury of battle to consume all your current Rage to gain Frenzy Charges." By its own text it has a Surpassing
/// Chance of 5 % for each Rage consumed: one charge for each full 100 %, and the rest is the chance of one more (KeywordPopups Surpassing).
/// <para>Inferred: that it cannot be used without Rage (its type HasUsageCondition).</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BloodRage = "BloodRagePlayer";

    private static void RegisterBloodRage(SkillRegistryPoe2 registry) =>
        registry.Add(BloodRage, new SkillBehaviourPoe2((s, cast) => s.RageIntoCharges(cast)) { Held = false });

    private IEnumerable<byte[]> RageIntoCharges(SkillCastPoe2 cast)
    {
        double contact = PlayerContacts(BloodRage, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
        Schedule(cast.Start + contact, t =>
        {
            var sent = new List<byte[]>();
            int rage = _rage;
            if (rage <= 0 || !SpendRage(rage, t, sent)) return sent;
            int chance = rage * SkillStatBag(cast.SkillId).GetValueOrDefault("blood_rage_surpassing_chance_%_to_gain_frenzy_charge_per_rage_consumed");
            int charges = chance / 100 + (ChargeRandom.Next(100) < chance % 100 ? 1 : 0);
            if (charges > 0) sent.AddRange(GainSkillCharges(cast.SkillId, ChargeTypePoe2.Frenzy, charges, t));
            return sent;
        }, cancellable: true);
        return [];
    }
}
