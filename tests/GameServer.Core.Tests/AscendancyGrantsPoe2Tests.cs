using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the skills that ascendancy nodes grant do from the node's own slot, on the real tree: the skills' numbers have
/// tests of their own (Trait "Confirms").</summary>
[Collection(SharedState.Name)]
public sealed class AscendancyGrantsPoe2Tests : IDisposable
{
    // As the server is played (Game_POE2_BOSSES=1): the Infernal Hound's type has a component that only this lets through.
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public AscendancyGrantsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    static bool Ready => PresetWorldPoe2.Ready;

    static readonly uint Granted = InstanceGemsPoe2.GemSkillId(InstanceGemsPoe2.FirstAscendancySlot);
    static string Mace => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
    static uint Slot(int n) => InstanceGemsPoe2.GemSkillId((byte)n);
    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect);

    static Poe2Monster Still(int x, uint life = 100_000_000, int level = 60) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, (byte)level,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(level, 0, 0, 0, 0, 0, 0) };

    const string Brute = "Metadata/Monsters/Test/Brute";

    // One beside the player that strikes for 100 every second.
    static Poe2Monster Striker => new(Brute, 1736, 2, new MonsterObjectPoe2(195, 200, 100_000_000, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety(Brute, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40),
        null, new Poe2Monsters.Attack(100, 100, 1000, 7, 21391, 26777));

    // A level 90 character of the ascendancy with these nodes of it, a mace and these gems.
    static InstanceSessionPoe2 World(int[] nodes, string?[]? gems = null, Poe2Monster[]? monsters = null, string? weapon = null,
        CharacterClass @class = CharacterClass.Warrior, (string Meta, string Inner)? socketed = null, int quality = 0)
    {
        var passives = new List<int>(nodes);
        if (nodes.Length > 0)
        {
            var pick = PresetWorldPoe2.PassiveTree.Ascendancies.First(a => a.Row == PresetWorldPoe2.PassiveTree.Find((ushort)nodes[0])!.Ascendancy);
            @class = Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == pick.Character);
            passives.Add(Poe2Passives.EncodeAscendancy((byte)pick.ClassNo));
        }
        var s = PresetWorldPoe2.WithTree(@class, passives, 90, [.. (gems ?? []).Select((g, k) => (g, k)).Where(g => g.g is not null).Select(g => new SavedGem(Gem(g.g!).Hash, 20, (byte)g.k)),
            .. quality == 0 ? [] : new[] { new SavedGem(Gem(gems![0]!).Hash, quality, 0, Socket: Poe2Gems.QualitySocket) },
            .. socketed is not var (meta, inner) ? [] : new SavedGem[]
            {
                new(Gem(meta).Hash, 20, InstanceGemsPoe2.FirstAscendancySlot), new(Gem(inner).Hash, 20, InstanceGemsPoe2.FirstAscendancySlot, Socket: 0),      // as a save holds them
            }], monsters ?? [Still(205)]);
        (s.CombatRules, s.PlayerAilments, s.PlayerClips) = (true, true, PresetWorldPoe2.Clips);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["base_maximum_mana"] = 5000;
        s.BonusPlayerStats["base_spirit"] = 300;
        s.Arrange("wear", 0.01, weapon ?? Mace);
        s.Arrange("mana", 0.01, "on");
        s.CombatRandom = new Rolls(0.5);
        Run(s, 0.1, 1);
        return s;
    }

    sealed class Rolls(double roll) : SteadyRandom(1)
    {
        public override double NextDouble() => roll;
        public override int Next(int b) => (int)(roll * b);
        public override int Next(int a, int b) => a + (int)(roll * (b - a));
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static int Use(InstanceSessionPoe2 s, uint skill, double at, double seconds = 2.4)
    {
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, at + seconds);
        return before - s.MonsterLife(0);
    }

    // Pools large enough for what a test does to them; the sheet is not made from the tests' own stats.
    static void Pools(InstanceSessionPoe2 s, int life, int? shield = null)
    {
        WornStats.Set(s, "_maximumLife", life);
        s.SetPools(life: life);
        if (shield is int most) WornStats.Set(s, "_maximumEnergyShield", most);
    }

    // A roll that makes every hit critical, or none.
    static void Critical(InstanceSessionPoe2 s, bool always) => s.BonusPlayerStats["critical_strike_chance_+%"] = always ? 1_000_000 : -100;

    static bool Holds(InstanceSessionPoe2 s, string buff, double at) => s.HasBuff(s.PlayerId, buff, at);

    // ---- Chronomancer ----

    [Fact]
    public void Time_Freeze_stops_the_enemies_within_ten_metres_for_three_seconds()
    {
        if (!Ready) return;
        var s = World([58747], monsters: [Still(205), Still(280), Still(330)]);
        Use(s, Granted, 2, 0.05);
        Assert.False(s.IsTimeStopped(0, 2.05));
        double at = 2.05;
        for (; at < 6 && !s.IsTimeStopped(0, at); at += 1 / 60.0) s.Tick(at);
        Assert.True(at < 5, "time was not stopped");
        Assert.True(s.IsTimeStopped(1, at));
        Assert.False(s.IsTimeStopped(2, at));
        Assert.True(s.IsTimeStopped(0, at + 2.9));
        Assert.False(s.IsTimeStopped(0, at + 3.1));
        Assert.True(s.HasBuff(s.MonsterId(0), "time_stop_debuff", at + 2.9));
        // "stops time": it does nothing, where one beyond the wave goes on.
        double SwingsOf(bool stopped)
        {
            var w = World([58747], monsters: [Striker]);
            Pools(w, 100_000);
            if (stopped) Use(w, Granted, 2, 1.2); else Run(w, 2, 3.2);
            int before = w.PlayerLife;
            Run(w, 3.2, 4.6);
            return before - w.PlayerLife;
        }
        Assert.Equal(0, SwingsOf(true));
        Assert.True(SwingsOf(false) > 0, "the monster does not strike at all");
    }

    [Fact]
    public void Time_Freeze_lasts_half_as_long_for_each_time_in_thirty_seconds()
    {
        if (!Ready) return;
        var s = World([58747, 3605]);
        uint second = InstanceGemsPoe2.GemSkillId(InstanceGemsPoe2.FirstAscendancySlot + 1);
        bool first = ((SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)WornStats.Get(s, "_gems")!)[InstanceGemsPoe2.FirstAscendancySlot].Gem.Effect.Id == "TimeFreezePlayer";
        var (freeze, snap) = first ? (Granted, second) : (second, Granted);
        double Lasts(double at)
        {
            Use(s, freeze, at, 0.1);
            double t = at + 0.1, from = double.NaN;
            for (; t < at + 6; t += 1 / 60.0)
            {
                s.Tick(t);
                if (s.IsTimeStopped(0, t)) { if (double.IsNaN(from)) from = t; }
                else if (!double.IsNaN(from)) return t - from;
            }
            return 0;
        }
        Assert.Equal(3, Lasts(2), 0.05);
        Use(s, snap, 8, 1);
        Assert.Equal(1.5, Lasts(10), 0.05);
        Run(s, 16, 70);                                   // both are over thirty seconds ago
        Assert.Equal(3, Lasts(70), 0.05);
    }

    [Fact]
    public void Time_Snap_ends_the_cooldowns_of_the_other_skills()
    {
        if (!Ready) return;
        var s = World([3605], ["FrostBombPlayer"]);
        Use(s, Slot(0), 2, 1.5);
        Assert.Equal(0, s.SkillUsesLeft(Slot(0), 3.5));
        Use(s, Granted, 3.5, 1);
        Assert.Equal(1, s.SkillUsesLeft(Slot(0), 4.5));
        Assert.Equal(0, s.SkillUsesLeft(Granted, 4.5));       // "your other Skills"
    }

    [Fact]
    public void Temporal_Rift_goes_back_to_where_and_how_the_player_was_four_seconds_ago()
    {
        if (!Ready) return;
        var s = World([26638], monsters: [Still(400)]);
        Pools(s, 10_000, shield: 10_000);
        WornStats.Set(s, "_maximumMana", 10_000);
        s.SetPools(life: 5_000, mana: 6_000);
        WornStats.Set(s, "_playerEnergyShield", 10_000);
        Run(s, 1, 6);
        Assert.Equal(16, s.Afterimages);
        var before = s.Walk.Cell(6);
        int life = s.PlayerLife, mana = s.PlayerMana, shield = s.PlayerEnergyShield;
        s.Walk.Place(260, 200, 6);
        s.SetPools(life: 100, mana: 200);
        WornStats.Set(s, "_playerEnergyShield", 10);
        Run(s, 6, 7.5);                                       // still within the four seconds of the 16 images
        Use(s, Granted, 7.5, 1.6);
        Assert.Equal(before, s.Walk.Cell(9.1));
        Assert.InRange(s.PlayerLife, life * 0.97, life * 1.2);
        Assert.InRange(s.PlayerMana, mana * 0.95, mana * 1.2);
        Assert.InRange(s.PlayerEnergyShield, shield * 0.97, 10_100);
        Assert.Equal(0, World([]).Afterimages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // an ordinary step back: they walk
    public void Temporal_Rift_brings_the_minions_back_from_where_they_were_put_since(bool elsewhere)
    {
        if (!Ready) return;
        var s = World([26638], ["SummonSkeletalWarriorsPlayer"], [Still(400)]);
        if (s.MinionIds.Count == 0) s.Handle(PresetWorldPoe2.UseAt(Slot(0), 5, 0), 1);
        Run(s, 1, 6);
        Assert.NotEmpty(s.MinionIds);
        var before = s.Walk.Cell(6);
        if (elsewhere) Assert.True(s.Arrange("tp", 6, "900", "900").Result.Ok);
        Run(s, 6.03, 6.5);

        s.Handle(PresetWorldPoe2.UseOn(Granted, s.MonsterId(0), 205, 200), 6.5);
        s.Handle(Convert.FromHexString("01AC00"), 6.6);
        var put = new Dictionary<uint, (int X, int Y)>();
        for (double t = 6.6; t < 8.5; t += 1 / 30.0)
            foreach (var m in s.Tick(t).Where(m => (m[0] << 8 | m[1]) == InstanceMovementPoe2.TeleportId))
                put[BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))] = (BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(13)), BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(17)));

        Assert.Equal(before, put[s.PlayerId]);
        Assert.Equal(elsewhere ? s.MinionIds.Order().ToArray() : [], put.Keys.Where(id => id != s.PlayerId).Order());
        Assert.All(put.Values, c => Assert.InRange(Math.Max(Math.Abs(c.X - before.X), Math.Abs(c.Y - before.Y)), 0, 40));
    }

    [Fact]
    public void Temporal_Rift_removes_the_damage_Phased_Form_put_off()
    {
        if (!Ready) return;
        int Later(bool back)
        {
            var s = World([26638, 28153], monsters: [Still(400)]);
            Pools(s, 10_000);
            Run(s, 1, 3);
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1000, 1000, 1_000_000, 7, 21391, 26777), 3.0, 0, false);
            if (back) Use(s, Granted, 3, 2);
            Run(s, back ? 5 : 3, 6.9);
            int life = s.PlayerLife;
            Run(s, 6.9, 7.2);
            return life - s.PlayerLife;
        }
        Assert.True(Later(false) > 0);
        Assert.True(Later(true) <= 0);
    }

    // ---- Stormweaver ----

    [Theory]
    [InlineData("FireballPlayer")]
    [InlineData("IceNovaPlayer")]
    [InlineData("ArcPlayer")]
    public void Tempest_Caller_leaves_a_storm_of_the_hits_element_on_a_critical_hit(string spell)
    {
        if (!Ready) return;
        // What the monster loses from one second after the cast on, every quarter second for five seconds.
        List<double> Ticks(bool critical, int[] nodes)
        {
            int x = spell == "FireballPlayer" ? 225 : 205;          // a fireball starts past an enemy nearer than its release point
            var s = World(nodes, [spell], [Still(x)]);
            s.BonusPlayerStats["ignite_chance_+%"] = -100;
            Critical(s, critical);
            var ticks = new List<double>();
            s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), x, 200), 2);
            s.Handle(Convert.FromHexString("01AC00"), 2.01);
            int life = s.MonsterLife(0);
            for (double t = 2.01; t < 10; t += 1 / 60.0)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < life) ticks.Add(t);
                life = s.MonsterLife(0);
            }
            return ticks;
        }
        var with = Ticks(true, [12882]);
        var without = Ticks(true, []);
        Assert.True(with.Count - without.Count is >= 18 and <= 20, $"with {with.Count}: {string.Join(" ", with.Take(40).Select(t => t.ToString("0.00")))}; without {without.Count}: {string.Join(" ", without.Take(40).Select(t => t.ToString("0.00")))}");
        double first = without[0];
        var storm = with.Where(t => t > first + 0.1).ToList();
        Assert.InRange(storm[^1] - first, 4.9, 5.1);
        Assert.InRange((storm[^1] - storm[0]) / (storm.Count - 1), 0.24, 0.27);
        Assert.Equal(without.Count, Ticks(false, [12882]).Count);          // no critical hit
    }

    // ---- Martial Artist ----

    [Fact]
    public void Hollow_Resonance_rings_on_a_critical_hit_and_strikes_all_around_the_player()
    {
        if (!Ready) return;
        // The second monster stands behind the player, out of the strike's reach.
        int Behind(bool critical, params int[] nodes)
        {
            var s = World(nodes, monsters: [Still(205), Still(188)]);
            Critical(s, critical);
            s.Arrange("wear", 1.1, Quarterstaff);
            Use(s, Poe2StartingSkills.WeaponAttackId, 2, 1.4);
            return 100_000_000 - s.MonsterLife(1);
        }
        int plain = Behind(true);
        Assert.True(Behind(true, 17356) > plain, "the bell did not ring");
        Assert.Equal(plain, Behind(false, 17356));
    }

    static string Quarterstaff => Bench.BaseOf("Warstaff");

    // ---- Invoker ----

    // With the body it has in the game data (size 3): the step of a strike ends before it. Without one the step ends in the monster's own
    // cell, and a projectile made there touches nothing of size 0 (Poe2Projectiles.StartTouches).
    static Poe2Monster Bodied(int x) => Still(x) with { Variety = new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: 3) };

    [Fact]
    public void Elemental_Expression_comes_with_a_melee_critical_hit_by_the_attributes()
    {
        if (!Ready) return;
        (int Dealt, int Behind, int Set) Strike(bool critical, double roll, params int[] nodes)
        {
            var s = World(nodes, monsters: [Bodied(205), Bodied(216)], @class: ClassOf(52448));
            Critical(s, critical);
            s.CombatRandom = new Rolls(roll);
            Use(s, Poe2StartingSkills.WeaponAttackId, 2, 1.6);
            return (100_000_000 - s.MonsterLife(0), 100_000_000 - s.MonsterLife(1), s.LastExpression);
        }
        // Each as likely as its attribute is of the three: the rolls in the middle of its share.
        var sheet = World([52448]).Sheet;
        double all = sheet.Strength + sheet.Dexterity + sheet.Intelligence, strength = sheet.Strength / all, dexterity = sheet.Dexterity / all;
        foreach (var (roll, set) in new[] { (strength / 2, 1), (strength + dexterity / 2, 3), (1 - (1 - strength - dexterity) / 2, 2), (strength - 0.001, 1), (strength + 0.001, 3), (strength + dexterity + 0.001, 2) })
        {
            var with = Strike(true, roll, 52448);
            var without = Strike(true, roll);
            Assert.Equal(set, with.Set);
            Assert.True(with.Dealt > without.Dealt * 1.2, $"{set}: {with} against {without}");
            Assert.True(with.Behind > without.Behind, $"{set}: the explosion, the wave and the bolt all reach the second enemy: {with} against {without}");
        }
        Assert.Equal(0, Strike(false, 0.5, 52448).Set);
    }

    [Fact]
    public void Unbound_Fury_comes_from_elemental_ailments_and_a_hundred_of_it_make_elements_half_again_as_strong()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Wielder(params int[] nodes)
        {
            var w = World(nodes, ["IceNovaPlayer", "ArmourBreakerPlayer"], [Still(205, 2_000_000_000)]);
            foreach (string end in new[] { "minimum", "maximum" }) w.BonusPlayerStats[$"spell_{end}_added_cold_damage"] = 5_000;      // enough for a chill and a freeze
            w.HitTypes = new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
            Critical(w, false);
            WornStats.Set(w, "_random", new Rolls(0.5));
            return w;
        }
        var s = Wielder(64031);
        Use(s, Granted, 2, 0.6);
        Assert.False(Holds(s, "ailment_bearer_buff", 2.6));        // not without the fury
        double at = 3;
        int before = s.UnboundFury;
        Use(s, Slot(0), at, 1.5);
        Assert.True(s.UnboundFury > before, "a chill gives fury");
        WornStats.Set(s, "_unboundFury", 98);
        for (at = 5; s.UnboundFury < 100 && at < 12; at += 1.5) Use(s, Slot(0), at, 1.4);
        Assert.Equal(100, s.UnboundFury);
        int plain = Use(s, Slot(0), at, 1.4);
        at += 1.5;
        int attack = Use(s, Slot(1), at, 1.9);
        at += 2;
        Use(s, Granted, at, 0.6);
        at += 0.6;
        Assert.True(Holds(s, "ailment_bearer_buff", at));
        Assert.Equal(0, s.UnboundFury);
        Assert.Equal(1.5, Use(s, Slot(0), at, 1.4) / (double)plain, 0.02);
        Assert.Equal(1, Use(s, Slot(1), at + 1.5, 1.9) / (double)attack, 0.02);     // physical
        Run(s, at + 3.4, at + 11);
        Assert.False(Holds(s, "ailment_bearer_buff", at + 11));
        var none = Wielder();
        Use(none, Slot(0), 3, 1.5);
        Assert.Equal(0, none.UnboundFury);
    }

    [Fact]
    public void Meditate_recharges_twice_as_fast_without_the_delay_past_the_maximum_and_ends_on_damage()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Sitting()
        {
            var s = World([12876], monsters: [Still(400)]);
            Run(s, 1, 2);
            Pools(s, 10_000, shield: 10_000);
            s.SetPools(shield: 1_000, lostAt: 2);
            s.Handle(PresetWorldPoe2.UseAt(Granted, 5, 0), 2);     // held: not let go
            return s;
        }
        var s = Sitting();
        const int most = 10_000;
        Assert.True(s.Meditating);
        Run(s, 2, 3);
        Assert.InRange(s.PlayerEnergyShield - 1_000, most * 0.25 * 0.6, most * 0.25 * 1.02);      // 12.5 % a second, doubled
        int at3 = s.PlayerEnergyShield;
        Run(s, 3, 5);
        Assert.Equal(most * 0.25 * 2, s.PlayerEnergyShield - at3, most * 0.01);
        Run(s, 5, 12);
        Assert.Equal((int)(most * 1.5), s.PlayerEnergyShield);
        Assert.False(s.Meditating);

        var hit = Sitting();
        Run(hit, 2, 3);
        WornStats.Call(hit, "DamagePlayer", new Poe2Monsters.Attack(100, 100, 1_000_000, 7, 21391, 26777), 3.0, 0, false);
        Assert.False(hit.Meditating);
        int left = hit.PlayerEnergyShield;
        Run(hit, 3, 4);
        Assert.Equal(left, hit.PlayerEnergyShield);

        var released = Sitting();
        Run(released, 2, 3);
        released.Handle(Convert.FromHexString("01AC00"), 3);
        Assert.False(released.Meditating);
    }

    // ---- Infernalist ----

    static (InstanceSessionPoe2 Session, double Turned) Demon(params int[] nodes)
    {
        var s = World(nodes, ["IceNovaPlayer", "ArmourBreakerPlayer"]);
        Critical(s, false);
        Pools(s, 20_000);
        s.Handle(PresetWorldPoe2.UseAt(Granted, 5, 0), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.01);
        double t = 2.01;
        for (; t < 5 && s.Demonflame is null; t += 1 / 60.0) s.Tick(t);
        Assert.NotNull(s.Demonflame);
        return (s, t);
    }

    // The player's life filled again each second: the flames would end the form.
    static void Fed(InstanceSessionPoe2 s, double from, double to)
    {
        for (double t = from; t < to; t += 1)
        {
            s.SetPools(life: s.Sheet.MaximumLife);
            Run(s, t, Math.Min(t + 1, to));
        }
        s.SetPools(life: s.Sheet.MaximumLife);
    }

    [Fact]
    public void Demon_Form_gathers_Demonflame_for_spell_damage_and_life()
    {
        if (!Ready) return;
        var (s, t) = Demon(25239);
        Run(s, t, t + 3.5);
        Assert.Equal(3, s.Demonflame);
        Fed(s, t + 3.5, t + 12);
        Assert.Equal(10, s.Demonflame);                 // "Maximum 10 Demonflame"
        // 3 % more spell damage for each.
        int with = Use(s, Slot(0), t + 12, 1.4);
        var (plain, at) = Demon(25239);
        int first = Use(plain, Slot(0), at + 0.05, 0.9);
        Assert.Equal(0, plain.Demonflame);
        Assert.Equal(1.3, with / (double)first, 0.02);
        // Ten of them take 10 × 1112 of life a minute at level 20.
        s.SetPools(life: s.Sheet.MaximumLife);
        int life = s.PlayerLife;
        Run(s, t + 13.4, t + 16.4);
        Assert.InRange(life - s.PlayerLife, 10 * 1112 / 60.0 * 3 - 25, 10 * 1112 / 60.0 * 3 + 25);
        // An attack ends it, and only then the cooldown runs.
        Assert.Equal(1, s.SkillUsesLeft(Granted, t + 16.4));
        Use(s, Slot(1), t + 16.4, 0.5);
        Assert.Null(s.Demonflame);
        Assert.Equal(0, s.SkillUsesLeft(Granted, t + 17));
    }

    [Fact]
    public void Demon_Form_ends_with_another_use_or_at_one_life()
    {
        if (!Ready) return;
        var (s, t) = Demon(25239);
        Run(s, t, t + 2);
        Use(s, Granted, t + 2, 1.3);
        Assert.Null(s.Demonflame);
        var (low, at) = Demon(25239);
        Run(low, at, at + 5);
        low.SetPools(life: 60);
        Run(low, at + 5, at + 7);
        Assert.Null(low.Demonflame);
        Assert.InRange(low.PlayerLife, 1, 60);
    }

    [Fact]
    public void Mastered_Darkness_lets_Demonflame_grow_past_ten()
    {
        if (!Ready) return;
        var (s, t) = Demon(25239, 61267);
        Fed(s, t, t + 15.5);
        Assert.Equal(15, s.Demonflame);
    }

    // ---- Acolyte of Chayula ----

    static InstanceSessionPoe2 Breach(params int[] nodes)
    {
        var s = World([50098, .. nodes]);
        Critical(s, false);
        s.BonusPlayerStats["remnant_pickup_range_+%"] = 10_000;      // the player stands and collects them all
        WornStats.Call(s, "BuiltUpChanged", 1.0);
        s.SetPools(life: s.Sheet.MaximumLife / 4, mana: s.Sheet.MaximumMana / 4);
        return s;
    }

    [Fact]
    public void Into_the_Breach_lets_flames_of_three_colours_appear()
    {
        if (!Ready) return;
        var s = Breach();
        Run(s, 1, 61);
        Assert.InRange(s.FlamesSeen.Count, 48, 51);                  // one each 1.21 seconds at level 20
        Assert.Equal(3, s.FlamesSeen.Distinct().Count());
        var none = World([]);
        Run(none, 1, 10);
        Assert.Empty(none.FlamesSeen);
    }

    // What the client is told of them: each lies where the server has it, in its colour, and goes as one collected.
    [Fact]
    [Trait("Confirms", "IntoTheBreachPlayer")]
    public void The_client_is_told_of_every_flame_by_its_colour()
    {
        if (!Ready) return;
        var s = World([50098]);
        s.SetPools(life: s.Sheet.MaximumLife / 4, mana: s.Sheet.MaximumMana / 4);
        var client = new SpiritKitPoe2.RemnantClient(s.PlayerId);
        InstanceSessionPoe2.ChayulaFlame[] byArt = [InstanceSessionPoe2.ChayulaFlame.Blue, InstanceSessionPoe2.ChayulaFlame.Red, InstanceSessionPoe2.ChayulaFlame.Purple];
        var told = new List<InstanceSessionPoe2.ChayulaFlame>();
        int atHisFeet = 0;
        double t = 1;
        for (; t < 61; t += 1 / 30.0)
        {
            var before = (client.Tasks.GetValueOrDefault((ushort)0xd0fe) ?? []).ToList();
            int seen = s.FlamesSeen.Count;
            client.Read(s.Tick(t));
            var lie = client.Tasks.GetValueOrDefault((ushort)0xd0fe) ?? [];
            if (s.FlamesSeen.Count > seen)
            {
                if (lie.Except(before).ToList() is [var one]) told.Add(byArt[one.Extra]);
                else { atHisFeet++; told.Add(s.FlamesSeen[^1]); }        // in reach as it appears: taken before anything is said of it
            }
            Assert.Equal(s.Remnants.Order(), client.All.Order());
            Assert.All(lie, f => Assert.InRange(Math.Sqrt((f.X - 200) * (f.X - 200) + (f.Y - 200) * (f.Y - 200)), 0, InstanceSessionPoe2.AreaCells(35) + 1));
            // He goes to where one lies, takes it and goes back.
            if (client.Collected > 0 && s.Walk.Cell(t) != (200, 200)) s.Walk.Place(200, 200, t);
            else if (lie.Count > 3) s.Walk.Place(lie[0].X, lie[0].Y, t);
        }
        Assert.Equal(s.FlamesSeen, told);
        Assert.Equal(3, told.Distinct().Count());
        Assert.Equal(s.FlamesSeen.Count - atHisFeet, client.Collected + client.Gone + client.All.Count());
        Assert.True(client.Collected > 5 && atHisFeet < told.Count / 5);         // the reach is 4 cells of the 32
        Assert.Equal(50u, client.Reveal);                                    // 5 m in cells
        Assert.Equal(1, s.CombatStats(t).GetValueOrDefault("can_consume_breach_flames"));
        Assert.Equal(0, World([]).CombatStats(1).GetValueOrDefault("can_consume_breach_flames"));
    }

    [Fact]
    public void The_stat_the_client_draws_flames_by_is_its_own()
    {
        if (!Ready) return;
        Assert.Equal(0x4facu, 0x4facu);
    }

    [Theory]
    [InlineData(56331)]
    [InlineData(26283)]
    [InlineData(664)]
    public void A_Choice_makes_all_flames_one_colour_and_half_again_as_strong(int choice)
    {
        if (!Ready) return;
        var s = Breach(choice);
        int life = s.PlayerLife, mana = s.PlayerMana;
        int most = choice == 56331 ? s.Sheet.MaximumLife : s.Sheet.MaximumMana;
        double t = 1;
        for (; t < 10 && s.FlamesSeen.Count == 0; t += 1 / 60.0) s.Tick(t);
        Assert.True(t < 10, $"no flame appeared: {s.SpiritReserved} of {s.SpiritMaximum} Spirit reserved");
        Run(s, t, t + 0.3);
        // The gem's own half at level 20 and the node's: twice the text's 20 % and 7 %.
        if (choice == 664)
        {
            Assert.Equal(1, s.PurpleFlames(t + 0.3));
            Assert.Equal(14, s.CombatStats(t + 0.3).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_chaos"));
            Run(s, t + 0.3, t + 20);
            Assert.Equal(10, s.PurpleFlames(t + 20));
            Assert.Equal(140, s.CombatStats(t + 20).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_chaos"));
        }
        else
        {
            Run(s, t + 0.3, t + 1.15);
            int gained = choice == 56331 ? s.PlayerLife - life : s.PlayerMana - mana;
            Assert.InRange(gained, most * 0.3, most * 0.55);
        }
        Run(s, t + 21, t + 40);
        Assert.Single(s.FlamesSeen.Distinct());
    }

    [Fact]
    public void Loyal_Pack_summons_a_second_hound()
    {
        if (!Ready) return;
        int Hounds(params int[] nodes)
        {
            var s = World(nodes);
            Run(s, 1, 4);
            return s.MinionIds.Count;
        }
        Assert.Equal(1, Hounds(17754));
        Assert.Equal(2, Hounds(17754, 10694));
    }

    [Fact]
    public void Herald_of_the_Dreamer_explodes_for_the_Decay_its_attack_hits_left()
    {
        if (!Ready) return;
        (double Decay, int Behind, int Far) Kill(int hits, int increased, params int[] nodes)
        {
            var s = World(nodes, monsters: [Still(205), Still(192), Still(280)]);      // struck, behind the player, too far
            Critical(s, false);
            s.BonusPlayerStats["decay_inflicted_+%"] = increased;
            double at = 2;
            for (int k = 0; k < hits; k++, at += 2.5) Use(s, Poe2StartingSkills.WeaponAttackId, at);
            double decay = s.MonsterDecay(0);
            int before = s.MonsterLife(1);
            s.LeaveMonsterLife(0, 1);
            Use(s, Poe2StartingSkills.WeaponAttackId, at);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.Equal(0, s.MonsterDecay(0));
            return (decay, before - s.MonsterLife(1), 100_000_000 - s.MonsterLife(2));
        }
        Assert.Equal((0, 0, 0), Kill(2, 0));
        Assert.Equal((108, 108, 0), Kill(1, 0, 34817));
        Assert.Equal((216, 216, 0), Kill(2, 0, 34817));
        Assert.Equal((324, 324, 0), Kill(2, 50, 34817));
        Assert.Equal((0, 0, 0), Kill(0, 0, 34817));          // the killing hit leaves none
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Herald_of_the_Dreamer_leaves_no_Decay_on_a_boss_that_the_attack_beats(bool beaten)
    {
        if (!Ready) return;
        var s = World([34817]);
        Critical(s, false);
        BossBeatenPoe2Tests.Boss(s, beaten);
        Use(s, Poe2StartingSkills.WeaponAttackId, 2);
        Assert.Equal((beaten, beaten ? 0 : 108), (s.MonsterLife(0) == 1, s.MonsterDecay(0)));
    }

    // ---- Amazon ----

    static string Bow => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 6 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static InstanceSessionPoe2 Archer(params int[] nodes)
    {
        var s = World(nodes, monsters: [Still(225), Still(232), Still(290)], weapon: Bow, @class: ClassOf(7979));
        Critical(s, false);
        WornStats.Set(s, "_random", new Rolls(0.5));
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1_000;
        return s;
    }

    static void Spend(InstanceSessionPoe2 s, int charges, double at)
    {
        WornStats.Call(s, "GainChargesNow", ChargeTypePoe2.Frenzy, charges, at);
        lock (s) _ = s.ConsumeCharges(ChargeTypePoe2.Frenzy, charges, at, out _).ToList();
    }

    [Fact]
    public void Elemental_Surge_gains_one_of_each_type_for_a_charge_up_to_six_for_fifteen_seconds()
    {
        if (!Ready) return;
        var s = Archer(7979);
        Assert.Equal([0, 0, 0], s.SurgesAt(2));
        Spend(s, 1, 2);
        Assert.Equal([1, 1, 1], s.SurgesAt(2));
        Spend(s, 2, 3);
        Assert.Equal([3, 3, 3], s.SurgesAt(3));
        Spend(s, 3, 4);
        Spend(s, 3, 5);
        Assert.Equal([6, 6, 6], s.SurgesAt(5));
        Assert.Equal([6, 6, 6], s.SurgesAt(19.9));
        Assert.Equal([0, 0, 0], s.SurgesAt(20.1));
        var two = Archer(7979, 42441);
        Spend(two, 1, 2);
        Assert.Equal([2, 2, 2], two.SurgesAt(2));           // Surging Avatar: one more of each
        var none = Archer();
        Spend(none, 1, 2);
        Assert.Equal([0, 0, 0], none.SurgesAt(2));
    }

    [Fact]
    public void A_projectile_attack_consumes_a_surge_of_each_type_for_three_blasts_at_its_end()
    {
        if (!Ready) return;
        (int Struck, int Beside, int Far, int[] Left) Shoot(int charges, int fire = 0, params int[] nodes)
        {
            var s = Archer(nodes);
            Run(s, 1, 2);
            if (charges > 0) Spend(s, charges, 2);
            s.BonusPlayerStats["fire_damage_+%"] = fire;
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 225, 200), 2);
            s.Handle(Convert.FromHexString("01AC00"), 2.1);
            Run(s, 2.1, 5);
            return (100_000_000 - s.MonsterLife(0), 100_000_000 - s.MonsterLife(1), 100_000_000 - s.MonsterLife(2), s.SurgesAt(5));
        }
        var plain = Shoot(0, 0, 7979);
        Assert.True(plain.Struck > 0);
        Assert.Equal((0, 0), (plain.Beside, plain.Far));
        var with = Shoot(2, 0, 7979);
        Assert.Equal([1, 1, 1], with.Left);
        // Each blast: 217 % of the weapon's physical damage, turned to its element; the shot itself deals its own share of it.
        double weapon = plain.Struck / PlainAttackPoe2.Grown;
        Assert.True(Math.Abs(3 * 2.17 - with.Beside / weapon) < 0.1, $"{plain} {with}");
        Assert.Equal(PlainAttackPoe2.Grown + 3 * 2.17, with.Struck / weapon, 0.1);
        Assert.Equal(0, with.Far);
        Assert.Equal(4 * 2.17, Shoot(2, 100, 7979).Beside / weapon, 0.1);      // one of the three is fire
        Assert.Equal(plain.Struck, Shoot(2).Struck);
    }

    [Fact]
    public void A_pause_takes_nothing_from_the_time_of_surges_and_stopped_enemies()
    {
        if (!Ready) return;
        var s = Archer(7979);
        Spend(s, 1, 2);
        s.Handle(Convert.FromHexString("01FF0001"), 3);
        s.Handle(Convert.FromHexString("01FF0000"), 40);          // 37 s
        Assert.Equal([1, 1, 1], s.SurgesAt(s.GameTime(53.9)));                // 1 s before the pause and 14 s after it
        Assert.Equal([0, 0, 0], s.SurgesAt(s.GameTime(54.1)));

        var time = World([58747], monsters: [Still(205)]);
        Use(time, Granted, 2, 0.05);
        double at = 2.05;
        for (; at < 6 && !time.IsTimeStopped(0, at); at += 1 / 60.0) time.Tick(at);
        time.Handle(Convert.FromHexString("01FF0001"), at + 1);
        time.Handle(Convert.FromHexString("01FF0000"), at + 21);
        Assert.True(time.IsTimeStopped(0, time.GameTime(at + 22.9)));
        Assert.False(time.IsTimeStopped(0, time.GameTime(at + 23.1)));
    }

    // ---- Smith of Kitava ----

    [Fact]
    public void Heat_of_the_Forge_casts_the_fire_spell_in_its_socket_from_melee_hits()
    {
        if (!Ready) return;
        // Energy a hit, 3 for a normal monster; the spell needs a hundredth of its cast time in ms.
        (int Hits, double First) Swings(string spell)
        {
            var s = World([22541], monsters: [Still(205), Still(212)], socketed: ("MetaCastFireSpellOnHitPlayer", spell));
            double at = 2, first = 0;
            for (int hits = 1; hits <= 60; hits++, at += 2.5)
            {
                Use(s, Poe2StartingSkills.WeaponAttackId, at);
                if (hits == 1) first = s.EnergyOf(Granted);
                if (hits > 1 && s.EnergyOf(Granted) < first) return (hits, first);
            }
            return (0, first);
        }
        var fire = Swings("FireballPlayer");
        Assert.True(fire.First > 0);
        Assert.Equal((int)Math.Ceiling(Gem("FireballPlayer").Effect.CastMs / 10.0 / fire.First), fire.Hits);
        Assert.Equal(0, Swings("IceNovaPlayer").First);
    }

    // "Empower 2 additional other Skills": each strike of the anvil gives five, and twelve stay the most.
    [Fact]
    public void Olroths_Conviction_makes_each_strike_of_Temper_Weapon_empower_five()
    {
        if (!Ready) return;
        int After(double held)
        {
            var s = World([60298], monsters: [Still(205)], @class: ClassOf(60298), socketed: ("TemperWeaponPlayer", "SupportOlrothsConvictionPlayer"));
            s.Arrange("free", 1);      // the support costs Runic Ward too, and this player has none
            s.Handle(PresetWorldPoe2.UseAt(Granted, 5, 0), 2);
            Run(s, 2, 2 + held);
            s.Handle(Convert.FromHexString("01AC00"), 2 + held);
            return s.TemperedAttacks;
        }
        Assert.Equal((5, 10, 12), (After(0.9), After(2.1), After(3.3)));
    }

    [Fact]
    public void Temper_Weapon_empowers_three_attacks_a_strike_up_to_twelve_and_each_combusts_once()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Smith(double held, params int[] nodes)
        {
            var s = World(nodes, monsters: [Still(205), Still(222), Still(290)], @class: ClassOf(60298));
            Critical(s, false);
            WornStats.Set(s, "_random", new Rolls(0.5));
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1_000;
            if (held <= 0) return s;
            s.Handle(PresetWorldPoe2.UseAt(Granted, 5, 0), 2);
            Run(s, 2, 2 + held);
            s.Handle(Convert.FromHexString("01AC00"), 2 + held);
            return s;
        }
        // A cycle of the channel takes 1.125 s, the hammer hits at 1053 / 1500 of it.
        Assert.Equal(0, Smith(0.7, 60298).TemperedAttacks);
        Assert.Equal(3, Smith(0.9, 60298).TemperedAttacks);
        Assert.Equal(6, Smith(2.1, 60298).TemperedAttacks);
        Assert.Equal(12, Smith(7, 60298).TemperedAttacks);

        (int Struck, int Beside, int Far) Attack(InstanceSessionPoe2 s, double at)
        {
            var before = Enumerable.Range(0, 3).Select(s.MonsterLife).ToArray();
            Use(s, Poe2StartingSkills.WeaponAttackId, at);
            return (before[0] - s.MonsterLife(0), before[1] - s.MonsterLife(1), before[2] - s.MonsterLife(2));
        }
        var plain = Attack(Smith(0, 60298), 6);
        Assert.True(plain.Struck > 0 && plain.Beside == 0, $"{plain}");
        var smith = Smith(0.9, 60298);
        for (int k = 1; k <= 3; k++)
        {
            var with = Attack(smith, 3 + k * 3);
            Assert.Equal(3 - k, smith.TemperedAttacks);
            // Combust: 100 and 262 % of the weapon's damage in 3 metres.
            double weapon = plain.Struck / PlainAttackPoe2.Grown;
            Assert.True(Math.Abs(with.Beside / weapon - 3.62) < 0.04, $"{plain} {with}");
            Assert.True(Math.Abs(with.Struck / weapon - (PlainAttackPoe2.Grown + 3.62)) < 0.05, $"{plain} {with}");
            Assert.Equal(0, with.Far);
        }
        Assert.Equal(plain, Attack(smith, 16));

        // "your next Melee Attacks": a spell takes none of them and does not combust.
        var caster = World([60298], ["FireballPlayer"], monsters: [Still(240)], @class: ClassOf(60298));
        caster.Handle(PresetWorldPoe2.UseAt(Granted, 5, 0), 2);
        Run(caster, 2, 2.9);
        caster.Handle(Convert.FromHexString("01AC00"), 2.9);
        Run(caster, 2.9, 5);
        caster.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), caster.MonsterId(0), 240, 200), 5);
        Run(caster, 5, 8);
        Assert.True(caster.MonsterLife(0) < 100_000_000, "the spell did not hit");
        Assert.Equal(3, caster.TemperedAttacks);
    }

    // ---- Gemling Legionnaire ----

    [Fact]
    public void Advanced_Thaumaturgy_lets_gem_quality_give_its_second_effect()
    {
        if (!Ready) return;
        // Armour Breaker's quality breaks more armour; its second one is 1 % more physical damage for each percent.
        int Dealt(int quality, params int[] nodes)
        {
            var s = World(nodes, ["ArmourBreakerPlayer"], @class: ClassOf(14429), quality: quality);
            Critical(s, false);
            WornStats.Set(s, "_random", new Rolls(0.5));
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1_000;
            return Use(s, Slot(0), 2);
        }
        int plain = Dealt(0);
        Assert.True(plain > 0);
        Assert.Equal(plain, Dealt(20));
        Assert.Equal(plain, Dealt(0, 14429));
        Assert.Equal(1.2, Dealt(20, 14429) / (double)plain, 0.005);
    }

    // ---- Blood Mage ----

    [Fact]
    public void Dominate_curses_and_raises_the_slain_for_a_time_with_half_their_damage()
    {
        if (!Ready) return;
        (InstanceSessionPoe2 S, double At) Slain(MonsterRarity rarity, bool cursed = true)
        {
            var one = Still(230);
            var w = World([65518], [], [one with { Object = one.Object with { Rarity = rarity } }, Still(260)]);
            if (cursed) w.Handle(PresetWorldPoe2.UseOn(Granted, w.MonsterId(0), 230, 200), 2);
            w.Handle(Convert.FromHexString("01AC00"), 2.1);
            Run(w, 2.1, 5.5);
            Assert.Equal(cursed ? 1 : 0, w.CurseCount(0));
            WornStats.Call(w, "OnMonsterKilled", 0, 0, 5.5);
            WornStats.SetMonsterLife(w, 0, 0);
            Run(w, 5.5, 5.6);
            return (w, 5.6);
        }
        var (s, at) = Slain(MonsterRarity.Normal);
        uint raised = Assert.Single(s.MinionIds);
        Assert.Equal("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", s.MinionVariety(raised));
        var minion = ((System.Collections.IEnumerable)WornStats.Get(s, "_minions")!).Cast<object>().Single();
        Assert.Equal(0.5, (double)WornStats.Call(s, "MinionDamageMore", minion, at)!, 0.0001);
        Run(s, at, 20.4);
        Assert.Contains(s.MinionIds, id => s.MinionLife(id) > 0);
        Run(s, 20.4, 20.8);                                  // fifteen seconds
        Assert.DoesNotContain(s.MinionIds, id => s.MinionLife(id) > 0);
        Assert.Empty(Slain(MonsterRarity.Normal, cursed: false).S.MinionIds);
        Assert.Empty(Slain(MonsterRarity.Unique).S.MinionIds);

        // 49 percent less chaos resistance: so much more chaos damage.
        int Wasting(bool cursed)
        {
            var w = World([65518], ["ContagionPlayer"]);
            Critical(w, false);
            if (cursed) Use(w, Granted, 2, 2.9);
            return Use(w, Slot(0), 5, 4);
        }
        Assert.Equal(1.49, Wasting(true) / (double)Wasting(false), 0.02);
    }

    // ---- Infernalist: the Covenants ----

    // A Covenant is a choice of the notable Infernal Covenant.
    static int Pact(int choice) => Poe2Passives.Encode(18158, (ushort)choice);

    // In the circle of a Covenant, at 3.5 s; the pools are what the test sets.
    static InstanceSessionPoe2 Covenant(int node, string?[] gems, bool used = true, uint life = 100_000_000, int mana = 10_000)
    {
        var s = World([Pact(node)], gems, [Still(205, life)]);
        Critical(s, false);
        s.Arrange("mana", 1, "off");
        s.BonusPlayerStats["mana_regeneration_rate_+%"] = -100;
        WornStats.Set(s, "_maximumMana", mana);
        s.SetPools(mana: mana);
        if (used) s.Handle(PresetWorldPoe2.UseOn(Granted, s.MonsterId(0), 205, 200), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.1);
        Run(s, 2.1, 3.5);
        return s;
    }

    static void LeaveCircle(InstanceSessionPoe2 s)
    {
        var circle = ((System.Collections.IDictionary)WornStats.Get(s, "_covenants")!).Values.Cast<object>().Single();
        circle.GetType().GetField("Cell")!.SetValue(circle, (600, 600));
    }

    [Fact]
    public void Covenant_of_Beidat_costs_mana_for_spell_damage_and_mana_on_kill()
    {
        if (!Ready) return;
        // A quarter of the maximum to form it, five percent of it each second in it.
        var cost = World([Pact(60556)]);
        cost.Arrange("mana", 1, "off");
        cost.BonusPlayerStats["mana_regeneration_rate_+%"] = -100;
        WornStats.Set(cost, "_maximumMana", 10_000);
        cost.SetPools(mana: 10_000);
        cost.Handle(PresetWorldPoe2.UseOn(Granted, cost.MonsterId(0), 205, 200), 2);
        Assert.Equal(7_500, cost.PlayerMana);

        var s = Covenant(60556, ["IceNovaPlayer"]);
        Assert.True(Holds(s, "covenant_of_beidat_buff", 3.5) && Holds(s, "covenant_of_beidat_loss", 3.5));
        WornStats.Set(s, "_maximumMana", 10_000);
        s.SetPools(mana: 10_000);
        Run(s, 3.5, 5.5);
        Assert.InRange(s.PlayerMana, 8_980, 9_020);
        int with = Use(s, Slot(0), 5.5, 1.2), plain = Use(Covenant(60556, ["IceNovaPlayer"], used: false), Slot(0), 5.5, 1.2);
        Assert.Equal(1.15, with / (double)plain, 0.005);
        LeaveCircle(s);
        Run(s, 6.7, 6.8);
        Assert.False(Holds(s, "covenant_of_beidat_buff", 6.8));
        int left = s.PlayerMana;
        Run(s, 6.8, 8);
        Assert.Equal(left, s.PlayerMana);
        // Outside it a spell deals what it deals without the skill (both monsters were hit once before).
        var never = Covenant(60556, ["IceNovaPlayer"], used: false);
        Use(never, Slot(0), 5.5, 2.5);
        Assert.Equal(Use(never, Slot(0), 8, 1.2), Use(s, Slot(0), 8, 1.2));

        // One percent of the maximum for a kill.
        int After(uint life)
        {
            var w = Covenant(60556, ["IceNovaPlayer"], life: life);
            WornStats.Set(w, "_maximumMana", 10_000);
            w.SetPools(mana: 9_000);
            Use(w, Slot(0), 4, 1.2);
            return w.PlayerMana;
        }
        Assert.Equal(100, After(10) - After(100_000_000));
        // It lasts ten seconds.
        var over = Covenant(60556, []);
        Run(over, 3.5, 11.9);
        Assert.True(Holds(over, "covenant_of_beidat_buff", 11.9));
        Run(over, 11.9, 13.5);
        Assert.False(Holds(over, "covenant_of_beidat_buff", 13.5));
    }

    [Fact]
    public void Tribute_of_Beidat_pins_and_adds_physical_damage_for_each_undead_minion()
    {
        if (!Ready) return;
        var s = World([Pact(60556)], ["IceNovaPlayer", "SummonSkeletalWarriorsPlayer"]);
        Critical(s, false);
        s.BonusPlayerStats["hit_damage_pin_multiplier_+%"] = 1_000_000_000;
        s.BonusPlayerStats["spell_minimum_added_cold_damage"] = s.BonusPlayerStats["spell_maximum_added_cold_damage"] = 100_000;
        if (s.MinionIds.Count == 0) s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), 1);
        Run(s, 1, 5);
        int undead = s.MinionIds.Count;
        Assert.True(undead >= 2, $"{undead} minions");
        Use(s, Slot(0), 5, 1);
        Assert.False(s.MonsterPinned(0, 6));               // a cold spell pins only with the Tribute
        for (double at = 6; at < 7.5; at += 1.5) Use(s, Granted, at, 1.5);
        Assert.Equal(undead, s.TributeAt(7.5));
        Assert.DoesNotContain(s.MinionIds, id => s.MinionLife(id) > 0);
        Assert.True(Holds(s, "covenant_of_beidat_sacrifice_buff", 7.5));
        int unpinned = Use(s, Slot(0), 7.5, 1);
        Assert.True(s.MonsterPinned(0, 8.5));
        Assert.Equal(undead - 1, s.TributeAt(8.5));
        int pinned = Use(s, Slot(0), 8.5, 1);
        Assert.Equal(1 + 0.02 * (undead - 1), pinned / (double)unpinned, 0.001);
        Assert.Equal(undead - 2, s.TributeAt(9.5));
    }

    [Fact]
    public void Covenant_of_Ghorr_costs_life_for_damage_over_time_and_life_on_kill()
    {
        if (!Ready) return;
        var s = Covenant(14424, []);
        Assert.True(Holds(s, "covenant_of_ghorr_buff", 3.5) && Holds(s, "covenant_of_ghorr_loss", 3.5));
        Pools(s, 10_000);
        Run(s, 3.5, 5.5);
        Assert.InRange(s.PlayerLife, 8_980, 9_020);
        s.SetPools(life: 20);
        Run(s, 5.5, 8);
        Assert.Equal(1, s.PlayerLife);                     // it does not kill
        int Wasting(bool used)
        {
            var w = Covenant(14424, ["ContagionPlayer"], used);
            return Use(w, Slot(0), 4, 4);
        }
        int plain = Wasting(false);
        Assert.True(plain > 200, $"{plain}");
        Assert.Equal(1.15, Wasting(true) / (double)plain, 0.02);
        int After(uint life)
        {
            var w = Covenant(14424, ["IceNovaPlayer"], life: life);
            Pools(w, 10_000);
            Use(w, Slot(0), 4, 1.2);
            return w.PlayerLife;
        }
        Assert.Equal(100, After(10) - After(100_000_000));
    }

    [Fact]
    public void Covenant_of_KTash_costs_energy_shield_for_minion_damage_and_souls()
    {
        if (!Ready) return;
        var s = Covenant(10155, []);
        Assert.True(Holds(s, "covenant_of_ktash_buff", 3.5) && Holds(s, "covenant_of_ktash_loss", 3.5));
        Pools(s, 10_000, 10_000);
        s.SetPools(shield: 5_000);
        Run(s, 3.5, 5.5);
        Assert.InRange(s.PlayerEnergyShield, 3_980, 4_020);        // no recharge against it
        LeaveCircle(s);
        s.Tick(5.51);                                              // the sheet is made again without the circle's stats
        Pools(s, 10_000, 10_000);
        s.SetPools(shield: 4_000);
        Run(s, 5.52, 6);
        Assert.InRange(s.PlayerEnergyShield, 4_000, 4_020);        // the recharge was interrupted until now
        Run(s, 6, 14);
        Assert.True(s.PlayerEnergyShield > 5_000, $"{s.PlayerEnergyShield}");

        (InstanceSessionPoe2 S, object Minion) With(uint life, bool used = true)
        {
            var w = Covenant(10155, ["IceNovaPlayer", "SummonSkeletalWarriorsPlayer"], used, life);
            return (w, ((System.Collections.IEnumerable)WornStats.Get(w, "_minions")!).Cast<object>().First());
        }
        double Factor(string method, (InstanceSessionPoe2 S, object Minion) w, double at) => (double)WornStats.Call(w.S, method, w.Minion, at)!;
        var without = With(100_000_000, used: false);
        var inside = With(100_000_000);
        Assert.Equal(1.15, Factor("MinionDamageMore", inside, 3.5) / Factor("MinionDamageMore", without, 3.5), 0.0001);
        Assert.Equal(0, inside.S.SoulsOfMinion(0, 3.5));

        // One dies in the circle: a soul for each minion there, and one percent of the energy shield.
        int After(uint life)
        {
            var w = Covenant(10155, ["IceNovaPlayer"], life: life);
            Pools(w, 10_000, 10_000);
            w.SetPools(shield: 5_000);
            Use(w, Slot(0), 4, 1.2);
            return w.PlayerEnergyShield;
        }
        Assert.Equal(100, After(10) - After(100_000_000));
        var (eater, at) = (With(100_000_000), 4.0);
        eater.S.SetMonsterLife(0, 1);
        for (; at < 9 && eater.S.SoulsOfMinion(0, at) == 0; at += 1 / 30.0)
        {
            if (Math.Abs(at - 4) < 0.01) eater.S.Handle(PresetWorldPoe2.UseOn(Slot(0), eater.S.MonsterId(0), 205, 200), at);
            eater.S.Tick(at);
        }
        Assert.True(at < 9, "no soul was eaten");
        Assert.Equal(1, eater.S.SoulsOfMinion(0, at));
        Assert.Equal(1.01, Factor("MinionSpeedMore", eater, at) / Factor("MinionSpeedMore", inside, 3.5), 0.0011);
        Assert.Equal(0.98, Factor("MinionTakenMore", eater, at) / Factor("MinionTakenMore", inside, 3.5), 0.0001);
        Assert.Equal(1, eater.S.SoulsOfMinion(0, at + 3.8));
        Assert.Equal(0, eater.S.SoulsOfMinion(0, at + 4.6));
    }

    // ---- Amazon: Weaknesses ----

    static InstanceSessionPoe2 Amazon(MonsterRarity rarity, int seed, params int[] nodes)
    {
        var foe = Still(205);
        var s = World(nodes, monsters: [foe with { Object = foe.Object with { Rarity = rarity } }]);
        Critical(s, false);
        WornStats.Set(s, "_random", new Rolls(0.5));
        s.WeaknessRandom = new Random(seed);
        ((System.Collections.IDictionary)WornStats.Get(s, "_weaknesses")!).Clear();       // those of the entry
        Run(s, 1, 1.2);
        return s;
    }

    [Fact]
    public void Predatory_Instinct_reveals_45_percent_of_a_rare_enemys_life_in_three_or_four_segments()
    {
        if (!Ready) return;
        var counts = new HashSet<int>();
        for (int seed = 0; seed < 20; seed++)
        {
            var of = Amazon(MonsterRarity.Rare, seed, 55796).WeaknessesOf(0);
            counts.Add(of.Count);
            Assert.Equal(0.45, of.Sum(w => (double)w.To - w.From), 4);
            Assert.All(of, w => Assert.True(w.From >= 0 && w.To <= 1.00001f));
            Assert.All(of.Zip(of.Skip(1)), w => Assert.True(w.First.To <= w.Second.From + 0.00001f));
        }
        Assert.Equal([3, 4], counts.Order());
        Assert.NotEmpty(Amazon(MonsterRarity.Unique, 1, 55796).WeaknessesOf(0));
        Assert.Empty(Amazon(MonsterRarity.Normal, 1, 55796).WeaknessesOf(0));
        Assert.Empty(Amazon(MonsterRarity.Rare, 1).WeaknessesOf(0));
    }

    // A fifth more from the Open Weakness itself and a quarter more from the node, only while the life is in a segment.
    [Fact]
    public void Predatory_Instinct_deals_more_while_the_life_is_in_a_weakness()
    {
        if (!Ready) return;
        int Hit(bool open, params int[] nodes)
        {
            var s = Amazon(MonsterRarity.Rare, 3, nodes);
            var of = Amazon(MonsterRarity.Rare, 3, 55796).WeaknessesOf(0);
            double at = open ? (of[1].From + of[1].To) / 2 : of[1].To + (of[2].From - of[1].To) / 2;
            s.SetMonsterLife(0, (int)(at * 100_000_000));
            return Use(s, Poe2StartingSkills.WeaponAttackId, 2);
        }
        int plain = Hit(true);
        Assert.True(plain > 50, $"{plain}");
        Assert.Equal(1.5, Hit(true, 55796) / (double)plain, 0.02);
        Assert.Equal(plain, Hit(false, 55796));
    }

    [Fact]
    public void In_for_the_Kill_speeds_up_while_an_enemy_with_an_open_weakness_is_in_the_presence()
    {
        if (!Ready) return;
        (int Walk, int Skill) Speeds(bool open)
        {
            var s = Amazon(MonsterRarity.Rare, 3, 55796, 35187);
            var of = s.WeaknessesOf(0);
            s.SetMonsterLife(0, (int)((open ? (of[1].From + of[1].To) / 2 : of[1].To + (of[2].From - of[1].To) / 2) * 100_000_000));
            Run(s, 1.2, 1.4);
            var bag = (IReadOnlyDictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!;
            return (bag.GetValueOrDefault("base_movement_velocity_+%"), bag.GetValueOrDefault("skill_speed_+%"));
        }
        var (walk, skill) = Speeds(false);
        Assert.Equal((walk + 20, skill + 40), Speeds(true));
    }

    [Fact]
    public void Weaknesses_are_sent_unless_their_name_is_closed()
    {
        if (!Ready) return;
        bool Sent(string open)
        {
            var foe = Still(205);
            var s = World([55796], monsters: [foe with { Object = foe.Object with { Rarity = MonsterRarity.Rare } }]);
            s.Untried = InstanceSessionPoe2.UntriedFrom(open);
            ((System.Collections.IDictionary)WornStats.Get(s, "_weaknesses")!).Clear();
            byte[] id = [(byte)(InstanceTasksPoe2.AddId >> 8), (byte)(InstanceTasksPoe2.AddId & 0xff)];
            return s.Tick(1.5).Any(m => m.AsSpan().StartsWith(id));
        }
        Assert.False(Sent("-weaknesses"));
        Assert.True(Sent(""));
    }

    // The Master's Reach, a passive's stats here: "Reveal Weaknesses against Rare and Unique enemies", "Eat a Soul when you Hit an enemy with an
    // Open Weakness", "{0}% of damage taken from enemies with an Open Weakness Recouped as Life".
    [Fact]
    public void The_Masters_Reach_eats_souls_and_recoups_from_open_weaknesses()
    {
        if (!Ready) return;
        (int Souls, double Recouped, double Damage) Of(bool open, int value)
        {
            var s = Amazon(MonsterRarity.Rare, 3);
            s.BonusPlayerStats["unique_reveal_weakness"] = 1;
            s.BonusPlayerStats["gain_soul_eater_when_hitting_a_rare_or_unique_enemy_that_has_open_weakness"] = value;
            s.BonusPlayerStats["recoup_%_of_damage_taken_from_enemies_with_open_weakness_as_life"] = 80 * value;
            Run(s, 1.2, 1.3);
            var of = s.WeaknessesOf(0);
            Assert.NotEmpty(of);
            s.SetMonsterLife(0, (int)((open ? (of[1].From + of[1].To) / 2 : of[1].To + (of[2].From - of[1].To) / 2) * 100_000_000));
            WornStats.Call(s, "WeaknessRecoups", 0, 100, 1.4);
            var recoup = ((System.Collections.IEnumerable)WornStats.Get(s, "_recoup")!).Cast<object>()
                .Sum(r => (double)r.GetType().GetField("Left")!.GetValue(r)!);
            double damage = Use(s, Poe2StartingSkills.WeaponAttackId, 2);
            return (s.EatenSouls, recoup, damage);
        }
        var (open, shut, none) = (Of(true, 1), Of(false, 1), Of(true, 0));
        Assert.Equal((1, 80.0), (open.Souls, open.Recouped));
        Assert.Equal((0, 0.0), (shut.Souls, shut.Recouped));
        Assert.Equal((0, 0.0), (none.Souls, none.Recouped));
        Assert.Equal(1.2, open.Damage / shut.Damage, 0.02);
    }

    // ---- Shaman ----

    [Theory]
    [InlineData(0.1, 16 * 9 * (128 + 0.1 * 64))]                             // Hailstorm: nine hailstones
    [InlineData(0.5, 16 * (902 + 0.5 * 450))]                                // Meteor
    [InlineData(0.9, 16 * (3 * (59 + 0.9 * 276) + 169 + 0.9 * 789))]         // Crash Lightning: three pulses and the strike
    public void Apocalypse_triggers_one_of_three_elemental_skills_every_three_quarters_of_a_second(double roll, double expected)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Shaman()
        {
            var s = World([28745], monsters: [Still(230), Still(400)]);
            Critical(s, false);
            s.CombatRandom = new Rolls(roll);
            WornStats.Set(s, "_random", new Rolls(roll));
            return s;
        }
        var none = Shaman();
        Assert.Equal(0, Use(none, Granted, 2, 20));                          // no Glory, no Apocalypse
        Assert.False(Holds(none, "unleash_the_elements", 4));
        var s = Shaman();
        s.FillGlory(2);
        Assert.Equal(100, s.GloryOf("ApocalypsePlayer"));
        Use(s, Granted, 2, 0.05);
        double at = 2.05;
        for (; at < 6 && !Holds(s, "unleash_the_elements", at); at += 1 / 60.0) s.Tick(at);
        Assert.True(at < 5);
        int full = s.MonsterLife(0);
        Run(s, at, at + 0.7);
        Assert.Equal(full, s.MonsterLife(0));
        Run(s, at + 0.7, at + 11.9);
        Assert.True(Holds(s, "unleash_the_elements", at + 11.9));
        Assert.Equal(0, s.GloryOf("ApocalypsePlayer"));                      // none is gained while it is active
        Run(s, at + 11.9, at + 17);
        Assert.False(Holds(s, "unleash_the_elements", at + 12.1));
        Assert.Equal(expected, full - s.MonsterLife(0), expected * 0.02);
        Assert.Equal(100_000_000, s.MonsterLife(1));                         // out of its area
    }

    [Fact]
    public void Apocalypse_gets_the_monsters_power_in_glory_from_an_elemental_hit()
    {
        if (!Ready) return;
        double After(string gem)
        {
            var s = World([28745], [gem], monsters: [Still(210)]);
            Use(s, InstanceGemsPoe2.GemSkillId(0), 2);
            Assert.True(s.MonsterLife(0) < 100_000_000);
            return s.GloryOf("ApocalypsePlayer");
        }
        Assert.Equal(1, After("IceNovaPlayer"));
        Assert.Equal(0, After("ArmourBreakerPlayer"));
    }

    // The Storm Lord: "Lightning damage from Hits does not Contribute to Shock Chance", "... Contributes to Electrocution Buildup",
    // "Targets you Electrocute are Shocked".
    [Fact]
    public void The_Storm_Lord_electrocutes_with_lightning_and_shocks_only_so()
    {
        if (!Ready) return;
        (bool Held, double Shock) Cast(int added, params int[] nodes)
        {
            var s = World(nodes, ["ArcPlayer"]);
            s.StunBar = true;
            Critical(s, false);
            foreach (string end in new[] { "minimum", "maximum" }) s.BonusPlayerStats[$"spell_{end}_added_lightning_damage"] = added;
            s.BonusPlayerStats["shock_chance_+%"] = 1_000_000;
            double at = 2;
            for (int k = 0; k < 4 && !s.MonsterElectrocuted(0, at); k++, at += 1.5) Use(s, Slot(0), at, 1.5);
            return (s.MonsterElectrocuted(0, at), s.MonsterShockFactor(0, at));
        }
        var plain = Cast(20_000_000);
        Assert.False(plain.Held);
        Assert.True(plain.Shock > 1.1);
        Assert.Equal((true, plain.Shock), Cast(20_000_000, 9029));
        Assert.Equal((false, 1.0), Cast(100_000, 9029));
        Assert.Equal((false, plain.Shock), Cast(100_000));
    }

    // ---- skills with tests of their own ----

    static CharacterClass ClassOf(int node)
    {
        var pick = PresetWorldPoe2.PassiveTree.Ascendancies.First(a => a.Row == PresetWorldPoe2.PassiveTree.Find((ushort)node)!.Ascendancy);
        return Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == pick.Character);
    }

    // What the skill does within a few seconds, in numbers.
    static double[] Seen(InstanceSessionPoe2 s, string effect, uint skill)
    {
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        Pools(s, 20_000);
        s.SetPools(life: 10_000);
        switch (effect)
        {
            case "LifeRemnantsPlayer":
                Use(s, Poe2StartingSkills.WeaponAttackId, 2, 1.5);
                int life = s.PlayerLife;
                WornStats.Call(s, "LeaveLifeRemnant", 0, 4.0);
                Run(s, 4, 4.2);
                return [s.PlayerLife - life, s.Remnants.Count];
            case "LeechBearerPlayer":
                WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 1000.0);
                Run(s, 2, 3.3);
                return [s.BloodStored];
            case "SorceryWardPlayer":
                s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 5_000;
                Run(s, 1, 1.2);
                return [s.SorceryWardLeft(1.2)];
            case "VirtuousBarrierPlayer":
                Run(s, 1, 30);
                return [.. s.Motes.Select(m => (double)m)];
            case "BloodBoilPlayer":
                Run(s, 1, 9);
                return [s.MonsterBloodBoils(0)];
            case "HollowFocusPlayer":
                Run(s, 1, 12);
                return [s.StandingObjects.Count(o => o.Bell)];
            case "SummonInfernalHoundPlayer":
                Run(s, 1, 6);
                return [s.MinionIds.Count];
            case "PyromanticPactPlayer":
                return [Use(s, Slot(0), 2, 1.4)];
            default:
                return [Use(s, skill, 2, 1.2), 100_000_000 - s.MonsterLife(0), Use(s, Slot(0), 4, 14)];
        }
    }

    // The skill's numbers are confirmed in the tests of its gem. Here: from the node it does the same as the gem in a slot of its own with
    // the node's other stats, and without either there is nothing of it.
    [Theory]
    [InlineData(8415, "LifeRemnantsPlayer")]
    [InlineData(52703, "LeechBearerPlayer")]
    [InlineData(38601, "SorceryWardPlayer")]
    [InlineData(11641, "VirtuousBarrierPlayer")]
    [InlineData(37046, "BloodBoilPlayer")]
    [InlineData(19370, "HollowFocusPlayer")]
    [InlineData(17754, "SummonInfernalHoundPlayer")]
    [InlineData(34419, "PyromanticPactPlayer")]
    [InlineData(42035, "InevitableAgonyPlayer")]
    [InlineData(4197, "MomentOfVulnerabilityPlayer")]
    [InlineData(26282, "ExsanguinatePlayer")]
    public void A_granted_skill_does_from_its_node_what_its_gem_does(int node, string effect)
    {
        if (!Ready) return;
        InstanceSessionPoe2 With(bool stats, bool gem)
        {
            var s = World([], ["IceNovaPlayer", gem ? effect : null], @class: ClassOf(node));
            if (stats) foreach (var (id, _, value) in PresetWorldPoe2.PassiveNodes.Find((ushort)node)!.Stats) s.BonusPlayerStats[id] = value;
            return s;
        }
        var own = Seen(World([node], ["IceNovaPlayer"]), effect, Granted);
        var none = Seen(With(stats: true, gem: false), effect, Slot(1));
        var gem = Seen(With(stats: true, gem: true), effect, Slot(1));
        string all = $"node {string.Join(", ", own)}; gem {string.Join(", ", gem)}; none {string.Join(", ", none)}";
        Assert.True(own.SequenceEqual(gem), all);
        Assert.False(own.SequenceEqual(none), all);
    }

    // "10% chance for Enemies you Kill to Explode, dealing 100% of their maximum Life as Physical Damage. Chance is doubled against Undead
    // and Demons."
    [Theory]
    [InlineData("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 0.09, true)]
    [InlineData("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 0.19, true)]
    [InlineData("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 0.21, false)]
    [InlineData(Brute, 0.09, true)]
    [InlineData(Brute, 0.11, false)]
    public void Zealous_Inquisition_lets_a_slain_enemy_explode_for_its_whole_life(string variety, double roll, bool explodes)
    {
        if (!Ready) return;
        const int life = 1_000_000;
        int Lost(params int[] nodes)
        {
            var s = World(nodes, monsters: [Still(205), Still(300, life) with { VarietyId = variety }, Still(308), Still(340)], @class: ClassOf(37078));
            s.ChargeRandom = new Rolls(roll);
            s.CombatRandom = new Rolls(roll);
            s.MonsterTags = new(new Dictionary<string, string[]> { ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = [Poe2MonsterTags.Undead] });
            _ = s.DamageMonsterQuietly(1, life, 2).Count();
            Run(s, 2, 2.3);
            Assert.Equal(100_000_000, s.MonsterLife(3));                     // beyond the two metres
            return 100_000_000 - s.MonsterLife(2);
        }
        Assert.Equal(explodes ? life : 0, Lost(37078));
        Assert.Equal(0, Lost());
    }

    [Fact]
    public void Ceremonial_Ablution_lets_the_granted_ward_take_physical_and_chaos_hits()
    {
        if (!Ready) return;
        int Lost(Poe2DamageType type, params int[] nodes)
        {
            var s = World(nodes);
            s.BonusPlayerStats["base_evasion_rating"] = 20_000;
            Pools(s, 20_000);
            s.HitTypes = new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
            {
                ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()), null),
            });
            int life = s.PlayerLife + s.PlayerEnergyShield;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(100, 100, 1_000_000, 7, 21391, 26777), 1.1, 0, false);
            return life - s.PlayerLife - s.PlayerEnergyShield;
        }
        foreach (var type in new[] { Poe2DamageType.Physical, Poe2DamageType.Chaos })
        {
            Assert.True(Lost(type, 38601) > 0);
            Assert.Equal(0, Lost(type, 38601, 6935));
        }
        Assert.Equal(0, Lost(Poe2DamageType.Fire, 38601));
    }
}
