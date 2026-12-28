using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ferocious Roar (gems.json, ferocious_roar.csd, build 27491293), a bear's warcry: Rage for each enemy Power in range, and the
/// attacks it empowers, of any kind, break armour on hit. With human warcries in its sockets each roar triggers those instead, with
/// what its support effect gives them: increased damage of their own and of the attacks they empower, and increased area.
/// <para>Ours: the socketed warcry pays its cost, as the skills a meta gem triggers do, and only the roar's cooldown counts.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RoarEffect = "FerociousRoarMetaPlayer";
    private const string RoarRage = "bear_warcry_gain_X_centirage_per_enemy_power", RoarBreaks = "warcry_grant_break_X_armour_on_hit",
        GivesEmpoweredDamage = "warcry_grant_damage_+%_to_exerted_attacks";

    private int _empowerBreaks, _empowerDamage;      // the armour a hit of an empowered attack breaks, and its increased damage

    // What the roar gives the warcry socketed in it; null for every other skill.
    private IReadOnlyDictionary<string, int>? RoarGives(uint skillId) =>
        (skillId & 0xf00u) != 0 && SocketedGemOf(skillId) is { } inner && inner.Gem.Effect.Is("Warcry")
        && GemOf(skillId & ~0xf00u) is { } roar && roar.Gem.Effect.Id == RoarEffect ? roar.Gem.At(roar.Level)?.Combat?.Meta : null;

    private List<uint> WarcriesInRoar(uint skillId, Poe2Gems.Gem gem) => gem.Effect.Id != RoarEffect ? []
        : [.. _socketedSkills.Keys.Where(id => (id & ~0xf00u) == skillId && RoarGives(id) is not null).Order()];

    private List<byte[]> RoarTriggers(IReadOnlyList<uint> cries, double now)
    {
        var sent = new List<byte[]>();
        foreach (uint id in cries)
        {
            if (SocketedGemOf(id) is not { } inner || Poe2SkillKinds.Of(inner.Gem.Effect.Id) is not { Kind: Poe2SkillKinds.Kind.Warcry } info
                || GemCombat(id) is not { } combat || !SpendMana(id, out var spent)) continue;
            var at = Walk.Cell(now);
            sent.AddRange(spent);
            sent.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags));
            sent.AddRange(Warcry(id, inner.Gem, info, combat, now));
        }
        return sent;
    }
}
