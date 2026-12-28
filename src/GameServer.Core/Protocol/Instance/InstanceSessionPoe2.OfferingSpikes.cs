using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The offerings' spikes: "Offering Skills target an active Skeleton Minion to create an Offering Spike ... Offering Skills are
/// themselves damageable Minions and their Buffs are lost if they die" (KeywordPopups Offering). A spike is a minion that does
/// nothing: MonsterVarieties 1919, 1921 and 1923 at the gem's minion level, with the life the minions' and the offerings' own
/// increases give it, for the offering's time.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string Spikes = "Metadata/Monsters/OfferingSpike/";

    // "The minion's shield of bone explodes, dealing physical damage to nearby enemies": the spike's own skill (GSBoneOfferingExplosionMinion),
    // with its damage at the spike's level, round the minion that lost its shield.
    private List<byte[]> ShieldExplodes(Offering offering, (int X, int Y) at, double now) =>
        _minions.Find(x => x.Spike == offering) is { Monster: { Kit.Own.Skill: { Spell: not null } skill, Attack: { } hit } } spike
            ? CommandHits(spike, at, skill.Stat("active_skill_base_area_of_effect_radius"), Poe2SkillKinds.Element.Physical, RollIn((hit.MinimumDamage, hit.MaximumDamage)), now, command: false, skill: skill) : [];

    private static bool IsSpike(string variety) => variety.StartsWith(Spikes, StringComparison.Ordinal);

    private static string? SpikeOf(string offering) => offering switch
    {
        "PainOfferingPlayer" => Spikes + "PainOfferingSpike",
        "BoneOfferingPlayer" => Spikes + "BoneOfferingSpike",
        "SoulOfferingPlayer" => Spikes + "PowerOfferingSpike",
        _ => null,
    };

    private Poe2Monster? SpikeType(string offering, Poe2Gems.Combat c) => SpikeOf(offering) is { } variety ? SkillMinionType(variety, c) : null;

    /// <summary>ActionTypes' HASH16 of BoneOffering, the action of all three offerings.</summary>
    public const ushort OfferingAction = 62792;

    // The skeleton stays on the spike: only a detached action of the skill (0x1fb) puts it in its stance "Offered" and draws the
    // impaling (BoneOffering's 0x14173b450 -> 0x14173bb50, which nothing else calls); the cast's own action does not.
    private IEnumerable<byte[]> PlaceSpike(Offering offering, Poe2Monster type, Minion skeleton, double seconds, double now)
    {
        uint spike = 0;
        foreach (var msg in SpawnMinion(type, offering.Centre, seconds, offering.SkillId, 0, now, m => (m.Spike, spike) = (offering, m.Id))) yield return msg;
        (offering.Impaled, offering.Sequence) = (skeleton, NextActionSequence(PlayerId));
        yield return InstanceSkillsPoe2.DetachedAction(PlayerId, OfferingAction, offering.SkillId, offering.Sequence, InstanceSkillsPoe2.FirstDetachedClone,
            InstanceSkillsPoe2.OfferingData(skeleton.Id, spike));
    }

    // With the spike the skeleton falls ("offering_..._end_01", its stance's Death) and the action ends.
    private IEnumerable<byte[]> TakeDown(Offering offering, double now)
    {
        if (offering.Impaled is not { } skeleton) yield break;
        offering.Impaled = null;
        yield return InstanceSkillsPoe2.ActionData(PlayerId, OfferingAction, offering.SkillId, offering.Sequence, [InstanceSkillsPoe2.OfferingEnds], InstanceSkillsPoe2.FirstDetachedClone);
        yield return InstanceCombatPoe2.LifeUpdate(skeleton.Id, 0);
        foreach (var msg in LeaveCorpse(skeleton, now)) yield return msg;
    }

    // "Offerings cannot be damaged if they have been created Recently".
    private bool SpikeUnharmed(Minion m, double now) => m.Spike is not null && now - m.SummonedAt <= RecentlySeconds && PassiveStat("offerings_cannot_be_damaged_if_created_recently") > 0;

    // "You Recoup {0}% of Damage taken by your Offerings as Life".
    private void SpikeRecoups(Minion m, int taken, double now)
    {
        if (m.Spike is not null && taken > 0 && PassiveStat("recoup_life_equal_to_%_of_hit_damage_dealt_to_your_offerings") is > 0 and var share)
            AddRecoup(InstanceCombatPoe2.LifePool, taken * share / 100.0, PassiveStatBag(), now);
    }

    // The spike went: killed, its offering ends and its buff with it, unless another of the same skill stands; at the end of its
    // time, "One of your Persistent Minions revives when an Offering expires".
    private IEnumerable<byte[]> SpikeGone(Minion m, double now)
    {
        if (m.Spike is not { } offering) yield break;
        foreach (var msg in TakeDown(offering, now)) yield return msg;
        bool expired = now >= offering.Until - 1e-6;
        OfferingDied(offering, now);
        _offerings.Remove(offering);
        if (offering.SpellIncrease != 0) ForgetCombatStats();
        if (!expired && _offerings.All(o => o.EffectId != offering.EffectId || now >= o.Until))
        {
            if (offering.SpellIncrease != 0) foreach (var msg in HideBuff(PlayerId, offering.Buff, now)) yield return msg;
            else foreach (var other in _minions.ToList())
                foreach (var msg in HideBuff(other.Id, offering.Buff, now)) yield return msg;
        }
        // An older one of the same skill still stands: its buff ends sooner than the one shown.
        else if (!expired && _offerings.LastOrDefault(o => o.EffectId == offering.EffectId && now < o.Until) is { } older && older.Until < offering.Until)
        {
            if (older.SpellIncrease != 0) foreach (var msg in ShowBuff(PlayerId, older.Buff, older.Until - now, now)) yield return msg;
            else foreach (var other in _minions.Where(x => OfferingsOn(x, now).Contains(older)).ToList())
                foreach (var msg in ShowBuff(other.Id, older.Buff, older.Until - now, now)) yield return msg;
        }
        if (expired && PassiveStat("revive_random_persistent_minion_on_offering_expiration") > 0) ReviveOne(now);
    }

    // One of the minions that wait for the Reviving timer comes back at once.
    private void ReviveOne(double now)
    {
        if (_reviving.Count == 0) return;
        int k = _random.Next(_reviving.Count);
        _resummons.Add((_reviving[k].SkillId, now, true));
        _reviving.RemoveAt(k);
    }

    // "Recover {0}% of maximum Life when you create an Offering".
    private IEnumerable<byte[]> OnOffering(double now)
    {
        if (Roll(PassiveStat("chance_%_to_gain_archon_of_undeath_when_you_create_an_offering")))
            foreach (var msg in GainArchon(UndeathArchon, now)) yield return msg;
        if (PassiveStat("recover_%_life_when_you_create_an_offering") is not (> 0 and var share) || _playerLife <= 0 || _playerLife >= _maximumLife) yield break;
        foreach (var msg in RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * share / 100.0)) yield return msg;
    }
}
