using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Magic and rare monsters' mods on the server and their visuals (PORTING-POE2.md, wave 98): resistances,
/// curse and slow shares, stun threshold, the allied auras, the grounds on death and the trails, the glow buffs and the
/// rare's size, the data file's new fields, and the wider pool behind Game_POE2_MONSTER_MODS.</summary>
public class MonsterModsPoe2Tests
{
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));

    static Func<string, int> Stats(params (string Stat, int Value)[] s) =>
        stat => s.Where(x => x.Stat == stat).Sum(x => x.Value);

    // The mods as monster_mods.py writes them on build 26744644 (HASH16s from the data).
    static readonly Poe2MonsterRarity.Mod FireRes = new("MonsterFireResistance1", 0x1001, "of the Volcano", false, 1, ["FireResistance"],
        [("base_fire_damage_resistance_%", 50, 50), ("base_maximum_fire_damage_resistance_%", 10, 10)], [("default", 1)], false);
    static readonly Poe2MonsterRarity.Mod DamageAura = new("MonsterPhysicalDamageAura1", 10553, "TBD", true, 10, ["MonsterModSpecialAura"],
        [("physical_damage_+%", 40, 40)], [("magic", 0), ("default", 1)], true) { AuraBuff = "monster_aura_physical_damage", AuraRadius = 50 };
    static readonly Poe2MonsterRarity.Mod SpeedAura = new("MonsterIncreasedSpeedAura1", 0x2002, "TBD", true, 10, ["MonsterModSpecialAura"],
        [("attack_and_cast_speed_+%", 25, 25), ("base_movement_velocity_+%", 25, 25)], [("magic", 0), ("default", 1)], true);
    static readonly Poe2MonsterRarity.Mod TemporalAura = new("MonsterTemporalAura1", 0x2003, "TBD", true, 5, ["MonsterModSpecialAura"],
        [("action_speed_-%", 25, 25)], [("magic", 0), ("default", 1)], true) { AuraBuff = "archnemesis_time_bubble", AuraRadius = 32, AuraAllies = false };
    static readonly Poe2MonsterRarity.Mod HinderAura = new("MonsterHinderAura1", 6873, "TBD", true, 5, ["MonsterModSpecialAura"],
        [], [("magic", 0), ("default", 1)], true) { AuraBuff = "generic_buff_aura", AuraRadius = 36, AuraAllies = false };
    static readonly Poe2MonsterRarity.Mod Heated = new("MonsterBurningGroundOnDeath1", 20114, "Heated", true, 4, ["MonsterModGroundEffect"],
        [], [("default", 1)], true) { Monster = "Metadata/Monsters/MonsterMods/GroundOnDeath/BurningGroundDaemonParent" };
    static readonly Poe2MonsterRarity.Mod Flames = new("MonsterBurningGroundTrail1", 0x3003, "of Flames", false, 4, ["MonsterModGroundEffect"],
        [], [("default", 1)], true) { Monster = "Metadata/Monsters/Daemon/Archnemesis/FlameWalkerDaemon" };
    static readonly Poe2MonsterRarity.Mod Volatile = new("MonsterVolatilePlants1", 9823, "TBD", true, 1, ["MonsterVolatilePlants"],
        [], [("magic", 0), ("default", 1)], true) { Monster = "Metadata/Monsters/MonsterMods/VolatilePlants" };

    static Poe2MonsterRarity.Table Table() => new(
        new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>>
        {
            [MonsterRarity.Magic] = [("slow_potency_+%_final_from_rarity", -15), ("curse_effect_on_self_+%_final_from_rarity", -15),
                ("poise_threshold_+%_final_from_rarity", 26)],
            [MonsterRarity.Rare] = [("slow_potency_+%_final_from_rarity", -30), ("curse_effect_on_self_+%_final_from_rarity", -30),
                ("poise_threshold_+%_final_from_rarity", 125), ("base_actor_scale_+%", 10), ("base_movement_velocity_+%", 10)],
        },
        [FireRes, DamageAura, SpeedAura, TemporalAura, HinderAura, Heated, Flames, Volatile], [], [],
        new Dictionary<string, IReadOnlyList<string>> { [Zombie] = ["undead", "zombie"] });

    public class Effects
    {
        [Fact]
        public void A_resistance_adds_the_all_elements_aura_and_is_capped_at_75_plus_its_maximum()
        {
            Assert.Equal(50, Poe2MonsterModEffects.Resistance(Stats(("base_fire_damage_resistance_%", 50)), Poe2DamageType.Fire));
            Assert.Equal(85, Poe2MonsterModEffects.Resistance(Stats(("base_fire_damage_resistance_%", 50),
                ("base_maximum_fire_damage_resistance_%", 10), ("base_resist_all_elements_%", 35)), Poe2DamageType.Fire));
            Assert.Equal(75, Poe2MonsterModEffects.Resistance(Stats(("base_fire_damage_resistance_%", 50),
                ("base_resist_all_elements_%", 35)), Poe2DamageType.Fire));
            // The all-elements aura does not reach chaos; physical has none.
            Assert.Equal(0, Poe2MonsterModEffects.Resistance(Stats(("base_resist_all_elements_%", 35)), Poe2DamageType.Chaos));
            Assert.Equal(0, Poe2MonsterModEffects.Resistance(Stats(("base_resist_all_elements_%", 35)), Poe2DamageType.Physical));
        }

        [Fact]
        public void A_hit_is_scaled_by_the_mean_of_its_types_resistances()
        {
            var fire = Stats(("base_fire_damage_resistance_%", 50));
            Assert.Equal(0.5, Poe2MonsterModEffects.TakenFactor(fire, Poe2SkillKinds.Element.Fire), 6);
            Assert.Equal(0.75, Poe2MonsterModEffects.TakenFactor(fire, Poe2SkillKinds.Element.Fire | Poe2SkillKinds.Element.Physical), 6);
            Assert.Equal(1, Poe2MonsterModEffects.TakenFactor(fire, Poe2SkillKinds.Element.Cold), 6);
            Assert.Equal(1, Poe2MonsterModEffects.TakenFactor(fire, Poe2SkillKinds.Element.None), 6);
        }

        [Fact]
        public void The_rarity_shrinks_slows_and_curses_and_hexproof_stops_curses()
        {
            Assert.Equal(0.7, Poe2MonsterModEffects.SlowPotency(Stats(("slow_potency_+%_final_from_rarity", -30))), 6);
            Assert.Equal(0.35, Poe2MonsterModEffects.SlowPotency(Stats(("slow_potency_+%_final_from_rarity", -30),
                ("monster_slow_potency_+%_final", -50))), 6);
            Assert.Equal(0.85, Poe2MonsterModEffects.CurseEffect(Stats(("curse_effect_on_self_+%_final_from_rarity", -15))), 6);
            Assert.Equal(0, Poe2MonsterModEffects.CurseEffect(Stats(("hexproof", 1))));
            Assert.Equal(1, Poe2MonsterModEffects.CurseEffect(Stats()));
        }

        [Fact]
        public void Stone_skin_and_the_rarity_raise_the_stun_threshold()
        {
            Assert.Equal(3.5, Poe2MonsterModEffects.StunThresholdFactor(Stats(("stun_threshold_+%", 250))), 6);
            Assert.Equal(2.25, Poe2MonsterModEffects.StunThresholdFactor(Stats(("poise_threshold_+%_final_from_rarity", 125))), 6);
            Assert.Equal(1, Poe2MonsterModEffects.StunThresholdFactor(Stats()));
        }

        [Fact]
        public void An_aura_adds_to_the_monsters_own_increases()
        {
            Assert.Equal(1.4, Poe2MonsterModEffects.IncreasedMore(0, 40), 6);
            Assert.Equal(1.7 / 1.3, Poe2MonsterModEffects.IncreasedMore(30, 40), 6);
            Assert.Equal(1, Poe2MonsterModEffects.IncreasedMore(30, 0));
        }

        [Fact]
        public void The_supported_mods_are_the_allied_auras_Hinder_and_the_grounds()
        {
            Assert.True(Poe2MonsterModEffects.Supported(DamageAura));
            Assert.True(Poe2MonsterModEffects.Supported(SpeedAura));         // the table's aura without the file's
            Assert.True(Poe2MonsterModEffects.Supported(Heated));
            Assert.True(Poe2MonsterModEffects.Supported(Flames));
            Assert.True(Poe2MonsterModEffects.Supported(HinderAura));
            Assert.False(Poe2MonsterModEffects.Supported(HinderAura with { Id = "MonsterOther1" }));     // generic_buff_aura has many arguments
            Assert.False(Poe2MonsterModEffects.Supported(TemporalAura));     // it hits the player
            Assert.False(Poe2MonsterModEffects.Supported(Volatile));
            Assert.Equal("monster_mod_speed", Poe2MonsterModEffects.AuraOf(SpeedAura)!.Buff);
            Assert.Equal(new Poe2MonsterModEffects.Aura("monster_aura_physical_damage", 50, true), Poe2MonsterModEffects.AuraOf(DamageAura));
        }

        [Fact]
        public void The_data_files_Hinder_aura_is_the_one_the_server_knows()
        {
            if (!PresetWorldPoe2.Ready) return;
            var mod = Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")).Affixes.Single(Poe2MonsterModEffects.Hinders);
            Assert.Equal((Poe2MonsterModEffects.HinderAura, 5), (Poe2MonsterModEffects.AuraOf(mod), mod.Level));
        }

        [Fact]
        public void A_ground_on_death_burns_for_its_share_of_the_maximum_hit()
        {
            var g = Poe2MonsterModEffects.Grounds["MonsterBurningGroundOnDeath1"];
            var spec = InstanceSessionPoe2.MonsterModGround(g, (10, 20), maxHit: 16, "death:0", 1);
            Assert.Equal("IgnitedGround", spec.Type);
            Assert.True(spec.Hostile);
            Assert.Equal(6, spec.Seconds);
            Assert.Equal(InstanceSessionPoe2.AreaCells(16), spec.RadiusCells, 6);
            Assert.Equal(37.5 * 16 / 60, spec.PerSecond, 6);        // 3750 % of the maximum hit a minute
            Assert.Equal(0, InstanceSessionPoe2.MonsterModGround(Poe2MonsterModEffects.Grounds["MonsterChilledGroundOnDeath1"],
                (0, 0), 16, "k", 1).PerSecond);
        }
    }

    [Collection(SharedState.Name)]
    public sealed class Rolling : IDisposable
    {
        // Without the helpers, which bring modifiers of their own (MonsterHelpersPoe2Tests).
        readonly bool _helpers = Poe2ModHelper.Enabled;
        public Rolling() => Poe2ModHelper.Enabled = false;
        public void Dispose() => Poe2ModHelper.Enabled = _helpers;

        [Fact]
        public void The_daemon_and_aura_mods_roll_only_with_the_full_pool()
        {
            var table = Table();
            var seen = new HashSet<string>();
            for (int seed = 0; seed < 300; seed++)
            {
                var off = Poe2MonsterRarity.Roll(table, Zombie, 20, MonsterRarity.Rare, new Random(seed), count: 3, full: false);
                Assert.All(off.ModIds, id => Assert.Equal(FireRes.Id, id));
                var on = Poe2MonsterRarity.Roll(table, Zombie, 20, MonsterRarity.Rare, new Random(seed), count: 3, full: true);
                Assert.DoesNotContain(TemporalAura.Id, on.ModIds);
                Assert.DoesNotContain(Volatile.Id, on.ModIds);
                Assert.Equal(on.Mods.Count, on.ModIds.Count);
                seen.UnionWith(on.ModIds);
            }
            Assert.Contains(DamageAura.Id, seen);
            Assert.Contains(SpeedAura.Id, seen);
            Assert.Contains(HinderAura.Id, seen);
            Assert.Contains(Heated.Id, seen);
            Assert.Contains(Flames.Id, seen);
        }

        [Fact]
        public void A_magic_monster_never_gets_the_rare_only_auras()
        {
            var table = Table();
            for (int seed = 0; seed < 200; seed++)
            {
                var r = Poe2MonsterRarity.Roll(table, Zombie, 20, MonsterRarity.Magic, new Random(seed), full: true);
                Assert.DoesNotContain(DamageAura.Id, r.ModIds);
                Assert.DoesNotContain(SpeedAura.Id, r.ModIds);
                Assert.DoesNotContain(HinderAura.Id, r.ModIds);
            }
        }

        [Fact]
        public void A_rares_size_goes_to_the_client_only_with_the_switch()
        {
            var rolled = Poe2MonsterRarity.Create(Table(), MonsterRarity.Rare, [], []);
            Assert.Equal([(Poe2CharacterStats.MovementVelocityPermyriad, 1000)], Poe2MonsterRarity.ClientStats(rolled, visuals: false));
            Assert.Equal([(Poe2CharacterStats.MovementVelocityPermyriad, 1000), (Poe2MonsterRarity.ActorScaleKey, 10)],
                Poe2MonsterRarity.ClientStats(rolled, visuals: true));
            var m = new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(0, 0, 100, MonsterObjectPoe2.BaseComponents));
            Assert.Contains((Poe2MonsterRarity.ActorScaleKey, 10), Poe2MonsterRarity.With(m, rolled, visuals: true).Object.ExtraStats);
            Assert.DoesNotContain((Poe2MonsterRarity.ActorScaleKey, 10), Poe2MonsterRarity.With(m, rolled, visuals: false).Object.ExtraStats);
        }

        [Fact]
        public void The_data_files_aura_and_daemon_fields_are_read_and_an_old_file_still_loads()
        {
            string path = Path.Combine(Path.GetTempPath(), $"monster-mods-{Guid.NewGuid():N}.json");
            File.WriteAllText(path, """
                {"innate":{"rare":[{"id":"MonsterRare9","hash":52083,"stats":[["base_actor_scale_+%",10]]}]},
                 "affixes":[
                  {"id":"MonsterPhysicalDamageAura1","hash":10553,"name":"TBD","kind":"prefix","level":10,"families":["MonsterModSpecialAura"],
                   "stats":[["physical_damage_+%",40,40]],"spawnWeights":[["magic",0],["default",1]],"buff":true,"skill":false,"onDeath":false,
                   "monster":null,"aura":{"buff":"monster_aura_physical_damage","radius":50,"allies":true}},
                  {"id":"MonsterTemporalAura1","hash":1,"name":"TBD","kind":"prefix","level":5,"families":["MonsterModSpecialAura"],
                   "stats":[["action_speed_-%",25,25]],"spawnWeights":[["default",1]],"buff":true,"skill":false,"onDeath":false,
                   "monster":null,"aura":{"buff":"archnemesis_time_bubble","radius":32,"allies":false}},
                  {"id":"MonsterBurningGroundOnDeath1","hash":20114,"name":"Heated","kind":"prefix","level":4,"families":["MonsterModGroundEffect"],
                   "stats":[],"spawnWeights":[["default",1]],"buff":false,"skill":false,"onDeath":false,
                   "monster":"Metadata/Monsters/MonsterMods/GroundOnDeath/BurningGroundDaemonParent","aura":null},
                  {"id":"MonsterFireResistance1","hash":2,"name":"of the Volcano","kind":"suffix","level":1,"families":["FireResistance"],
                   "stats":[["base_fire_damage_resistance_%",50,50]],"spawnWeights":[["default",1]],"buff":false,"skill":false,"onDeath":false}
                 ],
                 "words":{"prefix":[],"suffix":[]},"tags":{}}
                """);
            try
            {
                var table = Poe2MonsterRarity.Load(path);
                var aura = table.Affixes[0];
                Assert.Equal(("monster_aura_physical_damage", 50, true), (aura.AuraBuff, aura.AuraRadius, aura.AuraAllies));
                Assert.False(table.Affixes[1].AuraAllies);
                Assert.Equal("Metadata/Monsters/MonsterMods/GroundOnDeath/BurningGroundDaemonParent", table.Affixes[2].Monster);
                Assert.True(table.Affixes[2].NeedsMore);             // a daemon: not a plain stat mod
                Assert.Null(table.Affixes[3].AuraBuff);              // a pre-wave-98 entry
                Assert.False(table.Affixes[3].NeedsMore);
                Assert.True(Poe2MonsterRarity.CanRoll(table.Affixes[2], full: true));
                Assert.False(Poe2MonsterRarity.CanRoll(table.Affixes[2], full: false));
                Assert.False(Poe2MonsterRarity.CanRoll(table.Affixes[1], full: true));
            }
            finally { File.Delete(path); }
        }
    }

    public class Session
    {
        static readonly string Json = """
            {"types":[{"row":0,"id":"IgnitedGround","buff":180,"buff2":null}],
             "effects":[{"row":1,"type":0,"variation":0,"version":2,"artRadius":175.0,"ao":["Metadata/Effects/Spells/grd_Zones/grd_Burning01.ao"],"loop":"loop","end":"fadeout"}]}
            """;

        static readonly Poe2Buffs BuffTable = new([
            new Poe2Buffs.Buff("monster_magic_effect_buff", 82, true, null, 0, false, []),
            new Poe2Buffs.Buff("monster_rare_effect_buff", 83, true, null, 0, false, []),
            new Poe2Buffs.Buff("monster_aura_physical_damage", 102, false, null, 0, false, ["physical_damage_+%"]),
            new Poe2Buffs.Buff("ignited_ground", 180, false, null, 0, false, []),
        ]);

        static Poe2Monster Monster(int x, int y, MonsterRarity rarity, params Poe2MonsterRarity.Mod[] mods)
        {
            var m = new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(x, y, 1000, MonsterObjectPoe2.BaseComponents),
                Attack: new Poe2Monsters.Attack(10, 16, 1000, 7, 21391, 26777));
            if (rarity == MonsterRarity.Normal) return m;
            var rolled = Poe2MonsterRarity.Create(Table(), rarity,
                [.. mods.Select(d => new ItemMod(ModSection.Explicit, d.Hash, [.. d.Stats.Select(s => s.Min)]))], []);
            return Poe2MonsterRarity.With(m, rolled, visuals: false);
        }

        static InstanceSessionPoe2 Session_(bool visuals, params Poe2Monster[] monsters)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 500, GridY: 500, Life: 100, Skills: WarriorSkills),
                monsters: [.. monsters], random: new Random(1))
            { Buffs = BuffTable, GroundEffectTable = Poe2GroundEffects.Parse(Json), GroundEffectsEnabled = true, MonsterModVisuals = visuals, SightRange = false };
            return s;
        }

        static bool IsAddBuff(byte[] m, ushort row) =>
            m[0] == 0x01 && m[1] == 0xeb && m.Length > 17 && m[15] == row >> 8 && m[16] == (row & 0xff);

        [Fact]
        public void A_rare_gets_its_glow_after_its_creation_only_with_the_switch()
        {
            var on = Session_(true, Monster(100, 100, MonsterRarity.Rare), Monster(110, 100, MonsterRarity.Magic), Monster(120, 100, MonsterRarity.Normal));
            var sent = on.Handle(AreaGenerated, 0).ToList();
            Assert.Single(sent, m => IsAddBuff(m, 83));
            Assert.Single(sent, m => IsAddBuff(m, 82));
            Assert.Contains("monster_rare_effect_buff", on.BuffsOn(on.MonsterId(0)));
            Assert.Empty(on.BuffsOn(on.MonsterId(2)));
            var off = Session_(false, Monster(100, 100, MonsterRarity.Rare));
            Assert.DoesNotContain(off.Handle(AreaGenerated, 0), m => IsAddBuff(m, 83));
        }

        [Fact]
        public void An_aura_covers_the_allies_in_its_radius_and_makes_them_hit_harder()
        {
            double radius = InstanceSessionPoe2.AreaCells(50);
            var s = Session_(true, Monster(100, 100, MonsterRarity.Rare, DamageAura), Monster(100 + (int)radius - 1, 100, MonsterRarity.Normal),
                Monster(100 + (int)radius + 3, 100, MonsterRarity.Normal));
            s.Handle(AreaGenerated, 0);
            var sent = s.RefreshMonsterAuras(0);
            Assert.Equal(["monster_aura_physical_damage"], s.MonsterAuras(0));
            Assert.Equal(["monster_aura_physical_damage"], s.MonsterAuras(1));
            Assert.Empty(s.MonsterAuras(2));
            Assert.Equal(2, sent.Count(m => IsAddBuff(m, 102)));
            Assert.Equal(1.4, s.MonsterDamageMore(1, 0), 6);
            Assert.Equal(1, s.MonsterDamageMore(2, 0), 6);
            // The bearer dies: the aura ends on the others at the next look.
            s.DamageMonsterQuietly(0, 100000, 0.1).ToList();
            var after = s.RefreshMonsterAuras(0.2);
            Assert.Empty(s.MonsterAuras(1));
            Assert.Contains(after, m => m[0] == 0x01 && m[1] == 0xec);
            Assert.Equal(1, s.MonsterDamageMore(1, 0.2), 6);
        }

        [Fact]
        public void Without_the_switch_the_aura_acts_but_sends_nothing()
        {
            var s = Session_(false, Monster(100, 100, MonsterRarity.Rare, DamageAura), Monster(102, 100, MonsterRarity.Normal));
            s.Handle(AreaGenerated, 0);
            Assert.Empty(s.RefreshMonsterAuras(0));
            Assert.Equal(1.4, s.MonsterDamageMore(1, 0), 6);
        }

        // The client plays a monster's clip at its length ÷ (1 + main_hand_attack_speed_+%) and reads neither the aura's
        // buff nor attack_and_cast_speed_+% for it (lab 2026-12-25: archers under the aura played 1.5 s against our 1.22 s).
        static byte[] Speeds(InstanceSessionPoe2 s, int i, int attack, int walkPermyriad) => InstanceCombatPoe2.StatsUpdate(s.MonsterId(i),
            [.. new (uint, int)[] { (Poe2CharacterStats.MovementVelocityPermyriad, walkPermyriad), (Poe2AttackTime.MainHandAttackSpeedStat, attack),
                (Poe2AttackTime.OffHandAttackSpeedStat, attack), (Poe2AttackTime.CombinedCastSpeedStat, attack) }.Where(x => x.Item1 != 0)]);

        [Fact]
        public void The_speed_aura_tells_the_client_the_speeds_it_gives_and_takes_them_back()
        {
            var s = Session_(false, Monster(100, 100, MonsterRarity.Rare, SpeedAura), Monster(102, 100, MonsterRarity.Normal));
            s.Handle(AreaGenerated, 0);
            var sent = s.RefreshMonsterAuras(0);
            // The bearer has its affix's speed itself, and its rarity's 10 % walk.
            Assert.Contains(Speeds(s, 0, 50, 6000), sent, Bytes);
            Assert.Contains(Speeds(s, 1, 25, 2500), sent, Bytes);
            Assert.Empty(s.RefreshMonsterAuras(1));
            s.DamageMonsterQuietly(0, 100000, 1.1).ToList();
            Assert.Contains(Speeds(s, 1, 0, 0), s.RefreshMonsterAuras(1.2), Bytes);
        }

        static readonly IEqualityComparer<byte[]> Bytes = EqualityComparer<byte[]>.Create((a, b) => a!.AsSpan().SequenceEqual(b), b => b.Length);

        [Fact]
        public void The_speed_auras_attack_and_walk_speed_are_no_action_speed()
        {
            var s = Session_(false, Monster(100, 100, MonsterRarity.Rare, SpeedAura), Monster(102, 100, MonsterRarity.Normal));
            s.Handle(AreaGenerated, 0);
            s.RefreshMonsterAuras(0);
            Assert.Equal(1, s.MonsterActionSpeed(1, 0), 6);
            Assert.Equal(1.25, s.MonsterAttackSpeed(1), 6);
            Assert.Equal(1.25, s.MonsterMoveSpeed(1, 0), 6);
            // The bearer's own 10 + 25 % are in its variety's speed: 1.6 / 1.35 more.
            Assert.Equal(1.6 / 1.35, s.MonsterMoveSpeed(0, 0), 6);
        }

        [Fact]
        public void A_fire_resistant_rare_takes_half_of_a_fire_hit_and_hexproof_takes_no_curse_share()
        {
            var s = Session_(false, Monster(100, 100, MonsterRarity.Rare, FireRes), Monster(120, 100, MonsterRarity.Normal));
            s.Handle(AreaGenerated, 0);
            Assert.Equal(0.5, s.MonsterTakenMore(0, Poe2SkillKinds.Element.Fire, 0), 6);
            Assert.Equal(1, s.MonsterTakenMore(0, Poe2SkillKinds.Element.Physical, 0), 6);
            Assert.Equal(1, s.MonsterTakenMore(1, Poe2SkillKinds.Element.Fire, 0), 6);
            Assert.Equal(0.7, s.MonsterCurseShare(0), 6);
            Assert.Equal(0.7, s.MonsterSlowShare(0), 6);
            Assert.Equal(2.25, s.MonsterStunThresholdFactor(0), 6);
            Assert.Equal(1, s.MonsterCurseShare(1), 6);
        }

        // ---- the Hinder aura on the player, who stands at (500, 500); 36 units are 33.1 cells ----

        static InstanceSessionPoe2 Near(params Poe2Monster[] monsters)
        {
            var s = Session_(false, monsters);
            s.Handle(AreaGenerated, 0);
            s.Tick(0.1);
            return s;
        }

        static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 0.05) s.Tick(t); }

        [Theory]
        [InlineData(36, true)]
        [InlineData(37, false)]
        public void The_Hinder_aura_slows_the_player_within_its_radius(int away, bool hindered)
        {
            var s = Near(Monster(500 + away, 500, MonsterRarity.Rare, HinderAura));
            Assert.Equal((hindered, hindered ? -30 : 0), (s.HasBuff(s.PlayerId, "hinder", 0.1), s.PlayerMovementSlow(0.1)));
            Assert.Equal(Near(Monster(500 + away, 500, MonsterRarity.Rare)).Walk.Speed * (hindered ? 0.7 : 1), s.Walk.Speed, 3);
        }

        [Fact]
        public void Two_Hinder_auras_slow_once_and_the_last_ones_death_ends_it()
        {
            var s = Near(Monster(510, 500, MonsterRarity.Rare, HinderAura), Monster(500, 510, MonsterRarity.Rare, HinderAura));
            Assert.Equal(-30, s.PlayerMovementSlow(0.1));
            Run(s, 0.1, 30);                                       // it has no end of its own
            Assert.Equal(-30, s.PlayerMovementSlow(30));
            s.DamageMonsterQuietly(0, 100000, 30).ToList();
            s.Tick(30.1);
            Assert.Equal(-30, s.PlayerMovementSlow(30.1));
            s.DamageMonsterQuietly(1, 100000, 30.2).ToList();
            s.Tick(30.3);
            Assert.Equal((false, 0), (s.HasBuff(s.PlayerId, "hinder", 30.3), s.PlayerMovementSlow(30.3)));
            Assert.Equal(Near().Walk.Speed, s.Walk.Speed, 6);
        }

        [Fact]
        public void A_hits_Hinder_keeps_its_own_end_under_the_aura()
        {
            var s = Near(Monster(500, 500, MonsterRarity.Rare, HinderAura));
            void To(int x, double at) { s.Walk.Place(x, 500, at); s.Tick(at); }
            To(600, 1);
            Assert.Equal(0, s.PlayerMovementSlow(1));
            s.HinderPlayer(2).ToList();                            // until 6
            To(500, 3);
            To(600, 4);
            Run(s, 4, 5.9);
            Assert.Equal(-30, s.PlayerMovementSlow(5.9));
            Run(s, 5.9, 6.2);
            Assert.Equal(0, s.PlayerMovementSlow(6.2));
            To(500, 7);
            s.HinderPlayer(8).ToList();                            // until 12
            To(600, 9);
            Run(s, 9, 11.9);
            Assert.Equal(-30, s.PlayerMovementSlow(11.9));
            Run(s, 11.9, 12.2);
            Assert.Equal(0, s.PlayerMovementSlow(12.2));
        }

        [Fact]
        public void The_Hinder_aura_leaves_the_dead_and_the_immune_and_is_there_after_a_resurrection()
        {
            var s = Near(Monster(500, 500, MonsterRarity.Rare, HinderAura));
            WornStats.Set(s, "_playerLife", 0);
            s.Tick(0.2);
            Assert.Equal(0, s.PlayerMovementSlow(0.2));
            s.Handle(Convert.FromHexString("006C0000"), 0.3);
            s.Walk.Place(500, 500, 0.35);
            s.Tick(0.4);
            Assert.Equal(-30, s.PlayerMovementSlow(0.4));

            var immune = Session_(false, Monster(500, 500, MonsterRarity.Rare, HinderAura));
            immune.BonusPlayerStats["immune_to_hinder"] = 1;
            immune.Handle(AreaGenerated, 0);
            immune.Tick(0.1);
            Assert.Equal(0, immune.PlayerMovementSlow(0.1));
        }

        [Fact]
        public void A_heated_monster_lays_burning_ground_where_it_dies()
        {
            var s = Session_(false, Monster(100, 100, MonsterRarity.Magic, Heated));
            s.Handle(AreaGenerated, 0);
            s.DamageMonsterQuietly(0, 100000, 1).ToList();
            s.Tick(1.05).ToList();
            var ground = Assert.Single(s.GroundEffectsNow);
            Assert.Equal("IgnitedGround", ground.Type);
            Assert.True(ground.Hostile);
            Assert.Equal((100.0, 100.0), ground.Centre);
            Assert.Equal(7, ground.Ends, 1);
        }

        [Fact]
        public void No_ground_without_the_ground_effects()
        {
            var s = Session_(false, Monster(100, 100, MonsterRarity.Magic, Heated));
            s.GroundEffectsEnabled = false;
            s.Handle(AreaGenerated, 0);
            s.DamageMonsterQuietly(0, 100000, 1).ToList();
            s.Tick(1.05).ToList();
            Assert.Empty(s.GroundEffectsNow);
        }

        [Fact]
        public void The_aura_of_a_dead_bearer_leaves_its_ally_once()
        {
            // The ally strikes the player at (500, 500) for a fixed 10; the bearer stands by without an attack.
            Poe2Monster Ally() => Monster(505, 500, MonsterRarity.Normal) with
            {
                Attack = new Poe2Monsters.Attack(10, 10, 1000, 7, 21391, 26777),
                Variety = new Poe2Monsters.Variety(Zombie, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40),
            };
            int Strike(InstanceSessionPoe2 x, double from)
            {
                int life = x.PlayerLife;
                for (double t = from; t < from + 1.5; t += 0.05)
                {
                    x.Tick(t);
                    if (x.PlayerLife < life) return life - x.PlayerLife;
                }
                return 0;
            }
            var alone = Session_(true, Ally());
            alone.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            int plain = Strike(alone, 0);
            Assert.True(plain > 0);
            var s = Session_(true, Monster(480, 500, MonsterRarity.Rare, DamageAura) with { Attack = null }, Ally());
            s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            Assert.InRange(Strike(s, 0), plain * 1.4 - 1, plain * 1.4 + 1);
            s.DamageMonsterQuietly(0, 100000, 2).ToList();
            int removed = 0;
            for (double t = 2.05; t < 5; t += 0.05) removed += s.RefreshMonsterAuras(t).Concat(s.Tick(t)).Count(m => m[0] == 0x01 && m[1] == 0xec && Convert.ToHexString(m).Contains(s.MonsterId(1).ToString("X8")));
            Assert.Equal(1, removed);
            Assert.Empty(s.MonsterAuras(1));
            Assert.Equal(1, s.MonsterDamageMore(1, 5), 6);
            Assert.Equal(plain, Strike(s, 5));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_ally_between_two_bearers_has_the_aura_once(bool reversed)
        {
            Poe2Monster[] bearers = [Monster(100, 100, MonsterRarity.Rare, DamageAura), Monster(160, 100, MonsterRarity.Rare, DamageAura)];
            if (reversed) Array.Reverse(bearers);
            var s = Session_(true, [.. bearers, Monster(70, 100, MonsterRarity.Normal)]);
            s.Handle(AreaGenerated, 0);
            var found = new List<(double, int)>();
            double t = 0;
            foreach (int x in new[] { 70, 130, 190, 300 })                  // the first's radius, both, the second's, neither: 46 cells
            {
                t += 1;
                s.MonsterWalkOf(2).Anchor((x, 100), t);
                s.RefreshMonsterAuras(t);
                found.Add((Math.Round(s.MonsterDamageMore(2, t), 6), s.MonsterAuras(2).Count));
            }
            Assert.Equal([(1.4, 1), (1.4, 1), (1.4, 1), (1, 0)], found);
        }

        // Recorded on the official server, 28 Dec, 1.0.1: 8 of 8 stood up 1.98 s after their death with full life and gave nothing more, none after
        // the rare one's death (4 of 4).
        [Fact]
        public void The_pack_of_a_rare_that_revives_stands_up_again_until_it_dies()
        {
            var band = new object();
            var level = new Poe2Monsters.LevelStats(5, 158, 29.93, 100, 0, 0, 0);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 500, GridY: 500, Life: 100, Skills: WarriorSkills), levelStarts: [0, 1_000_000], random: new Random(1),
                monsters: [Monster(500, 500, MonsterRarity.Normal) with { RevivalBand = band, LevelStats = level },
                    Monster(520, 500, MonsterRarity.Rare, Heated) with { RevivalBand = band }, Monster(540, 500, MonsterRarity.Normal)])
            { Buffs = BuffTable, GroundEffectTable = Poe2GroundEffects.Parse(Json), GroundEffectsEnabled = true };
            s.Handle(AreaGenerated, 0);
            uint gained = s.Experience;
            for (int k = 0; k < 3; k += 2) _ = s.DamageMonsterQuietly(k, 100000, 1).ToList();
            uint first = s.Experience;
            Assert.True(first > gained);
            int ground = s.GroundItems.Count;
            Run(s, 1.05, 2.9);
            Assert.True(s.MonsterDead(0));
            Run(s, 2.95, 3.1);
            Assert.False(s.MonsterDead(0));
            Assert.Equal(1000, s.MonsterLife(0));
            Assert.True(s.MonsterDead(2));                       // of no such pack

            _ = s.DamageMonsterQuietly(0, 100000, 3.2).ToList();
            Assert.Equal((first, ground), (s.Experience, s.GroundItems.Count));
            Run(s, 3.25, 5.3);
            Assert.False(s.MonsterDead(0));                      // again

            _ = s.DamageMonsterQuietly(1, 100000, 5.4).ToList();
            _ = s.DamageMonsterQuietly(0, 100000, 5.5).ToList();
            Run(s, 5.55, 9);
            Assert.True(s.MonsterDead(0));
        }

        [Fact]
        public void Two_lethal_hits_at_once_lay_one_ground()
        {
            (int Grounds, int Lost, string Times, int Sent) Kill(int hits)
            {
                var s = Session_(false, Monster(500, 500, MonsterRarity.Magic, Heated));
                s.Handle(AreaGenerated, 0);
                var sent = new List<byte[]>();
                for (int i = 0; i < hits; i++) sent.AddRange(s.DamageMonsterQuietly(0, 100000, 1));
                int most = 0, life = s.PlayerLife;
                var times = new List<string>();
                for (int k = 21; k < 200; k++)
                {
                    sent.AddRange(s.Tick(k * 0.05));
                    most = Math.Max(most, s.GroundEffectsNow.Count);
                    if (s.PlayerLife != life) times.Add($"{k}:{life - s.PlayerLife}");
                    life = s.PlayerLife;
                }
                Assert.Empty(s.GroundEffectsNow);
                return (most, 100 - s.PlayerLife, string.Join(' ', times), sent.Count);
            }
            var one = Kill(1);
            Assert.Equal(1, one.Grounds);
            Assert.True(one.Lost > 0);
            Assert.Equal(one, Kill(2));
        }
    }
}
