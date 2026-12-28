using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Emergency Reload (build 27491293): "Instantly Reload all your Crossbow Ammunition clips and Empower each clip's Ammunition to deal
/// more damage for a duration". Each clip has as many empowered bolts as it holds at most ("equal to the maximum Ammunition of the
/// clip"), for base_osm_duration "or until your Empowered bolts are expended"; a bolt then deals emergency_reload_damage_+%_final more.
/// Inferred: that the clips are those of the ammunition used so far (the client's manager has no other), Hailstorm Rounds' too, and
/// that a shot of several bolts is empowered while one of them is.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string EmergencyBuff = "emergency_reload_visual";

    private Dictionary<uint, int> _emergencyBolts => Loaded.Emergency;
    private double _emergencyUntil, _emergencyMore = 1;
    private bool _emergencyShot;   // whether the shot being fired is empowered by it

    /// <summary>The empowered bolts an ammunition has left.</summary>
    public int EmpoweredBolts(uint skillId, double now) { lock (_lock) return now < _emergencyUntil ? _emergencyBolts.GetValueOrDefault(AmmoOfShot(skillId)) : 0; }

    private bool CanReloadAll(uint skillId, Poe2Gems.Gem gem, double now) =>
        MainHand?.Wieldable is int hand && AttacksPoe2.WeaponAllows(gem, hand) && _skillCooldowns.Ready(skillId, RepeatsCooldown(skillId), now);

    private IEnumerable<byte[]> ReloadAll(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Combat c, double now)
    {
        _skillCooldowns.TrySpend(skillId, RepeatsCooldown(skillId), now);
        foreach (var set in _loaded) set.Emergency.Clear();
        foreach (byte set in AmmoSets().ToList())
            UnderSet(set, () =>
            {
                foreach (uint own in _bolts.Keys.Where(IsAmmunition).ToList())
                {
                    FillClip(own, now);
                    _reloadsAt.Remove(own);
                    _gainsAt.Remove(own);
                    _emergencyBolts[own] = ClipOf(own, now);
                }
            });
        double seconds = gem.Effect.Stat(c, 0, "base_osm_duration") / 1000.0 * GemModifiers(skillId).DurationMultiplier;
        (_emergencyUntil, _emergencyMore) = (now + seconds, 1 + gem.Effect.Stat(c, 0, "emergency_reload_damage_+%_final") / 100.0);
        return _loaded.All(set => set.Emergency.Count == 0) ? [] : ShowBuff(PlayerId, EmergencyBuff, seconds, now);
    }

    // What a shot that takes so many bolts deals more, and takes them.
    private double TakeEmergency(uint skillId, int bolts, double now)
    {
        _emergencyShot = now < _emergencyUntil && _emergencyBolts.GetValueOrDefault(skillId) > 0;
        if (!_emergencyShot) return 1;
        _emergencyBolts[skillId] = Math.Max(0, _emergencyBolts[skillId] - bolts);
        if (_loaded.All(set => set.Emergency.Values.All(left => left <= 0))) _stormMessages.AddRange(HideBuff(PlayerId, EmergencyBuff, now));
        return _emergencyMore;
    }
}
