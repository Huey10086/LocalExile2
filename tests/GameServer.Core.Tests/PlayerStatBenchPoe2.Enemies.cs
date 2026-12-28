using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Scenes and probes of what counts by the state the enemy is in: each state alone, and again with a heavy mace in hand.</summary>
static partial class PlayerStatBenchPoe2
{
    static string[] EnemyStates => ["frozen", "chilled", "shocked", "electrocuted", "heavily stunned", "pinned", "cursed", "marked", "exposed", "withered", "dazed", "broken", "poisoned", "bleeding", "burning"];

    static Scene Facing(string name, string state, string? weapon = null, MonsterRarity rarity = MonsterRarity.Normal) =>
        new(name, AnyWearer, Weapon: weapon, Targets: [new Target(Rarity: rarity)], Before: (s, t) => { if (state.Length > 0) s.PutMonster(0, state, t); return t; });

    static IEnumerable<Scene> EnemyScenes()
    {
        string heavy = StrongestOf(10);
        foreach (string state in EnemyStates)
        {
            yield return Facing($"the enemy {state}", state);
            yield return Facing($"the enemy {state}, with a great mace", state, heavy);
        }
        yield return Facing("a rare enemy", "", rarity: MonsterRarity.Rare);
        yield return Facing("a unique enemy", "", rarity: MonsterRarity.Unique);
        foreach (string ground in new[] { "Ignited", "Chilled", "Shocked" })
        {
            Func<InstanceSessionPoe2, double, double> lay = (s, t) => { s.LayGround(new(ground + "Ground", 0, (200, 200), 40, 60, Hostile: false), t); return Play(s, t, t + 0.05); };
            yield return new($"standing on {ground} Ground", AnyWearer, Before: lay);
            yield return new($"on {ground} Ground, with a great mace", AnyWearer, heavy, Before: lay);
        }
        yield return new("a resisting enemy", AnyWearer, Targets: [new Target(Resist: 50)]);
        yield return new("a resisting enemy, frozen", AnyWearer, Targets: [new Target(Resist: 50)], Before: (s, t) => { s.PutMonster(0, "frozen", t); return t; });
        yield return new("with a strong bow", AnyWearer, StrongestOf(6));
        foreach (string state in new[] { "pinned", "frozen" })
            yield return new($"the enemy {state}, the middle roll", AnyWearer, Before: (s, t) => { s.PutMonster(0, state, t); return t; }, Roll: 0.5);
        yield return new("an Empowered Attack next, with a plain mace", AnyWearer, BaseOf(5), Also: "InfernalCryPlayer", Targets: [new Target(Rarity: MonsterRarity.Unique)], Before: Calls);
        yield return new("a warcry's enemy, with a plain mace", AnyWearer, BaseOf(5), Targets: [new Target(Rarity: MonsterRarity.Unique)]);
        yield return new("just hit by fire", AnyWearer, Before: (s, t) => { s.WasHitBy(Poe2DamageType.Fire, t); return t; });
        yield return new("just hit by cold", AnyWearer, Before: (s, t) => { s.WasHitBy(Poe2DamageType.Cold, t); return t; });
        yield return new("hit by fire five seconds ago", AnyWearer, Before: (s, t) => { s.WasHitBy(Poe2DamageType.Fire, t); return Play(s, t, t + 5); });
        yield return new("with a great mace", AnyWearer, heavy);
        yield return new("cursed, with a great mace", AnyWearer, heavy, Before: (s, t) => { s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 30, [("base_total_armour_-", 0)], t).ToList(); return t; });
        yield return new("killed a bleeding enemy", AnyWearer, heavy, Targets: [new Target(), new Target(200, 204, Life: 1)], Before: (s, t) => { s.PutMonster(1, "bleeding", t); return KillsAnother(s, t, 0); });
        yield return new("killed an enemy", AnyWearer, heavy, Targets: [new Target(), new Target(200, 204, Life: 1)], Before: (s, t) => KillsAnother(s, t, 0));
    }

    static Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>> EnemyProbes() => new()
    {
        // An attack with as much Cold as Physical Damage against 50 % Cold Resistance, in percent of the Physical Damage: 50.
        ["cold of a hit that a resisting enemy takes"] = (scene, stats) =>
        {
            var foe = scene with { Weapon = heavyMace.Value, Targets = [new Target(Resist: 50)] };
            double physical = Hit(null)(foe, stats), both = Hit(null)(With(foe, ("non_skill_base_physical_damage_%_to_gain_as_cold", 100)), stats);
            return Math.Round(100 * (both - physical) / physical, 1);
        },
        ["share of a hit that armour takes"] = (scene, stats) => Hit(null)(scene, stats) is var free && Hit(null)(scene with { Targets = [new Target(Armour: 5000)] }, stats) is var met ? Math.Round(100 * (1 - met / free), 1) : 0,
        ["Exposure on the enemy"] = Still((s, t) => s.MonsterExposure(0, Poe2DamageType.Fire, t)),
        ["Exposure after forty seconds"] = Still((s, t) => { s.PutMonster(0, "exposed", t); return s.MonsterExposure(0, Poe2DamageType.Fire, Play(s, t, t + 40)); }),
        ["Onslaught's chance on a kill"] = (scene, stats) =>
        {
            double low = 0, high = 1;
            for (int k = 0; k < 10; k++)
            {
                double roll = (low + high) / 2;
                var (s, t) = Enter(scene, stats);
                (s.ChargeRandom, bool had) = (new Rolls(roll), s.HasPlayerBuff("onslaught", t));
                for (int swings = 0; swings < 8 && s.MonsterLife(0) > 0; swings++) { s.SetMonsterLife(0, 1); t = Swing(s, t); }
                if (!had && s.HasPlayerBuff("onslaught", t)) low = roll; else high = roll;
            }
            return Math.Round(low * 100);
        },
        ["stun threshold in a swing"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, [.. Body.Select(b => (b.Key, b.Value))]), stats);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            return s.PlayerStunThreshold(t + 0.02);
        },
        ["damage the enemy deals"] = Still((s, t) => 1000 * s.MonsterDamageMore(0, t)),
        ["walk the enemy keeps"] = Still((s, t) => 1000 * s.MonsterMoveSpeed(0, t)),
        ["critical hits of the enemy"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            var one = new Poe2HitTypes.Hit("bench", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 100 }, new Dictionary<string, int>());
            s.HitTypes = new(Thresholds.Value, new Dictionary<string, Poe2HitTypes.VarietyHits> { ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(one, null, Critical: 500) });
            return s.MonsterCriticalChance(0, new Poe2Monsters.Attack(1, 1, 1000, 7, 0, 0), t);
        },
        ["the enemy intimidated"] = Still((s, t) => { Play(s, t, t + 0.1); return s.MonsterIntimidated(0, t + 0.1) ? 1 : 0; }),
        ["the enemy intimidated after four seconds"] = Still((s, t) => { t = Play(s, t, t + 4.2); return s.MonsterIntimidated(0, t) ? 1 : 0; }),
        ["the enemy maimed after its pin"] = Still((s, t) => { t = Play(s, t, t + 0.1); s.PutMonster(0, "pinned", t, 0.2); t = Play(s, t, t + 0.5); return s.MonsterMaimed(0, t) < 1 ? 1 : 0; }),
        ["the enemy maimed four seconds after its pin"] = Still((s, t) => { t = Play(s, t, t + 0.1); s.PutMonster(0, "pinned", t, 0.2); t = Play(s, t, t + 4.5); return s.MonsterMaimed(0, t) < 1 ? 1 : 0; }),
        ["life from a heavy stun"] = Rewarded(s => s.PlayerLife),
        ["endurance charges from a heavy stun"] = Rewarded(s => s.Charges(ChargeTypePoe2.Endurance, 0.3)),
        // A hit of the great mace on an enemy with a tenth more life than the culling line of the scene, and as much less.
        ["poison chance"] = Chance("LightningArrowPlayer", (s, t) => s.MonsterSpellDot(0) > 0, Heavy),
        ["culled"] = Culled(null), ["culled by an arrow"] = Culled(6), ["culled by a cold spell"] = Culled(null, "IceNovaPlayer"),
        ["culled by a heavy stun"] = (scene, stats) => Culled(null)(With(scene, ("hit_damage_stun_multiplier_+%", 100_000_000)), stats),
        ["rage from a bleeding kill"] = (scene, stats) => Enter(With(scene, ("base_maximum_rage", 0)), stats).Session.CurrentRage,
        ["the enemy knocked back by an area"] = Left("EarthquakePlayer", (s, t) => { t = Play(s, t, t + 0.5); return s.MonsterCell(0, t).X > 205 ? 1 : 0; }, Mace),
        ["the enemy knocked back"] = Left("FireballPlayer", (s, t) => { t = Play(s, t, t + 0.5); return s.MonsterCell(0, t).X > 205 ? 1 : 0; }, null),
        ["maimed by an armour break"] = (scene, stats) => Strike(With(scene with { Weapon = BaseOf(5) }, ("base_chance_to_inflict_bleeding_%", 0)) with { Targets = [new Target(Armour: 1)], Before = null }, stats, "ArmourBreakerPlayer", after: 0.2) is var use ? use.Session.MonsterMaimed(0, use.At) < 1 ? 1 : 0 : 0,
    };

    static readonly Lazy<string> heavyMace = new(() => StrongestOf(10));

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Rewarded(Func<InstanceSessionPoe2, double> read) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene, [.. Body.Select(b => (b.Key, b.Value))]), stats);
        s.SetPools(life: s.Sheet.MaximumLife / 4);
        t = Play(s, t, t + 0.05);
        double before = read(s);
        s.PutMonster(0, "heavily stunned", t);
        Play(s, t, t + 0.1);
        return read(s) - before;
    };

    // The highest share of its life (in thousandths) from which one hit kills the first target.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Culled(int? wieldable, string? gem = null) => (scene, stats) =>
    {
        var held = wieldable is int w ? scene with { Weapon = StrongestOf(w) } : scene;
        int low = 0, high = 1000;
        while (high - low > 1)
        {
            int at = (low + high) / 2;
            var use = Strike(held with { Before = (s, t) => { t = held.Before?.Invoke(s, t) ?? t; s.SetMonsterLife(0, at * 100_000); return t; } }, stats, gem, after: 0.1);
            if (use.Session.MonsterLife(0) <= 0) low = at; else high = at;
        }
        return low;
    };
}
