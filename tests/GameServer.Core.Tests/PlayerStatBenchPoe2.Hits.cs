using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Scenes and probes of the nodes on the player's own hits and the hits it takes.</summary>
static partial class PlayerStatBenchPoe2
{
    static IEnumerable<Scene> HitScenes() =>
    [
        // Seismic Cry empowers Slams alone, and only when it hits a Heavy Stunned enemy: what it is measured on is a Slam (Earthquake).
        new("an Empowered Attack next, with a great mace", AnyWearer, StrongestOf(10), Also: "SeismicCryPlayer", Targets: [new Target(Rarity: MonsterRarity.Unique)], Before: (s, t) =>
        {
            var poise = (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", 0)!;
            (poise.Heavy, poise.StunnedUntil) = (true, t + 100);
            return Calls(s, t);
        }),
        new("a warcry's enemy, with a great mace", AnyWearer, StrongestOf(10), Targets: [new Target(Rarity: MonsterRarity.Unique)]),
        new("an enemy just ignited", AnyWearer, Before: (s, t) => { s.PutMonster(0, "ignited", t); return Play(s, t, t + 0.1); }),
        new("a warcry before, a weak enemy, with a great mace", Heavily, StrongestOf(10), Also: "InfernalCryPlayer", Targets: Weak, Before: Calls),
        new("a weak enemy, with a great mace", Heavily, StrongestOf(10), Targets: Weak),
        new("a weak enemy burning, with a great mace", Heavily, StrongestOf(10), Targets: Weak, Before: (s, t) => { s.PutMonster(1, "burning", t); return t; }),
        new("on Jagged Ground", AnyWearer, StrongestOf(10), Before: (s, t) => { Jagged(s, t); return Play(s, t, t + 0.6); }),
        new("a heavily stunned, nimble enemy", AnyWearer, StrongestOf(10), Targets: [new Target(Evasion: 1_000_000)], Before: (s, t) => { s.PutMonster(0, "heavily stunned", t); return t; }),
        new("a nimble enemy", AnyWearer, StrongestOf(10), Targets: [new Target(Evasion: 1_000_000)]),
    ];

    // The second is killed by a swing and lies two metres from the first.
    static Dictionary<string, int> Heavily => new(AnyWearer) { ["attack_minimum_added_physical_damage"] = 5000, ["attack_maximum_added_physical_damage"] = 5000 };
    static Target[] Weak => [new Target(200, 214), new Target(200, 204, Life: 1000)];

    static void Jagged(InstanceSessionPoe2 s, double t)
    {
        // The use of the weapon's own attack: the ground asks it for its modifiers alone.
        const uint Id = Poe2StartingSkills.WeaponAttackId;
        var gem = Ask<Poe2Gems.Gem>(s, "DefaultStrike", Id);
        object use = Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("AttackUse", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!,
            Id, gem, gem.Levels[0].Combat, AttackPoe2.Of(s.PlayerSkills.First(k => k.Id == Id))!, Ask<SkillModifiers>(s, "GemModifiers", Id), false)!;
        ((IEnumerable<byte[]>)WornStats.Call(s, "LayJagged", use, (205, 200), 10.0, 20.0, t)!).ToList();
    }

    // The shots of a crossbow's ammunition: the key pressed once each, `use` seconds apart.
    static (InstanceSessionPoe2 Session, double At) Shoots(Scene scene, IReadOnlyDictionary<string, int>? stats, int pulls)
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(18) }, stats, "ArmourPiercingBoltsAmmoPlayer");
        for (int k = 0; k < pulls; k++) t = Pull(s, t);
        return (s, t);
    }

    // The first loads, by the gem's skill; the next fire, by its shot's.
    static double Pull(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(0)), s.MonsterId(0), 205, 200), t);
        s.Handle(Release, t + 0.02);
        return Play(s, t + 0.02, t + 2);
    }

    static Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>> HitProbes() => new()
    {
        ["an explosion beside a kill"] = (scene, stats) => { var (s, t) = Enter(scene, stats); KillsAnother(s, t, 0); return Lost(s); },
        ["effects shown for an explosion"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            var sent = new List<byte[]>();
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(1), 200, 204), t);
            for (int k = 1; k <= 90; k++)
            {
                if (k == 3) s.Handle(Release, t + k / 30.0);
                sent.AddRange(s.Tick(t + k / 30.0).Select(m => m.ToArray()));
            }
            if (s.MonsterLife(1) > 0) throw new InvalidOperationException("the other was not killed");
            byte[] ao = System.Text.Encoding.Unicode.GetBytes(InstanceSessionPoe2.EmpoweredExplosionAo);
            return sent.Count(m => m.AsSpan().IndexOf(ao) >= 0);
        },
        ["an explosion beside a totem's kill"] = (scene, stats) => OfMinion((s, m, t) =>
        {
            s.SetMonsterLife(1, 1);
            int was = s.MonsterLife(0);
            Ask<IEnumerable<byte[]>>(s, "MinionDamagesMonster", m, 1, 1000, t).ToList();
            if (s.MonsterLife(1) > 0) throw new InvalidOperationException("the totem did not kill");
            Play(s, t, t + 0.1);
            return was - s.MonsterLife(0);
        }, "ShockwaveTotemPlayer")(scene with { Targets = [new Target(), new Target(205, 208, Life: 1000)] }, stats),
        // From the press that reloads, a bolt fired, until the clip is full.
        ["reload seconds"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("global_no_attribute_requirements", 1)) with { Weapon = PresetWorldPoe2.Items.Values.Where(i => i.Wieldable == 18 && i.Weapon?.ReloadMs > 0).OrderBy(i => i.DropLevel).ThenBy(i => i.Row).First().Id }, stats, "ArmourPiercingBoltsAmmoPlayer");
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            t = Pull(s, t);
            int loaded = s.LoadedBolts(skill);
            t = Pull(s, t);
            if (loaded == 0 || s.LoadedBolts(skill) != loaded - 1) throw new InvalidOperationException("the crossbow did not load and fire");
            double from = t;
            s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 205, 200), t);
            s.Handle(Release, t);
            for (t += 0.0005; s.LoadedBolts(skill) < loaded && t < from + 5; t += 0.0005) s.Tick(t);
            if (s.LoadedBolts(skill) < loaded) throw new InvalidOperationException("the crossbow did not load and fire");
            return t - from;
        },
        ["bolts left after a shot"] = (scene, stats) => Shoots(scene, stats, 2).Session.LoadedBolts(InstanceGemsPoe2.GemSkillId(0)),
        ["a bolt's hit"] = (scene, stats) =>
        {
            var (s, t) = Shoots(scene, stats, 1);
            Pull(s, t);
            return Lost(s) > 0 ? Lost(s) : throw new InvalidOperationException("no bolt hit");
        },
        ["melee reach after a shot"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(17), Targets = [new Target(205)] }, stats, "ExplosiveSpearPlayer");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Release, t + 0.1);
            Play(s, t + 0.1, t + 2);
            if (Lost(s) == 0) throw new InvalidOperationException("the spear never hit");
            return s.PlayerSkills.First(k => k.Id == Poe2StartingSkills.WeaponAttackId).Stats!.First(x => x.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value;
        },
        ["melee reach, unshot"] = (scene, stats) => Enter(scene with { Weapon = BaseOf(17) }, stats).Session.PlayerSkills.First(k => k.Id == Poe2StartingSkills.WeaponAttackId).Stats!.First(x => x.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value,
        ["a swing's hits in ten"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            int hits = 0;
            for (int k = 0; k < 10; k++) { double was = Lost(s); t = Swing(s, t); if (Lost(s) > was) hits++; }
            return hits;
        },
        // Bleeding as the first swing leaves it, and once a second one two seconds later has landed.
        ["the enemy's older bleeding"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = heavyMace.Value }, ("base_chance_to_inflict_bleeding_%", 100), ("base_bleeding_duration_+%", 1000)), stats);
            t = Swing(s, t);
            t = Play(s, t, t + 2);
            Swing(s, t);
            return s.MonsterBleedingAggravated(0) ? 1 : 0;
        },
        ["aggravated by a swing"] = (scene, stats) => Left(null, (s, _) => s.MonsterBleedingAggravated(0) ? 1 : 0, null, ("base_chance_to_inflict_bleeding_%", 100))(scene, stats),
        ["shock left once it is consumed"] = Still((s, t) =>
        {
            s.PutMonster(0, "shocked", t);
            Ask<IEnumerable<byte[]>>(s, "ReapplyShock", 0, 0.2, 5.0, t + 40).ToList();
            return s.MonsterShockFactor(0, t + 41) > 1 ? 1 : 0;
        }),
        ["a hot grenade's fire"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(18), Targets = [new Target(225)] }, stats, "ExplosiveGrenadePlayer");
            var bolt = PresetWorldPoe2.Gems.Triggered("RapidShotPlayer")!;
            if (scene.Name == "with Heat") for (int k = 0; k < 30; k++) WornStats.Call(s, "HeatUp", bolt, bolt.At(20)!.Combat, t);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 225, 200), t);
            s.Handle(Release, t + 0.1);
            // Its blast alone: the fire may leave an ignite after it.
            for (double end = t + 6; Lost(s) == 0 && t < end;) t = Play(s, t, t + 1 / 30.0);
            return Lost(s);
        },
        ["seconds of a curse on a pinned enemy"] = Still((s, t) =>
        {
            s.PutMonster(0, "cursed", t, 10);
            Ask<IEnumerable<byte[]>>(s, "HoldCurses", 0, 3.0, t).ToList();
            return s.MonsterCursedUntil(0, t) - t;
        }),
        ["thorns through armour"] = (scene, stats) => Hit(Thorny(scene, armour: 5000), stats, (s, _) => Lost(s, 1)),
        ["life leeched by Thorns"] = (scene, stats) => Hit(Thorny(scene, armour: 0), stats, (s, _) => s.LeechLeft.Life),
        ["thorns, bare"] = (scene, stats) => Hit(With(scene with { Foe = new Foe(10) }, ("base_maximum_life", 5000)), stats, (s, _) => Lost(s, 1)),
        ["average roll of 1000"] = Average(false), ["average roll of 1000 lightning"] = Average(true),
        ["freeze build-up of an attack"] = Left(null, (s, _) => s.MonsterBars(0).Freeze, null, ("attack_minimum_added_cold_damage", 100), ("attack_maximum_added_cold_damage", 100)),
        ["seconds of electrocution"] = Lasts("ShockGrenadePlayer", (s, t) => s.MonsterElectrocuted(0, t), 18, ("hit_damage_electrocute_multiplier_+%", 100_000_000)),
        ["accuracy of the enemy"] = (scene, stats) => Enter(scene with { Targets = [new Target(Evasion: 1)] }, stats) is var (s, t) ? s.MonsterAccuracy(0, t) : 0,
        ["times stunned by one hit"] = Stunned(1), ["times stunned by two hits"] = Stunned(2),
        ["life left by a deadly hit"] = (scene, stats) => Hit(scene with { Foe = new Foe(10_000_000) }, stats, (s, _) => s.PlayerLife, dies: true),
        ["shocked beside the target"] = (scene, stats) => Strike(With(scene with { Targets = [new Target(), new Target(205, 209)] }, ("attack_minimum_added_lightning_damage", 10_000_000), ("attack_maximum_added_lightning_damage", 10_000_000)),
            stats, null, after: 0.05) is var use && use.Session.MonsterShockFactor(1, use.At) > 1 ? 1 : 0,
        // The bench's foe hits for 1000 with the stat: what of it is on the player, and what the next hit takes besides.
        ["Corrupted Blood's life loss"] = (scene, stats) => { var (s, t) = Bled(scene, stats); int was = s.PlayerLife; double had = s.PlayerCorruptedBlood; t = NextHit(s, t); return was - s.PlayerLife - 1000; },
        ["Corrupted Blood gone in a second"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_life", 20_000)), stats); s.InflictPlayerBlood(5000); Play(s, t, t + 1); return 100 * (5000 - s.PlayerCorruptedBlood) / s.Sheet.MaximumLife; },
        ["Corrupted Blood after a life flask"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_life", 20_000)), stats); s.SetPools(life: 10_000); s.InflictPlayerBlood(5000); s.Handle(Drink(0), t); return s.PlayerCorruptedBlood; },
        ["armour broken off you"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_physical_damage_reduction_rating", 10_000)), stats); s.BreakPlayerArmour(1000, t); return s.PlayerArmourBroken(t); },
        ["ignited by your own ignite"] = (scene, stats) => Strike(With(scene, Ignites), stats, "FireballPlayer", after: 0.05) is var use ? use.Session.PlayerState("is_ignited", use.At) : 0,
        ["bleeding on you, life lost"] = (scene, stats) => { var (s, t) = Enter(With(Scenes["bleeding"], ("base_maximum_life", 20_000)), stats); int was = s.PlayerLife; Play(s, t, t + 1); return was - s.PlayerLife > 0 ? 1 : 0; },
        // An Onslaught of eight seconds.
        ["a buff's seconds"] = (scene, stats) => { var (s, t) = Enter(scene, stats); s.ApplyBuff(s.PlayerId, "onslaught", 8, t).ToList(); double from = t; while (s.HasPlayerBuff("onslaught", t)) t = Play(s, t, t + 0.05); return t - from; },
        ["Withered near you"] = (scene, stats) => Enter(scene, stats) is var (s, t) ? s.MonsterWithered(0, Play(s, t, t + 0.1)) : 0,
        ["Withered near you after nine seconds"] = (scene, stats) => Enter(scene, stats) is var (s, t) ? s.MonsterWithered(0, Play(s, t, t + 9)) : 0,
    };

    static (InstanceSessionPoe2 Session, double At) Bled(Scene scene, IReadOnlyDictionary<string, int>? stats)
    {
        var (s, t) = Enter(With(scene with { Foe = new Foe(1000, Stats: new Dictionary<string, int> { ["inflict_%_of_damage_as_corrupted_blood_on_hit"] = 100 }) }, ("base_maximum_life", 20_000), ("no_life_regeneration", 1)), stats);
        return (s, NextHit(s, t));
    }

    static double NextHit(InstanceSessionPoe2 s, double t)
    {
        int before = s.PlayerLife;
        for (double end = t + 60; t < end && s.PlayerLife == before;) t = Play(s, t, t + 1 / 30.0);
        return s.PlayerLife < before ? t : throw new InvalidOperationException("the foe never hit");
    }

    static Scene Thorny(Scene scene, int armour) => With(scene with { Foe = new Foe(10, Armour: armour) }, ("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 1000), ("base_maximum_life", 5000));

    // Read right after the foe's first hit.
    static double Hit(Scene scene, IReadOnlyDictionary<string, int>? stats, Func<InstanceSessionPoe2, double, double> read, bool dies = false, int hits = 1)
    {
        var (s, t) = Enter(scene, stats);
        for (double end = t + 60; t < end;)
        {
            int before = s.PlayerLife;
            t = Play(s, t, t + 1 / 30.0);
            if (s.PlayerLife < before && --hits == 0) return read(s, t);
        }
        return double.NaN;
    }

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Stunned(int hits) => (scene, stats) =>
        Hit(With(scene with { Foe = new Foe(6000) }, ("base_maximum_life", 14_000)), stats, (s, t) => s.PlayerState("number_of_times_stunned_recently", t), hits: hits);

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Average(bool lightning) => (scene, stats) =>
    {
        var (s, t) = Enter(scene, stats);
        return Math.Round(Enumerable.Range(0, 20_000).Average(_ => s.LuckyRoll(0, lightning, t)) / 20);     // in steps of 20: the mean moves by a few
    };
}
