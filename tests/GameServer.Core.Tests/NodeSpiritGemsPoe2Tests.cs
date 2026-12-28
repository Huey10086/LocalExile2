using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The persistent skills that ascendancy nodes grant (InstanceSessionPoe2.NodeSpiritGems.cs), each with and without.</summary>
public class NodeSpiritGemsPoe2Tests : SpiritKitPoe2
{

    // ---- Life Remnants ----

    [Theory]
    [Trait("Confirms", "LifeRemnantsPlayer")]
    [InlineData(1, 11)]
    [InlineData(20, 410)]
    public void A_life_remnant_gives_its_life_and_overflows_to_half_as_much_again(int level, int gain)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "LifeRemnantsPlayer", level, null, null, Low(203));
        int full = s.PlayerLife;
        void Take(double at) { WornStats.Call(s, "LeaveLifeRemnant", 0, at); Run(s, at, at + 0.1); }
        WornStats.Set(s, "_playerLife", 10);
        Take(1);
        Assert.InRange(s.PlayerLife, Math.Min(10 + gain, full * 3 / 2), Math.Min(10 + gain, full * 3 / 2) + full / 100 + 1);
        for (int n = 0; n < full * 3 / 2 / gain + 1; n++) Take(2 + n * 0.1);
        Assert.Equal(full * 3 / 2, s.PlayerLife);
        WornStats.Call(s, "BuiltUpChanged", 60.0);
        Assert.Equal(full * 3 / 2, s.PlayerLife);
    }

    [Theory]
    [Trait("Confirms", "LifeRemnantsPlayer")]
    [InlineData("ArmourBreakerPlayer")]      // an attack
    [InlineData("IceNovaPlayer")]            // a spell
    public void Hits_leave_a_life_remnant_every_three_seconds_and_one_kill_in_four(string skill)
    {
        if (!Ready) return;
        int Hits(string? spirit)
        {
            var s = Fight(skill, 1, spirit, 1);
            int left = 0;
            // Each use hits once: at 2, 3, ... 13; the remnant is counted, then taken away.
            for (int n = 0; n < 12; n++)
            {
                Use(s, Slot(0), 2 + n, 1);
                left += ((System.Collections.ICollection)Field(s, "_remnants")).Count;
                ((System.Collections.IList)Field(s, "_remnants")).Clear();
            }
            return left;
        }
        Assert.Equal(4, Hits("LifeRemnantsPlayer"));
        Assert.Equal(0, Hits(null));

        int Kills(string? spirit)
        {
            var s = Fight(skill, 1, spirit, 1, null, null, [.. Enumerable.Range(0, 400).Select(n => Still(250 + n % 20 * 3, 100))]);
            for (int i = 0; i < 400; i++) WornStats.Call(s, "DamageMonster", i, 1000, 1.0);
            return s.Remnants.Count;
        }
        Assert.InRange(Kills("LifeRemnantsPlayer"), 70, 130);
        Assert.Equal(0, Kills(null));
    }

    // ---- Sorcery Ward ----

    [Theory]
    [Trait("Confirms", "SorceryWardPlayer")]
    [InlineData(1, 8.0)]
    [InlineData(20, 6.1)]
    public void Sorcery_Ward_takes_elemental_hits_and_is_full_again_after_its_delay(int level, double delay)
    {
        if (!Ready) return;
        InstanceSessionPoe2 With(string? spirit)
        {
            var s = Fight("ArmourBreakerPlayer", 1, spirit, level);
            s.CombatRules = true;      // Game_POE2_COMBAT_RULES=1, as every switch is run: a hit has types
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1000;
            s.BonusPlayerStats["base_evasion_rating"] = 500;
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            return s;
        }
        var ward = With("SorceryWardPlayer");
        int size = (int)((int)ward.PlayerArmour(1) * 0.3 + 0.5) + (int)((int)ward.PlayerEvasion(1) * 0.3 + 0.5);
        Assert.InRange(size, 400, 5000);
        Assert.Equal(size, ward.SorceryWardLeft(1));

        int Loses(InstanceSessionPoe2 s, int damage, Poe2DamageType type, double at)
        {
            int before = s.PlayerLife;
            Struck(s, damage, type, at);
            return before - s.PlayerLife;
        }
        int fire = Loses(With(null), 20, Poe2DamageType.Fire, 1), physical = Loses(With(null), 20, Poe2DamageType.Physical, 1);
        Assert.True(fire > 0 && physical > 0, $"{fire} {physical}");
        Assert.Equal(0, Loses(ward, 20, Poe2DamageType.Fire, 1));
        Assert.Equal(size - fire, ward.SorceryWardLeft(1));
        Assert.Equal(physical, Loses(ward, 20, Poe2DamageType.Physical, 1));       // elemental only
        Assert.Equal(size - fire, ward.SorceryWardLeft(1));
        // Another hit starts the delay anew.
        Loses(ward, 20, Poe2DamageType.Cold, 3);
        Assert.True(ward.SorceryWardLeft(3 + delay - 0.05) < size);
        Assert.Equal(size, ward.SorceryWardLeft(3 + delay + 0.05));

        // Ceremonial Ablution (node 6935): physical and chaos too.
        ward.BonusPlayerStats["sorcery_ward_applies_to_physical_chaos"] = 1;
        Assert.Equal(0, Loses(ward, 20, Poe2DamageType.Physical, 20));
        ward.BonusPlayerStats["aegis_+%_strength"] = 50;
        Assert.Equal(size * 150 / 100, ward.SorceryWardLeft(40));
        ward.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1_000_000;
        WornStats.Call(ward, "BuiltUpChanged", 40.0);
        Assert.Equal(7500, ward.SorceryWardLeft(40));      // the cap of 5000, then the 50 %
    }

    // Class Aegis: 0x1fb makes the action, 0x30e shows a hit (0x14174c3f0: 1, which effect, the angle) and ends it (0).
    [Theory]
    [InlineData(Poe2DamageType.Fire, 2)]
    [InlineData(Poe2DamageType.Cold, 1)]
    [InlineData(Poe2DamageType.Lightning, 3)]
    [InlineData(Poe2DamageType.Physical, -1)]     // the ward does not take it
    public void Sorcery_Ward_shows_the_hits_it_takes_once_it_is_opened(Poe2DamageType type, int effect)
    {
        if (!Ready) return;
        List<byte[]> Sent(string untried)
        {
            var s = Fight("ArmourBreakerPlayer", 1, "SorceryWardPlayer", 1);
            s.CombatRules = true;
            s.Untried = InstanceSessionPoe2.UntriedFrom(untried);
            WornStats.Set(s, "_wardAction", null!);          // it was told of while the world was made
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1000;
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            var sent = new List<byte[]>(s.Tick(1));
            s.HitTypes = new([(30, 15)], new Dictionary<string, Poe2HitTypes.VarietyHits>
            {
                ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()), null),
            });
            sent.AddRange(All<byte[]>(WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(20, 20, 2000, 7, 21391, 26777), 1.1, 0, false)));
            return [.. sent.Where(m => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m) is InstanceSkillsPoe2.DetachedActionId or InstanceSkillsPoe2.DetachedActionEventId)];
        }
        Assert.Empty(Sent("-all"));
        var shown = Sent("");
        Assert.Equal(effect < 0 ? 1 : 2, shown.Count);
        Assert.Equal(InstanceSkillsPoe2.DetachedActionId, System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(shown[0]));
        if (effect < 0) return;
        Assert.Equal([1, (byte)effect], shown[1][24..26]);
        Assert.Equal(30, shown[1].Length);
    }

    // ---- Future-Past (the amulet Hinekora's Will) ----

    [Theory]
    [Trait("Confirms", "FuturePastPlayer")]
    [InlineData(1, 8.0)]
    [InlineData(11, 9.0)]      // the level the amulet gives
    [InlineData(20, 9.9)]
    public void Future_Past_saves_the_player_from_a_hit_in_a_roll(int level, double undying)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "FuturePastPlayer", level, null, null, Still(400, 100_000_000));      // too far to strike by itself
        s.CombatRules = true;
        const double began = 0.1;
        Assert.Equal("foresight_downtime", s.Sight);
        Run(s, 1, began + 29.9);
        Assert.Equal("foresight_downtime", s.Sight);
        Run(s, began + 29.9, began + 30.6);
        Assert.Equal("foresight_ready", s.Sight);

        // A hit outside a roll changes nothing.
        Struck(s, 20, Poe2DamageType.Fire, 32);
        Assert.Equal("foresight_ready", s.Sight);
        int full = s.Sheet.MaximumLife;
        WornStats.Set(s, "_playerLife", full / 2);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), 33);
        Struck(s, 1_000_000, Poe2DamageType.Fire, 33.2);
        Assert.Equal("foresight_immortality", s.Sight);
        Assert.Equal(1, s.PlayerLife);                 // full, then the hit that cannot kill
        Struck(s, 1_000_000, Poe2DamageType.Fire, 33.2 + undying - 0.2);
        Assert.Equal(1, s.PlayerLife);
        Run(s, 33.2 + undying - 0.1, 33.2 + undying - 0.02);
        Assert.Equal("foresight_immortality", s.Sight);
        Run(s, 33.2 + undying + 0.01, 33.2 + undying + 0.1);
        Assert.Equal("foresight_downtime", s.Sight);
        Struck(s, 1_000_000, Poe2DamageType.Fire, 33.4 + undying);
        Assert.Equal(0, s.PlayerLife);
    }

    [Fact]
    public void A_pause_gathers_no_motes()
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "VirtuousBarrierPlayer", 1, second: "SparkPlayer");
        Run(s, 1, 4.3);
        Assert.Equal(2, s.Motes.Sum());
        PauseTimersPoe2Tests.Pause(s, 4.3, 34.3);
        Run(s, 34.3, 35.5);
        Assert.Equal(2, s.Motes.Sum());
        Run(s, 35.5, 36.5);                              // the third after its two seconds
        Assert.Equal(3, s.Motes.Sum());
    }

    // ---- Virtuous Barrier ----

    [Theory]
    [Trait("Confirms", "VirtuousBarrierPlayer")]
    [InlineData(1, 2.0)]
    [InlineData(20, 1.525)]
    public void Virtuous_Barrier_gathers_motes_by_the_gems_attributes_and_a_hit_takes_one(int level, double every)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "VirtuousBarrierPlayer", level, second: "SparkPlayer");
        var plain = Fight("ArmourBreakerPlayer", 1, null, level, second: "SparkPlayer");
        var gem = Gem("ArmourBreakerPlayer");
        int[] most = [(int)Math.Ceiling(gem.Strength * 2 / 100.0), (int)Math.Ceiling(gem.Dexterity * 2 / 100.0), (int)Math.Ceiling((gem.Intelligence + 100) * 2 / 100.0)];
        Assert.Equal((0, 0), (s.Motes.Sum(), plain.Motes.Sum()));
        int maximum = plain.Sheet.MaximumLife;
        Run(s, 1, 0.1 + every * 2 + 0.2);
        Assert.Equal(2, s.Motes.Sum());
        Run(s, 0.1 + every * 2 + 0.2, 20);
        Assert.Equal(most, s.Motes);
        Assert.True(s.Sheet.MaximumLife >= maximum + maximum * 2 * most[0] / 100 / 2, $"{s.Sheet.MaximumLife} of {maximum}");
        s.WasHit(20);
        Assert.Equal(most.Sum() - 1, s.Motes.Sum());
        // Essence of Virtue (node 11641): three more of each.
        s.BonusPlayerStats["base_maximum_number_of_gemling_barrier_stacks"] = 3;
        Run(s, 20, 60);
        Assert.Equal(most.Select(m => m + 3), s.Motes);
        Assert.True(s.PlayerEvasion(60) > plain.PlayerEvasion(60));
    }

    // ---- Pyromantic Pact ----

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "PyromanticPactPlayer")]
    [InlineData(1, 0.08)]
    [InlineData(20, 0.061)]
    public void Pyromantic_Pact_adds_fire_by_the_mana_held_and_costs_mana(int level, double share)
    {
        if (!Ready) return;
        (double Damage, int Cost) Cast(string? spirit, double held)
        {
            var s = Fight("IceNovaPlayer", 20, spirit, level);     // level 20: its damage is not lost in rounding
            s.BonusPlayerStats["base_maximum_mana"] = 1000;
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            int most = s.Sheet.MaximumMana;
            double damage = 0;
            int cost = 0;
            for (int n = 0; n < 60; n++)
            {
                WornStats.Set(s, "_playerMana", (int)(most * held));
                s.Tick(2 + n * 3 - 0.01);
                damage += Use(s, Slot(0), 2 + n * 3);
            }
            s.Arrange("mana", 200, "off");
            cost = InstanceGemsPoe2.SupportedCombat(Gem("IceNovaPlayer"), 20, [], (IReadOnlyDictionary<string, int>?)WornStats.Call(s, "SkillPlayerStats"))!.Mana;
            return (damage / 60, cost);
        }
        int maximum = 0;
        { var s = Fight("IceNovaPlayer", 1, null, level); s.BonusPlayerStats["base_maximum_mana"] = 1000; WornStats.Call(s, "BuiltUpChanged", 1.0); maximum = s.Sheet.MaximumMana; }
        foreach (var (held, twice) in new[] { (0.5, 1), (0.9, 2) })
        {
            var (without, with) = (Cast(null, held), Cast("PyromanticPactPlayer", held));
            Assert.InRange(with.Damage / without.Damage, 1 + ((int)(maximum * held) / 100 * 4 * twice) / 100.0 - 0.06, 1 + ((int)(maximum * held) / 100 * 4 * twice) / 100.0 + 0.06);
            Assert.InRange(with.Cost - without.Cost, maximum * share * twice - 1, maximum * share * twice + 1);
        }
    }

    // ---- Fire Spell on Hit and Spellslinger ----

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MetaCastFireSpellOnHitPlayer")]
    [InlineData(1, 1.0, 1.2)]
    [InlineData(20, 1.57, 5.0)]
    public void Melee_hits_gather_three_energy_and_cast_the_socketed_fire_spell_for_no_mana(int level, double generated, double increased)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "MetaCastFireSpellOnHitPlayer", level, socketed: "FireballPlayer");
        int needs = Gem("FireballPlayer").Effect.CastMs / 10;
        double at = 2, seen = 0;
        int casts = 0, hits = 0;
        uint inner = InstanceGemsPoe2.SocketedSkillId(1, 0);
        for (; hits < 200 && casts == 0; hits++, at += 1.5)
        {
            double before = s.EnergyOf(Slot(1));
            Use(s, Slot(0), at, 1.4);
            double gained = s.EnergyOf(Slot(1)) - before;
            if (gained < 0) casts++; else { Assert.InRange(gained, 3 * generated - 0.1, 3 * generated + 0.1); seen += gained; }
        }
        Assert.Equal(1, casts);
        Assert.InRange(seen + 3 * generated, needs, needs + 3 * generated);

        // The spell itself: 20 to 400 % increased damage, no mana; another element's spell is not triggered.
        double Triggered(string meta, string spell, out int mana)
        {
            var t = Fight("ArmourBreakerPlayer", 1, meta, level, socketed: spell);
            t.Arrange("mana", 0, "off");
            double dealt = 0;
            mana = 0;
            for (int n = 0; n < 80; n++)
            {
                WornStats.Set(t, "_playerMana", 40);
                int before = t.MonsterLife(0), had = t.PlayerMana;
                foreach (var m in All<byte[]>(WornStats.Call(t, "TriggerSpell", inner, Slot(1), 0, null, 2 + n * 3.0))) { }
                mana += had - t.PlayerMana;
                Run(t, 2 + n * 3.0, 4.9 + n * 3);
                dealt += before - t.MonsterLife(0);
            }
            return dealt / 80;
        }
        double ours = Triggered("MetaCastFireSpellOnHitPlayer", "FireballPlayer", out int paid), plain = Triggered("MetaElementalInvocationPlayer", "FireballPlayer", out int elsewhere);
        Assert.Equal(0, paid);
        Assert.True(elsewhere > 0);
        Assert.InRange(ours / plain, increased * 0.92, increased * 1.08);
        var other = Fight("ArmourBreakerPlayer", 1, "MetaCastFireSpellOnHitPlayer", 1, socketed: "IceNovaPlayer");
        Use(other, Slot(0), 2);
        Assert.Equal(0, other.EnergyOf(Slot(1)));
    }

    [Theory]
    [Trait("Confirms", "MetaSpellslingerPlayer")]
    [InlineData(1, 1.0)]
    [InlineData(20, 1.57)]
    public void Spellslinger_gathers_energy_by_the_cast_time_and_invokes(int level, double generated)
    {
        if (!Ready) return;
        var s = Fight("SparkPlayer", 1, "MetaSpellslingerPlayer", level, socketed: "IceNovaPlayer");
        double each = Gem("SparkPlayer").Effect.CastMs / 10.0 * 0.2 * generated;
        Use(s, Slot(0), 2, 1.4);
        Assert.InRange(s.EnergyOf(Slot(1)), each - 0.1, each + 0.1);
        double needs = Gem("IceNovaPlayer").Effect.CastMs / 10.0;
        int casts = (int)Math.Ceiling(needs / each);
        for (int n = 1; n < casts; n++) Use(s, Slot(0), 2 + n * 1.5, 1.4);
        double had = s.EnergyOf(Slot(1)), at = 2 + casts * 1.5;
        Run(s, at, at + 3);
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), at + 3);
        Run(s, at + 3, at + 4);
        Assert.True(s.MonsterLife(0) < before);
        Assert.InRange(s.EnergyOf(Slot(1)), had - needs * Math.Floor(had / needs) - 0.1, had - needs * Math.Floor(had / needs) + 0.1);   // its own spell gives none

        // An attack gives none; a curse, a spell of the older path, gives its cast time's.
        var hits = Fight("ArmourBreakerPlayer", 1, "MetaSpellslingerPlayer", level, socketed: "IceNovaPlayer", second: "DespairPlayer");
        Use(hits, Slot(0), 2);
        Assert.Equal(0, hits.EnergyOf(Slot(1)));
        Use(hits, Slot(2), 5);
        Assert.InRange(hits.EnergyOf(Slot(1)), Gem("DespairPlayer").Effect.CastMs / 50.0 * generated - 0.1, Gem("DespairPlayer").Effect.CastMs / 50.0 * generated + 0.1);
    }
}
