namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The nodes of Necrotic Poison (KeywordPopups NecroticPoison; the client has no reader of their stats, the numbers are the texts'):
/// Infused Edge, "Recover {0}% of maximum Mana on kill against enemies affected by Necrotic Poison"; Instilled Venom, "{0}% chance to Wither
/// on Hit for 4 seconds per Necrotic Poison on targets"; Necrosectomy, "{0}% increased Impale Magnitude per Necrotic Poison on target, up to a
/// maximum of {1}%". Inferred: a hit counts those on the target when it is worked out, with what the hit itself has put there by then.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Those of gas clouds too: one kind to the player, two keys here.
    private static bool IsNecrotic(SpellDot d) => d.Key.StartsWith(NecroticPoison + ":", StringComparison.Ordinal) || d.Key.StartsWith(GasPoison + ":", StringComparison.Ordinal);

    private int NecroticPoisonsOn(int i, double now) => _spellDots.Count(d => d.Monster == i && now < d.Until && IsNecrotic(d));

    private int NecroticImpale(int i, Func<string, int> stat, double now) =>
        stat("necrosectomy_passive_impale_magnitude_+%_per_necrotic_poison_on_target_up_to_cap") is not 0 and var each
            ? Math.Min(each * NecroticPoisonsOn(i, now), stat("necrosectomy_passive_impale_magnitude_+%_per_necrotic_poison_on_target_cap")) : 0;

    // A chance over 100 % is one Withered, as no text calls it surpassing.
    private IEnumerable<byte[]> WitherByNecrotic(int i, IReadOnlyDictionary<string, int> stats, uint skillId, double now) =>
        stats.GetValueOrDefault("withered_%_chance_to_inflict_per_necrotic_poison_on_targets") is > 0 and var each && Chance(each * NecroticPoisonsOn(i, now)) ? Wither(i, 4, skillId, now) : [];

    private IEnumerable<byte[]> ManaOfNecroticKill(int i, IReadOnlyDictionary<string, int> stats, double now) =>
        stats.GetValueOrDefault("recover_%_maximum_mana_on_killing_enemy_afflicted_with_necrotic_poison") is > 0 and var share && NecroticPoisonsOn(i, now) > 0
            ? RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * share / 100.0) : [];

    // ---- The stances' buffs ----

    private const string BloodChampion = "bloodthirsty_gladiator", SandChampion = "skilled_gladiator", MasterOfTheArena = "gladiators_prowess";

    // "Gain Champion of ... for {0} seconds when you enter a Blood / Sand Stance", "When you have both ... become a Master of the Arena for {0}
    // seconds instead": KeywordPopups BloodGladiator, SandGladiator and MasterGladiator have the numbers, BuffDefinitions 3472 to 3474 the stats.
    internal IEnumerable<byte[]> ChampionsOfStance(bool blood, bool sand, double now)
    {
        if (HasBuff(PlayerId, MasterOfTheArena, now)) return [];
        List<byte[]> sent = [];
        if (blood && BagStat("gain_bloodthirsty_gladiator_for_x_ms_when_enterring_blood_stance") is > 0 and var red)
            sent.AddRange(GrantSupportBuff(0, BloodChampion, red / 1000.0, now, ("faster_bleed_%", 8421, 10), ("physical_damage_reduction_rating_+%", 112, 30)));
        if (sand && BagStat("gain_skilled_gladiator_for_x_ms_when_enterring_sand_stance") is > 0 and var yellow)
            sent.AddRange(GrantSupportBuff(0, SandChampion, yellow / 1000.0, now, ("skill_speed_+%", 19626u, 10), ("evasion_rating_+%", 115, 30)));
        if (BagStat("gain_gladiators_prowess_for_x_ms_when_you_have_both_bloodthirsty_gladiator_and_skilled_gladiator") is not (> 0 and var both)
            || !HasBuff(PlayerId, BloodChampion, now) || !HasBuff(PlayerId, SandChampion, now)) return sent;
        foreach (string buff in new[] { BloodChampion, SandChampion })
        {
            _supportBuffs.Remove(buff);
            sent.AddRange([.. RemoveBuff(PlayerId, buff), .. GiveSpiritStats(buff, now)]);
        }
        sent.AddRange(GrantSupportBuff(0, MasterOfTheArena, both / 1000.0, now, ("skill_speed_+%", 19626u, 15), ("faster_bleed_%", 8421, 15),
            ("evasion_and_physical_damage_reduction_rating_+%", 1068, 30)));
        return sent;
    }
}
