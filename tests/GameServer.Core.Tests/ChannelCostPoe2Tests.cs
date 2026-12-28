using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What a channel costs a minute (InstanceSessionPoe2.ChannelCost.cs), with the real game data.</summary>
public class ChannelCostPoe2Tests
{
    static bool HasCosts => Has(PresetWorldPoe2.Gems.Gems.Any(g => g.At(1)?.Combat?.PerMinute.Count > 0), "gems.json has no costs per minute: run scripts/re/poe2/gems.py");

    // A caster's or an attacker's fight whose skills cost what they cost.
    static InstanceSessionPoe2 Paying(string effect, int level, string? support = null, int mana = 1000)
    {
        var s = Supported([effect], support, level, 3, Still(215, 200));
        s.Arrange("mana", 0.01, "off");
        s.Tick(0.9).ToList();
        WornStats.Set(s, "_maximumMana", 5000);
        s.SetPools(life: s.PlayerLife, mana: mana);
        return s;
    }

    static int Life(InstanceSessionPoe2 s) => s.PlayerLife;

    // Holds the skill from second 1 for so long; what of the pools is gone at each hundredth, but for what the same player
    // without the use regains.
    static List<(double At, double Mana, double Life)> Hold(string effect, int level, double seconds, double until, string? support = null, int mana = 1000,
        Action<InstanceSessionPoe2, double>? each = null)
    {
        InstanceSessionPoe2 s = Paying(effect, level, support, mana), idle = Paying(effect, level, support, mana);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 1);
        var gone = new List<(double, double, double)>();
        bool held = true;
        for (double t = 1.01; t < until; t += 0.01)
        {
            if (held && t >= 1 + seconds) { s.Handle(Release, t); held = false; }
            each?.Invoke(s, t);
            s.Tick(t).ToList();
            idle.Tick(t).ToList();
            gone.Add((t, idle.PlayerMana - s.PlayerMana, Life(idle) - Life(s)));
        }
        return gone;
    }

    static double At(List<(double At, double Mana, double Life)> gone, double t) => gone.Last(g => g.At <= t + 1e-6).Mana;
    static int Rate(string effect, int level, string kind = "Mana") => Gem(effect).At(level)!.Combat!.PerMinute[kind];

    public static TheoryData<string, int> Channels()
    {
        var all = new TheoryData<string, int>();
        foreach (string effect in new[] { "SnipePlayer", "GatheringStormPlayer", "DetonatingArrowPlayer", "CyclonePlayer", "BladePlungePlayer", "FlameblastPlayer", "VolcanoPlayer", "BonestormPlayer" })
            foreach (int level in new[] { 1, 20 }) all.Add(effect, level);
        return all;
    }

    [Theory]
    [MemberData(nameof(Channels))]
    public void A_channel_costs_its_mana_a_minute_while_it_is_held(string effect, int level)
    {
        if (!Ready || !HasCosts) return;
        double rate = Rate(effect, level) / 60.0;
        int use = Gem(effect).At(level)!.Combat!.Mana;              // Volcano's: once
        var gone = Hold(effect, level, 3, 6);
        Assert.InRange(At(gone, 2), use + rate - 2, use + rate + 2);
        Assert.InRange(At(gone, 3.99), use + 3 * rate - 2, use + 3 * rate + 2);
        Assert.InRange(At(gone, 5.9), At(gone, 4.02) - 2, At(gone, 4.02) + 2);      // nothing after it is let go
    }

    // Let go at once, it costs its shortest channel: the base and the share of the attack's time (minimum_channel_time_ms).
    [Theory]
    [InlineData("SnipePlayer", 1)]
    [InlineData("SnipePlayer", 20)]
    [InlineData("DetonatingArrowPlayer", 1)]
    [InlineData("DetonatingArrowPlayer", 20)]
    public void A_tap_costs_the_shortest_channel(string effect, int level)
    {
        if (!Ready || !HasCosts) return;
        // The attack's time at the gem's speed for Snipe, the weapon's own for Detonating Arrow, which lacks the flag.
        double faster = Gem(effect).Effect.Sets![0].Flags.Contains("channel_start_lock_cancelling_scales_with_attack_speed") ? Gem(effect).At(level)!.Combat!.AttackSpeed / 100.0 : 0;
        double attack = WeaponMs(effect) / 1000.0 / (1 + faster);
        double least = Gem(effect).Effect.Sets![0].Stats.GetValueOrDefault("base_minimum_channel_time_ms") / 1000.0 + attack * Data(effect, level, 0, "channel_start_lock_cancelling_of_attack_time_%") / 100.0;
        Assert.True(least > 0.1, $"{least}");
        // The staged arrow is not let go before its first stage (0x141c51750).
        var begun = Paying(effect, level, null, 1000);
        begun.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 1);
        if (begun.ChannelStages is [var first, ..]) least = Math.Max(least, first - 1);
        Assert.InRange(At(Hold(effect, level, 0.02, 4), 3.9), Rate(effect, level) / 60.0 * least - 1.5, Rate(effect, level) / 60.0 * least + 1.5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_supports_multiply_it(int level)
    {
        if (!Ready || !HasCosts) return;
        var support = PresetWorldPoe2.Gems.Gems.First(g => g is { Kind: Poe2Gems.SupportKind, SupportData: { } d } && d.At(1) is { CostMultiplier: >= 120 }
            && SupportsPoe2.Compatible(Gem("SnipePlayer"), [(g, 1)]).Any() && !d.At(1)!.Stats.Keys.Any(k => k.Contains("speed") || k.Contains("cost")));
        double times = support.SupportData!.At(1)!.CostMultiplier / 100.0;
        int expected = (int)Math.Round(Rate("SnipePlayer", level) * times, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, Paying("SnipePlayer", level, support.Effect.Id).SkillCostPerMinute(Skill).Mana);
        Assert.InRange(At(Hold("SnipePlayer", level, 3, 4, support.Effect.Id), 3.98), expected / 20.0 - 3, expected / 20.0 + 1);     // whole points, of 2.98 s
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Lifetap_takes_it_from_life(int level)
    {
        if (!Ready || !HasCosts) return;
        string tap = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Lifetap").Effect.Id;
        var cost = Paying("SnipePlayer", level, tap).SkillCostPerMinute(Skill);
        Assert.Equal(0, cost.Mana);
        Assert.True(cost.Life >= Rate("SnipePlayer", level), $"{cost}");
        var gone = Hold("SnipePlayer", level, 1.5, 2.45, tap);
        Assert.InRange(gone[^1].Mana, -1, 1);
        Assert.InRange(gone[^1].Life, cost.Life * 1.44 / 60 - 2, cost.Life * 1.45 / 60 + 2);
    }

    // Ours: an empty pool ends the channel as letting go does.
    [Fact]
    public void An_empty_pool_ends_it()
    {
        if (!Ready || !HasCosts) return;
        var s = Paying("CyclonePlayer", 20);
        WornStats.Set(s, "_maximumMana", 1);                        // it regains nothing to speak of
        s.SetPools(mana: 120);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 1);
        double? over = null;
        bool told = false;
        for (double t = 1.01; t < 6; t += 0.01)
        {
            told |= s.Tick(t).ToList().Any(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.FinishChannelId);
            Assert.True(s.PlayerMana >= 0);
            if (over is null && s.HeldSkillId is null) over = t;
        }
        Assert.InRange(over ?? 0, 1 + 120 * 60.0 / Rate("CyclonePlayer", 20) - 0.05, 1 + 120 * 60.0 / Rate("CyclonePlayer", 20) + 0.1);
        Assert.True(told);
    }

    [Fact]
    public void It_needs_the_mana_of_its_shortest_channel_to_start()
    {
        if (!Ready || !HasCosts) return;
        bool Starts(int mana)
        {
            var s = Paying("SnipePlayer", 20, mana: mana);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 0.9);
            return s.ChannelLeast is not null;
        }
        int least = 0;
        while (!Starts(least)) Assert.True(++least < 200);
        var up = Paying("SnipePlayer", 20);
        up.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 0.9);
        Assert.Equal((int)Math.Round(Rate("SnipePlayer", 20) * (up.ChannelLeast!.Value - 0.9) / 60, MidpointRounding.AwayFromZero), least);
    }

    // A freeze or a stun cuts it; the button still held, it begins anew after that.
    [Theory]
    [InlineData("SnipePlayer")]
    [InlineData("CyclonePlayer")]
    public void Nothing_is_taken_while_the_player_is_frozen(string effect)
    {
        if (!Ready || !HasCosts) return;
        double frozen = 0;
        var gone = Hold(effect, 20, 8, 7, mana: 3000, each: (s, t) => { if (frozen == 0 && t >= 2) { Call(s, "FreezePlayer", t); frozen = (double)Field(s, "_playerFrozenUntil")! - t; } });
        Assert.True(frozen > 0.3, $"{frozen}");
        double rate = Rate(effect, 20) / 60.0;
        Assert.InRange(At(gone, 2 + frozen - 0.02) - At(gone, 2.02), -1, 1);
        Assert.InRange(At(gone, 6.9) - At(gone, 2 + frozen + 0.1), (4.8 - frozen) * rate - 5, (4.8 - frozen) * rate + 5);
    }

    [Fact]
    public void Nothing_is_taken_from_the_dead()
    {
        if (!Ready || !HasCosts) return;
        var s = Paying("SnipePlayer", 20);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 12, 0), 1);
        for (double t = 1.01; t < 2; t += 0.01) s.Tick(t).ToList();
        s.SetPools(life: 0);
        s.Tick(2).ToList();
        int mana = s.PlayerMana;
        for (double t = 2.01; t < 4; t += 0.01) s.Tick(t).ToList();
        Assert.Equal(mana, s.PlayerMana);
    }

    // The client's own calculators for the same inputs (build 27491293, scripts' emulator).
    [Fact]
    public void Each_kind_is_counted_as_the_client_counts_it()
    {
        if (!Ready || !HasCosts) return;
        ChannelCostPoe2.PerMinute Of(string effect, string kind, int amount, SkillModifiers m, Dictionary<string, int>? player = null, int most = 0)
        {
            var gem = Gem(effect);
            gem = gem with { Levels = [.. gem.Levels.Select(l => l with { Combat = l.Combat! with { PerMinute = new Dictionary<string, int> { [kind] = amount } } })] };
            return ChannelCostPoe2.Of(gem, 1, m, player, (most, most, most));
        }
        const string Plain = "RunicReprievePlayer", Speedy = "SnipePlayer";         // without and with the attack speed's flag
        Assert.Equal(684, Of(Plain, "Mana", 526, new() { SupportCostMultiplier = 1.3 }).Mana);
        Assert.Equal(649, Of(Plain, "Mana", 526, new() { SupportCostMultiplier = 1.2345 }).Mana);
        Assert.Equal(962, Of(Plain, "ManaPercent", 60, new() { SupportCostMultiplier = 1.3 }, most: 1234).Mana);
        Assert.Equal(376, Of(Plain, "Mana", 526, new() { ManaCostEfficiency = 40 }).Mana);
        Assert.Equal((368, 158), Of(Plain, "Mana", 526, new() { LifeInsteadOfMana = 30 }) is var part ? (part.Mana, part.Life) : default);
        Assert.Equal(789, Of(Speedy, "Mana", 526, new() { AttackSpeedIncrease = 50 }).Mana);
        Assert.Equal(947, Of(Speedy, "Mana", 526, new() { AttackSpeedIncrease = 50, AttackSpeedMore = 1.2 }).Mana);
        Assert.Equal(526, Of(Plain, "Mana", 526, new() { AttackSpeedIncrease = 50 }).Mana);
        Assert.Equal(416, Of(Plain, "Life", 333, new() { CostIncrease = 15 }, new() { ["base_life_cost_+%"] = 10 }).Life);
        Assert.Equal(789, Of(Speedy, "Life", 526, new() { AttackSpeedIncrease = 50 }).Life);
        Assert.Equal(3000, Of(Plain, "LifePercent", 300, new(), most: 1000).Life);
        Assert.Equal(288, Of(Speedy, "ES", 300, new() { CostIncrease = 15, CostEfficiency = 20, AttackSpeedIncrease = 50 }).EnergyShield);
        Assert.Equal(498, Of(Plain, "Rage", 333, new() { SupportCostMultiplier = 1.3, CostIncrease = 15 }).Rage);
        Assert.Equal(500, Of(Speedy, "Rage", 333, new() { AttackSpeedIncrease = 50 }).Rage);
        Assert.Equal(208, Of(Plain, "Rage", 333, new() { CostEfficiency = 20 }, new() { ["base_rage_cost_efficiency_+%"] = 40 }).Rage);     // one divisor for both
        Assert.Equal(238, Of(Plain, "Ward", 333, new() { CostEfficiency = 20, WardCostEfficiency = 20 }).Ward);
        Assert.Equal(333, Of(Speedy, "Ward", 333, new() { AttackSpeedIncrease = 50 }).Ward);
        Assert.Equal(53, Of(Plain, "Mana", 526, new() { WardOfCost = 10 }).Ward);
    }

    // Both have cast_speed_modifiers_apply_to_over_time_cost, and more cast speed as their quality: they cost as much more a minute as they
    // are faster, on the server and in the record.
    [Theory]
    [InlineData("FlameblastPlayer", 1, 20)]
    [InlineData("FlameblastPlayer", 20, 20)]
    [InlineData("BonestormPlayer", 1, 10)]
    [InlineData("BonestormPlayer", 20, 10)]
    public void A_faster_channel_costs_more_a_minute(string effect, int level, int percent)
    {
        if (!Ready || !HasCosts) return;
        Assert.Contains(ChannelCostPoe2.FollowsCastSpeed, Gem(effect).Effect.Sets![0].Flags);
        foreach (int quality in new[] { 0, 20 })
        {
            int expected = (int)Math.Round(Rate(effect, level) * (quality == 0 ? 100 : 100 + percent) / 100m, MidpointRounding.AwayFromZero);
            var s = Qualified([effect], null, quality, level, 3, Still(215, 200));
            s.Arrange("mana", 0.02, "off");
            Assert.Equal(expected, s.SkillCostPerMinute(Skill).Mana);
            var gem = quality == 0 ? Gem(effect) : Gem(effect).WithQuality(quality);
            Assert.Contains((Protocol.Poe2Build.Stat(0x34d3), expected), InstanceGemsPoe2.Skill(gem, level, 0)!.Stats!);
        }
    }

    // The record the client asks: mana_cost_per_minute and its base.
    [Fact]
    public void The_client_is_told()
    {
        if (!Ready || !HasCosts) return;
        var stats = InstanceGemsPoe2.Skill(Gem("SnipePlayer"), 20, 0)!.Stats!;
        Assert.Contains((Protocol.Poe2Build.Stat(0x34d3), Rate("SnipePlayer", 20)), stats);
        Assert.Contains((Protocol.Poe2Build.Stat(0x34cd), Rate("SnipePlayer", 20)), stats);
    }
}
