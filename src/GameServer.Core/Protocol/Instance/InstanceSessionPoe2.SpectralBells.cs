using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What the player's hit on a bell of Hollow Focus sets off (ActiveSkills hollow_focus, build 27491293): "The bells are themselves
/// always Primed for Stun, they can be Culled, and Hits against them are always Critical Hits." A critical hit counts for the effects "on
/// Critical Hit" that need no enemy (Blazing Critical, Hollow Resonance, Elemental Expression). A culling strike culls the bell: Killing Palm
/// gains its charge and dashes on to the next cullable target. Inferred: a bell, which has no rarity, gives what a normal enemy gives
/// (skill_grant_X_power_charges_against_normal_and_magic_monsters). Not here: Staggering Palm's Heavy Stun of a bell, and Devour of one.</summary>
public sealed partial class InstanceSessionPoe2
{
    private List<byte[]> AfterSpectralBell(StandingObject bell, AttackUse by, int set, double now)
    {
        if (_hitBy is not null || by.Actor is not null) return [];
        List<byte[]> sent = [.. BlazingCritical(by.SkillId, now)];
        OnOwnCritical(by.SkillId, null, bell.Cell, IsMelee(by.Gem) && !by.Has(set, "attack_is_not_melee_override"), now);
        if (!by.Has(set, CullFlag) && !WornFlag(CullFlag) && !CriticalsCull() && !by.Modifiers.Culls((int)MonsterRarity.Normal, double.Epsilon)) return sent;
        var skill = SkillStatBag(by.SkillId);
        foreach (var type in Enum.GetValues<ChargeTypePoe2>())
            if (!CannotGenerate(skill, type) && skill.GetValueOrDefault($"skill_grant_X_{Short(type)}_charges_against_normal_and_magic_monsters") is > 0 and var charges)
                sent.AddRange(GainChargesWithStats(type, charges, now, null, skill));
        if (by.Value(set, "recover_%_maximum_mana_on_cull") + by.Modifiers.ManaOnCullPercent is > 0 and var mana)
            sent.AddRange(RecoverOnCull(InstanceCombatPoe2.ManaPool, _maximumMana * mana / 100.0, now));
        if (by.Modifiers.LifeOnCullPercent is > 0 and var life)
            sent.AddRange(RecoverOnCull(InstanceCombatPoe2.LifePool, _maximumLife * life / 100.0, now));
        CullOn(by, set, -1, now);
        return sent;
    }
}
