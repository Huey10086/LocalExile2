using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// A bench for one stat of the player: the same character in the same seeded situation with the stat and without it, and what
/// can be measured of both (<see cref="Probes"/>). A stat reaches the player as a passive node's (a made node 65000, so the sheet,
/// the skill records and the stat bag all get it as they get a real node's), or as real nodes by their graph ids. The situation is a
/// <see cref="Scene"/>: the weapon, base stats that give the increases something to raise, and what is done before the measuring.
/// </summary>
static partial class PlayerStatBenchPoe2
{
    public const ushort MadeNode = 65000;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    /// <summary>A monster that stands still. Without <paramref name="Real"/> it has no defences, so a hit's damage is what the player deals.</summary>
    public sealed record Target(int X = 205, int Y = 200, int Life = 100_000_000, MonsterRarity Rarity = MonsterRarity.Normal, bool Real = false, int Level = 60, int Armour = 0, int Evasion = 0, int Resist = 0, string Variety = Zombie);
    // Varieties by their category (monster-tags.json): Undead, Demon, Beast, Construct.
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", Demon = "Metadata/Monsters/SnakeFlowerMan/BloomSerpentEmerge1", Beast = "Metadata/Monsters/BrambleHulk/BrambleHulk1", Construct = "Metadata/Monsters/CarnivorousPlantEater/OldForest/CarnivorousPlantEaterOldForest_";

    /// <param name="Stats">Stats both runs have.</param>
    /// <param name="Before">Done once after entering (at 0.1 s), before the measuring: gives the time to measure at.</param>
    /// <param name="Nodes">Nodes of the tree the character has.</param>
    /// <param name="Foe">A monster beside the player that hits it once a swing.</param>
    public sealed record Scene(string Name, IReadOnlyDictionary<string, int>? Stats = null, string? Weapon = null, string? OffHand = null,
        CharacterClass Class = CharacterClass.Warrior, IReadOnlyList<Target>? Targets = null, Func<InstanceSessionPoe2, double, double>? Before = null, Foe? Foe = null, bool FullLife = false, bool Grounds = true, string? Also = null, string? Inner = null, IReadOnlyCollection<ushort>? Nodes = null, double? Roll = null, double? CriticalRoll = null, string? Charm = null, int Foes = 1, IReadOnlyList<string>? Supports = null, int GemLevel = 20, IReadOnlyList<int>? Colours = null, bool Whole = false);     // Whole: the rolls of whole numbers too, damage among them

    /// <summary>A monster at (195, 200) whose attack takes <paramref name="SwingMs"/> and lands after half of it, with these damage types and ailment stats.</summary>
    public sealed record Foe(int Damage, Poe2DamageType Type = Poe2DamageType.Physical, IReadOnlyDictionary<string, int>? Stats = null, int SwingMs = 2000, int Armour = 0, int Critical = 0, int Accuracy = 0);
    const string Brute = "Metadata/Monsters/Test/Brute";
    static Poe2Monster MadeFoe(Foe f, int x = 195, int y = 200) => new(Brute, 1736, 2, new MonsterObjectPoe2(x, y, 100_000_000, MonsterObjectPoe2.BaseComponents),
        new Poe2Monsters.Variety(Brute, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: f.SwingMs, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40),
        null, new Poe2Monsters.Attack(f.Damage, f.Damage, f.SwingMs, 7, 21391, 26777)) { LevelStats = f.Armour > 0 ? new(60, 1000, 0, 0, 10_000, 0, f.Armour) : f.Accuracy > 0 ? new(2, 20, 10, 10, f.Accuracy, 0, 0) : null };

    public static readonly Scene Plain = new("plain");

    // Middle damage, and one roll for every chance.
    sealed class Fixed(double roll) : SteadyRandom
    {
        public override double NextDouble() => roll;
        public override int Next(int a, int b) => a + (b - 1 - a) / 2;
        public override int Next(int b) => b / 2;
    }

    // A roll of whole numbers too.
    sealed class Rolls(double roll) : SteadyRandom
    {
        public override double NextDouble() => roll;
        public override int Next(int a, int b) => a + (int)(roll * (b - a));
        public override int Next(int b) => (int)(roll * b);
    }

    // The chance, in percent, of what a hit leaves on the target: the highest roll that still brings it, to a ten-millionth of a percent.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Chance(string? gem, Func<InstanceSessionPoe2, double, bool> there, params (string, int)[] more) => (scene, stats) =>
    {
        double low = 0, high = 1;
        for (int k = 0; k < 30; k++)
            if (Left(gem, (s, t) => there(s, t) ? 1 : 0, gem == "LightningArrowPlayer" ? Bow : null, more)(scene with { Roll = (low + high) / 2 }, stats) > 0) low = (low + high) / 2; else high = (low + high) / 2;
        return low * 100;
    };

    // The strongest bases ask for more attributes than the character has, and would give it nothing.
    static readonly Dictionary<string, int> NoArmour = new() { ["physical_damage_reduction_rating_+%"] = -100 }, Deflects = new() { ["physical_damage_reduction_rating_+%"] = -100, ["additional_deflection_rating"] = 10_000_000 },
        Armoured = new() { ["base_physical_damage_reduction_rating"] = 5000 };
    static readonly Dictionary<string, int> AnyWearer = new() { ["global_no_attribute_requirements"] = 1 };

    // The highest base of a body armour that has this defence alone.
    static string BodyOf(string letters) => PresetWorldPoe2.Items.Values
        .Where(t => t.ClassName == "Body Armour" && t.DropLevel > 0 && System.Text.RegularExpressions.Regex.IsMatch(t.Id, "Body" + letters + "[0-9]+$") && Item.CanSerialize(t.Components))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static readonly Lazy<Dictionary<string, uint>> Keys = new(() =>
    {
        // Those no passive of the tree has (PlayerStateStatsPoe2Tests).
        var keys = new Dictionary<string, uint>(StringComparer.Ordinal) 
            { ["current_removable_power_charges"] = 0x1f03u, ["cannot_shapeshift"] = 0x5d30u, ["in_stealth"] = 0x6d72u };
        for (int id = Poe2Passives.FirstGraphId; id < ushort.MaxValue; id++)
            foreach (var (stat, key, _) in PresetWorldPoe2.Passives.Find((ushort)id)?.Stats ?? []) keys.TryAdd(stat, key);
        return keys;
    });

    // The game's stun and ailment thresholds by level.
    static readonly Lazy<(int, int)[]> Thresholds = new(() =>
    {
        var real = Poe2HitTypes.Load(Path.Combine(PresetWorldPoe2.Folder, Poe2HitTypes.DefaultPath));
        return [.. Enumerable.Range(1, 100).Select(l => (real.PoiseThreshold(l), real.AilmentThreshold(l)))];
    });

    internal static readonly Lazy<Poe2MonsterTags> Tags = new(() => Poe2MonsterTags.Load(PresetWorldPoe2.Table("monster-tags.json")));

    internal static Poe2Passives NodesWith(IReadOnlyDictionary<string, int> stats, IReadOnlyCollection<ushort> real)
    {
        var nodes = real.ToDictionary(id => id, id => PresetWorldPoe2.Passives.Find(id) ?? throw new ArgumentException($"no node {id}"));
        nodes[MadeNode] = new(MadeNode, "bench", "Bench", [.. stats.Select(s => (s.Key, Keys.Value.GetValueOrDefault(s.Key), s.Value))]);
        return new(nodes);
    }

    // Where the spikes of a Bone Cage of the player's come out of the ground.
    static readonly Target[] OnTheCage = [new(X: 217)];

    // Bone Cage used until its spike has pinned the first target.
    static double Pins(InstanceSessionPoe2 s, double t)
    {
        for (int n = 0; n < 5; n++)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 217, 200), t);
            t = Play(s, t, t + 0.1);
            s.Handle(Release, t);
            for (double end = t + 2; t < end; t = Play(s, t, t + 0.05)) if (s.MonsterPinned(0, t)) return t;
        }
        throw new InvalidOperationException($"not pinned, build-up {s.MonsterPinShare(0)}");
    }

    // A dodge roll east held into a sprint.
    static double Sprints(InstanceSessionPoe2 s, double t)
    {
        s.Handle(WalkEast, t);
        s.Handle(Convert.FromHexString("01A500" + Poe2StartingSkills.DodgeRollId.ToString("X8") + "0400FF00" + 30.ToString("X8") + 0.ToString("X8")), t + 0.05);
        for (double end = t + 3; t < end; t = Play(s, t, t + 1 / 30.0)) if (s.Sprinting) return t;
        throw new InvalidOperationException("no sprint");
    }

    // Hits of the foe until one has stunned the player.
    static double Stunned(InstanceSessionPoe2 s, double t)
    {
        for (double end = t + 60; t < end; t = Play(s, t, t + 0.05))
            if (s.PlayerState("have_been_stunned_recently", t) != 0) return t;
        throw new InvalidOperationException("never stunned");
    }

    // The gem in slot 1 held for a while.
    static double Channels(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), t);
        return Play(s, t, t + 0.6);
    }

    // The most life or mana that comes back at one moment while the foe hits.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> OnBlock(Func<InstanceSessionPoe2, int> pool) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { OffHand = BaseOf("TowerShield"), Foe = new Foe(100, SwingMs: 1000) }, ("base_block_%_damage_taken", 0), ("additional_block_%", 75), ("base_maximum_life", 20_000), ("base_maximum_mana", 20_000)), stats);
        s.SetPools(life: s.Sheet.MaximumLife / 2, mana: s.Sheet.MaximumMana / 2);
        t = Play(s, t, t + 0.1);      // the recovery counts from its first tick
        int most = 0;
        for (double end = t + 20; t < end;) { int was = pool(s); t = Play(s, t, t + 1 / 30.0); most = Math.Max(most, pool(s) - was); }
        return most;
    };

    // Read when the first target stands on the jagged ground of a slam that took an endurance charge.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> OnJagged(Func<InstanceSessionPoe2, double, double> read) => (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("LeapSlamPlayer").Weapons![0]), Also = "LeapSlamPlayer", Inner = "SupportJaggedGroundPlayer" }, stats);
        s.GainCharges(ChargeTypePoe2.Endurance, 1, t);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), t);
        t = Play(s, t, t + 0.1);
        s.Handle(Release, t);
        for (double end = t + 5; t < end; t = Play(s, t, t + 0.05)) if (s.MonsterOnJagged(0, t) < 1) return read(s, t);
        return double.NaN;
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> AfterDrink(int slot, string state) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene, ("base_maximum_life", 20_000)), stats);
        if (s.PlayerState(state, t) == 0) return double.NaN;
        s.SetPools(life: s.Sheet.MaximumLife / 2, mana: 1);
        s.Handle(Drink(slot), t);
        return s.PlayerState(state, t) != 0 ? 100 : 0;
    };

    // What the globes of one life remnant give.
    static double LifeOfRemnant(Scene scene, IReadOnlyDictionary<string, int>? stats)
    {
        var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace), Also = "LifeRemnantsPlayer", Before = Calls }, ("base_maximum_life", 20_000)), stats);
        double was = s.PlayerLife;
        WornStats.Call(s, "LeaveLifeRemnant", 0, t);
        Play(s, t, t + 0.2);
        return s.PlayerLife - was;
    }

    // The least time between two blows of one of what a gem calls: of a group's blows two may fall close together.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Between(string gem, int? wieldable) => (scene, stats) =>
    {
        var (s, t) = Enter(wieldable is int w ? scene with { Weapon = BaseOf(w) } : scene, stats, gem);
        UseGem(s, t);
        t = Play(s, t, t + 2);
        object one = WornStats.Call(s, "FindMinion", s.MinionIds[0])!;
        var blow = one.GetType().GetField("Hit")!;
        double least = double.PositiveInfinity;
        double? last = null;
        for (double end = t + 12; t < end;)
        {
            t = Play(s, t, t + 0.01);
            if (blow.GetValue(one) is not double at || at == last) continue;
            if (last is { } before) least = Math.Min(least, at - before);
            last = at;
        }
        return least;
    };

    // A foe's blow on a raised buckler, up to the moment the foe is Parried.
    static (InstanceSessionPoe2 Session, double At, int Foe) Parried(Scene scene, IReadOnlyDictionary<string, int>? stats)
    {
        var (s, t) = Enter(With(scene with { OffHand = BaseOf("Buckler"), Foe = new(100, SwingMs: 1000), Roll = 0.5 }, ("base_maximum_life", 20_000)), stats);
        return (s, Parry(s, t), 1);
    }

    static double Parry(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, -5, 0), t);
        for (double end = t + 12; t < end; t = Play(s, t, t + 0.01)) if (s.MonsterParried(1, t)) return t;
        throw new InvalidOperationException("nothing parried");
    }

    // Leap Slam with Fist of War, whose Ancestral Boost its first use has.
    static (InstanceSessionPoe2 Session, double At) Boosted(Scene scene, IReadOnlyDictionary<string, int>? stats) =>
        Enter(With(scene with { Weapon = BaseOf(GemOf("LeapSlamPlayer").Weapons![0]), Also = "LeapSlamPlayer", Inner = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Fist of War I").Effect.Id, Roll = 0.5 },
            ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)), stats);

    const string Thaws = "utility_charm_freeze_immunity", Cools = "utility_charm_fire_resistance";
    static Poe2Items.ItemType CharmWith(string buff) => PresetWorldPoe2.Items.Values.Where(t => t.Flask?.Buffs?.Any(b => b.Id == buff) == true).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
    static int CharmCharges(InstanceSessionPoe2 s) => s.Flasks.First(f => f.X == 2).Item.Charges;
    static double Thaw(InstanceSessionPoe2 s, double t) { s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, t); return Play(s, t, t + 0.1); }

    // War Banner's reservation on.
    internal static (InstanceSessionPoe2 Session, double At) Bannered(Scene scene, IReadOnlyDictionary<string, int>? stats) =>
        Enter(scene with { Weapon = BaseOf(Mace), Also = "WarBannerReservationPlayer", Before = Calls }, stats);

    // The banner put down once its Glory is there, and when.
    static (double At, ((int X, int Y) Cell, double Radius, double Until) Banner) Planted(Scene scene, IReadOnlyDictionary<string, int>? stats)
    {
        var (s, t) = Bannered(scene, stats);
        for (int k = 0; k < 200; k++) { t = Play(s, t, t + 0.51); WornStats.Call(s, "GainGlory", 0, t); }
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), t);
        for (double end = t + 3; t < end; t = Play(s, t, t + 1 / 30.0)) if (s.WarBanner is { } b) return (t, b);
        throw new InvalidOperationException($"no banner, glory {s.Glory}");
    }

    // From the landing of a mark to its end.
    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> MarkLasts = (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(Bow) }, stats, "FreezingMarkPlayer");
        UseGem(s, t);
        for (double end = t + 5; t < end && s.MonsterDebuffs(0, t).Count == 0;) t = Play(s, t, t + 1 / 30.0);
        double from = t;
        while (s.MonsterDebuffs(0, t).Count > 0 && t < from + 90) t = Play(s, t, t + 1 / 30.0);
        return t > from ? t - from : double.NaN;
    };

    // What an animal form is taken with.
    static string Talisman => BaseOf(GemOf("BearMaulPlayer").Weapons![0]);

    public static string BaseOf(int wieldable) => PresetWorldPoe2.Items.Values
        .Where(t => t.Wieldable == wieldable && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique") && !t.Id.Contains("Test") && Item.CanSerialize(t.Components))
        .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    public static string BaseOf(string className) => PresetWorldPoe2.Items.Values
        .Where(t => t.ClassName == className && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique") && !t.Id.Contains("Test") && Item.CanSerialize(t.Components))
        .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    // The class's base of the highest level: a totem's damage is its share of the weapon's.
    static string StrongestOf(int wieldable) => PresetWorldPoe2.Items.Values
        .Where(t => t.Wieldable == wieldable && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique") && !t.Id.Contains("Test") && Item.CanSerialize(t.Components))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    // `body`: with the zombie's own size, which a crossbow's shot (CollisionRadius 0) needs. The other scenes stay without: at 5 cells
    // the body would stand in the player's, where the client lets it make no step.
    // `body`: what a bow, a spear or a crossbow shoots at from near needs its size to be struck (Poe2Projectiles.StartTouches).
    static Poe2Monster Made(Target t, bool body)
    {
        const string zombie = Zombie;
        var plain = new Poe2Monster(t.Variety, 1736, (byte)t.Level, new MonsterObjectPoe2(t.X, t.Y, (uint)t.Life, MonsterObjectPoe2.BaseComponents) { Rarity = t.Rarity })
        { Variety = body ? ItemWorldPoe2.ZombieBody : null, LevelStats = t.Armour > 0 || t.Evasion > 0 ? new((byte)t.Level, 1000, 0, 0, 1000, t.Evasion, t.Armour) : null,
            Rolled = t.Resist == 0 ? null : new(t.Rarity, [], [], new Dictionary<string, int> { ["base_resist_all_elements_%"] = t.Resist }) };
        return t.Real && PresetWorldPoe2.Minion(zombie, (byte)t.Level) is { } real
            ? real with { Object = real.Object with { GridX = t.X, GridY = t.Y, Life = (uint)t.Life, Rarity = t.Rarity } } : plain;
    }

    /// <summary>A level 90 character in the scene at (200, 200) with these stats beside the scene's, and these nodes.</summary>
    public static InstanceSessionPoe2 World(Scene scene, IReadOnlyDictionary<string, int>? stats = null, string? gem = null, IReadOnlyCollection<ushort>? nodes = null) =>
        Enter(scene, stats, gem, nodes).Session;

    /// <summary><see cref="World"/> and the time at which its scene is set.</summary>
    public static (InstanceSessionPoe2 Session, double At) Enter(Scene scene, IReadOnlyDictionary<string, int>? stats = null, string? gem = null, IReadOnlyCollection<ushort>? nodes = null)
    {
        nodes ??= scene.Nodes;
        var sum = new Dictionary<string, int>(scene.Stats ?? new Dictionary<string, int>(), StringComparer.Ordinal);
        foreach (var (id, v) in stats ?? new Dictionary<string, int>()) sum[id] = sum.GetValueOrDefault(id) + v;
        // A gem's attribute requirement is asked at each use (GemUnusable), and a bench character has only its class's attributes. The
        // game's own stat frees its skills, so that no attribute, which would count for more than the gem, is added.
        if ((gem ?? scene.Also) is not null) sum.TryAdd("global_skill_gems_no_attribute_requirements", 1);
        var table = NodesWith(sum, nodes ?? []);
        var row = Poe2Classes.Of(scene.Class);
        var passives = new[] { (int)MadeNode }.Concat((nodes ?? []).Select(n => (int)n)).ToList();
        var starts = Enumerable.Range(0, 100).Select(l => (uint)(l * 1000)).ToList();
        IReadOnlyList<SavedGem> gems = 
        [
            .. gem is null ? Array.Empty<SavedGem>() : [new SavedGem(GemOf(gem).Hash, scene.GemLevel, 0)], .. scene.Also is { } also ? [new SavedGem(GemOf(also).Hash, 20, 1)] : Array.Empty<SavedGem>(),
            .. (scene.Supports ?? []).Select((n, k) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name == n).Hash, 1, 0, k)),
            .. ColouredSupports(scene.Colours ?? []), .. scene.Inner is { } inner ? [new SavedGem(GemOf(inner).Hash, 1, 1, 0)] : Array.Empty<SavedGem>(),
        ];
        var sheet = Poe2CharacterStats.For(row, 90, table.ModifiersOf(passives));
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: starts[89],
            Skills: [.. Poe2StartingSkills.For(row, null), .. InstanceGemsPoe2.Skills(PresetWorldPoe2.Gems, Poe2SavedGems.ToRows(PresetWorldPoe2.Gems, gems, out _),
                InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, null)))]);
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: [.. (scene.Targets ?? [new Target()]).Select(t => Made(t, scene.Weapon is { } held && (held == BaseOf(18) || held == BaseOf(6) || held == BaseOf(17)))), .. scene.Foe is { } foe ? Enumerable.Range(0, scene.Foes).Select(k => scene.Foes == 1 ? MadeFoe(foe) : MadeFoe(foe, 200 + (k % 5 - 2) * 9, 214 + k / 5 * 9)) : []], random: scene.Roll is { } roll ? scene.Whole ? new Rolls(roll) : new Fixed(roll) : new Random(1),
            levelStarts: starts, itemTypes: PresetWorldPoe2.Items, passives: passives, passiveNodes: table, savedGems: gems, gemTable: PresetWorldPoe2.Gems, mods: PresetWorldPoe2.Mods,
            startingFlasks: true, items: scene.Charm is { } charm ? [new SavedItem(12, 0, 0, PresetWorldPoe2.Items.Values.Where(i => i.ClassName == "LifeFlask" && i.DropLevel > 0).OrderBy(i => i.DropLevel).ThenBy(i => i.Row).First().Hash, 1), new SavedItem(12, 2, 0, CharmWith(charm).Hash, 1)] : null)
        {
            MonsterTags = Tags.Value, Buffs = PresetWorldPoe2.BuffRows, MinionOf = PresetWorldPoe2.Minion, AilmentRandom = scene.Roll is { } ails ? new Rolls(ails) : new Random(1), ChargeRandom = new Random(1), MaimRandom = scene.Roll is { } maims ? new Rolls(maims) : new Random(1), StunRandom = new Random(1),
            CombatRandom = scene.CriticalRoll is { } critical ? scene.Whole ? new Rolls(critical) : new Fixed(critical) : new Random(1), CombatRules = true, PlayerAilments = true, RollStats = true, BonusSpirit = 1000, StunMessages = true, StunBar = true, GroundEffectsEnabled = scene.Grounds,
        };
        session.HitTypes = new(Thresholds.Value, scene.Foe is not { } hits ? new Dictionary<string, Poe2HitTypes.VarietyHits>() : new()
            { [Brute] = new(new Poe2HitTypes.Hit("bench", new Dictionary<Poe2DamageType, int> { [hits.Type] = 100 }, (hits.Stats ?? new Dictionary<string, int>()).ToDictionary()) { Attack = true }, null, Critical: hits.Critical) });
        session.SetUpPassiveRules(PresetWorldPoe2.TreeRows, true, true, true);
        session.Handle(AreaGenerated, 0);
        if ((scene.OffHand is { } off ? (scene.Weapon ?? BaseOf(5)) + " + " + off : scene.Weapon) is { } wear && session.Arrange("wear", 0.01, wear).Result is { Ok: false } refused)
            throw new InvalidOperationException(refused.Text);
        session.Arrange("mana", 0.01, "on");
        if (scene.Charm is not null) session.CharmTriggers = true;
        if (_everyRoll is { } every) SetRolls(session, every);
        return (session, scene.Before?.Invoke(session, 0.1) ?? 0.1);
    }

    public static Poe2Gems.Gem GemOf(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);

    /// <summary>What one use of a skill did to the first target.</summary>
    /// <param name="Hit">The life its first hit took.</param>
    /// <param name="Seconds">The time of the player's action.</param>
    public sealed record Use(double Hit, double Seconds, InstanceSessionPoe2 Session, double At);

    /// <summary>One use at the first target, played until its first hit has landed (at most four seconds). Null gem: the weapon's own attack.</summary>
    public static Use Strike(Scene scene, IReadOnlyDictionary<string, int>? stats, string? gem, double after = 0, IReadOnlyCollection<ushort>? nodes = null)
    {
        var (s, at) = Enter(scene, stats, gem, nodes);
        double t = at + 0.1, start = t, seconds = double.NaN;
        s.Tick(t);
        uint skill = gem is null ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(0);
        int life = s.MonsterLife(0);
        var c = s.MonsterCell(0, t);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), c.X, c.Y), t);
        if (s.LastPlayerAction is { } a && a.SkillId == skill) seconds = a.Seconds;
        bool released = false;
        double? landed = null;
        double hit = 0;
        for (double end = t + 4; t < end; t += 1 / 30.0)
        {
            if (!released && t > start + 0.1) { s.Handle(Release, t); released = true; }
            s.Tick(t);
            if (landed is null && s.MonsterLife(0) < life) (landed, hit) = (t, life - s.MonsterLife(0));
            if (landed is { } l && t >= l + after) break;
        }
        return new(hit, seconds, s, t);
    }

    // ---- The scenes: each brings its condition about by what happens in play ------------------------------------------------

    static readonly byte[] WalkEast = Convert.FromHexString("00630080B400000000");
    static byte[] Drink(int slot) => Convert.FromHexString("008C00" + slot.ToString("X8"));
    static Target[] Around(int count) => [.. Enumerable.Range(0, count).Select(k => new Target(200 + (int)Math.Round(20 * Math.Cos(k * Math.Tau / count)), 200 + (int)Math.Round(20 * Math.Sin(k * Math.Tau / count))))];
    static Func<InstanceSessionPoe2, double, double> Consume(ChargeTypePoe2 type) => (s, t) =>
    {
        s.GainCharges(type, 1, t);
        _ = s.ConsumeCharges(type, 1, t, out int taken).ToList();
        return taken == 1 ? t + 0.1 : throw new InvalidOperationException("no charge was consumed");
    };
    static Scene Lasting(string name, Scene s, params (string, int)[] more) => With(s with { Name = name }, [("base_maximum_life", 20_000), .. more]);
    static Scene Hurt(string name, int damage, Poe2DamageType type, params string[] stats) =>
        new(name, Foe: new(damage, type, stats.ToDictionary(s => s, _ => 100_000)), Before: (s, t) =>
        {
            int before = s.PlayerLife + s.PlayerEnergyShield;
            for (double end = t + 90; t < end; )
                if (s.PlayerLife + s.PlayerEnergyShield < before) return Play(s, t, t + 0.05);
                else t = Play(s, t, t + 1 / 30.0);
            throw new InvalidOperationException("the foe never hit");
        });
    static Func<InstanceSessionPoe2, double, double> Killing(int after) => (s, t) =>
    {
        for (int swings = 0; swings < 8 && s.MonsterLife(0) > 0; swings++) t = Swing(s, t);   // one may miss
        return s.MonsterLife(0) == 0 ? Play(s, t, t + after) : throw new InvalidOperationException("the target lives");
    };

    /// <summary>The scenes by name. "plain": the player stands at full life, mana and energy shield, nothing has happened.</summary>
    public static readonly IReadOnlyDictionary<string, Scene> Scenes = new Scene[]
    {
        Plain,
        new("moving", Before: (s, t) => { s.Handle(WalkEast, t); return t + 0.2; }),
        new("two enemies near", Targets: Around(2)),
        new("a unique target", Targets: [new Target(Rarity: MonsterRarity.Unique)]), new("a rare target", Targets: [new Target(Rarity: MonsterRarity.Rare)]),
        new("a magic target", Targets: [new Target(Rarity: MonsterRarity.Magic)]),
        new("two rare targets", Targets: [new Target(Rarity: MonsterRarity.Rare), new Target(190, 200, Rarity: MonsterRarity.Rare)]),
        new("a target resisting 40", Targets: [new Target(Resist: 40)]), new("a target resisting -40", Targets: [new Target(Resist: -40)]),
        new("a target resisting 40, never critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = -2_000_000 }, Targets: [new Target(Resist: 40)]),
        new("power charge consumed, sheet made", Before: (s, t) => Play(s, t, Consume(ChargeTypePoe2.Power)(s, t))),
        new("power charge consumed five seconds ago", Before: (s, t) => Play(s, t, Consume(ChargeTypePoe2.Power)(s, t) + 5)),
        new("with a hundred Runic Ward", new Dictionary<string, int> { ["base_maximum_ward"] = 100 }),
        new("a moment later", Before: (s, t) => Play(s, t, t + 0.2)),
        new("Arcane Surge, a fifth of the mana", new Dictionary<string, int> { ["base_should_have_arcane_surge_from_stat"] = 1 }, Before: (s, t) =>
        {
            s.SetPools(mana: s.Sheet.MaximumMana * 21 / 100);
            return Play(s, t, t + 0.1);
        }),
        new("with War Banner", Weapon: BaseOf(5), Also: "WarBannerReservationPlayer", Before: Calls),
        new("with Reaper's Invocation", Weapon: BaseOf(5), Also: "MetaReapersInvocationPlayer", Before: Calls, Targets: [new Target(Life: 1, Rarity: MonsterRarity.Rare)]),
        new("five enemies near", Targets: Around(5)), new("four enemies near", Targets: Around(4)),
        new("low life", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife * 35 / 100); return t; }), new("very low life", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 5); return t; }),
        new("above low life", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife * 36 / 100); return t; }),
        new("low mana", Before: (s, t) => { s.SetPools(mana: s.Sheet.MaximumMana * 20 / 100); return t; }),
        new("no energy shield", Before: (s, t) => { s.SetPools(shield: 0, lostAt: t); return t; }),
        Hurt("just hit", 10, Poe2DamageType.Physical),
        new("hit five seconds ago", Before: (s, t) => { s.WasHit(t); return Play(s, t, t + 5); }),
        Hurt("bleeding", 2000, Poe2DamageType.Physical, "attacks_inflict_bleeding_on_hit"),
        Hurt("ignited", 1000, Poe2DamageType.Fire, "ignite_chance_+%"), Hurt("shocked", 1000, Poe2DamageType.Lightning, "shock_chance_+%"),
        Hurt("frozen", 5000, Poe2DamageType.Cold, "active_skill_hit_damage_freeze_multiplier_+%_final"), Hurt("poisoned", 1000, Poe2DamageType.Chaos, "global_poison_on_hit"),
        new("life flask used", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife - 1); s.Handle(Drink(0), t); return Play(s, t, t + 0.1); }),
        new("life flask used nine seconds ago", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife - 1); s.Handle(Drink(0), t); return Play(s, t, t + 9); }),
        new("mana flask used", Before: (s, t) => { s.SetPools(mana: s.Sheet.MaximumMana - 1); s.Handle(Drink(1), t); return Play(s, t, t + 0.1); }),
        new("endurance charge consumed", Before: Consume(ChargeTypePoe2.Endurance)), new("frenzy charge consumed", Before: Consume(ChargeTypePoe2.Frenzy)),
        new("power charge consumed", Before: Consume(ChargeTypePoe2.Power)),
        new("killed", Weapon: BaseOf(5), Targets: [new Target(Life: 1)], Before: Killing(0)), new("killed five seconds ago", Weapon: BaseOf(5), Targets: [new Target(Life: 1)], Before: Killing(5)),
        new("a hundred more of each attribute", new Dictionary<string, int> { ["additional_all_attributes"] = 100 }),
        new("with a dagger", Weapon: BaseOf(1)),
        new("with a one-hand sword", Weapon: BaseOf(3)),
        new("with a one-hand axe", Weapon: BaseOf(4)),
        new("with a mace", Weapon: BaseOf(5)),
        // The raven all but stands still in its first swing, so that the hits measured are the player's.
        new("with a companion", new Dictionary<string, int> { ["companion_attack_speed_+%"] = -99 }, Weapon: BaseOf(5), Also: "SummonMistRavenPlayer", Before: (s, t) => Play(s, t, t + 1)),
        new("in an own storm", Weapon: BaseOf(5), Also: "ThunderstormPlayer", Before: (s, t) => { t = Play(s, Calls(s, t), t + 1); Xunit.Assert.Single(s.SpellStorms); return t; }),
        new("with a companion and a shield", Weapon: BaseOf(5), OffHand: BaseOf("TowerShield"), Also: "SummonMistRavenPlayer", Before: (s, t) => Play(s, t, t + 1)),
        new("with a bow", Weapon: BaseOf(6)),
        new("with a two-hand sword", Weapon: BaseOf(8)),
        new("with a two-hand axe", Weapon: BaseOf(9)),
        new("with a two-hand mace", Weapon: BaseOf(10)),
        new("with a quarterstaff", Weapon: BaseOf(16)),
        new("with a spear", Weapon: BaseOf(17)),
        new("with a crossbow", Weapon: BaseOf(18)),
        new("with a flail", Weapon: BaseOf(20)),
        new("with a wand", Weapon: BaseOf(2)),
        new("moving, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.Handle(WalkEast, t); return t + 0.2; }),
        new("five enemies near, with a mace", Weapon: BaseOf(5), Targets: Around(5)),
        new("low life, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 5); return t; }),
        new("frenzy charge consumed, with a mace", Weapon: BaseOf(5), Before: Consume(ChargeTypePoe2.Frenzy)),
        new("endurance charge consumed, with a mace", Weapon: BaseOf(5), Before: Consume(ChargeTypePoe2.Endurance)),
        new("life flask used, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife - 1); s.Handle(Drink(0), t); return Play(s, t, t + 0.1); }),
        new("hit an enemy critically", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5)),
        new("wounded", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 2); return t; }),
        new("with a cleric beside", Weapon: BaseOf(5), Also: "SummonSkeletalClericsPlayer", Before: Calls),   // it heals: the first hit is the player's
        new("with an energy shield", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 500 }),
        new("part of the energy shield", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 500 }, Before: (s, t) => { s.SetPools(shield: 100, lostAt: t); return t; }),
        new("killed another", Weapon: BaseOf(5), Targets: [new Target(), new Target(200, 204, Life: 1)], Before: (s, t) => KillsAnother(s, t, 0)),
        new("killed another five seconds ago", Weapon: BaseOf(5), Targets: [new Target(), new Target(200, 204, Life: 1)], Before: (s, t) => KillsAnother(s, t, 5)),
        new("with a totem", Weapon: BaseOf(5), Also: "ShockwaveTotemPlayer", Before: Calls),
        new("after a warcry", Weapon: BaseOf(5), Also: "InfernalCryPlayer", Targets: [new Target(Rarity: MonsterRarity.Unique)], Before: Calls),
        new("a bleeding target, with a mace", new Dictionary<string, int> { ["base_chance_to_inflict_bleeding_%"] = 100, ["base_bleeding_effect_+%"] = -100 }, BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("bleeding possible, with a mace", new Dictionary<string, int> { ["base_chance_to_inflict_bleeding_%"] = 100, ["base_bleeding_effect_+%"] = -100 }, BaseOf(5)),
        new("a target on low life, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.SetMonsterLife(0, 35_000_000); return t; }),
        new("a target just above low life, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.SetMonsterLife(0, 35_100_000); return t; }),
        new("a target on low life", Before: (s, t) => { s.SetMonsterLife(0, 35_000_000); return t; }),
        new("a target far away", Targets: [new Target(270, 200)]), new("a target near", Targets: [new Target(215, 200)]),
        new("broken armour, with a mace", Weapon: BaseOf(5), Targets: [new Target(Armour: 1)], Also: "ArmourBreakerPlayer", Before: Calls),
        new("whole armour, with a mace", Weapon: BaseOf(5), Targets: [new Target(Armour: 1)]),
        new("always critical, bare", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }),
        new("with Cast on Shock", Also: "MetaCastOnShockPlayer", Before: Calls), new("with Skeletal Snipers", Also: "SummonSkeletalSnipersPlayer", Before: Calls),
        Hurt("chilled", 3840, Poe2DamageType.Cold),
        Lasting("ignited, with much life", Hurt("", 1000, Poe2DamageType.Fire, "ignite_chance_+%")), Lasting("chilled, with much life", Hurt("", 3840, Poe2DamageType.Cold), ("base_cannot_be_frozen", 1), ("stun_threshold_+%", 100_000)),
        new("three enemies within two metres, with a mace", Weapon: BaseOf(5), Targets: [new Target(205, 200), new Target(200, 206), new Target(200, 194), new Target(224, 200)]),
        new("a rare enemy in Presence, with a mace", Weapon: BaseOf(5), Targets: [new Target(210, 200, Rarity: MonsterRarity.Rare)]),
        new("a rare enemy out of Presence, with a mace", Weapon: BaseOf(5), Targets: [new Target(), new Target(420, 200, Rarity: MonsterRarity.Rare)]),
        new("low mana, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.SetPools(mana: s.Sheet.MaximumMana * 20 / 100); return t; }),
        new("two kills with a sword", new Dictionary<string, int> { ["sword_notable_attack_speed_+%_per_enemy_killed_recently_cap"] = 15 }, Weapon: BaseOf(3), Targets: [new Target(210, 200), new Target(200, 204, Life: 1), new Target(200, 196, Life: 1)], Before: (s, t) => KillsAnother(s, KillsAnother(s, t, 0, 1), 0, 2)),
        new("two spells cast", Also: "ArcPlayer", Before: (s, t) => { UseGem(s, t); return Calls(s, Play(s, t, t + 1.5)); }),
        new("an attack made", Weapon: BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("a target within two metres", Targets: [new Target(210, 200)]), new("a target at three metres", Targets: [new Target(228, 200)]),
        new("ignited an enemy", new Dictionary<string, int> { ["ignite_chance_+%"] = 1_000_000, ["base_burning_effect_+%"] = -100 }, Also: "FireballPlayer", Before: Calls),
        new("ignited an enemy, with a mace", new Dictionary<string, int> { ["ignite_chance_+%"] = 1_000_000, ["base_burning_effect_+%"] = -100 }, BaseOf(5), Also: "FireballPlayer", Before: Calls),
        new("maimed an enemy", new Dictionary<string, int> { ["maim_on_hit_%"] = 100 }, BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }), new("maim possible", new Dictionary<string, int> { ["maim_on_hit_%"] = 100 }, BaseOf(5)),
        new("a unique target, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5), Targets: [new Target(Rarity: MonsterRarity.Unique)]),
        new("a target on low life, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5), Before: (s, t) => { s.SetMonsterLife(0, 35_000_000); return t; }),
        new("broken armour, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5), Targets: [new Target(Armour: 1)], Also: "ArmourBreakerPlayer", Before: Calls),
        new("within two metres, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, Targets: [new Target(210, 200)]), new("three metres, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, Targets: [new Target(228, 200)]),
        new("far away, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, Targets: [new Target(270, 200)]),
        new("a bleeding target, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000, ["base_chance_to_inflict_bleeding_%"] = 100, ["base_bleeding_effect_+%"] = -100 }, BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("electrocuted an enemy, with a crossbow", new Dictionary<string, int> { ["hit_damage_electrocute_multiplier_+%"] = 100_000_000 }, BaseOf(18), Also: "ShockGrenadePlayer", Before: (s, t) => Play(s, Calls(s, t), t + 3.6)),
        new("with a crossbow, electrocution possible", new Dictionary<string, int> { ["hit_damage_electrocute_multiplier_+%"] = 100_000_000 }, BaseOf(18)),
        new("with a spear, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(17)), new("with a crossbow, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(18)),
        new("critical with a mace", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5)),
        new("froze an enemy, with a mace", new Dictionary<string, int> { ["hit_damage_freeze_multiplier_+%"] = 100_000_000 }, BaseOf(5), Also: "IceNovaPlayer", Before: Calls),
        new("freeze possible, with a mace", new Dictionary<string, int> { ["hit_damage_freeze_multiplier_+%"] = 100_000_000 }, BaseOf(5)),
        new("heavily stunned an enemy", new Dictionary<string, int> { ["hit_damage_stun_multiplier_+%"] = 100_000_000 }, BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("heavy stun possible", new Dictionary<string, int> { ["hit_damage_stun_multiplier_+%"] = 100_000_000 }, BaseOf(5)),
        new("heavily stunned an enemy, always critical", new Dictionary<string, int> { ["hit_damage_stun_multiplier_+%"] = 100_000_000, ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("heavy stun possible, always critical", new Dictionary<string, int> { ["hit_damage_stun_multiplier_+%"] = 100_000_000, ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(5)),
        new("with Cast on Critical", Also: "MetaCastOnCritPlayer", Inner: "IceNovaPlayer", Before: (s, t) => Play(s, Calls(s, t), t + 1)),
        new("triggered a spell", Also: "MetaCastOnCritPlayer", Inner: "IceNovaPlayer", Before: (s, t) => { t = Play(s, Calls(s, t), t + 1); Energise(s, t, 1000); return Play(s, t, t + 1.5); }),
        new("struck with a spear", Weapon: BaseOf(17), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("threw a spear", Weapon: BaseOf(17), Also: "LightningSpearPlayer", Before: (s, t) => Play(s, Calls(s, t), t + 2)),
        new("much mana", new Dictionary<string, int> { ["base_maximum_mana"] = 1000 }), new("much Strength", new Dictionary<string, int> { ["additional_strength"] = 200 }),
        new("with a bow, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(6)), new("with a quarterstaff, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(16)),
        new("with a dagger, always critical", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, BaseOf(1)),
        new("a target at 66 % life", Before: (s, t) => { s.SetMonsterLife(0, 66_000_000); return t; }), new("a target at 64 % life", Before: (s, t) => { s.SetMonsterLife(0, 64_000_000); return t; }),
        new("a rare target at 91 % life", Targets: [new Target(Rarity: MonsterRarity.Rare)], Before: (s, t) => { s.SetMonsterLife(0, 91_000_000); return t; }), new("a rare target at 89 % life", Targets: [new Target(Rarity: MonsterRarity.Rare)], Before: (s, t) => { s.SetMonsterLife(0, 89_000_000); return t; }),
        new("pinned an enemy", new Dictionary<string, int> { ["damage_+%"] = 3000 }, Also: "BoneCagePlayer", Before: Pins, Targets: OnTheCage), new("much damage", new Dictionary<string, int> { ["damage_+%"] = 3000 }),
        new("Arcane Surge from a critical hit", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000, ["gain_arcane_surge_on_crit_%_chance"] = 100 }, Also: "FireballPlayer", Before: Calls),
        new("a spell's critical hit", new Dictionary<string, int> { ["critical_strike_chance_+%"] = 1_000_000 }, Also: "FireballPlayer", Before: Calls),
        new("heavily stunned an enemy with a two-hand mace", new Dictionary<string, int> { ["hit_damage_stun_multiplier_+%"] = 100_000_000 }, BaseOf(10), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
        new("blinded an enemy", Before: (s, t) => { s.BlindMonster(0, t).ToList(); return t; }), new("dazed an enemy", Before: (s, t) => { s.DazeMonster(0, t).ToList(); return t; }),
        new("as a bear", Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: (s, t) => Play(s, Calls(s, t), t + 2)),
        new("as a druid, very low on life", Weapon: Talisman, Class: CharacterClass.Druid, Before: (s, t) => { s.SetPools(life: 1); return t; }),
        new("as a druid", Weapon: Talisman, Class: CharacterClass.Druid),
        new("as a bear, resisting all", new Dictionary<string, int> { ["base_resist_all_elements_%"] = 500 }, Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: (s, t) => Play(s, Calls(s, t), t + 2)),
        new("as a druid, resisting all", new Dictionary<string, int> { ["base_resist_all_elements_%"] = 500 }, Weapon: Talisman, Class: CharacterClass.Druid),
        new("collected a remnant", Before: (s, t) => { s.LeaveInfusion(InfusionPoe2.Cold, (201, 200), InstanceGemsPoe2.GemSkillId(0), t); return Play(s, t, t + 0.3); }),
        new("raising a buckler", OffHand: BaseOf("Buckler"), Before: (s, t) => { s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, 5, 0), t); return Play(s, t, t + 0.3); }),
        With(new("parried a blow", OffHand: BaseOf("Buckler"), Foe: new(100, SwingMs: 1000), Before: (s, t) => { t = Parry(s, t); s.Handle(Release, t); return Play(s, t, t + 0.3); }), ("base_maximum_life", 20_000)),
        new("a buried blade stands", Weapon: BaseOf(GemOf("EarthrendPlayer").Weapons![0]), Also: "EarthrendPlayer", Before: (s, t) => { WornStats.Call(s, "TriggerBlade", InstanceGemsPoe2.GemSkillId(1), "EarthrendPlayer", (220, 215), t); return Play(s, t, t + 1); }), new("no buried blade", Weapon: BaseOf(GemOf("EarthrendPlayer").Weapons![0]), Also: "EarthrendPlayer"),
        new("lightning on attacks", new Dictionary<string, int> { ["attack_minimum_added_lightning_damage"] = 1000, ["attack_maximum_added_lightning_damage"] = 3000 }, BaseOf(Mace), Roll: 0.5),
        new("a charm at work", Weapon: BaseOf(Mace), Charm: Thaws, Before: Thaw), new("a charm at rest", Weapon: BaseOf(Mace), Charm: Thaws),
        new("consumed a corpse", Weapon: BaseOf(Mace), Also: "DetonateDeadPlayer", Targets: [new Target(), new Target(200, 204, Life: 1)], Before: (s, t) => Calls(s, KillsAnother(s, t, 0))), new("consumed no corpse", Weapon: BaseOf(Mace), Also: "DetonateDeadPlayer", Targets: [new Target(), new Target(200, 204, Life: 1)], Before: (s, t) => KillsAnother(s, t, 0)),
        With(new("as a bear, with armour", Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: (s, t) => Play(s, Calls(s, t), t + 2)), ("base_physical_damage_reduction_rating", 3000)),
        new("as a bear, the middle roll", Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: (s, t) => Play(s, Calls(s, t), t + 2), Roll: 0.5),
        new("with an Invocation", Also: "MetaElementalInvocationPlayer", Inner: "IceNovaPlayer", Before: Calls),
        new("consumed an infusion", Also: "IceNovaPlayer", Before: (s, t) => { foreach (var type in new[] { InfusionPoe2.Fire, InfusionPoe2.Cold, InfusionPoe2.Lightning }) s.GainInfusion(type, 1, t).ToList(); return Calls(s, t); }),
        new("cast an Ice Nova", Also: "IceNovaPlayer", Before: Calls),
        new("stunned", new Dictionary<string, int> { ["base_maximum_life"] = 50_000 }, Foe: new Foe(20_000), Before: Stunned),
        new("channelling", Also: "FlameblastPlayer", Before: Channels),
        new("dodge rolled", Before: (s, t) => { s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), t); return Play(s, t, t + 1); }),
        new("blocking all", new Dictionary<string, int> { ["additional_block_%"] = 500 }, OffHand: BaseOf("TowerShield")),
        new("reverted from a bear", Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: (s, t) => Swing(s, Play(s, Calls(s, t), t + 2))),
        new("sprinting", Before: Sprints),
        new("the middle roll", Roll: 0.5), new("the middle roll, with a mace", Weapon: BaseOf(Mace), Roll: 0.5),
        new("used a mark", Also: "FreezingMarkPlayer", Weapon: BaseOf(Bow), Before: Calls), new("with a bow, no mark used", Also: "FreezingMarkPlayer", Weapon: BaseOf(Bow)),
        new("struck with a mace", Weapon: BaseOf(Mace), Before: Swing),
        new("Readied", Weapon: BaseOf(3), Also: "ChannelledBloodiedBladePlayer", Before: Readies), new("with a sword", Weapon: BaseOf(3), Also: "ChannelledBloodiedBladePlayer"),
        new("used a skill from Ready Stance", Weapon: BaseOf(3), Also: "ChannelledBloodiedBladePlayer", Before: (s, t) => Swing(s, Readies(s, t))),
        new("ten Impales on the target", Before: (s, t) => { Impale(s, t, 10); return t; }), new("extracted two Impales", Weapon: BaseOf(5), Before: (s, t) => Extracts(s, t, 2)), new("extracted ten Impales", Before: (s, t) => Extracts(s, t, 10)),
        new("hit critically by enemies", NoArmour, Foe: new Foe(1000, SwingMs: 6000, Critical: 10_000)), new("critically hit, deflected", Deflects, Foe: new Foe(1000, SwingMs: 6000, Critical: 10_000, Accuracy: 1_000_000)), new("hit by enemies, deflected", Deflects, Foe: new Foe(1000, SwingMs: 6000, Accuracy: 1_000_000)),
        new("hit critically, armoured", Armoured, Foe: new Foe(1000, SwingMs: 6000, Critical: 10_000)), new("hit, armoured", Armoured),
        new("with Cast on Critical, crit recently", Also: "MetaCastOnCritPlayer", Inner: "IceNovaPlayer", Before: (s, t) => { t = Play(s, Calls(s, t), t + 1); typeof(InstanceSessionPoe2).GetField("_criticalAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, t - 0.5); return t; }), new("blinded the enemy", Before: (s, t) => { WornStats.Call(s, "BlindMonster", 0, t, 0u); return t; }),
        new("five enemies near, with a spear", Weapon: BaseOf(17), Targets: Around(5)), new("with lasting Rage", new Dictionary<string, int> { ["no_inherent_rage_loss"] = 1 }, Before: (s, t) => { s.GainRageNow(20, t); return t; }), new("with twenty Rage and a mace", Weapon: BaseOf(5), Before: (s, t) => { s.GainRageNow(20, t); return t; }),
        new("with Herald of Plague", Weapon: BaseOf(5), Also: "HeraldOfPlaguePlayer", Before: Calls), new("with Herald of Blood", Weapon: BaseOf(5), Also: "HeraldOfBloodPlayer", Before: Calls),
        new("blinded an enemy, with a mace", Weapon: BaseOf(5), Before: (s, t) => { s.BlindMonster(0, t).ToList(); return t; }),
        new("a minion died", Also: "SummonSkeletalSnipersPlayer", Before: Calls),
        new("raging hits", new Dictionary<string, int> { ["gain_x_rage_on_melee_hit"] = 3 }, BaseOf(5)), new("with a buckler", OffHand: BaseOf("Buckler")), new("with a focus", Weapon: BaseOf(2), OffHand: BaseOf("Focus")),
        new("with twenty Rage", Before: (s, t) => { s.GainRageNow(20, t); return t; }), new("low life and dry", Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 5); return t; }),
        new("with a body armour", AnyWearer, OffHand: BodyOf("Str")), new("with evasion body armour", AnyWearer, OffHand: BodyOf("Dex")), new("with energy shield body armour", AnyWearer, OffHand: BodyOf("Int")),
        new("leeching", new Dictionary<string, int> { ["base_life_leech_from_physical_attack_damage_permyriad"] = 1000, ["base_life_leech_rate_+%"] = -90 }, BaseOf(5),
            Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 2); _ = Swing(s, t); return t + 1.3; }),
        new("shocked an enemy", new Dictionary<string, int> { ["shock_chance_+%"] = 1_000_000 }, Also: "ArcPlayer", Before: Calls),
        // Used on where the target stands: at 203 it would be told to be inside the player, whom one of its pushiness cannot shove aside, so that Ice Nova
        // does not push it (Poe2Shove), and Spark passes a target without a body that near.
        new("chilled an enemy", new Dictionary<string, int> { ["damage_+%"] = 500 }, Also: "IceNovaPlayer", Before: (s, t) => Calls(s, t, 205)),
        new("shocked an enemy, with a mace", new Dictionary<string, int> { ["shock_chance_+%"] = 1_000_000 }, BaseOf(5), Also: "ArcPlayer", Before: Calls),
        new("shock possible, with a mace", new Dictionary<string, int> { ["shock_chance_+%"] = 1_000_000 }, BaseOf(5)),
        new("an undead target, with a mace", Weapon: BaseOf(5), Targets: [new Target()]), new("a demon target, with a mace", Weapon: BaseOf(5), Targets: [new Target(Variety: Demon)]),
        new("a demon target", Targets: [new Target(Variety: Demon)]), new("a beast target", Targets: [new Target(Variety: Beast)]), new("a construct target", Targets: [new Target(Variety: Construct)]),
        new("a rare target, with a mace", Weapon: BaseOf(5), Targets: [new Target(Rarity: MonsterRarity.Rare)]), new("a unique target, with a mace", Weapon: BaseOf(5), Targets: [new Target(Rarity: MonsterRarity.Unique)]),
        new("with Herald of Ash", Weapon: BaseOf(5), Also: "HeraldOfAshPlayer", Before: Calls), new("with Herald of Ice", Weapon: BaseOf(5), Also: "HeraldOfIcePlayer", Before: Calls),
        new("with Herald of Thunder", Weapon: BaseOf(5), Also: "HeraldOfThunderPlayer", Before: Calls),
        new("with two maces", Weapon: BaseOf(5), OffHand: BaseOf(5)), new("with a shield", OffHand: BaseOf("TowerShield")),
        new("deflecting", new Dictionary<string, int> { ["base_deflection_rating_%_of_evasion_rating"] = 100 }),
        new("recouping a fifth", new Dictionary<string, int> { ["damage_taken_goes_to_life_over_4_seconds_%"] = 20 }),
        new("with a hundred Spirit", new Dictionary<string, int> { ["base_spirit"] = 100 }),
        new("half the cost as life", new Dictionary<string, int> { ["base_skill_cost_life_instead_of_mana_%"] = 50 }),
        new("armour on elements", new Dictionary<string, int> { ["base_physical_damage_reduction_rating"] = 3000 }),
        new("deflecting, moving", new Dictionary<string, int> { ["base_deflection_rating_%_of_evasion_rating"] = 100 }, Before: (s, t) => { s.Handle(WalkEast, t); return t + 0.2; }),
        new("deflecting, five enemies near", new Dictionary<string, int> { ["base_deflection_rating_%_of_evasion_rating"] = 100 }, Targets: Around(5)),
        new("deflecting, life flask used", new Dictionary<string, int> { ["base_deflection_rating_%_of_evasion_rating"] = 100 }, Before: (s, t) => { s.SetPools(life: s.Sheet.MaximumLife - 1); s.Handle(Drink(0), t); return Play(s, t, t + 0.1); }),
        new("with a shield, five enemies near", OffHand: BaseOf("TowerShield"), Targets: Around(5)),
        new("hit an enemy", Weapon: BaseOf(5), Before: (s, t) => { _ = Swing(s, t); return t + 1.3; }),
    }.Concat(MoreScenes()).Concat(DebuffScenes()).Concat(GearScenes()).Concat(EnemyScenes()).Concat(HitScenes()).Concat(BuiltScenes()).Concat(NodeScenes()).ToDictionary(s => s.Name);

    static double KillsAnother(InstanceSessionPoe2 s, double t, double after, int i = 1)
    {
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(i), 200, i == 1 ? 204 : 196), t);
        t = Play(s, t, t + 0.1);
        s.Handle(Release, t);
        for (double end = t + 3; t < end && s.MonsterLife(i) > 0;) t = Play(s, t, t + 0.05);
        if (s.MonsterLife(i) > 0) throw new InvalidOperationException("the other was not killed");
        return Play(s, t, t + 1 + after);
    }

    // The scene's other gem used beside the player, and the time it needs.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> DebuffSeconds(Func<InstanceSessionPoe2, double, IEnumerable<byte[]>> put, Func<InstanceSessionPoe2, double, bool> there) => (scene, stats) =>
    {
        var (s, t) = Enter(scene, stats);
        put(s, t).ToList();
        double from = t;
        while (there(s, t) && t < from + 60) t = Play(s, t, t + 0.05);
        return t - from;
    };

    // Half of how wide an area is about where the skill was aimed.
    // An area reaches a monster at its edge: with a crossbow the zombies have their body (Made), which is not the area's.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Across(string gem, double seconds, int? wieldable = null) =>
        (scene, stats) => Cast(gem, seconds, (s, t) => Enumerable.Range(0, 140).Count(i => Lost(s, i) > 0) / 2.0 - (wieldable == 18 ? ItemWorldPoe2.ZombieBody.ObjectSize : 0), wieldable)
            (scene with { Targets = [new Target(205, 200), .. Enumerable.Range(140, 139).Select(x => new Target(x, 203))] }, stats);

    // Energy for the meta gem in slot 1, as from a critical hit on the first target.
    static void Energise(InstanceSessionPoe2 s, double t, double units, string by = "EnergyOnCrit") =>
        WornStats.Call(s, "GainEnergy", (string)typeof(InstanceSessionPoe2).GetField(by, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!, units, 0u, 0, t, null);

    static double Calls(InstanceSessionPoe2 s, double t) => Calls(s, t, 203);

    static double Calls(InstanceSessionPoe2 s, double t, int x)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), x, 200), t);
        t = Play(s, t, t + 0.1);
        s.Handle(Release, t);
        return Play(s, t, t + 2);
    }

    // The key of slot 1's attack held past its end: Ready Stance.
    static double Readies(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), -10, 0), t);     // away from the target
        t = Play(s, t, t + 3);
        return s.StanceBuff(t) is not null ? t : throw new InvalidOperationException("no Ready Stance");
    }

    static void Impale(InstanceSessionPoe2 s, double t, int count = 1, bool spell = false) =>
        ((IEnumerable<byte[]>)WornStats.Call(s, "ImpaleMonster", 0, 10_000.0, count, Poe2StartingSkills.WeaponAttackId, t, spell)!).ToList();

    static double Extracts(InstanceSessionPoe2 s, double t, int times)
    {
        for (int k = 0; k < times; k++) { Impale(s, t); WornStats.Call(s, "ExtractImpale", 0, Poe2StartingSkills.WeaponAttackId, t, new List<byte[]>(), 0, false, false); }
        return Play(s, t, t + 0.1);
    }

    static void Decays(InstanceSessionPoe2 s, int i, double amount) =>
        ((Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_decay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[i] = amount;

    static double Swing(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
        t = Play(s, t, t + 0.1);
        s.Handle(Release, t);
        return Play(s, t, t + 1.2);
    }

    // ---- The probes ------------------------------------------------------------------------------------------------------

    /// <summary>Base values for the increases to raise.</summary>
    static readonly IReadOnlyDictionary<string, int> Body = new Dictionary<string, int>
    {
        ["base_physical_damage_reduction_rating"] = 1000, ["base_evasion_rating"] = 1000, ["base_maximum_energy_shield"] = 500, ["base_maximum_life"] = 1000,
    };

    static Scene With(Scene s, params (string Id, int Value)[] stats)
    {
        var d = new Dictionary<string, int>(s.Stats ?? new Dictionary<string, int>());
        foreach (var (id, v) in stats) d[id] = d.GetValueOrDefault(id) + v;
        return s with { Stats = d };
    }

    // Every roll out of a number gives this one.
    sealed class WholeRolls(int roll) : SteadyRandom(1)
    {
        public override int Next(int b) => roll;
    }

    // The critical hit chance of a spell, in percent: the highest roll that is still one.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> CriticalChance(string gem) => (scene, stats) =>
    {
        double low = 0, high = 1;
        for (int k = 0; k < 24; k++)
            if (Strike(scene with { CriticalRoll = (low + high) / 2 }, stats, gem).Session.LastSpellCritical) low = (low + high) / 2; else high = (low + high) / 2;
        return low * 100;
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Level(string gem) => (scene, stats) => Enter(scene, stats, gem).Session.GemLevelInUse(0);

    // The guard the first blocked hit of 1000 leaves.
    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> GuardOnBlock = (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { OffHand = BaseOf("TowerShield"), Foe = new Foe(1000) }, ("base_maximum_life", 100_000), ("block_chance_+%", 1000), ("base_physical_damage_reduction_rating", -1_000_000)), stats);
        for (double end = t + 60; t < end && s.LastDefence != InstanceSessionPoe2.DefenceOutcome.Blocked;) t = Play(s, t, t + 1 / 30.0);
        return s.LastDefence == InstanceSessionPoe2.DefenceOutcome.Blocked ? s.PlayerGuard(t) : double.NaN;
    };

    // The rolls of a hundred at which a gained charge brings another.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> AnotherCharge(ChargeTypePoe2 type) => (scene, stats) =>
    {
        var (s, t) = Enter(scene, stats);
        return Enumerable.Range(0, 100).Count(k =>
        {
            s.ChargeRandom = new WholeRolls(k);
            s.GainCharges(type, 1, t);
            _ = s.ConsumeCharges(type, 10, t, out int had).ToList();
            return had == 2;
        });
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Still(Func<InstanceSessionPoe2, double, double> read) =>
        (scene, stats) => Enter(With(scene, [.. Body.Select(b => (b.Key, b.Value))]), stats) is var (s, t) ? read(s, t) : 0;

    /// <summary>Plays from <paramref name="from"/> to <paramref name="to"/>; gives <paramref name="to"/>.</summary>
    public static double Play(InstanceSessionPoe2 s, double from, double to)
    {
        for (int k = 1; from + k / 30.0 < to; k++) s.Tick(from + k / 30.0);
        s.Tick(to);
        return to;
    }

    // What a pool gains in one second (whole points).
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Gain(bool life, params (string, int)[] more) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, [.. Body.Select(b => (b.Key, b.Value)), .. more]), stats);
            Play(s, t, t);   // the recovery counts from its first tick
            // Half full, unless the scene has set it: a full pool gains nothing.
            if (life && s.PlayerLife == s.Sheet.MaximumLife && !scene.FullLife) s.SetPools(life: s.PlayerLife / 2);
            if (!life && s.PlayerMana == s.Sheet.MaximumMana) s.SetPools(mana: s.PlayerMana / 2);
            int Pool() => life ? s.PlayerLife : s.PlayerMana;
            int before = Pool();
            Play(s, t, t + 1);
            return Pool() - before;
        };

    // What one hit of a type takes of the player's pools together; the life it leaves is given back over the next seconds.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Taken(Poe2DamageType type, Func<InstanceSessionPoe2, int>? pool = null) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new Foe(1000, type, SwingMs: 6000, Critical: scene.Foe?.Critical ?? 0, Accuracy: scene.Foe?.Accuracy ?? 0) }, ("base_maximum_life", 5000), ("base_maximum_mana", 5000)), stats);
            int Pools() => s.PlayerLife + s.PlayerEnergyShield + s.PlayerMana;
            for (double end = t + 40; t < end;)
            {
                int before = Pools(), one = pool?.Invoke(s) ?? 0;
                t = Play(s, t, t + 1 / 30.0);
                if (Pools() < before) return pool is null ? before - Pools() : one - pool(s);
            }
            return double.NaN;
        };

    // Life or mana that comes back in the five seconds after a hit of 1000 (none regenerates life; mana's own is taken off by the plain run).
    // After one hit of 1000 of a type: the life (or energy shield) back in some seconds.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> RecoupedOf(Poe2DamageType type, double seconds, bool shield = false) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new Foe(1000, type, SwingMs: 60_000) }, ("base_maximum_life", 5000), ("base_maximum_energy_shield", shield ? 5000 : 0)), stats);
            int Now() => shield ? s.PlayerEnergyShield : s.PlayerLife;
            int full = Now();
            for (double end = t + 200; t < end && Now() >= full;) t = Play(s, t, t + 1 / 30.0);
            int low = Now();
            Play(s, t, t + seconds);
            return Now() - low;
        };

    // The Rage after something was done once.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> RageAfter(Func<InstanceSessionPoe2, double, double> act) => (scene, stats) =>
    {
        var (s, t) = Enter(scene, stats);
        int before = s.CurrentRage;
        act(s, t);
        return s.CurrentRage - before;
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Recouped(double seconds) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new Foe(1000, Poe2DamageType.Physical, SwingMs: 60_000, Accuracy: scene.Foe?.Accuracy ?? 0) }, ("base_maximum_life", 5000)), stats);
            int full = s.PlayerLife;
            for (double end = t + 200; t < end && s.PlayerLife >= full;) t = Play(s, t, t + 1 / 30.0);
            int low = s.PlayerLife;
            Play(s, t, t + seconds);
            return s.PlayerLife - low;
        };

    // What a flask gives in all.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Drunk(int slot, bool low = false) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_maximum_life", 5000), ("base_maximum_mana", 5000)), stats);
            s.SetPools(life: s.Sheet.MaximumLife * (low ? 20 : 50) / 100, mana: s.Sheet.MaximumMana / 5);
            t = Play(s, t, t);
            int Pool() => slot == 0 ? s.PlayerLife : s.PlayerMana;
            int before = Pool();
            s.Handle(Drink(slot), t);
            Play(s, t, t + 12);
            return Pool() - before;
        };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> ChargeSeconds(ChargeTypePoe2 type) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            s.GainCharges(type, 1, t);
            double from = t;
            while (s.Charges(type, t) > 0 && t < from + 200) t += 0.05;
            return t - from;
        };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> ChargesFromOne(ChargeTypePoe2 type) =>
        (scene, stats) => { var (s, t) = Enter(scene, stats); s.GainCharges(type, 1, t); return s.Charges(type, t); };

    // The life or mana that consuming one charge gives, at a tenth of the pools, against the same without the consumption.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Recovered(ChargeTypePoe2 type, Func<InstanceSessionPoe2, int> pool) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene, ("base_maximum_mana", 5000)), stats);
        s.GainCharges(type, 1, t);
        s.SetPools(life: s.Sheet.MaximumLife / 10, mana: s.Sheet.MaximumMana / 10);
        int was = pool(s);
        s.ConsumeCharges(type, 1, t, out _).ToList();
        return 100.0 * (pool(s) - was) / (type == ChargeTypePoe2.Power ? s.Sheet.MaximumMana : s.Sheet.MaximumLife);
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> MostCharges(ChargeTypePoe2 type) =>
        (scene, stats) => { var (s, t) = Enter(scene, stats); s.GainCharges(type, 50, t); return s.Charges(type, t); };

    // What a hit leaves on the target.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Left(string? gem, Func<InstanceSessionPoe2, double, double> read, int? wieldable, params (string, int)[] more) =>
        (scene, stats) => Strike(With(wieldable is int w && scene.Weapon is null ? scene with { Weapon = BaseOf(w) } : scene, more), stats, gem, after: 0.05) is var use ? read(use.Session, use.At) : 0;

    // How long something on the target lasts from its hit.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Lasts(string? gem, Func<InstanceSessionPoe2, double, bool> there, int? wieldable, params (string, int)[] more) =>
        (scene, stats) =>
        {
            var use = Strike(With(wieldable is int w && scene.Weapon is null ? scene with { Weapon = BaseOf(w) } : scene, more), stats, gem, after: 0.05);
            double t = use.At;
            if (!there(use.Session, t)) return double.NaN;
            while (there(use.Session, t) && t < use.At + 60) t = Play(use.Session, t, t + 1 / 30.0);
            return t - use.At;
        };

    // How many targets, one a cell from the player on, an Ice Nova hits: its reach in cells.
    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> NovaReach = (scene, stats) =>
    {
        var use = Strike(scene with { Targets = [.. Enumerable.Range(1, 90).Select(x => new Target(200 + x, 200))] }, stats, "IceNovaPlayer", after: 0.3);
        return Enumerable.Range(0, 90).Count(i => use.Session.MonsterLife(i) < 100_000_000);
    };

    internal static Func<Scene, IReadOnlyDictionary<string, int>?, double> Cost(string gem, int? wieldable = null) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene.Weapon is null && wieldable is int w ? scene with { Weapon = BaseOf(w) } : scene, ("base_maximum_mana", 5000)), stats, gem);
        s.Arrange("mana", t, "off");
        t = Play(s, t, t + 0.1);
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
        return before - s.PlayerMana;
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> OnKill(bool life) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(5), Targets = [new Target(Life: 1)] }, ("base_maximum_mana", 5000)), stats);
            s.SetPools(life: s.Sheet.MaximumLife / 2, mana: s.Sheet.MaximumMana / 2);
            int before = life ? s.PlayerLife : s.PlayerMana;
            Killing(0)(s, t);
            return (life ? s.PlayerLife : s.PlayerMana) - before;
        };

    // How long an ailment of the scene stays on the player.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> OnYou(string ailing, Func<InstanceSessionPoe2, double, bool> there) =>
        (_, stats) =>
        {
            var (s, t) = Enter(With(Scenes[ailing] with { Foe = Scenes[ailing].Foe! with { SwingMs = 60_000 } }, ("base_maximum_life", 20_000)), stats);
            double from = t;
            if (!there(s, t)) return double.NaN;
            while (there(s, t) && t < from + 29) t = Play(s, t, t + 1 / 30.0);
            return t - from;
        };

    static readonly (string, int) Shocks = ("shock_chance_+%", 1_000_000), Ignites = ("ignite_chance_+%", 1_000_000), Big = ("damage_+%", 500);
    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> ChillLasts = Lasts("IceNovaPlayer", (s, t) => s.MonsterChillSlow(0, t) > 0, null, Big);

    static readonly (string, int)[] Heavy = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];

    // From the loss of energy shield to its recharge.
    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> ShieldDelay = (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Foe = null }, ("base_maximum_energy_shield", 100_000), ("base_maximum_life", 1000)), stats);
        double from = Play(s, t, t + 0.5);
        s.LayGround(new GroundSpecPoe2("CausticCloud", 0, s.PlayerCellAt(from), 10, 0.55, Hostile: true, Dot: [(Poe2DamageType.Physical, 1000)]), from);
        int low = s.PlayerEnergyShield;
        double lost = from;
        for (double at = from + 1 / 30.0; at < from + 10; at += 1 / 30.0)
        {
            s.Tick(at);
            if (s.PlayerEnergyShield < low) (low, lost) = (s.PlayerEnergyShield, at);
            else if (s.PlayerEnergyShield > low) return at - lost;
        }
        return double.NaN;
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Hit(string? gem, int? wieldable = null, params (string, int)[] more) =>
        (scene, stats) => Strike(With(scene.Weapon is null && wieldable is int w ? scene with { Weapon = BaseOf(w) } : scene, more), stats, gem).Hit;

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Seconds(string? gem, int? wieldable = null) =>
        (scene, stats) => Strike(scene.Weapon is null && wieldable is int w ? scene with { Weapon = BaseOf(w) } : scene, stats, gem).Seconds;

    // Wieldable classes: 5 a one-hand mace, 6 a bow, 16 a quarterstaff, 17 a spear, 18 a crossbow.
    const int Mace = 5, Bow = 6;
    static readonly (string, int) AlwaysCrits = ("critical_strike_chance_+%", 1_000_000);

    // A use of a gem at a cell, let go at once; then what is read after some seconds.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Cast(string gem, double seconds, Func<InstanceSessionPoe2, double, double> read, int? wieldable = null, params (string, int)[] more) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(With(wieldable is int w && scene.Weapon is null ? scene with { Weapon = BaseOf(w) } : scene, more), stats, gem);
            UseGem(s, t);
            return read(s, Play(s, t, t + seconds));
        };

    internal static void UseGem(InstanceSessionPoe2 s, double t)
    {
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
        s.Handle(Release, t);
    }

    // From a use of a gem until its skill has a use left again.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Cooldown(string gem, int? wieldable = null) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(wieldable is int w ? scene with { Weapon = BaseOf(w) } : scene, stats, gem);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            int whole = s.SkillUsesLeft(skill, t) ?? 0;
            UseGem(s, t);
            double from = double.NaN;
            for (double end = t + 60; t < end; t = Play(s, t, t + 1 / 30.0))
                if (double.IsNaN(from)) { if (s.SkillUsesLeft(skill, t) < whole) from = t; }
                else if (s.SkillUsesLeft(skill, t) == whole) return t - from;
            return double.NaN;
        };

    // The cooldown the client is told with a skill's record: base time over the recovery (what the server itself plays has Cooldown).
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> RecordCooldown(string gem) =>
        (scene, stats) =>
        {
            var skill = Enter(scene, stats, gem).Session.PlayerSkills.First(k => k.Id == InstanceGemsPoe2.GemSkillId(0));
            return skill.CooldownMs / (1 + (skill.RecordStats ?? []).Where(x => x.Key == SkillCooldownPoe2.CooldownSpeedStat).Sum(x => x.Value) / 100.0);
        };

    static double Then(Action first, Func<double> read) { first(); return read(); }

    static double Lost(InstanceSessionPoe2 s, int i = 0) => 100_000_000 - s.MonsterLife(i);

    // From the use of a curse to its landing, and from there to its end.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> CurseTime(bool lasts) =>
        (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "EnfeeblePlayer");
            double start = t;
            UseGem(s, t);
            while (s.MonsterDebuffs(0, t).Count == 0 && t < start + 10) t = Play(s, t, t + 1 / 30.0);
            if (!lasts) return t - start;
            double from = t;
            while (s.MonsterDebuffs(0, t).Count > 0 && t < from + 60) t = Play(s, t, t + 1 / 30.0);
            return t - from;
        };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Row(string gem, double seconds, int? wieldable = null, bool cursed = false) =>
        (scene, stats) => Cast(gem, seconds, (s, t) => Enumerable.Range(0, 90).Count(i => cursed ? s.MonsterDebuffs(i, t).Count > 0 : Lost(s, i) > 0), wieldable)
            (scene with { Targets = [.. Enumerable.Range(5, 90).Select(x => new Target(200 + x, 200))] }, stats);

    // The charges of a flask at the end, after two drinks and what is done then.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Charges(int slot, int drinks, Func<InstanceSessionPoe2, double, double> then, bool used = false) => (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(5), Targets = [new Target(Life: 1, Rarity: MonsterRarity.Rare)] }, stats);
        int Now() => s.Flasks.First(f => f.X == slot).Item.Charges;
        int full = Now();
        s.SetPools(life: s.Sheet.MaximumLife / 3, mana: s.Sheet.MaximumMana / 3);
        for (int k = 0; k < drinks; k++) { s.Handle(Drink(slot), t); t = Play(s, t, t + 0.2); }
        int before = Now();
        if (used) return full - before;
        then(s, t);
        return Now() - before;
    };

    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> ManaRecouped = (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Foe = new Foe(1000, SwingMs: 60_000) }, ("base_maximum_life", 5000), ("base_maximum_mana", 50_000)), stats);
        s.SetPools(mana: 5000);
        int full = s.PlayerLife;
        for (double end = t + 200; t < end && s.PlayerLife >= full;) t = Play(s, t, t + 1 / 30.0);
        s.SetPools(mana: 5000);
        Play(s, t, t + 5);
        return s.PlayerMana - 5000;
    };

    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> FlaskChargesBack = (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(5), Targets = [new Target(Life: 1, Rarity: MonsterRarity.Rare)] }, stats);
        s.SetPools(life: s.Sheet.MaximumLife / 2);
        for (int k = 0; k < 2; k++) { s.Handle(Drink(0), t); t = Play(s, t, t + 0.2); }
        int Charges() => s.Flasks.First(f => f.X == 0).Item.Charges;
        int before = Charges();
        Killing(0)(s, t);
        return Charges() - before;
    };

    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> ThornsDealt = (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Foe = new Foe(10) }, ("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 1000), ("base_maximum_life", 5000)), stats);
        for (double end = t + 40; t < end && Lost(s, 1) == 0;) t = Play(s, t, t + 1 / 30.0);
        return Lost(s, 1);
    };

    // The time a projectile takes for 60 cells: the later of two targets' hits less the nearer one's.
    // Sixty cells of a flight; with Phasing, which passes everything in the first six metres, further out.
    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> ProjectileFlight = (scene, stats) =>
    {
        int near = scene.Supports?.Contains("Phasing") == true ? 265 : 215;
        double At(int x) => Strike(scene with { Targets = [new Target(x, 200)] }, stats, "FireballPlayer").At;
        return At(near + 60) - At(near);
    };

    static readonly Func<Scene, IReadOnlyDictionary<string, int>?, double> SpellPools = (scene, stats) =>
    {
        var (s, t) = Enter(With(scene, ("base_maximum_mana", 5000), ("base_maximum_life", 5000)), stats, "FireballPlayer");
        s.Arrange("mana", t, "off");
        t = Play(s, t, t + 0.1);
        int before = s.PlayerLife;
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
        return before - s.PlayerLife;
    };

    /// <summary>What can be measured, by name: a number of the character with the given stats in the given scene.</summary>
    public static readonly IReadOnlyDictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>> Probes =
        new Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>(DebuffProbes().Concat(GearProbes()).Concat(EnemyProbes()).Concat(HitProbes()).Concat(BuiltProbes()).Concat(NodeProbes()))
        {
            ["life"] = Still((s, _) => s.Sheet.MaximumLife), ["mana"] = Still((s, _) => s.Sheet.MaximumMana), ["energy shield"] = Still((s, _) => s.Sheet.MaximumEnergyShield),
            ["strength"] = Still((s, _) => s.Sheet.Strength), ["dexterity"] = Still((s, _) => s.Sheet.Dexterity), ["intelligence"] = Still((s, _) => s.Sheet.Intelligence),
            ["spirit"] = Still((s, _) => s.Sheet.Spirit), ["movement"] = Still((s, t) => Play(s, t, t + 0.05) is var _ ? s.Sheet.MovementPermyriad / 100.0 : 0), ["light"] = Still((s, _) => s.Sheet.LightRadiusPercent),
            ["armour"] = Still((s, t) => s.PlayerArmour(t)), ["evasion"] = Still((s, t) => s.PlayerEvasion(t)), ["deflection"] = Still((s, t) => s.PlayerDeflection(t)),
            ["block"] = Still((s, t) => s.PlayerBlockChance(t)), ["accuracy"] = Still((s, t) => s.PlayerAccuracy(t)),
            ["fire resistance"] = Still((s, t) => s.PlayerResistance(Poe2DamageType.Fire, t)), ["cold resistance"] = Still((s, t) => s.PlayerResistance(Poe2DamageType.Cold, t)),
            ["lightning resistance"] = Still((s, t) => s.PlayerResistance(Poe2DamageType.Lightning, t)), ["chaos resistance"] = Still((s, t) => s.PlayerResistance(Poe2DamageType.Chaos, t)),
            ["fire penetration"] = Still((s, t) => s.PlayerPenetration(Poe2DamageType.Fire, t)), ["cold penetration"] = Still((s, t) => s.PlayerPenetration(Poe2DamageType.Cold, t)),
            ["lightning penetration"] = Still((s, t) => s.PlayerPenetration(Poe2DamageType.Lightning, t)), ["chaos penetration"] = Still((s, t) => s.PlayerPenetration(Poe2DamageType.Chaos, t)),
            ["stun threshold"] = Still((s, t) => s.PlayerStunThreshold(t)), ["freeze threshold"] = Still((s, t) => s.PlayerFreezeThreshold(t)),
            ["critical chance"] = Still((s, t) => s.PlayerAttackCriticalChance(0, t)), ["critical bonus"] = Still((s, t) => s.PlayerAttackCriticalBonus(t)),

            ["ailment threshold"] = Still((s, t) => s.PlayerAilmentThreshold(t)),
            ["life in a second"] = Gain(true, ("life_regeneration_rate_per_minute_%", 600)), ["life in a second, bare"] = Gain(true),
            ["mana in a second"] = Gain(false, ("base_maximum_mana", 10_000)), ["shield delay"] = ShieldDelay,

            ["physical damage taken"] = Taken(Poe2DamageType.Physical), ["fire damage taken"] = Taken(Poe2DamageType.Fire), ["cold damage taken"] = Taken(Poe2DamageType.Cold),
            ["lightning damage taken"] = Taken(Poe2DamageType.Lightning), ["chaos damage taken"] = Taken(Poe2DamageType.Chaos), ["mana taken by a hit"] = Taken(Poe2DamageType.Physical, s => s.PlayerMana),
            ["life back in five seconds"] = Recouped(5), ["life back in two seconds"] = Recouped(2),
            ["life from a flask"] = Drunk(0), ["life from a flask on low life"] = Drunk(0, low: true), ["mana from a flask"] = Drunk(1),
            ["endurance charge seconds"] = ChargeSeconds(ChargeTypePoe2.Endurance), ["frenzy charge seconds"] = ChargeSeconds(ChargeTypePoe2.Frenzy), ["power charge seconds"] = ChargeSeconds(ChargeTypePoe2.Power),
            ["most endurance charges"] = MostCharges(ChargeTypePoe2.Endurance), ["most frenzy charges"] = MostCharges(ChargeTypePoe2.Frenzy), ["most power charges"] = MostCharges(ChargeTypePoe2.Power),
            ["stun build-up"] = Left(null, (s, _) => s.MonsterStunShare(0), Mace), ["freeze build-up"] = Left("IceNovaPlayer", (s, _) => s.MonsterBars(0).Freeze, null),
            ["flammability"] = Left("FireballPlayer", (s, t) => s.MonsterFlammability(0, t), null), ["chill"] = Left("IceNovaPlayer", (s, t) => s.MonsterChillSlow(0, t), null, Big),
            ["shock"] = Left("SparkPlayer", (s, t) => s.MonsterShockFactor(0, t) - 1, null, Shocks), ["ignite a second"] = Left("FireballPlayer", (s, _) => s.MonsterSpellDot(0), null, Ignites),
            ["shock seconds"] = Lasts("SparkPlayer", (s, t) => s.MonsterShockFactor(0, t) > 1, null, Shocks), ["ignite seconds"] = Lasts("FireballPlayer", (s, _) => s.MonsterSpellDot(0) > 0, null, Ignites),
            ["chill seconds"] = (scene, stats) => ChillLasts(scene with { Grounds = false }, stats),   // its chilled ground would chill again
            ["poison a second"] = Left("LightningArrowPlayer", (s, _) => s.MonsterSpellDot(0), Bow, [.. Heavy, ("base_chance_to_poison_on_hit_%", 100)]),
            ["bleeding a second"] = Left("LightningArrowPlayer", (s, _) => s.MonsterSpellDot(0), Bow, [.. Heavy, ("base_chance_to_inflict_bleeding_%", 100)]),
            ["poison seconds"] = Lasts("LightningArrowPlayer", (s, _) => s.MonsterSpellDot(0) > 0, Bow, [.. Heavy, ("base_chance_to_poison_on_hit_%", 100)]),
            ["bleeding seconds"] = Lasts("LightningArrowPlayer", (s, _) => s.MonsterSpellDot(0) > 0, Bow, [.. Heavy, ("base_chance_to_inflict_bleeding_%", 100)]),
            ["ignite on you"] = (scene, stats) => Enter(With(Scenes["ignited"], ("base_maximum_life", 20_000)), stats) is var (s, t) ? s.PlayerDots(t).GetValueOrDefault("ignite") : 0,
            ["shock on you"] = (scene, stats) => Enter(With(Scenes["shocked"], ("base_maximum_life", 20_000)), stats) is var (s, t) ? s.PlayerShock(t) : 0,
            ["ignite on you, seconds"] = OnYou("ignited", (s, t) => s.PlayerDots(t).ContainsKey("ignite")), ["shock on you, seconds"] = OnYou("shocked", (s, t) => s.PlayerShock(t) > 0),
            ["nova reach"] = NovaReach, ["life on a kill"] = OnKill(true), ["mana on a kill"] = OnKill(false),

            ["fireball life cost"] = SpellPools, ["thorns"] = ThornsDealt, ["flask charges from a rare kill"] = FlaskChargesBack, ["fireball's flight"] = ProjectileFlight,
            ["life leeched"] = Left("LightningArrowPlayer", (s, _) => s.LeechLeft.Life, Bow, [.. Heavy, ("base_life_leech_from_physical_attack_damage_permyriad", 1000)]),
            ["mana leeched"] = Left("LightningArrowPlayer", (s, _) => s.LeechLeft.Mana, Bow, [.. Heavy, ("base_mana_leech_from_physical_attack_damage_permyriad", 1000)]),
            ["minion life"] = Cast("SummonSkeletalWarriorsPlayer", 1, (s, _) => s.MinionIds.Count > 0 ? s.MinionLife(s.MinionIds[0]) ?? double.NaN : double.NaN),
            ["minion damage"] = Cast("SummonSkeletalWarriorsPlayer", 10, (s, _) => Lost(s)),
            ["totem life"] = Cast("ShockwaveTotemPlayer", 3, (s, _) => s.MinionIds.Count > 0 ? s.MinionLife(s.MinionIds[0]) ?? double.NaN : double.NaN, Mace),
            ["totem damage"] = (scene, stats) => Cast("ShockwaveTotemPlayer", 10, (s, _) => Lost(s))(scene with { Weapon = StrongestOf(Mace), Stats = AnyWearer }, stats),
            ["enfeebled"] = Cast("EnfeeblePlayer", 4, (s, t) => 1 - s.MonsterDamageMore(0, t)), ["despaired"] = Cast("DespairPlayer", 4, (s, t) => s.MonsterTakenMore(0, Poe2SkillKinds.Element.Chaos, t) - 1),
            ["slowed by a curse"] = Cast("TemporalChainsPlayer", 4, (s, t) => 1 - s.MonsterActionSpeed(0, t)),
            ["curse seconds"] = CurseTime(true), ["curse delay"] = CurseTime(false), ["curse reach"] = Row("EnfeeblePlayer", 4, cursed: true), ["slam reach"] = Row("EarthquakePlayer", 2, Mace),
            // Hammer of the Gods, of 24 units, with its Glory: for the few percent of a node, which Earthquake's 12 at that level do not show.
            ["wide slam reach"] = (scene, stats) => Row("HammerOfTheGodsPlayer", 4, Mace)(scene with { Before = (s, t) => { s.FillGlory(t); return t; } }, stats),
            ["frost bomb cooldown"] = Cooldown("FrostBombPlayer"), ["warcry cooldown"] = RecordCooldown("SeismicCryPlayer"), ["grenade cooldown"] = RecordCooldown("ExplosiveGrenadePlayer"), ["trap cooldown"] = RecordCooldown("FireTrapThrowPlayer"),
            ["warcry seconds"] = Seconds("SeismicCryPlayer", Mace), ["chaos spell hit"] = Hit("EssenceDrainPlayer"), ["totem seconds"] = Seconds("ShockwaveTotemPlayer", Mace),
            ["cold bow hit"] = Hit("LightningArrowPlayer", Bow, ("attack_minimum_added_cold_damage", 100_000), ("attack_maximum_added_cold_damage", 100_000)),
            ["armour broken"] = (scene, stats) => Enter(scene with { Weapon = BaseOf(Mace), Targets = [new Target(Armour: 1_000_000)] }, stats, "ArmourBreakerPlayer") is var (s, t) && s.MonsterArmour(0, t) is var whole
                ? Then(() => UseGem(s, t), () => whole - s.MonsterArmour(0, Play(s, t, t + 2))) : 0,
            ["mace hit"] = Hit(null, Mace), ["fire spell critical hit"] = Hit("FireballPlayer", null, AlwaysCrits),
            ["mana leech a second"] = Left("LightningArrowPlayer", (s, t) => { double was = s.LeechLeft.Mana; Play(s, t, t + 0.2); return was - s.LeechLeft.Mana; }, Bow, [.. Heavy, ("base_mana_leech_from_physical_attack_damage_permyriad", 1000)]), ["arc hit"] = Hit("ArcPlayer"), ["arrow shock chance"] = Chance("LightningArrowPlayer", (s, t) => s.MonsterShockFactor(0, t) > 1, ("attack_minimum_added_lightning_damage", 3000), ("attack_maximum_added_lightning_damage", 3000)), ["bow hit"] = Hit(null, Bow), ["mace critical hit"] = Hit(null, Mace, AlwaysCrits),
            ["fire spell hit"] = Hit("FireballPlayer"), ["cold spell hit"] = Hit("IceNovaPlayer"), ["lightning spell hit"] = Hit("SparkPlayer"),
            ["lightning arrow hit"] = Hit("LightningArrowPlayer", Bow),
            ["fire life back in five seconds"] = RecoupedOf(Poe2DamageType.Fire, 5), ["fire shield back in five seconds"] = RecoupedOf(Poe2DamageType.Fire, 5, shield: true),
            ["rage from a hit"] = RageAfter(Swing), ["rage from a life flask"] = RageAfter((s, t) => { s.SetPools(life: s.Sheet.MaximumLife / 2); s.Handle(Drink(0), t); return t; }),
            ["rage from a totem"] = (scene, stats) => RageAfter(Calls)(scene with { Weapon = BaseOf(5), Also = "ShockwaveTotemPlayer" }, stats),
            ["most rage"] = Still((s, _) => s.MaximumRage), ["thirty rage lost in five seconds"] = (scene, stats) => 30 - RageAfter((s, t) => { s.GainRageNow(30, t); return Play(s, t, t + 5); })(scene, stats),
            ["rage from being hit"] = (scene, stats) => RageAfter((s, t) => { int full = s.PlayerLife; for (double end = t + 90; t < end && s.PlayerLife >= full;) t = Play(s, t, t + 1 / 30.0); return t; })(scene with { Foe = new Foe(10) }, stats),
            ["rage from an ignite"] = Left("FireballPlayer", (s, _) => s.CurrentRage, null, Ignites),
            ["culled from"] = (scene, stats) =>
            {
                // The highest share of a normal monster's life, in ten-thousandths of a percent, at which Power Siphon can still strike it.
                int low = 0, high = 1_000_000;
                while (high - low > 1)
                {
                    int at = (low + high) / 2;
                    bool struck = Strike(scene with { Before = (s, t) => { t = scene.Before?.Invoke(s, t) ?? t; s.SetMonsterLife(0, at * 100); return t; } }, stats, "PowerSiphonPlayer").Hit > 0;
                    if (struck) low = at; else high = at;
                }
                return Math.Round(low / 10_000.0, 3);
            },
            ["Spirit reserved"] = Still((s, _) => s.SpiritReserved), ["Raging Spirits' seconds"] = (scene, stats) =>
            {
                var use = Strike(scene with { Also = "RagingSpiritsPlayer", Before = Calls }, stats, "FireballPlayer", after: 0.5);
                double t = use.At;
                while (use.Session.MinionIds.Count > 0 && t < use.At + 90) t = Play(use.Session, t, t + 0.1);
                return t > use.At ? t - use.At + 0.5 : double.NaN;
            },
            ["chill on you"] = (scene, stats) => Enter(With(Scenes["chilled"], ("base_maximum_life", 20_000)), stats) is var (s, t) ? s.PlayerChill(t) : 0,
            ["maim chance"] = Chance("LightningArrowPlayer", (s, t) => s.MonsterMaimed(0, t) < 1),
            ["arrows"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene with { Weapon = BaseOf(Bow), Targets = [new Target(290, 200)] }, stats, "LightningArrowPlayer");
                UseGem(s, t);
                int most = 0;
                for (double end = t + 1.5; t < end;) { t = Play(s, t, t + 1 / 60.0); most = Math.Max(most, s.SkillProjectilesInFlight); }
                return most;
            },
            ["electrocute build-up"] = Left("ShockGrenadePlayer", (s, _) => s.MonsterBars(0).Electrocute, 18),
            ["shield in a second"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_energy_shield", 5000)), stats); s.SetPools(shield: 100, lostAt: t - 60); t = Play(s, t, t + 0.1); int was = s.PlayerEnergyShield; Play(s, t, t + 1); return s.PlayerEnergyShield - was; },
            ["endurance charges from one"] = ChargesFromOne(ChargeTypePoe2.Endurance), ["frenzy charges from one"] = ChargesFromOne(ChargeTypePoe2.Frenzy), ["power charges from one"] = ChargesFromOne(ChargeTypePoe2.Power),
            ["infusions from one"] = Still((s, t) => { s.GainInfusion(InfusionPoe2.Cold, 1, t).ToList(); return s.Infusions(InfusionPoe2.Cold); }),
            // A buff of the client's buff category; an infusion is not one.
            ["guard seconds"] = Still((s, t) => { double from = t; WornStats.Call(s, "GainGuard", 500, 8.0, t); while (s.PlayerGuard(t) > 0 && t < from + 60) t = Play(s, t, t + 0.05); return t - from; }),
            ["infusion seconds"] = Still((s, t) => { double from = t; s.GainInfusion(InfusionPoe2.Cold, 1, t).ToList(); while (s.Infusions(InfusionPoe2.Cold) > 0 && t < from + 90) t = Play(s, t, t + 0.05); return t - from; }),
            ["remnants from one"] = Still((s, t) => { s.LeaveInfusion(InfusionPoe2.Cold, (260, 200), InstanceGemsPoe2.GemSkillId(0), t); return s.Remnants.Count; }),
            ["remnant reach"] = (scene, stats) => Enumerable.Range(1, 40).TakeWhile(x => Enter(scene, stats) is var (s, t) && Then(() => s.LeaveInfusion(InfusionPoe2.Cold, (200 + x, 200), InstanceGemsPoe2.GemSkillId(0), t), () => { Play(s, t, t + 1.5); return s.Infusions(InfusionPoe2.Cold); }) > 0).Count(),
            ["arrow stun build-up"] = Left("LightningArrowPlayer", (s, _) => s.MonsterStunShare(0), Bow, Heavy), ["staff freeze build-up"] = Left(null, (s, _) => s.MonsterBars(0).Freeze, 16, ("attack_minimum_added_cold_damage", 320), ("attack_maximum_added_cold_damage", 320)),     // 1,000 by the attack's share: more of it freezes
            ["life for a charge"] = Recovered(ChargeTypePoe2.Endurance, s => s.PlayerLife), ["mana for a charge"] = Recovered(ChargeTypePoe2.Power, s => s.PlayerMana),
            ["armour broken for"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene with { Weapon = BaseOf(Mace), Targets = [new Target(Armour: 1)] }, stats, "ArmourBreakerPlayer");
                UseGem(s, t);
                for (double end = t + 3; t < end && !s.MonsterArmourFullyBroken(0, t);) t = Play(s, t, t + 0.05);
                double from = t;
                while (s.MonsterArmourFullyBroken(0, t) && t < from + 90) t = Play(s, t, t + 0.05);
                return t - from;
            },
            ["most cold infusions"] = Still((s, t) => { s.GainInfusion(InfusionPoe2.Cold, 50, t).ToList(); return s.Infusions(InfusionPoe2.Cold); }), ["most fire infusions"] = Still((s, t) => { s.GainInfusion(InfusionPoe2.Fire, 50, t).ToList(); return s.Infusions(InfusionPoe2.Fire); }),
            ["most lightning infusions"] = Still((s, t) => { s.GainInfusion(InfusionPoe2.Lightning, 50, t).ToList(); return s.Infusions(InfusionPoe2.Lightning); }),
            ["mark use seconds"] = Seconds("FreezingMarkPlayer", Bow), ["warcry reach"] = Row("SeismicCryPlayer", 2, Mace), ["grenade reach"] = Across("ExplosiveGrenadePlayer", 6, 18), ["fragment reach"] = Row("IceFragmentsPlayer", 4),
            ["fire trap hit"] = Hit("FireTrapThrowPlayer", GemOf("FireTrapThrowPlayer").Weapons![0]),
            // The level 20 gem has 57 % increased energy of its own, in the one sum with the player's.
            ["energy from a critical hit"] = (scene, stats) => { var (s, t) = Enter(scene, stats); Energise(s, t, 20); return s.EnergyOf(InstanceGemsPoe2.GemSkillId(1)); },
            ["triggered hit"] = (scene, stats) => { var (s, t) = Enter(scene, stats); int was = s.MonsterLife(0); Energise(s, t, 1000); Play(s, t, t + 1.5); return was - s.MonsterLife(0); },
            ["fragment freeze build-up"] = Left("IceFragmentsPlayer", (s, _) => s.MonsterBars(0).Freeze, null),
            ["arcane surge"] = Left("FireballPlayer", (s, t) => s.PlayerState("has_arcane_surge", t), null),
            ["offering seconds"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene with { Also = "SummonSkeletalSnipersPlayer" }, stats, "SoulOfferingPlayer");
                t = Play(s, Calls(s, t), t + 3);
                UseGem(s, t);
                for (double end = t + 4; t < end && s.OfferedSpellDamage(t) == 0;) t = Play(s, t, t + 0.05);
                double from = t;
                while (s.OfferedSpellDamage(t) > 0 && t < from + 60) t = Play(s, t, t + 0.05);
                return t - from;
            },
            ["evasion lost to Blind"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene with { Targets = [new Target(Evasion: 10_000)] }, stats);
                int whole = s.MonsterEvasion(0, t);
                s.BlindMonster(0, t).ToList();
                return 100.0 * (whole - s.MonsterEvasion(0, t)) / whole;
            },
            ["seconds of Blind"] = DebuffSeconds((s, t) => s.BlindMonster(0, t), (s, t) => s.MonsterBlinded(0, t)), ["seconds of Daze"] = DebuffSeconds((s, t) => s.DazeMonster(0, t), (s, t) => s.MonsterDazed(0, t)),
            ["pin build-up"] = (scene, stats) => Left("BoneCagePlayer", (s, _) => s.MonsterPinShare(0), null)(scene with { Targets = OnTheCage }, stats), ["pin seconds"] = (scene, stats) => Lasts("BoneCagePlayer", (s, t) => s.MonsterPinned(0, t), null, ("damage_+%", 3000))(scene with { Targets = OnTheCage }, stats),
            ["Exposure"] = (scene, stats) => { var (s, t) = Enter(scene, stats); s.ExposeMonster(0, 4, t).ToList(); return s.MonsterExposure(0, Poe2DamageType.Fire, t); },
            ["bear hit"] = Hit("BearMaulPlayer", null, Heavy), ["bear seconds"] = (scene, stats) => Strike(With(scene, []), stats, "BearMaulPlayer").Seconds,
            ["bear life leeched"] = Left("BearMaulPlayer", (s, _) => s.LeechLeft.Life, null, [.. Heavy, ("base_life_leech_from_physical_attack_damage_permyriad", 1000)]), ["bear stun build-up"] = Left("BearMaulPlayer", (s, _) => s.MonsterStunShare(0), null, Heavy),
            ["walk lost to an action"] = (scene, stats) => { var s = Enter(scene with { Weapon = BaseOf(Bow) }, stats, "LightningArrowPlayer").Session; int R(string n) => s.RecordStat(InstanceGemsPoe2.GemSkillId(0), Poe2SkillStatKeys.ByName[n]); return -Poe2SkillRecordStats.PaceChangeWith(R(Poe2SkillRecordStats.PaceChange), R(Poe2SkillRecordStats.PacePenalty)); },
            ["knocked back"] = Left("IceNovaPlayer", (s, t) => { t = Play(s, t, t + 0.5); return s.MonsterCell(0, t).X - 205; }, null),
            ["glory from a heavy stun"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("HammerOfTheGodsPlayer").Weapons![0]) }, stats, "HammerOfTheGodsPlayer"); WornStats.Call(s, "OnMonsterHeavyStunned", 0, t); return s.GloryOf("HammerOfTheGodsPlayer"); },
            ["fire trap reach"] = Across("FireTrapThrowPlayer", 6, GemOf("FireTrapThrowPlayer").Weapons![0]), ["mark seconds"] = MarkLasts,
            // Of the one infusion the cast takes, in percent.
            ["infusion kept"] = (scene, stats) => { var (s, t) = Enter(scene, stats, "IceNovaPlayer"); foreach (var type in new[] { InfusionPoe2.Fire, InfusionPoe2.Cold, InfusionPoe2.Lightning }) s.GainInfusion(type, 1, t).ToList(); UseGem(s, t); Play(s, t, t + 2); return 100 * (s.Infusions(InfusionPoe2.Fire) + s.Infusions(InfusionPoe2.Cold) + s.Infusions(InfusionPoe2.Lightning) - 2); },
            ["life from a block"] = OnBlock(s => s.PlayerLife), ["mana from a block"] = OnBlock(s => s.PlayerMana),
            ["freeze seconds"] = Lasts("IceNovaPlayer", (s, t) => s.IsMonsterFrozen(0, t), null, ("damage_+%", 5000)),
            ["bear fire hit"] = Hit("BearMaulPlayer", null, ("attack_minimum_added_fire_damage", 100_000), ("attack_maximum_added_fire_damage", 100_000)),
            ["intimidated by"] = (scene, stats) => { var (s, t) = Enter(scene, stats); s.IntimidateMonster(0, 4, t).ToList(); return 100 * (1 - s.MonsterDamageMore(0, t)); },
            ["grenade seconds"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(18) }, stats, "ExplosiveGrenadePlayer"); double from = t; UseGem(s, t); while (Lost(s) == 0 && t < from + 20) t = Play(s, t, t + 0.01); return t - from; },
            ["mace stun build-up"] = Left(null, (s, _) => s.MonsterStunShare(0), Mace, ("attack_minimum_added_physical_damage", 100), ("attack_maximum_added_physical_damage", 100)),
            ["frozen, cold hit"] = (scene, stats) => { var (s, t) = Enter(scene, stats, "IceNovaPlayer"); s.FreezeMonster(0, t + 60); double was = Lost(s); UseGem(s, t); Play(s, t, t + 2); return Lost(s) - was; },
            ["slowed by jagged ground"] = OnJagged((s, t) => 100 * (1 - s.MonsterOnJagged(0, t))),
            ["seconds of jagged ground"] = OnJagged((s, t) => { double from = t; while (s.MonsterOnJagged(0, t) < 1 && t < from + 60) t = Play(s, t, t + 0.05); return t - from; }),
            // 100 while it is there, 0 when the flask has taken it off.
            ["ignited after a mana flask"] = AfterDrink(1, "is_ignited"), ["shocked after a mana flask"] = AfterDrink(1, "is_shocked"), ["chilled after a mana flask"] = AfterDrink(1, "is_chilled"),
            ["bleeding after a life flask"] = AfterDrink(0, "is_bleeding"), ["poisoned after a life flask"] = AfterDrink(0, "is_poisoned"), ["poisoned"] = (scene, stats) => Enter(scene, stats) is var (s, t) ? 100 * s.PlayerState("is_poisoned", t) : 0,
            // In percent of the maximum.
            ["life from a mana flask"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_life", 20_000)), stats); s.SetPools(life: s.Sheet.MaximumLife / 2, mana: 1); int was = s.PlayerLife; s.Handle(Drink(1), t); return Math.Round(100.0 * (s.PlayerLife - was) / s.Sheet.MaximumLife, 1); },
            ["glory for a banner"] = (scene, stats) => { var (s, t) = Bannered(scene, stats); WornStats.Call(s, "GainGlory", 0, t); return s.GloryOf("WarBannerReservationPlayer"); },
            ["banner reach"] = (scene, stats) => Planted(scene, stats).Banner.Radius, ["banner seconds"] = (scene, stats) => Planted(scene, stats) is var (at, b) ? b.Until - at : 0,
            ["fire resistance of an aura"] = (scene, stats) => { double Of(string? also) { var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace), Also = also, Before = also is null ? null : Calls }, ("base_fire_damage_resistance_%", -60)), stats); t = Play(s, t, t + 0.5); return s.PlayerResistance(Poe2DamageType.Fire, t); } return Of("PurityOfFirePlayer") - Of(null); },
            ["accuracy of a banner"] = (scene, stats) => { var (s, t) = Bannered(scene, stats); for (int k = 0; k < 200; k++) { t = Play(s, t, t + 0.51); WornStats.Call(s, "GainGlory", 0, t); }
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), t); Play(s, t, t + 1.5);
                return ((IEnumerable<(string Id, uint Key, int Value)>)WornStats.Call(s, "BuiltUpModifiers")!).Where(m => m.Id == "accuracy_rating_+%").Sum(m => m.Value); },
            ["attacks a warcry empowers"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace), Targets = [new Target(Rarity: MonsterRarity.Unique)] }, stats, "InfernalCryPlayer"); UseGem(s, t); Play(s, t, t + 2); return s.EmpoweredAttacks; },
            ["fragments' seconds"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Bow) }, stats, "EscapeShotPlayer"); UseGem(s, t); double from = double.NaN;
                for (double end = t + 12; t < end; t = Play(s, t, t + 0.01)) { if (double.IsNaN(from) && s.WaitingFragments > 0) from = t; else if (!double.IsNaN(from) && s.WaitingFragments == 0) return t - from; } throw new InvalidOperationException("no fragments"); },
            ["life from a life remnant"] = LifeOfRemnant,
            ["minion attack seconds"] = Between("SummonSkeletalWarriorsPlayer", null), ["totem attack seconds"] = Between("ShockwaveTotemPlayer", Mace),
            ["mace shock chance"] = (scene, stats) => Chance(null, (s, t) => s.MonsterShockFactor(0, t) > 1, ("attack_minimum_added_lightning_damage", 3000), ("attack_maximum_added_lightning_damage", 3000))(scene with { Weapon = scene.Weapon ?? BaseOf(Mace) }, stats),
            ["warcry hit"] = Cast("SeismicCryPlayer", 2, (s, _) => Lost(s), Mace),
            ["warcry lasts"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace) }, stats, "InfernalCryPlayer"); UseGem(s, t); double from = double.NaN;
                for (double end = t + 40; t < end; t = Play(s, t, t + 0.02)) { bool on = s.HasBuff(s.MonsterId(0), "infernal_cry", t); if (double.IsNaN(from) && on) from = t; else if (!double.IsNaN(from) && !on) return t - from; } throw new InvalidOperationException("no warcry"); },
            ["monsters an arrow hits"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Bow), Targets = [new Target(210), new Target(230)] }, stats); t = Swing(s, t); Play(s, t, t + 2); return Enumerable.Range(0, 2).Count(i => Lost(s, i) > 0); },
            ["fireballs"] = (scene, stats) => { var (s, t) = Enter(scene with { Targets = [new Target(290)] }, stats, "SparkPlayer"); UseGem(s, t); int most = 0; for (double end = t + 1.5; t < end;) { t = Play(s, t, t + 1 / 60.0); most = Math.Max(most, s.SkillProjectilesInFlight); } return most; },
            ["totem lasts"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace) }, stats, "ShockwaveTotemPlayer"); UseGem(s, t); uint id = InstanceGemsPoe2.GemSkillId(0); double from = double.NaN;
                for (double end = t + 60; t < end; t = Play(s, t, t + 0.05)) { bool on = s.MinionsOf(id).Count > 0; if (double.IsNaN(from) && on) from = t; else if (!double.IsNaN(from) && !on) return t - from; } throw new InvalidOperationException("no totem"); },
            ["more taken by a parried one"] = (scene, stats) => { double Of(bool parried) { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace), Roll = 0.5 }, stats); if (parried) s.ParryMonster(0, t, 0, 60).ToList(); t = Swing(s, t); Play(s, t, t + 1.5); return Lost(s); } return Of(true) / Of(false) - 1; },
            ["seconds of Parried"] = (scene, stats) => { var (s, t, foe) = Parried(scene, stats); s.Handle(Release, t); double from = t; while (s.MonsterParried(foe, t) && t < from + 30) t = Play(s, t, t + 0.01); return t - from; },
            ["parry's hit"] = (scene, stats) => Parried(scene, stats) is var (s, _, foe) ? Lost(s, foe) : 0,
            ["sprint speed"] = Still((s, t) => (int)WornStats.Call(s, "SprintPermyriad")! / 100.0), ["fire penetration of a hit"] = Still((s, t) => s.PlayerPenetration(Poe2DamageType.Fire, t)),
            ["aftershocks"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace), Roll = 0.5 }, stats, "LeapSlamPlayer"); UseGem(s, t); int hits = 0; double lost = Lost(s); for (double end = t + 5; t < end;) { t = Play(s, t, t + 0.01); if (Lost(s) != lost) { hits++; lost = Lost(s); } } return hits; },
            ["aftershocks as a bear"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = Talisman, Class = CharacterClass.Druid, Roll = 0.5 }, stats, "BearLandslidePlayer"); UseGem(s, t); int hits = 0; double lost = Lost(s); for (double end = t + 5; t < end;) { t = Play(s, t, t + 0.01); if (Lost(s) != lost) { hits++; lost = Lost(s); } } return hits; },
            ["combo from a strike"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(16), Also = "TempestBellPlayer" }, stats, "IceStrikePlayer"); UseGem(s, t); Play(s, t, t + 1); return s.PlayerSkills.Max(k => s.Combo(k.Id, t + 1)); },
            ["boosted slam hit"] = (scene, stats) => { var (s, t) = Boosted(scene, stats); s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), t); s.Handle(Release, t + 0.1); Play(s, t + 0.1, t + 2); return Lost(s); },
            ["boosted slam reach"] = (scene, stats) => { var (s, t) = Boosted(scene with { Targets = [.. Enumerable.Range(5, 90).Select(x => new Target(200 + x))] }, stats); s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 0, 0), t); s.Handle(Release, t + 0.1); Play(s, t + 0.1, t + 2); return Enumerable.Range(0, 90).Count(i => Lost(s, i) > 0); },
            ["blades standing"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("EarthrendPlayer").Weapons![0]), Also = "EarthrendPlayer" }, stats); int most = 0; for (int k = 0; k < 25; k++) { WornStats.Call(s, "TriggerBlade", InstanceGemsPoe2.GemSkillId(1), "EarthrendPlayer", (210 + k, 215), t); t = Play(s, t, t + 0.05); most = Math.Max(most, s.BuriedBlades.Count); } return most; },
            ["invoked hit"] = (scene, stats) => { var (s, t) = Enter(With(scene with { Also = "MetaElementalInvocationPlayer", Inner = "IceNovaPlayer", Roll = 0.5 }, ("spell_minimum_added_cold_damage", 1000), ("spell_maximum_added_cold_damage", 1000)), stats); t = Calls(s, t); Energise(s, t, 11, "EnergyOnFreeze"); double was = Lost(s); Calls(s, t); return Lost(s) - was; },
            ["electrocution a Voltaic Mark adds"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Bow), Also = "VoltaicMarkPlayer", Before = Calls }, stats); return s.ElectrocuteBuildupForTest(0, t) - 1; },
            ["charm charges spent"] = (scene, stats) => { var (s, t) = Enter(scene with { Charm = Thaws }, stats); int was = CharmCharges(s); s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, t); return was - CharmCharges(s); },
            ["charm charges from a unique kill"] = (scene, stats) => { var (s, t) = Enter(scene with { Charm = Thaws, Weapon = BaseOf(Mace), Targets = [new Target(Life: 1, Rarity: MonsterRarity.Unique)] }, stats); t = Thaw(s, t); int was = CharmCharges(s); Killing(0)(s, t); return CharmCharges(s) - was; },
            ["charm charges in ten seconds"] = (scene, stats) => { var (s, t) = Enter(scene with { Charm = Thaws }, stats); t = Thaw(s, t); int was = CharmCharges(s); Play(s, t, t + 10); return CharmCharges(s) - was; },
            ["charm lasts"] = (scene, stats) => { var (s, t) = Enter(scene with { Charm = Thaws }, stats); double from = t; s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, t); while (s.HasBuff(s.PlayerId, Thaws, t) && t < from + 30) t = Play(s, t, t + 0.01); return t - from; },
            ["fire resistance of a charm"] = (scene, stats) => { var (s, t) = Enter(scene with { Charm = Cools }, stats); WornStats.Call(s, "TriggerCharms", Poe2FlaskRules.CharmTrigger.FireDamage, t, null, null); return (int)WornStats.Call(s, "CharmResistance", Poe2DamageType.Fire, t)!; },
            ["mana from a charm"] = (scene, stats) => { var (s, t) = Enter(With(scene with { Charm = Thaws }, ("base_maximum_mana", 5000)), stats); s.SetPools(mana: 100); int was = s.PlayerMana; s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, t); return Math.Round(100.0 * (s.PlayerMana - was) / s.Sheet.MaximumMana, 1); },   // whole points of mana
            ["frozen, bear hit"] = (scene, stats) => { var (s, t) = Enter(With(scene, Heavy), stats, "BearMaulPlayer"); s.FreezeMonster(0, t + 60); double was = Lost(s); UseGem(s, t); Play(s, t, t + 2); return Lost(s) - was; },
            ["an Impale stores"] = (scene, stats) => { var (s, t) = Enter(scene, stats); Impale(s, t); return s.MonsterImpales(0, t)[^1]; },
            ["a spell's Impale stores"] = (scene, stats) => { var (s, t) = Enter(scene, stats); Impale(s, t, spell: true); return s.MonsterImpales(0, t)[^1]; },
            ["the most Impales"] = (scene, stats) => { var (s, t) = Enter(scene, stats); Impale(s, t, 100); return s.MonsterImpales(0, t).Count; },
            ["Impales extracted"] = (scene, stats) => { var (s, t) = Enter(scene, stats); Impale(s, t, 10); WornStats.Call(s, "ExtractImpale", 0, Poe2StartingSkills.WeaponAttackId, t, new List<byte[]>(), 0, false, false); return 10 - s.MonsterImpales(0, t).Count; },
            ["Decay inflicted"] = Cast("ContagionPlayer", 4, (s, t) => { double was = s.MonsterDecay(0); Play(s, t, t + 1); return s.MonsterDecay(0) - was; }),
            ["Decay passed on"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace), Targets = [new Target(Life: 1), new Target(215)] }, stats); Decays(s, 0, 100); Swing(s, t); return s.MonsterLife(0) == 0 ? s.MonsterDecay(1) : double.NaN; },
            ["the enemy's critical bonus"] = (scene, stats) => (Taken(Poe2DamageType.Physical)(scene, stats) / Taken(Poe2DamageType.Physical)(scene with { Foe = scene.Foe! with { Critical = 0 } }, stats) - 1) * 100,
            ["life leeched by a swing"] = (scene, stats) => Left(null, (s, _) => s.LeechLeft.Life, null, [.. Heavy, ("base_life_leech_from_physical_attack_damage_permyriad", 1000)])(scene with { Before = (s, t) => { t = scene.Before?.Invoke(s, t) ?? t; s.SetPools(life: 100); return t; } }, stats),
            ["bleeding from a swing"] = Left(null, (s, _) => s.MonsterSpellDot(0), null, [.. Heavy, ("base_chance_to_inflict_bleeding_%", 100)]),
            ["shock from a critical hit"] = Left("SparkPlayer", (s, t) => s.MonsterShockFactor(0, t) - 1, null, [Shocks, AlwaysCrits]),
            ["the enemy's critical chance"] = (scene, stats) => { var (s, t) = Enter(scene with { Targets = [], Foe = new Foe(1000, Critical: 500) }, stats); return s.MonsterCriticalChance(0, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777), t); },
            ["freeze on you, seconds"] = OnYou("frozen", (s, t) => s.PlayerFrozen(t)),
            ["heavy stun build-up lost in a second"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene, stats);
                var poise = (StunPoe2.Poise)typeof(InstanceSessionPoe2).GetField("_playerPoise", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
                // A parry holds the decay for two seconds after its end (active_skill_heavy_stun_decay_after_action_delay_ms).
                if (poise.NoDecayUntil > t) t = Play(s, t, poise.NoDecayUntil + 0.01);
                WornStats.Call(s, "SetPoiseDecay", t);
                (poise.Buildup, poise.LastHit) = (1000, t - 10);
                poise.Decay(1000, t);
                poise.Buildup = 1000;
                poise.Decay(1000, t + 1);
                return 1000 - poise.Buildup;
            },
            ["mace stun build-up, critical"] = Left(null, (s, _) => s.MonsterStunShare(0), Mace, ("attack_minimum_added_physical_damage", 100), ("attack_maximum_added_physical_damage", 100), AlwaysCrits),
            ["totem's first hit"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = StrongestOf(Mace) }, With(new Scene("", stats), ("global_no_attribute_requirements", 1)).Stats, "ShockwaveTotemPlayer"); UseGem(s, t); for (double end = t + 10; t < end && Lost(s) == 0;) t = Play(s, t, t + 1 / 30.0); return Lost(s); },
            ["shock chance"] = Chance("SparkPlayer", (s, t) => s.MonsterShockFactor(0, t) > 1, ("spell_minimum_added_lightning_damage", 3000), ("spell_maximum_added_lightning_damage", 3000)),
            ["mana flask charges from a rare kill"] = Charges(1, 2, Killing(0)), ["life flask charges in ten seconds"] = Charges(0, 2, (s, t) => Play(s, t, t + 10)),
            ["mana flask charges in ten seconds"] = Charges(1, 2, (s, t) => Play(s, t, t + 10)), ["life flask charges a drink"] = Charges(0, 1, (_, t) => t, used: true),
            ["mana flask charges a drink"] = Charges(1, 1, (_, t) => t, used: true), ["physical mana back in five seconds"] = ManaRecouped,
            ["life leech a second"] = Left("LightningArrowPlayer", (s, t) => { double was = s.LeechLeft.Life; Play(s, t, t + 0.2); return was - s.LeechLeft.Life; }, Bow, [.. Heavy, ("base_life_leech_from_physical_attack_damage_permyriad", 1000)]),
            ["fire spell critical chance"] = CriticalChance("FireballPlayer"), ["guard on a block"] = GuardOnBlock,
            ["another frenzy charge"] = AnotherCharge(ChargeTypePoe2.Frenzy), ["another power charge"] = AnotherCharge(ChargeTypePoe2.Power), ["ward"] = Still((s, _) => s.MaximumWard),
            ["fireball level"] = Level("FireballPlayer"), ["armour breaker level"] = Level("ArmourBreakerPlayer"), ["lightning arrow level"] = Level("LightningArrowPlayer"),
            ["trap hit"] = (scene, stats) => Hit("ConcussiveTrapThrowPlayer")(With(scene with { Weapon = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1" }, ("global_no_attribute_requirements", 1)), stats),
            ["electrocute build-up"] = Left("SparkPlayer", (s, _) => s.MonsterBars(0).Electrocute, null, ("base_lightning_damage_can_electrocute", 1)),
            ["pin build-up"] = Left("LightningArrowPlayer", (s, _) => s.MonsterPinShare(0), Bow, ("all_projectile_damage_can_pin", 1)),
            ["frost bomb uses"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene, stats, "FrostBombPlayer");
                int uses = 0;
                for (int k = 0; k < 5; k++)     // more than any has: one, a support's two, a node's and a ring's
                {
                    int had = s.SkillUsesLeft(InstanceGemsPoe2.GemSkillId(0), t) ?? 0;
                    UseGem(s, t);
                    t = Play(s, t, t + 0.9);
                    if ((s.SkillUsesLeft(InstanceGemsPoe2.GemSkillId(0), t) ?? 0) < had) uses++;
                }
                return uses;
            },
            ["glory in ten seconds"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene, stats);
                double had = s.Glory;
                Play(s, t, t + 10);
                return s.Glory - had;
            },
            ["energy from a kill"] = (scene, stats) =>
            {
                var (s, t) = Enter(scene, stats, "ArmourBreakerPlayer");
                for (int swings = 0; swings < 8 && s.MonsterLife(0) > 0; swings++) { UseGem(s, t); t = Play(s, t, t + 1.5); }
                return s.MonsterLife(0) == 0 ? s.EnergyOf(InstanceGemsPoe2.GemSkillId(1)) : double.NaN;
            },
            ["shield in a second"] = (scene, stats) =>
            {
                var (s, t) = Enter(With(scene, ("base_maximum_energy_shield", 20_000)), stats);
                s.SetPools(shield: 0, lostAt: t);
                for (double end = t + 30; t < end && s.PlayerEnergyShield == 0;) t = Play(s, t, t + 1 / 30.0);
                int before = s.PlayerEnergyShield;
                Play(s, t, t + 1);
                return s.PlayerEnergyShield - before;
            },
            ["presence"] = Still((s, _) => s.PresenceReach), ["attack seconds"] = Seconds(null), ["attack hit"] = Hit(null), ["earthquake hit"] = Hit("EarthquakePlayer", Mace), ["sunder hit"] = Hit("SunderPlayer", Mace), ["grenade hit"] = Hit("ExplosiveGrenadePlayer", 18),
            ["vine arrow hit"] = Hit("VineArrowPlayer", Bow), ["ice fragments hit"] = Hit("IceFragmentsPlayer"), ["flameblast hit"] = Hit("FlameblastPlayer"), ["shield charge hit"] = Hit("ShieldChargePlayer"),
            ["lightning spear hit"] = Hit("LightningSpearPlayer", 17), ["lightning arrow seconds"] = Seconds("LightningArrowPlayer", Bow), ["ice nova seconds"] = Seconds("IceNovaPlayer"), ["spark seconds"] = Seconds("SparkPlayer"),
            ["lightning arrow cost"] = Cost("LightningArrowPlayer", Bow), ["mark cost"] = Cost("FreezingMarkPlayer", Bow), ["fireball cost"] = Cost("FireballPlayer"),
            ["mace seconds"] = Seconds(null, Mace), ["flameblast seconds"] = Seconds("FlameblastPlayer"), ["bow seconds"] = Seconds(null, Bow), ["spell seconds"] = Seconds("FireballPlayer"),
        };

    /// <summary>What probes say of scenes alone, the same for every stat held against them: a test of many stats keeps one.</summary>
    public sealed class Alone
    {
        readonly System.Collections.Concurrent.ConcurrentDictionary<(string, Scene), Lazy<double>> _measured = new();
        public double Of(string probe, Scene scene) => _measured.GetOrAdd((probe, scene), _ => new(() => ProbeOf(probe)(scene, null))).Value;
    }

    /// <summary>The probe with the stat over the probe without it, both in the scene (NaN when either could not be measured).</summary>
    public static (double Without, double With) Measure(string probe, Scene scene, string stat, int value, Alone? alone = null) =>
        ((alone ?? new()).Of(probe, scene), ProbeOf(probe)(scene, new Dictionary<string, int> { [stat] = value }));
}
