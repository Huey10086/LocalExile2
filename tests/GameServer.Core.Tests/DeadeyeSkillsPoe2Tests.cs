using GameServer.Core.World;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>The skills of the Lightning Arrow Deadeye preset on the real data (<see cref="PresetWorldPoe2"/>): what the
/// arrows leave, chain to and set off. Without data/poe2 they check nothing.</summary>
public class DeadeyeSkillsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    const int Life = 100_000_000;
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static void Run(InstanceSessionPoe2 s, double from, double to)
    {
        for (double t = from; t <= to; t += 0.02) s.Tick(t);
    }

    static void Shoot(InstanceSessionPoe2 s, string skill, int target, (int X, int Y) at, double now)
    {
        s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill(skill), s.MonsterId(target), at.X, at.Y), now);
        s.Handle(Release, now + 0.01);
    }

    [Fact]
    public void Lightning_arrows_beams_chain_on_from_the_monsters_they_reach()
    {
        if (!PresetWorldPoe2.Ready) return;
        // Each 25 units from the last: the third and the fourth are out of the arrow's own radius (32 units).
        int step = (int)Math.Round(InstanceSessionPoe2.AreaCells(25));
        var at = Enumerable.Range(0, 6).Select(k => (215 + step * k, 200)).ToArray();
        var s = PresetWorldPoe2.InWorld(Life, at);
        // The first use rolls two arrows, which pass a small target on both sides (the client's fan); the second three.
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Arrow"), -40, 0), 0.3);
        s.Handle(Release, 0.31);
        Run(s, 0.3, 1);
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(Life, s.MonsterLife(i)));
        Shoot(s, "Lightning Arrow", 0, at[0], 1);
        Run(s, 1, 1.9);
        // The arrow's own, one by the beam, two by its chains; Fork's arrows can reach on from there, so only the first
        // four are certain.
        for (int i = 0; i < 4; i++) Assert.True(s.MonsterLife(i) < Life, $"monster {i} was not reached");
    }

    // The client gives a beam only to whom it has a free line (0x141fa3b50): not past the gravestone that stopped the arrow's kind.
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void Lightning_arrows_beams_need_a_free_line(bool wall, bool asks, bool reached)
    {
        if (!PresetWorldPoe2.Ready) return;
        int step = (int)Math.Round(InstanceSessionPoe2.AreaCells(25)), closed = 200 + step / 2;
        var s = PresetWorldPoe2.InWorld(Life, (215, 200), (215, 200 + step));
        s.ShotGrid = ([.. Enumerable.Range(0, 400 * 400).Select(i => wall && i / 400 == closed ? (byte)0 : (byte)5)], 400, 400);
        s.ChainLines = asks;
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Arrow"), -40, 0), 0.3);     // (two arrows, which pass on both sides)
        s.Handle(Release, 0.31);
        Run(s, 0.3, 1);
        Shoot(s, "Lightning Arrow", 0, (215, 200), 1);
        Run(s, 1, 1.9);
        Assert.True(s.MonsterLife(0) < Life);
        Assert.Equal(reached, s.MonsterLife(1) < Life);
    }

    // The beam's clip strikes 77.5 ms after it starts (arc_beam.ao "contact"), and only then does it chain on.
    [Fact]
    public void Lightning_arrows_beams_strike_when_they_arrive()
    {
        if (!PresetWorldPoe2.Ready) return;
        int step = (int)Math.Round(InstanceSessionPoe2.AreaCells(25));
        var at = Enumerable.Range(0, 4).Select(k => (215 + step * k, 200)).ToArray();
        var s = PresetWorldPoe2.InWorld(Life, at);
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Arrow"), -40, 0), 0.3);
        s.Handle(Release, 0.31);
        Run(s, 0.3, 1);
        Shoot(s, "Lightning Arrow", 0, at[0], 1);
        var struck = new double[4];
        for (double t = 1; t < 1.9; t += 0.005)
        {
            s.Tick(t);
            for (int i = 0; i < 4; i++) if (struck[i] == 0 && s.MonsterLife(i) < Life) struck[i] = t;
        }
        output.WriteLine(string.Join(' ', struck.Select(t => $"{t:0.000}")));
        Assert.All(struck, t => Assert.True(t > 0));
        for (int i = 1; i < 4; i++) Assert.InRange(struck[i] - struck[i - 1], InstanceSessionPoe2.BeamSeconds - 0.006, InstanceSessionPoe2.BeamSeconds + 0.006);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Lightning_rods_stay_and_burst_again_when_a_beam_reaches_them()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        Shoot(s, "Lightning Rod", 0, (230, 200), 1);
        var made = new HashSet<string>();
        string Create(byte[] m) => Convert.ToHexString(m.AsSpan(0, 2));
        // The next use does not take the falling arrows back.
        Run(s, 1, 1.45);
        Shoot(s, "Lightning Rod", 0, (230, 200), 1.45);
        for (double t = 1.45; t <= 3; t += 0.02) foreach (var m in s.Tick(t)) made.Add(Create(m));
        Assert.Contains("02F7", made);                                // each arrow is an object of the client's
        Assert.InRange(s.LightningRods.Count, 5, 10);
        Assert.All(s.LightningRods, r => Assert.Equal(8, r.ChainsLeft));
        // 20 s, 35 % longer with Prolonged Duration II.
        Assert.All(s.LightningRods, r => Assert.InRange(r.Until - 27, 1, 3));

        int before = s.MonsterLife(0);
        var log = new List<string>();
        s.MonsterTrace = log.Add;
        Shoot(s, "Lightning Arrow", 0, (230, 200), 3);
        Run(s, 3, 4.2);
        Assert.Contains(log, l => l.StartsWith("lab-rod ", StringComparison.Ordinal) && l.EndsWith(" of LightningArrowPlayer", StringComparison.Ordinal));
        Assert.Contains(s.LightningRods, r => r.ChainsLeft < 8);
        Assert.True(s.MonsterLife(0) < before);
        made.Clear();
        for (double t = 4.2; t <= 32; t += 0.02) foreach (var m in s.Tick(t)) made.Add(Create(m));
        Assert.Contains("02FA", made);
        Assert.Empty(s.LightningRods);
    }

    // 1.404 attacks a second, 98 % increased, and Rapid Attacks II's 20 on Lightning Arrow. The live lab saw every second
    // press come to nothing (2026-12-25): the client's record had the speed, the server's own clock had not.
    [Theory]
    [InlineData("Lightning Arrow", 118, 0.34)]
    [InlineData("Bow Shot", 98, 0.37)]
    public void The_player_attacks_as_fast_as_the_skills_record_tells_the_client(string skill, int increased, double every)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (242, 200));
        s.Tick(0.5);
        // Tailwind's stacks come with the uses; its 2 % each are in both.
        int Record() => s.PlayerSkills.Single(x => x.Id == PresetWorldPoe2.Skill(skill)).RecordStats!.Single(x => x.Key == Poe2AttackTime.MainHandAttackSpeedStat).Value;
        int without = Record();
        Assert.InRange(without, increased - 4, increased);
        int presses = 0, starts = 0;
        bool Started(byte[] m) => m[0] == 1 && m[1] == 0xc8 && m[4] == 0x10 && m[5] == 0;
        for (double at = 1; at < 5; at += every, presses++)
        {
            starts += s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill(skill), s.MonsterId(0), 242, 200), at).Count(Started);
            s.Handle(Release, at + 0.05);
            for (double t = at + 0.06; t < at + every - 0.005; t += 0.01) starts += s.Tick(t).Count(Started);
        }
        Assert.Equal(presses, starts);
        Assert.InRange(1 / 1.404 / (1 + without / 100.0), every - 0.03, every);
        Assert.True(Record() > without);                               // Tailwind
    }

    // One of its own, two of Multishot II, one of Endless Munitions; the 82 % (50 for bows from the tree, 32 from the
    // gloves) are rolled as the client rolls them, from the sequence in the use's 0x1c8: each use its own roll.
    [Fact]
    [Trait("Speed", "Slow")]
    public void Each_use_of_Lightning_Rod_leaves_its_four_rods_and_the_one_its_sequence_rolls()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (300, 300));
        var bag = s.CombatStats(0);
        Assert.Equal(82, Poe2ProjectileCount.ExtraChance(bag, bow: true));
        Assert.Equal(1, bag["number_of_additional_projectiles"]);
        var rolls = new List<int>();
        var numbers = new HashSet<ushort>();
        for (int use = 0; use < 12; use++)
        {
            double at = 1 + 3 * use;
            var sent = s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Rod"), 30, 0), at).ToList();
            sent.AddRange(s.Handle(Release, at + 0.01));
            for (double t = at + 0.02; t < at + 2.9; t += 0.02) sent.AddRange(s.Tick(t));
            ushort sequence = PlayersSequences(sent, s.PlayerId).Single();
            Assert.True(numbers.Add(sequence));
            Assert.True(sequence is > 0x8000 and < 0xffff);              // the server's own: below zero for the client
            byte[] rod = [1, .. BitConverter.GetBytes(SkillObjectPoe2.ArrowTask)];
            rolls.Add(sent.Count(m => m[0] == 2 && m[1] == 0xf7 && m.AsSpan().IndexOf(rod) >= 0) - 4);
            Assert.Equal(Poe2ProjectileCount.RolledExtra(82, sequence, s.PlayerId), rolls[^1]);
        }
        Assert.Contains(0, rolls);
        Assert.Contains(1, rolls);
    }

    // The sequences of the player's actions started (0x1c8 ends in u16 sequence, u8).
    static IEnumerable<ushort> PlayersSequences(IEnumerable<byte[]> sent, uint player) => sent
        .Where(m => m.Length > 16 && m[0] == 1 && m[1] == 0xc8 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == player)
        .Select(m => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(m.Length - 3)));

    // Numbered one after another, as a caster's uses are, the rolls come out as often as the chance says.
    [Theory]
    [InlineData(82)]
    [InlineData(50)]
    [InlineData(32)]
    public void A_chance_over_many_uses_comes_as_often_as_it_says(int chance)
    {
        int came = Enumerable.Range(1, 4000).Sum(n => Poe2ProjectileCount.RolledExtra(chance, InstanceSessionPoe2.ActionSequence(n), 0x1000));
        Assert.InRange(came / 40.0, chance - 3, chance + 3);
    }

    [Fact]
    public void A_rod_carries_the_quivers_arrow_and_a_tornado_what_the_client_copies_arrows_by()
    {
        if (!PresetWorldPoe2.Ready) return;
        static bool Has(byte[] m, byte[] part) => m.AsSpan().IndexOf(part) >= 0;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        var sent = new List<byte[]>();
        Shoot(s, "Lightning Rod", 0, (230, 200), 1);
        for (double t = 1; t <= 3; t += 0.02) sent.AddRange(s.Tick(t));
        // One task: 0xac4e, no name, ProjectileOverrides row 27 (FourQuiver11Arrow, the preset's Visceral Quiver), 1.
        byte[] arrow = [1, .. BitConverter.GetBytes(SkillObjectPoe2.ArrowTask), .. BitConverter.GetBytes(SkillObjectPoe2.NoName), .. BitConverter.GetBytes(27), 1];
        Assert.Equal(s.LightningRods.Count, sent.Count(m => m[0] == 2 && m[1] == 0xf7 && Has(m, arrow)));

        sent.Clear();
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Tornado Shot"), 40, 0), 4);
        s.Handle(Release, 4.01);
        for (double t = 4; t <= 5.5; t += 0.02) sent.AddRange(s.Tick(t));
        Assert.Single(s.Tornados);
        byte[] stats = new BlobWriter().Stats([(SkillObjectPoe2.TornadoCopies, 3), (SkillObjectPoe2.TornadoCopyRange, 60)]).ToArray()[1..];
        Assert.Contains(sent, m => m[0] == 2 && m[1] == 0xf7 && Has(m, stats));
    }

    [Fact]
    public void A_tornados_ring_starts_at_the_clients_angle()
    {
        // Every arrow of a volley has its own, and the same one each time.
        float[] turns = [.. Enumerable.Range(2, 3).Select(k => InstanceSessionPoe2.TornadoTurn(0xffff, (byte)k, 1))];
        Assert.Equal(3, turns.Distinct().Count());
        Assert.All(turns, a => Assert.InRange(a, 0, 2 * MathF.PI));
        Assert.Equal(turns[0], InstanceSessionPoe2.TornadoTurn(0xffff, 2, 1));
        // The state the client starts an eight word key from (0x141c3de50).
        Assert.Equal([0x40336056u, 0xcfa3723cu, 0x3cac5f75u, 0x3793fdffu], Poe2TinyMt.SeedPrefix(8));
    }

    [Fact]
    public void A_tornado_hinders_wears_down_and_sends_out_copies_of_the_arrows_it_takes_in()
    {
        if (!PresetWorldPoe2.Ready) return;
        // One in the tornado, one on the far side of the player that only a copy can reach.
        var s = PresetWorldPoe2.InWorld(Life, (240, 200), (240, 240));
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Tornado Shot"), 40, 0), 1);
        s.Handle(Release, 1.01);
        Run(s, 1, 2.5);
        var tornado = Assert.Single(s.Tornados);
        Assert.Equal(((240, 200), 10), (tornado.Cell, tornado.HitsLeft));
        Assert.InRange(tornado.Until, 16, 18);                        // 15 s: the preset supports no duration here
        Assert.True(s.MonsterSpellDot(0) > 30328 / 60.0);             // its own, and the increases
        Assert.InRange(s.MonsterHindered(0, 2.5), 0.69, 0.71);
        Assert.Equal(1, s.MonsterHindered(1, 2.5));
        Assert.Contains("hinder", s.BuffsOn(s.MonsterId(0)));

        int far = 0;
        for (int shot = 0; shot < 4 && s.Tornados.Count > 0; shot++)
        {
            int before = s.Tornados[0].HitsLeft;
            Shoot(s, "Lightning Arrow", 0, (240, 200), 2.5 + shot * 0.6);
            Run(s, 2.5 + shot * 0.6, 3.1 + shot * 0.6);
            far = Life - s.MonsterLife(1);
            // The three arrows and the mirage's three; none of the copies, nor what they fork into.
            if (shot == 0) Assert.Equal(4, Assert.Single(s.Tornados).HitsLeft);
            if (s.Tornados.Count > 0) Assert.InRange(before - s.Tornados[0].HitsLeft, 1, 6);
        }
        output.WriteLine($"far {far}, tornados {s.Tornados.Count}");
        Run(s, 5, 7);
        Assert.Empty(s.Tornados);                                     // ten arrows, and it is gone
        Assert.True(s.MonsterHindered(0, 12) == 1);
    }

    [Fact]
    public void An_electrocuting_arrows_rod_makes_lightning_arrow_electrocute_and_activates_voltaic_mark()
    {
        if (!PresetWorldPoe2.Ready) return;
        InstanceSessionPoe2 World(bool rod, bool mark)
        {
            // Without its hit types the bar's threshold is the monster's life.
            // Low enough to be reached before the mana for the shots is gone.
            var s = PresetWorldPoe2.InWorld(125_000, (225, 200));
            s.StunBar = true;
            if (rod) Shoot(s, "Electrocuting Arrow", 0, (225, 200), 1);
            Run(s, 1, 2.5);
            if (mark) Shoot(s, "Voltaic Mark", 0, (225, 200), 2.5);
            return s;
        }
        bool Electrocutes(InstanceSessionPoe2 s)
        {
            for (int shot = 0; shot < 20; shot++)
            {
                double at = 3 + shot * 0.4;
                Shoot(s, "Lightning Arrow", 0, (225, 200), at);
                for (double t = at; t < at + 0.4; t += 0.02) { s.Tick(t); if (s.MonsterElectrocuted(0, t)) return true; }
            }
            output.WriteLine($"life {s.MonsterLife(0)}, bars {s.MonsterBars(0)}");
            return false;
        }
        Assert.False(Electrocutes(World(rod: false, mark: true)));    // Lightning Arrow alone builds up none

        var both = World(rod: true, mark: true);
        Assert.Contains("electrocuting_arrow_debuff", both.BuffsOn(both.MonsterId(0)));
        Assert.Contains("VoltaicMarkPlayer", both.MonsterDebuffs(0, 2.6));
        Assert.Contains("VoltaicMarkPlayer", both.MonsterDebuffs(0, 2.5 + 10.7));     // 8 s, 35 % longer
        Assert.DoesNotContain("VoltaicMarkPlayer", both.MonsterDebuffs(0, 2.5 + 10.9));
        Assert.True(Electrocutes(both));
        Assert.DoesNotContain("electrocuting_arrow_debuff", both.BuffsOn(both.MonsterId(0)));
        Assert.Contains("voltaic_mark_damage_buff", both.BuffsOn(both.PlayerId));
        // The buff is a stat of the player: asking for the stats while it lasts must end (it once ran round for ever).
        double seen = 3;
        while (!both.CombatStats(seen).ContainsKey("non_skill_base_all_damage_%_to_gain_as_lightning") && seen < 12) seen += 0.3;
        Assert.Equal(30, both.CombatStats(seen).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_lightning"));
        Assert.Contains("VoltaicMarkPlayer", both.MonsterDebuffs(0, 3));              // Eternal Mark: not the first time
    }

    [Fact]
    public void Tailwind_grows_with_each_use_speeds_the_player_up_and_goes_with_a_hit()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (225, 200));
        double walk = s.Walk.Speed, evasion = s.PlayerEvasion(1);
        for (int shot = 0; shot < 12; shot++)
        {
            Assert.Equal(Math.Min(10, shot), s.Tailwind);
            Shoot(s, "Lightning Arrow", 0, (225, 200), 1 + shot * 0.8);
            Run(s, 1 + shot * 0.8, 1.8 + shot * 0.8);
        }
        Assert.Equal(10, s.Tailwind);
        Assert.Contains("tailwind", s.BuffsOn(s.PlayerId));
        // 10 % on top of what the character has: its sheet's increases add up with it.
        Assert.InRange(s.Walk.Speed / walk, 1.05, 1.101);
        Assert.True(s.PlayerEvasion(11) > evasion * 1.2);
        Assert.Equal(20, s.CombatStats(11).GetValueOrDefault("skill_speed_+%") - PresetWorldPoe2.InWorld(Life, (225, 200)).CombatStats(1).GetValueOrDefault("skill_speed_+%"));
    }

    // A quiver's "increased Damage with Bow Skills" adds up as "increased Damage with Bows" does (the client's 0x1426af5fe).
    [Fact]
    public void Damage_with_bow_skills_counts_for_a_bow_attack()
    {
        if (!PresetWorldPoe2.Ready) return;
        int Damage(string? stat, MonsterRarity rarity = MonsterRarity.Normal)
        {
            var s = PresetWorldPoe2.InWorld(Life, rarity, (225, 200));
            if (stat is not null) s.BonusPlayerStats[stat] = 300;
            s.Tick(0.5);
            Shoot(s, "Bow Shot", 0, (225, 200), 1);
            Run(s, 1, 1.9);
            return Life - s.MonsterLife(0);
        }
        int plain = Damage(null), bow = Damage("bow_damage_+%");
        Assert.True(plain > 0 && bow > plain, $"{plain}, {bow}");
        Assert.Equal(bow, Damage("damage_+%_with_bow_skills"));
        // Another weapon's, and those with a condition: only where it is met.
        Assert.Equal(plain, Damage("mace_damage_+%"));
        Assert.Equal(plain, Damage("damage_+%_while_using_charm"));
        Assert.Equal(plain, Damage("damage_+%_to_rare_and_unique_enemies"));
        Assert.True(Damage("damage_+%_to_rare_and_unique_enemies", MonsterRarity.Rare) > Damage(null, MonsterRarity.Rare));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void War_banner_needs_glory_and_then_speeds_up_who_stands_in_it()
    {
        if (!PresetWorldPoe2.Ready) return;
        // A normal monster gives 1 Glory a hit, once every half second.
        var s = PresetWorldPoe2.InWorld(int.MaxValue / 200, (225, 200));
        s.Tick(1);
        // The gem's second skill places it (GloryPoe2Tests); data from before 2026-12-25 has only the reservation.
        uint placed = PresetWorldPoe2.Skill("War Banner") | (PresetWorldPoe2.Gems.Triggered("WarBannerPlayer") is null ? 0 : 1u << 12);
        byte[] banner = PresetWorldPoe2.UseAt(placed, 0, 0);
        Assert.DoesNotContain(s.Handle(banner, 1.1), m => m[0] == 1 && m[1] == 0xc8);    // refused: the client plays nothing
        s.Tick(1.2);
        Assert.Null(s.WarBanner);
        double at = 1.2;
        for (int shot = 0; shot < 400 && s.Glory < 100; shot++, at += 0.55)
        {
            Shoot(s, "Bow Shot", 0, (225, 200), at);
            Run(s, at, at + 0.55);
        }
        output.WriteLine($"glory {s.Glory} at {at:0.0} s, tailwind {s.Tailwind}, stages {s.WindDancerStages}");
        Assert.Equal(100, s.Glory);
        Assert.Equal(3, s.WindDancerStages);
        int before = s.CombatStats(at).GetValueOrDefault("attack_speed_+%");
        s.Handle(banner, at);
        s.Tick(at + 0.02);
        Assert.InRange(s.WarBanner!.Value.Until - at, 13.4, 13.6);          // 10 s, 35 % longer
        Assert.Equal(before + 25, s.CombatStats(at + 0.5).GetValueOrDefault("attack_speed_+%"));
        Run(s, at + 0.02, at + 14);
        Assert.Null(s.WarBanner);
        Assert.Equal(before, s.CombatStats(at + 14.5).GetValueOrDefault("attack_speed_+%"));
    }

    [Fact]
    public void Firing_leaves_a_mirage_that_shoots_for_its_time_and_comes_again_after_its_cooldown()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (225, 200));
        s.Tick(0.5);
        Assert.Null(s.Mirage);
        Shoot(s, "Bow Shot", 0, (225, 200), 1);
        s.Tick(1.02);
        var mirage = s.Mirage!.Value;
        Assert.InRange(mirage.Until - 1, 6.6, 6.8);                      // 4.95 s, 35 % longer
        Run(s, 1.02, 2.5);
        int own = Life - s.MonsterLife(0);
        Run(s, 2.5, 7.6);
        Assert.True(Life - s.MonsterLife(0) > own * 2, "the mirage goes on alone");
        output.WriteLine($"{s.Mirage?.Shots} shots, {Life - s.MonsterLife(0)} damage, {own} with the player's own shot");
        Run(s, 7.6, 7.9);
        Assert.Null(s.Mirage);
        Shoot(s, "Bow Shot", 0, (225, 200), 7.9);
        Assert.Null(s.Mirage);                                          // 10 s, 40 % faster: 7.14 s from the first
        Run(s, 7.9, 8.6);
        Shoot(s, "Bow Shot", 0, (225, 200), 8.7);
        Assert.NotNull(s.Mirage);
    }

    [Fact]
    public void The_mirage_a_tornado_and_a_banner_stand_still_while_the_client_is_paused()
    {
        if (!PresetWorldPoe2.Ready) return;
        InstanceSessionPoe2 WithGlory()
        {
            var made = PresetWorldPoe2.InWorld(Life, (225, 200));
            made.Tick(0.5);
            WornStats.Call(made, "GainGlory", 0, 0.5);
            foreach (object held in ((System.Collections.IDictionary)WornStats.Get(made, "_glory")!).Values) held.GetType().GetField("Amount")!.SetValue(held, 100.0);
            Assert.Equal(100, made.Glory);
            return made;
        }
        var s = WithGlory();
        uint placed = PresetWorldPoe2.Skill("War Banner") | (PresetWorldPoe2.Gems.Triggered("WarBannerPlayer") is null ? 0 : 1u << 12);
        s.Handle(PresetWorldPoe2.UseAt(placed, 0, 0), 0.6);
        Run(s, 0.62, 1.5);
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Tornado Shot"), -20, 0), 1.5);
        s.Handle(Release, 1.51);
        Run(s, 1.52, 3);
        Shoot(s, "Bow Shot", 0, (225, 200), 3);
        Run(s, 3.02, 4.5);
        var (mirage, tornado, banner) = (s.Mirage!.Value, Assert.Single(s.Tornados), s.WarBanner!.Value);
        int life = s.MonsterLife(0);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 4.5);
        Run(s, 4.5, 24.5);
        Assert.InRange(s.MonsterLife(0), life - Life / 100, life);   // an arrow in the air at most
        HeldSkillsPoe2TestsLockout.Pause(s, false, 24.5);
        s.Tick(24.51);
        Assert.InRange(s.Mirage!.Value.Shots, mirage.Shots, mirage.Shots + 1);
        Assert.Equal((mirage.Id, mirage.Until), (s.Mirage.Value.Id, s.Mirage.Value.Until));
        Assert.Equal(tornado.Until, Assert.Single(s.Tornados).Until, 6);
        Assert.Equal(banner.Until, s.WarBanner!.Value.Until, 6);

        // Glory is lost from 15 s after the last gain on.
        s = WithGlory();
        HeldSkillsPoe2TestsLockout.Pause(s, true, 1);
        Run(s, 1, 31);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 31);
        Run(s, 31, 44);
        Assert.Equal(100, s.Glory);
    }

    [Fact]
    public void The_mirage_does_not_shoot_at_a_boss_that_is_away()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (225, 200));
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, Phases = [new("one") { Moves = [] }] });
        WornStats.Call(s, "ArriveBosses");
        s.Tick(0.5);
        Shoot(s, "Bow Shot", 0, (225, 200), 1);
        Run(s, 1.02, 3);
        int shots = s.Mirage!.Value.Shots;
        Assert.True(shots > 0);
        s.MakeUntargetable(0, 2, 3);
        Run(s, 3, 4.9);
        Assert.Equal(shots, s.Mirage!.Value.Shots);
        Run(s, 4.9, 7);
        Assert.True(s.Mirage!.Value.Shots > shots);
    }

    // The live lab's ring (2026-12-25): twelve monsters 22 cells round a tornado, the player at its edge.
    [Fact]
    public void The_mirages_arrows_beam_round_a_ring_and_the_tornado_does_not_reach_it()
    {
        if (!PresetWorldPoe2.Ready) return;
        var ring = Enumerable.Range(0, 12).Select(k => (X: 216 + (int)Math.Round(22 * Math.Cos(k * Math.PI / 6)), Y: 200 + (int)Math.Round(22 * Math.Sin(k * Math.PI / 6)))).ToArray();
        var s = PresetWorldPoe2.InWorld(Life, ring);
        s.Tick(0.5);
        // The preset fires one projectile more and may roll another; the client brings those down 17 to 24 cells from the aim, in the ring.
        // This use has the one at the aim alone.
        (string Stat, int Less)[] more = [("number_of_additional_projectiles", -1), ("chance_to_fire_1_additional_projectile_%_with_rollover", -100)];
        foreach (var (stat, less) in more) s.BonusPlayerStats[stat] = less;
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Tornado Shot"), 16, 0), 1);
        s.Handle(Release, 1.01);
        Run(s, 1.02, 2.7);
        foreach (var (stat, _) in more) s.BonusPlayerStats.Remove(stat);
        output.WriteLine($"tornados {s.Tornados.Count}, lost before the mirage {string.Join(' ', ring.Select((_, i) => Life - s.MonsterLife(i)))}, mirage {s.Mirage}");
        // One arrow a shot: without the tree's and the bow's additional ones (The_mirage_fires_the_players_additional_arrows).
        s.BonusPlayerStats["number_of_additional_projectiles"] = -s.CombatStats(2.7)["number_of_additional_projectiles"];
        s.BonusPlayerStats["chance_to_fire_1_additional_projectile_%_with_rollover"] = -1000;
        Shoot(s, "Bow Shot", 0, (216, 200), 2.7);
        Assert.Single(s.Tornados);
        Assert.All(ring, (_, i) => Assert.Equal(Life, s.MonsterLife(i)));  // its radius is 10 units, about 9 cells
        var shots = new List<double>();
        var struck = new List<double>();
        uint mirage = s.Mirage!.Value.Id;
        for (double t = 2.72; t < 6.1; t += 0.01)
        {
            // Its hits name the mirage, not the player, whose Bow Shot lands before its first.
            int hits = s.Tick(t).Count(m => m[0] == 1 && m[1] == 0xcd && Convert.ToHexString(m, 2, 4) == mirage.ToString("X8"));
            if (s.Mirage?.Shots is int n && n != shots.Count) shots.Add(t);
            struck.AddRange(Enumerable.Repeat(t, hits));
        }
        // A shot's hits: its arrow's after a flight of about 0.17 s, then its beams' and their two chains', 0.0775 s each.
        var rounds = shots.Select(shot => struck.Where(t => t - shot is > 0.1 and < 0.425).ToList()).ToList();
        output.WriteLine(string.Join(' ', rounds.Select(r => $"{r.Count} in {(r.Count > 0 ? r[^1] - r[0] : 0):0.00} s")));
        var full = rounds.Where(r => r.Count == ring.Length).Select(r => r[0]).ToList();
        Assert.All(rounds.SkipLast(1), r => Assert.InRange(r[^1] - r[0], 3 * InstanceSessionPoe2.BeamSeconds, 0.27));
        // Every full round is one of the mirage's: struck, 4 beams, 2 chains each. 1.404 attacks a second, 98 % and
        // Rapid Attacks II's 20 % increased: 0.327 s.
        Assert.InRange(full.Count, shots.Count - 1, shots.Count);
        Assert.InRange((shots[^1] - shots[0]) / (shots.Count - 1), 0.32, 0.335);
        Assert.All(full, t => Assert.Contains(shots, shot => t - shot is > 0.1 and < 0.25));
    }

    // The preset's bow has one more arrow and 82 % for another, which the client rolls for the mirage as for the player.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(1, 82)]
    public void The_mirage_fires_the_players_additional_arrows(int more, int chance)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (225, 200));
        var bag = s.CombatStats(0);
        s.BonusPlayerStats["number_of_additional_projectiles"] = more - bag["number_of_additional_projectiles"];
        s.BonusPlayerStats["chance_to_fire_1_additional_projectile_%_with_rollover"] = chance - Poe2ProjectileCount.ExtraChance(bag, bow: true);
        s.Tick(0.5);
        Shoot(s, "Bow Shot", 0, (225, 200), 1);
        var volleys = new List<int>();
        for (double t = 1.02; t < 6; t += 0.01)
        {
            int before = s.Mirage?.Shots ?? 0;
            var known = Arrows().ToHashSet();
            s.Tick(t);
            if (s.Mirage?.Shots > before) volleys.Add(Arrows().Count(p => !known.Contains(p)));
        }
        output.WriteLine(string.Join(' ', volleys));
        Assert.True(volleys.Count >= 8);
        if (chance == 0) Assert.All(volleys, n => Assert.Equal(1 + more, n));
        else Assert.Equal([1 + more, 2 + more], volleys.Distinct().Order());

        List<object> Arrows() => [.. ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_skillProjectiles")!).Cast<object>().Where(p =>
            p.GetType().GetField("Use")!.GetValue(p) is { } use && use.GetType().GetProperty("Actor")!.GetValue(use) is uint)];
    }

    [Fact]
    public void Lightning_arrows_record_tells_the_client_how_many_beams_and_how_far()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var s = PresetWorldPoe2.InWorld(Life, (225, 200));
        var stats = s.PlayerSkills.Single(k => k.Id == PresetWorldPoe2.Skill("Lightning Arrow")).SkillStats!;
        Assert.True(stats.Single(x => x.Key == InstanceGemsPoe2.BeamTargetsStat).Value > 0);
        Assert.True(stats.Single(x => x.Key == InstanceGemsPoe2.AreaRadiusStat).Value > 0);
        Assert.DoesNotContain(s.PlayerSkills.Single(k => k.Id == PresetWorldPoe2.Skill("Tornado Shot")).SkillStats ?? [], x => x.Key == InstanceGemsPoe2.BeamTargetsStat);
    }

    [Fact]
    public void A_flask_speeds_the_attacks_up_for_eight_seconds()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        double Speed(double now) => System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("sheet", now).Result.Data)
            .GetProperty("skills").EnumerateArray().Single(k => k.GetProperty("name").GetString() == "Lightning Rod").GetProperty("usesPerSecond").GetDouble();
        double before = Speed(1);
        s.Handle(Convert.FromHexString("008C0000000000"), 1);
        output.WriteLine($"{before} then {Speed(1.1)}");
        Assert.InRange(Speed(1.1) - before, 0.06, 0.1);   // 6 % of the bow's 1.4 a second
        Run(s, 1.1, 9.2);
        Assert.Equal(before, Speed(9.2), 3);
    }

    [Fact]
    public void Bow_attack_speed_counts_for_bow_attacks_only()
    {
        var stats = new Dictionary<string, int> { ["attack_speed_+%"] = 10, ["bow_attack_speed_+%"] = 6 };
        int Of(params string[] types) => GameServer.Core.World.Poe2PassiveStats.SkillStats(stats, types).Single(x => x.Stat == "attack_speed_+%").Value;
        Assert.Equal(16, Of("Attack", "Bow"));
        Assert.Equal(10, Of("Attack", "Melee"));
    }

    [Fact]
    public void Evasion_counts_the_body_armours_share_and_rises_after_a_hit_on_an_enemy()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        s.BonusPlayerStats["number_of_additional_projectiles"] = -1;    // one arrow, straight: Endless Munitions makes it two, either side of the aim
        double quiet = s.PlayerEvasion(1);
        Shoot(s, "Bow Shot", 0, (230, 200), 1);
        Run(s, 1, 1.8);
        double fighting = s.PlayerEvasion(1.8);
        output.WriteLine($"evasion {quiet:0}, fighting {fighting:0}, armour {s.PlayerArmour(1.8):0}");
        // 30 % more on the pieces' own rating; the body armour's 100 % adds to the increases of its share.
        Assert.InRange(quiet, 3500, 4100);   // the pieces' quality moves it
        Assert.InRange(fighting / quiet, 1.10, 1.12);   // and 10 % of the stack of Tailwind the shot gave
    }

    // "31% increased Mana Cost Efficiency": the cost is divided by 1.31.
    [Fact]
    public void Mana_cost_efficiency_divides_the_cost()
    {
        var stats = new Dictionary<string, int> { ["base_mana_cost_efficiency_+%"] = 31 };
        Assert.Equal(1 / 1.31, GameServer.Core.World.Poe2PassiveStats.CostMore(stats), 6);
    }

    // "Supported Skills deal 20% more Damage": the text has no condition (gem_stat_descriptions, 1.0).
    [Fact]
    public void Deliberation_makes_every_hit_of_its_skill_stronger() =>
        Assert.Equal("More", SupportsPoe2.Bucket("support_deliberation_damage_+%_final", 20));

    // The client's calculator 0x142641f70: (1 + the increases) x the finals; 0x141c21c50 lays it on the skill's own penalty.
    [Fact]
    public void Deliberation_makes_the_walk_during_its_skill_slower()
    {
        const string final = "support_deliberation_movement_speed_penalty_+%_final_while_performing_action";
        int Of(Dictionary<string, int> stats, params string[] types) =>
            GameServer.Core.World.Poe2SkillRecordStats.PenaltyChange(n => stats.GetValueOrDefault(n), types);
        Assert.Equal(30, Of(new() { [final] = 30 }, "Attack"));
        Assert.Equal(17, Of(new() { [final] = 30, ["movement_speed_penalty_+%_while_performing_action"] = -10 }, "Attack"));
        Assert.Equal(0, Of(new() { ["movement_speed_penalty_+%_while_performing_spells"] = -20 }, "Attack"));
        Assert.Equal(-91, GameServer.Core.World.Poe2SkillRecordStats.PaceChangeWith(-70, 30), 6);
        Assert.Equal("WalkPenalty", SupportsPoe2.Bucket(final, 30));
        if (!PresetWorldPoe2.Ready) return;
        // The preset's Lightning Arrow has the support, its Bow Shot has not: the record the client walks by says so.
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        Assert.Equal(30, s.RecordStat(PresetWorldPoe2.Skill("Lightning Arrow"), Protocol.Poe2Build.Stat(0x5495)));
        Assert.Equal(0, s.RecordStat(PresetWorldPoe2.Skill("Bow Shot"), Protocol.Poe2Build.Stat(0x5495)));
        SupportProof.Of("Deliberation", final);
    }

    [Fact]
    public void An_arrow_reaches_as_far_as_the_client_flies_it()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (340, 200));     // 140 cells; the client's range is 150
        s.BonusPlayerStats["number_of_additional_projectiles"] = -1;    // one arrow, straight: Endless Munitions makes it two, either side of the aim
        Shoot(s, "Bow Shot", 0, (340, 200), 1);
        Run(s, 1, 7);
        Assert.True(s.MonsterLife(0) < Life);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Arrows_that_flew_far_and_shocked_monsters_take_the_trees_conditional_damage()
    {
        if (!PresetWorldPoe2.Ready) return;
        // Bow Shot: one arrow and nothing after it. With middle dice, shots at one that stands near against one that stands far.
        double Average(int x)
        {
            var s = WornStats.Roll(PresetWorldPoe2.InWorld(Life, (x, 200)), new ItemWorldPoe2.Always(0.5));
            s.BonusPlayerStats["number_of_additional_projectiles"] = -1;    // one arrow, straight: Endless Munitions makes it two, either side of the aim
            double at = 1;
            for (int shot = 0; shot < 3; shot++, at += 1.2) { Shoot(s, "Bow Shot", 0, (x, 200), at); Run(s, at, at + 1.2); }
            return Life - s.MonsterLife(0);
        }
        // 10 cells are 1.1 metres: nothing; 70 cells 7.6: the whole 20 %.
        double near = Average(210), far = Average(270);
        output.WriteLine($"near {near}, far {far}: {far / near:0.000}");
        Assert.InRange(far / near, 1.08, 1.32);
    }

    [Fact]
    public void A_mark_aimed_at_the_ground_marks_nothing_and_costs_nothing()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (225, 200));
        int mana = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Voltaic Mark"), 24, 0), 1);
        s.Tick(1.1);
        Assert.Empty(s.MonsterDebuffs(0, 1.1));
        Assert.True(s.PlayerMana >= mana);
    }

    [Fact]
    public void A_shocked_monster_killed_by_an_arrow_readies_herald_of_thunder()
    {
        if (!PresetWorldPoe2.Ready) return;
        // One that dies of the arrow but not before it is shocked: many shots at a middling life.
        var s = PresetWorldPoe2.InWorld(60_000, (225, 200), (232, 200), (239, 200), (246, 200), (253, 200));
        int most = 0;
        for (int shot = 0; shot < 25; shot++)
        {
            int target = Enumerable.Range(0, 5).FirstOrDefault(i => s.MonsterLife(i) > 0, -1);
            if (target < 0) break;
            Shoot(s, "Lightning Arrow", target, (225 + 7 * target, 200), 1 + shot * 0.8);
            for (double t = 1 + shot * 0.8; t < 1.8 + shot * 0.8; t += 0.02) { s.Tick(t); most = Math.Max(most, s.ThunderHits); }
        }
        Assert.InRange(most, 1, 5);    // three and the quality's two; the arrow's other hits of the same moment release some already
    }

    [Fact]
    public void Lightning_hits_of_the_supported_skill_summon_living_lightnings_that_throw_three_bolts_each()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200), (236, 200));
        Shoot(s, "Electrocuting Arrow", 0, (230, 200), 1);
        var bolts = new Dictionary<uint, int>();
        int most = 0, hitsOfTheirs = 0;
        for (double t = 1; t <= 25; t += 0.02)
        {
            foreach (var m in s.Tick(t))
            {
                uint from = m.Length > 6 ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) : 0;
                if (m[0] == 0x01 && m[1] == 0xc8 && from != s.PlayerId && s.MinionVariety(from) == InstanceSessionPoe2.LivingLightningVariety) bolts[from] = bolts.GetValueOrDefault(from) + 1;
                if (m[0] == 0x01 && m[1] == 0xcd && bolts.ContainsKey(from)) hitsOfTheirs++;
            }
            most = Math.Max(most, s.MinionIds.Count);
        }
        Assert.InRange(most, 1, 8);
        Assert.NotEmpty(bolts);
        Assert.All(bolts.Values, n => Assert.Equal(3, n));
        Assert.True(hitsOfTheirs >= bolts.Count * 3, $"{hitsOfTheirs} hits of {bolts.Count}");
        Assert.Empty(s.MinionIds);
    }

    // The client rolls the hits at the player against the evasion it has been sent, so each stage's comes with the stage.
    [Fact]
    [Trait("Speed", "Slow")]
    public void Each_stage_of_wind_dancer_sends_the_evasion_it_gives_at_once()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (206, 200), (290, 200));
        s.CombatRules = true;
        static int? Sent(IEnumerable<byte[]> messages) => messages.Where(m => m[0] == 0x01 && m[1] == 0xd3 && m[13] == 0)
            .Select(GearSpiritPoe2Tests.StatsOf).Where(v => v.ContainsKey(Poe2CharacterStats.EvasionRating))
            .Select(v => (int?)v[Poe2CharacterStats.EvasionRating]).LastOrDefault();
        var evasions = new List<int>();
        for (double t = 1; t <= 40; t += 0.02)
        {
            int before = s.WindDancerStages;
            var sent = s.Tick(t);
            if (s.WindDancerStages == before) continue;
            int? evasion = Sent(sent);
            Assert.True(evasion is not null, $"stage {s.WindDancerStages} at {t:0.00} s without its evasion");
            evasions.Add(evasion.Value);
        }
        Assert.Equal(3, evasions.Count);
        Assert.Equal(evasions.Order().Distinct(), evasions);
        Assert.True(Sent(s.WasHit(40)) < evasions[0]);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_hit_spends_wind_dancer_for_a_gale_that_wounds_maims_and_pushes_back()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (206, 200), (290, 200));
        Run(s, 1, 40);
        int stages = s.WindDancerStages;
        Assert.True(stages > 0);
        int evasion = s.MonsterEvasion(0, 40);
        var sent = s.WasHit(40).ToList();
        Assert.Equal(0, s.WindDancerStages);
        Assert.True(s.MonsterLife(0) < Life);
        Assert.Equal(Life, s.MonsterLife(1));
        Assert.Contains("maim", s.BuffsOn(s.MonsterId(0)));
        // The client draws it: the further skill of Wind Dancer's gem, then its action with the stages as data.
        Assert.True(sent.FindIndex(m => m[0] == 0x02 && m[1] == 0xf9) is >= 0 and var record && record < sent.FindIndex(m => m[0] == 0x01 && m[1] == 0xf9));
        string shown = Convert.ToHexString(sent.Single(m => m[0] == 0x01 && m[1] == 0xf9));
        Assert.Contains((PresetWorldPoe2.Skill("Wind Dancer") | 0x1000).ToString("X8"), shown);
        Assert.Contains($"800001{stages:X2}000000", shown);
        Assert.Equal(1 - 0.30, s.MonsterMaimed(0, 41), 3);
        Assert.Equal(1, s.MonsterMaimed(0, 44.5), 3);
        Assert.True(s.MonsterEvasion(0, 41) <= evasion);
        // Flag 0x800 and kind bit 8, the distance percent last: 25 % a stage, 40 % more with the Knockback support.
        var hit = sent.First(m => m[0] == 0x01 && m[1] == 0xcd);
        Assert.Equal(0x08, hit[13] & 0x08);
        Assert.Equal(0x08, hit[15] & 0x08);
        int percent = System.Buffers.Binary.BinaryPrimitives.ReadInt16BigEndian(hit.AsSpan(hit.Length - 2));
        Assert.Equal((int)Math.Round((1.4 * (1 + 0.25 * stages) - 1) * 100), percent);
        Run(s, 40, 40.3);
        Assert.InRange(s.MonsterCell(0, 40.3).X - 206, (int)Poe2Knockback.Cells(percent) - 2, (int)Poe2Knockback.Cells(percent) + 1);
    }

    [Fact]
    public void Every_skills_record_has_what_the_client_reads_without_a_check()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        // Without the art's stats the client's Tornado Shot, Toxic Growth, Explosive Spear and Storm Lance read through a
        // null; without the divisors Temper Weapon and Thrashing Vines divide by 0. Either ends the client.
        uint Modular = Protocol.Poe2Build.Stat(0x4523), Arrows = 0x35b, Spears = Protocol.Poe2Build.Stat(0x4522), Spread = Protocol.Poe2Build.Stat(0x42b9);
        var divisors = new Dictionary<string, uint> { ["imbue_weapon_max_exerts"] = Protocol.Poe2Build.Stat(0x53f2), ["awakened_forest_spawn_vines_per_X%_cast_time"] = Protocol.Poe2Build.Stat(0x570b) };
        Assert.Equal(divisors.Keys, Poe2SkillRecordStats.DivisorStats);
        int arrows = 0, spears = 0;
        var divided = new HashSet<string>();
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Sets is [_, ..]))
        {
            var (flags, constants) = (gem.Effect.Sets![0].Flags, gem.Effect.Sets[0].Stats);
            foreach (int level in new[] { gem.Levels[0].GemLevel, gem.Levels[^1].GemLevel })
            {
                var record = InstanceGemsPoe2.Skill(gem, level, 0)?.RecordStats ?? [];
                if (flags.Contains("has_modular_projectiles_enabled") && !gem.Is("CrossbowSkill"))
                {
                    Assert.Contains((Modular, 1), record);
                    Assert.True(record.Contains((Arrows, 1)) != record.Contains((Spears, 1)), gem.Name);
                    if (record.Contains((Arrows, 1))) arrows++; else spears++;
                }
                foreach (var (name, key) in divisors)
                    if (constants.ContainsKey(name))
                    {
                        Assert.Contains((key, constants[name]), record);
                        divided.Add(name);
                    }
                Assert.Equal(record.Count, record.Select(s => s.Key).Distinct().Count());
            }
        }
        Assert.True(arrows >= 30 && spears >= 10, $"{arrows} records with arrows, {spears} with spears");
        Assert.Equal(2, divided.Count);
        var world = PresetWorldPoe2.InWorld(Life, (240, 200));
        Assert.Equal(1, world.RecordStat(PresetWorldPoe2.Skill("Tornado Shot"), Modular));
        Assert.True(world.RecordStat(PresetWorldPoe2.Skill("Tornado Shot"), Spread) > 0);
        Assert.Equal(1, world.RecordStat(PresetWorldPoe2.Skill("Bow Shot"), Modular));
    }

    [Fact]
    public void The_knockback_is_the_clients()
    {
        Assert.Equal(4 * 22 / 14.0, Poe2Knockback.Cells(0), 6);
        Assert.Equal(8 * 22 / 15.0, Poe2Knockback.Cells(100, 10), 6);
        var plain = InstanceSkillsPoe2.ActionHit(1, 2, InstanceSkillsPoe2.MeleeHitFlags, 5);
        var pushed = InstanceSkillsPoe2.ActionHit(1, 2, InstanceSkillsPoe2.MeleeHitFlags, 5, knockback: 40);
        Assert.Equal(plain.Length + 2, pushed.Length);
        HitBuildupPoe2.Add(pushed, HitBuildupPoe2.Pin, 0.5);
        Assert.Equal(new byte[] { 0, 0, 0, HitBuildupPoe2.Encode(0.5), 0, 40 }, pushed[^6..]);
    }

    [Fact]
    public void An_arrow_that_is_a_source_of_chaining_lightning_strikes_a_rod_in_its_way()
    {
        if (!PresetWorldPoe2.Ready) return;
        // The rods stand between the player and the monster, which is out of the rods' and beams' reach.
        var s = PresetWorldPoe2.InWorld(Life, (290, 200));
        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Rod"), 20, 0), 1);
        s.Handle(Release, 1.01);
        Run(s, 1, 3);
        Assert.All(s.LightningRods, r => Assert.Equal(8, r.ChainsLeft));
        Shoot(s, "Lightning Arrow", 0, (290, 200), 3);
        Run(s, 3, 4.5);
        Assert.Contains(s.LightningRods, r => r.ChainsLeft < 8);
    }

    [Fact]
    public void The_record_carries_the_beams_chains_and_not_the_arrows()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        uint skill = PresetWorldPoe2.Skill("Lightning Arrow");
        // What the client's beams count by (0x141d78c70 reads 0x4ebd); number_of_chains (0xa8) would be the arrow's too.
        Assert.Equal(2, s.RecordStat(skill, GameServer.Core.World.Poe2SkillStatKeys.ByName["unscaled_number_of_chains_for_beams_from_modifiers"]));
        Assert.Equal(0, s.RecordStat(skill, 0xa8));
        Assert.Equal(0, s.RecordStat(skill, ProjectileContinuationPoe2.ChainsStat));
    }

    [Theory]
    [InlineData("Lightning Arrow")]
    [InlineData(null)]   // the bow's own shot
    public void An_attacks_record_carries_the_players_accuracy(string? gem)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        uint skill = gem is null ? Poe2StartingSkills.WeaponAttackId : PresetWorldPoe2.Skill(gem);
        // The client's own roll takes both from the record (0x142314e40); without them its arrows miss at 95 %.
        int accuracy = s.RecordStat(skill, InstanceSessionPoe2.MainHandAccuracyStat);
        output.WriteLine($"{gem ?? "bow shot"}: accuracy {accuracy}");
        Assert.True(accuracy > 0);
        Assert.Equal((int)Math.Round(s.PlayerAccuracy(0), MidpointRounding.AwayFromZero), accuracy);
        Assert.Equal(-90, s.RecordStat(skill, InstanceSessionPoe2.AccuracyFalloffStat));
    }

    [Theory]
    [InlineData("Lightning Arrow")]
    [InlineData(null)]   // the bow's own shot
    public void A_shots_record_has_the_client_release_it_at_the_bow_and_look_for_a_monster_before_it(string? gem)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        uint skill = gem is null ? Poe2StartingSkills.WeaponAttackId : PresetWorldPoe2.Skill(gem);
        foreach (string flag in new[] { "projectile_uses_contact_position", "projectile_uses_contact_direction",
            "check_for_targets_between_initiator_and_projectile_source" })
            Assert.Equal(1, s.RecordStat(skill, Poe2SkillStatKeys.ByName[flag]));
    }

    [Fact]
    public void The_boots_keep_chill_off_the_player()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(Life, (230, 200));
        Assert.True(s.PlayerAilmentImmune(PlayerAilmentPoe2.Chill, 1));
        Assert.False(s.PlayerAilmentImmune(PlayerAilmentPoe2.Shock, 1));
    }

    /// <summary>Sets a switch of the server (RodStopsArrows), so it runs alone.</summary>
    [Collection(SharedState.Name)]
    public class RodSwitchPoe2Tests
    {
        [Fact]
        public void An_arrow_forks_from_the_rod_it_strikes()
        {
            if (!PresetWorldPoe2.Ready) return;
            // No monster is there, so only a rod can make an arrow fork.
            bool Forks(bool stops)
            {
                bool before = InstanceSessionPoe2.RodStopsArrows;
                InstanceSessionPoe2.RodStopsArrows = stops;
                try
                {
                    var s = PresetWorldPoe2.InWorld(Life);
                    s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Rod"), 240, 200), 1);
                    s.Handle(Release, 1.01);
                    Run(s, 1, 4);
                    // Beyond the bow, where the arrow starts.
                    var rod = s.LightningRods.Where(r => r.Cell.X > 215).OrderBy(r => Math.Abs(r.Cell.X - 200) + Math.Abs(r.Cell.Y - 200)).First();
                    // Several uses: each rolls its own number of arrows, and two pass the rod on both sides.
                    bool seen = false;
                    for (int use = 0; use < 6; use++)
                    {
                        double from = 4 + use;
                        s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("Lightning Arrow"), rod.Cell.X - 200, rod.Cell.Y - 200), from);
                        s.Handle(Release, from + 0.01);
                        for (double t = from + 0.02; t < from + 1; t += 0.01) { s.Tick(t); seen |= s.ForkedInFlight > 0; }
                    }
                    return seen;
                }
                finally { InstanceSessionPoe2.RodStopsArrows = before; }
            }
            Assert.True(Forks(true));
            Assert.False(Forks(false));
        }
    }
}
