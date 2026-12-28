using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The invisible monsters that only warn (InstanceSessionPoe2.Warnings.cs, a boss's laser spots), with the real data.</summary>
[Collection(SharedState.Name)]
public sealed class WarningsPoe2Tests : SharedState
{
    public WarningsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    static bool Ready => SkillsWestWorldPoe2.Ready;
    const string Body = "Metadata/Monsters/Werewolves/WerewolfProwler1", Zicoatl = "Metadata/Monsters/VaalBossStatue/VaalStatueBoss";

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Lazy<Poe2MonsterRarity.Table> Mods = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));
    static readonly Lazy<Poe2MonsterHeals> Heals = new(() => Poe2MonsterHeals.Load(PresetWorldPoe2.Table("monster-heals.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);

    static Poe2Monster Rare(int x, string mod)
    {
        var variety = Varieties.Value[Body];
        var affix = Mods.Value.Affixes.First(m => m.Id == mod);
        var rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = [affix], ModIds = [mod] };
        return new Poe2Monster(Body, variety.Row, 30, new MonsterObjectPoe2(x, 200, 100_000, variety.Components) { Rarity = MonsterRarity.Rare }, variety, Level, Poe2Monsters.AttackOf(variety, Level))
            { Rolled = rolled, Helpers = Poe2ModHelper.Of(rolled, 30, Varieties.Value, Kits.Value), Warners = Poe2ModHelper.WarnersOf(rolled, 30, Varieties.Value, Kits.Value) };
    }

    static InstanceSessionPoe2 World(bool warned, params Poe2Monster[] monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(1)) { AnimationClips = Clips.Value, MonsterHeals = Heals.Value, MonsterSkillsEnabled = true, GroundEffectsEnabled = true, MonsterWarnings = warned };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static List<(double At, byte[] M)> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < to; t += 0.02) sent.AddRange(s.Tick(t).Select(m => (t, m)));
        return sent;
    }

    static uint Object(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
    static readonly byte[] UpdateId = InstanceProgressionPoe2.ComponentUpdate(1, 0, [])[..2];
    static bool Is(byte[] m, byte[] id) => m.AsSpan(0, 2).SequenceEqual(id);

    // A creation of the type, as the client reads its base data (0x1421a1ee0): the entry "owner" and, last in the object, its state epk.
    static List<(double At, uint Id, byte[] M)> Created(IEnumerable<(double At, byte[] M)> sent, string variety, byte level)
    {
        byte[] type = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(type, InstanceEntities.ObjectTypeHash(MonsterObjectPoe2.TypePath(variety, level)));
        byte[] id = InstanceProtocolPoe2.CreateObject(1, 1, [])[..2];
        return [.. sent.Where(x => Is(x.M, id) && x.M.AsSpan(6, Math.Min(24, x.M.Length - 6)).IndexOf(type) >= 0).Select(x => (x.At, Object(x.M), x.M))];
    }

    static void AssertOwned(byte[] creation, uint owner)
    {
        byte[] entry = new byte[12];
        entry[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(1), 0x40f0fc9c);
        (entry[6], entry[7]) = (1, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), owner);
        Assert.True(creation.AsSpan().IndexOf(entry) >= 0, Convert.ToHexString(creation));
        Assert.Equal([1, 0, 1, 0x02, 0], creation[^5..]);     // one state, no timer, its value 1 set by the server; the object's last byte
    }

    [Theory]
    [InlineData("MonsterBurningGroundOnDeath1", "BurningGroundDaemonParent")]
    [InlineData("MonsterChilledGroundOnDeath1", "ColdSnapGroundDaemonParent")]
    [InlineData("MonsterShockedGroundOnDeath1", "ShockedGroundDaemonParent")]
    public void A_ground_on_death_builds_up_on_the_corpse_first(string mod, string daemon)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = false;
        foreach (bool warned in new[] { false, true })
        {
            var s = World(warned, Rare(400, mod));
            Run(s, 0, 1);
            Kill(s, 1);
            var sent = Run(s, 1, 4);
            var created = Created(sent, $"Metadata/Monsters/MonsterMods/GroundOnDeath/{daemon}", 30);
            double ground = Grounds(s, warned, mod);
            if (!warned) { Assert.Empty(created); Assert.InRange(ground, 1, 1.05); continue; }
            var (at, id, m) = Assert.Single(created);
            AssertOwned(m, s.MonsterId(0));
            Assert.InRange(ground - at, 0.98, 1.05);
            var end = Assert.Single(sent, x => Is(x.M, UpdateId) && Object(x.M) == id);
            Assert.InRange(end.At - at, 0.98, 1.05);
            // Its nova goes off with the ground's coming; the daemon goes after it.
            var blow = Assert.Single(sent, x => Is(x.M, TriggeredId) && Object(x.M) == id);
            Assert.Equal(end.At, blow.At);
            Assert.InRange(sent.Single(x => x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(id))).At - blow.At, 0.98, 1.05);
        }
    }

    static readonly byte[] TriggeredId = InstanceSkillsPoe2.TriggeredAction(1, 0, 0, 0, 0, 0)[..2];

    // 18 cells and the player's own size of 3.
    [Theory]
    [InlineData(221, true)]
    [InlineData(223, false)]
    public void The_blow_of_a_ground_on_death_strikes_who_stands_in_it_once(int x, bool struck)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = false;
        var s = World(true, Rare(x, "MonsterChilledGroundOnDeath1"));
        Kill(s, 0.02);
        Run(s, 0.02, 0.95);
        Assert.Equal(1_000_000, s.PlayerLife);
        Run(s, 0.95, 4);
        Assert.Equal(struck, s.PlayerLife < 1_000_000);
    }

    static void Kill(InstanceSessionPoe2 s, double now)
    {
        _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), now).Count();
    }

    // When the ground comes, by a second world run alike.
    static double Grounds(InstanceSessionPoe2 _, bool warned, string mod)
    {
        var s = World(warned, Rare(400, mod));
        Run(s, 0, 1);
        Kill(s, 1);
        for (double t = 1; t < 4; t += 0.02) { s.Tick(t); if (((System.Collections.ICollection)typeof(InstanceSessionPoe2).GetField("_grounds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!).Count > 0) return t; }
        return double.NaN;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_healing_nova_is_announced_while_it_charges(bool helper)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = helper;
        const string Nova = "Metadata/Monsters/MonsterMods/HealingNova";
        foreach (bool warned in new[] { false, true })
        {
            var s = World(warned, Rare(215, Poe2MonsterModEffects.HealingNova));
            var sent = Run(s, 0, 11);
            var created = Created(sent, Nova, 30);
            if (!warned) { Assert.Equal(helper ? 1 : 0, created.Count); Assert.DoesNotContain(sent, x => Is(x.M, UpdateId) && created.Any(c => c.Id == Object(x.M))); continue; }
            Assert.NotEmpty(created);
            uint id = created[0].Id;
            if (helper)
            {
                // It stays; its state goes on with the charge-up and off at its contact.
                var updates = sent.Where(x => Is(x.M, UpdateId) && Object(x.M) == id).Select(x => (x.At, On: x.M[^2])).ToList();
                Assert.Equal([(byte)1, (byte)0], updates.Take(2).Select(u => u.On));
                Assert.InRange(updates[1].At - updates[0].At, 0.35, 0.5);
            }
            else
            {
                AssertOwned(created[0].M, s.MonsterId(0));
                double gone = sent.First(x => x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(id))).At;
                Assert.InRange(gone - created[0].At, 0.95, 1.55);        // the rares are looked at twice a second
                Assert.InRange(created.Count, 1, 2);
            }
        }
    }

    // The switch is read when the scripts are made: each boss's own script with the daemons of its moves.
    [Fact]
    public void The_scripts_keep_the_daemons_of_their_moves_back()
    {
        BossScriptPoe2 Script(params string[] moves) => new() { Adds = [("wolf", 2)], Phases = [new BossPhasePoe2("one") { Moves = [.. moves.Select(m => BossMovePoe2.Circle(m, 10, 1, cooldown: 30))] }] };
        Assert.Equal([("wolf", 2)], DaemonPathPoe2.WithDaemons(Script("GASomething")).Adds);
        // Six lasers a use, out for 2.5 s: at an action every 1.5 s no more than two uses at once.
        Assert.Equal([("wolf", 2), (DaemonPathPoe2.Laser, 12), (DaemonPathPoe2.Ball, 1)],
            DaemonPathPoe2.WithDaemons(Script("MDVaalBossStatueFrontToBack", "MDVaalBossStatueFocusExplosion", DaemonPathPoe2.Barrage, "MDVaalBossStatueBallLightning")).Adds);
        Assert.Equal([("wolf", 2), ("Metadata/Monsters/InvisibleFire/MDTwilightOrderHighPriestLaser", 18)], DaemonPathPoe2.WithDaemons(Script("EASTwilightOrderHighPriestLasers")).Adds);
        // Jamanra's ball is out for 26 s of its 20 s cooldown: two; the forge's waves for 25 s, a new one every 4 s from each of four skills.
        BossScriptPoe2 Own(string id) => InstanceSessionPoe2.BossScripts.Find(id)!;
        Assert.Equal(2, DaemonPathPoe2.WithDaemons(Own("Metadata/Monsters/PerennialKingHumanBoss")).Adds.Single(a => a.Variety.EndsWith("MDPerennialKingObsidianStorm_", StringComparison.Ordinal)).Count);
        // On unless the environment says 0: the registry's own scripts have them, once.
        Assert.Equal(InstanceSessionPoe2.LaserSpotsAsked ? 2 : 0, Own("Metadata/Monsters/PerennialKingHumanBoss").Adds.Where(a => a.Variety.EndsWith("MDPerennialKingObsidianStorm_", StringComparison.Ordinal)).Sum(a => a.Count));
        if (Ready) Assert.Equal(InstanceSessionPoe2.LaserSpotsAsked, Own(Zicoatl).Adds.Count > 0);
    }

    [Fact]
    public void Every_daemon_is_a_monster_of_the_data_and_every_move_a_bosss()
    {
        if (!Ready) return;
        var skills = Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json")).All.SelectMany(b => b.Skills).Select(s => s.Id)
            .Concat(Poe2BossesLate.Load(PresetWorldPoe2.Table("bosses-late.json")).Values.SelectMany(b => b.Skills ?? []).Select(s => s.Effect)).ToHashSet();
        foreach (string move in DaemonPathPoe2.Moves)
        {
            Assert.Contains(move, skills);
            Assert.All(DaemonPathPoe2.Of(move), p => Assert.True(Varieties.Value.TryGetValue(p.Variety, out var v) && v.Components.Contains("Pathfinding"), p.Variety));
        }
    }

    [Fact]
    public void The_ways_are_the_ones_of_the_table()
    {
        static (int, int, int, int) At(DaemonPathPoe2 p, int n) => p.Start(n, (100, 100), (150, 100)) is var (at, way)
            ? ((int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(way.X * 100), (int)Math.Round(way.Y * 100)) : default;
        var row = DaemonPathPoe2.Of("MDVaalBossStatueFrontToBack")[0];
        Assert.Equal([75, 85, 95, 105, 115, 125], Enumerable.Range(0, 6).Select(n => At(row, n).Item2));
        Assert.All(Enumerable.Range(0, 6), n => Assert.Equal((130, 100, 0), (At(row, n).Item1, At(row, n).Item3, At(row, n).Item4)));
        // The ring closes on the target; the two threes cross.
        var ring = DaemonPathPoe2.Of("MDVaalBossStatueFocusExplosion")[0];
        Assert.All(Enumerable.Range(0, 6), n =>
        {
            var (at, way) = ring.Start(n, (100, 100), (150, 100));
            Assert.Equal((150, 100), ((int)Math.Round(at.X + way.X * 60), (int)Math.Round(at.Y + way.Y * 60)));
        });
        var cross = DaemonPathPoe2.Of("EASVaalBossStatueLaserCrisCross");
        Assert.Equal([100, 110, 120], Enumerable.Range(0, 3).Select(n => At(cross[0], n).Item2));
        Assert.Equal([80, 90, 100], Enumerable.Range(0, 3).Select(n => At(cross[1], n).Item2));
        Assert.Equal((87, -50, 87, 50), (At(cross[0], 0).Item3, At(cross[0], 0).Item4, At(cross[1], 0).Item3, At(cross[1], 0).Item4));
    }

    static Poe2Monster Boss(Poe2Bosses table, string id, int x, bool dormant, Poe2Monsters.Variety? own = null)
    {
        var v = own ?? Varieties.Value[id];
        var attack = Poe2Monsters.AttackOf(v, Level);
        return new(id, v.Row, 38, new MonsterObjectPoe2(x, 200, 100_000, v.Components, SharedStates: v.SharedStates,
            Skills: table.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 38, attack) : null), v, Level, attack) { Dormant = dormant };
    }

    // Zicoatl does one move at the player, who stands at (200, 200), from 40 cells away (his rows of lasers start 30 ahead of him), on open ground.
    static (InstanceSessionPoe2 S, List<(double At, byte[] M)> Sent) Fight(string effect, bool shown, int spots, double until = 40)
    {
        var table = Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json"));
        var move = InstanceSessionPoe2.BossScripts.Find(Zicoatl)!.Phases[0].Moves.Single(m => m.Effect == effect);
        string variety = DaemonPathPoe2.Needs(effect).Single().Variety;
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Boss(table, Zicoatl, 240, false), .. Enumerable.Range(0, spots).Select(_ => Boss(table, variety, 220, true))], random: new Random(1))
            { BossTable = table, AnimationClips = Clips.Value, LaserSpots = shown };
        s.OverrideBoss(Zicoatl, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 60, OpensBelow = 1 }] }] });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return (s, Run(s, 0, until));
    }

    static byte[] Glide => InstanceMovementPoe2.MoveTo(1, 0, 0, 0)[..2];

    [Theory]
    [InlineData("MDVaalBossStatueFrontToBack", 6, 1.0, 1.2)]
    [InlineData("MDVaalBossStatueLeftRightCombo", 6, 1.0, 1.2)]
    [InlineData("MDVaalBossStatueFocusExplosion", 6, 1.0, 1.2)]
    [InlineData("EASVaalBossStatueLaserCrisCross", 6, 0.5, 1.5)]
    [InlineData("MDVaalBossStatueBallLightning", 1, 1.0, 1.5)]
    public void Zicoatls_lasers_stand_first_and_then_go_their_ways(string effect, int spots, double stands, double goes)
    {
        if (!Ready) return;
        string variety = DaemonPathPoe2.Needs(effect).Single().Variety;
        foreach (bool shown in new[] { false, true })
        {
            var (s, sent) = Fight(effect, shown, spots);
            var created = Created(sent, variety, 38);
            Assert.Equal(shown ? spots : 0, created.Count);
            Assert.InRange(s.PlayerLife, 1, 999_999);
            foreach (var (at, id, _) in created)
            {
                var glide = Assert.Single(sent, x => Is(x.M, Glide) && Object(x.M) == id);
                Assert.InRange(glide.At - at, stands - 0.01, stands + 0.05);
                double gone = sent.Single(x => x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(id))).At;
                Assert.InRange(gone - glide.At, goes, goes + InstanceSessionPoe2.LaserSpotStaysSeconds + 0.1);
            }
        }
    }

    [Theory]
    [InlineData("EGVaalStatueBossWallToBallLasers")]
    [InlineData("GSVaalStatueBossTriangleSlam")]
    public void A_move_without_daemons_is_marked_until_its_hit(string effect)
    {
        if (!Ready) return;
        var (s, sent) = Fight(effect, true, 6);
        var (plain, _) = Fight(effect, false, 6);
        var created = Created(sent, DaemonPathPoe2.Laser, 38);
        Assert.Equal(6, created.Count);
        Assert.Equal(plain.PlayerLife, s.PlayerLife);     // the hit is the same with and without
        Assert.InRange(s.PlayerLife, 1, 999_999);
        Assert.All(created, c => Assert.Contains(sent, x => x.At > c.At + 0.5 && x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(c.Id))));
        Assert.DoesNotContain(sent, x => Is(x.M, Glide) && created.Any(c => c.Id == Object(x.M)));
    }

    // Six bites, 0.53 to 1.38 s: each spot goes when its own has fallen.
    // Every other move of the table, done by the boss whose script has it: all its daemons come and go. He starts within the move's range: Maztli
    // stops 10 cells from the player, where his blood pool (up to 9) is not picked.
    [Fact]
    public void Every_boss_with_such_a_move_shows_its_daemons()
    {
        if (!Ready) return;
        var late = new BossRegistryPoe2();
        InstanceSessionPoe2.RegisterLate(late, Poe2BossesLate.Load(PresetWorldPoe2.Table("bosses-late.json")));
        var table = Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json"));
        var varieties = new[] { "", "-later", "-endgame" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table($"monster-varieties{f}.json"))).GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var scripts = InstanceSessionPoe2.BossScripts.Keys.Select(id => (Id: id, Script: InstanceSessionPoe2.BossScripts.Find(id)!)).Concat(late.Keys.Select(id => (Id: id, Script: late.Find(id)!)))
            .Where(b => varieties.ContainsKey(b.Id) && !b.Id.Contains("Conquerors", StringComparison.Ordinal)).ToList();
        var wrong = new List<string>();
        foreach (string effect in DaemonPathPoe2.Moves.Where(m => !m.Contains("VaalBossStatue", StringComparison.Ordinal)))
        {
            var (id, move) = scripts.SelectMany(b => b.Script.Phases.SelectMany(p => p.Moves).Where(m => m.Effect == effect).Select(m => (b.Id, m))).FirstOrDefault();
            if (id is null) { wrong.Add($"{effect}: no script"); continue; }
            var needs = DaemonPathPoe2.Needs(effect).ToList();
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [Boss(table, id, 200 + (int)Math.Min(15, move.MaxCells - 2), false, varieties[id]), .. needs.SelectMany(n => Enumerable.Range(0, n.Count).Select(_ => Boss(table, n.Variety, 220, true)))], random: new Random(1))
                { BossTable = table, AnimationClips = Clips.Value, LaserSpots = true };
            s.OverrideBoss(id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 60, Weight = 1, OpensBelow = 1 }] }] });
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            var sent = Run(s, 0, 40);
            foreach (var (variety, count) in needs)
            {
                var come = Created(sent, variety, 38);
                int gone = come.Count(c => sent.Any(x => x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(c.Id))));
                if (come.Count != count || gone != count) wrong.Add($"{effect} of {id}: {come.Count} came, {gone} went of {count}");
            }
        }
        // These two no boss of ours picks: the vomit's stand-alone twin, and the second name of Siro's blade.
        string told = string.Join(" | ", wrong);
        Assert.True(told == "EASRatKingVomitBallStandalone: no script | MDGemlingBossWhirlingBladeEmpowered: no script", told);
    }

    /// <summary>Jamanra does one move, with the beams and the shown parts both on. His ball is created
    /// at the start of the move, rises for its 3 s, gets the state its type plays its loop by, goes, and is taken away.</summary>
    [Fact]
    public void Jamanras_ball_rises_and_then_goes_with_both_switches_on()
    {
        if (!Ready) return;
        const string king = "Metadata/Monsters/PerennialKingHumanBoss", ball = "MDPerennialKingObsidianBall";
        var table = Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json"));
        var varieties = new[] { "", "-later" }.SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table($"monster-varieties{f}.json"))).GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var need = DaemonPathPoe2.Needs(ball).Single();
        bool before = BossShownPartsPoe2.Enabled;
        BossShownPartsPoe2.Enabled = true;
        try
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                monsters: [Boss(table, king, 212, false, varieties[king]), Boss(table, need.Variety, 212, true, varieties[need.Variety])], random: new Random(1))
                { BossTable = table, AnimationClips = Clips.Value, LaserSpots = true };
            var move = InstanceSessionPoe2.BossScripts.Find(king)!.Phases.SelectMany(p => p.Moves).First(m => m.Effect == ball);
            s.OverrideBoss(king, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 60, OpensBelow = 1 }] }] });
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            var sent = Run(s, 0, 39);
            var (at, id, _) = Assert.Single(Created(sent, need.Variety, 38));
            double rises = Assert.Single(sent, x => BinaryPrimitives.ReadUInt16BigEndian(x.M) == InstanceSkillsPoe2.ActionStartedId && Object(x.M) == id).At;
            Assert.Equal(at, rises);
            double state = Assert.Single(sent, x => Is(x.M, UpdateId) && Object(x.M) == id).At;
            var glides = sent.Where(x => Is(x.M, Glide) && Object(x.M) == id).ToList();
            Assert.InRange(state - at, 2.98, 3.06);
            Assert.Equal(state, glides[0].At);
            Assert.True(glides.Count > 10, $"{glides.Count} glides");
            double gone = Assert.Single(sent, x => x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(id))).At;
            Assert.True(gone > glides[^1].At);        }
        finally { BossShownPartsPoe2.Enabled = before; }
    }

    [Fact]
    public void Each_bite_of_the_snakes_has_its_own_spot()
    {
        if (!Ready) return;
        var (_, sent) = Fight(DaemonPathPoe2.Barrage, true, 6);
        var created = Created(sent, DaemonPathPoe2.Laser, 38);
        Assert.Equal(6, created.Count);
        var gone = created.Select(c => sent.Single(x => x.M.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(c.Id))).At - c.At).Order().ToList();
        Assert.True(gone.Zip(gone.Skip(1)).All(p => p.Second > p.First + 0.05), string.Join(" ", gone));
    }

    [Fact]
    public void Too_few_daemons_leave_a_move_as_it_was()
    {
        if (!Ready) return;
        var (s, sent) = Fight("MDVaalBossStatueFrontToBack", true, 5);
        Assert.Empty(Created(sent, DaemonPathPoe2.Laser, 38));
        Assert.InRange(s.PlayerLife, 1, 999_999);
    }
}
