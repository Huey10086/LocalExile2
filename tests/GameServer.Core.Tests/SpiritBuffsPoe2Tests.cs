using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Spirit gems that change the player's hits and defences, with the real gem data (InstanceSessionPoe2.SpiritBuffs.cs).</summary>
public class SpiritBuffsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    // A mace's Armour Breaker in slot 0 and the Spirit gem at its level in slot 1, against one monster beside the player.
    static InstanceSessionPoe2 Fight(string? spirit, int level, MonsterRarity rarity, uint life = 1_000_000, int armour = 0, string strike = "Armour Breaker", int bite = 0, int x = 205)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == strike && g.Kind == Poe2Gems.SkillKind);
        List<SavedGem> gems = [new(gem.Hash, 20, 0)];
        if (spirit is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == spirit).Hash, level, 1));
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity })
        { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) };
        if (bite > 0)
            monster = monster with
            {
                Variety = new(monster.VarietyId, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40),
                Attack = new(bite, bite, 2000, 7, 21391, 26777),
            };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [monster]);
        string mace = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        s.Arrange("wear", 0.01, mace);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static int Strike(InstanceSessionPoe2 s, double at)
    {
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, at + 2.5);
        return before - s.MonsterLife(0);
    }

    // The strike's damage with the gem over the same strike without it.
    static double Ratio(string spirit, int level, MonsterRarity rarity, double at)
    {
        double Dealt(string? gem) { var s = Fight(gem, level, rarity); Run(s, 0.1, at); return Strike(s, at); }
        double plain = Dealt(null);
        Assert.True(plain > 100, $"{plain}");
        return Dealt(spirit) / plain;
    }

    [Theory]
    [Trait("Confirms", "AttritionPlayer")]
    [InlineData(1, MonsterRarity.Rare, 20, 1.20, 1.23)]
    [InlineData(1, MonsterRarity.Unique, 20, 1.20, 1.23)]
    [InlineData(1, MonsterRarity.Rare, 60, 1.40, 1.40)]    // at most 40 s count at level 1
    [InlineData(1, MonsterRarity.Magic, 20, 1, 1)]
    [InlineData(20, MonsterRarity.Rare, 20, 1.20, 1.23)]
    [InlineData(20, MonsterRarity.Rare, 70, 1.59, 1.59)]
    public void Attrition_adds_one_percent_a_second_in_the_presence(int level, MonsterRarity rarity, double at, double low, double high)
    {
        if (!Ready) return;
        Assert.InRange(Ratio("AttritionPlayer", level, rarity, at), low - 0.01, high + 0.01);
    }

    [Theory]
    [Trait("Confirms", "AttritionPlayer")]
    [InlineData(1, 39, false)]     // 40 s at level 1, 31 at level 20
    [InlineData(1, 45, true)]
    [InlineData(20, 30, false)]
    [InlineData(20, 36, true)]
    public void Attrition_culls_after_its_seconds(int level, double at, bool culled)
    {
        if (!Ready) return;
        var s = Fight("AttritionPlayer", level, MonsterRarity.Rare);
        Run(s, 0.1, at);
        s.LeaveMonsterLife(0, 90_000);   // under a rare's 10 %
        Strike(s, at);
        Assert.Equal(culled, s.MonsterLife(0) == 0);
    }

    [Fact]
    public void Attrition_reserves_its_Spirit()
    {
        if (!Ready) return;
        var s = Fight("AttritionPlayer", 1, MonsterRarity.Rare);
        Run(s, 0.1, 2);
        Assert.Equal(30, s.SpiritReserved);
    }

    [Theory]
    [Trait("Confirms", "ScavengedPlatingPlayer")]
    [InlineData(10, 17, 25, MonsterRarity.Normal, 1)]
    [InlineData(10, 17, 25, MonsterRarity.Magic, 2)]
    [InlineData(10, 17, 25, MonsterRarity.Rare, 5)]
    [InlineData(10, 17, 25, MonsterRarity.Unique, 10)]
    [InlineData(1, 2, 2, MonsterRarity.Magic, 2)]
    [InlineData(20, 43, 64, MonsterRarity.Unique, 10)]
    public void Scavenged_Plating_gives_armour_and_thorns_for_a_full_armour_break(int level, int minimum, int maximum, MonsterRarity rarity, int stacks)
    {
        if (!Ready) return;
        var s = Fight("ScavengedPlatingPlayer", level, rarity, armour: 1);
        s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1000;
        Run(s, 0.1, 1);
        double armour = s.PlayerArmour(1), life = s.MonsterLife(0);
        Assert.True(armour >= 1000);
        Assert.Equal(0, s.ScavengedPlating);
        Strike(s, 1);
        Assert.Equal(stacks, s.ScavengedPlating);
        Assert.Equal(1 + 0.04 * stacks, s.PlayerArmour(3.5) / armour, 3);
        var stats = s.PlayerStatBag();
        Assert.Equal((minimum * stacks, maximum * stacks), (stats["thorns_minimum_base_physical_damage"], stats["thorns_maximum_base_physical_damage"]));
        Run(s, 3.5, 12);                                     // 8 s
        Assert.Equal(0, s.ScavengedPlating);
        Assert.Equal(armour, s.PlayerArmour(12), 3);
    }

    [Fact]
    public void Scavenged_Plating_and_Arctic_Armour_stand_still_while_the_client_is_paused()
    {
        if (!Ready) return;
        var s = Fight("ScavengedPlatingPlayer", 10, MonsterRarity.Rare, armour: 1);
        Run(s, 0.1, 1);
        Strike(s, 1);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 3.5);
        Run(s, 3.5, 13.5);
        Assert.Equal(5, s.ScavengedPlating);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 13.5);
        Run(s, 13.5, 18.5);                                  // 8 s from the break, after 1
        Assert.Equal(5, s.ScavengedPlating);
        Run(s, 18.5, 22);
        Assert.Equal(0, s.ScavengedPlating);

        s = Fight("ArcticArmourPlayer", 1, MonsterRarity.Normal);
        Run(s, 0.1, 1);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 1);
        Run(s, 1, 11);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 11);
        s.Tick(11.05);
        Assert.Equal(0, s.ArcticArmourStages);               // one every 1.25 s
        Run(s, 11.05, 11.7);
        Assert.Equal(1, s.ArcticArmourStages);
    }

    // Both gems give their stats in the tick that turns them on: the second one's change comes after the first one's messages
    // have made the sheet again, which the tick keeps (InstanceSessionPoe2.Passives.cs, CurrentSheet). What the client is not
    // sent then it never gets, for the stats stay as they are.
    [Fact]
    public void Two_gems_that_change_the_stats_in_one_tick_are_both_sent()
    {
        if (!Ready) return;
        uint boonCharges = 0x4addu;
        uint[] conflux = [0x4c39u, 0x4c3au, 0x4c3bu];
        string[] effects = ["AlchemistsBoonPlayer", "ElementalConfluxPlayer"];
        var strike = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Armour Breaker" && g.Kind == Poe2Gems.SkillKind);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(strike.Hash, 20, 0),
            .. effects.Select((e, k) => new SavedGem(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == e).Hash, 10, k + 1))], []);
        var all = new List<byte[]>();
        for (double t = 0.1; t < 3; t += 1 / 30.0) all.AddRange(s.Tick(t));
        var on = s.Sheet.Stats.Where(x => x.Value > 0 && (x.Key == boonCharges || conflux.Contains(x.Key))).ToList();
        Assert.Equal(2, on.Count);
        foreach (var stat in on) Assert.Equal(stat.Value, SheetDefencesPoe2Tests.Sent(all, stat.Key));
    }

    [Fact]
    [Trait("Confirms", "AlchemistsBoonPlayer")]
    public void Alchemists_Boon_charges_the_flasks_and_shares_their_life()
    {
        if (!Ready) return;
        var s = Fight("AlchemistsBoonPlayer", 10, MonsterRarity.Normal);
        Run(s, 0.1, 2);
        var stats = s.PlayerStatBag();
        Assert.Equal((30, 24), (stats["generate_x_charges_for_any_flask_per_minute"], stats["recovery_from_flasks_applies_to_allies_in_presence_%"]));
        Assert.Contains("Alchemist's Boon", s.Arrange("active", 2).Result.Text);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), 0, 200, 200), 2);    // a use switches it off
        Run(s, 2, 3);
        Assert.Empty((string[])s.Arrange("active", 3).Result.Data!);
        Assert.Empty(s.ActivePersistent);
        Assert.False(s.PlayerStatBag().ContainsKey("generate_x_charges_for_any_flask_per_minute"));
    }

    [Theory]
    [Trait("Confirms", "ArcticArmourPlayer")]
    [InlineData(1, 2, 1.25)]
    [InlineData(20, 5, 0.725)]
    public void Arctic_Armour_gains_its_stages_over_time(int level, int most, double every)
    {
        if (!Ready) return;
        var s = Fight("ArcticArmourPlayer", level, MonsterRarity.Normal);
        double start = 0;
        for (double t = 0.1; t < 12; t += 1 / 30.0)
        {
            s.Tick(t);
            if (start == 0 && s.ActivePersistent.Count > 0) start = t;
            if (start > 0) Assert.InRange(s.ArcticArmourStages, Math.Min(most, (int)((t - start - 0.1) / every)), Math.Min(most, (int)((t - start + 0.1) / every)));
        }
        Assert.Equal(most, s.ArcticArmourStages);
    }

    [Fact]
    public void Arctic_Armour_answers_a_melee_hit_with_cold_and_a_stage()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Bitten(string? gem)
        {
            var s = Fight(gem, 20, MonsterRarity.Normal, bite: 1);
            Run(s, 0.1, 20);
            Assert.True(s.PlayerLife > 0);
            return s;
        }
        Assert.Equal(1_000_000, Bitten(null).MonsterLife(0));
        var s = Bitten("ArcticArmourPlayer");
        int dealt = 1_000_000 - s.MonsterLife(0);
        Assert.True(dealt >= 164, $"{dealt}");              // 164-246 at level 20
        Assert.Contains("chilled", s.BuffsOn(s.MonsterId(0)));
    }

    [Theory]
    [Trait("Confirms", "WitheringPresencePlayer")]
    [InlineData(1, 3, 4)]
    [InlineData(20, 4, 5)]
    public void Withering_Presence_withers_and_damage_over_time_hurts_more(int level, int least, int most)
    {
        if (!Ready) return;
        var s = Fight("WitheringPresencePlayer", level, MonsterRarity.Normal);
        Run(s, 0.1, 1.3);
        Assert.Equal(0, s.MonsterWithered(0, 1.3));
        Run(s, 1.3, 12);
        Assert.InRange(s.MonsterWithered(0, 12), least, most);  // every 1.8 or 1.42 s for 6 s
        Assert.Contains("withered", s.BuffsOn(s.MonsterId(0)));
        double Burn(string? gem)
        {
            var burning = Fight(gem, level, MonsterRarity.Normal);
            Run(burning, 0.1, 12);
            int before = burning.MonsterLife(0);
            burning.DamageOverTime(0, 1000, 1.5, 12);
            Run(burning, 12, 14);
            return before - burning.MonsterLife(0);
        }
        Assert.InRange(Burn("WitheringPresencePlayer") / Burn(null), 1 + 0.05 * least - 0.01, 1 + 0.05 * most + 0.01);
        var far = Fight("WitheringPresencePlayer", 1, MonsterRarity.Normal, x: 300);
        Run(far, 0.1, 6);
        Assert.Equal(0, far.MonsterWithered(0, 6));
    }

    [Theory]
    [Trait("Confirms", "OverwhelmingPresencePlayer")]
    [InlineData(1, 205, 0.85, 0.85)]
    [InlineData(20, 205, 0.75, 0.76)]
    [InlineData(20, 300, 1, 1)]        // out of the presence
    public void Overwhelming_Presence_lowers_the_enemies_thresholds(int level, int x, double stun, double ailment)
    {
        if (!Ready) return;
        var s = Fight("OverwhelmingPresencePlayer", level, MonsterRarity.Unique, x: x);
        s.Untried = InstanceSessionPoe2.UntriedFrom("-overwhelming_pressure_aura_on_enemies");
        Run(s, 0.1, 2);
        Assert.Equal(stun, (double)WornStats.Call(s, "OverwhelmingFactor", 0, "stun", 2.0)!, 6);
        Assert.Equal(ailment, (double)WornStats.Call(s, "OverwhelmingFactor", 0, "ailment", 2.0)!, 6);
        const string Aura = "overwhelming_pressure_aura";
        Assert.DoesNotContain(Aura, s.BuffsOn(s.MonsterId(0)));              // no client has shown it on an enemy yet
        s.Untried = InstanceSessionPoe2.UntriedFrom("overwhelming_pressure_aura_on_enemies");
        Run(s, 2, 2.1);
        Assert.Equal(x == 205, s.BuffsOn(s.MonsterId(0)).Contains(Aura));
        if (x > 205) return;
        Assert.Contains(Aura, s.BuffsOn(s.PlayerId));
        Assert.Contains(s.BuffInstancesShown, b => b.Object == s.MonsterId(0));
        WornStats.Set(s, "_playerLife", 0);
        Run(s, 2.1, 2.3);
        Assert.DoesNotContain(Aura, s.BuffsOn(s.MonsterId(0)));
        double Share(string? gem) { var f = Fight(gem, level, MonsterRarity.Unique); Run(f, 0.1, 2); Strike(f, 2); return f.MonsterStunShare(0); }
        Assert.InRange(Share("OverwhelmingPresencePlayer") / Share(null) * stun, 0.99, 1.01);
    }

    // The client fills a monster's stun, freeze and electrocute bars itself: each gain is the hit's byte, a share of the plain threshold, over the
    // threshold's modifiers it knows of (0x142229170; its virtual_stun_ and virtual_ailment_threshold_+%_final have this skill's stats in them).
    [Theory]
    [Trait("Confirms", "OverwhelmingPresencePlayer")]
    [InlineData(1, 15, 15)]
    [InlineData(20, 25, 24)]
    public void Overwhelming_Presence_tells_the_client_the_enemies_thresholds(int level, int stun, int ailment)
    {
        if (!Ready) return;
        uint stunKey = 0x71c6u, ailmentKey = 0x71c7u;
        (InstanceSessionPoe2 Session, List<byte[]> Sent) Begin(string? gem)
        {
            var f = Fight(gem, level, MonsterRarity.Unique);
            f.StunBar = true;
            List<byte[]> all = [];
            for (double t = 0.1; t < 2; t += 1 / 30.0) all.AddRange(f.Tick(t));
            return (f, all);
        }
        var (s, sent) = Begin("OverwhelmingPresencePlayer");
        byte[] told = InstanceCombatPoe2.StatsUpdate(s.MonsterId(0), [(stunKey, -stun), (ailmentKey, -ailment)]);
        Assert.Single(sent, m => m.AsSpan().SequenceEqual(told));
        // Equal hits until the frost or the shock is full: fewer by the threshold, and the client's own reckoning (each byte x the scale, over the
        // threshold it was told) is full at the same hit.
        (int Hits, double Client) Until(string buff, InstanceSessionPoe2 f, double threshold)
        {
            bool frost = buff == "frozen";
            double client = 0;
            for (int n = 1; n < 1000; n++)
            {
                byte[] hit = InstanceSkillsPoe2.ActionHit(f.PlayerId, f.MonsterId(0), 0, 0);
                WornStats.Call(f, "TrackHit", hit, 0, 2.0);
                foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(f, "BarColdLightning", 0, frost ? 10_000.0 : 0, frost ? 0 : 10_000.0, 1.0, true, 1.0, 0u, 2.0)!) { }
                byte sent = hit[HitBuildupPoe2.At(hit) + (frost ? HitBuildupPoe2.Freeze : HitBuildupPoe2.Electrocute)];
                client += HitBuildupPoe2.Decode(sent) * (frost ? Poe2AilmentConstants.FreezeDamageScale : Poe2AilmentConstants.ElectrocuteDamageScale) / threshold;
                if (frost ? f.BuffsOn(f.MonsterId(0)).Contains(buff) : f.MonsterElectrocuted(0, 2.0)) return (n, client);
            }
            return (0, 0);
        }
        foreach (string buff in new[] { "electrocuted", "frozen" })
        {
            var with = Until(buff, Begin("OverwhelmingPresencePlayer").Session, 1 - ailment / 100.0);
            var without = Until(buff, Begin(null).Session, 1);
            Assert.InRange(with.Hits, without.Hits * (1 - ailment / 100.0) - 1, without.Hits * (1 - ailment / 100.0) + 1);
            Assert.InRange(with.Client, 0.96, 1.06);        // whole hits, and a byte is right to one part in 32
            Assert.InRange(without.Client, 0.96, 1.06);
        }
        // Off, as at the player's death: they have their own again.
        WornStats.Set(s, "_playerLife", 0);
        byte[] ended = InstanceCombatPoe2.StatsUpdate(s.MonsterId(0), [(stunKey, 0), (ailmentKey, 0)]);
        Assert.Contains(s.Tick(2.1), m => m.AsSpan().SequenceEqual(ended));
    }

    [Theory]
    [Trait("Confirms", "CombatFrenzyPlayer")]
    [InlineData(1, 8.0, "frozen")]
    [InlineData(20, 6.1, "frozen")]
    [InlineData(1, 8.0, "electrocuted")]
    [InlineData(20, 6.1, "electrocuted")]
    public void Combat_Frenzy_gives_a_frenzy_charge_for_a_freeze_or_electrocution_every_few_seconds(int level, double cooldown, string buff)
    {
        if (!Ready) return;
        int Charges(string? gem, params double[] freezes)
        {
            var s = Fight(gem, level, MonsterRarity.Normal);
            Run(s, 0.1, 2);
            var (cold, lightning) = buff == "frozen" ? (100_000_000, 0) : (0, 100_000_000);
            foreach (double at in freezes)
            {
                Run(s, 2, at);
                foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "BarColdLightning", 0, cold, lightning, 1.0, true, 1.0, 0u, at)!) { }
                Assert.True(buff == "frozen" ? s.BuffsOn(s.MonsterId(0)).Contains(buff) : s.MonsterElectrocuted(0, at));
            }
            return s.Charges(ChargeTypePoe2.Frenzy, freezes[^1]);
        }
        Assert.Equal(0, Charges(null, 2));
        Assert.Equal(1, Charges("CombatFrenzyPlayer", 2));
        Assert.Equal(1, Charges("CombatFrenzyPlayer", 2, 1.8 + cooldown));
        Assert.Equal(2, Charges("CombatFrenzyPlayer", 2, 2.4 + cooldown));
    }

    // A freeze that comes at once, without a build-up (Arctic Howl, an Opening Blow that freezes), is a freeze like any other.
    [Fact]
    [Trait("Confirms", "CombatFrenzyPlayer")]
    [Trait("Confirms", "MetaElementalInvocationPlayer")]
    public void A_freeze_at_once_gives_a_frenzy_charge_and_energy()
    {
        if (!Ready) return;
        var s = Fight("CombatFrenzyPlayer", 1, MonsterRarity.Unique);
        Run(s, 0.1, 2);
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "FreezeNow", 0, 0u, 2.0)!) { }
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 2));
        s = Fight("MetaElementalInvocationPlayer", 1, MonsterRarity.Unique);
        Run(s, 0.1, 2);
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "FreezeNow", 0, 0u, 2.0)!) { }
        Assert.Equal(200, s.EnergyOf(InstanceGemsPoe2.GemSkillId(1)), 3);       // 10 for each Power, a unique's is 20
    }

    [Theory]
    [Trait("Confirms", "TimeOfNeedPlayer")]
    [InlineData(1, 17, 10.0)]
    [InlineData(10, 166, 9.1)]
    [InlineData(20, 628, 8.1)]
    public void Time_of_Need_heals_and_cleanses_every_few_seconds(int level, int life, double every)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Hurt(string? gem)
        {
            var s = Fight(gem, level, MonsterRarity.Normal);
            s.BonusPlayerStats["base_maximum_life"] = 2000;
            WornStats.Call(s, "BuiltUpChanged", 0.1);
            Run(s, 0.1, 5);
            WornStats.Set(s, "_playerLife", 100);
            foreach (var _ in s.ApplyBuff(s.PlayerId, "chilled", 60, 5)) { }
            s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 60, [("damage_+%_final_from_enfeeble", -20)], 5).ToList();
            Run(s, 5, every + 0.8);
            return s;
        }
        var plain = Hurt(null);
        var healed = Hurt("TimeOfNeedPlayer");
        Assert.Equal(life, healed.PlayerLife - plain.PlayerLife);           // once
        Assert.Contains("chilled", plain.BuffsOn(plain.PlayerId));
        Assert.DoesNotContain("chilled", healed.BuffsOn(healed.PlayerId));
        Assert.Equal((1, 0), (plain.PlayerCurses(every + 0.8).Count, healed.PlayerCurses(every + 0.8).Count));
    }

    // The same fight with and without the Esc menu open for a minute: right after it, and after the next of what comes every so often.
    [Theory]
    [InlineData("TimeOfNeedPlayer")]
    [InlineData("WitheringPresencePlayer")]
    [InlineData("ArcticArmourPlayer")]
    [InlineData("ChargeRegulationPlayer")]
    [InlineData("TrinityPlayer")]
    public void A_pause_gives_nothing_of_what_a_spirit_gem_does_every_so_often(string gem)
    {
        if (!Ready) return;
        int[] After(double paused, double seconds)
        {
            var s = Fight(gem, 1, MonsterRarity.Normal);
            s.BonusPlayerStats["base_maximum_life"] = 2000;
            WornStats.Call(s, "BuiltUpChanged", 0.1);
            Run(s, 0.1, 1);
            WornStats.Set(s, "_playerLife", 100);
            foreach (var type in Enum.GetValues<ChargeTypePoe2>()) s.GainCharges(type, 3, 1);
            for (int n = 0; n < 10; n++) WornStats.Call(s, "GainAffinity", DamagePoe2.From(t => t == DamageType.Fire ? 100 : 1), 1.0);
            Run(s, 1, 4);
            if (paused > 0) PauseTimersPoe2Tests.Pause(s, 4, 4 + paused);
            Run(s, 4 + paused, 4 + paused + seconds);
            double at = s.GameTime(4 + paused + seconds);
            return [s.PlayerLife, s.MonsterWithered(0, at), s.ArcticArmourStages, .. Enum.GetValues<ChargeTypePoe2>().Select(t => s.Charges(t, at)), s.Affinity.Fire];
        }
        foreach (double seconds in new[] { 0.5, 7.5 })
            foreach (var (without, with) in After(0, seconds).Zip(After(60, seconds))) Assert.InRange(with, without - 1, without + 1);     // a tick more or less
    }

    [Theory]
    [Trait("Confirms", "BarkskinPlayer")]
    [InlineData(1, 43)]
    [InlineData(20, 62)]
    public void Barkskin_turns_lost_energy_shield_into_armour_up_to_the_items_armour(int level, int percent)
    {
        if (!Ready) return;
        var s = Fight("BarkskinPlayer", level, MonsterRarity.Normal);
        string body = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.Armour is { Armour: > 300, Evasion: 0, EnergyShield: 0 } && Poe2Items.IsGearBase(t))
            .OrderBy(t => t.Row).First().Id;
        s.Arrange("wear", 0.02, body);
        Run(s, 0.1, 1);
        double before = s.PlayerArmour(1);
        int item = (int)WornStats.Call(s, "WornItemArmour")!;
        Assert.True(item > 300, $"{item}");
        void Lose(int shield, double at) { foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "GrowBark", shield, at)!) { } }
        Lose(100, 1);
        Lose(200, 3);
        Assert.Equal(percent * 3, s.PlayerStatBag()["barkskin_base_armour_+"]);
        Assert.True(s.PlayerArmour(3) > before);
        Run(s, 3, 8);                                   // the first is over, 6 s
        Assert.Equal(percent * 2, s.PlayerStatBag()["barkskin_base_armour_+"]);
        Lose(1_000_000, 8);
        Assert.Equal(item, s.PlayerStatBag()["barkskin_base_armour_+"]);
        Run(s, 8, 15);
        Assert.False(s.PlayerStatBag().ContainsKey("barkskin_base_armour_+"));
        Assert.Equal(before, s.PlayerArmour(15), 3);
    }

    [Theory]
    [Trait("Confirms", "ChargeRegulationPlayer")]
    [InlineData(1, 15, 20, 15)]
    [InlineData(20, 19, 30, 20)]
    public void Charge_Regulation_buffs_by_charge_and_consumes_one_of_each(int level, int speed, int critical, int defences)
    {
        if (!Ready) return;
        var s = Fight("ChargeRegulationPlayer", level, MonsterRarity.Normal);
        Run(s, 0.1, 1);
        double evasion = s.PlayerEvasion(1);
        Assert.Equal(0, s.PlayerStatBag().GetValueOrDefault("skill_speed_+%"));
        s.GainCharges(ChargeTypePoe2.Frenzy, 2, 1);
        s.GainCharges(ChargeTypePoe2.Endurance, 1, 1);
        Run(s, 1, 2);
        Assert.Equal(speed, s.PlayerStatBag()["skill_speed_+%"]);
        Assert.Equal(0, s.PlayerStatBag().GetValueOrDefault("critical_strike_chance_+%"));
        Assert.Equal(1 + defences / 100.0, s.PlayerEvasion(2) / evasion, 3);
        s.GainCharges(ChargeTypePoe2.Power, 1, 2);
        Run(s, 2, 3);
        Assert.Equal(critical, s.PlayerStatBag()["critical_strike_chance_+%"]);
        Run(s, 3, 11);                                  // one of each went after 10 s
        Assert.Equal((1, 0, 0), (s.Charges(ChargeTypePoe2.Frenzy, 11), s.Charges(ChargeTypePoe2.Power, 11), s.Charges(ChargeTypePoe2.Endurance, 11)));
        Assert.Equal(speed, s.PlayerStatBag()["skill_speed_+%"]);
        Assert.Equal(evasion, s.PlayerEvasion(11), 3);
    }

    [Theory]
    [Trait("Confirms", "TrinityPlayer")]
    [InlineData(1, 5, 1)]
    [InlineData(20, 13, 6)]
    public void Trinity_builds_affinity_and_makes_elemental_hits_stronger(int level, int gain, int more)
    {
        if (!Ready) return;
        var s = Fight("TrinityPlayer", level, MonsterRarity.Normal);
        Run(s, 0.1, 1);
        void Hit(DamageType type, double at) => WornStats.Call(s, "GainAffinity", DamagePoe2.From(t => t == type ? 100 : t == DamageType.Physical ? 500 : 1), at);
        double More(DamageType type, double at) => ((DamagePoe2)WornStats.Call(s, "SpiritHitMore", 0, at)!)[type];
        for (int n = 0; n < 21; n++) Hit(DamageType.Fire, 1);
        Assert.Equal((100, 0, 0), s.Affinity);
        Hit(DamageType.Cold, 1);
        Assert.Equal((97, gain, 0), s.Affinity);
        Run(s, 1, 4);
        Assert.Equal(1 + 3 * more / 100.0, More(DamageType.Lightning, 4), 6);   // 102 or 110 / 30 = 3 steps
        Assert.Equal(1, More(DamageType.Physical, 1), 6);
        Run(s, 4, 9);
        Assert.Equal(97, s.PlayerStatBag()["fire_resonance"]);
        Assert.Equal((97, gain, 0), s.Affinity);
        Run(s, 9, 11);                                  // 10 a second after 8 s
        Assert.InRange(s.Affinity.Fire, 76, 78);
        Assert.Equal(0, s.Affinity.Cold);
        Hit(DamageType.Cold, 11);
        Run(s, 11, 12);
        Assert.Equal(gain, s.Affinity.Cold);              // each type by its own last gain
        Assert.InRange(s.Affinity.Fire, 63, 65);
        WornStats.Call(s, "GainAffinity", DamagePoe2.From(t => t == DamageType.Physical ? 500 : 0), 12.0);
        Assert.InRange(s.Affinity.Fire, 63, 65);        // no elemental damage, nothing gained or lost
    }

    [Theory]
    [InlineData("Spark", 2)]
    [InlineData("Armour Breaker", -1)]
    public void Trinitys_affinity_comes_from_the_players_own_hits(string skill, int element)
    {
        if (!Ready) return;
        var s = Fight("TrinityPlayer", 20, MonsterRarity.Normal, strike: skill);
        Run(s, 0.1, 1);
        Assert.True(Strike(s, 1) > 0);
        int[] affinity = [s.Affinity.Fire, s.Affinity.Cold, s.Affinity.Lightning];
        for (int k = 0; k < 3; k++) Assert.Equal(k == element, affinity[k] > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ElementalConfluxPlayer")]
    public void Elemental_Conflux_strengthens_one_element_at_a_time()
    {
        if (!Ready) return;
        var s = Fight("ElementalConfluxPlayer", 20, MonsterRarity.Normal);
        var seen = new HashSet<DamageType>();
        Run(s, 0.1, 1);
        for (int turn = 0; turn < 30; turn++)
        {
            double at = 1 + 8 * turn;
            var now = Assert.NotNull(s.ElementalConflux);
            seen.Add(now);
            var more = (DamagePoe2)WornStats.Call(s, "SpiritHitMore", 0, at)!;
            foreach (var type in Enum.GetValues<DamageType>()) Assert.Equal(type == now ? 1.59 : 1, more[type], 6);
            Assert.Equal([$"elemental_conflux_active_{now.ToString().ToLowerInvariant()}"], s.BuffsOn(s.PlayerId).Where(b => b.StartsWith("elemental_conflux_active")));
            Run(s, at, at + 8);
        }
        Assert.Equal(3, seen.Count);
        Assert.Null(Fight(null, 1, MonsterRarity.Normal).ElementalConflux);
    }

    static uint HandSkill => InstanceGemsPoe2.FurtherSkillId(1);

    // Glory from the unique monster until the banner can be placed.
    static double Glorify(InstanceSessionPoe2 s, double at)
    {
        for (int k = 0; k < 10; k++, at += 0.5) { WornStats.Call(s, "GainGlory", 0, at); Run(s, at, at + 0.5); }
        return at;
    }

    [Theory]
    [Trait("Confirms", "DefianceBannerReservationPlayer")]
    [Trait("Confirms", "DreadBannerReservationPlayer")]
    [InlineData(1, 45, "DefianceBannerReservationPlayer", "armour_evasion_banner_buff_aura", "armour_evasion_+%_final_from_defiance_banner", 30)]
    [InlineData(20, 61, "DefianceBannerReservationPlayer", "armour_evasion_banner_buff_aura", "armour_evasion_+%_final_from_defiance_banner", 30)]
    [InlineData(1, 45, "DreadBannerReservationPlayer", "puresteel_banner_buff_aura", "ailment_threshold_+%_final_from_dread_banner", 60)]
    [InlineData(20, 61, "DreadBannerReservationPlayer", "puresteel_banner_buff_aura", "ailment_threshold_+%_final_from_dread_banner", 60)]
    public void A_banner_is_placed_with_its_own_glory_and_buffs_the_player_inside(int level, int radius, string gem, string buff, string stat, int value)
    {
        if (!Ready) return;
        var s = Fight(gem, level, MonsterRarity.Unique);
        Assert.Contains(HandSkill, s.PlayerSkills.Select(k => k.Id));
        Run(s, 0.1, 1);
        Assert.Empty(s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), 1));          // no Glory yet
        double evasion = s.PlayerEvasion(1), at = Glorify(s, 1);
        Assert.Equal((100, 0), (s.GloryOf(gem), s.Glory));
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), at);
        Assert.Equal(0, s.GloryOf(gem));
        Assert.InRange(s.BannerOf(gem)!.Value.Radius, radius - 0.5, radius + 0.5);
        Assert.Contains(buff, s.BuffsOn(s.PlayerId));
        var bag = s.PlayerStatBag();
        Assert.Equal(value, bag[stat]);
        if (value == 30) Assert.Equal((1.3, 30), (Math.Round(s.PlayerEvasion(at) / evasion, 3), bag["base_movement_velocity_+%"]));
        else
        {
            Assert.Equal((30, 4), (bag["generate_x_charges_for_any_flask_per_minute"], bag["additional_maximum_all_elemental_resistances_%"]));
            Assert.Equal(1600, Poe2PassiveStats.AilmentThreshold(bag, 1000, 0, 0), 3);
        }
        Run(s, at, at + 10.5);
        Assert.Null(s.BannerOf(gem));
        Assert.DoesNotContain(buff, s.BuffsOn(s.PlayerId));
        Assert.False(s.PlayerStatBag().ContainsKey(stat));
    }

    static int Use(InstanceSessionPoe2 s, double at)
    {
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), at);
        Run(s, at, at + 1.5);
        return before - s.MonsterLife(0);
    }

    static void Wear(InstanceSessionPoe2 s, Func<Poe2Items.ItemType, bool> armour) => s.Arrange("wear", 0.02,
        PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.Armour is not null && armour(t) && Poe2Items.IsGearBase(t)).OrderBy(t => t.Row).First().Id);

    [Theory]
    [Trait("Confirms", "IronWardPlayer")]
    [InlineData(1, 50, 65)]
    [InlineData(10, 140, 1980)]
    [InlineData(20, 240, 22886)]
    public void Iron_Ward_stores_what_the_armour_stops_and_releases_it_around_the_player(int level, int stored, int most)
    {
        if (!Ready) return;
        var s = Fight("IronWardPlayer", level, MonsterRarity.Normal);
        Run(s, 0.1, 1);
        Assert.Equal(0, Use(s, 1));                          // nothing stored
        void Store(int prevented) => WornStats.Call(s, "StoreInIronWard", prevented);
        Store(50);
        Assert.Equal(stored, s.IronWardStored);              // 100 to 480 %
        Assert.Equal(stored, Use(s, 3));                        // no armour, no increases
        Assert.Equal(0, s.IronWardStored);
        Store(100_000);
        Assert.Equal(most, s.IronWardStored);
        Assert.Equal(most, Use(s, 6));

        int At(int x, int prevented)
        {
            var far = Fight("IronWardPlayer", level, MonsterRarity.Normal, x: x);
            Run(far, 0.1, 1);
            WornStats.Call(far, "StoreInIronWard", prevented);
            return Use(far, 1);
        }
        Assert.Equal(0, At(280, 10));                        // a radius of 60 cells
        Assert.Equal(most, At(280, 100_000));                // full: three times the area
        Assert.Equal(0, At(304, 100_000));                // 60 x 1.73, cut: 103

        var hit = Fight("IronWardPlayer", level, MonsterRarity.Normal, bite: 5);
        hit.CombatRules = true;
        Wear(hit, t => t.Armour!.Armour > 300);
        Run(hit, 0.1, 20);
        Assert.True(hit.PlayerLife > 0 && hit.IronWardStored > 0, $"life {hit.PlayerLife}, stored {hit.IronWardStored}, last {hit.LastDefence}, armour {hit.PlayerArmour(6)}, on {string.Join(' ', hit.BuffsOn(hit.PlayerId))}");
    }

    [Theory]
    [Trait("Confirms", "PlagueBearerPlayer")]
    [InlineData(1, 65, 65)]
    [InlineData(10, 110, 120)]
    [InlineData(20, 110, 120)]
    public void Plague_Bearer_stores_from_the_poisons_and_releases_a_poisoning_nova(int level, int least, int most)
    {
        if (!Ready) return;
        var s = Fight("PlagueBearerPlayer", level, MonsterRarity.Normal);
        Run(s, 0.1, 1);
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "SpellAddDot", 0, "poison:0", 1000.0, 3.0, 1.0, "poison", null, null)!) { }
        Run(s, 1, 4);
        Assert.InRange(s.PlagueStored, least, most);         // 6 % of 2000, at most 65 at level 1
        int stored = s.PlagueStored, before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), 4);
        for (double t = 4; s.PlagueStored > 0 && t < 6; t += 1 / 30.0) s.Tick(t);
        Assert.Equal(stored, before - s.MonsterLife(0));
        Assert.Contains("poison", s.BuffsOn(s.MonsterId(0)));
        Run(s, 6, 9);
        Assert.True(before - s.MonsterLife(0) > stored);     // its poison
        Assert.Equal(0, s.PlagueStored);                     // which is not stored
    }

    // Necrotic Poison (its key is "plague") is a poison like any other to Plague Bearer; only its own nova's is left out.
    [Fact]
    public void Plague_Bearer_stores_from_Necrotic_Poison()
    {
        if (!Ready) return;
        var s = Fight("PlagueBearerPlayer", 1, MonsterRarity.Normal);
        Run(s, 0.1, 1);
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "SpellAddDot", 0, "plague:0", 1000.0, 3.0, 1.0, "poison", null, null)!) { }
        Run(s, 1, 4);
        Assert.Equal(65, s.PlagueStored);
    }

    [Theory]
    [Trait("Confirms", "ConvalescencePlayer")]
    [InlineData(1, 3.0)]
    [InlineData(20, 3.95)]
    public void Convalescence_recharges_the_energy_shield_through_hits_until_it_is_full(int level, double seconds)
    {
        if (!Ready) return;
        var s = Fight("ConvalescencePlayer", level, MonsterRarity.Normal);
        Wear(s, t => t.Armour!.EnergyShield > 100);
        Run(s, 0.1, 12);
        int full = s.PlayerEnergyShield;
        Assert.True(full > 100, $"{full}");
        const string Buff = "convalescence_energy_shield";
        void Lose(int left, double at)
        {
            WornStats.Set(s, "_playerEnergyShield", left);
            WornStats.Call(s, "PutOffRecharge", 10, 0, at);
        }
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), 12);
        Run(s, 12, 13);
        Assert.DoesNotContain(Buff, s.BuffsOn(s.PlayerId));  // full: not usable
        Lose(0, 13);
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), 13);
        Run(s, 13, 14);
        Assert.Contains(Buff, s.BuffsOn(s.PlayerId));
        Lose(1, 14);                                          // a hit does not interrupt it
        Run(s, 14, 16);
        Assert.InRange(s.PlayerEnergyShield / (double)full, 0.2, 0.3);   // 12.5 % a second
        WornStats.Set(s, "_playerEnergyShield", full);
        Run(s, 16, 16.2);
        Assert.DoesNotContain(Buff, s.BuffsOn(s.PlayerId));
        Lose(0, 17);
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), 45);
        Assert.DoesNotContain(Buff, Later(45));              // 30 s from the end of the buff
        Lose(0, 47);
        s.Handle(PresetWorldPoe2.UseAt(HandSkill, 0, 0), 47);
        Assert.Contains(Buff, Later(47));
        Run(s, 47.9, 46.9 + seconds);                         // and it lasts its time
        Assert.Contains(Buff, s.BuffsOn(s.PlayerId));
        Run(s, 46.9 + seconds, 47.9 + seconds);
        Assert.DoesNotContain(Buff, s.BuffsOn(s.PlayerId));

        IReadOnlyList<string> Later(double at) { Run(s, at, at + 0.9); return [.. s.BuffsOn(s.PlayerId)]; }
    }
}
