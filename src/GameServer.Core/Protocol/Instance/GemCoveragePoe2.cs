using System.Text.Json;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What the server does with each gem of gems.json / supports.json, for the gem coverage matrix
/// (scripts/re/poe2/gem_coverage.py → Agents/docs/poe2-gem-coverage.md): the path a skill gem's use takes on the server
/// (<see cref="HandlerOf"/>) and the <see cref="SkillModifiers"/> member each support stat goes into
/// (<see cref="SupportsPoe2.Bucket"/>). The Gateway writes it with <c>poe2-gem-coverage &lt;out.json&gt;</c>; the
/// script joins it with the stats' uses in the source.
/// </summary>
public static class GemCoveragePoe2
{
    /// <summary>The server path of a skill gem's use, asked in the order of the session's own dispatch: <c>hand</c> (the second skill
    /// of a reservation, InstanceSessionPoe2.Glory.cs), <c>kind:&lt;Kind&gt;</c> (<see cref="Poe2SkillKinds"/>: minions, curses, marks,
    /// offerings, persistent buffs, warcries; a persistent one with a behaviour too is played by the engine while it is on),
    /// <c>engine</c> (a behaviour of the skill engine's registry), <c>engine:spell</c> and <c>engine:channel</c> (any other spell whose
    /// damage the spells' model can place, <see cref="PlaysAsSpell"/>), <c>unearth</c>, <c>attack:&lt;Shape&gt;</c>
    /// (<see cref="AttacksPoe2.ShapeOf"/>: strikes, slams, projectiles ...), or null: no code of its own, see <see cref="FallbackOf"/>.</summary>
    public static string? HandlerOf(Poe2Gems.Gem gem)
    {
        if (gem.Kind == Poe2Gems.SupportKind) return null;
        var e = gem.Effect;
        if (InstanceSessionPoe2.IsHandSkill(e.Id)) return "hand";
        if (e.Id == InstanceSessionPoe2.DevourEffect) return "devour";
        bool registered = e.ActiveSkill is { } active && InstanceSessionPoe2.Skills.Find(active) is not null || InstanceSessionPoe2.Skills.Find(e.Id) is not null;
        if (Poe2SkillKinds.Of(e.Id) is { } info)
            return "kind:" + info.Kind + (registered && info.Kind == Poe2SkillKinds.Kind.Persistent ? ", engine while on" : "");
        if (registered) return "engine";
        if (gem.Levels.Any(l => PlaysAsSpell(gem, l.GemLevel))) return gem.Is("Channel") ? "engine:channel" : "engine:spell";
        // Any other effect with a MinionType summons nothing (InstanceSessionPoe2.IsUnearth), but the one that strikes itself.
        if (e.Minion && e.Id != InstanceSessionPoe2.NightmareEffect) return e.Id == UnearthEffect ? "unearth" : null;
        return AttacksPoe2.ShapeOf(gem, gem.Levels.FirstOrDefault()?.Combat) is { } shape ? "attack:" + shape : null;
    }

    /// <summary>What the use of a skill gem without a path (<see cref="HandlerOf"/>) does: <c>not cast</c> (triggered, or on by itself),
    /// <c>echo</c> (a minion's: the action alone) or <c>weapon swing</c> (its record has the hand's values, so it lands as a hit of the
    /// weapon). Null with a path, and for a support.</summary>
    public static string? FallbackOf(Poe2Gems.Gem gem) =>
        gem.Kind == Poe2Gems.SupportKind || HandlerOf(gem) is not null ? null
        : gem.Is("Triggered") || gem.Is("InbuiltTrigger") || gem.Is("Persistent") || gem.Is("HasReservation") ? "not cast"
        : gem.Effect.Minion ? "echo" : "weapon swing";

    /// <summary>Whether the server refuses the use by default, as the real client was hung by the skill or never sent it.</summary>
    public static bool RefusedByDefault(Poe2Gems.Gem gem) =>
        InstanceSessionPoe2.UntriedSkills.Contains(gem.Effect.Id) || InstanceSessionPoe2.HangsTheClient.Contains(gem.Effect.Id);

    // The skill types of what the player does not cast itself: a triggered skill, an aura, a totem's or a minion's.
    internal static readonly string[] NotCastTypes = ["Persistent", "Triggered", "InbuiltTrigger", "Minion", "SummonsTotem", "SummonsAttackTotem", "UsedByTotem", "Aura", "HasReservation"];

    /// <summary>Whether a spell gem without a behaviour or a kind of its own is played by the general rule at this level: the session's
    /// dispatch asks this too.</summary>
    internal static bool PlaysAsSpell(Poe2Gems.Gem gem, int level) =>
        gem.Kind == Poe2Gems.SkillKind && gem.Is("Spell") && !gem.Is("Attack") && !NotCastTypes.Any(gem.Is) && Poe2SkillKinds.Of(gem.Effect.Id) is null
        && Poe2Spells.Resolve(gem, level) is { Kind: not SpellKind.None };

    /// <summary>Unearth's GrantedEffects Id: its own path (InstanceSessionPoe2.Minions.cs, the gem's minion skill).</summary>
    public const string UnearthEffect = "UnearthPlayer";

    /// <summary>The coverage data as JSON: { "skills": [{ row, name, kind, effect, activeSkill, handler, fallback, refused }],
    /// "supportBuckets": { stat: member or null } } for every gem and every stat of every support level.</summary>
    public static string Export(Poe2Gems table)
    {
        var skills = table.Gems.OrderBy(g => g.Row).Select(g => new
        {
            row = g.Row, name = g.Name, kind = g.Kind, effect = g.Effect.Id, activeSkill = g.Effect.ActiveSkill, handler = HandlerOf(g),
            fallback = FallbackOf(g), refused = RefusedByDefault(g),
        }).ToList();
        var buckets = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var g in table.Gems)
            foreach (var level in g.SupportData?.Levels ?? [])
                foreach (var (stat, value) in level.Stats)
                    buckets.TryAdd(stat, SupportsPoe2.Bucket(stat, value == 0 ? 1 : value));
        return JsonSerializer.Serialize(new { skills, supportBuckets = buckets }, new JsonSerializerOptions { WriteIndented = true });
    }
}
