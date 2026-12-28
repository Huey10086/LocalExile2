using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The supports of skills that grant Stealth or spend Darkness (build 27491293):
/// <list type="bullet">
/// <item>Conceal: "Gain 10 Darkness when you enter Stealth with Supported Skills";</item>
/// <item>Deatheater: InstanceSessionPoe2.Deatheater.cs;</item>
/// <item>Explosive Retreat: a bomb at the player's feet that goes off after its detonation time and is itself a Detonator;</item>
/// <item>Beguiling Shades: the nearest Shade is sacrificed when an enemy is about to detect the player, who then cannot be detected for a second;</item>
/// <item>Dark Torture: 30 Darkness, if there is so much, make a melee attack count as one from Stealth (0x141d7e574);</item>
/// <item>Inner Rage: Rage for the Darkness consumed, as it counts with the skill (0x1421f0dc7 rounds it once and tells it on).</item>
/// </list>
/// Entering means from outside of Stealth. Inferred: the bomb lies where the player entered (its bounce and scatter are left out).
/// Open: what the bomb's active_skill_base_secondary_area_of_effect_radius (30) is.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string EscapeBomb = "TriggeredExplosiveRetreatPlayer";

    private uint _stealthBy;                 // the skill that granted the Stealth
    private double _undetectedUntil = double.NegativeInfinity;         // after a sacrificed Shade

    // The player entered Stealth with a skill (0: with none).
    private IEnumerable<byte[]> SupportsOnStealth(uint skillId, double now)
    {
        (_stealthBy, _undetectedUntil) = (skillId, double.NegativeInfinity);
        if (skillId == 0 || GemModifiers(skillId) is not { IsEmpty: false } m) return [];
        var sent = DeatheaterOnStealth(skillId, now);
        sent.AddRange(GainDarkness(m.Stat("support_enter_shadow_gain_darkness_on_entering_stealth"), now));
        if (m.Stat("support_trigger_destructive_escape_on_entering_stealth") != 0) DropEscapeBomb(skillId, Walk.Cell(now), now);
        return sent;
    }

    private void DropEscapeBomb(uint skillId, (int X, int Y) at, double now)
    {
        if (Ready(skillId, _gemTable.Triggered(EscapeBomb), at, now) is not { Use: { } use } bomb || !Take(bomb, now)) return;
        _stormMessages.AddRange(ShowTriggered(skillId, bomb.Gem, at));
        Schedule(now + FuseMs(use.Modifiers, bomb.Stat("base_skill_detonation_time")) / 1000.0, t => _playerLife > 0 ? AttackArea(use, 0, at, SetRadius(use, 0), t) : []);
    }

    // An enemy is about to detect the player: what a Shade given for it brings, null when none is.
    private IEnumerable<byte[]>? ShadeSacrificed(double now)
    {
        if (_stealthBy == 0 || GemModifiers(_stealthBy).Stat("support_sacrificial_shades_detection_immunity_ms") is not (> 0 and var ms)) return null;
        var from = Walk.Cell(now);
        if (StandingShades().OrderBy(s => Distance(MinionCell(s, now), from)).FirstOrDefault() is not { } shade) return null;
        shade.Life = 0;
        _undetectedUntil = now + ms / 1000.0;
        _detections.Clear();
        return [.. Unsummon(_minions.IndexOf(shade), now)];
    }

    // Dark Torture's price for an attack used outside of Stealth: paid in whole or not at all.
    private int DarknessToAmbush(uint skillId) =>
        GemModifiers(skillId).Stat("support_dark_torture_darkness_cost") is > 0 and var cost && _darkness + 1e-9 >= cost ? cost : 0;

    private IEnumerable<byte[]> RageFromDarkness(uint skillId, int counted, double now) =>
        GemModifiers(skillId).Stat("support_deaths_fury_gain_x%_of_darkness_consumed_as_rage") is > 0 and var share ? GainRage(counted * share / 100.0, now) : [];
}
