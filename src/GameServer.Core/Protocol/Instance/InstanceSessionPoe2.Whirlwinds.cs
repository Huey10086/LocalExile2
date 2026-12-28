using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Whirlwinds of Whirling Slash and Whirlwind Lance (1.0, build 27491293), by the keyword's text: "Whirlwinds Blind and Slow
/// the movement speed of enemies within them. If their creator crosses the edge of the Whirlwind it collapses, damaging and
/// Knocking Back enemies caught inside. … Trying to create a Whirlwind that would overlap with an existing Whirlwind instead
/// moves the existing Whirlwind and grants it a stage, making it larger and more damaging. A Whirlwind that overlaps an
/// Elemental Ground Surface" gains its element. The numbers are the storm set's: the radius and
/// <c>sandstorm_swipe_storm_radius_+_per_stage</c>, <c>sandstorm_swipe_storm_damage_+%_final_per_stage</c> ("per additional
/// stage": the first has neither), <c>sandstorm_swipe_max_stages</c>, <c>windstorm_base_maximum_number_of_storms</c>. A set
/// without a duration (Whirling Slash) stands until its creator leaves it.
/// Not here: Blood Ground, and the knockback's distance by stage.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string StormStages = "sandstorm_swipe_max_stages", StormSlow = "active_skill_base_slow_debuff_movement_speed_+%_final", StormBuff = "spear_sandstorm";

    /// <summary>How often a whirlwind renews its effects on what stands in it, and how long they last outside (seconds, ours).</summary>
    public const double WhirlwindTickSeconds = 0.2, WhirlwindLingerSeconds = 0.4;

    private sealed class Whirlwind(AttackUse use, int set, (int X, int Y) cell, double until)
    {
        public AttackUse Use = use;
        public int Set { get; } = set;
        public (int X, int Y) Cell = cell;
        public double Until = until, Next;
        public int Stages = 1;
        public bool Inside;
        public DamageType? Element;
        public uint Id;   // the client's object
    }

    private readonly List<Whirlwind> _whirlwinds = [];
    private readonly Dictionary<int, (double Until, double Slow)> _stormSlowed = [];

    /// <summary>The whirlwinds that stand: their cell, stages and radius in cells.</summary>
    public IReadOnlyList<((int X, int Y) Cell, int Stages, double Radius)> Whirlwinds
    {
        get { lock (_lock) return [.. _whirlwinds.Select(w => (w.Cell, w.Stages, WhirlwindRadius(w, w.Stages)))]; }
    }

    /// <summary>The share of its movement speed a monster in a whirlwind keeps.</summary>
    public double MonsterInWhirlwind(int i, double now) => _stormSlowed.TryGetValue(i, out var s) && now < s.Until ? 1 - s.Slow / 100 * MonsterSlowShare(i) : 1;

    private static int WhirlwindSet(AttackUse use) => HitDebuffs ? Enumerable.Range(0, use.Count).FirstOrDefault(k => k > 0 && use.Own(k, StormStages) is > 0, -1) : -1;

    private static double WhirlwindRadius(Whirlwind w, int stages) => AreaCells(w.Use.Value(w.Set, "active_skill_base_area_of_effect_radius")
        + (stages - 1) * w.Use.Value(w.Set, "sandstorm_swipe_storm_radius_+_per_stage"), w.Use.Modifiers.RadiusMultiplier);

    // `storm`: its stat set, the first further one of the skill unless given.
    private void RaiseWhirlwind(AttackUse use, (int X, int Y) cell, double now, int? storm = null)
    {
        if ((storm ?? WhirlwindSet(use)) is not (>= 0 and var set)) return;
        double seconds = use.Own(set, "base_skill_effect_duration") is > 0 and var ms ? ms / 1000.0 * use.Modifiers.DurationMultiplier : double.PositiveInfinity;
        int most = use.Value(set, StormStages);
        var made = new Whirlwind(use, set, cell, now + seconds) { Stages = use.Frenzied ? most + 1 : 1, Element = CountedGround() };
        double radius = WhirlwindRadius(made, made.Stages);
        if (_whirlwinds.FirstOrDefault(w => Distance(w.Cell, cell) < WhirlwindRadius(w, w.Stages) + radius) is { } old)
        {
            old.Cell = cell;
            old.Until = Math.Max(old.Until, made.Until);
            old.Stages = Math.Max(old.Stages, Math.Max(made.Stages, Math.Min(most, old.Stages + 1)));
            made = old;
        }
        else
        {
            var own = _whirlwinds.Where(w => w.Use.SkillId == use.SkillId).ToList();
            foreach (var w in own.Take(own.Count - Math.Max(1, use.Value(set, "windstorm_base_maximum_number_of_storms")) + 1)) DropWhirlwind(w);
            _whirlwinds.Add(made);
        }
        if (made.Id != 0) _stormMessages.Add(RemoveWorldObject(made.Id));   // moved: made anew
        made.Id = PlaceSkillObject(WhirlwindObject, cell, now, owner: PlayerId, model: use.Gem.Effect.Id == BannerWhirlwind ? StandardModels + "Maraketh_whirlwind.ao" : WhirlwindModel);
        made.Inside = Distance(Walk.Cell(now), cell) <= WhirlwindRadius(made, made.Stages);
    }

    /// <summary>The client's object (MiscObjects SandstormSwipeStorm; its type has no model) and the models of the storm and of its
    /// collapse (MiscAnimated SandstormSwipeSandstorm, SandstormSwipeNova, SandstormSwipeNovaIgnited; each clip is a second). The
    /// models have a clip per stage; the server's object plays the first. That these belong together is inferred from their names.</summary>
    public const string WhirlwindObject = "Metadata/Effects/Spells/sandstorm_swipe/sandstorm_swipe_storm",
        WhirlwindModel = "Metadata/Effects/Spells/spear_whirlingslash/whirlingSlash_AoE.ao";
    private const string CollapseModel = "Metadata/Effects/Spells/spear_whirlingslash/detonation_AoE.ao", FireCollapseModel = "Metadata/Effects/Spells/spear_whirlingslash/detonation_AoE_FIRE.ao";

    private void DropWhirlwind(Whirlwind w)
    {
        if (_whirlwinds.Remove(w) && w.Id != 0) _stormMessages.Add(RemoveWorldObject(w.Id));
    }

    private IEnumerable<byte[]> WhirlwindTick(double now)
    {
        if (_whirlwinds.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var w in _whirlwinds.Where(w => now >= w.Until).ToList()) DropWhirlwind(w);
        var player = Walk.Cell(now);
        foreach (var w in _whirlwinds.ToList())
        {
            double radius = WhirlwindRadius(w, w.Stages);
            var had = w.Element;
            w.Element = GroundElement(w.Cell, radius, now) ?? w.Element;
            if (w.Element is { } boosted && boosted != had) sent.AddRange(CatalysingDischarge(w.Use.SkillId, w.Cell, boosted, now));
            if (Distance(player, w.Cell) <= radius != w.Inside)
            {
                DropWhirlwind(w);
                if (SkillObjectPoe2.Enabled)
                    sent.Add(SpawnObject(ReleasedEffectType, new ServerObjectPoe2(ReleasedEffectType, w.Cell.X, w.Cell.Y, ["Positioned", "BaseEvents", "Animated"],
                        Model: w.Element == DamageType.Fire ? FireCollapseModel : CollapseModel).Blob(), now, 1).Create);
                sent.AddRange(AttackArea(Collapsing(w), w.Set, w.Cell, radius, now));
                sent.AddRange(WhirlwindCollapsed(w, now));
                continue;
            }
            if (now < w.Next) continue;
            w.Next = now + WhirlwindTickSeconds;
            double slow = -w.Use.Value(w.Set, StormSlow) * SlowMagnitude(w.Use);
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, w.Cell, radius, now)) continue;
                Provoke(i);
                _stormSlowed[i] = (now + WhirlwindLingerSeconds, slow);
                if (!HasBuff(MonsterId(i), StormBuff, now + WhirlwindTickSeconds))
                    sent.AddRange(ApplyBuff(MonsterId(i), StormBuff, WhirlwindLingerSeconds, now, w.Use.SkillId, values: [-(int)Math.Round(slow)]));
                if (!HasBuff(MonsterId(i), BlindBuff, now + BlindSeconds / 2)) sent.AddRange(BlindMonster(i, now, w.Use.SkillId));
            }
        }
        return sent;
    }

    // The use whose storm set deals the collapse: more for each additional stage, and a share as the ground's element.
    private static AttackUse Collapsing(Whirlwind w)
    {
        double more = 1 + (w.Stages - 1) * w.Use.Value(w.Set, "sandstorm_swipe_storm_damage_+%_final_per_stage") / 100.0;
        var use = Weaker(w.Use, more);
        return w.Element is { } element ? Gaining(use, element, w.Use.Value(w.Set, "windstorm_gain_all_damage_%_as_corresponding_element_if_empowered") / 100.0) : use;
    }
}
