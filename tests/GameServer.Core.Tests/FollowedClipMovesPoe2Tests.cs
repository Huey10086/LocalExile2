using System.Buffers.Binary;
using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The server follows a clip that moves its monster and puts the client's object on its own cell before the next
/// order (PORTING-POE2.md, "A clip that moves its monster"), and every attack's hit time is its clip's own contact.</summary>
[Collection(SharedState.Name)]
public class FollowedClipMovesPoe2Tests : IDisposable
{
    const string Wretch = "Metadata/Monsters/Wretches/StatueWretch";
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public FollowedClipMovesPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    readonly bool _straightOn = InstanceSessionPoe2.BossStraightOn, _noGlide = InstanceSessionPoe2.BossesKeepFromGliding;
    public void Dispose() => (MonsterObjectPoe2.AllowNoDataExtras, InstanceSessionPoe2.BossStraightOn, InstanceSessionPoe2.BossesKeepFromGliding) = (_extras, _straightOn, _noGlide);

    static string Table(string name) => PresetWorldPoe2.Table(name);
    static bool HasMoves => File.Exists(Table("animation-clips.json")) && File.ReadAllText(Table("animation-clips.json")).Contains("\"moves\":", StringComparison.Ordinal);
    static readonly Poe2Monsters.LevelStats[] Levels = [.. Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100 + l * 10, 1, 0, 0, 0, 0))];

    // The slam's own move with its vector's length along the facing replaced (world units; ahead is -y).
    static InstanceSessionPoe2 Session(int x, double? y = null, Func<int, int, bool>? walkable = null)
    {
        var text = File.ReadAllText(Table("animation-clips.json"));
        if (y is { } other)
        {
            var node = JsonNode.Parse(text)!;
            foreach (var move in node["rigs"]![Wretch + ".ao"]!["clips"]!["attack_01"]!["moves"]!.AsArray()) move!["path"]![1]![1] = -other;
            text = node.ToJsonString();
        }
        var made = Poe2Monsters.InArea([new(Wretch, null, null, x, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made with { Kit = Poe2MonsterSkills.Build(TablesPoe2.Skills(Table("monster-skills.json")).Find(Wretch), made) }], random: new Random(1),
            walkable: walkable) { AreaPushes = false, MonsterSkillsEnabled = true, AnimationClips = Poe2AnimationClips.Parse(text) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // The action starts, the hits' times and the placements (0x1dd) of the monster, with its cell on the server at each.
    static List<(double At, int Opcode, (int X, int Y) Cell)> Run(InstanceSessionPoe2 session, double until)
    {
        var seen = new List<(double, int, (int, int))>();
        for (int k = 0; k < until * 33; k++)
            foreach (var m in session.Tick(k / 33.0))
                if (m.Length > 6 && m[0] == 0x01 && m[1] is 0xc8 or 0xdd or 0xcd) seen.Add((k / 33.0, m[1], session.MonsterCell(0, k / 33.0)));
        return seen;
    }

    [Fact]
    public void The_slam_moves_its_monster_until_a_body_is_in_the_way()
    {
        if (!HasMoves) return;
        var session = Session(214);
        var seen = Run(session, 14.6);
        var actions = seen.Where(s => s.Opcode == 0xc8).ToList();
        Assert.True(actions.Count >= 3, $"{actions.Count} actions");
        // Sizes 4 (the player's) and 5: no step nearer than 9 cells, where the real client stopped it too (9.1 to 9.4 cells).
        Assert.Equal(209, actions[1].Cell.X);
        Assert.Equal(actions[1].Cell, actions[2].Cell);
        // The client's object is put on that cell once: the second slam goes nowhere, so nothing is sent after it.
        var placed = Assert.Single(seen, s => s.Opcode == 0xdd && s.At <= actions[2].At);
        Assert.True(placed.At > actions[0].At && placed.At <= actions[1].At && placed.Cell == actions[1].Cell);
    }

    [Theory]
    [InlineData(379.0, 35)]     // free: the whole vector, 379 world units = 34.9 cells
    [InlineData(100.0, 9)]
    public void A_free_way_is_walked_to_its_end(double y, int cells)
    {
        if (!HasMoves) return;
        var session = Session(210, y);      // backwards: nobody is there
        double start = Run(session, 0.5).First(s => s.Opcode == 0xc8).At;
        for (double t = 0.5; t < start + 4.75; t += 0.03) session.Tick(t);
        Assert.InRange(session.MonsterCell(0, start + 4.75).X, 210 + cells - 1, 210 + cells);
    }

    // The client's own cells in clips of Siro (recorded 2026-12-26 in G5_11, the player still on (853, 708)): seconds of the
    // clip, x, y. The slip turns to her before it goes sideways; a charge's end goes back from its aim.
    [Theory]
    [InlineData("slip_attack_01", 853, 708, new[] { .005, 832, 732, .565, 828, 729, .755, 815, 717, .945, 804, 708, 1.135, 792, 697, 2.065, 792, 697 })]
    [InlineData("slip_attack_01", 853, 708, new[] { .028, 874, 732, .598, 868, 737, .788, 855, 749, .968, 844, 758, 1.158, 834, 767, 1.918, 834, 767 })]
    [InlineData("slip_attack_02", 853, 708, new[] { .011, 856, 677, .581, 851, 677, .761, 833, 675, .951, 816, 673, 1.141, 803, 672, 2.091, 803, 672 })]
    [InlineData("blood_hunt_stop_01", 799, 624, new[] { .015, 818, 654, .955, 818, 654, 1.145, 820, 657, 1.335, 823, 662, 1.525, 826, 667, 2.085, 826, 667 })]
    [InlineData("blood_hunt_stop_01", 940, 758, new[] { .015, 839, 700, .955, 839, 700, 1.135, 836, 698, 1.325, 831, 695, 1.705, 825, 692, 2.085, 825, 692 })]
    public void A_clips_move_is_where_the_client_shows_it(string name, int aimX, int aimY, double[] track)
    {
        if (!HasMoves || !File.ReadAllText(Table("animation-clips.json")).Contains("\"turns\":", StringComparison.Ordinal)) return;
        var clip = TablesPoe2.Clips(Table("animation-clips.json")).ClipOf("Metadata/Monsters/GemlingPetMiniboss/GemlingPetMiniboss.ao", name)!;
        var run = new Poe2ClipMove(clip, ((int)track[1], (int)track[2]), (aimX, aimY), 1.15);
        double at = 0;
        for (int k = 0; k < track.Length; k += 3)
        {
            run.Step(track[k] - at, (853, 708), (_, _, _) => true);
            at = track[k];
            double apart = Math.Sqrt(Math.Pow(run.Cell.X - track[k + 1], 2) + Math.Pow(run.Cell.Y - track[k + 2], 2));
            Assert.True(apart <= 3, $"{name} at {at}: {run.Cell}, the client ({track[k + 1]}, {track[k + 2]})");
        }
        Assert.True(run.Over);
    }

    // The client's own cells in clips of five other bosses (recorded 2026-12-26, the player still): the clip's scale, the boss's body and
    // the rate it played at, her cell, then seconds of the action, x, y. A way along the root motion (Geonor, Micata, Torvian), a vector
    // (Tul, past her) and a root motion alone (Morwyn).
    [Theory]
    [InlineData("Baron/Phase2/BaronPhase2.ao", "combo_01", 1.15, 6, 1.93, 393, 1882, new[] { .02, 379, 1896, .31, 385, 1890, .6, 385, 1890, 1.48, 385, 1890 })]
    [InlineData("Baron/Phase2/BaronPhase2.ao", "ice_stab_01", 1.15, 6, 1.89, 393, 1882, new[] { .02, 379, 1896, .75, 379, 1896, .9, 385, 1890, 1.48, 385, 1890 })]
    [InlineData("LeagueIncursionNew/Doctor/MechaQueenOfFilth/MechaQueenOfFilth.ao", "double_slam_01", 1.9, 9, 1, 597, 963, new[] { .02, 583, 977, .29, 582, 978, .56, 587, 973, 1.1, 587, 973, 2.45, 587, 973 })]
    [InlineData("TwilightOrder/TwilightOrderSoldiers/TwilightOrderGuardBoss.ao", "holy_axe_spin_01", 1.5, 4, 1, 324, 2253, new[] { .0, 310, 2267, .24, 314, 2263, .48, 318, 2259, 1.2, 318, 2259, 2.16, 317, 2260 })]
    [InlineData("BreachBossFallenKnight/BreachBossFallenKnight.ao", "shield_throw_start_01", 1.1, 6, 1, 428, 2469, new[] { .02, 414, 2483, .3, 417, 2480, .58, 429, 2468, .86, 440, 2457, 1.13, 446, 2451, 1.27, 446, 2451 })]
    [InlineData("VaalMonsters/ViperNapuatzi/ViperNapuatziAzmeri.ao", "spear_dash_bwd_01", 1, 4, 1, 1942, 5171, new[] { .02, 1936, 5177, .2, 1926, 5187, .37, 1917, 5196, .55, 1911, 5202, .72, 1909, 5204, .99, 1908, 5205 })]
    public void A_boss_is_where_the_client_shows_him(string ao, string name, double scale, int size, double rate, int herX, int herY, double[] track)
    {
        if (!HasMoves || TablesPoe2.Clips(Table("animation-clips.json")).ClipOf("Metadata/Monsters/" + ao, name) is not { } clip) return;
        var run = new Poe2ClipMove(clip, ((int)track[1], (int)track[2]), (herX, herY), scale);
        double at = 0;
        bool Free((int X, int Y) here, (int X, int Y) there, string stops) => stops is not ("Everything" or "ObjectsOnly")
            || Math.Pow(there.X - herX, 2) + Math.Pow(there.Y - herY, 2) >= Math.Pow(size + 4, 2);
        for (int k = 0; k < track.Length; k += 3)
        {
            run.Step((track[k] - at) * rate, (herX, herY), Free);
            at = track[k];
            double apart = Math.Sqrt(Math.Pow(run.Cell.X - track[k + 1], 2) + Math.Pow(run.Cell.Y - track[k + 2], 2));
            Assert.True(apart <= 3, $"{name} at {at}: {run.Cell}, the client ({track[k + 1]}, {track[k + 2]})");
        }
    }

    // Siro's melee (by its root motion) and his table charges as the client showed them against a player who stands and one who
    // circles him (recorded 2026-12-26 in G5_11, 15:44): the skill, the action's sequence, his cell and his aim at its start, her
    // way and his (seconds, x, y). The server had left him where he began.
    [Theory]
    [InlineData(0x102, 32771, 872, 688, 853, 708, new[] { 0.0, 853, 708 },
        new[] { 0.0, 872, 688, 0.227, 873, 687, 0.437, 877, 683, 0.657, 878, 682, 0.867, 877, 683, 1.087, 868, 692, 1.297, 865, 696, 1.517, 865, 696, 1.567, 865, 696 })]
    [InlineData(0x117, 32772, 865, 696, 853, 708, new[] { 0.0, 853, 708 },
        new[] { 0.0, 865, 696, 0.22, 865, 696, 0.44, 865, 696, 0.66, 865, 696, 0.87, 865, 696, 1.09, 866, 695, 1.3, 870, 691, 1.52, 875, 686, 1.73, 876, 685, 1.95, 876, 685, 2.16, 876, 685, 2.19, 876, 685 })]
    [InlineData(0x106, 32777, 840, 732, 845, 716, new[] { 0.0, 845, 716 },
        new[] { 0.0, 840, 732, 0.214, 840, 733, 0.434, 836, 744, 0.654, 833, 753, 0.864, 833, 753, 1.084, 833, 753, 1.304, 833, 753, 1.514, 833, 753, 1.734, 843, 720, 1.944, 859, 669, 2.164, 864, 654, 2.374, 864, 654, 2.594, 864, 654, 2.624, 864, 654 })]
    [InlineData(0x102, 32782, 817, 704, 845, 716, new[] { 0.0, 845, 716 },
        new[] { 0.0, 817, 704, 0.237, 816, 704, 0.447, 816, 704, 0.667, 821, 706, 0.887, 827, 709, 1.097, 830, 710, 1.317, 830, 710, 1.527, 830, 710, 1.747, 830, 710, 1.907, 830, 710 })]
    [InlineData(0x102, 32785, 830, 710, 845, 716, new[] { 0.0, 845, 716 },
        new[] { 0.0, 830, 710, 0.233, 827, 709, 0.453, 823, 707, 0.663, 822, 707, 0.883, 824, 708, 1.093, 830, 710, 1.313, 830, 710, 1.523, 830, 710, 1.583, 830, 710 })]
    [InlineData(0x118, 32771, 838, 723, 824, 733, new[] { 0.0, 824, 733, 0.192, 820, 727, 0.402, 820, 719, 0.622, 823, 713, 0.842, 829, 707, 1.052, 835, 703, 1.272, 843, 703, 1.492, 849, 704, 1.702, 855, 710, 1.922, 858, 707, 2.142, 856, 713 },
        new[] { 0.0, 840, 722, 0.212, 838, 723, 0.432, 838, 723, 0.652, 838, 723, 0.862, 838, 723, 1.082, 838, 723, 1.302, 844, 719, 1.522, 850, 715, 1.732, 851, 714, 1.952, 851, 714, 2.172, 851, 714, 2.192, 851, 714 })]
    [InlineData(0x102, 32778, 876, 727, 863, 735, new[] { 0.0, 863, 735, 0.198, 859, 732, 0.408, 859, 725, 0.628, 859, 716, 0.848, 863, 711, 1.058, 866, 704, 1.278, 872, 699, 1.498, 879, 699 },
        new[] { 0.0, 876, 727, 0.218, 877, 726, 0.438, 882, 723, 0.658, 883, 722, 0.868, 882, 723, 1.088, 873, 728, 1.308, 862, 735, 1.528, 859, 737, 1.578, 859, 737 })]
    [InlineData(0x117, 32791, 857, 753, 879, 774, new[] { 0.0, 879, 774, 0.197, 880, 770, 0.407, 883, 763, 0.627, 887, 757, 0.847, 886, 750, 1.067, 879, 746, 1.277, 880, 738, 1.497, 878, 731, 1.717, 875, 725, 1.937, 875, 717, 2.147, 876, 709 },
        new[] { 0.0, 857, 753, 0.217, 866, 762, 0.437, 866, 762, 0.657, 866, 762, 0.877, 866, 762, 1.097, 866, 762, 1.307, 861, 757, 1.527, 856, 752, 1.747, 855, 751, 1.957, 855, 751, 2.177, 855, 751, 2.227, 855, 751 })]
    // The three below: a step of his was refused, by the wall behind him or by her body, and he stayed there to the clip's end although
    // she went away (look-join5, 2026-12-27; the server ran on for 21 to 29 cells).
    [InlineData(0x102, 32787, 845, 783, 865, 780, new[] { 0.0, 865, 780, 0.006, 864, 782, 0.066, 864, 783, 0.096, 863, 785, 0.126, 862, 786, 0.156, 861, 787, 0.326, 860, 787, 1.166, 861, 786, 1.226, 862, 785, 1.256, 863, 784, 1.286, 865, 782, 1.316, 866, 781, 1.346, 867, 780, 1.376, 867, 778, 1.396, 867, 777, 1.426, 867, 775, 1.486, 867, 773, 1.516, 867, 772, 1.546, 867, 770, 1.576, 867, 768, 1.636, 865, 765, 1.666, 864, 764, 1.686, 863, 763, 1.726, 862, 762, 1.776, 860, 762, 1.806, 858, 762, 1.836, 856, 762, 1.866, 855, 763, 1.896, 853, 763 },
        new[] { 0.0, 845, 783, 0.186, 845, 783, 0.386, 844, 783, 0.586, 844, 783, 0.786, 844, 783, 0.986, 844, 783, 1.196, 844, 783, 1.396, 844, 783, 1.606, 844, 783, 1.806, 844, 783 })]
    [InlineData(0x102, 32776, 804, 783, 807, 763, new[] { 0.0, 807, 763, 0.027, 809, 763, 0.057, 811, 763, 0.117, 813, 765, 0.177, 814, 766, 0.197, 815, 767, 0.227, 816, 769, 0.257, 817, 770, 0.287, 818, 771, 0.317, 820, 773, 0.347, 820, 774, 0.377, 821, 775, 0.407, 823, 777, 0.467, 824, 778, 0.487, 824, 779, 0.517, 825, 781, 0.547, 826, 783, 0.577, 827, 783, 0.607, 827, 784, 0.667, 825, 784, 0.697, 823, 785, 0.727, 823, 786, 0.757, 824, 786, 0.787, 826, 786, 0.817, 826, 787, 0.837, 825, 787, 0.867, 823, 787, 0.897, 822, 787, 0.957, 823, 787, 0.987, 825, 787, 1.017, 827, 787, 1.077, 825, 787, 1.097, 823, 787, 1.157, 822, 787, 1.187, 820, 787 },
        new[] { 0.0, 804, 783, 0.197, 804, 783, 0.407, 804, 783, 0.607, 804, 783, 0.817, 804, 783, 1.017, 804, 783, 1.217, 804, 783, 1.417, 804, 783 })]
    [InlineData(0x102, 32777, 812, 765, 809, 781, new[] { 0.0, 809, 781, 0.335, 809, 780, 0.915, 811, 781, 0.945, 813, 782, 0.975, 814, 782, 1.005, 815, 782, 1.035, 817, 782, 1.085, 819, 782, 1.115, 821, 782, 1.145, 822, 782, 1.175, 824, 782, 1.205, 826, 782, 1.235, 827, 781, 1.265, 828, 780, 1.295, 829, 779, 1.355, 829, 777, 1.375, 829, 774, 1.435, 829, 772, 1.465, 829, 770, 1.495, 829, 769, 1.525, 829, 767, 1.555, 828, 768, 1.615, 828, 769, 1.645, 826, 772, 1.705, 827, 771, 1.725, 828, 769, 1.755, 829, 768, 1.785, 829, 766, 1.815, 828, 767, 1.875, 828, 768, 1.905, 827, 770 },
        new[] { 0.0, 812, 765, 0.195, 812, 765, 0.395, 812, 764, 0.595, 812, 764, 0.795, 812, 764, 1.005, 812, 764, 1.205, 812, 764, 1.405, 812, 764, 1.615, 812, 764, 1.815, 812, 764 })]
    // (The leap with the thrown blades: her body stopped its step back.)
    [InlineData(0x105, 32772, 848, 736, 834, 748, new[] { 0.0, 834, 748, 0.110, 829, 743, 0.220, 829, 738, 0.310, 830, 733, 0.400, 830, 729, 0.510, 832, 724, 0.630, 836, 720, 0.740, 842, 717, 0.860, 847, 718, 0.980, 853, 717, 1.120, 858, 718, 1.240, 864, 722, 1.350, 867, 726, 1.470, 869, 732, 1.580, 868, 737, 1.700, 867, 743, 1.810, 863, 747, 1.930, 858, 751, 2.020, 855, 754, 2.130, 849, 755, 2.250, 844, 755, 2.360, 837, 753, 2.480, 834, 750, 2.600, 829, 745, 2.710, 829, 740, 2.830, 830, 733 },
        new[] { 0.0, 848, 736, 0.190, 848, 736, 0.400, 848, 736, 0.600, 848, 736, 0.800, 850, 734, 1.010, 852, 733, 1.210, 852, 733, 1.410, 852, 733, 1.610, 852, 733, 1.810, 852, 733, 2.020, 852, 733, 2.220, 852, 733, 2.420, 852, 733, 2.620, 852, 733, 2.830, 852, 733 })]
    public void A_melee_and_a_charge_go_where_the_client_shows_them(int skill, int sequence, int x, int y, int aimX, int aimY, double[] her, double[] track)
    {
        if (!HasRoots) return;
        var clips = TablesPoe2.Clips(Table("animation-clips.json"));
        var run = Played(clips, TablesPoe2.Bosses(Table("bosses.json")), (uint)skill, (ushort)sequence, (x, y), (aimX, aimY));
        double at = 0;
        var apart = new List<double>();
        for (int k = 0; k < track.Length; k += 3)
        {
            // (A root motion hangs on the client's frames: the melee is played at the record's, 33.0 ms each, whole ones; the cell's
            // reading was a frame ahead of the drawn body's in the records.)
            double until = skill == 0x102 ? track[k] + 0.033 : track[k], frame = skill == 0x102 ? 0.033 : 1 / 60.0;
            for (; at < until - 1e-9 && (skill != 0x102 || at + frame <= until); at = Math.Min(until, at + frame))
            {
                int h = 0;
                while (h + 3 < her.Length && her[h + 3] <= at) h += 3;
                (int X, int Y) player = ((int)her[h + 1], (int)her[h + 2]);
                run.Step(Math.Min(frame, until - at), player, (here, there, stops) => Arena(there.X, there.Y) && (stops == "Terrain" || Passes(here, there, player)));
            }
            apart.Add(Math.Sqrt(Math.Pow(run.Cell.X - track[k + 1], 2) + Math.Pow(run.Cell.Y - track[k + 2], 2)));
        }
        string text = $"{skill:x} {string.Join(" ", apart.Select(a => a.ToString("0.0")))}";
        Assert.True(apart[^1] <= 2, text);
        // (In a run of 160 cells a second one look can be a frame or two off.)
        Assert.True(apart.Count(a => a > 3) <= 1, text);
    }

    // The first step that is refused ends a root motion (0x1420f4150 → 0x1420fe550), whatever is in the way and however short: he neither
    // comes after his clip nor goes on with it. The clip still counts to its own end.
    [Theory]
    [InlineData("a body in front", 0.45, 0.55)]
    [InlineData("the wall behind", 0.0, 0.2)]
    [InlineData("nothing", 9.0, 9.0)]
    public void A_refused_step_ends_a_root_motion(string what, double from, double to)
    {
        var run = new Poe2ClipMove(new(1000, Root: [0, -50, -50, 0, 100, 200, 300, 400, 400, 400, 400]), (100, 100), (150, 100), 1);
        double at = 0;
        (int X, int Y)? held = null;
        bool wasOver = false;
        for (; at < 1; at += 1 / 60.0)
        {
            double now = at;
            run.Step(1 / 60.0, (150, 100), (here, _, _) =>
            {
                if (now < from || now >= to) return true;
                held ??= here;
                return false;
            });
            if (at < 0.6) wasOver |= run.Over;
            if (held is { } cell) Assert.Equal(cell, run.Cell);
        }
        Assert.Equal(what != "nothing", held is not null);
        if (held is null) Assert.Equal((137, 100), run.Cell);
        Assert.False(wasOver);
        Assert.True(run.Over);
    }

    // The turns to the target have degrees a second, and not of the clip: Count Geonor's combo plays at 1.9 and turned 49 to 58 degrees in its
    // windows (lab, 2026-12-27), 52 by the second. The third word is the rate the other way round (0x141c16110).
    [Theory]
    [InlineData(1, 120, 50, 90)]
    [InlineData(2, 60, 50, 90)]
    [InlineData(2, 15, -50, 270)]
    public void A_clip_that_plays_faster_does_not_turn_faster(double pace, double turned, int side, double wanted)
    {
        var run = new Poe2ClipMove(new(2000, Root: [0, 0]) { Turns = [new(0, 1000, "face", [30, 0, 120])] }, (100, 100), (150, 100), 1) { Pace = pace };
        for (int k = 0; k < 100; k++) run.Step(0.01, (100, 100 + side), (_, _, _) => true);
        double degrees = Math.Abs(run.Facing) * 180 / Math.PI;
        Assert.InRange(degrees, Math.Min(90, turned) - 1.5, Math.Min(90, turned) + 1.5);
        Assert.Equal(wanted == 90, run.Facing > 0);
    }

    // The King in the Mists' shot (spellcast_01): its target update has 0 for its third word, so he goes for the place she had when it began, however far she
    // has run (Follows). His end and her cell each 0.1 s of the clip, from his cell at its start; the first five recorded on the official server, 28 Dec, 1.0.1,
    // the others in the real client on ours.
    [Theory]
    [InlineData(-12, -3, new[] { -31, -8, -29, -10, -27, -12, -25, -14, -23, -16, -22, -17, -21, -18, -20, -19, -19, -20, -18, -21, -18, -22, -18, -22, -17, -23 })]
    [InlineData(11, -7, new[] { 32, -21, 32, -25, 31, -29, 29, -31, 26, -34, 25, -35, 25, -35, 25, -35, 26, -34, 29, -31, 32, -28, 35, -25, 38, -22 })]
    [InlineData(-4, -12, new[] { -9, -28, -8, -29, -7, -30, 0, -38, 6, -44, 10, -49, 14, -53, 17, -53, 19, -51, 21, -49, 23, -48, 24, -47, 25, -46 })]
    [InlineData(-8, -10, new[] { -26, -33, -26, -33, -24, -31, -21, -28, -18, -25, -14, -25, -10, -25, -7, -25, -3, -25, 1, -25, 5, -25, 9, -25, 12, -25 })]
    [InlineData(13, 1, new[] { 34, 2, 36, 0, 38, -2, 39, -4, 40, -6, 38, -9, 37, -10, 36, -11, 34, -13, 32, -15, 30, -17, 28, -19, 27, -20 })]
    [InlineData(-4, 12, new[] { -7, 20, -7, 20, -7, 20, -10, 12, -13, 3, -16, -4, -17, -7, -19, -11, -20, -14, -21, -16, -21, -18, -22, -20, -23, -22 })]
    [InlineData(5, 12, new[] { 12, 28, 12, 35, 12, 39, 12, 41, 12, 41, 12, 41, 12, 41, 12, 41, 12, 41, 12, 41, 12, 41, 12, 41, 12, 41 })]
    [InlineData(1, 13, new[] { 5, 34, 9, 36, 13, 38, 15, 39, 18, 40, 19, 41, 21, 42, 23, 43, 25, 44, 25, 44, 26, 44, 26, 44, 35, 41 })]
    [InlineData(13, 3, new[] { 46, 8, 46, 6, 49, -2, 52, -9, 53, -13, 54, -16, 56, -20, 57, -22, 58, -24, 59, -27, 59, -28, 57, -26, 55, -24 })]
    public void The_Kings_shot_does_not_turn_after_her(int endX, int endY, int[] her)
    {
        var clip = new Poe2AnimationClips.Clip(1266, Moves: [new(100, 398, "Everything", [[100, 0], [398, 27.6]], Turns: true), new(833, 1033, "Everything", [[833, 0], [1033, 84.28]], Turns: true)])
        {
            Turns = [new(100, 371, "update", [90, 0, 0])],
        };
        var run = new Poe2ClipMove(clip, (0, 0), (her[0], her[1]), 1.25);
        for (int frame = 0; frame < 76; frame++)
        {
            int k = Math.Min(frame / 6, her.Length / 2 - 1) * 2;
            run.Step(1 / 60.0, (her[k], her[k + 1]), (_, _, _) => true);
        }
        Assert.InRange(Math.Sqrt(Math.Pow(run.Cell.X - endX, 2) + Math.Pow(run.Cell.Y - endY, 2)), 0, 1.6);
    }

    // A target update can name a rate for each side (32 boss clips, e.g. ArbiterOfDivinityBoss's attack_02, 90 and 360 degrees a second); its first
    // rate, 0, is then not "at once". To a side without a rate it turns the other way round (0x142081460, 0x141c16c4d).
    [Theory]
    [InlineData(90, 360, 50, 36)]
    [InlineData(90, 360, -50, -9)]
    [InlineData(0, 60, -50, 6)]
    [InlineData(0, 0, -50, -90)]
    public void A_target_update_has_a_rate_for_each_side(float left, float right, int side, double turned)
    {
        var run = new Poe2ClipMove(new(2000, Root: [0, 0]) { Turns = [new(0, 1000, "update", [0, 0, 1, 100, 0, left, right])] }, (100, 100), (150, 100), 1);
        for (int k = 0; k < 10; k++) run.Step(0.01, (100, 100 + side), (_, _, _) => true);
        Assert.InRange(run.Facing * 180 / Math.PI, turned - 1, turned + 1);
    }

    // A move with a vector of its own is timed by the clip's root motion (Geonor's attack_02: 248 units, he stands the first eighth and
    // is slow at the end); without one it goes evenly.
    [Theory]
    [InlineData(true, 100, 115)]
    [InlineData(false, 110, 115)]
    public void A_move_is_timed_by_the_clips_root_motion(bool root, int half, int late)
    {
        var run = new Poe2ClipMove(new(1000, Moves: [new(0, 1000, "Everything", [[0, 0], [1000, 217.4]])], Root: root ? [0, 0, 0, 100, 200] : null),
            (100, 100), (150, 100), 1);
        run.Step(0.5, (150, 100), (_, _, _) => true);
        Assert.InRange(run.Cell.X, half - 1, half);
        run.Step(0.25, (150, 100), (_, _, _) => true);
        Assert.InRange(run.Cell.X, root ? 109 : late - 1, root ? 110 : late);
        run.Step(0.25, (150, 100), (_, _, _) => true);
        Assert.Equal((120, 100), run.Cell);
    }

    // A move along the clip's root motion goes piece by piece: a step back of whole cells is gone (Morwyn's serpent strike), one of less
    // than half a cell is not (Torvian's rock_toss).
    [Theory]
    [InlineData(-54.35, 95)]
    [InlineData(-4, 100)]
    public void A_move_goes_a_great_step_back_and_not_a_small_one(double back, int least)
    {
        var run = new Poe2ClipMove(new(1000, Moves: [new(0, 1000, "Everything", [[0, 0], [500, (float)back], [1000, 217.4f]])]), (100, 100), (150, 100), 1);
        int most = 100;
        for (int k = 0; k < 120; k++)
        {
            run.Step(1 / 120.0, (300, 100), (_, _, _) => true);
            most = Math.Min(most, run.Cell.X);
        }
        Assert.Equal((least, 120), (most, run.Cell.X));
    }

    // At a wall such a move stands until its object has turned to where it is open, and goes on from there (Torvian's holy_axe_spin_01 at the
    // arena's west wall, lab 2026-12-27); the rest of its way is as long as if he had never stood.
    [Fact]
    public void A_move_that_a_wall_stops_goes_on_when_its_object_has_turned()
    {
        var run = new Poe2ClipMove(new(1000, Moves: [new(0, 1000, "Everything", [[0, 0], [500, 163.05], [1000, 326.1]], Turns: true)])
            { Turns = [new(0, 1000, "update", [90, 0, 1])] }, (100, 100), (150, 100), 1);
        bool stood = false;
        (int X, int Y) last = run.Cell;
        for (int k = 0; k < 60; k++)
        {
            run.Step(1 / 60.0, (100, 300), (_, there, stops) => stops != "Terrain" || there.X <= 105);
            stood |= k is > 20 and < 40 && run.Cell == last;
            last = run.Cell;
        }
        Assert.True(stood);
        Assert.InRange(run.Cell.X, 103, 105);
        Assert.InRange(run.Cell.Y, 106, 114);
    }

    // A boss who turns all the while he moves along a curve: with one piece of it left he goes all of the way (Morwyn's spear_cyclone_start_01,
    // Micata's double_slam_01, lab 2026-12-27), with a turning point still to come he loses the part of a cell at each new way (Connal, Torvian),
    // and so he does in a move with a vector of its own (Geonor's attack_02, Tonqui's dash_left_01).
    [Theory]
    [InlineData("one piece", 27, 34)]
    [InlineData("turns back later", 0, 20)]
    [InlineData("a vector", 0, 20)]
    public void A_turning_boss_loses_parts_of_cells_only_before_a_turning_point(string curve, double least, double most)
    {
        double[][] path = curve switch
        {
            "one piece" => [[0, 0], [500, 163.05], [1000, 326.1]],
            "turns back later" => [[0, 0], [500, 163.05], [1000, 326.1], [1100, 300]],
            _ => [[0, 0], [1000, 326.1]],
        };
        var run = new Poe2ClipMove(new(1100, Moves: [new(0, (int)path[^1][0], "Everything", path, Turns: true)])
            { Turns = [new(0, 1000, "update", [0, 0, 1])] }, (500, 500), (600, 500), 1);
        double walked = 0;
        for (int k = 0; k < 120; k++)
        {
            double way = k / 120.0 * 110 * Math.PI / 180;
            var last = run.Cell;
            run.Step(1 / 120.0, (last.X + (int)Math.Round(400 * Math.Cos(way)), last.Y + (int)Math.Round(400 * Math.Sin(way))), (_, _, _) => true);
            walked += Math.Sqrt(Math.Pow(run.Cell.X - last.X, 2) + Math.Pow(run.Cell.Y - last.Y, 2));
        }
        Assert.InRange(walked, least, most);
    }

    // The jump to the target of Morwyn (spear_attack_jump_move_01): the player is in its way for a moment and slips off to the side, his object turns
    // after her, and he goes on past her the way he set out (lab 2026-12-27: 1899, 5251 to 1945, 5224; the server went after her, 41 cells off).
    // A move that steers does turn after her.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_jump_to_the_target_keeps_its_way_past_a_body(bool steers)
    {
        var run = new Poe2ClipMove(new(850, Moves: [new(53, 551, "Everything", [[53, 0], [551, 600]], Turns: steers, ToTarget: true)])
            { Turns = [new(51, 318, "update", [0, 0, 1])] }, (100, 100), (120, 100), 1);
        for (int k = 0; k < 80; k++)
        {
            double t = k / 120.0;
            run.Step(1 / 120.0, t < 0.1 ? (120, 100) : (112, 160), (_, there, stops) => stops == "Terrain" || t >= 0.2 || there.X <= 108);
        }
        if (steers) Assert.True(run.Cell.Y > 120, $"{run.Cell}");
        else Assert.Equal(100, run.Cell.Y);
        if (!steers) Assert.InRange(run.Cell.X, 140, 156);
    }

    // The client cuts a root motion at its turning points and reads each piece from where it left the curve (0x1421ba700). A piece that comes to
    // no cell does not read on, so the next is read from it: here an even one, for a run back that starts slowly on the curve. After a
    // piece of three cells the same run follows the curve. The end and its time are the same.
    [Theory]
    [InlineData(4, 18, 64)]
    [InlineData(33, 1, 64)]
    public void A_piece_of_a_root_motion_that_comes_to_no_cell_leaves_the_next_even(int first, int half, int end)
    {
        var run = new Poe2ClipMove(new(1000, Root: [0, first / 2f, first, first - 1, first - 4, -10, -20, -150, -300, -390, -396]), (100, 100), (150, 100), 1);
        run.Step(0.2, (150, 100), (_, _, _) => true);
        int from = run.Cell.X;
        Assert.Equal(first == 4 ? 100 : 103, from);
        run.Step(0.4, (150, 100), (_, _, _) => true);
        // (The curve has it 2.2 cells back by then, or 4.9 from the three cells on.)
        Assert.InRange(from - run.Cell.X, first == 4 ? half - 1 : half, first == 4 ? half + 1 : 6);
        Assert.False(run.Over);
        run.Step(0.4, (150, 100), (_, _, _) => true);
        Assert.Equal((end, 100), run.Cell);
        Assert.True(run.Over);
    }

    // Siro's 0x107 as the client showed it (look-base9, standing 25.24 and 43.72, circling 4.65): received, never begun, and he
    // stood where he was until the server's glide took him away. No start of it is sent; his other charges have their row.
    // The first move ends 10.4 cells on, still in cell 110; the second leads aside past a corner whose nearest closed cell is (111, 100). From
    // the middle of cell 110 its first step is (110, 101), from 110.4 it would be the closed one, and he would stand for the rest of the move
    // (Siro's combo on the doorway's corner, lab 2026-12-27: 39.8 cells apart).
    [Fact]
    public void Each_move_starts_from_the_middle_of_its_cell()
    {
        double first = 10.4 / MonsterWalk.UnitsToCells;
        var run = new Poe2ClipMove(new(1000, Moves: [new(0, 300, "Terrain", [[0, 0], [300, first]]), new(500, 900, "Terrain", [[500, 0], [900, 100]], Side: 200)]),
            (100, 100), (150, 100), 1);
        run.Step(0.4, (150, 100), (_, _, _) => true);
        Assert.Equal((110, 100), run.Cell);
        run.Step(0.6, (150, 100), (_, there, _) => there is not { X: >= 111, Y: <= 100 });
        Assert.Equal(119, run.Cell.X);              // 9.2 cells ahead and 18.4 aside, the last step of 1/120 s more or less
        Assert.InRange(run.Cell.Y, 118, 119);
    }

    // Jamanra's summons names no Animation: its class asks for SpellAreaOfEffect, triple_slash_01 (tour-JamanratheRisenKMA, 4.10 to 9.37 s).
    [Fact]
    public void A_skill_without_a_key_lasts_as_long_as_the_clip_its_class_asks_for()
    {
        if (!HasRoots || !InstanceSessionPoe2.AskedClips) return;
        const string id = "Metadata/Monsters/PerennialKingHumanBoss";
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        var made = Poe2Monsters.InArea([new(id, null, null, 448, 2173, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 40, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 462, GridY: 2159, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        string? KeyOf(string skill) => (string?)typeof(InstanceSessionPoe2).GetMethod("KeyOfSkill", any)!.Invoke(session, [0, bosses.Find(id)!.Skills.Single(s => s.Id == skill), false]);
        Assert.Equal("SpellAreaOfEffect", KeyOf("SSMPerennialKingCorruptionTotem"));
        Assert.Equal("SpellAreaOfEffectCold", KeyOf("GSPerennialKingBigBeam"));
        Assert.Null(KeyOf("DoLiterallyNothing"));
        double lasts = (double)typeof(InstanceSessionPoe2).GetMethod("ClipSecondsOf", any)!.Invoke(session, [0, KeyOf("SSMPerennialKingCorruptionTotem"), 1.0, (ushort)0x8002])!;
        Assert.InRange(lasts, 5, 6);
    }

    [Fact]
    public void A_charge_the_client_has_no_row_for_is_not_started()
    {
        if (!HasRoots) return;
        var clips = TablesPoe2.Clips(Table("animation-clips.json"));
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        var boss = bosses.Find(SiroId)!;
        var whole = BossScriptPoe2.FromData(boss);
        var (_, dropped) = Poe2ActionStart.Of(clips, boss, whole);
        Assert.Contains(dropped, d => d.Effect == "TCGemlingBossBloodHuntEmpowered" && d.Why.Contains("57", StringComparison.Ordinal));
        Assert.Single(dropped, d => d.Effect.StartsWith("TCGemling", StringComparison.Ordinal));
        var without = bosses.All.SelectMany(b => b.Skills).Where(s => Poe2ActionStart.NoCharge(clips, s.Active, s.SkillId) is not null).Select(s => s.Id).Distinct();
        Assert.Equal(["TCGemlingBossBloodHuntEmpowered"], without);
    }

    // Rathbreaker's charge starts from 60 cells by its row: next to her the client runs him away first (tour-RathbreakerB, 2026-12-27: from
    // (1015, 724) to (1011, 776), 56.6 cells from her) and then charges back at her. The server lets him make both ways. His other one, of the
    // class drive_by_charge, starts from 30 - 1 - 3 cells and runs to her very cell (tour-RathbreakerMA: 26.6 cells, then beside her in 0.2 s).
    [Theory]
    [InlineData("TCRathbreakerDrivebyCharge", 56, 62, 2.5, 14)]
    [InlineData("RathbreakerCharge", 26, 32, 1.8, 3)]
    public void A_charge_with_a_least_distance_is_run_up_to(string skill, double least, double most, double after, double beside)
    {
        if (!HasRoots) return;
        const string id = "Metadata/Monsters/HyenaMonster/RathbreakerBoss";
        var data = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Table("animation-clips.json")))!;
        (data["tableCharges"]!["23"]!["near"], data["tableCharges"]!["23"]!["far"]) = (60, 100);       // the row's; an older file has not got them
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, data.ToJsonString());
            var bosses = TablesPoe2.Bosses(Table("bosses.json"));
            int index = bosses.Find(id)!.Skills.ToList().FindIndex(s => s.Id == skill);
            uint charge = ActorSkillsPoe2.FirstSkillId + (uint)index;
            var made = Poe2Monsters.InArea([new(id, null, null, 1008, 731, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 40, Levels, []).Single();
            var player = (X: 1019, Y: 720);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [made], random: new Random(1), walkable: (x, y) => x is >= 980 and <= 1080 && y is >= 716 and <= 830)
            { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(file) };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            double Away(double t) => session.MonsterCell(0, t) is var (x, y) ? Math.Sqrt(Math.Pow(x - player.X, 2) + Math.Pow(y - player.Y, 2)) : 0;
            int charges = 0;
            for (double t = 0, last = -10; t < 120 && charges < 3; t += 1 / 30.0)
            {
                foreach (var m in session.Tick(t))
                {
                    if (m.Length < 24 || m[0] != 0x01 || m[1] != 0xc8 || t - last < 5) continue;
                    int q = (m[14] & 0x80) != 0 ? 19 : 15;
                    for (int n = 0; n < 4; n++) Int(m, ref q);
                    if (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q)) != charge) continue;
                    Assert.InRange(Away(t), least, most);
                    (last, charges) = (t, charges + 1);
                    // Nothing pushes him out of it (skill_cannot_be_knocked_back); his other charge has no such stat.
                    Assert.Equal(skill == "TCRathbreakerDrivebyCharge", (bool)typeof(InstanceSessionPoe2).GetMethod("RefusesPush",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(session, [0, t])!);
                }
                if (charges > 0 && t > last + after && t < last + after + 0.1) Assert.InRange(Away(t), 0, beside);
            }
            Assert.Equal(3, charges);
        }
        finally { File.Delete(file); }
    }

    // The Precursor Separator's least attack distance is 20: beside her (9 cells) the client walks him away before a melee and starts it from 16
    // cells (tour-PrecursorSeparatB, 2026-12-27: 10.21 s and 11.73 s, from (873, 854) to (875, 861), she on (873, 845)). So does the server.
    [Fact]
    public void A_melee_with_a_least_distance_is_stepped_back_for()
    {
        if (!HasRoots) return;
        const string id = "Metadata/Monsters/PrecursorReactorGuardians/Centipedes/CentipedeReactorGuardian1_";
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        if (bosses.Find(id) is not { } boss) return;
        var melees = boss.Skills.Select((s, n) => (s, n)).Where(x => x.s.Active == "melee").Select(x => ActorSkillsPoe2.FirstSkillId + (uint)x.n).ToHashSet();
        var made = Poe2Monsters.InArea([new(id, null, null, 873, 854, 0)], TablesPoe2.Varieties(Table("monster-varieties-endgame.json")), 65, Levels, []).Single();
        var player = (X: 873, Y: 845);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1), walkable: (x, y) => x is >= 773 and <= 973 && y is >= 745 and <= 945)
        { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var from = new List<double>();
        for (double t = 0; t < 120 && from.Count < 6; t += 1 / 30.0)
            foreach (var m in session.Tick(t))
            {
                if (m.Length < 24 || m[0] != 0x01 || m[1] != 0xc8) continue;
                int q = (m[14] & 0x80) != 0 ? 19 : 15;
                for (int n = 0; n < 4; n++) Int(m, ref q);
                if (!melees.Contains(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q)))) continue;
                var (x, y) = session.MonsterCell(0, t);
                from.Add(Math.Sqrt(Math.Pow(x - player.X, 2) + Math.Pow(y - player.Y, 2)));
            }
        Assert.True(from.Count >= 3, $"{from.Count} melees");
        Assert.All(from, d => Assert.InRange(d, 15.5, 60));
    }

    static bool HasRoots => HasMoves && File.ReadAllText(Table("animation-clips.json")).Contains("\"tableCharges\":", StringComparison.Ordinal);
    const string SiroId = "Metadata/Monsters/GemlingPetMiniboss/GemlingBoss";
    // The part of his arena the two walks went through: the wall north-east of it ended the charge and nothing else.
    static bool Arena(int x, int y) => x is >= 778 and <= 899 && y is >= 654 and <= 783;
    static bool Passes((int, int) here, (int, int) there, (int X, int Y) player) =>
        Poe2Bodies.WalkUntilBlocked([here, there], 12, [new(player.X, player.Y, Poe2ClientReach.Player.Size)])[^1] == there;

    // What the client plays for one of Siro's actions.
    static Poe2ClipMove Played(Poe2AnimationClips clips, Poe2Bosses bosses, uint skillId, ushort sequence, (int X, int Y) at, (int X, int Y) aim, bool steered = false)
    {
        var skill = bosses.Find(SiroId)!.Skills[(int)(skillId - ActorSkillsPoe2.FirstSkillId)];
        Poe2AnimationClips.Clip Clip(string key) => clips.Played(SiroId, key, sequence, null, 1) is { } t ? clips.ClipOf(t.Ao, t.Clip)! : new(1000);
        if (skill.Active != "table_charge") return new(Clip(skill.Animation ?? "Melee"), at, aim, 1.15) { Steered = steered, Frame = skillId == 0x102 ? 0.033 : 1 / 120.0 };
        var row = clips.TableCharges[skill.SkillId.ToString()];
        return new Poe2TableCharge(row.Start ? Clip("ChargeStart") : null, Clip("ChargeEnd"), at, aim, 1.15, row, own: 32);     // his MovementSpeed
    }

    // The run goes at the actor's own speed with the row's haste. Recorded (cells a second): Rathbreaker 59.5 in five runs of four parts
    // (2026-12-27, 45 + 32 %), Siro 159 (32 + 400 %), the enraged Miller 26 (16 + 65 %); the row's own speed gives 87, 158 and 104.
    [Theory]
    [InlineData(45, 943.4, 32, 32, 0, 59.4)]
    [InlineData(32, 1714.3, 400, 0, 0, 160)]
    [InlineData(16, 1132.1, 65, 0, 0, 26.4)]
    [InlineData(20, 1200, 100, 200, 200, 50)]      // the haste grows: 100 % to 200 % in half a second
    public void A_table_charge_runs_at_its_actors_speed(double own, double speed, int haste, int most, int aSecond, double cells)
    {
        var charge = new Poe2TableCharge(null, new(1000), (0, 0), (5000, 0), 1, new(false, speed, 5, Haste: haste, HasteMost: most, HasteASecond: aSecond), own: own);
        charge.Step(0.5, (5000, 0), (_, _, _) => true);
        Assert.InRange(charge.Cell.X, cells / 2 - 1.5, cells / 2 + 1.5);
    }

    // Recorded on the official server (27 Dec 2026) and on our own client: the haste is added to all that moves him.
    [Theory]
    [InlineData(242, 1.16, 57.3)]           // his first charge, official
    [InlineData(65, 2.2 * 1.16, 51.3)]      // enraged, in his second stance, official
    [InlineData(65, 2.2, 45.7)]             // the same on our client while his record had no speed of the skill's
    [InlineData(65, 2.2 * 0.85, 40.3)]      // and slowed by 15 %
    public void A_table_charge_adds_its_haste_to_the_stance_and_the_slows(int haste, double moves, double cells)
    {
        var charge = new Poe2TableCharge(null, new(1000), (0, 0), (5000, 0), 1, new(false, 1132.1, 20, Haste: haste), own: 16, moves: () => moves);
        charge.Step(2, (5000, 0), (_, _, _) => true);
        Assert.InRange(charge.Cell.X / 2.0, cells - 0.8, cells + 0.8);
    }

    [Fact]
    public void The_Millers_charges_carry_their_own_speed_and_he_has_the_change_that_plays_no_clip()
    {
        if (!HasMoves) return;
        var boss = TablesPoe2.Bosses(Table("bosses.json")).Find(Act1BossScripts.Miller)!;
        Poe2Bosses.Skill Of(string id) => boss.Skills.First(s => s.Id == id);
        Assert.Equal((1600, 3520), (Poe2Bosses.ChargeMove(Of("TCSwollenMillerCharge")), Poe2Bosses.ChargeMove(Of("TCSwollenMillerChargeEnraged"))));
        Assert.Equal("change_to_stance2_immediate", Of("ChangeToStance2Immediate").Active);
        // The client takes the record's value in place of his body's: told 3520 it ran 31.7 cells a second, 16 x (1 + 0.352 + 0.65). Recorded: 48.3 to 51.3.
        Assert.Equal((1600, 15520), (Poe2Bosses.ToldChargeMove(Of("TCSwollenMillerCharge")), Poe2Bosses.ToldChargeMove(Of("TCSwollenMillerChargeEnraged"))));
        Assert.InRange(16 * (1 + Poe2Bosses.ToldChargeMove(Of("TCSwollenMillerChargeEnraged")) / 10000.0 + 0.65), 48.3, 51.3);
        Assert.Contains(Poe2Bosses.SkillsFor(boss, 1, null), s => s.SkillStats?.Any(x => x.Value == 15520) == true);
        Assert.DoesNotContain(Poe2Bosses.SkillsFor(boss, 1, null), s => s.SkillStats?.Any(x => x.Value == 3520) == true);
    }

    // The client's own charges of the Bloated Miller over open ground (Agents/docs/poe2-act1-bosses.md, "Live client": when his body last moved and how
    // far from her it was drawn, which runs up to two cells on from its cell). A shield_charge whose record has no charge stats runs as a table charge without a haste.
    [Theory]
    [InlineData(0, 18, 1.064, 10.0)]
    [InlineData(0, 25, 1.493, 10.5)]
    [InlineData(0, 40, 2.384, 11.1)]
    [InlineData(65, 32, 1.560, 10.8)]
    [InlineData(65, 50, 2.232, 10.4)]
    public void The_Millers_charges_stop_when_and_where_the_client_stops_them(int haste, int distance, double seconds, double apart)
    {
        if (!HasMoves) return;
        var clips = TablesPoe2.Clips(Table("animation-clips.json"));
        var kind = TablesPoe2.Varieties(Table("monster-varieties.json"))[Act1BossScripts.Miller];
        if (clips.Played(kind.Id, "ChargeStart", 1, null, 1) is not { } start || clips.Played(kind.Id, "ChargeEnd", 1, null, 1) is not { } end) return;
        var charge = new Poe2TableCharge(clips.ClipOf(start.Ao, start.Clip), clips.ClipOf(end.Ao, end.Clip)!, (0, 0), (distance, 0),
            kind.ModelSizeMultiplier / 100.0, new(true, 1, 0, Haste: haste), own: kind.MovementSpeed);
        double stopped = 0;
        for (double t = 0; !charge.Ending && t < 5; t += 1 / 120.0)
        {
            charge.Step(1 / 120.0, (distance, 0), (here, there, stops) =>
                Poe2Bodies.WalkUntilBlocked([here, there], kind.Body.Size, [new(distance, 0, Poe2ClientReach.Player.Size)])[^1] == there);
            stopped = t;
        }
        Assert.True(Math.Abs(stopped - seconds) < 0.12 && Math.Abs(distance - charge.Cell.X - apart) <= 2, $"{stopped:0.000} s, {distance - charge.Cell.X} cells from her");
    }

    // A row whose speed is missing reads as 0: the charge has no run, and its end plays.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, -5)]
    [InlineData(false, double.NaN)]
    public void A_table_charge_without_a_speed_ends(bool begins, double speed)
    {
        var charge = new Poe2TableCharge(begins ? new(500) : null, new(1000), (200, 200), (230, 200), 1, new(begins, speed, 5));
        for (int k = 0; k < 60; k++) charge.Step(1 / 30.0, (230, 200), (_, _, _) => true);
        Assert.True(charge.Began && charge.Ending && charge.Played && charge.Over);
        Assert.Equal((200, 200), charge.Cell);
        Assert.Equal(0, charge.Left, 1e-6);
    }

    // The fight's reset in the middle of a clip that moves him: he is at his place then, and the lost attempt's clip does not take
    // him back to where it was.
    [Fact]
    public void A_reset_ends_the_clip_that_moves_a_boss()
    {
        if (!HasRoots) return;
        var made = Poe2Monsters.InArea([new(SiroId, null, null, 840, 722, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 853, GridY: 708, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1), walkable: Arena)
        { AreaPushes = false, BossTable = TablesPoe2.Bosses(Table("bosses.json")), AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        object? Clip()
        {
            var state = ((Array)WornStats.Get(session, "_monsterStates")!).GetValue(0)!;
            return state.GetType().GetField("ClipMove")!.GetValue(state);
        }
        double t = 0;
        bool Away() => session.MonsterCell(0, t) is var (x, y) && Math.Abs(x - 840) + Math.Abs(y - 722) > 12;
        bool Plays() => Clip() is { } run && run.GetType().GetField("Done")!.GetValue(run) is false;
        for (; t < 120 && !(Plays() && Away()); t += 1 / 30.0) session.Tick(t);
        Assert.True(Plays() && Away(), "he was never caught in such a clip");

        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(session, "ResetBosses", t)!) { }
        Assert.Null(Clip());
        session.Tick(t += 1 / 30.0);
        Assert.False(Away());
    }

    // A whole fight with his own moves against a client that plays every action by its rule, in its own time (a message 40 ms
    // on its way) and one after the other, keeps no more than the next action, and walks only when told: the two stay together,
    // no action comes before the last has played, and nobody jumps. (The share above six cells hangs on how often he charges: of twelve seeds
    // two to three pass one in a hundred, with the walk of before 2026-12-27 as with today's. So the shares are those of four fights.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_whole_fight_stays_together(bool circles)
    {
        if (!HasRoots) return;
        var all = new List<double>();
        for (int seed = 1; seed <= 4; seed++) all.AddRange(WholeFight(circles, seed));
        all.Sort();
        string text = $"95 % within {all[(int)(all.Count * 0.95)]:0.0}, 99 % within {all[(int)(all.Count * 0.99)]:0.0}, most {all[^1]:0.0}";
        Assert.True(all[(int)(all.Count * 0.95)] <= 3 && all[(int)(all.Count * 0.99)] <= 6, text);
    }

    // How far client and server are apart at each of its frames.
    private static IEnumerable<double> WholeFight(bool circles, int seed)
    {
        var clips = TablesPoe2.Clips(Table("animation-clips.json"));
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        var made = Poe2Monsters.InArea([new(SiroId, null, null, 840, 722, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 853, GridY: 708, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(seed), walkable: Arena) { AreaPushes = false, BossTable = bosses, AnimationClips = clips };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        const double late = 0.04, frame = 1 / 60.0;
        var post = new Queue<(double At, byte[] Message)>();
        (int X, int Y) client = (840, 722);
        (double X, double Y) place = client;
        (double X, double Y, double Left)? glide = null;
        Poe2ClipMove? now = null, next = null;
        bool walks = false;
        int actions = 0, early = 0, between = 0;
        var kinds = new HashSet<uint>();
        var apart = new List<(double Far, double At, uint Skill)>();
        uint skill = 0;
        for (int n = 0; n < 150 * 60; n++)
        {
            double t = n * frame;
            if (circles && n % 15 == 0) session.Walk.SetCell(840 + (int)Math.Round(30 * Math.Cos(t * 0.8)), 722 + (int)Math.Round(30 * Math.Sin(t * 0.8)), t);
            if (n % 2 == 0) foreach (var m in session.Tick(t)) if (m.Length > 12) post.Enqueue((t + late, m));
            var player = session.Walk.Cell(t);
            while (post.Count > 0 && post.Peek().At <= t)
            {
                var m = post.Dequeue().Message;
                if (m[0] == 0x01 && m[1] == 0xdd) Assert.Fail("a jump");
                // (A glide turns the client's object: one between a charge's run and its end sent the end's move back astray.)
                if (m[0] == 0x01 && m[1] == 0xe0 && now is Poe2TableCharge { Began: true, Over: false }) between++;
                if (m[0] == 0x01 && m[1] == 0xe0)
                    glide = (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)), BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(17)), BinaryPrimitives.ReadSingleBigEndian(m.AsSpan(25)));
                if (m[0] == 0x00 && m[1] == 0x64 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != 0x1000) walks = true;
                if (m[0] == 0x01 && m[1] == 0xcb && now is { Steered: true })
                {
                    int tx = BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(15)), ty = BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(19));
                    now.Steer(Math.Atan2(ty - client.Y, tx - client.X));
                }
                if (m[0] != 0x01 || m[1] != 0xc8) continue;
                bool targeted = (m[14] & 0x80) != 0;
                int q = targeted ? 19 : 15;
                Int(m, ref q); Int(m, ref q);
                (int, int) aim = (Int(m, ref q), Int(m, ref q));
                skill = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q));
                ushort sequence = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(q + 4));
                if (sequence == 0xffff) continue;
                actions++;
                kinds.Add(skill);
                walks = false;
                bool steered = !targeted && skill is 0x108 or 0x109;
                next = Played(clips, bosses, skill, sequence, client, aim, steered);
                now?.Step(0.1, player, (_, _, _) => false);      // (three ticks: the client keeps the one action that comes a little early)
                if (now is { Played: false }) early++;
                (now, place) = (next, client);
            }
            // (A glide moves him also while a clip plays that stands still; the clip then goes on from there.)
            var was = now?.Cell ?? default;
            now?.Step(frame, player, (here, there, stops) => !now.Over
                && Arena(client.X + there.X - was.X, client.Y + there.Y - was.Y)
                && (stops == "Terrain" || Passes((client.X + here.X - was.X, client.Y + here.Y - was.Y), (client.X + there.X - was.X, client.Y + there.Y - was.Y), player)));
            if (now is not null && now.Cell != was) (place, glide) = ((place.X + now.Cell.X - was.X, place.Y + now.Cell.Y - was.Y), null);
            else if (glide is { } g)
            {
                double part = g.Left <= frame ? 1 : frame / g.Left;
                place = (place.X + (g.X - place.X) * part, place.Y + (g.Y - place.Y) * part);
                glide = g.Left <= frame ? null : (g.X, g.Y, g.Left - frame);
            }
            client = ((int)Math.Round(place.X), (int)Math.Round(place.Y));
            var server = session.MonsterCell(0, t);
            // (How a walk runs on the client is another test's: here it goes as the server's.)
            if (walks) { client = server; place = client; }
            apart.Add((Math.Sqrt(Math.Pow(client.X - server.X, 2) + Math.Pow(client.Y - server.Y, 2)), t, skill));
        }
        apart.Sort((a, b) => a.Far.CompareTo(b.Far));
        var worst = apart[^1];
        string text = $"seed {seed}: {actions} actions of {kinds.Count} kinds, {early} early; 95 % within {apart[(int)(apart.Count * 0.95)].Far:0.0}, most {worst.Far:0.0} at {worst.At:0.00} in {worst.Skill:x}; over 6: {apart.Count(a => a.Far > 6)}";
        Assert.True(actions > 25 && early == 0, text);
        Assert.Equal(0, between);
        Assert.DoesNotContain(0x107u, kinds);
        return apart.Select(a => a.Far);
    }

    // look-join-boss2-rec2, 13.6 s: Siro beside a doorway charged at the player behind it. The line was too narrow for him, so the client
    // first walked him two cells on and then charged at where she was by then, through the door; the server had him charge at once, into its
    // side, and the two were 65 cells apart. With the client's line test he charges, and strikes, along clear lines only.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_boss_starts_on_a_clear_line_only(bool asks)
    {
        if (!HasRoots) return;
        const int W = 960, H = 760;
        // Two rooms with a door in the wall between them; a cell's value is how far it is from a closed one, 5 at most.
        static bool Open(int x, int y) => x is >= 790 and <= 880 && y is >= 590 and <= 700 && (y is < 638 or > 648 || x is >= 830 and <= 848);
        var cells = new byte[W * H];
        for (int y = 580; y < 710; y++)
            for (int x = 780; x < 890; x++)
                for (int far = 0; far < 5; far++)
                {
                    bool all = true;
                    for (int dy = -far; dy <= far && all; dy++) for (int dx = -far; dx <= far && all; dx++) all = Open(x + dx, y + dy);
                    if (!all) break;
                    cells[y * W + x] = (byte)(far + 1);
                }
        int charges = 0, others = 0;
        var barred = new List<string>();
        for (int fight = 1; fight <= 8; fight++) Fight(fight);
        string text = $"{charges} charges, {others} others, barred {barred.Count}: {string.Join("; ", barred.Take(6))}";
        Assert.True(charges >= 10 && others >= 100, text);
        if (asks) Assert.True(barred.Count == 0, text);
        else Assert.True(barred.Count > 0, text);

        void Fight(int seed)
        {
            var made = Poe2Monsters.InArea([new(SiroId, null, null, 820, 625, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 850, GridY: 660, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [made], random: new Random(seed), walkable: Open)
            { AreaPushes = false,
                BossTable = TablesPoe2.Bosses(Table("bosses.json")), AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")),
                WalkArea = Poe2Pathfinder.Area.FromGrid(cells, W, H), ShotGrid = (cells, W, H), MonsterStartLine = asks,
            };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            int need = made.Variety!.ObjectSize + 1;
            for (int n = 0; n < 200 * 30; n++)
            {
                double t = n / 30.0;
                // She goes from one room to the other and back, past both sides of the door.
                if (n % 15 == 0) session.Walk.SetCell(839 + (int)Math.Round(26 * Math.Cos(t * 0.37)), 643 + (int)Math.Round(26 * Math.Sin(t * 0.37)) is var y && Open(839 + (int)Math.Round(26 * Math.Cos(t * 0.37)), y) ? y : 632, t);
                var her = session.Walk.Cell(t);
                foreach (var m in session.Tick(t))
                {
                    if (m.Length < 24 || m[0] != 0x01 || m[1] != 0xc8 || (m[14] & 0x80) == 0) continue;
                    int q = 19;
                    (int X, int Y) from = (Int(m, ref q), Int(m, ref q));
                    Int(m, ref q); Int(m, ref q);
                    uint skill = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q));
                    bool charge = skill is 0x106 or 0x107 or 0x117 or 0x118;
                    _ = charge ? charges++ : others++;
                    // (The client asks no line of an action that names her where the two bodies touch: 0x1421ff12c. Every one here names her.)
                    int touch = Poe2ClientReach.Player.TargetingSize + 1 + made.Variety.Body.Size;
                    if (!charge && Math.Pow(her.X - from.X, 2) + Math.Pow(her.Y - from.Y, 2) <= touch * touch) continue;
                    int far = Math.Max(Math.Abs(her.X - from.X), Math.Abs(her.Y - from.Y));
                    for (int k = 1; k < far; k++)
                    {
                        int x = from.X + (int)Math.Round((her.X - from.X) * k / (double)far), y2 = from.Y + (int)Math.Round((her.Y - from.Y) * k / (double)far);
                        // (A cell's rounding, and what lies within her own size of her, is left out.)
                        if (Math.Pow(her.X - x, 2) + Math.Pow(her.Y - y2, 2) <= 25) break;
                        if (cells[y2 * W + x] >= (charge ? Math.Min(need, 5) - 1 : 1)) continue;     // (5 is "no limit")
                        barred.Add($"{t:0.0} {skill:x} {from} at {her}, closed at ({x}, {y2})");
                        break;
                    }
                }
            }
        }
    }

    // A wall between two bodies that touch, Siro 16 cells from her (3 + 1 + 12). An action whose message names her starts all the same: the
    // client looks at the touch before the line (0x1421ff12c). One without a target object, his combo, which the server turns, has no such
    // branch (0x1421feeb0) and does not start.
    [Theory]
    [InlineData("GPGemlingBossPorcupineNova", true, true)]
    [InlineData("GPGemlingBossPorcupineNova", false, true)]
    [InlineData("GemlingBossGemBlastCombo", true, false)]
    [InlineData("GemlingBossGemBlastCombo", false, true)]
    public void Only_an_action_that_names_her_starts_through_a_wall_where_the_bodies_touch(string effect, bool wall, bool starts)
    {
        if (!HasRoots) return;
        const int W = 300, H = 300;
        bool Open(int x, int y) => x is > 5 and < 295 && y is > 5 and < 295 && !(wall && y is >= 147 and <= 152);
        var cells = new byte[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) cells[y * W + x] = (byte)(Open(x, y) ? 5 : 0);
        var made = Poe2Monsters.InArea([new(SiroId, null, null, 150, 158, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 150, GridY: 142, Life: 500_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1), walkable: Open)
        { AreaPushes = false,
            BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")),
            WalkArea = Poe2Pathfinder.Area.FromGrid(cells, W, H), ShotGrid = (cells, W, H), MonsterStartLine = true,
        };
        var own = BossScriptPoe2.FromData(bosses.Find(SiroId)!);
        session.OverrideBoss(SiroId, own with { Phases = [.. own.Phases.Select(p => p with { Moves = [.. p.Moves.Where(m => m.Effect == effect)] })] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        uint id = bosses.Find(SiroId)!.SkillId(effect)!.Value;
        bool? named = null;
        for (double t = 0; t < 12 && named is null; t += 1 / 30.0)
            foreach (var m in session.Tick(t))
            {
                if (m.Length < 24 || m[0] != 0x01 || m[1] != 0xc8) continue;
                bool target = (m[14] & 0x80) != 0;
                int q = target ? 19 : 15;
                for (int k = 0; k < 4; k++) Int(m, ref q);
                if (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q)) == id) named = target;
            }
        Assert.Equal(starts, named is not null);
        if (starts) Assert.Equal(effect == "GPGemlingBossPorcupineNova", named);
    }

    // Live 2026-12-26 (miller-look-base10, 48.6 on): in a corner the server's walk went nowhere and the client's went on, 12 to
    // 17 cells apart through the next action. A boss is brought to the server's cell (0x1e0) while such a walk lasts and before
    // each action that follows a walk or another action, whether or not its clip is followed; never by a jump. (With Game_POE2_BOSS_NO_GLIDE=0; the official server sends none.)
    [Theory]
    [InlineData("Metadata/Monsters/SwollenMiller/SwollenMillerBoss", false, false)]
    [InlineData("Metadata/Monsters/SwollenMiller/SwollenMillerBoss", true, false)]
    [InlineData(SiroId, true, false)]
    [InlineData("Metadata/Monsters/SwollenMiller/SwollenMillerBoss", false, true)]
    [InlineData("Metadata/Monsters/SwollenMiller/SwollenMillerBoss", true, true)]
    [InlineData(SiroId, true, true)]
    public void A_boss_is_brought_to_the_servers_cell_whatever_moved_it(string id, bool follows, bool onlyMoved)
    {
        if (!HasRoots) return;
        InstanceSessionPoe2.BossesKeepFromGliding = false;
        InstanceSessionPoe2.BossStraightOn = false;      // (else an action out of a walk puts him there itself, as officially)
        var made = Poe2Monsters.InArea([new(id, null, null, 230, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = TablesPoe2.Bosses(Table("bosses.json")), AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")), ClipMovesEnabled = follows, SettleOnlyMoved = onlyMoved };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        double settled = 0, moved = double.NaN;
        int actions = 0, glides = 0;
        for (int k = 0; k < 90 * 30; k++)
        {
            double t = k / 30.0;
            // She goes from one side to the other, so that he walks between his actions.
            if (k % 150 == 0) session.Walk.SetCell(200 + (k / 150 % 2) * 60, 200, t);
            foreach (var m in session.Tick(t).Where(m => m.Length > 12))
            {
                Assert.False(m[0] == 0x01 && m[1] == 0xdd);
                if (m[0] == 0x00 && m[1] == 0x64 && double.IsNaN(moved)) moved = t;
                if (m[0] == 0x01 && m[1] == 0xe0)
                {
                    var cell = session.MonsterCell(0, t);
                    Assert.Equal(((uint)cell.X, (uint)cell.Y), (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)), BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(17))));
                    Assert.InRange(BinaryPrimitives.ReadSingleBigEndian(m.AsSpan(25)), 0.09f, 0.5f);
                    (settled, moved) = (t, double.NaN);
                    glides++;
                }
                if (m[0] != 0x01 || m[1] != 0xc8) continue;
                // (The settle before it can be up to a second back: they are not sent closer together.)
                if (actions++ > 1 && !double.IsNaN(moved)) Assert.True(t - settled < 1.1, $"{t:0.00}: moved at {moved:0.00}, settled at {settled:0.00}");
                moved = onlyMoved ? double.NaN : t;      // (an action whose clip moves nobody needs no glide after it: SettleOnlyMoved)
            }
        }
        Assert.True(actions > 10 && glides >= actions / (onlyMoved ? 8 : 2), $"{actions} actions, {glides} glides");
    }

    // The glide after a followed clip goes into the client's first frame that begins when the clip's last move is over: the tick behind the one that ends it.
    [Theory]
    [InlineData("Metadata/Monsters/SwollenMiller/SwollenMillerBoss")]
    [InlineData(SiroId)]
    public void The_glide_after_a_clip_goes_into_the_clients_next_frame(string id)
    {
        if (!HasRoots) return;
        InstanceSessionPoe2.BossesKeepFromGliding = false;
        var made = Poe2Monsters.InArea([new(id, null, null, 215, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = TablesPoe2.Bosses(Table("bosses.json")), AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var clock = new Poe2FrameClock(0);
        session.FramesReach = () => clock.WorldEnd;
        static T Of<T>(object from, string field) => (T)from.GetType().GetField(field)!.GetValue(from)!;
        object state = ((System.Collections.IList)WornStats.Get(session, "_monsterStates")!)[0]!;
        (object Run, double At)? over = null;
        List<double> after = [];
        for (double t = 0.033; t < 90; t += 0.033)
        {
            double begins = clock.WorldEnd;
            var sent = session.Tick(t);
            clock.End(t);
            if (over is { } o && sent.Any(m => m is [0x01, 0xe0, ..]) && Of<double?>(o.Run, "SettleAt") is null) (after, over) = ([.. after, begins - o.At], null);
            if (Of<object?>(state, "ClipMove") is { } run && !ReferenceEquals(run, over?.Run) && Of<double?>(run, "SettleAt") is not null) over = (run, t);
        }
        Assert.True(after.Count > 3, $"{after.Count} glides");
        Assert.All(after, a => Assert.InRange(a, -1e-6, 0.034));
    }

    // The Miller's trample hits round himself, but the client's action needs her: aimed at his own cell (live 2026-12-26,
    // miller-look-base8 11.31) he walked to his least distance from it, looked back at it and trampled away from her.
    [Fact]
    public void The_millers_trample_is_aimed_at_the_player()
    {
        if (!HasRoots) return;
        const string id = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss";
        var made = Poe2Monsters.InArea([new(id, null, null, 220, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        uint trample = bosses.Find(id)!.SkillId("SwollenMillerMeleeTrampleCombo")!.Value;
        int seen = 0;
        for (int k = 0; k < 60 * 30; k++)
            foreach (var m in session.Tick(k / 30.0).Where(m => m.Length > 12 && m[0] == 0x01 && m[1] == 0xc8))
            {
                int q = (m[14] & 0x80) != 0 ? 19 : 15;
                Int(m, ref q); Int(m, ref q);
                (int, int) aim = (Int(m, ref q), Int(m, ref q));
                if (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q)) != trample) continue;
                seen++;
                Assert.Equal((200, 200), aim);
            }
        Assert.True(seen > 1, $"{seen}");
    }

    static int Int(byte[] m, ref int p)
    {
        int first = m[p];
        if (first < 0x80) { p++; return first; }
        if (first < 0xc0) { p += 2; return (first & 0x3f) << 8 | m[p - 1]; }
        throw new InvalidDataException($"{first:x} at {p}");
    }

    // Siro's combo from the starts of eight recorded ones, in an arena as wide as his: the client's object, played by the
    // client's rule at its own frame rate, from up to a cell elsewhere and with the messages up to 60 ms late, stays with the
    // server's. (Left to turn to the player by itself, a wrong side put it 20 to 60 cells away.)
    [Theory]
    [InlineData(838, 702, 853, 708)]
    [InlineData(838, 680, 853, 708)]
    [InlineData(842, 738, 853, 708)]
    [InlineData(825, 693, 853, 708)]
    [InlineData(840, 722, 859, 728)]
    [InlineData(848, 748, 860, 715)]
    [InlineData(841, 734, 850, 705)]
    [InlineData(819, 701, 851, 706)]
    public void A_combo_through_the_player_ends_where_the_server_turned_it(int x, int y, int herX, int herY)
    {
        if (!HasMoves || !File.ReadAllText(Table("animation-clips.json")).Contains("\"turns\":", StringComparison.Ordinal)) return;
        const string id = "Metadata/Monsters/GemlingPetMiniboss/GemlingBoss";
        static bool Open(int cx, int cy) => cx is >= 778 and <= 899 && cy is >= 654 and <= 783;
        var clips = TablesPoe2.Clips(Table("animation-clips.json"));
        var clip = clips.ClipOf("Metadata/Monsters/GemlingPetMiniboss/GemlingPetMiniboss.ao", "gem_blast_combo_01")!;
        var made = Poe2Monsters.InArea([new(id, null, null, x, y, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: herX, GridY: herY, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1), walkable: Open) { AreaPushes = false, BossTable = TablesPoe2.Bosses(Table("bosses.json")), AnimationClips = clips };
        session.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [BossMovePoe2.Line("GemlingBossGemBlastCombo", lengthCells: 60, widthCells: 20, delaySeconds: 0.5, cooldown: 100)] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        double? start = null;
        bool targeted = true;
        (int X, int Y) from = default;
        var track = new List<(double At, int X, int Y)>();
        var turns = new List<(double At, int X, int Y)>();
        for (double t = 0; t < 30 && (start is null || t < start + 7); t += 1 / 30.0)
        {
            foreach (var m in session.Tick(t).Where(m => m.Length > 12 && m[0] == 0x01))
            {
                if (m[1] == 0xc8)      // the fight's opening action, then the combo
                {
                    (start, from) = (t, session.MonsterCell(0, t));
                    track.Clear();
                    targeted = (m[14] & 0x80) != 0;
                }
                if (m[1] == 0xcb) turns.Add((t - start!.Value, BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(15)), BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(19))));
                Assert.NotEqual(0xdd, m[1]);
            }
            if (start is { } s) { var c = session.MonsterCell(0, t); track.Add((t - s, c.X, c.Y)); }
        }
        Assert.False(targeted);     // the combo names no target object
        Assert.True(turns.Count is > 9 and < 61, $"{turns.Count} turns");
        var apart = new List<double>();
        foreach (int frames in new[] { 55, 60, 65, 90, 120, 144 })
            foreach (var (jx, jy) in new[] { (0, 0), (1, 0), (0, 1), (-1, 0), (0, -1) })
                foreach (double late in new[] { 0, 0.03, 0.06 })
                {
                    var run = new Poe2ClipMove(clip, (from.X + jx, from.Y + jy), (herX, herY), 1.15) { Steered = true };
                    int next = 0, look = 0;
                    for (double t = 0; t < 6.9; t += 1.0 / frames)
                    {
                        for (; next < turns.Count && turns[next].At + late <= t; next++)
                            run.Steer(Math.Atan2(turns[next].Y - run.Cell.Y, turns[next].X - run.Cell.X));
                        run.Step(1.0 / frames, (herX, herY), (_, to, _) => Open(to.X, to.Y));
                        while (look < track.Count - 1 && track[look].At < t + 1.0 / frames) look++;
                        if (Math.Abs(track[look].At - t - 1.0 / frames) > 0.01) continue;     // between two of the server's looks
                        apart.Add(Math.Sqrt(Math.Pow(run.Cell.X - track[look].X, 2) + Math.Pow(run.Cell.Y - track[look].Y, 2)));
                    }
                }
        apart.Sort();
        string text = $"{from}: 95 % within {apart[(int)(apart.Count * 0.95)]:0.0}, at most {apart[^1]:0.0}, {turns.Count} turns";
        Assert.True(apart[(int)(apart.Count * 0.95)] <= 3 && apart[^1] <= 6, text);
    }

    // Followed by default are the clips of InstanceSessionPoe2.ShownClipMoves  only: with the switch off, until a walk message moves it, a boss of
    // these stands where its action started, and no 0x1dd puts it elsewhere.
    [Theory]
    [InlineData("Metadata/Monsters/Gemling/GemlingBoss", "GAGemlingBossSlipAttackLeft", 12)]
    [InlineData("Metadata/Monsters/SwollenMiller/SwollenMillerBoss", null, 40)]
    public void No_clip_carries_a_boss_that_is_not_followed(string id, string? only, int away)
    {
        if (!HasMoves) return;
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        id = bosses.All.First(b => b.Id == id || b.Id.EndsWith("/" + id.Split('/')[^1], StringComparison.Ordinal)).Id;
        var made = Poe2Monsters.InArea([new(id, null, null, 200 + away, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 7, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")), ClipMovesEnabled = false };
        if (only is not null)
            session.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [BossMovePoe2.Line(only, lengthCells: 60, widthCells: 20, delaySeconds: 0.5, cooldown: 1)] }] });
        else
        {
            var charges = bosses.Find(id)!.Skills.Where(s => s.Active == "shield_charge").Select(s => s.Id).ToHashSet();
            Assert.Equal(3, charges.Count);
            // They are lines that hit from where he stands (Agents/docs/poe2-act1-bosses.md, "Live client"), and no run of his body.
            Assert.All(session.ScriptFor(id)!.Phases, p => Assert.All(p.Moves.Where(m => m.Effect is { } e && charges.Contains(e)), m => Assert.True(m.ChargeLine && !m.BodyMove, m.Name)));
        }
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        (int X, int Y)? stands = null;
        int actions = 0;
        for (int k = 0; k < 40 * 33; k++)
        {
            var sent = session.Tick(k / 33.0).Where(m => m.Length > 6).ToList();
            var cell = session.MonsterCell(0, k / 33.0);
            Assert.DoesNotContain(sent, m => m[0] == 0x01 && m[1] == 0xdd);
            if (sent.Any(m => m[0] == 0x00 && m[1] == 0x64)) stands = null;
            if (sent.Any(m => m[0] == 0x01 && m[1] == 0xc8)) { stands = cell; actions++; }
            if (stands is { } place) Assert.True(place == cell, $"{k / 33.0:0.00} s: {place} -> {cell}");
        }
        Assert.True(actions >= 4, $"{actions} actions");
    }

    // The same push in the session: it takes the place of the thrust's 7 cells, and nothing puts him back on the clip's own cell afterwards.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_boss_pushed_in_his_thrust_stays_where_the_push_put_him(bool pushes)
    {
        if (!HasMoves) return;
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        if (bosses.Find(Act1BossScripts.Geonor) is null) return;
        var made = Poe2Monsters.InArea([new(Act1BossScripts.Geonor, null, null, 192, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 15, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 211, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        session.OverrideBoss(Act1BossScripts.Geonor, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [BossMovePoe2.Line("GABaronHumanEpicThrust", lengthCells: 60, widthCells: 20, delaySeconds: 1.35, cooldown: 60)] }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        double? start = null;
        (int X, int Y) from = default;
        bool pushed = false;
        for (int k = 0; k < 40 * 60; k++)
        {
            double t = k / 60.0;
            bool acts = session.Tick(t).Any(m => m.Length > 6 && m[0] == 0x01 && m[1] == 0xc8);
            if (start is null && acts) (start, from) = (t, session.MonsterCell(0, t));
            if (start is not { } began) continue;
            if (pushes && !pushed && t >= began + 1.48)
            {
                from = session.MonsterCell(0, t);
                typeof(InstanceSessionPoe2).GetMethod("PushMonster", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(session, [0, InstanceSkillsPoe2.HitAngle(-1, 0), (short)0, t]);
                pushed = true;
            }
            if (t < began + 1.75) continue;
            int ahead = session.MonsterCell(0, t).X - from.X;
            if (pushes) Assert.InRange(ahead, -4, 0);
            else Assert.InRange(ahead, 5, 9);
            return;
        }
        Assert.Fail("no thrust");
    }

    // The client plays a boss's actions one after the other: a slow that begins during one, and a phase's own action sent during one, put off the next.
    // (our client, the Executioner: chilled 4.04 s for 3.25, his change to two hands 1.46 s after it was sent.)
    [Theory]
    [InlineData(null, 0)]
    [InlineData("chill", 0.8)]          // two seconds at 60 %
    [InlineData("phase", double.NaN)]   // the whole of the phase's clip, longer than the time its script gives it
    public void The_next_move_waits_for_the_clients_action(string? what, double later)
    {
        if (!HasMoves) return;
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        if (bosses.Find(Act1BossScripts.Geonor) is null) return;
        double Between(string? happens)
        {
            var made = Poe2Monsters.InArea([new(Act1BossScripts.Geonor, null, null, 192, 200, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 15, Levels, []).Single();
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 211, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [made], random: new Random(1)) { AreaPushes = false, BossTapers = false /* one blow takes him to 40 % here */, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
            BossMovePoe2[] moves = [BossMovePoe2.Line("GABaronHumanEpicThrust", lengthCells: 60, widthCells: 20, delaySeconds: 1.35, cooldown: 0.1)];
            session.OverrideBoss(Act1BossScripts.Geonor, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = moves },
                new BossPhasePoe2("two", EnterBelow: 0.5) { Moves = moves, EnterBasicAction = BossPhasePoe2.NoBasicAction, EnterEffect = "EASBaronBossHumanShapeshiftToWolf", EnterSeconds = 2 }] });
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            uint thrust = bosses.Find(Act1BossScripts.Geonor)!.SkillId("GABaronHumanEpicThrust")!.Value;
            double? first = null;
            bool done = happens is null;
            for (double t = 0; t < 40; t += 1 / 60.0)
            {
                var sent = session.Tick(t);
                if (sent.Any(m => m.Length > 14 && m[0] == 0x01 && m[1] == 0xc8 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == thrust))
                {
                    if (first is { } began) return t - began;
                    first = t;
                }
                if (done || first is not { } start || t < start + 0.4) continue;
                done = true;
                if (happens == "phase") _ = session.DamageMonsterQuietly(0, (int)made.Object.Life * 6 / 10, t).ToList();
                else SpeedToldPoe2Tests.Slow(session, happens!, t);
            }
            return double.NaN;
        }
        double plain = Between(null);
        Assert.InRange(plain, 2.7, 4.5);
        if (double.IsNaN(later))
            later = TablesPoe2.Clips(Table("animation-clips.json")).KeyLengthMs(Act1BossScripts.Geonor, bosses.Find(Act1BossScripts.Geonor)!.Skills.First(k => k.Id == "EASBaronBossHumanShapeshiftToWolf").Animation!)!.Value / 1000.0;
        // (After a phase's clip, which carries him, he is brought to the server's cell first: SettleBoss, three cells at his walk.)
        Assert.InRange(Between(what) - plain, later - 0.35, later + (what == "phase" ? 0.6 : 0.35));
    }

    // The clip a phase begins with carries the boss as any other. Recorded 2026-12-27 (our client, 20:18:46): the Executioner on
    // 1892, 1818 with her on 1898, 1812 played his change to two hands and stood on 1899, 1811 at its end, past her: only walls stop this one.
    [Theory]
    [InlineData(Act1BossScripts.Executioner, "EASExecutionerChangeTo2h", null, 1898, 1812, 8.5, 11)]
    [InlineData("Metadata/Monsters/IgnagdukBogWitch/IgnagdukBogWitch", null, "ChangeToStance3", 1892, 1738, 40, 90)]     // (the 80 cells to her are free)
    public void The_clip_a_phase_begins_with_carries_him(string id, string? effect, string? stance, int x, int y, double least, double most)
    {
        if (!HasMoves) return;
        var bosses = TablesPoe2.Bosses(Table("bosses.json"));
        var made = Poe2Monsters.InArea([new(id, null, null, 1892, 1818, 0)], TablesPoe2.Varieties(Table("monster-varieties.json")), 15, Levels, []).Single();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: x, GridY: y, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkable: (_, _) => true, monsters: [made], random: new Random(1)) { AreaPushes = false, BossTable = bosses, AnimationClips = TablesPoe2.Clips(Table("animation-clips.json")) };
        session.OverrideBoss(id, new BossScriptPoe2 { Immobile = true, Phases = [new BossPhasePoe2("one") { Moves = [] },
            new BossPhasePoe2("two", EnterBelow: 0.5) { Moves = [], EnterBasicAction = stance ?? BossPhasePoe2.NoBasicAction, EnterEffect = effect }] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        double t = 0;
        for (; t < 15; t += 1 / 60.0) session.Tick(t);
        // (Some take no damage in their entrance.)
        for (; t < 60 && session.BossPhaseOf(0) == 0; t += 1 / 60.0)
        {
            if (!session.BossUnhurt(0, t)) _ = session.DamageMonsterQuietly(0, (int)made.Object.Life / 10, t).ToList();
            session.Tick(t);
        }
        var from = session.MonsterCell(0, t);
        for (double end = t + 6; t < end; t += 1 / 60.0) session.Tick(t);
        var to = session.MonsterCell(0, t);
        Assert.Equal(1, session.BossPhaseOf(0));
        Assert.InRange(Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2)), least, most);
        if (effect is not null) Assert.Equal(((1892, 1818), (1899, 1811)), (from, to));
    }

    [Fact]
    public void A_wall_stops_it()
    {
        if (!HasMoves) return;
        var session = Session(210, 379.0, (x, _) => x < 220);
        double start = Run(session, 0.5).First(s => s.Opcode == 0xc8).At;
        for (double t = 0.5; t < start + 4.75; t += 0.03) session.Tick(t);
        Assert.InRange(session.MonsterCell(0, start + 4.75).X, 214, 219);
    }

    [Fact]
    public void Every_attack_hits_at_its_clips_own_contact()
    {
        if (!HasMoves) return;
        var clips = TablesPoe2.Clips(Table("animation-clips.json"));
        var raw = JsonNode.Parse(File.ReadAllText(Table("animation-clips.json")))!;
        var wrong = new List<string>();
        int timed = 0;
        void Check(string id, int effect, bool melee)
        {
            if (raw["varieties"]![id] is not { } v || !v["usesAnimationLength"]!.GetValue<bool>() || clips.AskedKey(id, effect) is not { } key) return;
            foreach (ushort sequence in new ushort[] { 0x8001, 0x8002, 0x8003 })
            {
                if (clips.Swing(id, key, sequence, null, (1, 0), (1, 0), 1, melee).Timing is not { Source: "contact" } t) continue;
                var clip = raw["rigs"]![t.Ao]!["clips"]![t.Clip]!;
                timed++;
                // With the actor timed by its clip, the client plays it at its own speed: the event's own time.
                double contact = clip["events"]!["contact"]![0]!.GetValue<int>() / 1000.0, length = clip["length"]!.GetValue<int>() / 1000.0;
                if (Math.Abs(t.ContactSeconds - contact) > 0.0015 || Math.Abs(t.DurationSeconds - length) > 0.0015)
                    wrong.Add($"{id} {effect} {t.Clip}: {t.ContactSeconds:0.000} of {t.DurationSeconds:0.000}, the clip {contact:0.000} of {length:0.000}");
            }
        }
        foreach (var b in TablesPoe2.Bosses(Table("bosses.json")).All) foreach (var s in b.Skills.Where(s => s.IsMove)) Check(b.Id, s.Effect, false);
        foreach (var e in JsonNode.Parse(File.ReadAllText(Table("monster-skills.json")))!["monsters"]!.AsArray())
            foreach (var s in e!["skills"]!.AsArray()) Check(e["id"]!.GetValue<string>(), s!["effect"]!.GetValue<int>(), true);
        Assert.True(timed > 3000, $"{timed} timed");
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {timed}\n" + string.Join("\n", wrong.Take(20)));
    }

    // The Arbiter of Divinity's swooping_dash_01 as filmed (tour-TheArbiterofDiviMA, 15.6 and 31.1 s): past her, then back to her, tail first.
    [Theory]
    [InlineData(687, 2372, 623, 2334, 646, 2347)]
    [InlineData(655, 2339, 694, 2400, 680, 2378)]
    public void A_clip_that_inverts_its_tracking_slides_back_to_the_target(int x, int y, int dashX, int dashY, int endX, int endY)
    {
        var clip = new Poe2AnimationClips.Clip(4233, new() { ["bb_invert_target_tracking"] = [1706] })
        {
            Moves = [new(1267, 1700, "Terrain", [[1267, 0], [1700, 623.68]]), new(2667, 2767, "Terrain", [[2667, 0], [2767, -230.31]], Side: -3.19)],
            Turns = [new(0, 635, "update", [0, 140, 1]), new(1722, 2586, "update", [180, -180, 1]), new(3269, 3715, "update", [0, 90, 1])],
        };
        var run = new Poe2ClipMove(clip, (x, y), (670, 2362), 1.3);
        run.Step(2.6, (670, 2362), (_, _, _) => true);
        Assert.InRange(Apart(run.Cell, (dashX, dashY)), 0, 3);
        run.Step(0.4, (670, 2362), (_, _, _) => true);
        Assert.InRange(Apart(run.Cell, (endX, endY)), 0, 4);

        static double Apart((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    }
}
