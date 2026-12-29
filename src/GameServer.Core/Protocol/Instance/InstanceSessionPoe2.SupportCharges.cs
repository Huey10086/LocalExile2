using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Supports that arm the player for the uses or hits to come (build 27491293):
/// <list type="bullet">
/// <item>Charged Sparks, Polar Sparks: a Power Charge the supported skill generates gives "a Buff that causes your next 3 Spell
/// casts to Trigger Spark"; Lunar Bombardment: a Frenzy Charge, the next attack, Moonbeams "on a target and up to {0} other targets,
/// all within 6 metres of you";</item>
/// <item>Barbs: "Deal your Thorns damage to the next {0} enemies Hit by Supported Skills after you Retaliate with Thorns";
/// Quill Burst: on their next 3 hits the Thorns damage round the struck target, not on it;</item>
/// <item>Subjugation: "Enemies within radius of Supported Banners have {0}% Elemental Exposure per 1000 player Armour, up to a maximum
/// of 50%".</item>
/// </list>
/// Ours, because no file names them: the sparks leave as the cast starts and go where it goes; a moonbeam starts
/// wolf_lunar_blessing_beam_attack_delay_between_beams_ms after the one before and falls where its target stood then; while the
/// Moonbeams or Quill Burst are on cooldown nothing is spent.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- the next spells and attacks ----

    private const string SparksBuff = "charged_sparks_to_trigger_on_spell_use", MoonbeamBuff = "empowered_moonbeams_to_trigger_on_attack_use",
        MoonbeamEffect = "TriggeredLunarBombardmentPlayer", BloodmoonBuff = "seviras_wrath_beams_to_trigger_on_attack_use",
        BloodmoonEffect = "TriggeredSevirasWrathBeamPlayer", HitsBloody = "inflict_%_of_damage_as_corrupted_blood_on_hit";
    private const double MoonbeamReach = 60;        // active_skill_base_secondary_area_of_effect_radius: 6 metres

    internal static readonly (string Support, string Effect)[] EmpoweredSparks =
        [("SupportEmpoweredSparksPlayer", "TriggeredEmpoweredSparkPlayer"), ("SupportEmpoweredSparksPlayerTwo", "TriggeredEmpoweredSparkPlayerTwo")];

    // The entry of SkillStatBag that names its skill: who generated a charge.
    private const string BagSkill = "skill_of_these_stats";

    private sealed record Armed(uint Skill, Poe2Gems.Gem Gem, int Left);

    private Armed? _sparksArmed, _moonbeamsArmed, _bloodmoonArmed;

    /// <summary>The attacks that will trigger Bloodmoon Beams (Greatwolf's Bane).</summary>
    public int BloodmoonUses { get { lock (_lock) return _bloodmoonArmed?.Left ?? 0; } }

    /// <summary>The spells that will trigger sparks and the attacks that will trigger Moonbeams.</summary>
    public (int Spells, int Attacks) ArmedUses { get { lock (_lock) return (_sparksArmed?.Left ?? 0, _moonbeamsArmed?.Left ?? 0); } }

    // The stats without what adds charges to a gain: that was rolled already.
    private static Dictionary<string, int> OnlySkill(IReadOnlyDictionary<string, int> skill) =>
        skill.Where(s => !s.Key.StartsWith("chance_to_gain_1_more_", StringComparison.Ordinal)).ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);

    // A charge was generated with a skill's stats (GainChargesWithStats).
    private IEnumerable<byte[]> ArmOnCharge(ChargeTypePoe2 type, IReadOnlyDictionary<string, int>? skill, double now)
    {
        if (skill is null || (uint)skill.GetValueOrDefault(BagSkill) is not (not 0 and var id)) return [];
        if (type == ChargeTypePoe2.Power && skill.GetValueOrDefault("support_on_power_charge_gain_next_X_spells_trigger_charged_spark_on_use") is > 0 and var spells
            && OfSupport(id, GemModifiers(id), EmpoweredSparks) is { } spark)
        {
            _sparksArmed = new(id, spark, spells);
            return ApplyBuff(PlayerId, SparksBuff, double.PositiveInfinity, now, id, stacks: spells);
        }
        if (type == ChargeTypePoe2.Frenzy && skill.GetValueOrDefault("support_on_frenzy_charge_gain_next_X_attacks_trigger_empowered_moonbeam_on_use") is > 0 and var attacks
            && _gemTable.Triggered(MoonbeamEffect) is { } beam)
        {
            _moonbeamsArmed = new(id, beam, attacks);
            return ApplyBuff(PlayerId, MoonbeamBuff, double.PositiveInfinity, now, id, stacks: attacks);
        }
        if (type == ChargeTypePoe2.Endurance && skill.GetValueOrDefault("support_on_endurance_charge_gain_next_X_attacks_trigger_seviras_wrath_beam_on_use") is > 0 and var bloody
            && _gemTable.Triggered(BloodmoonEffect) is { } moon)
        {
            _bloodmoonArmed = new(id, moon, bloody);
            return ApplyBuff(PlayerId, BloodmoonBuff, double.PositiveInfinity, now, id, stacks: bloody);
        }
        return [];
    }

    // The player starts to use a skill towards a cell (StartPlayerAction).
    private void ArmedUse(uint skillId, (int X, int Y) from, (int X, int Y) to, uint? target, double now)
    {
        if (_sparksArmed is null && _moonbeamsArmed is null && _bloodmoonArmed is null) return;
        var types = CastEffect(skillId)?.Types;
        bool attack = types is null ? skillId == Poe2StartingSkills.WeaponAttackId : types.Contains("Attack");
        if (attack && _moonbeamsArmed is not null) Schedule(now, t => Moonbeams(target, to, t));
        if (attack && _bloodmoonArmed is not null) Schedule(now, t => Moonbeams(target, to, t, bloody: true));
        if (!attack && types?.Contains("Spell") == true && _sparksArmed is not null) Schedule(now, t => EmpoweredSpark(from, to, t));
    }

    private IEnumerable<byte[]> EmpoweredSpark((int X, int Y) from, (int X, int Y) to, double now)
    {
        if (_sparksArmed is not { } armed || _playerLife <= 0) return [];
        _sparksArmed = armed.Left > 1 ? armed with { Left = armed.Left - 1 } : null;
        List<byte[]> sent = _sparksArmed is { } left ? [.. ApplyBuff(PlayerId, SparksBuff, double.PositiveInfinity, now, left.Skill, stacks: left.Left)]
            : [.. RemoveBuff(PlayerId, SparksBuff)];
        if (TriggeredSpell(armed.Skill, armed.Gem, to, now) is not { } spell) return sent;
        sent.AddRange(ShowTriggered(armed.Skill, armed.Gem, to));
        SpellLaunch(spell, spell.Def.First, from, (to.X - from.X, to.Y - from.Y), SpellProjectileCount(spell, spell.Def.First), now);
        return sent;
    }

    private IEnumerable<byte[]> Moonbeams(uint? target, (int X, int Y) to, double now, bool bloody = false)
    {
        ref var arms = ref bloody ? ref _bloodmoonArmed : ref _moonbeamsArmed;
        string buff = bloody ? BloodmoonBuff : MoonbeamBuff;
        if (arms is not { } armed || _playerLife <= 0) return [];
        var at = Walk.Cell(now);
        double reach = AreaCells(MoonbeamReach);
        // The aimed one first, then the nearest to the player.
        var targets = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, at, reach, now))
            .OrderBy(i => MonsterId(i) == target ? 0 : 1).ThenBy(i => Distance(MonsterCell(i, now), at)).ToList();
        if (targets.Count == 0 || Ready(armed.Skill, armed.Gem, to, now) is not { } beam || !Take(beam, now)) return [];
        arms = armed.Left > 1 ? armed with { Left = armed.Left - 1 } : null;
        List<byte[]> sent = arms is { } left ? [.. ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, left.Skill, stacks: left.Left)]
            : [.. RemoveBuff(PlayerId, buff)];
        sent.AddRange(ShowTriggered(armed.Skill, armed.Gem, MonsterCell(targets[0], now)));
        double fall = beam.Stat("wolf_lunar_blessing_beam_attack_delay_ms") / 1000.0, between = beam.Stat("wolf_lunar_blessing_beam_attack_delay_between_beams_ms") / 1000.0;
        int n = 0;
        foreach (int i in targets.Take(1 + beam.Stat("wolf_lunar_blessing_beam_attack_extra_beams_to_trigger")))
            Schedule(now + between * n++, t =>
            {
                if (!MonsterAlive(i)) return [];
                var cell = MonsterCell(i, t);
                Schedule(t + fall, then => TriggeredArea(beam, cell, then));
                return [];
            });
        return sent;
    }

    // ---- after a retaliation with Thorns ----

    private const string QuillEffect = "TriggeredQuillburstPlayer";

    // The stat that arms, its buff, and how often each hit deals the Thorns damage.
    internal static readonly (string Stat, string Buff, int Times)[] ThornHits =
    [
        ("deal_thorns_damage_on_hit_for_X_hits_after_thorns_trigger", "deal_thorns_damage_on_hit_for_X_hits_after_thorns_trigger", 1),
        ("deal_thorns_damage_twice_on_hit_for_X_hits_after_thorns_trigger", "deal_thorns_damage_twice_on_hit_for_X_hits_after_thorns_trigger", 2),
        ("trigger_spiked_gauntlets_for_X_hits_after_thorns_trigger", "trigger_spiked_gauntlets_for_X_hits_after_thorns_trigger", 0),
    ];

    private readonly Dictionary<(uint Skill, string Stat), int> _thornHits = [];

    private IEnumerable<byte[]> ArmOnRetaliation(double now)
    {
        foreach (uint id in (_player.Skills ?? []).Select(s => s.Id).ToList())
        {
            var m = GemModifiers(id);
            if (m.IsEmpty) continue;
            foreach (var (stat, buff, _) in ThornHits)
            {
                if (m.Stat(stat) is not (> 0 and var hits)) continue;
                _thornHits[(id, stat)] = hits;
                foreach (var msg in ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, id, stacks: hits)) yield return msg;
            }
        }
    }

    private IEnumerable<byte[]> ThornsAfterHit(uint skillId, SkillModifiers m, int i, (int X, int Y) at, double now)
    {
        foreach (var (stat, buff, times) in ThornHits)
        {
            if (m.Stat(stat) == 0 || _thornHits.GetValueOrDefault((skillId, stat)) is not (> 0 and var left)) continue;
            Func<IEnumerable<byte[]>> deal;
            if (times == 0)
            {
                if (_gemTable.Triggered(QuillEffect) is not { } quill || GemOf(skillId) is not { } gem) continue;
                var supports = SupportsOf(gem.Slot);
                if (!TakeBlast(skillId, QuillEffect, InstanceGemsPoe2.SupportedCombat(quill, gem.Level, supports, SkillPlayerStats()), now)) continue;
                double radius = AreaCells(quill.Effect.Sets?.FirstOrDefault()?.Stats.GetValueOrDefault("active_skill_base_area_of_effect_radius") ?? 0)
                    * SupportsPoe2.Modifiers(quill, supports, SkillPlayerStats()).RadiusMultiplier + AreaSlack;
                deal = () => ShowTriggered(skillId, quill, at).Concat(Enumerable.Range(0, _monsters.Count)
                    .Where(k => k != i && MonsterAlive(k) && InArea(k, at, radius, now)).ToList().SelectMany(k => DealThorns(k, now)));
            }
            else
            {
                if (!MonsterAlive(i)) continue;
                deal = () => Enumerable.Range(0, times).SelectMany(_ => MonsterAlive(i) ? DealThorns(i, now) : []);
            }
            _thornHits[(skillId, stat)] = left - 1;
            foreach (var msg in left > 1 ? ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, skillId, stacks: left - 1) : RemoveBuff(PlayerId, buff)) yield return msg;
            foreach (var msg in deal()) yield return msg;
        }
    }

    // ---- Subjugation ----

    private const string Subjugation = "support_tempered_valour_banner_applies_%_elemental_exposure_per_1000_armour", ElementalExposureBuff = "exposure_elemental";
    private const int SubjugationMost = 50;

    // Per monster: the percent asked for, and what stands on it because of that.
    private readonly Dictionary<int, (int Asked, (double Percent, double Until) Held)> _subjugated = [];

    // The percent is counted in whole numbers of the armour's thousandths (inferred: the client's per-stats divide as integers).
    private IEnumerable<byte[]> SubjugationTick(double now)
    {
        int percent = 0;
        uint skill = 0;
        var banner = _banner;
        if (banner is not null && now < banner.Until && SocketedSkill(banner.Rule.Reservation) is uint id && GemModifiers(id).Stat(Subjugation) is > 0 and var per)
            (percent, skill) = ((int)Math.Min(SubjugationMost, per * PlayerArmour(now) / 1000), id);
        if (percent <= 0 && _subjugated.Count == 0) yield break;
        for (int i = 0; i < _monsters.Count; i++)
        {
            bool within = percent > 0 && MonsterAlive(i) && InArea(i, banner!.Cell, banner.Radius, now);
            if (_subjugated.TryGetValue(i, out var had) && (!within || had.Asked != percent))
            {
                _subjugated.Remove(i);
                bool shown = _exposed.TryGetValue((i, Poe2DamageType.Fire, true), out var fire) && fire == had.Held;
                foreach (var (type, _) in ExposureBuffs) if (_exposed.TryGetValue((i, type, true), out var e) && e == had.Held) _exposed.Remove((i, type, true));
                if (shown) foreach (var m in RemoveBuff(MonsterId(i), ElementalExposureBuff)) yield return m;
            }
            if (!within || _subjugated.ContainsKey(i) && ExposureBuffs.All(b => _exposed.TryGetValue((i, b.Type, true), out var e) && now < e.Until)) continue;
            double until = banner!.Until;
            foreach (var m in ExposeMonster(i, until - now, now, percent, ElementalExposureBuff, skill)) yield return m;
            var held = ExposureBuffs.Select(b => _exposed.GetValueOrDefault((i, b.Type, true))).FirstOrDefault(e => e.Until == now + (until - now));
            _subjugated[i] = (percent, held);
        }
    }
}
