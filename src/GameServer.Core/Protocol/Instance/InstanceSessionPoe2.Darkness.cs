using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The rules of Darkness as the 1.0 client's calculators have them (build 27491293). Each is 0 without gets_darkness.</summary>
public static class DarknessPoe2
{
    /// <summary>GameConstants BaseMaximumDarkness, BaseDarknessDecayDelayMs, BaseDarknessLossPerMinute, BaseMoreDamagePerDarkness and
    /// BaseDarknessFromRemnants (rows 190 to 193, 196).</summary>
    public const int BaseMaximum = 30, LossDelayMs = 30000, LossPerMinute = 300, MorePerDarkness = 2, FromRemnant = 3;

    /// <summary>The Life component's pool of Darkness (constructor 0x1421e77da: +0x2e0, virtual_maximum_centi_darkness). It counts in
    /// hundredths, the stat current_darkness in whole ones.</summary>
    public const byte Pool = 6;

    /// <summary>Stats keys: current_darkness and gets_darkness, the server's to send (no table gives gets_darkness).</summary>
    public static uint CurrentStat => Poe2Build.Stat(0x6f5c);
    public static uint GetsStat => Poe2Build.Stat(0x6f6c);

    /// <summary>virtual_maximum_darkness (0x1427bd930).</summary>
    public static int Maximum(Func<string, int> stat) => Math.Max(0, (BaseMaximum + stat("maximum_darkness")) * (stat("maximum_darkness_is_doubled") != 0 ? 2 : 1));

    /// <summary>virtual_darkness_regeneration_rate_per_minute (0x1427bdad0), in whole Darkness.</summary>
    public static int RegenerationPerMinute(Func<string, int> stat, int maximum, bool critRecently) => stat("base_darkness_regeneration_per_minute")
        + stat("base_darkness_regeneration_rate_per_minute_%") * maximum / 100 + (critRecently ? stat("base_darkness_regeneration_per_minute_if_have_crit_recently") : 0);

    /// <summary>What a skill counts as having consumed (0x1427bd6eb): rounded once, after both factors.</summary>
    public static int Counted(int spent, int increased, int final) =>
        (int)Math.Round(spent * (Math.Max(0, 100 + increased) / 100.0) * (Math.Max(0, 100 + final) / 100.0), MidpointRounding.AwayFromZero);

    /// <summary>The "more" damage in percent for Darkness that counts as consumed (0x1427bd760).</summary>
    public static int MoreDamage(int counted) => Math.Max(0, counted) * MorePerDarkness;
}

/// <summary>
/// The player's Darkness (KeywordPopups Darkness; <see cref="DarknessPoe2"/>): at most 30, five lost a second once none was gained for 30 s,
/// all of it expended by an Ambushing attack for 2 % more damage each.
/// Ours: who has Darkness at all (a character with a skill, a support or a stat that names Darkness or makes Shades: the client only asks for
/// gets_darkness), and how it shares its space with Rage ("if there isn't space for both": together at most the larger maximum, and what is
/// gained drives the other out).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private double _darkness, _darknessHeldUntil, _darknessFrom = double.NaN;
    private int _darknessTold;                                          // in hundredths, as the client's pool has it
    private bool _darknessGranted;
    private readonly Queue<(double At, int Amount)> _darknessSpent = [], _darknessRemnants = [];

    /// <summary>The player's Darkness now, in whole ones.</summary>
    public int CurrentDarkness { get { lock (_lock) return (int)(_darkness + 1e-9); } }

    /// <summary>The most Darkness the player can have now; 0 for one without any.</summary>
    public int MaximumDarkness { get { lock (_lock) return MaximumDarknessLocked(); } }

    private int DarknessStat(string id) => PassiveStatBag().GetValueOrDefault(id);

    private int MaximumDarknessLocked() => GetsDarkness() ? DarknessPoe2.Maximum(DarknessStat) : 0;

    private bool GetsDarkness() => Poe2Build.Is100 && (_gems.Values.Any(g => NamesDarkness(g.Gem.Effect)) || _supports.Values.Any(s => s.Values.Any(g => NamesDarkness(g.Gem.Effect))) || PassiveStatBag().Keys.Any(k => k.Contains("darkness", StringComparison.Ordinal)));

    private static bool NamesDarkness(Poe2Gems.Effect effect) => effect.Is("CreatesShades")
        || effect.Sets?.Any(s => s.Stats.Keys.Concat(s.Flags).Any(k => k.Contains("darkness", StringComparison.Ordinal))) == true;

    /// <summary>Gives the player Darkness (fractions count).</summary>
    internal IEnumerable<byte[]> GainDarkness(double amount, double now)
    {
        if (amount <= 0 || _playerLife <= 0 || DarknessStat("base_cannot_gain_darkness") != 0) return [];
        int maximum = MaximumDarknessLocked();
        if (maximum == 0) return [];
        amount *= Math.Max(0, 100 + DarknessStat("darkness_gained_+%")) / 100.0 * Math.Max(0, 100 + DarknessStat(EclipseGain)) / 100.0;
        GainGloryFrom(GloryPerDarkness, Math.Min(amount, Math.Max(0, maximum - _darkness)) / 100.0, now);     // ours: what is really gained
        _darknessHeldUntil = now + DarknessPoe2.LossDelayMs / 1000.0;
        var sent = SetDarkness(Math.Min(maximum, _darkness + amount), now).ToList();
        int space = Math.Max(maximum, MaximumRageLocked()), over = _rage + (int)Math.Ceiling(_darkness - 1e-9) - space;
        if (over > 0 && _rage > 0) sent.AddRange(SetRage(Math.Max(0, _rage - over), now));
        return sent;
    }

    /// <summary>Takes up to <paramref name="most"/> whole Darkness and returns how much was really spent.</summary>
    internal int SpendDarkness(int most, double now, List<byte[]> sent)
    {
        int spent = Math.Min(most, (int)(_darkness + 1e-9));
        if (spent <= 0) return 0;
        _darknessSpent.Enqueue((now, spent));
        sent.AddRange(SetDarkness(_darkness - spent, now));
        sent.AddRange(InfuseDemons(spent, now));
        sent.AddRange(GainGuard(spent * DarknessStat(GuardPerDarkness), DarknessStat(GuardOfDarknessMs) / 1000.0, now));
        return spent;
    }

    private const string GrimBargainEffect = "GrimBargainPlayer", CloakOfDarknessEffect = "CloakOfDarknessPlayer",
        CountsAsMore = "skills_count_as_consuming_darkness_amount_+%", RegenerationAfterCritical = "base_darkness_regeneration_per_minute_if_have_crit_recently",
        GuardPerDarkness = "gain_X_guard_per_darkness_consumed", GuardOfDarknessMs = "guard_on_darkness_consumed_duration_ms", Granted = "skill_buff_grants_";

    // Grim Bargain and Cloak of Darkness: what their buffs (rows 3501, 3502) give the player. Ours: the Guard is for the Darkness really
    // spent, not for what the skill counts as having consumed.
    private IEnumerable<byte[]> DarknessGemsTick(double now) =>
        [.. GiveDarknessStats(GrimBargainEffect, now, (CountsAsMore, Poe2Build.Stat(0x7078)), (RegenerationAfterCritical, Poe2Build.Stat(0x733f))),
            .. GiveDarknessStats(CloakOfDarknessEffect, now, (GuardPerDarkness, Poe2Build.Stat(0x707c)), (GuardOfDarknessMs, Poe2Build.Stat(0x707e)))];

    private IEnumerable<byte[]> GiveDarknessStats(string effect, double now, params (string Id, uint Key)[] stats) =>
        StatsWhileOn(effect) is { } own ? GiveSpiritStats(effect, now, [.. stats.Select(x => (x.Id, x.Key, own.GetValueOrDefault(Granted + x.Id)))]) : GiveSpiritStats(effect, now);

    /// <summary>Leaves a remnant that gives 3 Darkness when it is collected.</summary>
    internal void LeaveDarknessRemnant((int X, int Y) cell, double seconds, uint skillId, double now) => LeaveRemnant(cell, seconds, skillId, now, at =>
    {
        _darknessRemnants.Enqueue((at, 1));
        return GainDarkness(RemnantGain(DarknessPoe2.FromRemnant, skillId), at).Concat(SetShadowcloak(_shadowcloak + RemnantGain(DarknessStat("darkness_remnants_you_create_grant_X_darkguard_stacks"), skillId), at));
    }, look: new(RemnantKindPoe2.Darkness));

    // Rage gained drives Darkness out in the same way.
    private IEnumerable<byte[]> RageCrowdsDarkness(double now)
    {
        if (_darkness <= 0) return [];
        double over = _rage + _darkness - Math.Max(MaximumDarknessLocked(), MaximumRageLocked());
        return over > 1e-9 ? SetDarkness(Math.Max(0, _darkness - over), now) : [];
    }

    private IEnumerable<byte[]> SetDarkness(double darkness, double now)
    {
        int before = (int)(_darkness + 1e-9);
        _darkness = darkness;
        int whole = (int)(_darkness + 1e-9), hundredths = (int)Math.Round(_darkness * 100);
        var sent = new List<byte[]>();
        if (hundredths != _darknessTold && Untried.Contains(DarknessPoolShown)) sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _darknessTold = hundredths, DarknessPoe2.Pool));
        if (whole != before)
        {
            ForgetCombatStats();
            measure?.Emit("pool", now, null, PlayerId, new { pool = "darkness", after = whole });
            sent.AddRange(InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(DarknessPoe2.CurrentStat, whole)]));
        }
        return sent;
    }

    private IEnumerable<byte[]> DarknessTick(double now)
    {
        double from = double.IsNaN(_darknessFrom) ? now : _darknessFrom;
        _darknessFrom = now;
        int maximum = MaximumDarknessLocked();
        var sent = new List<byte[]>();
        if (maximum > 0 != _darknessGranted)
        {
            _darknessGranted = maximum > 0;
            sent.AddRange(InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(DarknessPoe2.GetsStat, _darknessGranted ? 1 : 0)]));
        }
        if (_playerLife <= 0 || maximum == 0) return [.. sent, .. _darkness > 0 ? SetDarkness(0, now) : [], .. EclipseTick(now)];
        double regained = DarknessPoe2.RegenerationPerMinute(DarknessStat, maximum, now - _criticalAt < RecentlySeconds) / 60.0 * (now - from);
        if (regained > 0 && _darkness < maximum) sent.AddRange(GainDarkness(regained, now));
        double loss = DarknessStat("has_no_inherent_darkness_decay") != 0 ? 0 : DarknessPoe2.LossPerMinute / 60.0 * Math.Max(0, now - Math.Max(from, _darknessHeldUntil));
        loss += DarknessStat(EclipseLoss) / 60.0 * (now - from);
        if (_darkness > maximum || loss > 0 && _darkness > 0) sent.AddRange(SetDarkness(Math.Clamp(_darkness - loss, 0, maximum), now));
        sent.AddRange(EclipseTick(now));
        return sent;
    }

    // What came within the last seconds of a list of times and amounts.
    private static int Within(Queue<(double At, int Amount)> list, double seconds, double now)
    {
        while (list.TryPeek(out var first) && now - first.At >= seconds) list.Dequeue();
        return list.Sum(x => x.Amount);
    }
}
