using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Armour break on monsters: a hit of a skill with <c>apply_X_armour_break_on_hit</c> (Armour Breaker, Resonating Shield)
/// lowers the monster's armour by that amount; at 0 it is Fully Broken for a time, then whole again.
/// <list type="bullet">
/// <item>The amount: X × (100 + armour_break_amount_+%) % × (100 + the supports' and Armour Breaker's own "more") %, cut to
/// whole points (client 0x1427fd3a7 to 0x1427fd505, 0x1427fd040, 0x1427fd140; build 27491293).</item>
/// <item>"Players Break 3 times Armour against Normal Monsters and 2 times Armour against Magic Monsters", and 15 s and 25 %
/// increased Physical damage from hits: KeywordPopups ArmourBreak, GameConstants BaseBrokenArmourDurationMs.</item>
/// </list>
/// A partial break has no time of its own in the data and stays. Below 0: <see cref="OverbreakStat"/>. Not done: break from
/// ignite. Sundered Armour: InstanceSessionPoe2.UniqueArmourAttacks.cs. A poison's is Corrosion's (SpellDotTick).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>GameConstants BaseBrokenArmourDurationMs (row 177), in seconds.</summary>
    public const double FullyBrokenSeconds = 15;

    /// <summary>The same text: "Fully Broken for 15 seconds, or 4 seconds for players".</summary>
    public const double PlayerFullyBrokenSeconds = 4;

    /// <summary>What a fully broken armour adds to the physical damage of hits (percent).</summary>
    public const int FullyBrokenPhysicalTaken = 25;

    // With "{0}% increased effect of Fully Broken Armour" (no calculator reads it; the debuff's value takes it, as other debuffs' do: inferred).
    private double BrokenArmourTaken() => FullyBrokenPhysicalTaken
        * (Poe2PassiveStats.Enabled ? Math.Max(0, 1 + PassiveStatBag().GetValueOrDefault("broken_armour_and_sundered_armour_debuff_effect_+%") / 100.0) : 1);

    // How long a fully broken armour and a sundered one last.
    private double BrokenArmourSeconds() => FullyBrokenSeconds * (Poe2PassiveStats.Enabled ? Math.Max(0, 1 + PassiveStatBag().GetValueOrDefault("armour_break_and_sundered_armour_duration_+%") / 100.0) : 1);

    const string ArmourBreakBuff = "armour_break_tracker", FullyBrokenBuff = "broken_armour_debuff";

    // The armour broken off each monster, and until when it is fully broken.
    private readonly Dictionary<int, int> _armourBroken = [];
    private readonly Dictionary<int, double> _armourFullyBrokenUntil = [];

    /// <summary>Whether the monster's armour is fully broken.</summary>
    public bool MonsterArmourFullyBroken(int i, double now) => _armourFullyBrokenUntil.TryGetValue(i, out double until) && now < until;

    /// <summary>Whether a monster's armour has its type's share and armour and evasion their modifiers' (env
    /// Game_POE2_MONSTER_TYPE_ARMOUR=0: DefaultMonsterStats' plain armour, and evasion by the type alone).</summary>
    public bool MonsterTypeArmour { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_TYPE_ARMOUR") != "0";

    // The client adds the modifiers' share to the type's own before its formula (0x14282b440: monster_base_str_ratio 0x60e1 +
    // monster_additional_strength_ratio_%_for_armour 0x4cc0; evasion 0x14282b0f0 with the dexterity ones).
    private int BaseArmour(int i) => _monsters[i].LevelStats is not { } level ? 0
        : MonsterTypeArmour && _monsters[i].Variety?.ArmourRatio is { } ratio
            ? World.Poe2Monsters.Armour(ratio + ModAndAuraStat(i, "monster_additional_strength_ratio_%_for_armour"), level.Level)
            : level.Armour;

    /// <summary>Imploding Impacts, "You can Break Enemy Armour to below 0". "Enemies with Armour Broken below 0 have negative Armour. This
    /// means they take more Physical damage from Hits. Armour broken below 0 is capped by the enemy's base Armour" (KeywordPopups
    /// ArmourOverbreak). Inferred: a break past 0 does not start the 15 s anew, and it ends with them. The client's own debuff for it
    /// (armour_overbroken) is not sent.</summary>
    public const string OverbreakStat = "warbringer_overbreak_armour";

    // How far below 0 each fully broken armour is.
    private readonly Dictionary<int, int> _armourOverbroken = [];

    /// <summary>The monster's armour less what is broken off; negative where it is broken below 0.</summary>
    public int MonsterArmour(int i, double now)
    {
        int armour = BaseArmour(i);
        if (_armourFullyBrokenUntil.TryGetValue(i, out double until))
        {
            if (now < until) return -Math.Min(armour, _armourOverbroken.GetValueOrDefault(i));
            _armourFullyBrokenUntil.Remove(i);      // whole again
            _armourBroken.Remove(i);
            _armourOverbroken.Remove(i);
        }
        return Math.Max(0, armour - _armourBroken.GetValueOrDefault(i));
    }

    // The armour the player's hits meet: less what curses take, which take none below 0 (inferred).
    private int ArmourAgainstHits(int i, double now) => MonsterArmour(i, now) is var armour && armour <= 0 ? armour : Math.Max(0, armour - CursedArmour(i, now));

    /// <summary>What a hit breaks (the client's calculation), before the monster's rarity.</summary>
    public static int ArmourBreakAmount(int x, int increase, params int[] more)
    {
        float product = 100;
        foreach (int m in more) product *= Math.Max(0, 100 + m) / 100f;
        int final = (int)(product - 100);
        return (int)(x * (Math.Max(0, 100 + increase) / 100f) * (Math.Max(0, 100 + final) / 100f));
    }

    // Brittle Armour: the monsters whose armour a supported skill broke fully (cold hits deal more too), and what physical hits break
    // of the armour of those it froze.
    private readonly HashSet<int> _brittle = [];
    private readonly Dictionary<int, int> _brittleFreeze = [];

    private double BrokenArmourColdTaken(int i, double now) => _brittle.Contains(i) && MonsterArmourFullyBroken(i, now) ? BrokenArmourTaken() : 0;

    // Breachlord's Rift: the lightning part too.
    private readonly HashSet<int> _brittleToLightning = [];

    private double BrokenArmourLightningTaken(int i, double now) => _brittleToLightning.Contains(i) && MonsterArmourFullyBroken(i, now) ? BrokenArmourTaken() : 0;

    private IEnumerable<byte[]> BreakFrozen(uint skillId, int i, double physical, double now) =>
        MonsterAlive(i) && IsMonsterFrozen(i, now) && _brittleFreeze.GetValueOrDefault(i) is > 0 and var share
            ? BreakArmour(skillId, i, (int)(physical * share / 100), now) : [];

    static int ArmourBreakOf(MonsterRarity rarity) => rarity switch { MonsterRarity.Normal => 3, MonsterRarity.Magic => 2, _ => 1 };

    // A landed hit of the skill on the live monster.
    internal IEnumerable<byte[]> BreakArmour(uint skillId, int i, double now, int weapon = 0) =>
        BreakArmour(skillId, i, SkillStatBag(skillId).GetValueOrDefault("apply_X_armour_break_on_hit") + weapon, now);

    // The player's increases of what a hit breaks; "Critical Hits Break" and "on targets with Ailments" in the one sum (inferred: read by no calculator).
    private int ArmourBreakIncrease(int i, double now)
    {
        var stats = PassiveStatBag();
        int all = stats.GetValueOrDefault("armour_break_amount_+%");
        if (!Poe2PassiveStats.Enabled) return all;
        if (LastAttackCritical) all += stats.GetValueOrDefault("armour_break_+%_on_critical_strikes");
        uint id = MonsterId(i);
        if (ElementalAilmentsOn(i, now) > 0 || HasBuff(id, "bleeding", now) || Poisoned(id, now)) all += stats.GetValueOrDefault("armour_break_amount_+%_vs_enemies_affected_by_ailments");
        return all;
    }

    // "Shield Skills fully Break Armour when they Heavy Stun targets", "Break {0}% of Armour on Heavy Stunning an Enemy": of all its
    // armour, which nothing increases (ours).
    private IEnumerable<byte[]> HeavyStunBreaksArmour(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled) return [];
        var s = PassiveStatBag();
        uint skill = _lastHitSkill.GetValueOrDefault(i);
        int left = MonsterArmour(i, now), broken = (int)((left + _armourBroken.GetValueOrDefault(i)) * S(s, "armour_break_%_of_armour_on_heavy_stunning") / 100.0);
        if (left > 0 && (broken >= left || S(s, "fully_break_enemies_armour_on_heavy_stun_with_shield_skills") != 0 && GemOf(skill)?.Gem.Is("ShieldSkill") == true))
            return BreakArmour(skill, i, left, now, fully: true);
        if (broken <= 0 || left <= 0) return [];
        _armourBroken[i] = _armourBroken.GetValueOrDefault(i) + broken;
        return ApplyBuff(MonsterId(i), ArmourBreakBuff, double.PositiveInfinity, now, skill, values: [_armourBroken[i]]);
    }

    // Warbringer's Anvil's Weight, "Break Armour equal to {0}% of Hit Damage dealt".
    private IEnumerable<byte[]> AnvilsWeight(uint skillId, int i, double dealt, double now) =>
        MonsterTargetable(i, now) && PassiveStatBag().GetValueOrDefault("armour_break_damage_%_dealt_as_armour_break") is > 0 and var share
            ? BreakArmour(skillId, i, (int)(dealt * share / 100), now) : [];

    // "Break Armour equal to {0}% of Physical Damage dealt" of the player's items and nodes.
    private IEnumerable<byte[]> BreakByDamage(uint skillId, int i, double physical, double now) =>
        Poe2PassiveStats.Enabled && physical > 0 && S(PassiveStatBag(), "armour_break_physical_damage_%_dealt_as_armour_break") is > 0 and var share
            ? BreakArmour(skillId, i, (int)(physical * share / 100), now) : [];

    // `x` armour of the skill's broken off the monster; all of it with `fully`. A minion's hit has none of the player's own increases.
    internal IEnumerable<byte[]> BreakArmour(uint skillId, int i, int x, double now, bool fully = false) => BreakArmourBy(skillId, i, x, now, fully, minion: false);

    private IEnumerable<byte[]> BreakArmourBy(uint skillId, int i, int x, double now, bool fully, bool minion)
    {
        var skill = SkillStatBag(skillId);
        int armour = MonsterArmour(i, now);
        bool below = !minion && Poe2PassiveStats.Enabled && PassiveStatBag().GetValueOrDefault(OverbreakStat) != 0;
        if (x <= 0 || armour <= 0 && !(below && MonsterArmourFullyBroken(i, now)) || MonsterSundered(i, now)) yield break;   // "cannot get their Armour Broken further"
        int S(string id) => skill.GetValueOrDefault(id);
        if (GemModifiers(skillId).Stat("cannot_break_armour") != 0) yield break;   // Exploit Weakness; a part's own flag (Sunder) is the caller's to ask
        int amount = ArmourBreakOf(_monsters[i].Object.Rarity) * ArmourBreakAmount(x,
            S("armour_break_amount_+%") + (minion ? 0 : ArmourBreakIncrease(i, now)),
            S("support_increased_armour_break_armour_break_amount_+%_final"), S("armour_breaker_armour_break_amount_+%_final"));
        amount = (int)(amount * (1 + MarkedStat(i, "marked_enemy_armour_break_taken_+%", now) / 100.0));      // Mark for Death
        if (fully) amount = armour;
        if (amount <= 0) yield break;
        if (armour <= 0)        // fully broken already: only further below 0
        {
            _armourOverbroken[i] = Math.Min(BaseArmour(i), amount - armour);
            yield break;
        }
        _armourBroken[i] = _armourBroken.GetValueOrDefault(i) + Math.Min(amount, armour);
        if (amount < armour)
        {
            foreach (var m in ApplyBuff(MonsterId(i), ArmourBreakBuff, double.PositiveInfinity, now, skillId, values: [_armourBroken[i]])) yield return m;
            yield break;
        }
        double seconds = BrokenArmourSeconds();
        _armourFullyBrokenUntil[i] = now + seconds;
        if (below) _armourOverbroken[i] = Math.Min(BaseArmour(i), amount - armour); else _armourOverbroken.Remove(i);
        bool rift = skillId != 0 && GemModifiers(skillId).Stat("fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_cold_and_lightning_damage") != 0;
        if (rift || S("fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_cold_damage") != 0) _brittle.Add(i); else _brittle.Remove(i);
        if (rift) _brittleToLightning.Add(i); else _brittleToLightning.Remove(i);
        foreach (var m in RemoveBuff(MonsterId(i), ArmourBreakBuff)) yield return m;
        foreach (var m in ApplyBuff(MonsterId(i), FullyBrokenBuff, seconds, now, skillId)) yield return m;
        if (Poe2PassiveStats.Enabled && PassiveStatBag().GetValueOrDefault("maim_enemy_on_full_armour_break") != 0) foreach (var m in MaimFor(i, skillId, MaimSeconds, now)) yield return m;
        foreach (var m in OnMonsterArmourBroken(i, now)) yield return m;
        // Break Posture.
        if (skillId != 0 && GemModifiers(skillId) is var by && by.Stat("support_apply_daze_on_armour_break") != 0)
            foreach (var m in DazeMonster(i, now, skillId, by.Stat("support_daze_break_duration_ms") / 1000.0)) yield return m;
        foreach (var m in Demolish(skillId, i, now)) yield return m;
        foreach (var m in ScavengePlating(i, now)) yield return m;
        foreach (var m in ArmourExplosion(skillId, i, now)) yield return m;
    }
}
