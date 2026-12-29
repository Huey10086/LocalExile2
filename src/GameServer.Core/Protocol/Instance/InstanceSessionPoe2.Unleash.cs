using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Unleash (UnleashPlayer, action StaffUnleash, vtable 0x1436ec580; a Roaring Staff grants it): readies the next spell to repeat. As
/// Barrage does for attacks, the client reckons all of it itself and the server does the same:
/// <list type="bullet">
/// <item>that spell's repeats grow by staff_unleash_number_of_seals_for_next_skill (0x141eb1200 adds it to the count that Barrage adds
/// to, 0x141d83036): each is a whole further use, the seals of the support Unleash and their repeats per seal come on top;</item>
/// <item>nothing makes the repeats weaker: the 50 % less is a stat of the support, which acts on all repeats when it is there too;</item>
/// <item>which spells (0x141eb1240, 0x141c2afb0): Unleashable, not a channel, without the type Cooldown, neither triggered, a brand, a
/// Vaal, a reserving nor an ongoing skill, and used by the player (skill_not_used_yourself);</item>
/// <item>it waits base_osm_duration from the end of its own action; the cooldown begins when it is used or that time is over, and
/// gets staff_unleash_cooldown_%_of_cast_time of the spell's cast time on top (0x1415f9820).</item>
/// </list>
/// Olroth's Conviction readies more spells, each of which repeats as often (virtual_base_number_of_empowers_given_by_this_skill, 0x141604c60
/// of 1.0.1, which Barrage, Echoing Strikes, Primal Bounty and Mantra of Destruction share).
/// Until then it cannot be used again (ours, as Barrage's), and it goes with the staff (ours).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string UnleashEffect = "UnleashPlayer";

    /// <summary>Use the equipped staff's normal cost, empower window and cooldown without sending
    /// the unverified client empowerment action. Does not enable other guarded skills.</summary>
    public bool ServerOnlyStaffUnleash { get; set; }

    private bool StaffEmpowerOnly(uint skill) => ServerOnlyStaffUnleash
        && skill == Poe2StartingSkills.WeaponGrantedSkillId && CastEffect(skill)?.Id == UnleashEffect
        && ClientEnderRefused(skill);

    private sealed record ReadiedSpell(SkillCastPoe2 Cast, int Repeats, double Until, int Uses);

    private ReadiedSpell? _unleash;

    /// <summary>How often the next spell will repeat (0 without Unleash).</summary>
    public int ReadiedSpellRepeats(double now) { lock (_lock) return _unleash is { } u && now <= u.Until ? u.Repeats : 0; }

    private IEnumerable<byte[]> ReadySpell(SkillCastPoe2 cast)
    {
        _unleash = new(cast, SkillStat(cast, "staff_unleash_number_of_seals_for_next_skill"), cast.Start + cast.Seconds + SkillStat(cast, "base_osm_duration") / 1000.0,
            1 + GemModifiers(cast.SkillId).Stat(EmpowersMore));
        return [];
    }

    // Whether Unleash still waits for a spell.
    private bool UnleashWaits(double now)
    {
        if (_unleash is not { } u) return false;
        if (!StillGranted(u.Cast)) _unleash = null;
        else if (now > u.Until) EndUnleash(u, u.Until, 0);
        return _unleash is not null;
    }

    // Whether the player still has the skill he cast: its gem, or the item that grants it.
    private bool StillGranted(SkillCastPoe2 cast) => CastEffect(cast.SkillId)?.Id == cast.Key;

    private void EndUnleash(ReadiedSpell u, double at, double castSeconds)
    {
        _unleash = null;
        var cooldown = CooldownOf(u.Cast);
        cooldown = cooldown with { BaseMs = cooldown.BaseMs + (int)Math.Round(castSeconds * 1000 * SkillStat(u.Cast, "staff_unleash_cooldown_%_of_cast_time") / 100) };
        if (!_skillCooldowns.TrySpend(u.Cast.SkillId, cooldown, at)) _skillCooldowns.Restart(u.Cast.SkillId, cooldown, at);
    }

    private static readonly string[] NotUnleashed = ["Channel", "Cooldown", "Triggered", "Brand", "HasReservation", "Vaal", "OngoingSkill"];

    // The repeats a spell takes from Unleash as its action starts.
    private int UnleashedRepeats(SkillCastPoe2 cast)
    {
        if (!UnleashWaits(cast.Start) || cast.Triggered || cast.Effect is not { } effect || !effect.Is("Spell") || !effect.Is("Unleashable")
            || NotUnleashed.Any(effect.Is) || SkillStatBag(cast.SkillId).GetValueOrDefault("skill_not_used_yourself") != 0) return 0;
        int repeats = _unleash!.Repeats;
        if (_unleash.Uses > 1) _unleash = _unleash with { Uses = _unleash.Uses - 1 };     // the cooldown begins with the last (inferred, as Barrage's)
        else EndUnleash(_unleash, cast.Start, cast.Seconds);
        return repeats;
    }
}
