using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public sealed class SpectreSkillsPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public SpectreSkillsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const int TargetLife = 100_000_000;
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties =
        new(() => Poe2Monsters.WithLater(Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")),
            Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties-later.json"))));
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels =
        new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));

    // VSTest can run from the test DLL's directory. Resolve the ACT table from the same
    // data root as the skills, both when filtering the kit and when timing the session.
    static readonly Lazy<Poe2AnimationClips> Clips = new(() =>
        Poe2AnimationClips.Shared.VarietyCount > 0 ? Poe2AnimationClips.Shared
            : Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));

    static Poe2Monster? Minion(string id, byte level) =>
        Poe2Monsters.InArea([new(id, null, null, 0, 0, 0)], Varieties.Value, level, Levels.Value, [], minion: true).FirstOrDefault() is { } made
            ? Poe2SkillKinds.CarriesItsSkills(id, made.Variety) ? Kits.Value.Equip(made, minion: true, clips: Clips.Value) ?? made : made : null;

    static readonly Lazy<Dictionary<ushort, Poe2Monsters.Variety>> Bound = new(() => Poe2Monsters.Beasts(Varieties.Value));
    static bool HasSpectres => Ready && Varieties.Value.Values.Any(v => v.Spectre != 0);

    // Load an already-bound gem through the same roster, minion factory and tick path as a relog.
    static (InstanceSessionPoe2 Session, InstanceSessionPoe2.Minion Spectre) Enter(string id, bool wall = false, int targetX = 219, bool warriors = false, int corpses = 0, int? secondX = null, bool waveTargets = false,
        Func<string, byte, Poe2Monster?>? of = null)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SummonSpectrePlayer");
        var v = Varieties.Value["Metadata/Monsters/" + id];
        Assert.NotEqual((ushort)0, v.Spectre);
        var saved = new SavedGem(gem.Hash, 20, 0, null,
            new SavedItem(0, 0, 0, gem.Hash, 1, Tamed: new(v.Spectre, (byte)MonsterRarity.Normal, [])));
        var gems = new List<SavedGem> { saved };
        if (warriors)
            gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "SummonSkeletalWarriorsPlayer").Hash, 20, 1));
        var enemies = new List<Poe2Monster> { Still(targetX, 200, TargetLife) };
        for (int k = 0; k < corpses; k++) enemies.Add(Still(209, 200 + k, 1000));
        if (secondX is int ahead) enemies.Add(Still(ahead, 200, TargetLife));
        if (waveTargets)
            for (int x = 160; x <= 240; x += 10)
                for (int y = 160; y <= 240; y += 10)
                    if (x != 200 || y != 200) enemies.Add(Still(x, y, TargetLife));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, enemies);
        s.AnimationClips = Clips.Value;
        for (int k = 1; k <= corpses; k++) s._monsterLife[k] = 0;
        typeof(InstanceSessionPoe2).GetProperty("TamedAs")!.SetValue(s,
            (Func<ushort, Poe2Monsters.Variety?>)(h => Bound.Value.GetValueOrDefault(h)));
        if (of is not null || !PresetWorldPoe2.Knows(v.Id) || Poe2AnimationClips.Shared.VarietyCount == 0)
            typeof(InstanceSessionPoe2).GetProperty("MinionOf")!.SetValue(s, of ?? Minion);
        s.BonusSpirit = 2000;
        if (wall)
        {
            s.WalkArea = new Poe2Pathfinder.Area(460, 460, (x, y) => x == 210 ? 0 : 255);
            s.ShotGrid = ([.. Enumerable.Range(0, 460 * 460).Select(k => (byte)(k % 460 == 210 ? 0 : 255))], 460, 460);
        }
        Run(s, 0.1, 0.2);
        var m = Assert.Single((List<InstanceSessionPoe2.Minion>)SkillsEastWorldPoe2.Field(s, "_minions")!, m => m.Spectre);
        Assert.True(m.Spectre);
        Assert.False(m.Companion);
        m.FreeAt = m.NextDecision = 1;
        m.Walk.Place((200, 200), 1);
        return (s, m);
    }

    // The spectre with its plain attack alone, as every one was before it carried its variety's skills.
    static Poe2Monster? Plain(string id, byte level) =>
        Poe2Monsters.InArea([new(id, null, null, 0, 0, 0)], Varieties.Value, level, Levels.Value, [], minion: true).FirstOrDefault();

    static long Deals(string id, Func<string, byte, Poe2Monster?> of, double seconds = 20)
    {
        var (s, _) = Enter(id, of: of);
        Run(s, 1, 1 + seconds);
        return TargetLife - (long)s.MonsterLife(0);
    }

    // Skills that lie round their user, belong to its death or deal nothing must not take the attack away that it has without them.
    [Theory]
    [InlineData("HeadlessIceGoblin/HeadlessIceGoblin")]
    [InlineData("Hags/TrenchHag")]
    [InlineData("ManOWar/ManoWar")]
    [InlineData("PitifulFabrications/PitifulFabrication02")]
    [InlineData("SoulGemMonster/SoulGemlingHost")]
    [InlineData("TumourMonsters/Statue06/TumourStatue6")]
    [InlineData("Skeletons/BoneRabble/BoneRabblePriest")]
    public void Skills_never_leave_a_spectre_without_a_way_to_fight(string id)
    {
        if (!HasSpectres) return;
        Assert.True(Deals(id, Plain) > 0);
        Assert.True(Deals(id, Minion) > 0);
    }

    /// <summary>Every variety, with its skills and with its plain attack: written to the file PROBE_SPECTRES names; without it nothing runs.</summary>
    [Fact]
    public void Every_spectre_is_measured_with_its_skills_and_without()
    {
        if (!HasSpectres || Environment.GetEnvironmentVariable("PROBE_SPECTRES") is not { Length: > 0 } file) return;
        using var lines = new StreamWriter(file);
        foreach (var v in Varieties.Value.Values.Where(v => v.Spectre != 0).OrderBy(v => v.Id, StringComparer.Ordinal))
        {
            string id = v.Id["Metadata/Monsters/".Length..];
            string Of(Func<string, byte, Poe2Monster?> of)
            {
                try { return Deals(id, of).ToString(); }
                catch (Exception e) { return "ERR " + e.GetType().Name; }
            }
            var kit = Minion(v.Id, 80)?.Kit;
            lines.WriteLine(string.Join('\t', id, Of(Plain), Of(Minion), kit is null ? "plain" : string.Join(' ', kit.Moves.Select(m =>
                $"{m.Kind}:{m.Effect}{(m.Generic ? "(swing)" : "")}{(kit.EndsUser.Contains(m.SkillId) ? "(ends)" : "")}:{m.Damage.Max:0}:{m.MaxCells:0}:{m.CooldownSeconds:0.#}"))));
        }
    }

    static IEnumerable<uint> Started(List<(double At, byte[] Message)> messages, uint id) =>
        messages.Select(x => x.Message).Where(b => b.Length >= 13
            && BinaryPrimitives.ReadUInt16BigEndian(b) == InstanceSkillsPoe2.ActionStartedId
            && BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(2)) == id)
            .Select(b => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(^7)));

    [Theory]
    [InlineData("CrazedCannibalPicts/PictMaleAxeAxe", 2)]
    [InlineData("CrazedCannibalPicts/PictMaleAxeDagger", 2)]
    [InlineData("CrazedCannibalPicts/PictMaleAxeShield", 2)]
    [InlineData("VaalMonsters/Living/BloodPriests/VaalBloodPriestMale", 4)]
    [InlineData("VaalSavage/VaalSavageShamanWaterways", 2)]
    public void A_spectre_uses_only_available_dead_enemies_and_obeys_the_explosion_cap(string variety, int count)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter(variety, targetX: 215, corpses: count + 2);
        var move = Assert.Single(m.Monster.Kit!.Moves, x => x.Kind == MonsterMoveKind.DetonateDead);
        var used = (HashSet<int>)SkillsEastWorldPoe2.Field(s, "_usedCorpses")!;
        used.Add(1);
        Assert.Contains(move.SkillId, Started(Run(s, 1, 1.1), m.Id));
        Assert.Equal(TargetLife, s.MonsterLife(0));
        m.FreeAt = 100;
        Run(s, 1.1, 9);
        Assert.Equal(count + 1, used.Count);
        Assert.DoesNotContain(0, used);
        Assert.True(s.MonsterLife(0) < TargetLife);
    }

    [Fact]
    public void Without_a_corpse_a_spectre_does_not_spend_a_detonation()
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("CrazedCannibalPicts/PictMaleAxeAxe", targetX: 215);
        var move = Assert.Single(m.Monster.Kit!.Moves, x => x.Kind == MonsterMoveKind.DetonateDead);
        Assert.DoesNotContain(move.SkillId, Started(Run(s, 1, 1.1), m.Id));
        Assert.False(m.MovesReady.ContainsKey(move.SkillId));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_necromancer_revives_only_a_reserved_skeleton_in_sight_and_cannot_duplicate_it(bool wall, bool interrupt)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("BoneCultists/BoneCultist_Necromancer/BoneCultistNecromancer", wall, targetX: 400, warriors: true);
        var all = (List<InstanceSessionPoe2.Minion>)SkillsEastWorldPoe2.Field(s, "_minions")!;
        var revive = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == "BoneCultistReviveSkeletons");
        Assert.Contains(m.Monster.Object.Skills!, r => r.Id == revive.SkillId);
        var warrior = all.First(other => Poe2SkillKinds.IsSkeleton(other.Monster.VarietyId));
        int Capacity() => all.Count(other => other.SkillId == warrior.SkillId);
        // The second skeleton spawns after the first, before the necromancer's first decision.
        Assert.Empty(Started(Run(s, 0.2, 1.1), m.Id));
        int limit = Capacity();
        Assert.Equal(2, limit);
        warrior.Walk.Place((214, 200), 1.1);
        warrior.Life = 0;
        // Stop at the first action so the interruption happens before the actual clip's contact.
        var messages = new List<(double At, byte[] Message)>();
        double t = 1.1;
        for (; t < 1.7 && m.MovesReady.Count == 0; t += 1 / 30.0)
            messages.AddRange(s.Tick(t).Select(msg => (t, msg)));
        var starts = Started(messages, m.Id).ToArray();
        Assert.Equal(limit - 1, Capacity());
        if (wall)
        {
            Assert.Empty(starts);
            Assert.Empty(m.MovesReady);
        }
        else
        {
            Assert.Equal(revive.SkillId, Assert.Single(starts));
            Assert.True(m.MovesReady[revive.SkillId] >= 1.1 + revive.CooldownSeconds);
            if (interrupt) m.Life = 0;
        }
        Run(s, t, 5);
        Assert.Equal(wall || interrupt ? limit - 1 : limit, Capacity());
        Run(s, 5, 14);
        Assert.Equal(limit, Capacity());
        Assert.DoesNotContain(all, a => a.Id == warrior.Id);
    }

    [Theory]
    [InlineData("HyenaMonster/HyenaCentaurSpearBossMinion_", "HyenaCentaurSpearThrow")]
    [InlineData("HuhuGrub/HuhuGrubLarvaeRanged1Spectre", "HuhuGrubLarvaeMortar")]
    [InlineData("CrazedCannibalPicts/PictFemaleStaff", "MPSAzmeriPictStaffProj2")]
    public void A_bound_monster_starts_its_own_recorded_action_and_deals_damage(string variety, string effect)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter(variety);
        var move = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == effect);
        Assert.Contains(m.Monster.Object.Skills!, x => x.Id == move.SkillId);
        Assert.Contains(move.SkillId, Started(Run(s, 1, 1.1), m.Id));
        Assert.True(m.MovesReady[move.SkillId] >= 1 + move.CooldownSeconds);
        // Keep the spectre from following up with its basic attack.
        m.FreeAt = 100;
        Run(s, 1.1, 6);
        Assert.True(s.MonsterLife(0) < TargetLife);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_melee_spectre_only_swings_through_an_open_cell(bool wall)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("BogBodies/BogCorpseOneHandAxe", wall, targetX: 211);
        m.Walk.Place((209, 200), 1);
        var actions = Started(Run(s, 1, 6), m.Id);
        if (wall) Assert.Empty(actions);
        else Assert.Contains(m.Monster.Attack!.SkillId, actions);
        Assert.Equal(wall, s.MonsterLife(0) == TargetLife);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bound_mantis_rat_leaps_to_its_target_using_its_recorded_impact_only_on_clear_ground(bool wall)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("MantisRat/MantisRat", wall, targetX: 222);
        var dash = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == "DTTMantisRatLeap");
        var starts = Started(Run(s, 1, 1.1), m.Id).ToList();
        if (wall)
        {
            Assert.Empty(starts);
            Assert.Empty(m.MovesReady);
            return;
        }
        Assert.Equal(dash.SkillId, Assert.Single(starts));
        Assert.True(m.MovesReady[dash.SkillId] >= 1 + dash.CooldownSeconds);
        m.FreeAt = 100;
        Run(s, 1.1, 5);
        Assert.True(m.Walk.Cell(5).X > 200);
        Assert.True(s.MonsterLife(0) < TargetLife);
    }

    [Fact]
    public void Root_cascade_translates_the_wave_origin_by_the_ACT_contact_once()
    {
        if (!HasSpectres || !GameServer.Core.Protocol.Poe2Build.Is101) return;
        const string id = "Metadata/Monsters/RootedGuys/RootedGuy02/RootedGuy2_";
        var monster = Minion(id, 60)!;
        var trigger = Assert.Single(monster.Kit!.Rows!, a => a.Id == "GTRootedRootCascade").Trigger!;
        var clip = Clips.Value.ClipOf(Clips.Value.VarietyOf(id)!.Aos[0], "root_cascade_01")!;
        Assert.Equal(1535, Assert.Single(clip.Events!["contact"]));
        var contact = clip.Strike(0);
        Assert.NotNull(contact);
        var run = InstanceSessionPoe2.SpectreWaveRun(trigger, (200, 200), (205, 200), contact, 1, new Random(12));
        Assert.Equal((203, 197), run.Origin);
        var control = new GeometryTriggerRun(trigger, (200, 200), (205, 200), (5, 0), new Random(12));
        for (int w = 0; w < trigger.Waves; w++)
        {
            var original = Assert.Single(control.Wave(w));
            Assert.Equal((original.X + 3, original.Y - 3), Assert.Single(run.Wave(w)));
        }
        Assert.Equal((200, 200), InstanceSessionPoe2.SpectreWaveRun(trigger with { Origin = 2 },
            (200, 200), (205, 200), contact, 1, new Random(12)).Origin);
        Assert.Equal((205, 200), InstanceSessionPoe2.SpectreWaveRun(trigger with { Origin = 4 },
            (200, 200), (205, 200), contact, 1, new Random(12)).Origin);
    }

    [Theory]
    [InlineData("CountesDreamScriptureAngel/CountessDreamAngel", "GTCountessDreamAngelHolyBeams", 12, 1000, true)]
    [InlineData("FallenKarui/FallenKaruiArcherHalls_", "GTFallenKaruiArcherJadeRain", 4, 2100, false)]
    [InlineData("RootedGuys/RootedGuy02/RootedGuy2_", "GTRootedRootCascade", 5, 0, true)]
    public void A_trigger_places_only_its_child_waves_with_separate_delays(string variety, string effect, int waves, int waitMs, bool spell)
    {
        if (!HasSpectres || !GameServer.Core.Protocol.Poe2Build.Is101 || !Poe2GeometryAttack.HitsEnabled) return;
        var (s, m) = Enter(variety, targetX: 205, waveTargets: true);
        var kit = m.Monster.Kit!;
        var move = Assert.Single(kit.Moves, a => a.Effect == effect);
        var trigger = Assert.Single(kit.Rows!, a => a.Id == effect).Trigger!;
        var child = Assert.Single(kit.Rows!, a => a.Id == trigger.EffectId);
        Assert.Equal(child.Id, move.HitEffect);
        Assert.Equal(spell, move.Spell);
        Assert.Equal(waves, trigger.Waves);
        Assert.Equal(waitMs, trigger.DelayMs + child.GeometryShape!.Data.DelayMs);
        foreach (var other in kit.Moves.Where(a => a != move)) m.MovesReady[other.SkillId] = 100;
        Assert.Equal(move.SkillId, Assert.Single(Started(Run(s, 1, 1.1), m.Id)));
        m.FreeAt = 100;
        // Neither the parent nor the delay itself is a hit. A target surrounded by a
        // regular grid also observes the pulses outside the old single target circle.
        double before = 1 + waitMs / 1000.0 + 0.15;
        Run(s, 1.1, before);
        Assert.All(s._monsterLife, life => Assert.Equal(TargetLife, life));
        Run(s, before, 7);
        Assert.Contains(Enumerable.Range(1, s._monsterLife.Length - 1), i => s.MonsterLife(i) < TargetLife);
        Assert.Equal(TargetLife, s.MonsterLife(1)); // far corner, outside all three patterns
    }

    [Theory]
    [InlineData("DemonSpiders/SpiderSabre")]
    [InlineData("DemonSpiders/SpiderSabreNoEmerge")]
    public void Spider_lacerate_uses_two_named_strikes_and_their_own_multipliers(string variety)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter(variety, targetX: 205);
        var slash = Assert.Single(m.Monster.Kit!.Moves, a => a.Effect == "EAAHarvestSpiderLacerate");
        foreach (var other in m.Monster.Kit.Moves.Where(a => a != slash)) m.MovesReady[other.SkillId] = 100;
        Assert.Contains(slash.SkillId, Started(Run(s, 1, 1.1), m.Id));
        double start = m.FreeAt - 2.133;
        m.FreeAt = 100;
        Run(s, 1.1, start + 0.88);
        Assert.Equal(TargetLife, s.MonsterLife(0));
        Run(s, start + 0.88, start + 1.19);
        int first = TargetLife - s.MonsterLife(0);
        Assert.True(first > 0);
        Run(s, start + 1.19, start + 1.56);
        Assert.True(TargetLife - s.MonsterLife(0) > first * 2);
    }

    [Theory]
    [InlineData("GoatmanGladiators/GoatmanGladiator1HMace", 225, 2756)]
    [InlineData("OrgeMinotaurBoss/GladiatorMinotaur", 238, 1580)]
    [InlineData("TumourMonsters/Spiders/TumourSpider", 238, 3100)]
    [InlineData("TumourMonsters/Spiders/TumourSpiderBeast", 225, 3183)]
    [InlineData("DemonSpiders/SpiderSabre", 222, 3090)]
    [InlineData("VultureZombie/VultureDemonSpectre", 220, 1519)]
    public void An_attack_dash_uses_its_single_impact_geometry_and_never_an_invented_swing(string variety, int x, int row)
    {
        if (!HasSpectres) return;
        // The Sabre lands five cells beyond its target and strikes forward. The first
        // target is now behind its rectangle. A monster ahead of it should take the hit.
        bool passesTarget = row == 3090;
        var (s, m) = Enter(variety, targetX: x, secondX: passesTarget ? x + 12 : null);
        var leap = Assert.Single(m.Monster.Kit!.Moves, a => a.Active == "dash_attack_to_target" && a.Geometry?.Data.Row == row);
        foreach (var other in m.Monster.Kit.Moves.Where(a => a != leap)) m.MovesReady[other.SkillId] = 100;
        Assert.Contains(leap.SkillId, Started(Run(s, 1, 1.1), m.Id));
        m.FreeAt = 100;
        Run(s, 1.1, 7);
        Assert.True(m.Walk.Cell(7).X > 200);
        if (passesTarget)
        {
            Assert.Equal(x + 5, m.Walk.Cell(7).X);
            Assert.Equal(TargetLife, s.MonsterLife(0));
        }
        Assert.True(s.MonsterLife(passesTarget ? 1 : 0) < TargetLife);
    }

    [Theory]
    [InlineData("Hags/TrenchHag", "CGETrenchHagVortex", false)]
    [InlineData("Hags/TrenchHag", "CGETrenchHagVortex", true)]
    [InlineData("VaalMonsters/Zealots/VaalZealotSpearBloodBloodied", "CGEVaalZealotBloodGround", true)]
    public void A_spectre_casts_friendly_damaging_ground_only_with_ground_effects_enabled(string variety, string effect, bool enabled)
    {
        if (!HasSpectres) return;
        var (s, m) = Enter(variety, targetX: 212);
        s.GroundEffectsEnabled = enabled;
        var move = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == effect);
        var starts = Started(Run(s, 1, 1.1), m.Id).ToList();
        Assert.Equal(enabled, starts.Contains(move.SkillId));
        Assert.Equal(enabled, m.MovesReady.ContainsKey(move.SkillId));
        m.FreeAt = 100;
        Run(s, 1.1, 6);
        Assert.Equal(enabled, s.MonsterLife(0) < TargetLife);
        Assert.Empty(s.GroundBuffsOnPlayer);
        int after = s.MonsterLife(0);
        Run(s, 6, 10);
        int expired = s.MonsterLife(0);
        Assert.True(expired <= after);
        Run(s, 10, 12);
        Assert.Equal(expired, s.MonsterLife(0));
    }

    [Fact]
    public void Tar_slows_an_engaged_target_without_inflicting_a_player_hinder_or_damage()
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("CrazedCannibalPicts/PictFemaleStaff", targetX: 214);
        s.GroundEffectsEnabled = true;
        var tar = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == "CGEAzmeriPictStaffSwampGround");
        var bolt = Assert.Single(m.Monster.Kit.Moves, x => x.Effect == "MPSAzmeriPictStaffProj2");
        m.MovesReady[bolt.SkillId] = 30;
        m.HitTarget = 0;
        Assert.Contains(tar.SkillId, Started(Run(s, 1, 1.1), m.Id));
        m.FreeAt = 100;
        Run(s, 1.1, 4);
        Assert.Equal(0.4, s.MonsterMoveSpeed(0, 4), 5);
        Assert.Equal(1, s.MonsterHindered(0, 4));
        Assert.Equal(TargetLife, s.MonsterLife(0));
        Run(s, 4, 12);
        Assert.Equal(1, s.MonsterMoveSpeed(0, 12));
    }

    [Fact]
    public void A_projectile_only_spectre_does_not_shoot_through_a_wall_or_spend_the_cooldown()
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("CrazedCannibalPicts/PictFemaleStaff", wall: true);
        Assert.Null(m.Monster.Attack);
        Assert.NotNull(m.Monster.Ranged);
        Assert.Empty(Started(Run(s, 1, 1.5), m.Id));
        Assert.Empty(m.MovesReady);
        Assert.Equal(TargetLife, s.MonsterLife(0));
    }

    [Fact]
    public void A_spore_thrower_can_cast_a_valid_spell_even_when_its_primary_shot_cannot_play()
    {
        const string id = "MushroomFungus/MushroomFungus";
        if (!HasSpectres || !Varieties.Value.ContainsKey("Metadata/Monsters/" + id)) return;
        var (s, m) = Enter(id);
        var shot = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == "EASFungusMushroomSporeThrowerLightning");
        Assert.Contains(shot.SkillId, Started(Run(s, 1, 1.1), m.Id));
        m.FreeAt = 100;
        Run(s, 1.1, 6);
        Assert.True(s.MonsterLife(0) < TargetLife);
    }

    [Theory]
    [InlineData("Wretches/CoffinWretch1", "cold")]
    [InlineData("BoneCultists/BoneCultist_Zealots/FarudinLocustWarlock", "physical")]
    public void Soulrend_pays_typed_damage_over_time_without_a_melee_hit(string id, string type)
    {
        if (!HasSpectres || !Varieties.Value.ContainsKey("Metadata/Monsters/" + id)) return;
        var (s, m) = Enter(id);
        var started = Assert.Single(Started(Run(s, 1, 1.1), m.Id));
        Assert.Contains(m.Monster.Kit!.Moves, x => x.SkillId == started && x.Dot?.Type == type);
        m.FreeAt = 100;
        Assert.Equal(TargetLife, s.MonsterLife(0));
        Run(s, 1.1, 6);
        Assert.True(s.MonsterLife(0) < TargetLife);
    }

    [Fact]
    public void The_fabrications_curse_aura_leaves_with_the_caster()
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("PitifulFabrications/Canopy/PitifulFabrication02");
        Run(s, 1, 4);
        var aura = m.SpectreAura ?? throw new Xunit.Sdk.XunitException("no spectre aura");
        Assert.Contains(aura.Curse.EffectId, s.MonsterDebuffs(0, 4));
        Assert.Equal(TargetLife, s.MonsterLife(0));
        m.FreeAt = 100;
        m.Walk.Place((179, 200), 4);
        Run(s, 4, 5);
        Assert.Empty(s.MonsterDebuffs(0, 5));
    }

    [Fact]
    public void The_vine_uses_its_slam_shape_without_starting_an_unknown_action()
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("BeehiveBehemoth/FungusBehemothVine");
        m.Walk.Place((217, 200), 1);
        Assert.Empty(Started(Run(s, 1, 8), m.Id));
        Assert.True(s.MonsterLife(0) < TargetLife);
    }

    [Fact]
    public void A_projectile_only_spectre_uses_its_basic_bolt_during_the_secondary_cooldown()
    {
        if (!HasSpectres) return;
        var (s, m) = Enter("CrazedCannibalPicts/PictFemaleStaff");
        var second = Assert.Single(m.Monster.Kit!.Moves, x => x.Effect == "MPSAzmeriPictStaffProj2");
        var first = Assert.Single(m.Monster.Kit.Moves, x => x.Effect == "MPSAzmeriPictStaffProj");
        m.MovesReady[second.SkillId] = 30;
        var actions = Started(Run(s, 1, 3), m.Id).ToArray();
        Assert.Contains(first.SkillId, actions);
        Assert.DoesNotContain(second.SkillId, actions);
        Assert.Equal(30.0, m.MovesReady[second.SkillId]);
    }
}
