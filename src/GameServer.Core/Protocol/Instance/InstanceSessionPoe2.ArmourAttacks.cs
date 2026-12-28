namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The attacks that unique armour grants, by hand as a gem's: Crushing Fear of Horror's Flight, whose kill sends out a shockwave, and Guillotine of the Apron of Emiran, "Manifest the Executioner's guillotine to
/// Slam your target after a short delay, dealing immense Bleeding damage and Culling enemies if their life is low enough".
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private double _executionerUntil = double.NegativeInfinity;

    // Crushing Fear: "When this skill kills an enemy you draw out their final fears, crushing them to create a shockwave", with 10 % more
    // damage and 5 % more area "per Power of killed target". The strike's kills only: the shockwave's own have no target (inferred).
    private const string FearNova = "CrushingFearNovaPlayer";

    private IEnumerable<byte[]> CrushFears(AttackUse use, int i, double now)
    {
        double power = PowerOf(i);
        var nova = Weaker(use, 1 + use.Value(1, "crushing_fear_damage_+%_final_per_power_of_culled_enemy") * power / 100)
            with { AreaMore = (int)Math.Round(use.Value(1, "crushing_fear_area_of_effect_+%_final_per_power_of_culled_enemy") * power) };
        return AttackArea(nova, 1, MonsterCell(i, now), SetRadius(nova, 1), now);
    }

    // KeywordPopups Executioner: "grants 100% increased Culling Strike Threshold and 100% increased Damage with Hits against Enemies that
    // are on Low Life. It lasts for 20 seconds by default."
    private List<byte[]> GiveExecutioner(double seconds, double now) => SetStacks(ExecutionerBuff, 1, 1, seconds, now,
        ("base_culling_strike_threshold_+%", Poe2Build.Stat(18738), 100), ("damage_vs_enemies_on_low_life_+%", Poe2Build.Stat(2529), 100));

    // "{0}% chance per enemy Power to gain Executioner for 20 seconds on Killing Blow": of the skill's own hits. One that an item gives for good stays.
    private List<byte[]> ExecutionerOnKill(int i, Dictionary<string, int> skill, double now)
    {
        if (skill.GetValueOrDefault("gain_executioner_buff_chance_%_per_monster_power_on_killing_blow") is not (> 0 and var each)
            || !Roll((int)(each * PowerOf(i))) || HasBuff(PlayerId, ExecutionerBuff, now) && now >= _executionerUntil) return [];
        _executionerUntil = now + 20;
        return GiveExecutioner(20, now);
    }
}
