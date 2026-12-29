using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blood-Soaked and Sand-Ingrained (KeywordPopups BloodSoaked, SandIngrained; buffs coated_in_blood, coated_in_sand): "If you are not in Blood
/// Stance, Skills that have extra effects when used in Blood Stance will Consume Blood-Soaked to behave as if you were." Those skills have the
/// type ConsumesCoating. always_coated_in_blood and always_coated_in_sand count as the buff and are not used up (0x141cdf756, 0x141cdf7ac). A
/// skill that behaves so is not used from Ready Stance: is_readied asks for the stances alone (0x1427cc850), is_coated_in_blood for either
/// (0x1427cc8a0).
/// <para>Of the unique swords: Elysium ("Gain Sand-Ingrained after using a Skill from Ready Stance"), Edge of Confluence ("after inflicting a
/// total of {0} Wind Blades", "+{0} Wind Blades" on unique enemies) and Hiltless. Hiltless adds its damage for each whole 10 Blood Loss to an
/// attack that consumed a blood coating (0x142673c9e; 0x66666667 with a shift of 2).</para>
/// <para>Blood Loss on the player (KeywordPopups BloodLoss): all physical damage over time taken, never more than the life missing. Inferred:
/// what the energy shield took of it counts; the blood loss is the one of when the attack begins, so not yet what this attack itself costs;
/// Hiltless's damage is no hit. Not here: the buff blood_loss_tracker, and always_coated_in_blood's, which no client has been sent.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string CoatedDamageLeast = "skills_that_consume_coatings_minimum_added_physical_damage_per_10_blood_loss_you_have",
        CoatedDamageMost = "skills_that_consume_coatings_maximum_added_physical_damage_per_10_blood_loss_you_have";

    private (uint Skill, bool Blood, bool Sand) _coatedUse;
    private int _bladesForSand;
    private double _playerBloodLoss;

    /// <summary>The Blood Loss on the player.</summary>
    public double PlayerBloodLost { get { lock (_lock) return BloodLost(); } }

    /// <summary>Whether the player's current action behaves as from Blood Stance and from Sand Stance.</summary>
    internal (bool Blood, bool Sand) UsedInStances { get { lock (_lock) return (_usedBlood, _usedSand); } }

    // Life regained takes it off for good.
    private double BloodLost() => _playerBloodLoss = Math.Clamp(_playerBloodLoss, 0, Math.Max(0, _maximumLife - _playerLife));

    private void LosesBlood(double physical)
    {
        BloodLost();
        if (_playerLife > 0) _playerBloodLoss += Math.Max(0, physical);
    }

    private bool Coated(string buff, double now) => HasBuff(PlayerId, buff, now) || BagStat("always_" + buff) != 0;

    // A use begins: which coatings it will consume.
    private void BeginCoatedUse(uint skillId, double now)
    {
        bool consumes = GemOf(skillId)?.Gem.Is("ConsumesCoating") == true, stands = InStance(now);
        _coatedUse = consumes ? (skillId, !(stands && _stance!.Blood) && Coated(BloodSoaked, now), !(stands && _stance!.Sand) && Coated(SandIngrained, now)) : default;
    }

    // Its action starts.
    private void ConsumeCoatings(uint skillId, double now)
    {
        if (_coatedUse.Skill != skillId || skillId == 0) return;
        var (_, blood, sand) = _coatedUse;
        (_usedBlood, _usedSand) = (_usedBlood || blood, _usedSand || sand);
        foreach (string buff in new[] { blood ? BloodSoaked : null, sand ? SandIngrained : null }.OfType<string>())
            if (HasBuff(PlayerId, buff, now) && BagStat("always_" + buff) == 0 && !(BagStat("chance_to_not_consume_coating_%") is > 0 and var keeps && Rolled(keeps / 100.0)))
                _stormMessages.AddRange(RemoveBuff(PlayerId, buff));
    }

    private void AfterCoatedUse(uint skillId, bool readied, double now)
    {
        var effect = GemOf(skillId)?.Gem.Effect;
        bool attack = effect?.Is("Attack") == true || skillId == Poe2StartingSkills.WeaponAttackId;
        if (readied && (effect is not null || attack) && BagStat("gain_coated_in_sand_after_readied_skill_use") != 0) _stormMessages.AddRange(GainSand(now));
        if (attack && BagStat("unique_take_damage_equal_to_%_of_maximum_life_inflicting_blood_loss_when_you_use_an_attack") is > 0 and var share)
        {
            int taken = (int)(_maximumLife * (long)share / 100);
            _stormMessages.AddRange(DamageYourself(Poe2DamageType.Physical, taken, now));
            LosesBlood(CombatRules ? DotTaken(Poe2DamageType.Physical, taken, now) : taken);
        }
    }

    private IEnumerable<byte[]> GainSand(double now) => ApplyBuff(PlayerId, SandIngrained, double.PositiveInfinity, now);

    // The added damage of an attack that consumed Blood-Soaked.
    private (int Least, int Most) BloodSoakedDamage(AttackUse use)
    {
        if (!_coatedUse.Blood || _coatedUse.Skill != use.SkillId || use.ByTotem || use.Actor is not null || BagStat(CoatedDamageMost) is not (> 0 and var most)) return default;
        int tens = (int)BloodLost() / 10;
        return (tens * BagStat(CoatedDamageLeast), tens * most);
    }

    // What a hit that inflicts Wind Blades inflicts more on a unique enemy, and the Sand-Ingrained their number gives.
    private int BladesOnUnique(int i) =>
        _monsters[i].Object.Rarity == MonsterRarity.Unique ? BagStat("wind_blade_skills_apply_x_additional_wind_blades_to_unique_enemies") : 0;

    private IEnumerable<byte[]> SandOfBlades(int inflicted, double now)
    {
        if (BagStat("gain_sand_ingrained_after_applying_x_wind_blades") is not (> 0 and var each)) { _bladesForSand = 0; return []; }
        _bladesForSand += inflicted;
        if (_bladesForSand < each) return [];
        _bladesForSand %= each;
        return GainSand(now);
    }

    // ---- Lifesprig ----

    private const string OvergrowsNext = "overgrow_next_plant_skill_after_spending_200_mana";
    private const int OvergrowMana = 200;
    private int _manaForPlants;
    private uint _overgrownUse;

    // A skill is paid for. Inferred: the mana a Plant skill itself costs counts towards the one after it, and what goes beyond 200 is lost.
    private void NotePlantUse(uint skillId)
    {
        if (GemOf(skillId)?.Gem.Is("Plant") != true || _spellChannel?.SkillId == skillId) return;   // a channel goes on as it began
        _overgrownUse = BagStat(OvergrowsNext) != 0 && _manaForPlants >= OvergrowMana ? skillId : 0;
        if (_overgrownUse != 0) _manaForPlants = 0;
        else if (BloomOvergrows && _inBloom) _overgrownUse = skillId;
    }

    // Whether what a skill's last use grows is Overgrown from the start.
    private bool GrowsOvergrown(uint skillId) => skillId != 0 && _overgrownUse == skillId;

    private void ManaForPlants(int spent) => _manaForPlants = BagStat(OvergrowsNext) != 0 ? Math.Min(OvergrowMana, _manaForPlants + spent) : 0;
}
