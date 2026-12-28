namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Abyssal Wasting (Grip of Kulemak): "reduces Life Regeneration Rate by 50% for 6 seconds" (KeywordPopups AbyssalWasting, BuffDefinitions
/// row 2812). "{0}% increased Magnitude of Abyssal Wasting you inflict" scales the 50, to the nearest (the client's
/// virtual_abyssal_wasting_life_regeneration_rate_+%, run). Anew with every hit. What the monster regenerates is multiplied by
/// <see cref="WastingFactor"/>. Not here: what further stats add to the debuff (resistances, no critical hits, explosions).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>KeywordPopups AbyssalWasting.</summary>
    public const int WastingPercent = 50, WastingSeconds = 6;

    private readonly Dictionary<int, (int Percent, double Until)> _wasting = [];

    private IEnumerable<byte[]> WasteMonster(int i, Dictionary<string, int> s, double now)
    {
        int percent = (int)Math.Round(WastingPercent * Math.Max(0, 100 + S(s, "abyssal_wasting_effect_+%")) / 100.0, MidpointRounding.AwayFromZero);
        _wasting[i] = (percent, now + WastingSeconds);
        return ShowBuff(MonsterId(i), "abyssal_wasting", WastingSeconds, now, values: [-percent, 0, 0, 0, 0, 0, 0]);
    }

    /// <summary>What is left of a monster's life regeneration under Abyssal Wasting (1 without it).</summary>
    internal double WastingFactor(int i, double now) =>
        _wasting.TryGetValue(i, out var w) && now < w.Until ? Math.Max(0, 1 - w.Percent / 100.0) : 1;
}
