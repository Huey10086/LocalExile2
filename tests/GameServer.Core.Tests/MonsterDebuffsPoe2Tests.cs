using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The curses monsters cast on the player: excerpts of data/poe2/monster-skills.json (build 27491293), used by the session's own AI.</summary>
public class MonsterDebuffsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Mage = "Metadata/Monsters/TheLieutenantMage/TheLieutenantMage_", Shaman = "Metadata/Monsters/SerpentClanMonster/SerpentClanCaster",
        Ribrattle = "Metadata/Monsters/PitifulFabrications/Canopy/PitifulFabrication02";

    const string Json = """
    {"monsters": [
     {"id":"Metadata/Monsters/TheLieutenantMage/TheLieutenantMage_","name":"Gemling Mage","skills":[
      {"effect":1981,"id":"VoidMageElementalWeakness","active":"elemental_weakness","castMs":1000,"levels":[[1,34666,42791]],"animation":"SpellNovaEpic","cooldownMs":8000,"stats":{"curse_delay_duration_ms":1500,"base_skill_effect_duration":8000,"active_skill_base_area_of_effect_radius":26,"base_skill_buff_all_elements_resistance_%_to_apply":-30,"spell_maximum_action_distance_+%":-30},"flags":["base_deal_no_damage"],"role":"move"}]},
     {"id":"Metadata/Monsters/SerpentClanMonster/SerpentClanCaster","name":"Serpent Shaman","tags":["caster"],"skills":[
      {"effect":8530,"id":"SerpentClanCurse","active":"vulnerability","castMs":1500,"levels":[[1,40979,48792]],"animation":"SpellBuff","cooldownMs":6000,"stats":{"base_skill_effect_duration":4000,"physical_damage_taken_+%":30,"active_skill_area_of_effect_radius_+%_final":9},"role":"move"}]},
     {"id":"Metadata/Monsters/PitifulFabrications/Canopy/PitifulFabrication02","name":"Ribrattle","skills":[
      {"effect":8953,"id":"AzmeriFabricationTemporalChains","active":"temporal_chains","castMs":1000,"levels":[[1,41998,50248]],"stats":{"base_skill_debuff_action_speed_+%_final_to_inflict":-30,"base_temporal_chains_other_buff_time_passed_+%_to_apply":-38,"active_skill_area_of_effect_radius_+%_final":100},"flags":["base_deal_no_damage","curse_apply_as_aura","infinite_skill_effect_duration"],"role":"move"},
      {"effect":8954,"id":"AzmeriFabricationEnfeeble","active":"enfeeble","castMs":1000,"levels":[[1,41999,50249]],"stats":{"base_skill_buff_damage_+%_final_to_apply":-60,"active_skill_area_of_effect_radius_+%_final":100},"flags":["base_deal_no_damage","curse_apply_as_aura","infinite_skill_effect_duration"],"role":"move"}]}
    ]}
    """;
    static readonly Poe2MonsterSkills Table = Poe2MonsterSkills.Parse(Json);

    static Poe2Monster Caster(string id, int x)
    {
        var level = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        var variety = new Poe2Monsters.Variety(id, 260, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 0, MaxAgroRange: 60);
        var m = new Poe2Monster(id, 260, 10, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents), variety, level, null);
        return m with { Kit = Poe2MonsterSkills.Build(Table.Find(id), m) };
    }

    static InstanceSessionPoe2 With(string id, int x = 215)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [Caster(id, x)], random: new Random(1)) { MonsterSkillsEnabled = true };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    // When the player is first (not) cursed after `from`.
    static double When(InstanceSessionPoe2 s, bool cursed, double from, double most = 30)
    {
        for (double t = from; t < from + most; t += 0.05)
        {
            s.Tick(t);
            if (s.PlayerCurses(s.GameTime(t)).Count > 0 == cursed) return t;
        }
        return double.NaN;
    }

    [Theory]
    [InlineData(Mage, InstanceSessionPoe2.ElementalWeaknessCurse, 8.0)]
    [InlineData(Shaman, InstanceSessionPoe2.VulnerabilityCurse, 4.0)]
    public void A_monsters_curse_lands_and_lasts_as_long_as_its_skill_says(string id, string curse, double seconds)
    {
        var s = With(id);
        double from = When(s, true, 0);

        Assert.Equal([curse], s.PlayerCurses(from));
        double until = When(s, false, from);
        // The mage's cooldown is as long as its curse, which may be renewed; the shaman's is longer than its own.
        if (id == Shaman) Assert.InRange(until - from, seconds - 0.1, seconds + 0.1);
        else Assert.True(double.IsNaN(until) || until - from >= seconds - 0.1, $"{until - from} s");
    }

    [Fact]
    public void The_curses_values_are_the_skills()
    {
        MonsterCurse Of(string id, string skill) => Poe2MonsterSkills.CurseOf(Table.Find(id)!.Skills.Single(s => s.Id == skill));

        var weakness = Of(Mage, "VoidMageElementalWeakness");
        Assert.Equal(("elemental_resistance_%_from_curse", -30), Assert.Single(weakness.Stats));
        Assert.Equal((8.0, 1.5, false), (weakness.Seconds, weakness.DelaySeconds, weakness.Aura));
        var chains = Of(Ribrattle, "AzmeriFabricationTemporalChains");
        Assert.Equal([("action_speed_+%_final_from_temporal_chains", -30), ("buff_time_passed_+%_other_than_temporal_chains", -38)], chains.Stats);
        Assert.True(chains.Aura && double.IsPositiveInfinity(chains.Seconds));
        Assert.Equal(("damage_+%_final_from_enfeeble", -60), Assert.Single(Of(Ribrattle, "AzmeriFabricationEnfeeble").Stats));
    }

    // The skill's own cooldown, 8 s (ours) for one without; the mage's reach is 30 % less.
    [Theory]
    [InlineData(Mage, 8, 21)]
    [InlineData(Shaman, 6, 30)]
    [InlineData(Ribrattle, 8, 30)]
    public void A_curse_has_its_skills_cooldown_and_reach(string id, double cooldown, double reach)
    {
        var curses = Caster(id, 215).Kit!.Moves.Where(m => m.Kind == MonsterMoveKind.Curse).ToList();
        Assert.NotEmpty(curses);
        Assert.All(curses, m => Assert.Equal((cooldown, reach), (m.CooldownSeconds, m.MaxCells)));
    }

    // Thief's Torment, "50% reduced Duration of Curses on you".
    [Theory]
    [InlineData(0, 8)]
    [InlineData(-50, 4)]
    [InlineData(50, 12)]
    [InlineData(-100, 0)]
    public void A_curses_duration_on_the_player_is_changed_by_his_own_stat(int percent, double lasts)
    {
        var s = With(Shaman, x: 330);
        s.BonusPlayerStats["self_curse_duration_+%"] = percent;
        s.Tick(0.9);
        s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 8, [("damage_+%_final_from_enfeeble", -20)], 1).ToList();
        Assert.Equal(lasts > 0 ? 1 : 0, s.PlayerCurses(1 + lasts - 0.1).Count);
        Assert.Empty(s.PlayerCurses(1 + lasts + 0.1));

        // An aura's has no duration.
        var aura = With(Ribrattle);
        aura.BonusPlayerStats["self_curse_duration_+%"] = percent;
        double t = When(aura, true, 0);
        Assert.True(double.IsNaN(When(aura, false, t, 10)));
    }

    [Fact]
    public void Of_two_curse_auras_one_is_on_the_player_and_it_stays()
    {
        var s = With(Ribrattle);
        double t = When(s, true, 0);
        string first = Assert.Single(s.PlayerCurses(t));

        for (double end = t + 20; t < end; t += 0.05) { s.Tick(t); Assert.Equal([first], s.PlayerCurses(t)); }
    }

    [Fact]
    public void A_curse_does_not_reach_a_player_far_away()
    {
        Assert.True(double.IsNaN(When(With(Shaman, x: 330), true, 0, 15)));
    }

    // It curses in 1.5 s of cast; the mage's curse then falls 1.5 s later.
    [Theory]
    [InlineData(Mage, 1.6, false)]
    [InlineData(Mage, 1.4, true)]
    [InlineData(Shaman, 0.1, false)]
    public void A_curse_needs_its_caster_alive_at_the_contact_only(string id, double before, bool cursed)
    {
        double lands = When(With(id), true, 0);
        var s = With(id);
        Assert.True(double.IsNaN(When(s, true, 0, lands - before)));
        WornStats.SetMonsterLife(s, 0, 0);
        Assert.Equal(cursed, !double.IsNaN(When(s, true, lands - before, 3)));
    }

    // Maim until 5 s, Hinder until 7 s: 30 % each, multiplied.
    [Fact]
    public void The_walk_is_as_fast_again_when_a_slow_runs_out()
    {
        var s = With(Shaman, x: 330);
        s.Tick(0.9);
        double speed = s.Walk.Speed;
        s.MaimPlayer(1).ToList();
        s.HinderPlayer(3).ToList();
        void Until(double from, double to, double percent)
        {
            for (double t = from; t < to; t += 1 / 30.0) s.Tick(t);
            Assert.Equal(speed * percent / 100, s.Walk.Speed, 3);
        }
        Until(3, 4.9, 49);
        Until(4.9, 5.1, 70);
        Until(5.1, 6.9, 70);
        Until(6.9, 7.1, 100);
        Assert.Equal(0, s.PlayerMovementSlow(7.1));
    }

    static readonly Poe2Buffs AuraRows = new([new(InstanceSessionPoe2.TemporalChainsCurse, 1, false, null, 2, false, []), new(InstanceSessionPoe2.EnfeebleCurse, 2, false, null, 1, false, [])]);

    [Fact]
    public void A_resurrection_takes_the_slows_and_a_curse_auras_buff_off()
    {
        var s = With(Ribrattle, x: 240);
        s.Buffs = AuraRows;
        double speed = s.Walk.Speed;
        Assert.True(double.IsNaN(When(s, true, 0, 3)));
        s.Walk.Place(225, 200, 3);
        double t = When(s, true, 3);
        ushort curse = Assert.Single(s.BuffInstancesShown).Instance;
        s.HinderPlayer(t).ToList();
        s.WitherPlayer(30, t).ToList();
        Assert.True(s.Walk.Speed < speed * 0.75);

        WornStats.Set(s, "_playerLife", 0);
        var sent = s.Handle(Convert.FromHexString("006C0000"), t + 0.02);
        Assert.Contains(sent, m => m.SequenceEqual(InstanceBuffsPoe2.RemoveBuff(s.PlayerId, curse)));
        Assert.Equal(speed, s.Walk.Speed, 3);
        Assert.Equal((0, 0, 0), (s.BuffsOn(s.PlayerId).Count, s.PlayerWithered(t + 0.02), s.PlayerCurses(t + 0.02).Count));
        Assert.True(double.IsNaN(When(s, true, t + 0.05, 5)));   // 40 cells from the aura
    }

    // Beside the aura it is there again, once.
    [Fact]
    public void A_resurrection_inside_a_curse_aura_leaves_one_curse()
    {
        var s = With(Ribrattle);
        s.Buffs = AuraRows;
        double t = When(s, true, 0);
        WornStats.Set(s, "_playerLife", 0);
        s.Handle(Convert.FromHexString("006C0000"), t + 0.02);
        t = When(s, true, t + 0.05);
        Assert.Equal(s.PlayerCurses(t), s.BuffsOn(s.PlayerId));
        Assert.Single(s.PlayerCurses(t));
    }

    // BuffDefinitions utility_charm_curse_immunity: "All Curses have been removed from you, and Curses cannot be inflicted on you."
    // It holds two uses of 3 s; without charges the aura curses for good.
    [Fact]
    public void A_cleansing_charm_keeps_a_curse_aura_off_while_it_has_charges()
    {
        if (!ItemWorldPoe2.Ready) return;
        var charm = ItemWorldPoe2.Types.Values.First(t => t.Name == "Cleansing Charm");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(charm, implicits: [new SavedMod(charm.Implicits![0].Hash, [1])]) with { InventoryId = 12, X = 2 }],
            monsters: [Caster(Ribrattle, 215)]);
        (s.CharmTriggers, s.MonsterSkillsEnabled) = (true, true);
        int Charges() => s.Flasks.Single().Item.Charges;
        int held = Charges();
        double t = 0;
        while (t < 20 && Charges() == held) s.Tick(t += 0.05);
        int each = held - Charges();
        Assert.True(each > 0);
        double used = t;
        for (; t < used + 2.9; s.Tick(t += 0.05))
        {
            Assert.Empty(s.PlayerCurses(t));
            Assert.Equal(held - each, Charges());
        }
        Assert.False(double.IsNaN(When(s, true, t)));
        Assert.True(Charges() < each);
    }

    static readonly byte[] Pause = Convert.FromHexString("01FF0001"), Resume = Convert.FromHexString("01FF0000");

    // The Esc menu for 20 s; the frames of the server go on. Whether the player was cursed at each.
    static List<bool> Paused(InstanceSessionPoe2 s, double from)
    {
        List<bool> cursed = [];
        s.Handle(Pause, from);
        for (double t = from + 0.05; t < from + 19.98; t += 0.05) { s.Tick(t); cursed.Add(s.PlayerCurses(from).Count > 0); }
        s.Handle(Resume, from + 20);
        return cursed;
    }

    [Fact]
    public void A_curse_keeps_its_rest_over_a_pause()
    {
        var s = With(Shaman);
        double from = When(s, true, 0);
        Assert.DoesNotContain(false, Paused(s, from + 1));
        Assert.InRange(When(s, false, from + 21.05) - from, 23.9, 24.1);
    }

    [Fact]
    public void A_curse_on_its_way_waits_for_the_end_of_a_pause()
    {
        double lands = When(With(Mage), true, 0);
        var s = With(Mage);
        Assert.True(double.IsNaN(When(s, true, 0, lands - 0.77)));             // 1.5 s from the cast to the curse
        Assert.DoesNotContain(true, Paused(s, lands - 0.75));
        Assert.InRange(When(s, true, lands + 19.3) - lands, 19.9, 20.1);
    }
}
