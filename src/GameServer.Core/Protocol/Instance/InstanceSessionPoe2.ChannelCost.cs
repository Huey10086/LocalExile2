using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a channelled skill costs while it goes on (GrantedEffects CostTypes "ManaPerMinute", "RagePerMinute" ..., gems.json
/// "perMinute"), as the 1.0 client counts it (build 27491293, measured under the emulator), each result to the nearest:
/// <list type="bullet">
/// <item>the base of each kind (mana 0x1427cf730, life 0x1427cfc30): the amount and the share of the maximum, times the
/// supports' cost multipliers; Sanguimancy adds the mana's base to the life's;</item>
/// <item>mana (0x1427d1bc0): that with the player's cost increases, the supports' cost final and the efficiencies as one divisor,
/// less the share paid in life;</item>
/// <item>life (0x1427d2750): its base and the share of the mana's base, with the general and the life cost's own increases and
/// efficiency; energy shield (0x1427d30b0), Rage (0x1427d0590) and Runic Ward (0x1427d3c90) with the general ones, Rage and Ward with their
/// own efficiency too;</item>
/// <item>the mana, life and Rage of a skill with attack_ / cast_speed_modifiers_apply_to_over_time_cost follow the speed modifiers,
/// not the gem's own attack speed.</item>
/// </list>
/// </summary>
public static class ChannelCostPoe2
{
    /// <summary>The five pools' costs a minute.</summary>
    public readonly record struct PerMinute(int Mana, int Life, int EnergyShield, int Rage, int Ward)
    {
        public bool None => this == default;

        /// <summary>What <paramref name="seconds"/> of it cost, to the nearest (0x1421efb10).</summary>
        public PerMinute For(double seconds)
        {
            int Of(int rate) => Round(rate * seconds / 60);
            return new(Of(Mana), Of(Life), Of(EnergyShield), Of(Rage), Of(Ward));
        }
    }

    /// <summary>"{0}% increased Rage Cost Efficiency": one divisor with the general one (0x1427d09bf).</summary>
    public const string RageEfficiency = "base_rage_cost_efficiency_+%";

    public const string FollowsAttackSpeed = "attack_speed_modifiers_apply_to_over_time_cost", FollowsCastSpeed = "cast_speed_modifiers_apply_to_over_time_cost";

    private static int Round(double x) => (int)Math.Round(x, MidpointRounding.AwayFromZero);

    /// <summary>The cost of a gem's level with its supports' and the player's modifiers; <paramref name="maximum"/>: the player's
    /// mana, life and energy shield, for a cost that is a share of them.</summary>
    public static PerMinute Of(Poe2Gems.Gem gem, int level, SkillModifiers m, IReadOnlyDictionary<string, int>? player, (int Mana, int Life, int EnergyShield) maximum)
    {
        if (gem.At(level)?.Combat?.PerMinute is not { Count: > 0 } costs) return default;
        int Own(string stat) => Poe2PassiveStats.Enabled ? player?.GetValueOrDefault(stat) ?? 0 : 0;
        long Base(string kind, int most) => costs.GetValueOrDefault(kind) + costs.GetValueOrDefault(kind + "Percent") * (long)most / 100;
        int Total(double amount) => Round(amount * Math.Round(m.SupportCostMultiplier * 10000) / 10000);
        static double By(int percent) => Math.Max(0, 1 + percent / 100.0);
        static double Over(int percent) => Math.Max(0.01, 1 + percent / 100.0);

        var main = gem.Effect.Sets is [var first, ..] ? first : null;
        bool attack = main?.Flags.Contains(FollowsAttackSpeed) == true;
        double speed = !attack && main?.Flags.Contains(FollowsCastSpeed) != true ? 1 : 1 / m.ActionTimeMultiplier(attack)
            * (attack ? By(main!.Stats.GetValueOrDefault("supplementary_stat_container_attack_speed_+%_final")) : 1);
        double final = m.SupportCostFinal, general = By(m.CostIncrease) * final / Over(m.CostEfficiency);

        double manaBase = Base("Mana", maximum.Mana);
        int mana = Total(manaBase), share = Poe2PassiveStats.LifeShareOfMana(player, m.LifeInsteadOfMana, gem.Effect.Types);
        int life = Total(Base("Life", maximum.Life) + (m.BaseLifeOfMana ? manaBase : 0)), ward = Total(Base("Ward", m.MaximumWard));
        return new(
            Round(mana * By(m.ManaCostIncrease) * (m.DoubledManaCost ? 2 : 1) * final * speed / Over(m.ManaCostEfficiency) * (100 - share) / 100),
            Round((life + mana * share / 100.0) * By(m.CostIncrease + Own("base_life_cost_+%")) * final * speed / Over(m.CostEfficiency + Own("base_life_cost_efficiency_+%"))),
            Round((Total(Base("ES", maximum.EnergyShield)) + mana * m.EnergyShieldOfMana / 100.0) * general),
            Round(Total(Base("Rage", 0)) * By(m.CostIncrease) * final * speed / Over(m.CostEfficiency + Own(RageEfficiency))),
            Round((ward + (mana + (m.BaseLifeOfMana ? Total(manaBase) : 0)) * m.WardOfCost / 100.0) * By(m.CostIncrease) * final / Over(m.CostEfficiency + m.WardCostEfficiency)));
    }

    /// <summary>The cost in a skill's record, by the keys the client's cost getter 0x14229dc10 reads.</summary>
    public static IEnumerable<(uint Key, int Value)> RecordStats(PerMinute cost, int baseMana)
    {
        if (cost.Mana > 0) { yield return (0x34ceu, baseMana); yield return (0x34d4u, cost.Mana); }
        if (cost.Life > 0) yield return (0x34d5u, cost.Life);
        if (cost.EnergyShield > 0) yield return (0x3521u, cost.EnergyShield);
        if (cost.Rage > 0) yield return (0x5da6u, cost.Rage);
        if (cost.Ward > 0) yield return (0x61bau, cost.Ward);
    }
}

// The running cost is taken in whole points while the skill is held, and while a channel let go early lasts its least time
// (inferred: the client asks for that much before it starts, 0x141c15530). It ends with the hold, a stun, a freeze and death; the
// skill's cost for the use itself is paid once, when the channel starts.
// Ours, not found in the client: a pool that runs out ends the channel as letting go does.
// Not counted as mana spent for what asks for that (0x141d7fee6 leaves the channels out of its own event; the rest is open).
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a channel costs what its data says a minute (env <c>Game_POE2_CHANNEL_COST</c>, on unless "0").</summary>
    public static bool ChannelCosts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHANNEL_COST") != "0";

    private (uint Skill, double From, double Began, double Least)? _runningCost;   // until when it is paid, when it began, its shortest time
    private readonly double[] _runningOwed = new double[5];   // less than a point of each pool

    /// <summary>What a skill costs a minute while it is channelled.</summary>
    internal ChannelCostPoe2.PerMinute SkillCostPerMinute(uint skillId) { lock (_lock) return RunningCostOf(skillId); }

    private ChannelCostPoe2.PerMinute RunningCostOf(uint skillId) =>
        !ChannelCosts || GemOf(skillId) is not { } g || g.Gem.At(g.Level)?.Combat?.PerMinute.Count is null or 0 || !g.Gem.Effect.Is("Channel") ? default
            : ChannelCostPoe2.Of(g.Gem, g.Level, GemModifiers(skillId), PassiveStatBag(), (_maximumMana, _maximumLife, _maximumEnergyShield));

    // A skill whose channel goes on: its next action is no new use.
    private bool RunsOn(uint skillId) => _runningCost?.Skill == skillId && _held?.SkillId == skillId || skillId != 0 && _copyRunsOn == skillId;

    private void BeginRunningCost(uint skillId, double at)
    {
        if (_runningCost?.Skill == skillId || RunningCostOf(skillId).None) return;
        _runningCost = (skillId, at, at, LeastChannel(skillId));
        Array.Clear(_runningOwed);
    }

    private void CutRunningCost() => _runningCost = null;

    // Whether the pools hold the use's own cost and what its shortest channel costs, which the client asks for too.
    private bool AffordsChannel(uint skillId)
    {
        if (RunningCostOf(skillId) is not { None: false } rate) return true;
        var least = rate.For(ShortestChannel(skillId));
        var (mana, life, shield) = GemCombat(skillId) is { } combat ? Poe2PassiveStats.Costs(PassiveStatBag(), combat, GemOf(skillId)?.Gem.Effect.Types) : default;
        life += least.Life;
        return _playerMana >= mana + least.Mana && (life == 0 || _playerLife > life) && _playerEnergyShield >= shield + least.EnergyShield
            && (_rage >= least.Rage || RageFreeSeconds(skillId) > 0) && _playerWard >= (GemCombat(skillId)?.Ward ?? 0) + least.Ward;
    }

    // The client's minimum_channel_time_ms (0x1427f8fc0): the base and the share of the attack's or the cast's time.
    private double ShortestChannel(uint skillId)
    {
        if (GemOf(skillId) is not { } g || g.Gem.Effect.Sets is not [var main, ..]) return 0;
        double seconds = main.Stats.GetValueOrDefault("base_minimum_channel_time_ms") / 1000.0;
        int ofAttack = main.Stats.GetValueOrDefault("channel_start_lock_cancelling_of_attack_time_%"), ofCast = main.Stats.GetValueOrDefault("channel_start_lock_cancelling_of_cast_time_%");
        if (ofAttack > 0 && _player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } skill && AttackPoe2.Of(skill) is { } weapon)
            seconds += ofAttack / 100.0 * (main.Flags.Contains("channel_start_lock_cancelling_scales_with_attack_speed")
                ? PlayerAttackClock(skillId, weapon, GemCombat(skillId)).Seconds : weapon.AttackMs / 1000.0);
        if (ofCast > 0)
            seconds += ofCast / 100.0 * (main.Flags.Contains("channel_start_lock_cancelling_scales_with_cast_speed")
                ? ActionSeconds(g.Gem.Effect, GemCombat(skillId), null) : BaseCastMs(g.Gem.Effect, GemCombat(skillId)) / 1000.0);
        return seconds;
    }

    private IEnumerable<byte[]> RunningCostTick(double now)
    {
        if (_runningCost is not { } run || _pausedAt is not null) return [];
        double until = _timed is { LetGo: { } let } t && t.Skill == run.Skill ? Math.Max(let, t.Start + t.Least) : now;
        if (_playerLife <= 0 || PlayerStunBlocks(now) || until == now && _held?.SkillId != run.Skill && _timed?.Skill != run.Skill && _fuelBurn?.SkillId != run.Skill && !Rampages(run.Skill, now) && !ChariotGoesOn(run.Skill, now) && !Breathes(run.Skill, now) && !OilBarrages(run.Skill, now))
        {
            _runningCost = null;
            return [];
        }
        now = Math.Min(now, until);
        if (now <= run.From) return [];
        _runningCost = run with { From = now };
        var rate = RunningCostOf(run.Skill);
        bool dry = false;
        int Due(int pool, int perMinute, int there, double free = 0)
        {
            _runningOwed[pool] += perMinute * Math.Max(0, now - Math.Max(run.From, run.Began + free)) / 60;
            int due = (int)(_runningOwed[pool] + 1e-9);
            _runningOwed[pool] -= due;
            if (due <= there) return due;
            dry = true;
            return Math.Max(0, there);
        }
        var sent = new List<byte[]>();
        int mana = Due(0, rate.Mana, _playerMana), life = Due(1, rate.Life, _playerLife - 1), shield = Due(2, rate.EnergyShield, _playerEnergyShield);
        double free = RageFreeSeconds(run.Skill);
        bool dryElse = dry;
        int rage = Due(3, (int)Math.Round(rate.Rage * BreathRage(run.Skill)), _rage, free);
        // One that owes no Rage at first (Rampage) can start with none (0x141c1f4a0) and lasts its shortest time; from then on it ends with
        // the last Rage. Inferred from "spending Rage is what prolongs it".
        if (free > 0) dry = dryElse || _rage - rage <= 0 && now >= run.Began + Math.Max(free, run.Least) - 1e-9;
        TakeRunning(run.Skill, [mana, life, shield, rage, Due(4, rate.Ward, _playerWard)], now, sent);
        if (!dry) return sent;
        _runningCost = null;
        if (_held?.SkillId != run.Skill) return sent;
        _held = null;
        sent.AddRange(ReleaseRegistered(now));
        return sent;
    }

    // One stroke of a channel that is not the player's own (the Reflection's), paid when it begins: false, and nothing taken, when a
    // pool does not hold it. By the stroke is ours: the data gives the rate alone. `owed`: less than a point of each pool.
    private bool PayStroke(uint skillId, double seconds, double[] owed, double now, List<byte[]> sent)
    {
        if (RunningCostOf(skillId) is not { None: false } rate) return true;
        int[] perMinute = [rate.Mana, rate.Life, rate.EnergyShield, rate.Rage, rate.Ward], there = [_playerMana, _playerLife - 1, _playerEnergyShield, _rage, _playerWard];
        double[] all = [.. perMinute.Select((p, k) => owed[k] + p * seconds / 60)];
        int[] due = [.. all.Select(a => (int)(a + 1e-9))];
        if (due.Where((d, k) => d > Math.Max(0, there[k])).Any()) return false;
        for (int k = 0; k < due.Length; k++) owed[k] = all[k] - due[k];
        TakeRunning(skillId, due, now, sent);
        return true;
    }

    // Takes these from mana, life, energy shield, Rage and Ward.
    private void TakeRunning(uint skillId, int[] due, double now, List<byte[]> sent)
    {
        void Told(string pool, int before, int after, int maximum, int cost, byte? id)
        {
            measure?.Emit("pool", now, PlayerId, PlayerId, new { pool, cause = "channel", before, after, maximum, cost }, skillId);
            sent.Add(id is { } kind ? InstanceCombatPoe2.LifeUpdate(PlayerId, after, kind) : InstanceCombatPoe2.LifeUpdate(PlayerId, after));
        }
        if (due[0] is > 0 and var mana) Told("mana", _playerMana, _playerMana -= mana, _maximumMana, mana, InstanceCombatPoe2.ManaPool);
        if (due[1] is > 0 and var life) Told("life", _playerLife, _playerLife -= life, _maximumLife, life, null);
        if (due[2] is > 0 and var shield)
            Told("es", _playerEnergyShield, _playerEnergyShield -= shield, _maximumEnergyShield, shield, InstanceCombatPoe2.EnergyShieldPool);
        if (due[3] is > 0 and var rage) SpendRage(rage, now, sent);
        if (due[4] is > 0 and var ward) SpendWard(ward, skillId, sent);
    }
}
