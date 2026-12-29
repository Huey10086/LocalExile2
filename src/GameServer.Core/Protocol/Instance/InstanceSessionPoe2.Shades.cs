using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The rules of Shades as the 1.0 client's calculators have them (build 27491293).</summary>
public static class ShadesPoe2
{
    /// <summary>GameConstants BaseShadeLifetimeMs and BaseMaximumNumberOfShadesLimit (rows 179, 180).</summary>
    public const int LifetimeMs = 6000, BaseLimit = 3;

    /// <summary>0x14272e430: the skill's own life and its share of the player's maximum, then the increase and the supports' factor.</summary>
    public static int Life(int own, int ownerPercent, int ownerMaximum, int increased, int final) => (int)Math.Round(
        (own + (int)Math.Round(ownerPercent / 100.0 * ownerMaximum, MidpointRounding.AwayFromZero))
        * (Math.Max(0, 100 + increased) / 100.0) * (Math.Max(0, 100 + final) / 100.0), MidpointRounding.AwayFromZero);

    /// <summary>0x14272e150: six seconds for a skill without a duration of its own. What makes a Shade's duration longer adds up with
    /// what makes a skill effect's.</summary>
    public static double Seconds(int ownMs, int addedMs, double increased, double more) =>
        ((ownMs != 0 ? ownMs : LifetimeMs) + addedMs) / 1000.0 * Math.Max(0, 1 + increased / 100) * more;

    /// <summary>0x14272e6e0: how many stand; doubled once, whatever doubles it.</summary>
    public static int Limit(int added, bool doubled) => Math.Max(0, (BaseLimit + added) * (doubled ? 2 : 1));
}

/// <summary>
/// Shades (KeywordPopups Shade; <see cref="ShadesPoe2"/>): "spectral clones of you. Enemies cannot distinguish between you and your Shades …
/// cannot move and will not act on their own". No minions: nothing that counts, strengthens or raises minions touches them.
/// Ours: the limit is one for all skills and the oldest goes; a Shade has the player's look, as Lingering Illusion's copy has.
/// Open: their resistances, the player's exact stance and the art of base_skill_shade_duplicant_art_variation; Echoes of Ambushing
/// attacks need Stealth.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>A Shade that is gone: where it stood, the skill that made it, and whether an enemy killed it.</summary>
    internal readonly record struct ShadeEnd((int X, int Y) Cell, uint SkillId, bool Killed);

    internal sealed record ShadeOf(uint SkillId);

    private readonly Queue<(double At, int Amount)> _shadesMade = [];

    /// <summary>What answers a Shade's end (supports and nodes).</summary>
    private readonly List<Func<ShadeEnd, double, IEnumerable<byte[]>>> _onShadeEnd = [];

    /// <summary>The Shades that stand, the oldest first.</summary>
    public IReadOnlyList<(uint Id, uint SkillId, (int X, int Y) Cell, int Life, double Until)> Shades(double now)
    {
        lock (_lock) return [.. StandingShades().Select(m => (m.Id, m.Shade!.SkillId, MinionCell(m, now), m.Life, m.Expires))];
    }

    internal IEnumerable<Minion> StandingShades() => _minions.Where(m => m.Shade is not null && m.Life > 0);

    private int ShadeLimit(uint skillId)
    {
        var bag = PassiveStatBag();
        var own = SkillStatBag(skillId);
        int Both(string id) => bag.GetValueOrDefault(id) + own.GetValueOrDefault(id);
        return ShadesPoe2.Limit(Both("base_number_of_shades_limit_+"),
            Both("skill_has_double_limit") != 0 || bag.GetValueOrDefault("shade_limit_doubled_while_no_helmet") != 0 && WornType(Poe2Equipment.HelmRow) is null);
    }

    /// <summary>A skill leaves a Shade at a cell. The oldest go when there are more than the limit.</summary>
    internal IEnumerable<byte[]> CreateShade(uint skillId, (int X, int Y) cell, double now, Poe2Gems.Gem? triggered = null)
    {
        var sent = OneShade(skillId, cell, now, triggered);
        return sent.Count == 0 ? sent : [.. sent, .. AdditionalShades(cell, now, at => OneShade(skillId, at, now, triggered))];
    }

    private List<byte[]> OneShade(uint skillId, (int X, int Y) cell, double now, Poe2Gems.Gem? triggered)
    {
        if (_playerLife <= 0 || GemOf(skillId) is not { } socketed) return [];
        // A skill that the gem's own sets off makes it by its values, at the gem's level.
        var gem = (Gem: triggered ?? socketed.Gem, socketed.Level);
        if (gem.Gem.At(gem.Level)?.Combat is not { } combat) return [];
        var bag = PassiveStatBag();
        var modifiers = triggered is null ? GemModifiers(skillId) : SupportsPoe2.Modifiers(triggered, SupportsOf((byte)InstanceGemsPoe2.SlotOf(skillId)), SkillPlayerStats());
        int Own(string id) => gem.Gem.Effect.Stat(combat, 0, id);
        int life = Math.Max(1, ShadesPoe2.Life(Own("skill_shade_base_maximum_life"), Own("duplicant_skill_base_maximum_life_%_of_owner_maximum_life"), _maximumLife,
            bag.GetValueOrDefault("shade_maximum_life_+%") + (QualityGifts ? Own("shade_maximum_life_+%") : 0), modifiers.Stat("support_shade_maximum_life_+%_final")));
        double seconds = ShadesPoe2.Seconds(Own("base_skill_effect_duration"), Own("shade_base_idle_lifetime_ms_+"),
            modifiers.DurationIncrease + Own("shade_duration_+%") + bag.GetValueOrDefault("shade_duration_+%"), modifiers.DurationMore);
        var sent = new List<byte[]>();
        int limit = ShadeLimit(skillId);
        if (limit <= 0) return [];
        while (StandingShades().Count() >= limit) sent.AddRange(Unsummon(_minions.FindIndex(m => m.Shade is not null && m.Life > 0), now));
        var shade = new Minion
        {
            Id = _nextItemId++, Monster = new("Shade", 0, 1, new MonsterObjectPoe2(cell.X, cell.Y, (uint)life, MonsterObjectPoe2.BaseComponents)),
            Walk = new MonsterWalk(cell.X, cell.Y, 1), Life = life, SummonedAt = now, FreeAt = double.PositiveInfinity, Expires = now + seconds,
            Illusion = _ => { }, Shade = new(skillId),
        };
        _minions.Add(shade);
        // "Inflict {0} Critical Weakness on Enemies within 3 metres of Shades you create". Inferred: once, as it is made.
        if (bag.GetValueOrDefault("apply_X_stacks_of_critical_weakness_on_enemies_within_3m_of_shades_you_create") is > 0 and var weakens)
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, cell, AreaCells(30), now)) sent.AddRange(WeakenToCriticals(i, weakens, skillId, now));
        _shadesMade.Enqueue((now, 1));
        GainGloryFrom(GloryPerShade, 1, now);
        var actor = _player with { Name = "Shade", GridX = cell.X, GridY = cell.Y, Skills = ShadeSkills(), QuestFlags = null, LeagueQuestFlags = null, Life = (uint)life };
        return [.. sent, InstanceProtocolPoe2.CreateObject(shade.Id, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob()), WeaponRecordsOf(shade.Id), .. ShowShades(now)];
    }

    // Its end, from Unsummon: no corpse and nothing of a minion's death.
    private IEnumerable<byte[]> ShadeGone(Minion shade, double now)
    {
        var end = new ShadeEnd(MinionCell(shade, now), shade.Shade!.SkillId, shade.Life <= 0);
        return [RemoveWorldObject(shade.Id), .. ShowShades(now), .. PowerFromShade(end, now), .. _onShadeEnd.SelectMany(answer => answer(end, now)), .. ShadeExplodes(end, now), .. VoidIllusionExplodes(end, now)];
    }

    // The buff that counts them for the player.
    private IEnumerable<byte[]> ShowShades(double now) => StandingShades().Count() is > 0 and var count
        ? ApplyBuff(PlayerId, "display_shade_count", StandingShades().Max(m => m.Expires) - now, now, stacks: count)
        : RemoveBuff(PlayerId, "display_shade_count");
}
