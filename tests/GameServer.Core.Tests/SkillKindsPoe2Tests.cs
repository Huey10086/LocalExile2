using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Wave 64: the minion skills beyond Unearth, curses and marks, offerings, persistent skills and Spirit, warcries
// (InstanceSessionPoe2.MinionSkills.cs, .Curses.cs, .Buffs.cs; Poe2SkillKinds).
public class SkillKindsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Zombie = "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedZombie_";
    const string Warrior = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";
    const string Arsonist = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonArsonistPlayerSummoned";
    const string Hound = "Metadata/Monsters/Hellhound/HellhoundPlayerSummoned";
    static readonly uint Slot0 = InstanceGemsPoe2.FirstGemSkillId, Slot1 = InstanceGemsPoe2.GemSkillId(1);

    static Poe2Monster Monster(string id, ushort row, int x, uint life, int damage = 5, int reach = 6, int y = 200, byte level = 2)
    {
        var variety = new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000,
            MaximumAttackDistance: reach, MovementSpeed: 30, MaxAgroRange: 40);
        var attack = new Poe2Monsters.Attack(damage, damage, 1000, reach, 21391, 26777);
        return new Poe2Monster(variety.Id, row, level, new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents,
            Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]), variety, null, attack);
    }

    static Poe2Monster? MinionOf(string variety, byte level) => variety switch
    {
        Zombie => Monster(Zombie, 1661, 0, 70, damage: 7) with { Level = level },
        Warrior => Monster(Warrior, 1653, 0, 88, damage: 6) with { Level = level },
        Arsonist => Monster(Arsonist, 1659, 0, 55, damage: 9, reach: 80) with { Level = level },
        Hound => Monster(Hound, 1660, 0, 100) with { Level = level, Attack = null },
        _ => null,
    };

    static Poe2Gems.Gem Gem(int row, string effect, Poe2Gems.Combat combat, bool minion = false) =>
        new($"Metadata/Items/Gem/{effect}", row, effect, (uint)row, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, Minion: minion), [new Poe2Gems.Level(1, 1, [1], combat)]);

    static readonly Poe2Gems.Gem RaiseZombie = Gem(494, "RaiseZombiePlayer", new(0, 0, [], Mana: 10, MinionLevel: 3, MinionLimit: 2, DurationMs: 20000));
    static readonly Poe2Gems.Gem Warriors = Gem(4289, "SummonSkeletalWarriorsPlayer", new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
    {
        Spirit = 60,
        Stats = new Dictionary<string, int> { ["minion_base_resummon_time_ms"] = 12000, ["skill_desired_initial_amount"] = 2, ["first_X_minions_have_0_base_spirit_reservation"] = 2 },
    }, minion: true);
    static readonly Poe2Gems.Gem Arsonists = Gem(514, "SummonSkeletalArsonistsPlayer", new Poe2Gems.Combat(0, 0, [], MinionLevel: 2)
    {
        Spirit = 90, Stats = new Dictionary<string, int> { ["minion_base_resummon_time_ms"] = 12000 },
    }, minion: true);
    static readonly Poe2Gems.Gem Enfeeble = Gem(503, "EnfeeblePlayer", new Poe2Gems.Combat(0, 0, [], Mana: 41)
    {
        Stats = new Dictionary<string, int> { ["curse_delay_duration_ms"] = 1500, ["base_skill_effect_duration"] = 6000,
            ["active_skill_base_area_of_effect_radius"] = 15, ["base_skill_buff_damage_+%_final_to_apply"] = -20,
            ["skill_curses_cannot_apply_to_targets_above_level"] = 20 },
    });
    static readonly Poe2Gems.Gem TemporalChains = Gem(502, "TemporalChainsPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 41)
    {
        Stats = new Dictionary<string, int> { ["curse_delay_duration_ms"] = 1500, ["base_skill_effect_duration"] = 6000,
            ["active_skill_base_area_of_effect_radius"] = 15, ["base_skill_debuff_action_speed_+%_final_to_inflict"] = -40 },
    });
    static readonly Poe2Gems.Gem Flammability = Gem(530, "FlammabilityPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 41)
    {
        Stats = new Dictionary<string, int> { ["base_skill_effect_duration"] = 6000, ["active_skill_base_area_of_effect_radius"] = 15,
            ["base_skill_buff_fire_damage_resistance_%_to_apply"] = -23 },
    });
    static readonly Poe2Gems.Gem BoneOffering = Gem(541, "BoneOfferingPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 25)
    {
        Stats = new Dictionary<string, int> { ["base_skill_effect_duration"] = 8000, ["bone_offering_damage_taken_+%_final"] = -15 },
    }, minion: true);
    static readonly Poe2Gems.Gem HeraldOfAsh = Gem(542, "HeraldOfAshPlayer", new Poe2Gems.Combat(0, 0, [])
    {
        Spirit = 30,
        Stats = new Dictionary<string, int> { ["base_skill_effect_duration"] = 3000, ["active_skill_base_area_of_effect_radius"] = 12, ["herald_of_ash_overkill_threshold_%"] = 20 },
    });
    static readonly Poe2Gems.Gem InfernalCry = Gem(546, "InfernalCryPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 19)
    {
        Stats = new Dictionary<string, int> { ["active_skill_base_area_of_effect_radius"] = 40, ["warcry_empowers_per_X_monster_power"] = 10,
            ["warcry_empowers_per_X_monster_power_mp_cap"] = 50, ["infernal_cry_exerted_attack_all_damage_%_to_gain_as_fire_%"] = 30 },
    }) with
    {
        Effect = new(546, "InfernalCryPlayer", 546, "InfernalCryPlayer", "InfernalCryPlayer",
            Sets: [new("InfernalCryPlayer", ["warcry_minimum_benefit_if_monster_power_present"], new Dictionary<string, int>())]),
    };
    static readonly Poe2Gems.Gem DetonateDead = Gem(495, "DetonateDeadPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 9)
    {
        BaseMinimum = 20, BaseMaximum = 20,
        Stats = new Dictionary<string, int> { ["active_skill_base_area_of_effect_radius"] = 26, ["explosion_delay_ms"] = 400,
            ["corpse_explosion_monster_life_permillage_physical"] = 50 },
    });

    // SKILL-12: a sceptre in weapon set I (Weapon1 is inventory id 3) and nothing in set II: the swap takes its 100 Spirit.
    static readonly Poe2Items.ItemType Sceptre = new("Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre1", 2217,
        "Rattling Sceptre", 0x44444444, 2, 3, 1, 103, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Quality", "Spirit", "Wieldable", "Sockets"],
        ItemClass: 32, ClassName: "Sceptre", Stance: 13, Wieldable: 13, Spirit: 100);
    static readonly Poe2Gems.Uncut UncutTwo = new("Metadata/Items/Gems/SkillGemUncut2", 4903, "Uncut Skill Gem (Level 2)", 0x55555555, 2, Poe2Gems.SkillKind);
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> ItemTypes = new[] { Sceptre,
        new Poe2Items.ItemType(UncutTwo.Id, UncutTwo.Row, UncutTwo.Name, UncutTwo.Hash, 1, 1, 1, 16301, ["Base", "Usable", "Stack"], 1) }.ToDictionary(t => t.Id);
    static readonly SavedItem WornSceptre = new(3, 0, 0, Sceptre.Hash, 1);
    static readonly byte[] SetOne = Convert.FromHexString("00FE0000"), SetTwo = Convert.FromHexString("00FE0001");

    static InstanceSessionPoe2 Session(Poe2Gems.Gem[] socketed, Poe2Monster[] monsters, int spirit = 0, uint life = 58,
        Func<uint, string, int, byte[]?>? buff = null, IReadOnlyList<SavedItem>? items = null,
        IReadOnlyList<int>? switches = null, Action<IReadOnlyList<int>>? onSwitches = null, byte weaponSet = 0, bool enter = true)
    {
        var table = new Poe2Gems(socketed, [UncutTwo]).WithTags(new Dictionary<int, IReadOnlyList<int>> { [495] = [11, 4, 0] });
        int[] gems = [.. socketed.Select((g, slot) => Poe2Gems.Encode(g.Row, 1, slot))];
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life, Mana: 200, Skills: [.. InstanceGemsPoe2.Skills(table, gems)],
                Stats: spirit > 0 ? [(InstanceSessionPoe2.SpiritKey, spirit)] : null),
            monsters: monsters, gems: gems, gemTable: table, random: new Random(1),
            itemTypes: items is null ? null : ItemTypes, items: items, weaponSet: weaponSet)
        { MinionOf = MinionOf, BuffMessage = buff, OnSkillSwitches = onSwitches, SkillSwitches = switches };
        if (enter) session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static byte[] Use(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    static ushort Id(byte[] m) => (ushort)(m[0] << 8 | m[1]);

    [Fact]
    public void Raise_Zombie_raises_a_zombie_of_its_gems_level_from_the_corpse_near_the_aim()
    {
        var session = Session([RaiseZombie], [Monster("Metadata/Monsters/Corpse", 1736, 208, 0)]);

        var cast = session.Handle(Use(Slot0, 8, 0), 0);
        int mana = session.PlayerMana;
        var raised = session.Tick(0.5);

        Assert.Equal(InstanceSkillsPoe2.ActionStartedId, Id(cast[0]));
        Assert.Equal(190, mana);                                                           // its 10 mana
        Assert.Contains(InstanceProtocolPoe2.RemoveObject(session.MonsterId(0)), raised);
        uint zombie = session.MinionIds.Single();
        Assert.Equal(Zombie, session.MinionVariety(zombie));
        Assert.Equal(3, session.MinionLevel(zombie));
        Assert.Equal(70, session.MinionLife(zombie));
    }

    [Fact]
    public void Raise_Zombie_without_a_corpse_raises_nothing_and_costs_nothing()
    {
        var session = Session([RaiseZombie], [Monster("Metadata/Monsters/Live", 1735, 260, 30)]);

        session.Handle(Use(Slot0, 8, 0), 0);
        session.Tick(0.5);

        Assert.Empty(session.MinionIds);
        Assert.Equal(200, session.PlayerMana);
    }

    [Fact]
    public void The_minion_types_are_registered_on_entering_at_the_gems_minion_level()
    {
        var table = new Poe2Gems([RaiseZombie, Warriors], []);
        int[] gems = [Poe2Gems.Encode(494, 1, 0), Poe2Gems.Encode(4289, 1, 1)];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: [Monster("Metadata/Monsters/Live", 1735, 260, 30)], gems: gems, gemTable: table) { MinionOf = MinionOf };

        var entered = session.Handle(AreaGenerated, 0);

        Assert.Contains(InstanceProtocolPoe2.MonsterTypes([(1735, 2), (1661, 3), (1653, 2)]), entered);
    }

    [Fact]
    public void Skeletal_Warriors_come_out_with_no_Spirit_and_come_back_after_their_resummon_time()
    {
        var session = Session([Warriors], [Monster("Metadata/Monsters/Live", 1735, 300, 30)]);

        session.Tick(0.1);
        session.Tick(0.7);

        Assert.Equal(2, session.MinionsOf(Slot0).Count);                                   // skill_desired_initial_amount
        Assert.Equal(0, session.SpiritReserved);                                           // the first two are free
        Assert.Equal([Slot0], session.ActivePersistent);
    }

    static byte[] Out(InstanceSessionPoe2 s, InstanceGemsPoe2.DeployedChange change, uint number, uint minion) =>
        InstanceGemsPoe2.ActorDeployed(s.PlayerId, [new(change, number, minion, Slot0, 10966, 9)]);

    // The client's panel counts them (0x1421b0eb0) against the skill's switch: none counted read as "Not enough Spirit".
    [Fact]
    public void The_client_is_told_which_minions_a_persistent_skill_has_out()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100 || GameServer.Core.Protocol.Poe2Build.Is101) return;   // 1.0.1: MinionCountPoe2Tests
        var gem = Warriors with { Effect = Warriors.Effect with { Action = 10966, MinionType = 9 } };
        var session = Session([gem], [Monster("Metadata/Monsters/Live", 1735, 203, 5000, damage: 100)], life: 5000);

        var sent = session.Tick(0.1).Concat(session.Tick(0.7)).ToList();
        uint[] first = [.. session.MinionsOf(Slot0)];
        Assert.Equal(2, first.Length);
        Assert.Contains(Out(session, InstanceGemsPoe2.DeployedChange.Add, 1, first[0]), sent);
        Assert.Contains(Out(session, InstanceGemsPoe2.DeployedChange.Add, 2, first[1]), sent);
        Assert.Contains(InstanceProtocolPoe2.SkillList([(Slot0, 0)], merge: true, _ => new(2, 2, 2)), sent);

        // One that died keeps its place for the one that comes back.
        double t = 0.7;
        sent.Clear();
        while (session.MinionsOf(Slot0).All(first.Contains) && t < 60) sent.AddRange(session.Tick(t += 0.05));
        uint back = session.MinionsOf(Slot0).First(id => !first.Contains(id));
        Assert.Contains(sent, m => m.SequenceEqual(Out(session, InstanceGemsPoe2.DeployedChange.Replace, 1, back))
            || m.SequenceEqual(Out(session, InstanceGemsPoe2.DeployedChange.Replace, 2, back)));

        var off = session.Handle(Switch(Slot0, 0, 0, 0), t);
        Assert.Empty(session.MinionsOf(Slot0));
        Assert.Equal(2, off.Count(m => m.Length == Out(session, InstanceGemsPoe2.DeployedChange.Remove, 1, back).Length
            && Id(m) == InstanceProgressionPoe2.ComponentUpdateId && m[^1] == (byte)InstanceGemsPoe2.DeployedChange.Remove));
    }

    [Fact]
    public void A_persistent_skill_needs_the_Spirit_it_reserves()
    {
        var none = Session([Arsonists], [Monster("Metadata/Monsters/Live", 1735, 300, 30)]);
        none.Tick(0.1);
        none.Tick(0.5);
        Assert.Empty(none.MinionIds);

        var session = Session([Arsonists, HeraldOfAsh], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 100);
        var sent = session.Tick(0.1).Concat(session.Tick(0.5)).ToList();

        Assert.Equal([Slot0], session.ActivePersistent);                                    // 90; the herald's 30 does not fit
        Assert.Equal(90, session.SpiritReserved);
        Assert.Single(session.MinionsOf(Slot0));
        Assert.Contains(InstanceCombatPoe2.StatsUpdate(session.PlayerId,
            InstanceSessionPoe2.SpiritStats(100, 90)), sent);
    }

    // Build 27491293 drops every attack, spell and roll of a player whose own stats hold a skill's cost, spirit_reservation.
    [Fact]
    public void The_Spirit_reserved_is_not_sent_as_a_skills_own_cost()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var session = Session([HeraldOfAsh], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 100);

        var sent = session.Tick(0.1).Concat(session.Tick(0.6)).ToList();

        Assert.Equal(30, session.SpiritReserved);
        Assert.Contains(InstanceCombatPoe2.StatsUpdate(session.PlayerId, [(Poe2Build.Stat(0x3deb), 100), (Poe2Build.Is101 ? 0x6f77u : 0x6f73u, 30)]), sent);     // spirit, spirit_reserved
        Assert.DoesNotContain(InstanceCombatPoe2.StatsUpdate(session.PlayerId, [(Poe2Build.Stat(0x3deb), 100), (Poe2Build.Stat(0x3dfd), 30)]), sent);
    }

    // C→S 0x67 as the client writes it (0x14215fd90): the skill's entry, here with its two optional bytes absent.
    static byte[] Switch(uint skill, byte set1, byte set2, byte set3) =>
        Convert.FromHexString($"006700{skill:X8}0000000000000000" + $"00{set1:X2}{set2:X2}{set3:X2}" + new string('0', 96));

    static byte[] Told(uint skill, bool on) => InstanceProtocolPoe2.SkillList([(skill, 0)], merge: true,
        _ => on ? InstanceProtocolPoe2.SkillSwitch.On : default);

    // The client's pools, the skill's switch and its buff: what its skill panel shows a persistent skill by.
    [Fact]
    public void A_herald_reserves_from_both_weapon_sets_pools_and_shows_as_switched_on()
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var herald = HeraldOfAsh with { Effect = HeraldOfAsh.Effect with { Action = 31276 } };
        var session = Session([herald], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 100);
        session.Buffs = new Poe2Buffs([new("herald_of_ash", 343, false, null, 0, false, [])]);

        var on = session.Tick(0.1).Concat(session.Tick(0.6)).ToList();

        Assert.Contains(InstanceCombatPoe2.SpiritReservation(session.PlayerId, 0, 30), on);
        Assert.Contains(InstanceCombatPoe2.SpiritReservation(session.PlayerId, 1, 30), on);
        // Client 1.0.1's first bar has the first gem's skill on Q and the gamepad's Y: slots 3 and 18.
        Assert.Contains(InstanceProtocolPoe2.SkillList([(Slot0, Poe2Build.Is101 ? 1ul << 3 | 1ul << 18 : 0ul)], merge: true, _ => InstanceProtocolPoe2.SkillSwitch.On), on);
        Assert.Contains(on, m => Id(m) == InstanceBuffsPoe2.AddBuffId && Convert.ToHexString(m).Contains("7A2C" + Slot0.ToString("X8")));   // 31276, the skill

        var off = session.Handle(Switch(Slot0, 0, 0, 0), 0.7);
        Assert.Empty(session.ActivePersistent);
        Assert.Contains(InstanceCombatPoe2.SpiritReservation(session.PlayerId, 0, 0), off);
        Assert.Contains(off, m => Id(m) == InstanceBuffsPoe2.RemoveBuffId);
        Assert.DoesNotContain(off, m => Id(m) == InstanceProtocolPoe2.SkillListId);          // the client set its own entry
        for (int i = 1; i <= 40; i++) session.Tick(0.7 + i * 0.05);
        Assert.Empty(session.ActivePersistent);

        session.Handle(Switch(Slot0, 1, 1, 1), 3);
        Assert.Equal([Slot0], session.ActivePersistent);
        Assert.Empty(session.Handle(Switch(Slot0, 1, 1, 1), 3.1));                           // another setting of the entry
        Assert.Equal([Slot0], session.ActivePersistent);
    }

    // C→S 0x67 with the entry's weapon sets (+0xa), as an ordinary skill's boxes write them.
    static byte[] Sets(uint skill, byte sets) => Convert.FromHexString($"006700{skill:X8}0000000000000000{sets:X2}000000" + new string('0', 96));

    // The weapon sets (+0xa) and the switch (+0xb) the skill lists sent last gave a skill.
    static string? Entry(IEnumerable<byte[]> sent, uint skill)
    {
        string? found = null;
        foreach (var m in sent.Where(m => Id(m) == InstanceProtocolPoe2.SkillListId))
            for (int at = 5; at < m.Length; at += 4 + 1 + 5 + 2 + 1 + 3 + 48)
                if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at)) == skill) found = $"{m[at + 12]} {m[at + 13]}{m[at + 14]}{m[at + 15]}";
        return found;
    }

    // Without a weapon set in its entry the client's gem panel disables a skill's icon: "Not usable with current Weapon Set
    // settings" (0x140be04f0). A save from before the sets were kept has none, or only the persistent skills' switches.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_skill_starts_with_all_weapon_sets_whatever_the_save_has(bool withSwitches)
    {
        var session = Session([RaiseZombie, HeraldOfAsh], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 100,
            switches: withSwitches ? [0x100] : null, enter: false);

        var sent = session.Handle(AreaGenerated, 0).Concat(session.Tick(0.6)).ToList();

        Assert.Equal("7 000", Entry(sent, Slot0));
        Assert.Equal(withSwitches ? "7 000" : "7 111", Entry(sent, Slot1));
        Assert.Equal("7 000", Entry(sent, 0x20002909));                                      // walking, a skill without a gem
    }

    [Fact]
    public void A_herald_switched_off_can_be_switched_on_again_by_the_panels_icon()
    {
        var session = Session([HeraldOfAsh], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 100);
        session.Tick(0.6);

        // The panel's right click clears the three switches of the entry the client has (0x1424f8600) and leaves its sets.
        session.Handle(Convert.FromHexString($"006700{Slot0:X8}000000000000000007000000" + new string('0', 96)), 0.7);
        Assert.Empty(session.ActivePersistent);
        // What the server sends of it next, here for a key of the bar, keeps the icon usable.
        Assert.Equal("7 000", Entry(session.Handle(Convert.FromHexString("005C0003" + Slot0.ToString("X8")), 0.8), Slot0));

        session.Handle(Convert.FromHexString($"006700{Slot0:X8}000000000000000007010101" + new string('0', 96)), 2);
        Assert.Equal([Slot0], session.ActivePersistent);
    }

    [Fact]
    public void A_skill_the_player_ties_to_one_weapon_set_stays_so_in_the_next_area()
    {
        IReadOnlyList<int>? saved = null;
        InstanceSessionPoe2 Enter(out List<byte[]> sent)
        {
            var s = Session([RaiseZombie, HeraldOfAsh], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 100,
                switches: saved, onSwitches: list => saved = list, enter: false);
            sent = [.. s.Handle(AreaGenerated, 0), .. s.Tick(0.6)];
            return s;
        }

        var first = Enter(out _);
        Assert.Equal([0x107], saved);
        Assert.Empty(first.Handle(Sets(Slot0, 1), 1));                                       // set II's box cleared
        Assert.Equal([0x030, 0x107], saved!.Order());
        Assert.Equal("1 000", Entry(first.Handle(Convert.FromHexString("005C0003" + Slot0.ToString("X8")), 1.1), Slot0));

        var second = Enter(out var sent);
        Assert.Equal("1 000", Entry(sent, Slot0));
        Assert.Equal([Slot1], second.ActivePersistent);
        second.Handle(Sets(Slot0, 7), 1);                                                    // ticked again
        Assert.Equal([0x107], saved);
        Enter(out sent);
        Assert.Equal("7 000", Entry(sent, Slot0));
    }

    // Each area is a new session, which the client takes the switches from.
    [Fact]
    public void The_players_switches_are_kept_for_the_next_area_and_per_weapon_set()
    {
        IReadOnlyList<int>? saved = null;
        var other = Gem(543, "HeraldOfIcePlayer", new Poe2Gems.Combat(0, 0, []) { Spirit = 30 });
        InstanceSessionPoe2 Enter(byte set = 0)
        {
            var s = Session([HeraldOfAsh, other], [Monster("Metadata/Monsters/Live", 1735, 300, 30)],
                switches: saved, onSwitches: list => saved = list, weaponSet: set);
            s.BonusSpirit = 100;                                                             // a swap reckons the gear's again
            s.Tick(0.1);
            s.Tick(0.6);
            return s;
        }

        var first = Enter();                                                                 // an older save has none: both go on
        Assert.Equal([Slot0, Slot1], first.ActivePersistent);
        Assert.Equal([0x007, 0x107], saved);

        first.Handle(Switch(Slot0, 0, 0, 0), 0.7);                                           // off for both
        var sent = first.Handle(Switch(Slot1, 1, 0, 1), 0.8);                                // off for set II only
        Assert.Equal([0x000, 0x105], saved);
        Assert.Equal([Slot1], first.ActivePersistent);
        if (GameServer.Core.Protocol.Poe2Build.Is100)
        {
            Assert.Contains(InstanceCombatPoe2.SpiritReservation(first.PlayerId, 0, 30), sent);
            Assert.Contains(InstanceCombatPoe2.SpiritReservation(first.PlayerId, 1, 0), sent);
        }

        first.Handle(SetTwo, 0.9);
        first.Tick(1);
        Assert.Empty(first.ActivePersistent);
        first.Handle(SetOne, 1.1);
        first.Tick(1.2);
        Assert.Equal([Slot1], first.ActivePersistent);

        Assert.Equal([Slot1], Enter().ActivePersistent);
        var second = Enter(1);
        Assert.Empty(second.ActivePersistent);
        second.Handle(Switch(Slot0, 0, 1, 0), 0.7);
        Assert.Equal([Slot0], second.ActivePersistent);
        Assert.Equal([0x002, 0x105], saved);
    }

    // The client lets no skill be switched on without its Spirit, so one refused was never chosen.
    [Fact]
    public void A_herald_that_did_not_fit_stays_off_when_the_Spirit_is_free_again()
    {
        var other = Gem(543, "HeraldOfIcePlayer", new Poe2Gems.Combat(0, 0, []) { Spirit = 30 });
        var session = Session([HeraldOfAsh, other], [Monster("Metadata/Monsters/Live", 1735, 300, 30)], spirit: 30);
        session.Tick(0.1);
        session.Tick(0.6);
        Assert.Equal([Slot0], session.ActivePersistent);

        Assert.Equal([Told(Slot1, false)], session.Handle(Switch(Slot1, 1, 1, 1), 0.7));      // refused: its switch is put back
        session.Handle(Use(Slot1, 0, 0), 0.8);
        session.Handle(Use(Slot0, 0, 0), 0.9);                                               // the first off by hand
        for (int i = 1; i <= 40; i++) session.Tick(0.9 + i * 0.05);
        Assert.Empty(session.ActivePersistent);

        session.Handle(Switch(Slot1, 1, 1, 1), 3);
        Assert.Equal([Slot1], session.ActivePersistent);
    }

    // The client reads spirit_reservation as a skill's own cost, and a skill without it has the player's: with it on the
    // player the dodge roll cost Spirit and did not roll. The player's total is spirit_reserved.
    [Fact]
    public void The_players_reserved_spirit_is_not_a_cost_of_its_skills()
    {
        if (!Poe2Build.Is100) return;      // before 1.0 it is the only key there is
        var stats = InstanceSessionPoe2.SpiritStats(200, 60);
        Assert.Equal((InstanceSessionPoe2.SpiritKey, 200), stats[0]);
        Assert.DoesNotContain(stats, s => s.Key == Poe2Build.Stat(0x3dfd));
        Assert.Equal([(Poe2Build.Is101 ? 0x6f77u : 0x6f73u, 60)], stats.Skip(1));
    }

    [Fact]
    public void A_persistent_minion_killed_comes_back_after_its_resummon_time()
    {
        // A strong zombie next to where the warriors appear.
        var session = Session([Warriors], [Monster("Metadata/Monsters/Live", 1735, 203, 5000, damage: 100)], life: 5000);
        var first = session.Tick(0.1).Concat(session.Tick(0.7)).ToList();
        Assert.Equal(2, session.MinionsOf(Slot0).Count);
        double died = -1;
        var later = new List<(double At, byte[] Message)>();
        for (int i = 1; i <= 500; i++)
        {
            double t = 0.7 + i * 0.05;
            foreach (var m in session.Tick(t)) later.Add((t, m));
            if (died < 0 && session.MinionsOf(Slot0).Count < 2) died = t;
        }

        Assert.True(died > 0, "the zombie killed a warrior");
        var creates = later.Where(m => Id(m.Message) == InstanceProtocolPoe2.CreateObjectId).ToList();
        Assert.NotEmpty(creates);                                                           // summoned again
        Assert.True(creates[0].At >= died + 12 - 0.06, $"after 12 s: died {died}, back at {creates[0].At}");
    }

    [Fact]
    public void A_Skeletal_Arsonist_attacks_from_range()
    {
        var session = Session([Arsonists], [Monster("Metadata/Monsters/Live", 1735, 225, 1000, damage: 1)], spirit: 90);
        session.Tick(0.1);
        session.Tick(0.5);
        uint arsonist = session.MinionsOf(Slot0).Single();

        var sent = Enumerable.Range(11, 60).SelectMany(i => session.Tick(i * 0.05)).ToList();

        Assert.Contains(sent, m => Id(m) == InstanceSkillsPoe2.ActionHitId && (uint)(m[2] << 24 | m[3] << 16 | m[4] << 8 | m[5]) == arsonist);
        Assert.True(session.MonsterLife(0) < 1000);
    }

    [Fact]
    public void Enfeeble_lands_after_its_delay_on_the_monsters_in_its_area_and_weakens_their_hits()
    {
        var shown = new List<(uint Id, string Buff, int Ms)>();
        var session = Session([Enfeeble], [Monster("Metadata/Monsters/Near", 1735, 204, 100, damage: 10),
            // Far: out of the 15-unit area (13.8 cells, AreaCells) even after walking toward the player for the delay.
            Monster("Metadata/Monsters/Far", 1735, 300, 100, damage: 10)], life: 1000,
            buff: (id, buff, ms) => { shown.Add((id, buff, ms)); return [0xff]; });

        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(1.0);
        Assert.Empty(session.MonsterDebuffs(0, 1.0));
        session.Tick(1.6);

        Assert.Equal(["EnfeeblePlayer"], session.MonsterDebuffs(0, 1.6));
        Assert.Empty(session.MonsterDebuffs(1, 1.6));
        var (shownOn, shownBuff, shownMs) = shown.Single();
        Assert.Equal((session.MonsterId(0), "curse_enfeeble"), (shownOn, shownBuff));
        Assert.InRange(shownMs, 5800, 6000);                                                // the 6 s left from its landing
        Assert.Equal(0.8, session.MonsterDamageMore(0, 2), 3);
        Assert.Empty(session.MonsterDebuffs(0, 7.6));                                      // its 6 s
    }

    // skill_curses_cannot_apply_to_targets_above_level: 20 at gem level 1, 78 at 17 and 0 from 18 on, where nothing limits it.
    [Theory]
    [InlineData(20, 20, true)]
    [InlineData(20, 21, false)]
    [InlineData(0, 85, true)]
    public void A_curse_takes_monsters_up_to_its_level_and_all_of_them_without_one(int limit, int level, bool taken)
    {
        var combat = Enfeeble.Levels[0].Combat!;
        var gem = Enfeeble with { Levels = [Enfeeble.Levels[0] with { Combat = combat with {
            Stats = new Dictionary<string, int>(combat.Stats!) { ["skill_curses_cannot_apply_to_targets_above_level"] = limit } } }] };
        var session = Session([gem], [Monster("Metadata/Monsters/Near", 1735, 204, 100) with { Level = (byte)level }]);

        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(1.6);

        Assert.Equal(taken, session.MonsterDebuffs(0, 1.6).Count > 0);
    }

    // Without a test delegate the curse goes through K0's buff engine (ApplyBuff): kept on the monster, sent when
    // data/poe2/buffs.json has its row.
    [Fact]
    public void A_curse_is_kept_as_the_engines_buff_on_the_monster()
    {
        var session = Session([Enfeeble], [Monster("Metadata/Monsters/Near", 1735, 204, 100)]);

        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(1.6);

        Assert.Single(session.BuffsOn(session.MonsterId(0)));
    }

    [Fact]
    public void Temporal_Chains_slows_and_a_new_curse_replaces_it()
    {
        var session = Session([TemporalChains, Enfeeble], [Monster("Metadata/Monsters/Near", 1735, 204, 100)]);

        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(1.6);
        Assert.Equal(0.6, session.MonsterActionSpeed(0, 1.6), 3);
        session.Handle(Use(Slot1, 4, 0), 2);
        session.Tick(3.6);

        Assert.Equal(["EnfeeblePlayer"], session.MonsterDebuffs(0, 3.6));                   // one curse per monster
        Assert.Equal(1, session.MonsterActionSpeed(0, 3.6), 3);
    }

    [Fact]
    public void A_monster_is_never_slowed_below_a_quarter_of_its_speed()
    {
        // KeywordPopups row 97 (Slow).
        var slow = Gem(502, "TemporalChainsPlayer", new Poe2Gems.Combat(0, 0, [], Mana: 41)
        {
            Stats = new Dictionary<string, int> { ["base_skill_effect_duration"] = 6000, ["active_skill_base_area_of_effect_radius"] = 15,
                ["base_skill_debuff_action_speed_+%_final_to_inflict"] = -80 },
        });
        var session = Session([slow], [Monster("Metadata/Monsters/Near", 1735, 204, 100)]);
        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(0.1);
        Assert.Equal(["TemporalChainsPlayer"], session.MonsterDebuffs(0, 0.2));
        Assert.Equal(0.25, session.MonsterActionSpeed(0, 0.2), 9);
    }

    [Fact]
    public void The_Infernal_Hounds_burn_builds_up_no_stun()
    {
        var gem = Gem(515, "SummonInfernalHoundPlayer", new Poe2Gems.Combat(0, 0, [], MinionLevel: 2) { Spirit = 30 }, minion: true);
        var session = Session([gem], [Monster("Metadata/Monsters/Live", 1735, 208, 1000, damage: 1)], spirit: 30);
        for (double t = 0.1; t < 3; t += 0.1) session.Tick(t);
        Assert.Single(session.MinionsOf(Slot0));
        Assert.True(session.MonsterLife(0) < 1000);                                         // only its burn: it has no attack
        Assert.Equal(0, session.MonsterStunShare(0));
    }

    // 25 units of radius; four times the area makes it twice as wide.
    [Fact]
    public void Minions_with_more_area_burn_monsters_further_away()
    {
        int Burnt(int area)
        {
            var gem = Gem(515, "SummonInfernalHoundPlayer", new Poe2Gems.Combat(0, 0, [], MinionLevel: 2) { Spirit = 30 }, minion: true);
            var session = Session([gem], [.. Enumerable.Range(0, 60).Select(k => Monster("Metadata/Monsters/Live", 1735, 202 + k, 100_000))], spirit: 30);
            session.BonusPlayerStats["minion_skill_area_of_effect_+%"] = area;
            for (double t = 0.1; t < 0.6; t += 0.1) session.Tick(t);
            return Enumerable.Range(0, 60).Count(i => session.MonsterLife(i) < 100_000);
        }
        double plain = Burnt(0), wide = Burnt(300);   // twice the radius
        Assert.True(plain > 3);
        Assert.InRange(wide - plain, InstanceSessionPoe2.AreaCells(25) - 2, InstanceSessionPoe2.AreaCells(25) + 2);
    }

    [Fact]
    public void Flammability_makes_fire_hits_deal_more()
    {
        var session = Session([Flammability, DetonateDead],
            [Monster("Metadata/Monsters/Near", 1735, 204, 1000), Monster("Metadata/Monsters/Corpse", 1736, 205, 0)]);

        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(0.1);
        Assert.Equal(1.23, session.MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 0.2), 3);
        Assert.Equal(1, session.MonsterTakenMore(0, Poe2SkillKinds.Element.Cold, 0.2), 3);

        session.Handle(Use(Slot1, 5, 0), 1);
        session.Tick(1.5);
        session.Tick(2);

        // Detonate Dead: 20 fire, and the corpse's 5 % (no life: 0) → 20 × 1.23.
        Assert.Equal(1000 - 25, session.MonsterLife(0));
    }

    [Fact]
    public void Bone_Offering_impales_a_skeleton_and_shields_the_other_minions()
    {
        var session = Session([Warriors, BoneOffering], [Monster("Metadata/Monsters/Live", 1735, 300, 30)]);
        session.Tick(0.1);
        session.Tick(0.7);
        var before = session.MinionsOf(Slot0);

        session.Handle(Use(Slot1, 0, 0), 1);
        Assert.Equal(before.Count, session.MinionsOf(Slot0).Count);                         // at the cast's contact
        Assert.Equal(175, session.PlayerMana);
        session.Tick(2);

        Assert.Single(session.MinionsOf(Slot0));                                            // one impaled
    }

    [Fact]
    // "enemies you sufficiently Overkill with non-Herald Attacks" (ActiveSkills herald_of_ash): not with a spell. The rest is in
    // HeraldsPoe2Tests.
    public void Herald_of_Ash_takes_no_spells_kill()
    {
        var session = Session([HeraldOfAsh, DetonateDead],
            [Monster("Metadata/Monsters/Weak", 1735, 204, 4), Monster("Metadata/Monsters/Next", 1735, 205, 1000),
             Monster("Metadata/Monsters/Corpse", 1736, 204, 0, y: 201)], spirit: 30);
        session.Tick(0.1);
        Assert.Equal(30, session.SpiritReserved);

        session.Handle(Use(Slot1, 4, 0), 1);
        session.Tick(1.5);
        session.Tick(2);                                                                    // 20 on a 4-life monster: 16 overkill
        Assert.Equal(0, session.MonsterLife(0));
        int after = session.MonsterLife(1);
        for (int i = 1; i <= 8; i++) session.Tick(2 + i * 0.5);

        Assert.Equal(after, session.MonsterLife(1));
    }

    [Fact]
    public void Infernal_Cry_taunts_and_empowers_the_next_attack()
    {
        var session = Session([InfernalCry], [Monster("Metadata/Monsters/Near", 1735, 203, 100)]);

        session.Handle(Use(Slot0, 0, 0), 0);

        Assert.Equal(1, session.EmpoweredAttacks);
        Assert.Equal(181, session.PlayerMana);
    }

    // Skeletal Arsonists (90) in the first slot and Herald of Ash (30) in the second, on a sceptre's 100 Spirit and `own`
    // that stays: both on by 0.8 s.
    static InstanceSessionPoe2 BothOn(int own, Poe2Monster[]? monsters = null, List<string>? hidden = null, uint life = 58)
    {
        var session = Session([Arsonists, HeraldOfAsh], monsters ?? [Monster("Metadata/Monsters/Live", 1735, 300, 30)],
            life: life, buff: (_, _, _) => [0xff], items: [WornSceptre]);
        session.BonusSpirit = own;
        session.BuffRemovedMessage = (_, buff) => { hidden?.Add(buff); return [0xfe]; };
        session.Tick(0.1);
        session.Tick(0.6);
        session.Tick(0.8);
        Assert.Equal([Slot0, Slot1], session.ActivePersistent);
        Assert.Equal(120, session.SpiritReserved);
        Assert.Single(session.MinionsOf(Slot0));
        return session;
    }

    static byte[] Spirit(InstanceSessionPoe2 session, int maximum, int reserved) => InstanceCombatPoe2.StatsUpdate(session.PlayerId,
        InstanceSessionPoe2.SpiritStats(maximum, reserved));

    // SKILL-12: the skills keep their Spirit in slot order, each while its cost fits in what the lower slots leave.
    [Theory]
    [InlineData(20, false, false, 0)]
    [InlineData(30, false, true, 30)]
    [InlineData(89, false, true, 30)]
    [InlineData(90, true, false, 90)]
    [InlineData(119, true, false, 90)]
    [InlineData(120, true, true, 120)]
    public void Losing_a_sceptres_Spirit_keeps_only_the_skills_that_still_fit(int own, bool arsonists, bool herald, int reserved)
    {
        var hidden = new List<string>();
        var session = BothOn(own, hidden: hidden);
        uint arsonist = session.MinionsOf(Slot0).Single();

        session.Handle(SetTwo, 0.85);
        var sent = session.Tick(0.9);                                                       // the next frame, not the next check

        Assert.Equal(own, session.SpiritMaximum);
        Assert.Equal(new[] { Slot0, Slot1 }.Where((_, i) => i == 0 ? arsonists : herald), session.ActivePersistent);
        Assert.Equal(reserved, session.SpiritReserved);
        Assert.Equal(arsonists ? [arsonist] : [], session.MinionsOf(Slot0));
        Assert.Equal(herald ? [] : ["herald_of_ash"], hidden);
        if (reserved < 120) Assert.Contains(Spirit(session, own, reserved), sent);

        for (int i = 1; i <= 400; i++)
        {
            Assert.DoesNotContain(session.Tick(0.9 + i * 0.05), m => m.SequenceEqual(Spirit(session, own, reserved)));   // settled
            Assert.Equal(reserved, session.SpiritReserved);
            Assert.Equal(arsonists ? [arsonist] : [], session.MinionsOf(Slot0));
        }
    }

    [Fact]
    public void A_minion_waiting_to_come_back_stays_gone_without_its_Spirit()
    {
        // A zombie next to the player kills the arsonist: its resummon is due 12 s later, before the zombie has killed the
        // player (whose life the swap brings back to the sheet's).
        var session = BothOn(20, [Monster("Metadata/Monsters/Live", 1735, 203, 5000, damage: 1)], life: 50000);
        double t = 0.8;
        while (session.MinionsOf(Slot0).Count > 0 && t < 100) session.Tick(t += 0.05);
        Assert.Empty(session.MinionsOf(Slot0));
        Assert.Equal([Slot0, Slot1], session.ActivePersistent);

        session.Handle(SetTwo, t);

        for (int i = 1; i <= 260; i++)                                                      // 13 s
        {
            session.Tick(t + i * 0.05);
            Assert.Empty(session.MinionsOf(Slot0));
        }
        Assert.True(session.PlayerLife > 0, "a dead player's minions do not come back anyway");
        Assert.Equal(0, session.SpiritReserved);
    }

    [Fact]
    public void The_Spirit_coming_back_switches_each_skill_on_once_but_not_one_switched_off_by_hand()
    {
        var session = BothOn(20);
        session.Handle(Use(Slot1, 0, 0), 0.85);                                             // the herald off by hand
        Assert.Equal([Slot0], session.ActivePersistent);

        double t = 1;
        for (int round = 0; round < 3; round++)
        {
            session.Handle(SetTwo, t);
            for (int i = 1; i <= 30; i++) session.Tick(t += 0.05);
            Assert.Empty(session.ActivePersistent);
            Assert.Empty(session.MinionsOf(Slot0));
            session.Handle(SetOne, t);
            for (int i = 1; i <= 30; i++) session.Tick(t += 0.05);
            Assert.Equal([Slot0], session.ActivePersistent);
            Assert.Equal(90, session.SpiritReserved);
            Assert.Single(session.MinionsOf(Slot0));
        }

        session.Handle(Use(Slot1, 0, 0), t);                                                // and on again by hand
        Assert.Equal([Slot0, Slot1], session.ActivePersistent);
        Assert.Equal(120, session.SpiritReserved);
    }

    [Theory]
    [InlineData(20, true)]                                                                  // 90 + 30 still fit in 120
    [InlineData(19, false)]                                                                 // 119: the herald in the later slot goes
    public void A_gem_level_that_costs_more_Spirit_is_reserved_at_its_new_cost(int own, bool herald)
    {
        var combat = Arsonists.Levels[0].Combat!;
        var gem = Arsonists with { Levels = [new(1, 1, [1], combat with { Spirit = 60 }), new(2, 2, [2], combat with { MinionLevel = 7 })] };
        var session = Session([gem, HeraldOfAsh], [Monster("Metadata/Monsters/Live", 1735, 300, 30)],
            items: [WornSceptre, new SavedItem(1, 0, 0, UncutTwo.Hash, 1)]);
        session.BonusSpirit = own;
        session.Tick(0.1);
        session.Tick(0.6);
        Assert.Equal(90, session.SpiritReserved);

        var uncut = session.MainInventory.Single();
        Assert.NotEmpty(session.Handle(Convert.FromHexString("006000" + 1.ToString("X8") + uncut.Id.ToString("X8") + 63.ToString("X8")
            + session.SkillSlots.Single(s => s.X == 0).Id.ToString("X8") + "FF"), 0.7));
        session.Tick(1.2);

        Assert.Equal(herald ? [Slot0, Slot1] : [Slot0], session.ActivePersistent);
        Assert.Equal(herald ? 120 : 90, session.SpiritReserved);
        Assert.Equal(7, session.MinionLevel(Assert.Single(session.MinionsOf(Slot0))));
    }

    // SKILL-11: level 2 of the gem raises a level 7 arsonist, at the same Spirit cost as level 1.
    static InstanceSessionPoe2 ArsonistSession(int level, bool available, out IReadOnlyList<byte[]> entered)
    {
        var first = Arsonists.Levels[0];
        var gem = Arsonists with { Levels = [first, new(2, 2, [2], first.Combat! with { MinionLevel = 7 })] };
        var table = new Poe2Gems([Warriors, gem], [UncutTwo]);
        int[] gems = [Poe2Gems.Encode(Warriors.Row, 1, 0)];
        if (level > 0) gems = [.. gems, Poe2Gems.Encode(gem.Row, level, 1)];
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 200, Skills: [.. InstanceGemsPoe2.Skills(table, gems)],
                Stats: [(InstanceSessionPoe2.SpiritKey, 100)]),
            gems: gems, gemTable: table, random: new Random(1), itemTypes: ItemTypes, items: [new SavedItem(1, 0, 0, UncutTwo.Hash, 1)])
        { MinionOf = (id, at) => !available && id == Arsonist && at == 7 ? null : MinionOf(id, at) };
        entered = session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0.1);
        session.Tick(0.6);
        return session;
    }

    [Theory]
    [InlineData(0, true)]   // cut into an empty slot
    [InlineData(1, true)]   // upgrade a live summon
    [InlineData(1, false)]  // the old level exists but the new one does not
    public void A_mid_area_summon_cut_or_upgrade_matches_fresh_entry(int level, bool available)
    {
        var session = ArsonistSession(level, available, out var entered);
        var warriors = session.MinionsOf(Slot0);
        Assert.Equal(2, warriors.Count);
        if (level == 0) Assert.Empty(session.MinionsOf(Slot1));
        else Assert.Equal(2, session.MinionLevel(Assert.Single(session.MinionsOf(Slot1))));

        var before = session.MinionsOf(Slot1);
        var uncut = session.MainInventory.Single();
        var request = level == 0 ? $"005F00{Arsonists.Row:X8}00000001{uncut.Id:X8}{InstanceGemsPoe2Tests.CutTail}"
            : $"00600000000001{uncut.Id:X8}0000003F{session.SkillSlots.Single(s => s.X == 1).Id:X8}FF";
        Assert.NotEmpty(session.Handle(Convert.FromHexString(request), 0.7));
        Assert.Empty(session.MainInventory);
        session.Tick(1.2);
        session.Tick(1.8);

        var fresh = ArsonistSession(2, available, out _);
        var current = session.MinionsOf(Slot1);
        if (available)
        {
            var id = Assert.Single(current);
            Assert.Equal(Arsonist, session.MinionVariety(id));
            Assert.Equal(7, session.MinionLevel(id));
            Assert.Equal(fresh.MinionLevel(Assert.Single(fresh.MinionsOf(Slot1))), session.MinionLevel(id));
        }
        else
        {
            // Who stands stays as it was, though nobody rises on entering anew (MinionGemChangesPoe2Tests has it with the real gems).
            Assert.Equal(before, current);
            Assert.Equal(2, session.MinionLevel(Assert.Single(current)));
            Assert.Equal(90, session.SpiritReserved);
            Assert.Empty(fresh.MinionsOf(Slot1));
            Assert.Equal(0, fresh.SpiritReserved);
        }
        if (available)
        {
            var types = level == 0 ? InstanceProtocolPoe2.MonsterTypes([(1653, 2), (1659, 7)])
                : InstanceProtocolPoe2.MonsterTypes([(1653, 2), (1659, 2), (1659, 7)]);
            Assert.Contains(types, entered);
        }
        if (available) Assert.Equal(fresh.SpiritReserved, session.SpiritReserved);
        session.Tick(15);  // past the old resummon delay
        Assert.Equal(current, session.MinionsOf(Slot1));
        Assert.Equal(warriors, session.MinionsOf(Slot0));
        if (available) return;

        // With the last of them the skill ends: no Spirit held, and none comes back.
        _ = ((IEnumerable<byte[]>)WornStats.Call(session, "HurtMinion", WornStats.Call(session, "FindMinion", current[0]), 1_000_000, 15.1)!).Count();
        session.Tick(16);
        session.Tick(40);
        Assert.Empty(session.MinionsOf(Slot1));
        Assert.Equal(0, session.SpiritReserved);
        Assert.Equal(warriors, session.MinionsOf(Slot0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unearth_after_an_upgrade_never_substitutes_the_players_crawler(bool available)
    {
        var first = Gem(3951, "UnearthPlayer", new(0, 0, [], MinionLevel: 4), minion: true);
        var gem = first with { Levels = [first.Levels[0], new(2, 2, [2], new(0, 0, [], MinionLevel: 7))] };
        var table = new Poe2Gems([gem], [UncutTwo]);
        int[] gems = [Poe2Gems.Encode(gem.Row, 1, 0)];
        Poe2Monster Crawler(byte level) => Monster(Poe2Monsters.UnearthMinion, 1706, 0, level * 10u, level: level);
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 200, Skills: [.. InstanceGemsPoe2.Skills(table, gems)]),
            monsters: [Monster("Metadata/Monsters/Zombies/Corpse", 1736, 210, 0)],
            gems: gems, gemTable: table, random: new Random(1), itemTypes: ItemTypes, items: [new SavedItem(1, 0, 0, UncutTwo.Hash, 1)],
            minion: Crawler(2), minionAt: level => !available && level == 7 ? null : Crawler(level));
        var entered = session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        var uncut = session.MainInventory.Single();
        Assert.NotEmpty(session.Handle(Convert.FromHexString($"00600000000001{uncut.Id:X8}0000003F{session.SkillSlots.Single().Id:X8}FF"), 0.1));
        session.Handle(Use(Slot0, 10, 0), 0.7);
        session.Tick(1.3);
        if (available)
        {
            var id = Assert.Single(session.MinionIds);
            Assert.Equal(7, session.MinionLevel(id));
            Assert.Equal(70, session.MinionLife(id));
            Assert.Contains(InstanceProtocolPoe2.MonsterTypes([(1736, 2), (1706, 2), (1706, 4), (1706, 7)]), entered);
        }
        else Assert.Empty(session.MinionIds);
    }

    [Fact]
    public void An_upgrade_during_a_staggered_summon_replaces_only_its_own_slots_queue()
    {
        var first = Warriors.Levels[0];
        var gem = Warriors with { Levels = [first, new(2, 2, [2], first.Combat! with { MinionLevel = 7 })] };
        var session = Session([gem, gem], [], items: [new SavedItem(1, 0, 0, UncutTwo.Hash, 1)]);
        session.Tick(0.1);
        var kept = Assert.Single(session.MinionsOf(Slot0));
        var replaced = Assert.Single(session.MinionsOf(Slot1));

        var uncut = session.MainInventory.Single();
        var target = session.SkillSlots.Single(s => s.X == 1);
        Assert.NotEmpty(session.Handle(Convert.FromHexString($"00600000000001{uncut.Id:X8}0000003F{target.Id:X8}FF"), 0.2));
        session.Tick(0.41);  // the old second warrior would now be due
        Assert.DoesNotContain(replaced, session.MinionIds);
        var raised = Assert.Single(session.MinionsOf(Slot1));
        Assert.Equal(7, session.MinionLevel(raised));
        session.Tick(0.8);
        session.Tick(15);
        Assert.Contains(kept, session.MinionsOf(Slot0));
        Assert.Contains(raised, session.MinionsOf(Slot1));
        Assert.Equal(2, session.MinionsOf(Slot0).Count);
        Assert.Equal(2, session.MinionsOf(Slot1).Count);
        Assert.All(session.MinionsOf(Slot0), id => Assert.Equal(2, session.MinionLevel(id)));
        Assert.All(session.MinionsOf(Slot1), id => Assert.Equal(7, session.MinionLevel(id)));
    }

    [Fact]
    public void The_kinds_cover_the_witchs_act_one_kit()
    {
        Assert.Equal(Poe2SkillKinds.Kind.CorpseMinion, Poe2SkillKinds.Of("RaiseZombiePlayer")!.Kind);
        Assert.Equal(Poe2SkillKinds.Kind.PersistentMinion, Poe2SkillKinds.Of("SummonSkeletalArsonistsPlayer")!.Kind);
        Assert.Equal(Poe2SkillKinds.Kind.Offering, Poe2SkillKinds.Of("BoneOfferingPlayer")!.Kind);
        Assert.Equal(Poe2SkillKinds.Kind.Curse, Poe2SkillKinds.Of("EnfeeblePlayer")!.Kind);
        Assert.Equal(Poe2SkillKinds.Kind.Curse, Poe2SkillKinds.Of("VulnerabilityPlayer")!.Kind);
        Assert.Null(Poe2SkillKinds.Of("UnearthPlayer"));                                    // its own path
        Assert.Equal(60, InstanceSessionPoe2.Reservation(Poe2SkillKinds.Of("SummonSkeletalWarriorsPlayer")!,
            Warriors.Levels[0].Combat! with { Stats = new Dictionary<string, int> { ["skill_desired_initial_amount"] = 3, ["first_X_minions_have_0_base_spirit_reservation"] = 2 } }));
    }

    [Fact]
    public void A_monster_over_a_curses_level_stays_free_beside_two_that_take_it()
    {
        var combat = Enfeeble.Levels[0].Combat!;
        var gem = Enfeeble with { Levels = [Enfeeble.Levels[0] with { Combat = combat with {
            Stats = new Dictionary<string, int>(combat.Stats!) { ["skill_curses_cannot_apply_to_targets_above_level"] = 20 } } }] };
        var session = Session([gem], [Monster("Metadata/Monsters/Over", 1735, 204, 100) with { Level = 21 },
            Monster("Metadata/Monsters/At", 1735, 205, 100) with { Level = 20 }, Monster("Metadata/Monsters/Under", 1735, 206, 100) with { Level = 19 }]);
        session.Handle(Use(Slot0, 4, 0), 0);
        session.Tick(1.6);
        Assert.Equal([0, 1, 1], Enumerable.Range(0, 3).Select(i => session.MonsterDebuffs(i, 1.6).Count));
        Assert.Equal([1, 0.8, 0.8], Enumerable.Range(0, 3).Select(i => Math.Round(session.MonsterDamageMore(i, 2), 3)));
        // And as their blows arrive: the same blow of 100 at a player, from each of them alone.
        int Blow(byte level)
        {
            var fight = Session([gem], [Monster("Metadata/Monsters/Near", 1735, 204, 100, damage: 100) with { Level = level }], life: 100000);
            fight.Handle(Use(Slot0, 4, 0), 0);
            for (double t = 0.05; t < 2; t += 0.05) fight.Tick(t);
            int life = fight.PlayerLife;
            for (double t = 2; t < 7 && fight.PlayerLife == life; t += 0.05) fight.Tick(t);
            return life - fight.PlayerLife;
        }
        Assert.Equal((80, 80, 100), (Blow(19), Blow(20), Blow(21)));
    }

    [Fact]
    public void A_replacing_curse_outlives_the_end_of_the_one_before()
    {
        var session = Session([TemporalChains, Enfeeble], [Monster("Metadata/Monsters/Near", 1735, 204, 100)]);
        session.Handle(Use(Slot0, 4, 0), 0);                       // lands at 1.5 s
        for (double t = 0.1; t < 4; t += 0.1) session.Tick(t);
        Assert.Equal(0.6, session.MonsterActionSpeed(0, 3.9), 3);
        session.Handle(Use(Slot1, 4, 0), 4);                       // lands at 5.5 s
        var end = new List<double>();
        for (double t = 4.1; t < 14; t += 0.1)
        {
            session.Tick(t);
            if (t > 5.7 && t < 11.4) Assert.Equal(("EnfeeblePlayer", 1.0), (Assert.Single(session.MonsterDebuffs(0, t)), Math.Round(session.MonsterActionSpeed(0, t), 3)));
            if (t > 11.7) Assert.Empty(session.MonsterDebuffs(0, t));
        }
    }

    [Fact]
    public void Two_uses_on_one_corpse_raise_one_zombie_and_cost_once()
    {
        var session = Session([RaiseZombie], [Monster("Metadata/Monsters/Corpse", 1736, 208, 0), Monster("Metadata/Monsters/Corpse", 1736, 260, 0)]);
        session.Handle(Use(Slot0, 8, 0), 0);
        for (double t = 0.1; t < 2; t += 0.1) session.Tick(t);
        int mana = session.PlayerMana;
        Assert.Single(session.MinionIds);
        session.Handle(Use(Slot0, 8, 0), 2);
        Assert.True(session.PlayerMana >= mana);
        for (double t = 2.1; t < 4; t += 0.1) session.Tick(t);
        Assert.Single(session.MinionIds);
        mana = session.PlayerMana;
        session.Handle(Use(Slot0, 60, 0), 4);
        Assert.InRange(mana - session.PlayerMana, 9, 10);
        for (double t = 4.1; t < 6; t += 0.1) session.Tick(t);
        Assert.Equal(2, session.MinionIds.Count);
    }

    [Fact]
    public void A_curse_that_lands_during_the_flight_counts_for_the_hit()
    {
        var bolt = SpellsPoe2Tests.SpellGem("FireballPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Fire"], 100,
            [new("FireballPlayer", ["base_is_projectile"], new() { ["base_skill_effect_duration"] = 4000 }, new() { ["spell_minimum_base_fire_damage"] = 100, ["spell_maximum_base_fire_damage"] = 100 }, new() { ["base_number_of_projectiles"] = 1 })]);
        // The bolt is released first; the curse lands on both sides of its arrival, on the far or the near monster.
        int Damage(double? curse, int x)
        {
            var session = Session([Flammability, bolt], [Monster("Metadata/Monsters/Far", 1735, 200 + x, 10000)]);
            session.Handle(Use(Slot1, x, 0), 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);
            for (double t = 0.02; t < 3; t += 0.02)
            {
                if (curse is { } at && t >= at) { session.Handle(Use(Slot0, x, 0), t); session.Handle(InstanceCombatPoe2Tests.Release, t); curse = null; }
                session.Tick(t);
            }
            return 10000 - session.MonsterLife(0);
        }
        int plain = Damage(null, 90), during = Damage(0.2, 90), after = Damage(2.5, 90);
        Assert.Equal(100, plain);
        Assert.Equal(123, during);
        Assert.Equal(plain, after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_curse_over_a_mixed_pack_takes_the_susceptible_one_only(bool reversed)
    {
        var hexproof = new Poe2MonsterRarity.Mod("Hexproof", 0x4001, "TBD", true, 1, ["Hexproof"], [("hexproof", 1, 1)], [("default", 1)], false);
        var table = new Poe2MonsterRarity.Table(new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>> { [MonsterRarity.Magic] = [] }, [hexproof], [], [], new Dictionary<string, IReadOnlyList<string>>());
        Poe2Monster[] pack = [Monster("Metadata/Monsters/Far", 1735, 230, 10000), Poe2MonsterRarity.With(Monster("Metadata/Monsters/Far", 1735, 234, 10000),
            Poe2MonsterRarity.Create(table, MonsterRarity.Magic, [new ItemMod(ModSection.Explicit, hexproof.Hash, [1])], []), visuals: false)];
        if (reversed) Array.Reverse(pack);
        int open = reversed ? 1 : 0, immune = 1 - open;
        var s = Session([Flammability], pack);
        Assert.Equal((1, 0), (s.MonsterCurseShare(open), s.MonsterCurseShare(immune)));
        foreach (double at in new[] { 0.0, 2.0 })                       // cast, then cast anew
        {
            s.Handle(Use(Slot0, 32, 0), at);
            s.Handle(InstanceCombatPoe2Tests.Release, at + 0.01);
            for (double t = at + 0.05; t < at + 1.9; t += 0.05) s.Tick(t);
            Assert.Single(s.BuffsOn(s.MonsterId(open)));
            Assert.Empty(s.BuffsOn(s.MonsterId(immune)));
            Assert.Equal(1.23, s.MonsterTakenMore(open, Poe2SkillKinds.Element.Fire, at + 1.9), 6);
            Assert.Equal(1, s.MonsterTakenMore(immune, Poe2SkillKinds.Element.Fire, at + 1.9), 6);
        }
    }

    [Fact]
    public void Bone_Offering_takes_the_other_skeleton_when_the_chosen_one_is_gone_before_the_contact()
    {
        (uint Offered, uint[] Left, int Mana, int Offerings, double Until, uint[] Shielded) Play(bool lost)
        {
            var shielded = new List<uint>();
            var session = Session([Warriors, BoneOffering], [Monster("Metadata/Monsters/Live", 1735, 300, 30)],
                buff: (id, buff, _) => { if (buff.Contains("offering")) shielded.Add(id); return null; });
            session.Tick(0.1);
            session.Tick(0.7);
            uint[] two = [.. session.MinionsOf(Slot0)];
            Assert.Equal(2, two.Length);
            session.Handle(Use(Slot1, 0, 0), 1);
            uint chosen = two[0];
            if (lost)
            {
                chosen = Play(false).Offered;
                Assert.Equal(2, session.MinionsOf(Slot0).Count);
                int k = session.MinionIds.ToList().IndexOf(chosen);
                foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(session, "Unsummon", k, 1.05, false)!) { }
                Assert.DoesNotContain(chosen, session.MinionsOf(Slot0));
            }
            for (double t = 1.1; t <= 2.5; t += 0.1) session.Tick(t);
            uint[] left = [.. session.MinionsOf(Slot0).Where(two.Contains)];
            var offerings = (System.Collections.IList)WornStats.Get(session, "_offerings")!;
            double until = offerings.Count == 0 ? 0 : (double)offerings[0]!.GetType().GetProperty("Until")!.GetValue(offerings[0])!;
            return (two.FirstOrDefault(m => !left.Contains(m) && !(lost && m == chosen)), left, session.PlayerMana, offerings.Count, until, [.. shielded.Distinct()]);
        }
        var plain = Play(false);
        var after = Play(true);
        Assert.Equal((after.Mana, after.Offerings, after.Until), (plain.Mana, 1, plain.Until));       // paid once, as long in both
        Assert.InRange(plain.Until, 9, 10);                                                           // 8 s from the contact
        Assert.Equal(plain.Left, plain.Shielded);                                                     // the other one is shielded
        Assert.Equal(Assert.Single(plain.Left), after.Offered);                                       // and is the one taken when the first is gone
        Assert.Empty(after.Left);
        Assert.Empty(after.Shielded);
    }
}
