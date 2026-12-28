using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Demon Magus (InstanceSessionPoe2.DemonMagus.cs).</summary>
public class DemonMagusPoe2Tests : SpiritKitPoe2
{
    const string Magus = "DemonMagusPlayer";

    // The Magus is out with its spells, the monster `x` cells from the player's place, who does nothing.
    static InstanceSessionPoe2 WithMagus(int level, string spell, string? other = null, int x = 25, int spellLevel = 1, params (string Stat, int Value)[] stats) =>
        WithMinion(Magus, level, spell, other, x, spellLevel, stats);

    // The Keeper of the Flame needs what KeeperOfTheFlamePoe2Tests switches on.
    internal static InstanceSessionPoe2 WithMinion(string minion, int level, string spell, string? other = null, int x = 25, int spellLevel = 1, params (string Stat, int Value)[] stats)
    {
        List<SavedGem> gems = [new(Gem("RollingSlamPlayer").Hash, 1, 0), new(Gem(minion).Hash, level, 1), new(Gem(spell).Hash, spellLevel, 1, 0)];
        if (other is not null) gems.Add(new(Gem(other).Hash, 1, 1, 1));
        gems.AddRange(QualityOf(minion, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Still(200 + x, 1_000_000_000)]);
        s.BonusSpirit = 2000;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Arrange("wear", 0.01, Mace);
        s.Arrange("mana", 0.01, "on");
        Even(s);
        Run(s, 0.1, 1);
        Run(s, 1, 6);
        return s;
    }

    // What a monster loses in each hit of `seconds`, from second 6 on.
    internal static List<int> HitsOf(InstanceSessionPoe2 s, double seconds)
    {
        var hits = new List<int>();
        int life = s.MonsterLife(0);
        for (double t = 6; t < 6 + seconds; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < life) hits.Add(life - s.MonsterLife(0));
            life = s.MonsterLife(0);
        }
        return hits;
    }

    [Theory]
    [Trait("Confirms", "DemonMagusPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void It_casts_its_spell_as_a_minion_for_fifteen_percent_more_for_each_socketed_skill(int level)
    {
        if (!Ready) return;
        var one = WithMagus(level, "ArcPlayer", spellLevel: 20);
        Assert.Single(one.MinionsOf(Slot(1)));
        var hits = HitsOf(one, 12);
        double cast = Gem("ArcPlayer").Effect.CastMs / 1000.0;
        Assert.True(hits.Count >= 5, $"{hits.Count} hits");
        Assert.True(hits.Count <= 12 / cast + 1, $"{hits.Count} hits in casts of {cast} s");
        Assert.Single(hits.Distinct());

        var arc = Poe2Spells.Resolve(Gem("ArcPlayer").Effect, Gem("ArcPlayer").At(20)!.Combat)!.Main!.Hit;
        Assert.InRange(hits[0] / 1.15, arc.Sum(h => h.Minimum) - 1, arc.Sum(h => h.Maximum) + 1);

        // The player's own spell damage does not count, what he gives his minions does.
        Assert.Equal(hits[0], HitsOf(WithMagus(level, "ArcPlayer", spellLevel: 20, stats: ("spell_damage_+%", 300)), 6)[0]);
        Assert.InRange(HitsOf(WithMagus(level, "ArcPlayer", spellLevel: 20, stats: ("minion_damage_+%", 100)), 6)[0] / (double)hits[0], 1.9, 2.05);

        // A second skill in the gem: 30 % more in place of 15 %. One that it cannot cast, so that Arc's hits stay alone.
        var two = HitsOf(WithMagus(level, "ArcPlayer", "ArmourBreakerPlayer", spellLevel: 20), 6);
        Assert.True(Math.Abs(two[0] / (double)hits[0] - 1.30 / 1.15) < 0.02, $"{two[0]} for {hits[0]}");
    }

    [Theory]
    [Trait("Confirms", "DemonMagusPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_player_pays_half_the_mana_and_without_it_nothing_is_cast(int level)
    {
        if (!Ready) return;
        var s = WithMagus(level, "ArcPlayer", stats: ("mana_regeneration_rate_+%", -100_000));
        s.CombatRules = true;                                                // without them the regeneration goes on
        int half = Gem("ArcPlayer").At(1)!.Combat!.Mana / 2;
        Assert.True(half > 0);
        s.Arrange("mana", 6, "off");
        Run(s, 6, 9);                                                        // what was begun before is over
        WornStats.Set(s, "_playerMana", 2 * half);
        int life = s.MonsterLife(0), hits = 0;
        for (double t = 9; t < 20; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < life) hits++;
            life = s.MonsterLife(0);
        }
        Assert.InRange(hits, 2, 3);                                          // the third: a cast that was on its way at 9
        Assert.Equal(0, s.PlayerMana);
    }

    // Raging Spirits: "Fire Spells you or your Meta Minions use": a projectile's hit one, an area spell one for each 1.5 metres of radius, two at
    // most. Spirits of Solerai: one for a fire spell.
    [Theory]
    [Trait("Confirms", "DemonMagusPlayer")]
    [InlineData("RagingSpiritsPlayer", "FireballPlayer", 1, 1)]
    [InlineData("RagingSpiritsPlayer", "SolarOrbPlayer", 1, 1)]
    [InlineData("RagingSpiritsPlayer", "ArcPlayer", 1, 0)]
    [InlineData("SpiritsOfSoleraiPlayer", "FireballPlayer", 1, 1)]
    [InlineData("SpiritsOfSoleraiPlayer", "ArcPlayer", 1, 0)]
    public void Its_fire_spells_call_the_spirits_the_players_own_would(string spirits, string spell, int level, int each)
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior,
            [new(Gem("RollingSlamPlayer").Hash, 1, 0), new(Gem(Magus).Hash, level, 1), new(Gem(spell).Hash, 1, 1, 0), new(Gem(spirits).Hash, 11, 2)], [Still(225, 1_000_000_000)]);
        s.BonusSpirit = 2000;
        s.Arrange("mana", 0.01, "on");
        int came = 0, last = 0;
        for (double t = 0.1; t < 12; t += 1 / 60.0)
        {
            s.Tick(t);
            int now = s.MinionsOf(Slot(2)).Count;
            Assert.True(now - last <= Math.Max(1, each), $"{now - last} at once at {t}");
            came += Math.Max(0, now - last);
            last = now;
        }
        Assert.Single(s.MinionsOf(Slot(1)));
        if (each == 0) Assert.Equal(0, came);
        else Assert.True(came >= 3 && came <= 12 / (Gem(spell).Effect.CastMs / 1000.0) + 1, $"{came} came, {s.SpiritReserved} Spirit reserved, the enemy lost {1_000_000_000 - s.MonsterLife(0)}");
    }

    // Living Bomb: "Remnants you create can be collected from any distance", so the Magus has them. Selfless Remnants: "affect Allies in your Presence instead of
    // you when collected", the player among them within 4 metres of the Magus.
    [Theory]
    [Trait("Confirms", "DemonMagusPlayer")]
    [InlineData(1, null, 3, 0)]
    [InlineData(1, "SupportSelflessRemnantsPlayer", 3, 1)]
    [InlineData(20, "SupportSelflessRemnantsPlayer", 3, 1)]
    [InlineData(1, "SupportSelflessRemnantsPlayer", 8, 0)]
    public void Its_infusions_reach_the_player_only_by_Selfless_Remnants_within_its_Presence(int level, string? support, int metres, int infusions)
    {
        if (!Ready) return;
        var s = WithMagus(level, "LivingBombPlayer", support);
        object magus = WornStats.Call(s, "FindMinion", s.MinionsOf(Slot(1)).Single())!;
        uint bomb = InstanceGemsPoe2.SocketedSkillId(1, 0);
        Assert.NotNull(WornStats.Call(s, "MagusWith", bomb));
        var at = ((MonsterWalk)magus.GetType().GetField("Walk")!.GetValue(magus)!).Cell(6);
        s.Walk.Place(at.X - (int)(metres * 10 * 0.92), at.Y, 6);
        int before = s.Infusions(InfusionPoe2.Fire);
        s.LeaveInfusion(InfusionPoe2.Fire, (at.X + 60, at.Y), bomb, 6);
        s.Tick(6.01);
        Assert.Equal(infusions, s.Infusions(InfusionPoe2.Fire) - before);
    }

    // Fireball "Consumes a Fire Infusion": the player's stay for his own spells.
    [Fact]
    public void Its_spells_do_not_take_the_players_infusions()
    {
        if (!Ready) return;
        var s = WithMagus(1, "FireballPlayer");
        _ = s.GainInfusion(InfusionPoe2.Fire, 2, 6).ToList();
        Assert.NotEmpty(HitsOf(s, 6));
        Assert.Equal(2, s.Infusions(InfusionPoe2.Fire));
    }

    // SupportDemonMagusPlayer allows spells alone.
    [Fact]
    public void It_does_not_use_an_attack()
    {
        if (!Ready) return;
        Assert.Empty(HitsOf(WithMagus(1, "ArmourBreakerPlayer"), 8));
    }
}
