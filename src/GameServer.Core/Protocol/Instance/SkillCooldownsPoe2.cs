using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A skill's cooldown as the client and the server both work it out (PORTING-POE2.md, wave 83): the base time of one
/// use (<paramref name="BaseMs"/>), how many uses it stores (<paramref name="Uses"/>), and the recovery percentage that
/// sets how fast a spent use comes back (<paramref name="RecoveryPercent"/>: the rate is (100 + it) / 100, as the
/// client's 0x141e9c070 stores it). <see cref="None"/> for a skill without a cooldown.
/// </summary>
public readonly record struct SkillCooldownPoe2(int BaseMs, int Uses, int RecoveryPercent)
{
    public static SkillCooldownPoe2 None => default;

    /// <summary>Whether the skill has a cooldown at all (a base time above 0).</summary>
    public bool HasCooldown => BaseMs > 0;

    /// <summary>Its supports took the last use: "This can cause the Skill to become unusable if it has no Cooldown uses" (Multitrap).</summary>
    public bool NoUses { get; init; }

    /// <summary>Whether such a skill is refused (<c>Game_POE2_NO_USES=0</c>: it keeps one use).</summary>
    public static bool NoUsesRefused { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_NO_USES") != "0";

    /// <summary>The base time of one use in seconds.</summary>
    public double BaseSeconds => BaseMs / 1000.0;

    /// <summary>Base seconds recovered per second: (100 + recovery %) / 100; at or below −100 % a spent use stalls
    /// (the client's rate is 0 too).</summary>
    public double Rate => Math.Max(0, (100 + RecoveryPercent) / 100.0);

    /// <summary>Stats key of <c>base_cooldown_count</c> (Stats row 17276 + 1, build 26744644).</summary>
    public static uint BaseCooldownCountStat => 0x4252u;

    /// <summary>Stats key of <c>virtual_total_cooldown_count</c> (row 17277 + 1). The client keeps a cooldown record for a
    /// skill only when its stats have it above 0 (0x141e98f40, 0x141e99040: the stat is read first, then the records at
    /// manager +0x160 are searched).</summary>
    public static uint TotalCooldownCountStat => 0x4253u;

    /// <summary>Stats key of <c>virtual_cooldown_speed_+%</c> (row 3225 + 1): the recovery percentage the client's
    /// consume-a-use 0x141e98600 passes to 0x141e9c070 (unless the skill has skill_cooldown_is_4_seconds or
    /// skill_cooldown_time_override_ms).</summary>
    public static uint CooldownSpeedStat => 0xc7du;

    /// <summary>Stats key of <c>base_cooldown_speed_+%</c> (row 3224 + 1): the player's own recovery (passives, items),
    /// which reaches the Stats component through the sheet's extra stats.</summary>
    public static uint BaseCooldownSpeedStat => 0xc7cu;

    // The supports' (and the skill's own) stats the cooldown reads: the flat added time (0x171f base_cooldown_modifier_ms,
    // the client's 0x171e virtual one in 0x141e9bf30), the extra uses (base_added_cooldown_count), the fixed 4 s and the
    // override (0x141e94d90: skill_cooldown_is_4_seconds → 4000, else skill_cooldown_time_override_ms, else skill +0xe8).
    /// <summary>The player's own milliseconds to every skill's cooldown (Temporalis).</summary>
    public const string PlayerModifierMs = "unique_cooldown_modifier_ms";

    const string OwnRecovery = "base_cooldown_speed_+%", AddedMs = "base_cooldown_modifier_ms", AddedUses = "base_added_cooldown_count",
        DoubleUses = "support_double_number_of_cooldown_uses", FourSeconds = "skill_cooldown_is_4_seconds", Override = "skill_cooldown_time_override_ms";

    /// <summary>
    /// The cooldown of a gem level (<paramref name="combat"/>: GEPL Cooldown and StoredUses) with its supports
    /// (<paramref name="supports"/>: recovery increases and "more", Hourglass's own cooldown, added time and uses) and
    /// the player's own recovery percentage (<paramref name="playerRecoveryPercent"/>, base_cooldown_speed_+%).
    /// A skill without a GEPL cooldown gets the supports' (Hourglass: 10 s; Breachlord's Amalgam: 6 s and three uses). Increases add up; "more" multiplies the
    /// rate, and the result is sent and kept as one percentage, as the client takes it.
    /// </summary>
    public static SkillCooldownPoe2 Of(Poe2Gems.Combat? combat, SkillModifiers? supports = null, int playerRecoveryPercent = 0,
        IReadOnlyDictionary<string, int>? skillStats = null, int addedUses = 0, int playerModifierMs = 0)
    {
        supports ??= new SkillModifiers();
        int Stat(string name) => supports.Stat(name) + (skillStats?.GetValueOrDefault(name) ?? 0);
        int baseMs = Stat(FourSeconds) != 0 ? 4000
            : Stat(Override) is > 0 and var o ? o
            : combat?.CooldownMs ?? 0;
        int own = combat?.Uses ?? 0;
        // One more of the gem's further quality (Concussive Trap); the levels have the uses for themselves.
        if (InstanceSessionPoe2.QualityGifts) own += skillStats?.GetValueOrDefault("base_cooldown_count") ?? 0;
        if (baseMs <= 0) (baseMs, own) = (supports.AddedCooldownMs, Math.Max(own, supports.AddedCooldownUses));
        if (baseMs <= 0) return None;
        baseMs = Math.Max(0, baseMs + Stat(AddedMs));
        // "Skills have {0} seconds to Cooldown": never under a tenth of a second, as the client works it out.
        if (playerModifierMs != 0 && baseMs > 0) baseMs = Math.Max(100, baseMs + playerModifierMs);
        if (baseMs <= 0) return None;
        // Second Wind doubles them all, the added ones too (virtual_total_cooldown_count 0x142793cc0).
        int added = Stat(AddedUses) + supports.Stats.GetValueOrDefault(AddedUnlessInstant) + addedUses, uses = Math.Max(1, own + added) * (Stat(DoubleUses) != 0 ? 2 : 1);
        // The gem's own, of its quality (the grenades, Emergency Reload), is one more increase.
        double rate = Math.Max(0, 1 + (supports.CooldownRecoveryIncrease + playerRecoveryPercent + (skillStats?.GetValueOrDefault(OwnRecovery) ?? 0)) / 100.0) * supports.CooldownRecoveryMore;
        // The client's percentage is an integer (EDX in 0x141e98600 → 0x141e9c070); bounded so 100 + it cannot overflow.
        int percent = (int)Math.Clamp(Math.Round((rate - 1) * 100, MidpointRounding.AwayFromZero), -100, 1_000_000);
        return new(baseMs, uses, percent) { NoUses = NoUsesRefused && Math.Max(1, own) + added <= 0 };
    }

    /// <summary>"Non-Instant Skills with Cooldowns have +{0} Cooldown Use".</summary>
    public const string AddedUnlessInstant = "added_cooldown_count_if_not_instant";

    /// <summary>The uses the player's stats add to a skill's cooldown (virtual_added_cooldown_count 0x1427d9e80).</summary>
    public static int PlayerAddedUses(IReadOnlyDictionary<string, int>? player, Poe2Gems.Gem? gem) =>
        gem is null || gem.Effect.Is("Instant") ? 0 : player?.GetValueOrDefault(AddedUnlessInstant) ?? 0;

    /// <summary>A gem level's own stats of its main stat set: the effect's constant stats plus the level's (the
    /// cooldown's fixed 4 s, override, added time and uses can be either).</summary>
    public static IReadOnlyDictionary<string, int> SkillStats(Poe2Gems.Gem gem, int level)
    {
        var d = new Dictionary<string, int>();
        if (gem.Effect.Sets is [var main, ..]) foreach (var (k, v) in main.Stats) d[k] = v;
        if (gem.At(level)?.Combat?.Sets?.FirstOrDefault(s => s.Set == 0) is { } set)
            foreach (var (k, v) in set.Stats) d[k] = d.GetValueOrDefault(k) + v;
        return d;
    }

    /// <summary>
    /// The stats a skill record carries so that the client keeps and shows this cooldown: base_cooldown_count and
    /// virtual_total_cooldown_count (the uses; without the latter the client keeps no record and the bar never sweeps)
    /// and virtual_cooldown_speed_+% when it is not 0. The base time goes in the record's third u32 (skill +0xe8,
    /// <see cref="GrantedSkillPoe2.CooldownMs"/>). Empty without a cooldown.
    /// </summary>
    public IReadOnlyList<(uint Key, int Value)> RecordStats() => !HasCooldown ? [] :
    [
        (BaseCooldownCountStat, Uses), (TotalCooldownCountStat, Uses),
        .. RecoveryPercent != 0 ? new[] { (CooldownSpeedStat, RecoveryPercent) } : [],
        .. TellsTheTime ? new[] { (HasCooldownStat, 1), (CooldownTimeStat, BaseMs) } : [],
    ];

    /// <summary>1.0.1's <c>virtual_skill_has_cooldown</c> and <c>skill_cooldown_time_ms</c>. That client looks for a skill's cooldown record only with
    /// the first above 0 (0x1422bb1f0), makes none without both (0x1422bc82d) and takes the time of a use from the second (0x14223cc85), no longer
    /// from the record's third u32.</summary>
    public const uint HasCooldownStat = 0x75e6, CooldownTimeStat = 0x25fc;

    /// <summary>Whether they are told: env <c>Game_POE2_COOLDOWN_TIME</c>, on unless "0" (then no skill has a cooldown for the 1.0.1 client).</summary>
    public static bool TellsTheTime { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COOLDOWN_TIME") != "0";

    /// <summary>The bypass type of a skill whose cooldown nothing bypasses. Every one of about 11,400 skill records recorded on the official
    /// server, 28 Dec, 1.0.1, has it.</summary>
    public const byte NoBypass = 5;

    /// <summary>GrantedEffectsPerLevel CooldownBypassType of a granted effect, by which the client lets a use past the cooldown: 1 while there is a
    /// removable endurance charge (or Enraged Warcry's Rage), 2 a frenzy charge, <see cref="NoBypass"/> for all others. The client takes it from
    /// the skill's record alone (1.0.1: +0xec, 0x1422b6e10), and its key press asks it (0x1401df960, 0x14223c180, 0x14223c8e0).</summary>
    public static byte BypassOf(string? effectId) => effectId is null ? NoBypass : InstanceSessionPoe2.EnduranceBypasses.Contains(effectId) ? (byte)1
        : effectId == InstanceSessionPoe2.IceTipped ? (byte)2 : NoBypass;

    /// <summary>Whether the records say it: env <c>Game_POE2_COOLDOWN_BYPASS</c>, on unless "0" (then 0, with which the client never sends a use
    /// past the cooldown).</summary>
    public static bool TellsTheBypass { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COOLDOWN_BYPASS") != "0";
}

/// <summary>
/// The server's copy of the client's cooldown records (PORTING-POE2.md, wave 83). A use spends one of the skill's
/// stored uses: an entry of remaining base seconds and the rate the use had when it was spent (the client keeps each
/// entry's rate, 0x141e9c070: {remaining, total, (100 + %) / 100, flags}); only the oldest entry recovers, so the uses
/// come back one at a time. A skill is ready while fewer entries recover than it has uses. The times
/// are the game's, which stand still during a pause. Not thread-safe: the session's lock guards it.
/// </summary>
public sealed class SkillCooldownsPoe2
{
    /// <summary>How early a use is still taken (seconds): the client's own record ends a frame or a rounding earlier
    /// than the server's; refusing it would leave the client's action without the server's echo (ours).</summary>
    public const double Grace = 0.05;

    sealed class Entry(double remaining, double total, double rate)
    {
        public double Remaining = remaining;
        public readonly double Total = total;
        public readonly double Rate = rate;
    }

    sealed class Record
    {
        public readonly List<Entry> Entries = [];
        public double Clock;
    }

    readonly Dictionary<uint, Record> _records = [];

    // The oldest entry recovers from the record's clock to now; when it ends, the next starts with the time left over.
    static void Advance(Record r, double now)
    {
        double dt = now - r.Clock;
        r.Clock = Math.Max(r.Clock, now);
        while (dt > 0 && r.Entries.Count > 0)
        {
            var e = r.Entries[0];
            if (e.Rate <= 0) return;                              // a stalled use holds the others back too
            double needed = e.Remaining / e.Rate;
            if (needed > dt) { e.Remaining -= dt * e.Rate; return; }
            dt -= needed;
            r.Entries.RemoveAt(0);
        }
    }

    Record? Get(uint skillId, double now)
    {
        if (!_records.TryGetValue(skillId, out var r)) return null;
        Advance(r, now);
        return r;
    }

    /// <summary>How many of its uses the skill has at <paramref name="now"/> (all of them without a cooldown).</summary>
    public int UsesLeft(uint skillId, SkillCooldownPoe2 cooldown, double now) =>
        !cooldown.HasCooldown ? int.MaxValue : cooldown.NoUses ? 0 : Math.Max(0, cooldown.Uses - (Get(skillId, now)?.Entries.Count ?? 0));

    /// <summary>Whether the skill can be used at <paramref name="now"/>: no cooldown, a use left, or the next one back
    /// within <see cref="Grace"/>.</summary>
    public bool Ready(uint skillId, SkillCooldownPoe2 cooldown, double now)
    {
        if (cooldown.NoUses) return false;
        if (!cooldown.HasCooldown || Get(skillId, now) is not { } r || r.Entries.Count < cooldown.Uses) return true;
        // Uses can be fewer than the entries (a support taken out since): every entry beyond the uses must end first.
        if (r.Entries.Count > cooldown.Uses) return false;
        var e = r.Entries[0];
        return e.Rate > 0 && r.Clock + e.Remaining / e.Rate - now <= Grace;
    }

    /// <summary>Spends one use at <paramref name="now"/> (it comes back after the others in front of it); false, and
    /// nothing spent, when none is left. A skill without a cooldown always succeeds.</summary>
    public bool TrySpend(uint skillId, SkillCooldownPoe2 cooldown, double now)
    {
        if (!cooldown.HasCooldown) return true;
        if (!Ready(skillId, cooldown, now)) return false;
        if (!_records.TryGetValue(skillId, out var r)) _records[skillId] = r = new Record { Clock = now };
        Advance(r, now);
        if (r.Entries.Count >= cooldown.Uses) r.Entries.RemoveAt(0);   // the one back within the grace
        r.Entries.Add(new Entry(cooldown.BaseSeconds, cooldown.BaseSeconds, cooldown.Rate));
        return true;
    }

    /// <summary>A use past the cooldown (a charge or Rage paid for it): the oldest running entry starts anew with the whole time, when
    /// that is longer than what it has left (0x1422a504e). No entry is added.</summary>
    public void Restart(uint skillId, SkillCooldownPoe2 cooldown, double now)
    {
        if (cooldown.HasCooldown && Get(skillId, now) is { Entries.Count: > 0 } r && cooldown.BaseSeconds > r.Entries[0].Remaining)
            r.Entries[0] = new Entry(cooldown.BaseSeconds, cooldown.BaseSeconds, cooldown.Rate);
    }

    /// <summary>The running cooldown stands still for so long from now on; negative: it goes on that much earlier.</summary>
    public void Hold(uint skillId, double seconds, double now)
    {
        if (Get(skillId, now) is { Entries.Count: > 0 } r) r.Entries[0].Remaining += seconds * r.Entries[0].Rate;
    }

    /// <summary>Gives back the newest spent use (an action the server cancelled before it ran).</summary>
    public void Refund(uint skillId, double now)
    {
        if (Get(skillId, now) is not { Entries.Count: > 0 } r) return;
        r.Entries.RemoveAt(r.Entries.Count - 1);
        GivenBack.Add(skillId);
    }

    /// <summary>When the skill's next use is back, in the session's clock (null: one is free now).</summary>
    public double? NextReady(uint skillId, double now)
    {
        if (Get(skillId, now) is not { Entries.Count: > 0 } r) return null;
        var e = r.Entries[0];
        return e.Rate <= 0 ? double.PositiveInfinity : Math.Round(r.Clock + e.Remaining / e.Rate, 9);
    }

    /// <summary>In how many seconds the skill can be used (0: now, without <see cref="Ready"/>'s grace; infinite: a
    /// stalled use), without moving the recovery on: for a reader.</summary>
    public double PeekReadyIn(uint skillId, SkillCooldownPoe2 cooldown, double now)
    {
        if (!cooldown.HasCooldown || !_records.TryGetValue(skillId, out var r)) return 0;
        // The oldest entries end one after the other; with as many left as uses minus one, one use is free.
        double wait = 0;
        for (int k = 0; k <= r.Entries.Count - cooldown.Uses; k++)
            wait += r.Entries[k].Rate <= 0 ? double.PositiveInfinity : r.Entries[k].Remaining / r.Entries[k].Rate;
        return Math.Max(0, wait - Math.Max(0, now - r.Clock));
    }

    /// <summary>In how many seconds the next spent use is back, though others may be free (0: none is spent; infinite: it stalls). Only looks.</summary>
    public double PeekNextUseIn(uint skillId, double now)
    {
        if (!_records.TryGetValue(skillId, out var r)) return 0;
        double passed = Math.Max(0, now - r.Clock), wait = 0;
        foreach (var e in r.Entries)
            if ((wait += e.Rate <= 0 ? double.PositiveInfinity : e.Remaining / e.Rate) > passed) return wait - passed;
        return 0;
    }

    /// <summary>As <see cref="UsesLeft"/>, but only looks: the record keeps its clock.</summary>
    public int PeekUsesLeft(uint skillId, SkillCooldownPoe2 cooldown, double now)
    {
        if (!cooldown.HasCooldown) return int.MaxValue;
        if (!_records.TryGetValue(skillId, out var r)) return cooldown.Uses;
        double passed = Math.Max(0, now - r.Clock), wait = 0;
        int back = r.Entries.TakeWhile(e => e.Rate > 0 && (wait += e.Remaining / e.Rate) <= passed).Count();
        return Math.Max(0, cooldown.Uses - (r.Entries.Count - back));
    }

    /// <summary>The recovering uses at <paramref name="now"/>, oldest first: remaining and total base seconds, rate
    /// (as the client's entries hold them).</summary>
    public IReadOnlyList<(float Remaining, float Total, float Rate)> Entries(uint skillId, double now) =>
        Get(skillId, now) is { } r ? [.. r.Entries.Select(e => ((float)e.Remaining, (float)e.Total, (float)e.Rate))] : [];

    /// <summary>The skills with recovering uses.</summary>
    public IEnumerable<uint> Skills => _records.Where(r => r.Value.Entries.Count > 0).Select(r => r.Key);

    /// <summary><paramref name="seconds"/> in which the cooldowns of these skills do not recover (Stealth). A pause needs none: the game clock stands.</summary>
    public void Shift(double seconds, Func<uint, bool>? which = null)
    {
        foreach (var (id, r) in _records) if (which?.Invoke(id) != false) r.Clock += seconds;
    }
    /// <summary>Every use back at once (a skill removed, a death's reset).</summary>
    public void Clear(uint? skillId = null)
    {
        foreach (var (id, r) in _records.Where(r => skillId is null || r.Key == skillId)) GivenBack.AddRange(Enumerable.Repeat(id, r.Entries.Count));
        if (skillId is uint one) _records.Remove(one); else _records.Clear();
    }

    /// <summary>The uses given back that the client was not told of yet, a skill once for each.</summary>
    internal readonly List<uint> GivenBack = [];

    /// <summary>S→C 0x342 on 1.0.1 (reader 0x142481cb0, handler 0x142549321 → 0x142224210): the object header, u8 (not read), u32 count, the skills'
    /// ids. The client takes the newest spent use of each away, and does nothing for a skill that has none.</summary>
    public static byte[] UsesGivenBack(uint objectId, IReadOnlyCollection<uint> skills)
    {
        var w = new Login.LoginWriter().U16(Poe2WireIds.OwnIds + 0x342).U32(objectId).U32(0).U8(0).U16(0).U8(0).U32((uint)skills.Count);
        foreach (uint skill in skills) w.U32(skill);
        return w.ToArray();
    }
}
