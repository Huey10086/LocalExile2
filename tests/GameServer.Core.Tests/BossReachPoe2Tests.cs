using System.Buffers.Binary;
using System.Collections.Concurrent;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Whether a boss can do each of his moves at a player who stands still: he walks up to her as he does in a fight, and no move may
/// have a range that ends before the place where he stops. With the real data.</summary>
[Collection(SharedState.Name)]
public sealed class BossReachPoe2Tests : SharedState
{
    public BossReachPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    static bool Ready => SkillsWestWorldPoe2.Ready;
    static readonly Lazy<Dictionary<string, Poe2Monsters.Variety>> Varieties = new(() => new[] { "", "-later", "-endgame" }
        .SelectMany(f => Poe2Monsters.Load(PresetWorldPoe2.Table($"monster-varieties{f}.json"))).GroupBy(v => v.Key).ToDictionary(g => g.Key, g => g.First().Value));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Lazy<Poe2Bosses> Table = new(() => Poe2Bosses.Load(PresetWorldPoe2.Table("bosses.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);
    static readonly byte[] ActionId = InstanceSkillsPoe2.ActionStarted(1, 0, 0, 0, 0, 0, 0)[..2];

    static List<(string Id, BossScriptPoe2 Script)> Scripts()
    {
        var late = new BossRegistryPoe2();
        InstanceSessionPoe2.RegisterLate(late, Poe2BossesLate.Load(PresetWorldPoe2.Table("bosses-late.json")));
        var all = InstanceSessionPoe2.BossScripts.Keys.Select(id => (Id: id, Script: InstanceSessionPoe2.BossScripts.Find(id)!))
            .Concat(late.Keys.Select(id => (Id: id, Script: late.Find(id)!))).GroupBy(b => b.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        all.AddRange(Table.Value.All.Where(b => all.All(a => !a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase))).Select(b => (b.Id, BossScriptPoe2.FromData(b))));
        return [.. all.Where(b => Varieties.Value.TryGetValue(b.Id, out var v) && v.MovementSpeed > 0 && !b.Script.Immobile)];
    }

    static Poe2Monster Boss(string id, int x, bool dormant)
    {
        var v = Varieties.Value[id];
        var attack = Poe2Monsters.AttackOf(v, Level);
        return new(id, v.Row, 38, new MonsterObjectPoe2(x, 200, 100_000, v.Components, SharedStates: v.SharedStates,
            Skills: Table.Value.Find(id) is { } boss ? Poe2Bosses.SkillsFor(boss, 38, attack) : null), v, Level, attack, Poe2Monsters.RangedOf(v, Level)) { Dormant = dormant };
    }

    // Whether he starts an action, from 40 cells away on open ground, and where he stands at the end.
    static (bool Acts, double Stands) Fight(InstanceSessionPoe2 s, double seconds, uint? skill = null)
    {
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        for (double t = 0; t < seconds; t += 0.05)
            foreach (var m in s.Tick(t))
                if (m.AsSpan(0, 2).SequenceEqual(ActionId) && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0)
                    && (skill is null || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == skill)) return (true, 0);
        var at = s.MonsterPosition(0, seconds);
        return (false, Math.Sqrt(Math.Pow(at.X - 200, 2) + Math.Pow(at.Y - 200, 2)));
    }

    static InstanceSessionPoe2 World(params Poe2Monster[] monsters) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000_000,
        Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: monsters, random: new Random(1))
        {
            AreaPushes = false, BossTable = Table.Value, AnimationClips = Clips.Value, MonsterSkillsEnabled = true,
            BossMarkers = [new(Act1BossScripts.SwampMarker, null, null, 280, 200, 0)],     // the Rotten Druid goes there; his room places it
        };

    /// <summary>Each move of each boss alone, of those the client can play (ScriptFor). A move that needs a farther player is no question of reach.</summary>
    [Fact]
    public void A_boss_can_do_each_of_his_moves_at_a_player_who_stands_still()
    {
        if (!Ready) return;
        var never = new ConcurrentBag<string>();
        int moves = 0;
        Parallel.ForEach(Scripts(), new ParallelOptions { MaxDegreeOfParallelism = 6 }, b =>
        {
            var all = World(Boss(b.Id, 240, false));
            all.OverrideBoss(b.Id, b.Script);
            foreach (var m in all.ScriptFor(b.Id)!.Phases.SelectMany(p => p.Moves).DistinctBy(m => (m.Effect, m.MinCells, m.MaxCells, m.Aim)))
            {
                Interlocked.Increment(ref moves);
                var adds = m.Variety is { } add && Varieties.Value.ContainsKey(add) ? Enumerable.Range(0, Math.Max(1, m.Count)).Select(_ => Boss(add, 260, true)) : [];
                var s = World([Boss(b.Id, 240, false), .. adds]);
                s.OverrideBoss(b.Id, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves = [m with { Weight = 1, OpensBelow = 1 }] }] });
                if (Fight(s, 25) is (false, var stands))
                    never.Add(FormattableString.Invariant($"{b.Id.Split('/')[^1]} {m.Effect}: range {m.MinCells:0} to {m.MaxCells:0}, hand {Varieties.Value[b.Id].MaximumAttackDistance}, stands at {stands:0.0}"));
            }
        });
        if (Environment.GetEnvironmentVariable("REACH_OUT") is { } path) File.WriteAllLines(path, [$"{moves} moves", .. never.Order()]);
        Assert.True(moves > 2000, $"{moves} moves");
        string told = string.Join('\n', never.Where(n => !Open.Contains(n[..n.IndexOf(':')])).Order());
        Assert.True(told.Length == 0, told);
    }

    // His hand ends at 44 cells, where he stops; whether this shape takes her from there or nearer is open.
    // Beira's corpses burst only where a corpse lies near her, and none does here.
    // The Executioner's leap is one from 58 cells on (recorded once from 61), and she stands nearer; his taunt waits for soldiers on the walls.
    static readonly string[] Open = ["GuillotineExecutionerCampaignSTANDALONE EAAExecutionerLeapSlam", "GuillotineExecutionerCampaignSTANDALONE EAAExecutionerSummonTaunt", "VaalStatueBossMAP2 GSVaalStatueBossRectangleCascades", "UrchinHagBossCampaignSTANDALONE EGCarrionCroneCorpseDetonate"];

    // Whose shape or radius takes nobody from as near as the two bodies let it come (or, the Chimera Creature and the Flying Mage, only from
    // farther off than it swings from); and two with a longer range than their swing's, used on the way there if a decision falls in between.
    static readonly string[] OpenKits =
    [
        "ArenaBeastBossMinion1_ EASGoblinArenaBeastCombo", "ArenaBeastBossMinion2 EASGoblinArenaBeastCombo", "BeastFlyingMageCreature EASFlyingMageCreatureBeam",
        "BlackbarkDemolisherStandalone GSBlackbarkDemolisherBurningNova", "ChimeraCreature GSChimeraCreatureTailExplosion", "CockroachManRare GSCockroachManBugRelease",
        "FireBeastBossMinion2 EAAFireBeastSlashCombo", "HeadBombDoryanisDream EASHeadBombBeam", "HellhoundPlayerSummoned GSPlayerHellHoundSuicideExplode",
        "KaruiDemolisherConquerorsNonBattle GSBlackbarkDemolisherBurningNova", "MamaBaby GSMamaBabyExplode", "ManoWar GSJellyfishLightningTendrils",
        "ManoWar GSJellyfishLightningTendrilsLeft", "MutantBird2Minion1 EAAMutantBirdFaceSmash", "MutantBird2Minion2 EAAMutantBirdFaceSmash",
        "ShellMonsterGigantic EDSShellMonsterFlamethrower", "SpectacularDemonBeast EASSpectacularDemonBeastEyeBlast", "TwilightOrderMessenger GSMessengerStaffSlam",
        "VaalSavageGiant GABogGiantBoneWallShatter",
        "RootSerpent RootSerpentButtSlam",      // it slams behind itself (Poe2AnimationClips.StrikesAhead)
        "GladiatorPitbullArmour GAGladiatorPitbullSandToss",      // takes nobody nearer than 14 cells, and it stands at 9: only on the way in
        "AnimatedWeaponPlayerSummoned GAAnimateWeaponQuarterstaffSweep",      // a player's weapon has it by its clip (Poe2CompanionMoves), which this sweep of the monsters does not read
        "KaruiSoulCasterHalls MPSKaruiCasterProjectile", "PaleCrawler_ GSPaleCrawlerExplode",
        "SkeletalReaper GASkeletalReaperEmergeReap",      // only at the end of its hidden approach, which its Submerge begins (ChaseShotsPoe2Tests)
    ];

    /// <summary>The same for the moves of the other monsters, a rare one's too: each beside the plain swing it has.</summary>
    [Fact]
    public void A_monster_can_do_each_of_its_moves_at_a_player_who_stands_still()
    {
        if (!Ready) return;
        var kits = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json"));
        var bosses = Table.Value.All.Select(b => b.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var never = new ConcurrentBag<string>();
        int moves = 0, waiting = 0;
        var scripted = Poe2BossesLate.Load(PresetWorldPoe2.Table("bosses-late.json")).Keys.Concat(InstanceSessionPoe2.BossScripts.Keys).Concat(bosses).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(Varieties.Value.Values.Where(v => v.MovementSpeed > 0 && !scripted.Contains(v.Id)), new ParallelOptions { MaxDegreeOfParallelism = 6 }, v =>
        {
            Poe2Monster? made = null;
            try { made = kits.Equip(Boss(v.Id, 240, false), clips: Clips.Value); } catch (Exception e) { never.Add($"{v.Id}: {e.GetType().Name}"); }
            if (made?.Kit is not { Immobile: false } kit || World(made).IsBoss(0)) return;
            foreach (var m in kit.Moves.Where(m => !m.Generic && !m.EndsIt && m.Kind is not (MonsterMoveKind.Summon or MonsterMoveKind.DetonateDead or MonsterMoveKind.Action)))
            {
                // A dash that needs room, and what a ranged monster does only near: they wait for the player to move.
                if (m.Kind == MonsterMoveKind.Dash || kit.KeepsDistance && m.MaxCells < 40) { Interlocked.Increment(ref waiting); continue; }
                Interlocked.Increment(ref moves);
                if (Fight(World(made with { Kit = kit with { Moves = [m] } }), 40, m.SkillId) is (false, var stands))
                    never.Add(FormattableString.Invariant($"{v.Id.Split('/')[^1]} {m.Effect} {m.Kind}{(m.FromReach ? " from reach" : "")}: range {m.MinCells:0} to {m.MaxCells:0}, hand {v.MaximumAttackDistance}, cooldown {m.CooldownSeconds:0}, stands at {stands:0.0}"));
            }
        });
        if (Environment.GetEnvironmentVariable("REACH_OUT") is { } path) File.WriteAllLines(path + ".kits", [$"{moves} moves, {waiting} wait for the player", .. never.Order()]);
        Assert.True(moves > 500, $"{moves} moves");
        string told = string.Join('\n', never.Where(n => !OpenKits.Any(o => n.StartsWith(o + " ", StringComparison.Ordinal))).Order());
        Assert.True(told.Length == 0, told);
    }
}
