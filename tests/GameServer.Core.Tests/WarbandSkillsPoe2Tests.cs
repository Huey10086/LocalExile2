using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Master at Arms' warband skills (InstanceSessionPoe2.ThrownWeapons.cs): what each does once thrown, and each of their nodes with
/// and without it.</summary>
public class WarbandSkillsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;
    const int Bands = 635, Redblade = 19007, Mutewind = 19993, Brinerot = 20051, Many = 100_000_000;
    const string Forge = "RedbladeForgePlayer", Tempest = "MutewindTempestPlayer", Conduit = "BrinerotConduitPlayer";

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static readonly string Mace = !Ready ? "" : PlayerStatBenchPoe2.BaseOf(5), Bow = !Ready ? "" : PlayerStatBenchPoe2.BaseOf(6);

    [ThreadStatic] static SavedItem? Worn;   // in place of the plain mace

    // The weapon is thrown to `at`; then the player holds `second` of the other set.
    static (InstanceSessionPoe2 Session, uint Skill, double Now) Thrown(string effect, int level, int[] nodes, (int X, int Y) at, string? second = null, params (int X, int Y)[] monsters)
    {
        int band = effect == Forge ? Redblade : effect == Tempest ? Mutewind : Brinerot;
        uint slam = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Leap Slam").Hash, strike = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Mace Strike").Hash;
        var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, [Poe2Passives.EncodeAscendancy(1), Poe2Passives.Encode(Bands, (ushort)band), .. nodes], level, [new SavedGem(slam, level < 90 ? 1 : 20, 0), new SavedGem(strike, level < 90 ? 1 : 20, 1)],
            [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })], items: Worn is null ? null : [Worn]);
        s.CombatRules = true;
        s.CombatRandom = new Middle();
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 5000;   // or the rounding shows
        if (Worn is null) Assert.True(s.Arrange("wear", 0.01, Mace).Result.Ok);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        var skill = (uint?)WornStats.Call(s, "SocketedSkill", effect);
        Assert.NotNull(skill);
        s.Handle(PresetWorldPoe2.UseAt(skill.Value, at.X - 200, at.Y - 200), 0.2);
        s.Handle(Convert.FromHexString("01AC00"), 0.21);
        double t = 0.22;
        while (s.ThrownWeapons.Count == 0 && t < 3) s.Tick(t += 0.01);
        Assert.NotEmpty(s.ThrownWeapons);
        while (t < 3) s.Tick(t += 0.01);
        if (second is not null)
        {
            s.Handle([0, 0xfe, 0, 1], t);
            Assert.True(s.Arrange("wear", t, second).Result.Ok);
        }
        return (s, skill.Value, t);
    }

    static List<(double At, int Damage)> Play(InstanceSessionPoe2 s, double from, double to, int monster = 0)
    {
        var all = new List<(double, int)>();
        for (double t = from; t < to; t += 0.005)
        {
            int before = s.MonsterLife(monster);
            s.Tick(t);
            if (s.MonsterLife(monster) != before) all.Add((t, before - s.MonsterLife(monster)));
        }
        return all;
    }

    static List<(double At, int Damage)> Use(InstanceSessionPoe2 s, byte[] message, double t, double to, int monster = 0)
    {
        s.Handle(message, t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        return Play(s, t + 0.02, to, monster);
    }

    static byte[] Slam(int x, int y) => PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), x, y);
    // The mace's own attack has no gem in this world: Mace Strike is the same with one.
    static byte[] MaceStrike(InstanceSessionPoe2 s, int i, int x, int y) => PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(i), 200 + x, 200 + y);
    static byte[] Strike(InstanceSessionPoe2 s, int i, int x, int y) => PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(i), 200 + x, 200 + y);

    [Theory]
    [InlineData(Forge, 10)]
    [InlineData(Tempest, 10)]
    [InlineData(Conduit, 30)]
    public void A_thrown_weapon_stands_for_its_time_and_cannot_attack_until_recalled(string effect, int seconds)
    {
        if (!Ready) return;
        var (s, skill, t) = Thrown(effect, 90, [], (212, 200), monsters: (205, 200));
        Assert.Equal((effect, (212, 200)), (s.ThrownWeapons[0].Effect, s.ThrownWeapons[0].Cell));
        Assert.Empty(Use(s, Strike(s, 0, 5, 0), t, t + 1.5));
        // Used again it comes back, though its cooldown runs.
        s.Handle(PresetWorldPoe2.UseAt(skill, 12, 0), t + 1.6);
        Assert.Empty(s.ThrownWeapons);
        Assert.NotEmpty(Use(s, Strike(s, 0, 5, 0), t + 1.7, t + 4));

        var (left, _, now) = Thrown(effect, 90, [], (212, 200));
        while (left.ThrownWeapons.Count > 0 && now < 60) left.Tick(now += 0.05);
        Assert.InRange(now, seconds, seconds + 3);
    }

    // ---- Forge of the Molten One ----

    [Theory]
    [InlineData("-all")]
    [InlineData("redblade_forged_gained")]
    public void The_client_is_told_of_each_stack_only_with_the_switch(string untried)
    {
        if (!Ready) return;
        var (s, skill, t) = Thrown(Forge, 90, [], (212, 200), Mace, (205, 200));
        s.Untried = InstanceSessionPoe2.UntriedFrom(untried);
        int before = s.RedbladeForged;
        var told = new List<string>();
        for (double end = t + 1.5; t < end;) told.AddRange(s.Tick(t += 0.05).Select(Convert.ToHexString).Where(m => m.StartsWith("030E")));
        int gained = s.RedbladeForged - before;
        Assert.InRange(gained, 2, 3);
        Assert.Equal(untried == "-all" ? 0 : gained, told.Count);
        // The action (ActionTypes 19839), the skill, the throw's sequence, one byte: 1.
        Assert.All(told, m => Assert.Matches("4D7F" + skill.ToString("X8") + "[0-9A-F]{4}" + "00" + "0001" + "01$", m));
    }

    [Theory]
    [InlineData(1, 0.45)]
    [InlineData(90, 1.63)]
    public void Standing_in_the_forge_gives_stacks_that_strikes_turn_into_flares(int level, double multiplier)
    {
        if (!Ready) return;
        var (far, _, a) = Thrown(Forge, level, [], (290, 200), Mace, (205, 200));
        Assert.Equal(0, far.RedbladeForged);
        var plain = Use(far, MaceStrike(far, 0, 5, 0), a, a + 1.2);
        var (s, _, t) = Thrown(Forge, level, [], (212, 200), Mace, (205, 200));
        int stacks = s.RedbladeForged;
        Assert.InRange(stacks, 3, 5);     // one every 0.6 s of the time since the throw
        var with = Use(s, MaceStrike(s, 0, 5, 0), t, t + 1.2);
        int strike = plain.Sum(h => h.Damage);
        double blow = PlainAttackPoe2.Weapon(far, Use(far, Strike(far, 0, 5, 0), a + 2, a + 3.2).Sum(h => h.Damage));
        Assert.Equal(strike + blow * multiplier, with.Sum(h => h.Damage), blow * 0.02);   // the flare comes with the blow
        for (double x = t + 1.2; x < 10; x += 0.05) s.Tick(x);
        Assert.Equal(10, s.RedbladeForged);
    }

    [Theory]
    [InlineData(1, 0.90)]
    [InlineData(90, 3.26)]
    public void A_slam_on_the_sphere_makes_it_erupt(int level, double multiplier)
    {
        if (!Ready) return;
        var (s, _, t) = Thrown(Forge, level, [], (212, 200), Mace, (214, 200));
        var hits = Use(s, Slam(12, 0), t, t + 2.5);
        Assert.Equal(5, s.ThrownWeapons[0].Left);
        var (off, _, b) = Thrown(Forge, level, [], (290, 200), Mace, (214, 200));
        int slam = Use(off, Slam(12, 0), b, b + 2.5).Sum(h => h.Damage);
        var (far, _, a) = Thrown(Forge, level, [], (290, 200), Mace, (205, 200));
        double blow = PlainAttackPoe2.Weapon(far, Use(far, Strike(far, 0, 5, 0), a, a + 1.2)[0].Damage);
        Assert.Equal(slam + blow * multiplier, hits.Sum(h => h.Damage), blow * 0.03);
    }

    [Fact]
    public void Forged_in_Pain_gives_a_stack_for_an_eruption_that_hits()
    {
        if (!Ready) return;
        int Gained(params int[] nodes)
        {
            var (s, _, t) = Thrown(Forge, 90, nodes, (260, 200), Mace, (262, 200));
            Assert.Equal(0, s.RedbladeForged);
            s.Walk.Place(225, 200, t);
            WornStats.Call(s, "HitThrown", WornStats.Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(0), PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Leap Slam"), t),
                (Func<(int X, int Y), double, bool>)((_, _) => true), t);
            return s.RedbladeForged;
        }
        Assert.Equal((0, 1), (Gained(), Gained(52449)));
    }

    [Fact]
    public void Heat_Mirage_echoes_the_strike_that_consumed_a_stack()
    {
        if (!Ready) return;
        var (s, _, t) = Thrown(Forge, 90, [], (212, 200), Mace, (205, 200));
        var (with, _, a) = Thrown(Forge, 90, [15479], (212, 200), Mace, (205, 200));
        var plain = Use(s, MaceStrike(s, 0, 5, 0), t, t + 1.2);
        var echoed = Use(with, MaceStrike(with, 0, 5, 0), a, a + 1.2);
        var (far, _, b) = Thrown(Forge, 90, [], (290, 200), Mace, (205, 200));
        int blow = Use(far, MaceStrike(far, 0, 5, 0), b, b + 1.2).Sum(h => h.Damage);
        Assert.Equal(plain.Sum(h => h.Damage) + blow * 0.5, echoed.Sum(h => h.Damage), 5.0);
    }

    [Theory]
    [InlineData(Forge, 15234, "fire")]
    [InlineData(Tempest, 38214, "cold")]
    [InlineData(Conduit, 62321, "lightning")]
    public void A_thrown_weapon_adds_thirty_percent_of_its_element(string effect, int node, string element)
    {
        if (!Ready) return;
        var mod = PresetWorldPoe2.Mods.Mods.First(m => m.Stats.Select(x => x.Id).SequenceEqual([$"local_minimum_added_{element}_damage", $"local_maximum_added_{element}_damage"]));
        var weapon = new SavedItem(Poe2Equipment.Weapon1Row + 1u, 0, 0, PresetWorldPoe2.Items[Mace].Hash, 1, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 1, Mods: [new SavedMod(mod.Hash, [100, 200])]);
        (int Low, int High) Added(bool taken)
        {
            Worn = weapon;
            try
            {
                var (s, skill, t) = Thrown(effect, 90, taken ? [node] : [], (290, 200));
                (int, int) Now(double at) => (s.CombatStats(at).GetValueOrDefault($"attack_minimum_added_{element}_damage"), s.CombatStats(at).GetValueOrDefault($"attack_maximum_added_{element}_damage"));
                var added = Now(t);
                s.Handle(PresetWorldPoe2.UseAt(skill, 12, 0), t);   // back in the hand
                Assert.Equal((0, 0), Now(t));
                return added;
            }
            finally { Worn = null; }
        }
        Assert.Equal((0, 0), Added(false));
        Assert.Equal((30, 60), Added(true));
    }

    // ---- Tempest of the Snowy Peaks ----

    [Fact]
    public void A_projectile_through_the_tempest_bursts_where_it_ends()
    {
        if (!Ready) return;
        var (none, _, a) = Thrown(Tempest, 90, [], (200, 290), Bow, (250, 200));
        var plain = Use(none, Strike(none, 0, 50, 0), a, a + 2);
        var (s, _, t) = Thrown(Tempest, 90, [], (222, 200), Bow, (250, 200));
        var with = Use(s, Strike(s, 0, 50, 0), t, t + 2);
        Assert.Single(plain);
        var (far, _, b) = Thrown(Tempest, 90, [], (290, 200), Mace, (205, 200));
        double blow = PlainAttackPoe2.Weapon(far, Use(far, Strike(far, 0, 5, 0), b, b + 1.2).Sum(h => h.Damage));
        // The copy deals what the arrow does, and the burst comes where it ends: at the enemy it hits.
        Assert.Equal(plain[0].Damage + blow * 3.26, with.Sum(h => h.Damage), blow * 0.03);
        Assert.Equal(9, s.ThrownWeapons[0].Left);
    }

    [Theory]
    [InlineData(1, 0.90)]
    [InlineData(90, 3.26)]
    public void A_slam_on_the_tempest_bursts_under_every_enemy_in_it(int level, double multiplier)
    {
        if (!Ready) return;
        // The second enemy is out of the slam's reach, inside the tempest's four metres.
        var (s, _, t) = Thrown(Tempest, level, [], (212, 200), Mace, (214, 200), (212, 234));
        s.Handle(Slam(12, 0), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        var hits = Play(s, t + 0.02, t + 2.5, 1);
        var burst = Assert.Single(hits);
        Assert.Equal(8, s.ThrownWeapons[0].Left);           // "Slamming the Tempest counts as 2 Hits"
        var (far, _, a) = Thrown(Tempest, level, [], (290, 200), Mace, (205, 200));
        double blow = PlainAttackPoe2.Weapon(far, Use(far, Strike(far, 0, 5, 0), a, a + 1.2)[0].Damage);
        Assert.Equal(blow * multiplier, burst.Damage, blow * 0.03 + 1);
    }

    [Fact]
    public void Avalanche_bursts_under_the_enemies_when_a_projectile_destroys_the_tempest()
    {
        if (!Ready) return;
        int Hits(int left, params int[] nodes)
        {
            var (s, _, t) = Thrown(Tempest, 90, nodes, (222, 200), Bow, (260, 200), (222, 230));
            for (int k = s.ThrownWeapons[0].Left; k > left; k--) WornStats.Call(s, "WearThrown", ((System.Collections.IList)WornStats.Get(s, "_thrownWeapons")!)[0], 1, t);
            s.Handle(Strike(s, 0, 60, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            return Play(s, t + 0.02, t + 2, 1).Count;
        }
        Assert.Equal((0, 0, 1), (Hits(1), Hits(2, 26959), Hits(1, 26959)));
    }

    [Fact]
    public void Myriad_Flurry_makes_three_weaker_tempests_that_copy_nothing()
    {
        if (!Ready) return;
        (List<(int X, int Y)> Cells, int Left) Of(params int[] nodes)
        {
            var s = Thrown(Tempest, 90, nodes, (240, 200), null, (250, 200)).Session;
            return ([.. s.ThrownWeapons.Select(w => w.Cell)], s.ThrownWeapons[0].Left);
        }
        var (one, whole) = Of();
        Assert.Equal((240, 200), Assert.Single(one));
        Assert.Equal(10, whole);
        var (three, less) = Of(40578);
        Assert.Equal(6, less);
        // Thirds of the turn round the aim, the first a quarter to the side.
        double beside = InstanceSessionPoe2.AreaCells(8);
        Assert.Equal([.. new[] { 90, 210, 330 }.Select(a => (240 + (int)Math.Round(Math.Cos(a * Math.PI / 180) * beside), 200 + (int)Math.Round(Math.Sin(a * Math.PI / 180) * beside)))], three);

        // An arrow through them hits as it does without them, and leaves no burst.
        var (none, _, a) = Thrown(Tempest, 90, [], (200, 290), Bow, (250, 200));
        var plain = Assert.Single(Use(none, Strike(none, 0, 50, 0), a, a + 2));
        var (s, _, t) = Thrown(Tempest, 90, [40578], (222, 200), Bow, (250, 200));
        Assert.Equal(plain.Damage, Assert.Single(Use(s, Strike(s, 0, 50, 0), t, t + 2)).Damage);
        Assert.Contains(s.ThrownWeapons, w => w.Left == 5);
        Assert.All(s.ThrownWeapons, w => Assert.InRange(w.Left, 5, 6));
    }

    // ---- Conduit of the Stormy Seas ----

    [Fact]
    public void Striking_the_conduit_raises_a_living_conduit_with_three_bolts()
    {
        if (!Ready) return;
        var (s, _, t) = Thrown(Conduit, 90, [], (205, 200), Mace, (225, 200));
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 5, 0), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        var hits = Play(s, t + 0.02, t + 8);
        Assert.Equal(9, s.ThrownWeapons[0].Left);
        Assert.Equal(3, hits.Count);
    }

    [Fact]
    public void A_projectile_through_the_conduit_sets_off_five_arcs()
    {
        if (!Ready) return;
        var (none, _, a) = Thrown(Conduit, 90, [], (200, 290), Bow, (250, 200));
        var (s, _, t) = Thrown(Conduit, 90, [], (222, 200), Bow, (250, 200));
        Assert.Single(Use(none, Strike(none, 0, 50, 0), a, a + 2));
        Assert.True(Use(s, Strike(s, 0, 50, 0), t, t + 2).Count >= 2);
        Assert.Equal(9, s.ThrownWeapons[0].Left);
        Assert.Equal(5, ((System.Collections.IEnumerable)WornStats.Call(s, "Arcs", ((System.Collections.IList)WornStats.Get(s, "_thrownWeapons")!)[0], t + 2)!).Cast<object>().Count());
    }

    [Fact]
    public void Deadly_Current_makes_two_conduits_and_one_more_chain()
    {
        if (!Ready) return;
        (List<(int X, int Y)> Cells, int Chains) Of(params int[] nodes)
        {
            var (s, _, t) = Thrown(Conduit, 90, nodes, (240, 200), null, (250, 200));
            var arc = ((System.Collections.IEnumerable)WornStats.Call(s, "Arcs", ((System.Collections.IList)WornStats.Get(s, "_thrownWeapons")!)[0], t)!).Cast<object>().First();
            return ([.. s.ThrownWeapons.Select(w => w.Cell)], (int)arc.GetType().GetField("ChainsLeft")!.GetValue(arc)!);
        }
        var (cells, chains) = Of();
        Assert.Equal((240, 200), Assert.Single(cells));
        Assert.Equal(5, chains);
        var (two, more) = Of(2349);
        int beside = (int)Math.Round(InstanceSessionPoe2.AreaCells(26));
        Assert.Equal([(240, 200 + beside), (240, 200 - beside)], two);
        Assert.Equal(6, more);
    }

    [Fact]
    public void Lightning_Strikes_sets_off_arcs_when_a_strike_is_used_in_its_radius()
    {
        if (!Ready) return;
        int Hits((int X, int Y) at, params int[] nodes)
        {
            var (s, _, t) = Thrown(Conduit, 90, nodes, at, Mace, (205, 200));
            return Use(s, MaceStrike(s, 0, 5, 0), t, t + 1.2).Count;
        }
        Assert.Equal((1, 1), (Hits((230, 200)), Hits((290, 200), 5252)));
        Assert.True(Hits((230, 200), 5252) > 1);
    }
}
