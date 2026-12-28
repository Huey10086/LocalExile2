using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Skills that weapon bases grant (ItemInherentSkills) and no gem gives:
/// <list type="bullet">
/// <item>Mana Drain (Attuned Wand): "Leech Mana from an enemy over a prolonged period, as well as briefly Hindering them". The amount is
/// the skill's own (mana_drain_base_mana_leech_amount, calculator 0x14271b610: with the player's mana leech amount, no share of a hit,
/// so the monster's leech resistance takes nothing), over the leech's second at 70% less rate. The Hinder is the keyword's own, as
/// the skill has no value for it.</item>
/// <item>Feast of Flesh (Ravenous Staff): "Consume Corpses near you to recover Life and Mana over a short time per Corpse Consumed", by its
/// regeneration buff. The nearest corpses first, and a new use replaces the buff (both ours).</item>
/// <item>Crushing Earth (Druidic Staff; action class 0x1436c0690, build 27491293): held to gain stages, let go to throw a boulder. Each contact
/// of the channel's clips is a stage (0x141da7a50): the start clip's (518 of 1250 ms, played over
/// channel_start_duration_as_%_of_use_time) and the loop's (141 of 1083 ms, played over a use time). At most
/// crushing_earth_max_stages + the additional projectiles (0x141da6f30). At the last stage the channel ends itself after
/// crushing_earth_automatically_end_channelling_at_max_stats_after_x_ms (0x141da7d50). The boulder leaves at the end clip's contact
/// (474 of 1000 ms, over a use time: inferred) and strikes only where it lands. Its radius grows by the stages, in whole units
/// (0x141732376). The time in the air is the way along the ground at the projectile's speed (ours: the arc is not read).</item>
/// </list></summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FeastBuff = "feast_of_flesh_regeneration", ManaRegenerationStat = "base_mana_regeneration_rate_per_minute";
    private (double Until, int Life, int Mana)? _feast;

    private static void RegisterBaseSkills(SkillRegistryPoe2 registry)
    {
        registry.Add("ManaDrainPlayer", OnContact((s, cast, t) => s.DrainMana(cast, t)) with { Held = true, WhileMoving = true });
        registry.Add("CrushingEarthPlayer", new((s, cast) => s.ConveneEarth(cast))
            { Echo = false, WhileMoving = true, Release = (s, cast) => s.LooseEarth(cast, cast.Now) });
        registry.Add("FeastOfFleshPlayer", OnContact((s, cast, t) => s.Feast(cast, t)) with { WhileMoving = true });
        registry.Add("BloodSacrificePlayer", OnContact((s, cast, t) => s.SacrificeBlood(cast, t)) with { WhileMoving = true });
    }

    private List<byte[]> DrainMana(SkillCastPoe2 cast, double now)
    {
        var sent = new List<byte[]>();
        if (cast.Monster is not int i || !MonsterAlive(i)) return sent;
        sent.AddRange(HinderMonster(i, cast.SkillId, now));
        var s = CombatStatsLocked(now);
        if (S(s, "base_cannot_leech") == 0 && S(s, "base_cannot_leech_mana") == 0)
            sent.AddRange(Leech(InstanceCombatPoe2.ManaPool, SkillStat(cast, "mana_drain_base_mana_leech_amount"), rateIncrease: SkillStat(cast, "base_mana_leech_rate_+%")));
        return sent;
    }

    private List<byte[]> Feast(SkillCastPoe2 cast, double now)
    {
        var at = Walk.Cell(now);
        double radius = AreaCells(SkillStat(cast, "active_skill_base_area_of_effect_radius")) * GemModifiers(cast.SkillId).RadiusMultiplier,
            seconds = SkillStat(cast, "feast_of_flesh_recovery_duration") / 1000.0 * GemModifiers(cast.SkillId).DurationMultiplier;
        var eaten = AllCorpses(now).Where(c => Distance(c.Cell, at) <= radius).OrderBy(c => Distance(c.Cell, at))
            .Take(SkillStat(cast, "feast_of_flesh_number_of_corpses")).ToList();
        if (eaten.Count == 0 || seconds <= 0) return [];
        int PerMinute(string stat) => (int)Math.Round(eaten.Count * SkillStat(cast, stat) * 60 / seconds);
        var (life, mana) = (PerMinute("feast_of_flesh_recover_X_life_per_corpse_consumed"), PerMinute("feast_of_flesh_recover_X_mana_per_corpse_consumed"));
        _feast = (now + seconds, life, mana);
        ForgetCombatStats();
        return [.. eaten.SelectMany(c => ConsumeCorpse(c, cast.SkillId, now).ToList()), .. ApplyBuff(PlayerId, FeastBuff, seconds, now, cast.SkillId, values: [life, mana]),
            .. BuiltUpChanged(now)];
    }

    // ---- Crushing Earth ----

    private const double EarthStartContact = 518 / 1250.0, EarthLoopContact = 141 / 1083.0, EarthEndContact = 474 / 1000.0;
    private SkillCastPoe2? _earth;     // the channel in progress; a roll or a stun ends it without a boulder

    /// <summary>When the n-th stage (from 1) comes, in use times after the channel's start.</summary>
    internal static double EarthStageAt(int stage, double start) => stage <= 1 ? start * EarthStartContact : start + stage - 2 + EarthLoopContact;

    private int EarthMostStages(SkillCastPoe2 cast) => SkillStat(cast, "crushing_earth_max_stages")
        + SkillStat(cast, "crushing_earth_max_stages_per_additional_projectile") * cast.ExtraProjectiles;

    private List<byte[]> ConveneEarth(SkillCastPoe2 cast)
    {
        if (cast.Repeat && _earth is not null) return [];
        var aim = cast.AimCell;
        List<byte[]> sent = [StartPlayerAction(cast.From.X, cast.From.Y, aim.X, aim.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target)];
        _earth = cast;
        double start = SkillStat(cast, "channel_start_duration_as_%_of_use_time") / 100.0,
            ends = cast.Start + EarthStageAt(EarthMostStages(cast), start) * cast.Seconds
                + SkillStat(cast, "crushing_earth_automatically_end_channelling_at_max_stats_after_x_ms") / 1000.0;
        Schedule(ends, t =>
        {
            if (!ReferenceEquals(_earth, cast)) return [];
            var last = _heldCast is { } held && held.SkillId == cast.SkillId ? held : cast;
            if (_held?.SkillId == cast.SkillId) _held = null;
            return LooseEarth(last, t);
        });
        NoteClientAction(cast.SkillId, _attackFreeAt);
        return sent;
    }

    // The channel ends, at the earliest after its shortest time (base_minimum_channel_time_ms, which the cast speed shortens as the use time).
    // `last`: the use with the aim it has now.
    private List<byte[]> LooseEarth(SkillCastPoe2 last, double now)
    {
        uint skillId = last.SkillId;
        if (_earth is not { } cast || cast.SkillId != skillId) return [];
        _earth = null;
        cast = cast with { From = last.From, Aim = last.Aim, Target = last.Target, Monster = last.Monster };
        if (SpellDefOf(cast) is not { } def) return [];
        double shortest = SkillStat(cast, "base_minimum_channel_time_ms") * cast.Seconds / Math.Max(1, cast.Effect!.CastMs), loosed = Math.Max(now, cast.Start + shortest);
        double start = SkillStat(cast, "channel_start_duration_as_%_of_use_time") / 100.0;
        int most = EarthMostStages(cast), stages = 0;
        while (stages < most && cast.Start + EarthStageAt(stages + 1, start) * cast.Seconds <= loosed + 1e-6) stages++;
        _attackFreeAt = Math.Max(_attackFreeAt, loosed + cast.Seconds);
        Schedule(loosed + EarthEndContact * cast.Seconds, t => ThrowEarth(cast, def, stages, t), cancellable: true);
        if (loosed <= now) return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
        Schedule(loosed, _ => _clientActionSkill == skillId ? [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)] : [], cancellable: true);
        return [];
    }

    private List<byte[]> ThrowEarth(SkillCastPoe2 cast, SpellDef def, int stages, double now)
    {
        var from = Walk.Cell(now);
        var at = SpellClamp(from, ReleaseAim(cast, from, now), SpellActionRange(def));
        var (more, area) = SpellSupports(cast);
        var c = new SpellCast(cast with { From = from, Now = now }, def, more * (1 + stages * SkillStat(cast, "crushing_earth_damage_+%_final_per_stage") / 100.0), area);
        int units = (int)(SkillModifiers.Radius(def.First.Radius, area) * (100 + stages * SkillStat(cast, "crushing_earth_area_of_effect_+%_final_per_stage")) / 100.0);
        double radius = units * CellsPerRadiusUnit + SpellSlack, stun = 1 + stages * SkillStat(cast, "crushing_earth_stun_buildup_+%_final_per_stage") / 100.0;
        Schedule(now + Distance(from, at) / SpellProjectileSpeed(c), t =>
        {
            _skillStunMore = stun;
            try { return [.. SpellHitArea(c, def.Main!, at, radius, t, projectile: true)]; }
            finally { _skillStunMore = 1; }
        });
        return [];
    }

    private double _skillStunMore = 1;     // of the hit in progress

    private IEnumerable<(string Id, uint Key, int Value)> FeastModifiers() => _feast is not { } f ? []
        : [("base_life_regeneration_rate_per_minute", 120, f.Life), (ManaRegenerationStat, 127, f.Mana)];

    private IEnumerable<byte[]> FeastTick(double now)
    {
        if (_feast is not { } f || now < f.Until) return [];
        _feast = null;
        ForgetCombatStats();
        return BuiltUpChanged(now);
    }
}
