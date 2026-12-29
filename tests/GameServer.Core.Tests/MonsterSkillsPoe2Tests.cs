using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Regular monsters with their whole skill set and AI hints (PORTING-POE2.md, wave 96): data/poe2/monster-skills.json
/// entries (excerpts of scripts/re/poe2/monster_skills.py's output), the kits built from them, and the session's AI.</summary>
[Collection(SharedState.Name)]
public partial class MonsterSkillsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    const uint First = 0x1001;
    const string LarvaId = "Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1", ZombieId = "Metadata/Monsters/FungusZombie/FungusZombieMedium",
        WitchId = "Metadata/Monsters/CrazedCannibalPicts/PictFemaleStaff", ImpId = "Metadata/Monsters/Urchins/SlingUrchin1",
        SummonerId = "Metadata/Monsters/SkeletonGolemancer/SkeletonGolemancer", ChildId = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonUnarmedStance2";

    // The generator's entries (build 26744644), trimmed to the fields the server reads.
    const string Json = """
    {"monsters": [
     {"id":"Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeRanged1","name":"Flesh Larva","immobile":true,"mobileState":{"state":"multistage","value":2},"tags":["melee","monster_barely_moves","monster_summons_adds","ranged"],"skills":[
      {"effect":1195,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"role":"move"},
      {"effect":5610,"id":"HuhuGrubLarvaeMortar","active":"monster_mortar","castMs":1300,"levels":[[1,25641,30911]],"animation":"SpellProjectile","cooldownMs":2500,"projectile":{"id":"Metadata/Projectiles/HuhuGrubLarvaeMortar","speed":750,"radius":2,"mortar":1000},"spell":{"be":2.5,"inc":0.0175,"min":0.8,"max":1.2},"role":"move"},
      {"effect":7000,"id":"HuhuGrubRangedStanceChange","active":"empty_action_spell","castMs":470,"levels":[[1,27128,32281]],"animation":"SpellAreaOfEffect","role":"move"}]},
     {"id":"Metadata/Monsters/FungusZombie/FungusZombieMedium","name":"Fungal Zombie","tags":["melee","monster_has_on_death_mechanic"],"skills":[
      {"effect":6952,"id":"FungusZombieCausticOnDeathMedium","active":"monster_cast_ground_effect","castMs":1000,"levels":[[1,27080,32234]],"stats":{"base_skill_effect_duration":4000,"active_skill_area_of_effect_radius_+%_final":-50},"role":"death"},
      {"effect":6954,"id":"FungusZombieExplodeOnDeathMedium","active":"geometry_spell","castMs":1000,"levels":[[1,27082,32236]],"stats":{"active_skill_area_of_effect_radius_+%_final":-40},"spell":{"be":5.5,"inc":0.013,"min":0.8,"max":1.2},"role":"death"},
      {"effect":1195,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"role":"move"}]},
     {"id":"Metadata/Monsters/CrazedCannibalPicts/PictFemaleStaff","name":"Cultist Witch","tags":["caster","monster_barely_moves","ranged"],"skills":[
      {"effect":7659,"id":"MPSAzmeriPictStaffProj","active":"monster_projectile_spell","castMs":1000,"levels":[[1,28315,33904]],"animation":"SpellProjectile","stats":{"monster_projectile_variation":231,"spell_maximum_action_distance_+%":-40},"projectile":{"id":"Metadata/Projectiles/AzmeriPictFemaleStaffProj","speed":650,"radius":2},"spell":{"be":4.0,"inc":0.0175,"min":0.8,"max":1.2},"role":"move"},
      {"effect":7661,"id":"AzmeriPictStaffTeleport","active":"teleport_no_los","castMs":1000,"levels":[[1,28317,33906]],"animation":"Teleport","cooldownMs":6000,"stats":{"teleport_additional_distance_between_self_and_target":10},"role":"move"}]},
     {"id":"Metadata/Monsters/Urchins/SlingUrchin1","name":"Vile Imp","tags":["melee","ranged"],"skills":[
      {"effect":1732,"id":"UrchinSlingProjectile","active":"monster_projectile_weapon","castMs":1000,"levels":[[1,22044,27480]],"animation":"Snipe","stats":{"monster_projectile_variation":1001,"spell_maximum_action_distance_+%":-40},"projectile":{"id":"Metadata/Projectiles/SlingUrchinProjectile","speed":2250,"radius":2},"role":"move"},
      {"effect":1204,"id":"MeleeAtAnimationSpeedComboTEMP","active":"melee","castMs":1000,"levels":[[1,21399,26781,26782,26783,26784,26785,26786]],"animation":"MeleeCombo","role":"move"}]},
     {"id":"Metadata/Monsters/SkeletonGolemancer/SkeletonGolemancer","name":"Dread Servant","tags":["caster","monster_barely_moves","monster_summons_adds","raises_dead"],"skills":[
      {"effect":1851,"id":"SSMBoneGolemancerSkeletons","active":"summon_specific_monsters_on_target","castMs":1000,"levels":[[1,23000,27796]],"animation":"SpellAreaOfEffectChaos","cooldownMs":4500,"summon":{"variety":"Metadata/Monsters/Skeletons/Basic/GraveSkeletonUnarmedStance2","count":3},"role":"move"}]},
     {"id":"Metadata/Monsters/Hags/UrchinHag1","name":"Vile Hag","tags":["caster","melee","monster_barely_moves","monster_summons_adds","raises_dead"],"skills":[
      {"effect":1195,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"role":"move"},
      {"effect":1689,"id":"ReviveUrchin","active":"necromancer_revive_skeleton","castMs":1100,"levels":[[1,21997,27436]],"animation":"Revive","role":"move"},
      {"effect":6936,"id":"UrchinCollectorDelayedBlast","active":"delayed_blast","castMs":2500,"levels":[[1,27064,32218]],"animation":"SpellAreaOfEffect","cooldownMs":5000,"stats":{"ignite_chance_+%":200},"flags":["is_area_damage"],"spell":{"be":10.0,"inc":0.0175,"min":0.8,"max":1.2},"released":{"misc":"HagDelayedBlast","ao":"Metadata/Effects/Spells/monsters_effects/Act1_FOUR/UrchingCollector/UrchinCollector_Blast_02.ao","contactMs":1470,"lengthMs":2670,"artRadius":300},"role":"move"},
      {"effect":6965,"id":"HagRaiseDeadAoE","active":"execute_corpse_geal","castMs":1670,"levels":[[1,27093,32246]],"animation":"SpellBuff","cooldownMs":5000,"stats":{"spell_maximum_action_distance_+%":-60},"role":"move"}]}
    ]}
    """;

    static readonly Poe2MonsterSkills Table = Poe2MonsterSkills.Parse(Json);
    static readonly Poe2Monsters.LevelStats Level10 = new(10, 100, 10, 10, 10, 10, 10);

    static Poe2Monster Monster(string id, int x, int y = 200, int maxAttack = 4, int speed = 10, Poe2Monsters.RangedSkill? ranged = null,
        int attackEffect = 1195, int[][]? attackLevels = null, bool dormant = false)
    {
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: maxAttack,
            MovementSpeed: speed, MaxAgroRange: 60, AttackEffect: attackEffect, AttackLevels: attackLevels ?? [[1, 21391, 26777]], Ranged: ranged);
        var attack = Poe2Monsters.AttackOf(variety, Level10);
        var shot = Poe2Monsters.RangedOf(variety, Level10);
        var m = new Poe2Monster(id, 260, 10, new MonsterObjectPoe2(x, y, 100, MonsterObjectPoe2.BaseComponents), variety, Level10, attack, shot)
        {
            Dormant = dormant,
        };
        return m with { Kit = Poe2MonsterSkills.Build(Table.Find(id), m) };
    }

    static InstanceSessionPoe2 InWorld(bool kits, params Poe2Monster[] monsters)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: monsters, random: new Random(1)) { MonsterSkillsEnabled = kits };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // Everything the session sends from 0 to `until`, tick by tick.
    static List<(double At, byte[] Message)> Run(InstanceSessionPoe2 session, double until, double from = 0)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t <= until + 1e-9; t += 0.05) sent.AddRange(session.Tick(t).Select(m => (t, m)));
        return sent;
    }

    static bool IsWalk(byte[] m, uint id) =>
        m.Length >= 6 && m.AsSpan(0, 6).SequenceEqual(InstanceMovementPoe2.DirectionMoveEcho(id, 0, 0, 0, 0).AsSpan(0, 6));

    static bool IsAction(byte[] m, uint id, uint skill)
    {
        // 0x1c8: the object id after the opcode, then the variable-length positions; the skill id (u32), the action's own
        // sequence (u16) and a 0 byte end it.
        var probe = InstanceSkillsPoe2.ActionStarted(id, 0, 0, 0, 0, skill, 0);
        byte[] skillId = [(byte)(skill >> 24), (byte)(skill >> 16), (byte)(skill >> 8), (byte)skill];
        return m.AsSpan(0, 6).SequenceEqual(probe.AsSpan(0, 6)) && m.Length >= 17 && m.AsSpan(m.Length - 7, 4).SequenceEqual(skillId);
    }

    // The channel of an ordinary monster (the Magi's record: 0.8 s, every 8.5 s) is ended once and the end names that action, though the monster
    // swings again in the very same tick. Off, none is.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_monster_ends_its_channel(bool on)
    {
        var table = Poe2MonsterSkills.Parse("""
            {"monsters":[{"id":"Channeller","name":"Channeller","tags":["caster","ranged"],"skills":[
             {"effect":8527,"id":"GSMundaneMagiChannelMortar","active":"geometry_spell_channelled","castMs":800,"levels":[[1,36260,44400]],"animation":"ChannelUnleash","cooldownMs":8500,"flags":["base_deal_no_damage"],"role":"move"}]}]}
            """);
        var bare = Monster("Channeller", 210);
        var session = InWorld(true, bare with { Kit = Poe2MonsterSkills.Build(table.Find("Channeller"), bare) });
        InstanceSessionPoe2.MonsterChannelEnds = on;
        try
        {
            var sent = Run(session, 6);
            var starts = sent.Where(m => m.Message[0] == 0x01 && m.Message[1] == 0xc8).ToList();
            var ends = sent.Where(m => m.Message[0] == 0x01 && m.Message[1] == 0xcc).ToList();
            Assert.NotEmpty(starts);
            if (!on) { Assert.Empty(ends); return; }
            var end = Assert.Single(ends);
            var start = Assert.Single(starts, x => InstanceSkillsPoe2.FinishChannel(First, SequenceOf(x.Message)).AsSpan().SequenceEqual(end.Message));
            Assert.InRange(end.At - start.At, 0.79, 0.86);
            Assert.Contains(starts, x => x.At > start.At && x.At <= end.At + 1e-9);
        }
        finally { InstanceSessionPoe2.MonsterChannelEnds = true; }
    }

    // By hand, of a weapon's 100: -9000 is 10 % of it, -6500 35 %, +20000 300 %.
    [Theory]
    [InlineData(0, true, 100)]
    [InlineData(-9000, true, 10)]
    [InlineData(-6500, true, 35)]
    [InlineData(20000, true, 300)]
    [InlineData(-9000, false, 100)]
    [InlineData(20000, true, 300, "move")]        // the kit's own move of the same skill (the Burdened Wretch's): not twice
    [InlineData(-9000, true, 10, "move")]
    public void The_everyday_attack_takes_its_own_skills_multiplier_once(int multiplier, bool on, int dealt, string role = "other")
    {
        bool was = Poe2MonsterSkills.SwingMultipliers;
        Poe2MonsterSkills.SwingMultipliers = on;
        try
        {
            var table = Poe2MonsterSkills.Parse("""
                {"monsters":[{"id":"Swinger","name":"Swinger","tags":["melee"],"skills":[
                 {"effect":1195,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"multiplier":MULTIPLIER,"role":"ROLE"}]}]}
                """.Replace("MULTIPLIER", multiplier.ToString()).Replace("ROLE", role));
            var m = Monster(ImpId, 203) with { VarietyId = "Swinger" };
            m = m with { Attack = m.Attack! with { MinimumDamage = 100, MaximumDamage = 100 } };
            m = m with { Kit = Poe2MonsterSkills.Build(table.Find("Swinger"), m) };
            var session = InWorld(true, m);
            int before = session.PlayerLife;
            for (double t = 0; t < 3 && session.PlayerLife == before; t += 0.05) session.Tick(t);
            Assert.Equal(dealt, before - session.PlayerLife);
            Assert.Equal(100, m.Attack!.MaximumDamage);      // what bosses' and kit moves scale from stays plain
        }
        finally { Poe2MonsterSkills.SwingMultipliers = was; }
    }

    // Recorded on the official server, 28 Dec 2026, 1.0.1: 30 of 30 howls of the two wolves (24 at another, as here).
    [Theory]
    [InlineData("WerewolfPackHowlEAS", true, 0x880)]
    [InlineData("WerewolfProwlerHowlEAS", true, 0x880)]
    [InlineData("WerewolfProwlerHowlEAS", false, 0x408)]
    // None of 27,428 orders there says "at once" (0x400); every other move used on the spot is 0x80 at its target, a taunt and an enrage 0x80 at itself.
    [InlineData("SomeOtherShout", true, 0x80)]
    [InlineData("SomeOtherShout", false, 0x408)]
    [InlineData("EASInfectedMercArenaTaunt", true, 0x80, true)]
    [InlineData("BrambleHulkAllyEnrage", true, 0x80, true)]
    public void A_move_used_on_the_spot_is_ordered_as_recorded(string effect, bool on, int flags, bool atItself = false)
    {
        bool was = InstanceSessionPoe2.HowlsAsRecorded, others = InstanceSessionPoe2.OrdersAsRecorded;
        InstanceSessionPoe2.HowlsAsRecorded = InstanceSessionPoe2.OrdersAsRecorded = on;
        try
        {
            var move = new MonsterMove(effect, 0x109, MonsterMoveKind.Action, 12, 2, 0.6, 0, 60, 0, (0, 0), true);
            var s = InWorld(true, Monster(ZombieId, 230) with { Kit = new MonsterKit(ZombieId, false, null, false, false, 0, [move], [], [], null, null) });
            s.ChaseByOrder = true;
            var sent = Run(s, 4);
            int at = sent.FindIndex(m => IsAction(m.Message, s.MonsterId(0), 0x109));
            Assert.True(at >= 0, "it never howled");
            byte[] order = sent[at].Message;
            Assert.Equal(flags, order[13] << 8 | order[14]);
            uint named = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(order.AsSpan(15));
            Assert.Equal(on, named == (atItself ? s.MonsterId(0) : s.PlayerId));
            Assert.Equal(on ? 0xff : 0, order[^1]);
            Assert.Equal(on, at + 1 < sent.Count && sent[at + 1].Message is [0x01, 0xca, ..] && sent[at + 1].At == sent[at].At);
        }
        finally { (InstanceSessionPoe2.HowlsAsRecorded, InstanceSessionPoe2.OrdersAsRecorded) = (was, others); }
    }

    [Fact]
    public void A_long_reach_does_not_leave_a_dashing_monster_outside_its_own_impact()
    {
        var body = Monster(ZombieId, 230, maxAttack: 21);
        var move = new MonsterMove("Charge", 0x102, MonsterMoveKind.Dash, 0, 1, 0.6, 10, 40, 8, (20, 20), false)
            { Basic = true };
        var kit = new MonsterKit(ZombieId, false, null, false, false, 0, [move], [], [], null, null);
        var s = InWorld(true, body with { Kit = kit });
        Run(s, 0.95);
        Assert.InRange(s.MonsterCell(0, 0.95).X, 201, 208);
        Assert.True(s.PlayerLife < 5000);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(12, true)]
    [InlineData(4, false)]
    public void Area_origin_decides_whether_a_monster_must_approach_before_casting(int origin, bool mustApproach)
    {
        var body = Monster(ZombieId, 230);
        var geometry = new GeometrySkill("Burst", new(1, 1, origin, 13, 13, 0, 7, 0, 0, false, false, false), 1, 0);
        var move = new MonsterMove("Burst", 0x102, MonsterMoveKind.Area, 0, 1, 0.6, 0, 30, 7, (20, 20), true)
            { Basic = true, Geometry = geometry, ActorScale = 1 };
        var kit = new MonsterKit(ZombieId, false, null, false, false, 0, [move], [], [], null, null);
        var s = InWorld(true, body with { Kit = kit });
        Run(s, 6);
        Assert.Equal(mustApproach, s.MonsterCell(0, 6).X < 230);
        Assert.True(s.PlayerLife < 5000);
    }

    [Fact]
    public void The_larva_kit_is_immobile_with_its_mortar_and_the_records_number_every_skill()
    {
        var kit = Monster(LarvaId, 225).Kit!;

        Assert.True(kit.Immobile);
        Assert.Equal(new Poe2MonsterSkills.MobileStateData("multistage", 2), kit.MobileState);
        Assert.Equal([0x102u, 0x103u, 0x104u], kit.Records.Select(r => r.Id));
        Assert.Equal(0x102u, kit.MeleeSkillId);
        var mortar = Assert.Single(kit.Moves, m => m.Kind == MonsterMoveKind.Mortar);
        Assert.Equal((0x103u, 2.5, 1.3), (mortar.SkillId, mortar.CooldownSeconds, mortar.ActionSeconds));
        Assert.DoesNotContain(kit.Moves, m => m.Effect == "HuhuGrubRangedStanceChange");   // a stance change is not a move
        Assert.True(Assert.Single(kit.Moves, m => m.Kind == MonsterMoveKind.Melee).Generic);
        Assert.False(kit.KeepsDistance && !kit.BarelyMoves);
    }

    // GladiatorHorn__ (Act 3's packs) and the campaign's Rust King name one GrantedEffects row twice.
    [Fact]
    public void A_variety_that_names_one_skill_twice_has_a_kit_with_a_record_for_each()
    {
        var entry = Table.Find(LarvaId)!;
        var twice = entry with { Skills = [.. entry.Skills, entry.Skills[0]] };

        var kit = Poe2MonsterSkills.Build(twice, Monster(LarvaId, 225));

        Assert.Equal([0x102u, 0x103u, 0x104u, 0x105u], kit!.Records.Select(r => r.Id));
    }

    [Fact]
    public void A_monster_spell_hits_for_poe2db_numbers()
    {
        // poe2db, Flesh Larva (HuhuGrubLarvaeRanged1, level 55): HuhuGrubLarvaeMortar deals 126.9 to 190.4.
        Assert.Equal((127, 190), Poe2MonsterSkills.SpellHit(new(2.5, 0.0175, 0.8, 1.2), 0, 55, scale: 1));
        // The damage scale and the rarity's share apply on top.
        Assert.Equal((63, 95), Poe2MonsterSkills.SpellHit(new(2.5, 0.0175, 0.8, 1.2), 0, 55, scale: 0.5));
    }

    [Fact]
    public void The_imp_keeps_its_sling_as_the_first_record_and_its_melee_moves_with_its_place()
    {
        var sling = new Poe2Monsters.RangedSkill(1732, [[1, 22044, 27480]], "Metadata/Projectiles/SlingUrchinProjectile", 2250, 2, -40);
        var kit = Monster(ImpId, 230, ranged: sling, attackEffect: 1204, attackLevels: [[1, 21399, 26781, 26782, 26783, 26784, 26785, 26786]]).Kit!;

        Assert.Equal((0x103u, 0x102u), (kit.MeleeSkillId, kit.RangedSkillId));
        Assert.Equal(5, kit.Records.Single(r => r.Id == 0x103).AdditionalStatSetRows!.Count);
        Assert.NotNull(kit.Records.Single(r => r.Id == 0x102).Stats);    // the projectile carries its numbers as before
        var throwMove = Assert.Single(kit.Moves, m => m.Kind == MonsterMoveKind.Projectile);
        Assert.Equal(30, throwMove.MaxCells);                              // 50 × (1 − 40 %), as wave 45
        Assert.True(throwMove.Basic);
    }

    [Fact]
    public void An_immobile_larva_never_walks_and_mortars_the_player_from_its_burrow()
    {
        var session = InWorld(true, Monster(LarvaId, 225));

        var sent = Run(session, 8);

        Assert.DoesNotContain(sent, s => IsWalk(s.Message, First));
        var mortars = sent.Where(s => IsAction(s.Message, First, 0x103)).ToList();
        Assert.InRange(mortars.Count, 2, 4);                                // 2.5 s cooldown over 8 s
        for (int k = 1; k < mortars.Count; k++) Assert.True(mortars[k].At - mortars[k - 1].At >= 2.5 - 1e-9);
        Assert.True(session.PlayerLife < 5000);                             // the shells landed on a player standing still
        Assert.Equal((225, 200), session.MonsterCell(0, 8));
    }

    [Fact]
    public void Without_the_switch_the_same_larva_chases_as_before()
    {
        var session = InWorld(false, Monster(LarvaId, 225));

        var sent = Run(session, 2);

        Assert.Contains(sent, s => IsAction(s.Message, First, ActorSkillsPoe2.FirstSkillId));
        Assert.DoesNotContain(sent, s => IsAction(s.Message, First, 0x103));
    }

    [Fact]
    public void A_fungal_zombie_explodes_round_its_corpse()
    {
        var session = InWorld(true, Monster(ZombieId, 202));
        var kit = session.KitMoves(0);
        Assert.Single(kit);                                                // its melee only; the two death skills are not moves

        session.DamageMonsterQuietly(0, 1000, 0.1).ToList();
        int before = session.PlayerLife;
        var sent = Run(session, 1, from: 0.15);

        Assert.True(session.PlayerLife < before);
        var hit = InstanceSkillsPoe2.ActionHit(First, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.MonsterShotHitFlags, 0, sequence: null);
        Assert.Contains(sent, s => s.Message.AsSpan(0, 6).SequenceEqual(hit.AsSpan(0, 6)));
        int after = session.PlayerLife;
        Run(session, 3, from: 1.05);
        Assert.Equal(after, session.PlayerLife);                           // once
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_kit_melee_misses_a_player_who_got_behind_the_monster_before_its_sweep(bool behind)
    {
        if (!Poe2AnimationClips.Enabled) return;
        // The Fungal Zombie's attack_01 (animation-clips.json, build 27491293: 142 degrees round 27 off the facing) as the
        // imp's melee, so that its kit's own melee is timed by a sweep.
        var clips = Poe2AnimationClips.Parse("""
            {"build":"27491293","animations":{"Melee":[1,false],"MeleeCombo":[2,false]},
             "rigs":{"z.ao":{"amd":"x","clips":{"attack_01":{"length":1366,"patterns":[{"shape":"Cone","direction":"Left","rotation":-0.47123900055885315,
              "angle":2.478369951248169,"length":127.16799926757812,"width":0.0,"xScale":1.0,"offset":[0.0,0.0],"localOffset":[0.0,0.0],
              "keys":[[0.513966977596283,0.0],[0.6145250201225281,1.0]]}]}}}},
             "varieties":{"Metadata/Monsters/Urchins/SlingUrchin1":{"aos":["z.ao"],"skills":{"1204":"MeleeCombo"},"slowToIdle":false,"usesAnimationLength":true,
                "acts":{"MeleeCombo":{"pool":[{"clip":"attack_01"}]},"Melee":{"pool":[{"clip":"attack_01"}]}}}}}
            """);
        int kitSwings = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
                monsters: [Monster(ImpId, 204)], random: new Random(seed)) { MonsterSkillsEnabled = true, AnimationClips = clips };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            if (!Run(session, 0.1).Any(s => IsAction(s.Message, First, session.KitMoves(0).First(m => m.Kind == MonsterMoveKind.Melee).SkillId))) continue;
            kitSwings++;
            if (behind) session.Walk.Place(208, 200, 0.1);
            var sent = Run(session, 1.3, from: 0.15);
            Assert.Equal(!behind, sent.Any(s => s.Message[0] == 0x01 && s.Message[1] == 0xcd));
        }
        Assert.True(kitSwings > 0);
    }

    [Theory]
    [InlineData(true, false)]                                              // behind it in the first sweep, in front in the second
    [InlineData(false, false)]                                             // in front of it all the time
    [InlineData(true, true)]
    [InlineData(false, true)]                                              // the sweeps name their stat sets: a combo, and both strike
    public void Each_sweep_of_a_kit_melee_can_strike_and_one_of_them_does_or_every_one_of_a_combo(bool behindAtFirst, bool combo)
    {
        if (!Poe2AnimationClips.Enabled) return;
        // The Blood Carrier's attack_02 (animation-clips.json, build 27491293: half a circle Left at 0.345-0.469 s, then
        // Right at 0.882-0.992 s) as the imp's melee.
        var clips = Poe2AnimationClips.Parse("""
            {"build":"27491293","animations":{"Melee":[1,false],"MeleeCombo":[2,false]},
             "strikeShares":{"MeleeAtAnimationSpeedComboTEMP":{"effect":1204,"shares":[10000,8000,7000,6000,5000,4000]}},
             "rigs":{"c.ao":{"amd":"x","clips":{"attack_02":{"length":1633,"patterns":[
              {"shape":"Circle","direction":"Left","rotation":0.0,"angle":3.1415927410125732,"length":102.8270034790039,"width":0.0,"xScale":0.8500000238418579,
               "offset":[0.0,0.0],"localOffset":[-4.0,0.0],"keys":[[0.2110091745853424,0.0],[0.2874617874622345,1.0]],"set":FIRST},
              {"shape":"Circle","direction":"Right","rotation":0.0,"angle":3.1415927410125732,"length":102.8270034790039,"width":0.0,"xScale":0.8500000238418579,
               "offset":[0.0,0.0],"localOffset":[-4.0,0.0],"keys":[[0.5403899550437927,0.0],[0.6072423458099365,1.0]],"set":SECOND}]}}}},
             "varieties":{"Metadata/Monsters/Urchins/SlingUrchin1":{"aos":["c.ao"],"skills":{"1204":"MeleeCombo"},"slowToIdle":false,"usesAnimationLength":true,
                "acts":{"MeleeCombo":{"pool":[{"clip":"attack_02"}]},"Melee":{"pool":[{"clip":"attack_02"}]}}}}}
            """.Replace("FIRST", combo ? "3" : "null").Replace("SECOND", combo ? "3" : "null"), sweepHits: true);
        int kitSwings = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
                monsters: [Monster(ImpId, 204)], random: new Random(seed)) { MonsterSkillsEnabled = true, AnimationClips = clips };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            if (!Run(session, 0.1).Any(s => IsAction(s.Message, First, session.KitMoves(0).First(m => m.Kind == MonsterMoveKind.Melee).SkillId))) continue;
            kitSwings++;
            if (behindAtFirst) session.Walk.Place(208, 200, 0.1);
            var sent = Run(session, 0.65, from: 0.15);
            session.Walk.Place(200, 200, 0.66);
            sent.AddRange(Run(session, 1.55, from: 0.7));
            var hits = sent.Where(s => s.Message[0] == 0x01 && s.Message[1] == 0xcd).ToList();
            Assert.Equal(combo && !behindAtFirst ? 2 : 1, hits.Count);
            var hit = hits[0];
            if (hits.Count == 2) Assert.InRange(hits[1].At, 0.8, 1.05);
            if (behindAtFirst) Assert.InRange(hit.At, 0.8, 1.05);
            else Assert.InRange(hit.At, 0.25, 0.55);
        }
        Assert.True(kitSwings > 0);
    }

    [Fact]
    public void The_cultist_witch_teleports_away_from_a_player_who_comes_near()
    {
        var session = InWorld(true, Monster(WitchId, 208, speed: 9));

        var sent = Run(session, 8);

        var teleport = InstanceMovementPoe2.Teleport(First, 0, 0);
        var blink = sent.FirstOrDefault(s => s.Message.AsSpan(0, 6).SequenceEqual(teleport.AsSpan(0, 6)));
        Assert.NotNull(blink.Message);
        Assert.True(Distance(session.MonsterCell(0, blink.At), (200, 200)) >= 25);
        Assert.Contains(sent, s => IsAction(s.Message, First, 0x102));       // and casts its bolt
    }

    [Fact]
    public void A_summoner_wakes_its_children_kept_back()
    {
        var summoner = Monster(SummonerId, 220);
        var child = Monster(ChildId, 220, dormant: true);
        var session = InWorld(true, summoner, child);
        Assert.True(session.IsDormant(1));

        var sent = Run(session, 6);

        Assert.Contains(sent, s => IsAction(s.Message, First, 0x102));
        Assert.False(session.IsDormant(1));
        Assert.Contains(sent, s => s.Message[0] == 0x02 && s.Message[1] == 0xf7);    // the child created
    }

    [Fact]
    public void Resurrect_at_checkpoint_gives_a_summoner_its_children_back()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 60, Skills: WarriorSkills),
            monsters: [Monster(SummonerId, 220), Monster(ChildId, 220, dormant: true), Monster(ChildId, 220, dormant: true)],
            random: new Random(1)) { MonsterSkillsEnabled = true };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double now = 0;
        void Until(Func<bool> done) { for (; !done() && now < 120; now += 0.05) session.Tick(now); Assert.True(done()); }
        Until(() => !session.IsDormant(1) && !session.IsDormant(2));
        session.KillMonster(0, now);                                        // the summoner and one it raised; the other lives
        session.KillMonster(1, now);
        Until(() => session.PlayerLife == 0);

        var sent = session.Handle(Convert.FromHexString("006C0000"), now += 3).ToList();

        Assert.Equal([100, 0, 0], Enumerable.Range(0, 3).Select(session.MonsterLife));
        Assert.True(session.IsDormant(1) && session.IsDormant(2));
        foreach (int i in new[] { 1, 2 })
            Assert.Contains(sent, m => m.AsSpan().SequenceEqual(InstanceProtocolPoe2.RemoveObject(session.MonsterId(i))));
        Until(() => !session.IsDormant(1) && !session.IsDormant(2));        // raised again, at full life
        Assert.Equal([100, 100], new[] { 1, 2 }.Select(session.MonsterLife));
    }

    [Fact]
    public void A_ranged_monster_steps_back_from_a_player_in_its_face()
    {
        // The witch without its bolt or teleport: a ranged caster that does not barely move, with a shot on cooldown.
        var entry = Table.Find(WitchId)! with { Tags = ["caster", "ranged"] };
        var bolt = entry.Skills[0] with { CooldownMs = 60_000 };
        var only = entry with { Skills = [bolt] };
        var m = Monster(WitchId, 208, speed: 20);              // out of its melee reach (4 + 2), inside 35 % of its range
        m = m with { Kit = Poe2MonsterSkills.Build(only, m) };
        var session = InWorld(true, m);

        // (As before the recording, where no shooter ever did: ChaseShotsPoe2Tests.)
        InstanceSessionPoe2.StandsItsGround = false;
        try { Run(session, 3); }
        finally { InstanceSessionPoe2.StandsItsGround = true; }

        Assert.True(Distance(session.MonsterCell(0, 3), (200, 200)) > 12);
    }

    // Live 2026-12-09: the Hungering Stalker's taunt (cooldown 3 s, a 3.1 s clip) was ready again whenever the Stalker
    // was free, and a ready cooldown move goes first: it taunted without end and never swung.
    [Fact]
    public void A_move_that_outlasts_its_cooldown_leaves_the_monster_time_to_attack()
    {
        const string stalker = "Metadata/Monsters/Stalker/Stalker";
        var table = Poe2MonsterSkills.Parse("""
        {"monsters": [{"id":"Metadata/Monsters/Stalker/Stalker","name":"Hungering Stalker","tags":["melee"],"skills":[
          {"effect":1195,"id":"MeleeAtAnimationSpeed","active":"melee","castMs":1000,"levels":[[1,21391,26777]],"role":"move"},
          {"effect":7049,"id":"TauntStalker","active":"execute_geal","castMs":3100,"levels":[[1,27178,32331]],"cooldownMs":3000,"role":"move"}]}]}
        """);
        var m = Monster(ImpId, 204) with { VarietyId = stalker };
        m = m with { Kit = Poe2MonsterSkills.Build(table.Find(stalker), m) };
        var taunt = m.Kit!.Moves.Single(x => x.Effect == "TauntStalker");
        var session = InWorld(true, m);
        var actions = Run(session, 14).Where(x => BinaryPrimitives.ReadUInt16BigEndian(x.Message) == InstanceSkillsPoe2.ActionStartedId)
            .Select(x => (x.At, Skill: BinaryPrimitives.ReadUInt32BigEndian(x.Message.AsSpan(x.Message.Length - 7)))).ToList();
        var taunts = actions.Where(a => a.Skill == taunt.SkillId).Select(a => a.At).ToList();
        Assert.True(taunts.Count >= 2);
        // 3.1 s of taunt, then its 3 s cooldown: the swings fall in between.
        Assert.All(taunts.Zip(taunts.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 6.1 - 1e-6));
        Assert.Contains(actions, a => a.Skill != taunt.SkillId && a.At > taunts[0] && a.At < taunts[1]);
        Assert.True(session.PlayerLife < 5000);
    }

    [Fact]
    public void Every_generated_entry_builds_a_kit()
    {
        if (!PresetWorldPoe2.Ready) return;            // data/ is not in the repository
        var table = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json"));
        Assert.True(table.Count > 100);
        Assert.True(table.Find(LarvaId)!.Immobile);
        foreach (var id in new[] { LarvaId, ZombieId, WitchId, ImpId, SummonerId })
            Assert.NotNull(Poe2MonsterSkills.Build(table.Find(id), Monster(id, 220)));
    }

    const string HagId = "Metadata/Monsters/Hags/UrchinHag1";

    [Fact]
    public void The_hags_delayed_blast_lands_at_its_effects_contact_not_at_the_casts()
    {
        var blast = Assert.Single(Monster(HagId, 220).Kit!.Moves, m => m.Effect == "UrchinCollectorDelayedBlast");
        Assert.Equal(0x104u, blast.SkillId);                                // the 0x1c8 skill the live log shows
        Assert.Equal(MonsterMoveKind.Area, blast.Kind);
        Assert.Equal(("HagDelayedBlast", 1470, 2670), (blast.Released!.Misc, blast.Released.ContactMs, blast.Released.LengthMs));
        Assert.Equal(1.47, blast.LandsAfterSeconds, 6);
        Assert.Equal(300 / InstanceSessionPoe2.UnitsPerCell, blast.RadiusCells, 6);   // the art's radius, 27.6 cells

        var session = InWorld(true, Monster(HagId, 220));
        var sent = Run(session, 9);

        var cast = sent.First(s => IsAction(s.Message, First, 0x104));
        // The blast's effect object (0x2f7) at the release, its hit (0x1cd from the hag) 1.47 s after it, the object
        // removed (0x2fa) when its 2.67 s clip ends.
        var created = sent.First(s => s.At >= cast.At && s.Message[0] == 0x02 && s.Message[1] == 0xf7);
        var hit = InstanceSkillsPoe2.ActionHit(First, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.MonsterShotHitFlags, 0, sequence: null);
        var landed = sent.First(s => s.At > cast.At && s.Message.AsSpan(0, 6).SequenceEqual(hit.AsSpan(0, 6)));
        Assert.InRange(landed.At - created.At, 1.47 - 0.05 - 1e-9, 1.47 + 0.05 + 1e-9);   // both on 50 ms ticks
        Assert.True(landed.At - cast.At >= 1.47);
        Assert.DoesNotContain(sent, s => s.At > cast.At && s.At < created.At + 1.4 && s.Message.AsSpan(0, 6).SequenceEqual(hit.AsSpan(0, 6)));
        var removed = InstanceProtocolPoe2.RemoveObject(0);
        Assert.Contains(sent, s => s.At >= created.At + 2.67 - 0.05 - 1e-9 && s.At <= created.At + 2.67 + 0.05 + 1e-9
            && s.Message.AsSpan(0, 2).SequenceEqual(removed.AsSpan(0, 2)));
    }

    [Fact]
    public void The_generated_hag_carries_its_released_effect()
    {
        if (!PresetWorldPoe2.Ready) return;            // data/ is not in the repository
        var blast = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")).Find(HagId)!.Skills.Single(s => s.Id == "UrchinCollectorDelayedBlast");
        Assert.Equal(new Poe2MonsterSkills.ReleasedData("HagDelayedBlast",
            "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/UrchingCollector/UrchinCollector_Blast_02.ao", 1470, 2670, 300), blast.Released);
    }

    // The action sequence a 0x1c8 carries (its last three bytes: u16 sequence, u8 0).
    static ushort SequenceOf(byte[] action) => (ushort)(action[^3] << 8 | action[^2]);

    // Whether m is the 0x1cd from `attacker` on the player whose header, flags, kind, sequence and detach index are the
    // given ones (the angle and the build-up bytes after them differ per hit).
    static bool IsProjectileHit(byte[] m, uint attacker, ushort? sequence, byte index)
    {
        var probe = InstanceSkillsPoe2.ActionHit(attacker, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.MonsterShotHitFlags, 0,
            sequence, index);
        if (sequence is { } named) probe = HitPlacesPoe2.Placed(probe, named, attacker, index);     // played with its projectile
        int head = probe.Length - 7;    // up to the target (compact), before u16 0, the angle and the four build-up bytes
        return m.Length == probe.Length && m.AsSpan(0, head).SequenceEqual(probe.AsSpan(0, head));
    }

    [Fact]
    public void The_larva_mortar_flies_at_its_shells_speed()
    {
        var mortar = Assert.Single(Monster(LarvaId, 225).Kit!.Moves, m => m.Kind == MonsterMoveKind.Mortar);
        // MonsterMortar 1000 (the skill's skill_behaviour_variation) → Projectiles HuhuGrubLarvaeMortar, 750 units/s.
        Assert.Equal("Metadata/Projectiles/HuhuGrubLarvaeMortar", mortar.Shot!.Id);
        Assert.Equal(750 / InstanceSessionPoe2.UnitsPerCell, mortar.Shot.CellsPerSecond, 6);
    }

    [Fact]
    public void A_larva_shell_lands_naming_its_mortars_detached_clone()
    {
        var session = InWorld(true, Monster(LarvaId, 225));

        var sent = Run(session, 6);

        var cast = sent.First(s => IsAction(s.Message, First, 0x103));
        ushort sequence = SequenceOf(cast.Message);
        Assert.NotEqual(InstanceSessionPoe2.NoActionSequence, sequence);
        // The landing's 0x1cd: kind 0x31, the mortar's own sequence, the first detached clone (index 2), which owns the
        // client's shell.
        Assert.Contains(sent, s => s.At > cast.At && IsProjectileHit(s.Message, First, sequence, InstanceSkillsPoe2.FirstDetachedClone));
        Assert.DoesNotContain(sent, s => IsProjectileHit(s.Message, First, null, 0));
    }

    [Fact]
    public void Without_the_binding_a_shell_lands_as_a_plain_hit()
    {
        var session = InWorld(true, Monster(LarvaId, 225));
        session.ProjectileHitAction = false;

        var sent = Run(session, 6);

        Assert.Contains(sent, s => IsProjectileHit(s.Message, First, null, 0));
    }

    [Fact]
    public void An_imps_sling_stone_names_the_throw_that_fired_it()
    {
        var sling = new Poe2Monsters.RangedSkill(1732, [[1, 22044, 27480]], "Metadata/Projectiles/SlingUrchinProjectile", 2250, 2, -40);
        var session = InWorld(true, Monster(ImpId, 220, ranged: sling, attackEffect: 1204, attackLevels: [[1, 21399, 26781, 26782, 26783, 26784, 26785, 26786]]));

        var sent = Run(session, 4);

        var throws = sent.Where(s => IsAction(s.Message, First, 0x102)).ToList();
        Assert.NotEmpty(throws);
        var hits = sent.Where(s => s.Message.Length > 2 && s.Message[0] == 0x01 && s.Message[1] == 0xcd).ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.Contains(throws, t => t.At < h.At
            && IsProjectileHit(h.Message, First, SequenceOf(t.Message), InstanceSkillsPoe2.FirstDetachedClone)));
    }

    static double Distance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // The Porcupine Crab: its attack is an empty action, whose spikes are another skill's projectiles.
    const string CrabId = "Metadata/Monsters/QuillCrab/QuillCrab", CrabJson = """
    {"monsters": [{"id":"Metadata/Monsters/QuillCrab/QuillCrab","name":"Porcupine Crab","tags":["ranged"],"skills":[
      {"effect":2130,"id":"QuillCrabSpikeBurstEmptyAction","active":"empty_action_attack","castMs":1666,"levels":[[1,34906,43029]],"animation":"Snipe","role":"move","parts":["QuillCrabSpikeBurst"]},
      {"effect":2131,"id":"QuillCrabSpikeBurst","active":"monster_projectile_weapon","castMs":1000,"levels":[[1,34907,43030]],"multiplier":-3000,"skillId":1000,"role":"part","projectile":{"id":"Metadata/Projectiles/Spike","speed":1500,"radius":2,"useTarget":false}}]}]}
    """;

    static bool IsTriggered(byte[] m, uint skillId, out ushort sequence)
    {
        sequence = 0;
        if (m.Length < 19 || !m.AsSpan(0, 6).SequenceEqual(InstanceSkillsPoe2.TriggeredAction(First, skillId, 0, 0, 0).AsSpan(0, 6))
            || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(13)) != skillId) return false;
        sequence = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(17));
        return true;
    }

    [Fact]
    public void An_empty_actions_projectile_is_started_as_an_action_of_its_own_and_its_hit_names_it()
    {
        var monster = Monster(CrabId, 220, maxAttack: 40, speed: 0, attackEffect: 0, attackLevels: [],
            ranged: new Poe2Monsters.RangedSkill(2131, [[1, 34907, 43030]], "Metadata/Projectiles/QuillCrabSpike", 1750, 1, 0));
        var kit = Poe2MonsterSkills.Build(Poe2MonsterSkills.Parse(CrabJson).Find(CrabId), monster)!;
        var move = Assert.Single(kit.Moves);
        Assert.Equal((MonsterMoveKind.Projectile, 0x102u, (uint?)0x103u), (move.Kind, move.SkillId, move.TriggeredSkillId));

        var sent = Run(InWorld(true, monster with { Kit = kit }), 6);

        double attack = sent.First(m => IsAction(m.Message, First, 0x102)).At;
        var spikes = sent.Where(m => IsTriggered(m.Message, 0x103, out _)).ToList();
        Assert.NotEmpty(spikes);
        Assert.True(spikes[0].At > attack);
        var hits = sent.Where(s => s.Message.Length > 2 && s.Message[0] == 0x01 && s.Message[1] == 0xcd).ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.Contains(spikes, t => IsTriggered(t.Message, 0x103, out ushort sequence) && t.At <= h.At
            && IsProjectileHit(h.Message, First, sequence, InstanceSkillsPoe2.FirstDetachedClone)));
    }

    // Without a height the client starts a triggered projectile 138 units up; the clip's contact is 30 units up.
    [Theory]
    [InlineData(true, 100, 4)]
    [InlineData(true, 200, 4)]      // the client scales it itself (use_scaled_contact_offset)
    [InlineData(false, 200, 8)]
    public void The_triggered_projectile_is_told_the_height_of_the_clips_contact(bool scales, int size, int height)
    {
        const string Ao = "Metadata/Monsters/QuillCrab/QuillCrab.ao";
        var clips = Poe2AnimationClips.Parse("""
        {"animations":{"Snipe":{"row":63,"second":false}},
         "rigs":{"AO":{"amd":"rig.amd","clips":{"attack_02":{"length":1666,"events":{"contact":[968,1043]},"contactAt":[[0,-18.6],[0,-10]],"contactUp":[30,30]}}}},
         "varieties":{"CRAB":{"aos":["AO"],"usesAnimationLength":true,"acts":{"Snipe":{"pool":[{"clip":"attack_02"}]}}}}}
        """.Replace("AO\"", Ao + "\"").Replace("CRAB", CrabId));
        var monster = Monster(CrabId, 220, maxAttack: 40, speed: 0, attackEffect: 0, attackLevels: [],
            ranged: new Poe2Monsters.RangedSkill(2131, [[1, 34907, 43030]], "Metadata/Projectiles/QuillCrabSpike", 1750, 1, 0));
        monster = monster with { Variety = monster.Variety! with { ModelSizeMultiplier = size } };
        string json = scales ? CrabJson.Replace("\"multiplier\":-3000", "\"multiplier\":-3000,\"flags\":[\"use_scaled_contact_offset\"]") : CrabJson;
        var session = InWorld(true, monster with { Kit = Poe2MonsterSkills.Build(Poe2MonsterSkills.Parse(json).Find(CrabId), monster)! });
        session.AnimationClips = clips;

        var spikes = Run(session, 6).Where(m => IsTriggered(m.Message, 0x103, out _)).ToList();

        Assert.True(spikes.Count >= 2);     // one for each contact
        Assert.All(spikes, s =>
        {
            Assert.NotEqual(0, BinaryPrimitives.ReadUInt16BigEndian(s.Message.AsSpan(19)) & 0x200);
            // After the flags and the u32: the block's two flag bytes and the height.
            Assert.Equal(new byte[] { 0x20, 0, 0, 0, 0, (byte)height }, s.Message[25..31]);
        });
    }

    [Fact]
    public void A_projectile_of_the_moves_own_starts_no_second_action()
    {
        var sling = new Poe2Monsters.RangedSkill(1732, [[1, 22044, 27480]], "Metadata/Projectiles/SlingUrchinProjectile", 2250, 2, -40);
        var monster = Monster(ImpId, 220, ranged: sling, attackEffect: 1204, attackLevels: [[1, 21399, 26781, 26782, 26783, 26784, 26785, 26786]]);
        Assert.All(monster.Kit?.Moves ?? Poe2MonsterSkills.Build(Table.Find(ImpId), monster)!.Moves, m => Assert.Null(m.TriggeredSkillId));

        var sent = Run(InWorld(true, monster), 4);

        Assert.Contains(sent, s => IsAction(s.Message, First, 0x102));
        Assert.DoesNotContain(sent, s => s.Message.Length > 2 && BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceSkillsPoe2.TriggeredActionId);
    }
}
