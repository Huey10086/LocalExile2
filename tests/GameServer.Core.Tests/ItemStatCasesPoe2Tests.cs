using System.Globalization;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every case of Data/item-stat-cases*.tsv, measured as player-stat-cases.tsv's (<see cref="PlayerStatBenchPoe2"/>): the stats
/// that no passive node has. That a worn item gives the stat with its value is <see cref="ItemStatCarriersPoe2Tests"/>'.</summary>
public class ItemStatCasesPoe2Tests
{
    public sealed record Case(string Stat, int Value, string Probe, string Scene, string Without, string Amount);

    static IEnumerable<Case> Cases() => Directory.GetFiles(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data"), "item-stat-cases*.tsv").SelectMany(File.ReadLines)
        .Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')).Select(f => new Case(f[0], int.Parse(f[1], CultureInfo.InvariantCulture), f[2], f[3], f[4], f[5]));

    static readonly string Mace = PlayerStatBenchPoe2.BaseOf(5), Bow = PlayerStatBenchPoe2.BaseOf(6);

    static PlayerStatBenchPoe2.Scene With(PlayerStatBenchPoe2.Scene s, params (string Id, int Value)[] stats)
    {
        var d = new Dictionary<string, int>(s.Stats ?? new Dictionary<string, int>());
        foreach (var (id, v) in stats) d[id] = d.GetValueOrDefault(id) + v;
        return s with { Stats = d };
    }

    static double Maximum(Poe2DamageType type, PlayerStatBenchPoe2.Scene scene, IReadOnlyDictionary<string, int>? stats)
    {
        var (s, t) = PlayerStatBenchPoe2.Enter(With(scene, ($"base_{type.ToString().ToLowerInvariant()}_damage_resistance_%", 500)), stats);
        return s.PlayerResistance(type, t);
    }

    // The probes the common bench does not have.
    static readonly Dictionary<string, Func<PlayerStatBenchPoe2.Scene, IReadOnlyDictionary<string, int>?, double>> Own = new()
    {
        ["maximum fire resistance"] = (c, s) => Maximum(Poe2DamageType.Fire, c, s), ["maximum cold resistance"] = (c, s) => Maximum(Poe2DamageType.Cold, c, s),
        ["maximum lightning resistance"] = (c, s) => Maximum(Poe2DamageType.Lightning, c, s), ["maximum chaos resistance"] = (c, s) => Maximum(Poe2DamageType.Chaos, c, s),
        // Added damage makes the bow's few points enough for a percentage to show.
        ["large bow hit"] = (c, s) => PlayerStatBenchPoe2.Strike(With(c with { Weapon = Bow }, ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)), s, null).Hit,
        ["spirit of 100"] = (c, s) => PlayerStatBenchPoe2.Enter(With(c, ("base_spirit", 100)), s).Session.Sheet.Spirit,
        ["physical taken"] = (c, s) => Taken(new(1000), c, s),
        ["grenade uses"] = (c, s) => PlayerStatBenchPoe2.Enter(c with { Weapon = Crossbow }, s, "ExplosiveGrenadePlayer") is var (g, t) ? g.PlayerSkills.First(k => k.Id == Slot).RecordStats!.First(x => x.Key == SkillCooldownPoe2.TotalCooldownCountStat).Value : 0,
        ["grenades of a shot"] = (c, s) => Modifiers(c with { Weapon = Crossbow }, s, "ExplosiveGrenadePlayer").AdditionalProjectiles,
        // How often a slam and its aftershocks hit; each deals what the slam does (a point of rounding aside).
        ["slam and its aftershocks"] = (c, s) =>
        {
            var big = With(c with { Weapon = Mace }, ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000));
            double hits = Lost(big, s, "LeapSlamPlayer") / Lost(big, null, "LeapSlamPlayer");
            Assert.InRange(hits - Math.Round(hits), -0.002, 0.002);
            return Math.Round(hits);
        },
        ["attacks a warcry empowers"] = (c, s) => Used(c with { Weapon = Mace }, s, "InfernalCryPlayer", 1.5, (w, _) => w.EmpoweredAttacks),
        ["exposure"] = (c, s) =>
        {
            var (w, t) = PlayerStatBenchPoe2.Enter(c, s);
            WornStats.Call(w, "ExposeMonster", 0, 4.0, t);
            return w.MonsterExposure(0, Poe2DamageType.Fire, t);
        },
        ["critical bleeding"] = (c, s) => ArrowDot(c, s, 1_000_000, "base_chance_to_inflict_bleeding_%"), ["critical poison"] = (c, s) => ArrowDot(c, s, 1_000_000, "base_chance_to_poison_on_hit_%"),
        ["bleeding"] = (c, s) => ArrowDot(c, s, 0, "base_chance_to_inflict_bleeding_%"),
        ["trap hit"] = (c, s) => Used(With(c with { Weapon = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1" }, ("global_no_attribute_requirements", 1)), s, "FireTrapThrowPlayer", 5, (w, _) => 100_000_000 - w.MonsterLife(0)),
        ["walk penalty of a bow skill"] = (c, s) => PlayerStatBenchPoe2.Enter(c with { Weapon = Bow }, s, "LightningArrowPlayer").Session.PlayerSkills.First(k => k.Id == Slot) is var skill
            ? (skill.SkillStats ?? []).Concat(skill.RecordStats ?? []).FirstOrDefault(x => x.Key == Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.PacePenalty]).Value : 0,
        ["charm-aided mace hit"] = (c, s) => PlayerStatBenchPoe2.Strike(Heavy(c) with { Before = (w, t) =>
        {
            ((Dictionary<(byte, byte), double>)SkillsEastWorldPoe2.Field(w, "_charmActiveUntil")!)[(0, 0)] = t + 20;
            return t;
        } }, s, null).Hit,
        ["mace hit"] = (c, s) => PlayerStatBenchPoe2.Strike(Heavy(c), s, null).Hit,
        // A corpse out of the zombie's way: one raised from it has not come when the blow lands.
        ["corpse-fed mace hit"] = (c, s) => PlayerStatBenchPoe2.Strike(Heavy(c) with { Also = "RaiseZombiePlayer", Targets = [new(), new(X: 240)], Before = (w, t) =>
        {
            WornStats.Call(w, "DamageMonster", 1, 200_000_000, t);
            Assert.Equal(0, w.MonsterLife(1));
            t = PlayerStatBenchPoe2.Play(w, t, t + 0.5);
            w.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 40, 0), t);
            w.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            t = PlayerStatBenchPoe2.Play(w, t + 0.05, t + 1.2);
            Assert.NotEmpty(w.MinionIds);
            return t;
        } }, s, null).Hit,
        ["Herald of Ice's explosion"] = (c, s) => PlayerStatBenchPoe2.Strike(Heavy(PlayerStatBenchPoe2.Scenes["with Herald of Ice"]) with { Targets = [new(), new(X: 208)] , Before = Froze(PlayerStatBenchPoe2.Scenes["with Herald of Ice"].Before) }, s, null, after: 0.5) is var u
            ? 100_000_000 - u.Session.MonsterLife(1) : 0,
        ["corpse explosion"] = (c, s) => PlayerStatBenchPoe2.Enter(c, s, "DetonateDeadPlayer") is var (d, t) ? Kind(d, t) : 0,
        ["warcry hit"] = (c, s) => Lost(c with { Weapon = Mace }, s, "SeismicCryPlayer"),
        ["offering seconds"] = (c, s) => Modifiers(c, s, "PainOfferingPlayer").DurationMultiplier,
        ["grenade duration"] = (c, s) => Modifiers(c with { Weapon = Crossbow }, s, "ExplosiveGrenadePlayer").DurationMultiplier,
        ["banner seconds"] = (c, s) => Modifiers(c, s, "WarBannerReservationPlayer").DurationMultiplier, ["banner area"] = (c, s) => Math.Pow(Modifiers(c, s, "WarBannerReservationPlayer").RadiusMultiplier, 2),
        ["arrow speed"] = (c, s) => Modifiers(c with { Weapon = Bow }, s, "LightningArrowPlayer").ProjectileSpeedMultiplier, ["fireball speed"] = (c, s) => Modifiers(c, s, "FireballPlayer").ProjectileSpeedMultiplier,
        ["tornadoes more"] = (c, s) => Modifiers(c, s, "TornadoPlayer").LimitAdded, ["warriors more"] = (c, s) => Modifiers(c, s, "SummonSkeletalWarriorsPlayer").LimitAdded,
        // Every roll the middle one: a gained type rolls anew in the spell's range.
        ["chaos spell hit of the middle"] = (c, s) => PlayerStatBenchPoe2.Strike(c with { Before = Middle(c.Before) }, s, "EssenceDrainPlayer").Hit,
        ["physical spell hit"] = (c, s) => PlayerStatBenchPoe2.Strike(c with { Targets = [new(217)] }, s, "BoneCagePlayer").Hit,
        // The same roll for each type: the types of a spell roll one after the other.
        ["mace hit of a thousand fire"] = (c, s) => PlayerStatBenchPoe2.Strike(With(c with { Weapon = Mace }, ("attack_minimum_added_fire_damage", 1000), ("attack_maximum_added_fire_damage", 1000)), s, null).Hit,
        ["mace hit of a hundred Strength"] = (c, s) =>
        {
            int own = PlayerStatBenchPoe2.Enter(c, null).Session.Sheet.Strength;
            return PlayerStatBenchPoe2.Strike(With(Heavy(c), ("additional_strength", 100 - own)), s, null).Hit;
        },
        ["mace hit of an empowered fifty"] = (c, s) => PlayerStatBenchPoe2.Strike(With(Heavy(c), ("empowered_attack_damage_+%", 50)), s, null).Hit,
        ["block against projectiles"] = (c, s) => PlayerStatBenchPoe2.Enter(c, s) is var (w, t) ? w.PlayerBlockChance(t, projectile: true) : 0,
        ["chains of a spark"] = (c, s) => Modifiers(c, s, "SparkPlayer").Chains, ["chains of a fireball"] = (c, s) => Modifiers(c, s, "FireballPlayer").Chains,
        ["cells of a roll"] = (c, s) => PlayerStatBenchPoe2.Enter(c, s) is var (w, at) && WornStats.Call(w, "RollRecordChanged", at) is not null ? (double)WornStats.Call(w, "RollDistance")! / (double)WornStats.Call(w, "RollSpeedFactor")! : 0,
        ["Spirit of skeletal warriors"] = (c, s) => Poe2PassiveStats.ReservationEfficiency(s, PlayerStatBenchPoe2.GemOf("SummonSkeletalWarriorsPlayer").Effect.Types) is var e ? 1000 / e : 0,
        ["Spirit of a herald"] = (c, s) => 1000 / Poe2PassiveStats.ReservationEfficiency(s, PlayerStatBenchPoe2.GemOf("HeraldOfIcePlayer").Effect.Types),
        ["mark seconds"] = (c, s) => Modifiers(c with { Weapon = Bow }, s, "FreezingMarkPlayer").DurationMultiplier,
    };

    // A mace whose hits are large enough for a percentage to show.
    static PlayerStatBenchPoe2.Scene Heavy(PlayerStatBenchPoe2.Scene c) =>
        With(c with { Weapon = Mace }, ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000));

    static Func<InstanceSessionPoe2, double, double> Middle(Func<InstanceSessionPoe2, double, double>? before) => (w, t) =>
    {
        WornStats.Set(w, "_random", new ItemWorldPoe2.Always(0.5));
        return before?.Invoke(w, t) ?? t;
    };

    // The scene's own start, then the first monster frozen and about to die.
    static Func<InstanceSessionPoe2, double, double> Froze(Func<InstanceSessionPoe2, double, double>? before) => (w, t) =>
    {
        t = before?.Invoke(w, t) ?? t;
        SkillsEastWorldPoe2.Freeze(w, 0, t + 20);
        WornStats.SetMonsterLife(w, 0, 1);
        return t;
    };

    static readonly string Crossbow = PlayerStatBenchPoe2.BaseOf(18);
    static uint Slot => InstanceGemsPoe2.GemSkillId(0);

    static SkillModifiers Modifiers(PlayerStatBenchPoe2.Scene c, IReadOnlyDictionary<string, int>? stats, string gem) =>
        PlayerStatBenchPoe2.Enter(c, stats, gem).Session.GemModifiers(Slot);

    // One use of the gem at the first monster, and what is read `seconds` later.
    static double Used(PlayerStatBenchPoe2.Scene c, IReadOnlyDictionary<string, int>? stats, string gem, double seconds, Func<InstanceSessionPoe2, double, double> read)
    {
        var (s, t) = PlayerStatBenchPoe2.Enter(c, stats, gem);
        var at = s.MonsterCell(0, t);
        s.Handle(PresetWorldPoe2.UseOn(Slot, s.MonsterId(0), at.X, at.Y), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
        return read(s, PlayerStatBenchPoe2.Play(s, t + 0.05, t + seconds));
    }

    static double ArrowDot(PlayerStatBenchPoe2.Scene c, IReadOnlyDictionary<string, int>? stats, int critical, string chance) =>
        PlayerStatBenchPoe2.Strike(With(c with { Weapon = Bow }, ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000), (chance, 100),
            ("critical_strike_chance_+%", critical == 0 ? -100 : critical)), stats, "LightningArrowPlayer", after: 0.05).Session.MonsterSpellDot(0);

    // The part for critical hits stands in one sum with the other increases of a poison, and only a critical hit has it.
    [Fact]
    public void A_critical_hits_poison_adds_its_increase_to_the_others()
    {
        if (!PresetWorldPoe2.Ready) return;
        double Poison(int critical, params (string Id, int Value)[] stats) => ArrowDot(new("plain"), stats.ToDictionary(x => x.Id, x => x.Value), critical, "base_chance_to_poison_on_hit_%");
        var (own, of) = (("base_poison_effect_+%", 30), ("critical_hit_damaging_ailment_effect_+%", 50));
        double struck = Poison(1_000_000), plain = Poison(0);
        Assert.True(struck > plain && plain > 0);
        Assert.Equal(1.3, Poison(1_000_000, own) / struck, 2);
        Assert.Equal(1.8, Poison(1_000_000, own, of) / struck, 2);
        Assert.Equal(1.3, Poison(0, own, of) / plain, 2);
    }

    // What the explosion of Detonate Dead rolls beside the corpse's share.
    static double Kind(InstanceSessionPoe2 s, double t)
    {
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect?.Id == "DetonateDeadPlayer");
        return ((IEnumerable<(Poe2DamageType Type, int Amount)>)WornStats.Call(s, "KindRoll", Slot, gem.At(20)!.Combat!, Poe2DamageType.Fire, 0, t)!).Sum(r => r.Amount);
    }

    static double Lost(PlayerStatBenchPoe2.Scene c, IReadOnlyDictionary<string, int>? stats, string gem) =>
        Used(c, stats, gem, 5, (s, _) => 100_000_000 - s.MonsterLife(0));

    // What the first hit of the monster beside the player takes from it.
    static double Taken(PlayerStatBenchPoe2.Foe foe, PlayerStatBenchPoe2.Scene scene, IReadOnlyDictionary<string, int>? stats)
    {
        var (s, t) = PlayerStatBenchPoe2.Enter(With(scene with { Foe = foe }, ("base_maximum_life", 100_000)), stats);
        int before = s.PlayerLife;
        for (double end = t + 30; t < end && s.PlayerLife == before;) t = PlayerStatBenchPoe2.Play(s, t, t + 1 / 30.0);
        return before - s.PlayerLife;
    }

    static double Expected(Case c, double plain) => c.Amount switch
    {
        "add" => plain + c.Value,
        "increased" => plain * (1 + c.Value / 100.0),
        "area" => plain * Math.Pow(Math.Floor(Math.Sqrt(1 + c.Value / 100.0) * 100) / 100, 2),   // 0x142738790
        "less" => plain * (1 - c.Value / 100.0),
        "faster" => plain / (1 + c.Value / 100.0),
        "double" => plain * 2,
        "increased ten times" => plain * (1 + c.Value / 10.0),
        "half more" => plain * 1.5,
        "half" => plain / 2,
        "add ten times" => plain + 10 * c.Value, "struck ten times" => plain + 10 * c.Value * PlainAttackPoe2.Grown,     // a mace's own attack deals its share of it
        "per minute, twenty times" => plain + 20 * c.Value / 60.0,
        "unchanged" => plain,
        "a tenth of the life" => plain + Math.Round(PlayerStatBenchPoe2.Probes["life"](PlayerStatBenchPoe2.Scenes[c.Scene], null) / 10, MidpointRounding.AwayFromZero),
        "add hundredths" => plain + c.Value / 100.0,
        "add milliseconds" => plain + c.Value / 1000.0,
        "per minute" => plain + c.Value / 60.0,
        "is +90" => plain + 90,   // two for every two of the character's 90 levels
        _ when c.Amount.StartsWith("is ", StringComparison.Ordinal) => int.Parse(c.Amount[3..], CultureInfo.InvariantCulture),
        _ => throw new ArgumentException(c.Amount),
    };

    // A hit is a whole number, rounded for each damage type; a gain over a second is rounded at both its ends.
    // Herald of Ice's explosion is about 2.9 times the weapon's damage, which is a whole number before that.
    // A curse is looked for every thirtieth of a second.
    // A hit's types are each rounded down: under a point for the one it has, and for the one it gains.
    static double Slack(Case c) => c.Probe.EndsWith("hit") && c.Stat.Contains("to_gain_as") ? 2.01 : c.Probe == "curse seconds" ? (1 + c.Value / 100.0) / 30 + 1e-6 : c.Probe == "Herald of Ice's explosion" ? 0.5 * 2.9 + 0.5 : c.Probe.Contains("in a second") || c.Probe.Contains("mace hit") || c.Probe.EndsWith("hit") || c.Probe.EndsWith("taken") ? 1.01 : c.Probe.EndsWith("seconds") ? 0.0015 : 1e-6;

    [Fact]
    [Trait("Speed", "Slow")]
    public void Each_stat_does_what_its_text_says()
    {
        if (!PresetWorldPoe2.Ready) return;
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(Cases().ToList(), new ParallelOptions { MaxDegreeOfParallelism = 4 }, c =>
        {
            try
            {
                var probe = Own.GetValueOrDefault(c.Probe) ?? PlayerStatBenchPoe2.Probes[c.Probe];
                var stat = new Dictionary<string, int> { [c.Stat] = c.Value };
                var scene = PlayerStatBenchPoe2.Scenes[c.Scene];
                double plain = probe(scene, null), with = probe(scene, stat), expected = Expected(c, plain);
                if (!(Math.Abs(with - expected) <= Slack(c)) || with == plain && c.Amount != "unchanged") wrong.Add($"{c.Stat} {c.Value}: {c.Probe} in '{c.Scene}' {plain} -> {with}, expected {expected}");
                if (c.Without == "-") return;
                var other = PlayerStatBenchPoe2.Scenes[c.Without];
                double off = probe(other, null), still = probe(other, stat);
                if (!still.Equals(off)) wrong.Add($"{c.Stat} {c.Value}: {c.Probe} in '{c.Without}' {off} -> {still}, expected no change");
            }
            catch (Exception e) { wrong.Add($"{c.Stat}: {c.Probe} in '{c.Scene}': {e.Message} {e.StackTrace?.Split('\n')[0].Trim()}"); }
        });
        Assert.True(wrong.IsEmpty, string.Join("\n", wrong.Order()));
    }

    // Skills of every tag a level stat names, and a few it does not.
    static readonly string[] Skills = ["FireballPlayer", "IceNovaPlayer", "SparkPlayer", "EssenceDrainPlayer", "UnearthPlayer", "LightningArrowPlayer", "VoltaicMarkPlayer", "DespairPlayer",
        "HeraldOfThunderPlayer", "TornadoPlayer", "BriarpatchPlayer", "EarthquakePlayer", "ExplosiveGrenadePlayer", "SeismicCryPlayer", "WindDancerPlayer"];

    [Fact]
    [Trait("Speed", "Slow")]
    public void Plus_levels_raise_the_skills_with_every_tag_they_name_and_no_other()
    {
        if (!PresetWorldPoe2.Ready) return;
        // GemTags rows by Id (build 27491293).
        var rows = new Dictionary<string, int> { ["fire"] = 0, ["cold"] = 1, ["lightning"] = 2, ["chaos"] = 3, ["spell"] = 4, ["projectile"] = 5, ["melee"] = 8, ["minion"] = 9, ["attack"] = 14,
            ["curse"] = 18, ["totem"] = 20, ["trap"] = 21, ["warcry"] = 26, ["herald"] = 29, ["physical"] = 30, ["strike"] = 32, ["nova"] = 33, ["slam"] = 35, ["mark"] = 36, ["grenade"] = 53,
            ["hazard"] = 59, ["plant"] = 64, ["wind"] = 65, ["storm"] = 66 };
        string[] names = ["all", "elemental", "spell", "fire_spell", "cold_spell", "lightning_spell", "chaos_spell", "physical_spell", .. rows.Keys.Except(["spell", "physical", "chaos"])];
        var skills = PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && g.MinLevel <= 90 && g.At(20) is not null && g.At(23) is not null && !g.Name.Contains("[DNT")).ToList();
        var chosen = names.SelectMany(n => skills.Where(g => Has(g, n)).Take(2)).Concat(skills.Where(g => Skills.Contains(g.Effect.Id))).DistinctBy(g => g.Effect.Id).ToList();
        var wrong = new List<string>();
        var raised = new HashSet<string>();
        foreach (var gem in chosen)
            foreach (string name in names)
            {
                int level = PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Plain, new Dictionary<string, int> { [name + "_skill_gem_level_+"] = 3 }, gem.Effect.Id).GemLevelInUse(0);
                bool has = Has(gem, name);
                if (has) raised.Add(name);
                if (level != (has ? 23 : 20)) wrong.Add($"{name} on {gem.Name}: {level}");
            }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(40)));
        Assert.Equal([], names.Except(raised));

        bool Has(Poe2Gems.Gem gem, string name)
        {
            var tags = PresetWorldPoe2.Gems.Tags(gem);
            return name.Split('_').All(w => w == "all" || (w == "elemental" ? tags.Any(t => t <= 2) : tags.Contains(rows[w])));
        }
    }

    [Theory]
    [InlineData("physical")]
    [InlineData("fire")]
    [InlineData("cold")]
    [InlineData("lightning")]
    public void Thorns_strike_back_at_the_monster_that_hit(string type)
    {
        if (!PresetWorldPoe2.Ready) return;
        double Lost(int thorns)
        {
            var (s, _) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Scenes["just hit"], thorns == 0 ? null
                : new Dictionary<string, int> { [$"thorns_minimum_base_{type}_damage"] = thorns, [$"thorns_maximum_base_{type}_damage"] = thorns });
            return 100_000_000 - s.MonsterLife(1);
        }
        Assert.Equal(0, Lost(0));
        Assert.Equal(37, Lost(37));
        Assert.Equal(150, Lost(150));
        // Each end by itself: the first hit (later ones meet its shock or its burning) with the lowest and with the highest roll.
        double Rolled(double roll)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Scenes["just hit"] with { Before = null },
                new Dictionary<string, int> { [$"thorns_minimum_base_{type}_damage"] = 100, [$"thorns_maximum_base_{type}_damage"] = 200 });
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            int before = s.MonsterLife(1);
            for (double end = t + 90; t < end && s.MonsterLife(1) == before;) t = PlayerStatBenchPoe2.Play(s, t, t + 1 / 30.0);
            return before - s.MonsterLife(1);
        }
        Assert.Equal((100, 200), (Rolled(0), Rolled(0.999999)));
    }

    [Theory]
    [InlineData("base_cannot_be_ignited", Poe2DamageType.Fire, "ignited", "ignite_chance_+%")]
    [InlineData("base_cannot_be_shocked", Poe2DamageType.Lightning, "shocked", "shock_chance_+%")]
    [InlineData("base_cannot_be_frozen", Poe2DamageType.Cold, "frozen", null)]
    [InlineData("base_cannot_be_chilled_or_frozen", Poe2DamageType.Cold, "frozen", null)]
    [InlineData("base_cannot_be_chilled_or_frozen", Poe2DamageType.Cold, "chilled", null)]
    [InlineData("base_immune_to_chill", Poe2DamageType.Cold, "chilled", null)]
    public void The_player_cannot_have_the_ailment(string stat, Poe2DamageType type, string buff, string? chance)
    {
        if (!PresetWorldPoe2.Ready) return;
        bool Has(Dictionary<string, int>? stats)
        {
            // Life enough to live through the hits that build a freeze up.
            var foe = new PlayerStatBenchPoe2.Foe(3000, type, chance is null ? null : new Dictionary<string, int> { [chance] = 100_000 });
            var (s, t) = PlayerStatBenchPoe2.Enter(With(PlayerStatBenchPoe2.Plain with { Foe = foe }, ("base_maximum_life", 5000)), stats);
            for (double end = t + 20; t < end; t += 1 / 30.0)
            {
                s.Tick(t);
                s.SetPools(life: 5000);
                if (s.HasBuff(s.PlayerId, buff, t)) return true;
            }
            return false;
        }
        Assert.True(Has(null));
        Assert.False(Has(new() { [stat] = 1 }));
    }
}
