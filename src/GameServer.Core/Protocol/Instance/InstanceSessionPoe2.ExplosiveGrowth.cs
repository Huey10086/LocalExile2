using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Accelerated Growth and Malignant Growth (support_explosive_growth_trigger_explosion_on_plant_growth): a plant of the supported skill that becomes
/// Overgrown triggers TriggeredExplosiveGrowthPlayer or ...PlayerTwo at the supported gem's level, with the gem's supports.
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

    /// <summary>The spell each of the two supports triggers.</summary>
    internal static readonly IReadOnlyDictionary<string, string> GrowthOf = new Dictionary<string, string>
    {
        ["SupportExplosiveGrowthPlayer"] = "TriggeredExplosiveGrowthPlayer",
        ["SupportExplosiveGrowthPlayerTwo"] = "TriggeredExplosiveGrowthPlayerTwo",
    };

    // Stats' rows and one: active_skill_secondary_area_of_effect_radius, and the two that only this class reads.
    private static uint GrowthRangeKey => Poe2Build.Stat(0x42b9);
    private static uint GrowthDelayKey => Poe2Build.Stat(0x5dea);
    private static uint GrowthSecondKey => Poe2Build.Stat(0x7114);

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
            if (!GrowthOf.TryGetValue(support.Effect.Id, out var id) || _gemTable.Triggered(id) is not { } growth
                || TriggeredSpell(skillId, growth, plant, now) is not { } spell) continue;
            var first = spell.Def.First;
            int range = PlantFlower(spell, plant, now, (ushort)spell.Cast.Sequence);
            if (FurtherRecord(skillId, growth) is var (record, radius))
            {
                record = record with { SkillStats = [.. (record.SkillStats ?? []).Where(s => s.Key != GrowthRangeKey && s.Key != GrowthDelayKey && s.Key != GrowthSecondKey),
                    (GrowthRangeKey, range), (GrowthDelayKey, first.Stat(GrowthDelay)), .. first.Stat(GrowthSecond) != 0 ? [(GrowthSecondKey, 1)] : Array.Empty<(uint, int)>()] };
                if (_growthShown != (record.Id, record.EffectsPerLevelRow, radius, range))
                {
                    _growthShown = (record.Id, record.EffectsPerLevelRow, radius, range);
                    sent.Add(SkillsUpdate([record]));
                }
                sent.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, (ushort)spell.Cast.Sequence, plant.X, plant.Y, TriggeredPartFlags));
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
        var (beside, cell) = GrowthPlace(sequence, PlayerId, plant, range, WalkableCell);
        var flower = (cell, now + first.Stat(GrowthDelay) / 1000.0 + beside);
        _growths.Add(flower);
        Schedule(flower.Item2, t =>
        {
            _growths.Remove(flower);
            return SpellHitArea(spell, main, cell, SpellRadius(main.Radius, spell), t);
        });
        return range;
    }

    private (uint Id, uint Row, int Radius, int Range)? _growthShown;
}
