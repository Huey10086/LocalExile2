using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Curses and marks on the monsters (PORTING-POE2.md, wave 64). A curse lands after its curse_delay_duration_ms (1.5 s)
/// on the monsters within its active_skill_base_area_of_effect_radius of the aimed cell (game units: Enfeeble's 15 at
/// level 1, 1.4 cells, plus <see cref="InstanceSessionPoe2.AreaSlack"/>) whose level is not above
/// skill_curses_cannot_apply_to_targets_above_level, for base_skill_effect_duration; a monster carries one curse (a new
/// one replaces it, PoE2's base curse limit). A mark takes the monster clicked (none: it is not cast) and
/// there is one mark of a kind at a time (number_of_marks_allowed_per_type). What the server applies of their stats:
/// base_skill_buff_damage_+%_final_to_apply (Enfeeble −20: the monster's hits), base_skill_debuff_action_speed_+%_final_to_inflict
/// (Temporal Chains −40: its walk and attack times) and the base_skill_buff_*_damage_resistance_%_to_apply (the elemental
/// curses and Despair: the hits of that element on it take that much more, the monsters' own resistances being 0 on
/// the server). Vulnerability's armour (base_skill_buff_total_armour_-_to_grant) and the marks' critical and ailment
/// stats have no server counterpart yet (no armour, crits or ailments): they are shown, nothing more.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal sealed record Debuff(string EffectId, Poe2SkillKinds.Kind Kind, string? Buff, double Until, double DamageMore,
        double ActionSpeedMore, IReadOnlyDictionary<Poe2SkillKinds.Element, int> Resist, double Seconds = 0, double Strength = 1)
    {
        /// <summary>What it takes off the total armour (Vulnerability), and by how many percent slower the other effects on the
        /// target expire (Temporal Chains).</summary>
        public int Armour { get; init; }

        /// <summary>What it becomes once half its time is over ("Your Curses have {0}% increased Effect if 50% of Curse Duration expired").</summary>
        public Debuff? Late { get; init; }
        public int OthersSlower { get; init; }

        /// <summary>By how many percent the gem that applied this mark increases its effect (Hand of Chayula).</summary>
        public int MarkEffect { get; init; }
        /// <summary>How many percent more immobilisation hits build up on the target (Assassin's Mark).</summary>
        public int Immobilisation { get; init; }
        /// <summary>Predator's Mark: what the marked takes.</summary>
        public PredatorPrey? Prey { get; init; }

        /// <summary>What the client's buff of it carries: its values in the order of the buff's stats.</summary>
        public IReadOnlyList<int> Shown(double share) => EffectId switch
        {
            "TemporalChainsPlayer" => [Of(ActionSpeedMore, share), -(int)Math.Round(OthersSlower * share)],
            "EnfeeblePlayer" => [Of(DamageMore, share)],
            AssassinsMark => [Immobilisation],
            PredatorsMark => Prey is null ? [] : [Prey.PerEnemy, Prey.Cap],
            "VulnerabilityPlayer" => [(int)Math.Round(Armour * share)],
            _ => [.. Resist.Values.Select(v => (int)Math.Round(v * share))],
        };

        private static int Of(double more, double share) => (int)Math.Round((more - 1) * 100 * share);

        /// <summary>Whether at least half of its duration is over (Hexblast; the client compares the time left with half the
        /// whole one, 0x141caad40).</summary>
        public bool HalfExpired(double now) => Seconds > 0 && Until - now <= Seconds / 2;
    }

    internal sealed record PendingCurse(double At, (int X, int Y) Centre, double Radius, int MaximumLevel, Debuff Debuff, Func<int, Debuff>? Increased = null)
    {
        /// <summary>The object that draws its Cursed Ground (0: none yet).</summary>
        public uint Shown { get; init; }
    }

    private readonly Dictionary<int, List<Debuff>> _debuffs = [];
    private readonly List<PendingCurse> _pendingCurses = [];

    /// <summary>The radius of the first curse about to land, in cells with the slack (tests).</summary>
    internal double? PendingCurseRadius { get { lock (_lock) return _pendingCurses.Count > 0 ? _pendingCurses[0].Radius : null; } }

    /// <summary>The curses and marks (GrantedEffects Ids) on the i-th monster now.</summary>
    public IReadOnlyList<string> MonsterDebuffs(int i, double now)
    {
        lock (_lock) return _debuffs.TryGetValue(i, out var list) ? [.. list.Where(d => now < d.Until).Select(d => d.EffectId)] : [];
    }

    static readonly (string Stat, Poe2SkillKinds.Element Element)[] ResistStats =
    [
        ("base_skill_buff_fire_damage_resistance_%_to_apply", Poe2SkillKinds.Element.Fire),
        ("base_skill_buff_cold_damage_resistance_%_to_apply", Poe2SkillKinds.Element.Cold),
        ("base_skill_buff_lightning_damage_resistance_%_to_apply", Poe2SkillKinds.Element.Lightning),
        ("base_skill_buff_chaos_damage_resistance_%_to_apply", Poe2SkillKinds.Element.Chaos),
        ("base_skill_buff_all_elements_resistance_%_to_apply", Poe2SkillKinds.Element.Elemental),
    ];

    // A curse's debuff with a share of its effect.
    private Debuff CurseDebuff(string effectId, Poe2SkillKinds.Info info, Poe2Gems.Combat c, double until, double seconds, double share = 1, uint? skill = null, int increase = 0, int markEffect = 0)
    {
        // "{0}% increased Curse Magnitudes", "increased Effect of your Mark Skills" and "Debuffs you inflict have {0}% increased Slow
        // Magnitude": each value of the curse, whole (the client's 0x1428189e0, 0x142817b80 where both add up, 0x1428183a0 ...).
        var player = PlayerStatBag();
        string own = info.Kind == Poe2SkillKinds.Kind.Curse ? "curse_effect_+%" : "mark_effect_+%";
        var cast = skill ?? SocketedSkill(effectId);
        var supports = cast is uint cursing ? GemModifiers(cursing) : new SkillModifiers();
        int magnitude = (Poe2PassiveStats.Enabled ? S(player, own) : 0) + increase + markEffect + supports.Stat(own);   // Heightened Curse
        int marked = 0;   // Sniper's Mark's further quality: "Marked enemy deals {0}% less damage"
        if (cast is uint casting && GemOf(casting) is { Gem.Effect: { Id: var id, Sets: [var set, ..] } })
        {
            magnitude += set.Stats.GetValueOrDefault("curse_effect_+%");   // the gem's quality
            if (id == effectId) marked = set.Stats.GetValueOrDefault("gem_quality_marked_enemy_damage_dealt_+%_final");
        }
        int slow = (int)Math.Round(100 * (SlowMagnitude(supports) - 1));   // with the supports' own
        int Value(string stat, int more) => (int)(Math.Round(c.Stat(stat) * Math.Max(0, 100 + more) / 100.0 * CurseMagnitudeMore(info.Kind), MidpointRounding.AwayFromZero) * share);
        var resist = new Dictionary<Poe2SkillKinds.Element, int>();
        foreach (var (stat, element) in ResistStats)
            if (Value(stat, magnitude) is var v and not 0) resist[element] = resist.GetValueOrDefault(element) + v;
        return new(effectId, info.Kind, info.Buff, until, (1 + Value("base_skill_buff_damage_+%_final_to_apply", magnitude) / 100.0)
            * (1 + marked / 100.0),
            1 + Value("base_skill_debuff_action_speed_+%_final_to_inflict", magnitude + slow) / 100.0, resist, seconds, share)
        {
            MarkEffect = increase,
            Immobilisation = (int)(Math.Round(CurseStat(c, "skill_buff_grants_enemy_immobilisation_buildup_+%") * Math.Max(0, 100 + magnitude) / 100.0, MidpointRounding.AwayFromZero) * share),
            Armour = Value("base_skill_buff_total_armour_-_to_grant", magnitude),
            OthersSlower = -(int)(Math.Round(CurseStat(c, "base_temporal_chains_other_buff_time_passed_+%_to_apply") * Math.Max(0, 100 + magnitude) / 100.0 * CurseMagnitudeMore(info.Kind), MidpointRounding.AwayFromZero) * share),
        };
    }

    // A stat of the curse's own set that Combat.Stat does not carry.
    private static int CurseStat(Poe2Gems.Combat c, string stat) =>
        c.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault(stat) ?? 0;

    // The curse or mark a use casts: a pending area curse (after its delay), or a mark on one monster at once.
    private IEnumerable<byte[]> Curse(uint skillId, string effectId, Poe2SkillKinds.Info info, Poe2Gems.Combat c, (int X, int Y) at, uint? target, double now, int markEffect = 0, double area = 1, PredatorPrey? prey = null)
    {
        var player = PlayerStatBag();
        // The client's product (0x142734130, 0x142734380): the skill's duration, which has its increases and "more" already, then a
        // curse's own "more": Imminent Doom's here, Abiding Hex's below.
        double seconds = c.Stat("base_skill_effect_duration", 6000) / 1000.0;
        if (info.Kind == Poe2SkillKinds.Kind.Curse) seconds *= Math.Max(0, 1 + GemModifiers(skillId).Stat("support_impending_doom_curse_duration_+%_final") / 100.0);
        if (SocketedSkill(effectId) is uint hex)   // Abiding Hex, for the power charge its use took
            seconds *= 1 + WithCharge(hex, ChargeTypePoe2.Power, "support_consume_power_charge_to_gain_curse_duration_+%_final") / 100.0;
        if (info.Kind == Poe2SkillKinds.Kind.Curse && Keystone("curses_never_expire")) seconds = EndlessSeconds;
        var debuff = CurseDebuff(effectId, info, c, now + seconds, seconds, increase: markEffect) with { Prey = prey };
        if (info.Kind == Poe2SkillKinds.Kind.Curse)
        {
            // The client's own product (0x1427ddbbe): the increases, then Focused Curse's and Ritualistic Curse's parts.
            double delay = c.Stat("curse_delay_duration_ms", 0) * Math.Max(0, 100 + S(player, "curse_delay_+%")) / 100_000.0 * CurseDelayFactor
                * Math.Max(0, 1 + GemModifiers(skillId).Stat("support_focus_curse_curse_delay_+%_final") / 100.0)
                * Math.Max(0, 1 + GemModifiers(skillId).Stat("support_ritual_curse_curse_delay_+%_final") / 100.0);
            if (WornFlag("unique_no_curse_delay")) delay = 0;   // "Curses have no Activation Delay" (0x1427ddb40)
            double radius = AreaCells(c.Stat("active_skill_base_area_of_effect_radius", 15), GemModifiers(skillId).RadiusMultiplier * area) + AreaSlack;
            var pending = new PendingCurse(now + delay, at, radius, LevelLimit(c), debuff, more => CurseDebuff(effectId, info, c, now + seconds, seconds, increase: more, markEffect: markEffect));
            if (delay <= 0) return ApplyCurse(pending, now);
            _pendingCurses.Add(pending with { Debuff = debuff with { Until = debuff.Until + delay } });
            return [];
        }
        // A mark: the monster under the cursor ("Mark a target"), nothing without one.
        if (target is not uint id || MonsterIndex(id) is not int marked || BossUntargetable(marked, now)) return [];
        var sent = new List<byte[]>();
        // "Marking another target while you have the Buff will remove the Buff": the one that activated it may be marked again.
        if (effectId == MarkEffect && marked != _markActivatedBy && HasBuff(PlayerId, MarkBuff, now))
        {
            sent.AddRange(RemoveBuff(PlayerId, MarkBuff));
            ForgetCombatStats();
        }
        sent.AddRange(LeaveFreezingMark(effectId, marked, now));
        _markSpared.Remove(marked);
        // "Only one Mark can be applied to an enemy at a time" (KeywordPopups Mark): another skill's mark goes.
        if (_debuffs.TryGetValue(marked, out var there))
            foreach (var other in there.Where(d => d.Kind == Poe2SkillKinds.Kind.Mark && d.EffectId != effectId).ToList())
            {
                there.Remove(other);
                sent.AddRange(HideBuff(MonsterId(marked), other.Buff, now));
            }
        // "Mark Skills have +{0} to Limit" (0x1427fad3f): the one that ends first goes when it is reached (ours).
        int allowed = 1 + (Poe2PassiveStats.Enabled ? Math.Max(0, S(player, "number_of_marks_allowed_per_type")) : 0);
        var others = _debuffs.Where(d => d.Key != marked && MonsterAlive(d.Key)).Select(d => (d.Key, Mark: d.Value.FirstOrDefault(x => x.EffectId == effectId && x.Until > now)))
            .Where(d => d.Mark is not null).OrderByDescending(d => d.Mark!.Until).Take(allowed - 1).Select(d => d.Key).ToHashSet();
        if (effectId == BloodhoundsMark) _bloodStun.Clear();
        foreach (var (i, list) in _debuffs)
            if (!others.Contains(i) && list.RemoveAll(d => d.EffectId == effectId) > 0) sent.AddRange(HideBuff(MonsterId(i), info.Buff, now));
        AddDebuff(marked, debuff);
        sent.AddRange(ShowBuff(MonsterId(marked), info.Buff, seconds, now, values: MarkValues(effectId, marked, now) ?? (debuff.Shown(1) is { Count: > 0 } shown ? shown : null)));
        return sent;
    }

    // The highest level of monster a curse takes ("Can Curse Enemies up to Level 78"). From gem level 18 on the data has 0,
    // and the text of the client has no line for 0: no limit.
    private static int LevelLimit(Poe2Gems.Combat c) =>
        c.Stat("skill_curses_cannot_apply_to_targets_above_level") is > 0 and var level ? level : int.MaxValue;

    private void AddDebuff(int i, Debuff debuff)
    {
        if (!_debuffs.TryGetValue(i, out var list)) _debuffs[i] = list = [];
        list.RemoveAll(d => d.EffectId == debuff.EffectId);
        list.Add(debuff);
    }

    // "{0}% increased Magnitude of Curses you inflict on targets per Impale on them up to 20%", in the one sum (inferred).
    private Debuff CurseOn(PendingCurse p, int i, double now)
    {
        if (p.Increased is not { } more) return p.Debuff;
        int impaled = Math.Min(20, S(PassiveStatBag(), "curse_magnitude_+%_per_stack_of_impale_on_target_up_to_20%") * MonsterImpales(i, now).Count);
        var curse = impaled > 0 ? more(impaled) with { Until = p.Debuff.Until } : p.Debuff;
        // What it is from half its time on: by the text, in the one sum with the other increases of a curse's effect (inferred).
        return Poe2PassiveStats.Enabled && S(PassiveStatBag(), "while_curse_is_50%_expired_curse_effect_+%") is not 0 and var late
            ? curse with { Late = more(impaled + late) } : curse;
    }

    // The curse lands: each live monster in the area, not above the level cap, takes it (replacing its curse).
    private IEnumerable<byte[]> ApplyCurse(PendingCurse p, double now) => ReflectCurse(p.Debuff, now).Concat(LandCurse(p, now)).ToList();

    private IEnumerable<byte[]> LandCurse(PendingCurse p, double now)
    {
        if (SocketedSkill(p.Debuff.EffectId) is uint skill && GemModifiers(skill) is var m && m.Stat("curse_apply_as_curse_zone") != 0)
        {
            // Cursed Ground: at its limit the oldest goes.
            int most = Math.Max(1, m.Stat("maximum_curse_zones_allowed") + m.Stat("virtual_total_limit_+"));
            var ended = _curseZones.Where(z => z.Curse.Debuff.EffectId == p.Debuff.EffectId).SkipLast(most - 1).ToList();
            _curseZones.RemoveAll(ended.Contains);
            _curseZones.Add(new(ShowCurseZone(p, now)) { Laid = now });
            return CurseZonesTick(now, ended);
        }
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now) || _monsters[i].Level > p.MaximumLevel || !InArea(i, p.Centre, p.Radius, now)) continue;
            if (MonsterCurseShare(i) <= 0) continue;     // hexproof (wave 98, InstanceSessionPoe2.MonsterMods.cs)
            Provoke(i);
            var curse = CurseOn(p, i, now);
            sent.AddRange(SetCurse(i, curse, now));
            sent.AddRange(OnCursed(curse, i, now));
        }
        if (SocketedSkill(p.Debuff.EffectId) is uint inscribed) sent.AddRange(InscriptionExpired(inscribed, GemModifiers(inscribed), p.Centre, now));
        return sent;
    }

    // A curse that Contagion spreads to the i-th monster, for the time it has left.
    private List<byte[]> LandCurse(int i, Debuff curse, double now) =>
        MonsterCurseShare(i) <= 0 || now >= curse.Until ? [] : SetCurse(i, curse, now);

    internal sealed class CurseZone(PendingCurse curse)
    {
        public PendingCurse Curse = curse;
        public double Laid;         // the next two: what it has set off (InstanceSessionPoe2.LineageCurses.cs)
        public bool Erupted;
        public int Spawned;
        public readonly HashSet<int> Inside = [];
    }

    internal readonly List<CurseZone> _curseZones = [];

    /// <summary>The object that draws a curse's area (the client's MiscObjects CurseZoneBase; its code only loads it, so the server
    /// makes it). It has no model: the curse's own is sent with it. <see cref="PersistentZone"/> is the variable its script looks at when
    /// it wakes, to play the clip <c>loop</c>.</summary>
    public const string CurseZoneObject = "Metadata/Monsters/CurseZones/CurseZoneBase", PersistentZone = "is_persistent_curse_zone";

    /// <summary>When in the models' clips <c>start</c> and <c>loop</c> the curse lands (their contact event), and how long after its
    /// death the type deletes itself.</summary>
    public const double CurseZoneContact = 1.0, CurseZoneGoneSeconds = 1.0;

    /// <summary>Cells per world unit, as the client sizes a model that is drawn for a radius (0x141647a9e).</summary>
    private const float CellsPerUnit = 0.092f;

    // The object of a Cursed Ground, so early that the clip's contact falls on the landing (inferred: the time and that the size is by
    // the client's rule for such models). Any other curse: none.
    private PendingCurse ShowCurseZone(PendingCurse p, double now)
    {
        if (p.Shown != 0 || SocketedSkill(p.Debuff.EffectId) is not uint skill || GemModifiers(skill).Stat("curse_apply_as_curse_zone") == 0
            || !Poe2SkillObjects100.CurseZones.TryGetValue(p.Debuff.EffectId, out var art)) return p;
        return p with { Shown = PlaceSkillObject(CurseZoneObject, p.Centre, now, owner: PlayerId, model: art.Model,
            scale: (float)(p.Radius - AreaSlack) / (art.Radius * CellsPerUnit), variable: (PersistentZone, 1)) };
    }

    /// <summary>How many areas of Cursed Ground lie.</summary>
    public int CurseZones { get { lock (_lock) return _curseZones.Count; } }

    // Cursed Ground: "Enemies on the Cursed Ground from a Supported Skill are Cursed while within it". An enemy that comes in takes the
    // curse for as long as the ground lies, one that goes out loses it, unless it stands in another of the same curse. Inferred: the
    // ground lies for the curse's duration.
    private IEnumerable<byte[]> CurseZonesTick(double now, IReadOnlyList<CurseZone>? ended = null)
    {
        if (_curseZones.Count == 0 && ended is null) return [];
        var sent = new List<byte[]>();
        var gone = new List<CurseZone>(ended ?? []);
        gone.AddRange(_curseZones.Where(z => now >= z.Curse.Debuff.Until));
        _curseZones.RemoveAll(gone.Contains);
        foreach (var zone in gone.Where(z => z.Curse.Shown != 0))
        {
            sent.Add(InstanceCombatPoe2.LifeUpdate(zone.Curse.Shown, 0));      // its type deletes it a second after its death
            _removals.Add((now + CurseZoneGoneSeconds, zone.Curse.Shown));
        }
        var left = new List<(int Monster, string Effect)>(gone.SelectMany(z => z.Inside.Select(i => (i, z.Curse.Debuff.EffectId))));
        foreach (var zone in _curseZones)
        {
            var p = zone.Curse;
            for (int i = 0; i < _monsters.Count; i++)
            {
                bool inside = _monsterLife[i] > 0 && _monsters[i].Level <= p.MaximumLevel && MonsterCurseShare(i) > 0 && InArea(i, p.Centre, p.Radius, now);
                if (!inside) { if (zone.Inside.Remove(i)) left.Add((i, p.Debuff.EffectId)); continue; }
                if (!zone.Inside.Add(i)) continue;
                Provoke(i);
                sent.AddRange(SetCurse(i, CurseOn(p, i, now), now));
                sent.AddRange(WastingHex(p.Debuff, i, now));
            }
        }
        foreach (var (i, effect) in left.Distinct())
        {
            if (_curseZones.Any(z => z.Curse.Debuff.EffectId == effect && z.Inside.Contains(i)) || !_debuffs.TryGetValue(i, out var list)) continue;
            if (list.FirstOrDefault(d => d.EffectId == effect) is not { } curse) continue;
            list.Remove(curse);
            if (_monsterLife[i] <= 0) continue;
            sent.AddRange(HideBuff(MonsterId(i), curse.Buff, now));
            sent.AddRange(CurseRemoved(i, curse, now));
        }
        return sent;
    }

    // A curse on a monster, in the place of the oldest one when it has as many as the player may apply (CurseLimit).
    private List<byte[]> SetCurse(int i, Debuff curse, double now)
    {
        var sent = new List<byte[]>();
        if (_debuffs.TryGetValue(i, out var list) && !IgnoresCurseLimit(curse) && !(Poe2PassiveStats.Enabled && S(PassiveStatBag(), "curse_ignores_curse_limit") != 0))
            foreach (var old in list.Where(d => d.Kind == Poe2SkillKinds.Kind.Curse && d.EffectId != curse.EffectId && !IgnoresCurseLimit(d)).SkipLast(CurseLimit - 1).ToList())
            {
                list.Remove(old);
                sent.AddRange(HideBuff(MonsterId(i), old.Buff, now));
                sent.AddRange(CurseRemoved(i, old, now));
            }
        AddDebuff(i, curse);
        sent.AddRange(ShowBuff(MonsterId(i), curse.Buff, curse.Until - now, now, values: curse.Shown(MonsterCurseShare(i))));
        sent.AddRange(ReserveCursedLife(i, now));
        sent.AddRange(ReflectWornCurse(curse, now));
        return sent;
    }

    // What the curses take off the i-th monster's armour: "making Hits against them ignore a portion of their Armour".
    internal int CursedArmour(int i, double now) =>
        (int)Math.Round(DebuffsOn(i, now).Sum(d => d.Armour) * MonsterCurseShare(i), MidpointRounding.AwayFromZero);

    private double _expiryAt = double.NaN;

    // Temporal Chains: "Curse makes other effects on targets expire {0}% slower" (the client's
    // buff_time_passed_+%_other_than_temporal_chains): what has passed since the last look counts for that much less.
    private void SlowerExpiry(double now)
    {
        double passed = double.IsNaN(_expiryAt) ? 0 : now - _expiryAt;
        _expiryAt = now;
        if (passed <= 0) return;
        HoldBloodhounds(passed, now);
        if (Stole(TemporalAuraMod, now))
            for (int i = 0; i < _monsters.Count; i++) if (MonsterAlive(i)) _debuffs.TryAdd(i, []);     // each is looked at, cursed or not
        foreach (var (i, list) in _debuffs)
        {
            double slower = Math.Max(list.Where(d => now < d.Until).Select(d => d.OthersSlower).DefaultIfEmpty(0).Max() / 100.0 * MonsterCurseShare(i),
                InStolenBubble(i, now) ? BubbleExpiry / 100.0 : 0) * passed;
            if (slower <= 0 || !MonsterAlive(i)) continue;
            for (int k = 0; k < list.Count; k++) if (list[k].OthersSlower == 0) list[k] = list[k] with { Until = list[k].Until + slower };
            foreach (var d in _spellDots) if (d.Monster == i && now < d.Until) d.Until += slower;
            foreach (var key in _exposed.Keys.Where(k => k.Monster == i).ToList()) _exposed[key] = _exposed[key] with { Until = _exposed[key].Until + slower };
            if (_maimedUntil.TryGetValue(i, out double maimed)) _maimedUntil[i] = maimed + slower;
            if (_spellAilments.TryGetValue(i, out var a))
            {
                a.ChillUntil += slower;
                a.ShockUntil += slower;
                ProlongShocks(a.Shocks, slower);
                if (now < a.FrozenUntil)
                {
                    if (_freezeConsumed.TryGetValue(i, out var taken) && taken.Until == a.FrozenUntil) _freezeConsumed[i] = taken with { Until = a.FrozenUntil + slower };
                    SpellFreeze(i, a.FrozenUntil + slower);
                }
            }
            if (_electrocutedUntil.TryGetValue(i, out double held) && now < held)
            {
                _electrocutedUntil[i] = held + slower;
                if (i < _monsterStates.Length)
                    (_monsterStates[i].FreeAt, _monsterStates[i].NextDecision) = (Math.Max(_monsterStates[i].FreeAt, held + slower), Math.Max(_monsterStates[i].NextDecision, held + slower));
            }
            uint id = MonsterId(i);
            int? own = list.FirstOrDefault(d => d.OthersSlower > 0)?.Buff is { } buff ? Buffs.Find(buff)?.Row : null;
            foreach (var ((target, row), b) in _buffs) if (target == id && row != own) b.Ends += slower;
        }
    }

    // The curses due, and those run out (their buff taken off the monster).
    private IEnumerable<byte[]> CurseTick(double now)
    {
        SlowerExpiry(now);
        for (int k = 0; k < _pendingCurses.Count; k++)
        {
            if (now >= _pendingCurses[k].At - CurseZoneContact) _pendingCurses[k] = ShowCurseZone(_pendingCurses[k], now);
            if (now < _pendingCurses[k].At) continue;
            var p = _pendingCurses[k];
            _pendingCurses.RemoveAt(k--);
            foreach (var m in ApplyCurse(p, now)) yield return m;
        }
        foreach (var m in CurseZonesTick(now)) yield return m;
        foreach (var m in CursedGroundTick(now)) yield return m;
        foreach (var m in PacifyTick(now)) yield return m;
        foreach (var m in TotemSpiritTick()) yield return m;
        foreach (var m in LifeLossTick(now)) yield return m;
        foreach (var m in AgonyTick(now)) yield return m;
        foreach (var m in CalledShotsTick(now).ToList()) yield return m;
        foreach (var (i, list) in _debuffs)
            for (int d = 0; d < list.Count; d++)
            {
                if (now < list[d].Until && _monsterLife[i] > 0)
                {
                    if (list[d].Late is not { } late || !list[d].HalfExpired(now)) continue;
                    list[d] = late with { Until = list[d].Until };
                    foreach (var m in ShowBuff(MonsterId(i), late.Buff, list[d].Until - now, now, values: late.Shown(MonsterCurseShare(i)))) yield return m;
                    continue;
                }
                var gone = list[d];
                list.RemoveAt(d--);
                if (_monsterLife[i] <= 0) continue;
                if (gone.Kind == Poe2SkillKinds.Kind.Curse) PauseCursedRecharge(i, gone.Until);
                foreach (var m in HideBuff(MonsterId(i), gone.Buff, now)) yield return m;
                foreach (var m in CurseRemoved(i, gone, now)) yield return m;
            }
    }

    internal IEnumerable<Debuff> DebuffsOn(int i, double now) =>
        _debuffs.TryGetValue(i, out var list) ? list.Where(d => now < d.Until) : [];

    /// <summary>The share of its damage the i-th monster deals now (Enfeeble: 0.8; intimidated: 0.9).</summary>
    public double MonsterDamageMore(int i, double now) =>
        MonsterPacified(i, now) ? 0 : DebuffsOn(i, now).Aggregate(1.0, (a, d) => a * Scaled(d.DamageMore, MonsterCurseShare(i))) * AuraDamageMore(i)
        * (1 - IntimidatedPercent(i, now) / 100.0) * DebilitatedDamage(i, now) * NodeDamageMore(i, now);

    /// <summary>KeywordPopups row 97 (Slow): "monsters cannot be slowed below 25% of their base speed".</summary>
    private const double SlowestMonster = 0.25;

    /// <summary>The i-th monster's action speed now: its walk speed and attack times (its attack, cast and movement speed
    /// apart: <see cref="MonsterAttackSpeed"/>, <see cref="MonsterMoveSpeed"/>). A chill (the buff's
    /// action_speed_+%_final_from_chill) and the curses' slows (Temporal Chains: 0.6) multiply.</summary>
    public double MonsterActionSpeed(int i, double now) => SekhemasActionSpeed(Math.Max(SlowestMonster, DebuffsOn(i, now)
        .Aggregate((1 - MonsterChillSlow(i, now)) * MonsterReprieve(i, now) * PresenceSlowMore(i, now) * (InStolenBubble(i, now) ? 1 - BubbleSlow / 100.0 * MonsterSlowShare(i) : 1), (a, d) => a * Scaled(d.ActionSpeedMore, MonsterCurseShare(i) * MonsterSlowShare(i)))));

    /// <summary>The share of its walk speed a monster keeps: its action speed and Hinder, never under the slow's limit; times its stance's.</summary>
    public double MonsterMoveSpeed(int i, double now) => StanceWalk(i) * WanderPace(i) * CrowbellFaster(i) * Math.Max(SlowestMonster, MonsterActionSpeed(i, now) * DebilitatedMove(i, now) * Math.Min(MonsterHindered(i, now), CurseHinder(i, now)) * MonsterMaimed(i, now) * MonsterOnJagged(i, now) * MonsterInWhirlwind(i, now) * MadnessSlows(i, now) * MonsterOiled(i, now) * SpectreTarSlow(i, now) * MoltenGoldSlows(i, now) * MonsterBlighted(i, now) * MonsterInVines(i, now) * MonsterVined(i, now) * MonsterInTornado(i, now)) * AuraMoveMore(i);

    /// <summary>What a hit of these elements on the i-th monster is multiplied by: 1 + the largest resistance its curses
    /// take off one of the hit's elements (Flammability −23 %: a fire hit × 1.23).</summary>
    public double MonsterTakenMore(int i, Poe2SkillKinds.Element elements, double now, uint skillId = 0)
    {
        // Wave 104 (Game_POE2_COMBAT_RULES): the lowering added to each type's resistance, the player's penetration.
        if (CombatRules) return RulesTakenMore(i, elements, now, byPlayer: _hitBy is null, skillId);
        int lowered = 0;
        foreach (var d in DebuffsOn(i, now))
            foreach (var (element, value) in d.Resist)
                if ((element & elements) != 0) lowered = Math.Min(lowered, value);
        // Wave 98: the rarity's lesser curse effect, and the monster's own and its auras' resistances.
        int exposed = Poe2MonsterModEffects.Types(elements).Select(t => MonsterExposure(i, t, now)).DefaultIfEmpty(0).Max();
        return (1 - lowered * MonsterCurseShare(i) / 100.0 + exposed / 100.0) * MonsterResistFactor(i, elements);
    }

    // A monster's attack with its curses' damage applied (Enfeeble), for its hit on the player.
    private Poe2Monsters.Attack Weakened(int i, Poe2Monsters.Attack attack, double now)
    {
        double more = MonsterDamageMore(i, now);
        if (more == 1) return attack;
        int min = Math.Max(1, (int)Math.Round(attack.MinimumDamage * more, MidpointRounding.AwayFromZero));
        return attack with { MinimumDamage = min, MaximumDamage = Math.Max(min, (int)Math.Round(attack.MaximumDamage * more, MidpointRounding.AwayFromZero)) };
    }
}
