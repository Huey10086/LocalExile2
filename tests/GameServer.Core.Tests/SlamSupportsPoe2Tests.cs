using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The supports of slams with the real gem data (InstanceSessionPoe2.SlamSupports.cs): aftershocks, the Ancestral Boost
/// and jagged ground, each against the same slam without the support.</summary>
public class SlamSupportsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    // Every roll in the middle of its range, so that two slams deal the same.
    sealed class Middle() : SteadyRandom(0)
    {
        protected override double Sample() => 0.5;
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
    const uint Many = 100_000_000;

    internal static InstanceSessionPoe2 World(string slam, string[] supports, params (int X, int Y)[] monsters)
    {
        List<SavedGem> gems = [new(Gem(slam).Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(Gem(n).Hash, 1, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [.. monsters.Select(m => new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents))
            { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })], new Middle());
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t))
            .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        s.GroundEffectsEnabled = true;
        s.Tick(0.1);
        return s;
    }

    // From (200, 200), where each use starts, at a cell: the message has it relative to the player.
    internal static void Slam(InstanceSessionPoe2 s, double t, int x, int y)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), x - 200, y - 200), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
    }

    // The losses of the i-th monster from t on, each with its time.
    internal static List<(double At, int Damage)> Losses(InstanceSessionPoe2 s, int i, double from, double until)
    {
        var found = new List<(double, int)>();
        for (double t = from; t < until; t += 0.005)
        {
            int before = s.MonsterLife(i);
            s.Tick(t);
            if (s.MonsterLife(i) != before) found.Add((t, before - s.MonsterLife(i)));
        }
        return found;
    }

    static void Set(InstanceSessionPoe2 s, string field, object value) => WornStats.Set(s, field, value);

    // How far from an area's edge the monster is still hit: the server's slack and the monster's own size.
    static double Beside()
    {
        object body = WornStats.Call(World("Leap Slam", [], (212, 200)), "MonsterBody", 0)!;
        return InstanceSessionPoe2.AreaSlack + Convert.ToDouble(body.GetType().GetProperty("TargetingSize")!.GetValue(body));
    }

    static readonly int LeapUnits = PresetWorldPoe2.Ready ? Gem("Leap Slam").At(20)!.Combat!.Hits[0].Radius : 0;
    static double Cells(double units) => InstanceSessionPoe2.AreaCells(units);

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Aftershock I", 25)]
    [InlineData("Aftershock II", 35)]
    public void A_slam_has_the_aftershocks_the_client_rolls(string support, int chance)
    {
        if (!Ready) return;
        var (plain, s) = (World("Leap Slam", [], (212, 200)), World("Leap Slam", [support], (212, 200)));
        double t = 0.2;
        int came = 0, uses = 12;
        for (int n = 1; n <= uses; n++, t += 5)
        {
            foreach (var w in new[] { plain, s }) w.Walk.Place(200, 200, t);
            Slam(plain, t, 212, 200); Slam(s, t, 212, 200);
            var (one, both) = (Losses(plain, 0, t + 0.02, t + 4), Losses(s, 0, t + 0.02, t + 4));
            var hit = Assert.Single(one);
            bool rolled = InstanceSessionPoe2.Aftershocks(chance, InstanceSessionPoe2.ActionSequence(n), s.PlayerId) == 1;
            Assert.Equal(rolled ? 2 : 1, both.Count);
            Assert.Equal(hit.Damage, both[0].Damage);
            if (!rolled) continue;
            came++;
            Assert.Equal(hit.Damage, both[1].Damage);
            Assert.Equal(0.85, both[1].At - both[0].At, 0.011);
        }
        Assert.InRange(came, 2, uses - 2);     // both were seen
        // The roll itself comes as often as the text says.
        int often = Enumerable.Range(1, 8000).Sum(n => InstanceSessionPoe2.Aftershocks(chance, InstanceSessionPoe2.ActionSequence(n), 0x1000));
        Assert.InRange(often / 80.0, chance - 2, chance + 2);
        Assert.Equal(2, InstanceSessionPoe2.Aftershocks(200, 0x8001, 0x1000));    // "Surpassing chance"
        SupportProof.Of(support, "slam_aftershock_chance_%");
    }

    [Theory]
    [InlineData(499, 0, 0, 0, 15)]
    [InlineData(500, 0, 0, 0, 30)]
    [InlineData(500, 100, 0, 0, 15)]
    [InlineData(500, 100, 0, 750, 45)]
    [InlineData(499, 0, 1000, 0, 45)]
    public void Aftershock_III_uses_whole_quarters_of_the_average_attack_time(int main, int speed, int off, int minimum, int extra)
    {
        List<(uint, int)> stats = [(Poe2AttackTime.MainHandTotalBaseAttackDurationStat, main), (Poe2AttackTime.MainHandAttackSpeedStat, speed)];
        if (off != 0) stats.Add((Poe2AttackTime.OffHandTotalBaseAttackDurationStat, off));
        Assert.Equal(extra, InstanceGemsPoe2.TimedAftershockChance(15, stats, minimum));
    }

    [Fact]
    public void Aftershock_III_uses_the_timed_chance_of_the_record_for_the_hit()
    {
        if (!Ready) return;
        var s = World("Leap Slam", ["Aftershock III"], (212, 200));
        var skill = s.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.GemSkillId(0));
        var attack = AttackPoe2.Of(skill)!;
        var gem = Gem("Leap Slam");
        var combat = gem.At(20)!.Combat!;
        double seconds = Math.Max(AttacksPoe2.AttackSeconds(attack.AttackMs, combat), gem.Effect.Stat(combat, 0, "skill_minimum_use_time_ms") / 1000.0);
        int chance = 15 + 15 * ((int)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero) / 250);
        Assert.True(chance > 15);
        Assert.Contains((InstanceGemsPoe2.AftershockChanceStat, chance), skill.SkillStats!);
        Assert.Contains((InstanceGemsPoe2.AftershockChanceStat + 1, chance), skill.SkillStats!);
        int extra = 0;
        for (int n = 1; n <= 8; n++)
        {
            double t = n * 5;
            s.Walk.Place(200, 200, t);
            Slam(s, t, 212, 200);
            var seq = InstanceSessionPoe2.ActionSequence(n);
            int count = InstanceSessionPoe2.Aftershocks(chance, seq, s.PlayerId);
            extra += count - InstanceSessionPoe2.Aftershocks(15, seq, s.PlayerId);
            Assert.Equal(1 + count, Losses(s, 0, t + 0.02, t + 4).Count);
        }
        Assert.True(extra > 0);
        SupportProof.Of("Aftershock III", "slam_aftershock_chance_%", InstanceGemsPoe2.AftershockPerQuarter);
    }

    [Fact]
    public void Tectonic_slams_have_a_pair_of_weaker_aftershocks_ahead()
    {
        if (!Ready) return;
        // The one struck, and one in each place 30 degrees to a side and 0.8 of the aftershock's width on.
        double radius = Cells(LeapUnits) * Math.Sqrt(0.7), far = 2 * radius * 0.8;
        double beyond = far + radius + Beside() - 0.7;      // the middle of an aftershock is `far` away
        (int X, int Y) At(double degrees, double more = 0) => (212 + (int)Math.Round(Math.Cos(degrees * Math.PI / 180) * (beyond + more)), 200 + (int)Math.Round(Math.Sin(degrees * Math.PI / 180) * (beyond + more)));
        // The last one is past the smaller aftershock's edge, and inside one of the slam's own size.
        double whole = Cells(LeapUnits), past = 2.5;
        Assert.True(beyond + past < 2 * whole * 0.8 + whole + Beside() - 1.4);
        (int, int)[] places = [(212, 200), At(30), At(-30), At(180), At(30, past)];
        List<(double At, int Damage)>[] Hits(string[] supports)
        {
            var s = World("Leap Slam", supports, places);
            Slam(s, 0.2, 212, 200);
            var all = new List<(double, int)>[5];
            for (int i = 0; i < 5; i++) all[i] = [];
            for (double t = 0.22; t < 5; t += 0.005)
            {
                var before = Enumerable.Range(0, 5).Select(s.MonsterLife).ToArray();
                s.Tick(t);
                for (int i = 0; i < 5; i++) if (s.MonsterLife(i) != before[i]) all[i].Add((t, before[i] - s.MonsterLife(i)));
            }
            return all;
        }
        var (plain, with) = (Hits([]), Hits(["Tectonic Slams"]));
        foreach (var h in with) output.WriteLine(string.Join(" ", h));
        Assert.Equal(plain[0][0].Damage, with[0][0].Damage);
        double contact = with[0][0].At;
        foreach (int i in new[] { 1, 2 })
        {
            Assert.Empty(plain[i]);
            var after = Assert.Single(with[i]);
            Assert.Equal(0.65, after.Damage / (double)plain[0][0].Damage, 0.01);
            Assert.Equal(0.85, after.At - contact, 0.011);
        }
        Assert.Empty(with[3]);       // none behind
        Assert.Empty(with[4]);       // 30 % less area
        SupportProof.Of("Tectonic Slams", "number_of_dual_cascade_aftershocks", "aftershock_damage_+%_final_from_support_dual_cascade_aftershocks",
            "aftershock_area_of_effect_+%_final_from_support_dual_cascade_aftershocks");
    }

    [Fact]
    public void Tectonic_slams_slow_the_attack()
    {
        if (!Ready) return;
        // Every slam it goes into: 15 % less of its speed, to the whole percent its record carries; the gem's added time with it.
        var support = Gem("Tectonic Slams");
        int seen = 0;
        foreach (var slam in PresetWorldPoe2.Gems.Gems.Where(g => g.Is("Slam") && g.Is("Attack") && g.At(20)?.Combat is not null && g.SupportData is null))
        {
            var types = InstanceGemsPoe2.SupportedCombat(slam, 20, [(support, 1)]);
            if (types is null || !SupportsPoe2.CanSupport(support.SupportData!, slam.Effect.Types!.ToHashSet(), null)) continue;
            var own = slam.At(20)!.Combat!;
            // "This Skill's Attack Speed cannot be modified" (Supercharged Slam, Stampede): the client's calculator gives it no change at all.
            if (slam.Effect.Flag(0, "attack_speed_cannot_be_modified"))
            {
                Assert.Equal(AttacksPoe2.AttackSeconds(1000, own), AttacksPoe2.AttackSeconds(1000, types), 6);
                continue;
            }
            int slower = 100 + Poe2AttackTime.SpeedPercent((1 + own.AttackSpeed / 100.0) / (1 / 0.85));   // rounded as every record's speed
            Assert.Equal((1000.0 + own.AddedAttackMs) / slower * 100 / 1000, AttacksPoe2.AttackSeconds(1000, types), 6);
            seen++;
        }
        Assert.True(seen > 5, $"{seen} slams");
        SupportProof.Of("Tectonic Slams", "support_dual_cascade_aftershocks_attack_speed_+%_final");
    }

    [Theory]
    [InlineData("Fist of War I", 6, 1.3, 1.25)]
    [InlineData("Fist of War II", 4, 1.3, 1.25)]
    [InlineData("Fist of War III", 10, 1.6, 1.5)]
    public void Fist_of_war_boosts_a_slam_every_few_seconds(string support, double seconds, double damage, double area)
    {
        if (!Ready) return;
        // One monster in the slam's middle, one that only the wider slam reaches.
        double beside = Beside(), least = Cells(LeapUnits) + beside, most = Cells((int)Math.Round(LeapUnits * Math.Sqrt(area))) + beside;
        var edge = (from x in Enumerable.Range(0, 60) from y in Enumerable.Range(0, 60) let d = Math.Sqrt(x * x + y * y)
            where d > least + 0.02 && d < most - 0.02 select (X: 212 + x, Y: 200 + y)).First();
        var (plain, s) = (World("Leap Slam", [], (212, 200), edge), World("Leap Slam", [support], (212, 200), edge));
        (int Middle, int Edge) One(InstanceSessionPoe2 w, double t)
        {
            w.Walk.Place(200, 200, t);
            var (a, b) = (w.MonsterLife(0), w.MonsterLife(1));
            Slam(w, t, 212, 200);
            Losses(w, 0, t + 0.02, t + 1.9);
            return (a - w.MonsterLife(0), b - w.MonsterLife(1));
        }
        var normal = One(plain, 0.2);
        Assert.Equal(0, normal.Edge);
        var boosted = One(s, 0.2);
        Assert.Equal(damage, boosted.Middle / (double)normal.Middle, 0.01);
        Assert.True(boosted.Edge > 0);
        Assert.Equal(normal, One(s, 0.2 + seconds - 0.1 - 1.8 > 2.2 ? 0.2 + seconds - 2 : 2.2));     // too soon
        var again = One(s, 0.2 + seconds + 0.05);
        Assert.Equal(boosted.Middle, again.Middle);
        SupportProof.Of(support, [.. Gem(support).SupportData!.At(1)!.Stats.Keys]);
    }

    // The middle of Tectonic Slams' aftershock to the left of a leap to (212, 200).
    static (int X, int Y) InThePair
    {
        get
        {
            double far = 1.6 * Cells(LeapUnits) * Math.Sqrt(0.7);
            return (212 + (int)Math.Round(far * Math.Cos(Math.PI / 6)), 200 + (int)Math.Round(far * Math.Sin(Math.PI / 6)));
        }
    }

    [Fact]
    public void Jagged_ground_takes_one_endurance_charge_and_slows_who_stands_on_it()
    {
        if (!Ready) return;
        var s = World("Leap Slam", ["Jagged Ground"], (212, 200), (300, 200));
        double free = s.MonsterMoveSpeed(0, 0.1);
        Slam(s, 0.2, 212, 200);
        Losses(s, 0, 0.22, 2.5);
        Assert.Empty(s.GroundEffectsNow);        // no charge, no ground
        s.GainCharges(ChargeTypePoe2.Endurance, 3, 2.6);
        s.Walk.Place(200, 200, 3);
        Slam(s, 3, 212, 200);
        double contact = Losses(s, 0, 3.02, 5)[0].At;
        Assert.Equal(2, s.Charges(ChargeTypePoe2.Endurance, 5));
        var ground = Assert.Single(s.GroundEffectsNow);
        Assert.Equal(("Jagged", 8.0), (ground.Type, Math.Round(ground.Ends - contact, 1)));
        Assert.Equal(free * 0.6, s.MonsterMoveSpeed(0, 5), 6);
        Assert.Equal(free, s.MonsterMoveSpeed(1, 5), 6);
        Losses(s, 0, 5, contact + 9);
        Assert.Empty(s.GroundEffectsNow);
        Assert.Equal(free, s.MonsterMoveSpeed(0, contact + 9), 6);
        SupportProof.Of("Jagged Ground", [.. Gem("Jagged Ground").SupportData!.At(1)!.Stats.Keys]);
    }

    // The pause is longer than the ground's time: whoever steps on it afterwards has the buff for what is left of it.
    [Fact]
    public void Jagged_ground_slows_for_its_whole_rest_after_a_pause()
    {
        if (!Ready) return;
        var s = World("Leap Slam", ["Jagged Ground"], (212, 200), (300, 200));
        s.GainCharges(ChargeTypePoe2.Endurance, 1, 0.1);
        Slam(s, 0.2, 212, 200);
        double contact = Losses(s, 0, 0.22, 3)[0].At;
        bool Buffed(double t) => s.HasBuff(s.MonsterId(1), "jagged_ground", s.GameTime(t));
        PauseTimersPoe2Tests.Pause(s, 3, 33);
        object state = ((System.Collections.IList)WornStats.Get(s, "_monsterStates")!)[1]!;
        ((MonsterWalk)state.GetType().GetField("Walk")!.GetValue(state)!).Place((212, 200), s.GameTime(33));
        Losses(s, 0, 33, 35);
        Assert.True(Buffed(35) && s.MonsterMoveSpeed(1, s.GameTime(35)) < s.MonsterMoveSpeed(1, s.GameTime(contact + 45)));
        Losses(s, 0, 35, contact + 37.9);
        Assert.True(Buffed(contact + 37.9));
        Losses(s, 0, contact + 37.9, contact + 39);
        Assert.False(Buffed(contact + 39));
    }

    [Fact]
    public void Unstable_ground_raises_the_damage_taken_on_it()
    {
        if (!Ready) return;
        // The aftershock's hit there: the first one's before its ground lies, the second one's on that ground.
        (int First, int Second) Two(params string[] supports)
        {
            var s = World("Leap Slam", supports, InThePair);
            Slam(s, 0.2, 212, 200);
            int first = Assert.Single(Losses(s, 0, 0.22, 3)).Damage;
            s.Walk.Place(200, 200, 3);
            Slam(s, 3, 212, 200);
            return (first, Assert.Single(Losses(s, 0, 3.02, 6)).Damage);
        }
        var (plain, with) = (Two("Tectonic Slams", "Tectonic Ground"), Two("Tectonic Slams", "Tectonic Ground", "Unstable Ground"));
        Assert.Equal(plain.First, plain.Second);
        Assert.Equal(plain.First, with.First);
        Assert.Equal(plain.Second * 1.2, with.Second, 1.0);
        SupportProof.Of("Unstable Ground", "jagged_ground_enemy_damage_taken_+%");
    }

    [Fact]
    public void Tectonic_ground_leaves_jagged_ground_under_each_aftershock()
    {
        if (!Ready) return;
        int Lying(params string[] supports)
        {
            var s = World("Leap Slam", supports, (212, 200), InThePair);
            Slam(s, 0.2, 212, 200);
            double free = s.MonsterMoveSpeed(1, 0.1), contact = Losses(s, 0, 0.22, 1.6)[0].At;
            Assert.Empty(s.GroundEffectsNow);
            Losses(s, 0, 1.6, contact + 1);
            foreach (var g in s.GroundEffectsNow) Assert.Equal(4.0, g.Ends - contact - 0.85, 0.02);
            if (s.GroundEffectsNow.Count > 0)
            {
                // Who stands there is 40 % slower, until it is gone.
                Losses(s, 0, contact + 1, contact + 2);
                Assert.Equal(0.6, s.MonsterMoveSpeed(1, contact + 2) / free, 6);
                int lying = s.GroundEffectsNow.Count;
                Losses(s, 0, contact + 2, contact + 6);
                Assert.Empty(s.GroundEffectsNow);
                Assert.Equal(free, s.MonsterMoveSpeed(1, contact + 6), 6);
                return lying;
            }
            return 0;
        }
        Assert.Equal((0, 2), (Lying("Tectonic Slams"), Lying("Tectonic Slams", "Tectonic Ground")));
        SupportProof.Of("Tectonic Ground", [.. Gem("Tectonic Ground").SupportData!.At(1)!.Stats.Keys]);
    }

    [Fact]
    public void Tireless_keeps_a_quarter_of_the_empowered_attacks()
    {
        if (!Ready) return;
        int Kept(params string[] supports)
        {
            List<SavedGem> gems = [new(Gem("Infernal Cry").Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(Gem(n).Hash, 1, 0, k))];
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, []);
            s.Tick(0.1);
            Set(s, "_empoweredBy", InstanceGemsPoe2.GemSkillId(0));
            Set(s, "_empowered", 4000);
            for (int n = 0; n < 4000; n++) { Set(s, "_noteDone", false); WornStats.Call(s, "NoteSkillUse", Poe2StartingSkills.PunchId, 0.2); }
            return s.EmpoweredAttacks;
        }
        Assert.Equal(0, Kept());
        Assert.InRange(Kept("Tireless") / 40.0, 22, 28);
        SupportProof.Of("Tireless", "chance_for_exerted_attacks_to_not_reduce_count_%");
    }
}
