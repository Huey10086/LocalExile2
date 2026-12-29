using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Projectiles against a body nearer than the place they start at. The client starts a projectile at the hand of the clip (up to
/// 8 cells ahead), never sweeps the way there, and asks once, as it makes the projectile, who stands in the cell it starts in
/// (0x141cfe174: 0x141d12260), with that body's own size alone; every later cell with the projectile's size too.
/// Game_POE2_NEAR_SHOTS names a file for the whole table (players' skills, then monsters').</summary>
[Collection(SharedState.Name)]
public class NearProjectilesPoe2Tests(ITestOutputHelper output) : SkillSurveyKitPoe2
{
    static readonly int[] Distances = [2, 4, 5, 6, 8];
    static readonly Regex Shot = new(@"^lab-shot (\S+) actor (\d+) late (\S+) from ([^,]+),(\S+) way \S+ speed (\S+)$");

    // Open ground: without a grid the start is not walked out from the caster (SpawnWalk), as it always is in an area.
    static readonly (byte[] Cells, int Width, int Height) Open = ([.. Enumerable.Repeat((byte)255, 600 * 600)], 600, 600);

    static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    static InstanceSessionPoe2 World(Poe2Gems.Gem gem, int cells)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), [new(gem.Hash, gem.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel), 0), .. Socketed(gem)],
            [Still(200 + cells, 200, Many) with { Variety = ItemWorldPoe2.ZombieBody }], new Middle(0.5));   // a body: without one its size is 0
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.ShotGrid = Open;
        if (WeaponFor(gem) is { Length: > 0 } weapon)
            s.Arrange("wear", 0.01, weapon.Contains("/Shields/") && BaseOf(5) is { } mace ? mace + " + " + weapon : weapon);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    // One use at the only target: how far ahead the first projectile started (cells), when it left and when the first hit fell.
    static (double? Start, double? Left, double? Hit) Play(Poe2Gems.Gem gem, int cells, double step = 0.005)
    {
        var s = World(gem, cells);
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        double t = 0.01;
        for (; t < 0.5; t += Frame) s.Tick(t);
        foreach (var charge in Enum.GetValues<ChargeTypePoe2>()) s.GainCharges(charge, 3, t);
        s.FillGlory(t);
        Fuel.Invoke(s, [1_000]);
        SkillsEastWorldPoe2.GiveCombo(s, skill, 20, t);
        double? start = null, left = null, hit = null;
        double now = t;
        s.MonsterTrace = line =>
        {
            if (left is null && Shot.Match(line) is { Success: true } a)
                (start, left) = (Math.Sqrt(Math.Pow(N(a.Groups[4].Value) - 200, 2) + Math.Pow(N(a.Groups[5].Value) - 200, 2)), now - N(a.Groups[3].Value) / 1000);
            else if (line.StartsWith("lab-hit ", StringComparison.Ordinal)) hit ??= now;
        };
        double begun = t, release = t + (gem.Is("Channel") ? 1.2 : 0.05);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 200 + cells, 200), t);
        bool held = true;
        for (; t < begun + 4 && hit is null; t += step)
        {
            now = t;
            if (held && t >= release) { s.Handle(Release, t); held = false; }
            s.Tick(t);
        }
        return (start, left, hit);
    }

    [Theory]
    [InParts(3)]
    [Trait("Speed", "Slow")]
    public void The_table_of_the_players_skills_that_start_far_ahead(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        bool whole = Environment.GetEnvironmentVariable("Game_POE2_NEAR_SHOTS") is { Length: > 0 };
        if (whole && part > 0) return;                   // the first part writes the whole
        var every = Player().ToList();
        var gems = InPartsAttribute.Of(every, part, parts, whole);
        var rows = new string?[gems.Count];
        Parallel.For(0, gems.Count, i =>
        {
            try
            {
                // Where it starts is asked with nobody near: a body in the way may pull the start back.
                var free = Play(gems[i], 40);
                if (free.Start is not > 4) return;
                var near = Distances.Select(d => Play(gems[i], d)).ToList();
                bool check = gems[i].Effect.Sets?.Any(x => x.Flags.Contains("check_for_targets_between_initiator_and_projectile_source")) == true;
                rows[i] = FormattableString.Invariant($"player\t{gems[i].Name}\t{gems[i].Effect.Id}\t{free.Start:0.#}\t{(check ? "looks back" : "")}\t") + string.Join("\t", near.Select(n => n.Left is null ? n.Hit is null ? "no shot" : "hit, no shot" : n.Hit is null ? "miss" : "hit"));
            }
            catch (Exception e) { rows[i] = $"player\t{gems[i].Name}\t{gems[i].Effect.Id}\tfailed: {e.GetType().Name}"; }
        });
        var found = rows.OfType<string>().ToList();
        Append("whose\tname\teffect\tstart_cells\tflag\tat_2\tat_4\tat_5\tat_6\tat_8", found);
        // Fireball and Frostbolt start 8 cells ahead and do not look back: a body of size 3 is struck from 5 cells on, as the client's code has it (PORTING-POE2.md).
        foreach (string id in new[] { "FireballPlayer", "FrostboltPlayer" })
        {
            Assert.Contains(every, g => g.Effect.Id == id);
            if (!gems.Any(g => g.Effect.Id == id)) continue;             // another part has it
            Assert.EndsWith("miss\tmiss\thit\thit\thit", Assert.Single(found, r => r.Contains($"\t{id}\t")));
        }
    }

    static void Append(string head, IEnumerable<string> rows)
    {
        if (Environment.GetEnvironmentVariable("Game_POE2_NEAR_SHOTS") is not { Length: > 0 } file) return;
        lock (Shot) File.AppendAllText(file, new StringBuilder(head).Append('\n').AppendJoin('\n', rows).Append('\n').ToString());
    }

    // ---- monsters ----

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const int X = 400, Y = 400;     // the monster; the player stands to its left

    sealed class Zero() : SteadyRandom(0)
    {
        public override double NextDouble() => 0;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    static string? Data()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "monster-skills.json"))) root = Path.GetDirectoryName(root)!;
        return root.Length > 3 ? Path.Combine(root, "data", "poe2") : null;
    }

    // One use of a monster's shot at a player `cells` away: how far from the monster the first projectile started, when it left and when it hit.
    static (double? Start, double? Left, double? Hit, int First) Shoot(Poe2Monster m, int cells, Poe2AnimationClips clips, double step = 0.02)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: X - cells, GridY: Y, Life: 500_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [m], random: new Zero())
            { AnimationClips = clips, MonsterSkillsEnabled = true, ShotGrid = Open };
        double? start = null, left = null;
        int first = 0;
        double t = 0;
        s.MonsterVolleyReleased = (_, flights) =>
        {
            if (left is not null || flights.Count == 0) return;
            var f = flights[0];
            (start, left) = (Math.Sqrt(Math.Pow(f.Start.X - X, 2) + Math.Pow(f.Start.Y - Y, 2)), t);
            first = X - f.Start.X;
        };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        for (; t < 6; t += step)
        {
            foreach (byte[] b in s.Tick(t))
                if (b[0] == 0x01 && b[1] == 0xcd && (b[15] & 0x20) != 0) return (start, left, t, first);
            if (left is { } gone && t > gone + 1.5) break;
        }
        return (start, left, null, first);
    }

    static IEnumerable<(string Name, string Id, string Effect, Poe2Monster Monster)> Shooters(string data)
    {
        string In(string file) => Path.Combine(data, file);
        var skills = Poe2MonsterSkills.Load(In("monster-skills.json"));
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, known) in File.Exists(In(file)) ? Poe2Monsters.Load(In(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                var v = known with { MovementSpeed = 0, MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                var bare = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(X, Y, 100_000, MonsterObjectPoe2.BaseComponents), v,
                    new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1));
                if (skills.Find(id) is not { } entry || Poe2MonsterSkills.Build(entry, bare) is not { } kit) continue;
                foreach (var move in kit.Moves.Where(m => m is { Kind: MonsterMoveKind.Projectile, Shot.Volley: not null }))
                    yield return (known.Name ?? id, id, move.HitEffect ?? move.Effect,
                        bare with { Kit = kit with { Moves = [move with { CooldownSeconds = 1000, Basic = false, MinCells = 0 }], KeepsDistance = false } });
            }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_table_of_the_monsters_shots_that_start_far_ahead()
    {
        if (Data() is not { } data) return;
        var clips = Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json"));
        var all = Shooters(data).DistinctBy(x => (x.Id, x.Effect)).ToList();
        var rows = new string?[all.Count];
        Parallel.For(0, all.Count, i =>
        {
            var (name, id, effect, monster) = all[i];
            try
            {
                var free = Shoot(monster, 30, clips);
                if (free.Start is null) free = Shoot(monster, 12, clips);
                if (free.Start is not > 4) return;
                var near = Distances.Select(d => Shoot(monster, d, clips)).ToList();
                rows[i] = FormattableString.Invariant($"monster\t{name}\t{id}:{effect}\t{free.Start:0.#}\t\t") + string.Join("\t", near.Select(n => n.Left is null ? n.Hit is null ? "no shot" : "hit, no shot" : n.Hit is null ? "miss" : "hit"));
            }
            catch (Exception e) { rows[i] = $"monster\t{name}\t{id}:{effect}\tfailed: {e.GetType().Name}"; }
        });
        var found = rows.OfType<string>().ToList();
        output.WriteLine($"{all.Count} shots, {found.Count} start more than 4 cells ahead");
        Append("whose\tname\teffect\tstart_cells\tflag\tat_2\tat_4\tat_5\tat_6\tat_8", found);
        Assert.NotEmpty(all);
    }

    // ---- the cell it starts in ----

    /// <summary>A body that holds the cell a spell's projectile starts in is struck as the projectile is made, not a step later.</summary>
    [Theory]
    [InlineData("FireballPlayer")]
    [InlineData("FrostboltPlayer")]
    public void A_spell_strikes_who_stands_where_it_starts_as_it_leaves(string skill)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        if (Player().FirstOrDefault(g => g.Effect.Id == skill) is not { } gem) return;
        // Seven cells away: the start is walked to the cell before the aim's, one cell from the body's middle.
        var (_, left, hit) = Play(gem, 7, 0.0002);
        double ms = (Assert.NotNull(hit) - Assert.NotNull(left)) * 1000;
        output.WriteLine(FormattableString.Invariant($"{skill}: {ms:0.00} ms after it left"));
        Assert.InRange(ms, -0.01, 0.5);
    }

    /// <summary>The start asks for the body's own size, each later cell for the projectile's too (0x141d12470: 1; 0x1420f4d27: its size + 1).</summary>
    [Fact]
    public void The_start_asks_for_the_body_alone_and_a_step_for_the_projectile_too()
    {
        Assert.True(Poe2Projectiles.StartTouches((100, 100), (101, 100), 2));
        Assert.False(Poe2Projectiles.StartTouches((100, 100), (102, 100), 2));
        Assert.True(Poe2Projectiles.Touches((100, 100), 2, (103, 100), 2));
        Assert.False(Poe2Projectiles.Touches((100, 100), 2, (104, 100), 2));
    }
}
