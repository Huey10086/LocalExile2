using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Skills that unique amulets and belts grant and no gem has (Poe2ModSkills); the texts are those of specific_skill_stat_descriptions/*.csd.
/// <list type="bullet">
/// <item>Ligurium Talisman's Self Sacrifice: "Sacrifices {0}% of maximum Life", "Recovers {0}% of sacrificed Life as Energy Shield over {1}
/// seconds". "Sacrificing Life cannot reduce you below 1 Life" (KeywordPopups Sacrifice). A second use adds to what is still to come (ours).</item>
/// <item>Rondel of Fragility's Empower Medallion: "Buff grants {0}% increased bonuses gained from Equipped Amulet per Stage",
/// "Channelling gains stages, making the Buff more powerful and refreshing it's duration". A stage for each cast time of the channel (ours);
/// four at most (BuffDefinitions empowered_medallion, BuffLimit).</item>
/// <item>Solerai's Radiance's Blazing Glare: "When Hit, release a Nova of fiery vengeance" (cast_when_hit_% 100), round the player. A blocked or
/// evaded hit releases none (ours).</item>
/// <item>The Everlasting Gaze's Blessing of Lunaris: "Buff grants {0}% of Spell damage Gained as extra Cold damage", and under it "your Cold
/// Spells call down Moonbeams on Hit": the first after wolf_lunar_blessing_beam_attack_delay_ms, each further one
/// ..._delay_between_beams_ms later. The first falls where the enemy hit was, the others on the nearest enemies within the secondary
/// radius that none has fallen on yet, else on the first place (inferred: no text says where).</item>
/// </list>
/// Not seen in the client yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string AmuletBonuses = "equipped_amulet_effect_of_bonuses_+%", MedallionBuff = "empowered_medallion";

    /// <summary>BuffDefinitions empowered_medallion, BuffLimit.</summary>
    public const int MedallionStages = 4;

    private static void RegisterAmuletSkills(SkillRegistryPoe2 registry)
    {
        registry.Add("SelfSacrificePlayer", OnContact((s, cast, t) => s.SacrificeSelf(cast, t)) with { WhileMoving = true });
        registry.Add("EmpoweredMedallionPlayer", OnContact((s, cast, t) => s.EmpowerMedallion(cast, t)) with { Held = true });
        registry.Add(BlessingEffect, OnContact((s, cast, t) => s.BlessLunaris(cast, t)));
    }

    // Whether the worn item in the row has a modifier that grants the effect's skill.
    private bool HasGrant(byte row, string effect) => !UnmetRows().Contains(row) && Equipment[row].Items.FirstOrDefault()?.Item is { Identified: true } item
        && item.Mods.Any(m => Poe2ModSkills.Current.Of(m.Hash)?.Effect == effect);

    // ---- Self Sacrifice ----

    private readonly List<(double PerSecond, double Left)> _sacrificed = [];

    /// <summary>Whether a sacrifice sets the flag of the client's action (0x30e: one byte, read by 0x141693140 to the action's +0x500, written by
    /// 0x141693100). No other virtual function of the action's class (table 0x14381c3d8) uses it, so what it shows is open. On unless
    /// Game_POE2_SACRIFICE_FLAG=0, so that it is seen.</summary>
    public static bool SacrificeFlag { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SACRIFICE_FLAG") != "0";
    private const ushort SelfSacrificeAction = 53999;   // ActionTypes HASH16 HeadHunt

    private List<byte[]> SacrificeSelf(SkillCastPoe2 cast, double now)
    {
        int before = _playerLife, life = Math.Min(before - 1, (int)((long)_maximumLife * SkillStat(cast, "self_sacrifice_%_of_maximum_life_to_sacrifice") / 100));
        if (life <= 0 || SkillStat(cast, "self_sacrifice_energy_shield_recovery_duration_ms") / 1000.0 is not (> 0 and var seconds)) return [];
        _playerLife -= life;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before, after = _playerLife, maximum = _maximumLife, lost = life }, cast.SkillId);
        _sacrificed.Add((life * SkillStat(cast, "self_sacrifice_recover_%_of_sacrificed_life_as_energy_shield") / 100.0 / seconds, seconds));
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife),
            .. SacrificeFlag ? new[] { InstanceSkillsPoe2.DetachedActionEvent(PlayerId, SelfSacrificeAction, cast.SkillId, cast.Sequence, 0, [1]) } : []];
    }

    private IEnumerable<byte[]> SacrificeReturns(double dt, double now)
    {
        if (_sacrificed.Count == 0) return [];
        double due = _sacrificed.Sum(r => r.PerSecond * Math.Min(dt, r.Left));
        for (int k = 0; k < _sacrificed.Count; k++) _sacrificed[k] = _sacrificed[k] with { Left = _sacrificed[k].Left - dt };
        _sacrificed.RemoveAll(r => r.Left <= 1e-9);
        return RecoverShield(due, now);
    }

    // ---- Empower Medallion ----

    private (int Percent, int Stages, double Until) _medallion;

    private int MedallionEffect => _medallion.Percent * _medallion.Stages;

    private List<byte[]> EmpowerMedallion(SkillCastPoe2 cast, double now)
    {
        double seconds = SkillSeconds(cast);
        int stages = Math.Min(MedallionStages, (now < _medallion.Until ? _medallion.Stages : 0) + 1);
        _medallion = (SkillStat(cast, "empowered_medallion_amulet_effect_of_bonuses_+%"), stages, now + seconds);
        ForgetCombatStats();
        return [.. ApplyBuff(PlayerId, MedallionBuff, seconds, now, cast.SkillId, stages, [_medallion.Percent]), .. BuiltUpChanged(now)];
    }

    // It ends with its time, and with the amulet that grants it (ours).
    private IEnumerable<byte[]> MedallionTick(double now)
    {
        if (_medallion.Stages == 0 || now < _medallion.Until && HasGrant(Poe2Equipment.AmuletRow, "EmpoweredMedallionPlayer")) return [];
        _medallion = default;
        ForgetCombatStats();
        return [.. RemoveBuff(PlayerId, MedallionBuff), .. BuiltUpChanged(now)];
    }

    // ---- Blessing of Lunaris ----

    internal const string BlessingEffect = "BlessingOfLunarisPlayer", BlessingBeamEffect = "BlessingOfLunarisBeamSpellPlayer";
    private const string BlessingBuff = "blessing_of_lunaris", SpellColdGain = "non_skill_base_all_damage_%_to_gain_as_cold_with_spells";

    private IEnumerable<byte[]> BlessLunaris(SkillCastPoe2 cast, double now) => GrantSupportBuff(cast.SkillId, BlessingBuff, SkillSeconds(cast), now,
        (SpellColdGain, 19923, BlessedCold(SkillStat(cast, "blessing_of_lunaris_spell_damage_%_to_gain_as_cold_damage"))));

    private IEnumerable<byte[]> CallMoonbeams(int i, uint skillId, double now)
    {
        var sent = new List<byte[]>();
        if (IsItemSkill(skillId) || !_supportBuffs.ContainsKey(BlessingBuff) || ItemSkill(Moonbeam) is not { } own
            || TriggerItemSpell(Moonbeam, i, MonsterCell(i, now), now, sent) is not { } beam || beam.Def.Main is not { } part) return sent;
        int Stat(string stat) => own.Gem.Effect.Stat(own.Gem.At(own.Level)?.Combat, 0, stat);
        double first = Stat("wolf_lunar_blessing_beam_attack_delay_ms") / 1000.0, between = Stat("wolf_lunar_blessing_beam_attack_delay_between_beams_ms") / 1000.0,
            radius = AreaCells(Stat("active_skill_base_area_of_effect_radius")) * beam.Area, reach = AreaCells(Stat("active_skill_base_secondary_area_of_effect_radius")) * beam.Area;
        var at = MonsterCell(i, now);
        var struck = new HashSet<int> { i };
        for (int n = 0; n <= Stat("wolf_lunar_blessing_beam_attack_extra_beams_to_trigger"); n++)
        {
            bool main = n == 0;
            Schedule(now + first + n * between, t =>
            {
                var to = at;
                if (!main && Enumerable.Range(0, _monsters.Count).Where(m => MonsterAlive(m) && !struck.Contains(m) && Distance(MonsterCell(m, t), at) <= reach)
                    .OrderBy(m => Distance(MonsterCell(m, t), at)).Select(m => (int?)m).FirstOrDefault() is { } next)
                {
                    struck.Add(next);
                    to = MonsterCell(next, t);
                }
                return SpellHitArea(beam, part, to, radius, t);
            });
        }
        return sent;
    }

    // ---- Blazing Glare ----

    private IEnumerable<byte[]> GlareWhenHit(int monster, double now)
    {
        var sent = new List<byte[]>();
        if (ItemSkill(BlazingGlare) is not { } own || !Chance(TriggerChance(own, "cast_when_hit_%"))
            || TriggerItemSpell(BlazingGlare, monster, Walk.Cell(now), now, sent) is not { } nova) return sent;
        Schedule(now, t => SpellReleaseAt(nova, t));   // after what the hit itself still does
        return sent;
    }
}
