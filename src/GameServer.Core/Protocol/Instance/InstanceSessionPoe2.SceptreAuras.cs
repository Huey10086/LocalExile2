using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The auras that sceptres grant (1.0, ItemInherentSkills): Purity of Fire, Ice and Lightning, Impurity, Discipline, Transience, Malice,
/// Heart of Ice, Fulmination. The amounts are the gem's at the granted level, the texts those of
/// specific_skill_stat_descriptions/*.csd. The allies in the presence get the same (InstanceSessionPoe2.Allies.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // What an aura gives the player: the skill's stat, the player's and its client key.
    internal static readonly (string Effect, string Skill, string Player, uint Key)[] SceptreAuraStats =
    [
        ("PurityOfFirePlayer", "base_skill_buff_fire_damage_resistance_%_to_apply", "base_fire_damage_resistance_%", 0x8c),
        ("PurityOfIcePlayer", "base_skill_buff_cold_damage_resistance_%_to_apply", "base_cold_damage_resistance_%", 0x8e),
        ("PurityOfLightningPlayer", "base_skill_buff_lightning_damage_resistance_%_to_apply", "base_lightning_damage_resistance_%", 0x90),
        ("ImpurityPlayer", "base_skill_buff_chaos_damage_resistance_%_to_apply", "base_chaos_damage_resistance_%", 0x92),
        ("DisciplinePlayer", "base_skill_buff_total_maximum_energy_shield_+_to_apply", "base_total_maximum_energy_shield_+", 0x4c86u),
        ("TransiencePlayer", "base_skill_aura_buff_cooldown_recovery_speed_+%_to_apply", "base_cooldown_speed_+%", 0xc7cu),
        ("TransiencePlayer", TransienceSpeed, "skill_speed_+%", 0x4caau),
    ];

    private static readonly IGrouping<string, (string Effect, string Skill, string Player, uint Key)>[] SceptreAurasByEffect = [.. SceptreAuraStats.GroupBy(a => a.Effect)];

    private const string TransienceSpeed = "base_skill_aura_buff_skill_speed_+%_to_apply", MaliceEffect = "MalicePlayer",
        HeartOfIceEffect = "HeartOfIcePlayer", FulminationEffect = "FulminationPlayer";

    private double _nextMalice, _nextHeartOfIce;

    private IEnumerable<byte[]> SceptreAurasTick(double now)
    {
        var sent = new List<byte[]>();
        var on = new List<(string, uint, int)>();
        foreach (var aura in SceptreAurasByEffect)
        {
            (string, uint, int)[] given = StatsWhileOn(aura.Key) is { } stats ? [.. aura.Select(a => (a.Player, a.Key, AuraMagnitude(stats.GetValueOrDefault(a.Skill))))] : [];
            on.AddRange(given);
            sent.AddRange(GiveSpiritStats(aura.Key, now, given));
        }
        _presenceAuras = [.. on];
        sent.AddRange(MaliceTick(now));
        sent.AddRange(HeartOfIceTick(now));
        return sent;
    }

    // ---- Malice ----

    private IEnumerable<byte[]> MaliceTick(double now)
    {
        if (StatsWhileOn(MaliceEffect) is not { } stats || SocketedSkill(MaliceEffect) is not uint skill || _playerLife <= 0) { _nextMalice = 0; return []; }
        double every = Math.Max(100, stats.GetValueOrDefault("critical_chance_against_aura_apply_brittle_every_x_ms")) / 1000.0;
        if (_nextMalice == 0) _nextMalice = now + every;
        if (now < _nextMalice) return [];
        _nextMalice += every;
        double seconds = stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * GemModifiers(skill).DurationMultiplier;
        return [.. EnemiesInPresence(now).SelectMany(i => WeakenToCriticals(i, 1, skill, now, seconds))];
    }

    // ---- Heart of Ice ----

    private const double HeartOfIceStep = 0.25;   // ours: how often the presence is looked at
    private readonly Dictionary<int, double> _heartOfIce = [];   // the slow on each monster in the presence

    // "Chills enemies in your Presence as though dealing {0} to {1} Cold damage": the chill of one roll as a monster comes in, held
    // while it stays (ours: one roll, not one after another).
    private IEnumerable<byte[]> HeartOfIceTick(double now)
    {
        if (now < _nextHeartOfIce) return [];
        _nextHeartOfIce = now + HeartOfIceStep;
        bool on = StatsWhileOn(HeartOfIceEffect) is not null && _playerLife > 0;
        if (!on && _heartOfIce.Count == 0) return [];
        var sent = new List<byte[]>();
        HashSet<int> inside = on ? [.. EnemiesInPresence(now)] : [];
        foreach (int i in _heartOfIce.Keys.Where(i => !inside.Contains(i)).ToList())
        {
            _heartOfIce.Remove(i);
            var hit = SpellAilmentOf(i);
            sent.AddRange(now < hit.ChillUntil ? ApplyBuff(MonsterId(i), "chilled", hit.ChillUntil - now, now, values: [-(int)Math.Round(hit.Slow * 100)])
                : RemoveBuff(MonsterId(i), "chilled"));
        }
        foreach (int i in inside.Where(i => !_heartOfIce.ContainsKey(i)))
        {
            if (SocketedSkill(HeartOfIceEffect) is not uint skill || SkillSpell(skill, i, now) is not { } spell) break;
            var hits = OffenceSpellDamage(spell.Cast, spell.Def.Main!, now) ?? spell.Def.Main!.Hit;
            double cold = hits.Where(h => h.Type == Poe2DamageType.Cold).Sum(h => (double)Roll((h.Minimum, h.Maximum)));
            double slow = Poe2CombatRules.ChillEffect(cold, MonsterAilmentThreshold(i) * OverwhelmingFactor(i, "ailment", now)) / 100;
            if (slow * 100 < Poe2AilmentConstants.ChillMinimumEffect - 1e-9) slow = 0;     // "Chills smaller than 30% will be ignored"
            _heartOfIce[i] = slow;
            if (slow > 0) sent.AddRange(ApplyBuff(MonsterId(i), "chilled", double.PositiveInfinity, now, skill, values: [-(int)Math.Round(slow * 100)]));
        }
        return sent;
    }

    // "Enemies in your Presence have {0}% less Freeze Threshold".
    private double FreezeThresholdFactor(int i, double now) => StatsWhileOn(HeartOfIceEffect) is { } stats
        && Distance(MonsterCell(i, now), Walk.Look(now)) <= PresenceCells() ? Math.Max(0, 1 + stats.GetValueOrDefault("enemies_in_presence_freeze_threshold_+%_final") / 100.0) : 1;

    // ---- Fulmination ----

    /// <summary>"Hits up to 8 enemies" (fulmination.csd).</summary>
    public const int FulminationEnemies = 8;
    private readonly Dictionary<uint, object> _fulminated = [];   // by skill, the use that did it last

    // "the first time any Skill Hits a Shocked enemy in your Presence, that Skill also Hits other Shocked enemies in your Presence":
    // `dealt` is the hit before the first enemy's defences, `use` what is the same for all hits of one use. "Additional Hits convert
    // 100% of Physical and Elemental damage to Lightning", and cannot shock. The nearest to the player first (ours).
    private IEnumerable<byte[]> Fulminate(int i, uint skillId, object use, DamagePoe2 dealt, double now)
    {
        if (dealt.Total <= 0 || StatsWhileOn(FulminationEffect) is not { } stats || _fulminated.GetValueOrDefault(skillId)?.Equals(use) == true) return [];
        var presence = EnemiesInPresence(now);
        if (!presence.Contains(i) && MonsterAlive(i)) return [];
        _fulminated[skillId] = use;
        double share = Math.Max(0, 1 + stats.GetValueOrDefault("skill_wrath_aura_shared_damage_+%_to_other_shocked_enemies_in_presence") / 100.0);
        double chaos = dealt.Chaos * share, lightning = (dealt.Total - dealt.Chaos) * share;
        var from = Walk.Cell(now);
        var sent = new List<byte[]>();
        foreach (int other in presence.Where(m => m != i && now < SpellAilmentOf(m).ShockUntil).OrderBy(m => Distance(MonsterCell(m, now), from)).Take(FulminationEnemies))
        {
            var to = MonsterCell(other, now);
            double taken = lightning * MonsterTakenMore(other, ElementOf(Poe2DamageType.Lightning), now) + chaos * MonsterTakenMore(other, ElementOf(Poe2DamageType.Chaos), now);
            NoteHitSkill(other, skillId);
            Provoke(other);
            sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(PlayerId, MonsterId(other), SpellHitFlags([Poe2DamageType.Lightning]),
                InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y), null), other, now));
            sent.AddRange(WithParts(DamagePoe2.Of(DamageType.Physical, taken), () => DamageMonster(other, WholeHit(taken), now, mitigated: true)));
        }
        return sent;
    }
}
