using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Disciple of Varashta's djinns and Corpse Beetles (InstanceSessionPoe2.Djinns.cs), each in play with the node and without it.</summary>
public class DjinnPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const int Navira = 32705, Kelari = 13289, Ruzhan = 34207, Fracturing = 10561, Well = 43426, Oasis = 45602, Deception = 23265, Judgement = 25653,
        Malediction = 36109, Gambit = 64591, Reckoning = 25683, Fury = 14131, Many = 100_000_000;
    const string Bubble = "CommandWaterDjinnBubblePlayer", Bomb = "CommandFireDjinnLivingBombPlayer", Knives = "CommandSandDjinnKnifeThrowPlayer",
        Burst = "CommandWaterDjinnGroundBurstPlayer", Recharge = "CommandWaterDjinnESRechargePlayer", MakeOasis = "CommandWaterDjinnOasisPlayer",
        Runes = "CommandFireDjinnFireRunesPlayer", Meteor = "CommandFireDjinnMeteorPlayer", Fusillade = "CommandFireDjinnMassFusillade",
        Teleport = "CommandSandDjinnExplosiveTeleportPlayer", Slam = "CommandSandDjinnHandSlamPlayer", Rush = "CommandCorpseBeetleExplodePlayer";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    sealed class Middle() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => 0.5;
    }

    static InstanceSessionPoe2 World(int level, int[] nodes, params (int X, int Y)[] monsters) => World(level, nodes, MonsterRarity.Normal, monsters);

    static InstanceSessionPoe2 World(int level, int[] nodes, MonsterRarity rarity, params (int X, int Y)[] monsters)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Sorceress, [Poe2Passives.EncodeAscendancy(3), .. nodes], level, monsters:
            [.. monsters.Select((m, k) => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
                new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents) { Rarity = k == 0 ? rarity : MonsterRarity.Normal }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) })]);
        (s.CombatRules, s.StunBar, s.GroundEffectsEnabled, s.CombatRandom, s.BonusSpirit) = (true, true, true, new Middle(), 2000);
        WornStats.Set(s, "_random", new Middle());
        s.BonusPlayerStats["minion_critical_strike_chance_+%"] = -1000;
        s.Arrange("mana", 0.01, "on");
        Play(s, 0.1, 1);
        foreach (var m in Minions(s)) Put(m, "FreeAt", 0.0);
        return s;
    }

    static object Of(object from, string name) => from.GetType().GetField(name, Any)?.GetValue(from) ?? from.GetType().GetProperty(name, Any)!.GetValue(from)!;
    static void Put(object to, string field, object value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static List<object> Minions(InstanceSessionPoe2 s) => [.. ((IList)WornStats.Get(s, "_minions")!).Cast<object>()];
    static object Minion(InstanceSessionPoe2 s, string variety) => Minions(s).Single(m => ((Poe2Monster)Of(m, "Monster")).VarietyId.EndsWith(variety, StringComparison.Ordinal));
    static IReadOnlyList<MinionCommand> Commands(object minion) => ((Poe2Monster)Of(minion, "Monster")).Kit!.Commands;
    static int Mid((int Min, int Max) d) => d.Min + (d.Max + 1 - d.Min) / 2;
    static double Units(double units) => InstanceSessionPoe2.AreaCells(units);

    static uint? Skill(InstanceSessionPoe2 s, string effect)
    {
        if ((uint?)WornStats.Call(s, "SocketedSkill", effect) is { } own) return own;
        foreach (object hand in (IEnumerable)WornStats.Call(s, "SecondSkills")!)
            if ((string)Of(Of(hand, "Rule"), "Effect") == effect) return (uint)Of(hand, "Id");
        return null;
    }

    static void Use(InstanceSessionPoe2 s, string effect, double at, int dx, int dy = 0)
    {
        var skill = Skill(s, effect);
        Assert.NotNull(skill);
        s.Handle(PresetWorldPoe2.UseAt(skill.Value, dx, dy), at);
        s.Handle(Release, at + 0.001);
    }

    static List<(double At, int Damage)> Play(InstanceSessionPoe2 s, double from, double to, int monster = 0)
    {
        var all = new List<(double, int)>();
        int Life() => monster < ((int[])WornStats.Get(s, "_monsterLife")!).Length ? s.MonsterLife(monster) : 0;
        for (double t = from; t < to; t += 0.01)
        {
            int before = Life();
            s.Tick(t);
            if (Life() != before) all.Add((t, before - Life()));
        }
        return all;
    }

    static int Stat(InstanceSessionPoe2 s, string id) => ((IReadOnlyDictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!).GetValueOrDefault(id);

    static int Hurt(InstanceSessionPoe2 s, int raw, double t)
    {
        int Pool() => (int)WornStats.Get(s, "_playerLife")! + (int)WornStats.Get(s, "_playerEnergyShield")!;
        int before = Pool();
        ((IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(raw, raw, 1000, 7, 21391, 26777), t, 0, false)!).Count();
        return before - Pool();
    }

    [Theory]
    [InlineData(Navira, "WaterDjinn", Bubble)]
    [InlineData(Ruzhan, "FireDjinn", Bomb)]
    [InlineData(Kelari, "SandDjinn", Knives)]
    public void A_Barya_summons_its_djinn_whom_nothing_hurts(int node, string variety, string command)
    {
        if (!Ready) return;
        Assert.Empty(Minions(World(20, [], (215, 200))));
        var s = World(20, [node], (215, 200));
        var djinn = Minion(s, variety);
        Assert.NotNull(Skill(s, command));
        int life = (int)Of(djinn, "Life");
        ((IEnumerable<byte[]>)WornStats.Call(s, "HurtMinion", djinn, 1_000_000, 1.0)!).Count();
        Assert.Equal(life, (int)Of(djinn, "Life"));
        Assert.True((bool)Of(djinn, "Untargetable"));
        Assert.Empty(Play(s, 1, 4));     // it does nothing by itself
    }

    // "when you use a Command Skill": a Djinn's counts as a skeleton's does; one that is held counts once.
    [Theory]
    [InlineData(Navira, Bubble)]
    [InlineData(Fracturing, Burst)]
    [InlineData(Judgement, Slam)]
    public void A_djinns_command_is_a_used_command(int node, string command)
    {
        if (!Ready) return;
        foreach (int chance in new[] { 0, 100 })
        {
            var s = World(20, [Navira, Kelari, node], (215, 200));
            s.BonusPlayerStats["surpassing_chance_%_to_gain_1_puppeteer_stack_on_using_command_skill"] = chance;
            s.BonusPlayerStats["chance_%_to_gain_archon_of_undeath_on_using_command_skill"] = chance;
            Use(s, command, 1, 15);
            Play(s, 1.05, 3);
            Assert.Equal(chance / 100, s.PuppetStacks(3));
            Assert.Equal(chance > 0, s.BuffsOn(InstanceSessionPoe2.DefaultPlayerId).Contains("archon_undeath"));
        }
    }

    [Theory]
    [InlineData(Fracturing, Burst)]
    [InlineData(Well, Recharge)]
    [InlineData(Oasis, MakeOasis)]
    [InlineData(Gambit, Runes)]
    [InlineData(Reckoning, Meteor)]
    [InlineData(Fury, Fusillade)]
    [InlineData(Deception, Teleport)]
    [InlineData(Judgement, Slam)]
    public void The_other_nodes_each_grant_a_command(int node, string command)
    {
        if (!Ready) return;
        Assert.Null(Skill(World(20, []), command));
        Assert.NotNull(Skill(World(20, [node]), command));
    }

    // ---- Navira ----

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Naviras_bubble_absorbs_seventy_percent_from_outside_up_to_its_life(int level)
    {
        if (!Ready) return;
        var s = World(level, [Navira], (260, 200), (205, 200));
        int mana = (int)WornStats.Get(s, "_maximumMana")!;
        int rate = Stat(s, "mana_regeneration_rate_+%");
        Use(s, Bubble, 1, 0);
        double t = 1;
        while (s.BubbleLife(t) is null && t < 5) { Play(s, t, t + 0.05); t += 0.05; }
        Assert.Equal((int)Math.Floor(mana * 0.6), s.BubbleLife(t));
        Assert.InRange(Stat(s, "mana_regeneration_rate_+%") - rate, 10, 127);
        if (level == 1) Assert.Equal(10, Stat(s, "mana_regeneration_rate_+%") - rate);
        Play(s, t, t + 4.1);
        t += 4.1;
        Assert.Equal(rate, Stat(s, "mana_regeneration_rate_+%"));   // for 4 seconds
        Assert.Equal(3, Hurt(s, 10, t));
        int left = s.BubbleLife(t)!.Value;
        Assert.Equal((int)Math.Floor(mana * 0.6) - 7, left);
        WornStats.Set(s, "_playerLife", 1_000_000);
        Assert.Equal(10_000 - left, Hurt(s, 10_000, t));
        Assert.Null(s.BubbleLife(t));
        // Destroyed by damage: Chilled Ground, radius 20 for 6 seconds.
        var ground = Assert.Single(s.GroundEffectsNow, g => g.Type == "ChilledGround");
        Assert.Equal(Units(20), ground.RadiusCells, 0.01);
        Assert.Equal(t + 6, ground.Ends, 0.01);
    }

    [Fact]
    public void Naviras_bubble_leaves_what_an_enemy_inside_deals()
    {
        if (!Ready) return;
        var s = World(20, [Navira], (205, 200));
        Use(s, Bubble, 1, 0);
        Play(s, 1, 4);
        Assert.NotNull(s.BubbleLife(4));
        Assert.Equal(10, Hurt(s, 10, 4));
    }

    static void Chill(InstanceSessionPoe2 s, int x, double t) =>
        s.LayGround(new GroundSpecPoe2("ChilledGround", 0, (x, 200), 6, 60, Hostile: false, Dot: [], Key: $"test:{x}"), t);

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Naviras_Fracturing_breaks_the_chilled_ground_under_enemies(int level)
    {
        if (!Ready) return;
        var s = World(level, [Navira, Fracturing], (220, 200));
        var burst = Commands(Minion(s, "WaterDjinn"))[1];
        Chill(s, 220, 1);
        Chill(s, 190, 1);
        Use(s, Burst, 1, 20);
        var hits = Play(s, 1, 4);
        Assert.Equal(Mid(burst.Damage), Assert.Single(hits).Damage);
        Assert.Equal((190.0, 200.0), Assert.Single(s.GroundEffectsNow).Centre);    // the one without an enemy stays
        Assert.Equal(200, burst.At("active_skill_hit_damage_freeze_multiplier_+%_final"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Naviras_Well_starts_the_recharge_at_once_and_hastens_it(int level)
    {
        if (!Ready) return;
        var s = World(level, [Navira, Well]);
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        Assert.True(s.Arrange("wear", 1, PresetWorldPoe2.Items.Values.Where(i => i.ClassName == "Body Armour" && i.Armour is { EnergyShield: > 0, Armour: 0, Evasion: 0 })
            .MaxBy(i => i.Armour!.EnergyShield)!.Id).Result.Ok);
        WornStats.Set(s, "_playerEnergyShield", WornStats.Get(s, "_maximumEnergyShield")!);
        Assert.InRange((int)WornStats.Get(s, "_maximumEnergyShield")!, 1, 100_000);
        Use(s, Recharge, 1, 0);
        Play(s, 1, 4);
        Assert.Equal(0, s.DjinnUses(Recharge, 4));     // nothing missing: it cannot be used
        WornStats.Set(s, "_playerEnergyShield", 0);
        WornStats.Set(s, "_lastHitAt", 4.0);
        int rate = Stat(s, "energy_shield_recharge_rate_+%");
        Use(s, Recharge, 4, 0);
        double t = 4;
        while (Stat(s, "energy_shield_recharge_rate_+%") == rate && t < 8) { Play(s, t, t + 0.05); t += 0.05; }
        int more = Commands(Minion(s, "WaterDjinn"))[2].At("djinn_granted_energy_shield_recharge_rate_+%");
        Assert.InRange(more, 10, 109);
        Assert.Equal(more, Stat(s, "energy_shield_recharge_rate_+%") - rate);
        Play(s, t, t + 0.3);
        Assert.True((int)WornStats.Get(s, "_playerEnergyShield")! > 0);     // the hit at 4 would have held it back for longer
        Play(s, t + 0.3, t + 6.1);
        Assert.Equal(rate, Stat(s, "energy_shield_recharge_rate_+%"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Naviras_Oasis_recoups_damage(int level)
    {
        if (!Ready) return;
        var s = World(level, [Navira, Oasis]);
        var skill = Commands(Minion(s, "WaterDjinn"))[3];
        Chill(s, 200, 1);
        Use(s, MakeOasis, 1, 0);
        Play(s, 1, 4);
        var ground = Assert.Single(s.GroundEffectsNow);
        Assert.Equal("Oasis", ground.Type);
        Assert.InRange(ground.Ends, 16, 19);
        int life = skill.At("oasis_damage_recouped_as_life_%"), mana = skill.At("oasis_damage_recouped_as_mana_%");
        if (level == 1) Assert.Equal((31, 20), (life, mana));
        Assert.InRange(life, 30, 80);
        Assert.InRange(mana, 20, 50);
        Assert.Equal(life, Stat(s, "damage_taken_goes_to_life_over_4_seconds_%"));
        Assert.Equal(mana, Stat(s, "damage_taken_goes_to_mana_%"));
        Play(s, 4, ground.Ends + 0.1);
        Assert.Equal(0, Stat(s, "damage_taken_goes_to_life_over_4_seconds_%"));
    }

    // "Plants in the area become Overgrown": the fissure of an Entangle cast over the ground that Navira turned.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Naviras_Oasis_overgrows_plants(bool node)
    {
        if (!Ready) return;
        var entangle = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EntanglePlayer");
        var s = PresetWorldPoe2.WithTree(CharacterClass.Sorceress, [Poe2Passives.EncodeAscendancy(3), Navira, .. node ? new[] { Oasis } : []], 90, [new SavedGem(entangle.Hash, 1, 0)]);
        (s.CombatRules, s.GroundEffectsEnabled, s.BonusSpirit) = (true, true, 2000);
        s.Arrange("mana", 0.01, "on");
        Play(s, 0.1, 1);
        foreach (var m in Minions(s)) Put(m, "FreeAt", 0.0);
        Chill(s, 200, 1);
        if (node) Use(s, MakeOasis, 1, 0);
        else Assert.Null(Skill(s, MakeOasis));
        Play(s, 1, 4);
        Assert.Equal(node ? "Oasis" : "ChilledGround", Assert.Single(s.GroundEffectsNow).Type);
        Use(s, "EntanglePlayer", 4, 20);
        Play(s, 4.01, 6.5);
        var pieces = Assert.Single(s.VineFissures);
        Assert.Equal(node, pieces[0].Overgrown);
        Assert.False(pieces[^1].Overgrown);      // beyond the ground's edge
    }

    // ---- Ruzhan ----

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Ruzhans_brand_explodes_after_three_seconds_three_at_most(int level)
    {
        if (!Ready) return;
        var s = World(level, [Ruzhan], (220, 200));
        var brand = Commands(Minion(s, "FireDjinn"))[0];
        for (int k = 0; k < 4; k++)
        {
            Use(s, Bomb, 1 + k * 0.65, 20);
            Play(s, 1 + k * 0.65, 1 + (k + 1) * 0.65);
        }
        Assert.Equal([0, 0, 0], s.Branded);
        s.AilmentRandom = new Middle();
        var hits = Play(s, 3.6, 8).Where(h => h.Damage >= brand.Damage.Min).ToList();
        Assert.Equal(3, hits.Count);
        Assert.Equal(Mid(brand.Damage), hits[0].Damage);
        Assert.Empty(s.Branded);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Ruzhans_Reckoning_strikes_on_arrival_and_with_its_wave(int level)
    {
        if (!Ready) return;
        var s = World(level, [Ruzhan, Reckoning], (220, 200), (220, 226));
        var meteor = Commands(Minion(s, "FireDjinn"))[2];
        s.AilmentRandom = new Middle();
        Use(s, Meteor, 1, 20);
        double lands = 1;
        while (s.MonsterLife(0) == Many && lands < 5) { s.Tick(lands); lands += 0.01; }
        Assert.Equal((220, 200), Cell(s, "FireDjinn", lands));
        var hits = Play(s, lands, 5, monster: 1);     // out of the arrival's 15, inside the wave's 40
        Assert.Equal(Mid(meteor.DamageOf(1)), hits[0].Damage);
        Assert.InRange(hits[0].At, 3, 5);
        int near = Many - s.MonsterLife(0);
        Assert.True(near >= Mid(meteor.Damage) + Mid(meteor.DamageOf(1)), $"{near}");
    }

    static (int X, int Y) Cell(InstanceSessionPoe2 s, string variety, double t) =>
        ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [Minion(s, variety), t])!;

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Ruzhans_Gambit_lays_eight_runes_that_erupt_under_an_enemy(int level)
    {
        if (!Ready) return;
        var s = World(level, [Ruzhan, Gambit], (20, 20));
        var runes = Commands(Minion(s, "FireDjinn"))[1];
        Use(s, Runes, 1, 40);
        double t = 1;
        while (s.FireRunes.Count == 0 && t < 4) { Play(s, t, t + 0.05); t += 0.05; }
        Assert.Equal(8, s.FireRunes.Count);
        var rune = s.FireRunes[0];     // they lie the same way every time here
        // As the client rolls them, which takes the area's 50 as cells (0x141f60ec0; DjinnLooksPoe2Tests).
        Assert.All(s.FireRunes, r => Assert.True(Math.Sqrt(Math.Pow(r.X - 240, 2) + Math.Pow(r.Y - 200, 2)) <= 51));
        // Six seconds from its arming, and the farthest comes half a second after the first.
        Play(s, t, t + 6);
        Assert.Equal(8, s.FireRunes.Count);
        Play(s, t + 6, t + 6.1 + 0.5 + InstanceSessionPoe2.RuneArmingSeconds);
        Assert.Empty(s.FireRunes);

        // With an enemy on one: a tornado of 4 seconds that hits at its rate.
        var (with, at) = (World(level, [Ruzhan, Gambit], rune), 1.0);
        with.AilmentRandom = new Middle();
        WornStats.Call(with, "SpellFreeze", 0, 100.0);     // it stays where it is
        Use(with, Runes, 1, 40);
        while (with.FireRunes.Count == 0 && at < 4) { Play(with, at, at + 0.01); at += 0.01; }
        int before = with.MonsterLife(0);
        Play(with, at, at + 5);
        double rate = runes.At("fire_djinn_flame_rune_tick_rate_ms", 2) / 1000.0;
        int blows = (int)Math.Ceiling(4 / rate - 1e-9);
        Assert.InRange(rate, 0.51, 0.7);
        Assert.InRange(before - with.MonsterLife(0), blows * Mid(runes.DamageOf(2)), int.MaxValue);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Ruzhans_Fury_fires_two_volleys_of_ten(int level)
    {
        if (!Ready) return;
        // A wall of enemies: every ember meets one.
        var s = World(level, [Ruzhan, Fury], [.. Enumerable.Range(0, 60).Select(k => (212, 110 + 3 * k))]);
        var fusillade = Commands(Minion(s, "FireDjinn"))[3];
        s.AilmentRandom = new Middle();
        Use(s, Fusillade, 1, 12);
        Play(s, 1, 6);
        int each = Mid(fusillade.Damage);
        double all = Enumerable.Range(0, 60).Sum(i => (double)(Many - s.MonsterLife(i)));
        Assert.True(all >= 20 * each, $"{all} of {20 * each}");
        Assert.Equal(20, fusillade.At("base_number_of_projectiles"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Ruzhan_strikes_after_a_damaging_skill_and_exposes(int level)
    {
        if (!Ready) return;
        double Fight(params int[] nodes)
        {
            var s = World(level, nodes, (206, 200));
            WornStats.Set(s, "_playerMana", 1000);
            uint strike = ((PlayerObjectPoe2)WornStats.Get(s, "_player")!).Skills!.First(k => AttackPoe2.Of(k) is not null).Id;
            s.Handle(PresetWorldPoe2.UseOn(strike, s.MonsterId(0), 206, 200), 1);
            s.Handle(Release, 1.01);
            Play(s, 1, 3);
            Assert.Equal(nodes.Length > 0, s.MonsterExposure(0, Poe2DamageType.Fire, 2.5) != 0);
            return Many - s.MonsterLife(0);
        }
        double plain = Fight(), with = Fight(Ruzhan);
        Assert.True(with > plain, $"{with} > {plain}");
    }

    [Fact]
    public void Ruzhans_slash_goes_round_him_and_strikes_all_near_the_target()
    {
        if (!Ready) return;
        // His clip's damage pattern: a whole turn of 280 units, 25.7 cells.
        if (!File.Exists(PresetWorldPoe2.Table("animation-clips.json"))) return;
        var s = World(90, [Ruzhan], (206, 200), (214, 208), (206, 220), (206, 250));
        s.AnimationClips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        uint strike = ((PlayerObjectPoe2)WornStats.Get(s, "_player")!).Skills!.First(k => AttackPoe2.Of(k) is not null).Id;
        s.Handle(PresetWorldPoe2.UseOn(strike, s.MonsterId(0), 206, 200), 1);
        s.Handle(Release, 1.01);
        Play(s, 1, 3);
        bool[] burnt = [.. Enumerable.Range(0, 4).Select(i => s.MonsterExposure(i, Poe2DamageType.Fire, 2.5) != 0)];
        Assert.Equal([true, true, true, false], burnt);
        Assert.Equal([true, true, true, false], Enumerable.Range(0, 4).Select(i => s.MonsterLife(i) < Many));
    }

    // ---- Kelari ----

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Kelaris_blast_hits_harder_while_a_clone_stands(int level)
    {
        if (!Ready) return;
        var s = World(level, [Kelari, Deception], (220, 200));
        var blast = Commands(Minion(s, "SandDjinn"))[1];
        s.CombatRandom = new Middle();
        Assert.Equal(3, s.DjinnUses(Teleport, 1));
        Use(s, Teleport, 1, 20);
        Assert.Equal(Mid(blast.Damage), Assert.Single(Play(s, 1, 2.4)).Damage);
        Assert.Equal(1, s.KelariClones(2.4));
        Use(s, Teleport, 2.4, 20);
        var hits = Play(s, 2.4, 4.8);
        Assert.Equal(2, hits.Count);
        Assert.Equal(Mid(blast.Damage) * 1.5, hits[0].Damage, 1.0);
        Assert.Equal(Mid(blast.DamageOf(1)), hits[1].Damage);
        Assert.Equal(1, s.DjinnUses(Teleport, 4.8));
        Assert.Equal(1 + 2 + 1 + 1, Weakness(s, 4.8));     // the gem's own each hit, the clone's 2 more
    }

    static int Weakness(InstanceSessionPoe2 s, double t) =>
        ((IDictionary)WornStats.Get(s, "_criticalWeakness")!)[0] is List<double> ends ? ends.Count(e => e > t) : 0;

    [Theory]
    [InlineData(1, 0.05, 1)]
    [InlineData(1, 5, 4)]
    [InlineData(90, 5, 4)]
    public void Kelaris_blades_grow_with_the_channel(int level, double seconds, int stages)
    {
        if (!Ready) return;
        var s = World(level, [Kelari, Judgement], (220, 200));
        var slam = Commands(Minion(s, "SandDjinn"))[2];
        s.Handle(PresetWorldPoe2.UseAt(Skill(s, Slam)!.Value, 20, 0), 1);
        Assert.Empty(Play(s, 1, 1 + seconds));
        Assert.Equal(stages, s.KelariBlades(1 + seconds));
        s.Handle(Release, 1 + seconds);
        Assert.Equal(Mid(slam.Damage) * (1 + (stages - 1) * 1.25), Many - s.MonsterLife(0), 1.0);
        Assert.Equal(5, Weakness(s, 1.1 + seconds));       // 4 and the gem's own
        Assert.Equal(0, s.KelariBlades(1.1 + seconds));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void Kelaris_knives_erupt_and_maim(int level)
    {
        if (!Ready) return;
        var s = World(level, [Kelari], (220, 200));
        var knives = Commands(Minion(s, "SandDjinn"))[0];
        WornStats.Set(s, "_random", new Near());
        Use(s, Knives, 1, 20);
        Play(s, 1, 3);
        // Every knife lands on the enemy: 12 hits and 12 eruptions.
        Assert.Equal(12 * (knives.Damage.Min + knives.DamageOf(1).Min), Many - s.MonsterLife(0));
        Assert.True((bool)WornStats.Call(s, "Maimed", 0, 2.5)!);
        Assert.Equal(1, s.DjinnUses(Knives, 3));
    }

    sealed class Near() : SteadyRandom(0)
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0;
    }

    [Theory]
    [InlineData(1, 1.5, 4)]
    [InlineData(90, 0.9, 8)]
    public void Corpse_Beetles_come_from_corpses_and_explode(int level, double every, int most)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Dead(params int[] nodes)
        {
            var s = World(level, nodes, MonsterRarity.Unique, [(230, 200), .. Enumerable.Range(0, 20).Select(k => (200 + k % 5, 204 + k / 5))]);
            var life = (int[])WornStats.Get(s, "_monsterLife")!;
            for (int i = 1; i <= 20; i++) life[i] = 0;
            return s;
        }
        var plain = Dead();
        Play(plain, 1, 10);
        Assert.Empty(Minions(plain));
        var with = Dead(Malediction);
        int Beetles() => Minions(with).Count;
        double first = 0, second = 0;
        for (double t = 1; t < 25; t += 0.01)
        {
            with.Tick(t);
            if (Beetles() == 1 && first == 0) first = t;
            if (Beetles() == 2 && second == 0) second = t;
        }
        Assert.InRange(second - first, 0.3, every + 0.05);
        if (level == 1) Assert.Equal(every, second - first, 0.05);
        Assert.InRange(Beetles(), most, 12);
        if (level == 1) Assert.Equal(most, Beetles());
        int count = Beetles(), each = Mid(Commands(Minions(with)[0])[0].Damage);
        Use(with, Rush, 25, 30);
        Play(with, 25, 30);
        Assert.Equal(count * each * 1.4, Many - with.MonsterLife(0), (double)count);     // 40 % more against a unique
        Assert.Equal(Math.Min(count, 20), Weakness(with, 27) > 0 ? Weakness(with, 27) : count, 12.0);
    }

}
