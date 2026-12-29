using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The whole Earthshatter Titan (Data/Presets/earthshatter-titan.json): that the build comes out as it is written, and
/// that its skills, gear and nodes work together.</summary>
[Collection(SharedState.Name)]
public class EarthshatterBuildPoe2Tests(ITestOutputHelper output) : SharedState
{
    const string PresetName = "earthshatter-titan";
    static PresetWorldPoe2.Saved Built => PresetWorldPoe2.Named(PresetName);

    // The uniques' tables, and whether the data has them as this build needs them (unique-jewels.json with Rite of Passage).
    static bool Ready()
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready) return false;
        string made = Environment.GetEnvironmentVariable("PROBE_UNIQUE_JEWELS") is { Length: > 0 } other ? other : PresetWorldPoe2.Table("unique-jewels.json");
        (Poe2Uniques.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, Poe2UniqueJewels.Load(made));
        return Poe2UniqueJewels.Current.RollsOf("Rite of Passage").Count > 0;
    }

    // For the build's own sheet: what a run found, in the file of PROBE_EARTHSHATTER as well.
    void Note(string text)
    {
        output.WriteLine(text);
        if (Environment.GetEnvironmentVariable("PROBE_EARTHSHATTER") is { Length: > 0 } file) lock (PresetName) File.AppendAllText(file, text + "\n");
    }

    [Fact]
    public void The_preset_comes_out_whole()
    {
        if (!Ready()) return;
        var s = PresetWorldPoe2.Entered(Built, 100, []);
        Note(Built.Text);
        Note(JsonSerializer.Serialize(s.Arrange("sheet", 1).Result.Data));
        Note($"{s.TreeJewels.Count} jewels, {s.WeaponSetPointsLeft} weapon set and {s.AscendancyPointsLeft} ascendancy points left, switches {string.Join(' ', Built.Switches!.Select(x => x.ToString("x")))}");
        Assert.DoesNotContain("problems", Built.Text);
        Assert.Equal(3, s.TreeJewels.Count);
        Assert.Equal(0, s.WeaponSetPointsLeft);
        Assert.Equal(0, s.AscendancyPointsLeft);
        // The boxes: Earthshatter and Sunder with the mace, Seismic Cry and Shroud with the dagger.
        Assert.Equal(4, Built.Switches!.Count(x => (x >> 3 & InstanceProtocolPoe2.AllWeaponSets) != 0));
    }

    static uint Skill(string name) => InstanceGemsPoe2.GemSkillId((byte)Built.Gems.Where(g => !Poe2Gems.IsSupport(g)).Select(Poe2Gems.Decode)
        .First(g => PresetWorldPoe2.Gems.FindRow(g.Row)!.Name == name).Slot);

    static Poe2Monster Foe(int x, int y, int life, MonsterRarity rarity = MonsterRarity.Normal, int armour = 6000) =>
        SkillsWestWorldPoe2.Still(x, y) is var m ? m with { Object = m.Object with { Life = (uint)life, Rarity = rarity }, LevelStats = new(82, life, 0, 0, 0, 0, armour) } : m;

    static bool Carries => SkillsEastWorldPoe2.Has(PresetWorldPoe2.Clips.HasGlides, "player-clips.json does not say where a clip carries the player: run scripts/re/poe2/player_clips.py");

    // Where the player is a while after a slam pressed in the middle of a walk (keys 0, 0: standing), from where he pressed it.
    static (int X, int Y) After(Fight f, string skill, (int X, int Y) aim, (int X, int Y) keys, double wait, bool onMonster)
    {
        if (keys != (0, 0)) f.S.Handle(HeldSkillsPoe2Tests.Move(keys.X, keys.Y), f.T);
        f.Go(0.2);
        var from = f.S.Walk.Cell(f.T);
        var foe = f.S.MonsterCell(0, f.T);
        f.S.Handle(onMonster ? PresetWorldPoe2.UseOn(Skill(skill), f.S.MonsterId(0), foe.X, foe.Y) : PresetWorldPoe2.UseAt(Skill(skill), aim.X, aim.Y), f.T);
        f.S.Handle(SkillsWestWorldPoe2.Release, f.T);
        f.Go(wait);
        var to = f.S.Walk.Cell(f.T);
        return (to.X - from.X, to.Y - from.Y);
    }

    // As recorded in the real client on 2026-12-27 with the Titan of this build, since its record of the skill has the gem's own 50 cells of reach
    // (262cd4b74): of 72 Earthshatters at the ground 15 to 51 cells away, pressed while walking, none stepped, with the keys towards the aim (38) or
    // away from it (34). 70 stood on the spot, in 2 he walked on by his keys. The first nine rows are of those (15:48:52, 15:49:01, 15:49:02,
    // 15:49:16, 15:48:51 and 16:11:07, 16:11:27, 16:09:43, 16:11:12). At the last four it stepped 8 to 9 cells that morning, before the record had them.
    [Theory]
    [InlineData(48, -14, 0, -180)]
    [InlineData(-21, 42, 127, 127)]
    [InlineData(-37, 1, 0, 180)]
    [InlineData(51, 5, 127, -127)]
    [InlineData(35, -26, -127, -127)]
    [InlineData(45, -2, 0, -180)]
    [InlineData(-24, -16, 0, -180)]
    [InlineData(-16, 15, 180, 0)]
    [InlineData(8, -37, -180, 0)]
    [InlineData(17, 3, 161, 81)]
    [InlineData(3, -35, 180, 0)]
    [InlineData(10, -35, 180, 0)]
    [InlineData(25, 41, -115, 138)]
    public void Earthshatter_pressed_while_walking_stands_as_in_the_client(int x, int y, int keyX, int keyY)
    {
        if (!Ready()) return;
        using var f = new Fight(Foe(320, 320, 2_000_000_000));
        Assert.Equal((0, 0), After(f, "Earthshatter", (x, y), (keyX, keyY), 0.2, onMonster: false));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(49)]
    public void Earthshatter_does_not_step_to_a_monster_in_its_reach(int away)
    {
        if (!Ready()) return;
        using var f = new Fight(Foe(200, 200 - away, 2_000_000_000));
        Assert.Equal((0, 0), After(f, "Earthshatter", default, (0, 0), 0.2, onMonster: true));
    }

    // Sunder's clip carries him to his target, standing or pressed in the middle of a walk, also when the weapon was changed for it. The real
    // client went 15 to 21 cells of the clip's 20.7 so.
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(127, -127, false)]
    [InlineData(127, -127, true)]
    [InlineData(180, 0, true)]
    public void Sunder_carries_the_player_to_his_target(int keyX, int keyY, bool swapped)
    {
        if (!Ready() || !Carries) return;
        using var f = new Fight(Foe(232, 200, 2_000_000_000, MonsterRarity.Unique));
        if (swapped) f.Use("Seismic Cry", 5, 0, 1.2);
        var before = f.S.Walk.Cell(f.T);
        var moved = After(f, "Sunder", default, (keyX, keyY), 0.75, onMonster: true);
        Note($"keys {keyX},{keyY} swapped {swapped}: from {before}, moved {moved}");
        Assert.InRange(Math.Sqrt(moved.X * moved.X + moved.Y * moved.Y), 12, 22);
        Assert.True(moved.X > 10);
    }

    // The lab's monster.
    private static Poe2Monster Sized(int x, int y) => Foe(x, y, 2_000_000_000, MonsterRarity.Rare) with { Variety = new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: 3, SecondarySize: 5) };

    // As recorded in the real client on 2026-12-27, three times the same: one monster 25 cells ahead, the one struck and another behind it to
    // both sides, all of the scene's kind (a Viper Legionnaire with a shield: object size 3, secondary 5). He goes round the first: 6,-1 after
    // 0.15 s, 12,-4 after 0.3 s, 15,-7 after 0.48 s, 17,-9 at the end.
    [Fact]
    public void Sunder_goes_round_a_monster_on_its_way()
    {
        if (!Ready() || !Carries) return;
        using var f = new Fight(Sized(225, 200), Sized(229, 194), Sized(229, 206));
        f.S.WalkArea = new GameServer.Core.World.Poe2Pathfinder.Area(460, 460, (_, _) => 255);
        f.Go(0.2);
        var from = f.S.Walk.Cell(f.T);
        f.S.Handle(PresetWorldPoe2.UseOn(Skill("Sunder"), f.S.MonsterId(1), 229, 194), f.T);
        f.S.Handle(SkillsWestWorldPoe2.Release, f.T);
        double worst = 0, before = 0;
        foreach (var (at, x, y) in new[] { (0.148, 6, -1), (0.3, 12, -4), (0.417, 14, -6), (0.479, 15, -7), (0.795, 17, -9) })
        {
            f.Go(at - before);
            before = at;
            var cell = f.S.Walk.Cell(f.T);
            worst = Math.Max(worst, Math.Sqrt(Math.Pow(cell.X - from.X - x, 2) + Math.Pow(cell.Y - from.Y - y, 2)));
            Note($"{at} s: {(cell.X - from.X, cell.Y - from.Y)}, the client {(x, y)}");
        }
        Assert.InRange(worst, 0, 2.5);
    }

    // As recorded there: aimed 79 cells away he first walks until Sunder's range test holds, 7 cells, and the clip carries him on from there.
    // Earthshatter's holds after one.
    [Theory]
    [InlineData("Sunder", 24, 31)]
    [InlineData("Earthshatter", 8, 12)]
    public void A_slam_at_a_far_place_is_walked_into_range_first(string skill, int least, int most)
    {
        if (!Ready() || !Carries) return;
        using var f = new Fight(Foe(320, 320, 2_000_000_000));
        f.S.WalkArea = new GameServer.Core.World.Poe2Pathfinder.Area(460, 460, (_, _) => 255);
        var moved = After(f, skill, (79, -1), (0, 0), 1.4, onMonster: false);
        Note($"{skill} at 79 cells: moved {moved}");
        Assert.InRange(moved.X, least, most);
        Assert.InRange(moved.Y, -2, 1);
    }

    // The same with three monsters beyond the end of the way, as in the lab: he goes on straight and stops before them. From the start of the
    // slam in the client: 7,-1 after 0.16 s, 16,-1 after 0.3 s, 25,-1 after 0.52 s, 29,-1 after 0.92 s.
    // The key held for 70 ms, the cursor going along with him, names places farther on; in the lab one behind closed ground, where no line is
    // open. The client keeps the goal its action began with. (The server walked on for the whole action, 44 cells.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_far_slam_goes_straight_on_when_the_monsters_stand_behind_its_end(bool held)
    {
        if (!Ready() || !Carries) return;
        using var f = new Fight(Sized(242, 200), Sized(246, 194), Sized(246, 206));
        Func<int, int, bool> open = (x, y) => x != 280 || y is < 150 or > 250;
        foreach (string field in new[] { "_walkable", "_playerWalkable" })
            typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(f.S, open);
        f.S.WalkArea = new GameServer.Core.World.Poe2Pathfinder.Area(460, 460, (x, y) => open(x, y) ? (byte)255 : (byte)0);
        f.Go(0.2);
        var from = f.S.Walk.Cell(f.T);
        double start = f.T;
        f.S.Handle(PresetWorldPoe2.UseAt(Skill("Sunder"), 79, -1), f.T);
        for (int k = 0; held && k < 3; k++)
        {
            f.Go(0.024);
            f.S.Handle(Convert.FromHexString("01A800" + 79.ToString("X8") + (-1).ToString("X8") + Skill("Sunder").ToString("X8")), f.T);
        }
        f.S.Handle(SkillsWestWorldPoe2.Release, f.T);
        double worst = 0, before = f.T - start;
        string way = "";
        foreach (var (at, x, y) in new[] { (0.16, 7, -1), (0.3, 16, -1), (0.42, 22, -1), (0.52, 25, -1), (0.92, 29, -1), (1.4, 29, -1) })
        {
            f.Go(at - before);
            before = at;
            var cell = f.S.Walk.Cell(f.T);
            worst = Math.Max(worst, Math.Sqrt(Math.Pow(cell.X - from.X - x, 2) + Math.Pow(cell.Y - from.Y - y, 2)));
            way += $"{at} s: {(cell.X - from.X, cell.Y - from.Y)}, the client {(x, y)}; ";
        }
        Note(way);
        Assert.True(worst <= 4, way);
    }

    // It starts at twice its mean speed and slows down to nothing.
    [Fact]
    public void Sunder_carries_him_fast_and_then_slower()
    {
        if (!Ready() || !Carries) return;
        double Moved(double wait)
        {
            using var f = new Fight(Foe(240, 200, 2_000_000_000, MonsterRarity.Unique));
            return After(f, "Sunder", default, (0, 0), wait, onMonster: true).X;
        }
        var (early, middle, late) = (Moved(0.2), Moved(0.4), Moved(0.75));
        Note($"0.2 s {early}, 0.4 s {middle}, 0.75 s {late}");
        Assert.InRange(early, 7, 11);
        Assert.InRange(middle, 13, 17);
        Assert.InRange(late, 18, 21);
    }

    // A key against the aim before the clip's lock ends the slam and with it the carrying; the player walks.
    [Fact]
    public void A_key_against_the_aim_ends_Sunder_and_its_way()
    {
        if (!Ready() || !Carries) return;
        using var f = new Fight(Foe(230, 200, 2_000_000_000, MonsterRarity.Unique));
        After(f, "Sunder", default, (0, 0), 0.07, onMonster: true);
        int then = f.S.Walk.Cell(f.T).X;
        f.S.Handle(HeldSkillsPoe2Tests.Move(-180, 0), f.T);
        f.Go(0.6);
        Assert.True(f.S.Walk.Cell(f.T).X < then - 5, $"{then} to {f.S.Walk.Cell(f.T).X}");
        Assert.Equal(0, f.Lost(0));
    }

    [Fact]
    public void A_second_core_that_a_character_can_have_only_once_is_said()
    {
        if (!Ready()) return;
        string preset = File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", PresetName + ".json")), twice = preset.Replace("SoulCores/RuneEnhanceGreater", "SoulCores/SoulCoreSpeed").Replace("\"name\": \"Greater Iron Rune\"", "\"name\": \"Soul Core of Quipolatl\"");
        Assert.NotEqual(preset, twice);
        Assert.Contains("more of its augment than allowed", PresetWorldPoe2.Build(twice).Text);
        Assert.DoesNotContain("problems", Built.Text);
    }

    // The build in a fight, with the rules the play script turns on and no other switch: the server changes the weapon set for each
    // skill's box by itself, as the player's swap key does.
    sealed class Fight : IDisposable
    {
        readonly int[] _start;
        public readonly InstanceSessionPoe2 S;
        public double T = 1;
        public Fight(params Poe2Monster[] foes) : this(Built, foes) { }
        public Fight(PresetWorldPoe2.Saved build, params Poe2Monster[] foes)
        {
            Assert.True(InstanceSessionPoe2.SkillSetSwap, "Game_POE2_SKILL_SET_SWAP=0 is set");
            S = WornStats.Roll(PresetWorldPoe2.Entered(build, 100, foes), new Random(3));
            S.PlayerClips = PresetWorldPoe2.Clips;
            S.GroundEffectsEnabled = true;
            S.CombatRules = true;
            S.Tick(0.2);
            _start = [.. Enumerable.Range(0, foes.Length).Select(S.MonsterLife)];
        }
        public int Lost(int i) => _start[i] - S.MonsterLife(i);
        public void Go(double seconds) { for (double until = T + seconds; T < until; T += 1 / 30.0) S.Tick(T); }
        public void Use(string skill, int x, int y, double wait)
        {
            S.Handle(PresetWorldPoe2.UseAt(Skill(skill), x, y), T);
            S.Handle(SkillsWestWorldPoe2.Release, T);
            Go(wait);
        }
        // On the monster itself: he steps no nearer than he must, where every use at the ground takes the clip's whole step.
        public void UseOn(string skill, int i, double wait)
        {
            var at = S.MonsterCell(i, T);
            S.Handle(PresetWorldPoe2.UseOn(Skill(skill), S.MonsterId(i), at.X, at.Y), T);
            S.Handle(SkillsWestWorldPoe2.Release, T);
            Go(wait);
        }
        public void Walk(double seconds, int dx, int dy = 0)
        {
            S.Handle(HeldSkillsPoe2Tests.Move(dx, dy), T);
            Go(seconds);
            S.Handle(HeldSkillsPoe2Tests.Move(0, 0), T);
            Go(0.1);
        }
        public List<(string Kind, uint On, int Left)> Effects() => [.. JsonSerializer.SerializeToElement(S.Arrange("effects", T).Result.Data).EnumerateArray()
            .Select(e => (e.GetProperty("kind").GetString()!, e.GetProperty("on").GetUInt32(), e.GetProperty("left").GetInt32()))];
        public int Left(string kind) => Effects().Where(e => e.Kind == kind).Select(e => e.Left).FirstOrDefault();
        public bool Has(string kind) => Effects().Any(e => e.Kind == kind);
        public int Pillars => Effects().Count(e => e.Kind == "pillar");
        public int ReadyIn(string skill) => SceneSetup.ReadyInMs(S, skill, T);
        public string All => string.Join(' ', Effects().GroupBy(e => (e.Kind, e.Left)).Select(g => $"{g.Key.Kind}:{g.Key.Left}x{g.Count()}"));
        public void Dispose() { }
    }

    [Fact]
    public void The_cry_from_the_second_set_shatters_the_pillars_and_empowers_the_slams()
    {
        if (!Ready()) return;
        using var f = new Fight(Foe(228, 200, 2_000_000_000, MonsterRarity.Unique, 0));
        // Out and back again, to where it stood.
        for (int k = 0; k < 6 && f.Has("cells_to_move:Seismic Cry"); k += 2) { f.Walk(1, -1); f.Walk(1, 1); }
        for (int k = 0; k < 3; k++) f.Use("Earthshatter", 28, 0, 0.6);
        f.Go(1.2);
        Note($"cry before: {f.All}, lost {f.Lost(0)}");
        Assert.Equal(1, f.Left("weapon_set"));
        Assert.Equal(10, f.Pillars);
        int before = f.Lost(0);
        f.Use("Seismic Cry", 1, 0, 1.0);
        Note($"cry after 1 s: {f.All}, lost {f.Lost(0) - before}, ready in {f.ReadyIn("Seismic Cry")}");
        Assert.Equal(2, f.Left("weapon_set"));
        Assert.True(f.Pillars < 10);
        Assert.True(f.Lost(0) > before);
        Assert.True(f.Left("rage") > 0);
        f.Go(2);   // the echoes' part
        Assert.Equal(0, f.Pillars);
        // Echoing Cry: not again before 100 cells are walked, whatever its cooldown says.
        f.Go(7);
        Note($"cry after 10 s: {f.All}, ready in {f.ReadyIn("Seismic Cry")}");
        Assert.True(f.Left("cells_to_move:Seismic Cry") > 0);
        for (int k = 0; k < 3; k++) f.Use("Earthshatter", 28, 0, 0.6);
        int standing = f.Pillars;
        f.Use("Seismic Cry", 1, 0, 1.0);
        Assert.Equal(standing, f.Pillars);
        for (int k = 0; k < 6 && f.Has("cells_to_move:Seismic Cry"); k++) f.Walk(1, k % 2 == 0 ? -1 : 1);
        Note($"cry walked: {f.All}");
        Assert.False(f.Has("cells_to_move:Seismic Cry"));
    }

    [Fact]
    public void The_cry_on_an_enemy_lying_stunned_empowers_the_next_slams()
    {
        if (!Ready()) return;
        using var f = new Fight(Foe(220, 200, 20_000_000, MonsterRarity.Unique, 0));
        for (int k = 0; k < 6 && f.Has("cells_to_move:Seismic Cry"); k += 2) { f.Walk(1, -1); f.Walk(1, 1); }
        for (int k = 0; k < 900 && !f.Has("heavy_stunned"); k++) { if (k % 18 == 0) f.Use("Earthshatter", 20, 0, 0); f.Go(0.03); }
        Note($"primed: {f.All}, life {f.S.MonsterLife(0)}");
        Assert.True(f.Has("heavy_stunned"), f.All);
        Assert.False(f.Has("empowered_attacks"));
        f.Use("Seismic Cry", 1, 0, 1.0);
        Note($"primed after: {f.All}");
        int slams = f.Left("empowered_attacks");
        Assert.True(slams > 0);
        f.Use("Earthshatter", 20, 0, 1);
        Assert.True(f.Left("empowered_attacks") < slams);
    }

    // Lesser Impact Affinity of the build's Pale Sovereign's Demand: "Opening Blows Crush targets".
    [Fact]
    public void An_opening_blow_crushes_with_the_jewel()
    {
        if (!Ready()) return;
        var bare = JsonNode.Parse(File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", PresetName + ".json")))!;
        var mods = bare["items"]!.AsArray().First(i => (string?)i!["name"] == "Pale Sovereign's Demand")!["mods"]!.AsArray();
        Assert.True(mods.Remove(mods.First(m => ((string)m!["text"]!).Contains("Impact Affinity"))));
        using (var f = new Fight(PresetWorldPoe2.Build(bare.ToJsonString()), Foe(220, 200, 2_000_000_000)))
        {
            f.Use("Earthshatter", 20, 0, 1);
            Assert.True(f.Lost(0) > 0);
            Assert.False(f.Has("crushed"));
        }
        using (var f = new Fight(Foe(220, 200, 8_000_000, MonsterRarity.Unique)))
        {
            f.UseOn("Earthshatter", 0, 0.6);
            Assert.True(f.Has("crushed"));
            // No longer an opening blow: under 95 % of a Unique's life. It wears off after its 4 seconds and does not come again.
            for (int k = 0; k < 40 && f.Lost(0) < 800_000; k++) f.UseOn("Earthshatter", 0, 0.6);
            Assert.InRange(f.Lost(0), 800_000, 7_800_000);
            f.Go(9);
            Assert.False(f.Has("crushed"));
            int before = f.Lost(0);
            f.UseOn("Earthshatter", 0, 0.6);
            Assert.True(f.Lost(0) > before);
            Assert.False(f.Has("crushed"));
        }
    }

    // What the character is with a set in hand: its totals, those of each skill, and its sheet.
    static Dictionary<string, string> Whole(PresetWorldPoe2.Saved build, bool second)
    {
        var s = PresetWorldPoe2.Entered(build, 100, []);
        s.CombatRules = true;
        double t = 1;
        for (; t < 1.5; t += 1 / 30.0) s.Tick(t);
        if (second)
        {
            s.Handle(PresetWorldPoe2.UseAt(Skill("Shroud"), 20, 0), t);
            s.Handle(SkillsWestWorldPoe2.Release, t);
            for (double until = t + 1; t < until; t += 1 / 30.0) s.Tick(t);
        }
        var all = s.PlayerStatBag().ToDictionary(p => p.Key, p => p.Value.ToString());
        foreach (string name in new[] { "Earthshatter", "Sunder", "Seismic Cry", "Shroud", "Herald of Ash", "Scavenged Plating" })
            foreach (var (id, value) in s.SkillStatBag(Skill(name))) all[name + ": " + id] = value.ToString();
        foreach (var p in JsonSerializer.SerializeToElement(s.Arrange("sheet", t).Result.Data).EnumerateObject())
            if (p.Name is "gear" or "gems" or "stats") continue;      // the lists of what is worn and slotted, and the totals again
            else if (p.Name != "skills") all["sheet " + p.Name] = p.Value.ToString();
            else foreach (var k in p.Value.EnumerateArray())
                all["sheet " + k.GetProperty("name").GetString()] = string.Join(',', k.EnumerateObject().Where(v => v.Name != "supports").Select(v => v.ToString()));
        return all;
    }

    // Each modifier, augment, support and node taken out of the whole build by itself: the character without it is another one.
    [Theory]
    [InParts(6)]
    public void Every_modifier_support_and_node_changes_the_whole_build(int part, int parts)
    {
        if (!Ready()) return;
        string text = File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", PresetName + ".json"));
        var whole = new[] { Whole(Built, false), Whole(Built, true) };
        if (part == 0) Assert.True(Whole(Built, false).SequenceEqual(whole[0]) && Whole(Built, true).SequenceEqual(whole[1]), "the same build twice is not the same");
        var nothing = new List<string>();
        // Each part takes its share of all that is taken out, in the order below.
        int next = 0;
        void Without(string kind, string what, Func<PresetWorldPoe2.Saved> less)
        {
            if (next++ % parts != part) return;
            var build = less();
            List<string> changed = [];
            int set = 0;
            for (; set < 2 && changed.Count == 0; set++)
            {
                var now = Whole(build, set == 1);
                changed = [.. whole[set].Keys.Union(now.Keys).Where(k => whole[set].GetValueOrDefault(k) != now.GetValueOrDefault(k)).Order()];
            }
            if (changed.Count == 0) nothing.Add($"{kind}: {what}");
            Note($"LOO\t{kind}\t{what}\t{(changed.Count == 0 ? 0 : set)}\t{string.Join(" | ", changed.Select(k => k.StartsWith("sheet ") && whole[set - 1].GetValueOrDefault(k)?.Length > 30 ? k : $"{k} {whole[set - 1].GetValueOrDefault(k) ?? "-"}"))}");
        }
        JsonObject Preset() => JsonNode.Parse(text)!.AsObject();
        var items = Preset()["items"]!.AsArray();
        for (int i = 0; i < items.Count; i++)
            foreach (string kind in new[] { "mods", "sockets" })
                for (int k = 0; k < (items[i]![kind]?.AsArray().Count ?? 0); k++)
                {
                    var less = Preset();
                    var list = less["items"]![i]![kind]!.AsArray();
                    string said = (string)(list[k]!["text"] ?? list[k]!["name"])!;
                    list.RemoveAt(k);
                    Without((string)items[i]!["slot"]! + " " + (string)(items[i]!["name"] ?? items[i]!["baseName"])!, said, () => PresetWorldPoe2.Build(less.ToJsonString()));
                }
        var skills = Preset()["skills"]!.AsArray();
        for (int i = 0; i < skills.Count; i++)
            for (int k = 1; k < skills[i]!["gems"]!.AsArray().Count; k++)
            {
                var less = Preset();
                var list = less["skills"]![i]!["gems"]!.AsArray();
                string said = (string)list[k]!["name"]!;
                list.RemoveAt(k);
                Without("support of " + (string)skills[i]!["gems"]![0]!["name"]!, said, () => PresetWorldPoe2.Build(less.ToJsonString()));
            }
        var names = Preset()["nodes"]!.AsArray().GroupBy(n => (int)n!["id"]!).ToDictionary(g => g.Key, g => (string)g.First()!["name"]!);
        foreach (int node in Built.Passives)
            Without("node", $"{node} {names.GetValueOrDefault(node) ?? names.GetValueOrDefault(node >> 16) ?? names.GetValueOrDefault(node & 0xffff)}", () => Built with { Passives = [.. Built.Passives.Where(p => p != node)] });
        Assert.True(next > parts, $"{next} taken out");
        Note($"LOO nothing: {string.Join("; ", nothing)}");
        // These act on their own flask, charm or item and on no total: FlaskStats, CharmStats and block tests measure them; the shard lets its
        // helmet be anointed; 65536 is the choice of the ascendancy itself, whose nodes are counted one by one.
        string[] own = ["Raven-Touched Shard", "increased Amount Recovered", "increased Charges gained", "reduced Amount Recovered", "cannot be Used but applies",
            "Spirit of the Boar", "Charges per Second", "Consecrated Ground on use", "increased Block chance", "node: 65536"];
        Assert.DoesNotContain(nothing, n => !own.Any(n.Contains));
    }

    // With nobody near: what the lab films to see the skill's own pictures.
    // The client tests the weapon of the set a skill's record names (the low bits of its source byte): the mace's skills name set I and
    // the dagger's set II with either set in hand, or their keys send nothing.
    [Fact]
    public void The_skills_name_their_own_set_with_either_set_in_hand()
    {
        if (!Ready()) return;
        using var f = new Fight(Foe(230, 200, 50_000_000));
        for (int turn = 0; turn < 2; turn++)
        {
            foreach (var (skill, set) in new[] { ("Earthshatter", 0), ("Sunder", 0), ("Seismic Cry", 1), ("Shroud", 1) })
            {
                var record = f.S.PlayerObject.Skills!.Single(k => k.Id == Skill(skill));
                Assert.True(record.Source == (0x40 | set), $"{skill} names {record.Source:x2} with set {f.S.WeaponSet} in hand");
            }
            f.Use(turn == 0 ? "Shroud" : "Earthshatter", 10, 0, 1.5);
            Assert.Equal(turn == 0 ? 1 : 0, f.S.WeaponSet);
        }
    }

    [Fact]
    public void Pillars_rise_from_empty_ground_and_the_cry_shatters_them_there_too()
    {
        if (!Ready()) return;
        using var f = new Fight();
        for (int k = 0; k < 6 && f.Has("cells_to_move:Seismic Cry"); k += 2) { f.Walk(1, -1); f.Walk(1, 1); }
        f.Use("Earthshatter", 20, 0, 1.5);
        int standing = f.Pillars;
        Note($"ground: {standing} pillars");
        Assert.True(standing > 0);
        f.Use("Seismic Cry", 1, 0, 3.0);
        Assert.Equal(0, f.Pillars);
        f.Use("Earthshatter", 20, 0, 1.5);
        Assert.True(f.Pillars > 0);
        f.Go(10);
        Assert.Equal(0, f.Pillars);
    }

    // By the data neither slam may be used while moving: he goes the way of the clip, and the walk key held meanwhile adds nothing until its end.
    [Theory]
    [InlineData("Earthshatter")]
    [InlineData("Sunder")]
    public void The_walk_key_does_not_move_him_during_a_slam(string skill)
    {
        if (!Ready()) return;
        using Fight f = new(Foe(260, 200, 2_000_000_000, MonsterRarity.Unique)), without = new(Foe(260, 200, 2_000_000_000, MonsterRarity.Unique));
        foreach (var each in new[] { f, without })
        {
            each.S.Handle(PresetWorldPoe2.UseAt(Skill(skill), 20, 0), each.T);
            each.S.Handle(SkillsWestWorldPoe2.Release, each.T);
        }
        var (_, start, seconds) = f.S.LastPlayerAction!.Value;
        f.S.Handle(HeldSkillsPoe2Tests.Move(0, 1), f.T + 0.01);
        for (f.T += 0.02; f.T < start + seconds * 0.95; f.T += 1 / 30.0)
        {
            f.S.Tick(f.T);
            without.S.Tick(f.T);
            Assert.Equal(without.S.Walk.Cell(f.T), f.S.Walk.Cell(f.T));
        }
        var from = f.S.Walk.Cell(f.T);
        f.Go(0.5);
        Assert.True(f.S.Walk.Cell(f.T).Y > from.Y);
    }

    [Fact]
    public void Sunder_takes_the_broken_armor_and_leaves_Sundered()
    {
        if (!Ready()) return;
        using var f = new Fight(Foe(220, 200, 2_000_000_000, MonsterRarity.Unique, 6000));
        for (int k = 0; k < 12 && !f.Has("broken_armour_debuff"); k++) f.Use("Earthshatter", 20, 0, 0.6);
        Note($"sunder before: {f.All}");
        Assert.True(f.Has("broken_armour_debuff"));
        Assert.False(f.Has("sundered_armour"));
        f.Use("Sunder", 20, 0, 1.0);
        Note($"sunder after: {f.All}");
        Assert.True(f.Has("sundered_armour"));
        // Scavenged Plating: each fully broken armor gives stacks.
        Assert.True(f.Has("scavenged_plating_stack"));
    }

    [Fact]
    public void Shroud_dashes_from_the_second_set_with_its_shades_and_a_kill_gives_it_back()
    {
        if (!Ready()) return;
        using var f = new Fight([Foe(238, 200, 2_000_000_000, MonsterRarity.Unique, 0), .. Enumerable.Range(0, 4).Select(i => Foe(236 + 2 * i, 206, 10))]);
        f.Use("Shroud", 30, 0, 0.6);
        Note($"shroud: {f.All}, ready in {f.ReadyIn("Shroud")}");
        Assert.Equal(2, f.Left("weapon_set"));
        Assert.InRange(f.Left("cells_to_move:Seismic Cry"), 1, 80);   // it moved
        Assert.True(f.Has("display_shade_count"));
        Assert.True(f.Has("blinded"));
        for (int k = 0; k < 4 && f.ReadyIn("Shroud") == 0; k++) { f.Use("Shroud", 1, 0, 0.6); Note($"shroud again: ready in {f.ReadyIn("Shroud")}"); }
        int wait = f.ReadyIn("Shroud");
        f.Use("Earthshatter", 12, 4, 1.5);
        Assert.True(wait > 0);
        Assert.Equal(0, f.ReadyIn("Shroud"));
        Note($"shroud after the kills: {wait} then {f.ReadyIn("Shroud")}, lives {string.Join(' ', Enumerable.Range(0, 5).Select(f.S.MonsterLife))}; {f.All}");
    }

    [Fact]
    public void A_killed_rare_monster_leaves_its_modifiers_to_the_belt()
    {
        if (!Ready()) return;
        var rare = Foe(220, 200, 1000, MonsterRarity.Rare, 0);
        Poe2MonsterRarity.Mod speed = new("Speed", 1, "Speed", true, 1, [], [("attack_and_cast_speed_+%", 30, 30)], [], false);
        rare = rare with { Rolled = new(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = [speed] } };
        using var f = new Fight(rare, Foe(238, 206, 2_000_000_000, MonsterRarity.Unique, 0));
        int before = f.S.CombatStats(f.T).GetValueOrDefault("attack_and_cast_speed_+%");
        f.Use("Earthshatter", 20, 0, 1.5);
        Note($"headhunter: life {f.S.MonsterLife(0)}; {f.All}; {before} -> {f.S.CombatStats(f.T).GetValueOrDefault("attack_and_cast_speed_+%")}");
        Assert.True(f.S.MonsterLife(0) <= 0);
        Assert.Equal(before + 30, f.S.CombatStats(f.T).GetValueOrDefault("attack_and_cast_speed_+%"));
    }

    // "Possessed by Spirit Of The ... for (10-20) seconds on use"; which one is the item's, and what it gives KeywordPopups say.
    [Theory]
    [InlineData("Boar", 20)]
    [InlineData("Wolf", 10)]
    public void Rite_of_Passage_gives_its_Spirit_for_its_seconds(string spirit, int seconds)
    {
        if (!Ready()) return;
        var s = ItemWorldPoe2.World([]);
        s.Tick(1);
        var before = s.CombatStats(1).ToDictionary();
        WornStats.Call(s, "CharmOnUse", new Dictionary<string, int> { [$"charm_possesed_by_{spirit.ToLowerInvariant()}_spirit_for_x_seconds_when_used"] = seconds }, new Dictionary<string, int>(), 2.0);
        s.Tick(2.1);
        Assert.Equal(spirit, s.PossessedBy);
        foreach (var (stat, value) in InstanceSessionPoe2.SpiritsOfTheAzmeri[spirit])
            Assert.Equal(value, s.CombatStats(2.1).GetValueOrDefault(stat) - before.GetValueOrDefault(stat));
        s.Tick(2 + seconds - 0.1);
        Assert.Equal(spirit, s.PossessedBy);
        s.Tick(2 + seconds + 0.1);
        Assert.Null(s.PossessedBy);
        Assert.Equal(before.GetValueOrDefault("base_damage_taken_+%"), s.CombatStats(2 + seconds + 0.1).GetValueOrDefault("base_damage_taken_+%"));
    }
}
