using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>Every monster skill of the data that releases several projectiles, against a player who stands still: how often one use hits him
/// (<see cref="VolleyHitsPoe2"/>). Each contact event of the clip is a release with a hit list of its own, also several of one moment:
/// Rootdredge's spell_projectile_01 has five at 1178 ms, and his three shells leave one at each of the first three.
/// LE2_VOLLEY_REPORT writes the table.</summary>
[Collection(SharedState.Name)]
public class MonsterVolleySurveyPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const int X = 400, Y = 400;     // the monster; the player stands to its left

    // Every roll 0: a move is ready at once.
    sealed class Zero() : SteadyRandom(0)
    {
        public override double NextDouble() => 0;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "monster-skills.json"))) root = Path.GetDirectoryName(root)!;
        return root.Length > 3 ? Path.Combine(root, "data", "poe2") : null;
    }

    // One use: its releases that let at least one projectile go, how many of their projectiles hit the player, and what broke the rule.
    sealed record Used(int Projectiles, int Releases, int Hits, string? Wrong);

    static Used Use(Poe2Monster m, int cells, Poe2AnimationClips clips, bool each)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: X - cells, GridY: Y, Life: 500_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [m], random: new Zero())
            { AnimationClips = clips, MonsterSkillsEnabled = true };
        var releases = new List<HashSet<(int Sequence, int Clone)>>();
        s.MonsterVolleyReleased = (sequence, flights) =>
        {
            if (flights.Count > 0) releases.Add([.. flights.Select(f => ((int)sequence, (int)f.CloneIndex))]);
        };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var hits = new List<(int Sequence, int Clone)>();
        for (double t = 0; t < 10; t += 0.02)
            // Only a projectile's hits (kind bit 0x20, its action's detached clone): Azarian's plain blow reaches as far as his rubble.
            foreach (byte[] b in s.Tick(t))
                if (b[0] == 0x01 && b[1] == 0xcd && (b[15] & 0x20) != 0) hits.Add((b[16] << 8 | b[17], b[18]));
        string? wrong = null;
        if (hits.Count(h => releases.Count(r => r.Contains(h)) != 1) is > 0 and var strange) wrong = $"{strange} hits name no projectile of one release";
        else if (hits.Count != hits.Distinct().Count()) wrong = "a projectile hits twice";
        else if (!each && releases.Max(r => (int?)hits.Count(r.Contains)) > 1)
            wrong = $"hits of each release: {string.Join(" ", releases.Select(r => hits.Count(r.Contains)))}";
        return new(releases.Sum(r => r.Count), releases.Count, hits.Count, wrong);
    }

    [Theory]
    [InParts(7)]
    public void One_release_hits_the_player_at_most_once(int part, int parts)
    {
        if (Root() is not { } data) return;
        string In(string file) => Path.Combine(data, file);
        var (skills, clips) = (TablesPoe2.Skills(In("monster-skills.json")), TablesPoe2.Clips(In("animation-clips.json")));
        bool was = VolleyHitsPoe2.Enabled;
        var rows = new SortedDictionary<(string Skill, string Monster), (string? Name, int Projectiles, int Releases, int Old, int New)>();
        var wrong = new List<string>();
        string? path = Environment.GetEnvironmentVariable("LE2_VOLLEY_REPORT") is { Length: > 0 } report ? report : null;
        if (path is not null && part > 0) return;        // the first part writes the whole
        // Every skill of every monster once, looked for first: a part takes its share.
        var all = new List<((string Skill, string Monster) Key, Poe2Monsters.Variety Known, Poe2Monsters.Variety V, Poe2Monster Bare, MonsterKit Kit, MonsterMove Move)>();
        try
        {
            foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
                foreach (var (id, known) in File.Exists(In(file)) ? TablesPoe2.Varieties(In(file)) : new Dictionary<string, Poe2Monsters.Variety>())
                {
                    var v = known with { MovementSpeed = 0, MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                    var bare = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(X, Y, 100_000, MonsterObjectPoe2.BaseComponents), v,
                        new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1));
                    if (skills.Find(id) is not { } entry || Poe2MonsterSkills.Build(entry, bare) is not { } kit) continue;
                    foreach (var move in kit.Moves.Where(m => m is { Kind: MonsterMoveKind.Projectile, Shot.Volley.Count: > 1 }))
                    {
                        // The same skill on another monster is another clip, with other contacts.
                        var key = (move.HitEffect ?? move.Effect, id);
                        if (all.All(a => a.Key != key)) all.Add((key, known, v, bare, kit, move));
                    }
                }
            foreach (var (key, known, v, bare, kit, move) in InPartsAttribute.Of(all, part, parts, whole: path is not null))
            {
                var volley = move.Shot!.Volley!;
                // Once, and before its swing, which reaches as far as the Constricted Spitter's shot without a cooldown does.
                var monster = bare with { Kit = kit with { Moves = [move with { CooldownSeconds = 1000, Basic = false }], KeepsDistance = false } };
                int least = Math.Max(v.Body.Size + 5, (int)Math.Ceiling(move.MinCells)), most = Math.Max(least, (int)Math.Min(move.MaxCells, 60));
                var row = (known.Name, Projectiles: 0, Releases: 0, Old: 0, New: 0);
                foreach (int cells in Enumerable.Range(0, 1 + (most - least) / 6).Select(k => least + 6 * k).Append(most).Distinct())
                {
                    VolleyHitsPoe2.Enabled = false;
                    var alone = Use(monster, cells, clips, each: true);
                    VolleyHitsPoe2.Enabled = true;
                    var together = Use(monster, cells, clips, volley.CanShotgun);
                    row = (row.Name, Math.Max(row.Projectiles, together.Projectiles), Math.Max(row.Releases, together.Releases),
                        Math.Max(row.Old, alone.Hits), Math.Max(row.New, together.Hits));
                    string at = $"{known.Name} {key} at {cells}: ";
                    if (alone.Wrong is { } first) wrong.Add($"{at}each alone, {first}");
                    if (together.Wrong is { } second) wrong.Add(at + second);
                    // A volley shared out over the contacts is one volley in all, less what the client's own share leaves out: the one more
                    // goes by the projectiles fired, not the contacts (Poe2MonsterVolley.CountAt; 21 over 12 contacts are 17).
                    int whole = 0;
                    for (int c = 0; c < together.Releases; c++) whole += volley.CountAt(together.Releases, whole);
                    if (volley.Distributes && together.Releases > 0 && together.Projectiles != whole)
                        wrong.Add($"{at}{together.Projectiles} projectiles of {whole}");
                }
                if (row.Releases == 0) wrong.Add($"{known.Name} {key}: never used");
                rows[key] = row;
            }
        }
        finally
        {
            VolleyHitsPoe2.Enabled = was;
            if (path is not null)
                File.WriteAllLines(path, rows.Select(r =>
                    $"{r.Key.Skill}\t{r.Key.Monster}\t{r.Value.Name}\t{r.Value.Projectiles}\t{r.Value.Releases}\t{r.Value.Old}\t{r.Value.New}"));
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {rows.Count} skills: " + string.Join("; ", wrong));
        // The Risen Arbalest's multi shot: three contacts (rapid_fire_01) of three bolts each.
        if (Mine("RisenArbalestMultiShot") is { } arbalest)
        {
            Assert.Equal((9, 3, 3), (arbalest.Projectiles, arbalest.Releases, arbalest.New));
            Assert.True(arbalest.Old > 3, $"{arbalest}");
        }
        // Rootdredge's three shells: three releases of one moment.
        if (Mine("MMSDredgeFiendShamanBossMortar") is { } shells) Assert.Equal((3, 3, 3), (shells.Projectiles, shells.Releases, shells.New));
        // Of the first monster with the skill; null: another part has it.
        (string? Name, int Projectiles, int Releases, int Old, int New)? Mine(string skill)
        {
            var first = all.Select(a => a.Key).Where(k => k.Skill == skill).Min();
            Assert.NotNull(first.Skill);
            return rows.TryGetValue(first, out var row) ? row : null;
        }
    }
}
