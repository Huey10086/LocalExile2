using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The meta gems that gather energy and trigger their spells, with the real gem data (InstanceSessionPoe2.TriggerGems.cs).</summary>
public class TriggerGemsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static readonly uint Meta = InstanceGemsPoe2.GemSkillId(1), Spell = InstanceGemsPoe2.SocketedSkillId(1, 0);
    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect);

    // Armour Breaker in slot 0, the meta gem in slot 1 with a level 1 spell in its first socket, against one monster beside the player.
    internal static InstanceSessionPoe2 Fight(string meta, string? spell = "SparkPlayer", int level = 1, MonsterRarity rarity = MonsterRarity.Rare, uint life = 1_000_000, string? second = null)
    {
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Armour Breaker" && g.Kind == Poe2Gems.SkillKind).Hash, 20, 0), new(Gem(meta).Hash, level, 1)];
        if (spell is not null) gems.Add(new(Gem(spell).Hash, 1, 1, 0));
        if (second is not null) gems.Add(new(Gem(second).Hash, 1, 2));
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(205, 200, life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [monster]);
        s.CombatRules = true;
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<byte[]>();
        for (double t = from; t < to; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        return sent;
    }

    static string Stat(string name) => (string)typeof(InstanceSessionPoe2).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
    static void Gain(InstanceSessionPoe2 s, string from, double units, double at, uint by = 0) => WornStats.Call(s, "GainEnergy", Stat(from), units, by, 0, at, null);
    static bool Triggers(IEnumerable<byte[]> sent) => sent.Any(m => m[0] == 0x01 && m[1] == 0xf9);

    [Fact]
    public void Cast_on_Critical_triggers_its_spell_at_the_energy_of_its_cast_time_and_loses_it_all()
    {
        if (!Ready) return;
        Assert.Equal(700, Gem("SparkPlayer").Effect.CastMs);
        var spark = Fight("MetaCastOnCritPlayer");
        Gain(spark, "EnergyOnCrit", 69, 1);
        Assert.Equal(69, spark.EnergyOf(Meta));                         // one energy per 10 ms: 70 at most
        Gain(spark, "EnergyOnCrit", 1, 1);
        Assert.Equal(0, spark.EnergyOf(Meta));
        int needs = Gem("IceNovaPlayer").Effect.CastMs / 10;
        var s = Fight("MetaCastOnCritPlayer", "IceNovaPlayer");
        Gain(s, "EnergyOnCrit", needs - 1, 1);
        Assert.Equal(needs - 1, s.EnergyOf(Meta));
        Assert.False(Triggers(Run(s, 1.01, 1.2)));
        int before = s.MonsterLife(0);
        Gain(s, "EnergyOnCrit", 5, 1.2);
        Assert.Equal(0, s.EnergyOf(Meta));
        var sent = Run(s, 1.2, 3);
        Assert.True(Triggers(sent) && s.MonsterLife(0) < before, $"triggered {Triggers(sent)}, life {before} to {s.MonsterLife(0)}");   // after the hit, at its monster
    }

    // What a triggered skill must leave as it is: the player's action in progress, when she may act again and until when her walk is held.
    // It must not go out as an action of hers either (0x1c8), or the client would play it as one.
    internal static void LeavesHerAction(InstanceSessionPoe2 s, double at, Func<IEnumerable<byte[]>> trigger, bool triggers = false)
    {
        (object?, object?, double) Now() => (SkillsEastWorldPoe2.Field(s, "_playerAction"), SkillsEastWorldPoe2.Field(s, "_attackFreeAt"), s.Walk.PausedUntil);
        var before = Now();
        List<byte[]> sent = [.. trigger()];
        Assert.Equal(before, Now());
        for (double t = at; t < at + 0.3; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        Assert.Equal(before, Now());
        if (triggers) Assert.True(Triggers(sent));
        Assert.DoesNotContain(sent, m => m.Length > 6 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionStartedId
            && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId);
    }

    internal static void WalkWest(InstanceSessionPoe2 s, double at)
    {
        var (x, y) = s.Walk.Cell(at);
        var w = new Protocol.Login.LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { -180, 0, x, y }) InstanceProtocol.CompactInt(w, v);
        s.Handle(w.U8(0).ToArray(), at);
        Assert.True(s.Walk.Walking);
    }

    // The lab's report named a Herald as what held a walk; it was the roll. No triggered spell holds one, neither while she walks nor
    // while an attack of her own does.
    [Theory]
    [InlineData("MetaCastOnCritPlayer", "EnergyOnCrit")]
    [InlineData("MetaCastOnDodgePlayer", "EnergyOnDodge")]
    [InlineData("MetaCastOnElementalAilmentPlayer", "EnergyOnShock")]
    public void A_triggered_spell_is_no_action_of_hers(string meta, string source)
    {
        if (!Ready) return;
        var s = Fight(meta, "IceNovaPlayer");
        IEnumerable<byte[]> Trigger(double at) { Gain(s, source, 1000, at); return []; }
        WalkWest(s, 2);
        int x = s.Walk.Cell(2.1).X;
        LeavesHerAction(s, 2.1, () => Trigger(2.1), triggers: true);
        Assert.True(s.Walk.Cell(2.4).X < x);

        s = Fight(meta, "IceNovaPlayer");
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 2);
        Assert.True((double)SkillsEastWorldPoe2.Field(s, "_attackFreeAt")! > 2.45);
        LeavesHerAction(s, 2.1, () => Trigger(2.1), triggers: true);
    }

    // A triggered spell deals what the same spell cast by hand does, less the gem's 20 %.
    [Theory]
    [InlineData("IceNovaPlayer")]
    [InlineData("FireballPlayer")]
    public void A_triggered_spell_deals_a_fifth_less_than_one_cast_by_hand(string spell)
    {
        if (!Ready) return;
        int Dealt(bool triggered)
        {
            var s = Fight("MetaCastOnCritPlayer", spell, second: spell);
            int before = s.MonsterLife(0);
            if (triggered) Gain(s, "EnergyOnCrit", 1000, 1.2);
            else s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(2), s.MonsterId(0), 205, 200), 1.2);
            s.Handle(Convert.FromHexString("01AC00"), 1.3);
            Run(s, 1.3, 6);
            return before - s.MonsterLife(0);
        }
        int hand = Dealt(false), own = Dealt(true);
        Assert.True(hand > 0 && own > 0 && own < hand, $"by hand {hand}, triggered {own}");
    }

    [Fact]
    public void Energy_comes_only_to_the_gem_that_names_its_source_and_never_from_a_triggered_skill()
    {
        if (!Ready) return;
        var s = Fight("MetaCastOnCritPlayer");
        Gain(s, "EnergyOnFreeze", 1, 1);
        Gain(s, "EnergyOnCrit", 10, 1, by: Spell);
        Assert.Equal(0, s.EnergyOf(Meta));
        var ailments = Fight("MetaCastOnElementalAilmentPlayer");
        Gain(ailments, "EnergyOnShock", 2, 1);
        Gain(ailments, "EnergyOnIgnite", 3, 1);
        Gain(ailments, "EnergyOnFreeze", 1, 1);
        Assert.Equal(2 + 3 + 10, ailments.EnergyOf(Meta));
    }

    [Fact]
    public void Level_20_generates_more_energy()
    {
        if (!Ready) return;
        var s = Fight("MetaCastOnCritPlayer", level: 20);
        Gain(s, "EnergyOnCrit", 10, 1);
        Assert.Equal(15.7, s.EnergyOf(Meta), 2);                        // energy_generated_+% 57
    }

    // One use a cast time's energy each, as often as there is enough; the rest stays.
    [Fact]
    public void An_Invocation_spends_its_energy_by_hand()
    {
        if (!Ready) return;
        var s = Fight("MetaElementalInvocationPlayer");
        var use = PresetWorldPoe2.UseOn(Meta, s.MonsterId(0), 205, 200);
        Assert.Empty(s.Handle(use, 1));                                 // no energy: nothing, and it stays on
        Gain(s, "EnergyOnFreeze", 15, 1);                               // 150
        Assert.Equal(150, s.EnergyOf(Meta));
        var sent = s.Handle(use, 1.1);
        Assert.Equal(2, sent.Count(m => m[0] == 0x01 && m[1] == 0xf9));
        Assert.Equal(10, s.EnergyOf(Meta));
        Gain(s, "EnergyOnFreeze", 1000, 1.2);
        Assert.Equal(500, s.EnergyOf(Meta));                            // the maximum
    }

    // A hit's own ailments: ten energy a Power for a freeze, one for a shock, an ignite's by its share of the threshold.
    [Theory]
    [InlineData(Poe2DamageType.Cold, true)]
    [InlineData(Poe2DamageType.Cold, false)]
    [InlineData(Poe2DamageType.Lightning, true)]
    [InlineData(Poe2DamageType.Fire, true)]
    public void Freezing_shocking_and_igniting_feed_the_gem(Poe2DamageType type, bool bar)
    {
        if (!Ready) return;
        double Fed(uint skill)
        {
            var s = Fight("MetaElementalInvocationPlayer", rarity: MonsterRarity.Normal);
            s.HitTypes = new([.. Enumerable.Repeat((1000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());
            s.StunBar = bar;
            WornStats.Call(s, "ApplyHitAilments", skill, (Func<string, int>)(_ => 0), (Func<string, bool>)(flag => flag == "always_ignite"), new SkillModifiers(), 0,
                (IReadOnlyList<(Poe2DamageType, int)>)[(type, 100_000)], 1.0, false);
            return s.EnergyOf(Meta);
        }
        double power = Poe2FlaskRules.MonsterPower(MonsterRarity.Normal), fed = Fed(InstanceGemsPoe2.GemSkillId(0));
        Assert.Equal(type == Poe2DamageType.Cold ? 10 * power : power, fed, 6);          // an ignite of many times the threshold counts for one
        Assert.Equal(0, Fed(Spell));                                    // a triggered skill's gives none
    }

    [Fact]
    public void An_enemys_hit_on_the_energy_shield_feeds_Barrier_Invocation()
    {
        if (!Ready) return;
        var s = Fight("MetaBarrierInvocationPlayer");
        WornStats.Call(s, "GainBarrierEnergy", 250, 0, 1.0);
        Assert.Equal(25, s.EnergyOf(Meta));
    }

    [Theory]
    [InlineData(MonsterRarity.Normal)]
    [InlineData(MonsterRarity.Rare)]
    public void A_melee_kill_feeds_Reapers_Invocation_by_the_enemys_Power(MonsterRarity rarity)
    {
        if (!Ready) return;
        var s = Fight("MetaReapersInvocationPlayer", rarity: rarity, life: 1);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.1);
        Run(s, 1.1, 4);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(Math.Min(500, 30 * Poe2FlaskRules.MonsterPower(rarity)), s.EnergyOf(Meta));
    }

    // A critical hit of many times the ailment threshold gives the monster's Power and no more (patch notes 1.0.0, from the web).
    [Fact]
    public void A_critical_hit_gives_at_most_the_enemys_Power()
    {
        if (!Ready) return;
        var s = Fight("MetaCastOnCritPlayer", "IceNovaPlayer", rarity: MonsterRarity.Unique, life: 100_000_000);
        s.HitTypes = new([.. Enumerable.Repeat((0, 1), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());      // an ailment threshold of 1
        for (double at = 1; at < 200; at += 2.5)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
            Run(s, at + 0.1, at + 2.4);
            if (!s.LastAttackCritical) continue;
            Assert.Equal(Poe2FlaskRules.MonsterPower(MonsterRarity.Unique), s.EnergyOf(Meta), 6);      // 20 of the 100 it needs
            return;
        }
        Assert.Fail("no strike was critical");
    }

    // The hits themselves: over many strikes some are critical, and only then there is energy.
    [Fact]
    public void Critical_strikes_feed_Cast_on_Critical()
    {
        if (!Ready) return;
        var s = Fight("MetaCastOnCritPlayer", rarity: MonsterRarity.Unique, life: 100_000_000);
        s.HitTypes = new([.. Enumerable.Repeat((0, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());   // an ailment threshold of 1000
        bool critical = false, fed = false;
        for (double at = 1; at < 200 && !fed; at += 2.5)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
            fed = Triggers(Run(s, at + 0.1, at + 2.4)) || s.EnergyOf(Meta) > 0;
            critical |= s.LastAttackCritical;
            Assert.True(critical == fed, $"strike {at}: critical {critical}, energy {s.EnergyOf(Meta)}, life {s.MonsterLife(0)}, threshold {s.MonsterAilmentThreshold(0)}");
        }
        Assert.True(fed);
    }

    // active_skill_energy_generated_+%_final of the skill that did it.
    [Theory]
    [InlineData("FlameWallPlayer", 0.5)]
    [InlineData("SolarOrbPlayer", 0.5)]
    [InlineData("IncineratePlayer", 0.02)]
    [InlineData("SparkPlayer", 1)]
    public void A_skill_gives_the_energy_its_own_data_leaves_it(string by, double share)
    {
        if (!Ready) return;
        var s = Fight("MetaElementalInvocationPlayer", second: by);
        Gain(s, "EnergyOnFreeze", 10, 1, by: InstanceGemsPoe2.GemSkillId(2));
        Assert.Equal(100 * share, s.EnergyOf(Meta), 6);
    }

    // "Modifiers to Total use time are treated as though they were double the value" (KeywordPopups Energy): Spark's 700 ms with 0.1 s
    // more ask for 90, not 80.
    [Fact]
    public void Added_total_cast_time_counts_double_for_the_energy()
    {
        if (!Ready) return;
        var s = Fight("MetaCastOnCritPlayer");
        s.BonusPlayerStats["total_cast_time_+_ms"] = 100;
        Gain(s, "EnergyOnCrit", 89, 1);
        Assert.Equal(89, s.EnergyOf(Meta));
        Gain(s, "EnergyOnCrit", 1, 1);
        Assert.Equal(0, s.EnergyOf(Meta));
    }
}
