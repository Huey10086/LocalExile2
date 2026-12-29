using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Buffs the player builds up by playing (build 27491293):
/// <list type="bullet">
/// <item>Tailwind (KeywordPopups Tailwind): per stack 1 % movement speed, 2 % skill speed, 10 % evasion rating and 1 % less
/// damage from deflected hits, at most 10 stacks, all lost when Hit. Gathering Winds gives gain_tailwind_stack_on_skill_use
/// stacks with each use.</item>
/// <item>War Banner (GrantedEffects WarBannerPlayer, its stat set 512, the same at every level but the radius): needs 100
/// Glory (InstanceSessionPoe2.Glory.cs), stands 10 s where it is planted; in it 25 % more attack damage, 25 % attack speed,
/// 50 % accuracy.</item>
/// <item>Wind Dancer (WindDancerPlayer): a stage every wind_dancer_stages_gained_every_x_ms up to
/// wind_dancer_maximum_number_of_stages, each wind_dancer_evasion_rating_+%_final_per_stage; a hit taken spends them
/// and releases Gale Force (InstanceSessionPoe2.HitTriggers.cs).</item>
/// </list>
/// All count as the player's own modifiers, beside the passives'.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const int MaximumTailwind = 10, WarBannerGlory = 100;
    public const double GloryPerMonsterSeconds = 0.5, GloryKeptSeconds = 15, GloryLostPerSecond = 2, WarBannerSeconds = 10;
    private const string WarBannerEffect = "WarBannerReservationPlayer", WindDancerEffect = "WindDancerPlayer",
        WarBannerBuff = "bloodstained_banner_buff_aura", WindDancerBuff = "wind_dancer_stage", TailwindBuff = "tailwind";

    private int _tailwind, _windStages;
    private double _nextWindStage;

    public int Tailwind { get { lock (_lock) return _tailwind; } }
    public int WindDancerStages { get { lock (_lock) return _windStages; } }

    private static uint StatKeyOf(string id) => id switch
    {
        "is_mounted" => 0x51c7u, RhoaPenaltyStat => 0x56e8u, "base_movement_velocity_+%" => 173, "skill_speed_+%" => 19626u, "evasion_rating_+%" => 115, "base_damage_%_deflected" => 17279u,
        "attack_speed_+%" => 71, "base_cast_speed_+%" => 215, "attack_and_cast_speed_+%" => 1873u, "attack_area_of_effect_+%" => 4653u, "base_skill_area_of_effect_+%" => 425, "accuracy_rating_+%" => 85,
        "base_mana_cost_efficiency_+%" => 22616u, "base_attack_skill_cost_efficiency_+%" => 22640u, "base_cost_+%" => 12885u,
        "base_resist_all_elements_%" => 137, "base_critical_strike_multiplier_+" => 96, "critical_strike_chance_+%" => 544, _ => 0,
    };

    private IEnumerable<(string Id, uint Key, int Value)> BuiltUpModifiers()
    {
        (string, uint, int) Of(string id, int value) => (id, StatKeyOf(id), value);
        if (_tailwind > 0)
        {
            yield return Of("base_movement_velocity_+%", _tailwind);
            yield return Of("skill_speed_+%", 2 * _tailwind);
            yield return Of("evasion_rating_+%", 10 * _tailwind);
            yield return Of("base_damage_%_deflected", _tailwind);
        }
        foreach (var stat in _bannerInside?.Stats ?? []) yield return stat;
        if (WolfWalks) yield return Of("base_movement_velocity_+%", Poe2ShapeShiftForms.WolfMovement(WornStat(Poe2ShapeShiftForms.Effect) + BonusPlayerStats.GetValueOrDefault(Poe2ShapeShiftForms.Effect)));   // worn: no node has it, and the sum of all stats is made with this
        foreach (var (id, value) in _conditionalSpeed) yield return Of(id, value);
        foreach (var stat in _spiritStats.Values.SelectMany(v => v)) yield return stat;
        foreach (var (id, value) in _archonStats) yield return Of(id, value);
        foreach (var stat in _shrineEffects.SelectMany(s => s.Stats)) yield return stat;
        foreach (var type in InfusionsPoe2.All)
            if (_infusions[(int)type] > 0) yield return ($"base_current_{InfusionsPoe2.Word(type)}_infusion_stacks", InfusionsPoe2.CurrentStat(type), _infusions[(int)type]);
        foreach (var stat in UniqueBuffModifiers().Concat(NovaModifiers())) yield return stat;
        if (_ridden is not null)
        {
            yield return Of("is_mounted", 1);
            if (RhoaPenaltyFinal is var penalty and not 0) yield return Of(RhoaPenaltyStat, penalty);
        }
        foreach (var (reservation, stat) in DodgeReplacements)
            if (_activePersistent.Values.Any(a => a.Effect == reservation)) yield return (stat.Id, stat.Key, 1);     // not PersistentOn: an item's skill asks for these stats again, without end
        if (_rage > 0) yield return ("current_rage", RagePoe2.CurrentStat, _rage);
        if (_darknessGranted) yield return ("gets_darkness", DarknessPoe2.GetsStat, 1);
        if (_darkness >= 1) yield return ("current_darkness", DarknessPoe2.CurrentStat, (int)(_darkness + 1e-9));
    }

    // "More" attack damage in the banner; "more" evasion of the wind's stages.
    private double BannerAttackMore => _bannerInside?.Rule.Reservation == WarBannerEffect ? WarBannerAttackMore : CarriedAttackMore;
    private double WarBannerAttackMore => 1 + AuraMagnitude(25, banner: true) / 100.0;      // the player's and the allies'
    private double WindDancerEvasionMore => _windStages > 0 && SocketedSkill(WindDancerEffect) is uint skill
        ? 1 + _windStages * SkillStatBag(skill).GetValueOrDefault("wind_dancer_evasion_rating_+%_final_per_stage") / 100.0 : 1;

    // After a change of the modifiers: the client's sheet and skill records, and the walk (Tailwind is in the sheet).
    private IEnumerable<byte[]> BuiltUpChanged(double now)
    {
        byte[][] sent = [.. PassiveStatsMessages(changes: true), .. PassiveSkillRecordsChanged()];
        SyncWalkSpeed(now);
        return sent;
    }

    // How many uses GainTailwind has counted: a use that goes through two paths counts once.
    private int _usesCounted;

    // A skill used: Gathering Winds, "Gain Tailwind on Skill use". Every skill the player uses, of whatever kind.
    // "Triggering a Skill does not count as using it" (KeywordPopups Trigger). Inferred: neither do a persistent skill switched on or off
    // and the further steps of a channel.
    private IEnumerable<byte[]> GainTailwind(uint skillId, double now) => GainTailwind(skillId, PassiveStatBag().GetValueOrDefault("gain_tailwind_stack_on_skill_use"), now);

    private IEnumerable<byte[]> GainTailwind(uint skillId, int gain, double now)
    {
        _usesCounted++;
        if (gain <= 0 || _tailwind >= MaximumTailwind) return [];
        _tailwind = Math.Min(MaximumTailwind, _tailwind + gain);
        return [.. ApplyBuff(PlayerId, TailwindBuff, double.PositiveInfinity, now, skillId, stacks: _tailwind), .. BuiltUpChanged(now)];
    }

    /// <summary>What a hit taken does to the build-up buffs (tests: without a monster's roll).</summary>
    internal IReadOnlyList<byte[]> WasHit(double now) { lock (_lock) return [.. LoseOnHit(now)]; }

    // The player was Hit.
    private IEnumerable<byte[]> LoseOnHit(double now)
    {
        _hitsTaken.Add(now);
        var sent = new List<byte[]>([.. LoseGhostShroud(now), .. LoseMote(now), .. GainReckoning(now), .. LoseDefiler(now), .. FortifiedWasHit(now), .. BreakArcticTomb(now)]);
        if (_windStages > 0)
        {
            int stages = _windStages;
            (_windStages, _nextWindStage) = (0, 0);
            sent.AddRange(RemoveBuff(PlayerId, WindDancerBuff));
            sent.AddRange(SheetDefencesNow(now));
            sent.AddRange(ReleaseGale(stages, now));
        }
        if (_tailwind <= 0) return sent;
        _tailwind = 0;
        sent.AddRange(RemoveBuff(PlayerId, TailwindBuff));
        sent.AddRange(BuiltUpChanged(now));
        return sent;
    }

    // What the conditional speeds (Poe2ConditionalStats' records' rows) add now. Kept from the tick: read in BuiltUpModifiers they
    // would ask for the player's stats again, without end.
    private Dictionary<string, int> _conditionalSpeed = [];
    private IReadOnlyDictionary<string, int>? _speedBag;
    private List<(Poe2ConditionalStats.Row Row, int Value)> _speedRows = [];

    private IEnumerable<byte[]> ConditionalSpeedTick(double now)
    {
        if (!Poe2PassiveStats.Enabled) return [];
        var bag = PassiveStatBag();
        if (!ReferenceEquals(bag, _speedBag)) (_speedBag, _speedRows) = (bag, Poe2ConditionalStats.OfRecords(bag));
        if (_speedRows.Count == 0 && _conditionalSpeed.Count == 0) return [];
        var speed = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (row, value) in _speedRows)
            if (Poe2ConditionalStats.Adds(row, value, PlayerStateLocked(row.State, now)) is var more and not 0) speed[row.Plain] = speed.GetValueOrDefault(row.Plain) + more;
        if (speed.Count == _conditionalSpeed.Count && speed.All(s => _conditionalSpeed.GetValueOrDefault(s.Key) == s.Value)) return [];
        _conditionalSpeed = speed;
        return BuiltUpChanged(now);
    }

    private IEnumerable<byte[]> FlaskUsed(double now)
    {
        return ConditionalSpeedTick(now);
    }

    private IEnumerable<byte[]> BuiltUpTick(double now)
    {
        var sent = new List<byte[]>();
        sent.AddRange(ConditionalSpeedTick(now));
        sent.AddRange(ChariotTick(now));
        sent.AddRange(BannerTick(now));
        sent.AddRange(RageTick(now));
        sent.AddRange(DarknessTick(now));
        sent.AddRange(InfusionTick(now));
        sent.AddRange(ArchonTick(now));
        sent.AddRange(ShrineTick(now));
        sent.AddRange(SpiritTick(now));
        sent.AddRange(DelwynTick(now));
        sent.AddRange(FungalTick(now));
        sent.AddRange(HoldPuppets(now));
        sent.AddRange(PlayerDebuffTick(now));
        LoseGlory(now);
        PresenceGloryTick(now);

        if (!PersistentOn(WindDancerEffect) || SocketedSkill(WindDancerEffect) is not uint skill)
        {
            bool lost = _windStages > 0;
            if (lost) sent.AddRange(RemoveBuff(PlayerId, WindDancerBuff));
            (_windStages, _nextWindStage) = (0, 0);
            if (lost) sent.AddRange(SheetDefencesNow(now));
            return sent;
        }
        if (now < _nextWindStage || _playerLife <= 0) return sent;
        var stats = SkillStatBag(skill);
        double every = Math.Max(100, stats.GetValueOrDefault("wind_dancer_stages_gained_every_x_ms")) / 1000.0;
        bool first = _nextWindStage == 0;
        _nextWindStage = now + every;
        if (first || _windStages >= stats.GetValueOrDefault("wind_dancer_maximum_number_of_stages")) return sent;
        _windStages++;
        sent.AddRange(ApplyBuff(PlayerId, WindDancerBuff, double.PositiveInfinity, now, skill, stacks: _windStages));
        sent.AddRange(SheetDefencesNow(now));
        return sent;
    }
}
