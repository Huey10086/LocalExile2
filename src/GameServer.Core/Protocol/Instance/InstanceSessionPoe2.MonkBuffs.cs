using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Monk's two buffs for quarterstaff attacks and the Duelist's for sword attacks (gems.json, the skills' texts and KeywordPopups, build 27491293):
/// <list type="bullet">
/// <item>Charged Staff: at its contact it consumes all Power Charges. Each is a stack of the buff charged_staff_stack and
/// charged_staff_buff_duration_per_stack_ms more time (0x14282f7e0); each stack adds lightning damage to attacks with
/// quarterstaves. While it lasts a quarterstaff attack also sets off ChargedStaffShockwavePlayer, but not a skill with
/// active_skill_is_ignored_by_charged_staff. The wave is a band from the player to its radius, not a cone: its width is
/// floor(|sin 45°| · 160 / 10.87) + charged_staff_bonus_width cells, at least 4 (0x141e32bc0, the shape's plain kind,
/// 0x141db6f50), and it takes a third of a second.</item>
/// <item>Slicing Winds: the same with all Frenzy Charges, a sword in hand, physical damage and a wave of its own width (its
/// settings file: 275 for 160). Its action (vtable 0x143903820) has Charged Staff's functions for the wave, but its start. While the
/// buff lasts each hit of a sword attack applies the gem's Wind Blades; the wave applies those of its own stat only (inferred: both
/// carry apply_x_wind_blade_stacks_on_hit).</item>
/// <item>Mantra of Destruction: with its Combo, which only strikes with a quarterstaff build, the next melee quarterstaff
/// attack is empowered and gains chaos damage (0x141e413c0: skills with skill_is_quarterstaff_skill, without
/// active_skill_is_ignored_by_mantra_of_destruction). Each enemy it kills gives a Purple Flame of Chayula.</item>
/// </list>
/// Inferred: that a use during the buff adds its stacks and time to what is left, that one attack makes one wave at its first
/// contact, that the empowerment waits for the attack without an end (the data has none), and that a new Purple Flame renews
/// the others.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ChargedStaffKey = "charged_staff", MantraKey = "mantra_of_destruction", StaffBuff = "charged_staff_stack", MantraBuff = "mantra_of_destruction",
        StaffWave = "ChargedStaffShockwavePlayer";


    /// <summary>How long the wave takes (the duration at its action's +0x518, 0x3ea8f5c3).</summary>
    public const double StaffWaveSeconds = 0.33;

    // A buff that charges a kind of weapon: what it takes, what a stack gives, and the wave of an attack with such a weapon. WaveWidth:
    // wave_width of the wave's settings.
    private sealed record WeaponBuff(string Key, string Buff, string Wave, ChargeTypePoe2 Takes, int[] Weapons, double WaveWidth, string Duration, string Minimum, string Maximum);

    private static readonly WeaponBuff StaffCharging = new(ChargedStaffKey, StaffBuff, StaffWave, ChargeTypePoe2.Power, [QuarterstaffClass], 160,
        "charged_staff_buff_duration_per_stack_ms", "charged_staff_attack_minimum_added_lightning_damage_per_stack", "charged_staff_attack_maximum_added_lightning_damage_per_stack");
    private static readonly WeaponBuff SwordCharging = new("slicing_winds", "charged_sword", "SlicingWindsShockwavePlayer", ChargeTypePoe2.Frenzy, [3, 8], 275,
        "charged_sword_buff_duration_per_stack_ms", "skill_charged_sword_buff_minimum_physical_damage", "skill_charged_sword_buff_maximum_physical_damage");

    static void RegisterMonkBuffs(SkillRegistryPoe2 registry)
    {
        registry.Add(ChargedStaffKey, new SkillBehaviourPoe2((s, cast) => s.ChargeWeapon(StaffCharging, cast)));
        registry.Add(SwordCharging.Key, new SkillBehaviourPoe2((s, cast) => s.ChargeWeapon(SwordCharging, cast)) { WhileMoving = true });
        registry.Add(ShockAndAweKey, new SkillBehaviourPoe2((s, cast) => s.ShockAndAwe(cast)) { WhileMoving = true });
        registry.Add(EclipseKey, new SkillBehaviourPoe2((s, cast) => s.BeginEclipse(cast)) { WhileMoving = true });
        registry.Add(CalamityKey, new SkillBehaviourPoe2((s, cast) => s.RaiseCalamity(cast)) { WhileMoving = true });
        registry.Add(MantraKey, new SkillBehaviourPoe2((s, cast) => s.ChantMantra(cast)) { WhileMoving = true });
    }

    // What the client's own checks refuse, before anything is paid: the weapon and the Combo (the charges: ChargesRefused).
    private bool MonkBuffRefused(string key, SkillCastPoe2 cast, double now)
    {
        if (key is not (ChargedStaffKey or MantraKey or ShockAndAweKey) && key != SwordCharging.Key) return false;
        return cast.Gem is not { } gem || !AttacksPoe2.WeaponAllows(gem, WieldedClass())
            || Combo(cast.SkillId, now) < ComboNeeded(cast.SkillId);
    }

    private double CastContact(SkillCastPoe2 cast) => cast.Start + PlayerContact(cast.Gem?.Effect.Id, cast.SkillId, cast.Seconds, ContactPoint);

    // ---- Charged Staff and Slicing Winds ----

    private sealed record StaffCharge(uint Skill, int Stacks, double Until, int Minimum, int Maximum, int Blades);

    private readonly Dictionary<WeaponBuff, StaffCharge> _weaponCharges = [];

    /// <summary>The stacks of Charged Staff, and when they go.</summary>
    public (int Stacks, double Until) ChargedStaff(double now) => ChargedWeapon(StaffCharging, now);

    /// <summary>The stacks of Slicing Winds, and when they go.</summary>
    public (int Stacks, double Until) ChargedSword(double now) => ChargedWeapon(SwordCharging, now);

    private (int Stacks, double Until) ChargedWeapon(WeaponBuff buff, double now) => _weaponCharges.TryGetValue(buff, out var c) && now < c.Until ? (c.Stacks, c.Until) : default;

    private IEnumerable<byte[]> ChargeWeapon(WeaponBuff buff, SkillCastPoe2 cast)
    {
        Schedule(CastContact(cast), t =>
        {
            if (cast.Gem is not { } gem) return [];
            var m = GemModifiers(cast.SkillId);
            List<byte[]> sent = [.. ConsumeCharges(buff.Takes, int.MaxValue, t, out int taken, m.Stat(KeepsCharges))];
            if (taken == 0) return sent;
            // "Added ... damage per Power Charge Consumed, up to your maximum Power Charges"; the time has no such end.
            var (stacks, until) = ChargedWeapon(buff, t);
            double seconds = gem.Effect.Stat(cast.Combat, 0, buff.Duration) / 1000.0 * taken * StaffDuration(gem, cast, m);
            var charge = _weaponCharges[buff] = new(cast.SkillId, Math.Min(stacks + taken, Math.Max(stacks, _charges.Maximum(buff.Takes))), Math.Max(t, until) + seconds,
                gem.Effect.Stat(cast.Combat, 0, buff.Minimum), gem.Effect.Stat(cast.Combat, 0, buff.Maximum),
                gem.Effect.Stat(cast.Combat, 0, "apply_x_wind_blade_stacks_on_hit"));
            sent.AddRange(ApplyBuff(PlayerId, buff.Buff, charge.Until - t, t, cast.SkillId, charge.Stacks));
            return sent;
        }, cancellable: true);
        return [];
    }

    // The increases to its duration: the gem's own quality among them.
    private static double StaffDuration(Poe2Gems.Gem gem, SkillCastPoe2 cast, SkillModifiers m) =>
        Math.Max(0, 1 + (m.DurationIncrease + gem.Effect.Stat(cast.Combat, 0, "skill_effect_duration_+%")) / 100.0) * m.DurationMore;

    // What the stacks add to an attack with a quarterstaff in hand.
    private (int Minimum, int Maximum) StaffLightning(double now) => ChargedDamage(StaffCharging, now);

    // And to one with a sword.
    private (int Minimum, int Maximum) SwordPhysical(double now) => ChargedDamage(SwordCharging, now);

    private (int Minimum, int Maximum) ChargedDamage(WeaponBuff buff, double now) =>
        _weaponCharges.TryGetValue(buff, out var c) && now < c.Until && buff.Weapons.Contains(WieldedClass()) ? (c.Stacks * c.Minimum, c.Stacks * c.Maximum) : default;

    // The Wind Blades Slicing Winds puts on a hit of a sword attack.
    private int SwordBlades(uint skill, AttackUse? use, double now) =>
        _weaponCharges.TryGetValue(SwordCharging, out var c) && now < c.Until && (use is not null || skill == Poe2StartingSkills.WeaponAttackId)
            && use?.Gem.Effect.Id != SwordCharging.Wave && AttackWith(SwordCharging, use?.Gem) ? c.Blades : 0;

    private const int QuarterstaffClass = 16;   // WieldableClasses

    // Whether an attack is one with the quarterstaff: a gem that takes it, or the weapon's own.
    private bool QuarterstaffAttack(Poe2Gems.Gem? gem) => AttackWith(StaffCharging, gem);

    private bool AttackWith(WeaponBuff buff, Poe2Gems.Gem? gem) => buff.Weapons.Contains(WieldedClass())
        && (gem is null || gem.Effect.Is("Attack") && gem.Weapons is { Count: > 0 } takes && takes.All(buff.Weapons.Contains));

    private static bool Ignores(Poe2Gems.Gem? gem, string buff) => gem?.Effect.Flag(0, "active_skill_is_ignored_by_" + buff) == true;

    // An attack that starts: its wave goes with the first contact, towards the aim.
    private void ReadyStaffWave(Poe2Gems.Gem? gem, (int X, int Y) aim, double contact)
    {
        foreach (var buff in _weaponCharges.Keys)
            if (AttackWith(buff, gem) && !Ignores(gem, buff.Key)) Schedule(contact, t => ReleaseStaffWave(buff, aim, t), cancellable: true);
    }

    private IEnumerable<byte[]> ReleaseStaffWave(WeaponBuff buff, (int X, int Y) aim, double now)
    {
        if (!_weaponCharges.TryGetValue(buff, out var staff) || now >= staff.Until || _gemTable.Triggered(buff.Wave) is not { } gem
            || !AttacksPoe2.WeaponAllows(gem, WieldedClass()) || TriggeredUse(staff.Skill, gem, now) is not { } use) yield break;
        var from = Walk.Cell(now);
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        var (ux, uy) = length == 0 ? (0.0, 1.0) : (aim.X / length, aim.Y / length);
        double reach = SetRadius(use, 0), half = StaffWaveWidth(use, buff.WaveWidth) / 2.0;
        (int X, int Y) end = (from.X + (int)Math.Round(ux * reach), from.Y + (int)Math.Round(uy * reach));
        foreach (var m in ShowStaffWave(buff, staff.Skill, gem, use, from, end)) yield return m;
        bool counted = false;
        // Each enemy when the wave gets to it: the client's easing out by the second power (the shape's kind 1, 0x141db617f).
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var cell = MonsterCell(i, now);
            double size = MonsterBody(i).TargetingSize, dx = cell.X - from.X, dy = cell.Y - from.Y;
            double along = dx * ux + dy * uy, aside = Math.Abs(dx * uy - dy * ux);
            if (along < -size || along > reach + size || aside > half + size) continue;
            double share = reach <= 0 ? 0 : Math.Clamp((along - size) / reach, 0, 1);
            int struck = i;
            Schedule(now + StaffWaveSeconds * (1 - Math.Sqrt(1 - share)), t =>
            {
                var (min, max) = use.Damage(0);
                var sent = HitMonster(struck, min, max, use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0, from, melee: false, t, use, 0).ToList();
                if (sent.Count > 0 && !counted) sent.AddRange(ComboOfAnyHit(use, now, t));
                counted |= sent.Count > 0;
                return sent;
            });
        }
    }

    /// <summary>The wave's width in cells: 0x141e32bc0.</summary>
    private static int StaffWaveWidth(AttackUse use, double width) =>
        Math.Max(4, (int)(Math.Abs(Math.Sin(use.Value(0, "charged_staff_cone_angle") * Math.PI / 180)) * width / UnitsPerCell) + use.Value(0, "charged_staff_bonus_width"));

    private const int OnTheGround = 0x7fffffff;
    private readonly Dictionary<uint, (uint Id, uint Row, int Radius)> _staffWaveShown = [];   // by the skill

    // The action's data (0x141e32af0): the cell it starts at, the ground's height there, the angle, and the cell its line of
    // sight starts at. The height goes to the wave's object as it is (0x141e327a7, Positioned +0x448), and there 0x7fffffff means on the
    // ground (0x1420fdb0a). Seen in the real client with Charged Staff; Slicing Winds' waits for the lab.
    private IEnumerable<byte[]> ShowStaffWave(WeaponBuff buff, uint skill, Poe2Gems.Gem gem, AttackUse use, (int X, int Y) from, (int X, int Y) end)
    {
        if (buff == SwordCharging && !Untried.Contains(SwordWaveShown) || FurtherRecord(skill, gem) is not var (record, radius)) yield break;
        if (_staffWaveShown.GetValueOrDefault(skill) != (record.Id, record.EffectsPerLevelRow, radius))
        {
            _staffWaveShown[skill] = (record.Id, record.EffectsPerLevelRow, radius);
            yield return SkillsUpdate([record]);
        }
        yield return InstanceSkillsPoe2.TriggeredAction(PlayerId, record.Id, NextActionSequence(PlayerId), end.X, end.Y, TriggeredPartFlags,
            data: [from.X, from.Y, OnTheGround, use.Value(0, "charged_staff_cone_angle"), from.X, from.Y]);
    }

    // ---- Mantra of Destruction ----

    internal sealed record Mantra(uint Skill, int Chaos, int FlameGain, double FlameSeconds, int Attacks);

    private Mantra? _mantra;      // the one that waits for its attack

    /// <summary>Whether the next quarterstaff attack is empowered by the Mantra.</summary>
    public bool MantraReady => _mantra is not null;

    /// <summary>Whether the Combo that Mantra of Destruction takes counts as expended (Ailith's Chimes; <c>Game_POE2_MANTRA_COMBO=0</c>: it is only gone).</summary>
    public static bool MantraCombo { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MANTRA_COMBO") != "0";

    private IEnumerable<byte[]> ChantMantra(SkillCastPoe2 cast)
    {
        if (MantraCombo) ExpendCombo(cast.SkillId, cast.Now);
        else LoseCombo(cast.SkillId);
        Schedule(CastContact(cast), t =>
        {
            if (cast.Gem is not { } gem) return [];
            int Of(string stat) => gem.Effect.Stat(cast.Combat, 0, stat);
            // virtual_base_number_of_empowers_given_by_this_skill adds the supports' (Poe2SkillRecordStats.Final).
            int attacks = Of("skill_empowers_next_x_melee_attacks") + GemModifiers(cast.SkillId).Stat("support_empowers_x_additional_other_skills");
            if (attacks <= 0) return [];
            _mantra = new(cast.SkillId, Of("mantra_of_destruction_grant_all_damage_%_to_gain_as_chaos_with_attacks"), Of("mantra_of_destruction_purple_flame_all_damage_%_gained_as_chaos"),
                Of("base_secondary_skill_effect_duration") / 1000.0 * GemModifiers(cast.SkillId).DurationMultiplier, attacks);
            return ApplyBuff(PlayerId, MantraBuff, double.PositiveInfinity, t, cast.SkillId);
        }, cancellable: true);
        return [];
    }

    // An attack begins: the Mantra goes to the first melee one with the quarterstaff.
    private Mantra? TakeMantra(Poe2Gems.Gem gem)
    {
        if (_mantra is not { } mantra || !IsMelee(gem) || !QuarterstaffAttack(gem) || Ignores(gem, MantraKey)) return null;
        _mantra = mantra.Attacks > 1 ? mantra with { Attacks = mantra.Attacks - 1 } : null;
        if (_mantra is null) _stormMessages.AddRange(RemoveBuff(PlayerId, MantraBuff));
        return mantra;
    }

    // The empowered attack killed.
    private IEnumerable<byte[]> FlameOnKill(AttackUse use, double now)
    {
        return use.Mantra is { } mantra ? AddPurpleFlame(mantra.FlameGain, mantra.FlameSeconds, mantra.Skill, now) : [];
    }
}
