using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Rotten Druid, Draven, Asinia and Lachlann against the one recording of the official server that has them (28 Dec 2026, 1.0.1; one fight each).</summary>
public partial class BossesRecordedPoe2Tests
{
    sealed record Row(double At, string Skill, double Cells, double Life);

    // His fight with the player where she was in the recorded one: at each recorded action's start she stands as far from him as then, and
    // he does not begin before it (between two of them he walked, which is left out here); his life is what it was. Returns the actions he took.
    static Seen? Played(string id, BossScriptPoe2 script, Row[] rows, int seed, Action<InstanceSessionPoe2, Seen, double>? look = null, Action<double, byte[]>? message = null)
    {
        double first = double.NaN;
        return Fight(id, BossAttackStepsPoe2.Apply(id, script)!, rows[^1].At + 25, (int)rows[0].Cells, seed, lifeAt: (seen, t) => rows[Math.Min(Taken(seen).Count, rows.Length - 1)].Life, message: message, look: (s, seen, t) =>
        {
            int n = Taken(seen).Count;
            if (n > 0 && double.IsNaN(first)) first = Taken(seen)[0].At - rows[0].At;
            s.Walk.SetCell(s.MonsterCell(0, t).X - (int)Math.Round(rows[Math.Min(n, rows.Length - 1)].Cells), s.MonsterCell(0, t).Y, t);
            if (n == 0 && seen.Acts.Count > 0) s.BossBusy(0, seen.Acts[0].At + 10.4);     // (his scene puts him elsewhere: she is placed again before he acts)
            if (n > 0 && n < rows.Length && t - first < rows[n].At - 0.02) s.BossBusy(0, first + rows[n].At);
            look?.Invoke(s, seen, t);
        });
    }

    const string Rises = "CTS1BossFightStart";     // his scene

    static List<Act> Taken(Seen seen) => [.. seen.Acts.SkipWhile(a => a.Skill == Rises)];

    static void SameRow(Row[] rows, Seen seen) =>
        Assert.True(rows.Select(r => r.Skill).SequenceEqual(Taken(seen).Take(rows.Length).Select(a => a.Skill)), All(seen).Replace("\n", " | "));

    // Recorded: he rises 3.76 s, she 3.36 s after the player came within 100 cells (FungalBurstsPoe2Tests: the medallion), and the scene lasts 9.97 and 10.27 s.
    [Theory]
    [InlineData(Act1BossScripts.Draven, 9.966)]
    [InlineData(Act1BossScripts.Asinia, 10.266)]
    public void The_Praetor_and_his_consort_rise_in_a_scene_of_ten_seconds(string id, double seconds)
    {
        if (Fight(id, id == Act1BossScripts.Draven ? Act1BossScripts.DravenScript : Act1BossScripts.AsiniaScript, 20, 12, 1) is not { } seen) return;
        Assert.True(seen.Acts[0].Skill == Rises, All(seen));
        Assert.InRange(seen.Acts[0].At, 3.3, 3.85);
        Assert.InRange(seen.Acts[1].At - seen.Acts[0].At, seconds - 0.05, seconds + 1.5);     // (then he walks up to her)
    }

    static readonly Row[] DravensRow =
    [
        new(0.0, "MeleeAtAnimationSpeedBoss", 12, .999), new(2.04, "HusbandMonsterComboAttack", 26, .981), new(5.74, "EASHusbandCallSpirits", 46, .869),
        new(8.74, "HusbandMonsterCleave", 55, .762), new(11.12, "HusbandMonsterBlazingLance", 42, .699), new(14.59, "HusbandMonsterComboAttack", 21, .557),
        new(17.79, "HusbandMonsterCleave", 59, .528), new(21.37, "MeleeAtAnimationSpeedBoss", 12, .408), new(24.22, "HusbandMonsterComboAttack", 26, .326),
        new(27.42, "HusbandMonsterCleave", 35, .235), new(29.80, "HusbandMonsterBlazingLance", 71, .181), new(38.84, "HusbandMonsterCleave", 38, .05),
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Draven_takes_the_recorded_row_from_the_recorded_distances(int seed)
    {
        if (Played(Act1BossScripts.Draven, Act1BossScripts.DravenScript, DravensRow, seed) is not { } seen) return;
        SameRow(DravensRow, seen);
    }

    static readonly Row[] AsiniasRow =
    [
        new(0.0, "EASWifeMonsterDelayedBlast", 27, 1), new(5.42, "WifeMonsterComboAttack", 25, .912), new(8.25, "EASWifeSummon90", 47, .754),
        new(12.35, "EASWifeMonsterBodySwap", 48, .583), new(15.68, "GTWifeMonsterBoneWall", 35, .383), new(22.95, "EASWifeMonsterBodySwap", 47, .35),
        new(26.30, "EASWifeMonsterDelayedBlast", 62, .35),
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Asinia_takes_the_recorded_row_from_the_recorded_distances(int seed)
    {
        if (Played(Act1BossScripts.Asinia, Act1BossScripts.AsiniaScript, AsiniasRow, seed) is not { } seen) return;
        SameRow(AsiniasRow, seen);
    }

    static readonly Row[] LachlannsRow =
    [
        new(0.0, "BitterGuySlamIntro", 25, 1), new(3.23, "BitterGuySummonWife", 43, .95), new(5.23, "BitterGuySummonSwarm", 52, .899), new(8.25, "BitterGuyEmptyActionChildSummon", 53, .755),
        new(11.48, "BitterGuyBrutusSlam", 46, .755), new(15.44, "BitterGuySweepMelee", 12, .609), new(18.57, "BitterGuySweepMelee", 12, .506), new(22.43, "BitterGuySweepMelee", 12, .355),
        new(26.25, "BitterGuySweepMelee", 12, .214), new(29.47, "BitterGuySweepMelee", 12, .074),
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Lachlann_opens_with_his_five_attacks_and_then_only_sweeps(int seed)
    {
        if (Played(Act1BossScripts.Lachlann, Act1BossScripts.LachlannScript, LachlannsRow, seed) is not { } seen) return;
        SameRow(LachlannsRow, seen);
    }

    // Recorded: gone 1.28 s after he began, 67.4 and 64.7 cells from the swamp's middle; the barrage as soon as it is ready; no pause between two actions.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_Rotten_Druid_vanishes_round_his_swamp_and_throws_without_a_pause(int seed)
    {
        (int X, int Y) swamp = (384, 438);
        double came = double.NaN;
        var script = BossAttackStepsPoe2.Apply(Act1BossScripts.RottenDruid, Act1BossScripts.RottenDruidScript)!;
        if (Fight(Act1BossScripts.RottenDruid, script, 45, 16, seed, until: 0.02, markers: [new("Metadata/Terrain/Test/SwampMarker", null, null, swamp.X, swamp.Y, 0)], look: (s, seen, t) =>
        {
            if (Taken(seen) is { Count: > 0 } acts && (acts.Count > 1 || t > acts[0].At + 0.8)) s.Walk.SetCell(s.MonsterCell(0, t).X - (acts.Count == 1 ? 22 : 50), s.MonsterCell(0, t).Y, t);
        }, message: (t, m) =>
        {
            if (BinaryPrimitives.ReadUInt16BigEndian(m) == 0x1dd && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == 0x1001) came = t;
        }) is not { } seen) return;
        string all = All(seen);
        Assert.True(Taken(seen)[0].Skill == "MeleeAtAnimationSpeedUnique" && Taken(seen)[1].Skill == "EASFungusBehemothTeleport", all);
        Assert.False(double.IsNaN(came), all);
        var barrages = seen.Acts.Where(a => a.Skill == "EASFungusBehemothBarrage").ToList();
        Assert.True(barrages.Count >= 2 && barrages[0].Life <= 0.75, all);
        Assert.All(barrages.Zip(barrages.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, 12, 17.1));
        Assert.Single(seen.Acts, a => a.Skill == "GPSFungusBehemothTreeTrunk");
        Assert.Single(seen.Acts, a => a.Skill == "EASFungusBehemothBackup");
        Assert.True(seen.Acts.Zip(seen.Acts.Skip(1)).All(p => p.Second.At - p.First.At < 7.6), all);
    }

    // Recorded once: he rose with her 16 cells off, not before, and began nothing for the 2.45 s of the clip.
    [Fact]
    public void The_Rotten_Druid_rises_when_she_is_sixteen_cells_off()
    {
        Assert.Equal(16, Act1BossScripts.RottenDruidScript.Intro!.TriggerCells);
        if (Fight(Act1BossScripts.RottenDruid, Act1BossScripts.RottenDruidScript, 8, 15, 1) is not { } near) return;
        Assert.True(near.Acts.Count > 1 && near.Acts[0].Skill == Rises, All(near));
        Assert.InRange(near.Acts[1].At - near.Acts[0].At, 2.4, 3.0);
    }

    // One of his moves alone, the player still and so far off; what came of it from the action's start on.
    static (double Start, List<double> Hurt, List<(double At, int Awake)> Awake, InstanceSessionPoe2 Session)? Alone(string id, BossScriptPoe2 script, string effect, int cells,
        double seconds, Action<InstanceSessionPoe2, double, double>? look = null)
    {
        var move = script.Phases[0].Moves.First(m => m.Effect == effect) with { Weight = 1, CooldownSeconds = 1000, OpensBelow = 1, MinCells = 0, MaxCells = 150 };
        double start = double.NaN; InstanceSessionPoe2? session = null;
        var awake = new List<(double, int)>();
        if (Fight(id, script with { Opens = null, OpensThen = [], Phases = [new BossPhasePoe2("one") { Moves = [move] }] }, seconds + 14, cells, 1, look: (s, seen, t) =>
        {
            session = s;
            if (double.IsNaN(start) && seen.Acts.FirstOrDefault(a => a.Skill == effect) is { } made) start = made.At;
            if (double.IsNaN(start)) { s.Walk.SetCell(s.MonsterCell(0, t).X - cells, s.MonsterCell(0, t).Y, t); return; }
            awake.Add((t - start, Enumerable.Range(1, 60).Count(k => { try { return s.MonsterAliveInWorld(k); } catch (ArgumentOutOfRangeException) { return false; } catch (IndexOutOfRangeException) { return false; } })));
            look?.Invoke(s, start, t);
        }) is not { } fight) return null;
        Assert.False(double.IsNaN(start), All(fight).Replace("\n", " | "));
        return (start, [.. fight.Hurt.Where(h => h >= start).Select(h => h - start)], awake, session!);
    }

    // Recorded: a ball of the sweep hit her 45 cells off 0.45 s after it left (1.35 to 1.50 s).
    [Fact]
    public void Dravens_sweep_throws_balls_that_reach_her_far_beyond_his_blade()
    {
        int balls = 0;
        if (Alone(Act1BossScripts.Draven, Act1BossScripts.DravenScript, "HusbandMonsterCleave", 45, 4, (s, start, t) =>
        {
            // (They leave some 14 degrees apart: she steps out of the gap she stands in.)
            if (t - start is > 1.3 and < 1.33) s.Walk.SetCell(s.PlayerCellAt(t).X, s.PlayerCellAt(t).Y + 3, t);
            if (t - start is > 1.5 and < 1.53) balls = ((System.Collections.ICollection)typeof(InstanceSessionPoe2).GetField("_monsterShots", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!).Count;
        }) is not { } seen) return;
        Assert.Equal(12, balls);
        Assert.True(seen.Hurt.Any(h => h is > 1.6 and < 2.3), $"hurt {string.Join(" ", seen.Hurt.Select(h => $"{h:F2}"))} balls {balls}");
    }

    // Recorded: her ghost is there 4.13 s after the call began and gone 8.95 s later; his 3.07 s after hers, gone 10.16 s later.
    [Theory]
    [InlineData(Act1BossScripts.Draven, "EASHusbandCallSpirits", 4.13, 8.95)]
    [InlineData(Act1BossScripts.Asinia, "EASWifeSummon90", 3.07, 10.16)]
    public void The_others_ghost_comes_strikes_and_goes(string id, string call, double comes, double stays)
    {
        if (Alone(id, id == Act1BossScripts.Draven ? Act1BossScripts.DravenScript : Act1BossScripts.AsiniaScript, call, 60, comes + stays + 1) is not { } seen) return;
        var there = seen.Awake.Where(a => a.Awake > 0 && a.At < comes + stays + 3).ToList();
        Assert.NotEmpty(there);
        Assert.InRange(there[0].At, comes - 0.05, comes + 0.1);
        Assert.InRange(there[^1].At, comes + stays - 0.1, comes + stays + 0.15);
        Assert.Contains(seen.Hurt, h => h > comes && h < comes + stays);
    }

    // Seen in our game (29 Dec): 315,215 placings of her in 49 s, her last step had no end. The official server places her thirty times a second
    // for at most 8.62 s; counted here for every object over the whole recorded fight.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Nobody_in_Lachlanns_fight_is_placed_without_end(int seed)
    {
        var placed = new Dictionary<uint, List<double>>();
        if (Played(Act1BossScripts.Lachlann, Act1BossScripts.LachlannScript, LachlannsRow, seed, message: (t, m) =>
        {
            if (m.Length < 6 || BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceMovementPoe2.TeleportId) return;
            uint id = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
            if (!placed.TryGetValue(id, out var at)) placed[id] = at = [];
            at.Add(t);
        }) is null) return;
        if (Poe2Monsters.Load(Path.Combine(Data()!, "monster-varieties.json")).ContainsKey(Act1BossScripts.LachlannGhost)) Assert.Contains(placed, p => p.Value.Count > 100);
        Assert.All(placed, p =>
        {
            Assert.InRange(p.Value.Count, 1, 270);
            Assert.InRange(p.Value[^1] - p.Value[0], 0, Act1BossScripts.GhostStays + 0.1);
        });
    }

    // Whatever the moment she comes at, her steps end: no time of the server's clock may be asked for twice.
    [Fact]
    public void Lachlanns_wife_goes_when_her_time_is_over()
    {
        var random = new Random(1);
        for (int n = 0; n < 20000; n++)
        {
            double since = random.NextDouble() * 5000, ends = since + Act1BossScripts.GhostStays, now = since + Act1BossScripts.GhostStands; int steps = 0;
            while (Act1BossScripts.GhostsNext(ends, now) is { } next)
            {
                Assert.True(next > now && ++steps < 300, $"since {since:R} at {now:R}");
                now = next;
            }
            Assert.Equal(ends, now);
        }
    }

    // Recorded: placed thirty times a second; from her action on the 33 contacts of her clip (1.30 to 4.80 s), each with its cold ground on a ring round her, not under
    // her, and at 6.82 s her slam. (29 Dec, ours: a wound under her each tenth of a second as long as she was there, and no slam.)
    [Fact]
    public void Lachlanns_wife_strikes_as_her_clip_does()
    {
        if (Data() is not { } data || !TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json")).ContainsKey(Act1BossScripts.LachlannGhost)
            || TablesPoe2.Clips(Path.Combine(data, "animation-clips.json")).KeyEventMs(Act1BossScripts.LachlannGhost, "Puncture", "contact") is not { Length: 33 }) return;
        var placed = new List<double>(); var parts = new List<(double At, uint Skill)>(); double acts = double.NaN; uint ghost = 0;
        var script = Act1BossScripts.LachlannScript;
        var move = script.Phases[0].Moves.First(m => m.Effect == "BitterGuySummonWife") with { Weight = 1, CooldownSeconds = 1000, OpensBelow = 1, MinCells = 0, MaxCells = 150 };
        if (Fight(Act1BossScripts.Lachlann, script with { Opens = null, OpensThen = [], Phases = [new BossPhasePoe2("one") { Moves = [move] }] }, 20, 45, 1, look: (s, _, _) =>
            ghost = Enumerable.Range(1, 8).Select(k => { try { return s.MonsterAliveInWorld(k) ? s.MonsterId(k) : 0; } catch (ArgumentOutOfRangeException) { return 0u; } catch (IndexOutOfRangeException) { return 0u; } }).FirstOrDefault(k => k != 0, ghost),
            message: (t, m) =>
            {
                if (m.Length < 6 || ghost == 0 || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != ghost) return;
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (id == InstanceMovementPoe2.TeleportId) placed.Add(t);
                if (id == InstanceSkillsPoe2.ActionStartedId) acts = t;
                if (id == InstanceSkillsPoe2.TriggeredAtEventId) parts.Add((t - acts, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)) - ActorSkillsPoe2.FirstSkillId));
            }) is null) return;
        Assert.InRange(placed.Count / (placed[^1] - placed[0]), 25, 34);
        var wounds = parts.Where(p => p.Skill == 1).ToList();
        Assert.Equal(33, wounds.Count);
        Assert.InRange(wounds[0].At, 1.25, 1.36); Assert.InRange(wounds[^1].At, 4.75, 4.86);
        Assert.InRange(Assert.Single(parts, p => p.Skill == 2).At, 6.78, 6.88);
        Assert.InRange(placed[^1] - acts, 6.9, 7.1);
    }

    // Her own hit three times over (BaseMultiplier 20000).
    [Fact]
    public void The_slam_of_Lachlanns_wife_is_three_of_her_hits() =>
        Assert.Equal(((int)Math.Round(30 * Poe2Bosses.HitRescale), (int)Math.Round(60 * Poe2Bosses.HitRescale)), Act1BossScripts.GhostSlam(new Poe2Monster(Act1BossScripts.LachlannGhost, 1, 7,
            new MonsterObjectPoe2(1, 1, 10, MonsterObjectPoe2.BaseComponents), Attack: new(10, 20, 1500, 6, 1, 1))));

    // Recorded: his wife's ghost, the surge and the children are of rarity 3, whose hits are 35 % less.
    [Fact]
    public void Lachlanns_family_is_unique() =>
        Assert.All((string[])[Act1BossScripts.LachlannGhost, Act1BossScripts.LachlannSurge, Act1BossScripts.LachlannChild1, Act1BossScripts.LachlannChild2],
            v => Assert.Contains(v, Act1BossScripts.LachlannScript.UniqueAdds));

    // Seen in our game (29 Dec, Draven, one fight): set over by 9 and 26 cells within 0.23 s after two of his combos, in his idle clip. That was our glide (0x1e0) to the
    // server's cell; the official server sends none to a boss in the whole recording.
    [Theory]
    [InlineData(Act1BossScripts.RottenDruid)]
    [InlineData(Act1BossScripts.Draven)]
    [InlineData(Act1BossScripts.Asinia)]
    [InlineData(Act1BossScripts.Lachlann)]
    public void None_of_the_four_is_glided_to_the_servers_cell(string id)
    {
        var script = id switch
        {
            Act1BossScripts.RottenDruid => Act1BossScripts.RottenDruidScript, Act1BossScripts.Draven => Act1BossScripts.DravenScript,
            Act1BossScripts.Asinia => Act1BossScripts.AsiniaScript, _ => Act1BossScripts.LachlannScript,
        };
        var glides = new List<double>(); uint boss = 0;
        if (Fight(id, BossAttackStepsPoe2.Apply(id, script)!, 60, 25, 1, look: (s, _, _) => boss = s.MonsterId(0), message: (t, m) =>
        {
            if (m.Length >= 6 && BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceMovementPoe2.MoveToId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == boss) glides.Add(t);
        }) is not { } seen) return;
        Assert.True(seen.Acts.Count > 5, All(seen));
        Assert.Empty(glides);
    }

    // Recorded once: the call came 2.83 s after the combo began, the clip's own length. Ours came 0.13 s later in our game (29 Dec): the glide to the server's cell took its time first.
    [Fact]
    public void Asinia_does_not_rest_after_her_combo()
    {
        if (Fight(Act1BossScripts.Asinia, BossAttackStepsPoe2.Apply(Act1BossScripts.Asinia, Act1BossScripts.AsiniaScript)!, 60, 14, 1, keepsAway: true) is not { } seen) return;
        var lengths = seen.Acts.Zip(seen.Acts.Skip(1)).Where(p => p.First.Skill == "WifeMonsterComboAttack").Select(p => p.Second.At - p.First.At).ToList();
        Assert.True(lengths.Count >= 3, All(seen));
        Assert.All(lengths, l => Assert.InRange(l, 2.78, 2.89));
    }

    // Recorded: 38 pieces that stand 5.4 s, the spears from 5.29 s on.
    [Fact]
    public void Asinias_cage_stands_five_seconds_and_spears_rain_into_it()
    {
        if (Alone(Act1BossScripts.Asinia, Act1BossScripts.AsiniaScript, "GTWifeMonsterBoneWall", 35, 9) is not { } seen) return;
        var there = seen.Awake.Where(a => a.Awake > 0).ToList();
        Assert.Equal(38, there.Max(a => a.Awake));
        Assert.InRange(there[^1].At - there[0].At, 5.3, 5.6);
        Assert.Contains(seen.Hurt, h => h is > 5.2 and < 7.6);
    }

    // Recorded twice: within 4 cells of where the player stood when she began, 48 cells away.
    [Fact]
    public void Asinia_changes_her_place_to_where_the_player_stood()
    {
        (int X, int Y) aim = default, came = default;
        if (Alone(Act1BossScripts.Asinia, Act1BossScripts.AsiniaScript, "EASWifeMonsterBodySwap", 48, 3, (s, start, t) =>
        {
            if (aim == default) aim = s.PlayerCellAt(t);
            else if (t - start < 0.9) s.Walk.SetCell(aim.X, aim.Y + 40, t);     // she has run on
            if (t - start is > 1.3 and < 1.4) came = s.MonsterCell(0, t);
        }) is null) return;
        Assert.InRange(Apart(aim, came), 0, 4);
    }

    // Seen in a rehearsal: he noticed her 44 cells off, where his first blow does not reach yet, and the whole row was passed over: only sweeps came.
    [Theory]
    [InlineData(44)]
    [InlineData(29)]
    public void Lachlann_opens_with_them_from_farther_off_too(int cells)
    {
        if (Fight(Act1BossScripts.Lachlann, Act1BossScripts.LachlannScript, 25, cells, 1) is not { } seen) return;
        string[] row = [.. seen.Acts.Select(a => a.Skill).Where(s => s.StartsWith("BitterGuy", StringComparison.Ordinal)).Take(5)];
        Assert.True(row.SequenceEqual([Act1BossScripts.LachlannScript.Opens!, .. Act1BossScripts.LachlannScript.OpensThen]), All(seen));
    }

    // Recorded: she comes 0.90 s after the call and is gone 7.06 s after her action. She keeps 8 cells off, inside her ring: who stands still is caught by the slam at the end.
    [Fact]
    public void Lachlanns_wife_hunts_the_player()
    {
        if (Data() is not { } data || !TablesPoe2.Varieties(Path.Combine(data, "monster-varieties.json")).ContainsKey(Act1BossScripts.LachlannGhost)) return;
        if (Alone(Act1BossScripts.Lachlann, Act1BossScripts.LachlannScript, "BitterGuySummonWife", 45, 12) is not { } seen) return;
        var there = seen.Awake.Where(a => a.Awake > 0).ToList();
        Assert.InRange(there[0].At, 0.85, 1.0);
        Assert.InRange(there[^1].At, 9.0, 10.2);
        Assert.DoesNotContain(seen.Hurt, h => h is > 1.6 and < 2.8);
        Assert.Contains(seen.Hurt, h => h is > 8.3 and < 9.7);
        Assert.True(seen.Hurt.Count < 12, string.Join(" ", seen.Hurt));
    }
}
