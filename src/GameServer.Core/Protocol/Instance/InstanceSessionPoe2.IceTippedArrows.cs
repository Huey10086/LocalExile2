using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ice-Tipped Arrows: "Ready your active Bow or Spear, Empowering your next Repeatable Bow or Projectile Spear Attacks to Convert Physical
/// Damage to Cold Damage and Trigger Ice Fragments on Hit at most once per enemy per Skill use. This Skill's cooldown can be bypassed by
/// expending a Frenzy Charge. Cannot Empower Sustained Skills." It empowers shearing_bolts_number_of_empowered_attacks attacks within
/// base_osm_duration; which attacks may repeat is Barrage's rule (InstanceSessionPoe2.Barrage.cs).
/// <para>A use that bypasses the cooldown starts it anew and pays its charge at its contact, where any use of it is spent (0x14222e9b0,
/// 0x1422a504e). Inferred: it starts the count and the time anew. The
/// fragments fly as Escape Shot's do (InstanceSessionPoe2.ComboStrikes.cs), no sooner than their own cooldown after the last.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string IceTipped = "IceTippedArrowsPlayer";
    private const string IceTippedFragment = "IceTippedArrowsIceFragmentPlayer", IceTippedBuff = "shearing_bolts";

    // What an attack it empowers carries: its skill, how much it converts and who its fragments have come from.
    internal sealed record IceTips(uint SkillId, int Converts, HashSet<int> Struck);

    private (uint SkillId, int Left, int Converts, double Until)? _iceTips;
    private double _iceFragmentsAt = double.NegativeInfinity;

    /// <summary>How many more attacks Ice-Tipped Arrows empowers.</summary>
    public int IceTippedAttacks(double now) { lock (_lock) return _iceTips is { } t && now < t.Until ? t.Left : 0; }

    private static void RegisterIceTipped(SkillRegistryPoe2 registry) =>
        registry.Add(IceTipped, new SkillBehaviourPoe2((s, cast) => s.TipArrows(cast)) { Held = false });

    // Whether a use goes past its cooldown for a Frenzy Charge.
    private bool BypassesCooldown(SkillCastPoe2 cast, double now) => cast.Effect?.Id == IceTipped && !CooldownReady(cast, now)
        && !ConsumesNoCharges(cast.SkillId) && Charges(ChargeTypePoe2.Frenzy, now) > 0;

    // Its use, at its contact: a free one, or the Frenzy Charge and the running cooldown from its start.
    private IEnumerable<byte[]> SpendTippedUse(SkillCastPoe2 cast)
    {
        if (!BypassesCooldown(cast, cast.Start))
        {
            StartCooldown(cast);
            return [];
        }
        _skillCooldowns.Restart(cast.SkillId, CooldownOf(cast), cast.Start);
        return ConsumeCharges(ChargeTypePoe2.Frenzy, 1, cast.Start, out _, GemModifiers(cast.SkillId).Stat(KeepsCharges));
    }

    private IEnumerable<byte[]> TipArrows(SkillCastPoe2 cast)
    {
        double contact = PlayerContacts(IceTipped, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
        Schedule(cast.Start + contact, t =>
        {
            var stats = SkillStatBag(cast.SkillId);
            double seconds = stats.GetValueOrDefault("base_osm_duration") / 1000.0 * GemModifiers(cast.SkillId).DurationMultiplier;
            int attacks = stats.GetValueOrDefault("shearing_bolts_number_of_empowered_attacks") + GemModifiers(cast.SkillId).Stat(EmpowersMore);     // 0x14171a240 of 1.0.1
            _iceTips = (cast.SkillId, attacks, stats.GetValueOrDefault("shearing_bolts_non_skill_base_physical_damage_%_to_convert_to_cold"), t + seconds);
            return ApplyBuff(PlayerId, IceTippedBuff, seconds, t, cast.SkillId, stacks: attacks);
        }, cancellable: true);
        return [];
    }

    private IceTips? TakeIceTips(Poe2Gems.Gem gem, double now)
    {
        if (_iceTips is not { } tips) return null;
        if (now >= tips.Until) { _iceTips = null; return null; }
        if (!MayRepeat(gem) || gem.Is("Sustained")) return null;
        _iceTips = tips.Left > 1 ? tips with { Left = tips.Left - 1 } : null;
        _stormMessages.AddRange(tips.Left > 1 ? ApplyBuff(PlayerId, IceTippedBuff, tips.Until - now, now, tips.SkillId, stacks: tips.Left - 1) : RemoveBuff(PlayerId, IceTippedBuff));
        return new(tips.SkillId, tips.Converts, []);
    }

    // An empowered attack hit the i-th monster.
    private void TipFragments(AttackUse by, int i, double now)
    {
        if (by.IceTips is not { } tips || now < _iceFragmentsAt || _gemTable?.Triggered(IceTippedFragment) is not { } gem || GemOf(tips.SkillId) is not { } own
            || gem.At(own.Level)?.Combat is not { } level || TriggeredUse(tips.SkillId, gem, now) is not { } use || !tips.Struck.Add(i)) return;
        _iceFragmentsAt = now + level.CooldownMs / 1000.0;
        ScatterFragments(use, use.Value(0, "base_number_of_projectiles"), MonsterCell(i, now), now);
    }
}
