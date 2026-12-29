using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// S→C 0x1eb / 0x1ec against the client's reader and the Buffs component (PORTING-POE2.md "Contagion crash", build
/// 26744644): the trailing implementation list (reader 0x141f7a960, read by the row's Implementation object built in
/// 0x141dc3180: ContagionDebuff's constructor 0x14166be30 indexes it at once), no 0x1eb for a row whose implementation
/// would read past what the server sends, and the add / remove bookkeeping: no removal without an add, none twice, none
/// for an object that left the world.
/// </summary>
public class BuffMessagesPoe2Tests
{
    const uint Player = InstanceSessionPoe2.DefaultPlayerId;

    // Contagion as buffs.json has it (row 499, Implementation ContagionDebuff, 8 u32s read: buff_impls.py), and chilled.
    static readonly Poe2Buffs.Buff ContagionRow = new("contagion", 499, false, 520, 0, false, ["base_chaos_damage_taken_per_minute"],
        "ContagionDebuff", 8);
    static readonly Poe2Buffs.Buff ChilledRow = new("chilled", 1, false, 3, 1, true, ["action_speed_+%_final_from_chill"], "Chill", 0);

    static readonly Poe2Gems.Gem Contagion = SpellsPoe2Tests.SpellGem("ContagionPlayer", ["Spell", "Area", "Duration", "DamageOverTime", "Chaos"], 1000,
        [new("ContagionPlayer", [], new() { ["base_skill_effect_duration"] = 5000, ["active_skill_base_area_of_effect_radius"] = 17 },
            new() { ["base_chaos_damage_to_deal_per_minute"] = 1170 })]);

    static string Id(byte[] m) => Convert.ToHexString(m, 0, 2);

    // A Contagion cast at two monsters of 10 life 36 and 52 cells east: the first dies of it and spreads it to the second.
    static (InstanceSessionPoe2 Session, List<byte[]> Sent) ContagionFight(bool visual, Poe2Buffs buffs)
    {
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200), (256, 200));
        s.Buffs = buffs;
        s.ContagionDebuffVisual = visual;
        var sent = new List<byte[]>(s.Handle(Convert.FromHexString("01A500" + InstanceGemsPoe2.FirstGemSkillId.ToString("X8") + "0400FF00" + "00000024" + "00000000"), 0));
        sent.AddRange(s.Handle(InstanceCombatPoe2Tests.Release, 0));
        for (double t = 0.033; t <= 8; t += 0.033) sent.AddRange(s.Tick(t));
        return (s, sent);
    }

    // Every 0x1ec names an (object, instance) a 0x1eb added before and not removed since; returns the ones still on.
    static HashSet<(uint, ushort)> CheckBookkeeping(IEnumerable<byte[]> sent)
    {
        var on = new HashSet<(uint, ushort)>();
        foreach (var m in sent)
        {
            if (Id(m) is not ("01EB" or "01EC")) continue;
            var key = (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)), BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)));
            if (Id(m) == "01EB") Assert.True(on.Add(key), $"0x1eb of a live instance {key}");
            else Assert.True(on.Remove(key), $"0x1ec without a 0x1eb {key}");
        }
        return on;
    }

    // What the debuff plays at the death: PoE2's own effect pack on 1.0.1, before it the MiscAnimated both games share.
    static (uint Hash, uint Pack) DeathArt => (InstanceSessionPoe2.InvisibleMiscAnimatedHash, InstanceSessionPoe2.ContagionDeathPack);

    [Fact]
    public void The_add_buff_layout_ends_with_the_counted_implementation_list()
    {
        var empty = InstanceBuffsPoe2.AddBuff(0x1040, 7, 499, Player, 0, seconds: 5, skillId: 0x114);
        // header (u32 id, u32 0, u8 0, u16 0), u16 instance, u16 row, u32 source, u16 source skill, u16 flags 0x000a,
        // f32 5.0, the skill block (u16 0, u32 skill id, u8 0), then the u32 count 0.
        Assert.Equal("01EB" + "00001040" + "00000000" + "00" + "0000" + "0007" + "01F3" + Player.ToString("X8") + "0000" + "0000" + "000A"
            + "40A00000" + "0000" + "00000114" + "00" + "00000000", Convert.ToHexString(empty));

        var data = InstanceSessionPoe2.ContagionDebuffData(17, 1);
        var full = InstanceBuffsPoe2.AddBuff(0x1040, 7, 499, Player, 0, seconds: 5, skillId: 0x114, data: data);
        Assert.Equal(Convert.ToHexString(empty)[..^8] + "00000008" + "00000011" + "00000000" + "00000000" + "00000000" + "00000000"
            + DeathArt.Hash.ToString("X8") + "00000000" + DeathArt.Pack.ToString("X8"), Convert.ToHexString(full));
        Assert.Equal(empty.Length + 32, full.Length);
    }

    [Fact]
    public void Contagions_debuff_is_withheld_by_default_and_the_spread_still_works()
    {
        var (s, sent) = ContagionFight(false, new Poe2Buffs([ContagionRow]));

        Assert.DoesNotContain(sent, m => Id(m) is "01EB" or "01EC");   // no add with an empty list, so no removal either
        Assert.True(s.BuffsWithheld >= 2);                               // the cast's monster and the spread's
        Assert.Equal((0, 0), (s.MonsterLife(0), s.MonsterLife(1)));      // both died of it
    }

    [Fact]
    public void Contagions_debuff_carries_its_eight_values_when_switched_on()
    {
        var (s, sent) = ContagionFight(true, new Poe2Buffs([ContagionRow]));

        var adds = sent.Where(m => Id(m) == "01EB").ToList();
        Assert.Equal(2, adds.Select(m => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))).Distinct().Count());
        foreach (var add in adds)
        {
            var tail = add.AsSpan(add.Length - 36);
            Assert.Equal(8u, BinaryPrimitives.ReadUInt32BigEndian(tail));
            Assert.Equal(17u, BinaryPrimitives.ReadUInt32BigEndian(tail[4..]));                       // [0] the radius
            Assert.Equal(DeathArt, (BinaryPrimitives.ReadUInt32BigEndian(tail[24..]), BinaryPrimitives.ReadUInt32BigEndian(tail[32..])));   // [5], [7]
        }
        Assert.Equal(0, s.BuffsWithheld);
        Assert.Empty(CheckBookkeeping(sent));                            // every add removed once, after it
    }

    [Fact]
    public void A_row_whose_list_need_is_unknown_is_not_sent()
    {
        // buffs.json from before the "list" field: Poe2Buffs.Load reads List as null.
        var (s, sent) = ContagionFight(true, new Poe2Buffs([ContagionRow with { List = null }]));
        Assert.DoesNotContain(sent, m => Id(m) is "01EB" or "01EC");
        Assert.True(s.BuffsWithheld > 0);
    }

    // The gems whose buff goes out with its list (InstanceSessionPoe2.BuffLists.cs), by the gem's own level.
    [Theory]
    [InlineData("AttritionPlayer", 1, "attrition_reservation", 2, null)]
    [InlineData("PyromanticPactPlayer", 1, "pyromantic_pact_reservation", 1, null)]
    [InlineData("ShardScavengerPlayer", 1, "shard_despoiler_reservation", 4, null)]
    [InlineData("TimeOfNeedPlayer", 1, "time_of_need_reservation", 3, "base_cooldown_modifiable_repeat_interval_ms")]
    [InlineData("TimeOfNeedPlayer", 20, "time_of_need_reservation", 3, "base_cooldown_modifiable_repeat_interval_ms")]
    [InlineData("HollowFocusPlayer", 1, "spectral_bells_buff", 1, "base_cooldown_modifiable_repeat_interval_ms")]
    [InlineData("HollowFocusPlayer", 20, "spectral_bells_buff", 1, "base_cooldown_modifiable_repeat_interval_ms")]
    [InlineData("ArcticArmourPlayer", 1, "arctic_armour_stationary_stage", 3, "maximum_number_of_arctic_armour_stationary_stacks")]
    [InlineData("ArcticArmourPlayer", 20, "arctic_armour_stationary_stage", 3, "maximum_number_of_arctic_armour_stationary_stacks")]
    public void A_persistent_gems_buff_carries_the_list_its_client_object_reads(string effect, int level, string buff, int count, string? stat)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var gem = SkillsWestWorldPoe2.Gem(effect);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new SavedGem(gem.Hash, level, 0)], []);
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.BonusSpirit += 1000;
        s.Untried = InstanceSessionPoe2.UntriedFrom(buff);
        var add = SkillsWestWorldPoe2.Run(s, 0.1, 4).Select(m => m.Message).First(m => Id(m) == "01EB" && RowOf(m) == s.Buffs.Find(buff)!.Row);

        uint[] list = [.. Enumerable.Range(0, count).Select(k => BinaryPrimitives.ReadUInt32BigEndian(add.AsSpan(add.Length - 4 * (count - k))))];
        Assert.Equal((uint)count, BinaryPrimitives.ReadUInt32BigEndian(add.AsSpan(add.Length - 4 * (count + 1))));
        uint value = stat is null ? 0 : (uint)gem.Effect.Stat(gem.At(level)!.Combat!, 0, stat);
        if (stat is not null) Assert.True(value > 0);
        Assert.Equal(buff == "arctic_armour_stationary_stage" ? [0, value, uint.MaxValue] : [value, .. new uint[count - 1]], list);
        Assert.Equal(0, s.BuffsWithheld);
    }

    // Sorcery Ward's two buffs name their row of AegisVariations, SorceryWard: 6. Elemental Conflux' object also reads the list of the
    // active element's buff: which of the skill's effects, in the order of its SkillArtVariations row.
    [Theory]
    [InlineData("aegis_spell_buff", "0000000100000006")]
    [InlineData("aegis_spell_depleted", "0000000100000006")]
    [InlineData("elemental_conflux_reservation", "00000003000000000000000000000000")]
    [InlineData("elemental_conflux_active_fire", "0000000100000000")]
    [InlineData("elemental_conflux_active_lightning", "0000000100000001")]
    [InlineData("elemental_conflux_active_cold", "0000000100000002")]
    [InlineData("shadow_dark_whispers", "000000050000000000000000000000000000000000000000")]
    public void A_buff_with_the_same_list_for_every_level_carries_it(string buff, string list)
    {
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200));
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.Untried = InstanceSessionPoe2.UntriedFrom(buff.StartsWith("elemental_conflux") ? "elemental_conflux_reservation" : buff);
        var add = Assert.Single(s.ApplyBuff(Player, buff, 5, 0), m => Id(m) == "01EB");
        Assert.EndsWith(list, Convert.ToHexString(add));
        Assert.Equal(0, s.BuffsWithheld);
    }

    // Iron Ward's and Plague Bearer's store: on with the skill, its percent of the most in the list, the same instance as it grows
    // (the client takes a known instance's new list and lets its effect go on, 0x1420cc40d), gone with the skill.
    [Theory]
    [InlineData("IronWardPlayer", 1, "warding_steel_buff", "StoreInIronWard", 4)]
    [InlineData("IronWardPlayer", 20, "warding_steel_buff", "StoreInIronWard", 4)]
    [InlineData("PlagueBearerPlayer", 1, "plague_bearer_buff", "StorePlague", 8)]
    [InlineData("PlagueBearerPlayer", 20, "plague_bearer_buff", "StorePlague", 8)]
    public void A_store_shows_what_it_holds(string effect, int level, string buff, string store, int count)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var gem = SkillsWestWorldPoe2.Gem(effect);
        InstanceSessionPoe2 World(string untried)
        {
            var w = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new SavedGem(gem.Hash, level, 0)], []);
            w.Buffs = PresetWorldPoe2.BuffRows;
            w.BonusSpirit += 1000;
            w.Untried = InstanceSessionPoe2.UntriedFrom(untried);
            return w;
        }
        var s = World(buff);
        ushort row = (ushort)s.Buffs.Find(buff)!.Row;
        int most = gem.Effect.Stat(gem.At(level)!.Combat!, 0, effect == "IronWardPlayer"
            ? "warding_steel_maximum_stored_mitigated_physical_damage" : "plague_bearer_maximum_stored_poison_damage");
        Assert.True(most > 0);
        List<byte[]> Shown(double from, double to) => [.. SkillsWestWorldPoe2.Run(s, from, to).Select(m => m.Message)
            .Where(m => Id(m) == "01EB" && RowOf(m) == row)];
        static ushort Instance(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13));
        uint[] List(byte[] add)
        {
            Assert.Equal((uint)count, BinaryPrimitives.ReadUInt32BigEndian(add.AsSpan(add.Length - 4 * (count + 1))));
            return [.. Enumerable.Range(0, count).Select(k => BinaryPrimitives.ReadUInt32BigEndian(add.AsSpan(add.Length - 4 * (count - k))))];
        }
        // The gem's skill, by which the nova's action finds its buff (1.0.1: 0x141dd2bec, 0x141c96170).
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        uint[] Holding(int stored) => effect == "IronWardPlayer" ? [(uint)stored, (uint)most, 0, skill] : [(uint)stored, (uint)most, 0, skill, 0, 473, 0, 0];
        void Store(double amount) => WornStats.Call(s, store, effect == "IronWardPlayer" ? (int)amount : (object)amount);
        int Stored() => effect == "IronWardPlayer" ? s.IronWardStored : s.PlagueStored;

        var on = Assert.Single(Shown(0.1, 1));               // empty, and only once
        Assert.Equal(Holding(0), List(on));
        Store(50);
        Assert.InRange(Stored(), 1, most);
        int some = Stored();
        var grown = Assert.Single(Shown(1, 1.5));
        Assert.Equal(Holding(some), List(grown));
        Assert.Equal(Instance(on), Instance(grown));
        Store(1e7);
        var after = SkillsWestWorldPoe2.Run(s, 1.5, 2).Select(m => m.Message).ToList();
        if (some < most) Assert.Equal(Holding(most), List(Assert.Single(after, m => Id(m) == "01EB" && RowOf(m) == row)));
        Assert.DoesNotContain(after, m => Id(m) == "01EC" && Instance(m) == Instance(on));
        if (effect == "PlagueBearerPlayer") Assert.Contains("plague_bearer_at_max_damage", s.BuffsOn(s.PlayerId));
        Assert.Contains(s.BuffInstancesShown, b => b.Instance == Instance(on));

        WornStats.Set(s, "_playerLife", 0);
        var dead = SkillsWestWorldPoe2.Run(s, 2, 2.2).Select(m => m.Message).ToList();
        Assert.Contains(dead, m => Id(m) == "01EC" && Instance(m) == Instance(on));
        Assert.DoesNotContain(s.BuffsOn(s.PlayerId), b => b == buff || b == "plague_bearer_at_max_damage");

        // Closed, the client is not sent any.
        s = World("-all");
        Assert.Empty(Shown(0.1, 1));
        Assert.Contains(buff, s.BuffsOn(s.PlayerId));
    }

    // A stage more is news of the same buff.
    [Fact]
    public void Arctic_Armours_stages_count_up_on_one_instance()
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        var gem = SkillsWestWorldPoe2.Gem("ArcticArmourPlayer");
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new SavedGem(gem.Hash, 20, 0)], []);
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.BonusSpirit += 1000;
        s.Untried = InstanceSessionPoe2.UntriedFrom("arctic_armour_stationary_stage");
        int row = s.Buffs.Find("arctic_armour_stationary_stage")!.Row;
        var stages = SkillsWestWorldPoe2.Run(s, 0.1, 6).Select(m => m.Message).Where(m => Id(m) == "01EB" && RowOf(m) == row).ToList();
        Assert.Equal(5, stages.Count);
        Assert.Single(stages.Select(m => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13))).Distinct());
    }

    static ushort RowOf(byte[] add) => BinaryPrimitives.ReadUInt16BigEndian(add.AsSpan(15));

    // The shipped table (scripts/re/poe2/buff-lists.json, measured on client 27491293): the client reads these rows' list
    // without looking at its length, and the server has nothing to put into it, or its list was never sent to a client (Untried).
    [Theory]
    [InlineData("aegis_spell_buff")]
    [InlineData("aegis_spell_depleted")]
    [InlineData("attrition_reservation")]
    [InlineData("time_of_need_reservation")]
    [InlineData("spectral_bells_buff")]
    [InlineData("pyromantic_pact_reservation")]
    [InlineData("elemental_conflux_reservation")]
    [InlineData("shard_despoiler_reservation")]
    [InlineData("shadow_dark_whispers")]
    [InlineData("arctic_armour_stationary_stage")]
    [InlineData("leech_bearer_buff")]
    [InlineData("stealth_reservation")]
    [InlineData("tempest_bell_combo_tracker")]   // ended the real client: registered twice, and only one factory reads the list
    [InlineData("corrupted_blood")]   // follows another pointer of the buff
    public void A_buff_that_would_end_the_client_stays_on_the_server(string buff)
    {
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200));
        s.Buffs = PresetWorldPoe2.BuffRows;
        s.Untried = InstanceSessionPoe2.UntriedFrom("-all");
        Assert.NotNull(s.Buffs.Find(buff));

        Assert.Empty(s.ApplyBuff(Player, buff, 5, 0));
        Assert.Equal(1, s.BuffsWithheld);
        Assert.True(s.HasBuff(Player, buff, 1));                         // its effects are the server's
        Assert.DoesNotContain(s.Tick(6), m => Id(m) == "01EC");
    }

    // Its list is read from the client's code (InstanceSessionPoe2.CorruptedBlood.cs): it is sent with one by default, not where it is closed
    // (Untried), and never without a list.
    [Fact]
    public void Corrupted_blood_is_sent_with_its_list_alone()
    {
        Assert.Contains("corrupted_blood", InstanceSessionPoe2.UntriedNames);
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200));
        s.Buffs = PresetWorldPoe2.BuffRows;
        Assert.Contains("corrupted_blood", InstanceSessionPoe2.UntriedFrom(null));
        s.Untried = InstanceSessionPoe2.UntriedFrom("-corrupted_blood");
        foreach (uint on in new[] { Player, s.MonsterId(0) })
        {
            Assert.Empty(s.ApplyBuff(on, "corrupted_blood", 5, 0, data: [1, 0, 0]));
            Assert.True(s.HasBuff(on, "corrupted_blood", 1));
            Assert.Empty(s.RemoveBuff(on, "corrupted_blood"));
        }
        s.Untried = InstanceSessionPoe2.UntriedFrom(null);
        Assert.Empty(s.ApplyBuff(Player, "corrupted_blood", 5, 2));
    }

    // The client finds the buff to remove by its number on the object: a number still on it must not be given again.
    [Fact]
    public void Buff_numbers_that_start_again_pass_over_the_ones_still_on_the_object()
    {
        var other = ChilledRow with { Id = "other", Row = 2 };
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200));
        s.Buffs = new Poe2Buffs([ChilledRow, other]);
        var sent = new List<byte[]>(s.ApplyBuff(Player, "chilled", double.PositiveInfinity, 0));   // an aura: on to the end
        ushort aura = Assert.Single(s.BuffInstancesShown).Instance;
        for (int n = 0; n < 65540; n++) sent.AddRange(s.ApplyBuff(Player, "other", double.PositiveInfinity, 0));

        Assert.Equal(2, CheckBookkeeping(sent).Count);   // no number twice at a time, nor one taken off that the other has
        Assert.Contains((Player, aura), s.BuffInstancesShown);
        Assert.DoesNotContain(sent, m => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) == 0);
    }

    // Seven implementations (eight rows) read nothing by the measurement; nobody has checked that (buff_impls.py, UNVERIFIED).
    [Fact]
    public void The_unverified_rows_stay_withheld()
    {
        string[] unverified = ["GolemBallPet", "PenanceBrandCharge", "DelveAntiLightAura", "VaalRighteousFireDurationBuff", "StormBarrierBuff",
            "MtxCorpsebloomVisuals", "VaalRejuvenationTotemBuff"];
        var rows = Enumerable.Range(0, ushort.MaxValue).Select(PresetWorldPoe2.BuffRows.FindRow).OfType<Poe2Buffs.Buff>().Where(b => unverified.Contains(b.Implementation)).ToList();
        Assert.Equal(8, rows.Count);
        Assert.DoesNotContain(rows, b => b.Sendable());
    }

    [Theory]
    [InlineData("frozen")]
    [InlineData("parried")]
    [InlineData("blood_boil_stack")]
    [InlineData("bloodstained_banner_buff_aura")]
    [InlineData("curse_vulnerability")]
    public void A_buff_that_lives_with_an_empty_list_is_still_sent(string buff)
    {
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200));
        s.Buffs = PresetWorldPoe2.BuffRows;

        Assert.Single(s.ApplyBuff(Player, buff, 5, 0), m => Id(m) == "01EB");
        Assert.Equal(0, s.BuffsWithheld);
    }

    // A table whose lists are not proven to be this client's: rows with an object on the client stay on the server, the others go out.
    const string Old = """
        [{"id":"contagion","row":499,"visual":520,"values":0,"extra":false,"stats":[],"implementation":"ContagionDebuff","list":0},
         {"id":"tempest_bell_combo_tracker","row":2,"values":0,"extra":false,"stats":[],"implementation":"TempestBellComboTracker","list":0},
         {"id":"plain","row":3,"values":0,"extra":false,"stats":[],"implementation":"","list":0}]
        """;

    [Theory]
    [InlineData("{0}", "does not say which client")]                                                      // from before the stamp: every list 0
    [InlineData("{{\"rows\":{0}}}", "does not say which client")]
    [InlineData("{{\"client\":\"1-2\",\"checked\":3,\"rows\":{0}}}", "measured on client 1-2")]
    [InlineData("{{\"client\":\"{1}\",\"checked\":2,\"rows\":{0}}}", "only 2 of its 3 rows")]
    [InlineData("{{\"client\":\"{1}\",\"rows\":{0}}}", "only 0 of its 3 rows")]
    public void An_unproven_table_withholds_every_buff_with_an_object(string form, string reason)
    {
        var table = LoadText(string.Format(form, Old, Poe2Buffs.Client));
        Assert.Contains(reason, table.Unsafe);
        var s = SpellsPoe2Tests.InWorld(Contagion, 10, (240, 200));
        s.Buffs = table;
        Assert.Empty(s.ApplyBuff(Player, "contagion", 5, 0));
        Assert.Empty(s.ApplyBuff(Player, "tempest_bell_combo_tracker", 5, 0));
        Assert.Equal(2, s.BuffsWithheld);
        Assert.Single(s.ApplyBuff(Player, "plain", 5, 0), m => Id(m) == "01EB");
    }

    [Fact]
    public void A_missing_table_is_unsafe_and_sends_nothing()
    {
        var table = Poe2Buffs.Load(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        Assert.Contains("missing", table.Unsafe);
        Assert.Equal(0, table.Count);
    }

    // The table in data/ and the one in the repository were measured on the client the server is for.
    [Fact]
    public void The_shipped_table_is_proven()
    {
        if (!PresetWorldPoe2.Ready) return;
        Assert.Null(PresetWorldPoe2.BuffRows.Unsafe);
        Assert.Equal((8, 2), (PresetWorldPoe2.BuffRows.Find("contagion")!.List, PresetWorldPoe2.BuffRows.Find("tempest_bell_combo_tracker")!.List));
    }

    static Poe2Buffs LoadText(string text)
    {
        string path = Path.GetTempFileName();
        try { File.WriteAllText(path, text); return Poe2Buffs.Load(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_reads_the_implementation_and_the_list()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""
                {"client":"{{Poe2Buffs.Client}}","checked":2,"rows":[
                 {"id":"contagion","row":499,"invisible":false,"visual":520,"values":0,"extra":false,"stats":[],"implementation":"ContagionDebuff","list":8},
                 {"id":"old","row":3,"values":0,"extra":false,"stats":[]}
                ]}
                """);
            var table = Poe2Buffs.Load(path);
            Assert.Equal(("ContagionDebuff", (int?)8), (table.Find("contagion")!.Implementation, table.Find("contagion")!.List));
            Assert.Null(table.Find("old")!.List);
            Assert.False(table.Find("contagion")!.Sendable());
            Assert.True(table.Find("contagion")!.Sendable(8));
            Assert.False(table.Find("old")!.Sendable());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_refresh_removes_the_shown_instance_and_a_withheld_one_is_never_removed()
    {
        var s = SpellsPoe2Tests.InWorld(Contagion, 1000, (240, 200));
        s.Buffs = new Poe2Buffs([ContagionRow, ChilledRow]);
        uint m = s.MonsterId(0);

        var first = s.ApplyBuff(m, "chilled", 2, 0, values: [-30]).ToList();
        var again = s.ApplyBuff(m, "chilled", 2, 0.5, values: [-30]).ToList();
        Assert.Equal(["01EB"], first.Select(Id));
        Assert.Equal(["01EC", "01EB"], again.Select(Id));
        Assert.Equal(first[0].AsSpan(13, 2).ToArray(), again[0].AsSpan(13, 2).ToArray());   // the old instance goes

        Assert.Empty(s.ApplyBuff(m, "contagion", 2, 0));                 // withheld: no data
        Assert.Empty(s.RemoveBuff(m, "contagion"));                      // so nothing to remove
        var all = first.Concat(again).Concat(s.RemoveBuff(m, "chilled")).ToList();
        Assert.Empty(CheckBookkeeping(all));
        Assert.Empty(s.BuffInstancesShown);
    }

    [Fact]
    public void A_buff_shown_then_withheld_then_shown_again_is_removed_once_for_each_time_it_was_shown()
    {
        var s = SpellsPoe2Tests.InWorld(Contagion, 1000, (240, 200));
        uint m = s.MonsterId(0);
        var (shown, hidden) = (new Poe2Buffs([ChilledRow]), new Poe2Buffs([ChilledRow with { Implementation = "ContagionDebuff", List = 8 }]));
        var all = new List<byte[]>();
        List<byte[]> Apply(Poe2Buffs table, double now)
        {
            s.Buffs = table;
            var sent = s.ApplyBuff(m, "chilled", 2, now, values: [-30]).ToList();
            all.AddRange(sent);
            return sent;
        }
        Assert.Equal(["01EB"], Apply(shown, 0).Select(Id));
        Assert.Equal(["01EC"], Apply(hidden, 0.3).Select(Id));             // the shown one goes; the new one is not told
        Assert.Empty(CheckBookkeeping(all));
        Assert.Contains("chilled", s.BuffsOn(m));
        Assert.Empty(Apply(hidden, 0.6));
        Assert.Equal(["01EB"], Apply(shown, 0.9).Select(Id));
        Assert.Single(CheckBookkeeping(all));
        for (double t = 1; t < 4; t += 0.1) all.AddRange(s.Tick(t));
        Assert.Empty(CheckBookkeeping(all));
        Assert.DoesNotContain("chilled", s.BuffsOn(m));
        Assert.Empty(s.BuffInstancesShown);
    }
}

/// <summary>A corpse a raise takes away (0x2fa) loses its buffs without a message: the client dropped them with it.</summary>
public class BuffsOfRemovedObjectsPoe2Tests
{
    [Fact]
    public void A_corpse_taken_by_unearth_gets_no_buff_removal()
    {
        var session = MinionsPoe2Tests.InWorld();
        session.Buffs = new Poe2Buffs([new Poe2Buffs.Buff("chilled", 1, false, 3, 1, true, [], "Chill", 0)]);
        uint corpse = session.MonsterId(0);
        Assert.Equal("01EB", Convert.ToHexString(session.ApplyBuff(corpse, "chilled", 3, 0, values: [-30]).Single(), 0, 2));

        var sent = new List<byte[]>(session.Handle(MinionsPoe2Tests.CastEast, 0));
        for (double t = 0.1; t <= 4; t += 0.1) sent.AddRange(session.Tick(t));

        Assert.Contains(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(corpse)));
        Assert.DoesNotContain(sent, m => Convert.ToHexString(m, 0, 2) == "01EC");
        Assert.Empty(session.BuffsOn(corpse));
    }

    [Fact]
    public void A_consumed_corpse_gets_no_removal_and_the_other_one_gets_its_own()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: [new(MinionsPoe2Tests.Unearth, 1, 1, Minion: true)]),
            monsters: [MinionsPoe2Tests.Monster("Metadata/Monsters/Zombies/Corpse", 1736, 210, 0), MinionsPoe2Tests.Monster("Metadata/Monsters/Zombies/Other", 1735, 100, 0)],
            minion: MinionsPoe2Tests.Monster(Poe2Monsters.UnearthMinion, 1706, 0, 40, damage: 6), random: new Random(1));
        session.Handle(WornStats.AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Buffs = new Poe2Buffs([new Poe2Buffs.Buff("chilled", 1, false, 3, 1, true, [], "Chill", 0)]);
        var (eaten, left) = (session.MonsterId(0), session.MonsterId(1));
        var on = new[] { eaten, left }.Select(id => session.ApplyBuff(id, "chilled", 3, 0, values: [-30]).Single()).ToList();

        var sent = new List<(double T, byte[] M)>(session.Handle(MinionsPoe2Tests.CastEast, 0).Select(m => (0.0, m)));
        for (double t = 0.1; t <= 4; t += 0.1) sent.AddRange(session.Tick(t).Select(m => (t, m)));

        Assert.Single(sent, s => s.M.SequenceEqual(InstanceProtocolPoe2.RemoveObject(eaten)));
        Assert.DoesNotContain(sent, s => s.M.SequenceEqual(InstanceProtocolPoe2.RemoveObject(left)));
        var (at, off) = Assert.Single(sent, s => Convert.ToHexString(s.M, 0, 2) == "01EC");
        Assert.Equal(on[1][2..6], off[2..6]);                              // the other corpse's
        Assert.Equal(on[1][13..15], off[13..15]);
        Assert.InRange(at, 2.95, 3.15);
        Assert.Empty(session.BuffsOn(eaten));
        Assert.Empty(session.BuffsOn(left));
    }
}
