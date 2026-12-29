using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A skill's own tab of the character panel, and its tooltip (1.0 build 27491293): the client shows the damage of the skill's record.
/// The record has the hand's damage with the supports alone (<see cref="InstanceGemsPoe2.SupportedStats"/>), from which the server's hits
/// start; here the values shown become those of the hits themselves (<see cref="WithPlayerDamage"/>): after the skill's conversion, its
/// level's share and everything of the player's. With them go the average hit and the damage a second as the client's own
/// calculators have them (0x14275b560, 0x14275bfb0, 0x14275c400, 0x14275c770), critical hits and the chance to hit included.
/// Only what is shown reads these keys: no speed, cost or cooldown comes of them.
/// Behind <see cref="PanelTotals"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The client keys (Stats row + 1) of a skill's critical hits and averages; the off hand's are the next ones.</summary>
    public const uint CriticalChanceKey = 0x21b;
    public const uint CriticalBonusKey = 0x254;
    public static uint AverageDamagePerUseKey => 0x7aeu;
    public const uint SpellMinimumTotalKey = 0x294;
    public const uint SpellCriticalChanceKey = 0x21d;
    public const uint SpellCriticalBonusKey = 0x256;

    /// <summary>spell_minimum_ and spell_maximum_{type}_damage.</summary>
    public static readonly IReadOnlyList<(DamageType Type, (uint Minimum, uint Maximum) Key)> SpellDamageKeys =
        [(DamageType.Physical, (0xfe, 0xff)), (DamageType.Fire, (0xf8, 0xf9)), (DamageType.Cold, (0xf6, 0xf7)), (DamageType.Lightning, (0xfa, 0xfc)), (DamageType.Chaos, (0xfb, 0xfd))];

    private bool ShowsPanelDamage => PanelTotals && CombatRules && OffenceCalc;

    // A persistent skill went on or off: damage hangs on the heralds that are on (AddOffenceStates), and they come on after the records
    // were made. States that come and go in a fight (full life, a flask, charges) renew nothing: the tab has them as of the last renewal.
    private bool _panelDamageStale;

    private IEnumerable<byte[]> PanelDamageTick()
    {
        if (!_panelDamageStale) return [];
        _panelDamageStale = false;
        return ShowsPanelDamage ? PassiveSkillRecordsChanged() : [];
    }

    private IReadOnlyList<GrantedSkillPoe2> WithPanelDamage(IReadOnlyList<GrantedSkillPoe2> skills) => ShowsPanelDamage ? [.. skills.Select(WithPanelDamage)] : skills;

    private GrantedSkillPoe2 WithPanelDamage(GrantedSkillPoe2 skill) =>
        SetOfRecord(skill.Id) is { } set && skill.Source == Poe2StartingSkills.WeaponSetSource(set) ? UnderSetOf(set, () => PanelDamageOf(skill)) : PanelDamageOf(skill);

    private GrantedSkillPoe2 PanelDamageOf(GrantedSkillPoe2 skill)
    {
        if (!ShowsPanelDamage) return skill;
        if (skill.HandStats is null && skill.Id != Poe2StartingSkills.WeaponAttackId || GemOf(skill.Id) is not { } gem) return skill;
        // No attack: the hand's damage is not its own.
        if (!gem.Gem.Is("Attack"))
            return PanelSpell(skill, gem.Gem, gem.Level, gem.Slot) is { } spell ? skill with { Panel = spell } : skill.Stats?.Any(s => s.Key == Poe2StartingSkills.HundredTimesDamagePerSecond) != true ? skill : skill with
            {
                Panel = [[(Poe2StartingSkills.HundredTimesDamagePerSecond, 0), (AverageDamagePerUseKey, 0), (Poe2StartingSkills.DisplayHundredTimesDamagePerSkillUse, 0)]],
            };
        if ((GemAttackOf(skill.Id) ?? SocketedAttackOf(skill.Id)) is not { } g || (skill.HandStats ?? skill.Stats) is not { } hand || AttackPoe2.Of(skill) is not { } weapon
            || MonsterLevels.FirstOrDefault(l => l.Level == Math.Min(_level, SheetMonsterMaxLevel)) is not { } reference) return skill;
        // As WithAccuracy: a record's writing must not decide when the cached stats are renewed.
        double combatAt = _combatStatsAt;
        var lent = BorrowStats();
        try
        {
            double at = double.IsFinite(combatAt) ? combatAt : 0;
            var modifiers = RecordModifiers(skill.Id);
            var use = WithPlayerDamage(new AttackUse(skill.Id, g.Gem, g.Combat, weapon, modifiers, false) { Shown = true }, at, hand);
            if (use.Typed is null) return skill;
            if (MirageShare(skill.Id) is var share && share != 1) use = Weaker(use, share);
            // Both hands' averages count only for a skill that strikes with both.
            AttackUse? other = null;
            if (MainHandUsable && OffHandUsable(skill.Id) && OffHandWeapon is { Weapon: not null } off)
            {
                var held = Poe2StartingSkills.MainHandStats(ClassRow, off);
                other = WithPlayerDamage(use with { OffHand = true, Typed = null, Growth = null, Hand = InstanceGemsPoe2.DamageRange(held) }, at, held);
                if (other.Typed is null) other = null;
            }
            int accuracy = skill.Stats!.FirstOrDefault(s => s.Key == MainHandAccuracyStat).Value;
            // attack_time_ms_for_stat_scaling_effects (0x14275a160) and hundred_times_attacks_per_second (0x14275a400): whole milliseconds of
            // the time the attack takes, of both hands the middle. The hand's own number lacks the gem's attack speed.
            var clock = PlayerAttackClock(skill.Id, weapon, GemCombat(skill.Id));
            static int Ms(double seconds) => (int)Math.Round(1000 * seconds, MidpointRounding.AwayFromZero);
            int ms = other is null ? Ms(clock.Seconds) : (Ms(clock.ByHand(Poe2AttackTime.HandTag.Main)) + Ms(clock.ByHand(Poe2AttackTime.HandTag.Off)) + 1) / 2;
            int attacks = (int)Math.Round(100_000.0 / Math.Max(1, ms), MidpointRounding.AwayFromZero);
            var main = PanelCritical(skill.Id, modifiers, at, offHand: false);
            var second = other is null ? default : PanelCritical(skill.Id, modifiers, at, offHand: true);
            var lists = new List<IReadOnlyList<(uint, int)>>();
            for (int set = 0; set < Math.Max(1, use.Count); set++)
            {
                var stats = new Dictionary<uint, int>();
                var own = use.StatsOf(set).ToDictionary(s => s.Key, s => s.Value);
                int hit = use.FlagsOf(set).Contains("global_always_hit") || own.GetValueOrDefault("global_always_hit") != 0 ? 100
                    : ChancePercent(Poe2OffenceCalc.HitChance(accuracy, reference.Evasion));
                if (use.TypedOf(set) is not { } dealt) { lists.Add([]); continue; }
                bool none = use.FlagsOf(set).Contains("base_deal_no_damage") || own.GetValueOrDefault("base_deal_no_damage") != 0;
                if (none) dealt = new(default, default);
                int average = AverageHit(PanelRange(stats, dealt, 0), main, hit);
                if (!none && other?.TypedOf(set) is { } both)
                    average = (average + AverageHit(PanelRange(stats, both, InstanceGemsPoe2.OffHandDamageKey), second, hit) + 1) / 2;
                average *= 1 + own.GetValueOrDefault("base_skill_number_of_additional_hits");
                (stats[CriticalChanceKey], stats[CriticalBonusKey]) = main;
                if (other is not null) (stats[CriticalChanceKey + 1], stats[CriticalBonusKey + 1]) = second;
                stats[AverageDamagePerUseKey] = stats[Poe2StartingSkills.DisplayHundredTimesDamagePerSkillUse] = average;
                stats[Poe2StartingSkills.HundredTimesAttacksPerSecond] = attacks;
                stats[Poe2StartingSkills.HundredTimesDamagePerSecond] = (int)Math.Round(average * (double)attacks / 100, MidpointRounding.AwayFromZero);
                lists.Add([.. stats.Select(s => (s.Key, s.Value))]);
            }
            return skill with { Panel = lists };
        }
        finally { ReturnStats(lent); }
    }

    // An attack gem socketed in a meta gem. Not in GemAttackOf: the player does not use it by that id.
    private (Poe2Gems.Gem Gem, Poe2Gems.Combat? Combat, IReadOnlyList<Poe2Gems.Support> Supports)? SocketedAttackOf(uint skillId) =>
        SocketedGemOf(skillId) is { } inner && inner.Gem.Is("Attack") ? (inner.Gem, GemCombat(skillId), InstanceGemsPoe2.SupportValues(SupportsOf(inner.Slot)).ToList()) : null;

    // The mirage deals a share of its gem's damage (SpawnMirage).
    private double MirageShare(uint skillId) => SocketedGemOf(skillId) is { } inner && _gems.TryGetValue(inner.Slot, out var meta)
        && new[] { DeadeyeMirage, ProjectedMirage }.FirstOrDefault(r => r.Effect == meta.Gem.Effect.Id) is { } rule ? rule.DamageMore : 1;

    // A spell's: each part by what its hits start from (SpellHit), with nothing of a target. The tab writes the damage a second from the
    // same key as an attack's (0x140ba88d9). The casts a second are the client's own from the cast time in the record, for
    // hundred_times_casts_per_second has readers besides the panel (spell_cast_duration_ms: 0x1415f9848, 0x1416f26e8). casting_spell stays away as well:
    // costs and movement hang on it. Null: no spell that hits.
    private List<IReadOnlyList<(uint, int)>>? PanelSpell(GrantedSkillPoe2 skill, Poe2Gems.Gem gem, int level, byte slot)
    {
        if (!gem.Is("Spell") || GemCombat(skill.Id) is not { } combat || Poe2Spells.Resolve(gem.Effect, combat) is not { } def || !def.Parts.Any(p => p.Hit.Count > 0)) return null;
        double combatAt = _combatStatsAt;
        var lent = BorrowStats();
        try
        {
            double at = double.IsFinite(combatAt) ? combatAt : 0;
            var cast = new SkillCastPoe2(skill.Id, gem.Effect.Id, skill, gem, level, gem.Effect, combat, SupportsOf(slot), AttackPoe2.Of(skill),
                0, null, null, default, default, at, at, 0);
            var modifiers = ModifiersOf(cast);
            int ms = BaseCastMs(gem.Effect, combat) > 0 ? (int)Math.Round(1000 * ActionSeconds(gem.Effect, combat, null), MidpointRounding.AwayFromZero) : 0;
            int casts = ms > 0 ? (int)Math.Round(100_000.0 / ms, MidpointRounding.AwayFromZero) : 0;
            var lists = new List<IReadOnlyList<(uint, int)>>();
            foreach (var part in def.Parts)
            {
                var offence = PlayerOffenceLocked(cast, at, part, draw: false);
                var hits = part.Hit.Count == 0 ? [] : SpellDamageOf(offence).Where(h => SpellsDeal(h.Type)).ToList();
                DamagePoe2 End(Func<SpellDamage, int> of) => modifiers.Apply(DamagePoe2.From(t => hits.Where(h => TypeOf(h.Type) == t).Sum(h => (double)of(h))),
                    conditions: new HitConditionsPoe2(), calculated: true, area: part.Flags.Contains("is_area_damage"));
                var (low, high) = (End(h => h.Minimum), End(h => h.Maximum));
                var stats = new Dictionary<uint, int>();
                (int Minimum, int Maximum) range = default;
                foreach (var (type, key) in SpellDamageKeys)
                {
                    bool kept = !Keystone(AvatarOfFire) || type == DamageType.Fire;
                    int a = kept ? (int)Math.Round(low[type], MidpointRounding.AwayFromZero) : 0, b = kept ? Math.Max(a, (int)Math.Round(high[type], MidpointRounding.AwayFromZero)) : 0;
                    (stats[key.Minimum], stats[key.Maximum]) = (a, b);
                    range = (range.Minimum + a, range.Maximum + b);
                }
                (stats[SpellMinimumTotalKey], stats[SpellMinimumTotalKey + 1]) = range;
                bool never = NeverCritical(modifiers) || gem.Effect.FlagsOf(0).Contains("global_cannot_crit");
                var critical = never ? default : SpellCritical(offence, modifiers);
                var shown = (Permyriad: (int)Math.Round(critical.Chance * 100, MidpointRounding.AwayFromZero), critical.Bonus);
                (stats[SpellCriticalChanceKey], stats[SpellCriticalBonusKey]) = shown;
                int average = AverageHit(range, shown, 100) * (1 + part.Stat("base_skill_number_of_additional_hits"));
                stats[AverageDamagePerUseKey] = stats[Poe2StartingSkills.DisplayHundredTimesDamagePerSkillUse] = average;
                stats[Poe2StartingSkills.HundredTimesDamagePerSecond] = (int)Math.Round(average * (double)casts / 100, MidpointRounding.AwayFromZero);
                lists.Add([.. stats.Select(s => (s.Key, s.Value))]);
            }
            return lists;
        }
        finally { ReturnStats(lent); }
    }

    // A hand's damage by type and in all, whole numbers as the client's calculators have them. Every type is named: what the record
    // has of the weapon's may have been converted.
    private static (int Minimum, int Maximum) PanelRange(Dictionary<uint, int> stats, TypedAttackDamage dealt, uint hand)
    {
        int low = 0, high = 0;
        foreach (var (type, keys) in InstanceGemsPoe2.DamageKeys)
        {
            int a = (int)Math.Round(dealt.Minimum[type], MidpointRounding.AwayFromZero), b = Math.Max(a, (int)Math.Round(dealt.Maximum[type], MidpointRounding.AwayFromZero));
            (stats[keys.Min + hand], stats[keys.Max + hand]) = (a, b);
            (low, high) = (low + a, high + b);
        }
        (stats[Poe2StartingSkills.MainHandMinimumTotalDamage + hand], stats[Poe2StartingSkills.MainHandMaximumTotalDamage + hand]) = (low, high);
        return (low, high);
    }

    // hundred_times_average_damage_per_main_hand_hit (0x14275b560): the middle of the range, the critical hits' share more of it, and
    // the misses.
    internal static int AverageHit((int Minimum, int Maximum) range, (int Permyriad, int Bonus) critical, int hitPercent) =>
        (int)Math.Round((range.Minimum + range.Maximum) * 50.0 * (1 + critical.Permyriad / 10000.0 * critical.Bonus / 100.0) * hitPercent / 100.0, MidpointRounding.AwayFromZero);

    // The skill's critical chance (permyriad) and bonus as PlayerAttackCriticalChance and PlayerAttackCriticalBonus have them, without
    // what one use has consumed.
    private (int Permyriad, int Bonus) PanelCritical(uint skillId, SkillModifiers modifiers, double at, bool offHand)
    {
        var table = WithSupportCriticals(AttackOffence(skillId, at, offHand, draw: false), modifiers);
        int chance = NeverCritical(modifiers) ? 0
            : (int)Math.Round(Math.Clamp(table["main_hand_critical_strike_chance"] * modifiers.CriticalChanceMore, 0, 10000), MidpointRounding.AwayFromZero);
        return (chance, table["main_hand_critical_hit_damage_bonus"]);
    }
}
