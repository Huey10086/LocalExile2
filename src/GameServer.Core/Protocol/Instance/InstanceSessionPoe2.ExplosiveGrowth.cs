using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Accelerated Growth and Malignant Growth (support_explosive_growth_trigger_explosion_on_plant_growth): a plant of the supported skill that becomes
/// Overgrown triggers TriggeredExplosiveGrowthPlayer or ...PlayerTwo at the supported gem's level, with the gem's supports; that of an attack
/// (Vine Arrow, Toxic Growth) the attack form, ...AttackPlayer or ...AttackPlayerTwo, which hits for a share of the weapon's damage.
/// The client's class TriggeredExplosiveGrowth (action 0x2ac8, table 0x1438864d8) draws one plant for one action (0x1417a6a10; the second one's model
/// with explosive_growth_use_tier2_plant) and bursts it over the area radius (0x1417a6c70). It sets when and where itself (0x141fbedd0), by a TinyMT32
/// over the action's sequence, its clone number, the player's object and five zeros: support_explosive_growth_explosion_delay_X_ms up to 0.3 seconds
/// more or less, and 5 cells to the secondary radius away at any angle, again up to ten times while the way there is closed.
/// </summary>
/// <remarks>Inferred: a fissure is one plant, however many of its pieces turn, and its flower comes up at the middle one of those that turned first;
/// a plant that is Overgrown from the start triggers it too. The bundle the text speaks of is the second one's model: one burst.</remarks>
public sealed partial class InstanceSessionPoe2
{
    private const string GrowthTrigger = "support_explosive_growth_trigger_explosion_on_plant_growth", GrowthDelay = "support_explosive_growth_explosion_delay_X_ms",
        GrowthSecond = "explosive_growth_use_tier2_plant";

    /// <summary>What each of the two supports triggers, of an attack and of a spell.</summary>
    internal static readonly IReadOnlyDictionary<string, (string Attack, string Spell)> GrowthOf = new Dictionary<string, (string, string)>
    {
        ["SupportExplosiveGrowthPlayer"] = ("TriggeredExplosiveGrowthAttackPlayer", "TriggeredExplosiveGrowthPlayer"),
        ["SupportExplosiveGrowthPlayerTwo"] = ("TriggeredExplosiveGrowthAttackPlayerTwo", "TriggeredExplosiveGrowthPlayerTwo"),
    };

    // Stats' rows and one: active_skill_secondary_area_of_effect_radius, and the two that only this class reads.
    private static uint GrowthRangeKey => 0x42bau;
    private static uint GrowthDelayKey => 0x5debu;
    private static uint GrowthSecondKey => 0x7118u;

    private readonly List<((int X, int Y) Cell, double At)> _growths = [];

    /// <summary>The explosive flowers that stand: where, and when each bursts (tests, the bot).</summary>
    public IReadOnlyList<((int X, int Y) Cell, double At)> ExplosiveFlowers { get { lock (_lock) return [.. _growths]; } }

    /// <summary>When and where the client lets a flower burst: the seconds beside its delay, and its place (0x141fbedd0).</summary>
    public static (double Beside, (int X, int Y) Cell) GrowthPlace(ushort sequence, uint player, (int X, int Y) plant, int range, Func<int, int, bool> open)
    {
        var mt = new Poe2TinyMt(sequence, 0, player, 0, 0, 0, 0, 0);
        double beside = mt.Uniform(-0.3f, 0.3f);
        var cell = plant;
        for (int n = 0; n < 10; n++)
        {
            float far = mt.Uniform(5f, range), way = mt.Uniform(0f, 2 * MathF.PI);
            cell = (plant.X + (int)(MathF.Sin(way) * far), plant.Y + (int)(MathF.Cos(way) * far));
            if (BossBodyMovesPoe2.LastWalkable(plant, cell, open) == cell) break;
        }
        return (beside, cell);
    }

    // A plant of the skill became Overgrown at the cell.
    private IEnumerable<byte[]> PlantOvergrew(uint skillId, (int X, int Y) plant, double now)
    {
        List<byte[]> sent = [.. PlantOvergrew(now)];
        if (GemOf(skillId) is not { } gem || GemModifiers(skillId).Stat(GrowthTrigger) == 0) return sent;
        foreach (var (support, _) in SupportsOf(gem.Slot))
        {
            if (!GrowthOf.TryGetValue(support.Effect.Id, out var forms) || Matching(GemModifiers(skillId), forms.Attack, forms.Spell) is not { } growth) continue;
            int range, delay;
            ushort sequence;
            bool second;
            if (growth.Is("Attack"))
            {
                if (Ready(skillId, growth, plant, now) is not { } attack) continue;
                (delay, second, sequence) = (attack.Stat(GrowthDelay), attack.Stat(GrowthSecond) != 0, NextActionSequence(PlayerId));
                range = SkillModifiers.Radius(attack.Stat("active_skill_base_secondary_area_of_effect_radius"), attack.Modifiers.RadiusMultiplier);
                PlantFlower(range, delay, plant, now, sequence, (cell, t) => TriggeredArea(attack, cell, t));
            }
            else
            {
                if (TriggeredSpell(skillId, growth, plant, now) is not { } spell) continue;
                (delay, second, sequence) = (spell.Def.First.Stat(GrowthDelay), spell.Def.First.Stat(GrowthSecond) != 0, (ushort)spell.Cast.Sequence);
                range = PlantFlower(spell, plant, now, sequence);
            }
            if (FurtherRecord(skillId, growth) is var (record, radius))
            {
                record = record with { SkillStats = [.. (record.SkillStats ?? []).Where(s => s.Key != GrowthRangeKey && s.Key != GrowthDelayKey && s.Key != GrowthSecondKey),
                    (GrowthRangeKey, range), (GrowthDelayKey, delay), .. second ? [(GrowthSecondKey, 1)] : Array.Empty<(uint, int)>()] };
                if (_growthShown != (record.Id, record.EffectsPerLevelRow, radius, range))
                {
                    _growthShown = (record.Id, record.EffectsPerLevelRow, radius, range);
                    sent.Add(SkillsUpdate([record]));
                }
                sent.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, sequence, plant.X, plant.Y, TriggeredPartFlags));
            }
        }
        return sent;
    }

    // One explosive flower beside a plant or an enemy, by the sequence of its action: its range.
    private int PlantFlower(SpellCast spell, (int X, int Y) plant, double now, ushort sequence)
    {
        var first = spell.Def.First;
        int range = SkillModifiers.Radius(first.SecondaryRadius, spell.Area);
        if (spell.Def.Main is not { } main) return range;
        PlantFlower(range, first.Stat(GrowthDelay), plant, now, sequence, (cell, t) => SpellHitArea(spell, main, cell, SpellRadius(main.Radius, spell), t));
        return range;
    }

    private void PlantFlower(int range, int delay, (int X, int Y) plant, double now, ushort sequence, Func<(int X, int Y), double, IEnumerable<byte[]>> burst)
    {
        var (beside, cell) = GrowthPlace(sequence, PlayerId, plant, range, WalkableCell);
        var flower = (cell, now + delay / 1000.0 + beside);
        _growths.Add(flower);
        Schedule(flower.Item2, t =>
        {
            _growths.Remove(flower);
            return burst(cell, t);
        });
    }

    private (uint Id, uint Row, int Radius, int Range)? _growthShown;
}
