using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// The player's minions by the 1.0 client's rules: their life and damage, Unearth's own hit, the shared Reviving timer, a
// sceptre's warriors, gems cut or upgraded during play, and Shockwave Totem.
public class PlayerMinionsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";
    const string Arsonist = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonArsonistPlayerSummoned";
    const string Totem = "Metadata/Monsters/Totems/ShockwaveTotem";
    static readonly uint Slot0 = InstanceGemsPoe2.FirstGemSkillId, Slot1 = InstanceGemsPoe2.GemSkillId(1);
    const uint Granted = Poe2StartingSkills.WeaponGrantedSkillId;

    static Poe2Monster Monster(string id, ushort row, int x, uint life, int y = 200, byte level = 2, int damage = 1)
    {
        var variety = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000,
            MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 40);
        return new Poe2Monster(id, row, level, new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents,
            Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]), variety, null, new Poe2Monsters.Attack(damage, damage, 1000, 6, 21391, 26777));
    }

    static Poe2Monster? MinionOf(string variety, byte level) => variety switch
    {
        Warrior => Monster(Warrior, 1653, 0, 88, level: level),
        Arsonist => Monster(Arsonist, 1659, 0, 55, level: level),
        Totem => Monster(Totem, 1967, 0, 83, level: level) is var t ? t with
        {
            Variety = t.Variety! with { Totem = new(30, -50, [[2, -7500], [4, -7300]], ["Area", "Attack", "Hit", "Melee", "Slam", "UsedByTotem"]) },
        } : null,
        _ => null,
    };

    static Poe2Monster Far => Monster("Metadata/Monsters/Far", 1735, 300, 1000);

    static Poe2Gems.Gem Gem(int row, string effect, IReadOnlyList<Poe2Gems.Level> levels, bool minion = true, int castMs = 0,
        string[]? types = null, Poe2Gems.StatSet? set = null) =>
        new($"Metadata/Items/Gem/{effect}", row, effect, (uint)row, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, Minion: minion, CastMs: castMs, Types: types, Sets: set is null ? null : [set]), levels);

    static Dictionary<string, int> Stats(params (string Id, int Value)[] stats) => stats.ToDictionary(s => s.Id, s => s.Value);

    // As 1.0's: no minion_base_resummon_time_ms.
    static readonly Poe2Gems.Gem Warriors = Gem(4370, "SummonSkeletalWarriorsPlayer", [new(1, 3503, [4231], new Poe2Gems.Combat(0, 0, [], MinionLevel: 2, Spirit: 60)
    {
        Stats = Stats(("skill_desired_initial_amount", 2), ("first_X_minions_have_0_base_spirit_reservation", 2)),
    })]);
    static readonly Poe2Gems.Gem BoneOffering = Gem(547, "BoneOfferingPlayer", [new(1, 1, [1], new Poe2Gems.Combat(0, 0, [], Mana: 1)
    {
        Stats = Stats(("base_skill_effect_duration", 1000)),
    })]);
    static readonly Poe2Gems.Gem Unearth = Gem(4016, "UnearthPlayer",
        [new(1, 11952, [15118], new Poe2Gems.Combat(0, 0, [], Mana: 7, MinionLevel: 2, MinionLimit: 8, DurationMs: 15000,
            Sets: [new(0, Stats(), new Dictionary<string, (int, int)> { ["physical"] = (4, 6) }, Stats())]))],
        castMs: 950, types: ["Spell", "Physical", "Duration", "Area", "Minion", "Hit"],
        set: new("UnearthPlayer", ["is_area_damage"], Stats(("active_skill_base_area_of_effect_radius", 60), ("bone_cone_angle", 40))));

    static readonly Poe2Gems.Uncut UncutTwo = new("Metadata/Items/Gems/SkillGemUncut2", 4903, "Uncut Skill Gem (Level 2)", 0x55555555, 2, Poe2Gems.SkillKind);
    static readonly Poe2Items.ItemType Sceptre = new("Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1", 2242,
        "Rattling Sceptre", 0x44444444, 2, 3, 1, 103, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Quality", "Spirit", "Wieldable", "Sockets"],
        ItemClass: 32, ClassName: "Sceptre", Stance: 13, Wieldable: 13, Spirit: 100,
        Grants: new(94, "SummonSkeletalWarriorsPlayer", "Skeletal Warrior Minion", 0, [[1, 3503, 4231, 0, 0]]));
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> ItemTypes = new[] { Sceptre,
        new Poe2Items.ItemType(UncutTwo.Id, UncutTwo.Row, UncutTwo.Name, UncutTwo.Hash, 1, 1, 1, 16301, ["Base", "Usable", "Stack"], 1) }.ToDictionary(t => t.Id);

    static InstanceSessionPoe2 Session(Poe2Gems.Gem[] known, Poe2Gems.Gem[] socketed, Poe2Monster[] monsters, IReadOnlyList<SavedItem>? items = null,
        int spirit = 0, IReadOnlyList<GrantedSkillPoe2>? starting = null, Poe2Gems.Gem[]? supports = null)
    {
        var table = new Poe2Gems(known, [UncutTwo]);
        int[] gems = [.. socketed.Select((g, slot) => Poe2Gems.Encode(g.Row, 1, slot)),
            .. (supports ?? []).Select((g, socket) => Poe2Gems.EncodeSupport(g.Row, 1, 0, socket))];
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Mana: 200, Skills: [.. starting ?? [], .. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: monsters, gems: gems, gemTable: table, random: new Random(1), itemTypes: items is null ? null : ItemTypes, items: items,
            minionAt: level => Monster(Poe2Monsters.UnearthMinion, 1706, 0, 29, level: level))
        { MinionOf = MinionOf, BuffMessage = (_, _, _) => null, BonusSpirit = spirit, PlayerClips = Poe2PlayerClips.Parse(TotemClips) };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static byte[] Use(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    static List<byte[]> Run(InstanceSessionPoe2 session, double from, double to)
    {
        var sent = new List<byte[]>();
        for (int i = 1; from + i * 0.05 <= to + 1e-9; i++) sent.AddRange(session.Tick(from + i * 0.05));
        return sent;
    }

    static ushort Id(byte[] m) => (ushort)(m[0] << 8 | m[1]);

    // Headless run of 2026-12-24: monsters killed on their chase slid on past the player, and Unearth found no corpse in front.
    [Fact]
    public void A_monster_killed_on_its_way_leaves_its_corpse_where_it_died()
    {
        var session = Session([Unearth], [Unearth], [Monster("Metadata/Monsters/Runner", 1735, 211, 20)]);
        session.MonsterWalkOf(0).Go((171, 200), 0);
        Assert.True(session.Arrange("killall", 0.1).Result.Ok);
        var died = session.MonsterCell(0, 0.1);

        session.Handle(Use(Slot0, died.X - 200, 0), 0.1);
        Run(session, 0.1, 1);

        Assert.Equal(died, session.MonsterCell(0, 1));
        Assert.Single(session.MinionsOf(Slot0));
    }

    // DefaultMonsterStats rows 1 and 2; the Bone Construct's LifeMultiplier 35, DamageMultiplier 75, DamageSpread 30.
    [Fact]
    public void A_players_minion_has_the_ally_life_and_the_minion_damage_of_its_level()
    {
        Poe2Monsters.LevelStats[] levels = [new(1, 15, 9.16, 17, 32, 24, 3, AllyLife: 51, MinionDamage: 3.11), new(2, 20, 10.26, 18, 35, 30, 6, AllyLife: 83, MinionDamage: 4.42)];
        var construct = new Poe2Monsters.Variety(Poe2Monsters.UnearthMinion, 1959, [.. MonsterObjectPoe2.BaseComponents], LifeMultiplier: 35,
            DamageMultiplier: 75, DamageSpread: 30, AttackSpeed: 1000, AttackLevels: [[1, 1, 1]]);
        Poe2Monster At(bool minion) => Poe2Monsters.InArea([new(construct.Id, null, null, 0, 0, 0)],
            new Dictionary<string, Poe2Monsters.Variety> { [construct.Id] = construct }, 2, levels, [], minion).Single();

        Assert.Equal(29u, At(minion: true).Object.Life);
        Assert.Equal((3, 3), (At(minion: true).Attack!.MinimumDamage, At(minion: true).Attack!.MaximumDamage));
        Assert.Equal(7u, At(minion: false).Object.Life);
        // A file from before the two columns keeps the monsters'.
        Assert.Equal(7u, Poe2Monsters.MinionLife(construct, levels[1] with { AllyLife = 0 }));
    }

    // The sector is 40 degrees wide in all: 20 to either side.
    [Fact]
    public void Unearth_hits_each_enemy_in_its_cone_once()
    {
        var session = Session([Unearth], [Unearth], [
            Monster("Metadata/Monsters/Front", 1735, 212, 1000), Monster("Metadata/Monsters/Edge", 1735, 230, 1000, y: 209),
            Monster("Metadata/Monsters/Beside", 1735, 230, 1000, y: 217), Monster("Metadata/Monsters/Behind", 1735, 188, 1000)]);

        session.Handle(Use(Slot0, 10, 0), 0);
        session.Tick(0.65);     // without clips the contact is at two thirds of the cast of 0.95 s
        int[] lost = [.. Enumerable.Range(0, 4).Select(i => 1000 - session.MonsterLife(i))];
        Run(session, 0.6, 1.5);

        Assert.InRange(lost[0], 1, 9);          // 4 to 6, or a critical hit's half more
        Assert.InRange(lost[1], 1, 9);
        Assert.Equal([0, 0], lost[2..]);
        Assert.Equal(lost, Enumerable.Range(0, 4).Select(i => 1000 - session.MonsterLife(i)));
    }

    // Uses the offering of the second slot; when its cast's contact takes the skeleton.
    static double Impales(InstanceSessionPoe2 session, double at)
    {
        int before = session.MinionsOf(Slot0).Count;
        session.Handle(Use(Slot1, 0, 0), at);
        Assert.Equal(before, session.MinionsOf(Slot0).Count);
        for (double t = at + 0.01; t < at + 1.5; t += 0.01)
        {
            session.Tick(t);
            if (session.MinionsOf(Slot0).Count < before) return t;
        }
        throw new Xunit.Sdk.XunitException("no skeleton was taken");
    }

    // KeywordPopups "Reviving": the first death starts the timer at 8 s, the second adds 4 s; both are back when it ends.
    [Fact]
    public void Dead_minions_share_one_reviving_timer()
    {
        var session = Session([Warriors, BoneOffering], [Warriors, BoneOffering], [Far]);
        Run(session, 0, 1);
        Assert.Equal(2, session.MinionsOf(Slot0).Count);

        double first = Impales(session, 1);         // an offering takes a skeleton
        Run(session, first, 6.5);
        double second = Impales(session, 6.5);      // what is left of the 8 s + 4
        Assert.Empty(session.MinionsOf(Slot0));

        double back = first + 12;
        Run(session, second, back - 0.05);
        Assert.Empty(session.MinionsOf(Slot0));
        Run(session, back - 0.05, back + 0.1);
        Assert.Equal(2, session.MinionsOf(Slot0).Count);
    }

    [Fact]
    public void One_dead_minion_is_back_after_eight_seconds()
    {
        var session = Session([Warriors, BoneOffering], [Warriors, BoneOffering], [Far]);
        Run(session, 0, 1);

        double died = Impales(session, 1);

        Run(session, died, died + 7.95);
        Assert.Single(session.MinionsOf(Slot0));
        Run(session, died + 7.95, died + 8.1);
        Assert.Equal(2, session.MinionsOf(Slot0).Count);
    }

    // ItemInherentSkills row 33: the sceptre grants SummonSkeletalWarriorsPlayer; its first two warriors take no Spirit.
    [Fact]
    public void A_worn_sceptre_brings_its_two_warriors_and_taking_it_off_sends_them_away()
    {
        var session = Session([Warriors], [], [Far], items: [new SavedItem(3, 0, 0, Sceptre.Hash, 1)]);

        Run(session, 0, 2);

        Assert.Equal(2, session.MinionsOf(Granted).Count);
        Assert.All(session.MinionsOf(Granted), id => Assert.Equal((Warrior, 2), (session.MinionVariety(id), session.MinionLevel(id) ?? 0)));
        Assert.Equal(0, session.SpiritReserved);

        session.Handle(Convert.FromHexString("00FE0001"), 2);       // weapon set II, empty
        Run(session, 2, 3);
        Assert.Empty(session.MinionIds);
    }

    // The client reads a minion list from the record of every effect with a MinionType.
    [Fact]
    public void A_sceptres_granted_record_carries_the_minion_list()
    {
        Assert.True(Poe2StartingSkills.Granted(Sceptre, new Poe2Gems([Warriors], []))!.Minion);
        Assert.False(Poe2StartingSkills.Granted(Sceptre with { Grants = Sceptre.Grants! with { Id = "FireboltPlayer" } }, new Poe2Gems([Warriors], []))!.Minion);
    }

    static readonly Poe2Gems.Gem Arsonists = Gem(516, "SummonSkeletalArsonistsPlayer",
        [new(1, 1, [1], new Poe2Gems.Combat(0, 0, [], MinionLevel: 2, Spirit: 30)), new(2, 2, [2], new Poe2Gems.Combat(0, 0, [], MinionLevel: 4, Spirit: 30))]);

    [Fact]
    public void A_minion_gem_cut_during_play_summons_at_once_and_its_type_is_known_from_the_start()
    {
        var session = Session([Arsonists], [], [Far], items: [new SavedItem(1, 0, 0, UncutTwo.Hash, 1)], spirit: 100);
        uint uncut = session.MainInventory.Single().Id;
        // The client is told on entering: every level an uncut gem can give (SkillMinionLevels).
        Assert.Contains(((ushort)1659, (byte)4), (HashSet<(ushort Row, byte Level)>)WornStats.Get(session, "_registeredTypes")!);

        Assert.NotEmpty(session.Handle(Convert.FromHexString("005F00" + Arsonists.Row.ToString("X8") + 1.ToString("X8") + uncut.ToString("X8") + InstanceGemsPoe2Tests.CutTail), 0.1));
        var sent = Run(session, 0.1, 1.5);

        Assert.Equal(4, session.MinionLevel(session.MinionsOf(Slot0).Single()));
        Assert.Contains(sent, m => Id(m) == InstanceProtocolPoe2.CreateObjectId);
        Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceProtocolPoe2.MonsterTypes([(1659, 4)])));      // not a second time
    }

    [Fact]
    public void An_upgraded_minion_gem_summons_its_new_level()
    {
        var session = Session([Arsonists, BoneOffering], [Arsonists, BoneOffering], [Far], items: [new SavedItem(1, 0, 0, UncutTwo.Hash, 1)], spirit: 100);
        Run(session, 0, 1);
        Assert.Equal(2, session.MinionLevel(session.MinionsOf(Slot0).Single()));

        Assert.NotEmpty(session.Handle(Convert.FromHexString("006000" + 1.ToString("X8") + session.MainInventory.Single().Id.ToString("X8") + 63.ToString("X8")
            + session.SkillSlots.Single(s => s.X == 0).Id.ToString("X8") + "FF"), 1));
        session.Handle(Use(Slot1, 0, 0), 1.1);
        Run(session, 1.1, 9.5);

        Assert.Equal(4, session.MinionLevel(session.MinionsOf(Slot0).Single()));
    }

    static readonly Poe2Gems.Gem ShockwaveTotem = Gem(529, "ShockwaveTotemPlayer",
        [new(1, 2101, [2508], new Poe2Gems.Combat(0, 0, [], Mana: 4, MinionLevel: 2, MinionLimit: 1))], castMs: 600, types: ["SummonsTotem", "Limit", "Duration", "Melee"],
        set: new("ShockwaveTotemPlayer", ["totem_targets_ignoring_action_distance"], Stats(("base_totem_duration", 12000), ("base_totem_range", 80))));

    // PlaceTotemStomp of build 27491293 has its contact at 468 of its 750 ms; here the same share of 1000 ms, so that no
    // placing plays it below natural speed. The 1.0 client asks it to last 0.8 s (0x141c2c9af), so the totem comes up
    // 499 ms in; the 0.5.5 profile the 600 ms cast time (374 ms).
    static string TotemClips => $$"""
        {
          "animations": {"PlaceTotemStomp": [543, false]}, "effects": {"ShockwaveTotemPlayer": "PlaceTotemStomp"}, "stances": [],
          "classes": {"{{GameServer.Core.Accounts.Poe2Classes.Rows[new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1).ClassRow].ObjectType}}": "Player.act"},
          "characters": {"Player.act": {"Unarmed": {"PlaceTotemStomp": 0} } },
          "chains": [[[{"clip": "stomp|01"}]]], "clips": {"stomp|01": {"length": 1000, "contact": [624], "lock": [[300, 708]]} }
        }
        """;

    // The first step of Run at which the totem is up, at the plain placing speed and at twice that.
    static readonly double Up = Poe2Build.Is100 ? 0.5 : 0.4, UpTwiceAsFast = Poe2Build.Is100 ? 0.25 : 0.2;

    // A corpse beside the aim: no Bone Construct from it. The weapon: 20 damage every second.
    static InstanceSessionPoe2 WithTotem(params Poe2Monster[] monsters) => WithSupportedTotem([], monsters);

    static InstanceSessionPoe2 WithSupportedTotem(Poe2Gems.Gem[] supports, params Poe2Monster[] monsters) => Session([ShockwaveTotem, .. supports],
        [ShockwaveTotem], monsters, starting: [new(Poe2StartingSkills.PunchId, 0, 0, Poe2StartingSkills.WeaponStats(20, 20, 1000, 13))], supports: supports);

    // supports.json, build 27491293.
    static Poe2Gems.Gem Support(int row, string[] allowed, params (string, int)[] stats) =>
        new($"Metadata/Items/Gems/SupportGem{row}", row, $"Support {row}", (uint)row, row, row, 1, Poe2Gems.SupportKind, 1, 100, 0, 0,
            new Poe2Gems.Effect(row, $"Support{row}", (uint)row, null, null), [new(1, (uint)row, [(uint)row], new Poe2Gems.Combat(0, 0, [new(0, 0)]))], GemType: 1)
        { SupportData = new(row, $"Support {row}", $"Support{row}", 1, 1, allowed, [], [], false, false, [new(1, 100, Stats(stats))]) };

    static readonly Poe2Gems.Gem HeavySwing = Support(9001, ["Melee"], ("support_melee_physical_damage_+%_final", 35), ("support_melee_physical_damage_attack_speed_+%_final", -10));
    static readonly Poe2Gems.Gem CompressedDuration = Support(9002, ["Duration"], ("support_reduced_duration_skill_effect_duration_+%_final", -30));
    static readonly Poe2Gems.Gem UrgentTotems = Support(9003, ["SummonsTotem"], ("summon_totem_cast_speed_+%", 100), ("totem_skill_attack_speed_+%", 20));
    static readonly Poe2Gems.Gem Ironwood = Support(9004, ["SummonsTotem"], ("support_totem_life_+%_final", 40));

    [Fact]
    public void A_shockwave_totem_slams_the_enemies_round_it_until_its_time_is_up()
    {
        // The slam's 30 units are 27.6 cells round the totem at 210.
        var session = WithTotem(Monster("Metadata/Monsters/Corpse", 1736, 211, 0), Monster("Metadata/Monsters/Near", 1735, 214, 1000), Far);

        session.Handle(Use(Slot0, 10, 0), 0);
        Assert.Equal(196, session.PlayerMana);
        Run(session, 0, Up - 0.05);
        Assert.Empty(session.MinionIds);
        var sent = Run(session, Up - 0.05, Up);
        uint totem = session.MinionIds.Single();
        Assert.Equal((Totem, 83), (session.MinionVariety(totem), session.MinionLife(totem) ?? 0));
        sent.AddRange(Run(session, Up, Up + 11.9));
        // 25 % of 20 at half the weapon's speed: 5 every 2 s.
        Assert.Equal(1000 - 6 * 5, session.MonsterLife(1));
        Assert.Equal(1000, session.MonsterLife(2));
        Assert.DoesNotContain(InstanceProtocolPoe2.RemoveObject(session.MonsterId(0)), sent);

        Run(session, Up + 11.9, Up + 12.2);
        Assert.Empty(session.MinionIds);
        Assert.Contains(InstanceProtocolPoe2.RemoveObject(totem), Run(session, Up + 12.2, 15));      // no corpse to use
    }

    [Fact]
    public void A_totem_stays_when_the_player_is_put_elsewhere()
    {
        var session = WithTotem();
        session.Handle(Use(Slot0, 10, 0), 0);
        Run(session, 0, Up);
        uint totem = session.MinionIds.Single();

        Assert.True(session.Arrange("tp", 1, "600", "600").Result.Ok);
        var sent = Run(session, 1, 2);

        Assert.Equal([totem], session.MinionIds);
        Assert.DoesNotContain(sent, m => Id(m) == InstanceMovementPoe2.TeleportId);
    }

    // The totem's type has parent_pays_for_me: the client reads the Life of the object's owner every frame, without a check.
    [Fact]
    public void The_client_is_told_whose_totem_it_is()
    {
        if (!Protocol.Poe2Build.Is100) return;
        var session = WithTotem(Far);
        session.Handle(Use(Slot0, 10, 0), 0);
        var sent = Run(session, 0, Up);
        uint totem = session.MinionIds.Single();

        // Flags 2, one base data entry: "owner", 0, one object, the player (0x1000).
        byte[] start = [0x02, 1, 0x9c, 0xfc, 0xf0, 0x40, 0, 1, 1, 0x00, 0x10, 0, 0];
        var created = sent.Single(m => m.Length > 17 && (m[0] << 8 | m[1]) == InstanceProtocolPoe2.CreateObjectId
            && (uint)(m[2] << 24 | m[3] << 16 | m[4] << 8 | m[5]) == totem);
        Assert.True(created.AsSpan().IndexOf(start) is >= 17 and < 24, Convert.ToHexString(created.AsSpan(0, 40)));
    }

    // Heavy Swing: 20 x 1.35 = 27, a quarter 6.75; a slam every 2 s / 0.9. Its attack speed does not slow the placing.
    [Fact]
    public void Heavy_swing_strengthens_and_slows_the_totems_slam()
    {
        var session = WithSupportedTotem([HeavySwing], Monster("Metadata/Monsters/Near", 1735, 214, 1000));

        session.Handle(Use(Slot0, 10, 0), 0);
        Run(session, 0, Up);
        Assert.Single(session.MinionIds);
        Run(session, Up, Up + 11.9);

        Assert.Equal(1000 - 5 * 7, session.MonsterLife(0));
    }

    [Fact]
    public void Compressed_duration_shortens_the_totems_time()
    {
        var session = WithSupportedTotem([CompressedDuration], Far);
        session.Handle(Use(Slot0, 10, 0), 0);

        Run(session, 0, Up + 8.3);      // 12 x 0.7 = 8.4
        Assert.Single(session.MinionIds);
        Run(session, Up + 8.3, Up + 8.5);
        Assert.Empty(session.MinionIds);
    }

    [Fact]
    public void Totem_supports_speed_the_placing_and_the_slam_and_add_life()
    {
        var session = WithSupportedTotem([UrgentTotems, Ironwood], Monster("Metadata/Monsters/Near", 1735, 214, 1000));
        session.Handle(Use(Slot0, 10, 0), 0);

        Run(session, 0, UpTwiceAsFast);
        Assert.Equal(116, session.MinionLife(session.MinionIds.Single()));      // 83 x 1.4
        Run(session, UpTwiceAsFast, UpTwiceAsFast + 11.9);

        Assert.Equal(1000 - 7 * 5, session.MonsterLife(0));                    // every 2 s / 1.2
    }

    [Fact]
    public void The_totem_gems_record_carries_the_placing_speed()
    {
        var stats = InstanceGemsPoe2.Skill(ShockwaveTotem, 1, 0, supports: [(UrgentTotems, 1), (HeavySwing, 1)])!.Stats ?? [];

        Assert.Equal(Poe2Build.Is100, stats.Contains((InstanceGemsPoe2.TotemPlacementSpeedStat, 100)));
    }

    // base_totem_range 80 with totem_targets_ignoring_action_distance: it slams at an enemy the slam does not reach.
    [Fact]
    public void A_totem_slams_while_an_enemy_is_within_its_range()
    {
        Assert.True(TotemActs(aim: 10, enemy: 285));
        Assert.False(TotemActs(aim: 10, enemy: 295));
    }

    static bool TotemActs(int aim, int enemy)
    {
        var session = WithTotem(Monster("Metadata/Monsters/Distant", 1735, enemy, 1000));
        session.Handle(Use(Slot0, aim, 0), 0);
        var sent = Run(session, 0, 3);
        uint totem = session.MinionIds.Single();
        Assert.Equal(1000, session.MonsterLife(0));
        return sent.Any(m => Id(m) == InstanceSkillsPoe2.ActionStartedId && Convert.ToHexString(m).Contains(totem.ToString("X8")));
    }

    // The client's ShockwaveTotem action: at most 55 cells from the player.
    [Fact]
    public void A_totem_is_placed_at_most_fifty_five_cells_away()
    {
        // Aimed at 265, it stands at 255: its range of 80 ends at 335, not at 345.
        Assert.True(TotemActs(aim: 65, enemy: 333));
        Assert.False(TotemActs(aim: 65, enemy: 340));
    }

    [Fact]
    public void A_second_totem_replaces_the_first()
    {
        var session = WithTotem(Far);
        session.Handle(Use(Slot0, 10, 0), 0);
        Run(session, 0, 1);
        uint first = session.MinionIds.Single();

        session.Handle(Use(Slot0, 10, 0), 1);
        Run(session, 1, 2);

        Assert.NotEqual(first, session.MinionIds.Single());
    }

    [Fact]
    public void A_minion_skill_the_server_does_not_have_raises_nothing_and_costs_nothing()
    {
        var ballista = Gem(572, "UnknownMinionPlayer", [new(1, 1, [1], new Poe2Gems.Combat(0, 0, [], Mana: 5, MinionLevel: 2, MinionLimit: 1))]);
        var session = Session([ballista], [ballista], [Monster("Metadata/Monsters/Corpse", 1736, 210, 0), Far]);

        var reply = session.Handle(Use(Slot0, 10, 0), 0);
        Run(session, 0, 1);

        Assert.Equal(InstanceSkillsPoe2.ActionStartedId, Id(reply.Single()));
        Assert.Empty(session.MinionIds);
        Assert.Equal(200, session.PlayerMana);
    }
}
