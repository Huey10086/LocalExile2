using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The remaining numbers of the Witch's gems that no other test would miss (found by changing each of them in the tables the
/// session plays with): how long a summoned thing stands, how many, of which level, how far a skill reaches. The numbers are those
/// of the gems' texts, written out.</summary>
public class WitchNumbersPoe2Tests
{
    const double Cells = 1;     // to a unit of radius
    const int Big = 100_000_000;

    static Poe2Monster At(int x, int y = 200, int life = Big) => Still(x, y, life, level: 1);

    static InstanceSessionPoe2 World(string effect, int level, string[] others, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Witch, [], others);
        (s.CombatRules, s.StunBar, s.BonusSpirit, s.CombatRandom) = (true, true, 2000, new ItemWorldPoe2.Always(0.9999));
        return s;
    }

    static InstanceSessionPoe2 Quality(string effect, int quality, params Poe2Monster[] monsters)
    {
        var gem = Gem(effect);
        var made = new SavedItem(0, 0, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(20), Craft: new SavedCraft(Quality: (byte)quality));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(gem.Hash, 20, 0, Item: made)], monsters);
        (s.PlayerClips, s.CombatRules, s.StunBar, s.CombatRandom) = (PresetWorldPoe2.Clips, true, true, new ItemWorldPoe2.Always(0.9999));
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    sealed class Rolls(int roll) : SteadyRandom(0) { public override int Next(int below) => Math.Min(roll, below - 1); }

    static void Kill(InstanceSessionPoe2 s, int i, double now) => _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), now).Count();
    static IList Minions(InstanceSessionPoe2 s) => (IList)SkillsEastWorldPoe2.Field(s, "_minions")!;
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static void Set(object of, string field, object? value) => of.GetType().GetField(field)!.SetValue(of, value);
    static object? Call(InstanceSessionPoe2 s, string method, params object[] with) => SkillsEastWorldPoe2.Call(s, method, with);

    // ---- the offerings' spikes ----

    static InstanceSessionPoe2 Skeletons(string offering, int level, params Poe2Monster[] monsters)
    {
        var s = World(offering, level, ["SummonSkeletalWarriorsPlayer"], monsters);
        Use(s, 0.1, 6, 5, slot: 1);
        Assert.True(s.MinionIds.Count >= 2);
        return s;
    }

    static List<uint> Spikes(InstanceSessionPoe2 s) => [.. s.MinionIds.Where(id => s.MinionVariety(id)!.Contains("OfferingSpike"))];

    [Theory]
    [InlineData("BoneOfferingPlayer", 1, 25, 0.6, 8)]
    [InlineData("BoneOfferingPlayer", 20, 110, 0.6, 8)]
    [InlineData("PainOfferingPlayer", 1, 25, 0.6, 6)]
    [InlineData("PainOfferingPlayer", 20, 110, 0.6, 6)]
    [InlineData("SoulOfferingPlayer", 1, 32, 1.0, 6)]
    [InlineData("SoulOfferingPlayer", 20, 141, 1.0, 6)]
    public void An_offering_costs_its_mana_and_its_one_spike_stands_its_time(string effect, int level, int mana, double cast, double seconds)
    {
        if (!Ready) return;
        var s = Skeletons(effect, level, At(400, 400));
        s.Arrange("mana", 6, "off");
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 5, 0), 6);
        Assert.Equal(mana, before - s.PlayerMana);
        Assert.Equal(6 + cast, Convert.ToDouble(SkillsEastWorldPoe2.Field(s, "_attackFreeAt")), 3);
        s.Handle(Release, 6.05);
        double stands = 0, falls = 0;
        for (double t = 6.1; t < 20 && falls == 0; t += 0.02)
        {
            s.Tick(t);
            var spikes = Spikes(s);
            if (stands == 0 && spikes.Count > 0)
            {
                stands = t;
                Assert.Equal(level * 2, s.MinionLevel(spikes[0]));
            }
            if (stands > 0 && spikes.Count == 0) falls = t;
        }
        Assert.InRange(falls - stands, seconds - 0.1, seconds + 0.1);
        // The second one takes the first one's place.
        s = Skeletons(effect, level, At(400, 400));
        s.Arrange("mana", 6, "on");
        Use(s, 6, 8, 5);
        uint first = Assert.Single(Spikes(s));
        Use(s, 8, 10, 5);
        Assert.NotEqual(first, Assert.Single(Spikes(s)));
    }

    // "Threshold of maximum Minion life 5%": a hit of a little less than that is not absorbed, one of a little more is. The hit before
    // the shield is lost is reduced (15 %, 25 % at level 20).
    [Theory]
    [InlineData(1, 0.85)]
    [InlineData(20, 0.75)]
    public void Bone_offering_absorbs_a_hit_over_5_percent(int level, double takes)
    {
        if (!Ready) return;
        double Struck(double share)
        {
            var s = Skeletons("BoneOfferingPlayer", level, At(400, 400));
            Use(s, 6, 7.5, 5);
            var chaos = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Chaos] = 100 }, new Dictionary<string, int>());
            s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { [At(400, 400).VarietyId] = new(chaos, chaos) });
            object m = Minions(s).Cast<object>().First(x => !Get<Poe2Monster>(x, "Monster").VarietyId.Contains("OfferingSpike"));
            var type = Get<Poe2Monster>(m, "Monster");
            Set(m, "Monster", type with { Object = type.Object with { Life = 1_000_000 } });
            Set(m, "Life", 1_000_000);
            int blow = (int)Math.Round(1_000_000 * share / takes);
            object state = ((IList)SkillsEastWorldPoe2.Field(s, "_monsterStates")!)[0]!;
            Set(state, "SwingFrom", ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [m, 7.5])!);
            WornStats.Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(blow, blow, 1000, 10, 0, 0), Get<uint>(m, "Id"), 7.5);
            return (1_000_000 - Get<int>(m, "Life")) / 1_000_000.0;
        }
        Assert.Equal(0.049, Struck(0.049), 4);
        Assert.Equal(0, Struck(0.051), 4);
    }

    // "+6 metres to Minion Aura radius".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Pain_offering_reaches_6_metres(int level)
    {
        if (!Ready) return;
        var s = Skeletons("PainOfferingPlayer", level, At(400, 400));
        Use(s, 6, 7.5, 5);
        object spike = Minions(s).Cast<object>().Single(x => Get<Poe2Monster>(x, "Monster").VarietyId.Contains("OfferingSpike"));
        object m = Minions(s).Cast<object>().First(x => x != spike);
        var (x, y) = Get<MonsterWalk>(spike, "Walk").Cell(7.5);
        double Speed(double away)
        {
            Get<MonsterWalk>(m, "Walk").Place((x + (int)Math.Round(away), y), 7.5);
            return (double)WornStats.Call(s, "MinionSpeedMore", m, 7.5)!;
        }
        Assert.True(Speed(60 * Cells - 3) > Speed(60 * Cells + 4));
        Assert.Equal(1, Speed(60 * Cells + 4), 6);
    }

    // ---- zombies, constructs, the effigy ----

    // "Zombie duration is 20 seconds", "Limit 10 Raised Zombies".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ten_zombies_stand_for_twenty_seconds(int level)
    {
        if (!Ready) return;
        var s = World("RaiseZombiePlayer", level, [], [.. Enumerable.Range(0, 12).Select(k => At(212 + k, 200, 10))]);
        for (int i = 0; i < 12; i++) Kill(s, i, 0.5);
        double t = 1;
        for (int i = 0; i < 12; i++, t += 0.8) Use(s, t, t + 0.8, 12 + i);
        Assert.Equal(10, s.MinionIds.Count);
        Assert.All(s.MinionIds, id => Assert.Equal(level * 2, s.MinionLevel(id)));
        s = World("RaiseZombiePlayer", level, [], At(212, 200, 10));
        Kill(s, 0, 0.5);
        double from = 0, until = 0;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
        s.Handle(Release, 1.05);
        for (t = 1.1; t < 40 && until == 0; t += 0.05)
        {
            s.Tick(t);
            if (from == 0 && s.MinionIds.Count > 0) from = t;
            if (from > 0 && s.MinionIds.Count == 0) until = t;
        }
        Assert.InRange(until - from, 19.8, 20.2);
    }

    // "Minions have 50% increased Movement Speed" with 20 % of quality.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(20, 1.5)]
    public void Unearths_quality_makes_the_constructs_walk_faster(int quality, double factor)
    {
        if (!Ready) return;
        double Speed(int q)
        {
            var s = Quality("UnearthPlayer", q, At(400, 400), At(215, 200, 10));
            Kill(s, 1, 0.5);
            Use(s, 1, 3, 15);
            Assert.NotEmpty(s.MinionIds);
            return (double)Call(s, "AllyMoveSpeed", Minions(s)[0]!, 3.0)!;
        }
        Assert.Equal(factor, Speed(quality) / Speed(0), 6);
    }

    // "Totem has 75% to all Elemental Resistances", "35% to Chaos Resistance" at level 20, none at level 1.
    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(20, 75, 35)]
    public void A_dark_effigy_has_its_gems_resistances_and_level(int level, int elemental, int chaos)
    {
        if (!Ready) return;
        var s = World("DarkEffigyPlayer", level, [], At(400, 400));
        Use(s, 1, 3, 20);
        object totem = Assert.Single(Minions(s).Cast<object>());
        var own = Get<Poe2Monster>(totem, "Monster").Variety!.Resistances ?? [0, 0, 0, 0];
        int Of(Poe2DamageType type) => Convert.ToInt32(Call(s, "AllyResistance", totem, type, 3.0));
        Assert.Equal(Math.Min(75, own[0] + elemental), Of(Poe2DamageType.Fire));
        Assert.Equal(Math.Min(75, own[1] + elemental), Of(Poe2DamageType.Cold));
        Assert.Equal(Math.Min(75, own[2] + elemental), Of(Poe2DamageType.Lightning));
        Assert.Equal(own[3] + chaos, Of(Poe2DamageType.Chaos));
        Assert.Equal(level * 2, s.MinionLevel(Get<uint>(totem, "Id")));
    }

    // ---- spells ----

    // "Debuff duration is 5 seconds".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Contagion_lasts_five_seconds(int level)
    {
        if (!Ready) return;
        var s = World("ContagionPlayer", level, [], At(230));
        double from = 0, until = 0;
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 230, 200), 1);
        s.Handle(Release, 1.05);
        for (double t = 1.1; t < 15 && until == 0; t += 0.02)
        {
            s.Tick(t);
            if (from == 0 && s.MonsterSpellDot(0) > 0) from = t;
            if (from > 0 && s.MonsterSpellDot(0) == 0) until = t;
        }
        Assert.InRange(until - from, 4.9, 5.1);
    }

    // "Critical Hit chance" 7 %, 15 %, 15 %.
    [Theory]
    [InlineData("HexblastPlayer", 1, 7)]
    [InlineData("HexblastPlayer", 20, 7)]
    [InlineData("UnearthPlayer", 1, 15)]
    [InlineData("UnearthPlayer", 20, 15)]
    [InlineData("BonestormPlayer", 1, 15)]
    [InlineData("BonestormPlayer", 20, 15)]
    public void Its_critical_chance_is_the_texts(string effect, int level, double percent)
    {
        if (!Ready) return;
        bool Critical(double roll)
        {
            var s = World(effect, level, ["EnfeeblePlayer"], At(230));
            if (effect == "HexblastPlayer") Use(s, 1, 4, 30, slot: 1);
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            Use(s, 4, 7, 30, hold: effect == "BonestormPlayer" ? 0.5 : 0.05, target: 0);
            Assert.True(Lost(s, 0, Big) > 0);
            return s.LastSpellCritical;
        }
        Assert.True(Critical(percent / 100 - 0.001));
        Assert.False(Critical(percent / 100 + 0.001));
    }

    // How far from the cursed one Hexblast reaches: 2 metres, and by twice the area once half of the curse is over. And its damage.
    [Theory]
    [InlineData(1, 7, 14)]
    [InlineData(20, 256, 475)]
    public void Hexblast_reaches_2_metres_and_deals_what_its_text_says(int level, int least, int most)
    {
        if (!Ready) return;
        (int Furthest, double Hit) Blast(double at, int seed)
        {
            var s = World("HexblastPlayer", level, ["EnfeeblePlayer"], [At(240), .. Enumerable.Range(0, 30).Select(k => At(300, 260 + k))]);
            Use(s, 1, 4, 40, slot: 1);
            for (int k = 0; k < 30; k++) s.PlaceMonster(1 + k, (240, 208 + k), 4);
            typeof(InstanceSessionPoe2).GetField("_random", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, new Random(seed));
            Use(s, at, at + 2, 40, target: 0);
            var hit = Enumerable.Range(1, 30).Where(i => Lost(s, i, Big) > 0).ToList();
            return (hit.Max() + 7, Lost(s, hit[0], Big));
        }
        Assert.InRange(Blast(4, 1).Furthest, 20 * Cells - 1, 20 * Cells + 3);
        double curse = Gem("EnfeeblePlayer").At(1)!.Combat!.Stat("base_skill_effect_duration") / 1000.0;
        Assert.InRange(Blast(3 + curse * 0.75, 1).Furthest, 20 * Cells * Math.Sqrt(2) - 1, 20 * Cells * Math.Sqrt(2) + 3);
        double[] hits = [.. Enumerable.Range(0, 16).Select(seed => Blast(4, seed).Hit)];
        Assert.InRange(hits.Min(), least * 0.9 - 1, least + (most - least) * 0.35 + 1);
        Assert.InRange(hits.Max(), least + (most - least) * 0.65 - 1, most + 1);
    }

    // "Explosion radius is 0.5 metres", "Bonus radius if Power Charge Consumed +0.7m", "40% more Area per Power Charge Consumed" after
    // the first: 5, 12 and 12 x root 1.8 units round where a spike lands. One spike, which strikes the one at the aim.
    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 12)]
    [InlineData(3, 16)]
    public void A_bonestorm_spike_bursts_as_wide_as_its_charges_say(int charges, double units)
    {
        if (!Ready) return;
        var s = World("BonestormPlayer", 1, [], [At(240), .. Enumerable.Range(3, 22).Select(d => At(240, 200 + d))]);
        if (charges > 0) _ = s.GainCharges(ChargeTypePoe2.Power, charges, 0.9).Count();
        double[] blasts = new double[23];
        Use(s, 1, 4, 40, hold: 0.3, target: 0);
        for (int i = 1; i < 23; i++) blasts[i] = Lost(s, i, Big);
        int furthest = Enumerable.Range(1, 22).Where(i => blasts[i] > 0).Select(i => i + 2).DefaultIfEmpty(0).Max();
        // The spike bursts where it meets the body, a little before the monster's own cell.
        int edge = Edge(s, units * Cells, InstanceSessionPoe2.SpellSlack);
        Assert.InRange(furthest, edge - 1, edge);
    }

    // "Impales on Hit": the spike once and its burst once (the second stat set takes the first one's stats over but for the damage).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_bonestorm_spike_comes_every_eighth_second_and_impales_once(int level)
    {
        if (!Ready) return;
        var s = World("BonestormPlayer", level, [], At(240));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1);
        var came = new List<double>();
        for (double t = 1.01; t < 2.6; t += 0.01)
        {
            s.Tick(t);
            while (came.Count < s.BoneSpikes) came.Add(t);
        }
        Assert.InRange((came[^1] - came[0]) / (came.Count - 1), 0.12, 0.13);
        int spikes = 0;
        s = World("BonestormPlayer", level, [], At(240));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 40, 0), 1);
        for (double t = 1.01; t < 1.5; t += 0.01) { s.Tick(t); spikes = s.BoneSpikes; }
        s.Handle(Release, 1.5);
        Run(s, 1.51, 4);
        Assert.InRange(spikes, 1, 6);
        Assert.Equal(spikes * 2, s.MonsterImpales(0, 4).Count);
    }

    // The infected corpse's explosion spreads Contagion over 26 units, as far as it reaches itself.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_detonated_corpses_contagion_spreads_2_6_metres(int level)
    {
        if (!Ready) return;
        var s = World("DetonateDeadPlayer", level, ["ContagionPlayer"], [At(230), .. Enumerable.Range(0, 26).Select(k => At(300, 300 + k))]);
        Use(s, 1, 2.5, 30, slot: 1, target: 0);
        Kill(s, 0, 2.5);
        Run(s, 2.5, 3);
        for (int k = 0; k < 26; k++) s.PlaceMonster(1 + k, (230, 219 + k), 3);
        Assert.All(Enumerable.Range(1, 26), i => Assert.Equal(0, s.MonsterSpellDot(i)));
        Use(s, 3, 4.5, 30);
        int furthest = Enumerable.Range(1, 26).Where(i => s.MonsterSpellDot(i) > 0).Max() + 18;
        Assert.InRange(furthest, 26 * Cells - 1, 26 * Cells + 3);
    }

    // With 20 % of quality the explosion reaches 30 units, and the Contagion of the corpse its own 26 still.
    [Fact]
    public void A_detonated_corpses_contagion_spreads_no_farther_with_a_larger_explosion()
    {
        if (!Ready) return;
        var (dead, plague) = (Gem("DetonateDeadPlayer"), Gem("ContagionPlayer"));
        var made = new SavedItem(0, 0, 0, dead.Hash, 1, GemExperience: dead.ItemExperience(20), Craft: new SavedCraft(Quality: 20));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(dead.Hash, 20, 0, Item: made), new(plague.Hash, 1, 1)],
            [At(230), .. Enumerable.Range(0, 26).Select(k => At(300, 300 + k))]);
        (s.PlayerClips, s.CombatRules, s.CombatRandom) = (PresetWorldPoe2.Clips, true, new ItemWorldPoe2.Always(0.9999));
        s.Arrange("mana", 0.01, "on");
        Use(s, 1, 2.5, 30, slot: 1, target: 0);
        Kill(s, 0, 2.5);
        Run(s, 2.5, 3);
        for (int k = 0; k < 26; k++) s.PlaceMonster(1 + k, (230, 210 + k), 3);
        Use(s, 3, 4.5, 30);
        int Last(Func<int, bool> which) => Enumerable.Range(1, 26).Where(which).Max() + 9;
        Assert.Equal((Edge(s, 30 * Cells), Edge(s, 26 * Cells)), (Last(i => Lost(s, i, Big) > 0), Last(i => s.MonsterSpellDot(i) > 0)));
    }

    // The explosion's own damage is Fire: a monster with 75 % of that resistance takes a quarter, one with the others all of it.
    [Fact]
    public void A_detonated_corpse_burns()
    {
        if (!Ready) return;
        double Blast(int life, params string[] resistances)
        {
            var s = World("DetonateDeadPlayer", 20, [], At(230, 200, life), At(230, 205) with
                { Rolled = new(MonsterRarity.Normal, [], [], resistances.ToDictionary(r => $"base_{r}_damage_resistance_%", _ => 75)) });
            typeof(InstanceSessionPoe2).GetField("_random", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, new Random(1));
            Kill(s, 0, 0.5);
            Use(s, 1, 3, 30);
            return Lost(s, 1, Big);
        }
        double all = Blast(1), share = Blast(100_000) - all;
        Assert.True(all > 0 && share > 5000);
        Assert.InRange(Blast(1, "fire") / all, 0.24, 0.26);
        Assert.Equal(all, Blast(1, "cold", "lightning", "chaos"));
        Assert.InRange(Blast(100_000, "fire") - Blast(1, "fire"), share - 1, share + 1);      // the corpse's share is no fire
    }

    // How far from the aim Hexblast finds a cursed one: 20 units.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hexblast_looks_2_metres_round_the_aim(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2? s = null;
        bool Found(int away)
        {
            s = World("HexblastPlayer", level, ["EnfeeblePlayer"], At(240));
            Use(s, 1, 4, 40, slot: 1);
            s.PlaceMonster(0, (240, 200 + away), 4);
            Use(s, 4, 6, 40);
            return Lost(s, 0, Big) > 0;
        }
        int edge = Enumerable.Range(10, 25).TakeWhile(Found).Last();
        Assert.Equal(Edge(s!, 20 * Cells, InstanceSessionPoe2.SpellSlack), edge);
    }

    // The client's 0x1427633e0: the gem's one, one more with Overabundance I, twice as many with III, one more with Danse Macabre, which
    // puts two skeletons up at once. The oldest goes; the skeletons left are the one spike less each.
    [Theory]
    [InlineData("BoneOfferingPlayer", null, 1)]
    [InlineData("PainOfferingPlayer", null, 1)]
    [InlineData("SoulOfferingPlayer", null, 1)]
    [InlineData("BoneOfferingPlayer", "Overabundance I", 2)]
    [InlineData("PainOfferingPlayer", "Overabundance II", 2)]
    [InlineData("SoulOfferingPlayer", "Overabundance III", 2)]
    [InlineData("PainOfferingPlayer", "Danse Macabre", 2)]
    public void As_many_offerings_stand_as_the_client_allows(string effect, string? support, int most)
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(Gem(effect).Hash, 20, 0), new(Gem("SummonSkeletalWarriorsPlayer").Hash, 20, 1), new(Gem("SummonSkeletalSnipersPlayer").Hash, 20, 2)];
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [At(400, 400)]);
        (s.PlayerClips, s.CombatRules, s.BonusSpirit) = (PresetWorldPoe2.Clips, true, 3000);
        s.BonusPlayerStats["skill_effect_duration_+%"] = 500;                  // so that none ends by its time
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        for (int k = 0; k < 10; k++)
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SpawnMinion", PresetWorldPoe2.Minion("Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned", 20),
                (195, 185 + 3 * k), double.PositiveInfinity, Slot(1), 20, 1.0, null, false)!).Count();
        var seen = new List<uint>();
        for (int k = 0; k < 4; k++)
        {
            Use(s, 1 + k * 1.5, 2.45 + k * 1.5, 5);
            var up = Spikes(s);
            seen.AddRange(up.Except(seen));
            Assert.Equal(seen.TakeLast(most), up);                            // the newest ones
            Assert.Equal(up.Count, ((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!).Count);
        }
        Assert.True(seen.Count >= 4);
        if (support is "Overabundance I" or "Overabundance II") SupportProof.Of(support, "base_limit_+");
        if (support is "Overabundance III") SupportProof.Of(support, "skill_has_double_limit");
    }

    // Two spikes of Bone Offering are one shield, the newest one's: whole again after the older one's took a hit, and with the newest
    // killed the older one still stands.
    [Fact]
    public void The_newest_of_two_bone_offerings_shields()
    {
        if (!Ready) return;
        List<SavedGem> gems = [new(Gem("BoneOfferingPlayer").Hash, 20, 0), new(Gem("SummonSkeletalWarriorsPlayer").Hash, 20, 1),
            new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Overabundance I").Hash, 1, 0, 0)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [At(400, 400)]);
        (s.PlayerClips, s.CombatRules, s.BonusSpirit) = (PresetWorldPoe2.Clips, true, 3000);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        Use(s, 1, 2, 5);
        var kept = Minions(s).Cast<object>().Last(m => m.GetType().GetField("Spike")!.GetValue(m) is null);
        int large = (int)kept.GetType().GetProperty("MaximumLife")!.GetValue(kept)! / 2;
        int Shielded(double at) => (int)Call(s, "BoneShield", kept, large, at, new List<byte[]>())!;
        Assert.Equal((0, large), (Shielded(2), Shielded(2)));
        Use(s, 2.1, 3.1, 5);
        Assert.Equal(2, Spikes(s).Count);
        Assert.Equal(0, Shielded(3.1));
        var newest = Minions(s).Cast<object>().Last(m => m.GetType().GetField("Spike")!.GetValue(m) is not null);
        _ = ((IEnumerable<byte[]>)Call(s, "HurtMinion", newest, 10_000_000, 3.2, false)!).Count();
        Assert.Single(Spikes(s));
        Assert.True((double)Call(s, "MinionTakenMore", kept, 3.2)! < 1);
    }

    // A Skeletal Warrior goes for a monster 48 cells off (its variety looks 60 far; 40 is for one that does not say).
    [Fact]
    public void A_minion_walks_to_a_monster_farther_than_40_cells()
    {
        if (!Ready) return;
        var s = World("SummonSkeletalWarriorsPlayer", 1, [], At(248));
        int First() => Minions(s).Cast<object>().Count(m => Get<int>(m, "Target") == 0);
        for (double t = 0.1; t < 2 && First() == 0; t += 1 / 30.0) s.Tick(t);
        Assert.True(First() > 0);
        Run(s, 2, 12);
        Assert.True(Lost(s, 0, Big) > 0);
    }

    [Fact]
    public void A_minion_does_not_see_a_monster_70_cells_away()
    {
        if (!Ready) return;
        var s = World("SummonSkeletalWarriorsPlayer", 1, [], At(275));
        for (double t = 0.1; t < 3; t += 1 / 30.0)
        {
            s.Tick(t);
            Assert.DoesNotContain(Minions(s).Cast<object>(), m => Get<int>(m, "Target") == 0);
        }
        Assert.NotEmpty(Minions(s));
    }

    // The farthest whole cell that an area of so many cells touches: with its slack and the monster's own body.
    static int Edge(InstanceSessionPoe2 s, double cells, double? slack = null)
    {
        object body = Call(s, "MonsterBody", 0)!;
        return (int)(cells + (slack ?? InstanceSessionPoe2.AreaSlack) + Convert.ToDouble(body.GetType().GetProperty("TargetingSize")!.GetValue(body)) + 1e-9);
    }

    // "{0}% increased cone angle": 100 degrees become 120 with 20 % of quality.
    [Theory]
    [InlineData(0, 50)]
    [InlineData(20, 60)]
    public void Soul_extractions_cone_is_as_wide_as_its_text_says(int quality, double half)
    {
        if (!Ready) return;
        // In a circle of 25 cells round the player, two degrees apart.
        var s = Quality("SoulExtractionPlayer", quality, [.. Enumerable.Range(0, 40).Select(k => 30 + k).Select(a => At(200 + (int)Math.Round(25 * Math.Cos(a * Math.PI / 180)), 200 + (int)Math.Round(25 * Math.Sin(a * Math.PI / 180))))]);
        Use(s, 1, 3, 25, hold: 10);
        int widest = Enumerable.Range(0, 40).Where(i => Lost(s, i, Big) > 0).DefaultIfEmpty(-1).Max() + 30;
        Assert.InRange(widest, half - 1, half + 3);   // the body of the one at the edge
    }

    // "Chance to not destroy Consumed Corpses 10%" with 20 % of quality.
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(20, 9, true)]
    [InlineData(20, 10, false)]
    public void Profane_rituals_quality_keeps_the_corpse(int quality, int roll, bool kept)
    {
        if (!Ready) return;
        var s = Quality("ProfaneRitualPlayer", quality, At(230, 200, 10));
        Kill(s, 0, 0.5);
        s.ChargeRandom = new Rolls(roll);
        Use(s, 1, 6, 30);
        Assert.Equal(!kept, ((HashSet<int>)SkillsEastWorldPoe2.Field(s, "_usedCorpses")!).Contains(0));
    }

    // "Modifiers to Spell Damage apply to Debuff's Damage over Time": twice as much with 100 %.
    [Theory]
    [InlineData("ContagionPlayer")]
    [InlineData("SoulExtractionPlayer")]
    [InlineData("ProfaneRitualPlayer")]
    public void Spell_damage_raises_its_damage_over_time(string effect)
    {
        if (!Ready) return;
        double Rate(int spell)
        {
            var s = World(effect, 20, [], At(225), At(226));
            if (spell != 0) s.BonusPlayerStats["spell_damage_+%"] = spell;
            Kill(s, 1, 0.5);        // Profane Ritual needs a corpse
            Use(s, 1, 1.05, 25, target: effect == "ContagionPlayer" ? 0 : null);
            double most = 0;
            for (double t = 1.05; t < 8; t += 1 / 30.0) { s.Tick(t); most = Math.Max(most, s.MonsterSpellDot(0)); }
            return most;
        }
        double plain = Rate(0);
        Assert.True(plain > 0);
        Assert.InRange(Rate(100) / plain, 1.98, 2.02);
    }

    // The gem's 50 % more pin build-up, and as much again with 20 % of quality.
    [Theory]
    [InlineData(0, 1.5)]
    [InlineData(20, 2.0)]
    public void Bone_cages_quality_pins_more(int quality, double factor)
    {
        if (!Ready) return;
        var types = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        var s = Quality("BoneCagePlayer", quality, Still(217, 200, Big, level: 90) with { LevelStats = new(90, 5000, 0, 0, 0, 0, 0) });
        s.HitTypes = types;
        double share = 0;
        Use(s, 1, 1.05, 30);
        for (double t = 1.05; t < 3 && share == 0; t += 0.01) { s.Tick(t); if (Lost(s, 0, Big) > 0) share = s.MonsterPinShare(0); }
        Assert.InRange(share, 0.0001, 0.99);
        Assert.InRange(share / (Lost(s, 0, Big) * 4.2 / types.PoiseThreshold(90)), factor - 0.03, factor + 0.03);
    }

    [Fact]
    public void Only_one_bone_cage_stands()
    {
        if (!Ready) return;
        var s = World("BoneCagePlayer", 20, []);
        int Rings() => ((ICollection)SkillsEastWorldPoe2.Field(s, "_boneRings")!).Count;
        Use(s, 1, 2.2, 30);
        Assert.Equal(1, Rings());
        var first = ((IList)SkillsEastWorldPoe2.Field(s, "_boneRings")!)[0];
        Use(s, 2.2, 3.4, 30);
        Assert.Equal(1, Rings());
        Assert.NotSame(first, ((IList)SkillsEastWorldPoe2.Field(s, "_boneRings")!)[0]);
    }
}
