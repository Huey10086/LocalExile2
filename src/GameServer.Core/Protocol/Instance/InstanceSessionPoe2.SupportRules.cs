using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Whether a support gem may go into a socket beside what the character already has in, as the client's own check has it (build 27491293,
/// 0x1405383a0, which gives its reasons by ClientStrings) after the skill's types (<see cref="SupportsPoe2.Compatible"/>):
/// <list type="bullet">
/// <item>5 points of the support's attribute for each support of that attribute, this one with them (0x14290c070, 0x141a02270;
/// "You can socket one Support Gem per 5 points in the corresponding Attribute");</item>
/// <item>a lineage support once per character and <c>lineage_support_gem_limit_+</c> more, some others once (0x140535b60);</item>
/// <item>Kalguuran supports ask for no attribute, but there may be only so many at the character's level (KalguuranSupportGemLimitPerLevel);</item>
/// <item>one support of a category per skill (0x140536080, SupportGems Family).</item>
/// </list>
/// Not done: the client also takes a higher tier in the place of a lower one of its category, in that one's socket; the server's sockets
/// take a gem only when they are empty. What becomes of a support in its socket when the attribute falls is not known.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Env <c>Game_POE2_SUPPORT_RULES</c>, on unless "0": the character's limits for support gems.</summary>
    public static bool SupportRules { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SUPPORT_RULES") != "0";

    /// <summary>The attribute points one support asks for (0x14290c0e7).</summary>
    public const int SupportAttributePoints = 5;

    // Null: it may. `skill`: the supports of the skill it goes into.
    private string? SupportRefused(Poe2Gems.Gem support, IEnumerable<Poe2Gems.Gem> skill)
    {
        if (!SupportRules || support.SupportData is not { } rule) return null;
        var all = _supports.Values.SelectMany(s => s.Values).Select(s => s.Gem).Where(g => g.Kind == Poe2Gems.SupportKind).ToList();
        if (rule.Attribute is > 0 and var attribute)
        {
            var sheet = CurrentSheet();
            int has = attribute switch { 1 => sheet.Strength, 2 => sheet.Dexterity, _ => sheet.Intelligence };
            if (has < (all.Count(g => g.SupportData?.Attribute == attribute) + 1) * SupportAttributePoints)
                return attribute switch { 1 => "StrRequirementError", 2 => "DexRequirementError", _ => "IntRequirementError" };
        }
        int same = all.Count(g => g.Row == support.Row);
        if (rule.Lineage && same >= 1 + Math.Max(0, S(PlayerStatBag(), "lineage_support_gem_limit_+")) || rule.OncePerCharacter && same >= 1) return "ItemErrorSupportGemLimitReached";
        if (rule.Kalguuran && all.Count(g => g.SupportData?.Kalguuran == true) >= _gemTable.KalguuranLimit(_level)) return "KalRequirementErrorSupports";
        return skill.Any(g => g.SupportData?.Family.Intersect(rule.Family).Any() == true) ? "ItemErrorSupportGemFamilyLimitReached" : null;
    }
}
