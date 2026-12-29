using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Whirlwinds of Whirling Slash and Whirlwind Lance (1.0, build 27491293), by the keyword's text: "Whirlwinds Blind and Slow
/// the movement speed of enemies within them. If their creator crosses the edge of the Whirlwind it collapses, damaging and
/// Knocking Back enemies caught inside. … Trying to create a Whirlwind that would overlap with an existing Whirlwind instead
/// moves the existing Whirlwind and grants it a stage, making it larger and more damaging. A Whirlwind that overlaps an
/// Elemental Ground Surface" gains its element. The numbers are the storm set's: the radius and
/// <c>sandstorm_swipe_storm_radius_+_per_stage</c>, <c>sandstorm_swipe_storm_damage_+%_final_per_stage</c> ("per additional
/// stage": the first has neither), <c>whirling_slash_knockback_distance_+%_final_per_stage</c> (taken the same way: inferred, as the client does not read it), <c>sandstorm_swipe_max_stages</c>, <c>windstorm_base_maximum_number_of_storms</c>. A set
/// without a duration (Whirling Slash) stands until its creator leaves it.
/// The collapse reaches further than the storm, by <c>sandstorm_swipe_nova_radius_+</c> and its own part for each additional stage (0x141dc9e00).
/// "A Whirlwind can take on all Element Types at once" and applies "the Ground Surface's debuff to enemies inside the Whirlwind for 8 seconds"; on Blood
/// Ground both skills' whirlwinds gain 50 % of damage as physical (KeywordPopups Whirlwind, BloodGroundBoost: the number is in no stat).
/// Inferred: ignited ground's debuff, which is no buff of a duration, is what it does to who stands in it, as long as the whirlwind is over him.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string StormStages = "sandstorm_swipe_max_stages", StormSlow = "active_skill_base_slow_debuff_movement_speed_+%_final", StormBuff = "spear_sandstorm";

    /// <summary>How often a whirlwind renews its effects on what stands in it, and how long they last outside (seconds, ours).</summary>
    public const double WhirlwindTickSeconds = 0.2, WhirlwindLingerSeconds = 0.4;

    internal sealed class Whirlwind(AttackUse use, int set, (int X, int Y) cell, double until)
    {
        public AttackUse Use = use;
        public int Set { get; } = set;
        public (int X, int Y) Cell = cell;
        public double Until = until, Next;
        public int Stages = 1;
        public bool Inside;
        public readonly Dictionary<DamageType, Ground?> Boosts = [];   // what it has taken on, Physical for Blood Ground; the ground it came from
        public uint Id;   // the client's object
    }

    /// <summary>KeywordPopups Whirlwind and BloodGroundBoost.</summary>
    public const int BloodGroundGain = 50;
    public const double WhirlwindDebuffSeconds = 8;

    internal readonly List<Whirlwind> _whirlwinds = [];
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

    private static double CollapseRadius(Whirlwind w) => AreaCells(w.Use.Value(w.Set, "active_skill_base_area_of_effect_radius") + w.Use.Value(w.Set, "sandstorm_swipe_nova_radius_+")
        + (w.Stages - 1) * (w.Use.Value(w.Set, "sandstorm_swipe_storm_radius_+_per_stage") + w.Use.Value(w.Set, "sandstorm_swipe_nova_radius_+_per_stage")), w.Use.Modifiers.RadiusMultiplier);

    // `storm`: its stat set, the first further one of the skill unless given.
    private void RaiseWhirlwind(AttackUse use, (int X, int Y) cell, double now, int? storm = null)
    {
        if ((storm ?? WhirlwindSet(use)) is not (>= 0 and var set)) return;
        double seconds = use.Own(set, "base_skill_effect_duration") is > 0 and var ms ? ms / 1000.0 * use.Modifiers.DurationMultiplier : double.PositiveInfinity;
        int most = use.Value(set, StormStages);
        var made = new Whirlwind(use, set, cell, now + seconds) { Stages = use.Frenzied ? most + 1 : 1 };
        foreach (var counted in CountedGrounds()) made.Boosts[counted] = null;
        double radius = WhirlwindRadius(made, made.Stages);
        if (_whirlwinds.FirstOrDefault(w => Distance(w.Cell, cell) < WhirlwindRadius(w, w.Stages) + radius) is { } old)
        {
            old.Cell = cell;
            old.Until = Math.Max(old.Until, made.Until);
            old.Stages = Math.Max(old.Stages, Math.Max(made.Stages, Math.Min(most, old.Stages + 1)));
            foreach (var (type, ground) in made.Boosts) old.Boosts.TryAdd(type, ground);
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
            foreach (var g in GroundsUnder(w.Cell, radius, now).ToList())
            {
                if ((IsBlood(g) ? DamageType.Physical : ElementOf(g.Spec.Type)) is not { } taken) continue;
                bool had = w.Boosts.ContainsKey(taken);
                w.Boosts[taken] = g;
                if (!had && taken != DamageType.Physical) sent.AddRange(CatalysingDischarge(w.Use.SkillId, w.Cell, taken, now));
            }
            if (Distance(player, w.Cell) <= radius != w.Inside)
            {
                DropWhirlwind(w);
                if (SkillObjectPoe2.Enabled)
                    sent.Add(SpawnObject(ReleasedEffectType, new ServerObjectPoe2(ReleasedEffectType, w.Cell.X, w.Cell.Y, ["Positioned", "BaseEvents", "Animated"],
                        Model: w.Boosts.ContainsKey(DamageType.Fire) ? FireCollapseModel : CollapseModel).Blob(), now, 1).Create);
                sent.AddRange(AttackArea(Collapsing(w), w.Set, w.Cell, CollapseRadius(w), now));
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
                foreach (var (type, ground) in w.Boosts) sent.AddRange(WhirlwindDebuff(type, ground, i, now));
            }
        }
        return sent;
    }

    // The use whose storm set deals the collapse: more for each additional stage, and a share as the ground's element.
    private static AttackUse Collapsing(Whirlwind w)
    {
        double more = 1 + (w.Stages - 1) * w.Use.Value(w.Set, "sandstorm_swipe_storm_damage_+%_final_per_stage") / 100.0;
        var use = Weaker(w.Use, more) with { KnockbackMore = 1 + (w.Stages - 1) * w.Use.Value(w.Set, "whirling_slash_knockback_distance_+%_final_per_stage") / 100.0 };
        double share = w.Use.Value(w.Set, "windstorm_gain_all_damage_%_as_corresponding_element_if_empowered") / 100.0;
        return Gaining(use, w.Boosts.Keys.ToDictionary(t => t, t => t == DamageType.Physical ? BloodGroundGain / 100.0 : share));
    }

    private IEnumerable<byte[]> WhirlwindDebuff(DamageType type, Ground? ground, int i, double now) => type switch
    {
        DamageType.Cold => GroundAilmentOn(i, GroundAilment.Chill, WhirlwindDebuffSeconds, now),
        DamageType.Lightning => GroundAilmentOn(i, GroundAilment.Shock, WhirlwindDebuffSeconds, now),
        DamageType.Fire when ground?.Spec.Stand is { } stand => stand(i, now),
        _ => [],
    };
}
