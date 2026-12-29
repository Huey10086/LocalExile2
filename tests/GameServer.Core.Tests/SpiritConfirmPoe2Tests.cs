using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Spirit gems by what they change in a fight, against the same fight without them (Agents/docs/poe2-spirit-gems.md): the
/// amounts here are those of the gem's text and data.</summary>
public partial class SpiritConfirmPoe2Tests : SpiritKitPoe2
{

    // ---- Trinity and Elemental Conflux ----

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "TrinityPlayer")]
    [InlineData(1, 1.03)]
    [InlineData(20, 1.18)]
    public void Trinity_makes_a_cold_spell_stronger_by_its_steps(int level, double more)
    {
        if (!Ready) return;
        // Ice Nova's own hits bring cold to 100: three whole 30s, 1 % and 6 % each; an attack without elements gains nothing.
        double Mean(string? spirit, string skill)
        {
            var s = Fight(skill, 20, spirit, level);
            Even(s);
            double at = 1, sum = 0;
            for (int k = 0; k < 30; k++, at += 2.5) Use(s, Slot(0), at);
            for (int k = 0; k < 10; k++, at += 2.5) sum += Use(s, Slot(0), at);
            return sum / 10;
        }
        double plain = Mean(null, "IceNovaPlayer");
        Assert.True(plain > 100, $"{plain}");
        Assert.InRange(Mean("TrinityPlayer", "IceNovaPlayer"), plain * more - 1.5, plain * more + 1.5);      // whole numbers
        Assert.InRange(Mean("TrinityPlayer", "ArmourBreakerPlayer") / Mean(null, "ArmourBreakerPlayer"), 0.999, 1.001);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "ElementalConfluxPlayer")]
    [InlineData(1, 1.40)]
    [InlineData(20, 1.59)]
    public void Elemental_Conflux_makes_a_cold_spell_stronger_in_its_turn(int level, double more)
    {
        if (!Ready) return;
        var s = Fight("IceNovaPlayer", 10, "ElementalConfluxPlayer", level);
        var dealt = new Dictionary<DamageType, int>();
        double at = 1;
        for (int k = 0; k < 4; k++)
        {
            // The die lies on the element after this one until its turn comes, and in the middle for the spell.
            var last = s.ElementalConflux;
            int turn = last switch { DamageType.Fire => 1, DamageType.Cold => 2, _ => 0 };
            WornStats.Roll(s, new ItemWorldPoe2.Always((turn + 0.5) / 3));
            double until = at + 60;
            for (; s.ElementalConflux == last && at < until; at += 1 / 30.0) s.Tick(at);
            Assert.NotNull(s.ElementalConflux);
            Assert.NotEqual(last, s.ElementalConflux);
            WornStats.Roll(s, new ItemWorldPoe2.Always(0.5));
            var type = s.ElementalConflux!.Value;
            int now = Use(s, Slot(0), at);
            Assert.Equal(type, s.ElementalConflux);
            Assert.Equal(dealt.GetValueOrDefault(type, now), now);      // each turn of it the same
            dealt[type] = now;
            at += 2.4;
        }
        Assert.Equal(3, dealt.Count);
        Assert.Equal(dealt[DamageType.Fire], dealt[DamageType.Lightning]);
        Assert.InRange(dealt[DamageType.Cold] / (double)dealt[DamageType.Fire], more - 0.01, more + 0.01);
    }
}

/// <summary>The spells that the meta gems trigger, and the energy they gather.</summary>
public class SpiritTriggeredSpellsPoe2Tests : SpiritKitPoe2
{
    // ---- triggered spells ----

    // What the socketed spell deals when triggered over what it deals cast by hand: trigger_meta_gem_damage_+%_final, or all of it.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MetaCastOnCritPlayer")]
    [InlineData("MetaCastOnCritPlayer", "EnergyOnCrit", false, 0.8, 1)]
    [InlineData("MetaCastOnCritPlayer", "EnergyOnCrit", false, 0.8, 20)]
    [Trait("Confirms", "MetaCastOnElementalAilmentPlayer")]
    [InlineData("MetaCastOnElementalAilmentPlayer", "EnergyOnShock", false, 1.0, 1)]
    [InlineData("MetaCastOnElementalAilmentPlayer", "EnergyOnShock", false, 1.0, 20)]
    [Trait("Confirms", "MetaElementalInvocationPlayer")]
    [InlineData("MetaElementalInvocationPlayer", "EnergyOnFreeze", true, 1.0, 1)]
    [InlineData("MetaElementalInvocationPlayer", "EnergyOnFreeze", true, 1.0, 20)]
    [Trait("Confirms", "MetaReapersInvocationPlayer")]
    [InlineData("MetaReapersInvocationPlayer", "EnergyOnMeleeKill", true, 1.0, 1)]
    [InlineData("MetaReapersInvocationPlayer", "EnergyOnMeleeKill", true, 1.0, 20)]
    [Trait("Confirms", "MetaBarrierInvocationPlayer")]
    [InlineData("MetaBarrierInvocationPlayer", "", true, 1.0, 1)]
    [InlineData("MetaBarrierInvocationPlayer", "", true, 1.0, 20)]
    public void A_triggered_spell_deals_its_share_of_the_same_spell_cast_by_hand(string meta, string source, bool byHand, double share, int level)
    {
        if (!Ready) return;
        // energy_generated_+%: none at level 1, 57 at level 20, Elemental Invocation 68.
        double generated = level == 1 ? 1 : meta == "MetaElementalInvocationPlayer" ? 1.68 : 1.57;
        // Middle dice: each spell deals its mean. The second round is with the energy that the first left.
        var s = WornStats.Roll(Fight(10, "ArmourBreakerPlayer", 1, meta, level, "IceNovaPlayer", "IceNovaPlayer"), new ItemWorldPoe2.Always(0.5));     // of a level whose whole points are fine enough
        double at = 1.2, cast = 0, triggered = 0;
        for (int k = 0; k < 2; k++, at += 5)
        {
            cast += Use(s, Slot(2), at);
            double t = at + 2.5;
            int before = s.MonsterLife(0);
            // Energy for one casting: an Invocation spends its own by hand, as often as there is enough.
            double needs = Gem("IceNovaPlayer").Effect.CastMs / 10.0;
            if (source == "") WornStats.Call(s, "GainBarrierEnergy", (int)(10 * (needs + 1 - s.EnergyOf(Slot(1))) / generated), 0, t);
            else Gain(s, source, (needs + 1 - (byHand ? s.EnergyOf(Slot(1)) : 0)) / (source == "EnergyOnFreeze" ? 10 : source == "EnergyOnMeleeKill" ? 30 : 1) / generated, t);
            if (byHand && k == 0) Assert.InRange(s.EnergyOf(Slot(1)), needs + 0.8, needs + 1.1);
            if (byHand) s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), t);
            Run(s, t, t + 2.4);
            triggered += before - s.MonsterLife(0);
        }
        Assert.True(cast > 0);
        Assert.InRange(triggered / cast, share - 0.02, share + 0.02);
    }

    // The count of the gem's buff is its energy in percent (the client writes it so on the icon), on one buff that changes.
    [Theory]
    [InlineData("MetaCastOnCritPlayer", 1, "cast_on_crit_reserve")]
    [InlineData("MetaCastOnCritPlayer", 20, "cast_on_crit_reserve")]
    [InlineData("MetaElementalInvocationPlayer", 1, "elemental_invocation_reserve")]
    [InlineData("MetaElementalInvocationPlayer", 20, "elemental_invocation_reserve")]
    public void A_meta_gems_icon_counts_its_energy(string meta, int level, string buff)
    {
        if (!Ready) return;
        // Not Fight: that lets the first second pass, in which the gem is switched on.
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem("ArmourBreakerPlayer").Hash, 1, 0), new(Gem(meta).Hash, level, 1),
            new(Gem("CometPlayer").Hash, 1, 1, 0)], [Still(205, 100_000_000)]);
        int row = s.Buffs.Find(buff)!.Row;
        List<(ushort Instance, int Count)> Shown(double from, double to) => [.. SkillsWestWorldPoe2.Run(s, from, to).Select(m => m.Message)
            .Where(m => m[0] == 1 && m[1] == 0xeb && System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)) == row)
            .Select(m => (System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)),
                (m[26] & 4) != 0 ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(27)) : 1))];
        double most = meta == "MetaCastOnCritPlayer" ? Gem("CometPlayer").Effect.CastMs / 10.0
            : Gem(meta).Effect.Stat(Gem(meta).At(level)!.Combat!, 0, "generic_ongoing_trigger_maximum_energy");
        string source = meta == "MetaCastOnCritPlayer" ? "EnergyOnCrit" : "EnergyOnFreeze";
        var on = Assert.Single(Shown(0.1, 1.2));
        Assert.Equal(0, on.Count);
        Gain(s, source, most / (source == "EnergyOnCrit" ? 1 : 10) / 4, 1.2);
        int percent = (int)(100 * s.EnergyOf(Slot(1)) / most);
        Assert.InRange(percent, 20, 60);
        Assert.Equal((on.Instance, percent), Assert.Single(Shown(1.2, 1.5)));
        Assert.Empty(Shown(1.5, 2));
    }

    // "While active, gains Energy when you Critically Hit enemies": no kind of skill is named. One for each Power, times the hit's share
    // of the Ailment Threshold (the attack's rule).
    [Theory]
    [Trait("Confirms", "MetaCastOnCritPlayer")]
    [InlineData(1, "IceNovaPlayer", 1.0, true)]
    [InlineData(20, "IceNovaPlayer", 1.57, true)]
    [InlineData(1, "IceNovaPlayer", 1.0, false)]
    [InlineData(1, "ArmourBreakerPlayer", 1.0, true)]
    [InlineData(20, "ArmourBreakerPlayer", 1.57, true)]
    public void Cast_on_Critical_gathers_from_spells_as_from_attacks(int level, string skill, double generated, bool critical)
    {
        if (!Ready) return;
        var s = Fight(skill, 10, "MetaCastOnCritPlayer", level, socketed: "CometPlayer");
        s.CombatRules = true;
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(critical ? 0 : 0.99);
        double damage = Use(s, Slot(0), 2, 1.4), gained = s.EnergyOf(Slot(1));
        Assert.True(damage > 0);
        if (!critical) Assert.Equal(0, gained);
        else Assert.InRange(gained * s.MonsterAilmentThreshold(0) / damage / generated, 0.95, 1.05);
    }

    // A spell's critical hit on an enemy with an elemental ailment, at most one remnant every two seconds: a hit without either leaves none.
    [Theory]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    [InlineData(1, true, true, 1)]
    [InlineData(20, true, true, 1)]
    [InlineData(1, false, true, 0)]
    [InlineData(1, true, false, 0)]
    public void A_spells_critical_hit_leaves_a_mana_remnant(int level, bool critical, bool shocked, int remnants)
    {
        if (!Ready) return;
        var s = Fight("IceNovaPlayer", 10, "ManaRemnantsPlayer", level);
        s.CombatRules = true;
        if (shocked) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "shocked", 100.0, 1.0)!).Count();
        s.CombatRandom = new SceptreAurasPoe2Tests.SameRoll(critical ? 0 : 0.99);
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 205, 200), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.05);
        for (double t = 2.05; t < 4 && s.MonsterLife(0) == before; t += 1 / 30.0) s.Tick(t);
        Assert.True(s.MonsterLife(0) < before);
        Assert.Equal(critical, s.LastSpellCritical);
        Assert.Equal(remnants, s.Remnants.Count);
    }
}

/// <summary>Wind Dancer, War Banner, Arctic Armour, Raging Spirits and Blink.</summary>
public class SpiritGuardsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    // ---- Wind Dancer and War Banner ----

    [Theory]
    [Trait("Confirms", "WindDancerPlayer")]
    [InlineData(1, 1.5)]
    [InlineData(20, 1.12)]
    public void Wind_Dancer_gains_a_stage_each_interval_and_evades_better_until_it_is_hit(int level, double every)
    {
        if (!Ready) return;
        // The gem is put in with the clock at 0: its first stage comes an interval after it goes on.
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem("ArmourBreakerPlayer").Hash, 1, 0), new(Gem("WindDancerPlayer").Hash, level, 1)], [Still(205, 1_000_000)]);
        s.Arrange("wear", 0.01, Mace);
        s.BonusPlayerStats["base_evasion_rating"] = 1000;
        double from = 0;
        for (double t = 0.1; t < 8; t += 1 / 30.0)
        {
            s.Tick(t);
            if (from == 0 && s.ActivePersistent.Count > 0) from = t;
            if (from == 0) continue;
            int low = Math.Min(3, (int)((t - from - 0.1) / every)), high = Math.Min(3, (int)((t - from + 0.1) / every));
            Assert.InRange(s.WindDancerStages, low, high);
        }
        double full = s.PlayerEvasion(8);
        int life = s.MonsterLife(0);
        s.WasHit(8);
        Assert.Equal(0, s.WindDancerStages);
        Assert.Equal(1.3, full / s.PlayerEvasion(8), 3);
        Assert.True(s.MonsterLife(0) < life);                       // Gale Force
    }

    // The mean of what the first main hand's hit deals.
    static double MainHandMean(InstanceSessionPoe2 s) { var (low, high) = s.MainHandRange(); return (low + high) / 2.0; }

    [Theory]
    [Trait("Confirms", "WindDancerPlayer")]
    [InlineData(1, 0.20)]
    [InlineData(20, 0.82)]
    public void Gale_Force_grows_with_each_stage(int level, double share)
    {
        if (!Ready) return;
        double[] reach = new double[4];
        for (int stages = 1; stages <= 3; stages++)
        {
            // One every cell from 10 to 45 away, none of them pushed before the first gale.
            var s = Fight("ArmourBreakerPlayer", 1, "WindDancerPlayer", level, monsters: [.. Enumerable.Range(210, 36).Select(x => Still(x, 100_000_000))]);
            var sent = (List<byte[]>)WornStats.Call(s, "ReleaseGale", stages, 1.0)!;
            reach[stages] = Enumerable.Range(0, 36).Where(i => s.MonsterLife(i) < 100_000_000).Max(i => 10 + i);
            var pushes = sent.Where(m => m[0] == 1 && m[1] == 0xcd).Select(m => BinaryPrimitives.ReadInt16BigEndian(m.AsSpan(m.Length - 2))).ToList();
            Assert.NotEmpty(pushes);
            Assert.All(pushes, p => Assert.Equal(25 * stages, p));
            // The mean of many.
            s = Fight("ArmourBreakerPlayer", 1, "WindDancerPlayer", level, monsters: Still(200, 2_000_000_000));
            const int gales = 400;
            for (int k = 0; k < gales; k++) WornStats.Call(s, "ReleaseGale", stages, 1.0);
            double each = (2_000_000_000 - s.MonsterLife(0)) / (double)gales;
            Assert.InRange(each / (MainHandMean(s) * share * (1 + 0.5 * stages)), 0.96, 1.04);
        }
        output.WriteLine($"{reach[1]} {reach[2]} {reach[3]}");
        // 16 units with 100 % more area a stage; past it the enemy's own body.
        for (int stages = 1; stages <= 3; stages++) Assert.InRange(reach[stages] - 16 * Math.Sqrt(1 + stages), -1, 4);
        Assert.InRange(reach[3] - reach[1], 7, 10);
    }

    [Theory]
    [Trait("Confirms", "WarBannerReservationPlayer")]
    [InlineData(MonsterRarity.Normal, 1)]
    [InlineData(MonsterRarity.Magic, 2)]
    [InlineData(MonsterRarity.Rare, 5)]                      // KeywordPopups Power
    [InlineData(MonsterRarity.Unique, 10)]                  // Power 20, half from a Unique
    public void War_Banner_gets_its_Glory_from_attack_hits_and_needs_a_hundred(MonsterRarity rarity, double each)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "WarBannerReservationPlayer", 1, monsters: Still(205, 100_000_000, rarity));
        Use(s, Slot(0), 1);
        Assert.Equal(each, s.Glory, 6);
        double at = 4;
        byte[] place = PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0);
        for (double glory = s.Glory; glory < 100; at += 0.6)
        {
            s.Handle(place, at);
            Run(s, at, at + 0.1);
            Assert.Null(s.WarBanner);
            WornStats.Call(s, "GainGlory", 0, at + 0.1);
            Assert.Equal(glory = Math.Min(100, glory + each), s.Glory, 6);
        }
        s.Handle(place, at);
        Run(s, at, at + 0.1);
        Assert.InRange(s.WarBanner!.Value.Until - at, 9.9, 10.2);
        Assert.Equal(0, s.Glory);
        Run(s, at + 0.1, at + 10.3);
        Assert.Null(s.WarBanner);
    }

    // Every Spirit gem reserves what its level says, and nothing while it is not in.
    [Theory]
    [Trait("Confirms", "WarBannerReservationPlayer")]
    [Trait("Confirms", "WindDancerPlayer")]
    [Trait("Confirms", "HeraldOfThunderPlayer")]
    [Trait("Confirms", "HeraldOfIcePlayer")]
    [Trait("Confirms", "HeraldOfAshPlayer")]
    [Trait("Confirms", "HeraldOfBloodPlayer")]
    [Trait("Confirms", "HeraldOfPlaguePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_Spirit_gem_reserves_its_Spirit(int level)
    {
        if (!Ready) return;
        Assert.Equal(0, Fight("ArmourBreakerPlayer", 1, null, 1).SpiritReserved);
        foreach (var (gem, spirit) in new[] { ("WarBannerReservationPlayer", 30), ("WindDancerPlayer", 30), ("HeraldOfThunderPlayer", 30), ("HeraldOfIcePlayer", 30),
            ("HeraldOfAshPlayer", 30), ("HeraldOfBloodPlayer", 30), ("HeraldOfPlaguePlayer", 30) })
            Assert.Equal((gem, spirit), (gem, Fight("ArmourBreakerPlayer", 1, gem, level).SpiritReserved));
    }

    [Theory]
    [Trait("Confirms", "WarBannerReservationPlayer")]
    [InlineData(1, 45)]
    [InlineData(20, 61)]
    public void War_Banner_makes_the_attacks_inside_it_stronger_faster_and_surer(int level, int radius)
    {
        if (!Ready) return;
        (int Dealt, Dictionary<string, int> Stats) Strike(bool banner)
        {
            var s = Fight("ArmourBreakerPlayer", 20, "WarBannerReservationPlayer", level, null, null, Still(205, 100_000_000, MonsterRarity.Unique));
            double at = 1;
            for (int k = 0; k < 10; k++, at += 0.5) { WornStats.Call(s, "GainGlory", 0, at); Run(s, at, at + 0.5); }
            if (banner) s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
            Run(s, at, at + 1.5);
            Assert.Equal(banner, s.WarBanner is not null);
            if (s.WarBanner is { } placed) Assert.InRange(placed.Radius, radius - 0.5, radius + 0.5);
            return (Use(s, Slot(0), at + 1.5), s.PlayerStatBag());
        }
        var (plain, without) = Strike(false);
        var (more, with) = Strike(true);
        Assert.True(plain > 100);
        Assert.InRange(more / (double)plain, 1.24, 1.26);
        foreach (var (stat, value) in new[] { ("attack_speed_+%", 25), ("accuracy_rating_+%", 50) })
            Assert.Equal(value, with.GetValueOrDefault(stat) - without.GetValueOrDefault(stat));
    }

    // ---- Arctic Armour ----

    [Theory]
    [Trait("Confirms", "ArcticArmourPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Arctic_Armours_answer_deals_its_own_cold_damage(int level)
    {
        if (!Ready) return;
        var biter = Still(205, 1_000_000);
        biter = biter with
        {
            Variety = new(biter.VarietyId, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40),
            Attack = new(1, 1, 2000, 7, 21391, 26777),
        };
        var cold = Gem("ArcticArmourPlayer").At(level)!.Combat!.Sets!.First(x => x.Damage.Count > 0).Damage["cold"];
        var s = Fight("ArmourBreakerPlayer", 1, "ArcticArmourPlayer", level, null, null, biter);
        int life = s.MonsterLife(0);
        for (double t = 1; t < 30 && s.MonsterLife(0) == life; t += 1 / 30.0) s.Tick(t);
        Assert.InRange(life - s.MonsterLife(0), cold.Min, cold.Max);
    }

    // ---- Raging Spirits ----

    [Theory]
    [Trait("Confirms", "RagingSpiritsPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Raging_Spirits_come_two_at_most_an_action_ten_at_most_and_last_five_seconds(int level)
    {
        if (!Ready) return;
        var s = Fight("SolarOrbPlayer", 1, "RagingSpiritsPlayer", level);
        int before = s.MinionIds.Count, most = 0, last = 0;
        Assert.Equal(0, before);
        double at = 1;
        for (int k = 0; k < 40; k++, at += 0.7)
        {
            s.Handle(PresetWorldPoe2.UseAt(Slot(0), 30, 0), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
            for (double t = at; t < at + 0.7; t += 1 / 30.0)
            {
                s.Tick(t);
                int now = s.MinionIds.Count;
                Assert.True(now - last <= 2);
                (most, last) = (Math.Max(most, now), now);
            }
        }
        Assert.InRange(most, 5, 10);
        int life = s.MonsterLife(0);
        Run(s, at, at + 3);
        Assert.True(s.MonsterLife(0) < life, "they attack");
        Run(s, at + 3, at + 6.5);
        Assert.Empty(s.MinionIds);
        // Two for each action, whatever it asks for, and the tenth is the last one that stays.
        at += 7;
        for (int k = 1; k <= 8; k++)
        {
            WornStats.Call(s, "SummonRagingSpirits", (ushort)(5000 + k), 7, at);
            Assert.Equal(Math.Min(10, 2 * k), s.MinionIds.Count);
        }
        Run(s, at, at + 4.9);
        Assert.Equal(10, s.MinionIds.Count);
        Run(s, at + 4.9, at + 5.1);
        Assert.Empty(s.MinionIds);
    }

    // 70 % of its hit is fire and the rest physical; its variety attacks 40 % faster than its attack's one second.
    [Fact]
    [Trait("Confirms", "RagingSpiritsPlayer")]
    public void A_raging_spirits_hit_is_seventy_percent_fire_and_it_attacks_faster()
    {
        if (!Ready) return;
        var s = Fight("SolarOrbPlayer", 1, "RagingSpiritsPlayer", 20);
        s.MonsterSpeeds = Poe2MonsterSpeeds.Load(PresetWorldPoe2.Table("monster-speeds.json"));
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SummonRagingSpirits", (ushort)100, 1, 1.0)!).Count();
        object spirit = WornStats.Call(s, "FindMinion", Assert.Single(s.MinionIds))!;
        var parts = (DamagePoe2)WornStats.Call(s, "MinionParts", spirit, 100.0, 1.0)!;
        Assert.Equal((30.0, 70.0, 100.0), (parts.Physical, parts.Fire, parts.Total));
        Assert.Equal(1.4, (double)WornStats.Call(s, "MinionSpeedMore", spirit, 1.0)!, 6);
        var swings = new List<double>();
        for (double t = 1; t < 5.9; t += 1 / 120.0)
            if (s.Tick(t).Any(m => m is [0x01, 0xc8, ..] && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MinionIds.FirstOrDefault())) swings.Add(t);
        Assert.True(swings.Count > 3);
        Assert.All(swings.Zip(swings.Skip(1)), p => Assert.InRange(p.Second - p.First, 1 / 1.4 - 0.02, 1 / 1.4 + 0.2));
    }

    // DefaultMonsterStats MinionDamage at the gem's minion level (4.42 at 2, 204.04 at 40) times the variety's 70 %, give or take 20 %.
    [Theory]
    [Trait("Confirms", "RagingSpiritsPlayer")]
    [InlineData(1, 2, 2)]
    [InlineData(20, 114, 170)]
    public void A_raging_spirit_hits_for_its_minion_levels_damage(int level, int least, int most)
    {
        if (!Ready) return;
        var s = Fight("SolarOrbPlayer", 1, "RagingSpiritsPlayer", level);
        var hits = new List<int>();
        for (int k = 0; k < 6; k++)
        {
            double at = 1 + k * 6;
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SummonRagingSpirits", (ushort)(100 + k), 1, at)!).Count();
            Assert.Single(s.MinionIds);
            for (double t = at; t < at + 6; t += 1 / 30.0)
            {
                int before = s.MonsterLife(0);
                s.Tick(t);
                if (s.MonsterLife(0) != before) hits.Add(before - s.MonsterLife(0));
            }
        }
        Assert.True(hits.Count >= 12, $"{hits.Count}");
        Assert.All(hits, h => Assert.InRange(h, least, most));
        if (most > least) Assert.True(hits.Max() - hits.Min() > (most - least) / 2, string.Join(' ', hits));
    }

    // ---- Blink ----

    [Theory]
    [Trait("Confirms", "BlinkReservationPlayer")]
    [InlineData(1, 40)]
    [InlineData(20, 49)]
    public void Blink_puts_the_player_its_way_ahead_once_a_cooldown(int level, int cells)
    {
        if (!Ready) return;
        var s = Blinker(level);
        double cooldown = PresetWorldPoe2.Gems.Triggered("BlinkPlayer")!.At(level)!.Combat!.CooldownMs / 1000.0;
        Assert.InRange(cooldown, 2.5, 4.5);
        Assert.Equal((200 + cells, 200), Blink(s, 30, 0, 1));                 // however near the pointer is
        Assert.Equal((200 + cells, 200), Blink(s, -30, 0, 1 + cooldown - 1.1));
        Assert.Equal((200, 200), Blink(s, -30, 0, 1 + cooldown + 0.2));
        // The client looks for the skill's way in its record.
        var record = s.PlayerSkills.Single(k => k.Id == InstanceGemsPoe2.FurtherSkillId(0));
        Assert.Contains((0x481eu, cells), record.SkillStats!);
        Assert.NotEmpty(s.ActivePersistent);
    }

    // dodge_roll_is_replaced_by_blink among the player's stats: without it the client's dodge key rolls (0x1401ae692).
    [Theory]
    [Trait("Confirms", "BlinkReservationPlayer")]
    [InlineData(true)]
    [InlineData(false)]
    public void Blink_tells_the_client_that_it_replaces_the_dodge_roll_while_it_is_on(bool passiveRules)
    {
        if (!Ready) return;
        uint flag = 0x481du;
        List<int> Told(IEnumerable<byte[]> sent) => [.. sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId)
            .Select(GearSpiritPoe2Tests.StatsOf).Where(s => s.ContainsKey(flag)).Select(s => s[flag])];
        static List<byte[]> Ticks(InstanceSessionPoe2 s, double from, double to)
        {
            List<byte[]> sent = [];
            for (double t = from; t < to; t += 1 / 30.0) sent.AddRange(s.Tick(t));
            return sent;
        }
        // The gem panel's switch (C→S 0x67), for all three weapon sets.
        static byte[] Panel(bool on) => Convert.FromHexString($"006700{Slot(0):X8}000000000000000007" + (on ? "010101" : "000000") + new string('0', 96));
        static InstanceSessionPoe2 With(params SavedGem[] gems) => PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Still(300, 1000)]);

        Assert.Empty(Told(Ticks(With(), 0.1, 1)));
        var s = With(new SavedGem(Gem("BlinkReservationPlayer").Hash, 1, 0));
        s.SetUpPassiveRules(PresetWorldPoe2.PassiveTree, passiveRules);
        Assert.Equal([1], Told(Ticks(s, 0.1, 1)).Distinct());
        Assert.Equal([0], Told([.. s.Handle(Panel(false), 1), .. Ticks(s, 1.1, 2)]).Distinct());
        Assert.Equal([1], Told([.. s.Handle(Panel(true), 2), .. Ticks(s, 2.1, 3)]).Distinct());
    }

    [Theory]
    [Trait("Confirms", "BlinkReservationPlayer")]
    [InlineData(true, 240)]
    [InlineData(false, 209)]
    public void Blink_crosses_a_pit_and_stops_at_a_wall(bool pit, int x)
    {
        if (!Ready) return;
        var s = Blinker(1);
        static bool Gap(int cx) => cx is >= 210 and < 216;
        typeof(InstanceSessionPoe2).GetField("_playerWalkable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(s, (Func<int, int, bool>)((cx, _) => !Gap(cx)));
        s.ShotGrid = ([.. Enumerable.Range(0, 400 * 400).Select(i => (byte)(Gap(i % 400) && !pit ? 0 : 5))], 400, 400);
        Assert.Equal((x, 200), Blink(s, 30, 0, 1));
    }
}

/// <summary>Mirage Deadeye and Projected Mirage.</summary>
public class SpiritMiragesPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    [Fact]
    public void A_freeze_of_the_player_leaves_the_mirages_shot()
    {
        if (!Ready) return;
        var s = Archer("MetaMirageArcherPlayer", 1, "LightningArrowPlayer");
        Roll(s, 5);
        double t = 5.07;
        for (; s.Mirage!.Value.Shots == 0; t += 0.01) s.Tick(t);   // its 0x1c8 is out, its arrow not yet
        int life = s.MonsterLife(0);
        WornStats.Call(s, "FreezePlayer", t);
        for (; s.Mirage!.Value.Shots == 1 && s.MonsterLife(0) == life; t += 0.01) s.Tick(t);
        Assert.Equal(1, s.Mirage!.Value.Shots);
        Assert.True(s.MonsterLife(0) < life);
    }

    // ---- Mirage Deadeye and Projected Mirage ----

    static InstanceSessionPoe2 Archer(string mirage, int level, string? socketed, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem("LightningArrowPlayer").Hash, 10, 0), new(Gem(mirage).Hash, level, 1), new(Gem("IceNovaPlayer").Hash, 1, 2)];
        if (socketed is not null) gems.Add(new(Gem(socketed).Hash, 10, 1, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, gems, monsters.Length > 0 ? monsters : [Still(225, 100_000_000)]);
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Id.Contains("/Bows/", StringComparison.Ordinal) && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    // The client reads the hands of the active weapon set out of the message that creates the copy: without them it uses no attack.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_mirage_holds_the_bow_in_the_weapon_set_it_was_made_in(byte set)
    {
        if (!Ready) return;
        var s = Archer("MetaMirageDeadeyePlayer", 1, "LightningArrowPlayer");
        string bow = PresetWorldPoe2.Items.Values.Where(t => t.Id.Contains("/Bows/", StringComparison.Ordinal) && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        if (set == 1)
        {
            s.Handle([0x00, 0xfe, 0x00, 1], 1);
            s.Arrange("wear", 1.1, bow);
        }
        Assert.Equal(set, s.WeaponSet);
        var shots = new List<string>();
        s.MonsterTrace = l => { if (l.StartsWith("lab-shot ", StringComparison.Ordinal)) shots.Add(l); };
        var sent = s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 225, 200), 2).ToList();
        s.Handle(Convert.FromHexString("01AC00"), 2.05);
        for (double t = 2.06; t < 4; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        Assert.True(s.Mirage!.Value.Shots > 0);
        string made = Convert.ToHexString(sent.First(m => m[0] == 0x02 && m[1] == 0xf7 && Convert.ToHexString(m).Contains("4D0069007200610067006500", StringComparison.Ordinal)));
        // Three records, then the byte ActorKeepsAim ("wear" leaves set I without its bow).
        string empty = "000000000000", hand = "0E0000000000", end = InstanceGemsPoe2.ActorKeepsAim.ToString("X2");
        Assert.Contains(set == 0 ? hand + empty + empty + end : hand + empty + end, made, StringComparison.Ordinal);
        // Its shots carry its own number in the lab's log.
        Assert.Contains(shots, l => !l.Contains($" actor {InstanceSessionPoe2.DefaultPlayerId} ", StringComparison.Ordinal));
    }

    static void Shoot(InstanceSessionPoe2 s, double at, uint? skill = null)
    {
        s.Handle(PresetWorldPoe2.UseOn(skill ?? Slot(0), s.MonsterId(0), 225, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        s.Tick(at + 0.06);
    }

    [Theory]
    [Trait("Confirms", "MetaMirageDeadeyePlayer")]
    [InlineData("MetaMirageDeadeyePlayer", 1, 4.05)]
    [InlineData("MetaMirageDeadeyePlayer", 20, 5.0)]
    [Trait("Confirms", "MetaMirageArcherPlayer")]
    [InlineData("MetaMirageArcherPlayer", 1, 5.05)]
    [InlineData("MetaMirageArcherPlayer", 20, 6.0)]
    public void A_mirage_comes_by_its_trigger_every_ten_seconds_and_stays_its_time(string gem, int level, double seconds)
    {
        if (!Ready) return;
        bool roll = gem == "MetaMirageArcherPlayer";
        var s = Archer(gem, level, "LightningArrowPlayer");
        void Trigger(double at) { if (roll) Roll(s, at); else Shoot(s, at); }
        // What does not trigger it: a spell, and the other gem's trigger.
        Shoot(s, 1, Slot(2));
        Run(s, 1.1, 3);
        if (roll) Shoot(s, 3); else Roll(s, 3);
        Run(s, 3.1, 5);
        Assert.Null(s.Mirage);
        Trigger(5);
        Assert.NotNull(s.Mirage);
        Assert.Equal(seconds, s.Mirage!.Value.Until - 5, 2);
        Run(s, 5.1, 5 + seconds - 0.1);
        Assert.NotNull(s.Mirage);
        Run(s, 5 + seconds - 0.1, 5 + seconds + 0.1);
        Assert.Null(s.Mirage);
        Trigger(14.8);
        Run(s, 14.9, 16.5);
        Assert.Null(s.Mirage);
        Trigger(16.5);
        Assert.NotNull(s.Mirage);
        // Spirit: none for the ascendancy's, 60 for the gem's.
        Assert.Equal(roll ? 60 : 0, s.SpiritReserved);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MetaMirageDeadeyePlayer")]
    [InlineData("MetaMirageDeadeyePlayer", 1, 0.5)]
    [InlineData("MetaMirageDeadeyePlayer", 20, 0.5)]
    [Trait("Confirms", "MetaMirageArcherPlayer")]
    [InlineData("MetaMirageArcherPlayer", 1, 0.7)]
    [InlineData("MetaMirageArcherPlayer", 20, 0.7)]
    public void A_mirages_shot_deals_its_share_of_the_players_own(string gem, int level, double share)
    {
        if (!Ready) return;
        // The player's own shots of the same attack at the same monster, with the mirage's gem empty.
        var own = WornStats.Roll(Archer(gem, level, null), new ItemWorldPoe2.Always(0.5));
        double at = 2, mine = own.MonsterLife(0), theirs = 0;
        Shoot(own, at);
        Run(own, at + 0.06, at + 1.5);
        mine -= own.MonsterLife(0);
        Assert.Null(own.Mirage);
        // The mirage's: all the monster loses, less the player's own shot when that is the trigger.
        bool roll = gem == "MetaMirageArcherPlayer";
        var s = WornStats.Roll(Archer(gem, level, "LightningArrowPlayer"), new ItemWorldPoe2.Always(0.5));
        int shots = 0;
        for (int k = 0; k < 2; k++, at += 11)
        {
            int life = s.MonsterLife(0), fired = 0;
            if (roll) Roll(s, at, k % 2 == 0 ? -3 : 3); else Shoot(s, at);
            for (double t = at + 0.06; t < at + 10.9; t += 1 / 30.0) { s.Tick(t); if (s.Mirage is { } m) fired = m.Shots; }
            theirs += life - s.MonsterLife(0) - (roll ? 0 : mine);
            shots += fired;
        }
        output.WriteLine($"{shots} shots, {theirs / shots:0} each, the player's {mine:0}");
        Assert.True(shots > 3, $"{shots} shots");
        Assert.InRange(theirs / shots / mine, share * 0.98, share * 1.02);
    }

    [Theory]
    [Trait("Confirms", "MetaMirageDeadeyePlayer")]
    [InlineData("LightningArrowPlayer", true)]
    [InlineData("IceShotPlayer", true)]
    [InlineData("PhantasmalArrowPlayer", false)]                 // a projectile attack without MirageArcherCanUse
    [InlineData("IceNovaPlayer", false)]
    [InlineData("ArmourBreakerPlayer", false)]
    [InlineData(null, false)]
    public void A_mirage_uses_only_the_socketed_attacks_its_support_allows(string? socketed, bool comes)
    {
        if (!Ready) return;
        var s = Archer("MetaMirageDeadeyePlayer", 1, socketed);
        Shoot(s, 2);
        Assert.Equal(comes, s.Mirage is not null);
        if (!comes) return;
        Run(s, 2.06, 5);
        Assert.True(s.Mirage!.Value.Shots > 1);
    }

    // A grenade lies until its fuse ends, and the mirage has the grenade's own three uses.
    [Fact]
    [Trait("Confirms", "MetaMirageDeadeyePlayer")]
    [Trait("Confirms", "MetaMirageArcherPlayer")]
    public void A_mirage_throws_a_socketed_grenade_as_often_as_its_uses_allow()
    {
        if (!Ready) return;
        string crossbow = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == Poe2Items.CrossbowWieldable && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        var s = Archer("MetaMirageArcherPlayer", 1, "ExplosiveGrenadePlayer");
        s.Arrange("wear", 1, crossbow);
        Roll(s, 2);
        double first = 0;
        int life = s.MonsterLife(0), shots = 0;
        for (double t = 2.06; t < 7; t += 1 / 30.0) { s.Tick(t); if (s.Mirage is { } m) shots = m.Shots; if (first == 0 && s.MonsterLife(0) < life) first = t; }
        Assert.InRange(shots, 3, 4);                                         // three uses, and one of 5 s at the most
        Assert.True(first > 3, $"{first}");
    }
}

/// <summary>The other reserved gems: from Blasphemy to Mana Remnants and Siphon Elements.</summary>
public class SpiritReservedPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    [Theory]
    [Trait("Confirms", "BlasphemyPlayer")]
    [InlineData(1, -10)]
    [InlineData(20, -11)]                                                        // 20 % less damage, 50 and 41 % less of it
    public void Blasphemys_curse_shows_its_strength_on_the_monster(int level, int value)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "BlasphemyPlayer", level, "EnfeeblePlayer", null, Low(260));
        s.PlaceMonster(0, (222, 200), 1);
        var sent = new List<byte[]>();
        for (double t = 1; t < 2; t += 1 / 30.0) sent.AddRange(s.Tick(t));
        Assert.Equal([value], ShownValues(s, sent, "curse_enfeeble"));
    }

    // ---- Blasphemy ----

    [Theory]
    [Trait("Confirms", "BlasphemyPlayer")]
    [InlineData(1, 0.50)]
    [InlineData(20, 0.59)]
    public void Blasphemy_lays_its_curse_on_who_is_near_and_only_there(int level, double share)
    {
        if (!Ready) return;
        // 15 units of the curse at level 1 and 10 of the gem: 2.5 m, 23 cells and the monster's size. One inside, one outside.
        var s = Fight("ArmourBreakerPlayer", 1, "BlasphemyPlayer", level, "EnfeeblePlayer", null, Low(222), Low(226));
        Run(s, 1, 2);
        Assert.Equal(60, s.SpiritReserved);
        Assert.Equal(["EnfeeblePlayer"], s.MonsterDebuffs(0, 2));
        Assert.Empty(s.MonsterDebuffs(1, 2));
        Assert.Equal(1 - (int)(20 * share) / 100.0, s.MonsterDamageMore(0, 2), 6);
        Run(s, 2, 30);                                                       // no duration
        Assert.Equal(["EnfeeblePlayer"], s.MonsterDebuffs(0, 30));
        Roll(s, 30, -8);                                                         // away from it, and the curse is gone
        Run(s, 30.1, 32);
        Assert.Empty(s.MonsterDebuffs(0, 32));
        Assert.Equal(1, s.MonsterDamageMore(0, 32));
    }

    [Theory]
    [Trait("Confirms", "BlasphemyPlayer")]
    [InlineData(1, 1.20)]
    [InlineData(20, 1.23)]
    public void Blasphemys_curse_makes_the_hits_of_its_element_stronger_by_its_share(int level, double more)
    {
        if (!Ready) return;
        double Mean(string? curse)
        {
            var s = Fight("IceNovaPlayer", 20, "BlasphemyPlayer", level, curse, null, Low(202));
            Even(s);
            double at = 2, sum = 0;
            for (int k = 0; k < 10; k++, at += 2.5) { int life = s.MonsterLife(0); s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 202, 200), at); s.Handle(Convert.FromHexString("01AC00"), at + 0.1); Run(s, at + 0.1, at + 2.4); sum += life - s.MonsterLife(0); }
            return sum / 10;
        }
        // Elemental Weakness: -40 % at level 1, 50 % of it and 59 %.
        double plain = Mean(null);
        Assert.True(plain > 100, $"{plain}");
        Assert.InRange(Mean("ElementalWeaknessPlayer"), plain * more - 1.5, plain * more + 1.5);             // whole numbers
        Assert.InRange(Mean("DespairPlayer") / Mean(null), 0.999, 1.001);
    }

    [Theory]
    [Trait("Confirms", "BlasphemyPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Blasphemy_reserves_for_each_curse(int level)
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior,
            [new(Gem("BlasphemyPlayer").Hash, level, 1), new(Gem("EnfeeblePlayer").Hash, 1, 1, 0), new(Gem("DespairPlayer").Hash, 1, 1, 1)], [Low(202)]);
        Run(s, 0.1, 2);
        Assert.Equal(120, s.SpiritReserved);
        Assert.Single(s.MonsterDebuffs(0, 2));                               // one curse to a target
    }

    // ---- Alchemist's Boon ----

    // One charge at a time by chance, a sixtieth of the number a second (Poe2FlaskRules.AnyFlaskOne: recorded on the official server,
    // 28 Dec, 1.0.1, the drawing rule ours): ten minutes, the flask emptied each minute.
    static int ChargesOfTenMinutes(InstanceSessionPoe2 s)
    {
        s.ChargeRandom = new Random(1);
        int gained = 0;
        for (int minute = 0; minute < 10; minute++)
        {
            var flask = Assert.Single(s.Flasks);
            flask.Item.GetType().GetProperty("Charges")!.SetValue(flask.Item, 0);
            Run(s, 2 + 60 * minute, 62 + 60 * minute);
            gained += Assert.Single(s.Flasks).Item.Charges;
        }
        return gained;
    }

    [Theory]
    [Trait("Confirms", "AlchemistsBoonPlayer")]
    [InlineData(1, 21)]
    [InlineData(20, 40)]
    public void Alchemists_Boon_fills_the_flasks_over_time(int level, int perMinute)
    {
        if (!Ready) return;
        int Gained(string? spirit)
        {
            var life = PresetWorldPoe2.Items["Metadata/Items/Flasks/FourFlaskLife1"];
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, spirit is null ? [] : [new(Gem(spirit).Hash, level, 1)], [Low(202)],
                items: [new SavedItem(InstanceFlasksPoe2.FlaskInventoryId, 0, 0, life.Hash, 1)]);
            Run(s, 1, 2);
            return ChargesOfTenMinutes(s);
        }
        Assert.Equal(0, Gained(null));
        Assert.InRange(Gained("AlchemistsBoonPlayer"), perMinute * 10 - 30, perMinute * 10 + 30);
    }

    // A life flask drunk with a minion in the presence: the minion gets the gem's share of what the player recovers.
    [Theory]
    [Trait("Confirms", "AlchemistsBoonPlayer")]
    [InlineData(1, 0.15)]
    [InlineData(20, 0.34)]
    public void Alchemists_Boon_gives_the_minions_their_share_of_a_life_flask(int level, double share)
    {
        if (!Ready) return;
        (int Player, int Minion) Healed(bool boon)
        {
            var life = PresetWorldPoe2.Items["Metadata/Items/Flasks/FourFlaskLife1"];
            List<SavedGem> gems = [new(Gem("SummonSkeletalWarriorsPlayer").Hash, 20, 0)];
            if (boon) gems.Add(new(Gem("AlchemistsBoonPlayer").Hash, level, 1));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Low(900)], items: [new SavedItem(InstanceFlasksPoe2.FlaskInventoryId, 0, 0, life.Hash, 1)]);
            Run(s, 0.1, 8);
            uint id = s.MinionIds[0];
            var minion = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_minions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)
                .Cast<object>().First();
            minion.GetType().GetField("Life")!.SetValue(minion, 1);
            WornStats.Set(s, "_playerLife", 1);
            int player = 1, gained = 0;
            s.Handle(Convert.FromHexString("008C0000000000"), 8);
            for (double t = 8; t < 14; t += 1 / 30.0) { s.Tick(t); gained += s.PlayerLife - player; player = s.PlayerLife; }
            return (gained, s.MinionLife(id)!.Value - 1);
        }
        var (_, plain) = Healed(false);
        var (recovered, minion) = Healed(true);
        output.WriteLine($"the player {recovered}, the minion {minion}, without the gem {plain}");
        Assert.True(recovered >= 40);
        Assert.InRange((minion - plain) / (double)recovered, share - 0.03, share + 0.03);
    }

    // ---- Cast on Dodge ----

    [Theory]
    [Trait("Confirms", "MetaCastOnDodgePlayer")]
    [InlineData(1, 1.0)]
    [InlineData(20, 1.57)]
    public void Cast_on_Dodge_gathers_two_energy_for_each_metre_rolled(int level, double generated)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "MetaCastOnDodgePlayer", level, "IceNovaPlayer", null, Low(203));
        Assert.Equal(100, s.SpiritReserved);
        Run(s, 1, 5);
        Assert.Equal(0, s.EnergyOf(Slot(1)));                                // nothing without a roll
        Roll(s, 5);
        Run(s, 5.1, 5.4);
        double inside = s.EnergyOf(Slot(1));
        Run(s, 5.4, 7);
        // The roll's 46 cells are 5 metres; its end is a whole cell.
        Assert.InRange(s.EnergyOf(Slot(1)), 9.7 * generated, 10.2 * generated);
        Assert.InRange(inside, 1, s.EnergyOf(Slot(1)) - 1);                  // as it goes
    }

    [Fact]
    [Trait("Confirms", "MetaCastOnDodgePlayer")]
    public void Cast_on_Dodges_spell_goes_off_in_the_roll_that_fills_its_energy()
    {
        if (!Ready) return;
        // Ice Nova: one energy for 10 ms of its cast time.
        int ms = Gem("IceNovaPlayer").Effect.CastMs;
        int rolls = (int)Math.Ceiling(ms / 10.0 / 10);
        var s = Fight("ArmourBreakerPlayer", 1, "MetaCastOnDodgePlayer", 1, "IceNovaPlayer", null, Low(203));
        double at = 2;
        int life = s.MonsterLife(0), used = 0;
        while (s.MonsterLife(0) == life && used < 30) { Roll(s, at, used++ % 2 == 0 ? -3 : 3); Run(s, at + 0.1, at + 1.4); at += 1.5; }
        Assert.InRange(used, rolls, rolls + 1);
        Assert.True(s.MonsterLife(0) < life);
        Assert.InRange(s.EnergyOf(Slot(1)), 0, 10);
    }

    // ---- Trail of Caltrops ----

    [Theory]
    [Trait("Confirms", "TrailOfCaltropsPlayer")]
    // Its own base damage 6 to 9 at 35 %, and 159 to 238 at 143 %.
    [InlineData(1, 2, 4)]
    [InlineData(20, 227, 341)]
    public void A_roll_leaves_three_caltrops_that_hurt_and_maim_who_comes_near(int level, int least, int most)
    {
        if (!Ready) return;
        // Far off, nothing sets them off: they lie for 8 s.
        var alone = Fight("ArmourBreakerPlayer", 1, "TrailOfCaltropsPlayer", level, null, null, Low(400));
        Assert.Equal(30, alone.SpiritReserved);
        Run(alone, 1, 2);
        Assert.Empty(alone.Caltrops);
        Roll(alone, 2);
        Run(alone, 2.1, 3.5);
        Assert.Equal(3, alone.Caltrops.Count);
        Run(alone, 3.5, 9.9);
        Assert.Equal(3, alone.Caltrops.Count);
        Run(alone, 9.9, 11.5);
        Assert.Empty(alone.Caltrops);
        // At 5, 25 and 45 % of the way of 46 cells.
        Roll(alone, 12);
        Run(alone, 12.1, 13.5);
        var start = alone.Caltrops[0];
        Assert.InRange(Math.Abs(alone.Caltrops[1].X - start.X), 8, 11);
        Assert.InRange(Math.Abs(alone.Caltrops[2].X - start.X), 17, 20);

        // An enemy beside the first of them: one hit of its own damage, without the weapon's, and maimed.
        var hits = new List<int>();
        for (int k = 0; k < 40; k++)
        {
            var s = Fight("ArmourBreakerPlayer", 1, "TrailOfCaltropsPlayer", level, null, null, Low(198));
            s.AilmentRandom = new Random(k);
            int life = s.MonsterLife(0);
            Roll(s, 2);
            Run(s, 2.1, 3.5);
            if (life == s.MonsterLife(0)) continue;
            hits.Add(life - s.MonsterLife(0));
            Assert.InRange(s.MonsterMaimed(0, 3.5), 0.69, 0.71);
        }
        Assert.True(hits.Count > 0);
        Assert.All(hits, h => Assert.InRange(h, least, most * 2));   // twice: a critical hit
        // Without it a roll hurts nobody.
        var without = Fight("ArmourBreakerPlayer", 1, null, 1, null, null, Low(198));
        int before = without.MonsterLife(0);
        Roll(without, 2);
        Run(without, 2.1, 3.5);
        Assert.Equal(before, without.MonsterLife(0));
    }

    [Fact]
    public void A_caltrop_that_rearms_lies_on_after_it_was_set_off()
    {
        if (!Ready) return;
        // The client's own roll of the caltrop that was set off, 0 to 99, seeded with its action (0x141ed1150): of the one that has rearmed.
        int? roll = null, third = null;
        (int Lost, int Left) After(int chance)
        {
            var s = Fight("ArmourBreakerPlayer", 1, "TrailOfCaltropsPlayer", 20, null, null, Low(198));
            s.BonusPlayerStats["hazard_rearm_surpassing_%_chance"] = chance;
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
            s.AilmentRandom = new ItemWorldPoe2.Always(0.5);
            int life = s.MonsterLife(0);
            Roll(s, 2);
            for (double t = 2.1; t < 6; t += 1 / 30.0)
            {
                s.Tick(t);
                foreach (object h in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_hazards")!)
                    if ((uint)Of(h, "Rearmed") == 1)
                    {
                        int Of99(uint rearmed) => new Poe2TinyMt((ushort)Of(h, "Sequence"), 0, s.PlayerId, rearmed, 0, 0, 0, 0).Range(0, 99);
                        (roll, third) = (roll ?? Of99(0), third ?? Of99(2));
                    }
            }
            return (life - s.MonsterLife(0), s.Caltrops.Count);
        }
        static object Of(object h, string name) => h.GetType().GetProperty(name)!.GetValue(h)!;
        var plain = After(0);
        Assert.True(plain.Lost > 0);
        Assert.InRange(After(100).Lost / (double)plain.Lost, 1.9, 2.1);
        Assert.InRange(roll!.Value, 1, 98);
        Assert.Equal(plain, After(roll.Value));   // a roll is not under itself
        Assert.InRange(After(roll.Value + 1).Lost / (double)plain.Lost, 1.9, 2.1);
        // Twice for certain, and once more by the roll that has two rearms in its seed.
        Assert.InRange(After(200 + third!.Value).Lost / (double)plain.Lost, 2.9, 3.1);
        Assert.InRange(After(201 + third.Value).Lost / (double)plain.Lost, 3.9, 4.1);
    }

    // ---- Spirits of Solerai ----

    [Theory]
    [Trait("Confirms", "SpiritsOfSoleraiPlayer")]
    [InlineData(1, 6)]
    [InlineData(20, 9)]
    public void A_fire_spell_manifests_one_spirit_for_twelve_seconds(int level, int most)
    {
        if (!Ready) return;
        var s = Fight("FlameWallPlayer", 1, "SpiritsOfSoleraiPlayer", level, null, "IceNovaPlayer", Low(500));
        Assert.Equal(30, s.SpiritReserved);
        void Cast(uint skill, double at) { s.Handle(PresetWorldPoe2.UseAt(skill, 5, 0), at); s.Handle(Convert.FromHexString("01AC00"), at + 0.1); }
        Cast(Slot(2), 2);
        Run(s, 2.1, 4);
        Assert.Equal(0, Spirits(s));                    // a cold spell
        Cast(Slot(0), 4);
        double came = 0, went = 0;
        for (double t = 4.1; t < 20; t += 1 / 30.0) { s.Tick(t); if (Spirits(s) > 0 && came == 0) came = t; if (came > 0 && went == 0 && Spirits(s) == 0) went = t; Assert.InRange(Spirits(s), 0, 1); }
        Assert.InRange(went - came, 11.9, 12.1);
        int highest = 0;
        for (double t = 20; t < 40; t += 1.2) { Cast(Slot(0), t); Run(s, t + 0.1, t + 1.2); highest = Math.Max(highest, Spirits(s)); }
        Assert.Equal(most, highest);
    }

    [Theory]
    [Trait("Confirms", "SpiritsOfSoleraiPlayer")]
    [InlineData(1, 2, 2)]
    [InlineData(20, 43, 65)]
    public void The_spirit_casts_its_spell_at_an_enemy_with_the_players_increases(int level, int least, int most)
    {
        if (!Ready) return;
        // Flame Wall is cast far off, so what is lost comes from the spirit; its ignite is left out by the drop of a single tick.
        List<int> Hits(int increase, out double gap)
        {
            var s = Fight("FlameWallPlayer", 1, "SpiritsOfSoleraiPlayer", level, null, null, Low(212));
            s.BonusPlayerStats["spell_damage_+%"] = increase;
            s.Handle(PresetWorldPoe2.UseAt(Slot(0), -40, 0), 2);
            s.Handle(Convert.FromHexString("01AC00"), 2.1);
            var hits = new List<int>(); var at = new List<double>();
            for (double t = 2.1; t < 16; t += 1 / 30.0)
            {
                int life = s.MonsterLife(0);
                s.Tick(t);
                if (life - s.MonsterLife(0) >= least) { hits.Add(life - s.MonsterLife(0)); at.Add(t); }
            }
            gap = hits.Count > 2 ? (at[^1] - at[0]) / (hits.Count - 1) : 0;
            return hits;
        }
        var plain = Hits(0, out double every);
        Assert.InRange(plain.Count, 7, 13);
        Assert.InRange(every, 0.95, 1.4);
        Assert.All(plain, h => Assert.InRange(h, least, most * 2 + 1));
        Assert.InRange(Hits(300, out _).Average() / plain.Average(), 3.2, 4.8);
    }

    // ---- Berserk and Eternal Rage ----

    [Theory]
    [Trait("Confirms", "BerserkPlayer")]
    [InlineData(1, 1.40)]
    [InlineData(20, 1.59)]
    public void Berserk_makes_rage_stronger(int level, double effect)
    {
        if (!Ready) return;
        double Dealt(string? spirit, int rage)
        {
            var s = Fight("ArmourBreakerPlayer", 1, spirit, level);
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 100_000;
            s.Arrange("life", 1, "on");
            if (rage > 0) _ = s.GainRage(rage, 1.1).Count();
            return Use(s, Slot(0), 1.2);
        }
        double plain = Dealt(null, 0);
        Assert.True(plain > 0);
        Assert.InRange(Dealt("BerserkPlayer", 0) / plain, 0.99, 1.01);
        Assert.InRange(Dealt(null, 30) / plain, 1.29, 1.31);
        Assert.InRange(Dealt("BerserkPlayer", 30) / plain, 1 + 0.3 * effect - 0.015, 1 + 0.3 * effect + 0.01);
    }

    [Fact]
    [Trait("Confirms", "BerserkPlayer")]
    public void Berserk_takes_life_for_the_rage_held_and_none_while_it_goes()
    {
        if (!Ready) return;
        double Share(string? spirit, double from, double to, int rage)
        {
            var s = Fight("ArmourBreakerPlayer", 1, spirit, 1, null, null, Low(400));
            Run(s, 1, 2);
            int full = s.PlayerLife;
            if (rage > 0) _ = s.GainRage(rage, 2).Count();
            Run(s, 2, from);
            int before = s.PlayerLife;
            Run(s, from, to);
            return (before - s.PlayerLife) / (double)full;
        }
        // 6 % a minute for each: 3 % a second with 30, 1 % with 10, for the 4 seconds that the loss is held off.
        Assert.InRange(Share("BerserkPlayer", 2, 5, 30), 0.087, 0.093);
        Assert.InRange(Share("BerserkPlayer", 2, 5, 10), 0.028, 0.032);
        Assert.Equal(0, Share("BerserkPlayer", 6.2, 9, 30));
        Assert.Equal(0, Share("BerserkPlayer", 2, 5, 0));
        Assert.Equal(0, Share(null, 2, 5, 30));
    }

    [Theory]
    [Trait("Confirms", "EternalRagePlayer")]
    [InlineData(1, 60, 15)]
    [InlineData(20, 5, 25)]
    public void Eternal_Rage_regenerates_rage(int level, double seconds, int gained)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "EternalRagePlayer", level, null, null, Low(400));
        Assert.Equal(100, s.SpiritReserved);
        int before = s.CurrentRage;
        Run(s, 1, 1 + seconds);
        Assert.InRange(s.CurrentRage - before, gained - 1, gained + 1);
        var without = Fight("ArmourBreakerPlayer", 1, null, 1, null, null, Low(400));
        Run(without, 1, 1 + seconds);
        Assert.Equal(0, without.CurrentRage);
    }

    // ---- Grim Feast ----

    // 35 % of a dead warrior's life in its remnant, the player beside it; the level's most is 47 and 66124.
    [Theory]
    [Trait("Confirms", "GrimFeastPlayer")]
    [InlineData(1, 47)]
    [InlineData(20, 66124)]
    public void Grim_Feast_stores_a_share_of_a_dead_minions_life(int level, int most)
    {
        if (!Ready) return;
        var s = Warriors(level);
        int life = LifeOf(s);
        Assert.True(life * 0.35 > 47);
        Dies(s, 2);
        Assert.Single(s.Remnants);
        WornStats.Call(s, "StoreGrimLife", 0.0, 2.0);
        Assert.Equal(0, s.GrimFeastStored);                       // nothing before it is collected
        Run(s, 2, 3);
        Assert.Equal((int)Math.Min(most, life * 0.35), s.GrimFeastStored);
        var without = Warriors(level, on: false);
        Dies(without, 2);
        Assert.Empty(without.Remnants);
        var away = Warriors(level);
        away.BonusPlayerStats["presence_area_+%"] = -100;          // nothing is in the presence
        Dies(away, 2);
        Assert.Empty(away.Remnants);
    }

    // Three deaths' shares (105 %) bring one back at once, two deaths' do not, and it takes no more than it can pay for.
    [Theory]
    [Trait("Confirms", "GrimFeastPlayer")]
    [InlineData(1, "Skeletal Frost Mage", 1)]
    [InlineData(20, "Skeletal Warrior", 20)]
    public void Grim_Resurrection_brings_back_the_minions_the_stored_life_pays_for(int level, string minion, int minionLevel)
    {
        if (!Ready) return;
        var s = Warriors(level, warriors: minionLevel, minion: minion);
        int life = LifeOf(s), all = s.MinionsOf(Slot(0)).Count;
        double at = 2;
        for (int death = 1; death <= 2; death++, at += 9)
        {
            Dies(s, at);
            Run(s, at, at + 0.7);
            Assert.InRange(s.GrimFeastStored, (int)(0.35 * death * life) - 1, 0.35 * death * life + 1);
            Assert.False(Resurrects(s, at + 0.7));
            Assert.Equal(all - 1, s.MinionsOf(Slot(0)).Count);
            Run(s, at + 0.7, at + 9);                              // the Reviving timer: 8 seconds
            Assert.Equal(all, s.MinionsOf(Slot(0)).Count);
        }
        Dies(s, at);
        Run(s, at, at + 0.7);
        Assert.True(Resurrects(s, at + 0.7));
        Run(s, at + 0.7, at + 2.2);
        Assert.Equal(all, s.MinionsOf(Slot(0)).Count);
        Assert.Equal(0, s.GrimFeastStored);
        if (all < 2) return;
        s.BonusPlayerStats["presence_area_+%"] = -100;             // no more remnants
        WornStats.Call(s, "StoreGrimLife", 1.4 * life, at + 3);
        for (int k = 0; k < all; k++) Dies(s, at + 3);
        Assert.True(Resurrects(s, at + 3));
        Run(s, at + 3, at + 4.5);
        Assert.Single(s.MinionsOf(Slot(0)));
    }

    // At its first level it can store 47: a warrior of level 1 has more life than that. Of a mage and a warrior the warrior comes first.
    [Fact]
    public void Grim_Resurrection_takes_the_greater_life_first_and_none_above_what_it_can_store()
    {
        if (!Ready) return;
        var small = Warriors(1, warriors: 1);
        Assert.True(LifeOf(small) > 47);
        WornStats.Call(small, "StoreGrimLife", 1000.0, 2.0);
        Dies(small, 2);
        Assert.False(Resurrects(small, 2.1));

        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Frost Mage").Hash, 20, 0),
            new(Gem("GrimFeastPlayer").Hash, 20, 1), new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Warrior").Hash, 20, 2)], [Still(500, 1_000_000)]);
        s.BonusPlayerStats["base_spirit"] = 500;
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 3);
        Assert.NotEmpty(s.MinionsOf(Slot(0)));
        Assert.NotEmpty(s.MinionsOf(Slot(2)));
        var warrior = WornStats.Call(s, "FindMinion", s.MinionsOf(Slot(2))[0])!;
        int life = (int)warrior.GetType().GetProperty("MaximumLife")!.GetValue(warrior)!;
        Assert.True(life > LifeOf(s));
        s.BonusPlayerStats["presence_area_+%"] = -100;
        while (s.MinionsOf(Slot(0)).Count + s.MinionsOf(Slot(2)).Count > 0) Dies(s, 3);
        WornStats.Call(s, "StoreGrimLife", life + 1.0, 3.0);
        Assert.True(Resurrects(s, 3.1));
        Run(s, 3.1, 4.6);
        Assert.Empty(s.MinionsOf(Slot(0)));
        Assert.Single(s.MinionsOf(Slot(2)));
    }

    [Fact]
    public void Grim_Resurrection_has_a_cooldown_of_a_second() => Assert.True(!Ready || PresetWorldPoe2.Gems.Triggered("GrimFeastResummonPlayer")!.At(1)!.Combat!.CooldownMs == 1000);

    // Its use is spent at its clip's contact (gems.json cooldownAt 2), 270 of 500 ms in the one its 0.4 s take (player-clips.json): a roll
    // before that costs no cooldown and leaves the stored life; one that goes through has its whole second from the contact on.
    [Fact]
    public void Grim_Resurrection_cut_by_a_roll_before_its_contact_costs_no_cooldown()
    {
        if (!Ready) return;
        var effect = PresetWorldPoe2.Gems.Triggered("GrimFeastResummonPlayer")!.Effect;
        Assert.Equal((2, 400), (effect.CooldownAt, effect.CastMs));
        uint skill = InstanceGemsPoe2.FurtherSkillId(1);
        var s = Warriors(20);
        s.PlayerClips = PresetWorldPoe2.Clips;                      // without the clips the use is spent at the start
        int all = s.MinionsOf(Slot(0)).Count;
        s.BonusPlayerStats["presence_area_+%"] = -100;             // no remnant beside the stored life
        WornStats.Call(s, "StoreGrimLife", 1.4 * LifeOf(s), 2.0);
        int stored = s.GrimFeastStored;
        Dies(s, 2);

        Assert.True(Resurrects(s, 2.1));
        Assert.NotEmpty(s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 10), 2.16));
        Run(s, 2.17, 3.6);
        Assert.Null(s.CooldownEnds(skill));
        Assert.Equal((stored, all - 1), (s.GrimFeastStored, s.MinionsOf(Slot(0)).Count));

        Assert.True(Resurrects(s, 3.6));
        Assert.Null(s.CooldownEnds(skill));                         // not at its start
        Run(s, 3.66, 5.1);
        Assert.Equal(3.6 + 0.4 * 270 / 500 + 1, s.CooldownEnds(skill)!.Value, 3);
        Assert.Equal((0, all), (s.GrimFeastStored, s.MinionsOf(Slot(0)).Count));
    }

    // ---- the skills that a persistent gem gives to be used by hand ----

    // Every one with a cooldown in the data is refused inside it, and none of the others has one.
    [Theory]
    [InlineData("BlinkReservationPlayer", "BlinkPlayer", 4.5)]
    [InlineData("ConvalescencePlayer", "ConvalescenceActivePlayer", 30)]
    [InlineData("IronWardPlayer", "IronWardNovaPlayer", 0)]
    [InlineData("PlagueBearerPlayer", "PlagueBearerNovaPlayer", 0)]
    [InlineData("WarBannerReservationPlayer", "WarBannerPlayer", 0)]
    [InlineData("DefianceBannerReservationPlayer", "DefianceBannerPlayer", 0)]
    [InlineData("DreadBannerReservationPlayer", "DreadBannerPlayer", 0)]
    public void A_second_skill_keeps_its_cooldown(string gem, string effect, double seconds)
    {
        if (!Ready) return;
        Assert.Equal(seconds * 1000, PresetWorldPoe2.Gems.Triggered(effect)!.At(1)!.Combat!.CooldownMs);
        if (seconds == 0 || gem == "ConvalescencePlayer") return;   // Convalescence's: SpiritBuffsPoe2Tests, from the end of its buff
        var s = Fight("ArmourBreakerPlayer", 1, gem, 1, null, null, Low(400));
        Run(s, 1, 2);
        uint skill = InstanceGemsPoe2.FurtherSkillId(1);
        bool Uses(double at)
        {
            bool used = s.Handle(PresetWorldPoe2.UseAt(skill, -3, 0), at).Any(m => m[0] == 1 && m[1] == 0xc8);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
            return used;
        }
        Assert.True(Uses(2));
        double first = 0;
        for (double t = 2.1; t < 60 && first == 0; t += 1 / 30.0) { s.Tick(t); if (t > 2.8 && Uses(t)) first = t; }
        Assert.InRange(first - 2, seconds - 0.1, seconds + 0.3);
    }

    // ---- Mana Remnants and Siphon Elements ----

    [Theory]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    [InlineData(1, 28)]
    [InlineData(20, 281)]
    public void A_mana_remnant_gives_its_mana_and_overflows_to_half_as_much_again(int level, int gain)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "ManaRemnantsPlayer", level, null, null, Low(203));
        int full = s.PlayerMana;
        void Take(double at) { WornStats.Call(s, "LeaveManaRemnant", 0, at); Run(s, at, at + 0.1); }
        WornStats.Set(s, "_playerMana", 10);
        Take(1);
        Assert.InRange(s.PlayerMana, Math.Min(10 + gain, full * 3 / 2), Math.Min(10 + gain, full * 3 / 2) + full / 100 + 1);   // and what regenerates
        for (int n = 0; n < 40; n++) Take(2 + n * 0.1);
        Assert.Equal(full * 3 / 2, s.PlayerMana);
        WornStats.Call(s, "BuiltUpChanged", 7.0);                 // the character's stats sent again take nothing of it
        Assert.Equal(full * 3 / 2, s.PlayerMana);
    }

    [Fact]
    [Trait("Confirms", "ManaRemnantsPlayer")]
    public void Criticals_and_kills_of_ailing_enemies_leave_mana_remnants()
    {
        if (!Ready) return;
        int Criticals(string? spirit, bool shocked)
        {
            var s = Fight("ArmourBreakerPlayer", 1, spirit, 1, null, null, Still(300, 1_000_000));
            if (shocked) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "shocked", 100.0, 1.0)!).Count();
            for (int n = 0; n < 60; n++) WornStats.Call(s, "ManaRemnantOnCritical", 0, 1 + n * 0.1);       // six seconds of them
            return s.Remnants.Count;
        }
        Assert.Equal(3, Criticals("ManaRemnantsPlayer", true));
        Assert.Equal(0, Criticals("ManaRemnantsPlayer", false));
        Assert.Equal(0, Criticals(null, true));

        int Kills(string? spirit, bool shocked)
        {
            var s = Fight("ArmourBreakerPlayer", 1, spirit, 1, null, null, [.. Enumerable.Range(0, 400).Select(n => Still(250 + n % 20 * 3, 100))]);
            for (int i = 0; i < 400; i++)
            {
                if (shocked) WornStats.Call(s, "ApplyBuff", s.MonsterId(i), "shocked", 100.0, 1.0);
                WornStats.Call(s, "DamageMonster", i, 1000, 1.0);
            }
            return s.Remnants.Count;
        }
        Assert.InRange(Kills("ManaRemnantsPlayer", true), 70, 130);          // 25 %
        Assert.Equal(0, Kills("ManaRemnantsPlayer", false));
        Assert.Equal(0, Kills(null, true));
    }

    // The chance is for each Power: one frozen Unique (20) always leaves one, a cold infusion once it is walked over.
    [Fact]
    [Trait("Confirms", "SiphonElementsPlayer")]
    public void Siphon_Elements_always_leaves_an_infusion_on_a_frozen_unique()
    {
        if (!Ready) return;
        foreach (string? gem in new[] { "SiphonElementsPlayer", null })
            for (int n = 0; n < 20; n++)
            {
                var s = Fight("SparkPlayer", 1, gem, 8, null, null, Still(202, 1_000_000, MonsterRarity.Unique));
                Assert.True(s.Arrange("afflict", 1, "frozen", "1").Result.Ok);
                Run(s, 1, 1.3);
                Assert.Equal(gem is null ? 0 : 1, s.Infusions(InfusionPoe2.Cold));
            }
    }

    [Theory]
    [Trait("Confirms", "SiphonElementsPlayer")]
    [InlineData(1, 0)]
    [InlineData(20, 1)]
    public void Siphon_Elements_leaves_an_infusion_for_one_in_twenty_shocks(int level, int reached)
    {
        if (!Ready) return;
        // Shocks through the spell's own ailment code, on a monster far away: the remnants stay where they are.
        (int Shocks, int Remnants) Of(string? spirit)
        {
            var s = Fight("SparkPlayer", 1, spirit, level, null, null, Still(300, 1_000_000));
            int shocks = 0;
            var skill = new SkillModifiers();
            for (int n = 0; n < 2000; n++)
            {
                s.ShockMonster(0, 0);
                WornStats.Call(s, "ApplyHitAilments", Slot(0), (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), skill, 0,
                    new List<(Poe2DamageType, int)> { (Poe2DamageType.Lightning, 4_000_000) }, 1.0, false);
                if (s.MonsterShockFactor(0, 1.5) > 1) shocks++;
            }
            return (shocks, s.Remnants.Count);
        }
        var (shocked, left) = Of("SiphonElementsPlayer");
        Assert.True(shocked > 1500, $"{shocked}");
        Assert.InRange(left / (double)shocked, 0.035, 0.065);
        Assert.Equal(0, Of(null).Remnants);
        // Walked over, it is a lightning infusion.
        var near = Fight("SparkPlayer", 1, "SiphonElementsPlayer", 1);
        WornStats.Call(near, "LeaveInfusion", InfusionPoe2.Lightning, (202, 200), Slot(1), 1.0);
        Run(near, 1, 1.2);
        Assert.Equal(1, near.Infusions(InfusionPoe2.Lightning));
        // Five cells away: out of reach (4), in reach with level 20's 38 % more pick-up range.
        var off = Fight("SparkPlayer", 1, "SiphonElementsPlayer", level);
        WornStats.Call(off, "LeaveInfusion", InfusionPoe2.Lightning, (205, 200), Slot(1), 1.0);
        Run(off, 1, 1.2);
        Assert.Equal(reached, off.Infusions(InfusionPoe2.Lightning));
    }
}
