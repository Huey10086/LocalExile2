using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Assassin's nodes, each in play with the node and without it.</summary>
public class AssassinPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static (InstanceSessionPoe2 Session, double At) Enter(int count, params int[] nodes)
    {
        var scene = new Bench.Scene("made", new Dictionary<string, int> { ["base_chance_to_poison_on_hit_%"] = 100 },
            Targets: [.. Enumerable.Range(0, count).Select(k => new Bench.Target(240 + k % 10 * 12, 200 + k / 10 * 12))]);
        var (s, t) = Bench.Enter(scene with { Weapon = Bench.BaseOf(5) }, null, "BoneshatterPlayer", [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static void Poison(InstanceSessionPoe2 s, int i, double t, int physical)
    {
        Func<string, int> none = _ => 0;
        Func<string, bool> no = _ => false;
        ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyHitAilments", InstanceGemsPoe2.GemSkillId(0), none, no,
            WornStats.Call(s, "GemModifiers", InstanceGemsPoe2.GemSkillId(0)), i, new List<(Poe2DamageType, int)> { (Poe2DamageType.Physical, physical) }, t, true)!).Count();
    }

    [Fact]
    public void Lethal_Venom_poisons_faster_and_not_twice()
    {
        if (!Ready) return;
        (double Rate, double Second, double Seconds) Of(params int[] nodes)
        {
            var (s, t) = Enter(1, nodes);
            s.AilmentRandom = new Never();
            Poison(s, 0, t, 100_000);
            double rate = s.MonsterSpellDot(0), from = t;
            Poison(s, 0, t, 200_000);
            double second = s.MonsterSpellDot(0);
            while (s.MonsterSpellDot(0) > 0 && t < from + 20) t = Bench.Play(s, t, t + 0.05);
            return (rate, second, t - from);
        }
        var (plain, with) = (Of(), Of(22050));
        // "deal damage 30% faster": the rate up, the time down by it.
        Assert.Equal(1.3, with.Rate / plain.Rate, 0.001);
        Assert.Equal(1 / 1.3, with.Seconds / plain.Seconds, 0.1);
        Assert.Equal(2, plain.Second / plain.Rate, 0.001);   // the stronger poison takes the place
        Assert.Equal(1, with.Second / with.Rate, 0.001);
    }

    // The chances above 0 all fail but the certain ones.
    sealed class Never() : SteadyRandom(1)
    {
        public override double NextDouble() => 0.999;
        public override int Next(int b) => b - 1;
    }

    [Fact]
    public void Lethal_Venom_brings_half_the_poisons_back_for_sixteen_seconds()
    {
        if (!Ready) return;
        const int count = 60;
        (int Back, double Rate, int Later) After(params int[] nodes)
        {
            var (s, t) = Enter(count, nodes);
            for (int i = 0; i < count; i++) Poison(s, i, t, 100_000);
            double rate = s.MonsterSpellDot(0);
            t = Bench.Play(s, t, t + (nodes.Length == 0 ? 4.5 : 3.5));
            var back = Enumerable.Range(0, count).Where(i => s.MonsterSpellDot(i) > 0).ToList();
            foreach (int i in back) Assert.Equal(rate, s.MonsterSpellDot(i), 0.001);
            // Four seconds, 30 % faster: it ran out after 3.1 s; the Necrotic one lasts 16 s from there, and is not brought back itself.
            t = Bench.Play(s, t, t + 14);
            Assert.All(back, i => Assert.True(s.MonsterSpellDot(i) > 0));
            t = Bench.Play(s, t, t + 2);
            return (back.Count, rate, Enumerable.Range(0, count).Count(i => s.MonsterSpellDot(i) > 0));
        }
        Assert.Equal(0, After().Back);
        var with = After(22050);
        Assert.InRange(with.Back, 18, 42);
        Assert.Equal(0, with.Later);
    }

    // ---- Granted skills ----

    // An Assassin of a level with one of the nodes and monsters so many cells away, and the skill the node grants.
    static (InstanceSessionPoe2 Session, uint Skill) Granted(int node, string effect, int level, params (int Away, MonsterRarity Rarity)[] monsters)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [node, Poe2Passives.EncodeAscendancy(1)], level, monsters:
            [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(200 + m.Away, 200, 1_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = m.Rarity }))]);
        (s.CombatRules, s.StunBar, s.CombatRandom) = (true, true, new Random(1));
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        var skill = (uint?)WornStats.Call(s, "SocketedSkill", effect);
        Assert.NotNull(skill);
        return (s, skill.Value);
    }

    static int Stat(InstanceSessionPoe2 s, uint skill, string id) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "SkillStatBag", skill)!).GetValueOrDefault(id);

    static double Factor(InstanceSessionPoe2 s, double t) => (double)WornStats.Call(s, "MarkedImmobilisation", 0, t)!;

    [Theory]
    [InlineData(1, 1.25)]
    [InlineData(90, 1.35)]
    public void Assassins_Mark_builds_up_more_immobilisation(int level, double atLeast)
    {
        if (!Ready) return;
        var (s, skill) = Granted(20159, "AssassinsMarkPlayer", level, (10, MonsterRarity.Normal));
        Assert.Equal(1, Factor(s, 0.2));
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 210, 200), 0.2);
        Assert.Contains("AssassinsMarkPlayer", s.MonsterDebuffs(0, 1));
        Assert.Equal(1 + Stat(s, skill, "skill_buff_grants_enemy_immobilisation_buildup_+%") / 100.0, Factor(s, 1), 0.0001);
        if (level == 1) Assert.Equal(atLeast, Factor(s, 1), 0.0001); else Assert.InRange(Factor(s, 1), 1.3, atLeast + 0.05);
        Assert.Equal(1, Factor(s, 4.4));      // four seconds
    }

    [Fact]
    public void Assassins_Mark_lets_a_hit_immobilise_a_primed_enemy_and_is_consumed_for_critical_weakness()
    {
        if (!Ready) return;
        (double Weakness, bool Marked) After(bool mark)
        {
            var (s, skill) = Granted(20159, "AssassinsMarkPlayer", 1, (10, MonsterRarity.Normal));
            if (mark) s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 210, 200), 0.2);
            ((IEnumerable<byte[]>)WornStats.Call(s, "ActivateAssassinsMark", 0, 1.0)!).Count();
            return (s.MonsterCriticalWeakness(0, 1), s.MonsterDebuffs(0, 1).Count > 0);
        }
        Assert.Equal((0.0, false), After(false));
        Assert.Equal((12.5, false), After(true));     // ten, each a quarter stronger

        var bar = new InstanceSessionPoe2.Bar();
        Assert.False(bar.Add(40, 100, 0));
        Assert.True(bar.Add(1, 100, 0, StunPoe2.PrimedShare(MonsterRarity.Normal)));
        Assert.False(bar.Add(39, 100, 0));
        Assert.False(bar.Add(1, 100, 0, StunPoe2.PrimedShare(MonsterRarity.Normal)));
    }

    [Fact]
    public void Into_the_Shadows_hides_the_player_who_is_hit_and_dulls_who_is_near()
    {
        if (!Ready) return;
        var (s, _) = Granted(11312, "IntoTheShadowsPlayer", 90, (20, MonsterRarity.Unique), (300, MonsterRarity.Unique));
        IEnumerable<byte[]> Struck(double t) => (IEnumerable<byte[]>)WornStats.Call(s, "IntoTheShadows", t)!;
        Assert.Equal(120, s.DetectionRadiusOf(0, 0.9), 0.001);
        Assert.Empty(s.Shades(1));
        Struck(1).Count();
        Assert.Equal((200, 200), Assert.Single(s.Shades(1)).Cell);
        Assert.True(s.InStealth);
        Assert.Equal(15 * 1.3, s.DetectionRadiusOf(0, 1), 0.001);     // as if Blinded, on High Alert
        Assert.Equal(120, s.DetectionRadiusOf(1, 1), 0.001);
        Assert.Equal(120 * 1.3, s.DetectionRadiusOf(0, 5.1), 0.001);
        s.BreakStealth(2).Count();
        Struck(3).Count();
        Assert.False(s.InStealth);      // cooling down
        Struck(9.1).Count();
        Assert.True(s.InStealth);
    }

    [Fact]
    public void Bloodstalker_hides_for_eight_seconds_and_the_preys_death_heals()
    {
        if (!Ready) return;
        var (s, skill) = Granted(19530, "BloodstalkerPlayer", 90, (50, MonsterRarity.Normal), (55, MonsterRarity.Normal));
        double speed = s.Walk.Speed;
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 250, 200), 0.2);
        double t = 0.2;
        while (!s.InStealth && t < 2) s.Tick(t += 1 / 30.0);
        Assert.True(s.InStealth);
        Assert.InRange(t, 0.2, 0.9);
        Assert.InRange(s.Prey!.Value, 0, 1);
        Assert.Single(s.Shades(t));
        s.Tick(t += 0.05);
        Assert.Equal(1.1, s.Walk.Speed / speed, 0.001);

        int most = s.PlayerLife, life = most / 2;
        WornStats.Set(s, "_playerLife", life);
        ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", s.Prey!.Value, 10_000_000, t, 0, true, true, false, false)!).Count();
        s.Tick(t + 0.05);
        Assert.Null(s.Prey);
        Assert.InRange(s.PlayerLife - life, most * 15 / 100, most * 15 / 100 + 5);
    }

    // "Killing an enemy resets this Skill's Cooldown if it has no uses available and you are not in Stealth".
    [Theory]
    [InlineData("ShroudPlayer", false, true)]
    [InlineData("ShroudPlayer", true, false)]
    [InlineData("BloodstalkerPlayer", false, true)]
    [InlineData("BloodstalkerPlayer", true, false)]
    [InlineData("FrostBombPlayer", false, false)]        // a cooldown of 6 seconds, one use, and not the stat
    public void A_kill_outside_Stealth_gives_the_empty_skill_its_use_back(string effect, bool hidden, bool back)
    {
        if (!Ready) return;
        var s = SkillsWestWorldPoe2.Fight(effect, 20, [SkillsWestWorldPoe2.Still(300, 200), SkillsWestWorldPoe2.Still(320, 200)], CharacterClass.Shadow);
        s.CombatRules = true;
        uint skill = SkillsWestWorldPoe2.Slot();
        Assert.Equal(1, s.SkillUsesLeft(skill, 0.9));
        SkillsWestWorldPoe2.Use(s, 1, 2.5, 30);
        Assert.Equal(0, s.SkillUsesLeft(skill, 2.5));
        ((IEnumerable<byte[]>)WornStats.Call(s, "BreakStealth", 2.5)!).Count();
        if (hidden) ((IEnumerable<byte[]>)WornStats.Call(s, "EnterStealth", 2.5)!).Count();
        Assert.Equal(hidden, s.InStealth);
        ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", 1, 1_000_000_000, 2.5, 0, true, true, false, false)!).Count();
        Assert.Equal(0, s.MonsterLife(1));
        Assert.Equal(back ? 1 : 0, s.SkillUsesLeft(skill, 2.5));
    }

    [Theory]
    [InlineData("-all", 0)]
    [InlineData("", 1)]
    public void The_client_is_told_of_the_preys_death_only_with_the_switch(string untried, int messages)
    {
        if (!Ready) return;
        var (s, skill) = Granted(19530, "BloodstalkerPlayer", 90, (50, MonsterRarity.Normal), (55, MonsterRarity.Normal));
        s.Untried = InstanceSessionPoe2.UntriedFrom(untried);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 250, 200), 0.2);
        double t = 0.2;
        while (s.Prey is null && t < 2) s.Tick(t += 1 / 30.0);
        ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", s.Prey!.Value, 10_000_000, t, 0, true, true, false, false)!).Count();
        var told = s.Tick(t + 0.05).Select(Convert.ToHexString).Where(m => m.StartsWith("030E")).ToList();
        Assert.Equal(messages, told.Count);
        // The action (ActionTypes 54743), the skill, any sequence, no detached clone, one byte: 0.
        Assert.All(told, m => Assert.Matches("D5D7" + skill.ToString("X8") + "[0-9A-F]{4}" + "00" + "0001" + "00$", m));
    }

    // The Prey 30 cells away; three Deathtouched beyond the 50 units it is drawn from, and two past the skill's 100. All armoured and evasive.
    static (InstanceSessionPoe2 Session, uint Skill) Stalking(int level, int seed)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [19530, Poe2Passives.EncodeAscendancy(1)], level, monsters:
            [.. new[] { 30, 60, 70, 80, 110, 125 }.Select(x => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(200 + x, 200, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 1_000_000, 1_000_000) })]);
        (s.CombatRules, s.CombatRandom) = (true, new Random(1));
        s.DebuffRandom = new Random(seed);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 200_000;   // or the hand's own few points show
        s.Tick(0.1);
        var skill = (uint)WornStats.Call(s, "SocketedSkill", "BloodstalkerPlayer")!;
        ((IEnumerable<byte[]>)WornStats.Call(s, "Stalk", skill, 0.2, (ushort)7)!).Count();
        return (s, skill);
    }

    static double Kill(InstanceSessionPoe2 s, int i, double t)
    {
        ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", i, 1_000_000_000, t, 0, true, true, false, false)!).Count();
        for (int k = 0; k < 90; k++) s.Tick(t += 1 / 30.0);
        return t;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void The_preys_death_throws_a_dagger_that_chains_between_the_deathtouched(int level)
    {
        if (!Ready) return;
        var (s, _) = Stalking(level, 1);
        Assert.Equal(0, s.Prey);
        int gem = ((ValueTuple<Poe2Gems.Gem, int, byte>)WornStats.Call(s, "GemOf", (uint)WornStats.Call(s, "SocketedSkill", "BloodstalkerPlayer")!)!).Item2;
        double hit = 200_000 * (1 + PresetWorldPoe2.Gems.Triggered("BloodstalkerProjectilePlayer")!.At(gem)!.Combat!.Hits[0].Multiplier / 10_000.0);   // so much more
        if (level == 1) Assert.Equal(530_000, hit, 0.01); else Assert.True(hit > 1_500_000);
        Kill(s, 0, 0.3);
        // Each Deathtouched once, from the last of them on to the nearest other enemy, and no farther: that one is not Deathtouched.
        double[] lost = [.. Enumerable.Range(1, 5).Select(i => 100_000_000.0 - s.MonsterLife(i))];
        Assert.All(lost[..4], l => Assert.Equal(1, l / hit, 0.005));
        Assert.Equal(0, lost[4]);
    }

    [Fact]
    public void The_death_of_a_deathtouched_enemy_throws_no_dagger()
    {
        if (!Ready) return;
        var (s, _) = Stalking(90, 1);
        double t = Kill(s, 1, 0.3);
        Assert.Equal(0, s.Prey);
        Assert.All(new[] { 0, 2, 3, 4, 5 }, i => Assert.Equal(100_000_000, s.MonsterLife(i)));
        Assert.True(t < 8);
    }

    [Fact]
    public void The_prey_is_drawn_from_those_within_five_metres_first()
    {
        if (!Ready) return;
        Assert.All(Enumerable.Range(0, 20), seed => Assert.Equal(0, Stalking(90, seed).Session.Prey));
    }
}
