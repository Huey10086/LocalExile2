using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Raise Shield, Parry's reach, Magma Barrier and Arcane Parry (InstanceSessionPoe2.ActiveBlock.cs).</summary>
public class ActiveBlockPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    [Fact]
    public void Bastion_of_Light_blinds_in_front_at_most_every_quarter_second()
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, null, 1,
            monsters: [Still(210, 1_000_000), Still(190, 1_000_000), Still(270, 1_000_000)]);
        WearOffHand(s, RaisesShield);
        s.CombatRules = true;
        s.BonusPlayerStats["inflict_blind_on_enemies_within_x_meters_while_shield_is_raised"] = 3;
        s.Tick(1.5);
        Assert.False(s.MonsterBlinded(0, 1.5));
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, 10, 0), 2);
        s.Tick(2.05);
        Assert.True(s.MonsterBlinded(0, 2.05));
        Assert.False(s.MonsterBlinded(1, 2.05));
        Assert.False(s.MonsterBlinded(2, 2.05));
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, -10, 0), 2.1);
        s.Tick(2.15);
        Assert.False(s.MonsterBlinded(1, 2.15));
        s.Tick(2.32);
        Assert.True(s.MonsterBlinded(1, 2.32));
    }

    [Theory]
    [Trait("Confirms", "ShieldBlockPlayer")]
    [InlineData(210, 200, true)]     // before the player
    [InlineData(200, 210, true)]     // 90 degrees: within half of 210
    [InlineData(196, 210, false)]    // 112 degrees: 105 and 0.1 radian is 110.7
    [InlineData(190, 200, false)]    // behind
    [InlineData(260, 200, true)]     // no distance is too far for a shield
    public void A_raised_shield_blocks_every_hit_from_before_the_player(int x, int y, bool blocks)
    {
        if (!Ready) return;
        var at = Still(x, 1_000_000) is var m ? m with { Object = m.Object with { GridY = y } } : null!;
        for (int seed = 0; seed < 5; seed++)
        {
            var s = Fight("RollingSlamPlayer", 1, null, 1, monsters: at);
            WearOffHand(s, RaisesShield);
            Assert.NotEqual(0, Enumerable.Range(0, 12).Sum(k => Struck(s, 0, 1 + k * 0.01, 5)));   // the shield down: some hit lands
            s.Arrange("heal", 1.5);
            HoldBlock(s, 10, 0, 2);
            int taken = Enumerable.Range(0, 12).Sum(k => Struck(s, 0, 2.3 + k * 0.01, 5));
            Assert.Equal(blocks, taken == 0);
            // Turned round with the skill held: the same the other way.
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, -10, 0), 2.5);
            s.Handle(Convert.FromHexString("01AC00"), 2.6);
            Run(s, 2.6, 3.2);
            Assert.NotEqual(0, Enumerable.Range(0, 12).Sum(k => Struck(s, 0, 3.3 + k * 0.01, 5)));   // let go
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ArcaneParryPlayer")]
    [InlineData(null, 0)]
    [InlineData("ArcaneParryPlayer", 40)]
    public void Parry_reaches_its_distance_and_farther_while_imbued(string? spirit, int more)
    {
        if (!Ready) return;
        bool Blocks(int away, double now, Poe2Monsters.ShotProjectile? shot = null)
        {
            var s = Fight("RollingSlamPlayer", 1, spirit, 1, monsters: Still(200 + away, 1_000_000));
            WearOffHand(s, Parries);
            Run(s, 1, now);
            HoldBlock(s, 10, 0, now);
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(5, 5, 1500, 2, 0, 0, Projectile: shot), now + 0.3, 0, true);
            return now + 0.3 - s.LastParry < 0.01;
        }
        // The first cell too far, with and without the 40 of the imbued one (after 4 s).
        int First(double now) => Enumerable.Range(5, 80).First(away => !Blocks(away, now));
        int plain = First(1.5);
        Assert.InRange(plain, 11, 22);     // 10 past both bodies
        Assert.Equal(plain + more, First(6));
        Assert.True(Blocks(60, 1.5, new Poe2Monsters.ShotProjectile("", 100, 2)));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MagmaBarrierPlayer")]
    [InlineData(1, 4, 6, 1.7)]
    [InlineData(20, 103, 155, 6.94)]
    public void Magma_Barrier_answers_a_block_every_four_seconds_and_gives_an_endurance_charge(int level, int low, int high, double share)
    {
        if (!Ready) return;
        foreach (bool on in new[] { false, true })
        {
            var s = Fight("RollingSlamPlayer", 1, on ? "MagmaBarrierPlayer" : null, level, monsters: [Still(210, 100_000_000), Still(190, 100_000_000), Still(245, 100_000_000)]);
            int bare = s.PlayerBlockChance(1);
            WearOffHand(s, RaisesShield);
            Run(s, 1, 1.5);
            var plain = Fight("RollingSlamPlayer", 1, null, level);
            WearOffHand(plain, RaisesShield);
            Assert.Equal(0, bare);
            Assert.Equal((int)(plain.PlayerBlockChance(1.5) * (on ? 1.25 : 1)), s.PlayerBlockChance(1.5), 1.0);
            var shield = ((int Armour, int Evasion))WornStats.Call(s, "OffHandDefences")!;
            Assert.True(shield.Armour > 100);
            HoldBlock(s, 10, 0, 2);
            var dealt = new List<int>();
            Struck(s, 0, 3);
            Run(s, 3, 3.2);
            Assert.Equal(0, 100_000_000 - s.MonsterLife(0));       // not imbued yet
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 3.2));
            for (double t = 6; t < 130; t += 4.2)
            {
                int[] before = [s.MonsterLife(0), s.MonsterLife(1), s.MonsterLife(2)];
                Struck(s, 0, t);
                Run(s, t, t + 0.2);
                dealt.Add(before[0] - s.MonsterLife(0));
                Struck(s, 0, t + 0.3);                              // expended: the next block does nothing
                Run(s, t + 0.3, t + 0.5);
                Assert.Equal(before[0] - dealt[^1], s.MonsterLife(0));
                Assert.Equal((before[1], before[2]), (s.MonsterLife(1), s.MonsterLife(2)));   // behind; too far
                if (dealt.Count == 1) Assert.Equal(on ? 1 : 0, s.Charges(ChargeTypePoe2.Endurance, t + 0.5));
                Run(s, t + 0.5, t + 4.2);
            }
            if (!on) { Assert.All(dealt, d => Assert.Equal(0, d)); continue; }
            var added = (Low: 5 * shield.Armour / 15 + 5 * shield.Evasion / 15, High: 7 * shield.Armour / 15 + 7 * shield.Evasion / 15);
            output.WriteLine($"{level}: {dealt.Min()}..{dealt.Max()}, shield {shield}");
            Assert.All(dealt, d => Assert.InRange(d, (low + added.Low) * share * 0.98, (high + added.High) * share * 2.02));   // critical hits double it
            Assert.InRange(dealt.Order().ElementAt(dealt.Count / 2), (low + added.Low) * share * 0.98, (high + added.High) * share * 1.02);
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ArcaneParryPlayer")]
    [InlineData(1, 3, 5, 1.1, 600)]
    [InlineData(20, 94, 141, 3.98, 900)]
    public void Arcane_Parry_sends_a_wave_that_parries_all_and_gives_mana_leech(int level, int low, int high, double share, int leech)
    {
        if (!Ready) return;
        foreach (bool on in new[] { false, true })
        {
            // The first strikes; the second stands out of the parry's blow and in the wave, the third past it.
            var s = Fight("RollingSlamPlayer", 1, on ? "ArcaneParryPlayer" : null, level, monsters: [Still(206, 100_000_000), Still(200 - 35, 100_000_000), Still(260, 100_000_000)]);
            WearOffHand(s, Parries);
            Run(s, 1, 2);
            HoldBlock(s, 10, 0, 2);
            var dealt = new List<int>();
            for (double t = 6; t < 130; t += 4.2)
            {
                int before = s.MonsterLife(1);
                Struck(s, 0, t);
                Run(s, t, t + 0.2);
                dealt.Add(before - s.MonsterLife(1));
                Assert.Equal((on, false), (s.MonsterParried(1, t + 0.2), s.MonsterParried(2, t + 0.2)));
                Assert.Equal(100_000_000, s.MonsterLife(2));
                Assert.Equal(on ? leech : 0, Stat(s, t + 3.9));
                Run(s, t + 0.2, t + 4.1);
                Assert.Equal(0, Stat(s, t + 4.1));                 // 4 s
            }
            if (!on) { Assert.All(dealt, d => Assert.Equal(0, d)); continue; }
            Assert.All(dealt, d => Assert.InRange(d, Math.Floor(low * share), high * share * 2.02 + 1));
            Assert.InRange(dealt.Order().ElementAt(dealt.Count / 2), Math.Floor(low * share), high * share + 1);
        }

        static int Stat(InstanceSessionPoe2 s, double now) => ((Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", now)!)
            .GetValueOrDefault("mana_leech_from_physical_main_hand_attack_damage_permyriad");
    }

    [Theory]
    [Trait("Confirms", "ArcaneParryPlayer")]
    [InlineData(600)]
    [InlineData(900)]
    public void The_arcane_imbuement_leeches_mana_of_the_main_hands_physical_damage(int permyriad)
    {
        if (!Ready) return;
        double Mana(bool on)
        {
            var s = Fight("RollingSlamPlayer", 1, null, 1);
            s.CombatRules = true;
            if (on) WornStats.Call(s, "GiveSpiritStats", "arcane_parry_buff", 1.0, new (string, uint, int)[] { ("mana_leech_from_physical_main_hand_attack_damage_permyriad", 0x6e16, permyriad) });
            WornStats.Call(s, "LeechFromHit", null, 0, 1000, 1.0, 1.0);
            return s.LeechLeft.Mana;
        }
        Assert.Equal(0, Mana(false));
        Assert.Equal(1000 * permyriad / 10000.0, Mana(true), 1.0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ShieldBlockPlayer")]
    public void A_hit_the_raised_shield_blocks_stuns_heavily_or_not_at_all()
    {
        if (!Ready) return;
        (int Light, int Heavy) Stuns(bool raised)
        {
            int light = 0, heavy = 0;
            for (int k = 0; k < 30; k++)
            {
                var s = Fight("RollingSlamPlayer", 1, null, 1);
                s.StunMessages = true;
                WearOffHand(s, RaisesShield);
                if (raised) HoldBlock(s, 10, 0, 2);
                foreach (double t in new[] { 2.5, 5 })             // the bar holds while the shield is up
                {
                    s.Arrange("heal", t);
                    Struck(s, 0, t, s.PlayerLife * 3 / 5);
                    if (s.PlayerHeavyStunned(t + 0.1)) heavy++;
                    else if (s.PlayerStunned(t + 0.1)) light++;
                    Run(s, t + 0.1, t + 2.5);
                }
            }
            output.WriteLine($"raised {raised}: {light} light, {heavy} heavy");
            return (light, heavy);
        }
        Assert.True(Stuns(false) is (> 0, 0));
        Assert.True(Stuns(true) is (0, > 0));
    }

    // It ends when its button is no longer what is held, whichever way that comes about.
    [Theory]
    [Trait("Confirms", "ShieldBlockPlayer")]
    [InlineData(RaisesShield, "held")]
    [InlineData(RaisesShield, "other set")]
    [InlineData(RaisesShield, "other item")]
    [InlineData(RaisesShield, "other skill")]
    [InlineData(RaisesShield, "death")]
    [InlineData(Parries, "held")]
    [InlineData(Parries, "other set")]
    [InlineData(Parries, "other item")]
    [InlineData(Parries, "other skill")]
    [InlineData(Parries, "death")]
    public void What_is_raised_falls_with_its_hold(ushort raises, string ends)
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, null, 1, monsters: Still(206, 100_000_000));
        WearOffHand(s, raises);
        HoldBlock(s, 10, 0, 2);
        Assert.Equal(0, Enumerable.Range(0, 12).Sum(k => Struck(s, 0, 2.3 + k * 0.01, 5)));
        var sent = new List<byte[]>();
        if (ends == "other set") sent.AddRange(s.Handle(Convert.FromHexString("00FE0001"), 2.5));
        else if (ends == "other item") Assert.True(s.Arrange("wear", 2.5, Mace + " + " + OffHandOf(raises == Parries ? RaisesShield : Parries).Id).Result.Ok);
        else if (ends == "death") WornStats.Set(s, "_playerLife", 0);
        else if (ends == "other skill")
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FirstGemSkillId, 6, 0), 2.5);
            s.Handle(Convert.FromHexString($"01AD00{InstanceGemsPoe2.FirstGemSkillId:X8}00"), 2.6);
        }
        for (double t = 2.6; t < 5; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        bool up = SkillsEastWorldPoe2.Field(s, "_block") is not null;
        Assert.Equal(ends == "held", up);
        if (ends == "death") return;
        Assert.Equal(ends == "held", s.HeldSkillId == Poe2StartingSkills.BlockingSkillId);
        Assert.Equal(up, Enumerable.Range(0, 12).Sum(k => Struck(s, 0, 5.1 + k * 0.01, 5)) == 0);
        // The client's channel is ended for it; another skill's action has replaced it there.
        Assert.Equal(ends.StartsWith("other ") && ends != "other skill" ? 1 : 0, sent.Count(m => m[0] == InstanceSkillsPoe2.FinishChannelId >> 8 && m[1] == (InstanceSkillsPoe2.FinishChannelId & 0xff)));
    }

    // A stun or a freeze cancels the client's channel (skill_cannot_be_interrupted is on no gem): nothing is raised until it is over,
    // then the button still held raises it with a new action.
    [Theory]
    [Trait("Confirms", "ShieldBlockPlayer")]
    [InlineData(RaisesShield, "light")]
    [InlineData(RaisesShield, "heavy")]
    [InlineData(RaisesShield, "freeze")]
    [InlineData(Parries, "light")]
    [InlineData(Parries, "heavy")]
    [InlineData(Parries, "freeze")]
    public void A_stun_drops_what_is_raised_and_the_hold_raises_it_anew(ushort raises, string by)
    {
        if (!Ready) return;
        var s = Fight("RollingSlamPlayer", 1, null, 1, monsters: Still(206, 100_000_000));
        s.StunMessages = true;
        s.StunRandom = new ItemWorldPoe2.Always(0);
        WearOffHand(s, raises);
        HoldBlock(s, 10, 0, 2);
        // A parry can be stunned heavily only until its clip's end_parry, 0.3 s in (StunPoe2.WindowOf).
        const double At = 2.25;
        ushort first = Assert.IsType<ushort>(s.HeldSequence);
        if (by == "freeze") WornStats.Call(s, "FreezePlayer", At);
        else WornStats.Call(s, "StunPlayer", 0, by == "heavy" ? 100 * s.PlayerLife : s.PlayerLife / 5, new Poe2Monsters.Attack(1, 1, 1000, 7, 0, 0), At);
        Assert.Equal(by == "heavy", s.PlayerHeavyStunned(At + 0.05));
        Assert.Equal(by == "light", s.PlayerStunned(At + 0.05) && !s.PlayerHeavyStunned(At + 0.05));
        Assert.Null(SkillsEastWorldPoe2.Field(s, "_block"));
        var starts = new List<double>();
        double over = 0;
        for (double t = At + 0.01; t < 8; t += 0.01)
        {
            bool held = by == "freeze" ? t < (double)SkillsEastWorldPoe2.Field(s, "_playerFrozenUntil")! : s.PlayerStunned(t);
            if (!held && over == 0) over = t;
            foreach (var m in s.Tick(t)) if (m[0] == 0x01 && m[1] == 0xc8) starts.Add(t);
        }
        Assert.InRange(Assert.Single(starts), over - 0.011, over + 0.05);
        Assert.NotEqual(first, s.HeldSequence);
        Assert.NotNull(SkillsEastWorldPoe2.Field(s, "_block"));
        Assert.Equal(0, Enumerable.Range(0, 12).Sum(k => Struck(s, 0, 8.1 + k * 0.01, 5)));
    }
}
