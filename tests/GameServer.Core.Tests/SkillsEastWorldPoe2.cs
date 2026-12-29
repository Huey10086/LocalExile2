using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The fights of the SkillsEast tests: a level 90 character with one gem of the real tables at (200, 200), a good weapon
/// of the kind it takes, and still monsters. Damage is compared as a ratio over several seeds, so that a rule about how much
/// more a condition gives is what is tested, not the damage formula.</summary>
static class SkillsEastWorldPoe2
{
    public const int Many = 100_000_000;
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public static readonly byte[] Release = Convert.FromHexString("01AC00");

    public static bool Ready => PresetWorldPoe2.Ready;

    /// <summary>Whether the gem table has the crossbow bolts' own effects (written by gems.py since they were added).</summary>
    public static bool HasBolts => Has(PresetWorldPoe2.Gems.Triggered("RapidShotPlayer") is not null, "gems.json has no bolts of the crossbows: run scripts/re/poe2/gems.py");

    /// <summary>What a test needs of the game data. Without any data it does not run; with data from before the generator wrote it, it fails: a
    /// test that ends at once would count as passed.</summary>
    public static bool Has(bool there, string missing)
    {
        if (!Ready) return false;
        Assert.True(there, missing);
        return true;
    }

    public static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect && g.Kind is (Poe2Gems.SkillKind or Poe2Gems.SpiritKind));

    /// <summary>A stat of the gem's data at a level: the set's own at the level, else its constant.</summary>
    public static int Data(string effect, int level, int set, string stat)
    {
        var g = Gem(effect);
        return Stat(g, level, set, stat);
    }

    // A further set has the main set's stats but those it ignores, and its own beside them (GrantedEffectStatSets); one that neither has is a
    // mistake of the test.
    static int Stat(Poe2Gems.Gem g, int level, int set, string stat)
    {
        // The set's constant and its level's value are both its own.
        int? Own(int k)
        {
            bool grows = g.At(level)!.Combat!.Sets?.FirstOrDefault(s => s.Set == k)?.Stats.ContainsKey(stat) == true, constant = g.Effect.Sets![k].Stats.ContainsKey(stat);
            return !grows && !constant ? null : (grows ? g.At(level)!.Combat!.Sets!.First(s => s.Set == k).Stats[stat] : 0) + (constant ? g.Effect.Sets![k].Stats[stat] : 0);
        }
        int? main = set > 0 && !g.Effect.Sets![set].Ignores.Contains(stat) ? Own(0) : null, further = Own(set);
        Assert.True(main is not null || further is not null, $"{g.Effect.Id} set {set} has no {stat}");
        return (main ?? 0) + (further ?? 0);
    }

    /// <summary>A stat set's share of the weapon's damage at a level.</summary>
    public static double Share(string effect, int level, int set) => 1 + Gem(effect).At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;

    public static Poe2Monster Still(int x, int y, int life = Many, MonsterRarity rarity = MonsterRarity.Normal) =>
        new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(x, y, (uint)life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });

    /// <summary>A zombie that walks and strikes, with its level's values.</summary>
    public static Poe2Monster Attacker(int x, int y, int life = Many)
    {
        var z = PresetWorldPoe2.Minion("Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedDryUnarmed", 60);
        Assert.NotNull(z?.LevelStats);
        return z! with { Object = z.Object with { GridX = x, GridY = y, Life = (uint)life } };
    }

    internal static string Best(int wield) => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == wield && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique")
        && !t.Id.Contains("Test") && t.Weapon is not null && Item.CanSerialize(t.Components)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    public static uint Skill => InstanceGemsPoe2.GemSkillId(0);

    public static InstanceSessionPoe2 InFight(string effect, int level, int seed, params Poe2Monster[] monsters) => InFight([effect], level, seed, monsters);

    /// <summary>The seed of a fight whose every roll is the middle of its range: a hit deals its mean, and one fight says what many average.</summary>
    public const int MiddleDice = 0;
    /// <summary>The seeds of a fight whose every roll is the lowest or the highest of its range.</summary>
    public const int LowestDice = -1, HighestDice = -2;
    [ThreadStatic] static int _middleDice;
    static Random Dice(int seed)
    {
        if (seed is LowestDice or HighestDice) return new ItemWorldPoe2.Always(seed == LowestDice ? 0 : 0.9999);
        if (seed != MiddleDice) return new Random(seed);
        _middleDice++;
        return new ItemWorldPoe2.Always(0.5);
    }

    /// <summary>The fight with several gems, the first in slot 0 and so on (their skills: InstanceGemsPoe2.GemSkillId(slot)).</summary>
    public static InstanceSessionPoe2 InFight(string[] effects, int level, int seed, params Poe2Monster[] monsters) => Supported(effects, null, level, seed, monsters);

    /// <summary>The fight with a support (its effect id; several: "A+B") in the first gem's first socket.</summary>
    public static InstanceSessionPoe2 Supported(string[] effects, string? support, int level, int seed, params Poe2Monster[] monsters) =>
        Qualified(effects, support, 0, level, seed, monsters);

    /// <summary>The same with the first gem at a quality: its records are made with it, as for a saved gem.</summary>
    public static InstanceSessionPoe2 Qualified(string[] effects, string? support, int quality, int level, int seed, params Poe2Monster[] monsters)
    {
        var gem = Gem(effects[0]);
        if (Resisted is { } r) monsters = [.. monsters.Select(m => Resisting(m, r))];
        // A skill for every weapon goes with a spear here, and one that asks for a shield alone with a shield beside it.
        int[] hands = effects.Select(e => SkillsWestWorldPoe2.Hands(Gem(e))).FirstOrDefault(h => h.Length > 0) ?? [17];
        string shield = "";
        if (hands.Length == 1 && !PresetWorldPoe2.Items.Values.Any(t => t.Wieldable == hands[0] && t.Weapon is not null))
        {
            shield = " + " + PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == hands[0] && t.Id.Contains("/Four") && Item.CanSerialize(t.Components)).OrderBy(t => t.Row).First().Id;
            hands = [17];
        }
        int wield = hands[0];
        var @class = wield switch { 6 => CharacterClass.Ranger, 17 => CharacterClass.Huntress, 18 => CharacterClass.Mercenary, _ => CharacterClass.Monk };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, @class, [.. effects.Select((e, slot) => new SavedGem(Gem(e).Hash, level, slot)),
            .. quality == 0 ? Array.Empty<SavedGem>() : [new SavedGem(gem.Hash, quality, 0, Poe2Gems.QualitySocket)],
            .. (support?.Split('+') ?? []).Select((id, n) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id).Hash, 1, 0, n + 1))], monsters, Dice(seed));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.GroundEffectsEnabled = true;
        s.Arrange("wear", 0.01, string.Join(" + ", hands.Select(Best)) + shield);
        s.Arrange("mana", 0.01, "on");
        if (Resisted is not null) { s.BonusPlayerStats["critical_strike_chance_+%"] = -100; s.CombatRules = true; }
        return s;
    }

    /// <summary>While set, the fights' monsters resist 60 % of this element's damage, nothing is critical and the combat rules are on.</summary>
    [ThreadStatic] public static string? Resisted;

    static Poe2Monster Resisting(Poe2Monster m, string element) => m with
    {
        LevelStats = new(60, (int)m.Object.Life, 10, 10, Accuracy: 0, Evasion: 0, Armour: 0),
        Rolled = new(m.Object.Rarity, [], [], new Dictionary<string, int> { [$"base_{element}_damage_resistance_%"] = 60 }),
    };

    /// <summary>The part of a hit that is of an element, by what a resistance takes of it: the same fights against monsters that resist
    /// it and against monsters that resist chaos damage.</summary>
    public static double PartOf(string element, Func<int, double> hit, int seeds = 12)
    {
        double Sum(string resisted)
        {
            Resisted = resisted;
            try { return Enumerable.Range(1, seeds).Sum(hit); }
            finally { Resisted = null; }
        }
        double without = Sum("chaos");
        Assert.True(without > 0);
        return (1 - Sum(element) / without) / 0.6;
    }

    /// <summary>Each loss of life of a monster, by frame.</summary>
    public sealed record Loss(double At, int Monster, int Life);

    public static List<Loss> Use(InstanceSessionPoe2 s, double at, double until, int? target = null, int x = 10, int y = 0, int monsters = 0, Action<double>? each = null, uint? skill = null,
        Func<bool>? enough = null)
    {
        var lost = new List<Loss>();
        var lives = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
        uint id = s.NextAmmoUse(skill ?? Skill);   // a loaded crossbow shoots with the shot, not with the ammunition
        if (target is int t0) { var c = s.MonsterCell(t0, at); s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(t0), c.X, c.Y), at); }
        else s.Handle(PresetWorldPoe2.UseAt(id, x, y), at);
        s.Handle(Release, at + 0.02);
        for (double t = at + 0.02; t < until; t += 0.01)
        {
            s.Tick(t);
            each?.Invoke(t);
            for (int i = 0; i < monsters; i++)
                if ((int)s.MonsterLife(i) is var left && left != lives[i]) { lost.Add(new(t, i, lives[i] - left)); lives[i] = left; }
            if (enough?.Invoke() == true) break;
        }
        return lost;
    }

    public static object? Call(InstanceSessionPoe2 s, string name, params object?[] args)
    {
        var m = WornStats.OneOf(name, Hidden, args);
        object?[] all = [.. args, .. m.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)];
        object? made = m.Invoke(s, all);
        return made is IEnumerable<byte[]> sent ? sent.ToList() : made;
    }

    public static void Freeze(InstanceSessionPoe2 s, int i, double until) => Call(s, "SpellFreeze", i, until);
    public static void Parry(InstanceSessionPoe2 s, int i, double now, double seconds = 2) => Call(s, "ParryMonster", i, now, 0u, seconds);

    /// <summary>The skill's Combo as if so many strikes had just landed.</summary>
    public static void GiveCombo(InstanceSessionPoe2 s, uint skill, int count, double now) => ((Dictionary<uint, (int, double)>)Field(s, "_combo")!)[skill] = (count, now + 6);

    public static object? Field(InstanceSessionPoe2 s, string name) => typeof(InstanceSessionPoe2).GetField(name, Hidden)!.GetValue(s);

    /// <summary>The monster is shocked until then, with no more damage taken (so that ratios are the skill's own).</summary>
    public static void Shock(InstanceSessionPoe2 s, int i, double until)
    {
        object a = Call(s, "SpellAilmentOf", i)!;
        a.GetType().GetField("ShockUntil")!.SetValue(a, until);
    }

    public static double ShockUntil(InstanceSessionPoe2 s, int i)
    {
        object a = Call(s, "SpellAilmentOf", i)!;
        return (double)a.GetType().GetField("ShockUntil")!.GetValue(a)!;
    }

    public static void FullyBreakArmour(InstanceSessionPoe2 s, int i, double until) => ((Dictionary<int, double>)Field(s, "_armourFullyBrokenUntil")!)[i] = until;

    /// <summary>A stat of a crossbow bolt's own effect at a level, and its set's share of the weapon's damage.</summary>
    public static int BoltData(string bolt, int level, int set, string stat)
    {
        var g = PresetWorldPoe2.Gems.Triggered(bolt)!;
        return Stat(g, level, set, stat);
    }
    public static double BoltShare(string bolt, int level, int set) =>
        1 + PresetWorldPoe2.Gems.Triggered(bolt)!.At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;

    public static void SetLife(InstanceSessionPoe2 s, int i, int life) =>
        ((int[])typeof(InstanceSessionPoe2).GetField("_monsterLife", Hidden)!.GetValue(s)!)[i] = life;

    /// <summary>The best buckler put in the off hand, beside the weapon.</summary>
    public static void WearBuckler(InstanceSessionPoe2 s)
    {
        var type = PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Buckler" && !t.Id.Contains("Unique") && Item.CanSerialize(t.Components))
            .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();
        Assert.True(SceneSetup.PutOn(s, Poe2Items.Create(type), type, Poe2Equipment.OffRow(0), []));
        SceneSetup.Dressed(s, []);
    }

    /// <summary>The off hand's own skill (Parry with a buckler) used at a cell and held.</summary>
    public static void Raise(InstanceSessionPoe2 s, int x, int y, double now) =>
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, x - 200, y - 200), now);

    /// <summary>The mean of a fight's number: that of the one fight with middle dice, or over 40 seeds where the fight makes its world with dice of its own.</summary>
    public static double Mean(Func<int, double> fight)
    {
        int before = _middleDice;
        double mean = fight(MiddleDice);
        return _middleDice > before ? mean : Mean(fight, 40);
    }

    /// <summary>The mean of a fight's number over several seeds. The fights are played side by side: each makes a world of its own.</summary>
    public static double Mean(Func<int, double> fight, int seeds)
    {
        var numbers = new double[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k => numbers[k] = fight(k + 1));
        return numbers.Average();
    }

    /// <summary>The hit of one small grenade of Cluster Grenade: the enemy stands where a single one reaches it, put there after the
    /// grenade's own burst. A throw without such a place is thrown again.</summary>
    public static int SmallGrenadeHit(int level, int seed)
    {
        double reach = InstanceSessionPoe2.AreaCells(Data("ClusterGrenadePlayer", level, 1, "active_skill_base_area_of_effect_radius"));
        for (int again = 0; again < 20; again++)
        {
            var s = InFight("ClusterGrenadePlayer", level, seed + 1000 * again, Still(390, 390));
            s.DebuffRandom = new(seed + 1000 * again);
            double thrown = 0;
            Use(s, 1, 4.5, x: 30, each: t => { if (thrown == 0 && s.SmallGrenades.Count > 0) thrown = t; });
            var lie = s.SmallGrenades;
            double From((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            var places = from x in Enumerable.Range(185, 91) from y in Enumerable.Range(155, 91) let c = (x, y)
                         where lie.Count(g => From(g, c) < reach - 2) == 1 && lie.Count(g => From(g, c) < reach + 8) == 1 select c;
            if (!places.Any()) continue;
            Call(s, "PlaceMonster", 0, places.First(), 4.5);
            int life = (int)s.MonsterLife(0);
            for (double t = 4.5; t < thrown + 3.5; t += 0.01) s.Tick(t);
            return life - (int)s.MonsterLife(0);
        }
        throw new InvalidOperationException("no throw with a place that one small grenade reaches");
    }

    /// <summary>Hits that can be weighed: none is critical, and a still monster has no evasion.</summary>
    public static InstanceSessionPoe2 Weighed(InstanceSessionPoe2 s)
    {
        s.CombatRules = true;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    /// <summary>Every monster's elemental ailment threshold is this, whatever its life.</summary>
    public static void AilmentThreshold(InstanceSessionPoe2 s, double threshold) =>
        s.HitTypes = new([.. Enumerable.Repeat((0, (int)threshold), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>());

    /// <summary>The monster takes 50 % more of this type of damage, and only of it (its resistance is 50 lower, from 0).</summary>
    public static void Lower(InstanceSessionPoe2 s, int i, Poe2DamageType type) =>
        ((Dictionary<(int, Poe2DamageType, bool), (double, double)>)Field(s, "_exposed")!)[(i, type, false)] = (50, 999);

    public static int WeaponMs(string effect) => PresetWorldPoe2.Items[Best(Gem(effect).Weapons is { Count: > 0 } of ? of[0] : 17)].Weapon!.AttackMs;

    /// <summary>The middle of the damage of the weapon that a fight with this gem wears.</summary>
    public static double WeaponDamage(string effect)
    {
        var w = PresetWorldPoe2.Items[Best(Gem(effect).Weapons is { Count: > 0 } of ? of[0] : 17)].Weapon!;
        return (w.MinimumDamage + w.MaximumDamage) / 2.0;
    }

    public static void DealsItsShare(string effect, int set, Func<int, int, double> fight)
    {
        double ratio = Share(effect, 20, set) / Share(effect, 1, set);
        Assert.InRange(Mean(k => fight(20, k)) / Mean(k => fight(1, k)), ratio * 0.92, ratio * 1.08);
    }
}
