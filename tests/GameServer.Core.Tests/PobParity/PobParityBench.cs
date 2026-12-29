using System.Reflection;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// Measures the quantities of the PoB comparison (<see cref="PobParityPoe2Tests"/>) on a real session: the loadout of a
/// case from the extracted game data, monsters of a thousand million life that stand still, and the client's own use and
/// release messages. What is measured is what happens to a monster or to the player's pools; never the server's formulas.
/// </summary>
sealed class PobParityBench
{
    public sealed record Skill(string Id, int Level, IReadOnlyList<string> Supports);

    public sealed record Case(string Name, string Group, string? Base, IReadOnlyList<Skill> Skills, IReadOnlyList<(string Stat, int Value)> Gear,
        IReadOnlyList<ushort> Nodes, bool FullMana, bool Hits, double Cast, IReadOnlyDictionary<string, double> Want);

    /// <summary>The case cannot be played on the server at all: a gem or passive it does not have, a refused use.</summary>
    public sealed class CannotMeasure(string why) : Exception(why);

    // ---- the fixture and the data ----

    static readonly Lazy<(string Pob, int Level, CharacterClass Class, Case[] Cases)> Expected = new(Read);

    public static string PobVersion => Expected.Value.Pob;

    public static IReadOnlyList<Case> Cases() => Expected.Value.Cases;

    public static string Fixture(string name) =>
        Path.Combine(Root(), "tests", "GameServer.Core.Tests", "PobParity", name);

    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GameServer.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the tests run outside the repository");
    }

    static (string, int, CharacterClass, Case[]) Read()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Fixture("expected.json")));
        var root = doc.RootElement;
        static IEnumerable<JsonElement> List(JsonElement e, string name) => e.TryGetProperty(name, out var list) ? list.EnumerateArray() : [];
        return (root.GetProperty("pob").GetString()!, root.GetProperty("level").GetInt32(), Enum.Parse<CharacterClass>(root.GetProperty("class").GetString()!),
        [
            .. root.GetProperty("cases").EnumerateArray().Select(c => new Case(c.GetProperty("name").GetString()!, c.GetProperty("group").GetString()!,
                c.TryGetProperty("base", out var b) ? b.GetString() : null,
                [.. List(c, "skills").Select(s => new Skill(s.GetProperty("id").GetString()!, s.GetProperty("level").GetInt32(), [.. List(s, "supports").Select(x => x.GetString()!)]))],
                [.. List(c, "gear").Select(g => (g.GetProperty("stat").GetString()!, g.GetProperty("value").GetInt32()))],
                [.. List(c, "nodes").Select(n => n.GetUInt16())], c.TryGetProperty("fullMana", out var full) && full.GetBoolean(), c.TryGetProperty("hits", out _), c.TryGetProperty("cast", out var cast) ? cast.GetDouble() : 0,
                c.GetProperty("want").EnumerateObject().ToDictionary(w => w.Name, w => w.Value.GetDouble()))),
        ]);
    }

    readonly Poe2Gems _gems;
    readonly Poe2Passives _passives;
    readonly Poe2PassiveTree _tree;
    readonly ILookup<string, Poe2Gems.Gem> _byEffect;

    PobParityBench(string data)
    {
        _gems = Poe2Gems.Load(Path.Combine(data, "gems.json"));
        _passives = Poe2Passives.Load(Path.Combine(data, "passives.json"), Path.Combine(data, "gold-respec-prices.json"));
        _tree = Poe2PassiveTree.Load(Path.Combine(data, "passive-tree.json"));
        _byEffect = _gems.Gems.ToLookup(g => g.Effect.Id);
    }

    /// <summary>Why the comparison does not run: it is asked for with POB_PARITY=1 and needs the extracted data. Null when it runs.</summary>
    public static string? SkipReason =>
        Environment.GetEnvironmentVariable("POB_PARITY") != "1" ? "Compares with Path of Building only with POB_PARITY=1 (scripts/pob-parity/README.md)."
        : Load() is null ? "The extracted game data (data/poe2, or the directory in POE2_TEST_DATA) is not there." : null;

    /// <summary>The bench on the extracted data, or null without it.</summary>
    public static PobParityBench? Load()
    {
        string data = Environment.GetEnvironmentVariable("POE2_TEST_DATA") is { Length: > 0 } other ? other : Path.Combine(Root(), "data", "poe2");
        return new[] { "gems.json", "supports.json", "passives.json", "gold-respec-prices.json" }.All(f => File.Exists(Path.Combine(data, f))) ? new(data) : null;
    }

    /// <summary>
    /// How far the server may be from PoB: whole points of damage and pools on both sides, PoB's durations rounded up to
    /// its server tick (0.033 s), the bench's own steps, and nothing else. <paramref name="seconds"/>: how long the damage over
    /// time of the case lasts.
    /// </summary>
    public static double Tolerance(string quantity, double pob, double seconds) => quantity switch
    {
        "hit" => 1 + 0.002 * pob,                                   // a roll and its multipliers in whole points
        "dot" => 1.1 / Math.Min(4, seconds) + 0.004 * pob,           // a whole point over its duration; that rounded up
        "seconds" or "curseDelay" => 0.034 + ServerTick,            // PoB rounds up to the tick; the bench looks every 0.01 s
        "time" => 0.004 + 0.003 * pob,
        "cooldown" => 0.001,                                        // both in whole ticks (Cooldown)
        "mana" or "life" or "maxMana" or "energyShield" => 1.01,    // rounded down or to the nearest
        "manaPerSecond" => 1 + 0.02 * pob,
        "manaRegen" or "lifeRegen" or "esRecharge" => 0.5 + 0.01 * pob,
        "esDelay" => 0.05,
        "radius" => 1.1,                                            // PoB rounds to a unit; cells are 1.09 units
        "critChance" => 0.02 * pob,
        "critMultiplier" => 0.02,
        "enemyDamage" or "enemySpeed" => 0.006,                     // whole percents
        _ => 0,                                                     // counts, Spirit
    };

    const double ServerTick = 0.033;

    // ---- the session ----

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/ParityRing", 1, "Parity Ring", 0x11223366, 1, 1, 1, 1, ["Base", "Mods"], ClassName: "Ring");
    static readonly (int X, int Y) Player = (200, 200), Enemy = (225, 200);
    static readonly uint First = InstanceGemsPoe2.FirstGemSkillId;
    const int EnemyLife = 1_000_000_000;
    static readonly Poe2ClientReach.Body EnemyBody = Poe2ClientReach.Body.Monster(3);

    // Every roll at the same place of its range: the lowest, the highest or, for a chance, the given one.
    sealed class At(double place, double chance = 0.9999) : SteadyRandom
    {
        public override int Next(int max) => Next(0, max);
        public override int Next(int min, int max) => min + (int)Math.Min(Math.Max(0, max - min - 1), place * (max - min));
        public override double NextDouble() => chance;
        protected override double Sample() => chance;
    }

    sealed class Chance(double value) : SteadyRandom
    {
        public override int Next(int max) => Next(0, max);
        public override int Next(int min, int max) => min + (int)(value * (max - min));
        public override double NextDouble() => value;
        protected override double Sample() => value;
    }

    InstanceSessionPoe2 World(Case c, (int X, int Y, int Life)[]? enemies = null, double roll = 0, double crit = 0.9999, params Skill[] more)
    {
        var skills = c.Skills.Concat(more).ToList();
        var saved = new List<int>();
        for (int slot = 0; slot < skills.Count; slot++)
        {
            saved.Add(Poe2Gems.Encode(Gem(skills[slot].Id).Row, skills[slot].Level, slot));
            for (int k = 0; k < skills[slot].Supports.Count; k++) saved.Add(Poe2Gems.EncodeSupport(Gem(skills[slot].Supports[k]).Row, 1, slot, k));
        }
        if (c.Nodes.FirstOrDefault(n => _passives.Find(n) is null) is not 0 and var unknown) throw new CannotMeasure($"no passive {unknown} on the server");
        var witch = Poe2Classes.Of(Expected.Value.Class);
        var starting = Poe2StartingSkills.For(witch);
        var player = new PlayerObjectPoe2(Player.X, Player.Y, Life: 100, Mana: 100, Experience: (uint)(Expected.Value.Level - 1) * 100 + 50, ClassRow: witch.Index,
            Skills: [.. starting, .. InstanceGemsPoe2.Skills(_gems, saved, InstanceGemsPoe2.HandOf(starting))]);
        // The item stats on a worn ring, a mod for each: the way a real item's reach the session.
        var mods = c.Gear.Select((g, i) => new Poe2ModTable.Mod(g.Stat + i, (ushort)(i + 1), g.Stat, Poe2ModTable.Prefix, 1, 0, [g.Stat + i], [new(g.Stat, g.Value, g.Value)], [("default", 1)])).ToList();
        var ring = new SavedItem(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Ring1Row), 0, 0, Ring.Hash, 1, Rarity: 2, Mods: [.. mods.Select(m => new SavedMod(m.Hash, [m.Stats[0].Max]))]);
        const string zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        var monsters = (enemies ?? [(Enemy.X, Enemy.Y, EnemyLife)]).Select(m => new Poe2Monster(zombie, 1736, 2,
            new MonsterObjectPoe2(m.X, m.Y, (uint)m.Life, MonsterObjectPoe2.BaseComponents), new Poe2Monsters.Variety(zombie, 1736, [], ObjectSize: EnemyBody.ObjectSize))).ToList();
        var s = new InstanceSessionPoe2(player, monsters: monsters, random: new At(roll, crit), levelStarts: [.. Enumerable.Range(0, 100).Select(i => (uint)(i * 100))],
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Ring.Id] = Ring }, items: [ring], mods: new Poe2ModTable(mods),
            gems: saved, gemTable: _gems, passives: c.Nodes.Select(n => Poe2Passives.Encode(n, 0)), passiveNodes: _passives)
            { CombatRules = true, CombatRandom = new Chance(crit), BonusSpirit = 1000 };
        s.SetUpPassiveRules(_tree, rules: false, ascendancy: true, damage: true);
        s.Handle(AreaGenerated, 0);
        s.SetPools(life: s._maximumLife);     // PoB's character is on full life; the tick makes the skills' records for it
        s.Tick(0);
        return s;
    }

    Poe2Gems.Gem Gem(string effect) => _byEffect[effect].FirstOrDefault() ?? throw new CannotMeasure($"no gem {effect} on the server");

    static FieldInfo Field(string name) => typeof(InstanceSessionPoe2).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"the session has no field {name} any more: change the bench");

    // When the pools last filled or were last struck: private, and nothing a client could ask.
    static readonly FieldInfo ManaRegenFrom = Field("_manaRegenFrom"), LastHit = Field("_lastHitAt");

    // The mana before a use: full, or under any "while on high mana" and above "on low mana", but enough.
    static int Fill(InstanceSessionPoe2 s, bool full)
    {
        int mana = s._maximumMana;
        if (!full) mana = Math.Max(mana * 6 / 10, Math.Min(mana - 1, 650));
        return s._playerMana = mana;
    }

    static byte[] UseAt(uint skill, uint? target, int x, int y) => Convert.FromHexString("01A500" + skill.ToString("X8") + (target is uint t ? "0400FF08" + t.ToString("X8") : "0400FF00")
        + x.ToString("X8") + y.ToString("X8"));

    // The client's use message of the skill in a slot, and the button let go. False: the server refused it.
    static bool Use(InstanceSessionPoe2 s, Case c, int slot, double now, bool hold = false, bool ground = false, int target = 0)
    {
        Fill(s, c.FullMana);
        var at = ground ? Enemy : s.MonsterCell(target, now);
        var sent = s.Handle(ground ? UseAt(InstanceGemsPoe2.GemSkillId(slot), null, at.X - Player.X, at.Y - Player.Y) : UseAt(InstanceGemsPoe2.GemSkillId(slot), s.MonsterId(target), at.X, at.Y), now);
        if (!hold) s.Handle(InstanceCombatPoe2Tests.Release, now);
        return sent.Count > 0;
    }

    static readonly byte[] Started = InstanceSkillsPoe2.ActionStarted(0, 0, 0, 0, 0, 0, 0)[..2];

    static bool Starts(IEnumerable<byte[]> sent) => sent.Any(m => m.AsSpan().StartsWith(Started));

    static void Run(InstanceSessionPoe2 s, double from, double to, double step = 0.033) { for (double t = from; t < to; t += step) s.Tick(t); }

    // ---- what a damage skill does ----

    const double Main = 3;      // the main skill's use: by then the curses cast at 0.1 s have landed

    sealed record Track(IReadOnlyList<(double T, int Life)> Points, double Before);

    // The enemy's life through the main skill's use, after the case's other skills (its curses).
    Track Follow(Case c, double roll, double crit, bool hold, double seconds)
    {
        var s = World(c, roll: roll, crit: crit);
        for (int k = 1; k < c.Skills.Count; k++)
            if (!Use(s, c, k, 0.1 + 0.8 * (k - 1))) throw new CannotMeasure($"the server refuses {c.Skills[k].Id}");
        Run(s, 0.133, 2);
        int start = s.MonsterLife(0);
        Run(s, 2, Main);
        double before = start - s.MonsterLife(0);   // a second of what the curses do by themselves
        if (!Use(s, c, 0, Main, hold)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        var points = new List<(double, int)> { (Main, s.MonsterLife(0)) };
        for (double t = Main + 0.01; t < Main + seconds; t += 0.01)
        {
            if (hold || c.FullMana) Fill(s, true);   // PoB's full mana is after the cost
            s.Tick(t);
            if (s.MonsterLife(0) != points[^1].Item2) points.Add((t, s.MonsterLife(0)));
        }
        return new(points, before);
    }

    // The hit lands before anything its debuff does.
    static double FirstLoss(Track track) => track.Points.Count < 2 ? 0 : track.Points[0].Life - track.Points[1].Life;

    double Hit(Case c, double crit = 0.9999) => (FirstLoss(Follow(c, 0, crit, false, 2.5)) + FirstLoss(Follow(c, 1, crit, false, 2.5))) / 2;

    // Damage over time a second: the steady loss of a channel; else all it takes over its duration.
    double Dot(Case c, bool channel)
    {
        var track = Follow(c, 0, 0.9999, channel, channel ? 5 : 16);
        var p = track.Points;
        int first = c.Hits ? 1 : 0;   // the point after the hit is where the damage over time starts
        if (p.Count < first + 2) return 0;
        if (!channel) return (p[first].Life - p[^1].Life) / DotSeconds(c) - track.Before;
        if (p.Count < 6) return 0;
        var (a, b) = (p[2], p[^2]);     // away from both ends
        return (a.Life - b.Life) / (b.T - a.T) - track.Before;
    }

    // How long it goes on at its steady rate. A few points a second say little of that, so the player deals far more here.
    double DotSeconds(Case c)
    {
        var p = Follow(c with { Gear = [.. c.Gear, ("spell_damage_+%", 50_000)] }, 0, 0.9999, false, 16).Points;
        int first = c.Hits ? 1 : 0;
        if (p.Count < first + 4) return 0;
        var (a, b) = (p[first + 1], p[^2]);
        double rate = (a.Life - b.Life) / (b.T - a.T);
        return (p[first].Life - p[^1].Life) / rate;
    }

    double CastTime(Case c)
    {
        const double step = 0.002;
        var s = World(c);
        double first = 0.1;
        if (!Use(s, c, 0, first, hold: true)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        int casts = 0;
        for (double t = first + step; t < 12; t += step)
        {
            Fill(s, c.FullMana);
            if (Starts(s.Tick(t)) && ++casts == 3) return (t - first) / 3 - step / 2;
        }
        return double.NaN;
    }

    double Cooldown(Case c)
    {
        var s = World(c);
        if (!Use(s, c, 0, 0.1, ground: true)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        for (double t = 0.11; t < 40; t += 0.01)
        {
            bool started = Starts(s.Tick(t));    // a press waits for the action in progress
            Fill(s, c.FullMana);
            // The server takes a press a little early for the way to it; PoB rounds a cooldown up to the game's tick.
            if (started || Starts(s.Handle(UseAt(First, null, 25, 0), t)))
                return Math.Ceiling((t - 0.1 + SkillCooldownsPoe2.Grace) / ServerTick - 0.01) * ServerTick;
            s.Handle(InstanceCombatPoe2Tests.Release, t);
        }
        return double.NaN;
    }

    double ManaCost(Case c)
    {
        var s = World(c);
        s.Tick(0.05);
        int before = s._playerMana = s._maximumMana;
        s.Handle(UseAt(First, s.MonsterId(0), Enemy.X, Enemy.Y), 0.1);
        return before - s.PlayerMana;
    }

    double ManaPerSecond(Case c) => ManaSpent(c, use: true) - ManaSpent(c, use: false);     // less what a passive takes all the time

    double ManaSpent(Case c, bool use)
    {
        var s = World(c);
        s.Tick(0.05);
        if (use && !Use(s, c, 0, 0.1, hold: true)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        double spent = 0;
        for (double t = 0.11; t < 4.1; t += 0.01)
        {
            int before = Fill(s, true);
            ManaRegenFrom.SetValue(s, t);   // nothing comes back in this tick
            s.Tick(t);
            spent += before - s.PlayerMana;
        }
        return spent / 4;
    }

    // ---- how far and how many ----

    // Enemies round the target at growing distances (a cell and less apart), and which of them the skill reached.
    double Radius(Case c, double pob)
    {
        double cells = InstanceSessionPoe2.AreaCells(pob);
        var ring = Lattice(Math.Max(3, cells * 0.45), Math.Max(12, cells * 1.9));
        bool curse = Gem(c.Skills[0].Id).Effect.Is("AppliesCurse") || c.Want.ContainsKey("curseDelay");
        bool contagion = c.Skills[0].Id == "ContagionPlayer";
        // A Contagion reaches the others when its enemy dies of it; anything else strikes them at once.
        var enemies = new List<(int, int, int)> { (Enemy.X, Enemy.Y, contagion ? 1 : EnemyLife) };
        enemies.AddRange(ring.Select(r => (Enemy.X + r.X, Enemy.Y + r.Y, EnemyLife)));
        var s = World(c, [.. enemies]);
        if (!Use(s, c, 0, 0.1, ground: curse)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        var reached = new HashSet<int>();
        for (double t = 0.133; t < 5; t += 0.033)
        {
            s.Tick(t);
            for (int i = 1; i < enemies.Count; i++)
                if (curse ? s.MonsterDebuffs(i, t).Count > 0 : s.MonsterLife(i) < EnemyLife) reached.Add(i);
        }
        if (reached.Count == 0) return 0;
        int last = reached.Max();
        double at = Distance(ring[last - 1]), next = last < ring.Count ? Distance(ring[last]) : at;
        // The server adds a fixed slack to every radius for the error of its walk estimates; the monsters here stand still.
        double slack = curse ? InstanceSessionPoe2.AreaSlack : InstanceSessionPoe2.SpellSlack;
        // It counts to the edge of an enemy's body, PoB to its middle.
        return ((at + next) / 2 - slack - EnemyBody.TargetingSize) / InstanceSessionPoe2.CellsPerAreaUnit;
    }

    static double Distance((int X, int Y) p) => Math.Sqrt(p.X * p.X + p.Y * p.Y);

    // Cells on one side of the target (away from the player), one for each distance, sorted by it.
    static List<(int X, int Y)> Lattice(double from, double to)
    {
        var all = new List<(int X, int Y)>();
        for (int x = 0; x <= to; x++) for (int y = 0; y <= to; y++) if (Distance((x, y)) is var d && d >= from && d <= to) all.Add((x, y));
        var picked = new List<(int X, int Y)>();
        double step = Math.Max(0.25, (to - from) / 110);
        foreach (var p in all.OrderBy(Distance)) if (picked.Count == 0 || Distance(p) >= Distance(picked[^1]) + step) picked.Add(p);
        return picked;
    }

    int Damaged(InstanceSessionPoe2 s, int count) => Enumerable.Range(0, count).Count(i => s.MonsterLife(i) < EnemyLife);

    // How many projectiles leave: an arc of enemies round the player takes one each, all at the same distance.
    double Projectiles(Case c)
    {
        var arc = Enumerable.Range(-20, 41).Select(k => k * 4 * Math.PI / 180).Select(a => ((int)Math.Round(Player.X + 40 * Math.Cos(a)), (int)Math.Round(Player.Y + 40 * Math.Sin(a)), EnemyLife)).ToArray();
        var s = World(c, arc);
        if (!Use(s, c, 0, 0.1, target: 20)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        int most = 0;
        for (double t = 0.133; t < 6; t += 0.033) { s.Tick(t); most = Math.Max(most, Damaged(s, arc.Length)); }
        return most;
    }

    // How many enemies one projectile strikes in turn, among enough of them off its first line.
    double Chained(Case c)
    {
        (int X, int Y, int Life)[] pack = [.. new[] { (225, 200), (235, 212), (235, 188), (248, 206), (248, 194), (238, 222), (238, 178), (258, 214), (258, 186) }.Select(p => (p.Item1, p.Item2, EnemyLife))];
        var s = World(c, pack);
        if (!Use(s, c, 0, 0.1)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        Run(s, 0.133, 6);
        return Damaged(s, pack.Length);
    }

    // ---- critical hits ----

    double CritChance(Case c)
    {
        double plain = Hit(c), low = 0, high = 1;
        if (plain <= 0 || Hit(c, 0) <= plain * 1.05) return 0;
        for (int k = 0; k < 12; k++)
        {
            double mid = (low + high) / 2;
            if (Hit(c, mid) > plain * 1.05) low = mid; else high = mid;
        }
        return (low + high) / 2 * 100;
    }

    // ---- curses ----

    sealed record Curse(double Lands, double Seconds, double Speed, double Damage);

    Curse Cursed(Case c)
    {
        var s = World(c);
        if (!Use(s, c, 0, 0.1)) throw new CannotMeasure($"the server refuses {c.Skills[0].Id}");
        double lands = double.NaN, until = 0, speed = 1, damage = 1;
        for (double t = 0.11; t < 25; t += 0.01)
        {
            s.Tick(t);
            if (s.MonsterDebuffs(0, t).Count == 0) { if (double.IsNaN(lands)) continue; break; }
            if (double.IsNaN(lands)) (lands, speed, damage) = (t, s.MonsterActionSpeed(0, t), s.MonsterDamageMore(0, t));
            until = t;
        }
        return double.IsNaN(lands) ? throw new CannotMeasure("the curse never lands") : new(lands - 0.1, until - lands + 0.01, speed, damage);
    }

    // From the use to the landing. When in the cast a curse leaves is the client's animation, which PoB does not know:
    // anything between the start and the end of the cast is as PoB says.
    double CurseDelay(Case c, double pob)
    {
        double lands = Cursed(c).Lands, cast = c.Cast;
        return lands < pob ? lands : Math.Max(pob, lands - cast);
    }

    double CurseLimit(Case c)
    {
        string[] curses = ["DespairPlayer", "TemporalChainsPlayer", "EnfeeblePlayer", "VulnerabilityPlayer"];
        var s = World(c, more: [.. curses.Select(id => new Skill(id, 17, []))]);
        for (int k = 0; k < curses.Length; k++)
        {
            double at = 0.1 + 0.9 * k;
            if (!Use(s, c, c.Skills.Count + k, at)) throw new CannotMeasure($"the server refuses {curses[k]}");
            Run(s, at + 0.033, at + 0.9);
        }
        Run(s, 3.7, 5.5);
        return s.MonsterDebuffs(0, 5.5).Count;
    }

    // ---- the player ----

    // How fast a pool set to `from` fills, from its first change to its last within two seconds, and when it begins.
    (double PerSecond, double Begins) Fills(Case c, Action<InstanceSessionPoe2, int> set, int from, Func<InstanceSessionPoe2, int> read)
    {
        var s = World(c);
        s.Tick(0.05);
        s.Tick(0.1);
        set(s, from);
        LastHit.SetValue(s, 0.1);
        var gains = new List<(double T, int Value)>();
        int at = from;
        for (double t = 0.11; t < 14 && (gains.Count == 0 ? t < 14 : t < gains[0].T + 2); t += 0.01)
        {
            s.Tick(t);
            if (read(s) == at) continue;
            gains.Add((t, at = read(s)));
        }
        if (gains.Count < 2) return (0, double.NaN);
        return ((gains[^1].Value - gains[0].Value) / (gains[^1].T - gains[0].T), gains[0].T - 0.1);
    }

    /// <summary>What the server makes of a case's quantity. <paramref name="pob"/> only places the enemies of a radius, the bound of a
    /// curse's delay and whether a pool is watched from full or from empty.</summary>
    public double Measure(Case c, string quantity, double pob) => quantity switch
    {
        "hit" => Hit(c),
        "critChance" => CritChance(c),
        "critMultiplier" => Hit(c, 0) / Hit(c),
        "dot" => Dot(c, channel: c.Want.ContainsKey("manaPerSecond")),
        "seconds" => c.Want.ContainsKey("curseDelay") || !c.Want.ContainsKey("dot") ? Cursed(c).Seconds : DotSeconds(c),
        "mana" => ManaCost(c),
        "manaPerSecond" => ManaPerSecond(c),
        "time" => CastTime(c),
        "cooldown" => Cooldown(c),
        "radius" => Radius(c, pob),
        "projectiles" => Projectiles(c),
        "chained" => Chained(c),
        "curseDelay" => CurseDelay(c, pob),
        "curseLimit" => CurseLimit(c),
        "enemySpeed" => Cursed(c).Speed,
        "enemyDamage" => Cursed(c).Damage,
        "life" => World(c).Sheet.MaximumLife,
        "maxMana" => World(c).Sheet.MaximumMana,
        "energyShield" => World(c).Sheet.MaximumEnergyShield,
        "manaRegen" => Fills(c, (s, v) => s._playerMana = v, pob < 0 ? World(c).Sheet.MaximumMana : 0, s => s.PlayerMana).PerSecond,   // a loss from full
        "lifeRegen" => Fills(c, (s, v) => s._playerLife = v, 1, s => s.PlayerLife).PerSecond,
        "esRecharge" => Fills(c, (s, v) => s._playerEnergyShield = v, 0, s => s.PlayerEnergyShield).PerSecond,
        "esDelay" => Fills(c, (s, v) => s._playerEnergyShield = v, 0, s => s.PlayerEnergyShield).Begins,
        "spirit" => Spirit(c),
        _ => throw new InvalidOperationException($"the bench cannot measure {quantity}"),
    };

    double Spirit(Case c)
    {
        var s = World(c);
        Run(s, 0.03, 2);
        return s.SpiritReserved;
    }
}
