using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Barrage (BarragePlayer, action EmpowerBarrage, vtable 0x1438aa458): its use readies the next bow or spear projectile
/// attack to repeat. The client reckons all of it itself, and the server does the same (docs/poe2-gem-mechanics.md,
/// "Barrage"):
/// <list type="bullet">
/// <item>the use consumes every Frenzy Charge (0x1416e26a0); the attack repeats
/// empower_barrage_base_number_of_barrage_repeats times and once more per charge (0x141cadf10);</item>
/// <item>it waits base_osm_duration from the end of its own action (0x141c2ad60) for one attack that may repeat: a ranged
/// attack with the Barrageable type that is a bow's or a spear's (0x141cae0d0);</item>
/// <item>the repeats leave in the clip's repeat zone (<see cref="Poe2PlayerClips.Repeats"/>) and deal
/// empower_barrage_damage_-%_final_with_repeated_projectiles less (0x1426b8722); the first shot is not one of them
/// (0x141d79edb);</item>
/// <item>the cooldown begins when the readiness is used or runs out (0x141c2aef0; the skill's ActiveSkills row says 9): its
/// base and, when used, the attack's time × empower_barrage_cooldown_%_of_attack_time, at most
/// empowered_barrage_maximum_cooldown_ms (0x141cade50).</item>
/// </list>
/// Until then it cannot be used again: its one use is held by the action that waits (ours; the client's own check of a use
/// in that state was not read).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private sealed record ReadiedRepeats(uint SkillId, int Repeats, double Until, double RepeatDamage, int CooldownShare, int CooldownMost, string? Buff, int Uses = 1);

    // Olroth's Conviction: "Supported Skills which Empower a specific number of other Skills Empower {0} additional other Skills"; a skill that
    // empowers the next one has virtual_base_number_of_empowers_given_by_this_skill, 1 and these (0x1427eda70).
    private const string EmpowersMore = "support_empowers_x_additional_other_skills";

    private ReadiedRepeats? _readied;

    /// <summary>How often the next bow or spear projectile attack will repeat (0 without Barrage).</summary>
    public int ReadiedAttackRepeats(double now) { lock (_lock) return _readied is { } r && now <= r.Until ? r.Repeats : 0; }

    private bool CanEmpowerRepeats(uint skillId, Poe2Gems.Gem gem, double now)
    {
        SettleRepeats(now);
        return _readied is null && MainHand?.Wieldable is int hand && AttacksPoe2.WeaponAllows(gem, hand)
            && _skillCooldowns.Ready(skillId, RepeatsCooldown(skillId), now);
    }

    private SkillCooldownPoe2 RepeatsCooldown(uint skillId) => _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } skill
        ? CooldownOf(CastOf(skill, SkillKind(skillId)?.Gem.Effect.Id ?? "", 0, null, (0, 0), 0, false, null)) : SkillCooldownPoe2.None;

    private IEnumerable<byte[]> EmpowerRepeats(uint skillId, Poe2Gems.Gem gem, Poe2SkillKinds.Info info, Poe2Gems.Combat c,
        (double Start, double Seconds) cast, double now)
    {
        // The level's own (the cooldown's share), else the gem's.
        int Stat(string name) => c.Sets?.FirstOrDefault(x => x.Set == 0)?.Stats is { } level && level.TryGetValue(name, out int v) ? v
            : c.Stat(name, gem.Effect.Sets is { Count: > 0 } sets ? sets[0].Stats.GetValueOrDefault(name) : 0);
        var sent = new List<byte[]>();
        int perCharge = Stat("empower_barrage_number_of_barrage_repeats_per_frenzy_charge"), charges = 0;
        if (perCharge > 0 && GemModifiers(skillId).Stat("cannot_consume_power_frenzy_endurance_charges") == 0)   // Charge Inhibitor
            sent.AddRange(ConsumeCharges(ChargeTypePoe2.Frenzy, int.MaxValue, now, out charges, GemModifiers(skillId).Stat(KeepsCharges)));
        charges = ChargeBenefit(ChargeTypePoe2.Frenzy, charges, skillId);
        double seconds = Stat("base_osm_duration") / 1000.0, until = cast.Start + cast.Seconds + seconds;
        _readied = new(skillId, Stat("empower_barrage_base_number_of_barrage_repeats") + perCharge * charges, until,
            Math.Max(0, 1 - Stat("empower_barrage_damage_-%_final_with_repeated_projectiles") / 100.0),
            Stat("empower_barrage_cooldown_%_of_attack_time"), Stat("empowered_barrage_maximum_cooldown_ms"), info.Buff, 1 + GemModifiers(skillId).Stat(EmpowersMore));
        sent.AddRange(ShowBuff(PlayerId, info.Buff, until - now, now));
        return sent;
    }

    // The readiness ran out unused: the cooldown began then, with nothing added for an attack.
    private void SettleRepeats(double now)
    {
        if (_readied is { } r && now > r.Until) EndRepeats(r, r.Until, 0);
    }

    private void EndRepeats(ReadiedRepeats r, double at, double attackSeconds)
    {
        _readied = null;
        var cooldown = RepeatsCooldown(r.SkillId);
        int ms = cooldown.BaseMs + (int)Math.Round(attackSeconds * 1000 * r.CooldownShare / 100);
        _skillCooldowns.TrySpend(r.SkillId, cooldown with { BaseMs = r.CooldownMost > 0 ? Math.Min(ms, r.CooldownMost) : ms }, at);
    }

    /// <summary>The salt of the client's roll for that repeat.</summary>
    public const uint RepeatChanceSalt = 0x8c53;

    private static bool MayRepeat(Poe2Gems.Gem gem) =>
        gem.Is("Barrageable") && gem.Is("RangedAttack") && (gem.Is("Bow") || gem.Is("Spear"));

    // The shots of an attack whose swing starts at `swing`: its contact alone, or with Barrage's repeats, which take the
    // readiness; `longer` is how much longer the attack takes, `share` what a repeat deals of the attack's damage.
    private double[] AttackShots(uint skillId, Poe2Gems.Gem gem, AttackUse use, double swing, double seconds, double contact, out double longer, out double share)
    {
        (longer, share) = (0, 1);
        SettleRepeats(swing);
        var readied = MayRepeat(gem) ? _readied : null;
        if (readied is { Uses: > 1 }) _readied = readied with { Uses = readied.Uses - 1 };     // the cooldown begins with the last (inferred)
        else if (readied is { } used)
        {
            EndRepeats(used, swing, seconds);
            if (used.Buff is not null) _stormMessages.AddRange(HideBuff(PlayerId, used.Buff, swing));
        }
        // The seals it breaks, and Freezing Salvo's additional projectiles (InstanceSessionPoe2.Seals.cs).
        int repeats = SealRepeats(skillId, Math.Max(0, readied?.Repeats ?? 0) + LioneyeRepeats(gem, observationTime), swing);
        // "Repeatable Attacks have {0}% chance to Repeat an additional time", as the client rolls it (0x141d8315e, seeded 0x141d8300c).
        if (gem.Is("Barrageable") || gem.Is("Unleashable"))
            repeats += Poe2ProjectileCount.Rolled(Math.Clamp(use.Modifiers.Stat(Poe2ProjectileCount.RepeatChance), 0, 100), use.Sequence, PlayerId, RepeatChanceSalt);
        if (repeats <= 0) return [contact];
        var (timing, gap) = PlayerClips.Repeats(ClassRow.ObjectType, gem.Effect.Id, MainHand?.Stance, OffHand?.Stance, seconds, repeats,
            slowed: gem.Is("Spear"));
        if (timing is null)
        {
            // The client's action does not repeat either without a zone in its clip.
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {gem.Effect.Id} repeats", gap!);
            return [contact];
        }
        (longer, share) = (timing.Longer, readied is { Repeats: > 0 } by ? by.RepeatDamage : 1);
        return [.. timing.Shots.Select(s => swing + s)];
    }
}
