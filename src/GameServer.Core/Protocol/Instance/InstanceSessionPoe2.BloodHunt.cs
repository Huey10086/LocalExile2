using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blood Hunt: "Lunge at a target and skewer them. Hitting an enemy that has suffered Blood Loss will cause a blood explosion and also Consume
/// Bleeding." By the gem's own texts "Enemies lose Life equal to 25 % of Consumed Blood Loss" and the explosion has "10 % more area of effect
/// per {X} Blood Loss Consumed, up to 500 %".
/// <para>Inferred: the enemies that lose Life are those the explosion reaches, the area grows by whole steps of X, and all of the enemy's Blood Loss
/// is consumed.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BloodHuntBurst = "BloodHuntExplosionPlayer";

    /// <summary>The most the explosion's area grows by (percent; blood_hunt_skill_area_of_effect_+%_final_per_X_blood_loss_consumed_up_to_500%).</summary>
    public const int BloodHuntMostArea = 500;

    // The Blood Loss a hit of Blood Hunt finds, before it strikes.
    private double BloodFound(AttackUse use, int set, int i) =>
        set == 0 && use.Count > 1 && use.Id(1) == BloodHuntBurst && _bloodLoss.GetValueOrDefault(i) is var blood && blood >= Math.Max(1, use.Value(0, "blood_hunt_X_blood_loss_consumed_to_explode")) ? blood : 0;

    private IEnumerable<byte[]> HuntBlood(AttackUse use, int i, double blood, double now)
    {
        const int Burst = 1;
        var cell = MonsterCell(i, now);
        _bloodLoss.Remove(i);
        var sent = new List<byte[]>();
        if (_spellDots.RemoveAll(d => d.Monster == i && d.Key == "bleeding") > 0)
        {
            _bleedingConsumedAt = now;
            sent.AddRange(HideBuff(MonsterId(i), "bleeding", now));
        }
        int each = Math.Max(1, use.Value(Burst, "blood_hunt_X_blood_loss_consumed_for_skill_area_of_effect_+%_final"));
        double more = Math.Min(BloodHuntMostArea, Math.Floor(blood / each) * use.Value(Burst, "blood_hunt_skill_area_of_effect_+%_final_per_X_blood_loss_consumed_up_to_500%"));
        double radius = SetRadius(use, Burst) * Math.Sqrt(1 + more / 100);
        int life = (int)Math.Round(blood * use.Value(Burst, "blood_hunt_explosion_%_blood_loss_to_deal_as_life_loss") / 100.0, MidpointRounding.AwayFromZero);
        var reached = Enumerable.Range(0, _monsters.Count).Where(k => _monsterLife[k] > 0 && InArea(k, cell, radius + AreaSlack, now)).ToList();
        sent.AddRange(AttackArea(use, Burst, cell, radius, now));
        foreach (int k in reached)
            if (life > 0 && _monsterLife[k] > 0) sent.AddRange(DamageMonster(k, life, now, mitigated: true));
        return sent;
    }
}
