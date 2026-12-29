using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The crossbow's ammunition, by the client's CrossbowManager (an object task, 0x14211b5e0-0x1421209a0) and its CrossbowAmmo
/// action (0x141c7e4f0-0x141c80800), build 27491293. An ammunition gem has two skills: its own, which only switches to the ammunition
/// or reloads it, and the shot, a further skill of the gem (its id | 0x1000, 0x141c7e280), which fires. The active shot takes the
/// place of the crossbow's own attack (0x141ad0f60 maps 0x80400000, the main hand's attack, to it on the bar).
/// <list type="bullet">
/// <item>The ammunition skill, not active: a switch of crossbow_ammo_switch_time_ms (Character.ot: 300), full when it was never
/// used here (0x14211fe10 makes it with none, 0x14211e350 then loads it); an empty one takes the reload time (0x141c7edf0).</item>
/// <item>Active: it reloads (0x141c7f230). Active and full it cannot be used (0x141c7e850).</item>
/// <item>A shot with an empty clip becomes the reload (0x1421bbd98).</item>
/// <item>Left for another ammunition: full after its reload time (0x14211e65a, 0x14211fc5f), crossbow_ammo_skill_passively_reloads_all_at_once
/// of Character.ot. With active_skill_cannot_manually_reload: never by hand or switch, but one bolt each reload time
/// (ammo_gained_per_minute, 0x142711680). Its first switch fills it all the same: 0x141c7f643 asks for the stat and then goes by a flag of
/// the action (+0x512), which both constructors set (0x14169483b, 0x14169493e) and only the values of a 0x20e change (0x141c7eb44), not
/// a 0x1c8.</item>
/// <item>The switch fills an ammunition without bolts only (0x14211e5be): one that was given bolts before its first use keeps those. The
/// client takes such a count for an ammunition it has no entry of (0x141ad0e8f makes it, 0x141ad0ed5 sets the bolts).</item>
/// </list>
/// The server keeps an ammunition's values under the gem's own id; the shot's id is only in the messages and the records.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>crossbow_ammo_switch_time_ms of Metadata/Characters/Character.ot.</summary>
    public const int AmmoSwitchMs = 300;

    // 1.0 stat keys the client's action, its bar and its manager read from the ammunition's record.
    private static uint BoltsStat => 0x48d3u;
    private static uint AmmoSwitchTimeStat => 0x48f3u;
    private static uint BaseReloadTimeStat => 0x4bd5u;
    private static uint ReloadTimeStat => 0x4bd7u;
    private static uint ReloadSpeedStat => 0x4bd8u;
    private static uint ReloadsAllAtOnceStat => 0x4dabu;
    private static uint BoltsPerMinuteStat => 0x4c47u;
    private static uint IsAmmoStat => 0x3388u;
    private static uint CannotReloadStat => 0x56dcu;
    private static uint IsShotStat => 0x4522u;

    // The ammunition of the weapon set in hand, or the character's one (InstanceSessionPoe2.AmmunitionSets.cs).
    internal Dictionary<uint, int> _bolts => Loaded.Bolts;
    private Dictionary<uint, double> _reloadsAt => Loaded.ReloadsAt;
    private Dictionary<uint, double> _gainsAt => Loaded.GainsAt;
    private uint _activeAmmo { get => Loaded.Active; set => Loaded.Active = value; }
    private bool _shoots;             // whether the last use of an ammunition gem was its shot's
    private uint _shotFired;          // the ammunition whose shot starts with the next 0x1c8

    /// <summary>The bolts loaded for a crossbow ammo skill (0 before its first load).</summary>
    public int LoadedBolts(uint skillId) { lock (_lock) return _bolts.GetValueOrDefault(AmmoOfShot(skillId)); }

    /// <summary>The ammunition the crossbow fires, 0 for its own bolts.</summary>
    public uint ActiveAmmo { get { lock (_lock) return _activeAmmo; } }

    /// <summary>What to use next to shoot with an ammunition gem: its shot once it is active and loaded, else the gem's skill; any
    /// other skill id as it is.</summary>
    internal uint NextAmmoUse(uint skillId) =>
        IsAmmunition(skillId) && skillId == _activeAmmo && _bolts.GetValueOrDefault(skillId) > 0 ? skillId | FurtherSkill : skillId;

    /// <summary>The same by the client's lookup of the records (InstanceSessionPoe2.AmmunitionSets.cs): with a hand set that cannot use it, the record of
    /// the set that can, by its own loaded bolts.</summary>
    internal uint NextAmmoUseOfSets(uint skillId) =>
        PerSet && IsAmmunition(skillId) && SetForSkill(skillId) is { } set && set != _weaponSet
            ? (_loaded[set].Active == skillId && _loaded[set].Bolts.GetValueOrDefault(skillId) > 0 ? skillId | FurtherSkill : skillId) | InSet | set : NextAmmoUse(skillId);

    private bool IsAmmunition(uint skillId) =>
        GemOf(skillId) is { } g && g.Gem.Is("CrossbowAmmoSkill") && g.Gem.At(g.Level)?.Combat?.Shot is not null;

    // The gem's skill of a shot's id; any other id as it is.
    private uint AmmoOfShot(uint skillId) =>
        InstanceGemsPoe2.IsFurtherSkill(skillId) && IsAmmunition(skillId & ~FurtherSkill) ? skillId & ~FurtherSkill : skillId;

    private bool ReloadsByItself(uint skillId) =>
        GemOf(skillId)?.Gem.Effect.Flag(0, "crossbow_ammo_skill_passively_reloads_incrementally") == true;

    // The gem's own stat (Hailstorm Rounds) or its support's (Ratha's Assault, "cannot Reload"): the client has one for both
    // (virtual_active_skill_cannot_manually_reload, 0x1427da6d0).
    private bool CannotReload(uint skillId) =>
        GemOf(skillId)?.Gem.Effect.Flag(0, CannotReloadId) == true || GemModifiers(skillId).Stat(CannotReloadId) != 0;

    private const string CannotReloadId = "active_skill_cannot_manually_reload";

    // Where a message names its skill: the use, the re-aims and the key's release.
    private static int SkillIdAt(ReadOnlySpan<byte> m) => m.Length < 7 ? -1 : BinaryPrimitives.ReadUInt16BigEndian(m) switch
    {
        InstanceSkillsPoe2.UseSkillId when m.Length >= 19 => 3,
        ReleaseSkillId => 3,
        InstanceSkillsPoe2.AimId or InstanceHeldPoe2.AimAbsoluteId or InstanceHeldPoe2.HeldAimId when m.Length >= 15 => 11,
        InstanceHeldPoe2.AimObjectId or InstanceHeldPoe2.HeldTargetId when m.Length >= 11 => 7,
        _ => -1,
    };

    // A message that names a shot, or the crossbow's own attack while an ammunition is active, with the ammunition's id instead; null
    // for any other. Not every crossbow has a reload time of its own (WeaponTypes: the Makeshift Crossbow has 0). A use tells whether the ammunition's skill or its shot is meant.
    private byte[]? ShotMessage(ReadOnlySpan<byte> message)
    {
        if (SkillIdAt(message) is not (>= 0 and var at)) return null;
        FinishDueLoad(observationTime);
        uint sent = BinaryPrimitives.ReadUInt32BigEndian(message[at..]), id = PlainSkill(sent);
        bool use = BinaryPrimitives.ReadUInt16BigEndian(message) == InstanceSkillsPoe2.UseSkillId;
        if (use) _namedSet = SetNamed(sent);
        uint ammo = id == Poe2StartingSkills.WeaponAttackId && _activeAmmo != 0 && IsAmmunition(_activeAmmo) && MainHand?.ClassName == "Crossbow"
            ? _activeAmmo : AmmoOfShot(id);
        if (use && IsAmmunition(ammo)) _shoots = ammo != id;
        if (ammo == sent) return null;
        byte[] own = message.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(own.AsSpan(at), ammo);
        return own;
    }

    // The message as it came: a use that waits is read again.
    private byte[] AsSent(ReadOnlySpan<byte> message, uint skillId)
    {
        byte[] sent = message.ToArray();
        if ((_shoots || _namedSet is not null) && SkillIdAt(message) is >= 0 and var at && IsAmmunition(skillId))
            BinaryPrimitives.WriteUInt32BigEndian(sent.AsSpan(at), skillId | (_shoots ? FurtherSkill : 0) | (_namedSet is { } set ? InSet | set : 0));
        return sent;
    }

    // The skill the client is told an action is of: a shot's own.
    private uint ShownSkill(uint skillId)
    {
        bool shot = _shotFired != 0 && _shotFired == skillId;
        _shotFired = 0;
        return WithSet(shot ? skillId | FurtherSkill : skillId);
    }

    // The shot's cost, for a use that fires; null for any other.
    private Poe2Gems.Combat? ShotCombat(uint skillId) =>
        _shoots && !Loads(skillId) && GemOf(skillId) is { } g && g.Gem.At(g.Level)?.Combat?.Shot is { } shot && BoltOf(skillId, shot) is { } bolt
            ? InstanceGemsPoe2.SupportedCombat(bolt.Gem, g.Level, SupportsOf(g.Slot), SkillPlayerStats()) : null;

    // A use of an ammunition gem that does nothing: the active one's when it is full or cannot be reloaded, a shot of one that is not
    // active, and a shot without bolts of one that only reloads by itself.
    private bool AmmoRefused(uint skillId)
    {
        if (!IsAmmunition(skillId)) return false;
        if (_shoots) return skillId != _activeAmmo || WaitsForBolts(skillId);
        return skillId == _activeAmmo && (CannotReload(skillId) || _bolts.GetValueOrDefault(skillId) >= ClipOf(skillId, observationTime));
    }

    /// <summary>Called when a use of an ammunition gem does nothing, with the reason. The client does not send such a use itself
    /// (0x141c7e850), so each line is a use that the client and the server judge differently.</summary>
    public Action<string>? AmmunitionLog { get; set; }

    private (uint Skill, bool Shot, double At) _ammoNoted;

    // A key held down may repeat a refused use many times: one line a second for each skill.
    private void NoteAmmoRefused(uint skillId, double now)
    {
        if (AmmunitionLog is not { } log || !AmmoRefused(skillId)) return;
        if (_ammoNoted.Skill == skillId && _ammoNoted.Shot == _shoots && now - _ammoNoted.At < 1) return;
        _ammoNoted = (skillId, _shoots, now);
        string why = _shoots ? skillId != _activeAmmo ? "its ammunition is not the active one" : "it has no bolts and reloads only by itself"
            : CannotReload(skillId) ? "the active ammunition cannot be reloaded by hand" : "the active ammunition is full; its shot has another id";
        log($"{GemOf(skillId)?.Gem.Name} 0x{(_shoots ? skillId | FurtherSkill : skillId):x8} refused, " +
            $"{_bolts.GetValueOrDefault(skillId)}/{ClipOf(skillId, now)} bolts: {why}");
    }

    private bool WaitsForBolts(uint skillId) =>
        _shoots && skillId == _activeAmmo && _bolts.GetValueOrDefault(skillId) <= 0 && CannotReload(skillId);

    private double AmmoReloadSeconds(uint skillId) =>
        GemOf(skillId) is { } g && g.Gem.At(g.Level)?.Combat?.Shot is { } shot ? ReloadSeconds(skillId, g.Gem, shot) : 0;

    // The ammunition skill's action: it switches or reloads at its clip's contact, so one that is cut before has done nothing.
    private void LoadAmmo(uint skillId, Poe2Gems.Gem gem, double now)
    {
        FinishDueLoad(now);      // the one a held key follows
        bool held = _bolts.TryGetValue(skillId, out int left);
        bool reload = held && !CannotReload(skillId) && (left <= 0 || skillId == _activeAmmo);
        double start = Math.Max(now, _attackFreeAt), seconds = reload ? AmmoReloadSeconds(skillId) : AmmoSwitchMs / 1000.0;
        // "Chance when you Reload a Crossbow to be immediate", as the client's action rolls it.
        if (reload && Poe2ProjectileCount.Rolled(Math.Clamp(LoadingModifiers(skillId).Stat(Poe2PassiveStats.InstantReload), 0, 100), UpcomingSequence(PlayerId), PlayerId, 0) > 0) seconds = 0;
        double contact = PlayerContacts(gem.Effect.Id, skillId, seconds, from: start) is [var first, ..] ? Math.Min(first, seconds) : seconds;
        _attackFreeAt = start + seconds;
        _actionTiming = (skillId, start, seconds);
        byte set = _weaponSet;
        var load = _load = new(start + contact, t => UnderSet(set, () =>
        {
            ActivateAmmo(skillId, t);
            if (reload || !held) FillClip(skillId, t);
        }));
        Schedule(load.At, _ =>
        {
            if (_load == load) FinishDueLoad(load.At);
            return [];
        }, cancellable: true);
    }

    private int BoltsNow(uint skillId)
    {
        FinishDueLoad(observationTime);
        return _bolts.GetValueOrDefault(skillId);
    }

    private sealed record AmmoLoad(double At, Action<double> Run);
    private AmmoLoad? _load;

    // The load whose contact has come. A shot that waited for the load's end is read in the same frame, before what is scheduled
    // runs: without this it finds no bolt and reloads again.
    private void FinishDueLoad(double now)
    {
        if (_load is not { } load || load.At > now) return;
        _load = null;
        load.Run(load.At);
    }

    private void ActivateAmmo(uint skillId, double now)
    {
        if (_activeAmmo == skillId) return;
        if (_activeAmmo != 0 && IsAmmunition(_activeAmmo) && !CannotReload(_activeAmmo)) _reloadsAt[_activeAmmo] = now + AmmoReloadSeconds(_activeAmmo);
        _reloadsAt.Remove(skillId);
        _activeAmmo = skillId;
    }

    private void FillClip(uint skillId, double now)
    {
        int full = ClipOf(skillId, now), added = full - _bolts.GetValueOrDefault(skillId);
        if (added <= 0) return;
        // A load that is no reload is the first one it gets.
        if (_bolts.TryGetValue(skillId, out int left))
        {
            SurgesOfReload(now);
            if (left <= 0) MayKeepBolts(skillId, now);
        }
        _bolts[skillId] = full;
        TellBolts(skillId);
        NoteReload(skillId, added, now);
    }

    /// <summary>Whether the client gets its CrossbowManager (env <c>Game_POE2_CROSSBOW_MANAGER</c>, on unless "0").</summary>
    public static bool CrossbowManager { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CROSSBOW_MANAGER") != "0";

    private bool _crossbowManagerSent;
    private object? _crossbowSkillsSeen;

    // The manager once the client holds the record of an ammunition (actor_requires_crossbow_manager is has_crossbow_ammo_skill, 0x1400d51c0).
    private IEnumerable<byte[]> CrossbowManagerTick()
    {
        if (_crossbowManagerSent || !CrossbowManager) yield break;
        if (_ammoRecords.Count == 0)
        {
            if (ReferenceEquals(_crossbowSkillsSeen, _player.Skills)) yield break;
            _crossbowSkillsSeen = _player.Skills;
            if (PerSet || _player.Skills?.Any(s => s.SkillStats?.Any(v => v.Key == IsAmmoStat && v.Value != 0) == true) != true) yield break;
        }
        _crossbowManagerSent = true;
        yield return InstanceTasksPoe2.AddCrossbow(PlayerId);
    }

    private readonly HashSet<(byte Set, uint Ammo)> _boltsToTell = [];
    private readonly HashSet<uint> _boltsToDrop = [];
    internal double _boltTakenAt = double.NegativeInfinity;     // the contact of the last shot, where the client takes its bolt

    // The client's count of an ammunition differs from now on: it takes the bolts of its shots and knows of nothing else.
    internal void TellBolts(uint skillId) => _boltsToTell.Add((PerSet ? _weaponSet : (byte)0, skillId));

    // What the client's clips hold, after the records of their shots, and never between a shot's start and its contact: the client would
    // take that shot's bolt from the new number once more.
    private IEnumerable<byte[]> BoltsTick(double now)
    {
        if (!_crossbowManagerSent) yield break;
        if (_boltsToDrop.Count > 0)
        {
            // Another gem in the slot has the same ids: without this it would begin with the last one's bolts.
            yield return InstanceTasksPoe2.DropBolts(PlayerId, [.. _boltsToDrop.Order().SelectMany(id =>
                PerSet ? Enumerable.Range(0, _loaded.Length).Select(set => id | FurtherSkill | InSet | (uint)set) : [id | FurtherSkill])]);
            _boltsToDrop.Clear();
        }
        if (_boltsToTell.Count == 0 || now <= _boltTakenAt) yield break;
        foreach (var (set, ammo) in _boltsToTell.Order().ToList())
            if (_loaded[set].Bolts.TryGetValue(ammo, out int bolts))
                yield return InstanceTasksPoe2.SetBolts(PlayerId, ammo | FurtherSkill | (PerSet ? InSet | set : 0u), bolts);
        _boltsToTell.Clear();
    }

    private void AmmunitionTick(double now)
    {
        LoadedAmmoTick(now);
        if (!PerSet) return;
        // The other sets' ammunition loads while it is not held.
        for (byte set = 0; set < _loaded.Length; set++)
            if (set != _weaponSet && _loaded[set] is { Bolts.Count: > 0 } other
                && (other.ReloadsAt.Values.Any(at => at <= now) || other.Bolts.Keys.Any(id => !IsAmmunition(id) || ReloadsByItself(id) && !(other.GainsAt.TryGetValue(id, out double next) && now < next))))
                UnderSet(set, () =>
                {
                    LoadedAmmoTick(now);
                    // A full clip in a crossbow that is not held stays full: it is not asked again.
                    foreach (uint full in other.Bolts.Keys.Where(id => ReloadsByItself(id) && !other.GainsAt.ContainsKey(id))) other.GainsAt[full] = double.PositiveInfinity;
                });
    }

    // A slot's ammunition is unloaded in every weapon set: its bolts are kept by skill id, which is the slot's.
    private void Unload(byte slot)
    {
        uint ammo = InstanceGemsPoe2.GemSkillId(slot);
        _boltsToTell.RemoveWhere(b => b.Ammo == ammo);
        if (_crossbowManagerSent) _boltsToDrop.Add(ammo);
        foreach (var set in _loaded)
        {
            set.Bolts.Remove(ammo);
            set.ReloadsAt.Remove(ammo);
            set.GainsAt.Remove(ammo);
            set.Emergency.Remove(ammo);
            if (set.Active == ammo) set.Active = 0;
        }
    }

    private void LoadedAmmoTick(double now)
    {
        if (_bolts.Count == 0) return;
        foreach (uint left in _bolts.Keys.Where(id => !IsAmmunition(id)).ToList())
        {
            // Its gem is gone.
            _bolts.Remove(left);
            _reloadsAt.Remove(left);
            _gainsAt.Remove(left);
            if (_activeAmmo == left) _activeAmmo = 0;
        }
        foreach (uint due in _reloadsAt.Where(r => r.Value <= now).Select(r => r.Key).ToList())
        {
            FillClip(due, _reloadsAt[due]);
            _reloadsAt.Remove(due);
        }
        foreach (uint own in _bolts.Keys.Where(ReloadsByItself).ToList())
        {
            // The client counts only what is missing: a full clip starts its next bolt when one is gone.
            if (_bolts[own] >= ClipOf(own, now)) { _gainsAt.Remove(own); continue; }
            double each = Math.Max(0.001, AmmoReloadSeconds(own));
            if (!_gainsAt.TryGetValue(own, out double next) || double.IsPositiveInfinity(next)) next = now + each;
            for (; next <= now && _bolts[own] < ClipOf(own, now); next += each)
            {
                _bolts[own]++;
                TellBolts(own);
                NoteReload(own, 1, next);
            }
            _gainsAt[own] = next;
        }
    }

    // The records of the ammunition gems: the shot as a further skill of its gem, and the gem's own with what the client's action
    // needs. Without crossbow_ammo_switch_time_ms and main_hand_reload_time in it the ammunition cannot be used (0x141c7e850).
    private IEnumerable<GrantedSkillPoe2> AmmunitionRecords(IReadOnlyList<GrantedSkillPoe2>? skills, InstanceGemsPoe2.Hand held)
    {
        if (!InstanceGemsPoe2.LocationSkillIds) yield break;
        foreach (byte slot in _gems.Keys.ToList())
        {
            uint id = InstanceGemsPoe2.GemSkillId(slot);
            if (!IsAmmunition(id) || GemOf(id) is not { } g || g.Gem.At(g.Level)?.Combat?.Shot is not { } shot) continue;
            if (skills?.FirstOrDefault(s => s.Id == id) is { } own) yield return own with { SkillStats = With(own.SkillStats, AmmoStats(id, g.Gem)) };
            if (BoltOf(id, shot) is { } bolt && InstanceGemsPoe2.Skill(bolt.Gem, g.Level, slot, held, SupportsOf(slot), playerStats: SkillPlayerStats(),
                    playerRecoveryPercent: PlayerCooldownRecovery()) is { } record)
                yield return record with { Id = id | FurtherSkill, SkillStats = With(record.SkillStats, [(IsShotStat, 1), .. ShotStats(bolt.Gem, g.Level).Where(s => record.SkillStats?.Any(r => r.Key == s.Key) != true)]) };
        }
        static IReadOnlyList<(uint, int)> With(IReadOnlyList<(uint Key, int Value)>? stats, IReadOnlyList<(uint Key, int Value)> more) =>
            [.. (stats ?? []).Where(s => !more.Any(m => m.Key == s.Key)), .. more];
    }

    // What the client's shot reads from its record beside its action's own stats (Poe2ActionStatReads100). skill_is_crossbow_skill
    // (its ActiveSkillType's FlagStat): with it the client finds the bolt's art (0x141d0f980; Hailstorm's and Stormblast's actions read
    // through a null without it) and draws a burst's pellets by the normal distribution (0x141d0b200). The others are the set's own:
    // the aim, the turn, the recoil, the pellets' spread, where a bolt goes.
    private static uint IsCrossbowSkillStat => 0x4522u;

    internal static readonly (string Name, uint Key)[] ShotStatKeys =
    [
        ("action_do_not_face_target", 0x307au), ("action_required_target_facing_angle_tolerance_degrees", 0x4578u), ("action_requires_aiming_stance", 0x4579u),
        ("action_requires_upward_aiming_stance", 0x4bcbu), ("active_skill_facing_angle_turn_duration_ms", 0x45adu), ("active_skill_override_turn_duration_ms", 0x45a9u),
        ("override_turn_duration_ms", 0x1e1au), ("active_skill_projectile_speed_+%_variation_final", 0x19b9u), ("can_perform_skill_while_moving", 0x4616u),
        ("cannot_cancel_skill_before_contact_point", 0x2271u), ("channel_end_duration_as_%_of_use_time", 0x4e42u), ("crossbow_barrage_debuff_duration_ms", 0x45b0u),
        ("crossbow_barrage_recoil_per_shot", 0x45aeu), ("crossbow_barrage_recoil_target_location_override", 0x45c8u), ("crossbow_barrage_total_recoil_buff_count", 0x45afu),
        ("precise_cursor_targeting_uses_contact_point_height_offset", 0x5a77u),
        ("projectile_distance_variance", 0x1f2bu), ("projectiles_can_shotgun", 0xa95u), ("projectiles_fire_at_ground", 0x34b1u),
        ("projectiles_normal_distribution_height_mean", 0x4574u), ("projectiles_normal_distribution_height_standard_deviation", 0x4575u),
        ("projectiles_normal_distribution_spread_mean", 0x4576u), ("projectiles_normal_distribution_spread_standard_deviation", 0x4577u),
        ("rain_hit_delay_ms", 0x5025u), ("should_use_additive_aiming_animation", 0x4671u), ("stormblast_bolts_maximum_active_bolt_count", 0x4f25u),
    ];

    private static IReadOnlyList<(uint Key, int Value)> ShotStats(Poe2Gems.Gem bolt, int level)
    {
        if (bolt.Effect.Sets is not [var main, ..]) return [];
        var own = bolt.At(level)?.Combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats;
        return [.. ShotStatKeys.Select(s => (s.Key, Value: own?.GetValueOrDefault(s.Name) is int v and not 0 ? v
                : main.Stats.GetValueOrDefault(s.Name) is not 0 and var fixedValue ? fixedValue : main.Flags.Contains(s.Name) ? 1 : 0)).Where(s => s.Value != 0),
            .. bolt.Effect.Is("CrossbowSkill") ? new[] { (IsCrossbowSkillStat, 1) } : []];
    }

    private List<(uint Key, int Value)> AmmoStats(uint skillId, Poe2Gems.Gem gem)
    {
        int time = (int)Math.Round(AmmoReloadSeconds(skillId) * 1000), own = MainHand?.Weapon?.ReloadMs is > 0 and var weapon ? weapon : time;
        List<(uint Key, int Value)> stats =
        [
            (IsAmmoStat, 1), (BoltsStat, ClipOf(skillId, observationTime)), (AmmoSwitchTimeStat, AmmoSwitchMs), (BaseReloadTimeStat, own), (ReloadTimeStat, time),
        ];
        if (time > 0 && own * 100 / time - 100 is not 0 and var speed) stats.Add((ReloadSpeedStat, speed));
        if (CannotReload(skillId)) stats.Add((CannotReloadStat, 1));
        else stats.Add((ReloadsAllAtOnceStat, 1));
        if (ReloadsByItself(skillId) && time > 0) stats.Add((BoltsPerMinuteStat, (int)Math.Round(60000.0 / time, MidpointRounding.AwayFromZero)));
        return stats;
    }
}
