using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Raise Shield and Shield Charge in a fight, by the amounts their texts give (InstanceSessionPoe2.WarriorShields.cs).</summary>
public class WarriorShieldsPoe2Tests
{
    const string Charge = "ShieldChargePlayer";
    const uint Raise = Poe2StartingSkills.BlockingSkillId;

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // 12 is a tower shield (28, a buckler, parries). `Bare`: no added damage, for the amounts of the shield itself.
    static InstanceSessionPoe2 World(int level, int quality, params Poe2Monster[] monsters) => Fight(Charge, level, quality, monsters, wear: [Base(5), Base(12)]);
    static InstanceSessionPoe2 Bare(params Poe2Monster[] monsters) => Fight(Charge, 1, 0, monsters, wear: [Base(5), Base(12)], added: 0);

    static void Struck(InstanceSessionPoe2 s, int damage, double at) =>
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 1000, 7, 21391, 26777), at, 0, true);

    static int Armour(InstanceSessionPoe2 s) => (((int, int))WornStats.Call(s, "OffHandDefences")!).Item1;

    // The shield's own damage and "3 to 5" (the charge), "6 to 8" (its final cone), "5 to 7" (Resonating Shield) "Added Physical Damage per
    // 15 Armour on Shield": the lowest roll has the first number, the highest the second. The charge deals up to 100% more after its 80 cells: its
    // body meets the monster's, 6 cells away, after 2.
    [Theory]
    [InlineData(Charge, 1, false, 3, 3, 6)]
    [InlineData(Charge, 1, true, 5, 5, 8)]
    [InlineData(Charge, 20, false, 85, 3, 6)]
    [InlineData(Charge, 20, true, 128, 5, 8)]
    [InlineData(Resonating, 1, false, 4, 5, 0)]
    [InlineData(Resonating, 1, true, 6, 7, 0)]
    [InlineData(Resonating, 20, false, 103, 5, 0)]
    [InlineData(Resonating, 20, true, 155, 7, 0)]
    public void The_damage_is_the_shields_and_its_armours_at_both_ends_of_the_roll(string effect, int level, bool highest, int own, int each, int ofCone)
    {
        if (!Ready) return;
        var s = Fight(effect, level, 0, [Still(206, 200)], wear: [Base(5), Base(12)], roll: highest ? 0.9999 : 0, added: 0);
        int armour = Armour(s);
        Assert.True(armour >= 15, $"{armour}");
        // "Attack Damage: 30% (94% at level 20) of Base", the cone's 70% (254%).
        double expected = (own + each * armour / 15) * (level == 1 ? 0.3 : 0.94) + (ofCone == 0 ? 0 : (own + ofCone * armour / 15) * (level == 1 ? 0.7 : 2.54));
        if (effect == Charge) expected *= 1 + 2 / 80.0;
        double hit = Hits(s, 1, 5, 1, aim: (6, 0), hold: 1.2).First().Life;
        Assert.InRange(hit, expected - 1.5, expected + 1.5);      // two hits, each in whole points
    }

    static readonly byte[] EndsAction = [0x01, 0xcc];

    // The client raises the shield for the attack's time first (0.6 s; filmed 2026-12-27: 0.536 s at 12 % more attack speed), and runs on until the server ends
    // the channel.
    [Theory]
    [InlineData(0, 0.6)]
    [InlineData(100, 0.3)]
    public void A_charge_starts_with_its_wind_up_and_ends_at_the_enemy(int faster, double windUp)
    {
        if (!Ready) return;
        var s = World(1, 0, Still(206, 200));
        s.BonusPlayerStats["attack_speed_+%"] = faster;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
        s.Handle(Release, 1.05);
        int full = s.MonsterLife(0);
        double struck = 0, ended = 0;
        for (double t = 1.06; t < 3; t += 0.01)
        {
            var sent = s.Tick(t);
            if (struck == 0 && s.MonsterLife(0) < full) struck = t;
            if (ended == 0 && sent.Any(m => m.AsSpan().StartsWith(EndsAction))) ended = t;
        }
        Assert.InRange(struck, 1 + windUp, 1.08 + windUp);
        Assert.InRange(ended, struck - 0.011, struck + 0.011);
    }

    // The client's charge begins the way the use was aimed and turns by 120 degrees a second to where its target stands now; one at the ground
    // keeps its way (0x14200dca0; the lab's film of 2026-12-27: the server ran straight on, the client in a curve, 100 cells apart in the end).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_charge_follows_the_enemy_it_is_used_at_and_no_ground(bool atEnemy)
    {
        if (!Ready) return;
        var s = World(1, 0, Still(245, 200));
        s.Handle(atEnemy ? PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 245, 200) : PresetWorldPoe2.UseAt(Slot(), 45, 0), 1);
        s.Handle(Release, 1.05);
        int full = s.MonsterLife(0);
        double struck = 0;
        var places = new List<(double At, int X, int Y)>();
        for (double t = 1.06; t < 5; t += 0.01)
        {
            if (t < 1.2) s.MonsterWalkOf(0).Place((240, 225), t);      // it has left while he raises his shield
            s.Tick(t);
            if (struck == 0 && s.MonsterLife(0) < full) struck = t;
            if (struck == 0) places.Add((t, s.Walk.Cell(t).X, s.Walk.Cell(t).Y));
        }
        Assert.Equal((200, 200), (places[0].X, places[0].Y));
        Assert.Equal(atEnemy, struck != 0);
        var run = places.Where(p => p.X > 200).ToList();
        Assert.InRange(run[0].At, 1.6, 1.7);
        if (!atEnemy)
        {
            Assert.All(run, p => Assert.Equal(200, p.Y));
            return;
        }
        Assert.InRange(run.First(p => p.X >= 205).Y, 200, 202);     // still the way it was aimed
        Assert.True(run[^1].Y > 212, $"{run[^1]}");
        Assert.True(run.Count(p => p.Y is > 202 and < 212) > 3);     // on a way, not at once
    }

    static byte[] Aim(int x, int y) => Convert.FromHexString("01A800" + x.ToString("X8") + y.ToString("X8") + Slot().ToString("X8"));

    // The client asks with its re-aims and turns when the server answers 0x1cb with the new place (0x14200d1b0): to an enemy within 10 cells of it, else that way.
    [Theory]
    [InlineData(true, true, 1.7)]
    [InlineData(true, true, 1.3)]       // while he still raises the shield
    [InlineData(true, false, 1.7)]
    [InlineData(false, true, 1.7)]
    public void A_running_charge_follows_the_cursor(bool on, bool atEnemy, double when)
    {
        if (!Ready) return;
        var s = World(1, 0, Still(260, 200), Still(atEnemy ? 258 : 100, 245));
        s.ActionSteer = on;
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 260, 200), 1);
        int first = s.MonsterLife(0), second = s.MonsterLife(1), answers = 0, last = 200;
        double struck = 0, turned = 0, ended = 0;
        for (double t = 1.01; t < 5; t += 0.01)
        {
            if (turned == 0 && t >= when)
            {
                turned = t;
                s.Tick(t);
                var at = s.Walk.Cell(t);
                var sent = s.Handle(Aim(255 - at.X, 243 - at.Y), t);
                answers = sent.Count(m => m[0] == 0x01 && m[1] == 0xcb);
                if (on) Assert.Equal((255, 243), (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(sent[0].AsSpan(15)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(sent[0].AsSpan(19))));
                Assert.Empty(s.Handle(Aim(255 - at.X, 243 - at.Y), t));      // the same place again
            }
            // The key is still held, so the next charge's start may take the end's place.
            if (s.Tick(t).Any(m => m.AsSpan().StartsWith(EndsAction) || m[0] == 0x01 && m[1] == 0xc8) && ended == 0) ended = t;
            Assert.InRange(Math.Abs(s.Walk.Cell(t).Y - last), 0, 2);        // never a jump
            last = s.Walk.Cell(t).Y;
            if (struck == 0 && (s.MonsterLife(0) < first || s.MonsterLife(1) < second)) struck = t;
            if (struck > 0 && t > struck + 1) break;        // the key is still held: the next one
        }
        Assert.Equal(on ? 1 : 0, answers);
        Assert.Equal(!on, s.MonsterLife(0) < first);
        Assert.Equal(on && atEnemy, s.MonsterLife(1) < second);
        if (on) Assert.True(last > 225, $"{last}");             // nor does the next one go back to the enemy the key was pressed on
        if (struck > 0) Assert.InRange(ended, struck - 0.011, struck + 0.011);
        else Assert.True(ended > turned);
    }

    // Held at an enemy he stands against, who cannot be pushed away, each charge ends where it begins: the next waits for its 600 ms.
    [Fact]
    public void A_held_charge_at_an_enemy_he_touches_strikes_once_in_its_attack_time()
    {
        if (!Ready) return;
        var hits = Hits(World(1, 0, Still(203, 200) with { Variety = ItemWorldPoe2.ZombieBody }), 1, 3.7, 1, aim: (3, 0), hold: 2.5);
        Assert.True(hits.Count is >= 3 and <= 6, $"{hits.Count} hits in 2.5 s");
        for (int k = 1; k < hits.Count; k++) Assert.True(hits[k].At - hits[k - 1].At >= 0.4, $"{hits[k].At - hits[k - 1].At:0.00} s between two charges");
    }

    [Fact]
    public void A_raised_shield_blocks_every_hit_without_a_light_stun_until_it_is_let_go()
    {
        if (!Ready) return;
        var s = World(1, 0, Still(206, 200));
        int life = s.PlayerLife;
        s.Handle(PresetWorldPoe2.UseAt(Raise, 5, 0), 1);
        for (double t = 1.1; t < 4; t += 0.1)
        {
            s.Tick(t);
            Struck(s, life / 4, t);
            Assert.False(s.PlayerStunned(t) && !s.PlayerHeavyStunned(t), "lightly stunned");
            if (s.PlayerHeavyStunned(t)) break;
        }
        Assert.Equal(life, s.PlayerLife);

        var plain = World(1, 0, Still(206, 200));
        for (double t = 1.1; t < 4; t += 0.1) { plain.Tick(t); Struck(plain, 20, t); }
        Assert.True(plain.PlayerLife < life);
    }

    // The mace again, with life gained on block on it, and the shield.
    static void GainsLifeOnBlock(InstanceSessionPoe2 s)
    {
        var sent = new List<byte[]>();
        SceneSetup.Undress(s, 0.15, sent);
        var mod = ItemWorldPoe2.With(("life_gained_on_block", 20));
        var (mace, shield) = (PresetWorldPoe2.Items[Base(5)], PresetWorldPoe2.Items[Base(12)]);
        var item = Poe2Items.Create(mace, 1) with { Rarity = ItemRarity.Rare, Mods = [new ItemMod(ModSection.Explicit, mod.Hash, mod.Values)] };
        Assert.True(SceneSetup.PutOn(s, item, mace, (byte)Poe2Equipment.Weapon1Row, sent));
        Assert.True(SceneSetup.PutOn(s, Poe2Items.Create(shield), shield, Poe2Equipment.OffRow(0), sent));
        SceneSetup.Dressed(s, sent);
    }

    // One blocked hit is one block: life gained on block comes once, and one block pays for one bash.
    [Theory]
    [InlineData(6, true)]
    [InlineData(-6, false)]      // from behind
    public void A_raised_shield_blocks_a_hit_once(int side, bool blocks)
    {
        if (!Ready) return;
        var s = Bare(Still(200 + side, 200));
        GainsLifeOnBlock(s);
        s.SetPools(life: s.PlayerLife / 2);
        s.Handle(PresetWorldPoe2.UseAt(Raise, 5, 0), 1);
        s.Tick(1.5);
        int life = s.PlayerLife;
        Struck(s, 5, 1.5);
        Assert.Equal(blocks ? InstanceSessionPoe2.DefenceOutcome.Blocked : InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
        if (blocks) Assert.Equal(life + 20, s.PlayerLife);
        else Assert.True(s.PlayerLife < life);
        s.Handle(Release, 1.6);
        for (double t = 1.6; t < 3; t += 1 / 60.0) s.Tick(t);
        int once = s.MonsterLife(0);
        Assert.Equal(blocks, once < Life);
        // Raised and let go again with no new block: no second bash.
        s.Handle(PresetWorldPoe2.UseAt(Raise, 5, 0), 3);
        for (double t = 3; t < 3.5; t += 1 / 60.0) s.Tick(t);
        s.Handle(Release, 3.5);
        for (double t = 3.5; t < 5; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(once, s.MonsterLife(0));
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(-6, false)]
    public void Resonating_shield_blocks_a_hit_once_and_only_from_before_the_player(int side, bool blocks)
    {
        if (!Ready) return;
        var s = Drum(1, 0, Still(200 + side, 200));
        GainsLifeOnBlock(s);
        s.SetPools(life: s.PlayerLife / 2);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        for (double t = 1; t < 2; t += 1 / 60.0) s.Tick(t);
        int life = s.PlayerLife;
        Struck(s, 5, 2);
        if (blocks) Assert.Equal(life + 20, s.PlayerLife);
        else Assert.True(s.PlayerLife < life);
    }

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(1.5, false)]
    public void Letting_go_soon_after_a_block_strikes_back(double after, bool bashes)
    {
        if (!Ready) return;
        var s = Bare(Still(206, 200), Still(206, 240));
        s.Handle(PresetWorldPoe2.UseAt(Raise, 5, 0), 1);
        s.Tick(1.5);
        Struck(s, 5, 1.5);
        int before = s.MonsterLife(0);
        for (double t = 1.5; t < 1.5 + after; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(before, s.MonsterLife(0));
        s.Handle(Release, 1.5 + after);
        for (double t = 1.5 + after; t < 4; t += 1 / 60.0) s.Tick(t);
        // 3 to 4 per 5 Armour of the shield, 80 % of it at level 1.
        int armour = Armour(s);
        double low = 3 * armour / 5, high = 4 * armour / 5;
        if (bashes) Assert.InRange(before - s.MonsterLife(0), low * 0.8 - 2, high * 0.8 + 2);
        else Assert.Equal(before, s.MonsterLife(0));
        Assert.Equal(Life, s.MonsterLife(1));
    }

    // 1.0.0c: "warcries no longer empower attacks that deal no damage". Raising the shield deals none; the blow back does.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Raising_the_shield_spends_no_warcry_and_the_blow_back_does(int level)
    {
        if (!Ready) return;
        var s = Fight("InfernalCryPlayer", level, 0, [Still(206, 200, rarity: MonsterRarity.Unique)], wear: [Base(5), Base(12)]);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 1, 0), 1);
        s.Handle(Release, 1.05);
        for (double t = 1.05; t < 3; t += 1 / 60.0) s.Tick(t);
        int had = s.EmpoweredAttacks;
        Assert.Equal(2, had);           // a unique's 20 Power, one for every 10
        void Hold(double from, double until, bool struck)
        {
            s.Handle(PresetWorldPoe2.UseAt(Raise, 5, 0), from);
            for (double t = from + 0.01; t < until; t += 1 / 60.0) s.Tick(t);
            if (struck) Struck(s, 5, until);
            Assert.Equal(had, s.EmpoweredAttacks);
            s.Handle(Release, until + 0.1);
            for (double t = until + 0.1; t < until + 1; t += 1 / 60.0) s.Tick(t);
        }
        Hold(3, 3.5, struck: false);
        Assert.Equal(had, s.EmpoweredAttacks);
        Hold(4.6, 5.1, struck: true);
        Assert.Equal(had - 1, s.EmpoweredAttacks);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    public void Shield_charge_runs_into_the_first_enemy_and_hits_harder_the_farther_it_ran(int level, int quality)
    {
        if (!Ready) return;
        (double Ran, double Met, double Beside) Run(int x)
        {
            var s = World(level, quality, Still(x, 200), Still(x, 212));
            s.ClipMoves = false;        // it stays where it met the enemy
            var hits = Hits(s, 1, 5, 2, aim: (5, 0));
            return (s.Walk.Cell(5).X - 200, hits.Where(h => h.Monster == 0).Sum(h => h.Life), hits.Where(h => h.Monster == 1).Sum(h => h.Life));
        }
        var (near, far) = (Run(215), Run(265));
        Assert.InRange(near.Ran, 5, 14);
        Assert.InRange(far.Ran, 55, 64);
        double More(double ran) => 1 + (100 + 2 * quality) / 100.0 * ran / 80;
        Near(near.Beside * More(far.Ran) / More(near.Ran), far.Beside, 0.04);
        Near(near.Met * More(far.Ran) / More(near.Ran), far.Met, 0.04);
        Assert.True(far.Met > far.Beside * 1.5, "extra damage to the one it met");

        var alone = World(level, quality, Still(200, 300));
        Hits(alone, 1, 5, 1, aim: (5, 0));
        // 80 cells, however near the aim is, and its end clip's 216.018 units.
        Assert.InRange(alone.Walk.Cell(5).X, 280 + (int)(216.018 / 10.87) - 1, 280 + (int)(216.018 / 10.87) + 1);
        var stopped = World(level, quality, Still(200, 300));
        stopped.ClipMoves = false;
        Hits(stopped, 1, 5, 1, aim: (5, 0));
        Assert.Equal(280, stopped.Walk.Cell(5).X);
    }

    // "While charging, your Shield is raised and you will Block all incoming Blockable hits"; it runs with shield_charge_base_movement_speed 90,
    // cells a second.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shield_charge_blocks_while_it_runs_and_runs_at_its_own_speed(int level)
    {
        if (!Ready) return;
        var s = World(level, 0, Still(330, 200));
        s.ClipMoves = false;
        Struck(s, 20, 0.9);
        Assert.NotEqual(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
        int life = s.PlayerLife, blocked = 0;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        List<(double At, int X)> ran = [];
        for (double t = 1; t < 5; t += 1 / 60.0)
        {
            s.Tick(t);
            int x = s.Walk.Cell(t).X;
            if (x is > 205 and < 275)
            {
                ran.Add((t, x));
                Struck(s, 20, t);
                blocked++;
                Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
            }
        }
        Assert.True(blocked > 10);
        Assert.Equal(life, s.PlayerLife);
        s.Handle(Release, 5);
        s.Tick(7);
        Struck(s, 20, 7);
        Assert.True(s.PlayerLife < life);
        double pace = (ran[^1].X - ran[0].X) / (ran[^1].At - ran[0].At);
        Assert.InRange(pace, 90 * 0.95, 90 * 1.05);
    }

    // Its cost is one of the channel (gems.json perMinute: 432 mana a minute at level 1), and a use needs what its shortest channel of 1.3 s costs.
    [Theory]
    [InlineData(1, 432)]
    [InlineData(20, 0)]
    public void Shield_charge_costs_its_levels_mana_while_it_lasts_and_needs_that_of_its_shortest_channel(int level, int minute)
    {
        if (!Ready) return;
        double each = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == Charge).At(level)!.Combat!.PerMinute["Mana"] / 60.0;
        if (minute > 0) Assert.Equal(minute / 60.0, each, 6);
        InstanceSessionPoe2 Paying(int mana)
        {
            var w = World(level, 0, Still(200, 300));
            w.Arrange("mana", 0.01, "off");
            w.Tick(0.9);
            WornStats.Set(w, "_maximumMana", 5000);
            w.SetPools(mana: mana);
            return w;
        }
        var (s, idle) = (Paying(1000), Paying(1000));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        for (double t = 1; t < 2.2; t += 1 / 60.0) { s.Tick(t); idle.Tick(t); }
        Assert.InRange(idle.PlayerMana - s.PlayerMana, each * 1.2 - 2, each * 1.2 + 2);

        int Ran(int mana)
        {
            var w = Paying(mana);
            w.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 0.91);
            for (double t = 0.91; t < 2.5; t += 1 / 60.0) w.Tick(t);
            return w.Walk.Cell(2.5).X - 200;
        }
        Assert.Equal(0, Ran((int)(each * 1.3 * 0.8)));
        Assert.True(Ran((int)(each * 1.3 * 1.2) + 1) > 20);
    }

    // "Knocks Back Enemies" of whom it ran into, 900 / 100 cells at the size factor 22 / 14 (Poe2Knockback); the one beside stays. The end
    // clip then follows the one pushed away, as far as before from its body.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shield_charge_knocks_back_whom_it_ran_into_and_runs_after_them(int level)
    {
        if (!Ready) return;
        (int Player, (int X, int Y) Met, (int X, int Y) Beside) Run(bool clip)
        {
            var s = World(level, 0, Still(240, 200), Still(240, 212));
            s.ClipMoves = clip;
            Assert.Contains(Hits(s, 1, 5, 2, aim: (5, 0)), h => h.Monster == 1);
            return (s.Walk.Cell(5).X, s.MonsterCell(0, 5), s.MonsterCell(1, 5));
        }
        var (stays, runs) = (Run(false), Run(true));
        Assert.Equal((254, 200), stays.Met);
        Assert.Equal((240, 212), stays.Beside);
        Assert.Equal(stays.Met, runs.Met);
        Assert.InRange(runs.Player - stays.Player, 13, 15);
    }

    // shield_charge_hit_damage_stun_multiplier_when_fully_charged_+%_final 400: five times the stun of a hit of the same damage.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shield_charge_stuns_five_times_as_much(int level)
    {
        if (!Ready) return;
        double PerDamage(int slot, params Poe2Monster[] monsters)
        {
            var s = Fight(Charge, level, 0, monsters, wear: [Base(5), Base(12)], rules: true, others: ("EarthquakePlayer", 1));
            int last = monsters.Length - 1;
            double life = Hits(s, 1, 2.5, monsters.Length, aim: (12, 0), slot: slot).Where(h => h.Monster == last).Sum(h => h.Life);
            Assert.True(life > 0);
            return ((StunPoe2.Poise)WornStats.Call(s, "PoiseOf", last)!).Buildup / life;
        }
        Poe2Monster Tough(int x, int y) => Still(x, y, life: 2_000_000_000);
        // The one beside is only in the area, whose hit has no other stun modifier.
        Near(5 * PerDamage(1, Tough(212, 200)), PerDamage(0, Tough(215, 200), Tough(215, 212)));
    }

    const string Resonating = "ResonatingShieldPlayer";

    static InstanceSessionPoe2 Drum(int level, int quality, params Poe2Monster[] monsters) => Fight(Resonating, level, quality, monsters, wear: [Base(5), Base(12)], added: 0);

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Resonating_shield_hammers_on_while_it_is_held_and_blocks(int level)
    {
        if (!Ready) return;
        var s = Drum(level, 0, Still(206, 200), Still(200, 218), Still(200, 235));
        int life = s.PlayerLife;
        var held = Hits(s, 1, 5, 3, aim: (5, 0), hold: 3);
        Assert.True(held.Count(h => h.Monster == 0) >= 3, $"{held.Count}");
        Assert.Equal(held.Count(h => h.Monster == 0), held.Count(h => h.Monster == 1));      // "in an area around you"
        Assert.DoesNotContain(held, h => h.Monster == 2);
        Assert.DoesNotContain(held, h => h.At > 4.9);

        var blocks = Drum(level, 0, Still(206, 200));
        blocks.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        for (double t = 1.1; t < 3; t += 0.1)
        {
            blocks.Tick(t);
            if (t > 1.6 && !blocks.PlayerHeavyStunned(t)) Struck(blocks, 20, t);
        }
        Assert.Equal(life, blocks.PlayerLife);
    }

    // The client loops the one action by itself: a further 0x1c8 waits behind the channel and beats on once that is ended.
    [Fact]
    public void Resonating_shields_beats_are_one_action_in_the_client()
    {
        if (!Ready) return;
        var s = Drum(1, 0, Still(206, 200));
        var (starts, ends, now) = (new List<double>(), new List<double>(), 1.0);
        void Note(IEnumerable<byte[]> sent)
        {
            foreach (var m in sent)
            {
                if (m.Length < 6) continue;
                int id = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m);
                if (id == InstanceSkillsPoe2.ActionStartedId && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId) starts.Add(now);
                if (id == InstanceSkillsPoe2.FinishChannelId) ends.Add(now);
            }
        }
        int life = s.MonsterLife(0), beats = 0;
        bool held = true;
        Note(s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), now));
        for (now = 1.01; now < 6; now += 0.01)
        {
            if (held && now >= 4)
            {
                held = false;
                Note(s.Handle(Release, now));
            }
            Note(s.Tick(now));
            if (s.MonsterLife(0) != life) (life, beats) = (s.MonsterLife(0), beats + 1);
        }
        Assert.True(beats >= 3, $"{beats} beats");
        Assert.Single(starts);
        Assert.InRange(Assert.Single(ends), 4, 5);
    }

    // Without the end the client beats on, and the next use waits for the beat it is in.
    [Fact]
    public void Resonating_shield_ends_with_the_beat_in_which_it_is_let_go()
    {
        if (!Ready) return;
        var s = Drum(1, 0, Still(260, 200));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        int Ends(double from, double to)
        {
            int count = 0;
            for (double t = from; t < to; t += 0.01) count += s.Tick(t).Count(m => m.AsSpan().StartsWith(EndsAction));
            return count;
        }
        Assert.Equal(0, Ends(1.01, 2));
        int now = s.Handle(Release, 2).Count(m => m.AsSpan().StartsWith(EndsAction));
        Assert.Equal(1, now + Ends(2.01, 4));
        Assert.DoesNotContain(s.Handle(Release, 4.1), m => m.AsSpan().StartsWith(EndsAction));
    }

    // active_skill_does_not_decay_heavy_stun_during_action and active_skill_heavy_stun_decay_after_action_delay_ms 2000: the player's bar stays
    // as full as it is while he hammers and for two seconds after, then goes down by half of its size a second.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Resonating_shield_keeps_the_heavy_stun_bar_for_two_seconds_after(int level)
    {
        if (!Ready) return;
        var s = Drum(level, 0, Still(300, 200));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 1);
        var poise = (StunPoe2.Poise)SkillsEastWorldPoe2.Field(s, "_playerPoise")!;
        (poise.LastHit, poise.Buildup) = (1, 1000);
        double At(double from, double to)
        {
            for (double t = from; t < to; t += 1 / 60.0) s.Tick(t);
            poise.NoDecayUntil = (double)WornStats.Call(s, "DecayHeldUntil")!;      // as before each hit on him
            poise.Decay(1000, to);
            return poise.Buildup;
        }
        Assert.Equal(1000, At(1.02, 3));
        s.Handle(Release, 3);
        Assert.Equal(1000, At(3.02, 4.9));          // the action ends no sooner than it is let go
        Assert.True(At(4.9, 6.5) < 900, $"{poise.Buildup}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Resonating_shields_damage_is_the_shields_armour(int level)
    {
        if (!Ready) return;
        var s = Drum(level, 0, Still(206, 200).With(armour: 1));
        s.CombatRandom = new ItemWorldPoe2.Always(0.999);
        s.CombatRules = true;
        ((Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_armourFullyBrokenUntil", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[0] = 40;
        double hit = Hits(s, 1, 5, 1, aim: (5, 0)).First().Life;
        // 4 to 6 of the shield (103 to 155 at level 20) and 5 to 7 per 15 Armour on it, each rolled in the middle; a fully broken armour takes a quarter more.
        int armour = Armour(s);
        double middle = (level == 1 ? 5 : 129) + (5 * armour / 15 + 7 * armour / 15) / 2.0;
        Assert.InRange(hit, middle * Share(Resonating, level, 0) * 1.25 * 0.85 - 1, middle * Share(Resonating, level, 0) * 1.25 * 1.4 + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Resonating_shield_breaks_armour_and_more_with_quality(int level)
    {
        if (!Ready) return;
        int Broken(int quality)
        {
            var s = Drum(level, quality, Still(206, 200, rarity: MonsterRarity.Unique).With(armour: 1_000_000));
            s.CombatRules = true;
            int before = s.MonsterArmour(0, 1);
            var first = Hits(s, 1, 5, 1, aim: (5, 0));
            Assert.NotEmpty(first);
            return (before - s.MonsterArmour(0, 5)) / first.Count;
        }
        int of = Gem(Resonating).At(level)!.Combat!.Sets![0].Stats["apply_X_armour_break_on_hit"];
        if (level == 1) Assert.Equal(of, Broken(0));
        else Assert.True(Broken(0) > 0);
        if (level == 1) return;     // a fifth more of 2 is still 2
        Assert.InRange(Broken(20), Math.Min(Broken(0) * 1.19, 1e9) - 1, Broken(0) * 1.21 + 1);
    }

    [Fact]
    public void Resonating_shield_takes_nothing_from_a_warcry()
    {
        if (!Ready) return;
        double First(bool cried)
        {
            var s = Fight(Resonating, 1, 0, [Still(206, 200)], wear: [Base(5), Base(12)], others: ("InfernalCryPlayer", 20));
            if (cried) Hits(s, 1, 3, 1, slot: 1, aim: (1, 0));
            return Hits(s, 3, 6, 1, aim: (5, 0)).First().Life;
        }
        Assert.Equal(First(false), First(true));
    }
}
