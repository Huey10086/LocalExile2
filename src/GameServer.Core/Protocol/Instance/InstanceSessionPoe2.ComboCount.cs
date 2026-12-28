using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Combo as the client counts it (build 27491293). The player object's component 0x14a6 holds a counter for every skill whose record has
/// virtual_skill_is_combo_stacking (0x1423db5e0, 0x1423db970) and counts itself, no message brings the number: a hit adds one per
/// action and strike (0x1423db3c0), the skill's use takes all (0x141d78690), and combo_stacks_decay_delay_ms after the last one they
/// are gone (0x1423db290). It reads what it needs from the records: <see cref="ComboStats"/>.
/// With virtual_skill_required_number_of_combo_stacks the client also refuses the use itself until it has them (0x141c1a7e0), so its
/// count and the server's must be the same: hence the shared roll.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the skills' records carry what the client counts Combo by: on unless <c>Game_POE2_COMBO_COUNT=0</c>. On
    /// 2026-12-27 the lab saw it stay at 0; repaired since, not seen again. A count that falls behind would keep the player from the skill.</summary>
    public static bool ComboCountEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COMBO_COUNT") != "0";

    /// <summary>virtual_skill_required_number_of_combo_stacks, combo_stacks_decay_delay_ms, virtual_skill_is_combo_stacking,
    /// number_of_tempest_bells_allowed, difficulty_of_meeting_conditional_requirement_+% and the player's number_of_active_tempest_bells.</summary>
    public static uint ComboNeededStat => Poe2Build.Stat(0x4aec);
    public static uint ComboDecayStat => Poe2Build.Stat(0x4aee);
    public static uint ComboStackingStat => Poe2Build.Stat(0x4e4e);
    public static uint BellsAllowedStat => Poe2Build.Stat(0x47e3);
    public static uint ComboHarderStat => Poe2Build.Stat(0x5208);
    public static uint ActiveBellsStat => Poe2Build.Stat(0x47e4);

    // What the striking action adds, asked of it by 0x1423db3c0 and 0x1423dc1f0.
    private static readonly (string Name, uint Key)[] ComboGainStats =
        [("additional_combo_gain_chance_%", Poe2Build.Stat(0x4e49)), ("additional_combo_gain_on_hit", Poe2Build.Stat(0x578a)), ("can_gain_combo_from_any_attack_hit", Poe2Build.Stat(0x578c)), ("share_combo_across_weapon_sets_and_weapon_types", Poe2Build.Stat(0x578d))];

    /// <summary>
    /// The stats of a skill's record that the client counts Combo by, none while <see cref="ComboCountEnabled"/> is off. For a skill that
    /// waits for Combo: how much (0x1427c0910), that it counts (0x1427c09d0), how long it lasts, and the bells it may have, with which
    /// standing it counts none (0x1423dc180). For an attack: what it gains beyond the one.
    /// </summary>
    /// <param name="own">The main set's stats at the gem's level.</param>
    /// <param name="supports">The supports' sum of a stat.</param>
    public static IReadOnlyList<(uint Key, int Value)> ComboStats(Poe2Gems.Effect effect, Func<string, int> own, Func<string, int> supports, SkillModifiers modifiers, IReadOnlyDictionary<string, int>? player)
    {
        if (!Poe2Build.Is100 || !ComboCountEnabled) return [];
        var stats = new List<(uint, int)>();
        if (Math.Max(0, own(NeedsCombo) + supports("support_combo_finisher_required_number_of_combo_stacks")) is > 0 and var needed)
        {
            stats.AddRange([(ComboNeededStat, needed), (ComboStackingStat, 1), (ComboDecayStat, ComboDecayMs(modifiers, player))]);
            if (supports("difficulty_of_meeting_conditional_requirement_+%") is not 0 and var harder) stats.Add((ComboHarderStat, harder));
            if (own("base_number_of_tempest_bells_allowed") + (player?.GetValueOrDefault("bell_limit_+") ?? 0) is > 0 and var bells) stats.Add((BellsAllowedStat, bells));
        }
        if (effect.Is("Attack"))
            stats.AddRange(ComboGainStats.Select(s => (s.Key, supports(s.Name) + (player?.GetValueOrDefault(s.Name) ?? 0))).Where(s => s.Item2 != 0));
        return stats;
    }

    /// <summary>combo_stacks_decay_delay_ms (0x1427c0570): the constant's delay, longer with the skill's duration and shorter with
    /// combo_falloff_speed_+%, which are one sum, then the multipliers of the duration.</summary>
    public static int ComboDecayMs(SkillModifiers modifiers, IReadOnlyDictionary<string, int>? player)
    {
        double falloff = modifiers.Stat("combo_falloff_speed_+%") + (player?.GetValueOrDefault("combo_falloff_speed_+%") ?? 0);
        return (int)(ComboSeconds * 1000 * Math.Max(0, 1 + (modifiers.DurationIncrease - falloff) / 100.0) * Math.Max(0, modifiers.DurationMore) + 0.5);
    }

    /// <summary>The client's roll of additional_combo_gain_chance_% (0x1423db4f1: 0..99 below the chance), one for the whole action.
    /// That an action of the player's own has clone 0 is inferred.</summary>
    public static bool ComboChance(int chance, ushort sequence, uint player) =>
        chance > 0 && chance > new Poe2TinyMt(sequence, 0, player, 0, 0, 0, 0, 0).Range(0, 99);

    // The skills whose new record waits, because the client counts Combo for them.
    private readonly HashSet<uint> _comboRecordsWait = [];

    // A record sent again is a new skill to the client, and its counter begins at 0 with it (0x1423db970). Tailwind alone changes every
    // record with each use, so the count never got off 0 (seen on 2026-12-27). What changes on a skill that has Combo waits until
    // the Combo is gone: until then the client's tooltip and speed of that skill are the old ones, the server's hits are not.
    private List<GrantedSkillPoe2> KeepCountedCombo(List<GrantedSkillPoe2> changed, IReadOnlyList<GrantedSkillPoe2> all)
    {
        if (!ComboCountEnabled) return changed;
        _comboRecordsWait.UnionWith(changed.Select(s => s.Id).Where(HasComboNow));
        if (_comboRecordsWait.Count == 0) return changed;
        var send = all.Where(s => !HasComboNow(s.Id) && (_comboRecordsWait.Contains(s.Id) || changed.Any(c => c.Id == s.Id))).ToList();
        _comboRecordsWait.RemoveWhere(id => !HasComboNow(id));
        return send;
    }

    private bool HasComboNow(uint skillId) => Combo(skillId, observationTime) > 0;

    private void ComboRecordsTick()
    {
        if (_comboRecordsWait.Count > 0 && !_comboRecordsWait.All(HasComboNow)) _stormMessages.AddRange(PassiveSkillRecordsChanged());
    }

    // A bell's skill gains none while as many of its bells stand as it may have (0x1423dc180).
    private bool BellsStandInTheWay(uint skillId) => GemOf(skillId) is { Gem.Effect: { Id: "TempestBellPlayer" } effect } bell
        && ActiveBells >= Math.Max(1, effect.Stat(bell.Gem.At(bell.Level)?.Combat, 0, "base_number_of_tempest_bells_allowed") + BagStat("bell_limit_+"));

    private int ActiveBells => _standing.Count(o => o is { Bell: true, Spectral: false });

    private int _bellsTold;

    // The client asks the player's stats how many stand.
    private void TellActiveBells()
    {
        int bells = ActiveBells;
        if (!ComboCountEnabled || bells == _bellsTold) return;
        _bellsTold = bells;
        _stormMessages.AddRange(InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(ActiveBellsStat, bells)]));
    }
}
