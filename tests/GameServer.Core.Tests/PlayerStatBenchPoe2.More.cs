using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The bench's further scenes and probes: grenades, traps, grounds, seals, slots, chains.</summary>
static partial class PlayerStatBenchPoe2
{
    // The item class's base of the highest level.
    static string BestOf(params string[] classes) => PresetWorldPoe2.Items.Values
        .Where(t => classes.Contains(t.ClassName) && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique") && !t.Id.Contains("Test") && Item.CanSerialize(t.Components))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static double LaysGround(InstanceSessionPoe2 s, double t, string type)
    {
        ((IEnumerable<byte[]>)WornStats.Call(s, "AddGround", new GroundSpecPoe2(type, 0, (200, 200), 5, 60, Hostile: false, Dot: [], Key: "bench"), t)!).ToList();
        return Play(s, t, t + 0.1);
    }

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> AfterHit(string stat, int value, Func<InstanceSessionPoe2, double, double> read) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Foe = (scene.Foe ?? new Foe(1000, SwingMs: 6000)) with { Stats = Of((stat, value)) } }, ("base_maximum_life", 20_000)), stats);
        return read(s, NextHit(s, t));
    };

    static Dictionary<string, int> Of(params (string Id, int Value)[] stats) => stats.ToDictionary(s => s.Id, s => s.Value);

    static Scene[] MoreScenes() =>
    [
        new("with a totem and armour", Of(("base_physical_damage_reduction_rating", 3000), ("totem_duration_+%", 1000)), BaseOf(5), Also: "ShockwaveTotemPlayer", Before: (s, t) => Calls(s, t, 250)),
        new("with the heaviest armour", Of(("global_no_attribute_requirements", 1)), OffHand: null, Before: (s, t) =>
        {
            if (s.Arrange("wear", t, BodyOf("Str")).Result is { Ok: false } refused) throw new InvalidOperationException(refused.Text);
            return Play(s, t, t + 0.1);
        }),
        new("with a mace and the best shield", Of(("global_no_attribute_requirements", 1)), BaseOf(5), OffHand: BestOf("TowerShield", "CrestShield", "Targe")),
        new("threw a grenade", Weapon: BaseOf(18), Also: "ExplosiveGrenadePlayer", Before: (s, t) =>
        {
            t = Play(s, Calls(s, t), t + 4);
            return s.PlayerState("number_of_grenades_types_fired_in_past_8_seconds", t) > 0 ? t
                : throw new InvalidOperationException("no grenade noted: " + string.Join(", ", ((Dictionary<uint, double>)Field(s, "_grenadesFiredAt")!).Values) + " at " + t);
        }),
        new("triggered a hazard", Weapon: BaseOf(5), Before: (s, t) => { var noted = Field(s, "_hazardsTriggered")!; noted.GetType().GetMethod("Add")!.Invoke(noted, [t, 1]); return t; }),
        new("on Ignited Ground", Weapon: BaseOf(5), Before: (s, t) => LaysGround(s, t, "IgnitedGround")),
        new("on Shocked Ground", Weapon: BaseOf(5), Before: (s, t) => LaysGround(s, t, "ShockedGround")),
        new("hindered an enemy", Weapon: BaseOf(5), Before: (s, t) => { s.HinderMonster(0, 0, t).ToList(); return t; }),
        new("with gems of level 1", GemLevel: 1), new("minions resisting all", Of(("minion_elemental_resistance_%", 300))), new("totems resisting all", Of(("totem_elemental_resistance_%", 300))),
        new("just turned into a bear", Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: Calls),
        new("an enemy stayed in the presence, always critical", Of(("critical_strike_chance_+%", 1_000_000)), BaseOf(Bow), Targets: [new Target(235)], Before: (s, t) => Play(s, t, t + 1)),
        new("an enemy left the presence, always critical", Of(("critical_strike_chance_+%", 1_000_000)), BaseOf(Bow), Targets: [new Target(235)],
            Before: (s, t) => { s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, -20, 0), Play(s, t, t + 0.1)); return Play(s, t + 0.1, t + 1); }),
        new("three charm slots", Of(("num_charm_slots", 3))),
        new("two kills with a sword, uncapped", Of(("sword_notable_attack_speed_+%_per_enemy_killed_recently_with_cap", 10)), BaseOf(3), Targets: [new Target(210, 200), new Target(200, 204, Life: 1), new Target(200, 196, Life: 1)],
            Before: (s, t) => KillsAnother(s, KillsAnother(s, t, 0, 1), 0, 2)),
        new("resisting fire", Of(("base_fire_damage_resistance_%", 300), ("base_maximum_life", 20_000))),
        Hurt("ignited, resisting fire", 1000, Poe2DamageType.Fire, "ignite_chance_+%") with { Stats = Of(("base_fire_damage_resistance_%", 300), ("base_maximum_life", 20_000)) },
        new("a minion was killed", Also: "SummonSkeletalWarriorsPlayer", Before: (s, t) =>
        {
            t = Calls(s, t);
            foreach (uint id in s.MinionIds.ToList()) ((IEnumerable<byte[]>)WornStats.Call(s, "HurtMinion", WornStats.Call(s, "FindMinion", id)!, int.MaxValue, t)!).ToList();
            return t;
        }),
    ];

    static object? Field(InstanceSessionPoe2 s, string name) =>
        typeof(InstanceSessionPoe2).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s);

    /// <summary>The armour and evasion of the scene's shield.</summary>
    public static int ShieldDefences(Scene scene) => Ask<(int Armour, int Evasion)>(Enter(scene).Session, "OffHandDefences") is var d ? d.Armour + d.Evasion : 0;

    static readonly Lazy<Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>> MoreProbes = new(() => new()
    {
        ["charm slots"] = Still((s, _) => Ask<int>(s, "CharmSlots")),
        ["more taken by a withered one"] = Still((s, t) => { ((IEnumerable<byte[]>)WornStats.Call(s, "Wither", 0, 4.0, 0u, t)!).ToList(); return Ask<double>(s, "WitheredTaken", 0, t) / 100; }),
        ["grenades ready"] = (scene, stats) => Enter(scene with { Weapon = BaseOf(18) }, stats, "ExplosiveGrenadePlayer").Session.PlayerSkills.First(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).RecordStats!.First(x => x.Key == SkillCooldownPoe2.TotalCooldownCountStat).Value,
        ["most traps"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("FireTrapThrowPlayer").Weapons![0]), Targets = [new Target(290)] }, With(new Scene("", stats), ("base_cooldown_speed_+%", 10_000)).Stats, "FireTrapThrowPlayer");
            int most = 0;
            for (int k = 0; k < 12; k++) { s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10 + 2 * k, 0), t); s.Handle(Release, t); t = Play(s, t, t + 1.5); most = Math.Max(most, s.Traps.Count); }
            return most;
        },
        ["endurance charges from stunning a rare one"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace), Targets = [new Target(Rarity: MonsterRarity.Rare)] }, ("hit_damage_stun_multiplier_+%", 100_000_000)), stats);
            return s.Charges(ChargeTypePoe2.Endurance, Swing(s, t));
        },
        ["power charges from an infusion"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "IceNovaPlayer");
            _ = s.GainInfusion(InfusionPoe2.Cold, 1, t).ToList();
            UseGem(s, t);
            t = Play(s, t, t + 2);
            return s.Charges(ChargeTypePoe2.Power, t);
        },
        ["how far a totem goes"] = (scene, stats) => Ask<(int X, int Y)>(Enter(scene with { Weapon = BaseOf(Mace) }, stats, "ShockwaveTotemPlayer").Session, "TotemCell", InstanceGemsPoe2.GemSkillId(0), (200, 200), (400, 0)).X - 200,
        ["nova reach after a kill"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(Mace), Targets = [new Target(200, 202), new Target(200, 204, Life: 1), .. Enumerable.Range(1, 90).Select(x => new Target(200 + x, 200))] }, stats, "IceNovaPlayer");
            t = KillsAnother(s, t, 0);
            var before = Enumerable.Range(2, 90).Select(i => s.MonsterLife(i)).ToList();
            UseGem(s, t);
            Play(s, t, t + 1.5);
            return Enumerable.Range(2, 90).Count(i => s.MonsterLife(i) < before[i - 2]);
        },
        ["detonating arrow hit"] = Hit("DetonatingArrowPlayer", Bow),
        ["more taken on jagged ground"] = OnJagged((s, t) => Ask<double>(s, "MonsterDamageTaken", 0, Play(s, t, t + 0.1)) * 100),
        ["charges left after a use"] = Still((s, t) => { s.GainCharges(ChargeTypePoe2.Frenzy, 1, t); _ = s.ConsumeCharges(ChargeTypePoe2.Frenzy, 1, t, out int _, s.GemModifiers(InstanceGemsPoe2.GemSkillId(0)).Stat("charge_skip_consume_chance_%")).ToList(); return s.Charges(ChargeTypePoe2.Frenzy, t); }),
        ["thirty Rage hold"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            s.GainRageNow(30, t);
            double from = t;
            while (s.CurrentRage >= 30 && t < from + 30) t = Play(s, t, t + 1 / 30.0);
            return t - from;
        },
        ["volcano cost"] = Cost("VolcanoPlayer"),
        ["heavy attack hit"] = Hit(null, null, Heavy),
        ["an arrow's chains"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(Bow), Targets = [new Target(280)] }, stats, "StormcallerArrowPlayer");      // Lightning Arrow itself cannot chain
            UseGem(s, t);
            for (double end = t + 2; t < end; t = Play(s, t, t + 1 / 60.0)) if (s.ArrowChains is [var chains, ..]) return chains;
            return double.NaN;
        },
        ["an arrow's chance to chain once more"] = (scene, stats) => Ask<SkillModifiers>(Enter(scene with { Weapon = BaseOf(Bow) }, stats, "StormcallerArrowPlayer").Session, "GemModifiers",
            InstanceGemsPoe2.GemSkillId(0)).Stat(Poe2ProjectileCount.ChainChance),   // rolled by the action's number (ChainsOnceMore)
        ["seconds a seal takes"] = (scene, stats) => Ask<(int Most, int IntervalMs)>(Enter(scene with { Weapon = BaseOf(Bow) }, stats, "FreezingSalvoPlayer").Session, "SealsOf", InstanceGemsPoe2.GemSkillId(0)).IntervalMs / 1000.0,
        ["a pinned one's critical chance"] = EnemyCritical((s, t) =>
        {
            var pinned = Field(s, "_pinned")!;
            var item = pinned.GetType().GetProperty("Item")!;
            item.SetValue(pinned, Activator.CreateInstance(item.PropertyType, t + 3, 0, 0, 0), [(object)0]);
            return t;
        }),
        ["a marked one's critical chance"] = EnemyCritical((s, t) =>
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 195, 200), t);
            s.Handle(Release, t);
            return Play(s, t, t + 2);
        }, "FreezingMarkPlayer"),
        ["knocked back by a critical staff"] = Left("IceStrikePlayer", (s, t) => s.MonsterCell(0, Play(s, t, t + 0.5)).X > 205 ? 1 : 0, 16, AlwaysCrits),
        ["a bolt's flight"] = (scene, stats) =>
        {
            double At(int x)
            {
                var (s, t) = Enter(scene with { Weapon = BaseOf(18), Targets = [new Target(x)] }, stats, "ArmourPiercingBoltsAmmoPlayer");
                void Pull() { s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(0)), s.MonsterId(0), x, 200), t); s.Handle(Release, t + 0.02); }
                Pull();
                t = Play(s, t + 0.02, t + 2);
                if (s.LoadedBolts(InstanceGemsPoe2.GemSkillId(0)) == 0) throw new InvalidOperationException("not loaded");
                double fired = t;
                Pull();
                while (Lost(s) == 0 && t < fired + 5) t = Play(s, t, t + 1 / 500.0);
                return Lost(s) > 0 ? t - fired : throw new InvalidOperationException("the bolt never hit");
            }
            return At(250) - At(215);
        },
        ["walk lost raising a shield"] = (scene, stats) => Enter(scene with { OffHand = BaseOf("TowerShield") }, stats).Session.RecordStat(Poe2StartingSkills.BlockingSkillId, Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.PacePenalty]),
        ["melee reach"] = (scene, stats) => Enter(scene, stats, "EarthquakePlayer").Session.PlayerSkills.First(k => k.Id == Poe2StartingSkills.WeaponAttackId).Stats!.First(x => x.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value,
        ["a slam's reach to a target"] = (scene, stats) => Enter(scene, stats, "EarthquakePlayer").Session.PlayerSkills.First(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).Stats!.First(x => x.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value,
        ["parry's stun build-up"] = (scene, stats) => Parried(scene, stats) is var (s, _, foe) ? s.MonsterStunShare(foe) : 0,
        ["critical hits taken while parrying"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { OffHand = BaseOf("Buckler"), Foe = new(100, SwingMs: 1000, Critical: 10_000) }, ("base_maximum_life", 20_000)), stats);
            Parry(s, t);
            return s.LastMonsterCritical ? 100 : 0;
        },
        ["the projectile after a parry"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(17), OffHand = BaseOf("Buckler"), Foe = new(100, SwingMs: 1000), Roll = 0.5 }, ("base_maximum_life", 20_000)), stats, "LightningSpearPlayer");
            t = Parry(s, t);
            s.Handle(Release, t);
            t = Play(s, t, t + 3);        // no longer Parried
            double was = Lost(s);
            UseGem(s, t);
            for (double end = t + 4; t < end && Lost(s) == was;) t = Play(s, t, t + 1 / 60.0);
            return Lost(s) - was;
        },
        ["a boosted slam intimidates"] = (scene, stats) => { var (s, t) = Boosted(scene, stats); t = Calls(s, t); return s.MonsterIntimidated(0, t) ? 100 : 0; },
        ["the enemies a near arrow goes through"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(Bow), Targets = [new Target(210), new Target(224), new Target(255)] }, stats);
            t = Swing(s, t);
            Play(s, t, t + 2);
            return Enumerable.Range(0, 3).Count(i => Lost(s, i) > 0);
        },
        ["the second one an arrow goes through"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(Bow), Targets = [new Target(210), new Target(230)] }, [("base_chance_to_pierce_%", 100), .. Heavy]), stats);
            t = Swing(s, t);
            Play(s, t, t + 2);
            return Lost(s, 1);
        },
        ["seconds a caltrop lies"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Targets = [new Target(290)] }, stats, "TrailOfCaltropsPlayer");
            UseGem(s, t);
            t = Play(s, t, t + 1);
            WornStats.Call(s, "DropCaltrop", (180, 200), t);     // beyond its 5 cells from the enemy
            double from = t;
            while (s.Caltrops.Count > 0 && t < from + 60) t = Play(s, t, t + 1 / 30.0);
            return t - from;
        },
        ["a bear's heavy stun intimidates"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, [("hit_damage_stun_multiplier_+%", 1_000_000), .. Heavy]), stats, "BearMaulPlayer");
            UseGem(s, t);
            t = Play(s, t, t + 2);
            return s.MonsterIntimidated(0, t) ? 100 : 0;
        },
        ["thorns in percent of the life"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new Foe(10) }, ("base_maximum_life", 5000)), stats);
            for (double end = t + 40; t < end && Lost(s, 1) == 0;) t = Play(s, t, t + 1 / 30.0);
            return Math.Round(Lost(s, 1) * 100.0 / (int)Field(s, "_maximumLife")!);
        },
        // After one hit of 1000 (the scene's own accuracy) that always maims, or that always makes bleed.
        ["Maim from a hit"] = AfterHit("maim_on_hit_%", 100, (s, t) => -s.PlayerMovementSlow(t)),
        ["Bleeding from a hit"] = AfterHit("attacks_inflict_bleeding_on_hit", 1, (s, t) => s.PlayerDots(t).ContainsKey("bleeding") ? 100 : 0),
        ["bleeds from a blow"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new(2000, Stats: Of(("attacks_inflict_bleeding_on_hit", 100_000))) }, ("base_maximum_life", 20_000)), stats);
            for (double end = t + 20; t < end; ) { t = Play(s, t, t + 1 / 30.0); if (s.PlayerState("is_bleeding", t) != 0) return 100; }
            return 0;
        },
        ["freeze build-up of a swing"] = Left(null, (s, _) => s.MonsterBars(0).Freeze, Mace, ("attack_minimum_added_cold_damage", 300), ("attack_maximum_added_cold_damage", 300)),
        ["the radius of a totem's slam"] = OfMinion((s, m, _) => (double)m.GetType().GetField("TotemRadius")!.GetValue(m)! - InstanceSessionPoe2.AreaSlack, "ShockwaveTotemPlayer"),
        ["a blow of 1,000 on a totem"] = (scene, stats) => OfMinion((s, m, t) => Ask<int?>(s, "AllyTakes", m, 1, new Poe2Monsters.Attack(1000, 1000, 1000, 10, 0, 0), 1000, t) ?? double.NaN, "ShockwaveTotemPlayer")(scene with { Foe = new Foe(1) }, stats),
        ["invoked critical hit"] = (scene, stats) => Probes["invoked hit"](With(scene, AlwaysCrits), stats),
        ["poisons at once"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace) }, [("base_chance_to_poison_on_hit_%", 100), ("base_poison_duration_+%", 1000), .. Heavy]), stats);
            for (int k = 0; k < 6; k++) t = Swing(s, t);
            return s.MonsterDots(0).Count(d => d.Key.StartsWith("poison"));
        },
    });

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> EnemyCritical(Func<InstanceSessionPoe2, double, double> then, string? gem = null) => (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = gem is null ? null : BaseOf(Bow), Targets = [], Foe = new Foe(1, Critical: 500) }, stats, gem);
        t = then(s, t);
        return s.MonsterCriticalChance(0, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777), t);
    };
}
