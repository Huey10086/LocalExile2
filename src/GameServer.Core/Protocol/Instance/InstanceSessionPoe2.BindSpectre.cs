using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Bind Spectre: "Capture the spirit of a defeated monster, transforming this gem to instead allow you to summon the monster's ghost
/// as a Reviving Minion."
/// <list type="bullet">
/// <item>The corpse is consumed at the cast's release and the gem becomes "Spectre: {0}" (SkillGemSummonSpectre) in its slot, with its
/// level, quality and supports; the item names the monster (<see cref="Item.Tamed"/>, as a tamed beast's).</item>
/// <item>Which monsters: those not marked NotSpectre in MonsterVarieties, and of SpectreOverrides' those with a spectre
/// (data/poe2/monster-varieties.json "spectre"). Corpses of Unique monsters cannot be consumed (KeywordPopups Corpse).</item>
/// <item>The spectre is the monster, or its SpectreOverrides variety, at the gem's minion level, and comes and revives as the other
/// persistent minions; each reserves <see cref="SpectreSpirit"/>.</item>
/// </list>
/// Not built: the monster's own skills beyond its basic attack and shot.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BindSpectreEffect = "BindSpectrePlayer", SpectreEffect = "SummonSpectrePlayer";

    /// <summary>
    /// The Spirit one spectre reserves, by the monster's ExperienceMultiplier (percent): the client's 0x142b57100 (1.0, build 27491293),
    /// (it / 100) ^ 0.75 × 50, less 35 % up to 100, less an amount falling from 35 % to 0 from there to 180, at least 10.
    /// </summary>
    public static int SpectreSpirit(int experience)
    {
        float spirit = MathF.Pow(experience / 100f, 0.75f) * 50f;
        if (experience <= 100) spirit *= 0.65f;
        else if (experience <= 180) spirit *= (100 + Math.Clamp((int)(-35 + 35 * ((experience - 100f) / 80f)), -35, 0)) / 100f;
        return Math.Max(10, (int)spirit);
    }

    // Without a monster in the gem it summons nothing and costs nothing.
    private int SpectreIn(byte slot) => TamedIn(slot) is { } monster ? SpectreSpirit(monster.ExperienceMultiplier) : 0;

    // The corpse to bind: the one clicked, else the nearest to the aim, of those whose monster can be a spectre.
    private Corpse? PickSpectre(uint? target, (int X, int Y) at, double now)
    {
        var all = AllCorpses(now).Where(c => c.Index >= 0 && _monsters[c.Index].Variety is { Spectre: not 0 }).ToList();
        if (target is uint id && all.Find(c => c.Id == id) is { } clicked) return clicked;
        return all.Where(c => Distance(c.Cell, at) <= CorpsePickCells).MinBy(c => Distance(c.Cell, at));
    }

    private IEnumerable<byte[]> BindSpectre(uint skillId, Corpse corpse, double now)
    {
        byte slot = (byte)InstanceGemsPoe2.SlotOf(skillId);
        if (!UsableCorpse(corpse.Index) || _monsters[corpse.Index].Variety is not { Spectre: not 0 } variety
            || !_gems.TryGetValue(slot, out var g) || g.Gem.Effect.Id != BindSpectreEffect
            || _gemTable.Gems.FirstOrDefault(x => x.Effect.Id == SpectreEffect) is not { } spectre
            || _itemTypesByHash.GetValueOrDefault(spectre.Hash) is not { } type
            || GemInventory(slot).Items.FirstOrDefault(e => e.Item.TypeHash == g.Gem.Hash) is not { } held) return [];
        var sent = ConsumeCorpse(corpse, skillId, now).ToList();
        var item = SlotItem(slot);
        _gemItems[slot] = item with
        {
            TypeHash = spectre.Hash, Components = type.Components, VisualIdentity = type.VisualIdentity, GemExperience = spectre.ItemExperience(g.Level),
            Tamed = new(variety.Spectre, (byte)MonsterRarity.Normal, []),
        };
        _gems[slot] = (spectre.As(item, AddedGemQuality()), g.Level);
        sent.AddRange(RenewSlottedGem(held.Id, slot));
        sent.Add(SkillListUpdate([skillId]));
        GemsAndItemsChanged();
        return sent;
    }

    // ---- what a minion gem says of its own minions ----

    // A stat of the gem's main stat set for its minions, its quality included (the client counts the active_skill_minion_* ones in the
    // minion's own totals, 0x1427c5690 for the damage).
    private (Poe2Gems.Effect Effect, Poe2Gems.Combat? Combat)? GemStatsOf(uint skillId) =>
        SkillKind(skillId) is { } kind ? (kind.Gem.Effect, kind.Combat) : GemOf(skillId) is { } gem ? (gem.Gem.Effect, GemCombat(skillId)) : null;   // Unearth is no "kind"

    private int MinionGemStat(uint skillId, string stat)
    {
        if (skillId == 0 || GemStatsOf(skillId) is not { } of) return 0;
        // A level's stats stand in its set; the few that Combat.Stats repeats are the same ones, as its supports left them.
        return (of.Effect.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(stat) : 0)
            + (of.Combat is not { } level ? 0 : level.Stats.TryGetValue(stat, out int own) ? own : level.Sets?.FirstOrDefault(x => x.Set == 0)?.Stats.GetValueOrDefault(stat) ?? 0);
    }

    // The gem's more damage of its minions. active_skill_hidden_minion_damage_+%_final (a spectre's and a tamed beast's 25) stands in
    // no text and in none of the client's sums; that the server counts it as the shown one is inferred from its name.
    private double MinionGemDamage(uint skillId) => Math.Max(0, 1 + MinionGemStat(skillId, "active_skill_minion_damage_+%_final") / 100.0)
        * Math.Max(0, 1 + MinionGemStat(skillId, "active_skill_hidden_minion_damage_+%_final") / 100.0);
}
