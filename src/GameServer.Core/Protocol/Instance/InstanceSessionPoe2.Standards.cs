using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Knight's Standards that a placed banner triggers (1.0, build 27491293; the Ezomyte one's curse is in
/// InstanceSessionPoe2.Blasphemy.cs). By their texts a banner makes some objects when it is placed and one more each interval, which
/// cooldown recovery shortens:
/// <list type="bullet">
/// <item>Maraketh: whirlwinds (InstanceSessionPoe2.Whirlwinds.cs), and every second a stage for one in its area. The collapse gives
/// evasion;</item>
/// <item>Karui: earthen protrusions. A warcry near them shatters them: each slams what is around it, and gives armour;</item>
/// <item>Vaal: fields of Blood Ground, physical damage over time; who stands in one recoups damage taken as life, and a second longer;</item>
/// <item>Kalguuran: runemarks, hazards with damage of their own; the explosion gives extra lightning damage and Guard.</item>
/// </list>
/// Evasion and armour are per 10 of the worn armour items' own, added to the total after every increase (the client's 0x142728135 and
/// 0x14272cebe). Blood Ground "lasts 4 seconds by default" (KeywordPopups BloodGround); the field's data has no duration.
/// Inferred, the data does not say: an object appears at a random free place in the banner's area; the others stand until they are
/// used up or their limit takes the oldest, also after the banner; a stage goes to a random whirlwind that can take one; a warcry is
/// near a protrusion in the warcry's own area. Not here: the collapse's knockback, and Guard and recoup for minions.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string MarakethStandard = "CulturalBannerMarakethPlayer", KaruiStandard = "CulturalBannerKaruiPlayer",
        VaalStandard = "CulturalBannerVaalPlayer", KalguurStandard = "CulturalBannerKalguurPlayer",
        BannerWhirlwind = "CulturalBannerMarakethWhirlwindPlayer";

    private const string BuffSecondsStat = "base_secondary_skill_effect_duration", BuffRadiusStat = "active_skill_base_secondary_area_of_effect_radius",
        ObjectLimit = "base_cultural_banner_spawned_object_limit", StandardModels = "Metadata/Effects/Spells/ascendancy_classes/knight/CulturalBanner/";

    /// <summary>KeywordPopups BloodGround: "lasts 4 seconds by default".</summary>
    public const double BloodGroundSeconds = 4;

    internal static readonly (string Standard, string Part, string Buff)[] Standards =
    [
        (MarakethStandard, BannerWhirlwind, "cultural_banner_maraketh_buff"), (KaruiStandard, "CulturalBannerKaruiStonePlayer", "cultural_banner_karui_buff"),
        (VaalStandard, "CulturalBannerVaalBloodPoolPlayer", "cultural_banner_vaal_buff"), (KalguurStandard, "CulturalBannerKalguurRunePlayer", "cultural_banner_kalguur_buff"),
    ];

    // An earthen protrusion or a runemark; Armed: when the runemark reacts to enemies.
    private sealed record StandardObject((int X, int Y) Cell, double Armed, uint Id);

    // Who has a Standard's buff, until when; Inside: it stands in the field that gives it.
    private sealed class Champion { public double Until; public bool Inside; }

    private PlacedBanner? _standardBanner;   // the one the times below are of
    private string? _standard;
    private double _nextObject, _nextStage;
    private readonly List<StandardObject> _protrusions = [], _runemarks = [];
    private readonly Dictionary<(string Standard, uint Id), Champion> _champions = [];
    private readonly Dictionary<string, (string Id, uint Key, int Value)[]> _championStats = [];

    /// <summary>Where the Karui Standard's protrusions and the Kalguuran Standard's runemarks stand.</summary>
    public IReadOnlyList<(int X, int Y)> Protrusions { get { lock (_lock) return [.. _protrusions.Select(o => o.Cell)]; } }
    public IReadOnlyList<(int X, int Y)> Runemarks { get { lock (_lock) return [.. _runemarks.Select(o => o.Cell)]; } }

    /// <summary>Where the Vaal Standard's fields lie.</summary>
    public IReadOnlyList<(double X, double Y)> BloodFields { get { lock (_lock) return [.. _grounds.Where(g => g.Spec.Key == VaalStandard).Select(g => g.Spec.Centre)]; } }

    private Poe2Gems.Gem? StandardPart(string standard) =>
        SocketedSkill(standard) is uint skill ? SecondEffect(skill, Standards.First(s => s.Standard == standard).Part) : null;

    private IEnumerable<byte[]> StandardsTick(double now)
    {
        var sent = new List<byte[]>();
        if (_banner != _standardBanner)
        {
            (_standardBanner, _standard) = (_banner, null);
            if (_banner is not null && Standards.FirstOrDefault(s => StatsWhileOn(s.Standard) is not null).Standard is { } on && StatsWhileOn(on) is { } first)
            {
                _standard = on;
                for (int k = first.GetValueOrDefault("base_cultural_banner_initial_spawned_object_count"); k > 0; k--) sent.AddRange(MakeStandardObject(on, now));
                (_nextObject, _nextStage) = (now + StandardSeconds(first), now + StageSeconds(first));
            }
        }
        if (_standard is { } standard && StatsWhileOn(standard) is { } stats)
        {
            for (; now >= _nextObject; _nextObject += StandardSeconds(stats)) sent.AddRange(MakeStandardObject(standard, now));
            if (standard == MarakethStandard)
                for (; now >= _nextStage; _nextStage += StageSeconds(stats)) StageForWhirlwind(now);
        }
        sent.AddRange(RunemarkTick(now));
        sent.AddRange(BloodFieldTick(now));
        foreach (var (of, champion) in _champions.Where(c => now >= c.Value.Until).ToList())
        {
            _champions.Remove(of);
            if (of.Id == PlayerId) sent.AddRange(GiveSpiritStats(of.Standard, now));
        }
        return sent;
    }

    // cultural_banner_cooldown_speed_+%: from the ride on the Liberator's Chariot (its buff mounted_charge).
    private double StandardSeconds(Dictionary<string, int> stats, string interval = "base_cooldown_modifiable_repeat_interval_ms", int none = 0) => RepeatSeconds(ChariotStandards is not (> 0 and var faster) ? stats
        : new(stats) { ["base_cooldown_speed_+%"] = stats.GetValueOrDefault("base_cooldown_speed_+%") + faster }, interval, none);

    private double StageSeconds(Dictionary<string, int> stats) =>
        StandardSeconds(stats, "base_secondary_cooldown_modifiable_repeat_interval_ms", 1000);

    // A free cell somewhere in the banner's area.
    private (int X, int Y) PlaceInBanner(PlacedBanner banner)
    {
        for (int n = 0; n < 30; n++)
        {
            double away = banner.Radius * Math.Sqrt(_random.NextDouble()), angle = _random.NextDouble() * 2 * Math.PI;
            var cell = (X: banner.Cell.X + (int)Math.Truncate(away * Math.Cos(angle)), Y: banner.Cell.Y + (int)Math.Truncate(away * Math.Sin(angle)));
            if (_playerWalkable?.Invoke(cell.X, cell.Y) != false) return cell;
        }
        return banner.Cell;
    }

    private IEnumerable<byte[]> MakeStandardObject(string standard, double now)
    {
        if (_banner is not { } banner || SocketedSkill(standard) is not uint skill || StandardPart(standard) is not { } part) return [];
        var cell = PlaceInBanner(banner);
        if (standard == VaalStandard) return LayBloodField(skill, part, cell, now);
        if (TriggeredUse(skill, part, now) is not { } use) return [];
        if (standard == MarakethStandard) { RaiseWhirlwind(use, cell, now, 0); return []; }
        bool rune = standard == KalguurStandard;
        var list = rune ? _runemarks : _protrusions;
        while (list.Count >= Math.Max(1, use.Value(0, ObjectLimit))) TakeStandardObject(list, list[0]);
        list.Add(new(cell, now + (rune ? use.Value(0, "rune_hazard_arming_time_ms") / 1000.0 : 0), PlaceSkillObject(WhirlwindObject, cell, now, owner: PlayerId,
            model: StandardModels + (rune ? "Kalguuran_trap.ao" : $"Karui_Spike_0{_random.Next(1, 4)}.ao"))));
        return [];
    }

    private void TakeStandardObject(List<StandardObject> list, StandardObject o)
    {
        if (list.Remove(o) && o.Id != 0) _stormMessages.Add(RemoveWorldObject(o.Id));
    }

    // ---- The buffs ----

    // The player and its allies within the radius get the Standard's buff.
    private IEnumerable<byte[]> MakeChampions(string standard, uint skill, (string Id, uint Key, int Value)[] stats, (int X, int Y) at, double radius, double seconds, double now)
    {
        var sent = new List<byte[]>();
        if (_playerLife > 0 && Distance(Walk.Cell(now), at) <= radius) sent.AddRange(MakeChampion(standard, PlayerId, skill, stats, seconds, seconds, now));
        foreach (var m in _minions.Where(m => Distance(MinionCell(m, now), at) <= radius)) sent.AddRange(MakeChampion(standard, m.Id, skill, stats, seconds, seconds, now));
        return sent;
    }

    // `shown`: how long the client is told it lasts.
    private IEnumerable<byte[]> MakeChampion(string standard, uint id, uint skill, (string Id, uint Key, int Value)[] stats, double seconds, double shown, double now)
    {
        _championStats[standard] = stats;
        if (!_champions.TryGetValue((standard, id), out var champion)) _champions[(standard, id)] = champion = new();
        champion.Until = now + seconds;
        var sent = ShowBuff(id, Standards.First(s => s.Standard == standard).Buff, shown, now, skill, values: [.. stats.Select(s => s.Value)]).ToList();
        if (id == PlayerId) sent.AddRange(GiveSpiritStats(standard, now, [.. stats.Where(s => s.Value != 0)]));
        return sent;
    }

    // What the Standards' buffs give an ally of the player's.
    private int ChampionStat(Minion m, string stat, double now) => _champions.Count == 0 ? 0
        : _champions.Where(c => c.Key.Id == m.Id && now < c.Value.Until).Sum(c => _championStats[c.Key.Standard].Where(s => s.Id == stat).Sum(s => s.Value));

    internal static readonly (string Stat, Poe2SkillKinds.Element Element)[] AllyGains =
    [
        ("non_skill_base_all_damage_%_to_gain_as_physical", Poe2SkillKinds.Element.Physical), ("non_skill_base_all_damage_%_to_gain_as_fire", Poe2SkillKinds.Element.Fire),
        ("non_skill_base_all_damage_%_to_gain_as_cold", Poe2SkillKinds.Element.Cold), ("non_skill_base_all_damage_%_to_gain_as_lightning", Poe2SkillKinds.Element.Lightning),
    ];

    // The extra damage of an ally's hit of so much.
    private IEnumerable<byte[]> AllyGain(Minion m, int i, double damage, double now)
    {
        if (_champions.Count == 0) yield break;
        foreach (var (stat, element) in AllyGains)
            if (ChampionStat(m, stat, now) is > 0 and var gain && MonsterAlive(i))
                foreach (var msg in HitWith(element, m, () => DamageMonster(i, Math.Max(1, (int)Math.Round(damage * gain / 100, MidpointRounding.AwayFromZero)), now))) yield return msg;
    }

    // So much for every 10 of the worn armour items' armour or evasion.
    private int PerWornDefence(int each, bool evasion) =>
        new[] { Poe2Equipment.BodyArmourRow, Poe2Equipment.HelmRow, Poe2Equipment.GlovesRow, Poe2Equipment.BootsRow, Poe2Equipment.OffRow(_weaponSet) }
            .Select(WornDefences).Sum(d => evasion ? d.Evasion : d.Armour) / 10 * each;

    // ---- Maraketh ----

    private void StageForWhirlwind(double now)
    {
        if (_banner is not { } banner) return;
        var open = _whirlwinds.Where(w => Distance(w.Cell, banner.Cell) <= banner.Radius && w.Stages < w.Use.Value(w.Set, StormStages)).ToList();
        if (open.Count == 0) return;
        var chosen = open[_random.Next(open.Count)];
        chosen.Stages++;
        chosen.Inside = Distance(Walk.Cell(now), chosen.Cell) <= WhirlwindRadius(chosen, chosen.Stages);   // it grew over the player: nobody crossed its edge
    }

    // One collapsed at its creator's crossing.
    private IEnumerable<byte[]> WhirlwindCollapsed(Whirlwind w, double now) => w.Use.Gem.Effect.Id != BannerWhirlwind ? []
        : MakeChampions(MarakethStandard, w.Use.SkillId,
            [("base_total_evasion_+", 0x6d38u, PerWornDefence(w.Use.Value(0, "cultural_banner_maraketh_buff_base_total_evasion_+_per_10_base_evasion_rating_on_equipped_armour_items"), evasion: true)),
             ("non_skill_base_all_damage_%_to_gain_as_cold", 0x442bu, w.Use.Value(0, "cultural_banner_maraketh_buff_damage_%_to_gain_as_cold"))],
            w.Cell, AreaCells(w.Use.Value(0, BuffRadiusStat)) * w.Use.Modifiers.RadiusMultiplier, w.Use.Value(0, BuffSecondsStat) / 1000.0 * w.Use.Modifiers.DurationMultiplier, now);

    // ---- Karui ----

    // A warcry in this area.
    private IEnumerable<byte[]> ShatterProtrusions((int X, int Y) at, double radius, double now)
    {
        var sent = new List<byte[]>();
        foreach (var stone in _protrusions.Where(o => Distance(o.Cell, at) <= radius).ToList())
        {
            TakeStandardObject(_protrusions, stone);
            if (SocketedSkill(KaruiStandard) is not uint skill || StandardPart(KaruiStandard) is not { } part || TriggeredUse(skill, part, now) is not { } use) continue;
            sent.AddRange(ShowEffect(StandardModels + "Karui_AOE.ao", stone.Cell, now));
            sent.AddRange(AttackArea(use, 0, stone.Cell, SetRadius(use, 0), now));
            sent.AddRange(MakeChampions(KaruiStandard, skill,
                [("base_total_armour_+", 0x6d37u, PerWornDefence(use.Value(0, "cultural_banner_karui_buff_base_total_armour_+_per_10_base_armour_on_equipped_armour_items"), evasion: false)),
                 ("non_skill_base_all_damage_%_to_gain_as_fire", 0x442au, use.Value(0, "cultural_banner_karui_buff_damage_%_to_gain_as_fire"))],
                stone.Cell, AreaCells(use.Value(0, BuffRadiusStat)) * use.Modifiers.RadiusMultiplier, use.Value(0, BuffSecondsStat) / 1000.0 * use.Modifiers.DurationMultiplier, now));
        }
        return sent;
    }

    // ---- Vaal ----

    private IEnumerable<byte[]> LayBloodField(uint skill, Poe2Gems.Gem part, (int X, int Y) cell, double now)
    {
        if (GemOf(skill) is not { } own || _player.Skills?.FirstOrDefault(s => s.Id == skill) is not { } record) return [];
        var supports = SupportsOf(own.Slot);
        var cast = CastOf(record, part.Effect.Id, 0, null, (0, 0), now, repeat: false, null) with
            { Gem = part, Effect = part.Effect, Combat = InstanceGemsPoe2.SupportedCombat(part, own.Level, supports, SkillPlayerStats()), DamageMore = 1, AreaMore = 1, MoreBeforeSupports = null };
        ApplySupportModifiers(ref cast);
        if (Poe2Spells.Resolve(part.Effect, cast.Combat) is not { Main: { } main } def) return [];
        var (more, area) = SpellSupports(cast);
        var spell = new SpellCast(cast, def, more, area);
        return AddGround(new("Blood", 0, (cell.X, cell.Y), SpellRadius(main.Radius, spell), BloodGroundSeconds, Hostile: false,
            Dot: [.. (def.DotPart ?? main).Dot.Select(d => (d.Type, d.PerSecond * SpellDotMore(spell, d.Type)))], Key: VaalStandard, Limit: part.Effect.Stat(cast.Combat, 0, ObjectLimit)), now);
    }

    // Who stands in a field has its buff, and for a while after it left.
    private IEnumerable<byte[]> BloodFieldTick(double now)
    {
        var fields = _grounds.Where(g => g.Spec.Key == VaalStandard && now < g.Ends).ToList();
        var known = _champions.Where(c => c.Key.Standard == VaalStandard && c.Value.Inside).Select(c => c.Key.Id).ToHashSet();
        if (fields.Count == 0 && known.Count == 0 || SocketedSkill(VaalStandard) is not uint skill || GemOf(skill) is not { } own || StandardPart(VaalStandard) is not { } part) return [];
        var combat = part.At(own.Level)?.Combat;
        int Of(string stat) => part.Effect.Stat(combat, 0, stat);
        double lingers = Of(BuffSecondsStat) / 1000.0 * GemModifiers(skill).DurationMultiplier;
        (string, uint, int)[] stats = [("damage_taken_goes_to_life_over_4_seconds_%", 0x2273u, Of("cultural_banner_vaal_ground_damage_taken_goes_to_life_over_4_seconds_%")),
            ("non_skill_base_all_damage_%_to_gain_as_physical", 0x4429u, Of("cultural_banner_vaal_ground_damage_%_to_gain_as_physical"))];
        var sent = new List<byte[]>();
        void Look(uint id, (int X, int Y) cell)
        {
            bool inside = fields.Any(g => Covers(g, (cell.X, cell.Y), now));
            if (inside && !known.Contains(id)) sent.AddRange(MakeChampion(VaalStandard, id, skill, stats, lingers, double.PositiveInfinity, now));
            if (!inside && known.Contains(id)) sent.AddRange(MakeChampion(VaalStandard, id, skill, stats, lingers, lingers, now));
            if (_champions.TryGetValue((VaalStandard, id), out var champion) && (champion.Inside = inside)) champion.Until = now + lingers;
        }
        if (_playerLife > 0) Look(PlayerId, Walk.Cell(now));
        foreach (var m in _minions) Look(m.Id, MinionCell(m, now));
        return sent;
    }

    // ---- Kalguuran ----

    private IEnumerable<byte[]> RunemarkTick(double now)
    {
        if (_runemarks.Count == 0 || SocketedSkill(KalguurStandard) is not uint skill || StandardPart(KalguurStandard) is not { } part || TriggeredUse(skill, part, now) is not { } use) return [];
        double near = SetRadius(use, 0);
        foreach (var rune in _runemarks.Where(r => now >= r.Armed && Enumerable.Range(0, _monsters.Count).Any(i => MonsterAlive(i) && InArea(i, r.Cell, near, now))).ToList())
        {
            _runemarks[_runemarks.IndexOf(rune)] = rune with { Armed = double.PositiveInfinity };   // it goes off once
            Schedule(now + use.Value(0, "rune_hazard_detonate_time_ms") / 1000.0, t => Detonate(rune.Cell, t));
        }
        return [];
    }

    private IEnumerable<byte[]> Detonate((int X, int Y) cell, double now)
    {
        var sent = new List<byte[]>();
        if (_runemarks.FirstOrDefault(r => r.Cell == cell && double.IsPositiveInfinity(r.Armed)) is not { } rune) return sent;   // the limit took it
        TakeStandardObject(_runemarks, rune);
        if (SocketedSkill(KalguurStandard) is not uint skill || StandardPart(KalguurStandard) is not { } part || TriggeredUse(skill, part, now) is not { } use) return sent;
        sent.AddRange(ShowEffect(StandardModels + "Kalguuran_Explosion.ao", cell, now));
        sent.AddRange(AttackArea(use, 1, cell, SetRadius(use, 1), now));
        double radius = AreaCells(use.Value(1, BuffRadiusStat)) * use.Modifiers.RadiusMultiplier, seconds = use.Value(1, BuffSecondsStat) / 1000.0 * use.Modifiers.DurationMultiplier;
        sent.AddRange(MakeChampions(KalguurStandard, skill, [("non_skill_base_all_damage_%_to_gain_as_lightning", 0x442cu, use.Value(1, "cultural_banner_kalguur_buff_damage_%_to_gain_as_lightning"))],
            cell, radius, seconds, now));
        if (_playerLife > 0 && Distance(Walk.Cell(now), cell) <= radius) sent.AddRange(GainGuard(use.Value(1, "cultural_banner_kalguur_buff_grant_X_guard"), seconds, now));
        return sent;
    }
}
