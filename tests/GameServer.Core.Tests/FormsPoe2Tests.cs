using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The animal forms (InstanceSessionPoe2.Forms.cs) with the real game data.</summary>
public class FormsPoe2Tests
{
    static InstanceSessionPoe2 Druid(string effect, params string[] others) =>
        Fight(effect, 1, [Still(212, 200)], CharacterClass.Druid, null, others);

    [Theory]
    [InlineData("BearMaulPlayer", Poe2ShapeShiftForm.Bear)]
    [InlineData("FuriousSlamPlayer", Poe2ShapeShiftForm.Bear)]
    [InlineData("WolfPouncePlayer", Poe2ShapeShiftForm.Wolf)]
    [InlineData("LunarAssaultPlayer", Poe2ShapeShiftForm.Wolf)]
    [InlineData("RollingMagmaPlayer", Poe2ShapeShiftForm.Wyvern)]
    [InlineData("WyvernRendPlayer", Poe2ShapeShiftForm.Wyvern)]
    public void A_skill_turns_the_player_into_its_animal(string effect, Poe2ShapeShiftForm form)
    {
        if (!Ready) return;
        var s = Druid(effect);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal(form, s.Form);
    }

    // Every skill by its table row; Stormhunt has no type that says it is a wolf's.
    [Fact]
    public void A_skill_s_form_is_its_row_s()
    {
        if (!Ready) return;
        var gems = PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Form is 1 or 2 or 4 && !g.Is("Triggered")).ToList();
        Assert.True(gems.Count > 15);
        Assert.All(gems, g => Assert.Equal((Poe2ShapeShiftForm)g.Effect.Form, Poe2ShapeShiftForms.Of(g.Effect)));
        Assert.Equal(["StormhuntPlayer"], gems.Where(g => !g.Is("Shapeshift")).Select(g => g.Effect.Id));
        Assert.DoesNotContain(PresetWorldPoe2.Gems.Gems, g => g.Is("Shapeshift") && g.Effect.Form == 0);
    }

    // The clips of the animal's own ACT, whatever is in the hands; the bear's Maul has others when it stands.
    [Fact]
    public void An_animal_s_attack_is_timed_by_the_animal_s_clip()
    {
        if (!Ready) return;
        const string druid = "Metadata/Characters/StrInt/StrIntFour";
        var clips = PresetWorldPoe2.Clips;
        var (magma, gap) = clips.Contact(druid, "RollingMagmaPlayer", null, null, 1);
        Assert.Null(gap);
        Assert.Equal(0.408, Assert.Single(magma!.Contacts), 3);
        Assert.Contains("other stance", clips.Contact(druid, "BearMaulPlayer", null, null, 1).Gap, StringComparison.Ordinal);
        Assert.True(clips.Has(druid, "StormhuntPlayer|perfect", null, null));
    }

    const string Talisman = "Metadata/Items/Weapons/TwoHandWeapons/Talismans/Talisman1";

    static InstanceSessionPoe2 WithTalisman(IEnumerable<int>? bar = null, Action<IReadOnlyList<int>>? save = null)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "WolfArcticHowlPlayer");
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Druid, [new(gem.Hash, 1, 0)], [Still(212, 200)], random: new Random(1), skillSlots: bar, onSkillSlots: save);
        s.PlayerClips = PresetWorldPoe2.Clips;
        PutOn(s, Poe2Equipment.Weapon1Row);     // as it comes: "wear" chooses the gem's form
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static void PutOn(InstanceSessionPoe2 s, byte row)
    {
        var type = PresetWorldPoe2.Items[Talisman];
        var sent = new List<byte[]>();
        Assert.True(SceneSetup.PutOn(s, Poe2Items.Create(type), type, row, sent));
        SceneSetup.Dressed(s, sent);
    }

    static byte[] Choose(byte set, byte row) => Convert.FromHexString($"032300{set:X2}{row:X2}");

    static string? OwnAttack(InstanceSessionPoe2 s) => s.PlayerEffectId(Poe2StartingSkills.WeaponAttackId);

    static void Attack(InstanceSessionPoe2 s, double at)
    {
        var c = s.MonsterCell(0, at);
        s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), c.X, c.Y), at);
        for (double t = at + 1 / 30.0; t < at + 2; t += 1 / 30.0)
        {
            if (t < at + 0.09 && t > at + 0.05) s.Handle(Release, t);
            s.Tick(t);
        }
    }

    // CharacterShapeShiftBasicSkills: the bear's Maul, the wolf's Shred, the wyvern's Rend. A talisman had no attack of its own, and Default Attack, a human action, has no
    // animation in an animal (real client: none of 70 after Arctic Howl, Ferocious Roar and Lunar Blessing).
    [Theory]
    [InlineData(0, "BearMaulPlayer", Poe2ShapeShiftForm.Bear)]
    [InlineData(1, "WolfShredPlayer", Poe2ShapeShiftForm.Wolf)]
    [InlineData(2, "WyvernRendPlayer", Poe2ShapeShiftForm.Wyvern)]
    public void A_talisman_s_own_attack_is_the_chosen_form_s(byte row, string effect, Poe2ShapeShiftForm form)
    {
        if (!Ready) return;
        var s = WithTalisman();
        var sent = s.Handle(Choose(0, row), 0.5);
        Assert.Equal(row != 0, sent.Count > 0);             // the bear's is what set I begins with
        Assert.Equal(effect, OwnAttack(s));
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        var record = s.PlayerSkills.Single(k => k.Id == Poe2StartingSkills.WeaponAttackId);
        // As the other weapons' own attacks: the level the character has reached.
        int reached = gem.RequiredLevels.Where(r => r.Character <= (int)WornStats.Get(s, "_level")!).Max(r => r.GemLevel);
        var level = gem.Levels.Single(l => l.GemLevel == reached);
        Assert.Equal(level.EffectsPerLevelRow, record.EffectsPerLevelRow);
        Assert.Equal(level.StatSetRows.Skip(1), record.AdditionalStatSetRows ?? []);
        double life = s.MonsterLife(0);
        Attack(s, 1);
        Assert.Equal(form, s.Form);
        Assert.True(s.MonsterLife(0) < life);
    }

    [Fact]
    public void After_a_wolf_s_howl_the_wolf_s_attack_leaves_her_a_wolf()
    {
        if (!Ready) return;
        var s = WithTalisman();
        s.Handle(Choose(0, 1), 0.5);
        Use(s, 1, 3.5, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Wolf, s.Form);
        Attack(s, 4);
        Assert.Equal(Poe2ShapeShiftForm.Wolf, s.Form);
    }

    // A bar saved before a talisman had an attack of its own; a key the player gave Default Attack beside it stays.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_saved_default_attack_gives_its_key_to_the_talisman_s(bool both)
    {
        if (!Ready) return;
        IReadOnlyList<int>? bar = null;
        var first = WithTalisman(save: b => bar = b);
        first.Handle(Choose(0, 1), 0.5);
        const int own = 2 << 24 | (int)Poe2StartingSkills.WeaponAttackId;
        int[] saved = [2 << 24 | (int)Poe2StartingSkills.PunchId, .. both ? [5 << 24 | (int)Poe2StartingSkills.WeaponAttackId] : Array.Empty<int>()];
        IReadOnlyList<int>? after = null;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Druid, [], [Still(212, 200)], items: first.SavedItems, skillSlots: saved, onSkillSlots: b => after = b);
        s.Handle(Choose(0, 1), 0.5);
        Assert.Equal(!both, after!.Contains(own));
    }

    [Fact]
    public void The_chosen_form_is_each_weapon_set_s_and_is_kept()
    {
        if (!Ready) return;
        IReadOnlyList<int>? bar = null;
        var s = WithTalisman(save: b => bar = b);
        Assert.Empty(s.Handle(Choose(1, 2), 0.5));           // the other set holds no talisman
        Assert.Equal("BearMaulPlayer", OwnAttack(s));
        s.Handle(Choose(0, 1), 0.6);
        Assert.Empty(s.Handle(Choose(0, 3), 0.7));           // the table has three
        Assert.Equal("WolfShredPlayer", OwnAttack(WithTalisman(bar)));
        // Enter area tells the client the three rows again.
        var enter = InstanceProtocolPoe2.EnterArea([], [], [1, 2, 2], 7);
        Assert.Equal(new byte[] { 0, 0, 0, 7, 0, 1, 0, 1, 2, 2, 0, 0 }, enter[^12..]);
        Assert.Contains(WithTalisman(bar).EnterWorld(), m => m.Length > 12 && m.AsSpan(m.Length - 5).SequenceEqual(new byte[] { 1, 2, 2, 0, 0 }));
    }

    static int? SetForm(InstanceSessionPoe2 s, int set) =>
        s._player.WeaponSetStats![set].Where(k => k.Key == InstanceSessionPoe2.TalismanFormStat).Select(k => (int?)k.Value).SingleOrDefault();

    // weapon_set_inherent_shapeshift_form: "Talismans allow you to use Shapeshifting Skills associated with the Talisman's current form" (KeywordPopups 119).
    [Fact]
    public void Each_weapon_set_s_list_has_the_form_of_its_talisman()
    {
        if (!Ready) return;
        Assert.Equal(0x5d8eu, InstanceSessionPoe2.TalismanFormStat);
        var s = WithTalisman();
        Assert.Equal((1, null), (SetForm(s, 0), SetForm(s, 1)));       // a bear; no talisman
        foreach (var (row, form) in new[] { ((byte)1, 2), ((byte)2, 4), ((byte)0, 1) })
        {
            var sent = s.Handle(Choose(0, row), 0.5 + row);
            Assert.Equal(form, SetForm(s, 0));
            // The client judges a skill as its record or the look comes, so the stats go before both.
            int stats = sent.ToList().FindIndex(m => m[0] == 0x01 && m[1] == 0xd3), record = sent.ToList().FindIndex(m => m[0] == 0x02 && m[1] == 0xf9);
            Assert.InRange(stats, 0, record - 1);
        }
        s.Arrange("wear", 5, "Metadata/Items/Weapons/TwoHandWeapons/TwoHandMaces/FourTwoHandMace1");
        Assert.Null(SetForm(s, 0));
    }

    [Theory]
    [InlineData("FuriousSlamPlayer", 0, 1)]
    [InlineData("WolfPouncePlayer", 1, 0)]
    [InlineData("RollingMagmaPlayer", 2, 0)]
    public void A_talisman_takes_only_the_skills_of_its_form(string effect, byte row, byte other)
    {
        if (!Ready) return;
        var s = Druid(effect);
        s.Arrange("wear", 0.01, Talisman);
        s.Handle(Choose(0, other), 0.5);
        Use(s, 1, 3, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        s.Handle(Choose(0, row), 3.5);
        Use(s, 4, 6, 12, target: 0);
        Assert.NotEqual(Poe2ShapeShiftForm.Human, s.Form);
    }

    // ignore_talisman_inherent_form_restriction (Spirit Vessel): the client then asks for no form (0x1422b5fbf).
    [Fact]
    public void With_the_restriction_ignored_every_animal_s_skill_is_taken()
    {
        if (!Ready) return;
        var s = Druid("WolfPouncePlayer");
        s.Arrange("wear", 0.01, Talisman);
        s.Handle(Choose(0, 0), 0.3);
        s.BonusPlayerStats["ignore_talisman_inherent_form_restriction"] = 1;
        s.ForgetCombatStats();
        Use(s, 1, 3, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Wolf, s.Form);
    }

    [Fact]
    public void A_skill_goes_to_the_weapon_set_whose_talisman_has_its_form()
    {
        if (!Ready) return;
        var s = Druid("WolfPouncePlayer");
        s.Arrange("wear", 0.01, Talisman);
        s.Handle(Choose(0, 0), 0.3);
        PutOn(s, Poe2Equipment.Weapon2Row);
        Assert.Equal((1, 2), (SetForm(s, 0), SetForm(s, 1)));       // set I a bear, set II a wolf
        Use(s, 1, 3, 12, target: 0);
        Assert.Equal((1, Poe2ShapeShiftForm.Wolf), (s._weaponSet, s.Form));
    }

    [Fact]
    public void A_skill_of_no_form_turns_it_back_and_a_dodge_roll_does_not()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer", "VolcanoPlayer");
        Use(s, 1, 3, 12, target: 0);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), 3);
        Run(s, 3, 4);
        Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
        Use(s, 4, 6, 40, hold: 0.6, slot: 1);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
    }

    [Fact]
    public void Each_form_gives_its_stats_and_human_none()
    {
        if (!Ready) return;
        var bear = Druid("BearMaulPlayer");
        var before = bear.CombatStats(0.9);
        Assert.Equal(0, before.GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"));
        double armour = bear.PlayerArmour(0.9);
        Use(bear, 1, 2.5, 12, target: 0);
        Assert.Equal(30, bear.CombatStats(2.5).GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"));
        Assert.True(bear.PlayerArmour(2.5) >= armour + 900);   // 10 per level at level 90

        var wyvern = Druid("WyvernRendPlayer");
        double threshold = wyvern.PlayerAilmentThreshold(0.9);
        Use(wyvern, 1, 2.5, 12, target: 0);
        Assert.Equal(1.5, wyvern.PlayerAilmentThreshold(2.5) / threshold, 2);
        Assert.Equal(50, wyvern.CombatStats(2.5).GetValueOrDefault("energy_shield_delay_-%"));
    }

    [Theory]
    [InlineData("damage_+%_while_shapeshifted", 1.5)]
    [InlineData("damage_+%_while_wielding_two_handed_weapon_none", 1.0)]
    public void An_animals_hit_grows_by_the_damage_while_shapeshifted(string stat, double times)
    {
        if (!Ready) return;
        double Second(int value)
        {
            var s = Druid("BearMaulPlayer");
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1000;
            s.BonusPlayerStats[stat] = value;
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            Use(s, 1, 3, 12, target: 0);
            double before = Lost(s, 0);
            Use(s, 3, 5, 12, target: 0);
            return Lost(s, 0) - before;
        }
        Assert.True(Second(0) > 100);
        Assert.Equal(times, Second(50) / Second(0), 2);
    }

    [Fact]
    public void The_forms_bonuses_grow_by_their_effect()
    {
        if (!Ready) return;
        double Armour(int effect)
        {
            var s = Druid("BearMaulPlayer");
            s.BonusPlayerStats["shapeshift_form_stats_effect_+%"] = effect;
            double human = s.CombatStats(0.9).GetValueOrDefault("base_physical_damage_reduction_rating");
            Use(s, 1, 2.5, 12, target: 0);
            Assert.Equal(30 * (100 + effect) / 100, s.CombatStats(2.5).GetValueOrDefault("armour_%_applies_to_fire_cold_lightning_damage"));
            return s.CombatStats(2.5).GetValueOrDefault("base_physical_damage_reduction_rating") - human;
        }
        Assert.Equal(900, Armour(0));
        Assert.Equal(1080, Armour(20));
        int Walk(int effect)
        {
            var s = Druid("WolfShredPlayer");
            s.BonusPlayerStats["shapeshift_form_stats_effect_+%"] = effect;
            Use(s, 1, 2.5, 12, target: 0);
            Assert.Equal(Poe2ShapeShiftForm.Wolf, s.Form);
            return s.Sheet.MovementPermyriad / 100;
        }
        Assert.Equal(30, Walk(0));
        Assert.Equal(36, Walk(20));
    }

    // "+0.3 seconds to use time if Shapeshift required": the first Maul only.
    [Fact]
    public void Maul_takes_longer_only_when_it_has_to_turn()
    {
        if (!Ready) return;
        double FirstHit(InstanceSessionPoe2 s, double at)
        {
            double life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 212, 200), at);
            for (double t = at; t < at + 4; t += 1 / 120.0) { s.Tick(t); if (s.MonsterLife(0) < life) { s.Handle(Convert.FromHexString("01AC00"), t); return t - at; } }
            return double.NaN;
        }
        var s = Fight("BearMaulPlayer", 1, [Still(205, 200)], CharacterClass.Druid);
        double turning = FirstHit(s, 1), bear = FirstHit(s, 8);
        Assert.True(turning > bear + 0.05, $"{turning} {bear}");
    }

    [Fact]
    public void Passives_that_ask_for_a_form_count_only_in_one()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        s.BonusPlayerStats["armour_+%_while_shapeshifted"] = 50;
        s.BonusPlayerStats["hit_damage_stun_multiplier_+%_if_youve_shapeshifted_to_animal_recently"] = 20;
        Assert.Equal(0, s.CombatStats(0.9).GetValueOrDefault("physical_damage_reduction_rating_+%"));
        Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal(50, s.CombatStats(2.5).GetValueOrDefault("physical_damage_reduction_rating_+%"));
        Assert.Equal(20, s.CombatStats(2.5).GetValueOrDefault("hit_damage_stun_multiplier_+%"));
        Run(s, 2.5, 7);
        Assert.Equal(0, s.CombatStats(7).GetValueOrDefault("hit_damage_stun_multiplier_+%"));
        Assert.Equal(50, s.CombatStats(7).GetValueOrDefault("physical_damage_reduction_rating_+%"));
    }

    // Poe2ShapeShiftForms is the one place for these: Poe2ConditionalStats has rows for some with the state is_shapeshifted, which
    // the player's states must not offer, or they count twice.
    [Fact]
    public void Each_stat_that_asks_for_a_form_counts_once_in_it_and_not_outside()
    {
        if (!Ready) return;
        Assert.DoesNotContain("is_shapeshifted", InstanceSessionPoe2.PlayerStates);
        foreach (var (stat, plain) in Poe2ShapeShiftForms.WhileShapeshifted)
        {
            (int Human, int Bear) With(int value)
            {
                var s = Druid("BearMaulPlayer");
                if (value != 0) s.BonusPlayerStats[stat] = value;
                int human = s.CombatStats(0.9).GetValueOrDefault(plain);
                Use(s, 1, 2.5, 12, target: 0);
                Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
                return (human, s.CombatStats(2.5).GetValueOrDefault(plain));
            }
            var (without, with) = (With(0), With(7));
            Assert.True(with.Human == without.Human, stat);
            Assert.True(with.Bear == without.Bear + 7, $"{stat}: {without.Bear} -> {with.Bear}");
        }
    }

    [Fact]
    public void Cannot_shapeshift_refuses_the_skill()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        s.BonusPlayerStats["cannot_shapeshift"] = 1;
        Use(s, 1, 3, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        Assert.Equal(0, Lost(s, 0));
    }

    [Fact]
    public void The_form_change_is_announced_once()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        List<(Poe2ShapeShiftForm, Poe2ShapeShiftForm)> seen = [];
        s.FormChanged += (from, to, _) => { seen.Add((from, to)); return []; };
        Use(s, 1, 4, 12, hold: 2.5, target: 0);
        Assert.Equal([(Poe2ShapeShiftForm.Human, Poe2ShapeShiftForm.Bear)], seen);
    }

    // wolf_movement_velocity_+%_when_not_sprinting: the walk to a far cell takes less time.
    [Fact]
    public void A_wolf_has_thirty_percent_movement_speed()
    {
        if (!Ready) return;
        var s = Druid("WolfPouncePlayer");
        int before = Movement(s);
        Use(s, 1, 2.5, 12, target: 0);
        Assert.Equal(before + 3000, Movement(s));

        static int Movement(InstanceSessionPoe2 s) => s.CombatStats(s.Form == Poe2ShapeShiftForm.Human ? 0.9 : 2.5).GetValueOrDefault("base_movement_velocity_+%") * 100;
    }

    [Fact]
    public void A_bear_gets_an_endurance_charge_for_each_fifteen_rage_spent()
    {
        if (!Ready) return;
        var s = Druid("BearMaulPlayer");
        List<byte[]> sent = [.. s.GainRage(30, 0.5)];
        Assert.True(s.SpendRage(15, 0.6, sent));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 0.6));   // in human form
        Use(s, 1, 2.5, 12, target: 0);
        sent.AddRange(s.GainRage(30, 2.5));
        Assert.True(s.SpendRage(10, 2.5, sent));
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 2.5));
        Assert.True(s.SpendRage(5, 2.6, sent));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Endurance, 2.6));
    }
}
