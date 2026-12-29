using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The debuffs monsters put on the player beside the ailments (InstanceSessionPoe2.PlayerAilments.cs): the curses of
/// monster-skills.json, Blind, Maim and Hinder. A curse gives the stats of its BuffDefinitions row, which the client's calculators read
/// (steam build 27491293); the rules of KeywordPopups:
/// <list type="bullet">
/// <item>one curse at a time, a new one takes its place; its values with "increased effect of Curses on you", each cut to a whole number
/// (0x14230bbf0); Temporal Chains makes the other effects on the player expire slower;</item>
/// <item>Blind: 20 % less accuracy and evasion for 4 seconds; Maim: 30 % slower movement and 15 % reduced evasion for 4 seconds; Hinder: 30 %
/// slower movement for 4 seconds;</item>
/// <item>slows: those of the action speed multiply with each other (0x142793450), as do those of the movement speed (0x1427fc470); each
/// product is taken times 100 + slow_potency_+% (0x1427929c0), cut, and is never past 75 % (0x142793040, 0x142640f50).</item>
/// </list>
/// <para>Inferred: "Debuffs on you expire faster" shortens these debuffs when they are put on, as the ailments'.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string EnfeebleCurse = "curse_enfeeble", VulnerabilityCurse = "curse_vulnerability", TemporalChainsCurse = "curse_temporal_chains",
        ElementalWeaknessCurse = "curse_elemental_weakness", DespairCurse = "curse_chaos_weakness", MaimBuff = "maim", HinderBuff = "hinder";
    private const string EnfeebledDamage = "damage_+%_final_from_enfeeble", CurseArmour = "base_total_armour_-", ChainsSpeed = "action_speed_+%_final_from_temporal_chains",
        ChainsExpiry = "buff_time_passed_+%_other_than_temporal_chains", CurseElements = "elemental_resistance_%_from_curse", CurseChaos = "base_chaos_damage_resistance_%",
        BlindAccuracy = "accuracy_rating_+%_final_from_blinded", BlindEvasion = "evasion_rating_+%_final_from_blinded",
        HinderSpeed = "hinder_movement_speed_+%_final", MaimSpeed = "maim_movement_speed_+%_final";
    /// <summary>Whether the player is blinded.</summary>
    public bool PlayerBlinded(double now) { lock (_lock) return HasBuff(PlayerId, BlindBuff, now); }


    private readonly Dictionary<string, (bool Curse, IReadOnlyList<(string Stat, int Value)> Stats)> _playerDebuffs = [];

    // What the debuffs on the player give of a stat.
    private int PlayerDebuffStat(string stat)
    {
        int sum = 0;
        foreach (var (buff, debuff) in _playerDebuffs)
            if (HasBuff(PlayerId, buff, observationTime))
                foreach (var (id, value) in debuff.Stats) if (id == stat) sum += value;
        return sum;
    }

    private IEnumerable<(string Stat, int Value)> PlayerDebuffStats() =>
        _playerDebuffs.Where(d => HasBuff(PlayerId, d.Key, observationTime)).SelectMany(d => d.Value.Stats);

    private int PlayerCurseCount(double now) => _playerDebuffs.Count(d => d.Value.Curse && HasBuff(PlayerId, d.Key, now));

    /// <summary>The curses on the player (BuffDefinitions Ids).</summary>
    public IReadOnlyList<string> PlayerCurses(double now) { lock (_lock) return [.. _playerDebuffs.Where(d => d.Value.Curse && HasBuff(PlayerId, d.Key, now)).Select(d => d.Key)]; }

    // virtual_immune_to_curses (0x1427cca70), and the buffs of the curse charm, flask and shrine that give immune_to_curses.
    private bool PlayerImmuneToCurses(double now)
    {
        var s = CombatStatsLocked(now);
        return S(s, "immune_to_curses") != 0 || S(s, "immune_to_curses_while_channelling") != 0 && PlayerStateLocked("is_channelling", now) != 0
            || S(s, "immune_to_curses_while_at_least_X_rage") is > 0 and var rage && _rage >= rage
            || HasBuff(PlayerId, "utility_charm_curse_immunity", now) || HasBuff(PlayerId, "curse_immunity", now);
    }

    /// <summary>A curse on the player: <paramref name="stats"/> are the values of the buff's own stats, in its order.</summary>
    internal IEnumerable<byte[]> CursePlayer(string buff, double seconds, IReadOnlyList<(string Stat, int Value)> stats, double now, uint sourceId = 0, bool ignoresLimit = false)
    {
        if (_playerLife <= 0 || InScene(now) || PlayerImmuneToCurses(now)) return [];
        // self_curse_duration_+% (0x142734600): with 100 % less of it no curse holds.
        double lasts = 1 + S(CombatStatsLocked(now), "self_curse_duration_+%") / 100.0;
        if (lasts <= 0) return [];      // an aura's too, whose time has no end
        seconds *= lasts;
        bool renewed = HasBuff(PlayerId, buff, now);
        var sent = new List<byte[]>();
        if (!ignoresLimit)
            foreach (string old in _playerDebuffs.Where(d => d.Value.Curse && d.Key != buff && !(_playerCurses.TryGetValue(d.Key, out var c) && c.IgnoresLimit)).Select(d => d.Key).ToList()) sent.AddRange(EndPlayerDebuff(old));
        _playerCurses[buff] = (stats, sourceId, ignoresLimit);
        sent.AddRange(PutOnPlayer(buff, true, seconds, CurseOnPlayer(stats, now), now, sourceId));
        sent.AddRange(ReflectCurse(sourceId, buff, seconds, stats, now));
        if (!renewed) sent.AddRange(PlayerAilmentNow(PlayerAilmentPoe2.Curse, now, MonsterIndex(sourceId)));   // the Cleansing Charm, which takes it off again
        return sent;
    }

    // The curses on the player with their values before the effect of curses on it.
    private readonly Dictionary<string, (IReadOnlyList<(string Stat, int Value)> Stats, uint Source, bool IgnoresLimit)> _playerCurses = [];

    private IReadOnlyList<(string Stat, int Value)> CurseOnPlayer(IReadOnlyList<(string Stat, int Value)> stats, double now)
    {
        int effect = Math.Max(-100, S(CombatStatsLocked(now), "curse_effect_on_self_+%"));   // virtual_curse_effect_on_self_+%, 0x1427d9150
        return [.. stats.Select(s => (s.Stat, (int)((long)s.Value * (100 + effect) / 100)))];
    }

    // The curse that is on the player, when the effect of curses on it has changed: the time it has left stays.
    private IEnumerable<byte[]> RescalePlayerCurses(double now) => _playerCurses.Keys.ToList().SelectMany(buff => RescalePlayerCurse(buff, now)).ToList();

    private IEnumerable<byte[]> RescalePlayerCurse(string buff, double now)
    {
        var (stats, source, _) = _playerCurses[buff];
        if (!_playerDebuffs.TryGetValue(buff, out var held) || !HasBuff(PlayerId, buff, now)
            || !_buffs.TryGetValue((PlayerId, Buffs.Find(buff)?.Row ?? UnknownBuffRow(buff)), out var state)) return [];
        var values = CurseOnPlayer(stats, now);
        if (values.SequenceEqual(held.Stats)) return [];
        _playerDebuffs[buff] = (true, values);
        ForgetCombatStats();
        return [.. ApplyBuff(PlayerId, buff, state.Ends - now, now, sourceId: source, values: [.. values.Select(v => v.Value)]), .. PlayerDebuffsChanged(now)];
    }

    private IEnumerable<byte[]> PutOnPlayer(string buff, bool curse, double seconds, IReadOnlyList<(string Stat, int Value)> stats, double now, uint sourceId = 0)
    {
        bool slowed = !HasBuff(PlayerId, buff, now) && stats.Any(s => s.Stat is HinderSpeed or MaimSpeed or ChainsSpeed);
        _playerDebuffs[buff] = (curse, stats);
        seconds /= PlayerDebuffRate(now);
        ForgetCombatStats();
        return [.. ApplyBuff(PlayerId, buff, seconds, now, sourceId: sourceId, values: [.. stats.Select(s => s.Value)]),
            .. slowed ? PlayerAilmentNow(PlayerAilmentPoe2.Slow, now, MonsterIndex(sourceId)) : [],     // the Silver Charm, as by a chill
            .. PlayerDebuffsChanged(now)];
    }

    private double PlayerDebuffRate(double now) => Math.Max(0.01, 1 + S(CombatStatsLocked(now), "debuff_time_passed_+%") / 100.0);

    private IEnumerable<byte[]> EndPlayerDebuff(string buff)
    {
        if (!_playerDebuffs.Remove(buff)) return [];
        _playerCurses.Remove(buff);
        ForgetCombatStats();
        return [.. RemoveBuff(PlayerId, buff), .. EndReflectedAura(buff)];
    }

    /// <summary>Takes the oldest curses off the player.</summary>
    internal IEnumerable<byte[]> RemovePlayerCurses(int count, double now)
    {
        var sent = _playerDebuffs.Where(d => d.Value.Curse).Select(d => d.Key).Take(count).ToList().SelectMany(EndPlayerDebuff).ToList();
        return sent.Count == 0 ? [] : [.. sent, .. PlayerDebuffsChanged(now)];
    }

    /// <summary>Blinds the player; <paramref name="percent"/> is what it takes off accuracy and evasion.</summary>
    internal IEnumerable<byte[]> BlindPlayer(double now, int percent = BlindPercent, double seconds = BlindSeconds)
    {
        // virtual_cannot_be_blinded (0x1427537b0).
        var s = CombatStatsLocked(now);
        if (_playerLife <= 0 || S(s, "cannot_be_blinded") != 0 || S(s, "cannot_be_blinded_while_on_full_life") != 0 && _playerLife >= _maximumLife) return [];
        return PutOnPlayer(BlindBuff, false, seconds, [(BlindAccuracy, -percent), (BlindEvasion, -percent)], now);
    }

    internal IEnumerable<byte[]> MaimPlayer(double now, uint sourceId = 0)
    {
        var s = CombatStatsLocked(now);
        return _playerLife <= 0 || S(s, "immune_to_maim") != 0 || S(s, "immune_to_maim_while_shapeshifted") != 0 && Shapeshifted ? []
            : PutOnPlayer(MaimBuff, false, MaimSeconds, [(MaimSpeed, -MaimMovePercent), ("evasion_rating_+%", -MaimEvasionPercent)], now, sourceId);
    }

    // Under a monster's aura it lasts anyway: a hit's only keeps its own end (HinderAuraTick).
    internal IEnumerable<byte[]> HinderPlayer(double now, double seconds = HinderSeconds)
    {
        if (_playerLife <= 0 || PlayerImmuneToHinder(now)) return [];
        _hinderedByHitUntil = now + seconds / PlayerDebuffRate(now);
        return _hinderAura ? [] : PutOnPlayer(HinderBuff, false, seconds, [(HinderSpeed, -HinderPercent)], now);
    }

    private bool PlayerImmuneToHinder(double now) => CombatStatsLocked(now) is var s && (S(s, "immune_to_hinder") != 0 || S(s, "you_cannot_be_hindered") != 0);

    // The debuffs of a monster's hit that has landed.
    private IEnumerable<byte[]> DebuffsOfHit(Poe2HitTypes.Hit hit, bool attack, bool deflected, double now)
    {
        BloodAndBreakOfHit(hit, now);
        foreach (var m in WitherAndExposeOfHit(hit, now)) yield return m;
        if (DebuffRolled(hit.Stat("global_chance_to_blind_on_hit_%") + (attack ? hit.Stat("attacks_chance_to_blind_on_hit_%") : 0)))
            foreach (var m in BlindPlayer(now)) yield return m;
        if (attack && (hit.Has("global_maim_on_hit") || DebuffRolled(hit.Stat("maim_on_hit_%") + hit.Stat("main_hand_local_maim_on_hit_%")))
            && !(deflected && S(CombatStatsLocked(now), "deflected_hits_cannot_directly_inflict_maim_on_self") != 0))
            foreach (var m in MaimPlayer(now)) yield return m;
        if (!attack && DebuffRolled(hit.Stat("spells_chance_to_hinder_on_hit_%")))
            foreach (var m in HinderPlayer(now, HinderSeconds * Math.Max(0, 1 + hit.Stat("hinder_duration_+%") / 100.0))) yield return m;
    }

    // ---- slows ----

    private const int MostSlowed = -75;

    // slow_potency_+% (0x1427929c0): 100 and the increases, times the "more" ones, neither below 0. Of those the player can have a rare
    // monster's (Headhunter takes its modifiers); the others are of a monster's rarity and party size.
    private int PlayerSlowPotency(double now)
    {
        var s = CombatStatsLocked(now);
        if (S(s, "slows_have_no_potency_on_you") != 0 || _sprinting && S(s, "slows_have_no_potency_on_you_while_sprinting") != 0
            || S(s, "slows_have_no_potency_on_you_while_dodge_rolling") != 0 && Rolling(now)) return -100;   // 0x142792930
        int own = S(s, "base_slow_potency_+%") + (now - _charmUsedAt < RecentlySeconds ? S(s, "slow_potency_+%_if_you_have_used_a_charm_recently") : 0);
        return (int)Math.Round(Math.Max(0, 100 + own) * Math.Max(0, 100 + S(s, "monster_slow_potency_+%_final")) / 100.0 - 100, MidpointRounding.AwayFromZero);
    }

    private int Slowed(double now, params ReadOnlySpan<double> slows)
    {
        double left = 1;
        foreach (double slow in slows) left *= 1 + slow / 100;
        int all = (int)Math.Round(100 * left - 100, MidpointRounding.AwayFromZero);
        return all == 0 ? 0 : Math.Max(MostSlowed, all * (100 + PlayerSlowPotency(now)) / 100);
    }

    // BuffDefinitions utility_charm_slow_immunity: "Your speed is unaffected by Slows." What slows stays on, with all else it does.
    private bool SlowsHeld(double now) => _ailmentImmuneUntil.TryGetValue(PlayerAilmentPoe2.Slow, out double until) && now < until;
    private bool _slowsHeld;

    /// <summary>What the slows take off the player's action speed (chill, Temporal Chains), in percent, 0 or less; more than 0 for a reversed chill.</summary>
    public int PlayerActionSlow(double now)
    {
        lock (_lock)
        {
            if (SlowsHeld(now)) return 0;
            double chill = HasBuff(PlayerId, "chilled", now) && !(S(CombatStatsLocked(now), "unaffected_by_chill_during_dodge_roll") != 0 && Rolling(now)) ? -Math.Round(_playerChill) : 0;
            int chains = PlayerDebuffStat(ChainsSpeed), over = S(CombatStatsLocked(now), OverencumberedSpeed);
            // Reversed it is no slow: the other slows and their potency stand beside it (ours).
            if (chill != 0 && ChillReversed(now)) return (int)Math.Round((1 - chill / 100) * (100 + (chains == 0 && over == 0 ? 0 : Slowed(now, chains, over))) - 100, MidpointRounding.AwayFromZero);
            return chill == 0 && chains == 0 && over == 0 ? 0 : Slowed(now, chill, chains, over);
        }
    }

    private const string OverencumberedSpeed = "overencumbered_action_speed_+%_final", OverencumberedBuff = "overencumbered";

    /// <summary>What one Overencumbrance slows ("Slows by 10%, reapplying this Debuff stacks and refreshes it's duration", KeywordPopups
    /// Overencumbered), and how long the one of a Dodge Roll lasts (the stat's text).</summary>
    public const int OverencumberedPercent = 10;
    public const double OverencumberedSeconds = 4;

    // "Gain Overencumbrance for 4 seconds when you Dodge Roll". Inferred: the stacks add up in the one stat (0x14279399a reads it once).
    private IEnumerable<byte[]> Overencumber(double now)
    {
        var s = CombatStatsLocked(now);
        if (S(s, "overencumbrance_on_dodge_roll") == 0) return [];
        int stacks = 1 - S(s, OverencumberedSpeed) / OverencumberedPercent;
        double seconds = OverencumberedSeconds / Math.Max(0.01, 1 + S(s, "debuff_time_passed_+%") / 100.0);
        _supportBuffs[OverencumberedBuff] = now + seconds;      // SupportBuffsTick ends it
        return [.. ApplyBuff(PlayerId, OverencumberedBuff, seconds, now, stacks: stacks), .. GiveSpiritStats(OverencumberedBuff, now, (OverencumberedSpeed, 0x65d5u, -OverencumberedPercent * stacks))];
    }

    // "The Effect of Chill on you is reversed": as much faster as it would slow. No code of the client reads the stat; the buff's value has the sign.
    private bool ChillReversed(double now) => S(CombatStatsLocked(now), "chill_effect_is_reversed") != 0;

    /// <summary>What Hinder and Maim take off the player's movement speed, in percent, 0 or less.</summary>
    public int PlayerMovementSlow(double now)
    {
        lock (_lock) return SlowsHeld(now) ? 0 : PlayerDebuffStat(HinderSpeed) is var hinder && PlayerDebuffStat(MaimSpeed) is var maim && hinder == 0 && maim == 0 ? 0 : Slowed(now, hinder, maim);
    }

    private double PlayerActionSpeed => 1 + PlayerActionSlow(observationTime) / 100.0;

    // The skill's action at the player's action speed.
    private Poe2Gems.Combat? AtActionSpeed(Poe2Gems.Combat? combat) =>
        combat is null || PlayerActionSpeed is 1 ? combat : combat with { ActionTimeMultiplier = combat.ActionTimeMultiplier / PlayerActionSpeed };

    // The movement speed in the sheet the client has.
    private int _movementSlow;

    private IEnumerable<byte[]> PlayerDebuffsChanged(double now)
    {
        int slow = PlayerMovementSlow(now);
        if (slow != _movementSlow)
        {
            _movementSlow = slow;
            foreach (var m in BuiltUpChanged(now)) yield return m;
        }
        SyncWalkSpeed(now);
        foreach (var m in SheetDefencesNow(now)) yield return m;
    }

    // ---- the monsters' curses ----

    private sealed record CurseAura(int Monster, MonsterCurse Curse, double RadiusCells);
    private readonly List<CurseAura> _curseAuras = [];
    private double _debuffsAt = double.NaN;

    // A kit's curse at its contact, if its caster lives to it: an area at the player's cell after its delay (inferred: whatever becomes
    // of the caster then), or an aura of the monster's until it dies. A stun or a freeze before the contact drops it with the swing
    // (the state's Curse).
    private void KitCurse(int i, MonsterMove move, (int X, int Y) aim, double at)
    {
        if (move.Curse is not { } curse) return;
        var s = _monsterStates[i];
        s.Curse = curse;
        bool Casts()
        {
            bool cast = s.Curse is not null && MonsterAlive(i);
            s.Curse = null;
            return cast;
        }
        if (curse.Aura)
        {
            Schedule(at, t => { if (Casts() && !_curseAuras.Any(a => a.Monster == i && a.Curse == curse)) _curseAuras.Add(new(i, curse, move.RadiusCells)); return []; });
            return;
        }
        Schedule(at, contact =>
        {
            if (Casts())
                Schedule(contact + curse.DelaySeconds, t => Distance(aim, Walk.Cell(t)) <= move.RadiusCells + AreaToPlayer ? CursePlayer(curse.Buff, curse.Seconds, curse.Stats, t, MonsterId(i)) : []);
            return [];
        });
    }

    // ---- a rare monster's Hinder aura ----

    private bool _hinderAura;
    private double _hinderedByHitUntil = double.NegativeInfinity;

    // MonsterHinderAura1: BuffTemplates row 385, "generic_buff_aura" of AuraRadius 36 on enemies, whose arguments name GenericBuffAuras row 6
    // (hindered) and -30. Hinder holds while a living bearer is that near, once however many they are (after upstream's 032aef162). From
    // the monster's middle to the player's cell, and it ends as he leaves (both inferred: the tables give no time for it to linger).
    private IEnumerable<byte[]> HinderAuraTick(double now)
    {
        int bearer = _playerLife > 0 && !InScene(now) && !PlayerImmuneToHinder(now) ? HinderBearerNear(now) : -1;
        bool near = bearer >= 0;
        if (near == _hinderAura) return [];
        _hinderAura = near;
        if (near) return PutOnPlayer(HinderBuff, false, double.PositiveInfinity, [(HinderSpeed, -HinderPercent)], now, MonsterId(bearer));
        // What is left of a hit's own.
        if (now < _hinderedByHitUntil) return PutOnPlayer(HinderBuff, false, (_hinderedByHitUntil - now) * PlayerDebuffRate(now), [(HinderSpeed, -HinderPercent)], now);
        return [.. EndPlayerDebuff(HinderBuff), .. PlayerDebuffsChanged(now)];
    }

    // A living bearer whose aura reaches the player, or -1.
    private int HinderBearerNear(double now)
    {
        double radius = AreaCells(Poe2MonsterModEffects.HinderAura.RadiusUnits);
        var cell = Walk.Cell(now);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsters[i].Rolled is not { } rolled || !rolled.Affixes.Any(Poe2MonsterModEffects.Hinders) || !MonsterAliveInWorld(i)) continue;
            var at = MonsterPosition(i, now);
            if ((at.X - cell.X) * (at.X - cell.X) + (at.Y - cell.Y) * (at.Y - cell.Y) <= radius * radius) return i;
        }
        return -1;
    }

    private IEnumerable<byte[]> PlayerDebuffTick(double now)
    {
        double passed = double.IsNaN(_debuffsAt) ? 0 : now - _debuffsAt;
        _debuffsAt = now;
        var sent = new List<byte[]>();
        _curseAuras.RemoveAll(a => !MonsterAlive(a.Monster));
        var cell = Walk.Cell(now);
        var near = _curseAuras.Where(a => Distance(MonsterCell(a.Monster, now), cell) <= a.RadiusCells + AreaToPlayer).ToList();
        // One that ran out has left its buff's list already (ApplyBuff's Expire): it ends without a message.
        var ended = _playerDebuffs.Where(d => !HasBuff(PlayerId, d.Key, now) || _auraCurse == d.Key && !near.Any(a => a.Curse.Buff == d.Key)).Select(d => d.Key).ToList();
        foreach (string buff in ended) sent.AddRange(EndPlayerDebuff(buff));
        bool changed = ended.Count > 0;
        if (_auraCurse is not null && !_playerDebuffs.ContainsKey(_auraCurse)) _auraCurse = null;
        // One curse at a time: the first aura keeps its place, any other curse waits for none.
        if (near.Count > 0 && _auraCurse is null)
        {
            var a = near[0];
            sent.AddRange(CursePlayer(a.Curse.Buff, double.PositiveInfinity, a.Curse.Stats, now, MonsterId(a.Monster)));
            if (_playerDebuffs.ContainsKey(a.Curse.Buff)) _auraCurse = a.Curse.Buff;
        }
        // "You are Cursed with Despair": for as long as the item is worn. Inferred: beside any other curse it waits, as the one curse a target has.
        bool despair = S(PassiveStatBag(), "you_are_cursed_with_despair") != 0;
        if (despair && PlayerCurseCount(now) == 0)
        {
            sent.AddRange(CursePlayer(DespairCurse, double.PositiveInfinity, [("base_chaos_damage_resistance_%", -DespairPercent)], now));
            _wornDespair = _playerDebuffs.ContainsKey(DespairCurse);
        }
        else if (_wornDespair && !despair)
        {
            sent.AddRange(EndPlayerDebuff(DespairCurse));
            (_wornDespair, changed) = (false, true);
        }
        bool held = SlowsHeld(now);
        if (changed || held != _slowsHeld || _slowedBefore != (PlayerMovementSlow(now), PlayerActionSlow(now))) sent.AddRange(PlayerDebuffsChanged(now));
        _slowsHeld = held;
        _slowedBefore = (PlayerMovementSlow(now), PlayerActionSlow(now));
        sent.AddRange(HinderAuraTick(now));
        // "Remove a Curse after Channelling for 2 seconds"; inferred: again after two more.
        if (_spellChannel is null) _channelledFrom = double.NaN;
        else if (double.IsNaN(_channelledFrom)) _channelledFrom = now;
        else if (now - _channelledFrom >= 2)
        {
            _channelledFrom = now;
            sent.AddRange(RemovePlayerCurses(S(PassiveStatBag(), "remove_x_curses_after_channelling_for_2_seconds"), now));
        }
        if (passed > 0 && PlayerDebuffStat(ChainsExpiry) is < 0 and var expiry) SlowerExpiryOnPlayer(passed * Math.Min(75, -expiry) / 100.0, now);
        return sent;
    }
    private string? _auraCurse;

    /// <summary>"If not otherwise specified, Despair lowers Chaos Resistance by 30%" (KeywordPopups Despair).</summary>
    public const int DespairPercent = 30;
    private bool _wornDespair;
    private (int Movement, int Action) _slowedBefore;
    private double _charmUsedAt = double.NegativeInfinity;
    private double _channelledFrom = double.NaN;

    // Temporal Chains: everything else on the player has that much longer to run (the least rate is a quarter: 0x14230ba36).
    private void SlowerExpiryOnPlayer(double seconds, double now)
    {
        int? own = Buffs.Find(TemporalChainsCurse)?.Row;
        foreach (var ((target, row), b) in _buffs) if (target == PlayerId && row != own) b.Ends += seconds;
        foreach (var d in _playerDots) if (now < d.Until) d.Until += seconds;
        if (now < _hinderedByHitUntil) _hinderedByHitUntil += seconds;
        if (now < _playerShockUntil) { _playerShockUntil += seconds; ProlongShocks(_playerShocks, seconds); }
        if (now < _playerFrozenUntil) { _playerFrozenUntil += seconds; HoldWalk(now); }
    }

    private List<byte[]> ClearPlayerDebuffs(double now)
    {
        var sent = _playerDebuffs.Keys.ToList().SelectMany(EndPlayerDebuff).ToList();
        _auraCurse = null;
        (_hinderAura, _hinderedByHitUntil) = (false, double.NegativeInfinity);
        _playerWithered.Clear();
        sent.AddRange(ShowPlayerWithered(now));
        sent.AddRange(PlayerDebuffsChanged(now));
        return sent;
    }
}
