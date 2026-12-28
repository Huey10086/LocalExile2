using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Standards of the Knight (ascendancy gems with the ActiveSkillType Limit; one at a time).</summary>
public class StandardsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    // The War Banner planted at (200, 200) at 7 s, with a Standard in slot 2 and its socketed skill.
    static (InstanceSessionPoe2 Session, double At) Bannered(string standard, int level, string? socketed, bool plant, params Poe2Monster[] monsters) =>
        Standard("ArmourBreakerPlayer", standard, level, plant, null, socketed, monsters);

    // The same with a skill in slot 0 and the places the Standard's objects take, as shares of the banner's radius (squared) and of a turn.
    static (InstanceSessionPoe2 Session, double At) Standard(string skill, string? standard, int level, bool plant, double[]? places, string? socketed, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(skill).Hash, skill == "IceNovaPlayer" ? 20 : 1, 0), new(Gem("WarBannerReservationPlayer").Hash, 1, 1)];
        if (standard is not null) gems.Add(new(Gem(standard).Hash, level, 2));
        if (socketed is not null) gems.Add(new(Gem(socketed).Hash, 1, 2, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [.. monsters, Cursed(900)]);   // the Glory comes from a unique far away
        s.GroundEffectsEnabled = true;
        s.Arrange("wear", 0.01, Mace);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        double at = 1;
        for (int k = 0; k < 12; k++, at += 0.5) { WornStats.Call(s, "GainGlory", monsters.Length, at); Run(s, at, at + 0.5); }
        if (places is not null) { WornStats.Set(s, "_random", new Places(places)); s.CombatRandom = new Places([]); }
        if (plant) s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), at);
        Run(s, at, at + 1.2);
        Assert.Equal(plant, s.WarBanner is not null);
        return (s, at + 1.2);
    }

    // The given places, then the banner's own; every damage roll its middle.
    sealed class Places(double[] places) : Random(0)
    {
        int _next;
        public override int Next(int low, int high) => (int)(((long)low + high - 1) / 2);
        public override double NextDouble() => _next < places.Length ? places[_next++] : 0;
    }

    static double PlantedAt(InstanceSessionPoe2 s) => s.WarBanner!.Value.Until - 10;

    // The mace's middle hit, times so much: inside the War Banner attacks deal 25 % more.
    static double MaceHit(double times) => PresetWorldPoe2.Items[Mace].Weapon is { } w ? (w.MinimumDamage + w.MaximumDamage) / 2.0 * times * BannerMore : 0;

    const double BannerMore = 1.25;

    static Poe2Monster Cursed(int x) => Low(x) with { Object = new MonsterObjectPoe2(x, 200, 100_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique } };

    [Theory]
    [Trait("Confirms", "CulturalBannerEzomytePlayer")]
    [InlineData(1, 0.45)]
    [InlineData(20, 0.64)]
    public void Ezomyte_Standards_curse_holds_in_the_placed_banners_area(int level, double share)
    {
        if (!Ready) return;
        // Enfeeble at level 1: 20 % less damage; War Banner at level 1: 4.5 m, 41 cells. One inside it, one far outside.
        var (bare, _) = Bannered("CulturalBannerEzomytePlayer", level, "EnfeeblePlayer", plant: false, Cursed(210), Cursed(260));
        Assert.Empty(bare.MonsterDebuffs(0, 8.2));
        var (s, at) = Bannered("CulturalBannerEzomytePlayer", level, "EnfeeblePlayer", plant: true, Cursed(210), Cursed(260));
        Assert.Equal(["EnfeeblePlayer"], s.MonsterDebuffs(0, at));
        Assert.Empty(s.MonsterDebuffs(1, at));
        double more = s.MonsterDamageMore(0, at), without = bare.MonsterDamageMore(0, at);
        Assert.Equal(without - (int)(20 * share) / 100.0 * EnfeebleOnUnique(), more, 2);
        Run(s, at, at + 12);                                                     // the banner's 10 s are over
        Assert.Null(s.WarBanner);
        Assert.Empty(s.MonsterDebuffs(0, at + 12));

        // What Enfeeble does to a unique, by the same monster under Blasphemy at level 1 (half its effect: 10 %).
        static double EnfeebleOnUnique()
        {
            var b = Fight("ArmourBreakerPlayer", 1, "BlasphemyPlayer", 1, "EnfeeblePlayer", null, Cursed(210));
            Run(b, 1, 2);
            return (1 - b.MonsterDamageMore(0, 2)) / 0.10;
        }
    }

    [Theory]
    [Trait("Confirms", "CulturalBannerEzomytePlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Ezomyte_Standard_reserves_nothing_and_does_nothing_without_a_curse(int level)
    {
        if (!Ready) return;
        var (with, at) = Bannered("CulturalBannerEzomytePlayer", level, "EnfeeblePlayer", plant: true, Cursed(210));
        var (without, _) = Bannered("CulturalBannerEzomytePlayer", level, null, plant: true, Cursed(210));
        Assert.Equal(30, with.SpiritReserved);                                   // the War Banner's own
        Assert.Equal(30, without.SpiritReserved);
        Assert.Empty(without.MonsterDebuffs(0, at));
    }

    // ---- Kalguuran ----

    [Theory]
    [Trait("Confirms", "CulturalBannerKalguurPlayer")]
    [InlineData(1, 5, 0.8, 4.5, 0.4)]
    [InlineData(20, 7, 0.7, 117.5, 1.95)]
    public void Kalguuran_Standards_runemarks_explode_near_enemies(int level, int first, double every, double hit, double times)
    {
        if (!Ready) return;
        // Each at the banner, 0.4 s to arm and 0.3 s to go off: the first ones together, then one each interval. Middle of 1-8 and 12-223.
        // The first explosion gives the others 10 % extra lightning damage, and may shock.
        var (s, at) = Standard("ArmourBreakerPlayer", "CulturalBannerKalguurPlayer", level, true, [], null, Low(203), Low(206), Low(222));
        double planted = PlantedAt(s);
        const int life = 100_000_000;
        double one = hit * times * BannerMore, all = one * (1 + (first - 1) * 1.1 * s.MonsterShockFactor(0, at));
        output.WriteLine($"{life - s.MonsterLife(0)} of {all}, shock {s.MonsterShockFactor(0, at)}");
        // Whole numbers: at level 1 each is 2.25, and a share or a shock of so little rounds away; level 20 shows them.
        Assert.InRange(life - s.MonsterLife(0), one < 10 ? first * Math.Floor(one) : all - first * 0.6 - all * 0.01, all + first * 0.6 + all * 0.01);
        Assert.Equal(s.MonsterLife(0), s.MonsterLife(1));                        // in the explosion, not near the rune
        Assert.Equal(life, s.MonsterLife(2));
        Assert.Single(s.Runemarks);                                              // the next one, not armed yet
        int explosions = 0, left = s.MonsterLife(0);
        for (double t = at; t < planted + 6; t += 1 / 30.0)
        {
            s.Tick(t);
            if (s.MonsterLife(0) < left) explosions++;
            left = s.MonsterLife(0);
        }
        int more = (int)Math.Floor((6 - 0.7) / every + 1e-6);
        Assert.InRange(explosions, more - 1, more);
        Run(s, planted + 6, planted + 12);
        int rest = s.MonsterLife(0);
        Run(s, planted + 12, planted + 20);
        Assert.Equal(rest, s.MonsterLife(0));                                     // the banner is gone
    }

    [Theory]
    [Trait("Confirms", "CulturalBannerKalguurPlayer")]
    [InlineData(1, 5, 0.8, 17)]
    [InlineData(20, 7, 0.7, 20)]
    public void Kalguuran_Standards_runemarks_lie_in_the_banners_area_up_to_twenty(int level, int first, double every, int most)
    {
        if (!Ready) return;
        var (s, at) = Bannered("CulturalBannerKalguurPlayer", level, null, plant: true, Low(400));
        var banner = s.WarBanner!.Value;
        double planted = PlantedAt(s);
        Run(s, at, planted + 5);
        Assert.InRange(s.Runemarks.Count, first + (int)(5 / every) - 1, first + (int)(5 / every));
        Assert.All(s.Runemarks, r => Assert.True(Math.Sqrt(Math.Pow(r.X - banner.Cell.X, 2) + Math.Pow(r.Y - banner.Cell.Y, 2)) <= banner.Radius));
        Assert.True(s.Runemarks.Distinct().Count() > first);
        Run(s, planted + 5, planted + 12);
        Assert.Equal(most, s.Runemarks.Count);
    }

    [Theory]
    [Trait("Confirms", "CulturalBannerKalguurPlayer")]
    [InlineData(1, 30)]
    [InlineData(20, 125)]
    public void Kalguuran_Standards_explosion_gives_guard_and_extra_lightning(int level, int guard)
    {
        if (!Ready) return;
        // The nova reaches the second monster, the runes (11 cells) do not.
        (int Dealt, InstanceSessionPoe2 Session, double At) Nova(string? standard)
        {
            var (s, at) = Standard("IceNovaPlayer", standard, level, true, [], null, Low(203), Low(224));
            int life = s.MonsterLife(1);
            Assert.Equal(100_000_000, life);
            s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 203, 200), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
            Run(s, at, at + 1.5);
            return (life - s.MonsterLife(1), s, at + 1.5);
        }
        var with = Nova("CulturalBannerKalguurPlayer");
        int plain = Nova(null).Dealt;
        Assert.True(plain > 10, $"{plain}");
        Assert.InRange(with.Dealt, plain * 1.10 - 1.5, plain * 1.10 + 1.5);
        Assert.True(plain > 50, $"{plain}");
        Assert.Equal(guard, with.Session.PlayerGuard(with.At));
        Assert.Equal(10, Stat(with.Session, "non_skill_base_all_damage_%_to_gain_as_lightning", with.At));
        double gone = PlantedAt(with.Session) + 10 + 0.7 + 4.2;
        Run(with.Session, with.At, gone);
        Assert.Equal(0, with.Session.PlayerGuard(gone));
        Assert.Equal(0, Stat(with.Session, "non_skill_base_all_damage_%_to_gain_as_lightning", gone));
    }

    // ---- Karui ----

    [Theory]
    [Trait("Confirms", "CulturalBannerKaruiPlayer")]
    [InlineData(1, 1.5, 1.4)]
    [InlineData(20, 1.3, 5.07)]
    public void Karui_Standards_protrusions_slam_and_give_armour_at_a_warcry(int level, double every, double times)
    {
        if (!Ready) return;
        // Radius 1 m, 9 cells; the buff's 3 m, 27.
        var (s, at) = Standard("InfernalCryPlayer", "CulturalBannerKaruiPlayer", level, true, [], null, Low(205), Low(216));
        double planted = PlantedAt(s);
        Assert.Equal(3 + (int)((at - planted) / every), s.Protrusions.Count);
        Run(s, at, planted + 5);
        int stones = s.Protrusions.Count;
        Assert.Equal(3 + (int)(5 / every), stones);
        Assert.Equal(100_000_000, s.MonsterLife(0));                             // nothing without a warcry
        int worn = Dressed(s, evasion: false, planted + 5);
        double before = s.PlayerArmour(planted + 5.01), cry = planted + 5.02;
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 5, 0), cry);
        s.Handle(Convert.FromHexString("01AC00"), cry + 0.05);
        double shattered = 0;
        for (double t = cry; t < cry + 2 && shattered == 0; t += 1 / 60.0) { s.Tick(t); if (s.MonsterLife(0) < 100_000_000) shattered = t; }
        Assert.True(shattered > 0);
        double hit = (100_000_000 - s.MonsterLife(0)) / (double)stones;
        Assert.InRange(hit, MaceHit(times) - 1.5, MaceHit(times) + 1.5);
        Assert.Equal(100_000_000, s.MonsterLife(1));
        Assert.Empty(s.Protrusions);
        Assert.Equal(before + worn / 10 * 4, s.PlayerArmour(shattered), 3);
        Run(s, shattered, shattered + 7.8);
        Assert.Equal(before + worn / 10 * 4, s.PlayerArmour(shattered + 7.8), 3);
        Run(s, shattered + 7.8, shattered + 8.4);
        Assert.Equal(before, s.PlayerArmour(shattered + 8.4), 3);
    }

    [Fact]
    [Trait("Confirms", "CulturalBannerKaruiPlayer")]
    public void Karui_Standard_keeps_ten_protrusions()
    {
        if (!Ready) return;
        var (s, at) = Bannered("CulturalBannerKaruiPlayer", 20, null, plant: true, Low(400));
        for (int k = 0; k < 9; k++) WornStats.Call(s, "MakeStandardObject", "CulturalBannerKaruiPlayer", at);
        Assert.Equal(10, s.Protrusions.Count);
    }

    // ---- Maraketh ----

    // Three whirlwinds at the area's edge, a third of a turn apart; the next at the banner.
    static readonly double[] Edge = [0.95, 0, 0.95, 1 / 3.0, 0.95, 2 / 3.0];

    [Theory]
    [Trait("Confirms", "CulturalBannerMarakethPlayer")]
    [InlineData(1, 2.5)]
    [InlineData(20, 2.1)]
    public void Maraketh_Standard_makes_whirlwinds_and_adds_a_stage_each_second(int level, double every)
    {
        if (!Ready) return;
        var (s, _) = Standard("ArmourBreakerPlayer", "CulturalBannerMarakethPlayer", level, true, Edge, null, Low(400));
        double planted = PlantedAt(s), t = planted;
        Run(s, planted + 0.9, planted + 0.95);
        t = planted + 1.9;
        Run(s, planted + 1.3, t);
        Assert.Equal((3, 4), (s.Whirlwinds.Count, s.Whirlwinds.Sum(w => w.Stages)));
        Run(s, t, planted + every - 0.06);
        Assert.Equal((3, 5), (s.Whirlwinds.Count, s.Whirlwinds.Sum(w => w.Stages)));
        Run(s, planted + every - 0.06, planted + every + 0.1);
        Assert.Equal((4, 6), (s.Whirlwinds.Count, s.Whirlwinds.Sum(w => w.Stages)));
    }

    [Theory]
    [Trait("Confirms", "CulturalBannerMarakethPlayer")]
    [InlineData(1, 0.6)]
    [InlineData(20, 2.17)]
    public void Maraketh_Standards_whirlwind_collapses_when_left_and_gives_evasion(int level, double times)
    {
        if (!Ready) return;
        // All at the banner, so one whirlwind with its three stages: 150 % more for each after the first.
        var (s, at) = Standard("ArmourBreakerPlayer", "CulturalBannerMarakethPlayer", level, true, [], null, Low(205), Low(240));
        var storm = Assert.Single(s.Whirlwinds);
        Assert.Equal(3, storm.Stages);
        Assert.Equal(0.7, s.MonsterInWhirlwind(0, at), 6);
        Assert.Equal(1, s.MonsterInWhirlwind(1, at));
        Assert.Equal(100_000_000, s.MonsterLife(0));
        int worn = Dressed(s, evasion: true, at);
        double before = s.PlayerEvasion(at), gone = 0;
        Roll(s, at + 0.02, -8);
        for (double t = at + 0.1; t < at + 1.2 && gone == 0; t += 1 / 60.0) { s.Tick(t); if (s.MonsterLife(0) < 100_000_000) gone = t; }
        Assert.True(gone > 0);
        Assert.InRange(100_000_000 - s.MonsterLife(0), MaceHit(times * 4) - 2, MaceHit(times * 4) + 2);
        Assert.Equal(100_000_000, s.MonsterLife(1));
        Assert.Equal(before + worn / 10 * 4, s.PlayerEvasion(gone), 3);
        Assert.Empty(s.Whirlwinds);
    }

    // ---- Vaal ----

    [Theory]
    [Trait("Confirms", "CulturalBannerVaalPlayer")]
    [InlineData(1, 605)]
    [InlineData(20, 35436)]
    public void Vaal_Standards_blood_fields_hurt_enemies_and_let_the_player_recoup(int level, int perMinute)
    {
        if (!Ready) return;
        // Radius 2 m, 18 cells. Two fields on one place do not add up; four seconds, and again after eight.
        var (s, at) = Standard("ArmourBreakerPlayer", "CulturalBannerVaalPlayer", level, true, [], null, Low(205), Low(230));
        double planted = PlantedAt(s);
        Assert.Equal(2, s.BloodFields.Count);
        Assert.Equal(30, Stat(s, "damage_taken_goes_to_life_over_4_seconds_%", at));
        int first = s.MonsterLife(0);
        Run(s, at, at + 2);
        Assert.InRange(first - s.MonsterLife(0), perMinute / 60.0 * 1.85 - 1, perMinute / 60.0 * 2.15 + 1);
        Run(s, at + 2, planted + 4.8);
        Assert.Empty(s.BloodFields);
        Assert.Equal(30, Stat(s, "damage_taken_goes_to_life_over_4_seconds_%", planted + 4.8));      // one second longer
        Run(s, planted + 4.8, planted + 5.6);
        Assert.Equal(0, Stat(s, "damage_taken_goes_to_life_over_4_seconds_%", planted + 5.6));
        int between = s.MonsterLife(0);
        Assert.InRange(100_000_000 - between, perMinute / 60.0 * 3.7 - 1, perMinute / 60.0 * 4.6 + 1);
        Run(s, planted + 5.6, planted + 7.9);
        Assert.Equal(between, s.MonsterLife(0));
        Run(s, planted + 7.9, planted + 8.5);
        Assert.Single(s.BloodFields);
        Assert.Equal(100_000_000, s.MonsterLife(1));
    }

    [Theory]
    [Trait("Confirms", "CulturalBannerVaalPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Vaal_Standard_gives_life_back_for_damage_taken(int level)
    {
        if (!Ready) return;
        (int Life, double Rate) After(string? standard)
        {
            var (s, at) = Standard("ArmourBreakerPlayer", standard, level, true, [], null, Low(230));
            WornStats.Call(s, "NoteRecoup", 1000, at);
            var pools = (System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_recoup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            double left = 0;
            foreach (var r in pools) left += Convert.ToDouble((r.GetType().GetField("Left")?.GetValue(r) ?? r.GetType().GetProperty("Left")?.GetValue(r))!);
            return (s.PlayerLife, left);
        }
        Assert.Equal(0, After(null).Rate);
        Assert.Equal(300, After("CulturalBannerVaalPlayer").Rate, 3);
    }
}
