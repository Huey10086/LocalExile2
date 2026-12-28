using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Pledge of Absolution: your own hits and the enemies' break your armour (InstanceSessionPoe2.PlayerBlood.cs), what is missing of it is
/// Deflection Rating (missing_armour, 0x1427f7773), and while it is Fully Broken you have Divine Strikes (KeywordPopups: "Strikes deal Splash
/// Damage. 100% of your Splash Damage is Converted to Lightning. Strikes Gain 15% of your Damage as Extra Lightning Damage").
/// Inferred: a hit breaks by the physical damage it does after the monster's defences; the armour you break yourself stays broken for your own
/// "increased Armour Break Duration", what an enemy breaks does not.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string DivineStrikesBuff = "divine_strikes", DivineWhileBroken = "divine_strikes_buff_grant_while_armour_fully_broken",
        SelfBreak = "armour_break_physical_damage_%_dealt_as_armour_break_to_self", StruckBreak = "hits_against_self_have_armour_break_physical_damage_%_dealt_as_armour_break";
    /// <summary>What Divine Strikes add, in percent of the damage, as lightning.</summary>
    public const int DivineStrikesGain = 15;

    private bool _divineShown;

    /// <summary>Whether the player has Divine Strikes.</summary>
    public bool DivineStrikes(double now) { lock (_lock) return DivineStrikesOn(now); }

    private bool DivineStrikesOn(double now) => now < _playerBrokenUntil && Poe2PassiveStats.Enabled && S(PassiveStatBag(), DivineWhileBroken) != 0;

    // The armour that is broken off, at most all of it.
    private int MissingArmour(double armour, double now) => (int)Math.Round(Math.Max(0, armour - LessBroken(armour, now)), MidpointRounding.AwayFromZero);

    private void BreakOwnArmour(double physical, double now)
    {
        if (physical > 0 && Poe2PassiveStats.Enabled && S(PassiveStatBag(), SelfBreak) is > 0 and var share)
            BreakPlayerArmour(physical * share / 100, now, Math.Max(0, 1 + S(PassiveStatBag(), "armour_break_and_sundered_armour_duration_+%") / 100.0));
    }

    private IEnumerable<byte[]> DivineStrikesTick(double now)
    {
        bool on = DivineStrikesOn(now) && _playerLife > 0;
        if (on == _divineShown) return [];
        _divineShown = on;
        ForgetCombatStats();
        return on ? ApplyBuff(PlayerId, DivineStrikesBuff, _playerBrokenUntil - now, now) : RemoveBuff(PlayerId, DivineStrikesBuff);
    }

    // Its own list: another file's static list may not be there yet when this one is made.
    private static readonly Dictionary<string, int> SplashConversion = new[] { "physical", "fire", "cold", "chaos" }.ToDictionary(type => $"non_skill_base_{type}_damage_%_to_convert_to_lightning", _ => 100);

    // The use whose hits are those of a splash, with either hand.
    private AttackUse AsSplash(AttackUse use, double now) => !DivineStrikesOn(now) ? use
        : use with { SplashConverts = true, Other = use.Other is { } other ? other with { SplashConverts = true } : null };

    // A splash's hit under Divine Strikes: its damage with all of it converted, where its roll stands. By the whole hit with and
    // without the conversion: the lightning part alone is small and in whole numbers, and its rounding would grow with it.
    private static DamagePoe2 SplashConverted(AttackUse use, int set, DamagePoe2 types, double at)
    {
        if (use.Growth is not { } growth || use.Typed?.Invoke(set, 10000)?.At(at) is not { Total: > 0 } whole) return DamagePoe2.Of(DamageType.Lightning, types.Total);
        var converted = growth(set, 0, SplashConversion, whole, at);
        return DamagePoe2.From(e => types.Total * converted[e] / whole.Total);
    }
}
