using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.TestSupport;

namespace GameServer.Core.Tests;

/// <summary>A boss's cast whose data has something only the server can bring (a daemon, an object, a summon, the part of a trigger, of a beam or of an
/// empty action) sends it: with LASER_SPOTS and BOSS_SHOWN_PARTS on, each such move of each boss is played alone, and what sends nothing is named.</summary>
[Collection(SharedState.Name)]
public class BossSilentCastsPoe2Tests : IDisposable
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    readonly bool _before = BossShownPartsPoe2.Enabled;
    public BossSilentCastsPoe2Tests() => BossShownPartsPoe2.Enabled = true;
    public void Dispose() => BossShownPartsPoe2.Enabled = _before;

    sealed class Zero() : SteadyRandom(0)
    {
        public override double NextDouble() => 0;
        public override int Next(int max) => 0;
        public override int Next(int min, int max) => min;
    }

    static string? Root()
    {
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses-late.json"))) root = Path.GetDirectoryName(root)!;
        return File.Exists(Path.Combine(root, "data", "poe2", "animation-clips.json")) ? Path.Combine(root, "data", "poe2") : null;
    }

    // What the server has to send for a move by the data; null: the client brings all there is.
    static string? Owes(Poe2Bosses.Boss boss, BossMovePoe2 move) => boss.Skills.FirstOrDefault(s => s.Id == move.Effect) is not { } own ? null
        : own.Daemon is not null ? "daemon"
        : own.Spawn is { ServerSpawns: true } ? "object"
        : own.Active.StartsWith("summon_", StringComparison.Ordinal) ? "summon"
        : own.Active == "trigger_beam" && own.Stat("generic_skill_trigger_skills_with_id") is > 0 and var fires
            && boss.Skills.Any(s => s.Stat("generic_skill_trigger_id") == fires && (s.GeometryShape is not null || s.Spawn is not null)) ? "beam"
        : own.Trigger is not null ? "trigger"
        : BossShownPartsPoe2.Of(boss, move) is { } part ? $"part {part.Id}" : null;

    [Theory]
    [InParts(4)]
    public void Every_cast_that_owes_something_sends_it(int part, int parts)
    {
        if (Root() is not { } data) return;
        string? file = Environment.GetEnvironmentVariable("Game_POE2_SILENT_CASTS") is { Length: > 0 } named ? named : null;
        if (file is not null && part > 0) return;        // the first part writes the whole
        string In(string file) => Path.Combine(data, file);
        var (clips, table, late) = (TablesPoe2.Clips(In("animation-clips.json")), TablesPoe2.Bosses(In("bosses.json")), TablesPoe2.Late(In("bosses-late.json")));
        var levels = Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100, 10, 10, 10, 10, 10)).ToList();
        var kinds = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (File.Exists(In(name)))
                foreach (var (id, v) in TablesPoe2.Varieties(In(name))) kinds.TryAdd(id, v);
        var (silent, never, played) = (new SortedDictionary<string, List<string>>(StringComparer.Ordinal), new SortedDictionary<string, List<string>>(StringComparer.Ordinal), 0);
        foreach (var boss in InPartsAttribute.Of(table.All.Where(b => kinds.ContainsKey(b.Id)), part, parts, whole: file is not null))
        {
            var script = DaemonPathPoe2.WithDaemons(InstanceSessionPoe2.BossScripts.Find(boss.Id) is { } own ? own
                : late.TryGetValue(boss.Id, out var record) && InstanceSessionPoe2.Act5(record, InstanceSessionPoe2.LateScript(record, levels)) is var made
                    && made.Phases.Any(p => p.Moves.Count > 0) ? made : BossScriptPoe2.FromData(boss));
            var kind = kinds[boss.Id];
            var attack = new Poe2Monsters.Attack(1000, 1000, 1000, kind.MaximumAttackDistance, 1, 1);
            Poe2Monster Made(string id, Poe2Monsters.Variety v, bool dormant) => new(id, 1, 10, new MonsterObjectPoe2(400, 400, 100_000,
                [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"],
                Skills: id == boss.Id ? Poe2Bosses.SkillsFor(boss, 10, attack) : null), v with { MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null },
                levels[9], attack) { Dormant = dormant };
            var adds = script.Adds.Where(a => kinds.ContainsKey(a.Variety)).SelectMany(a => Enumerable.Repeat(a.Variety, Math.Min(a.Count, 20))).Select(a => Made(a, kinds[a], true)).ToList();
            foreach (var move in script.Phases.SelectMany(p => p.Moves).DistinctBy(m => (m.Effect, m.HitEffect)))
            {
                if (Owes(boss, move) is not { } owes) continue;
                played++;
                int most = (int)Math.Min(double.IsPositiveInfinity(move.MaxCells) ? 40 : move.MaxCells, 60), least = Math.Max(3, (int)Math.Ceiling(move.MinCells));
                bool began = false, came = false;
                foreach (int d in ((int[])[Math.Max(least, most / 2), least + 1, Math.Max(least, most - 1)]).Distinct())
                {
                    var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 400 - d, GridY: 400, Life: 5_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
                        monsters: [Made(boss.Id, kind, false), .. adds], random: new Zero()) { AnimationClips = clips, MonsterSkillsEnabled = true, BossTable = table, GroundEffectsEnabled = true, LaserSpots = true };
                    s.OverrideBoss(boss.Id, script with { Phases = [new BossPhasePoe2("one") { Moves = [move with { CooldownSeconds = 1000, FollowUp = null, Where = null, OpensBelow = 1 }] }], OnAggro = null, Intro = null });
                    s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
                    double start = -1;
                    for (double t = 0; t < (start < 0 ? 12 : start + 7) && !came; t += 0.05)
                        foreach (var m in s.Tick(t))
                        {
                            ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                            if (start < 0 && id == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == boss.SkillId(move.Effect!)) start = t;
                            came |= start >= 0 && (id is InstanceSkillsPoe2.TriggeredActionId or InstanceSkillsPoe2.TriggeredAtEventId or 0x2f7);
                        }
                    began |= start >= 0;
                    if (came) break;
                }
                if (came) continue;
                var into = began ? silent : never;
                string what = $"{move.Effect} [{owes}]";
                if (!into.TryGetValue(what, out var of)) into[what] = of = [];
                of.Add(boss.Id.Split('/')[^1]);
            }
        }
        string told = string.Join("\n", silent.Select(x => $"{x.Key}: {string.Join(",", x.Value.Distinct())}"));
        string not = string.Join("\n", never.Select(x => $"{x.Key}: {string.Join(",", x.Value.Distinct())}"));
        if (file is not null) File.WriteAllText(file, told + "\n--- never began\n" + not);
        Assert.True(silent.Keys.All(Known.Contains), $"{played} played, {silent.Count} silent:\n{told}\nnever began:\n{not}");
    }

    // The ones known on 2026-12-27; a new one fails. None of them is proven right: they are open, each group for its own reason.
    static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        // The object loops: its row gives no time of life, and the states that end it have not been read.
        "SODoryaniHumanBossSolarOrb [object]",
        "SOFissureSlamSpike [object]",
        // The Executioner of the maps: his script gives the move no shape, so no blade falls. His fight is not recorded; it was the same before the part had a name here.
        "EASExecutionerGuillotineDrop [part GAExecutionerGuillitineDrop]",
        // Triggers that send no part of theirs yet.
        "GTBaronBossIcicles [trigger]",
        "GTBoneStormSingle [trigger]",
        "GTBreachHandMageEnergyEruption [trigger]",
        "GTIgnagdukBoneSpearArc [trigger]",
        "GTIgnagdukBoneWall1 [trigger]",
        "GTIgnagdukBoneWall2 [trigger]",
        "GTIgnagdukBoneWall3 [trigger]",
        "GTNecroLightningEnraged [trigger]",
        "GTNecroLightningMarker [trigger]",
        "GTNecroMateorEnraged [trigger]",
        "GTNecroMeteor [trigger]",
        "GTSirenBossGeysers [trigger]",
        "GTSpiralAbility1 [trigger]",
        "GTSpiralAbility10 [trigger]",
        "GTSpiralAbility11 [trigger]",
        "GTSpiralAbility12 [trigger]",
        "GTSpiralAbility2 [trigger]",
        "GTSpiralAbility3 [trigger]",
        "GTSpiralAbility4 [trigger]",
        "GTSpiralAbility5 [trigger]",
        "GTSpiralAbility6 [trigger]",
        "GTSpiralAbility7 [trigger]",
        "GTSpiralAbility8 [trigger]",
        "GTSpiralAbility9 [trigger]",
        "GTTangmazuSpawnFloatingMirrors [trigger]",
        "GTVaalForgeBossSunder1 [trigger]",
        // Their rows name a daemon, a mortar, an object, a summons or an effect-driven part that the server does not send yet, or no part at all (the
        // captains' beams, the Processor's disco); before, another skill's part was sent, found by the boss's name.
        "GTCaptainRothMinionBeam [trigger]",
        "GTCaptainSandMinionBeam [trigger]",
        "GTCarnivorousPlantBossVolatileTrees [trigger]",
        "GTCarrionCroneFrostWaves [trigger]",
        "GTCorruptionProcessorChaosDisco [trigger]",
        "GTVampireQueenUnstableProj [trigger]",
        "GTWifeMonsterUnstableProj [trigger]",
        "RustKingBossSummonSkeleton [summon]",
        "RustKingClawCascadeGTFar [trigger]",
        "RustKingClawCascadeGTMedium [trigger]",
        // The part is only named by the words of the move's id: whether the move fires it is not known.
        "BalbalaTeleportToClone [part BalbalaDetonateClone]",
        "BitterGuyEmptyActionChildSummon [part BitterGuyChildFirestormLeft]",
        "DTTForgeBossLeap [part GAForgemasterBossLeapLava]",
        "DTTPerennialKingDash [part GAPerennialKingDashSlash]",
        "EAABloodPriestBossSacrifice [part EGBloodPriestBossSacrifice]",
        "EAAFallenGodLacerate [part GAFallenGodLacerateLeft]",
        "EAAFountainStatueBossCombo [part GAFountainStatueBossComboHit1]",
        "EAAMidwifeBossDualWieldCombo1 [part GAMidwifeBossDualWieldCombo1Impact]",
        "EAARatKingRollingSlam [part GARatKingRollingSlam]",
        "EAARatKingSlamForward [part GARatKingSlamForward]",
        "EAATavakaiDreamBossJadeSunder [part CGEAmberTavakaiDreamBossJadeSunderJadeDegen]",
        "EASBloodPriestBossVolley [part EGBloodPriestBossSacrifice]",
        "EASBloodPriestBossVolleyEnraged [part EGBloodPriestBossSacrifice]",
        "EASBreachHandMageEnergyEruption [part EGBreachHandMageSpiderMinesExplode]",
        "EASCyclopsBossBallSpin [part GACyclopsBossBallSmack]",
        "EASCyclopsBossBallThrow [part GACyclopsBossBallSmack]",
        "EASGoblinGiantBossSulphiteVomit [part CGEGoblinGiantBossSulphiteVomit]",
        "EASIgnagdukBossFireWave [part EGIgnagdukGatherFireWave]",
        "EASImperialGraveyardKnightFireSwordSlam [part GAImperialGraveyardKnightFireSwordSlam1]",
        "EASManorGargoyleFlameBreath [part GSManorGargoyleFlameBreath]",
        "EASPauliusLeapSlam [part GAPauliusLeapSlam]",
        "EASTangmazuMirrorTeleport [part EGTangmazuMirrorActivateMagic]",
        "EASTangmazuMirrorTeleportExit [part EGTangmazuMirrorActivateMagic]",
        "EASTangmazuRefractionBeam [part EGTangmazuRefractionBeam]",
        "EASTwilightOrderGuardBossSkybeam [part ABTTTwilightOrderGuardBossSkyBeam]",
        "EASVaalBloodPriestLifeDrain [part EGBloodPriestBossSacrifice]",
        "EASViperNapuatziDashBackward [part EGViperNapuatziSnakeSacrifice]",
        "EASViperNapuatziProjectileBarrage [part EGViperNapuatziSnakeSacrifice]",
        "EASWifeMonsterDelayedBlast [part GSWifeMonsterDelayedBlastLarge]",
        "GSBreachHandMageChestSummon [part EGBreachHandMageSpiderMinesExplode]",
    };
}
