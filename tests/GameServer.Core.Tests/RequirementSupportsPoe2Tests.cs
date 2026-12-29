using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Supports of a warcry's Corrupted Blood, of a skill's requirement, of traps that wait or rearm.</summary>
public class RequirementSupportsPoe2Tests : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Corrupting Cry I", "TriggeredCorruptingCryPlayer", 1)]
    [InlineData("Corrupting Cry I", "TriggeredCorruptingCryPlayer", 20)]
    [InlineData("Corrupting Cry II", "TriggeredCorruptingCryTwoPlayer", 1)]
    [InlineData("Corrupting Cry II", "TriggeredCorruptingCryTwoPlayer", 20)]
    public void Corrupting_Cry_gives_corrupted_blood_by_power(string support, string effect, int level)
    {
        if (!HitSupports) return;
        int amount = PresetWorldPoe2.Gems.Triggered(effect)!.At(level)!.Combat!.Sets![0].Stats!["skill_corrupted_blood_amount_to_apply"];
        Assert.True(amount > 0);
        double Of(string? with, MonsterRarity rarity)
        {
            var s = Armed("Infernal Cry", with, Many, rarity, gemLevel: level);
            Strike(s, 1, 1.5);
            return s.MonsterCorruptedBlood(0);
        }
        Assert.Equal(0, Of(null, MonsterRarity.Normal));
        foreach (var rarity in new[] { MonsterRarity.Normal, MonsterRarity.Magic, MonsterRarity.Rare })
            Assert.Equal(amount * Poe2SkillKinds.Power(rarity), Of(support, rarity));
        Assert.Equal(amount * Poe2SkillKinds.Power(MonsterRarity.Unique) * 0.5, Of(support, MonsterRarity.Unique));
        SupportProof.Of(support, "warcry_triggers_corrupting_cry");
    }

    // Infernal Cry's reach: the last of a row of monsters it corrupts, with 30 % less area against the one without that line.
    [Fact]
    public void Corrupting_Cry_I_has_less_area()
    {
        if (!HitSupports) return;
        int Reached(string support)
        {
            var s = Armed("Infernal Cry", support, Many, others: [.. Enumerable.Range(2, 90).Select(k => (205 + k, 200))]);
            Strike(s, 1, 1.5);
            return Enumerable.Range(0, 91).Where(i => s.MonsterCorruptedBlood(i) > 0).Max(i => i == 0 ? 5 : 6 + i);
        }
        int one = Reached("Corrupting Cry I"), two = Reached("Corrupting Cry II");
        Assert.Equal((int)(two * Math.Sqrt(0.7)), one);     // a radius is cut to whole cells
        SupportProof.Of("Corrupting Cry I", "support_corrupting_cry_area_of_effect_+%_final");
    }

    [Fact]
    public void Delayed_Gratification_asks_for_more_glory_and_gives_a_second_use()
    {
        if (!HitSupports) return;
        const string Hammer = "HammerOfTheGodsPlayer";
        (double Held, int Hits) Of(string? with, double second, double third)
        {
            var s = Armed("Hammer of the Gods", with, Many);
            s.FillGlory(0.9);
            double held = s.GloryOf(Hammer);
            int hits = 0;
            foreach (double at in new[] { 1.0, second, third })
            {
                double before = s.MonsterLife(0);
                Strike(s, at, at + 3.9);
                if (s.MonsterLife(0) < before) hits++;
                Assert.Equal(0, s.GloryOf(Hammer));
            }
            return (held, hits);
        }
        Assert.Equal((20, 1), Of(null, 5, 9));
        Assert.Equal((50, 2), Of("Delayed Gratification", 5, 9));      // the further use gives none itself
        Assert.Equal((50, 1), Of("Delayed Gratification", 11.5, 16));  // past the ten seconds
        SupportProof.Of("Delayed Gratification", "difficulty_of_meeting_conditional_requirement_+%",
            "conditional_skill_additional_usages_after_meeting_requirement", "conditional_skill_additional_usages_duration_ms");
    }

    [Fact]
    public void Delayed_Gratification_asks_for_more_combo_and_gives_a_second_use()
    {
        if (!HitSupports) return;
        const string Combo = "active_skill_required_number_of_combo_stacks";
        int needed = GemNamed("Tempest Bell").Effect.Sets![0].Stats[Combo], more = needed * 250 / 100;
        bool[] Of(string? with, int combo)
        {
            var s = Armed("Tempest Bell", with, Many);
            uint id = InstanceGemsPoe2.GemSkillId(0);
            SkillsEastWorldPoe2.GiveCombo(s, id, combo, 1);
            var used = new List<bool>();
            foreach (double at in new[] { 1.0, 4.0, 7.0 })
            {
                used.Add(s.Handle(PresetWorldPoe2.UseAt(id, 5, 0), at).Count > 0);
                s.Handle(Release, at + 0.02);
                for (double t = at + 0.03; t < at + 2.9; t += Frame) s.Tick(t);
            }
            return [.. used];
        }
        Assert.Equal([true, false, false], Of(null, needed));
        Assert.Equal([false, false, false], Of("Delayed Gratification", more - 1));
        Assert.Equal([true, true, false], Of("Delayed Gratification", more));
    }

    // When the trap thrown at a monster goes off: its first loss of life.
    static double Bursts(string? support, double until, double roll = 0.999, int monster = 215, Action<double>? gone = null, Action<int>? dealt = null)
    {
        var s = Equipped("Freezing Trap", support, [], Still(monster, 200, Many));
        s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1");
        s.CombatRandom = new Middle(roll);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 13, 0), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < until; t += Frame)
        {
            int lying = s.Traps.Count;
            s.Tick(t);
            if (s.Traps.Count < lying) gone?.Invoke(t);
            if (s.MonsterLife(0) < Many)
            {
                dealt?.Invoke(Many - s.MonsterLife(0));
                return t;
            }
        }
        return double.PositiveInfinity;
    }

    [Fact]
    public void Controlled_Hazard_keeps_a_trap_still_for_three_seconds()
    {
        if (!HitSupports) return;
        double plain = Bursts(null, 8), late = Bursts("Controlled Hazard", 8);
        Assert.Equal(plain + 3, late, 0.05);
        SupportProof.Of("Controlled Hazard", "hazards_cant_trigger_x_seconds_after_creation");
    }

    // An enemy sets it off at once when it is there; without one it goes off two seconds later, though nothing is near.
    [Fact]
    public void Delayed_Reaction_goes_off_at_once_or_at_its_end()
    {
        if (!HitSupports) return;
        int plain = 0, more = 0;
        Assert.Equal(Bursts(null, 8, dealt: d => plain = d), Bursts("Delayed Reaction", 8, dealt: d => more = d), 0.05);
        Assert.Equal(plain * 1.15, more, plain * 0.005 + 1);
        double Gone(string? support, double walksIn)
        {
            var s = Equipped("Freezing Trap", support, [], Still(260, 200, Many));
            s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 13, 0), 0.5);
            s.Handle(Release, 0.52);
            bool lay = false;
            double armed = 0;
            for (double t = 0.53; t < 12; t += Frame)
            {
                s.Tick(t);
                if (!lay && s.Traps.Count > 0) (lay, armed) = (true, t);
                if (lay && s.Traps.Count == 0) return t - armed;
            }
            return lay ? double.PositiveInfinity : throw new InvalidOperationException("no trap was thrown");
        }
        Assert.Equal(double.PositiveInfinity, Gone(null, 0));
        double end = Gone("Delayed Reaction", 0);
        Assert.InRange(end, 2 + TrapsPoe2.ArmingSeconds, 2 + TrapsPoe2.ArmingSeconds + 0.6);   // its flight before
        SupportProof.Of("Delayed Reaction", "support_sunblast_hazard_hazard_damage_+%_final", "hazards_trigger_at_end_of_duration_instead", "support_delayed_reaction_base_hazard_duration_override");
    }

    // Over many throws a trap rearms as often as its chance says, 0.233 s and the arming after it went off; at 100 % and more surely.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Rearm I", 25)]
    [InlineData("Rearm II", 35)]
    public void Rearm_lets_a_trap_go_off_again(string support, int percent)
    {
        if (!HitSupports) return;
        // How long after a trap goes off its burst wounds.
        double Fuse()
        {
            double gone = 0, wounded = Bursts(null, 6, gone: t => gone = t);
            return wounded - gone;
        }
        double fuse = Fuse();
        int again = 0, throws = 0;
        var s = Equipped("Freezing Trap", support, [], Still(215, 200, Many));
        s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1");
        for (double at = 0.5; throws < 400; at += 12, throws++)
        {
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 13, 0), at);
            s.Handle(Release, at + 0.02);
            double armed = 0;
            for (double t = at + 0.03; t < at + 4; t += Frame)
            {
                int before = s.MonsterLife(0), lying = s.Traps.Count;
                s.Tick(t);
                if (armed == 0)
                {
                    if (s.MonsterLife(0) == before) continue;
                    armed = t - fuse;      // it went off
                    if (s.Traps.Count == 0) break;
                }
                else if (s.Traps.Count < lying)
                {
                    Assert.InRange(t - armed, TrapsPoe2.RearmSeconds + TrapsPoe2.ArmingSeconds - 0.04, TrapsPoe2.RearmSeconds + TrapsPoe2.ArmingSeconds + 0.1);
                    again++;
                    break;
                }
            }
            Assert.True(armed > 0, $"throw {throws} did not go off");
            if (s.Traps.Count > 0) Assert.Fail($"throw {throws} at {at}: a trap still lies at {at + 4}, its first burst was at {armed}");
            for (double t = at + 4; t < at + 5; t += Frame) s.Tick(t);      // its small explosions end before the next throw
        }
        double expected = percent / 100.0, spread = 4 * Math.Sqrt(expected * (1 - expected) / throws);
        Assert.InRange(again / (double)throws, expected - spread, expected + spread);
        SupportProof.Of(support, "hazard_rearm_surpassing_%_chance");
    }

    // "This can cause the Skill to become unusable if it has no Cooldown uses": Cluster Trap has one.
    [Fact]
    public void Multitrap_takes_the_only_use_of_a_trap_away()
    {
        if (!HitSupports) return;
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        int Thrown(string? with)
        {
            var s = Equipped("Cluster Trap", with, [], [Still(500, 200, Many)]);
            s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1");
            s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 2; t += Frame) s.Tick(t);
            return s.Traps.Count;
        }
        Assert.True(Thrown(null) > 0);
        Assert.Equal(0, Thrown("Multitrap"));
    }

    // A throw lays two traps round the aimed place and spends two uses; with one use left it lays one there. Each trap deals less.
    [Fact]
    public void Multitrap_throws_two_traps_for_two_uses()
    {
        if (!HitSupports) return;
        const string Tool = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1";
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        InstanceSessionPoe2 Throwing(string? with, params Poe2Monster[] monsters)
        {
            var s = Equipped("Shrapnel Trap", with, [], monsters);
            s.Arrange("wear", 0.01, Tool);
            return s;
        }
        void Throw(InstanceSessionPoe2 s, double at, double until)
        {
            s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < until; t += Frame) s.Tick(t);
        }
        // Where the traps lie after each throw, and the uses left.
        List<(int Traps, int Left, List<(int X, int Y)> Cells)> Lay(string? with)
        {
            var s = Throwing(with, Still(500, 200, Many));
            int all = s.TrapUses(skill, 0.5).Left;
            var laid = new List<(int, int, List<(int X, int Y)>)> { (0, all, []) };
            for (double at = 1; laid[^1].Item2 > 0; at += 1.2)
            {
                int before = s.Traps.Count;
                Throw(s, at, at + 1.2);
                laid.Add((s.Traps.Count - before, s.TrapUses(skill, at + 1.2).Left, [.. s.Traps.Skip(before)]));
            }
            return laid;
        }
        var plain = Lay(null);
        Assert.Equal((230, 200), Assert.Single(plain[1].Cells));
        var two = Lay("Multitrap");
        // Client 1.0.1: two more traps instead of one, a use less, and a fifth less damage instead of 30 %.
        bool now101 = true;
        int thrown = now101 ? 3 : 2;
        Assert.True(two[0].Left >= 3, $"{two[0].Left} uses");
        Assert.Equal(plain[0].Left - (now101 ? 1 : 0), two[0].Left);
        Assert.Equal((thrown, two[0].Left - thrown), (two[1].Traps, two[1].Left));
        double Far((int X, int Y) c) => Math.Sqrt((c.X - 230) * (c.X - 230) + (c.Y - 200) * (c.Y - 200));
        Assert.All(two[1].Cells, c => Assert.InRange(Far(c), 8 - 1.5, 12));
        // Opposite each other: the aimed place lies between them; three lie round it at a third of the circle each.
        if (now101)
        {
            double[] ways = [.. two[1].Cells.Select(c => Math.Atan2(c.Y - 200, c.X - 230)).Order()];
            Assert.All(ways.Select((w, k) => k == 0 ? w - ways[^1] + 2 * Math.PI : w - ways[k - 1]), apart => Assert.InRange(apart, 2 * Math.PI / 3 - 0.25, 2 * Math.PI / 3 + 0.25));
        }
        else
        {
            var (a, b) = (two[1].Cells[0], two[1].Cells[1]);
            Assert.InRange(Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)), Far(a) + Far(b) - 1, Far(a) + Far(b) + 1);
        }
        // One trap's damage: with one use left, so that one trap lands on the monster either way.
        double Burst(string? with)
        {
            var s = Throwing(with, Still(500, 200, Many), Still(230, 200, Many));
            double at = 1;
            for (; s.TrapUses(skill, at).Left > 1; at += 1.2) Throw(s, at, at + 1.2);
            for (; s.TrapUses(skill, at).Left < 1; at += Frame) s.Tick(at);
            Assert.Equal(1, s.TrapUses(skill, at).Left);
            int before = s.MonsterLife(1);
            s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), at);
            s.Handle(Release, at + 0.02);
            var laid = new List<(int X, int Y)>();
            for (double t = at + 0.03; t < at + 1.2; t += Frame)
            {
                s.Tick(t);
                if (laid.Count == 0) laid.AddRange(s.Traps);
            }
            Assert.Equal((230, 200), Assert.Single(laid));
            return before - s.MonsterLife(1);
        }
        double bare = Burst(null), less = Burst("Multitrap");
        Assert.True(bare > 0);
        double share = now101 ? 0.8 : 0.7;
        Assert.InRange(less / bare, share - 0.02, share + 0.02);
        if (now101) SupportProof.Of("Multitrap", "base_added_cooldown_count");
        SupportProof.Of("Multitrap", "base_number_of_additional_traps_to_attempt_to_throw", now101 ? "support_multithrow_damage_+%_final" : "support_clustertrap_damage_+%_final");
    }

    // Thrown at a far place the trap lands 14 cells ahead, runs at an enemy 50 cells off, and goes off 6 cells from it.
    [Fact]
    public void Skitterbots_make_a_trap_run_at_an_enemy()
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 s = null!;
        List<((int X, int Y) Cell, double At)> Way(string? with, int monster, out int lost)
        {
            s = Equipped("Freezing Trap", with, [], Still(monster, 200, Many));
            s.Arrange("wear", 0.01, "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), 1);
            s.Handle(Release, 1.02);
            var way = new List<((int X, int Y), double)>();
            for (double t = 1.03; t < 6; t += Frame)
            {
                s.Tick(t);
                if (s.Traps is [var cell]) way.Add((cell, t));
            }
            lost = Many - s.MonsterLife(0);
            return way;
        }
        var plain = Way(null, 264, out int untouched);
        Assert.All(plain, w => Assert.Equal((230, 200), w.Cell));
        Assert.Equal(0, untouched);
        var runs = Way("Skitterbots", 264, out int lost);
        Assert.Equal((214, 200), runs[0].Cell);
        Assert.True(lost > 0, "the trap did not reach the monster");
        // The last place seen is a frame before it goes off: 6 cells and the monster's size are not reached there, but by the next step.
        var (first, last) = (runs.First(w => w.Cell.X > 216), runs[^1]);
        Assert.False(s.InArea(0, last.Cell, 6, last.At));
        Assert.True(s.InArea(0, last.Cell, 6 + 46 * Frame + 1, last.At));
        Assert.InRange((last.Cell.X - first.Cell.X) / (last.At - first.At), 46 - 3, 46 + 3);
        // Out of its sight it stays where it landed.
        Assert.All(Way("Skitterbots", 320, out _), w => Assert.Equal((214, 200), w.Cell));
        SupportProof.Of("Skitterbots", "traps_have_legs", "trap_detonation_radius_+%", "throw_trap_target_distance_override");
    }

    // Monsters straight ahead and 30 degrees to one side and to the other: each further fissure reaches one more of them, and all deal less.
    [Theory]
    [InlineData("Storm Wave", 1)]
    [InlineData("Storm Wave", 20)]
    [InlineData("Glacial Cascade", 20)]
    [InlineData("Earthrend", 20)]
    public void Upheaval_opens_further_fissures(string skill, int level)
    {
        if (!HitSupports) return;
        const int Away = 28;
        (int X, int Y) At(double degrees) => ((int)Math.Round(200 + Away * Math.Cos(degrees * Math.PI / 180)), (int)Math.Round(200 + Away * Math.Sin(degrees * Math.PI / 180)));
        double seconds = 0;     // how long the use keeps the player
        double[] Of(string? with)
        {
            var s = Equipped($"{skill}:{level}", with, [], [.. new[] { 0.0, 30, -30, 60 }.Select(a => Still(At(a).X, At(a).Y, Many))]);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), Away, 0), 1);
            seconds = AttackFreeAt(s) - 1;
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 4; t += Frame) s.Tick(t);
            return [.. Enumerable.Range(0, 4).Select(i => (double)(Many - s.MonsterLife(i)))];
        }
        double[] plain = Of(null);
        double bare = seconds;
        double[] one = Of("Upheaval");
        Assert.Equal(1 / 0.8, seconds / bare, 0.02);     // 20 % less skill speed, for both
        double[] two = Of("Seismic Upheaval");
        Assert.Equal(1 / 0.8, seconds / bare, 0.02);
        Assert.True(plain[0] > 0);
        Assert.Equal([0, 0, 0], plain[1..]);
        Assert.True(one[1] > 0);
        Assert.Equal([0, 0], one[2..]);
        Assert.True(two[1] > 0 && two[2] > 0);
        Assert.Equal(0, two[3]);
        Assert.Equal(plain[0] * 0.8, one[0], plain[0] * 0.01 + 2);
        Assert.Equal(plain[0] * 0.6, two[0], plain[0] * 0.01 + 2);
        foreach (string with in new[] { "Upheaval", "Seismic Upheaval" })
            SupportProof.Of(with, "base_number_of_additional_fissures", "support_additional_fissures_damage_+%_final", "support_additional_fissures_skill_speed_+%_final");
    }

    // A ring of monsters round the landing: three fissures strike some of them as well, for Crater's share of the weapon damage at the gem's level.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Crater_opens_fissures_where_a_leap_lands(int level)
    {
        if (!HitSupports) return;
        double[] Of(string? with)
        {
            var ring = Enumerable.Range(0, 24).Select(k => Still(225 + (int)Math.Round(13 * Math.Cos(k * Math.PI / 12)), 200 + (int)Math.Round(13 * Math.Sin(k * Math.PI / 12)), Many));
            var s = Equipped($"Leap Slam:{level}", with, [], [.. ring]);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 4; t += Frame) s.Tick(t);
            return [.. Enumerable.Range(0, 24).Select(i => (double)(Many - s.MonsterLife(i)))];
        }
        static double Share(Poe2Gems.Gem gem, int level) => (10000 + gem.At(level)!.Combat!.Hits![0].Multiplier) / 10000.0;
        double[] plain = Of(null), with = Of("Crater");
        double one = plain[0] * Share(PresetWorldPoe2.Gems.Triggered("TriggeredCraterPlayer")!, level) / Share(GemNamed("Leap Slam"), level);
        int struck = 0;
        for (int i = 0; i < 24; i++)
        {
            double fissures = (with[i] - plain[i]) / one;
            Assert.True(Math.Abs(with[i] - plain[i] - Math.Round(fissures) * one) <= 0.5 * Math.Round(fissures) + one / plain[0], $"{fissures} fissures struck monster {i}");  // whole life points
            if (fissures > 0.5) struck++;
        }
        Assert.InRange(struck, 3, 21);
        SupportProof.Of("Crater", "support_crater_trigger_fissure_on_landing");
    }

    // Six uses, one back after 150 ms: of seven impacts at once the last grows nothing (three brambles each, at most twenty stand).
    // GrantedEffectsPerLevel holds this cooldown at level 1 only (rows 32332 and on: 0 from level 2): then every impact grows some.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Brambleslam_has_the_cooldown_its_level_has(int level)
    {
        if (!HitSupports) return;
        var s = Equipped($"Leap Slam:{level}", "Brambleslam", [], Still(400, 200, Many));
        object slam = WornStats.Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(0), GemNamed("Leap Slam"), 1.0)!;
        int After(double at) { WornStats.Call(s, "GrowBrambles", slam, (200, 200), 25.0, at); return s.Brambles.Count; }
        var combat = PresetWorldPoe2.Gems.Triggered("TriggeredBrambleslamPlayer")!.At(level)!.Combat!;
        Assert.Equal(level == 1 ? (6, 150) : (0, 0), (combat.Uses, combat.CooldownMs));
        Assert.Equal([3, 6, 9, 12, 15, 18, level == 1 ? 18 : 20], Enumerable.Range(0, 7).Select(_ => After(1)));
        Assert.Equal((level == 1 ? 18 : 20, 20), (After(1.05), After(1.16)));
    }

    // Brambles stand inside the slam's area until 8 s after they are armed; a monster in them loses more than to the slam alone and is maimed.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Brambleslam_grows_brambles_where_a_slam_lands(int level)
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 Slams(string? with, params Poe2Monster[] monsters)
        {
            var s = Equipped($"Leap Slam:{level}", with, [], monsters);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 4; t += Frame) s.Tick(t);
            return s;
        }
        Assert.Empty(Slams(null, Still(400, 200, Many)).Brambles);
        var one = Slams("Brambleslam", Still(400, 200, Many));
        Assert.NotEmpty(one.Brambles);
        Assert.Equal(0, one.Brambles.Count % 3);
        for (double t = 4; t < 14; t += Frame) one.Tick(t);
        Assert.Empty(one.Brambles);
        int[] Lost(string? with)
        {
            var s = Slams(with, [.. from x in Enumerable.Range(-5, 11) from y in Enumerable.Range(-5, 11) select Still(225 + 6 * x, 200 + 6 * y, Many)]);
            if (with is not null) Assert.Empty(s.Brambles);       // each was set off
            return [.. Enumerable.Range(0, 121).Select(i => Many - s.MonsterLife(i))];
        }
        static double Share(Poe2Gems.Gem gem, int level) => (10000 + gem.At(level)!.Combat!.Hits![0].Multiplier) / 10000.0;
        int[] plain = Lost(null), with = Lost("Brambleslam");
        double slam = plain.Where(l => l > 0).Min() / Share(GemNamed("Leap Slam"), level), one20 = slam * Share(PresetWorldPoe2.Gems.Triggered("TriggeredBrambleslamPlayer")!, level) * 0.2;
        var more = Enumerable.Range(0, 121).Select(i => with[i] - plain[i]).Where(d => d != 0).ToList();
        Assert.NotEmpty(more);
        // Set off as soon as they are armed, within their first half second: a fifth of the damage, for each bramble a monster stands in.
        Assert.All(more, d => Assert.True(Math.Abs(d - Math.Round(d / one20) * one20) <= 1 + 0.5 * Math.Round(d / one20), $"{d} is no multiple of {one20}"));
        SupportProof.Of("Brambleslam", "support_trigger_brambleslam_on_slam");
    }

    // Leap Slam's clip has one step, after the landing: the monster there loses the slam and one shockwave at the gem's level.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Stomping_Ground_sends_a_shockwave_from_each_step(int level)
    {
        if (!HitSupports || !HasSteps) return;
        double[] Of(string? with)
        {
            var s = Equipped($"Leap Slam:{level}", with, [], Still(225, 200, Many), Still(260, 200, Many));
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 4; t += Frame) s.Tick(t);
            return [Many - s.MonsterLife(0), Many - s.MonsterLife(1)];
        }
        static double Share(Poe2Gems.Gem gem, int level) => (10000 + gem.At(level)!.Combat!.Hits![0].Multiplier) / 10000.0;
        double[] plain = Of(null), with = Of("Stomping Ground");
        double wave = plain[0] * Share(PresetWorldPoe2.Gems.Triggered("StompingGroundShockwavePlayer")!, level) / Share(GemNamed("Leap Slam"), level);
        Assert.InRange(with[0] - plain[0], wave - 1 - wave / plain[0], wave + 1 + wave / plain[0]);
        Assert.Equal(0, with[1]);   // out of its reach
        SupportProof.Of("Stomping Ground", "support_stomping_ground");
    }
}
