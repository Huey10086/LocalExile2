namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The heavy stun, freeze, electrocute and pin build-up a hit carries to the client (PORTING-POE2.md, wave 92; Steam build
/// 26744644, decoded statically).
/// <list type="bullet">
/// <item>The four bytes at the end of S→C 0x1cd (the action hit, <see cref="InstanceSkillsPoe2.ActionHit"/>; reader
/// 0x1419a3de0 puts them at the hit's +0x89..+0x8c, read whenever the hit is not a miss) are these four build-ups, in
/// this order. The Actor's ProcessDamagePackageInternal (vtable +0x318 = 0x141e58fa0) calls 0x141e575c0, which decodes
/// each byte with 0x141e47240 and runs one lambda per bar: 0x141e58090 heavy stun (Actor +0x4e8), 0x141e58480 freeze
/// (+0x504, freeze_buildup_inverted), 0x141e587d0 electrocute (+0x520), 0x141e58c30 pin (+0x53c).</item>
/// <item>Each lambda scales the value with 0x141e57f50: gain = value × the bar's DamageScale (GameConstants) ×
/// intermediary_poise_threshold / max(0.01, (1 + flat threshold / poise_threshold) × (1 + recent heavy stuns %) × (1 +
/// threshold +%) × (1 + threshold +% final)), rounded, added to the bar and clamped to [0, the bar's threshold]. A full
/// bar triggers on the client (a heavy stun sets the hit's duration from base_heavy_stun_duration_ms).</item>
/// <item>So the build-up is the hit's damage for that bar as a share of the target's base poise threshold; the client
/// applies the scale and the target's modifiers, and decays the bars itself (Actor update 0x141e50ec0). No other message
/// writes Actor +0x4e8: the Actor component's update (0x2f9 → vtable +0xb0 = 0x142158e80) has no poise part, its creation
/// (+0x98 = 0x142156c70) sends the bars once.</item>
/// </list>
/// The byte is a small float: 3 bits of exponent e and 5 of mantissa m; e ≥ 1 is (1 + m / 32) × 2^(e − 7), e = 0 is
/// m × 2^−11, 0 is nothing and 0xff "full" (a guaranteed trigger). The largest finite value, 0xfe, is 1.9375.
/// </summary>
public static class HitBuildupPoe2
{
    public const int HeavyStun = 0, Freeze = 1, Electrocute = 2, Pin = 3;

    /// <summary>The byte meaning "fills the bar" (0x141e47240 returns its special value; the lambdas treat it apart).</summary>
    public const byte Full = 0xff;

    /// <summary>The largest share a byte holds below <see cref="Full"/>.</summary>
    public const double MaxShare = 1.9375;

    /// <summary>The byte's value (0x141e47240); <see cref="Full"/> reads as +∞.</summary>
    public static double Decode(byte b)
    {
        if (b == 0) return 0;
        if (b == Full) return double.PositiveInfinity;
        int e = b >> 5, m = b & 0x1f;
        return e == 0 ? m / 2048.0 : (1 + m / 32.0) * Math.Pow(2, e - 7);
    }

    /// <summary>The nearest byte to a share (0 for nothing; at most 0xfe: a share past <see cref="MaxShare"/> is cut,
    /// +∞ is <see cref="Full"/>).</summary>
    public static byte Encode(double share)
    {
        if (double.IsNaN(share) || share <= 0) return 0;
        if (double.IsPositiveInfinity(share)) return Full;
        if (share >= MaxShare) return 0xfe;
        byte best = 0;
        double bestError = share;
        for (int b = 1; b < 0xff; b++)
        {
            double error = Math.Abs(Decode((byte)b) - share);
            if (error < bestError) (best, bestError) = ((byte)b, error);
        }
        return best;
    }

    /// <summary>What the client's bar gains from a hit with this byte: value x scale x threshold / modifiers, to the nearest whole number (1.0:
    /// 0x14221b000, rounded by 0x14065fcc0).</summary>
    public static double Gain(byte b, double scale, double threshold, double modifiers) => Math.Floor(Decode(b) * scale * threshold / Math.Max(0.01, modifiers) + 0.5);

    /// <summary>The largest byte whose <see cref="Gain"/> is at most <paramref name="most"/> (0: none is), no larger than the nearest to a share.</summary>
    public static byte EncodeUpTo(double share, double most, double scale, double threshold, double modifiers)
    {
        byte b = Encode(share);
        while (b > 0 && Gain(b, scale, threshold, modifiers) > most) b--;
        return b;
    }

    /// <summary>Marks one of an action hit's bars as filled by it, whatever it had.</summary>
    public static void Fill(byte[] actionHit, int bar) { if (actionHit.Length >= 4) actionHit[At(actionHit) + bar] = Full; }

    // Where an action hit's kind byte is: the id, the object header and the flags before it.
    internal const int KindAt = 15;

    /// <summary>Adds a share to one of an action hit's (<see cref="InstanceSkillsPoe2.ActionHit"/>) four build-up bytes, in
    /// place (<see cref="At"/>).</summary>
    public static void Add(byte[] actionHit, int bar, double share)
    {
        if (share <= 0 || bar is < 0 or > 3 || actionHit.Length < 4) return;
        int at = At(actionHit) + bar;
        if (actionHit[at] == Full) return;
        actionHit[at] = Encode(Decode(actionHit[at]) + share);
    }

    /// <summary>Where the four build-up bytes of an action hit begin: they are its last four, but for a knockback's distance that
    /// follows them (kind bit 0x08; 1.0's reader 0x141c3b670 takes the u16 to +0x5c right after the four at +0x89). For a hit without a
    /// light stun, whose milliseconds would come after both (<see cref="StunPoe2.WithLightStun"/>).</summary>
    public static int At(byte[] actionHit) =>
        actionHit.Length - 4 - (actionHit.Length > KindAt && (actionHit[KindAt] & 0x08) != 0 ? 2 : 0);

    /// <summary>The four build-up bytes of an action hit.</summary>
    public static byte[] Of(byte[] actionHit) => actionHit.Length < 4 ? [0, 0, 0, 0] : actionHit[At(actionHit)..(At(actionHit) + 4)];
}

/// <summary>
/// GameConstants.datc64 (1.0, Steam build 27491293, rows 24–90) for stun, freeze, electrocute, pin and the ailments; the
/// client's constants struct (on build 26744644 0x142662170, filled by 0x14265e150 by name) holds them, e.g. heavy stun's
/// scale at +0x70 (+0x7c for a player). Values are Value / Divisor.
/// </summary>
public static class Poe2AilmentConstants
{
    public const double HeavyStunDamageScale = 0.58, HeavyStunDamageScalePlayer = 0.65;

    /// <summary>LightStunRatioScale 58 and LightStunRatioScalePlayer 44 (GameConstants rows 25 and 27, Divisor 1): a hit's light stun
    /// chance (percent) is its stun damage's share of the threshold × these; Player: the target is a player. The minimum of 15 (rows 24
    /// and 26) is <see cref="StunPoe2.MinimumLightStunChance"/>. Used only with
    /// <see cref="InstanceSessionPoe2.LightStunScale"/>.</summary>
    public const double LightStunRatioScale = 0.58, LightStunRatioScalePlayer = 0.44;

    public const double FreezeDamageScale = 2.10, FreezeDamageScalePlayer = 2.00;
    public const double FreezeSeconds = 4, FreezeSecondsPlayer = 2;
    public const double ElectrocuteDamageScale = 1.70;
    public const double ElectrocuteSeconds = 5, ElectrocuteSecondsPlayer = 2;   // ElectrocuteDuration 5000 / Divisor 1: milliseconds
    public const double PinDamageScale = 4.20, PinSeconds = 3, PinSecondsPlayer = 2;

    /// <summary>Chance multipliers: a hit's chance (percent) is its damage's share of the ailment threshold × these.</summary>
    public const double ShockChanceMultiplier = 25, IgniteChanceMultiplier = 20, MiscAilmentChanceMultiplier = 25;

    public const double BaseShockMagnitude = 20, ChillEffectMultiplier = 100, ChillMaxEffect = 50;

    /// <summary>What a full bar adds to the target's threshold (percent) and for how long: every bar gains less until then
    /// (<see cref="TimedModifiersPoe2"/>). A freeze's and an electrocution's have no value of the player's own.</summary>
    public const double HeavyStunThresholdModifier = 500, HeavyStunModifierSeconds = 16.5, HeavyStunThresholdModifierPlayer = 100,
        HeavyStunModifierSecondsPlayer = 10, FreezeThresholdModifier = 500, FreezeModifierSeconds = 14, ElectrocuteThresholdModifier = 500,
        ElectrocuteModifierSeconds = 15;

    /// <summary>KeywordPopups row 13 (Chill): "Chills smaller than 30% will be ignored", on monsters and players.</summary>
    public const double ChillMinimumEffect = 30;

    /// <summary>KeywordPopups row 25 (Flammability): each fire hit's chance to ignite stays on the target for this long
    /// (GameConstants row 105, BaseFlammabilityDuration), on a player for the second (row 106, BaseFlammabilityDurationPlayer). By the
    /// constant's name and its three neighbours (bleeding, chill, shock on a player), not read by the client.</summary>
    public const double FlammabilitySeconds = 8, FlammabilitySecondsPlayer = 4;

    /// <summary>Damage over time per minute as a percentage of the hit's damage of its types.</summary>
    public const double BleedingPercentPerMinute = 1800, IgnitePercentPerMinute = 1200, PoisonPercentPerMinute = 1200;

    /// <summary>KeywordPopups row 11 (Bleeding): "an extra 100% damage while the target is moving". Not on a player:
    /// Character.ot has no_extra_bleeding_damage_while_moving.</summary>
    public const double BleedingMovingFactor = 2;

    /// <summary>Base durations in seconds; a player has its own for bleeding, chill and shock.</summary>
    public const double BleedingSeconds = 8, BleedingSecondsPlayer = 5, ChillSeconds = 8, ChillSecondsPlayer = 2, ShockSeconds = 8,
        ShockSecondsPlayer = 4, PoisonSeconds = 4, IgniteSeconds = 5;

    /// <summary>PlayerAilmentThresholdLifeFactor: the player's ailment threshold is this share of its maximum life.</summary>
    public const double PlayerAilmentThresholdLifeFactor = 0.5;
}

/// <summary>
/// Percentages that each last for a time and add up: what the full bars put on a target's threshold, and the Flammability
/// of fire hits. The client keeps the first as (percent, seconds left) pairs at Actor +0x4d0 (1.0.0): a heavy stun, a
/// freeze, an electrocution and a pin each append their GameConstants pair to that one list (0x14221b4a2, 0x14221b7ef,
/// 0x14221bad9, 0x14221bf3a), the Actor's update takes the time off and drops the ended ones (0x1422153ee), and every
/// bar's gain is divided by 1 + their sum / 100 (0x14221b000).
/// </summary>
public sealed class TimedModifiersPoe2
{
    private readonly List<(double Until, double Percent)> _entries = [];

    public void Add(double percent, double seconds, double now)
    {
        _entries.RemoveAll(e => now >= e.Until);
        if (percent > 0 && seconds > 0) _entries.Add((now + seconds, percent));
    }

    /// <summary>The sum of the percentages that still last at <paramref name="now"/>.</summary>
    public double Sum(double now) => _entries.Where(e => now < e.Until).Sum(e => e.Percent);

    /// <summary>When the next of them ends; null: none lasts.</summary>
    public double? NextEnd(double now) => _entries.Where(e => now < e.Until).Select(e => (double?)e.Until).Min();

    /// <summary>1 + the sum / 100: 6 after one heavy stun of a monster.</summary>
    public double Factor(double now) => 1 + Sum(now) / 100;

    public void Clear() => _entries.Clear();
}
