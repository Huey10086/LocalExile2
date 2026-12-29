using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Supports on the skills their own tests leave out: the skill is of a kind that goes a way of its own (a warcry's hit, a ritual's
/// ground, charges that a volley takes, a minion's blow).</summary>
public class SupportReachPoe2Tests
{
    static Poe2Gems.Gem Named(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);

    static InstanceSessionPoe2 World(string skill, string? support, int level, params Poe2Monster[] monsters)
    {
        var s = SkillSurveyKitPoe2.Equipped($"{skill}:{level}", support, [], monsters);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    // Heightened Charges: "{0}% chance to double the effect of removing charges", also of those that Spiral Volley takes.
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 6)]
    public void Heightened_Charges_count_double_for_a_volley_that_takes_them(bool supported, int counted)
    {
        if (!Ready) return;
        var s = World("Spiral Volley", supported ? "Heightened Charges" : null, 1, Still(230, 200));
        s.ChargeRandom = new ItemWorldPoe2.Always(0);
        s.GainCharges(ChargeTypePoe2.Frenzy, 3, 0.9);
        Assert.Equal(counted, WornStats.Call(s, "TakeSpiralCharges", Named("Spiral Volley"), Slot(), 1.0));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1));
    }

    static InstanceSessionPoe2 Ritual(string? support, params (string Name, int Level)[] others) => Ritual(support, null, others);

    static InstanceSessionPoe2 Ritual(string? support, Action<InstanceSessionPoe2>? before, params (string Name, int Level)[] others)
    {
        List<SavedGem> gems = [new(Named("Profane Ritual").Hash, 20, 0), .. others.Select((o, k) => new SavedGem(Named(o.Name).Hash, o.Level, k + 1))];
        if (support is not null) gems.Add(new(Named(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(230, 200, 10), Still(230, 206) with { Level = 20 }]);
        (s.CombatRules, s.StunBar, s.CombatRandom, s.PlayerClips, s.GroundEffectsEnabled) = (true, true, new ItemWorldPoe2.Always(0.5), PresetWorldPoe2.Clips, true);
        s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
        s.Arrange("mana", 0.01, "on");
        _ = s.DamageMonsterQuietly(0, 10, 0.5).Count();
        before?.Invoke(s);
        Use(s, 1, 2, 30);
        return s;
    }

    // "... Runic Inscriptions ... leave Ignited Ground when they expire": the ritual's circle is one (CreatesGroundRune).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Burning_Inscription_lights_the_ground_where_a_ritual_ends(bool supported)
    {
        if (!Ready) return;
        var s = Ritual(supported ? "Burning Inscription" : null);
        bool early = false, late = false;
        for (double t = 2; t < 8; t += 0.03)
        {
            bool stood = s.SpellGroundEffects > 0;
            s.Tick(t);
            bool burns = s.GroundEffectsNow.Any(g => g.Type == "IgnitedGround");
            early |= burns && stood && s.SpellGroundEffects > 0;
            late |= burns;
        }
        Assert.Equal((false, supported), (early, late));
    }

    // Bone Blast's inscriptions lie for a second, then the bones burst; Compressed Duration I: "30% less Skill Effect Duration".
    [Theory]
    [InlineData(null, 1)]
    [InlineData("Compressed Duration I", 0.7)]
    public void Bone_Blast_bursts_when_its_inscriptions_end(string? support, double lies)
    {
        if (!Ready) return;
        double Hit(string skill, string? with)
        {
            var s = World(skill, with, 20, Still(215, 200));
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), 0.5);
            for (double t = 0.51; t < 4; t += 0.01) { s.Tick(t); if (Lost(s, 0) > 0) return t; }
            return -1;
        }

        Assert.Equal(1000, Named("Bone Blast").Effect.Sets![0].Stats["base_skill_effect_duration"]);
        double plain = Hit("Bone Blast", null), at = support is null ? plain : Hit("Bone Blast", support);
        Assert.True(plain > 1, $"{plain}");
        Assert.Equal(1 - lies, plain - at, 0.04);
    }

    // Chaotic Freeze: chaos damage freezes what takes damage over time of the supported skill, a ground's as well.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Chaotic_Freeze_counts_a_rituals_ground(bool supported)
    {
        if (!Ready) return;
        var s = Ritual(supported ? "Chaotic Freeze" : null);
        for (double t = 2; t < 2.5; t += 0.03) s.Tick(t);
        Assert.True(s.SpellGroundEffects > 0 && Lost(s, 1) > 0);
        Assert.Equal(supported, WornStats.Call(s, "FreezesByChaos", 1, 2.5));
    }

    // Armour Implosion: a warcry that hits sets it off on Fully Broken Armour, and the enemy beside it is in the blast.
    [Fact]
    public void Armour_Implosion_follows_a_warcrys_own_hit()
    {
        if (!Ready) return;
        (double Hit, double Beside, bool Broken) Cry(string? support)
        {
            var s = World("Seismic Cry", support, 20, Still(205, 200), Still(208, 200));
            s.Arrange("wear", 0.6, SkillSurveyKitPoe2.HeldFor(Named("Mace Strike"))!);
            SkillSurveyKitPoe2.BreakFully(s, 0, 0.9);
            Use(s, 1, 3, 5);
            return (Lost(s, 0), Lost(s, 1), s.MonsterArmourFullyBroken(0, 3));
        }
        var (plain, with) = (Cry(null), Cry("Armour Implosion"));
        Assert.True(plain.Hit > 0 && plain.Broken && !with.Broken, $"{plain} {with}");
        Assert.True(with.Beside > plain.Beside + 2, $"{plain} {with}");
    }

    // Two hits of one blow find the armour broken as the blow lands: the first uses it up.
    [Fact]
    public void One_broken_armour_gives_one_implosion()
    {
        if (!Ready) return;
        int Implosions(int hits)
        {
            var s = World("Boneshatter", "Armour Implosion", 20, Still(205, 200));
            SkillSurveyKitPoe2.BreakFully(s, 0, 0.9);
            object was = WornStats.Call(s, "LookBefore", 0, 1.0)!;
            object modifiers = s.GemModifiers(Slot());
            int gone = 0;
            for (int k = 0; k < hits; k++)
            {
                int before = s.MonsterLife(0);
                foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "TriggersAfterHit", Slot(), modifiers, 0, was, false, 1.0)!) { }
                gone += s.MonsterLife(0) < before ? 1 : 0;
            }
            return gone;
        }
        Assert.Equal((1, 1), (Implosions(1), Implosions(2)));
    }

    // Heft on minions: "{0}% more Maximum Physical Hit Damage" (30): the most of a roll grows, its least stays, the middle by half.
    [Theory]
    [InlineData(500, 500)]
    [InlineData(1000, 1300)]
    [InlineData(750, 900)]
    public void Heft_raises_the_most_of_a_minions_physical_roll(int rolled, int dealt)
    {
        if (!Ready) return;
        double Deals(string? support)
        {
            var s = World("Skeletal Brute", support, 1, Still(400, 200));
            for (double t = 0.1; t < 1; t += 1 / 30.0) s.Tick(t);
            object minion = WornStats.Call(s, "FindMinion", s.MinionsOf(Slot())[0])!;
            WornStats.Set(s, "_minionRolled", ((int, int, int)?)(500, 1000, rolled));
            int before = s.MonsterLife(0);
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "MinionDamagesMonster", minion, 0, rolled, 1.0)!) { }
            return before - s.MonsterLife(0);
        }
        Assert.Equal((double)dealt / rolled, Deals("Heft") / Deals(null), 0.01);
    }

    // "Supported Skills Penetrate 30% Elemental Resistances": the minion's own hits, against 50 % lightning resistance.
    [Theory]
    [InlineData("Elemental Penetration", 1.6)]
    [InlineData("Heft", 1)]
    public void Elemental_Penetration_is_its_minions_too(string support, double ratio)
    {
        if (!Ready) return;
        double Deals(string? with)
        {
            var s = World("Skeletal Storm Mage", with, 1, Still(400, 200) with
            {
                Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_lightning_damage_resistance_%"] = 50 }),
            });
            s.CombatRules = true;
            for (double t = 0.51; t < 1; t += 1 / 30.0) s.Tick(t);
            object minion = WornStats.Call(s, "FindMinion", s.MinionsOf(Slot())[0])!;
            minion.GetType().GetField("Casting")!.SetValue(minion, new DamagePoe2(0, 0, 0, 100, 0));     // its spell is all lightning
            int before = s.MonsterLife(0);
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "MinionDamagesMonster", minion, 0, 10000, 1.0)!) { }
            return before - s.MonsterLife(0);
        }
        Assert.Equal(ratio, Deals(support) / Deals(null), 0.01);
    }

    // Catalysing Elements: "Supported Skills trigger an Elemental Discharge" when an elemental ground boosts them; a storm and a twister too.
    [Theory]
    [InlineData("Tornado", "TriggeredCatalysingDischargePlayer")]
    [InlineData("Twister", "TriggeredCatalysingDischargeAttackPlayer")]
    public void Catalysing_Elements_discharges_where_the_ground_boosts_its_skill(string skill, string discharge)
    {
        if (!Ready) return;
        double Loses(string? support, bool ground)
        {
            var s = World(skill, support, 20, Still(212, 200));
            s.GroundEffectsEnabled = true;
            if (ground) s.LayGround(new("IgnitedGround", 0, (212, 200), 10, 8, Hostile: false), 0.6);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 12, 0), 1);
            s.Handle(Release0, 1.05);
            for (double t = 1.07; t < 4; t += 1 / 60.0) s.Tick(t);
            return Lost(s, 0);
        }
        Assert.NotNull(PresetWorldPoe2.Gems.Triggered(discharge));
        double boosted = Loses(null, true), with = Loses("Catalysing Elements", true);
        Assert.True(with > boosted, $"{boosted} {with}");
        Assert.Equal(Loses(null, false), Loses("Catalysing Elements", false));
    }

    // An attack of its own way asks for its weapon as every other attack does.
    [Theory]
    [InlineData("Blade Plunge")]
    [InlineData("Flame Breath")]
    public void An_attack_of_its_own_way_needs_its_weapon(string skill)
    {
        if (!Ready) return;
        bool Refused(bool wand)
        {
            var s = World(skill, null, 20, Still(208, 200));
            if (wand) s.Arrange("wear", 0.6, "Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1");
            return (bool)WornStats.Call(s, "AttackRefused", Slot(), 1.0)!;
        }
        Assert.False(Refused(false));
        Assert.True(Refused(true));
    }

    // Drain Ailments: "causing the Debuff to deal 35% more damage if any Ailments were consumed"; a ritual's ground inflicts one as well.
    [Theory]
    [InlineData(true, 1.35)]
    [InlineData(false, 1)]
    public void Drain_Ailments_takes_an_ailment_for_a_ground_that_burns(bool poisoned, double ratio)
    {
        if (!Ready) return;
        double Loses(string? support)
        {
            var s = Ritual(support, w => { if (poisoned) w.PoisonMonster(1, 1, 5, 0.6); });
            for (double t = 2; t < 5.5; t += 1 / 60.0) s.Tick(t);
            return Lost(s, 1);
        }
        var (alone, with) = (Loses(null), Loses("Drain Ailments"));
        Assert.True(alone > 0);
        Assert.Equal(ratio, with / alone, 0.02);
    }

    // The scene's "hurt 100 fire" is a blow of that type: the armour of a Warrior has no part in it.
    [Theory]
    [InlineData("fire", false)]
    [InlineData("physical", true)]
    public void A_blow_has_the_type_it_names(string type, bool armoured)
    {
        if (!Ready) return;
        int Loses(int armour)
        {
            var s = World("Fireball", null, 1, Still(210, 200));
            s.CombatRules = true;
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = armour;
            for (double t = 0.51; t < 0.7; t += 1 / 60.0) s.Tick(t);
            int before = s.PlayerLife;
            var told = s.Arrange("hurt", 0.7, "20", type).Result;
            Assert.True(told.Ok, told.Text);
            return before - s.PlayerLife;
        }
        Assert.True(Loses(0) > 0);
        Assert.Equal(armoured, Loses(5000) < Loses(0));
    }

    static readonly byte[] Release0 = Convert.FromHexString("01AC00");

    // The first crossbow has no reload time of its own: the support changes the load all the same (1.5 x 0.7).
    [Fact]
    public void Streamlined_Rounds_loads_the_first_crossbow_by_the_same_rule()
    {
        if (!Ready) return;
        double Loads(string? support)
        {
            var s = World("High Velocity Rounds", support, 1, Still(400, 200));
            s.Arrange("wear", 0.6, "Metadata/Items/Weapons/TwoHandWeapons/Crossbows/FourCrossbow1");
            return (double)WornStats.Call(s, "AmmoReloadSeconds", Slot())!;
        }
        Assert.Equal(1.05, Loads(null) / Loads("Streamlined Rounds"), 0.002);
    }

    // The reservation's buff carries the gem's own stats, not those of an older skill of the name.
    [Fact]
    public void Two_persistent_skills_have_the_buff_of_their_reservation()
    {
        if (!Ready) return;
        var buffs = Poe2Buffs.Load(PresetWorldPoe2.Table("buffs.json"));
        Assert.Contains("herald_of_plague_spreads_each_poison_X_times_across_targets_when_spreading_poisons", buffs.Find(Poe2SkillKinds.Of("HeraldOfPlaguePlayer")!.Buff!)!.Stats);
        Assert.Contains(buffs.Find(Poe2SkillKinds.Of("GhostDancePlayer")!.Buff!)!.Stats, x => x.StartsWith("ghost_dance_%_of_evasion_as_es_regeneration", StringComparison.Ordinal));
    }
}
