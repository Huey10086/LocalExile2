using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Warrior's totem notables. The client has their stats and texts, and reads only melee_totems_can_be_overgrown; the numbers are the texts'.
/// <list type="bullet">
/// <item>Kitava's Voracity: "Your Totems apply Ravenous on Hit": "Hits against the target have 100% more amount of Life Leeched" (KeywordPopups).</item>
/// <item>Tukohama's Fury: "Every Rage also grants {0}% increased Totem Stun Buildup".</item>
/// <item>Ramako's Solstice: "Your Totems grant Onslaught to allies in their Presence if they have been Summoned for {0} seconds". Inferred:
/// it is granted anew each second in the presence, for the keyword's four seconds; the totem itself is not its own ally; a totem's presence
/// is the default four metres.</item>
/// <item>Arohongui's Crescent: "Totems' Action Speed cannot be modified to below base value": the chill's slow (action_speed_+%_final_from_chill).</item>
/// <item>Tawhoa's Overgrowth: "Your Melee Totems can be Overgrown": those of a skill that summons melee attacking or ancestor totems
/// (0x1427df9b0, 0x1427df970). Their skills' fissures branch an additional time, strikes splash, and slams have 25% chance to cause an
/// additional Aftershock. Inferred: what makes a standing plant Overgrown makes such a totem so, until it is gone.</item>
/// </list>
/// Not here: "Enemies Cannot Leech Life From you while you have a Totem", for the server's monsters leech nothing.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RavenousBuff = "ravenous", OvergrownTotemBuff = "overgrown_totem_visual", MeleeTotemsOvergrow = "melee_totems_can_be_overgrown";

    /// <summary>KeywordPopups Ravenous: "100% more amount of Life Leeched".</summary>
    public const int RavenousMore = 100;

    /// <summary>"Slams have 25% chance to cause an additional Aftershock" (the text of melee_totems_can_be_overgrown).</summary>
    public const int OvergrownAftershockChance = 25;

    private double RavenousLeech(int i, double now) => HasBuff(MonsterId(i), RavenousBuff, now) ? 1 + RavenousMore / 100.0 : 1;

    // After a hit of one of the player's totems.
    private IEnumerable<byte[]> TotemHit(int i, double now) => MonsterAlive(i) && BagStat("totems_apply_ravenous_on_hit_ms") is > 0 and var ms
        ? ApplyBuff(MonsterId(i), RavenousBuff, ms / 1000.0, now, values: [-RavenousMore * 100]) : [];

    private int TotemStunIncrease(double now) => BagStat("totem_stun_buildup_+%_per_rage") is not 0 and var perRage
        ? perRage * PlayerStateLocked("effective_rage_for_per_rage_effects", now) : 0;

    // The chill's share off an ally's action speed.
    private double ActionSlow(Minion m, double now) => m.IsTotem && BagStat("totems_action_speed_cannot_be_modified_below_base") != 0 ? 0 : MinionChill(m, now);

    // Once a second.
    private IEnumerable<byte[]> TotemsGiveOnslaught(double now)
    {
        if (BagStat("totems_grant_onslaught_to_allies_in_presence_after_X_ms") is not (> 0 and var ms)) yield break;
        var totems = _minions.Where(t => t.IsTotem && t.Life > 0 && now < t.Expires && now - t.SummonedAt >= ms / 1000.0).Select(t => (t.Id, At: MinionCell(t, now))).ToList();
        if (totems.Count == 0) yield break;
        double reach = AreaCells(PresenceRadius);
        if (_playerLife > 0 && totems.Exists(t => Distance(t.At, Walk.Look(now)) <= reach))
            foreach (var msg in GainOnslaught(OnslaughtSeconds, now)) yield return msg;
        foreach (var m in _minions.Where(m => m.Life > 0 && totems.Exists(t => t.Id != m.Id && Distance(t.At, MinionCell(m, now)) <= reach)).ToList())
            foreach (var msg in GiveOnslaught(m, OnslaughtSeconds, now)) yield return msg;
    }

    // ---- Overgrown melee totems ----

    private bool CanOvergrow(Minion m) => m.IsTotem && m.Life > 0 && !m.Overgrown && BagStat(MeleeTotemsOvergrow) != 0
        && GemOf(m.SkillId)?.Gem.Effect.Sets is [var set, ..] && (set.Flags.Contains("base_skill_summons_melee_attacking_totems") || set.Flags.Contains("base_skill_summons_ancestor_totems"));

    private void OvergrowTotems(Func<object, (int X, int Y), bool> there, double now)
    {
        foreach (var m in _minions.Where(m => CanOvergrow(m) && there(m, MinionCell(m, now))).ToList())
        {
            m.Overgrown = true;
            _stormMessages.AddRange(ShowBuff(m.Id, OvergrownTotemBuff, m.Expires - now, now, m.SkillId));
        }
    }

    // The slam of an Overgrown totem: "the same damage as the initial impact, in the same area" (KeywordPopups Aftershock).
    private void OvergrownAftershock(Minion m, Poe2Monsters.Attack attack, (int X, int Y) at, double reach, double now)
    {
        if (!m.Overgrown || !Chance(OvergrownAftershockChance)) return;
        Schedule(now + AftershockDelayMs / 1000.0, t => [.. TotemHits(m, attack, i => InArea(i, at, reach, t), 1, t)]);
    }

    // A skill an Overgrown totem uses.
    private static AttackUse Overgrew(AttackUse use, Minion totem) => totem.Overgrown ? use with { Overgrown = true } : use;

    private int OvergrownBranches(AttackUse use) => use is { Overgrown: true, ByTotem: true } ? 1 : 0;
}
