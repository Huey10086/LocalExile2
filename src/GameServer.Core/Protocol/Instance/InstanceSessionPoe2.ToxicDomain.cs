using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Toxic Domain: "Create an area of Toxic Bloom on the ground around you. While in the Bloom, you have increased Skill costs, Regenerate Life,
/// and your Projectile Attacks Trigger Toxic Pustule on Hit." By its own texts "Each enemy can have up to 1 Pustule attached" and "Plant
/// skills used within the domain are Overgrown": a pustule then grows as though it took so much more poison damage
/// (pustules_grow_as_though_taking_X_additional_poison_damage_per_minute_when_overgrown; InstanceSessionPoe2.ToxicGrowth.cs).
/// <para>Inferred: the buff ends at once outside the bloom (toxic_domain_buff_linger_duration_ms is another gem's), the cost is mana's alone
/// (the buff's toxic_domain_buff_mana_cost_+%) and adds up with the player's other increases, an attached pustule is Overgrown in the bloom as
/// a planted one is, and one whose enemy died stays where that fell. The client draws an attached pustule from the enemy's hidden buff.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ToxicDomain = "ToxicDomainPlayer", ToxicDomainPustule = "ToxicDomainPustulePlayer", ToxicBloomBuff = "toxic_domain_buff",
        AttachedPustuleBuff = "toxic_domain_pustule", ToxicBloomObject = "Metadata/Effects/Spells/bow_toxicdomain/ToxicDomainArea";

    private sealed record ToxicBloom(AttackUse Use, (int X, int Y) Cell, double Radius, double Until, uint Id);

    private ToxicBloom? _bloom;
    private bool _inBloom;

    /// <summary>Whether every Plant skill used in the bloom is Overgrown (NotePlantUse), not the pustules alone: on unless <c>Game_POE2_BLOOM_OVERGROWS=0</c>.</summary>
    public static bool BloomOvergrows { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BLOOM_OVERGROWS") != "0";

    /// <summary>Whether the player stands in its Toxic Bloom.</summary>
    public bool InToxicBloom { get { lock (_lock) return _inBloom; } }

    private static void RegisterToxicDomain(SkillRegistryPoe2 registry) =>
        registry.Add(ToxicDomain, new SkillBehaviourPoe2((s, cast) => s.PlantBloom(cast)) { Held = false });

    private IEnumerable<byte[]> PlantBloom(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem || TriggeredUse(cast.SkillId, gem, cast.Now) is not { } use) return [];
        double contact = PlayerContacts(ToxicDomain, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
        Schedule(cast.Start + contact, t =>
        {
            var cell = Walk.Cell(t);
            WiltBloom();
            _bloom = new(use, cell, SetRadius(use, 0), t + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier,
                PlaceSkillObject(ToxicBloomObject, cell, t, owner: PlayerId));
            _inBloom = false;   // the buff starts anew
            return BloomTick(t);
        }, cancellable: true);
        return [];
    }

    private void WiltBloom()
    {
        if (_bloom is { Id: not 0 } old) _stormMessages.Add(RemoveWorldObject(old.Id));
        _bloom = null;
    }

    private IEnumerable<byte[]> BloomTick(double now)
    {
        if (_bloom is { } done && now >= done.Until) WiltBloom();
        bool within = _bloom is { } b && _playerLife > 0 && Distance(Walk.Cell(now), b.Cell) <= b.Radius;
        if (within == _inBloom) return [];
        _inBloom = within;
        ForgetCombatStats();
        if (!within) return RemoveBuff(PlayerId, ToxicBloomBuff);
        var use = _bloom!.Use;
        return ApplyBuff(PlayerId, ToxicBloomBuff, _bloom.Until - now, now, use.SkillId, values:
            [use.Value(0, "toxic_domain_mana_cost_+%"), BloomRegeneration, use.Value(0, "toxic_domain_pustule_chance_%"), 0]);
    }

    // The Life a minute the bloom gives, and the percent by which it increases the mana a skill costs.
    private int BloomRegeneration => _inBloom && _bloom is { } b ? b.Use.Value(0, "toxic_domain_healing_per_minute_+") : 0;
    private int BloomCost => _inBloom && _bloom is { } b ? b.Use.Value(0, "toxic_domain_mana_cost_+%") : 0;

    // The mana a skill costs within the bloom: its increase is one sum with the player's others.
    private int BloomMana(int mana)
    {
        if (BloomCost is not (> 0 and var more) || mana <= 0) return mana;
        var player = PassiveStatBag();
        int others = 100 + S(player, "base_cost_+%") - S(player, "base_mana_cost_-%");
        return others <= 0 ? mana : (int)((long)mana * (others + more) / others);
    }

    // A projectile attack of the player's hit the i-th monster.
    private IEnumerable<byte[]> AttachPustule(AttackUse use, int i, double now)
    {
        if (!_inBloom || _bloom is not { } bloom || !use.Gem.Is("Attack") || !use.Gem.Is("Projectile") || use.Gem.Effect.Id == ToxicDomainPustule
            || _pustules.Any(p => p.On == i) || !Rolled(bloom.Use.Value(0, "toxic_domain_pustule_chance_%") / 100.0)
            || _gemTable?.Triggered(ToxicDomainPustule) is not { } gem || TriggeredUse(bloom.Use.SkillId, gem, now) is not { } pustule) return [];
        _pustules.Add(new(pustule, MonsterCell(i, now), now) { On = i, Overgrown = true });
        return ApplyBuff(MonsterId(i), AttachedPustuleBuff, pustule.Value(0, "base_skill_detonation_time") / 1000.0, now, pustule.SkillId).Concat(PlantOvergrew(bloom.Use.SkillId, MonsterCell(i, now), now));
    }

    private const string SporePustule = "trigger_poison_spore_pustule";

    // The support Poison Spores: a hit of a plant skill triggers TriggeredPoisonSporesPustulePlayer, "Attach a Toxic Pustule to the enemy". Its
    // cooldown of a second is the data's. Inferred: it is drawn as Toxic Domain's is, an enemy has no more than one either, and a skill that a
    // support triggers, the pustule itself among them, attaches none.
    private IEnumerable<byte[]> AttachSpore(uint skillId, int i, (int X, int Y) at, double now)
    {
        if (_pustules.Any(p => p.On == i) || Ready(skillId, _gemTable.Triggered("TriggeredPoisonSporesPustulePlayer"), at, now) is not { Use: { } pustule } spore || !Take(spore, now)) return [];
        bool grown = _inBloom || Overgrows(at, now);
        _pustules.Add(new(pustule, at, now) { On = i, Overgrown = grown });
        var sent = ApplyBuff(MonsterId(i), AttachedPustuleBuff, pustule.Value(0, "base_skill_detonation_time") / 1000.0, now, skillId);
        return grown ? sent.Concat(PlantOvergrew(skillId, at, now)) : sent;
    }
}
