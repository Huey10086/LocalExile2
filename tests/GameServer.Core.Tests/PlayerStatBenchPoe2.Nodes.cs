using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Scenes and probes of the tree's nodes that had no case: totems that cast, echoes, accuracy at range, volleys.</summary>
static partial class PlayerStatBenchPoe2
{
    // A tiny debuff of chaos damage over time, which a Dark Effigy fires at.
    static double Rots(InstanceSessionPoe2 s, double t)
    {
        WornStats.Call(s, "SpellAddDot", 0, "bench:Chaos", 0.0001, 100.0, 0.5);
        return t;
    }

    static double FiveBlades(InstanceSessionPoe2 s, double t)
    {
        for (int k = 0; k < 5; k++) WornStats.Call(s, "TriggerBlade", InstanceGemsPoe2.GemSkillId(1), "EarthrendPlayer", (185 - k, 200), t);
        return t;
    }

    static IEnumerable<Scene> NodeScenes() =>
    [
        new("five buried blades", Weapon: BaseOf(5), Also: "EarthrendPlayer", Before: FiveBlades), new("no blade is buried", Weapon: BaseOf(5), Also: "EarthrendPlayer"),
        new("five buried blades and twenty Rage", Of(("no_inherent_rage_loss", 1), ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)), BaseOf(5), Also: "EarthrendPlayer", Before: (s, t) => { s.GainRageNow(20, t); return FiveBlades(s, t); }),
        new("twenty Rage and no blade", Of(("no_inherent_rage_loss", 1), ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)), BaseOf(5), Also: "EarthrendPlayer", Before: (s, t) => { s.GainRageNow(20, t); return t; }),
        new("a rotting target", Before: Rots),
        new("two kills with a sword, uncapped area", Of(("sword_notable_area_of_effect_+%_per_enemy_killed_recently_with_cap", 50)), BaseOf(3), Before: (s, t) => Play(s, Notes(s, t, "_kills", 2), t + 0.1)),
        new("no kill, with a sword, uncapped area", Of(("sword_notable_area_of_effect_+%_per_enemy_killed_recently_with_cap", 50)), BaseOf(3)),
        new("half as much mana regeneration again", Of(("mana_regeneration_rate_+%", 50))),
        new("a target far away, with a spear", Weapon: BaseOf(17), Targets: [new Target(240, 200)]), new("a target near, with a spear", Weapon: BaseOf(17), Targets: [new Target(220, 200)]),
        new("with Arcane Surge and life regeneration", Of(("base_should_have_arcane_surge_from_stat", 1), ("base_life_regeneration_rate_per_minute", 6000)), Before: (s, t) => Play(s, t, t + 0.2)),
        new("with Spell Echo", Supports: ["Spell Echo"]),
        new("with life regeneration", Of(("base_life_regeneration_rate_per_minute", 6000)), Before: (s, t) => Play(s, t, t + 0.2)),
    ];

    static readonly Target[] Row90 = [.. Enumerable.Range(1, 90).Select(x => new Target(200 + x, 200))];

    static readonly Target[] Around90 = [.. Enumerable.Range(1, 90).SelectMany(x => new[] { new Target(200 + x, 200), new Target(200 - x, 200) })];

    static Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>> NodeProbes() => new()
    {
        // How many of the targets, one a cell, the echo of an Ice Nova hits.
        ["echo reach"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Targets = Row90 }, stats, "IceNovaPlayer");
            UseGem(s, t);
            double first = double.NaN;
            for (double end = t + 3; t < end && double.IsNaN(first);) { t = Play(s, t, t + 0.01); if (Lost(s) > 0) first = t; }
            t = Play(s, t, first + 0.3);
            var was = Row90.Select((_, i) => Lost(s, i)).ToList();
            Play(s, t, first + 0.7);
            return was.Where((x, i) => Lost(s, i) > x).Count();
        },
        ["seconds of a third ice nova"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "IceNovaPlayer");
            if (scene.Supports is not null)
                for (int k = 0; k < 2; k++) { UseGem(s, t); t = Play(s, t, t + 1.5); }
            UseGem(s, t);
            return s.LastPlayerAction!.Value.Seconds;
        },
        ["aftershock reach"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace), Roll = 0.5, Targets = Around90 }, ("slam_aftershock_chance_%", 100)), stats, "LeapSlamPlayer");
            UseGem(s, t);
            double first = double.NaN;
            for (double end = t + 3; t < end && double.IsNaN(first);) { t = Play(s, t, t + 0.01); if (Lost(s) > 0) first = t; }
            t = Play(s, t, first + 0.1);
            var was = Around90.Select((_, i) => Lost(s, i)).ToList();
            Play(s, t, first + 2);
            // From the farthest struck on one side to that on the other: the slam pushes some between them out of the aftershock.
            var struck = Around90.Where((_, i) => Lost(s, i) > was[i]).Select(a => a.X).ToList();
            return struck.Max() - struck.Min();
        },
        ["monsters a forked projectile hits"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Supports = ["Fork"], Targets = [new Target(215), new Target(227, 212), new Target(227, 188), new Target(232)] }, stats, "EssenceDrainPlayer");
            UseGem(s, t);
            Play(s, t, t + 2);
            return Enumerable.Range(0, 4).Count(i => Lost(s, i) > 0);
        },
        ["effigy cast seconds"] = Between("DarkEffigyPlayer", null),
        // Between two hits of the Arc a Spell Totem casts.
        ["spell totem cast seconds"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Also = "SummonMetaTotemSpellTotemPlayer", Inner = "ArcPlayer" }, stats);
            s.GainCharges(ChargeTypePoe2.Endurance, 3, t);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 203, 200), t);
            t = Play(s, t, t + 0.1);
            s.Handle(Release, t);
            var at = new List<double>();
            for (double end = t + 12, was = Lost(s); t < end && at.Count < 4; was = Lost(s)) { t = Play(s, t, t + 0.005); if (Lost(s) > was) at.Add(t); }
            return (at[3] - at[0]) / 3;
        },
        ["sparks at once"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "SparkPlayer");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), t);
            for (double end = t + 1.5; t < end && s.LastRelease is null; t += 0.02) s.Tick(t);
            return s.LastRelease!.Value.Points.Length;
        },
        ["seconds until a trap goes off"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1" }, ("global_no_attribute_requirements", 1)), stats, "ShrapnelTrapThrowPlayer");
            double from = t;
            UseGem(s, t);
            for (; t < from + 5; t = Play(s, t, t + 0.005)) if (Lost(s) > 0) return t - from;
            return double.NaN;
        },
        ["trap critical hit"] = (scene, stats) => Probes["trap hit"](With(scene, AlwaysCrits), stats),
        // One use of Essence Drain: its hit is over, its damage over time runs.
        ["essence drain a second"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_chaos_damage_resistance_%", 60)), stats, "EssenceDrainPlayer");
            UseGem(s, t);
            t = Play(s, t, t + 2);
            double was = Lost(s);
            Play(s, t, t + 1);
            return Lost(s) - was;
        },
        // By the lowest entropy the monster can begin with and still be hit.
        ["chance to hit forty cells away"] = HitsAt(240),
        ["lightning spell, highest hit"] = (scene, stats) => Probes["lightning spell hit"](scene with { Roll = 0.9999, CriticalRoll = 0.9999, Whole = true }, stats),
        // The monster's hit itself: with a totem about it strikes that first.
        ["physical damage taken, struck"] = Struck(0), ["critical bonus against you, struck"] = (scene, stats) => (Struck(10_000)(scene, stats) / Struck(0)(scene, stats) - 1) * 100,
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Struck(int critical) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Foe = new Foe(1000, SwingMs: 60_000, Critical: critical) }, ("base_maximum_life", 5000)), stats);
        int foe = Enumerable.Range(0, 2).First(i => s.MonsterCell(i, t).X < 200), was = s.PlayerLife + s.PlayerEnergyShield;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777), t, foe, false);
        return was - s.PlayerLife - s.PlayerEnergyShield;
    };

    // The squared way of an arrow to a target forty cells away: it begins at the bow.
    internal static long ArrowWay(Scene scene)
    {
        var at = Strike(scene with { Targets = [new Target(240)] }, null, null).Session.LastRelease!.Value.Release.Spawn;
        return (long)(Math.Pow(240 - (int)(at.X / (Poe2Projectiles.UnitsPerCell)), 2) + Math.Pow(200 - (int)(at.Y / (Poe2Projectiles.UnitsPerCell)), 2));
    }

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> HitsAt(int x) => (scene, stats) =>
    {
        double low = 0, high = 1;
        for (int k = 0; k < 12; k++)
        {
            double roll = (low + high) / 2;
            if (Strike(scene with { Weapon = BaseOf(Bow), CriticalRoll = roll, Whole = true, Targets = [new Target(x, 200, Evasion: 2000)] }, stats, null).Hit > 0) high = roll; else low = roll;
        }
        return Math.Round((1 - low) * 100);
    };
}
