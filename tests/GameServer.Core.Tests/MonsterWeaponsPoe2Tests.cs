using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the PoE2 monsters hold and what follows from it (PORTING-POE2.md, "Monster weapons"): the Inventories
/// slots of the client's own equip routine 0x141da1630, the Actor's hand types, the bow's default attack as a shot, and
/// the Undertaker's Soulrend. The entries are excerpts of scripts/re/poe2/monster_weapons.py's and monster_skills.py's
/// output on build 26744644.</summary>
public class MonsterWeaponsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    const string RattlerId = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonBow",
        SwordId = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonOneHandSwordShield",
        StringlessId = "Metadata/Monsters/VaalSavage/VaalSavageDelinquent", UndertakerId = "Metadata/Monsters/Wretches/CoffinWretch1";

    // itemClassStances: ItemClasses' ItemStance (+0x5e) per row, -1 for none (row 9 One Hand Sword 3, row 13 Bow 4, row 26
    // Shield 9). The monsters: MonsterVarieties Weapon1 / Weapon2 / Back_ItemVisualIdentity (HASH16s), MainHand / OffHand
    // _ItemClass and the main class's WieldableClasses row.
    const string WeaponsJson = """
    {"itemClassStances": [-1,-1,-1,-1,-1,-1,0,1,2,3,-1,3,3,4,5,6,7,7,-1,-1,8,-1,-1,-1,-1,-1,9,-1,-1,-1,-1,-1,13],
    "monsters": [
     {"id":"Metadata/Monsters/Skeletons/Basic/GraveSkeletonBow","weapon1":[45814],"weapon2":[47321,47321],"back":62464,"mainClass":13,"mainWieldable":6},
     {"id":"Metadata/Monsters/Skeletons/Basic/GraveSkeletonOneHandSwordShield","weapon1":[25527,40835,1982,21543,31814,48444,5043],"weapon2":[4867,28059,55976,5546,46070,22445,33987,707,59856],"mainClass":9,"offClass":26,"mainWieldable":3},
     {"id":"Metadata/Monsters/VaalSavage/VaalSavageDelinquent","weapon2":[8095],"mainClass":13,"mainWieldable":6},
     {"id":"Test/BowFirst","weapon1":[47321],"weapon2":[45814],"back":62464,"mainClass":13,"offClass":120,"mainWieldable":6},
     {"id":"Test/Crossbowman","weapon1":[4379],"weapon2":[37033],"mainClass":80,"offClass":121,"mainWieldable":18},
     {"id":"Test/Crossbow","weapon1":[1],"weapon2":[2],"mainClass":80},
     {"id":"Test/Helmet","helmet":77}
    ]}
    """;

    const string SkillsJson = """
    {"monsters": [
     {"id":"Metadata/Monsters/Skeletons/Basic/GraveSkeletonBow","name":"Risen Rattler","tags":["monster_barely_moves","ranged"],"skills":[
      {"effect":1201,"id":"MeleeAtAnimationSpeedBow","active":"melee","castMs":1000,"levels":[[1,21397,26779]],"types":["Attack","Projectile","Melee","MeleeSingleTarget","RangedAttack","ProjectilesFromUser","MirageArcherCanUse","AttackInPlace"],"flags":["skill_can_fire_arrows","skill_can_fire_wand_projectiles","action_attack_or_cast_time_uses_animation_length","projectile_uses_contact_position","use_scaled_contact_offset","maintain_projectile_direction_when_using_contact_position","check_for_targets_between_initiator_and_projectile_source"],"arrow":{"id":"Metadata/Projectiles/DefaultArrow","speed":3260,"radius":1,"useTarget":false},"role":"move"}]},
     {"id":"Metadata/Monsters/Wretches/CoffinWretch1","name":"Undertaker","tags":["caster","monster_barely_moves","ranged"],"skills":[
      {"effect":7045,"id":"CoffinWretchBabySoulrend1","active":"monster_soulrend","castMs":2300,"levels":[[1,27174,32327]],"types":["Spell","Projectile","Area","Duration","Trappable","Totemable","Mineable","Multicastable","Triggerable","DamageOverTime","Chaos","DegenOnlySpellDamage","AreaSpell","AttackInPlace"],"animation":"SpellProjectileCold","stats":{"base_skill_effect_duration":500,"base_skill_area_of_effect_+%":-40,"spell_maximum_action_distance_+%":-55,"skill_effect_duration_+%":100,"number_of_additional_projectiles":2},"flags":["base_is_projectile","projectile_uses_contact_position","maintain_projectile_direction_when_using_contact_position","distribute_projectiles_over_contact_points"],"skillId":1,"artVariation":1000,"projectile":{"id":"Metadata/Projectiles/SpiritCollectorSpirit1","speed":375,"radius":2,"useTarget":false},"dot":{"be":13.25,"inc":0.0175,"perMinute":{"cold":1.0}},"role":"move"},
      {"effect":7046,"id":"CoffinWretchBabySoulrend2","active":"monster_soulrend","castMs":2300,"levels":[[1,27175,32328]],"types":["Spell","Projectile","Area","Duration","Trappable","Totemable","Mineable","Multicastable","Triggerable","DamageOverTime","Chaos","DegenOnlySpellDamage","AreaSpell","AttackInPlace"],"animation":"SpellProjectileFire","stats":{"base_skill_effect_duration":500,"base_skill_area_of_effect_+%":-40,"spell_maximum_action_distance_+%":-55,"skill_effect_duration_+%":100,"number_of_additional_projectiles":2},"flags":["base_is_projectile","projectile_uses_contact_position","maintain_projectile_direction_when_using_contact_position","distribute_projectiles_over_contact_points"],"skillId":1,"artVariation":1001,"projectile":{"id":"Metadata/Projectiles/SpiritCollectorSpirit2","speed":375,"radius":2,"useTarget":false},"dot":{"be":13.25,"inc":0.0175,"perMinute":{"cold":1.0}},"role":"move"}]}
    ]}
    """;

    static readonly Poe2MonsterWeapons Weapons = Poe2MonsterWeapons.Parse(WeaponsJson);
    static readonly Poe2MonsterSkills Skills = Poe2MonsterSkills.Parse(SkillsJson);
    static readonly Poe2Monsters.LevelStats Level10 = new(10, 100, 10, 10, 10, 10, 10);

    // MonsterVarieties rows 399 (Risen Rattler) and 375 (Undertaker), as monster-varieties.json has them.
    static readonly Poe2Monsters.Variety Rattler = new(RattlerId, 399, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1500,
        MinimumAttackDistance: 6, MaximumAttackDistance: 55, MovementSpeed: 11, MaxAgroRange: 105, DamageSpread: 30, AttackEffect: 1201,
        AttackLevels: [[1, 21397, 26779]]);
    static readonly Poe2Monsters.Variety Undertaker = new(UndertakerId, 375, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1500,
        MinimumAttackDistance: 6, MaximumAttackDistance: 8, MovementSpeed: 15, MaxAgroRange: 105, AttackEffect: 7045,
        AttackLevels: [[1, 27174, 32327]]);

    static Poe2Monsters.Variety Armed(Poe2Monsters.Variety v) =>
        Weapons.Attach(new Dictionary<string, Poe2Monsters.Variety> { [v.Id] = v })[v.Id];

    // A monster of the variety at (x, 200), built as the Gateway does (Poe2Monsters.InArea).
    static Poe2Monster Placed(Poe2Monsters.Variety variety, int x) =>
        Poe2Monsters.InArea([new Poe2Areas.PlacedObject(variety.Id, null, null, x, 200, 0)],
            new Dictionary<string, Poe2Monsters.Variety> { [variety.Id] = variety }, 10, [Level10], []).Single();

    // The same with its kit, its records in the object (the Gateway's WithKit).
    static Poe2Monster Monster(Poe2Monsters.Variety variety, int x)
    {
        var m = Placed(variety, x);
        var kit = Poe2MonsterSkills.Build(Skills.Find(variety.Id), m)!;
        return m with
        {
            Object = m.Object with { Skills = kit.Records },
            Attack = m.Attack is { } a && kit.MeleeSkillId is uint melee ? a with { SkillId = melee } : m.Attack,
            Kit = kit,
        };
    }

    static InstanceSessionPoe2 InWorld(params Poe2Monster[] monsters) => InWorld(null, monsters);

    static InstanceSessionPoe2 InWorld(Func<int, int, bool>? walkable, params Poe2Monster[] monsters)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: monsters, walkable: walkable, random: new Random(1)) { MonsterSkillsEnabled = true };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static List<(double At, byte[] Message)> Run(InstanceSessionPoe2 session, double until)
    {
        var sent = new List<(double, byte[])>();
        for (double t = 0; t <= until + 1e-9; t += 0.05) sent.AddRange(session.Tick(t).Select(m => (t, m)));
        return sent;
    }

    // The type of an empty hand, the helmet and the back: 0x77 on 0.5.5, 0x7d on 1.0 (six more ItemClasses rows).
    static byte None => InstanceSkillsPoe2.NoWeaponType;

    static bool Contains(ReadOnlySpan<byte> all, ReadOnlySpan<byte> part) => all.IndexOf(part) >= 0;

    [Fact]
    public void A_bow_goes_in_both_hands_with_its_arrow_and_the_quiver_on_the_back()
    {
        // 0x141da1630 with MainHand_ItemClass 13 (type 0xe) and both picks: slot 0 is {0xe, +0x18 the Weapon1 (the arrow),
        // no stance, +0x68 the Weapon2 (the bow)} (0x141da1917), slot 1 {0x77 (no OffHand_ItemClass), +0x18 the Weapon2,
        // no stance} (0x141da1a5b); the Back goes to slot 0xb with type 0x77. 1.0 (0x1421f6cc0) has no layout for a bow: the
        // Weapon1 with its class's stance (row 13: 4) and nothing at +0x68.
        var held = Weapons.Holds(Weapons.Find(RattlerId)!, 5, 9)!;

        Assert.Equal([Poe2Build.Is100 ? new HeldItem(0, 0x0e, 45814, 4, 0) : new HeldItem(0, 0x0e, 45814, 0xff, 47321), new HeldItem(1, None, 47321, 0xff, 0), new HeldItem(0xb, None, 62464, 0xff, 0)],
            held.Items);
        Assert.Equal(((byte)0x0e, None, true), (held.MainType, held.OffType, held.Bow));
        // main_hand_weapon_type (key 3) = WieldableClasses row 6, the Bow's.
        Assert.Equal((Poe2StartingSkills.MainHandWeaponType, 6), held.WeaponTypeStat);
    }

    [Fact]
    public void The_slots_are_written_as_the_clients_record_reader_takes_them()
    {
        // Reader 0x141d90280: u8 n, then per slot u8 slot and the record of 0x1426d6940: u8 type, skin (u16 HASH16, u32,
        // u8), effect (u16, u32, u8), u8 ItemStances row, u16 HASH16 (+0x68), three u8; then u8 m skill ids.
        var w = new BlobWriter();
        Weapons.Holds(Weapons.Find(RattlerId)!, 0, 0)!.Write(w);
        string none = None.ToString("x2");

        Assert.Equal(Convert.FromHexString(
            "03"
            + "00" + "0e" + "f6b2" + "00000000" + "00" + "0000" + "00000000" + "00" + (Poe2Build.Is100 ? "04" + "0000" : "ff" + "d9b8") + "000000"
            + "01" + none + "d9b8" + "00000000" + "00" + "0000" + "00000000" + "00" + "ff" + "0000" + "000000"
            + "0b" + none + "00f4" + "00000000" + "00" + "0000" + "00000000" + "00" + "ff" + "0000" + "000000"
            + "00"), w.ToArray());
    }

    [Fact]
    public void A_sword_and_a_shield_take_their_classes_types_and_stances()
    {
        // The general branch of 0x141d912c0 (0x141d917ae): type = ItemClass + 1 (0x1425c0b80), the stance of that
        // ItemClasses row (+0x5e, 0x1425c0ac0), nothing at +0x68. Of several rows one by rand() % n: here the picks'.
        var entry = Weapons.Find(SwordId)!;
        var held = Weapons.Holds(entry, 8, 10)!;

        Assert.Equal([new HeldItem(0, 10, entry.Weapon1![8 % 7], 3, 0), new HeldItem(1, 27, entry.Weapon2![10 % 9], 9, 0)], held.Items);
        Assert.Equal((10, 27, false), (held.MainType, held.OffType, held.Bow));
        Assert.Null(held.WeaponTypeStat);       // only a bow's is sent
        Assert.Equal(0xff, Weapons.StanceOf(None));     // past the table: none (the helmet's and the back's type)
    }

    [Fact]
    public void A_bow_without_a_Weapon1_is_not_in_the_hand()
    {
        // 0x141da1630 equips a bow only with a Weapon1 and a Weapon2 (the Vaal delinquent had no Weapon1); 1.0 equips each
        // hand on its own.
        var held = Weapons.Holds(Weapons.Find(StringlessId)!, 0, 0)!;

        Assert.Equal(Poe2Build.Is100 ? [new HeldItem(1, None, 8095, 0xff, 0)] : [], held.Items);
        Assert.Equal((InstanceSkillsPoe2.UnarmedType, InstanceSkillsPoe2.NoWeaponType, false), (held.MainType, held.OffType, held.Bow));
    }

    [Fact]
    public void On_1_0_a_bow_and_a_crossbow_take_the_layout_of_every_weapon()
    {
        if (!Poe2Build.Is100) return;
        // Most archers' columns: the bow in Weapon1, the arrow (class 120, type 0x79) in Weapon2.
        var bow = Weapons.Holds(Weapons.Find("Test/BowFirst")!, 0, 0)!;
        Assert.Equal([new HeldItem(0, 0x0e, 47321, 4, 0), new HeldItem(1, 0x79, 45814, 0xff, 0), new HeldItem(0xb, None, 62464, 0xff, 0)], bow.Items);
        Assert.Equal(((byte)0x0e, (byte)0x79, true, true), (bow.MainType, bow.OffType, bow.Bow, bow.Shoots));

        // A crossbowman: class 80 (type 0x51) and the bolt (class 121, type 0x7a). It shoots, but not arrows.
        var crossbow = Weapons.Holds(Weapons.Find("Test/Crossbowman")!, 0, 0)!;
        Assert.Equal([new HeldItem(0, 0x51, 4379, 0xff, 0), new HeldItem(1, 0x7a, 37033, 0xff, 0)], crossbow.Items);
        Assert.Equal((false, true), (crossbow.Bow, crossbow.Shoots));
        Assert.Null(crossbow.WeaponTypeStat);
    }

    [Fact]
    public void A_crossbows_shot_is_a_projectile_but_no_arrow()
    {
        var keys = Poe2SkillStatKeys.ByName;
        var skill = Skills.Find(RattlerId)!.Skills[0];
        var stats = skill.ArrowRecordStats(arrows: false);
        Assert.Contains((keys["skill_fires_projectiles"], 1), stats);
        Assert.Contains((keys["virtual_base_number_of_projectiles"], 1), stats);
        Assert.DoesNotContain(stats, s => s.Key == keys["skill_projectiles_are_arrows"]);
        if (!Poe2Build.Is100) return;
        // Its kit fires it, as a bow's does.
        var armed = Rattler with { Weapons = Weapons.Find("Test/Crossbowman"), WeaponTable = Weapons };
        var kit = Monster(armed, 230).Kit!;
        Assert.Equal((MonsterMoveKind.Projectile, true), (Assert.Single(kit.Moves).Kind, kit.BasicShot));
        Assert.Equal(stats, Assert.Single(kit.Records).SkillStats);
    }

    [Fact]
    public void Before_1_0_the_crossbow_layout_is_not_ported_and_a_helmet_goes_to_slot_8()
    {
        if (!Poe2Build.Is100) Assert.Null(Weapons.Holds(Weapons.Find("Test/Crossbow")!, 0, 0));       // ItemClasses row 80: 0x141d912c0's 0x51 branch
        Assert.Equal([new HeldItem(8, None, 77, 0xff, 0)], Weapons.Holds(Weapons.Find("Test/Helmet")!, 0, 0)!.Items);
    }

    [Fact]
    public void A_placed_monster_carries_its_slots_its_hand_types_and_the_bows_stat()
    {
        var plain = Placed(Rattler, 230).Object;
        var armed = Placed(Armed(Rattler), 230).Object;
        var w = new BlobWriter();
        armed.Held!.Write(w);

        // Without the table: the empty component and the Unarmed hand of before.
        Assert.Null(plain.Held);
        Assert.Equal((InstanceSkillsPoe2.UnarmedType, InstanceSkillsPoe2.NoWeaponType), (plain.MainHandType, plain.OffHandType));
        Assert.Equal(((byte)0x0e, None), (armed.MainHandType, armed.OffHandType));
        Assert.True(Contains(armed.Blob(), w.ToArray()));
        Assert.False(Contains(plain.Blob(), w.ToArray()));
        // The Inventories data grew from the two empty counts to the three slots, and the Stats by key 3 = 6 (two bytes).
        Assert.Equal(plain.Blob().Length + (w.ToArray().Length - 2) + 2, armed.Blob().Length);
    }

    [Fact]
    public void The_session_tells_the_client_the_bow_is_in_the_monsters_hand()
    {
        // S→C 0x324 after the object: the Actor's hand types, which decide the action class (0x141e97d90).
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Skills: WarriorSkills),
            monsters: [Monster(Armed(Rattler), 230)], random: new Random(1)) { MonsterSkillsEnabled = true };
        var sent = session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);

        Assert.Contains(sent, m => m.AsSpan().SequenceEqual(InstanceSkillsPoe2.WeaponRecords(0x1001, 0x0e, None)));
    }

    [Fact]
    public void A_bow_turns_the_default_attack_into_an_arrow()
    {
        var kit = Monster(Armed(Rattler), 230).Kit!;

        // The projectile class of ActionTypes Melee (vtable 0x1431fc388) fires the skill's SkillArtVariations row
        // "default_ranged": no arrow_projectile_variation is Metadata/Projectiles/DefaultArrow, 3260 units/s, radius 1.
        var shot = Assert.Single(kit.Moves);
        Assert.Equal((MonsterMoveKind.Projectile, true, false, false), (shot.Kind, shot.Basic, shot.Generic, shot.MeleeAction));
        Assert.Equal("Metadata/Projectiles/DefaultArrow", shot.Shot!.Id);
        Assert.Equal(3260 / InstanceSessionPoe2.UnitsPerCell, shot.Shot.CellsPerSecond, 6);
        Assert.Equal(55, shot.MaxCells);                                    // MaximumAttackDistance
        Assert.Equal(InstanceSessionPoe2.DefaultMeleeKey, shot.Animation);  // the class's default key (0x141b1f8b0)
        Assert.Equal(1, shot.Shot.Volley!.Count);
        Assert.True(kit.BasicShot && kit.KeepsDistance);
        Assert.Equal(55, kit.RangeCells);
    }

    [Fact]
    public void The_bow_attacks_record_carries_the_arrows_count()
    {
        var keys = Poe2SkillStatKeys.ByName;
        var stats = Assert.Single(Monster(Armed(Rattler), 230).Kit!.Records).SkillStats!;

        // What the client's calculators give a bow's default attack: skill_projectiles_are_arrows (0x5743, 0x14230aaf0),
        // skill_fires_projectiles (0x3312, 0x14238fd10), virtual_base_number_of_projectiles (0x4d4e, 0x142339540) = 1.
        var (arrows, fires, count) = Poe2Build.Is100 ? (Poe2Build.Stat(0x5648), Poe2Build.Stat(0x3229), Poe2Build.Stat(0x4c2f)) : (0x5743u, 0x3312u, 0x4d4eu);
        Assert.Equal((arrows, fires, count),
            (keys["skill_projectiles_are_arrows"], keys["skill_fires_projectiles"], keys["virtual_base_number_of_projectiles"]));
        foreach (uint key in new[] { arrows, fires, count, keys["skill_can_fire_arrows"], keys["projectile_uses_contact_position"] })
            Assert.Contains((key, 1), stats);
        // One list in key order, each key once: the client binary-searches it (0x1426bf120).
        Assert.Equal(stats.Select(s => s.Key).Distinct().Order(), stats.Select(s => s.Key));
        // Without the bow the same skill is the plain swing and its record has none of them.
        var plain = Monster(Rattler, 230).Kit!;
        Assert.True(Assert.Single(plain.Moves).Generic);
        Assert.DoesNotContain(plain.Records[0].SkillStats ?? [], s => s.Key == arrows || s.Key == fires || s.Key == count);
    }

    static Poe2AnimationClips BowClips(string contactAt) => Poe2AnimationClips.Parse("""
        {"animations":{"Melee":[1,false]},"fallbacks":{},"gaps":[],
         "rigs":{"a.ao":{"amd":"a.amd","clips":{"attack_bow_01":{"length":1500,"events":{"contact":[675]}CONTACT}}}},
         "varieties":{"RATTLER":{"aos":["a.ao"],"skills":{"1201":"Melee"},"slowToIdle":false,"usesAnimationLength":true,
          "acts":{"Melee":{"pool":[{"clip":"attack_bow_01"}]}}}}}
        """.Replace("CONTACT", contactAt).Replace("RATTLER", RattlerId));

    // Live 2026-12-25 (MapCrypt): an archer stood behind cells of the projectile value 1, which stop an arrow of radius 1.
    // The client's arrow starts beyond them, at the clip's contact position; the server's started among them and never came.
    [Theory]
    [InlineData(",\"contactAt\":[[-10.9,-74.6]]", true)]
    [InlineData("", false)]
    public void A_rattlers_arrow_starts_at_the_bow_beyond_the_low_cells_in_front_of_it(string contactAt, bool arrives)
    {
        var session = InWorld(Monster(Armed(Rattler), 240));
        session.AnimationClips = BowClips(contactAt);
        var cells = new byte[400 * 400];
        Array.Fill(cells, (byte)5);
        for (int y = 0; y < 400; y++)
            for (int x = 235; x <= 238; x++) cells[y * 400 + x] = 1;
        session.ShotGrid = (cells, 400, 400);

        Run(session, 4);

        Assert.NotEmpty(session.LastMonsterVolley);
        Assert.Equal(arrives, session.PlayerLife < 5000);
    }

    // On cells of value 1 beside a wall the arrow leaves the bow; behind a wall he shoots nobody on its other side.
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void A_rattler_beside_a_wall_shoots_away_from_it_and_not_through_it(byte ahead, bool arrives)
    {
        var session = InWorld((x, _) => x != 238 || ahead > 0, Monster(Armed(Rattler), 240));   // nor does he walk through the wall
        session.AnimationClips = BowClips(",\"contactAt\":[[-10.9,-74.6]]");
        var cells = new byte[400 * 400];
        Array.Fill(cells, (byte)5);
        for (int y = 0; y < 400; y++)
        {
            for (int x = 236; x <= 243; x++) cells[y * 400 + x] = 1;
            cells[y * 400 + 238] = ahead;
            cells[y * 400 + 244] = 0;
        }
        session.ShotGrid = (cells, 400, 400);

        Run(session, 4);

        Assert.True(session.MonsterCell(0, 4).X > 238 || ahead > 0);
        Assert.Equal(arrives, session.PlayerLife < 5000);
    }

    [Theory]
    [InlineData(230)]       // at range
    [InlineData(203)]       // in the player's face: still the shot, never the generic swing
    public void A_rattler_looses_an_arrow_that_hits_when_it_arrives(int x)
    {
        var rattler = Monster(Armed(Rattler), x);
        var session = InWorld(rattler);
        uint skill = rattler.Kit!.Moves[0].SkillId;

        var sent = Run(session, 4);

        var action = sent.First(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceSkillsPoe2.ActionStartedId);
        Assert.Equal(skill, BinaryPrimitives.ReadUInt32BigEndian(action.Message.AsSpan(action.Message.Length - 7)));
        var flight = Assert.Single(session.LastMonsterVolley);
        Assert.True(flight.Cells.Count > 0);
        // Nothing lands before the release (the generic swing hit at its contact whatever the distance).
        var firstHit = sent.First(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceSkillsPoe2.ActionHitId);
        Assert.True(firstHit.At > action.At);
        Assert.True(session.PlayerLife < 5000);
    }

    // The volley shares one hit list, but with projectiles_can_shotgun (VolleyHitsPoe2): then as many hits as arrows that arrive.
    [Fact]
    public void Three_arrows_of_one_monster_volley_hit_the_player_once()
    {
        (int Hits, int Volleys) Shot(bool shotgun)
        {
            var rattler = Monster(Armed(Rattler), 206);
            var move = rattler.Kit!.Moves[0];
            var three = move with { Shot = move.Shot! with { Volley = move.Shot.Volley! with { Count = 3, CanShotgun = shotgun } } };
            var session = InWorld(rattler with { Kit = rattler.Kit with { Moves = [three, .. rattler.Kit.Moves.Skip(1)] } });
            var sent = Run(session, 6).Select(s => BinaryPrimitives.ReadUInt16BigEndian(s.Message)).ToList();
            Assert.Equal(3, session.LastMonsterVolley.Count);
            return (sent.Count(id => id == InstanceSkillsPoe2.ActionHitId), sent.Count(id => id == InstanceSkillsPoe2.ActionStartedId));
        }
        var (once, each) = (Shot(false), Shot(true));
        Assert.InRange(once.Hits, 1, once.Volleys);
        Assert.True(each.Hits > each.Volleys, $"{each}");
    }

    [Fact]
    public void The_undertaker_casts_three_soulrend_spirits()
    {
        var kit = Monster(Undertaker, 215).Kit!;

        // SkillArtVariations row "monster_soulrend" by skill_art_variation (GrantedEffects +0x9f): 1000 and 1001 are
        // Metadata/Projectiles/SpiritCollectorSpirit1 / 2 (375 units/s, radius 2).
        Assert.Equal(["Metadata/Projectiles/SpiritCollectorSpirit1", "Metadata/Projectiles/SpiritCollectorSpirit2"], kit.Moves.Select(m => m.Shot!.Id));
        Assert.All(kit.Moves, m =>
        {
            Assert.Equal((MonsterMoveKind.Projectile, true, 2.3), (m.Kind, m.Basic, m.ActionSeconds));
            Assert.Equal(375 / InstanceSessionPoe2.UnitsPerCell, m.Shot!.CellsPerSecond, 6);
            Assert.Equal(3, m.Shot.Volley!.Count);                          // number_of_additional_projectiles 2
            Assert.Equal(Poe2Monsters.BaseShotCells * 0.45, m.MaxCells, 6); // spell_maximum_action_distance_+% -55
            Assert.Equal((0, 0), m.Damage);                                 // its stat set has no hit damage
        });
        Assert.True(kit.BasicShot && kit.KeepsDistance);                    // its own attack effect (7045) is the Soulrend
        Assert.Equal([1000, 1001], kit.Records.Select(r => r.SkillStats!.Single(s => s.Key == Poe2SkillStatKeys.ByName["skill_art_variation"]).Value));
    }

    [Fact]
    public void A_soulrends_damage_is_its_cold_damage_over_time()
    {
        var soulrend = Skills.Find(UndertakerId)!.Skills[0];

        // base_cold_damage_to_deal_per_minute 1 × the monster spell base (BaseEffectiveness 13.25 × (3.885209 + 0.3885 × 9)
        // × 1.0175^9 at level 10) / 3.6, for base_skill_effect_duration 500 ms × (1 + skill_effect_duration_+% 100 %).
        var dot = Poe2MonsterSkills.DotOf(soulrend, level: 10, scale: 1)!;

        Assert.Equal(("cold", 1.0), (dot.Type, dot.Seconds));
        Assert.Equal(13.25 * (3.885209 + 0.3885 * 9) * Math.Pow(1.0175, 9) / 3.6, dot.PerSecond, 9);
        Assert.Equal(31.76, dot.PerSecond, 2);
        Assert.Null(Poe2MonsterSkills.DotOf(Skills.Find(RattlerId)!.Skills[0], 10));
    }

    [Fact]
    public void A_soulrend_spirit_leaves_its_debuff_and_no_hit()
    {
        var session = InWorld(Monster(Undertaker, 215));

        var sent = Run(session, 6);

        Assert.Contains(sent, s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceSkillsPoe2.ActionStartedId);
        Assert.Equal(3, session.LastMonsterVolley.Count);
        Assert.DoesNotContain(sent, s => BinaryPrimitives.ReadUInt16BigEndian(s.Message) == InstanceSkillsPoe2.ActionHitId);
        Assert.True(session.PlayerLife < 5000);                 // the damage over time alone
    }

    [Fact]
    public void The_soulrend_debuff_is_the_row_of_its_damage_type()
    {
        // BuffDefinitions: three rows of the implementation SoulrendDebuff, one stat each.
        var buffs = new Poe2Buffs([
            new("soulrend", 1173, false, 1042, 0, false, ["base_chaos_damage_taken_per_minute"], "SoulrendDebuff"),
            new("soulrend_cold", 1183, false, 1054, 0, false, ["base_cold_damage_taken_per_minute"], "SoulrendDebuff"),
            new("soulrend_physical", 1235, false, 1056, 0, false, ["base_physical_damage_taken_per_minute"], "SoulrendDebuff"),
        ]);

        Assert.Equal("soulrend_cold", buffs.FindByStat(InstanceSessionPoe2.SoulrendDebuff, "base_cold_damage_taken_per_minute")!.Id);
        Assert.Null(buffs.FindByStat(InstanceSessionPoe2.SoulrendDebuff, "base_fire_damage_taken_per_minute"));
    }

    [Fact]
    public void The_generated_tables_arm_the_rattler_and_the_undertaker()
    {
        // data/ is not in the repository: the generated files when they are there.
        if (!PresetWorldPoe2.Ready) return;
        var weapons = Poe2MonsterWeapons.Load(PresetWorldPoe2.Table(Path.GetFileName(Poe2MonsterWeapons.DefaultPath)));
        Assert.True(weapons.Holds(weapons.Find(RattlerId)!, 0, 0)!.Bow);
        var skills = Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json"));
        Assert.Equal("Metadata/Projectiles/DefaultArrow", skills.Find(RattlerId)!.Skills[0].Arrow!.Id);
        Assert.Equal("Metadata/Projectiles/SpiritCollectorSpirit1", skills.Find(UndertakerId)!.Skills[0].Projectile!.Id);
    }
}
