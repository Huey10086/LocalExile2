using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The plant Disciple of Varashta as a whole character (Data/Presets/plant-varashta.json).</summary>
[Collection(SharedState.Name)]
public class PlantBuildPoe2Tests : SharedState
{
    readonly ITestOutputHelper output;

    public PlantBuildPoe2Tests(ITestOutputHelper output)
    {
        this.output = output;
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        Poe2UniqueJewels.Current = Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json"));
        InstanceSessionPoe2.SkillSetSwap = true;
        InstanceSessionPoe2.RavenousSwarmDefault = false;   // it stings on its own beside whatever is measured; the tests of it turn it on
    }

    static JsonElement Sheet(InstanceSessionPoe2 session) => BuildPresetPoe2Tests.Sheet(session);

    [Fact]
    public void The_preset_is_whole()
    {
        if (!ItemWorldPoe2.Ready) return;
        var saved = PresetWorldPoe2.Plant;
        output.WriteLine(saved.Text);
        var s = PresetWorldPoe2.Loaded(saved, 100, []);
        var sheet = Sheet(s);
        output.WriteLine("SHEET " + sheet.GetRawText());
        Assert.DoesNotContain("problems", saved.Text);
        Assert.Equal((100, 1, 150), (sheet.GetProperty("level").GetInt32(), sheet.GetProperty("life").GetInt32(), sheet.GetProperty("spirit").GetInt32()));   // Chaos Inoculation
        Assert.InRange(sheet.GetProperty("energyShield").GetInt32(), 7500, 9500);
        Assert.Equal((75, 75), (sheet.GetProperty("resistances").GetProperty("Fire").GetInt32(), sheet.GetProperty("resistances").GetProperty("Lightning").GetInt32()));
        // Both staves count: the levels and the "gain as extra" of the first, the spell damage of both.
        var stats = sheet.GetProperty("stats");
        Assert.True(stats.GetProperty("physical_spell_skill_gem_level_+").GetInt32() >= 7);
        Assert.True(stats.GetProperty("non_skill_base_all_damage_%_to_gain_as_cold").GetInt32() > 0);
    }

    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    const int Many = 2_000_000_000;

    static uint Skill(InstanceSessionPoe2 s, string effect)
    {
        if ((uint?)WornStats.Call(s, "SocketedSkill", effect) is { } own) return own;
        foreach (object hand in (System.Collections.IEnumerable)WornStats.Call(s, "SecondSkills")!)
        {
            object rule = hand.GetType().GetProperty("Rule", Any)?.GetValue(hand) ?? hand.GetType().GetField("Rule", Any)!.GetValue(hand)!;
            if ((string)rule.GetType().GetProperty("Effect", Any)!.GetValue(rule)! == effect) return (uint)hand.GetType().GetProperty("Id", Any)!.GetValue(hand)!;
        }
        throw new InvalidOperationException("no skill " + effect);
    }

    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static InstanceSessionPoe2 World(MonsterRarity rarity, params (int X, int Y)[] monsters) => World(rarity, 0, monsters);

    static InstanceSessionPoe2 World(MonsterRarity rarity, int armour, params (int X, int Y)[] monsters)
    {
        var s = PresetWorldPoe2.Loaded(PresetWorldPoe2.Plant, 100, [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(m.X, m.Y, Many, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { LevelStats = new(80, 1000, 0, 0, 0, 0, armour) })]);
        (s.CombatRules, s.StunBar, s.GroundEffectsEnabled, s.HitTypes) = (true, true, true, HitTypes.Value);
        for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
        return s;
    }

    /// <summary>A played piece: the damage on the first target, and every effect that was seen (kind, on whom).</summary>
    sealed record Played(long Damage, HashSet<(string Kind, uint On)> Seen, int SigilStage, bool Overgrown, HashSet<byte> Sets, InstanceSessionPoe2 Session);

    Played Play(double seconds, params (string Effect, double At)[] uses)
    {
        var s = World(MonsterRarity.Rare, (220, 200), (224, 203), (222, 196));
        int life = s.MonsterLife(0), n = 0, stage = 0;
        bool overgrown = false;
        HashSet<(string, uint)> seen = [];
        HashSet<byte> sets = [];
        for (double t = 1; t < seconds; t += 0.02)
        {
            while (n < uses.Length && uses[n].At <= t)
            {
                Assert.NotEmpty(s.Handle(PresetWorldPoe2.UseAt(Skill(s, uses[n].Effect), 20, 0), t));
                s.Handle(Convert.FromHexString("01AC00"), t + 0.001);
                n++;
            }
            s.Tick(t);
            sets.Add((byte)WornStats.Get(s, "_weaponSet")!);
            foreach (var e in JsonSerializer.SerializeToElement(s.Arrange("effects", t).Result.Data).EnumerateArray())
            {
                seen.Add((e.GetProperty("kind").GetString()!, e.GetProperty("on").GetUInt32()));
                overgrown |= e.GetProperty("kind").GetString() == Entangle && e.GetProperty("left").GetInt32() == 1;
                if (e.GetProperty("kind").GetString() == "sigil") stage = Math.Max(stage, e.GetProperty("left").GetInt32());
            }
        }
        long damage = (long)life - s.MonsterLife(0);
        output.WriteLine($"{string.Join(", ", uses.Select(u => u.Effect))}: {damage}; sets {string.Join("/", sets)}; stage {stage}; mana {WornStats.Get(s, "_playerMana")}; {string.Join(", ", seen.Order())}");
        return new(damage, seen, stage, overgrown, sets, s);
    }

    const string Entangle = "EntanglePlayer", Vines = "ThrashingVinesPlayer", Storm = "ThunderstormPlayer", Sigil = "SigilOfPowerPlayer",
        Knives = "CommandSandDjinnKnifeThrowPlayer", Brand = "CommandFireDjinnLivingBombPlayer";
    static uint Target(Played p) => p.Session.MonsterId(0);

    [Fact]
    public void Rain_overgrows_the_fissures_and_does_more_than_both_apart()
    {
        if (!ItemWorldPoe2.Ready) return;
        var plants = Play(8, (Entangle, 1), (Entangle, 1.5));
        var rain = Play(8, (Storm, 2));
        var both = Play(8, (Entangle, 1), (Entangle, 1.5), (Storm, 2));
        Assert.True(plants.Damage > 0 && rain.Damage > 0);
        Assert.False(plants.Overgrown);
        Assert.True(both.Overgrown);
        Assert.True(both.Damage > 1.1 * (plants.Damage + rain.Damage), $"{both.Damage} against {plants.Damage} and {rain.Damage}");
        Assert.Contains(("wet", Target(both)), both.Seen);
    }

    [Fact]
    public void Each_plant_spell_uses_its_own_weapon_set()
    {
        if (!ItemWorldPoe2.Ready) return;
        Assert.Equal((byte)0, Assert.Single(Play(3, (Entangle, 1), (Vines, 2)).Sets));
        Assert.Contains((byte)1, Play(3, (Storm, 1)).Sets);
    }

    [Fact]
    public void Vines_strike_and_two_patches_strike_more()
    {
        if (!ItemWorldPoe2.Ready) return;
        var one = Play(6, (Vines, 1));
        var two = Play(6, (Vines, 1), (Vines, 1.6));
        Assert.Contains(one.Seen, e => e.Kind == "impaled_debuff" || e.Kind == Vines);
        Assert.True(two.Damage > 1.5 * one.Damage, $"{two.Damage} against {one.Damage}");
    }

    [Fact]
    public void The_Sigil_grows_with_the_mana_spent_and_raises_the_damage()
    {
        if (!ItemWorldPoe2.Ready) return;
        var bare = Play(8, (Entangle, 1.6), (Entangle, 2.2), (Vines, 2.8), (Entangle, 3.6));
        var on = Play(8, (Sigil, 1), (Entangle, 1.6), (Entangle, 2.2), (Vines, 2.8), (Entangle, 3.6));
        Assert.True(on.SigilStage > 0, "the Sigil has no stage");
        Assert.Contains(on.Seen, e => e.Kind == "circle_of_power_buff");
        Assert.True(on.Damage > 1.1 * bare.Damage, $"{on.Damage} against {bare.Damage}");
    }

    [Fact]
    public void Kelaris_knives_weaken_the_target_and_give_Unholy_Might()
    {
        if (!ItemWorldPoe2.Ready) return;
        var p = Play(4, (Knives, 1));
        Assert.Contains(("critical_weakness", Target(p)), p.Seen);
        Assert.Contains(p.Seen, e => e.Kind == "unholy_might" && e.On != Target(p));
        Assert.True(p.Damage > 0);
    }

    [Fact]
    public void The_swarm_stings_on_its_own()
    {
        const string swarm = "Metadata/Monsters/Daemon/RavenousSwarmPlayer/RavenousSwarmPlayerSummoned";
        if (!ItemWorldPoe2.Ready || PresetWorldPoe2.Minion(swarm, 40) is null) return;   // data made since its generator knows the swarms
        InstanceSessionPoe2.RavenousSwarmDefault = true;
        var p = Play(6);
        Assert.Contains(p.Session.MinionIds, id => p.Session.MinionVariety(id) == swarm);
        Assert.True(p.Damage > 0);
        InstanceSessionPoe2.RavenousSwarmDefault = false;
        Assert.Equal(0, Play(6).Damage);
    }

    // Turned off the skill does nothing: then the panel promises no Spirit either.
    [Theory]
    [InlineData(true, 30)]
    [InlineData(false, 0)]
    public void The_panel_names_the_Spirit_the_swarm_takes(bool on, int spirit)
    {
        if (!ItemWorldPoe2.Ready) return;
        InstanceSessionPoe2.RavenousSwarmDefault = on;
        var gem = PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == "RavenousSwarmPlayer");
        int[] gems = [Poe2Gems.Encode(gem.Row, 1, 0)];      // what a character of the first level may use
        var skills = InstanceGemsPoe2.Skills(PresetWorldPoe2.Gems, gems);
        var cost = skills[0].RecordStats?.Where(x => x.Key == InstanceSessionPoe2.SpiritReservationKey).Select(x => (int?)x.Value).SingleOrDefault();
        Assert.Equal(on ? spirit : null, cost);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, Skills: [.. skills], Stats: [(InstanceSessionPoe2.SpiritKey, 1000)]),
            gems: gems, gemTable: PresetWorldPoe2.Gems, random: new Random(1));
        s.Handle(Convert.FromHexString("009A000000000000000000"), -InstanceSessionPoe2.ArrivalSeconds);
        _ = s.Tick(0.1).Concat(s.Tick(0.7)).ToList();
        Assert.Equal(spirit, s.SpiritReserved);
    }

    [Fact]
    public void The_swarm_takes_the_impales_and_breaks_the_armour_the_plants_leave()
    {
        const string swarm = "Metadata/Monsters/Daemon/RavenousSwarmPlayer/RavenousSwarmPlayerSummoned";
        if (!ItemWorldPoe2.Ready || PresetWorldPoe2.Minion(swarm, 40) is null) return;
        int Impales(bool on)
        {
            InstanceSessionPoe2.RavenousSwarmDefault = on;
            try
            {
                var s = World(MonsterRarity.Rare, (220, 200));
                for (int k = 0; k < 4; k++) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ImpaleMonster", 0, 10_000.0, 1, Skill(s, Vines), 1.0, true)!).Count();
                for (double t = 1.02; t < 6; t += 0.02) s.Tick(t);
                return ((System.Collections.IDictionary)WornStats.Get(s, "_impales")!)[0] is System.Collections.ICollection left ? left.Count : 0;
            }
            finally { InstanceSessionPoe2.RavenousSwarmDefault = false; }
        }
        Assert.Equal((4, 0), (Impales(false), Impales(true)));
    }

    [Fact]
    public void Critical_plant_hits_impale()
    {
        if (!ItemWorldPoe2.Ready) return;
        var p = Play(12, (Vines, 1), (Vines, 1.6), (Vines, 6));
        Assert.Contains(("impaled_debuff", Target(p)), p.Seen);
    }

    [Fact]
    public void The_storm_shocks_and_leaves_mana_remnants()
    {
        if (!ItemWorldPoe2.Ready) return;
        var p = Play(10, (Entangle, 1), (Entangle, 1.5), (Storm, 2), (Entangle, 4), (Storm, 6));
        Assert.Contains(("shocked", Target(p)), p.Seen);
        Assert.Contains(p.Seen, e => e.Kind == "remnant_Mana");
    }

    // Uul-Netol's Embrace and Cut to the Bone break it, Uruk's Smelting leaves its debuff.
    [Fact]
    public void The_plants_break_the_armour_fully()
    {
        if (!ItemWorldPoe2.Ready) return;
        var s = World(MonsterRarity.Rare, 4_000, (220, 200));
        bool broken = false;
        int whole = s.MonsterArmour(0, 1), least = whole;
        for (double t = 1.02; t < 10; t += 0.02)
        {
            if (Math.Abs(t % 1 - 0.02) < 0.01 && t < 5)
            {
                s.Handle(PresetWorldPoe2.UseAt(Skill(s, Entangle), 20, 0), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.001);
            }
            s.Tick(t);
            least = Math.Min(least, s.MonsterArmour(0, t));
            broken |= s.MonsterArmourFullyBroken(0, t);
        }
        output.WriteLine($"armour {whole}, least {least}");
        Assert.True(broken);
    }

    /// <summary>The bare character of the lab's fissure scene: Entangle alone, no element to cover the ground.</summary>
    [Fact]
    public void Entangle_alone_runs_a_long_fissure_and_leaves_no_ailment()
    {
        if (!ItemWorldPoe2.Ready) return;
        var preset = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", "plant-varashta.json")))!.AsObject();
        var gem = preset["skills"]!.AsArray().First(k => (string)k!["gems"]![0]!["name"]! == "Entangle")!["gems"]![0]!.DeepClone();
        (gem["level"], gem["quality"]) = (1, 0);
        preset["skills"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["gems"] = new System.Text.Json.Nodes.JsonArray(gem) });
        (preset["nodes"], preset["items"]) = (new System.Text.Json.Nodes.JsonArray(), new System.Text.Json.Nodes.JsonArray());
        preset["bar"] = new System.Text.Json.Nodes.JsonObject { ["1"] = "Entangle" };
        var saved = PresetWorldPoe2.Build(preset.ToJsonString());
        output.WriteLine(saved.Text);
        Assert.DoesNotContain("problem", saved.Text);
        var s = PresetWorldPoe2.Loaded(saved, 100, [new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(228, 200, Many, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(80, 1000, 0, 0, 0, 0, 0) }]);
        (s.CombatRules, s.StunBar, s.GroundEffectsEnabled, s.HitTypes) = (true, true, true, HitTypes.Value);
        for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
        Assert.NotEmpty(s.Handle(PresetWorldPoe2.UseAt(Skill(s, Entangle), 28, 0), 1));
        s.Handle(Convert.FromHexString("01AC00"), 1.001);
        double length = 0;
        HashSet<string> on = [];
        for (double t = 1.02; t < 8; t += 0.02)
        {
            s.Tick(t);
            foreach (var e in JsonSerializer.SerializeToElement(s.Arrange("effects", t).Result.Data).EnumerateArray())
                if (e.GetProperty("kind").GetString() is Entangle) length = Math.Max(length, Math.Abs(e.GetProperty("endX").GetInt32() - e.GetProperty("x").GetInt32()));
                else on.Add(e.GetProperty("kind").GetString()!);
        }
        on.Remove(InstanceSessionPoe2.CostOverTimeBuff);           // what the use costs her, no ailment
        on.Remove(InstanceSessionPoe2.EntangleVineBuff);           // the vines that cling to it: the skill itself, no ailment
        output.WriteLine($"{length} cells; {string.Join(", ", on)}; {Many - s.MonsterLife(0)}");
        Assert.True(length >= 25 && s.MonsterLife(0) < Many);
        Assert.Empty(on);
    }

    [Fact]
    public void A_command_removes_an_ignite()
    {
        if (!ItemWorldPoe2.Ready) return;
        bool Burns(bool used)
        {
            var s = World(MonsterRarity.Rare, (220, 200));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyBuff", InstanceSessionPoe2.DefaultPlayerId, "ignited", 60.0, 1.0, 0u, 1, null, 0u, null, (ushort)0, false, false)!).Count();
            if (used) s.Handle(PresetWorldPoe2.UseAt(Skill(s, Knives), 20, 0), 1);
            for (double t = 1.02; t < 2; t += 0.02) s.Tick(t);
            return s.BuffsOn(InstanceSessionPoe2.DefaultPlayerId).Contains("ignited");
        }
        Assert.Equal((true, false), (Burns(false), Burns(true)));
    }

    [Fact]
    public void Ruzhans_brand_burns_the_target()
    {
        if (!ItemWorldPoe2.Ready) return;
        Assert.True(Play(8, (Brand, 1)).Damage > 0);
    }

    [Fact]
    public void Convalescence_fills_a_shield_that_was_hit()
    {
        if (!ItemWorldPoe2.Ready) return;
        int After(bool used)
        {
            var s = World(MonsterRarity.Normal, (900, 900));
            WornStats.Set(s, "_playerEnergyShield", 2000);
            WornStats.Set(s, "_lastHitAt", 1.0);
            if (used) Assert.NotEmpty(s.Handle(PresetWorldPoe2.UseAt(Skill(s, "ConvalescenceActivePlayer"), 5, 0), 1));
            for (double t = 1.02; t < 3; t += 0.02) s.Tick(t);
            return (int)WornStats.Get(s, "_playerEnergyShield")!;
        }
        int with = After(true), without = After(false);
        output.WriteLine($"with {with}, without {without}");
        Assert.True(with > without + 1000);
    }
}
