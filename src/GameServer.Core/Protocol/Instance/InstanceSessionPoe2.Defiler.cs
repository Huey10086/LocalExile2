using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Defiler, the Witch's buff of orbiting bones (KeywordPopups 1082; buff <c>bones_buff</c>): "Having any amount of Defiler grants 10% more
/// Physical Spell damage. You can accumulate a maximum of 10 Defiler, but gaining more does not affect the Magnitude".
/// <list type="bullet">
/// <item>Crypt Keeper: "Every 3 seconds, Consume a Corpse in your Presence to gain 1 Defiler". The nearest is taken, and at ten too
/// (both ours).</item>
/// <item>Bone Armour: "Take -150 Physical Damage from Hits while you have Defiler", after the armour (inferred), and "Lose 1 Defiler when
/// you take Physical Damage from a Hit".</item>
/// <item>Bone Spike: "Bone Spells remove 1 Defiler if able to gain 30% increased Critical Hit Chance", for that use.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const int MaximumDefiler = 10, DefilerMore = 10;
    private const string DefilerBuff = "bones_buff";
    private const double DefilerSeconds = 3;

    private int _defiler;
    private double _nextDefiler;
    private readonly HashSet<uint> _defiledSpells = [];   // the bone spells whose last use removed one

    /// <summary>The player's Defiler.</summary>
    public int Defiler { get { lock (_lock) return _defiler; } }

    private IEnumerable<byte[]> DefilerTick(double now)
    {
        if (_playerLife <= 0) { _defiler = 0; yield break; }
        if (now < _nextDefiler || PassiveStat("consume_nearby_corpse_every_3_seconds_to_gain_bones_buff") <= 0) yield break;
        var player = Walk.Cell(now);
        double reach = PresenceCells();
        if (AllCorpses(now).Where(c => Distance(c.Cell, player) <= reach).OrderBy(c => Distance(c.Cell, player)).ToList() is not [var corpse, ..]) yield break;
        _nextDefiler = now + DefilerSeconds;
        foreach (var m in ConsumeCorpse(corpse, 0, now)) yield return m;
        foreach (var m in MoveDefiler(1, now)) yield return m;
    }

    private IEnumerable<byte[]> MoveDefiler(int by, double now)
    {
        int had = _defiler;
        _defiler = Math.Clamp(_defiler + by, 0, MaximumDefiler);
        return _defiler == had ? [] : _defiler == 0 ? RemoveBuff(PlayerId, DefilerBuff)
            : ApplyBuff(PlayerId, DefilerBuff, double.PositiveInfinity, now, values: [DefilerMore], stacks: _defiler);
    }

    // A hit that dealt physical damage to the player.
    private IEnumerable<byte[]> LoseDefiler(double now) => _defiler > 0 && HitPart(Poe2DamageType.Physical) > 0 && PassiveStat("lose_x_bones_buff_when_hit_with_physical_damage") is > 0 and var lost
        ? MoveDefiler(-lost, now) : [];

    // What a part of a hit on the player is with Bone Armour.
    private int DefilerTakes(Poe2DamageType type, int amount) =>
        type == Poe2DamageType.Physical && amount > 0 && _defiler > 0 ? Math.Max(0, amount + PassiveStat("bones_buff_physical_damage_taken_+")) : amount;

    private IEnumerable<byte[]> SpendDefiler(uint skillId, double now)
    {
        _defiledSpells.Remove(skillId);
        if (_defiler <= 0 || PassiveStat("skill_consume_bones_buff_to_gain_critical_strike_chance_+%") <= 0
            || GemOf(skillId)?.Gem.Effect is not { } effect || !effect.Is("Bone") || !effect.Is("Spell")) return [];
        _defiledSpells.Add(skillId);
        return MoveDefiler(-1, now);
    }

    // What it gives a spell's hit.
    private void AddDefiler(Dictionary<string, int> t, uint skillId)
    {
        const string More = "active_skill_physical_damage_+%_final", Critical = "critical_strike_chance_+%";
        if (_defiler > 0) t[More] = (int)Math.Round((100 + t.GetValueOrDefault(More)) * (100 + DefilerMore) / 100.0 - 100, MidpointRounding.AwayFromZero);
        if (_defiledSpells.Contains(skillId)) t[Critical] = t.GetValueOrDefault(Critical) + PassiveStat("skill_consume_bones_buff_to_gain_critical_strike_chance_+%");
    }
}
