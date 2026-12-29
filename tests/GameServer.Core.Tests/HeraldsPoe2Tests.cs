using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a kill sets off with a Herald on, with the real gem data (InstanceSessionPoe2.Heralds.cs), and Archmage and
/// Ghost Dance. Each is compared with the same fight without the gem or without its condition.</summary>
public class HeraldsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    static Poe2Monster Still(int x, uint life, int y = 200) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };

    // A mace's Armour Breaker in slot 0 and the Herald in slot 1.
    static InstanceSessionPoe2 Fight(string? herald, int level, params Poe2Monster[] monsters) => Fight([], herald, level, monsters);

    static InstanceSessionPoe2 Fight((string Stat, int Value)[] bonus, string? herald, int level, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Armour Breaker" && g.Kind == Poe2Gems.SkillKind).Hash, 20, 0)];
        if (herald is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == herald).Hash, level, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, monsters);
        foreach (var (stat, value) in bonus) s.BonusPlayerStats[stat] = value;
        s.Arrange("wear", 0.01, Mace);
        if (herald == "GhostDancePlayer") s.Arrange("wear", 0.01, Robe);          // for its energy shield
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    static string Mace => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static string Robe => PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.Armour is { Armour: 0, Evasion: 0 } && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.Armour!.EnergyShield).ThenBy(t => t.Row).First().Id;

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static void Strike(InstanceSessionPoe2 s, double at, double until)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, until);
    }

    // Apocalypse, "Herald Skills have +{0}% to Critical Hit Chance" in hundredths: part of the base (0x142740818, asked for skill_is_herald_skill).
    [Theory]
    [InlineData("HeraldOfIcePlayer", 0)]
    [InlineData("HeraldOfIcePlayer", 50)]
    [InlineData("HeraldOfAshPlayer", 0)]
    public void Heralds_have_more_critical_chance_in_their_base(string herald, int increased)
    {
        if (!Ready) return;
        const string stat = "additional_critical_strike_chance_permyriad_with_herald_skills";
        double[] Of(int value)
        {
            var s = Fight([(stat, value), ("critical_strike_chance_+%", increased)], herald, 20);
            return [.. new[] { 0, 1 }.Select(slot => s.PlayerAttackCriticalChance(InstanceGemsPoe2.GemSkillId(slot), 1))];
        }
        var (without, with) = (Of(0), Of(800));
        Assert.Equal(without[0], with[0], 6);           // the mace's own strike has nothing of it
        Assert.InRange(with[1] - without[1], 8 * (1 + increased / 100.0) - 0.011, 8 * (1 + increased / 100.0) + 0.011);
    }

    // Far enough from the strike, near enough to the one that dies (12 units of radius are 13 cells at least).
    static readonly Poe2Monster Next = Still(214, 1_000_000), Distant = Still(260, 1_000_000);

    [Theory]
    [Trait("Confirms", "HeraldOfAshPlayer")]
    [InlineData(1, 0.30)]
    [InlineData(20, 0.49)]
    public void Herald_of_Ash_ignites_for_its_share_of_the_overkill(int level, double share)
    {
        if (!Ready) return;
        var s = Fight("HeraldOfAshPlayer", level, Still(205, 1), Next, Distant);
        Strike(s, 1, 2.5);
        Assert.Equal(0, s.MonsterLife(0));
        // "Ignites as though dealing {0}% of Overkill damage": 20 % of it a second, for 5 s.
        Assert.Equal((int)Math.Round(s.LastOverkill * share, MidpointRounding.AwayFromZero) * 0.2, s.MonsterSpellDot(1), 3);
        Assert.True(s.LastOverkill > 100);
        double rate = s.MonsterSpellDot(1);
        Run(s, 2.5, 8);
        Assert.InRange(1_000_000 - s.MonsterLife(1), 5 * rate - 3, 5 * rate + 3);      // no hit beside it
        Assert.Equal(1_000_000, s.MonsterLife(2));
    }

    [Theory]
    [Trait("Confirms", "HeraldOfAshPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Herald_of_Ash_needs_its_share_of_the_life_as_overkill(int level)
    {
        if (!Ready) return;
        var plain = Fight("HeraldOfAshPlayer", level, Still(205, 1), Next);
        Strike(plain, 1, 2.5);
        int blow = plain.LastOverkill + 1;
        foreach (var (left, ignites) in new[] { (0.75, true), (0.90, false) })          // 25 % and 10 % of the maximum life over
        {
            var s = Fight("HeraldOfAshPlayer", level, Still(205, (uint)blow), Next);
            s.LeaveMonsterLife(0, (int)(blow * left));
            Strike(s, 1, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.Equal(ignites, s.MonsterSpellDot(1) > 0);
        }
    }

    // Doomsayer: how far from the one that shatters the explosion still reaches, by monsters a cell apart.
    [Theory]
    [InlineData(25)]
    [InlineData(300)]
    public void A_nodes_herald_area_widens_Herald_of_Ices_explosion(int more)
    {
        if (!Ready) return;
        int Far(int value)
        {
            var s = Fight([("area_of_effect_+%_with_herald_skills", value)], "HeraldOfIcePlayer", 1, [Still(205, 1), .. Enumerable.Range(1, 50).Select(k => Still(205, 1_000_000, 200 + k))]);
            s.FreezeMonster(0, 10);
            Strike(s, 1, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            return Enumerable.Range(1, 50).Where(k => s.MonsterLife(k) < 1_000_000).Max();
        }
        int plain = Far(0), wide = Far(more);
        Assert.InRange(plain, 10, 24);
        Assert.True(wide > plain);
        Assert.Equal(plain * Math.Sqrt(1 + more / 100.0), wide, 2.5);
    }

    [Theory]
    [Trait("Confirms", "HeraldOfIcePlayer")]
    [InlineData(1, 0.70)]
    [InlineData(20, 2.86)]
    public void Herald_of_Ice_explodes_a_shattered_enemy_for_its_share_of_the_weapon(int level, double share)
    {
        if (!Ready) return;
        int Hurt(string? herald, bool frozen)
        {
            var s = Fight(herald, level, Still(205, 1), Next, Distant);
            if (frozen) s.FreezeMonster(0, 10);
            Strike(s, 1, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.Equal(1_000_000, s.MonsterLife(2));
            return 1_000_000 - s.MonsterLife(1);
        }
        Assert.Equal(0, Hurt("HeraldOfIcePlayer", frozen: false));
        Assert.Equal(0, Hurt(null, frozen: true));
        var weapon = Fight(null, 1, Next);
        var (low, high) = weapon.MainHandRange();
        Assert.True(low > 10);
        double critical = 1 + weapon.PlayerAttackCriticalBonus(1) / 100.0;
        Assert.InRange(Hurt("HeraldOfIcePlayer", frozen: true), low * share - 1, high * share * critical + 1);
    }

    [Theory]
    [Trait("Confirms", "HeraldOfThunderPlayer")]
    [InlineData(1, 2, 0.30)]
    [InlineData(20, 3, 1.22)]
    public void Herald_of_Thunder_releases_bolts_with_the_next_hits_after_a_shocked_kill(int level, int bolts, double share)
    {
        if (!Ready) return;
        int Hurt(string? herald, bool shocked)
        {
            // The first dies, then the second one is struck; the third stands by the second, out of the strike.
            var s = Fight(herald, level, Still(205, 1), Still(205, 1_000_000, 202), Still(214, 1_000_000, 202));
            if (shocked) s.ShockMonster(0, 10);
            Strike(s, 1, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            for (int k = 0; k < 5; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(1), 205, 202), 3 + 2 * k);
                s.Handle(Convert.FromHexString("01AC00"), 3.1 + 2 * k);
                Run(s, 3.1 + 2 * k, 5 + 2 * k);
            }
            return 1_000_000 - s.MonsterLife(2);
        }
        Assert.Equal(0, Hurt("HeraldOfThunderPlayer", shocked: false));
        Assert.Equal(0, Hurt(null, shocked: true));
        var (low, high) = Fight(null, 1, Next).MainHandRange();
        // That share of the weapon, for the next two or three hits: not for the five (each apart and the mean: the next test).
        Assert.InRange(Hurt("HeraldOfThunderPlayer", shocked: true), bolts * low * share - bolts, bolts * high * share * 2 + bolts);
    }

    [Theory]
    [Trait("Confirms", "HeraldOfThunderPlayer")]
    [InlineData(1, 2, 0.30)]
    [InlineData(20, 3, 1.22)]
    public void Herald_of_Thunders_bolts_are_lightning_that_neither_misses_nor_shocks(int level, int bolts, double share)
    {
        if (!Ready) return;
        // The third stands out of the strikes; the fourth past the bolts' 10 units.
        var s = Fight("HeraldOfThunderPlayer", level, Still(205, 1), Still(205, 1_000_000, 202), Still(214, 1_000_000, 202), Still(224, 1_000_000, 202));
        s.ShockMonster(0, 10);
        Strike(s, 1, 2.5);
        Assert.Equal(bolts, s.ThunderHits);
        for (int k = 1; k <= 5; k++)
        {
            int before = s.MonsterLife(2);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(1), 205, 202), 1 + 2 * k);
            s.Handle(Convert.FromHexString("01AC00"), 1.1 + 2 * k);
            Run(s, 1.1 + 2 * k, 3 + 2 * k);
            Assert.Equal(k <= bolts, s.MonsterLife(2) < before);
            Assert.Equal(Math.Max(0, bolts - k), s.ThunderHits);
        }
        Assert.Equal(1_000_000, s.MonsterLife(3));

        // Many of them at one that has all the armour and evasion there can be: neither counts for lightning that cannot be evaded.
        var hard = Still(214, 2_000_000_000, 202) with { LevelStats = new(60, 1000, 0, 0, 0, 1_000_000, 1_000_000) };
        s = Fight([("base_chance_to_shock_%", 100), ("shock_chance_+%", 100_000_000)], "HeraldOfThunderPlayer", level, Still(205, 1), hard);
        s.CombatRules = true;
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(0.99);           // no critical hits
        const int hits = 400;
        for (int k = 0; k < hits; k++)
        {
            WornStats.Set(s, "_thunderHits", 1);
            WornStats.Call(s, "ReleaseThunder", (210, 202), 2.0);
        }
        var (low, high) = s.MainHandRange();
        Assert.InRange((2_000_000_000 - s.MonsterLife(1)) / (double)hits / ((low + high) / 2.0 * share), 0.96, 1.04);
        Assert.False(s.HasBuff(s.MonsterId(1), "shocked", 2));
    }

    [Fact]
    public void A_Heralds_hit_does_not_hold_her_walk()
    {
        if (!Ready) return;
        var s = Fight("HeraldOfThunderPlayer", 1, Still(205, 1), Still(214, 1_000_000, 202));
        s.ShockMonster(0, 10);
        Strike(s, 1, 4);                                    // the shocked kill; the strike is over
        Assert.True(s.ThunderHits > 0);
        TriggerGemsPoe2Tests.WalkWest(s, 4);
        int before = s.MonsterLife(1);
        TriggerGemsPoe2Tests.LeavesHerAction(s, 4.1, () => [.. (IEnumerable<byte[]>)WornStats.Call(s, "ReleaseThunder", (210, 202), 4.1)!]);
        Assert.True(s.MonsterLife(1) < before);
    }

    // Where the effect objects of a model are made.
    static int Shown(IEnumerable<byte[]> sent, string model) => sent.Count(m => m.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(model)) >= 0);

    [Fact]
    public void Herald_of_Thunder_shows_one_bolt_a_release_where_it_struck_and_sounds_as_it_gets_ready()
    {
        if (!Ready || !SkillObjectPoe2.Enabled) return;
        // Within 10 units of (210, 202): the second and the third; the fourth is not, the first is dead.
        var s = Fight("HeraldOfThunderPlayer", 1, Still(205, 1), Still(205, 1_000_000, 202), Still(214, 1_000_000, 202), Still(224, 1_000_000, 202));
        s.ShockMonster(0, 10);
        Strike(s, 1, 2.5);
        var ready = ((IEnumerable<byte[]>)WornStats.Call(s, "RemoveBuff", s.PlayerId, "herald_of_thunder_active")!).Concat((IEnumerable<byte[]>)WornStats.Call(s, "ArmThunder", 2.8)!).ToList();
        Assert.Equal(1, Shown(ready, InstanceSessionPoe2.ThunderReadySound));
        Assert.Equal(0, Shown((IEnumerable<byte[]>)WornStats.Call(s, "ArmThunder", 2.9)!, InstanceSessionPoe2.ThunderReadySound));   // it is ready already
        WornStats.Set(s, "_thunderHits", 1);
        Assert.Equal(1, Shown((IEnumerable<byte[]>)WornStats.Call(s, "ReleaseThunder", (210, 202), 3.0)!, InstanceSessionPoe2.ThunderBoltModel));
        Assert.Equal(0, Shown((IEnumerable<byte[]>)WornStats.Call(s, "ReleaseThunder", (210, 202), 3.1)!, InstanceSessionPoe2.ThunderBoltModel));
    }

    [Theory]
    [InlineData("HeraldOfIcePlayer", InstanceSessionPoe2.IceModel)]
    [InlineData("HeraldOfAshPlayer", InstanceSessionPoe2.AshModel)]
    [InlineData("HeraldOfBloodPlayer", InstanceSessionPoe2.BloodModel)]
    public void A_heralds_explosion_is_shown_once_at_the_dead_enemy(string herald, string model)
    {
        if (!Ready || !SkillObjectPoe2.Enabled) return;
        int Count(string? with)
        {
            var s = Fight(with, 1, Still(205, 10), Next);
            if (herald == "HeraldOfIcePlayer") s.FreezeMonster(0, 10);
            if (herald == "HeraldOfBloodPlayer") { s.BleedMonster(0, 1, 4, 1); for (double t = 1; t < 3; t += 1 / 30.0) s.Tick(t); }
            var sent = new List<byte[]>(s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 3.5));
            sent.AddRange(s.Handle(Convert.FromHexString("01AC00"), 3.6));
            for (double t = 3.6; t < 6; t += 1 / 30.0) sent.AddRange(s.Tick(t));
            Assert.Equal(0, s.MonsterLife(0));
            return Shown(sent, model);
        }
        Assert.Equal(0, Count(null));
        Assert.Equal(1, Count(herald));
    }

    [Theory]
    [Trait("Confirms", "HeraldOfBloodPlayer")]
    [InlineData(1, 4, 6, 7)]
    [InlineData(20, 107, 160, 26)]
    public void Herald_of_Blood_explodes_what_lost_blood(int level, int low, int high, int magnitude)
    {
        if (!Ready) return;
        int Hurt(string? herald, bool bleeding)
        {
            var s = Fight(herald, level, Still(205, 100_000), Next, Distant);
            if (bleeding) s.BleedMonster(0, 10_000, 4, 1);
            Run(s, 1, 6);
            double blood = s.MonsterBloodLoss(0);
            Assert.Equal(bleeding ? 40_000 : 0, blood, 300.0);
            Assert.Equal(magnitude * (herald is null ? 0 : 1), s.PlayerStatBag().GetValueOrDefault("base_bleeding_effect_+%"));
            s.LeaveMonsterLife(0, 1);
            Strike(s, 6, 8);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.Equal(1_000_000, s.MonsterLife(2));
            return 1_000_000 - s.MonsterLife(1);
        }
        Assert.Equal(0, Hurt("HeraldOfBloodPlayer", bleeding: false));
        Assert.Equal(0, Hurt(null, bleeding: true));
        // 15 % of 40000 beside its own damage (twice that when it is critical).
        Assert.InRange(Hurt("HeraldOfBloodPlayer", bleeding: true), 6000 - 50 + low, 6000 + 50 + 2 * high);
    }

    [Theory]
    [Trait("Confirms", "HeraldOfPlaguePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Herald_of_Plague_spreads_each_poison_to_the_enemies_near_and_never_back(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Killed(string? herald)
        {
            var s = Fight(herald, level, Still(205, 1_000_000), Still(212, 1_000_000), Still(214, 1_000_000), Distant);
            s.PoisonMonster(0, 500, 4, 1);
            s.LeaveMonsterLife(0, 1);
            Run(s, 1, 1.5);                                                     // the poison itself kills it
            Assert.Equal(0, s.MonsterLife(0));
            return s;
        }
        var none = Killed(null);
        Assert.Equal(0, none.MonsterSpellDot(1));
        var on = Killed("HeraldOfPlaguePlayer");
        Assert.Equal((500, 500, 0), ((int)on.MonsterSpellDot(1), (int)on.MonsterSpellDot(2), (int)on.MonsterSpellDot(3)));
        on.LeaveMonsterLife(1, 1);
        Run(on, 1.5, 2);
        Assert.Equal(0, on.MonsterLife(1));
        Assert.Equal(500, on.MonsterSpellDot(2), 3);                            // it had this one: no second
        Run(on, 2, 7);
        Assert.InRange(1_000_000 - on.MonsterLife(2), 1950, 2050);              // its 4 s
    }

    // skill_spreads_each_poison_X_times_across_available_targets_when_spreading_poisons: 3 at level 1, 5 at level 20.
    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void Herald_of_Plague_spreads_each_poison_to_so_many(int level, int spread)
    {
        if (!Ready) return;
        var s = Fight("HeraldOfPlaguePlayer", level, [Still(205, 1_000_000), .. Enumerable.Range(0, 7).Select(k => Still(212, 1_000_000, 197 + k))]);
        s.PoisonMonster(0, 500, 4, 1);
        s.LeaveMonsterLife(0, 1);
        Run(s, 1, 1.5);
        Assert.Equal(spread, Enumerable.Range(1, 7).Count(i => s.MonsterSpellDot(i) > 0));
    }

    [Theory]
    [Trait("Confirms", "HeraldOfPlaguePlayer")]
    [InlineData(1, 0.10)]
    [InlineData(20, 0.29)]
    public void Herald_of_Plague_hinders_with_its_chance(int level, double chance)
    {
        if (!Ready) return;
        int hindered = 0;
        const int Kills = 400;
        var s = Fight("HeraldOfPlaguePlayer", level, [.. Enumerable.Range(0, Kills).Select(k => Still(205 + 40 * (k % 20), 1_000_000, 200 + 40 * (k / 20))),
            .. Enumerable.Range(0, Kills).Select(k => Still(210 + 40 * (k % 20), 1_000_000, 200 + 40 * (k / 20)))]);
        SceneSetup.SeesAll(s, 1);       // 400 kills at once lie wider than her sight
        for (int k = 0; k < Kills; k++) { s.PoisonMonster(k, 500, 4, 1); s.LeaveMonsterLife(k, 1); }
        Run(s, 1, 1.5);
        for (int k = Kills; k < 2 * Kills; k++) if (s.MonsterHindered(k, 1.5) < 1) { hindered++; Assert.Equal(0.7, s.MonsterHindered(k, 1.5), 3); }
        double spread = 4 * Math.Sqrt(chance * (1 - chance) / Kills);
        Assert.InRange(hindered / (double)Kills, chance - spread, chance + spread);
    }

    // ---- Archmage ----

    static (double Damage, int Cost, int Mana) Cast(string spell, string? spirit, int level)
    {
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == spell).Hash, 10, 0)];
        if (spirit is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == spirit).Hash, level, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress, gems, [Next]);
        Run(s, 0.1, 1);
        return (s.SpellMeanDamage(InstanceGemsPoe2.GemSkillId(0), 1), s.SkillManaCost(InstanceGemsPoe2.GemSkillId(0)), s.PlayerMaximumMana);
    }

    [Theory]
    [Trait("Confirms", "ArchmagePlayer")]
    [InlineData(1, 800)]
    [InlineData(20, 610)]
    public void Archmage_adds_lightning_and_cost_by_the_maximum_mana(int level, int permyriad)
    {
        if (!Ready) return;
        var (plain, cost, mana) = Cast("FireballPlayer", null, 1);
        var (more, dearer, same) = Cast("FireballPlayer", "ArchmagePlayer", level);
        Assert.Equal(mana, same);
        Assert.True(mana > 400 && plain > 10, $"{mana} {plain}");
        Assert.InRange(more / plain, 1 + mana / 100 * 0.04 - 0.02, 1 + mana / 100 * 0.04 + 0.02);
        Assert.Equal(cost + (int)(mana * permyriad / 10000.0 + 0.5), dearer);
    }

    [Fact]
    [Trait("Confirms", "ArchmagePlayer")]
    public void Archmage_leaves_a_channelled_spell_as_it_is()
    {
        if (!Ready) return;
        Assert.Equal(Cast("FlameblastPlayer", null, 1), Cast("FlameblastPlayer", "ArchmagePlayer", 20));
    }

    // ---- Ghost Dance ----

    // "Supported Skills have {0}% increased Cooldown Recovery Rate": Ghost Dance's interval has cooldown_recovery_modifiers_also_apply_to_repeat_interval.
    [Theory]
    [Trait("Confirms", "SupportCooldownRecoveryPlayerTwo")]
    [InlineData(0, 12 / 1.4)]
    [InlineData(60, 12 / 2.0)]        // with the player's own, in one sum
    public void Ghost_Dance_gains_its_shrouds_faster_with_the_supports_cooldown_recovery(int own, double every)
    {
        if (!Ready) return;
        SupportProof.Of("Cooldown Recovery II", "support_cooldown_reduction_cooldown_recovery_+%");
        uint Hash(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect).Hash;
        double First(params SavedGem[] support)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Hash("GhostDancePlayer"), 1, 1), .. support], [Distant]);
            if (own != 0) s.BonusPlayerStats["base_cooldown_speed_+%"] = own;
            for (double t = 0; t < 14; t += 1 / 60.0) { s.Tick(t); if (s.GhostShrouds > 0) return t; }
            return double.NaN;
        }
        double with = First(new SavedGem(Hash("SupportCooldownRecoveryPlayerTwo"), 1, 1, 0)), without = First();
        Assert.InRange(with, every - 0.05, every + 0.1);
        Assert.InRange(without, 12 / (1 + own / 100.0) - 0.05, 12 / (1 + own / 100.0) + 0.1);
    }

    [Theory]
    [Trait("Confirms", "GhostDancePlayer")]
    [InlineData(1, 12)]
    [InlineData(20, 10.1)]
    public void Ghost_Dance_gains_its_shrouds_and_restores_energy_shield_from_evasion(int level, double every)
    {
        if (!Ready) return;
        var s = Fight([("base_evasion_rating", 1000)], "GhostDancePlayer", level, Distant);
        Run(s, 1, every - 0.3);
        Assert.Equal(0, s.GhostShrouds);
        Run(s, every - 0.3, every + 1.2);
        Assert.Equal(1, s.GhostShrouds);
        Run(s, every + 1.2, 5 * every);
        Assert.Equal(3, s.GhostShrouds);

        double at = 5 * every, evasion = s.PlayerEvasion(at);
        Assert.True(evasion >= 1000 && s.PlayerEnergyShield > 100, $"{evasion} {s.PlayerEnergyShield}");
        s.LeaveEnergyShield(0, at);
        s.WasHit(at);
        Assert.Equal(2, s.GhostShrouds);
        Run(s, at, at + 3.9);
        Assert.InRange(s.PlayerEnergyShield, 3.7 * evasion * 0.02, 4 * evasion * 0.02);      // 2 % of the evasion a second
    }

    [Fact]
    [Trait("Confirms", "GhostDancePlayer")]
    public void Ghost_Dance_restores_nothing_without_a_lost_shroud()
    {
        if (!Ready) return;
        var s = Fight([("base_evasion_rating", 1000)], "GhostDancePlayer", 1, Distant);
        Run(s, 1, 2);
        s.LeaveEnergyShield(0, 2);
        s.WasHit(2);                                    // no shroud yet
        Run(s, 2, 5.9);
        Assert.Equal(0, s.PlayerEnergyShield);
    }

    // Its threshold is 20 % of the dead monster's maximum life (herald_of_ash_overkill_threshold_%).
    [Fact]
    public void Herald_of_Ash_ignites_from_the_first_whole_point_of_its_threshold_on()
    {
        if (!Ready) return;
        var plain = Fight("HeraldOfAshPlayer", 1, Still(205, 1), Next, Distant);
        Strike(plain, 1, 2.5);
        int blow = plain.LastOverkill + 1, first = (int)Math.Ceiling(blow * 0.20);
        (int Over, double Burn, double Far) Kill(int over)
        {
            var s = Fight("HeraldOfAshPlayer", 1, Still(205, (uint)blow), Next, Distant);
            s.LeaveMonsterLife(0, blow - over);
            Strike(s, 1, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            return (s.LastOverkill, s.MonsterSpellDot(1), s.MonsterSpellDot(2));
        }
        Assert.Equal((first - 1, 0, 0), Kill(first - 1));
        var (over, burn, far) = Kill(first);
        Assert.Equal((first, 0), (over, far));
        Assert.True(burn > 0);
        Assert.InRange(Kill(first + 1).Burn, burn, burn * 1.1);
        Assert.InRange(Kill(2 * first).Burn, burn * 1.8, burn * 2.2);       // the burn is a share of the overkill, not of the blow
    }
}
