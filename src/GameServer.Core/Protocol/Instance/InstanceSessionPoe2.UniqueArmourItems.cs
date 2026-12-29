using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What single unique helmets, body armours, gloves and boots do of their own: a lasting Onslaught, Valour, Fragile Regrowth, The Black
/// Doubt's drain, Trampletoe's overkill, thorns against every hit. The amounts are the items' and KeywordPopups' (Onslaught, Valour, Fragile Regrowth).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string OnslaughtBuff = "onslaught", ValourBuff = "valour", RegrowthBuff = "fragile_regrowth";

    private bool WornFlag(string stat) => Poe2PassiveStats.Enabled && S(PassiveStatBag(), stat) != 0;

    // "Thorns can Retaliate against all Hits": after a hit that is not a monster's strike, which they answer anyway.
    private IEnumerable<byte[]> RetaliateToAnyHit(int monster, double now)
    {
        if (monster >= 0 && WornFlag("thorns_proc_off_any_hit")) foreach (var m in Retaliate(monster, now)) yield return m;
    }

    // "You have no Accuracy Penalty at Distance".
    private int AccuracyFalloff(int falloff) => WornFlag("deadeye_accuracy_unaffected_by_range") ? 0 : falloff;

    private bool RollsThroughEnemies => WornFlag("dodge_roll_phasing_without_visual");

    private bool DotPassesShield => WornFlag(BlackDoubt);

    private const string BlackDoubt = "unique_body_armour_black_doubt_drain_%_mana_to_recover_life_until_full_and_dot_bypasses_es";

    // Who stands in the Presence, for "Aggravate Bleeding on Enemies when they Enter your Presence"; null without the stat.
    private HashSet<int>? _insidePresence;

    private void AggravateOnEntering(Dictionary<string, int> s, double now)
    {
        if (S(s, "aggravate_bleeding_on_enemies_when_they_enter_your_presence") == 0) { _insidePresence = null; return; }
        var inside = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && MonsterInPresence(i, now)).ToHashSet();
        // Those already there when the item is put on do not enter.
        if (_insidePresence is { } before) foreach (int i in inside) if (!before.Contains(i)) AggravateBleeding(i);
        _insidePresence = inside;
    }

    // "Deal {0}% of Overkill damage to enemies within 2 metres of the enemy killed": once the blow is dealt out, as it may kill again; the
    // damage is what is written, no hit of its own that the others' defences would meet (inferred). Only the player's own kills.
    private void SpreadOverkill(int dead, int overkill, double now)
    {
        if (overkill <= 0 || _hitBy is not null || !Poe2PassiveStats.Enabled) return;
        if (overkill * S(PassiveStatBag(), "overkill_damage_%_to_nearby_enemies") / 100 is not (> 0 and var damage)) return;
        var at = MonsterCell(dead, now);
        Schedule(now, t => Enumerable.Range(0, _monsters.Count).Where(i => i != dead && MonsterAlive(i) && InArea(i, at, AreaCells(20), t)).ToList()
            .SelectMany(i => MonsterAlive(i) ? DamageMonster(i, damage, t, mitigated: true, hit: false) : []));
    }

    private IEnumerable<byte[]> UniqueArmourTick(Dictionary<string, int> s, double now)
    {
        // One Onslaught while equipped or near a qualifying totem. A timed grant takes its place until it expires.
        bool always = S(s, "base_should_have_onslaught_from_stat") != 0 || TotemOnslaught(null, now);
        if (always && !HasBuff(PlayerId, OnslaughtBuff, now))
            foreach (var m in GrantSupportBuff(0, OnslaughtBuff, double.PositiveInfinity, now, ("skill_speed_+%", 19626u, 20), ("base_movement_velocity_+%", 173, 10))) yield return m;
        else if (!always && _supportBuffs.TryGetValue(OnslaughtBuff, out double until) && double.IsPositiveInfinity(until)) _supportBuffs[OnslaughtBuff] = now;
        foreach (var m in ValourTick(s, now)) yield return m;
        foreach (var m in RegrowthTick(s, now)) yield return m;
        foreach (var m in BlackDoubtTick(s, now)) yield return m;
        foreach (var m in UniqueStacksTick(s, now)) yield return m;
        foreach (var m in TotemsIgniteTick(s, now)) yield return m;
        foreach (var m in ConstantFlasksTick(s, now)) yield return m;
        foreach (var m in InfluxTick(s, now)) yield return m;
    }

    // ---- Valour -----------------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups Valour: the most by default, and how long it stays after the last gain.</summary>
    public const int MaximumValour = 40;
    public const double ValourSeconds = 20;
    private const double UnitsPerMetre = 100;   // of the ground, as Cast on Dodge counts (RollTravelled)
    private int _valour;
    private double _valourGainedAt, _valourWay;
    private (int X, int Y)? _valourFrom;

    /// <summary>The player's Valour.</summary>
    public int Valour { get { lock (_lock) return _valour; } }

    // "Gain {0} Valour for every metre travelled": walked or rolled. A step longer than a second's sprint is a portal's or a blink's and
    // does not count (ours).
    private IEnumerable<byte[]> ValourTick(Dictionary<string, int> s, double now)
    {
        int each = S(s, "gain_X_valour_per_metre_travelled");
        if (each > 0)
        {
            var at = Walk.Cell(now);
            double cells = _valourFrom is { } from ? Distance(from, at) : 0;
            // Whole cells: a short step between two of them is measured too long, so only every fifth.
            if (_valourFrom is null || cells >= 5)
            {
                _valourFrom = at;
                if (cells * UnitsPerCell < 10 * UnitsPerMetre) _valourWay += cells * UnitsPerCell / UnitsPerMetre;
            }
            int metres = (int)_valourWay;
            _valourWay -= metres;
            if (metres > 0) foreach (var m in GainValour(metres * each, now)) yield return m;
        }
        else _valourFrom = null;
        if (_valour > 0 && now - _valourGainedAt >= ValourSeconds)
            foreach (var m in ValourLost()) yield return m;
        foreach (var m in PresenceValourTick(s, now)) yield return m;
    }

    // "Any Valour gained while you have Rage instead removes an equal amount of Rage".
    private List<byte[]> GainValour(int amount, double now)
    {
        var sent = new List<byte[]>();
        if (_honourbound) return sent;
        int rage = Math.Min(_rage, amount);
        if (rage > 0) SpendRage(rage, now, sent);
        if ((amount -= rage) <= 0) return sent;
        _valourGainedAt = now;
        int next = Math.Min(MaximumValour, _valour + amount);
        if (next != _valour) { _valour = next; ForgetCombatStats(); }
        sent.AddRange(ApplyBuff(PlayerId, ValourBuff, ValourSeconds, now, stacks: _valour));
        sent.AddRange(BecomeHonourbound(now));
        return sent;
    }

    // ---- Fragile Regrowth -------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups Fragile Regrowth: the most stacks, what each brings back in percent of the maximum, and over how long.</summary>
    public const int MaximumRegrowth = 10, RegrowthPercent = 10;
    public const double RegrowthSeconds = 4;
    private int _regrowth;
    private double _nextRegrowth = double.NaN;
    private readonly List<(double From, double Until, int Stacks)> _regrowing = [];

    /// <summary>The player's stacks of Fragile Regrowth.</summary>
    public int FragileRegrowth { get { lock (_lock) return _regrowth; } }

    // "Gain {0} Fragile Regrowth each second", and what spent stacks recover since the last tick.
    private IEnumerable<byte[]> RegrowthTick(Dictionary<string, int> s, double now)
    {
        int each = S(s, "gain_x_fragile_regrowth_per_second");
        if (each <= 0)
        {
            _nextRegrowth = double.NaN;
            if (_regrowth > 0) { _regrowth = 0; foreach (var m in RemoveBuff(PlayerId, RegrowthBuff)) yield return m; }
        }
        else if (double.IsNaN(_nextRegrowth)) _nextRegrowth = now + 1;
        else if (now >= _nextRegrowth)
        {
            _nextRegrowth += Math.Max(1, Math.Floor(now - _nextRegrowth + 1));
            if (_regrowth < MaximumRegrowth)
            {
                _regrowth = Math.Min(MaximumRegrowth, _regrowth + each);
                foreach (var m in ApplyBuff(PlayerId, RegrowthBuff, double.PositiveInfinity, now, stacks: _regrowth)) yield return m;
            }
        }
        bool life = Poe2PassiveStats.LifeRecoveryAllowed(CombatStatsLocked(now));
        for (int k = 0; k < _regrowing.Count; k++)
        {
            var (from, until, stacks) = _regrowing[k];
            double share = stacks * RegrowthPercent / 100.0 * (Math.Min(now, until) - from) / RegrowthSeconds;
            _regrowing[k] = (Math.Min(now, until), until, stacks);
            if (share <= 0) continue;
            if (life) foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, _maximumLife * share)) yield return m;
            foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, _maximumMana * share)) yield return m;
        }
        _regrowing.RemoveAll(r => r.From >= r.Until);
    }

    // "When Hit, lose all stacks of Fragile Regrowth to recover 10% of your maximum Life and Mana per stack over 4 seconds."
    private IEnumerable<byte[]> SpendRegrowth(double now)
    {
        if (_regrowth <= 0) return [];
        _regrowing.Add((now, now + RegrowthSeconds, _regrowth));
        _regrowth = 0;
        return RemoveBuff(PlayerId, RegrowthBuff);
    }

    // ---- The Black Doubt --------------------------------------------------------------------------------------------

    private double _drainFrom = double.NaN, _drainDue;

    // "While not on Full Life, Sacrifice {0}% of maximum Mana per Second to Recover that much Life".
    private IEnumerable<byte[]> BlackDoubtTick(Dictionary<string, int> s, double now)
    {
        int percent = S(s, BlackDoubt);
        if (percent <= 0 || _playerLife >= _maximumLife || _playerMana <= 0 || !Poe2PassiveStats.LifeRecoveryAllowed(CombatStatsLocked(now)))
        {
            (_drainFrom, _drainDue) = (double.NaN, 0);
            yield break;
        }
        if (!double.IsNaN(_drainFrom)) _drainDue += _maximumMana * percent / 100.0 * (now - _drainFrom);
        _drainFrom = now;
        int whole = Math.Min((int)_drainDue, Math.Min(_playerMana, _maximumLife - _playerLife));
        if (whole <= 0) yield break;
        _drainDue -= whole;
        _playerMana -= whole;
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "mana", cause = "sacrifice", before = _playerMana + whole, after = _playerMana, maximum = _maximumMana });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
        foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, whole)) yield return m;
    }
}
