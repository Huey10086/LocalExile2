using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Infiltrator's notables and the skills they grant (InstanceSessionPoe2.RunicSkills.cs, Hazards.cs, Neurotoxin.cs, Impale.cs), each in
/// play with the node and without it.</summary>
public class InfiltratorPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;
    const int Forge = 15622, Leylines = 53147, Remnants = 51605, Runes = 9043, Fragments = 53928, Heist = 42151, Prototype = 42117,
        Labyrinth = 38263, Workshop = 29322, NoTrace = 52001, Many = 100_000_000;
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static readonly string Mace = !Ready ? "" : PlayerStatBenchPoe2.BaseOf(5);

    static InstanceSessionPoe2 World(int level, int[] nodes, string[] gems, params (int X, int Y)[] monsters) => World(level, nodes, gems, 20, monsters);

    static InstanceSessionPoe2 World(int level, int[] nodes, string[] gems, int gemLevel, (int X, int Y)[] monsters, MonsterRarity rarity = MonsterRarity.Normal, int ward = 0)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [Poe2Passives.EncodeAscendancy(2), .. nodes], level,
            [.. gems.Select((g, k) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(x => x.Name == g).Hash, gemLevel, k))],
            [.. monsters.Select(m => new Poe2Monster(Zombie, 1736, 60, new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })
                { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })], items: ward > 0 ? [Worn(("base_maximum_ward", ward))] : null);
        s.CombatRules = true;
        s.CombatRandom = new Middle();
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 20_000;   // or the rounding shows
        if (ward == 0) Assert.True(s.Arrange("wear", 0.01, Mace).Result.Ok);
        s.Tick(0.1);
        return s;
    }

    // The mace with so much of the stats.
    static SavedItem Worn(params (string Stat, int Value)[] stats) => new(Poe2Equipment.Weapon1Row + 1u, 0, 0, PresetWorldPoe2.Items[Mace].Hash, 1,
        Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1, Mods: [.. stats.Select(s => new SavedMod(PresetWorldPoe2.Mods.Mods.First(m => m.Stats.Select(x => x.Id).SequenceEqual([s.Stat])).Hash, [s.Value]))]);

    static InstanceSessionPoe2 Warded(int level, int[] nodes, string[] gems, params (int X, int Y)[] monsters) => World(level, nodes, gems, 20, monsters, ward: 1000);

    static void Ward(InstanceSessionPoe2 s, int now, int maximum = 1000)
    {
        Assert.Equal(maximum, s.MaximumWard);
        WornStats.Set(s, "_playerWard", now);
    }

    // The Leylines lie at random: other grounds until one of them shows itself where the player stands.
    static void SeeLeylines(InstanceSessionPoe2 s, double t)
    {
        s.Tick(t);
        for (int seed = 1; s.Leylines.Count == 0 && seed < 100; seed++)
        {
            WornStats.Set(s, "_leylineSeed", seed);
            ((System.Collections.IDictionary)WornStats.Get(s, "_leylineOf")!).Clear();
            WornStats.Set(s, "_leylineLooked", double.NegativeInfinity);
            s.Tick(t);
        }
        Assert.NotEmpty(s.Leylines);
    }

    static int WardOf(InstanceSessionPoe2 s) => (int)WornStats.Get(s, "_playerWard")!;

    static uint Skill(InstanceSessionPoe2 s, string effect)
    {
        var skill = (uint?)WornStats.Call(s, "SocketedSkill", effect);
        Assert.NotNull(skill);
        return skill.Value;
    }

    static List<(double At, int Damage)> Play(InstanceSessionPoe2 s, double from, double to, int monster = 0)
    {
        var all = new List<(double, int)>();
        for (double t = from; t < to; t += 0.01)
        {
            int before = s.MonsterLife(monster);
            s.Tick(t);
            if (s.MonsterLife(monster) != before) all.Add((t, before - s.MonsterLife(monster)));
        }
        return all;
    }

    static List<(double At, int Damage)> Use(InstanceSessionPoe2 s, uint skill, (int X, int Y) by, double t, double to, int monster = 0)
    {
        s.Handle(PresetWorldPoe2.UseAt(skill, by.X, by.Y), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        return Play(s, t + 0.02, to, monster);
    }

    static int Blow(InstanceSessionPoe2 s, double t)
    {
        var at = ((int X, int Y))WornStats.Call(s, "MonsterCell", 0, t)!;
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), at.X, at.Y), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        return Play(s, t + 0.02, t + 1.3)[0].Damage;
    }

    // ---- Target: Cadigan's Forge ----

    [Fact]
    public void Cadigans_Forge_gives_ward_from_the_body_armour_and_a_stolen_skill_that_reserves_nothing()
    {
        if (!Ready) return;
        string armour = PresetWorldPoe2.Items.Values.First(i => i.ClassName == "Body Armour" && i.Armour is { Evasion: > 0, Armour: 0, EnergyShield: 0 }).Id;
        int evasion = PresetWorldPoe2.Items[armour].Armour!.Evasion;
        (int Ward, int Reserved) With(params int[] nodes)
        {
            var s = World(90, nodes, []);
            Assert.True(s.Arrange("wear", 0.2, armour).Result.Ok);
            s.Tick(0.5);
            return ((int)WornStats.Get(s, "_maximumWard")!, s.SpiritReserved);
        }
        Assert.Equal((0, 0), With());
        var (ward, reserved) = With(Poe2Passives.Encode(Forge, Leylines));
        Assert.Equal(evasion / 5, ward);
        Assert.Equal(0, reserved);
        // There is no Spirit here: the stolen skill is on, the same one of an ordinary gem cannot be.
        var stolen = World(90, [Poe2Passives.Encode(Forge, Leylines)], []);
        Assert.Contains(Skill(stolen, "AscendancyLeylinesPlayer"), stolen.ActivePersistent);
        Assert.Empty(World(90, [], ["Leylines"]).ActivePersistent);
    }

    [Theory]
    [InlineData(1, 10, 206)]
    [InlineData(90, 29, 5582)]
    public void A_leyline_gives_more_damage_and_takes_ward(int level, int more, int perMinute)
    {
        if (!Ready) return;
        int plain = Blow(World(level, [Poe2Passives.Encode(Forge, Leylines)], [], (212, 200)), 0.5);
        var s = World(level, [Poe2Passives.Encode(Forge, Leylines)], [], 20, [(212, 200)], ward: 100_000);
        Assert.Empty(World(level, [Poe2Passives.Encode(Forge, Leylines)], []).Leylines);       // none without ward
        Ward(s, 50_000, 100_000);
        SeeLeylines(s, 10.1);
        Assert.All(s.Leylines, a => Assert.All(s.Leylines, b => Assert.True(a == b || Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) >= 20 - 1)));
        var on = s.Leylines[0];
        s.Walk.Place(on.X, on.Y, 11);
        s.Tick(11);
        int before = WardOf(s);
        for (double t = 11.01; t < 13.005; t += 0.01) s.Tick(t);
        Assert.Equal(perMinute / 60.0 * 2, before - WardOf(s), 1.5);
        Assert.Equal(more, s.CombatStats(13.3).GetValueOrDefault("damage_+%_final_from_leylines"));
        // Off it: neither.
        var off = Enumerable.Range(0, 400).Select(k => (X: on.X + k % 20 * 6 - 60, Y: on.Y + k / 20 * 6 - 60)).First(c => s.Leylines.All(l => Math.Pow(l.X - c.X, 2) + Math.Pow(l.Y - c.Y, 2) > 24 * 24));
        s.Walk.Place(off.X, off.Y, 14);
        s.Tick(14);
        before = WardOf(s);
        for (double t = 14.01; t < 15; t += 0.01) s.Tick(t);
        Assert.True(WardOf(s) >= before);
        Assert.Equal(0, s.CombatStats(15.3).GetValueOrDefault("damage_+%_final_from_leylines"));
        // The damage itself.
        var at = ((int X, int Y))WornStats.Call(s, "MonsterCell", 0, 16.0)!;
        WornStats.Set(s, "_playerWard", 50_000);
        ((System.Collections.IDictionary)WornStats.Get(s, "_leylinesShown")!).Clear();
        ((Dictionary<(int X, int Y), uint>)WornStats.Get(s, "_leylinesShown")!)[(at.X - 5, at.Y)] = 0;
        WornStats.Set(s, "_leylineLooked", 1000.0);      // no new look: this one stays
        s.Walk.Place(at.X - 5, at.Y, 16);
        s.Tick(16);
        s.Tick(16.3);
        Assert.Equal(1 + more / 100.0, Blow(s, 16.4) / (double)plain, 0.003);
    }

    [Fact]
    public void Leylines_dissipate_without_ward_and_come_back_after_eight_seconds()
    {
        if (!Ready) return;
        var s = Warded(90, [Poe2Passives.Encode(Forge, Leylines)], []);
        Ward(s, 50);
        SeeLeylines(s, 1);
        var on = s.Leylines[0];
        s.Walk.Place(on.X, on.Y, 1.1);
        double now = 1.1;
        for (; s.Leylines.Count > 0 && now < 4; now += 0.01) s.Tick(now);      // 93 a second
        Assert.Empty(s.Leylines);
        double dry = now;
        for (; now < dry + 7.9; now += 0.05) s.Tick(now);
        Assert.True(WardOf(s) > 0);
        Assert.Empty(s.Leylines);
        for (; now < dry + 8.3; now += 0.05) s.Tick(now);
        Assert.NotEmpty(s.Leylines);
    }

    [Theory]
    [Trait("Confirms", "AscendancyMetaRemnantsOfKalguurPlayer")]
    [InlineData(1, 5)]
    [InlineData(90, 205)]
    public void Remnants_of_Kalguur_come_from_kills_and_immobilising_and_overflow(int level, int gain)
    {
        if (!Ready) return;
        InstanceSessionPoe2 At(double roll, params int[] nodes)
        {
            var s = Warded(level, nodes, [], (230, 200), (240, 200));
            WornStats.Set(s, "_random", new Rolls(roll));
            s.ChargeRandom = new Rolls(roll);
            Ward(s, 1000 - gain / 2);
            return s;
        }
        int node = Poe2Passives.Encode(Forge, Remnants);
        void Kill(InstanceSessionPoe2 s, int i, double t) => WornStats.Call(s, "OnMonsterKilled", i, 0, t);
        void Hold(InstanceSessionPoe2 s, double t) => WornStats.Call(s, "SkillsOnImmobilising", 0, t);

        var without = At(0.1);
        Kill(without, 0, 1); Hold(without, 1);
        Assert.Empty(without.Remnants);
        var kills = At(0.24, node);
        Kill(kills, 0, 1);
        Assert.Single(kills.Remnants);
        var fewer = At(0.26, node);
        Kill(fewer, 0, 1);
        Assert.Empty(fewer.Remnants);
        Hold(fewer, 1); Hold(fewer, 3.9);
        Assert.Single(fewer.Remnants);        // one every three seconds
        Hold(fewer, 4.01);
        Assert.Equal(2, fewer.Remnants.Count);
        var half = At(0.51, node);
        Hold(half, 1);
        Assert.Empty(half.Remnants);

        var cell = kills.Remnants[0];
        kills.Walk.Place(cell.X, cell.Y, 2);
        for (double t = 2; t < 2.5; t += 0.05) kills.Tick(t);
        Assert.Empty(kills.Remnants);
        Assert.InRange(WardOf(kills), Math.Min(1000, 1000 - gain / 2) + gain - 1, 1000 + gain);     // above the maximum
        WornStats.Set(kills, "_playerWard", 1499);
        WornStats.Call(kills, "GainOverflowingWard", gain, 3.0);
        Assert.Equal(1500, WardOf(kills));
    }

    sealed class Rolls(double roll) : SteadyRandom(1)
    {
        public override double NextDouble() => roll;
        public override int Next(int b) => (int)(roll * b);
        public override int Next(int a, int b) => a + (int)(roll * (b - a));
    }

    [Theory]
    [InlineData(1, 11, 0.50, 0.45)]
    [InlineData(90, 59, 2.04, 1.63)]
    public void Fragments_of_the_Past_erupts_and_goes_on_firing_for_half_the_ward(int level, int ward, double eruption, double fragment)
    {
        if (!Ready) return;
        var s = Warded(level, [Poe2Passives.Encode(Forge, Fragments)], [], (212, 200));
        Ward(s, 500);
        double blow = PlainAttackPoe2.Weapon(s, Blow(s, 0.5));
        uint skill = Skill(s, "AscendancyFragmentsOfThePastPlayer");
        s.Tick(5);
        WornStats.Set(s, "_playerWard", 500);
        s.Handle(PresetWorldPoe2.UseAt(skill, 12, 0), 5);
        Assert.Equal(500 - ward / 2.0, WardOf(s), 1.0);
        s.Handle(Convert.FromHexString("01AC00"), 5.01);
        double t = 5.02;
        int life = s.MonsterLife(0);
        while (s.IceVolcanos(t).Count == 0 && t < 8) s.Tick(t += 0.01);
        Assert.Equal((212, 200), s.IceVolcanos(t)[0]);
        Assert.Equal(blow * eruption, life - s.MonsterLife(0), blow * 0.02);
        double until = t + 8;
        Assert.Single(s.IceVolcanos(until - 0.05));
        Assert.Empty(s.IceVolcanos(until + 0.01));
        // 4 fragments with the eruption, 2 with each of the 16 shots after it.
        double one = blow * fragment;
        var hits = Play(s, t + 0.01, until + 4);
        Assert.InRange(hits.Sum(h => h.Damage) / one, 1, 36.5);
        Assert.All(hits, h => Assert.InRange(h.Damage / one - Math.Round(h.Damage / one), -0.03 * Math.Max(1, h.Damage / one), 0.03 * Math.Max(1, h.Damage / one)));
    }

    [Theory]
    [InlineData(1, 15)]
    [InlineData(90, 81)]
    public void Conductive_Runes_lie_in_the_cone_arm_and_burst_once(int level, int ward)
    {
        if (!Ready) return;
        var s = Warded(level, [Poe2Passives.Encode(Forge, Runes)], [], (225, 200));
        Ward(s, 500);
        uint skill = Skill(s, "AscendancyConductiveRunesPlayer");
        s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), 1);
        Assert.Equal(500 - ward / 2.0, WardOf(s), 1.0);
        s.Handle(Convert.FromHexString("01AC00"), 1.01);
        double t = 1.02;
        while (s.Hazards.Count == 0 && t < 4) s.Tick(t += 0.01);
        Assert.Equal(10, s.Hazards.Count);
        Assert.All(s.Hazards, h => Assert.True(Math.Sqrt(Math.Pow(h.X - 200, 2) + Math.Pow(h.Y - 200, 2)) <= 85 + 1 && Math.Abs(Math.Atan2(h.Y - 200, h.X - 200)) <= 41 * Math.PI / 180));
        double laid = t;
        var hits = Play(s, t + 0.01, t + 3);
        Assert.NotEmpty(hits);
        Assert.InRange(hits[0].At - laid, 0.68, 0.74);      // armed after 0.4 s, and 0.3 s from the step to the burst
        Assert.True(s.Hazards.Count < 10);
        for (; t < laid + 10.3; t += 0.05) s.Tick(t);
        Assert.NotEmpty(s.Hazards);                         // ten seconds from the arming on
        for (; t < laid + 10.5; t += 0.05) s.Tick(t);
        Assert.Empty(s.Hazards);
    }

    // ---- Target: The Lord's Labyrinth ----

    [Theory]
    [InlineData(1, 0.40)]
    [InlineData(90, 1.16)]
    public void A_hazard_that_goes_off_releases_a_cross_of_darts(int level, double multiplier)
    {
        if (!Ready) return;
        (int Darts, int Damage, bool Maimed, bool Poisoned, double Blow, InstanceSessionPoe2 S) With(params int[] nodes)
        {
            var s = World(level, nodes, [], (212, 200));
            double blow = PlainAttackPoe2.Weapon(s, Blow(s, 0.5));
            int life = s.MonsterLife(0), darts = Projectiles(s);
            WornStats.Call(s, "ReleaseDarts", (195, 200), 5.0);
            darts = Projectiles(s) - darts;
            var hits = Play(s, 5.01, 5.6);
            return (darts, hits.Count == 0 ? 0 : hits[0].Damage, (bool)WornStats.Call(s, "Maimed", 0, 5.6)!, Dots(s).Any(k => k.StartsWith("poison:")), blow, s);
        }
        Assert.Equal((0, 0, false, false), With() is var w ? (w.Darts, w.Damage, w.Maimed, w.Poisoned) : default);
        var with = With(Labyrinth);
        Assert.Equal(4, with.Darts);
        Assert.Equal(with.Blow * multiplier, with.Damage, with.Blow * 0.03);
        Assert.True(with.Maimed);
        Assert.True(with.Poisoned);
        // Six uses, one back every 0.3 seconds.
        int before = Projectiles(with.S);
        for (int k = 0; k < 8; k++) WornStats.Call(with.S, "ReleaseDarts", (195, 200), 9.0);
        Assert.Equal(6 * 4, Projectiles(with.S) - before);
    }

    static IEnumerable<string> Dots(InstanceSessionPoe2 s) => ((System.Collections.IEnumerable)WornStats.Get(s, "_spellDots")!).Cast<object>().Select(d => (string)d.GetType().GetField("Key")!.GetValue(d)!);

    static int Projectiles(InstanceSessionPoe2 s) => ((System.Collections.ICollection)WornStats.Get(s, "_skillProjectiles")!).Count;

    // ---- Izaro's Prototype ----

    [Fact]
    public void Izaros_Prototype_holds_the_hazards_and_its_pulse_sets_them_off_and_leaves_them()
    {
        if (!Ready) return;
        (List<(double At, int Damage)> Hits, int Left, double Since) With(bool totem)
        {
            var s = Warded(90, [Poe2Passives.Encode(Heist, Prototype)], ["Conductive Runes"], (225, 200));
            Ward(s, 500);
            double placed = 1;
            if (totem)
            {
                Use(s, Skill(s, "IzarosPrototypePlayer"), (10, 0), 1, 1.02);
                Assert.NotNull(PresetWorldPoe2.Minion("Metadata/Monsters/Totems/ChargeDetonator", 40));
                for (double t = 1.03; t < 2.5 && s.MinionIds.Count == 0; t += 0.01) { s.Tick(t); placed = t; }
                Assert.Single(s.MinionIds);
            }
            Use(s, InstanceGemsPoe2.GemSkillId(0), (30, 0), 2.6, 2.62);
            var hits = Play(s, 2.63, 7);
            return (hits, s.Hazards.Count, placed);
        }
        var plain = With(false);
        Assert.NotEmpty(plain.Hits);
        Assert.True(plain.Left < 10);
        var held = With(true);
        Assert.Equal(10, held.Left);
        Assert.Single(held.Hits.Select(h => Math.Round(h.At, 1)).Distinct());     // the Pulse of 2.5 seconds, not the monster on them
        Assert.InRange(held.Hits[0].At - held.Since, 2.75, 2.9);
    }

    // It is a totem like any other, though it has no range.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Izaros_Prototype_survives_a_hit_when_summoned_recently(bool cannotDie, int left)
    {
        if (!Ready) return;
        var s = Warded(90, [Poe2Passives.Encode(Heist, Prototype)], ["Conductive Runes"], (225, 200));
        if (cannotDie) s.BonusPlayerStats["totems_cannot_die_if_summoned_recently"] = 1;
        Use(s, Skill(s, "IzarosPrototypePlayer"), (10, 0), 1, 1.02);
        double t = 1.03;
        for (; t < 2.5 && s.MinionIds.Count == 0; t += 0.01) s.Tick(t);
        uint totem = Assert.Single(s.MinionIds);
        SpiritKitPoe2.HitIllusion(s, totem, 10_000_000, t);
        Assert.Equal(left, s.MinionIds.Count == 0 ? 0 : s.MinionLife(totem));
    }

    [Fact]
    public void A_pulse_deals_thirty_percent_less()
    {
        if (!Ready) return;
        int Burst(double share)
        {
            var s = Warded(90, [], ["Conductive Runes"], (225, 200));
            Ward(s, 500);
            Use(s, InstanceGemsPoe2.GemSkillId(0), (30, 0), 1, 1.02);
            double t = 1.03;
            while (s.Hazards.Count == 0 && t < 4) s.Tick(t += 0.01);
            var one = ((System.Collections.IEnumerable)WornStats.Get(s, "_hazards")!).Cast<object>().First();
            int life = s.MonsterLife(0);
            WornStats.Call(s, "SetOff", one, t, share);
            ((System.Collections.IList)WornStats.Get(s, "_hazards")!).Clear();
            Play(s, t + 0.01, t + 0.5);
            return life - s.MonsterLife(0);
        }
        int whole = Burst(1);
        Assert.True(whole > 1000);
        Assert.Equal(0.7, Burst(0.7) / (double)whole, 0.002);
    }

    // ---- Target: Maligaro's Workshop ----

    [Fact]
    public void Spectral_impales_come_out_as_chaos_and_burst_and_paralyse()
    {
        if (!Ready) return;
        (double Stored, int First, int Plain, int Near, int Neurotoxin) With(params int[] nodes)
        {
            var s = World(90, nodes, [], (212, 200), (218, 200), (260, 200));
            s.BonusPlayerStats["inflict_impale_X_times_on_hit"] = 1;
            int plain = Blow(s, 0.5);
            double stored = s.MonsterImpales(0, 1.9).Single();
            s.BonusPlayerStats["inflict_impale_X_times_on_hit"] = 0;
            int near = s.MonsterLife(1), far = s.MonsterLife(2);
            int second = Blow(s, 2.5);
            Assert.Equal(far, s.MonsterLife(2));
            return (stored, second, plain, near - s.MonsterLife(1), s.MonsterNeurotoxin(1, 3.8));
        }
        var plain = With();
        Assert.Equal(plain.Stored, plain.First - plain.Plain, plain.Stored * 0.05);     // physical, against no armour
        Assert.Equal((0, 0), (plain.Near, plain.Neurotoxin));
        var with = With(Workshop);
        Assert.Equal(with.Stored * 1.6, with.First - with.Plain, with.Stored * 0.05);   // as chaos, and 60 % of it once more
        Assert.Equal(with.Stored * 0.6, with.Near, with.Stored * 0.02);
        Assert.Equal(1, with.Neurotoxin);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 1)]
    [InlineData(MonsterRarity.Unique, 5)]
    public void Neurotoxin_paralyses_at_a_hundred_percent(MonsterRarity rarity, int hits)
    {
        if (!Ready) return;
        var s = World(90, [Workshop], [], 20, [(212, 200)], rarity);
        double threshold = s.MonsterAilmentThreshold(0);
        double t = 1;
        for (int k = 0; k < hits; k++, t += 0.1)
        {
            Assert.False(s.MonsterParalysed(0, t));
            WornStats.Call(s, "GainNeurotoxin", 0, threshold * 5.01, t);
        }
        t -= 0.1;
        Assert.True(s.MonsterParalysed(0, t + 4.99));
        Assert.False(s.MonsterParalysed(0, t + 5.01));
        // 20 % increased chaos damage taken, and nothing else.
        double Taken(string type, double at) => s.MonsterTakenMore(0, Enum.Parse<Poe2SkillKinds.Element>(type), at);
        Assert.Equal(1.2, Taken("Chaos", t + 1) / Taken("Chaos", t + 6), 0.001);
        Assert.Equal(1, Taken("Fire", t + 1) / Taken("Fire", t + 6), 0.001);
        // Immune for twelve seconds afterwards.
        WornStats.Call(s, "GainNeurotoxin", 0, threshold, t + 16.9);
        Assert.Equal(0, s.MonsterNeurotoxin(0, t + 16.9));
        WornStats.Call(s, "GainNeurotoxin", 0, threshold * 0.5, t + 17.1);
        Assert.Equal(10, s.MonsterNeurotoxin(0, t + 17.1));
        Assert.Equal(10, s.MonsterNeurotoxin(0, t + 25));
        Assert.Equal(0, s.MonsterNeurotoxin(0, t + 25.2));       // eight seconds without any
    }

    // ---- Leave No Trace ----

    [Fact]
    public void Leave_No_Trace_makes_area_fire_skills_detonators_that_deal_more()
    {
        if (!Ready) return;
        var fire = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Is("Area") && g.Effect.Is("Fire") && !g.Effect.Is("Persistent") && !g.Effect.Is("Detonator"));
        var cold = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Is("Area") && g.Effect.Is("Cold") && !g.Effect.Is("Fire") && !g.Effect.Is("Detonator"));
        (bool Fire, bool Cold, double More) With(params int[] nodes)
        {
            var s = World(90, nodes, ["Rapid Assault"]);
            var use = WornStats.Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(0), PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Rapid Assault"), 1.0)!;
            var by = WornStats.Call(s, "ByDetonator", use)!;
            return ((bool)WornStats.Call(s, "IsDetonator", fire)!, (bool)WornStats.Call(s, "IsDetonator", cold)!, More(by) / More(use));
        }
        static double More(object use) => (double)use.GetType().GetProperty("More")!.GetValue(use)!;
        Assert.Equal((false, false, 1.0), With());
        var with = With(NoTrace);
        Assert.Equal((true, false), (with.Fire, with.Cold));
        Assert.Equal(1.2, with.More, 0.0001);
        // Detonator Area counts for them too.
        double Area(params int[] nodes) => World(90, nodes, [fire.Name]).GemModifiers(InstanceGemsPoe2.GemSkillId(0)).AreaIncrease;
        Assert.Equal((0.0, 0.0, 10.0), (Area(30803) - Area(), Area(NoTrace) - Area(), Area(NoTrace, 30803) - Area()));
    }

    // ---- Maligaro's Perfection ----

    const int Perfection = 15108;

    static void Impale(InstanceSessionPoe2 s, int i, int count, double t, double stored = 3000)
    {
        WornStats.Call(s, "ImpaleMonster", i, stored / 0.3, count, 0u, t, false);
        Assert.Equal(count, s.MonsterImpales(i, t).Count);
    }

    [Fact]
    public void Maligaros_Perfection_extracts_one_impale_more_and_grants_the_skill()
    {
        if (!Ready) return;
        (int Left, int More) With(params int[] nodes)
        {
            var s = World(90, nodes, [], (212, 200));
            int plain = Blow(s, 0.5);
            Impale(s, 0, 6, 1.95);
            int hit = Blow(s, 2);
            return (s.MonsterImpales(0, 3.3).Count, hit - plain);
        }
        var (left, more) = With();
        Assert.Equal(5, left);
        Assert.Equal(3000, more, 30.0);
        (left, more) = With(Perfection);
        Assert.Equal(4, left);
        Assert.Equal(6000, more, 60.0);
        Assert.NotNull(Grant(World(90, [Perfection], [])));
        Assert.Null(Grant(World(90, [], [])));
    }

    static uint? Grant(InstanceSessionPoe2 s) => Enumerable.Range(InstanceGemsPoe2.FirstAscendancySlot, InstanceGemsPoe2.AscendancySkillCount)
        .Select(k => (uint?)InstanceGemsPoe2.GemSkillId((byte)k)).FirstOrDefault(id => WornStats.Call(s, "GemOf", id!.Value) is { } g && g.ToString()!.Contains("Maligaro"));

    // Held from t on; the time of one use.
    static double Hold(InstanceSessionPoe2 s, uint skill, double t)
    {
        s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), t);
        return (double)WornStats.Get(s, "_attackFreeAt")! - t;
    }

    [Fact]
    public void The_extraction_takes_from_four_targets_a_use_time_and_its_blades_fan_out()
    {
        if (!Ready) return;
        var s = World(90, [Perfection], [], (212, 200), (220, 205), (225, 195), (215, 210), (210, 190), (230, 200), (300, 200));
        for (int i = 0; i < 7; i++) if (i != 5) Impale(s, i, 10, 0.4);
        uint skill = Grant(s)!.Value;
        double each = Hold(s, skill, 0.5);
        int life = Enumerable.Range(0, 7).Sum(i => s.MonsterLife(i));
        Play(s, 0.51, 0.5 + each - 0.02);
        Assert.Equal(0, s.ExtractedBlades);
        double t = 0.5 + each;
        Play(s, t, t + 0.21);
        Assert.Equal(4, s.ExtractedBlades);
        int[] left = [.. Enumerable.Range(0, 7).Select(i => s.MonsterImpales(i, t + 0.21).Count)];
        Assert.Equal((6 * 10 - 4 * 2, 0, 10), (left.Sum(), left[5], left[6]));   // two from each of four; none on the sixth, the last too far
        Assert.True(life - Enumerable.Range(0, 7).Sum(i => s.MonsterLife(i)) > 4 * 6000);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.22);
        Assert.Equal(0, s.ExtractedBlades);
        var shot = new List<double>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (double at = t + 0.23; at < t + 0.6; at += 0.01)
        {
            s.Tick(at);
            foreach (object p in (System.Collections.IEnumerable)WornStats.Get(s, "_skillProjectiles")!)
                if (seen.Add(p)) shot.Add(Math.Atan2((double)p.GetType().GetField("Uy")!.GetValue(p)!, (double)p.GetType().GetField("Ux")!.GetValue(p)!) * 180 / Math.PI);
        }
        Assert.Equal([-9, 0, 9, 18], shot.Select(a => Math.Round(a)).OrderBy(a => a));
    }

    [Fact]
    public void The_extraction_stops_at_fifty_and_takes_from_corpses()
    {
        if (!Ready) return;
        var s = World(90, [Perfection], [], (212, 200), (220, 205), (225, 195), (215, 210), (210, 190));
        for (int i = 0; i < 5; i++) Impale(s, i, 20, 0.4);
        uint skill = Grant(s)!.Value;
        double each = Hold(s, skill, 0.5);
        for (double t = 0.51; t < 0.5 + 14.5 * each + 0.3; t += 0.01)
        {
            s.Tick(t);
            for (int i = 0; i < 5; i++) if (s.MonsterImpales(i, t).Count < 5) WornStats.Call(s, "ImpaleMonster", i, 10_000.0, 10, 0u, t, false);
        }
        Assert.Equal(50, s.ExtractedBlades);

        var dead = World(90, [Perfection], [], (212, 200));
        Impale(dead, 0, 5, 0.4);
        WornStats.Call(dead, "DamageMonster", 0, Many, 0.45);
        dead.Tick(0.46);
        Assert.False(dead.MonsterLife(0) > 0);
        each = Hold(dead, Grant(dead)!.Value, 0.5);
        Play(dead, 0.51, 0.5 + each + 0.25);
        Assert.Equal((1, 3), (dead.ExtractedBlades, dead.MonsterImpales(0, 0.5 + each + 0.25).Count));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void A_blade_deals_its_levels_share_and_more_by_its_impales(int level)
    {
        if (!Ready) return;
        (int Hit, int Later, double Bar) Fire(int count = 1, bool spectral = false, bool electrified = false, bool poisoned = false, int poison = 0)
        {
            var s = World(level, [Perfection], [], (212, 200));
            s.StunBar = true;
            if (poison > 0) s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = poison;
            uint skill = Grant(s)!.Value;
            object g = WornStats.Call(s, "GemOf", skill)!;
            WornStats.Call(s, "FireBlade", skill, g.GetType().GetField("Item1")!.GetValue(g)!, new InstanceSessionPoe2.ImpaleExtraction(count, spectral, electrified, poisoned), (212, 200), 0.0, 0.5);
            int hit = Play(s, 0.51, 0.8)[0].Damage, before = s.MonsterLife(0);
            Play(s, 0.8, 1.8);
            return (hit, before - s.MonsterLife(0), s.MonsterBars(0).Electrocute);
        }
        var gem = PresetWorldPoe2.Gems.Gems.First(x => x.Name == "Maligaro's Extraction");
        int own = InstanceSessionPoe2.GrantedGemLevel(level);
        double Share(int set) => 1 + gem.At(own)!.Combat!.Sets!.First(x => x.Set == set).Multiplier / 10000.0;
        var alone = World(level, [Perfection], [], (212, 200));
        double blow = PlainAttackPoe2.Weapon(alone, Blow(alone, 0.5));
        var one = Fire();
        Assert.Equal(Share(1), one.Hit / blow, 0.01);
        Assert.Equal((2.0, 3.0), (Math.Round(Fire(2).Hit / (double)one.Hit, 2), Math.Round(Fire(3).Hit / (double)one.Hit, 2)));
        Assert.Equal(1.5, Fire(spectral: true).Hit / (double)one.Hit, 0.01);
        var electrified = Fire(electrified: true);
        Assert.Equal(1.5, electrified.Hit / (double)one.Hit, 0.01);
        Assert.Equal(0, one.Bar);
        Assert.True(electrified.Bar > 0);
        Assert.Equal(0, one.Later);
        Assert.Equal(6.0, Fire(poisoned: true).Later / (double)Fire(poison: 100).Later, 0.05);
    }

    [Fact]
    public void An_electrified_impale_adds_lightning_and_bursts_for_forty_percent()
    {
        if (!Ready) return;
        (int Extra, int Near, double Bar) With(bool electrified)
        {
            var s = World(90, [], [], (212, 200), (218, 200));
            s.StunBar = true;
            int plain = Blow(s, 0.5);
            if (electrified) s.BonusPlayerStats["impales_are_electrified"] = 1;
            WornStats.Call(s, "ForgetCombatStats");
            Impale(s, 0, 1, 1.95, 30_000);
            s.BonusPlayerStats["impales_are_electrified"] = 0;
            int near = s.MonsterLife(1);
            int hit = Blow(s, 2);
            return (hit - plain, near - s.MonsterLife(1), s.MonsterBars(1).Electrocute);
        }
        var without = With(false);
        Assert.Equal(30_000, without.Extra, 300.0);
        Assert.Equal((0, 0.0), (without.Near, without.Bar));
        var with = With(true);
        Assert.Equal(42_000, with.Extra, 420.0);
        Assert.Equal(12_000, with.Near, 120.0);
        Assert.True(with.Bar > 0);
    }
}
