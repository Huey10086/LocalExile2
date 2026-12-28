using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Cadigan's Masterwork (the Infiltrator's 54955): "You are accompanied by a Masterwork Verisium Sentry that grants you random Runic
/// Modifiers. The Modifiers granted change randomly between areas." The modifiers are the players' Mods of Expedition2Runes (its column 9;
/// the runes without one are not among them), one, two or three of them by the gem level's ascendancy_cadigans_masterwork_chance_%_for_….
/// Inferred: each as likely as the others (no table has a weight), none twice, and that turning the skill off and on in one area brings the
/// same ones back.
/// The Sentry is the orb of the buff's look (BuffVisuals 3239, BuffVisualOrbs 385), so the buff brings it and the icon; its own monster
/// (SentinelPlayerSummoned) has no skill. The real client showed both on 2026-12-27; Game_POE2_MASTERWORK_BUFF=0 leaves the buff out (see ShowMasterwork).
/// The rules of the other modifiers stand where their stats are read: a rare monster's (GainModsOfRare), the item rarity (Poe2ItemFind), the
/// weaker Slows (PlayerSlowPotency), the poison and the ignites of all damage. Nothing leeches from the player on this server, so that it
/// cannot be is without effect.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string MasterworkEffect = "CadigansMasterworkPlayer";

    /// <summary>Rolls Cadigan's Masterwork.</summary>
    public Random RuneRandom { get; set; } = World.ServerRandom.Create();

    // Expedition2Runes 27491293: the rune, and the stats of its player's mod (Mods 16437 and on; the client key is the Stats row + 1).
    internal static readonly (string Rune, (string Id, uint Key, int Value)[] Stats)[] RunicModifiers =
    [
        ("Fire", [("non_skill_base_all_damage_%_to_gain_as_fire", Poe2Build.Stat(17449), 15)]),
        ("Cold", [("non_skill_base_all_damage_%_to_gain_as_cold", Poe2Build.Stat(17450), 15)]),
        ("Lightning", [("non_skill_base_all_damage_%_to_gain_as_lightning", Poe2Build.Stat(17451), 15)]),
        ("Tempest", [("all_damage_can_shock", Poe2Build.Stat(4726), 1), ("all_damage_can_chill", Poe2Build.Stat(4725), 1), ("base_avoid_shock_%", 190, 60), ("base_avoid_chill_%", 187, 60)]),
        ("Momentum", [("base_movement_velocity_+%", 173, 15), ("monster_slow_potency_+%_final", Poe2Build.Stat(19651), -50)]),
        ("Bloodletting", [("base_life_leech_from_physical_attack_damage_permyriad", Poe2Build.Stat(2974), 19000), ("base_cannot_have_life_leeched_from", 8, 1), ("base_cannot_have_energy_shield_leeched_from", Poe2Build.Stat(8184), 1)]),
        ("Stone", [("global_armour_evasion_energy_shield_+%", Poe2Build.Stat(1973), 60), ("cannot_be_light_stunned", Poe2Build.Stat(21055), 1)]),
        ("Adaptive", [("additional_maximum_all_elemental_resistances_%", 948, 5), ("elemental_damage_resistance_+%", Poe2Build.Stat(11892), 30)]),
        ("Arcane", [("base_maximum_life_%_to_gain_as_total_energy_shield", Poe2Build.Stat(20751), 30)]),
        ("Toxic", [("all_damage_can_poison", Poe2Build.Stat(5592), 1), ("base_chance_to_poison_on_hit_%", Poe2Build.Stat(3222), 35)]),
        ("Electrocuting", [("non_skill_base_all_damage_%_to_gain_as_lightning", Poe2Build.Stat(17451), 10), ("base_lightning_damage_can_electrocute", Poe2Build.Stat(17074), 1), ("active_skill_electrocutes_as_though_dealt_damage_+%_final", Poe2Build.Stat(17288), -15)]),
        ("Protective", [("base_ward_regeneration_per_minute_%", Poe2Build.Stat(24996), 60), ("base_maximum_ward", Poe2Build.Stat(24990), 100)]),
        ("Cyclonic", [("inflict_exposure_on_hit_%_chance", Poe2Build.Stat(9315), 10), ("withered_on_hit_for_4_seconds_%_chance", Poe2Build.Stat(21223), 10), ("apply_X_armour_break_on_hit", Poe2Build.Stat(17588), 100)]),
        ("Vision", [("reflect_curses", Poe2Build.Stat(1134), 1), ("reflect_shocks_%_chance", Poe2Build.Stat(26405), 50), ("reflect_chills_%_chance", Poe2Build.Stat(26406), 50)]),
        ("Prismatic", [("base_resist_all_elements_%", 137, 15), ("all_damage_can_chill", Poe2Build.Stat(4725), 1), ("all_damage_can_shock", Poe2Build.Stat(4726), 1), ("all_damage_can_ignite", Poe2Build.Stat(4727), 1)]),
        ("Gasp", [("non_skill_base_all_damage_%_to_gain_as_fire", Poe2Build.Stat(17449), 15), ("all_damage_can_ignite", Poe2Build.Stat(4727), 1)]),
        ("Opulent", [("base_item_found_rarity_+%", 149, 80)]),
        ("Rage", []),
        ("Wisdom", [("experience_gain_+%", 153, 50)]),
        ("Life", [("maximum_life_+%", 119, 15), ("life_regeneration_rate_+%", Poe2Build.Stat(2328), 15)]),
        ("Bond", [("gain_1_rare_monster_mods_on_kill_for_20_seconds_%", Poe2Build.Stat(5429), 100)]),
        ("Ward", [("maximum_life_%_to_gain_as_total_ward", Poe2Build.Stat(25092), 35)]),
        ("Soul", [("maximum_mana_+%", 123, 20), ("mana_regeneration_rate_+%", 125, 50), ("base_damage_removed_from_mana_before_life_%", Poe2Build.Stat(1891), 20), ("damage_+%_on_full_mana", Poe2Build.Stat(11840), 100)]),
        ("Death", [("have_unholy_might", Poe2Build.Stat(23599), 1), ("base_culling_strike_threshold_+%", Poe2Build.Stat(18738), 100), ("kill_enemy_on_hit_if_under_10%_life", 579, 1)]),
        ("Time", [("base_cooldown_speed_+%", Poe2Build.Stat(3195), 50)]),
        ("Power", [("maximum_life_%_to_gain_as_total_ward", Poe2Build.Stat(25092), 20), ("non_skill_base_all_damage_%_to_gain_as_random_element", Poe2Build.Stat(24069), 20), ("all_damage_can_chill_ignite_shock", Poe2Build.Stat(3762), 1), ("base_movement_velocity_+%", 173, 20), ("skill_speed_+%", Poe2Build.Stat(19624), 20), ("ward_can_overcap", Poe2Build.Stat(26602), 1)]),
    ];

    /// <summary>For the lab: these runes instead of the random ones, by their names above (Game_POE2_MASTERWORK_RUNES=Arcane,Vision). Unknown names
    /// count for nothing; with none left the runes are random.</summary>
    public string? MasterworkRunesSet { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MASTERWORK_RUNES");

    private int[]? _runes;   // this area's, rows of the list above
    private double _runesFrom;

    private bool HasRune(string rune) => _runes is { } runes && StatsWhileOn(MasterworkEffect) is not null && runes.Any(r => RunicModifiers[r].Rune == rune);

    // ---- Enraging ----

    // The rune's mod (Mods 5413) has no stat and its daemon is not in the client; its text is KeywordPopups MonsterPeriodicEnrage1: "30%
    // increased Damage, 25% increased Skill and Movement Speed and 33% less damage taken for 5 seconds every 10 seconds". Inferred: the
    // first five seconds are the first of the area.
    internal const int EnragedTakesLess = 33;
    private const double EnragedSeconds = 5, EnragesEvery = 10;
    private static readonly (string Id, uint Key, int Value)[] Enraged = [("damage_+%", 25, 30), ("skill_speed_+%", Poe2Build.Stat(19624), 25), ("base_movement_velocity_+%", 173, 25)];

    private bool Enraging(double now) => HasRune("Rage") && (now - _runesFrom) % EnragesEvery < EnragedSeconds;

    // ---- Arcane ----

    // The rune's buff (BuffTemplates 375, archnemesis_arcane_enchanted, class TriggerDaemonOnShieldDepleted) lets the daemon
    // ArcaneEnchantedDaemon use its only skill, GrantedEffects 3567 GSArchnemesisEnergyShieldBurst: its spell damage (stat set 3816), a
    // circle of 28 cells (GeometryAttack row 872), stun multiplier +7000 % final, cooldown 2.5 s. Inferred: the daemon has the player's
    // level, and it is not the player's own damage, so none of the player's increases count; damage over time depletes the shield too.
    private static readonly Poe2MonsterSkills.SpellData ShieldBurst = new(0.35, 0.0175, 0.8, 1.2);
    private const int ShieldBurstCells = 28, ShieldBurstStun = 7000;
    private const double ShieldBurstCooldown = 2.5;
    private double _shieldBurstReady;

    // The player's energy shield has lost some to damage.
    private IEnumerable<byte[]> ShieldDepleted(double now)
    {
        if (_playerEnergyShield > 0 || now < _shieldBurstReady || !HasRune("Arcane")) return [];
        _shieldBurstReady = now + ShieldBurstCooldown;
        var (low, high) = Poe2MonsterSkills.SpellHit(ShieldBurst, 0, Math.Max(1, _level), scale: 1);
        var at = Walk.Cell(now);
        var sent = new List<byte[]>();
        var source = (_hitElements, _hitBy, _hitSourceSet);
        (_hitElements, _hitBy, _hitSourceSet) = (Poe2SkillKinds.Element.Physical, null, true);
        try
        {
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, at, ShieldBurstCells, now))
                    sent.AddRange(DamageMonster(i, WholeHit(PhysicalHitTaken(i, RuneRandom.Next(low, high + 1), now)), now, ShieldBurstStun, mitigated: true));
        }
        finally { (_hitElements, _hitBy, _hitSourceSet) = source; }
        return sent;
    }

    // ---- Vision ----

    // "Shock Reflection": the monster that shocked the player is shocked as well (the player stays shocked), by the stat always and by the
    // one with a chance as often as it says. Inferred: as strongly as it inflicted it, before what the player makes of it, and as long as
    // an ailment of its kind lasts on a monster.
    private bool Reflects(string ailment) => PassiveStatBag() is var s && (s.GetValueOrDefault($"reflect_{ailment}s") != 0
        || s.GetValueOrDefault($"reflect_{ailment}s_%_chance") is > 0 and var chance && DebuffRolled(chance));

    private IEnumerable<byte[]> ReflectShock(int i, double more, double now)
    {
        if (i < 0 || !MonsterAlive(i) || !Reflects("shock")) return [];
        LayShock(i, more, ShockSeconds, now);
        return ShowShock(i, now);
    }

    private IEnumerable<byte[]> ReflectChill(int i, double slow, double now)
    {
        if (i < 0 || !MonsterAlive(i) || !Reflects("chill")) return [];
        var a = SpellAilmentOf(i);
        a.Slow = Math.Max(now < a.ChillUntil ? a.Slow : 0, slow);
        a.ChillUntil = Math.Max(a.ChillUntil, now + ChillSeconds);
        return ApplyBuff(MonsterId(i), "chilled", a.ChillUntil - now, now, values: [-(int)Math.Round(ChillsOf(a, now) * 100)]);
    }

    // "Reflect Curses": the monster whose curse takes the player has the same curse (the player stays cursed). Inferred, as the shock's: the
    // values are the curse's own, before the player's "effect of Curses on you"; it lasts as long as the player's would by itself, an aura's
    // as long as the player is in it; a player immune to curses reflects none. A hexproof monster takes none.
    private readonly Dictionary<string, int> _reflectedAuras = [];

    private IEnumerable<byte[]> ReflectCurse(uint source, string buff, double seconds, IReadOnlyList<(string Stat, int Value)> stats, double now)
    {
        if (source == 0 || MonsterIndex(source) is not { } i || !Reflects("curse") || MonsterCurseShare(i) <= 0) return [];
        string? effect = buff switch
        {
            EnfeebleCurse => "EnfeeblePlayer", TemporalChainsCurse => "TemporalChainsPlayer", VulnerabilityCurse => "VulnerabilityPlayer",
            ElementalWeaknessCurse => "ElementalWeaknessPlayer", DespairCurse => "DespairPlayer", _ => null,
        };
        if (effect is null) return [];
        int Of(string stat) => stats.Where(s => s.Stat == stat).Sum(s => s.Value);
        var resist = new Dictionary<Poe2SkillKinds.Element, int>();
        if (Of(CurseElements) is not 0 and var elements) resist[Poe2SkillKinds.Element.Elemental] = elements;
        if (Of(CurseChaos) is not 0 and var chaos) resist[Poe2SkillKinds.Element.Chaos] = chaos;
        bool aura = double.IsPositiveInfinity(seconds);
        if (aura) _reflectedAuras[buff] = i;
        _mirrorsCurse = true;
        try
        {
            return SetCurse(i, new(effect, Poe2SkillKinds.Kind.Curse, buff, now + seconds, 1 + Of(EnfeebledDamage) / 100.0, 1 + Of(ChainsSpeed) / 100.0, resist, aura ? 0 : seconds)
                { Armour = Of(CurseArmour), OthersSlower = -Of(ChainsExpiry) }, now);
        }
        finally { _mirrorsCurse = false; }
    }

    // The aura's curse has left the player.
    private IEnumerable<byte[]> EndReflectedAura(string buff)
    {
        if (!_reflectedAuras.Remove(buff, out int i) || !_debuffs.TryGetValue(i, out var list)
            || list.RemoveAll(d => d.Buff == buff && double.IsPositiveInfinity(d.Until)) == 0 || !MonsterAlive(i)) return [];
        return HideBuff(MonsterId(i), buff, observationTime);
    }

    // ---- The Sentry and the icon ----

    /// <summary>Whether the client is told of the buff "Cadigan's Runes" (on unless Game_POE2_MASTERWORK_BUFF=0). Its tooltip with the runes' names has not been seen.</summary>
    public bool MasterworkBuff { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MASTERWORK_BUFF") != "0";

    // The rows of Expedition2Runes.
    private static readonly string[] RuneRows = ["Fire", "Cold", "Lightning", "Tempest", "Momentum", "Bloodletting", "Stone", "Adaptive", "Arcane", "Toxic", "Electrocuting",
        "Protective", "Cyclonic", "Vision", "Tidal", "Rebirth", "Prismatic", "Gasp", "Moon", "Celestial", "Opulent", "Rage", "Wisdom", "Sky", "Earth", "Life", "Bond", "Ward", "Soul",
        "Death", "Oath", "Time", "Power", "Bait"];

    // The class CadigansMasterworkBuff of the client: it reads the second number of 0x1eb's list (0x141b4d210; which look it takes from it is
    // not known, so 0) and gets its runes by 0x1ed (0x141b4da50): a byte 0, how many, and their rows in Expedition2Runes, u16 each.
    private IEnumerable<byte[]> ShowMasterwork(double now, bool on)
    {
        const string buff = "cadigans_masterwork_buff";
        if (on == HasBuff(PlayerId, buff, now) || on && !MasterworkBuff) return [];
        if (!on) return RemoveBuff(PlayerId, buff);
        var sent = ApplyBuff(PlayerId, buff, double.PositiveInfinity, now, SocketedSkill(MasterworkEffect) ?? 0, data: [0, 0]).ToList();
        if (Buffs.Find(buff) is not { } row || !_buffs.TryGetValue((PlayerId, row.Row), out var state) || !state.Sent) return sent;
        var data = new List<byte> { 0, (byte)_runes!.Length, 0 };
        foreach (int r in _runes) data.AddRange([(byte)Array.IndexOf(RuneRows, RunicModifiers[r].Rune), 0]);
        sent.Add(InstanceBuffsPoe2.BuffData(PlayerId, state.Instance, [.. data]));
        return sent;
    }

    /// <summary>The runes whose modifiers Cadigan's Masterwork gives in this area.</summary>
    public IReadOnlyList<string> MasterworkRunes { get { lock (_lock) return StatsWhileOn(MasterworkEffect) is null ? [] : [.. (_runes ?? []).Select(r => RunicModifiers[r].Rune)]; } }

    private IEnumerable<byte[]> MasterworkTick(double now)
    {
        if (StatsWhileOn(MasterworkEffect) is not { } stats) return [.. ShowMasterwork(now, on: false), .. GiveSpiritStats(MasterworkEffect, now)];
        if (_runes is null)
        {
            _runesFrom = now;
            int roll = RuneRandom.Next(100), one = stats.GetValueOrDefault("ascendancy_cadigans_masterwork_chance_%_for_1_mod"),
                two = one + stats.GetValueOrDefault("ascendancy_cadigans_masterwork_chance_%_for_2_mods");
            var left = Enumerable.Range(0, RunicModifiers.Length).ToList();
            _runes = new int[roll < one ? 1 : roll < two ? 2 : 3];
            for (int k = 0; k < _runes.Length; k++)
            {
                int at = RuneRandom.Next(left.Count);
                _runes[k] = left[at];
                left.RemoveAt(at);
            }
            var set = (MasterworkRunesSet ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(name => Array.FindIndex(RunicModifiers, m => m.Rune.Equals(name, StringComparison.OrdinalIgnoreCase))).Where(r => r >= 0).Distinct().ToArray();
            if (set.Length > 0) _runes = set;
        }
        return [.. ShowMasterwork(now, on: true), .. GiveSpiritStats(MasterworkEffect, now, [.. _runes.SelectMany(r => RunicModifiers[r].Stats), .. Enraging(now) ? Enraged : []])];
    }

    // What the player's hits do by a chance of the player's: "Chance to inflict Exposure on Hit", "Chance to Wither on Hit" for 4 seconds.
    private IEnumerable<byte[]> ExposeAndWitherOnHit(int i, uint skillId, double now)
    {
        if (_hitBy is not null || !MonsterAlive(i)) return [];
        var sent = new List<byte[]>();
        if (DebuffRolled(BagStat("inflict_exposure_on_hit_%_chance"))) sent.AddRange(ExposeMonster(i, ExposureSeconds, now, skillId: skillId));
        if (DebuffRolled(BagStat("withered_on_hit_for_4_seconds_%_chance"))) sent.AddRange(Wither(i, 4, skillId, now));
        return sent;
    }
}
