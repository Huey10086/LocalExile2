using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The enemy stun bar and its freeze and electrocute build-ups (PORTING-POE2.md, wave 92; the wire is
/// <see cref="HitBuildupPoe2"/>'s). With <see cref="StunBar"/> (env Game_POE2_STUN_BAR=1):
/// <list type="bullet">
/// <item>every hit of the player and its minions on a monster carries its heavy stun, freeze and electrocute build-up in
/// the action hit's (0x1cd) four bytes, as shares of the monster's poise threshold with its rarity; the client fills and decays its
/// bars itself;</item>
/// <item>the server keeps the same bars: the threshold is the client's, DefaultMonsterStats PoiseThreshold at the
/// monster's level × MonsterVarieties.PoiseThreshold % (monster-hit-types.json; without it the maximum life, wave 82) × its
/// rarity's poise_threshold_+%_final_from_rarity (a magic monster 1.26, a rare 2.25, a unique 6), and
/// each bar gains the hit's share × its GameConstants DamageScale (heavy stun 0.58, freeze 2.1, electrocute 1.7);</item>
/// <item>cold spell damage builds freeze (× active_skill_hit_damage_freeze_multiplier_+%_final), a full bar freezes for
/// FreezeDuration (4 s); lightning spell damage of a skill that can electrocute (base_lightning_damage_can_electrocute,
/// or active_skill_electrocutes_as_though_dealt_damage_+%_final) builds electrocute; a full bar electrocutes for
/// ElectrocuteDuration (5 s): the monster is held as by a heavy stun, with is_electrocuted 1 (and the ElectrocuteForward
/// animation with Game_POE2_STUN);</item>
/// <item>a full bar raises the threshold of all of them for a while (<see cref="TimedModifiersPoe2"/>); the client does
/// the same by itself, so the bytes do not hold it.</item>
/// </list>
/// Off, everything is as in waves 62 and 82 and the four bytes stay 0.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether hits carry their build-up to the client and the bars follow the client's numbers (env
    /// Game_POE2_STUN_BAR=1); the default of each session's <see cref="StunBar"/>.</summary>
    public static bool StunBarDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN_BAR") == "1";

    /// <summary>This session's switch (<see cref="StunBarDefault"/>).</summary>
    public bool StunBar { get; set; } = StunBarDefault;

    /// <summary>The monsters' hit types and thresholds (data/poe2/monster-hit-types.json by default).</summary>
    public Poe2HitTypes HitTypes { get; set; } = Poe2HitTypes.Shared;

    /// <summary>Animation.datc64 row ElectrocuteForward (1.0.0, build 27347227).</summary>
    public static ushort ElectrocuteAnimation => 285;

    /// <summary>Client stat key is_electrocuted (Stats row 18052 + 1).</summary>
    public static uint IsElectrocutedKey => 0x4554u;

    /// <summary>One build-up bar (freeze, electrocute) that decays as the client's: from <see
    /// cref="StunPoe2.DecayDelaySeconds"/> after the last hit, <see cref="StunPoe2.DecaySharePerSecond"/> of the threshold a
    /// second.</summary>
    public sealed class Bar
    {
        public double Value, LastHit = double.NegativeInfinity;
        private double _decayedTo = double.NegativeInfinity;

        public void Decay(double threshold, double now)
        {
            double from = LastHit + StunPoe2.DecayDelaySeconds;
            if (Value <= 0 || now <= from) return;
            double since = now - Math.Max(from, _decayedTo);
            if (since > 0) Value = Math.Max(0, Value - threshold * StunPoe2.DecaySharePerSecond * since);
            _decayedTo = now;
        }

        /// <summary>Adds a gain; true (and the bar empty again) when it reaches the threshold, or had <paramref name="fullFrom"/> of it before.</summary>
        public bool Add(double gain, double threshold, double now, double fullFrom = 1)
        {
            Decay(threshold, now);
            LastHit = now;
            bool almost = fullFrom < 1 && gain > 0 && Value >= threshold * fullFrom;
            Value += gain;
            if (Value < threshold && !almost) return false;
            Value = 0;
            return true;
        }
    }

    internal readonly Dictionary<int, Bar> _freezeBars = [], _electrocuteBars = [];
    internal readonly Dictionary<int, double> _electrocutedUntil = [];
    // The action hit sent for a monster this frame: its build-up bytes are filled in once the damage is known.
    private readonly Dictionary<int, (byte[] Hit, double At)> _trackedHits = [];

    /// <summary>The i-th monster's freeze and electrocute build-up as shares of its threshold (tests).</summary>
    public (double Freeze, double Electrocute) MonsterBars(int i)
    {
        lock (_lock)
            return (_freezeBars.TryGetValue(i, out var f) ? f.Value / MonsterBarThreshold(i) : 0,
                _electrocuteBars.TryGetValue(i, out var e) ? e.Value / MonsterBarThreshold(i) : 0);
    }

    /// <summary>Whether the i-th monster is electrocuted at <paramref name="now"/>.</summary>
    public bool MonsterElectrocuted(int i, double now) { lock (_lock) return _electrocutedUntil.TryGetValue(i, out var u) && now < u; }

    // How full the i-th monster's four bars are, in shares of what fills them (null: all empty). The bytes of a hit
    // (HitBuildupPoe2) leave out the bar's own scale and are cut at 1.9375.
    private object? BarsOf(int i)
    {
        double stun = MonsterStunShare(i), full = MonsterBarThreshold(i);
        double Of(Dictionary<int, Bar> bars) => bars.TryGetValue(i, out var b) && full > 0 ? Math.Round(b.Value / full, 6) : 0;
        var (freeze, electrocute, pin) = (Of(_freezeBars), Of(_electrocuteBars), Of(_pinBars));
        return stun > 0 || freeze > 0 || electrocute > 0 || pin > 0 ? new { stun = Math.Round(stun, 6), freeze, electrocute, pin } : null;
    }

    // The poise threshold the client gives the monster (1423c65e0: DefaultMonsterStats PoiseThreshold at its level,
    // the variety's relative %), or its maximum life without the data; times its rarity's. 1.0: the Actor sets the maximum of
    // all four bars to poise_threshold (0x14222cb25), and a gain is the hit's byte × the scale × intermediary_poise_threshold
    // (0x14221b000), both with the rarity in them (0x142643be0): so the byte is a share of the threshold with the rarity.
    internal double MonsterBarThreshold(int i)
    {
        var m = _monsters[i];
        int level = HitTypes.PoiseThreshold(m.Level);
        double rarity = Poe2MonsterModEffects.RarityPoise(s => MonsterModStat(i, s));
        if (level <= 0) return Math.Max(1, (int)m.Object.Life) * rarity;
        int percent = HitTypes.Of(m.VarietyId)?.PoisePercent ?? 100;
        // Both products are cut to whole points (recorded, 28 Dec, 1.0.1: right for all of eleven bosses, up to 6 less than without).
        double own = level * percent / 100.0;
        return RecordedBossesPoe2.StunStats ? Math.Max(1, Math.Floor(Math.Max(1, Math.Floor(own)) * rarity)) : Math.Max(1, own) * rarity;
    }

    // Keeps the action hit on the i-th monster so this frame's build-up can be written into it.
    private byte[] TrackHit(byte[] hit, int monster, double now)
    {
        if (StunBar) _trackedHits[monster] = (hit, now);
        return hit;
    }

    /// <summary>A monster's light stun rides on the hit that caused it (flag 0x400), as the player's does, and the client picks the clip by the side of the
    /// blow (env <c>Game_POE2_STUN_ON_HIT</c>, on unless "0": a 0x1fc of its own, TakeHit from any side). Recorded on the official server (2026-12-27, 1.0.1):
    /// 255 flinches with TakeHitForward to TakeHitRight, each 0.5 s, and 48 with TakeHit, all of kinds that have no other.</summary>
    public static bool StunOnHit { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN_ON_HIT") != "0";

    // Hits of this batch that stun lightly, for how long: the time stands at a hit's end, so the message is made anew as it leaves.
    private readonly Dictionary<byte[], ushort> _hitStuns = new(ReferenceEqualityComparer.Instance);

    private bool StunsByHit(int i, double seconds, double now)
    {
        if (!StunOnHit || !StunBar || !_trackedHits.TryGetValue(i, out var t) || t.At != now) return false;
        _hitStuns[t.Hit] = (ushort)Math.Round(seconds * 1000);
        return true;
    }

    // Whether the client begins this heavy stun by itself, from the hit's full byte, with the fall away from the blow (HeavyStunForward, HeavyStunBack) for
    // the time its type says: a row of the server's own would replace it. Recorded there: 251 and 252 for each kind that has them. One with HeavyStun alone
    // (three bosses) lies for its whole clip there, longer than the client would by itself, so it is still told.
    private bool FallsByHit(int i, double now) => StunOnHit && StunBar && StunContract && _trackedHits.TryGetValue(i, out var t) && t.At == now
        && t.Hit[HitBuildupPoe2.At(t.Hit) + HitBuildupPoe2.HeavyStun] == HitBuildupPoe2.Full
        && _monsters[i].VarietyId is { } variety && AnimationClips.PlayedKey(variety, "HeavyStunForward") is not null && AnimationClips.PlayedKey(variety, "HeavyStunBack") is not null;

    private IReadOnlyList<byte[]> WithHitStuns(IReadOnlyList<byte[]> batch)
    {
        if (_hitStuns.Count == 0) return batch;
        byte[][] sent = [.. batch.Select(m => _hitStuns.TryGetValue(m, out ushort ms) ? StunPoe2.WithLightStun(m, ms) : m)];
        _hitStuns.Clear();
        return sent;
    }

    // Adds a share to one of the bytes of this frame's action hit on the i-th monster (none sent: nothing).
    private void StampBuildup(int monster, int bar, double share, double now)
    {
        if (!StunBar || !_trackedHits.TryGetValue(monster, out var t) || t.At != now) return;
        HitBuildupPoe2.Add(t.Hit, bar, share);
    }

    /// <summary>The monsters' heavy stun begins with the same hit on the server and on the client (env <c>Game_POE2_STUN_CONTRACT</c>, on unless "0"). The
    /// client begins one by itself when its own bar is full, and that bar is the sum of rounded bytes, rounded gains and a rounded drain. So the server
    /// keeps count of what the client's bar shows, gives each hit the largest byte that leaves it no further than the server's, and the byte "full" to
    /// the hit that fills the server's. Before (our client, keephag and keepdev, three of five) the client was a hit ahead: the boss's next action went
    /// into the stun, unseen, and the next hit stunned him anew.</summary>
    public static bool StunContract { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN_CONTRACT") != "0";

    // The byte of this frame's hit on the i-th monster, once its outcome is known; false: no such bar, the share as it is.
    private bool StampStun(int i, StunPoe2.Poise poise, double share, double scale, bool heavy, double now)
    {
        if (!StunBar || !StunContract || !_trackedHits.TryGetValue(i, out var t) || t.At != now) return false;
        double bar = Math.Floor(MonsterBarThreshold(i)), all = MonsterStunThreshold(i), own = all / MonsterBarThreshold(i);
        poise.ShownAt(bar, now);
        if (heavy)
        {
            HitBuildupPoe2.Fill(t.Hit, HitBuildupPoe2.HeavyStun);
            poise.Shown = 0;
            return true;
        }
        // (Several parts of one hit share its byte.)
        ref byte sent = ref t.Hit[HitBuildupPoe2.At(t.Hit) + HitBuildupPoe2.HeavyStun];
        if (sent == HitBuildupPoe2.Full) return true;
        double before = Math.Max(0, poise.Shown - HitBuildupPoe2.Gain(sent, scale, bar, own));
        sent = HitBuildupPoe2.EncodeUpTo(HitBuildupPoe2.Decode(sent) + share, Math.Min(poise.Buildup / all * bar, bar - 1) - before, scale, bar, own);
        poise.Shown = before + HitBuildupPoe2.Gain(sent, scale, bar, own);
        return true;
    }

    // The further quality of Hailstorm Rounds and Lunar Assault: the skill's own freezes last longer, multiplied.
    private double OwnFreezeMore(uint skillId) =>
        QualityGifts && skillId != 0 ? Math.Max(0, 1 + SkillStatBag(skillId).GetValueOrDefault("active_skill_freeze_duration_+%_final") / 100.0) : 1;

    // How long a freeze of the player's skill lasts: the base with virtual_freeze_duration_+% and the supports' on it.
    private double FreezeLasts(uint skillId, int? i, double now) => Poe2AilmentConstants.FreezeSeconds * (_hitBy is not null ? 1 : OwnFreezeMore(skillId) * GemModifiers(skillId).AilmentDurationOf(AilmentPoe2.Freeze,
        HitStats ? Poe2HitStats.DurationIncrease(AilmentPoe2.Freeze, id => S(CombatStatsLocked(now), id) + (i is int on ? AddedAgainst(on, id, now) : 0), bow: MainHand?.Wieldable == 6) + OwnAilmentDuration(skillId, AilmentPoe2.Freeze) : 0));

    // A spell hit's cold and lightning on the i-th monster (with the bar): freeze and electrocute build-up, their bytes,
    // and a full bar's freeze or electrocution.
    private IEnumerable<byte[]> BarColdLightning(int i, double cold, double lightning, double freezeMore, bool canElectrocute,
        double electrocuteMore, uint skillId, double now)
    {
        if (i >= _monsters.Count || _monsterLife[i] <= 0 || BossTakesNone(i, now)) yield break;
        // The client knows this one of the monster's modifiers (TellThresholds) and divides by it itself, so the byte is without it.
        double overwhelmed = OverwhelmingFactor(i, "ailment", now), threshold = MonsterBarThreshold(i) * overwhelmed;
        if (cold > 0 && now >= SpellAilmentOf(i).FrozenUntil && !ConsumedLately(i, "frozen", now))
        {
            double freezeAt = threshold * FreezeThresholdFactor(i, now), share = cold * Math.Max(0, freezeMore) / freezeAt;
            StampBuildup(i, HitBuildupPoe2.Freeze, share * overwhelmed, now);
            var bar = _freezeBars.TryGetValue(i, out var f) ? f : _freezeBars[i] = new Bar();
            if (bar.Add(share * freezeAt * Poe2AilmentConstants.FreezeDamageScale / ThresholdModifiersOf(i).Factor(now), freezeAt * ImmobilisesAt, now, MarkedFrom(i, now)))
            {
                ThresholdModifiersOf(i).Add(Poe2AilmentConstants.FreezeThresholdModifier, Poe2AilmentConstants.FreezeModifierSeconds, now);
                double frozen = FreezeLasts(skillId, i, now) * (_hitBy is null ? DaggerFreezeMore() : 1);
                SpellFreeze(i, now + frozen);
                NoteFreeze(i, skillId);
                foreach (var m in ApplyBuff(MonsterId(i), "frozen", frozen, now, skillId)) yield return m;
                foreach (var m in CombatFrenzyCharge(now)) yield return m;
                GainEnergy(EnergyOnFreeze, PowerOf(i), skillId, i, now);
            }
        }
        if (lightning > 0 && (canElectrocute || ArrowRodOn(i, now) || HasBuff(MonsterId(i), ElectrocutedByAll, now)) && !MonsterElectrocuted(i, now) && !ConsumedLately(i, "electrocuted", now))
        {
            double share = lightning * Math.Max(0, electrocuteMore) * ElectrocuteBuildup(i, now) / threshold;
            StampBuildup(i, HitBuildupPoe2.Electrocute, share * overwhelmed, now);
            var bar = _electrocuteBars.TryGetValue(i, out var e) ? e : _electrocuteBars[i] = new Bar();
            if (bar.Add(share * threshold * Poe2AilmentConstants.ElectrocuteDamageScale / ThresholdModifiersOf(i).Factor(now), threshold * ImmobilisesAt, now, MarkedFrom(i, now)))
            {
                ThresholdModifiersOf(i).Add(Poe2AilmentConstants.ElectrocuteThresholdModifier, Poe2AilmentConstants.ElectrocuteModifierSeconds, now);
                foreach (var m in Electrocute(i, now, skillId)) yield return m;
            }
        }
    }

    // Electrocuted: held as by a heavy stun (the swing lost, the walk stopped) for ElectrocuteDuration; is_electrocuted on.
    internal IEnumerable<byte[]> Electrocute(int i, double now, uint skillId = 0)
    {
        foreach (var m in OnElectrocuted(i, now)) yield return m;
        double seconds = Poe2AilmentConstants.ElectrocuteSeconds * Longer("electrocute_duration_+%") * Math.Max(0, 1 + GemModifiers(skillId).Stat("active_skill_electrocute_duration_+%_final") / 100.0), until = now + seconds;   // 0x142785210
        NoteJolts(i, skillId, seconds, now);
        _voltaicDeath.Remove(i);
        NoteElectrocution(i);
        bool shown = _electrocutedUntil.ContainsKey(i);
        _electrocutedUntil[i] = until;
        if (i < _monsterStates.Length)
        {
            var s = _monsterStates[i];
            (s.Hit, s.Curse) = (null, null);
            s.FreeAt = Math.Max(s.FreeAt, until);
            s.NextDecision = Math.Max(s.NextDecision, until);
            if (s.Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), s.Walk, stop, now);
        }
        if (StunMessages)
            yield return StunPoe2.ActorAnimation(MonsterId(i), (float)seconds, ElectrocuteAnimation, StunPoe2.Interruption.Electrocution);
        if (!shown) yield return InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(IsElectrocutedKey, 1)]);
    }

    // Electrocutions that ended: is_electrocuted back to 0 (called from StunTick).
    private IEnumerable<byte[]> StunBarTick(double now)
    {
        if (_electrocutedUntil.Count == 0) yield break;
        foreach (var (i, until) in _electrocutedUntil.ToList())
        {
            if (now < until) continue;
            _electrocutedUntil.Remove(i);
            if (i < _monsters.Count) yield return InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(IsElectrocutedKey, 0)]);
        }
    }

    private const string SupportFreezeMore = "support_hypothermia_hit_damage_freeze_multiplier_+%_final";

    // A hit's build-up stats: freeze multiplier, and whether (and how much) its lightning electrocutes.
    private static (double FreezeMore, bool CanElectrocute, double ElectrocuteMore) BarStats(Func<string, int> stat, Func<string, bool> flag, SkillModifiers mods)
    {
        int electrocutes = stat("active_skill_electrocutes_as_though_dealt_damage_+%_final");
        bool can = flag("base_lightning_damage_can_electrocute") || electrocutes != 0
            || flag("always_electrocute") || mods.Stat("base_lightning_damage_can_electrocute") != 0;
        return ((1 + stat("active_skill_hit_damage_freeze_multiplier_+%_final") / 100.0) * (1 + mods.Stat(SupportFreezeMore) / 100.0), can,
            (1 + electrocutes / 100.0) / Math.Max(0.01, 1 + stat("electrocute_threshold_+%_final") / 100.0));   // the enemy's threshold against this skill (inferred: the stat has no text)
    }
}
