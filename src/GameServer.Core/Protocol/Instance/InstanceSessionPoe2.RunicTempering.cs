using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Runic Tempering: "Channel to imbue your armour with Runic Plates. When you are Hit while you have these plates, some of the damage you
/// would take will be prevented, and this skill will cause backlash, dealing your Thorns damage in an area around your attacker."
/// Its stats: 10 % less damage from hits while there is a plate, at most 4 plates, a backlash every 0.4 seconds, a plate lost for every
/// 5 of them. One plate for each cast time of the channel, and blocked hits causing backlash, are inferred.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RunicTemperingSkill = "RunicTemperingPlayer", PlateBuff = "runic_tempering";
    private SkillCastPoe2? _tempering;      // the channel, from its first use to its release
    private int _plates, _plateBacklashes;
    private double _backlashAt;             // when the next backlash can be

    /// <summary>The Runic Plates on the player.</summary>
    public int RunicPlates { get { lock (_lock) return _plates; } }

    private static void RegisterRunicTempering(SkillRegistryPoe2 registry) =>
        registry.Add(RunicTemperingSkill, new SkillBehaviourPoe2((s, cast) => s.Temper(cast))
        {
            Echo = false, Release = (s, cast) => s.StopTempering(cast),
            // No attack (ActionSeconds would take the weapon's time) and no spell: its own time.
            Seconds = cast => BaseCastMs(cast.Effect, cast.Combat) / 1000.0,
        });

    private int TemperingStat(string stat) =>
        _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == RunicTemperingSkill)?.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault(stat) : 0;

    private IEnumerable<byte[]> Temper(SkillCastPoe2 cast)
    {
        var sent = new List<byte[]>();
        if (!cast.Repeat || _tempering is null)
        {
            NoteClientAction(cast.SkillId, _attackFreeAt);
            var aim = cast.AimCell;
            sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, aim.X, aim.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target));
        }
        _tempering = cast;
        Schedule(cast.Start + cast.Seconds, t =>
        {
            // The channel goes on (its next action may have begun in this same tick).
            if (_tempering is null || _heldCast?.SkillId != cast.SkillId || _plates >= cast.Stat("runic_tempering_max_runes")) return [];
            _plates++;
            return ShowPlates(t);
        });
        return sent;
    }

    private IEnumerable<byte[]> StopTempering(SkillCastPoe2 cast)
    {
        if (_tempering is not { } channel) return [];
        _tempering = null;
        StartCooldown(channel);
        return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
    }

    private IEnumerable<byte[]> ShowPlates(double now) => _plates > 0
        ? ApplyBuff(PlayerId, PlateBuff, double.PositiveInfinity, now, stacks: _plates) : RemoveBuff(PlayerId, PlateBuff);

    // "You take 10% less Damage from Hits while you have Runic Plates".
    private double PlatesTaken() => _plates > 0 ? 1 + TemperingStat("runic_tempering_damage_taken_+%_final") / 100.0 : 1;

    // "{0} to {1} added Physical Thorns damage per Runic Plate" (Serle's Grit), on a copy of the thorns' stats.
    private void AddPlateThorns(Dictionary<string, int> bag)
    {
        if (_plates == 0) return;
        foreach (var (end, stat) in new[] { ("minimum", "min"), ("maximum", "max") })
            if (S(bag, $"gain_{stat}_physical_thorns_damage_equal_to_x_times_your_runic_tempering_stacks") is not 0 and var each)
                bag[$"thorns_{end}_base_physical_damage"] = bag.GetValueOrDefault($"thorns_{end}_base_physical_damage") + each * _plates;
    }

    // After the i-th monster's hit on the player.
    private IEnumerable<byte[]> PlateBacklash(int i, double now)
    {
        if (_plates == 0 || i < 0 || now < _backlashAt || _playerLife <= 0) yield break;
        _backlashAt = now + TemperingStat("runic_tempering_backlash_cooldown_ms") / 1000.0;
        var at = MonsterCell(i, now);
        foreach (int k in MonstersInRadius((at.X, at.Y), AreaCells(TemperingStat("active_skill_base_area_of_effect_radius")), now))
            foreach (var m in DealThorns(k, now)) yield return m;
        if (++_plateBacklashes < TemperingStat("runic_tempering_hit_per_rune")) yield break;
        _plateBacklashes = 0;
        _plates--;
        foreach (var m in ShowPlates(now)) yield return m;
    }
}
