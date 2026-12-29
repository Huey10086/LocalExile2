using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Shooters and casters chase by the order of their own shot, too, and it begins where the client's action class lets it (PORTING-POE2.md, "From
/// where a shot and a spell begin"); the Knight-Gaunt comes on hidden. As recorded on the official server (28 Dec 2026, 1.0.1), with the real data.</summary>
[Collection(SharedState.Name)]
public sealed class ChaseShotsPoe2Tests : SharedState
{
    public ChaseShotsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;
    const string Skeletons = "Metadata/Monsters/Skeletons/";
    static readonly Poe2Monsters.LevelStats Level = new(9, 100_000, 19.02, 10, 1000, 10, 10);
    static readonly Lazy<Dictionary<string, Poe2Monsters.Variety>> Varieties = new(() => new[] { "", "-later" }
        .SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table($"monster-varieties{f}.json"))).GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First().Value));

    static Poe2Monster Real(string name, int x, int y)
    {
        var v = Varieties.Value.Values.First(v => v.Id.EndsWith('/' + name, StringComparison.Ordinal)) with { MinAgroRange = 300, MaxAgroRange = 300, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
        return Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).Equip(new(v.Id, v.Row, 9, new MonsterObjectPoe2(x, y, 100_000, MonsterObjectPoe2.BaseComponents),
            v, Level, Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level)))!;
    }

    static InstanceSessionPoe2 World((int X, int Y) her, params Poe2Monster[] monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: her.X, GridY: her.Y, Life: 1_000_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            walkable: (_, _) => true, monsters: monsters, random: new Random(1))
        {
            BossTable = Poe2Bosses.Empty, ChaseByOrder = true, MonsterSkillsEnabled = true,
            AnimationClips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")), MonsterSpeeds = Poe2MonsterSpeeds.Load(PresetWorldPoe2.Table("monster-speeds.json")),
        };
        s.WalkArea = new Poe2Pathfinder.Area(700, 700, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    // An order or a begin of the first monster: its skill, number and target, and the cells to her.
    sealed record Said(int K, bool Begins, uint Skill, ushort N, uint? Target, double Cells);

    static List<Said> Play(InstanceSessionPoe2 s, Func<int, (int X, int Y)> way, int frames, Action<int, byte[]>? all = null)
    {
        var said = new List<Said>();
        for (int k = 0; k < frames; k++)
        {
            double now = k * Frame;
            var her = way(k);
            s.Walk.Place(her.X, her.Y, now);
            foreach (var m in s.Tick(now))
            {
                all?.Invoke(k, m);
                if (m.Length < 6 || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) != s.MonsterId(0)) continue;
                var at = s.MonsterCell(0, now);
                double cells = Math.Sqrt(Math.Pow(at.X - her.X, 2) + Math.Pow(at.Y - her.Y, 2));
                ushort op = BinaryPrimitives.ReadUInt16BigEndian(m);
                if (op == InstanceSkillsPoe2.ActionBeginsId) said.Add(new(k, true, 0, 0, null, cells));
                if (op != InstanceSkillsPoe2.ActionStartedId) continue;
                ushort flags = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13));
                int p = 15;
                uint? target = null;
                if ((flags & 0x80) != 0) { target = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(15)); p += 4; }
                for (int n = 0; n < 4; n++) InstanceMovementPoe2.TryReadCompactInt(m, ref p, out _);
                said.Add(new(k, false, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p)), BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p + 4)), target, cells));
            }
        }
        return said;
    }

    static uint Id(int skill) => ActorSkillsPoe2.FirstSkillId + (uint)skill;

    /// <summary>The farthest whole cells recorded: 71 of the lightning caster, 54 of the Bloom Serpent, 57 of the bow, 67 of the Fungal Artillery, 60 of the
    /// Twig's beam, 62 of the staff. The range test counts one cell less than the class says and adds the player's three.</summary>
    [Theory]
    [InlineData("GraveSkeletonCasterLightning", 0, 70)]
    [InlineData("BloomSerpentEmerge1", 1, 50)]
    [InlineData("FungalArtillery1__", 0, 65)]
    [InlineData("TwigMonsterCaster", 3, 60)]
    public void It_is_ordered_to_its_shot_from_afar_and_that_begins_at_its_class_range(string name, int skill, int cells)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var s = World((300, 300), Real(name, 390, 300));
        var said = Play(s, _ => (300, 300), 900);
        int begins = said.FindIndex(x => x.Begins);
        Assert.True(begins > 1, string.Join("\n", said.Take(12)));
        var orders = said[..begins];
        Assert.All(orders, o => Assert.Equal((Id(skill), (uint?)s.PlayerId), (o.Skill, o.Target)));
        Assert.All(orders.Zip(orders.Skip(1)), p => { Assert.Equal(6, p.Second.K - p.First.K); Assert.Equal(p.First.N + 2, p.Second.N); });
        Assert.InRange(said[begins].Cells, cells + 2 - 2.5, cells + 2);
    }

    [Theory]
    [InlineData("GraveSkeletonCasterLightning", 70)]        // 100 - 30 %
    [InlineData("PictFemaleStaff", 60)]                     // 100 - 40 %
    [InlineData("FungalArtillery1__", 65)]                  // 100 - 35 %
    [InlineData("BloomSerpentEmerge1", 50)]                 // 100 - 50 %, its row does not take the hand's
    [InlineData("RustedSoldierBow", 55)]                    // its row takes the hand's 55, whatever its stat says
    [InlineData("TwigMonster", 60)]                         // the beam's row
    [InlineData("FungusZombieFungalmancer", 60)]            // the spells' 120 - 50 %
    public void A_shot_or_spell_begins_as_far_off_as_its_class_says(string name, int cells)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var moves = Real(name, 300, 300).Kit!.Moves;
        Assert.True(moves.Any(m => m.StartCells == cells && m.MaxCells == cells + 2), string.Join("; ", moves.Select(m => $"{m.Effect} {m.Kind} {m.StartCells} {m.MaxCells}")));
    }

    /// <summary>Recorded: the first shot of 34 Rusted Soldiers with a bow begins at 55.6 cells in the middle (54.6 to 56.8 for the middle half), and one stands between two shots.
    /// LE2_ARCHER_OUT: a file for the distances, of the rules before too.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(25)]        // she comes on, cells a second
    public void An_archer_first_shoots_from_where_the_official_ones_do(double walks)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        double First(bool now)
        {
            (Poe2MonsterSkills.ClassRange, InstanceSessionPoe2.StandsItsGround) = (now, now);
            try
            {
                var s = World((300, 300), Real("RustedSoldierBow", 400, 300));
                s.ShotsByOrder = now;
                return Play(s, k => ((int)Math.Round(300 + Math.Min(60, walks * k * Frame)), 300), 600).First(x => x.Begins || !now && x.Skill == Id(0)).Cells;
            }
            finally { (Poe2MonsterSkills.ClassRange, InstanceSessionPoe2.StandsItsGround) = (true, true); }
        }
        var (ours, before) = (First(true), First(false));
        if (Environment.GetEnvironmentVariable("LE2_ARCHER_OUT") is { Length: > 0 } file) File.AppendAllText(file, FormattableString.Invariant($"she walks {walks}: now {ours:0.0}, before {before:0.0}\n"));
        Assert.InRange(ours, 53, 57.5);
    }

    /// <summary>Recorded: 67 attacks begun with her within 30 cells, and not one step back.</summary>
    [Fact]
    public void A_shooter_does_not_step_back_from_her()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var s = World((300, 300), Real("GraveSkeletonCasterFire", 314, 300));
        var at = s.MonsterCell(0, 0);
        var said = Play(s, _ => (300, 300), 300);
        Assert.True(said.Count(x => x.Skill == Id(0)) >= 2, string.Join("\n", said.Take(12)));
        Assert.DoesNotContain(said, x => x.Skill == InstanceSessionPoe2.MoveSkillId);
        Assert.Equal(at, s.MonsterCell(0, 300 * Frame));
    }

    static bool IsStance(byte[] m, uint id, byte stance) => m.AsSpan().SequenceEqual(InstanceSkillsPoe2.SetStance(id, stance));

    [Fact]
    public void The_Knight_Gaunt_comes_on_hidden_and_is_back_as_its_Reap_begins()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var reaper = Real("SkeletalReaper", 390, 300);
        uint submerge = reaper.Kit!.Moves.First(m => m.Effect == "EASSkeletalReaperSubmerge").SkillId, reap = reaper.Kit.Moves.First(m => m.Effect == "GASkeletalReaperEmergeReap").SkillId;
        var s = World((300, 300), reaper);
        int down = -1, up = -1;
        bool hidden = false;
        var said = Play(s, _ => (300, 300), 500, (k, m) =>
        {
            if (down < 0 && IsStance(m, s.MonsterId(0), 2)) { down = k; hidden = s.Hidden(0); }
            if (down >= 0 && up < 0 && IsStance(m, s.MonsterId(0), 1)) up = k;
        });
        var first = said.First(x => x.Skill == submerge);
        Assert.InRange(down - first.K, 9, 11);          // recorded: the tenth frame
        Assert.True(hidden);
        var next = said.First(x => x.K > down && x.Skill != 0);
        Assert.Equal((reap, (uint?)s.PlayerId), (next.Skill, next.Target));
        Assert.InRange(next.K - first.K, 30, 36);       // recorded: about 1.1 s
        Assert.Equal(up, said.First(x => x.K > down && x.Begins).K);
        // Four times its walk: 37 to 45 cells a second were recorded.
        Assert.InRange((said.First(x => x.K == next.K).Cells - said.First(x => x.Begins && x.K >= up).Cells) / ((up - next.K) * Frame), 34, 48);
        Assert.False(s.Hidden(0));
    }

    [Fact]
    public void Under_the_ground_nothing_hits_it_and_near_her_it_does_not_go_there()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var far = World((300, 300), Real("SkeletalReaper", 390, 300));
        for (int k = 0; k < 60 && !far.Hidden(0); k++) far.Tick(k * Frame);
        Assert.True(far.Hidden(0));
        var near = World((300, 300), Real("SkeletalReaper", 335, 300));
        for (int k = 0; k < 90; k++) { near.Tick(k * Frame); Assert.False(near.Hidden(0)); }
    }

    /// <summary>Recorded, 1,015 of 1,121: once, with the first life it loses (the bytes as recorded, without the cause), or with its first hit on her.</summary>
    [Fact]
    public void A_monster_gets_the_fight_task_once()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var s = World((300, 300), Real("GraveSkeletonCasterLightning", 390, 300));
        string task = "02FF" + s.MonsterId(0).ToString("X8") + "00000000" + "000000" + "090E0000";
        int Told(IEnumerable<byte[]> sent) => sent.Count(m => Convert.ToHexString(m) == task);
        Assert.Equal((1, 0), (Told(s.DamageMonsterQuietly(0, 10, 0.1).ToList()), Told(s.DamageMonsterQuietly(0, 10, 0.2).ToList())));

        s = World((300, 300), Real("GraveSkeletonCasterLightning", 340, 300));
        var all = new List<(int K, byte[] M)>();
        Play(s, _ => (300, 300), 400, (k, m) => all.Add((k, m)));
        Assert.Equal(1, Told(all.Select(x => x.M)));
        string hit = InstanceSkillsPoe2.ActionHitId.ToString("X4") + s.MonsterId(0).ToString("X8");
        Assert.Equal(all.First(x => Convert.ToHexString(x.M).StartsWith(hit, StringComparison.Ordinal)).K, all.First(x => Convert.ToHexString(x.M) == task).K);
    }

    static Poe2Monster Pig(int x, int y)
    {
        var pig = Real("ExplosivePigOnFire", x, y);
        return pig with { Dormant = true, ComesAt = (Poe2RoomSpawners.PigComesAt, Poe2RoomSpawners.PigActsAfter),
            ComesWith = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).WalksInWith(pig.VarietyId) };
    }

    /// <summary>Recorded once: created in its walk-in with no order for it, MoveForced at her from 0.81 s every six frames, its burst ordered and begun in one
    /// frame when she is within 32 cells (31.8, not yet at 38.5). Never its charge.</summary>
    [Fact]
    public void A_burning_pig_runs_at_her_and_bursts_as_recorded()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var pig = Pig(365, 300);
        var s = World((300, 300), pig);
        uint burst = pig.Kit!.Moves.First(m => m.Effect == "GSExplodingPigExplode").SkillId;
        var said = Play(s, _ => (300, 300), 200);
        string all = string.Join("\n", said.Take(14));
        Assert.True(said.Count > 3, all);
        int b = said.FindIndex(x => x.Skill == burst);
        Assert.True(b >= 2, all);
        Assert.All(said[..b], x => Assert.Equal((false, InstanceSessionPoe2.MoveForcedSkillId, (uint?)s.PlayerId), (x.Begins, x.Skill, x.Target)));
        Assert.InRange(said[0].K * Frame, 0.8, 0.9);
        Assert.All(said[..(b + 1)].Zip(said[1..(b + 1)]), p => { Assert.Equal(6, p.Second.K - p.First.K); Assert.Equal(p.First.N + 2, p.Second.N); });
        Assert.InRange(said[b].Cells, 20, 33);
        Assert.True(said[b - 1].Cells > 32, all);
        Assert.Equal((true, said[b].K), (said[b + 1].Begins, said[b + 1].K));
        var skills = said.Where(x => !x.Begins).Select(x => x.Skill).Distinct().Order();
        Assert.Equal(new[] { InstanceSessionPoe2.MoveForcedSkillId, burst }.Order(), skills);
    }

    /// <summary>Recorded once: her hit in its burst made it flinch; the burst was ordered anew, told every six frames under one number and begun as the flinch ended.</summary>
    [Fact]
    public void A_burning_pig_bursts_again_after_a_flinch()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var pig = Pig(365, 300);
        var s = World((300, 300), pig);
        uint burst = pig.Kit!.Moves.First(m => m.Effect == "GSExplodingPigExplode").SkillId;
        int first = -1, hit = -1;
        var after = new List<byte[]>();
        for (int k = 0; k < 200; k++)
        {
            var sent = s.Tick(k * Frame).ToList();
            if (hit >= 0) after.AddRange(sent.Select(m => m));
            if (first < 0 && sent.Any(m => m[0] == 1 && m[1] == 0xc8 && Convert.ToHexString(m).Contains(burst.ToString("X8"), StringComparison.Ordinal))) first = k;
            if (first >= 0 && k == first + 22)
            {
                hit = k;
                after.AddRange(s.HoldLightly(0, k * Frame));
            }
        }
        Assert.True(hit > 0);
        string id = s.MonsterId(0).ToString("X8"), order = "01C8" + id;
        var orders = after.Select(Convert.ToHexString).Where(m => m.StartsWith(order, StringComparison.Ordinal) || m.StartsWith("01CA" + id, StringComparison.Ordinal)).ToList();
        int begins = orders.FindIndex(m => m.StartsWith("01CA", StringComparison.Ordinal));
        Assert.True(begins >= 2, string.Join(" | ", orders));
        Assert.All(orders[..begins], m => Assert.Contains(burst.ToString("X8"), m, StringComparison.Ordinal));
        Assert.Single(orders[..begins].Select(m => m.Substring(m.IndexOf(burst.ToString("X8"), StringComparison.Ordinal) + 8, 4)).Distinct());
    }
}
