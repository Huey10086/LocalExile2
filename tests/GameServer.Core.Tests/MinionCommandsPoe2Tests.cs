using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The skeleton gems' Command skills (InstanceSessionPoe2.MinionCommands.cs), against the minions' rows in monster-skills.json.</summary>
public class MinionCommandsPoe2Tests
{
    const int Big = 100_000_000;
    static readonly byte[] Release = Convert.FromHexString("01AC00");
    const double Cells = 1;     // to a unit of radius
    static readonly uint Command = InstanceGemsPoe2.FurtherSkillId(0);
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<Poe2MonsterSkills> Table = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));

    static InstanceSessionPoe2 World(string effect, int level, string[] others, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, [], others);
        (s.BonusSpirit, s.CombatRules, s.GroundEffectsEnabled, s.CombatRandom) = (2000, true, true, new ItemWorldPoe2.Always(0.9999));
        s.Arrange("mana", 0.01, "off");
        Run(s, 0.1, 4);
        return s;
    }

    static object Of(object from, string field) => from.GetType().GetField(field, Any)!.GetValue(from)!;
    static void Put(object to, string field, object value) => to.GetType().GetField(field, Any)!.SetValue(to, value);
    static List<object> Minions(InstanceSessionPoe2 s, string kind = "") =>
        [.. ((IList)Of(s, "_minions")).Cast<object>().Where(m => ((Poe2Monster)Of(m, "Monster")).VarietyId.Contains(kind))];
    static (int X, int Y) At(InstanceSessionPoe2 s, object minion, double t) => ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", Any)!.Invoke(s, [minion, t])!;
    static uint Id(object minion) => (uint)Of(minion, "Id");

    static void Life(object minion, int maximum, int life)
    {
        var m = (Poe2Monster)Of(minion, "Monster");
        Put(minion, "Monster", m with { Object = m.Object with { Life = (uint)maximum } });
        Put(minion, "Life", life);
    }

    // No minion attacks by itself, nor lands the swing it has begun.
    static void Still(InstanceSessionPoe2 s)
    {
        foreach (var m in Minions(s)) { Put(m, "FreeAt", 100.0); m.GetType().GetField("Hit", Any)!.SetValue(m, null); }
    }

    static Poe2MonsterSkills.Skill Row(string id) => Table.Value.Find("Metadata/Monsters/Skeletons/PlayerSummoned/" + id switch
    {
        "ShatteringRoarSkeletalBruteMinion" => "SkeletonBrutePlayerSummoned_", "IceArmourSkeletonMageMinion" => "SkeletonFrostMagePlayerSummoned",
        "DeathStormSkeletonStormMageMinion" => "SkeletonStormMagePlayerSummoned_", _ => "SkeletonArsonistPlayerSummoned",
    })!.Skills.First(s => s.Id == id);

    static (int Min, int Max) Hit(string id, int gemLevel) => Poe2MonsterSkills.SpellHit(Row(id).Spell!, 0, 2 * gemLevel, scale: 1);

    // The Command, aimed at an object; the world runs on until then. No minion lands a swing of its own, which follows a Command at once.
    static void Order(InstanceSessionPoe2 s, double at, double until, uint target, (int X, int Y) cell)
    {
        s.Handle(PresetWorldPoe2.UseOn(Command, target, cell.X, cell.Y), at);
        s.Handle(Release, at + 0.05);
        for (double t = at + 0.05; t < until; t += 1 / 30.0)
        {
            foreach (var m in Minions(s)) m.GetType().GetField("Hit", Any)!.SetValue(m, null);
            Run(s, t, Math.Min(until, t + 1 / 30.0));
        }
    }

    static int Lost(InstanceSessionPoe2 s, int i) => Big - s.MonsterLife(i);

    [Theory]
    [InlineData("SummonSkeletalReaversPlayer", 1, 8)]
    [InlineData("SummonSkeletalReaversPlayer", 20, 83)]
    [InlineData("SummonSkeletalBrutesPlayer", 20, 83)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 20, 173)]
    [InlineData("SummonSkeletalStormMagesPlayer", 20, 155)]
    [InlineData("SummonSkeletalArsonistsPlayer", 20, 93)]
    [InlineData("SummonSkeletalSnipersPlayer", 1, 8)]
    public void The_gem_gives_a_command_that_costs_mana_and_takes_a_ready_minion(string effect, int level, int mana)
    {
        if (!Ready) return;
        var s = World(effect, level, []);
        Put(s, "_maximumMana", 1000);
        Put(s, "_playerMana", 1000);
        var by = Minions(s)[0];
        double Next() => (double)Of(by, "CommandAt");
        Assert.Equal(0, Next());
        s.Handle(PresetWorldPoe2.UseOn(Command, Id(by), 203, 200), 4);
        Assert.Equal(1000 - mana, s.PlayerMana);
        s.Handle(Release, 4.05);
        Run(s, 4.05, 6.4);
        double first = Next();
        double cooldown = ((Poe2Monster)Of(by, "Monster")).Kit!.Command!.CooldownSeconds;
        Assert.InRange(first, 4 + cooldown, 6.4 + cooldown);
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseOn(Command, Id(by), 203, 200), 6.4);   // the only one is not ready: refused, and free
        Assert.True(s.PlayerMana >= before);
        Assert.Equal(first, Next());
    }

    // The client marks the minion that obeys by its entry in the deployed list and its own skill (CommandMinion's 0x141775ee0), after its action began.
    [Theory]
    [InlineData("SummonSkeletalSnipersPlayer", true)]
    [InlineData("SummonSkeletalFrostMagesPlayer", true)]
    [InlineData("SummonSkeletalReaversPlayer", true)]
    [InlineData("SummonSkeletalSnipersPlayer", false)]
    public void The_client_is_told_which_minion_obeys(string effect, bool ready)
    {
        if (!Ready) return;
        var s = World(effect, 1, []);
        var by = Minions(s)[0];
        if (!ready) Put(by, "CommandAt", 100.0);
        var sent = s.Handle(PresetWorldPoe2.UseOn(Command, Id(by), 203, 200), 4).ToList();
        sent.AddRange(s.Handle(Release, 4.05));
        for (double t = 4.05; t < 6.4; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        bool Is(byte[] m, ushort id) => (m[0] << 8 | m[1]) == id;
        var told = sent.FindAll(m => Is(m, InstanceSkillsPoe2.ActionDataId));
        if (!ready) { Assert.Empty(told); return; }
        uint skill = ((Poe2Monster)Of(by, "Monster")).Kit!.Command!.SkillId;
        var entries = ((IEnumerable)SkillsEastWorldPoe2.Field(s, "_deployed")!).Cast<KeyValuePair<uint, (uint SkillId, uint ObjectId, bool Waiting, ushort Action, int Type)>>();
        byte[] data = InstanceSkillsPoe2.CommandData(entries.Single(e => e.Value.ObjectId == Id(by)).Key, skill);
        Assert.Equal(data, Assert.Single(told)[^data.Length..]);
        Assert.Equal(new byte[] { 57251 >> 8, 57251 & 0xff }, told[0][13..15]);
        byte[] begins = InstanceSkillsPoe2.ActionStarted(Id(by), 0, 0, 0, 0, skill, 0, null, 0)[..6];
        Assert.InRange(sent.FindIndex(m => m.AsSpan(0, 6).SequenceEqual(begins)), 0, sent.IndexOf(told[0]) - 1);
    }

    // "reducing damage taken from Hits" by 40 %, "causing damage to enemies that Hit them", for 4 seconds within 40 units.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_armour_shields_minions_and_strikes_back(int level)
    {
        if (!Ready) return;
        (int Taken, int Back) Struck(bool order, double when, bool evades = false)
        {
            var attacker = SkillsWestWorldPoe2.Still(300, 300, Big, level: 1);
            if (evades) attacker = attacker with { LevelStats = new(60, 1000, 0, 0, 300, 0, 0) };   // with an accuracy its hits can be evaded
            var s = World("SummonSkeletalFrostMagesPlayer", level, ["SummonSkeletalWarriorsPlayer"], attacker);
            var ally = Minions(s, "Warrior")[0];
            Life(ally, 1_000_000, 1_000_000);
            if (order) Order(s, 4, when, Id(ally), At(s, ally, 4));
            else Run(s, 4, when);
            Put(((IList)Of(s, "_monsterStates"))[0]!, "SwingFrom", At(s, ally, when));
            var hit = new Poe2Monsters.Attack(1000, 1000, 1000, 2, 0, 0);
            foreach (var _ in (IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("MonsterHitMinion", Any)!.Invoke(s, [0, hit, Id(ally), when])!) { }
            return (1_000_000 - (int)Of(ally, "Life"), Lost(s, 0));
        }
        // What the Warrior's own armour leaves of a physical hit: armour / (armour + 10 x damage).
        var warrior = (Poe2Monster)Of(Minions(World("SummonSkeletalFrostMagesPlayer", level, ["SummonSkeletalWarriorsPlayer"], SkillsWestWorldPoe2.Still(300, 300, Big, level: 1)), "Warrior")[0], "Monster");
        double armour = Poe2Monsters.Armour(warrior.Variety!.ArmourRatio!.Value, warrior.LevelStats!.Level);
        Assert.True(armour > 0);
        int Left(int damage) => (int)Math.Round(damage * (1 - armour / (armour + 10.0 * damage)), MidpointRounding.AwayFromZero);
        var (min, max) = Hit("IceArmourSkeletonMageMinion", level);
        Assert.Equal((Left(1000), 0), Struck(false, 7));
        var iced = Struck(true, 7);
        Assert.Equal(Left(600), iced.Taken);
        Assert.InRange(iced.Back, min, max);
        Assert.Equal((Left(1000), 0), Struck(true, 11.5));
        Assert.Equal((0, 0), Struck(true, 7, evades: true));      // a hit it evades is no hit to strike back at
    }

    // "Lightning bolts strike all fallen Skeletons in the area, creating Shocked Ground around them."
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Death_storm_strikes_at_every_fallen_skeleton(int level)
    {
        if (!Ready) return;
        foreach (int fallen in new[] { 0, 1, 2 })
        {
            var s = World("SummonSkeletalStormMagesPlayer", level, ["SummonSkeletalWarriorsPlayer"], SkillsWestWorldPoe2.Still(203, 203, Big, level: 1), SkillsWestWorldPoe2.Still(260, 260, Big, level: 1));
            Still(s);
            foreach (var m in Minions(s, "Warrior").Take(fallen)) Put(m, "Life", 0);
            int before = Lost(s, 0);
            Order(s, 4, 7.9, s.MonsterId(0), s.MonsterCell(0, 4));       // casts of 2 seconds each
            var (min, max) = Hit("DeathStormSkeletonStormMageMinion", level);
            Assert.InRange(Lost(s, 0) - before, fallen * min, fallen * max);
            Assert.Equal(0, Lost(s, 1));
            Assert.Equal(fallen, ((IEnumerable)Of(s, "_grounds")).Cast<object>().Count());
        }
    }

    // "Intimidating nearby enemies and Consuming Freeze on enemies and allies to deal damage in an Area around them."
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Shattering_roar_intimidates_and_bursts_the_frozen(int level)
    {
        if (!Ready) return;
        foreach (bool frozen in new[] { false, true })
            foreach (bool iced in new[] { false, true })
            {
                var s = World("SummonSkeletalBrutesPlayer", level, ["SummonSkeletalWarriorsPlayer"], SkillsWestWorldPoe2.Still(210, 200, Big, level: 1));
                Still(s);
                if (frozen) s.FreezeMonster(0, 20);
                if (iced) Put(Minions(s, "Warrior")[0], "IceUntil", 20.0);
                int before = Lost(s, 0);
                Order(s, 4, 6.5, s.MonsterId(0), s.MonsterCell(0, 4));
                int bursts = (frozen ? 1 : 0) + (iced ? 1 : 0);
                var (min, max) = Hit("ShatteringRoarSkeletalBruteMinion", level);
                Assert.InRange(Lost(s, 0) - before, bursts * min, (int)(bursts * max * 1.1) + 1);   // it is Intimidated by then: 10 % more
                Assert.True((bool)typeof(InstanceSessionPoe2).GetMethod("MonsterIntimidated", Any)!.Invoke(s, [0, 6.5])!);
                Assert.False(s.IsMonsterFrozen(0, 6.5));
            }
    }

    [Fact]
    public void Shattering_roar_leaves_a_boss_that_is_away_alone()
    {
        if (!Ready) return;
        var s = World("SummonSkeletalBrutesPlayer", 20, [], SkillsWestWorldPoe2.Still(210, 200, Big, level: 1));
        s.OverrideBoss("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", new() { Immobile = true, Phases = [new("one") { Moves = [] }] });
        SkillsEastWorldPoe2.Call(s, "ArriveBosses");
        Still(s);
        s.FreezeMonster(0, 20);
        s.MakeUntargetable(0, 6, 4);
        int before = Lost(s, 0);
        Order(s, 4, 6.5, s.MonsterId(0), s.MonsterCell(0, 4));
        Assert.Equal((before, false, true), (Lost(s, 0), s.MonsterIntimidated(0, 6.5), s.IsMonsterFrozen(0, 6.5)));
        Assert.Contains(Minions(s), m => (double)Of(m, "CommandAt") > 4);           // one of them did obey
    }

    // "Can target Minions with {0} Life or less"; 300 % of its attack and 8 % of the minion's maximum life, within 24 units.
    [Theory]
    [InlineData(1, 29)]
    [InlineData(20, 1379)]
    public void Explosive_demise_detonates_a_weak_minion(int level, int threshold)
    {
        if (!Ready) return;
        foreach (int life in new[] { threshold, threshold + 1 })
        {
            var s = World("SummonSkeletalArsonistsPlayer", level, ["SummonSkeletalWarriorsPlayer"], SkillsWestWorldPoe2.Still(204, 204, Big, level: 1));
            Still(s);
            Run(s, 4, 6.2);                                               // what it has thrown bursts within two seconds
            var arsonist = (Poe2Monster)Of(Minions(s, "Arsonist")[0], "Monster");
            var victims = Minions(s, "Warrior");
            foreach (var v in victims) Life(v, 100_000, 100_000);
            Life(victims[0], 100_000, life);
            int before = Lost(s, 0);
            Order(s, 6.2, 7.8, Id(victims[0]), At(s, victims[0], 6.2));
            var attack = (arsonist.Attack ?? arsonist.Ranged)!;
            int lost = Lost(s, 0) - before;
            Assert.Equal(life <= threshold ? 1 : 2, Minions(s, "Warrior").Count);
            if (life > threshold) Assert.Equal(0, lost);
            else Assert.InRange(lost, attack.MinimumDamage * 3 + 8000 - 2, attack.MaximumDamage * 3 + 8000 + 2);
        }
    }

    // sacrificial_lamb_minion_always_detonatable: the supported skeletons are taken at any life, the others are not.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Explosive_demise_detonates_a_healthy_minion_of_Sacrificial_Lamb(bool supported)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalArsonistsPlayer", 20, ["SummonSkeletalWarriorsPlayer"], SkillsWestWorldPoe2.Still(204, 204, Big, level: 1));
        Still(s);
        Run(s, 4, 6.2);
        var victims = Minions(s, "Warrior");
        foreach (var v in victims)
        {
            Life(v, 100_000, 100_000);
            if (supported) v.GetType().GetField("Supports")!.SetValue(v, SupportsPoe2.Modifiers(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SummonSkeletalWarriorsPlayer"),
                [(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Sacrificial Lamb II" && g.Kind == Poe2Gems.SupportKind), 1)]));
        }
        Order(s, 6.2, 7.8, Id(victims[0]), At(s, victims[0], 6.2));
        Assert.Equal(victims.Count - (supported ? 1 : 0), Minions(s, "Warrior").Count);
    }

    // Gas Arrow: 80 % of its attack within 14 units; a cloud of 20 units for 8 s, 20 % wider each second up to 80 %, with the poison of
    // a hit of 220 %; a Detonator ends it with 630 % as Fire damage over the whole cloud.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_snipers_gas_arrow_leaves_a_cloud_that_a_detonator_sets_off(int level)
    {
        if (!Ready) return;
        // On the aim; in the cloud alone; reached once it has grown; never.
        var s = World("SummonSkeletalSnipersPlayer", level, [], SkillsWestWorldPoe2.Still(230, 200, Big, level: 1),
            SkillsWestWorldPoe2.Still(230, 200 + (int)(17 * Cells), Big, level: 1), SkillsWestWorldPoe2.Still(230, 200 + (int)(30 * Cells), Big, level: 1),
            SkillsWestWorldPoe2.Still(230, 260, Big, level: 1));
        Still(s);
        var by = Minions(s)[0];
        var attack = (((Poe2Monster)Of(by, "Monster")).Attack ?? ((Poe2Monster)Of(by, "Monster")).Ranged)!;
        double shot = double.NaN;
        s.Handle(PresetWorldPoe2.UseOn(Command, s.MonsterId(0), 230, 200), 4);
        s.Handle(Release, 4.05);
        void On(double from, double to)
        {
            for (double t = from; t < to; t += 1 / 30.0)
            {
                foreach (var m in Minions(s)) m.GetType().GetField("Hit", Any)!.SetValue(m, null);
                Run(s, t, t + 1 / 30.0);
                if (double.IsNaN(shot) && s.MinionGasClouds(t + 1 / 30.0).Count > 0) shot = t + 1 / 30.0;
            }
        }
        On(4.05, 8);
        Assert.InRange(shot, 4, 7);
        Assert.InRange(s.MinionGasClouds(shot)[0].Radius, 20 * Cells * 0.99, 20 * Cells * 1.02);
        Assert.InRange(s.MinionGasClouds(shot + 4.5)[0].Radius, 36 * Cells * 0.99, 36 * Cells * 1.01);
        double Poison(int i) => ((IList)Of(s, "_spellDots")).Cast<object>().Where(d => (int)(d.GetType().GetProperty("Monster", Any)?.GetValue(d) ?? Of(d, "Monster")) == i)
            .Sum(d => (double)(d.GetType().GetProperty("PerSecond", Any)?.GetValue(d) ?? Of(d, "PerSecond")));
        double each = Poe2AilmentConstants.PoisonPercentPerMinute / 100 / 60 * 2.2;
        On(8, shot + 6);
        for (int i = 0; i < 3; i++) Assert.InRange(Poison(i), attack.MinimumDamage * each * 0.95, attack.MaximumDamage * each * 1.05);
        Assert.Equal((0.0, 0), (Poison(3), Lost(s, 3)));
        int[] before = [.. Enumerable.Range(0, 4).Select(i => Lost(s, i))];
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DetonateAround", Any)!.Invoke(s, [(230, 200), 1.0, shot + 6.1])!).ToList();
        Assert.Empty(s.MinionGasClouds(shot + 6.1));
        for (int i = 0; i < 3; i++) Assert.InRange(Lost(s, i) - before[i], attack.MinimumDamage * 6.3 * 0.9, attack.MaximumDamage * 6.3 * 1.15);
        Assert.Equal(0, Lost(s, 3));
    }

    // "Lose 1% of maximum Life per second, 20% more Life loss each second"; "Gain 2 Rage on Hit", 1 % more damage each.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Enrage_costs_life_and_gives_rage(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalReaversPlayer", level, [], SkillsWestWorldPoe2.Still(300, 300, Big, level: 1));
        var reaver = Minions(s)[0];
        Life(reaver, 1_000_000, 1_000_000);
        Order(s, 4, 6.5, Id(reaver), At(s, reaver, 4));
        double from = (double)Of(reaver, "EnragedAt");
        Assert.InRange(from, 4, 6.5);
        Run(s, 6.5, from + 5.1);
        Assert.InRange(1_000_000 - (int)Of(reaver, "Life"), 74_410, 74_422);                       // 1 + 1.2 + 1.44 + 1.728 + 2.0736 %
        double t = from + 5.1;
        void Gain(double at) => typeof(InstanceSessionPoe2).GetMethod("GainMinionRage", Any)!.Invoke(null, [reaver, at]);
        double Rage(double at) => (double)typeof(InstanceSessionPoe2).GetMethod("MinionRage", Any)!.Invoke(null, [reaver, at])!;
        double More(double at) => (double)typeof(InstanceSessionPoe2).GetMethod("MinionDamageMore", Any)!.Invoke(s, [reaver, at])!;
        double Speed(double at) => (double)typeof(InstanceSessionPoe2).GetMethod("MinionSpeedMore", Any)!.Invoke(s, [reaver, at])!;
        double plain = More(t), slow = Speed(t);
        Gain(t); Gain(t + 0.3);
        Assert.Equal(2, Rage(t + 0.3));                                                          // one hit every 0.5 seconds
        Gain(t + 0.6);
        Assert.Equal(4, Rage(t + 4.5));
        Assert.Equal(plain * 1.04, More(t + 0.6), 6);
        Assert.Equal(slow + 0.12, Speed(t + 0.6), 6);                                            // attack_speed_+%_per_rage 3
        Assert.Equal(0, Rage(t + 6));                                                            // lost at 1 every 0.2 s after 4 s
        for (int k = 0; k < 30; k++) Gain(t + 10 + k * 0.6);
        Assert.Equal(30, Rage(t + 10 + 29 * 0.6));
    }

    // What the player's stats give when a Command is used: a puppeteer stack, a fallen minion, life over time, an ailment less, a lower cost.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_used_command_gives_what_the_stats_say(bool with)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalReaversPlayer", 20, ["SummonSkeletalWarriorsPlayer"]);
        Still(s);
        if (with)
            foreach (var (stat, value) in new[] { ("surpassing_chance_%_to_gain_1_puppeteer_stack_on_using_command_skill", 100), ("revive_persistent_minion_%_chance_when_you_use_a_command_skill", 100),
                         ("life_regeneration_per_minute_%_if_used_a_command_skill_recently", 300), ("remove_damaging_ailment_on_using_command_skill", 1), ("base_mana_cost_efficiency_+%_of_command_skills", 25) })
                s.BonusPlayerStats[stat] = value;
        Put(s, "_maximumMana", 1000);
        Put(s, "_playerMana", 1000);
        int LifeStat(double at) => ((Dictionary<string, int>)typeof(InstanceSessionPoe2).GetMethod("CombatStatsLocked", Any)!.Invoke(s, [at])!).GetValueOrDefault("life_regeneration_rate_per_minute_%");
        int before = LifeStat(4);
        var warrior = Minions(s, "Warrior")[0];
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("Unsummon", Any)!.Invoke(s, [((IList)Of(s, "_minions")).IndexOf(warrior), 4.0, false])!).Count();
        int fallen = Minions(s, "Warrior").Count;
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("ApplyBuff", Any)!.Invoke(s, [InstanceSessionPoe2.DefaultPlayerId, "bleeding", 60.0, 4.0, 0u, 1, null, 0u, null, (ushort)0, false, false, false])!).Count();
        var by = Minions(s, "Reaver")[0];
        s.Handle(PresetWorldPoe2.UseOn(Command, Id(by), 203, 200), 4);
        Assert.Equal(1000 - (with ? 66 : 83), s.PlayerMana);              // 83 / 1.25
        s.Handle(Release, 4.05);
        Run(s, 4.05, 6);
        Assert.Equal((with ? 1 : 0, with ? fallen + 1 : fallen), (s.PuppetStacks(6), Minions(s, "Warrior").Count));
        Assert.Equal(with ? 300 : 0, LifeStat(6) - before);
        Assert.Equal(0, LifeStat(12) - before);
        Assert.Equal(!with, s.BuffsOn(InstanceSessionPoe2.DefaultPlayerId).Contains("bleeding"));
    }

    // "Gain an Endurance Charge when you Heavy Stun a Rare or Unique Enemy": you, not your minion (inferred from the words).
    [Fact]
    public void A_brutes_heavy_stun_gives_the_player_nothing()
    {
        if (!Ready) return;
        var s = World("SummonSkeletalBrutesPlayer", 20, [], SkillsWestWorldPoe2.Still(206, 200, Big, MonsterRarity.Rare, level: 1));
        s.BonusPlayerStats["gain_endurance_charge_on_heavy_stunning_rare_or_unique_enemy"] = 1;
        double t = 4;
        for (; t < 12 && !s.MonsterHeavyStunned(0, t); t += 1 / 30.0)
        {
            var poise = (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", 0)!;
            (poise.Buildup, poise.LastHit) = ((double)WornStats.Call(s, "MonsterStunThreshold", 0)! * 0.99999, t);
            s.Tick(t);
        }
        Assert.True(s.MonsterHeavyStunned(0, t));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, t));
        WornStats.Call(s, "OnMonsterHeavyStunned", 0, t);                     // one of the player's own
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Endurance, t));
    }

    // Bonebreaker: 180 % of its attack at an enemy Primed for Stun, which it stuns heavily, and then a shockwave of 480 % within 20 units.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_brute_breaks_primed_enemies_with_a_shockwave(int level)
    {
        if (!Ready) return;
        foreach (bool primed in new[] { false, true })
        {
            var s = World("SummonSkeletalBrutesPlayer", level, [], SkillsWestWorldPoe2.Still(206, 200, Big, level: 1), SkillsWestWorldPoe2.Still(214, 206, Big, level: 1),
                SkillsWestWorldPoe2.Still(206, 260, Big, level: 1));
            s.StunBar = true;
            var brute = Minions(s)[0];
            var attack = ((Poe2Monster)Of(brute, "Monster")).Attack!;
            brute.GetType().GetField("Hit", Any)!.SetValue(brute, null);
            var start = At(s, brute, 4);
            int near = Math.Sqrt(Math.Pow(start.X - 206, 2) + Math.Pow(start.Y - 200, 2)) <= Math.Sqrt(Math.Pow(start.X - 214, 2) + Math.Pow(start.Y - 206, 2)) ? 0 : 1;
            var poise = typeof(InstanceSessionPoe2).GetMethod("PoiseOf", Any)!.Invoke(s, [near])!;
            double threshold = (double)typeof(InstanceSessionPoe2).GetMethod("MonsterStunThreshold", Any)!.Invoke(s, [near])!;
            Put(poise, "Buildup", primed ? threshold * 0.45 : 0.0);
            Put(poise, "LastHit", 4.0);
            Assert.Equal(primed, s.MonsterPrimedForStun(near));
            var before = new[] { Lost(s, 0), Lost(s, 1) };
            double t = 4;
            for (; t < 12 && Lost(s, near) == before[near]; t += 1 / 30.0) s.Tick(t);
            var (hit, other) = (Lost(s, near) - before[near], Lost(s, 1 - near) - before[1 - near]);
            int min = attack.MinimumDamage, max = attack.MaximumDamage;
            Assert.Equal(primed, s.MonsterHeavyStunned(near, t));
            if (primed)
            {
                Assert.InRange(other, min * 4.8 - 1, max * 4.8 + 1);
                Assert.InRange(hit, min * 6.6 - 2, max * 6.6 + 2);      // the wave strikes the stunned one too
            }
            else
            {
                Assert.InRange(hit, min, max);
                Assert.Equal(0, other);
            }
            Assert.Equal(0, Lost(s, 2));
        }
    }

    // ---- the numbers of the skeletons' own skills, written out (found by changing each in the table the session plays with) ----

    static void Place(object minion, int x, int y, double now)
    {
        ((MonsterWalk)Of(minion, "Walk")).Place((x, y), now);
        Put(minion, "FreeAt", 100.0);
        minion.GetType().GetField("Hit", Any)!.SetValue(minion, null);
    }

    static Poe2Monster[] Line(int count) => [.. Enumerable.Range(0, count).Select(k => SkillsWestWorldPoe2.Still(400, 300 + k, Big, level: 1))];

    // How far the last of them that `hit` names stands, the first of them being `from` cells away.
    static int Furthest(int count, int from, Func<int, bool> hit) => Enumerable.Range(0, count).Where(hit).Select(i => i + from).DefaultIfEmpty(0).Max();
    static void Within(int cells, double units) => Assert.InRange(cells, units * Cells - 1, units * Cells + 3);

    // The Command's time and rest, each minion for itself.
    [Theory]
    [InlineData("SummonSkeletalReaversPlayer", 1.0, 4)]
    [InlineData("SummonSkeletalBrutesPlayer", 1.0, 3)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 1.0, 6)]
    [InlineData("SummonSkeletalStormMagesPlayer", 2.0, 5)]
    [InlineData("SummonSkeletalArsonistsPlayer", 1.0, 3)]
    [InlineData("SummonSkeletalSnipersPlayer", 1.0, 4)]
    public void A_command_takes_its_time_and_its_rest(string effect, double seconds, double rest)
    {
        if (!Ready) return;
        var s = World(effect, 20, []);
        var by = Minions(s)[0];
        s.Handle(PresetWorldPoe2.UseOn(Command, Id(by), 203, 200), 4);
        s.Handle(Release, 4.05);
        double t = 4.05;
        for (; t < 8 && (double)Of(by, "CommandAt") == 0; t += 0.01) s.Tick(t);
        Assert.Equal(4 + rest, (double)Of(by, "CommandAt"), 3);
        Assert.Equal(seconds - rest, (double)Of(by, "FreeAt") - (double)Of(by, "CommandAt"), 3);
    }

    // Shattering Roar: Intimidated within 40 units for 4 seconds, bursts of 24 units.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_roar_reaches_4_metres_and_its_bursts_2_4(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalBrutesPlayer", level, [], Line(50));
        for (int i = 0; i < 50; i++) s.PlaceMonster(i, (200, 200 + 2 + i), 4);
        s.FreezeMonster(0, 20);
        Place(Minions(s)[0], 200, 200, 4);
        int[] before = [.. Enumerable.Range(0, 50).Select(i => Lost(s, i))];
        bool Intimidated(int i, double at) => (bool)typeof(InstanceSessionPoe2).GetMethod("MonsterIntimidated", Any)!.Invoke(s, [i, at])!;
        s.Handle(PresetWorldPoe2.UseOn(Command, s.MonsterId(0), 200, 202), 4);
        s.Handle(Release, 4.05);
        double t = 4.05;
        for (; t < 7 && !Intimidated(1, t); t += 0.01) s.Tick(t);
        Within(Furthest(50, 2, i => Intimidated(i, t)), 40);
        Assert.True(Intimidated(1, t + 3.95));
        Assert.False(Intimidated(1, t + 4.05));
        Within(Furthest(50, 0, i => Lost(s, i) > before[i]), 24);
    }

    // Ice Armour: on the minions within 40 units of the aim, for 4 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_armour_reaches_4_metres_and_lasts_4_seconds(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalFrostMagesPlayer", level, ["SummonSkeletalWarriorsPlayer"], SkillsWestWorldPoe2.Still(400, 400, Big));
        var allies = Minions(s, "Warrior");
        Still(s);
        s.Handle(PresetWorldPoe2.UseAt(Command, 20, 0), 4);
        s.Handle(Release, 4.05);
        double t = 4.05;
        double Ends(object m) => (double)Of(m, "IceUntil");
        for (; t < 7 && Ends(allies[0]) == 0; t += 0.01)
        {
            Place(allies[0], 220, 200 + (int)(40 * Cells) - 1, t);
            Place(allies[1], 220, 200 + (int)(40 * Cells) + 2, t);
            s.Tick(t);
        }
        Assert.InRange(Ends(allies[0]), t - 0.02 + 4, t + 4.001);
        Assert.Equal(0, Ends(allies[1]));
    }

    // Death Storm: the fallen within 20 units of the aim, each bolt 20 units round it, Shocked Ground for 6 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Death_storm_reaches_2_metres_and_shocks_the_ground_for_6_seconds(int level)
    {
        if (!Ready) return;
        foreach (int away in new[] { (int)(20 * Cells) - 1, (int)(20 * Cells) + 2 })
        {
            var s = World("SummonSkeletalStormMagesPlayer", level, ["SummonSkeletalWarriorsPlayer"], Line(40));
            Still(s);
            var falls = Minions(s, "Warrior")[0];
            Place(falls, 220 + away, 200, 4);
            Put(falls, "Life", 0);
            s.Tick(4.001);
            for (int i = 0; i < 40; i++) s.PlaceMonster(i, (220 + away, 203 + i), 4);
            int[] before = [.. Enumerable.Range(0, 40).Select(i => Lost(s, i))];
            s.Handle(PresetWorldPoe2.UseAt(Command, 20, 0), 4.01);
            s.Handle(Release, 4.05);
            int Grounds() => ((IEnumerable)Of(s, "_grounds")).Cast<object>().Count();
            double t = 4.06, struck = 0, gone = 0;
            for (; t < 14 && gone == 0; t += 0.01)
            {
                Still(s);
                s.Tick(t);
                if (struck == 0 && Grounds() > 0)
                {
                    struck = t;
                    Within(Furthest(40, 3, i => Lost(s, i) > before[i]), 20);
                }
                if (struck > 0 && Grounds() == 0) gone = t;
            }
            if (away > 20 * Cells) Assert.Equal(0, struck);
            else Assert.InRange(gone - struck, 5.9, 6.2);
        }
    }

    // Explosive Demise: a minion within 30 units of the aim, a blast of 24 units.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Explosive_demise_finds_within_3_metres_and_bursts_over_2_4(int level)
    {
        if (!Ready) return;
        foreach (int away in new[] { (int)(30 * Cells) - 1, (int)(30 * Cells) + 2 })
        {
            var s = World("SummonSkeletalArsonistsPlayer", level, ["SummonSkeletalWarriorsPlayer"], Line(40));
            Still(s);
            var victims = Minions(s, "Warrior");
            foreach (var v in victims) Life(v, 100_000, 100_000);
            Life(victims[0], 100_000, 20);
            s.Handle(PresetWorldPoe2.UseAt(Command, 10, 0), 4);
            s.Handle(Release, 4.05);
            for (int i = 0; i < 40; i++) s.PlaceMonster(i, (210 + away, 203 + i), 4);
            for (double t = 4.06; t < 6.5 && Minions(s, "Warrior").Count == victims.Count; t += 0.01)
            {
                Place(victims[0], 210 + away, 200, t);
                Still(s);
                s.Tick(t);
            }
            if (away > 30 * Cells) Assert.Equal(victims.Count, Minions(s, "Warrior").Count);
            else Within(Furthest(40, 3, i => Lost(s, i) > 0), 24);
        }
    }

    // Gas Arrow: its hit of 80 % within 14 units, the cloud for 8 seconds, wider by 20 % after a second.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_gas_arrow_strikes_within_1_4_metres_and_its_cloud_stays_8_seconds(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalSnipersPlayer", level, [], Line(40));
        Still(s);
        for (int i = 0; i < 40; i++) s.PlaceMonster(i, (230, 200 + i), 4);
        var type = (Poe2Monster)Of(Minions(s)[0], "Monster");
        var attack = (type.Attack ?? type.Ranged)!;
        s.Handle(PresetWorldPoe2.UseAt(Command, 30, 0), 4);
        s.Handle(Release, 4.05);
        double shot = 0, gone = 0;
        for (double t = 4.06; t < 18 && gone == 0; t += 0.01)
        {
            Still(s);
            s.Tick(t);
            int clouds = s.MinionGasClouds(t).Count;
            if (shot == 0 && clouds > 0)
            {
                shot = t;
                Within(Furthest(40, 0, i => Lost(s, i) > 0), 14);
                Assert.InRange(Lost(s, 0), (int)(attack.MinimumDamage * 0.8) - 2, (int)(attack.MaximumDamage * 0.8) + 1);
                Assert.Equal(1.2, s.MinionGasClouds(t + 1)[0].Radius / s.MinionGasClouds(t)[0].Radius, 2);
            }
            if (shot > 0 && clouds == 0) gone = t;
        }
        Assert.InRange(gone - shot, 7.9, 8.1);
    }

    // Bonebreaker: a shockwave of 20 units round the one it breaks, and four seconds until the next.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Bonebreakers_wave_reaches_2_metres_every_4_seconds(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalBrutesPlayer", level, [], Line(40));
        s.StunBar = true;
        var brute = Minions(s)[0];
        s.PlaceMonster(0, (210, 200), 4);
        for (int i = 1; i < 40; i++) s.PlaceMonster(i, (210, 330 + i), 4);
        ((MonsterWalk)Of(brute, "Walk")).Place((200, 200), 4);
        brute.GetType().GetField("Hit", Any)!.SetValue(brute, null);
        Put(brute, "FreeAt", 4.0);
        var poise = typeof(InstanceSessionPoe2).GetMethod("PoiseOf", Any)!.Invoke(s, [0])!;
        double threshold = (double)typeof(InstanceSessionPoe2).GetMethod("MonsterStunThreshold", Any)!.Invoke(s, [0])!;
        int before = Lost(s, 0);
        double t = 4, starts = 0;
        for (; t < 12 && Lost(s, 0) == before; t += 0.01)
        {
            Put(poise, "Buildup", threshold * 0.45);
            Put(poise, "LastHit", t);
            s.Tick(t);
            if (starts == 0 && (bool)Of(brute, "Breaks"))
            {
                starts = t;
                for (int i = 1; i < 40; i++) s.PlaceMonster(i, (210, 201 + i), t);
            }
        }
        Assert.True(starts > 0);
        Assert.InRange((double)Of(brute, "BreakAt"), starts + 3.98, starts + 4.02);
        Within(Furthest(39, 2, i => Lost(s, i + 1) > 0), 20);
    }

    // The Arsonist's own bomb: 16 units round the one it is thrown at.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void An_arsonists_bomb_reaches_1_6_metres(int level)
    {
        if (!Ready) return;
        var s = World("SummonSkeletalArsonistsPlayer", level, [], Line(30));
        var by = Minions(s)[0];
        s.PlaceMonster(0, (225, 200), 4);
        ((MonsterWalk)Of(by, "Walk")).Place((200, 200), 4);
        Put(by, "FreeAt", 4.0);
        Run(s, 4, 6);
        for (int i = 1; i < 30; i++) s.PlaceMonster(i, (225, 202 + i), 6);
        for (double t = 6; t < 12 && Lost(s, 0) == 0; t += 0.01) s.Tick(t);
        Assert.True(Lost(s, 0) > 0);
        Within(Furthest(29, 3, i => Lost(s, i + 1) > 0), 16);
    }

    // Frost Bolt and Arc are spells: their own damage and cast time, not the hit and the attack time of the monster's row. Worked out
    // from the stat sets: 3.885209 x 1.05 x (1 + 0.25 x (level - 1)) x 1.0345^(level - 1) x 0.8 to 1.2 (its monster is of level 2 at gem level 1 and of 40 at 20); 1.2, 1.038, 0.1 to 1.9 for Arc.
    [Theory]
    [InlineData("SummonSkeletalFrostMagesPlayer", 1, 4, 6)]
    [InlineData("SummonSkeletalFrostMagesPlayer", 20, 132, 198)]
    [InlineData("SummonSkeletalStormMagesPlayer", 1, 1, 11)]
    [InlineData("SummonSkeletalStormMagesPlayer", 20, 21, 408)]
    public void A_mages_own_spell_has_its_damage_and_its_cast_time(string effect, int level, int least, int most)
    {
        if (!Ready) return;
        var s = World(effect, level, [], SkillsWestWorldPoe2.Still(225, 200, Big, level: 1));
        s.CombatRules = false;                              // what it rolls, before critical hits and resistances
        var by = Minions(s)[0];
        double Hit(double roll)
        {
            typeof(InstanceSessionPoe2).GetField("_random", Any)!.SetValue(s, new ItemWorldPoe2.Always(roll));
            double from = _now;
            int before = Lost(s, 0);
            for (; _now < from + 6 && Lost(s, 0) == before; _now += 0.01) s.Tick(_now);
            return Lost(s, 0) - before;
        }
        _now = 4;
        Hit(0);
        Assert.Equal(least, Hit(0));
        Assert.Equal(most, Hit(0.9999));
        double first = _now;
        for (int k = 0; k < 4; k++) Hit(0.5);
        Assert.InRange((_now - first) / 4, 1.24, 1.30);     // it decides ten times a second or oftener
        Assert.Equal(1250, ((Poe2Monster)Of(by, "Monster")).Attack!.AttackMs);
    }

    double _now;

    // The Cleric's heal takes a second, its revival 1.2 seconds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_cleric_heals_in_a_second_and_revives_in_1_2(int level)
    {
        if (!Ready) return;
        foreach (bool fallen in new[] { false, true })
        {
            var s = World("SummonSkeletalClericsPlayer", level, ["SummonSkeletalWarriorsPlayer"]);
            var cleric = Minions(s, "Cleric")[0];
            Put(Minions(s, "Warrior")[0], "Life", fallen ? 0 : 1);
            double took = 0;
            for (double t = 4; t < 9 && took == 0; t += 0.01)
            {
                double free = (double)Of(cleric, "FreeAt");
                s.Tick(t);
                if ((double)Of(cleric, "FreeAt") != free) took = (double)Of(cleric, "FreeAt") - t;
            }
            Assert.Equal(fallen ? 1.2 : 1.0, took, 3);
        }
    }
}
