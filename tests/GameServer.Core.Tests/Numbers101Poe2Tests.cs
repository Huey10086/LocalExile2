using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>What client 1.0.1 (Steam build 27643583) numbers otherwise than 1.0 (27491293), from both clients' tables and code.</summary>
public class Numbers101Poe2Tests
{
    /// <summary>The first and the last stat of every range that moves alike, and those next to a stat that is gone.</summary>
    [Theory]
    [InlineData(0x1, 0x1)]    // level
    [InlineData(0x3fa, 0x3fa)]    // map_packs_are_undead_and_necromancers
    [InlineData(0x3fb, 0x3fc)]    // map_packs_fire_projectiles
    [InlineData(0x4bf2, 0x4bf3)]    // monster_immune_to_damage_in_lava_text
    [InlineData(0x4bf3, 0x4bf5)]    // number_of_times_dodge_rolled_in_past_20_seconds
    [InlineData(0x521b, 0x521d)]    // electrocute_art_variation
    [InlineData(0x521c, 0x521f)]    // pushiness_for_knockback_override
    [InlineData(0x56cd, 0x56d0)]    // ice_chunk_refire_random_radius
    [InlineData(0x56d0, 0x56d1)]    // affected_by_impurity
    [InlineData(0x56ff, 0x5700)]    // dodge_roll_travel_distance
    [InlineData(0x5eac, 0x5ead)]    // skill_fragment_max_firing_distance
    [InlineData(0x5ead, 0x5eb0)]    // skill_fragment_auto_aim_radius
    [InlineData(0x62e5, 0x62e8)]    // monster_double_potency
    [InlineData(0x62e6, 0x62ea)]    // skill_is_sword_skill
    [InlineData(0x7154, 0x7158)]    // headhunter_corruption_mod_stolen_buff_duration_ms
    [InlineData(0x7155, 0x715a)]    // inflict_%_of_damage_as_corrupted_blood_on_hit
    [InlineData(0x725c, 0x7261)]    // map_azmeri_spirit_idol_and_special_unique_drop_chance_+%
    [InlineData(0x725e, 0x7262)]    // active_skill_minion_damage_taken_+%_final
    [InlineData(0x730e, 0x7312)]    // triggered_by_shadow_illusion_death
    [InlineData(0x730f, 0x7314)]    // contingency_plan_additional_traps_to_attempt_to_throw
    [InlineData(0x732e, 0x7333)]    // map_conquerors_power_modifier_%
    [InlineData(0x732f, 0x7335)]    // non_necrotic_poison_%_chance_to_reapply_on_expiry
    [InlineData(0x7437, 0x743d)]    // virtual_dodge_roll_speed_+%
    [InlineData(0x7446, 0x744c)]    // enemies_in_2m_are_haunted
    [InlineData(0x7448, 0x744e)]    // apply_haunted_for_x_ms_on_blind
    [InlineData(0x7477, 0x747d)]    // traps_have_legs
    [InlineData(0x7478, 0x7481)]    // from_table_monster_difficulty_tankiness_+%_final
    [InlineData(0x7537, 0x7540)]    // map_azmeri_spirit_vampiric_spirits_enabled
    [InlineData(0x7539, 0x7542)]    // has_rimeshield_ice_armour
    [InlineData(0x757e, 0x7587)]    // repeatable_attacks_repeat_chance_%
    [InlineData(0x7582, 0x7588)]    // bow_rain_skills_number_of_arrows_+%
    [InlineData(0x75c7, 0x75cd)]    // poison_on_ambushing_hit
    public void A_stat_has_the_row_it_has_in_the_table_of_1_0_1(uint key100, uint key101)
    {
        Assert.Equal(key101, Poe2Build.Stat101(key100));
        Assert.Equal(Poe2Build.Is101 ? key101 : key100, Poe2Build.Stat(key100));
    }

    [Fact]
    public void Eight_stats_are_gone_and_no_two_of_the_others_share_a_key()
    {
        var kept = Enumerable.Range(1, (int)Poe2Build.LastStat100).Select(k => (uint)k).Where(k => !Poe2Build.StatsGone101.ContainsKey(k)).ToList();
        Assert.Equal(30151 - 8, kept.Count);
        uint last = 0;
        foreach (uint key in kept)
        {
            Assert.True(Poe2Build.Stat101(key) > last, $"0x{key:x}");
            last = Poe2Build.Stat101(key);
        }
        Assert.All(Poe2Build.StatsGone101.Keys, k => Assert.Equal(0u, Poe2Build.Stat101(k)));
        Assert.True(last <= 30201);
    }

    /// <summary>1.0.1 added wire 0x331; the messages with their own code on both sides of it.</summary>
    [Theory]
    [InlineData(0x2f4, 0x318)]    // frame end
    [InlineData(0x2f9, 0x31d)]
    [InlineData(0x2ff, 0x323)]
    [InlineData(0x303, 0x327)]
    [InlineData(0x30a, 0x32e)]
    [InlineData(0x30b, 0x332)]
    [InlineData(InstanceSkillsPoe2.ActionDataId, 0x335)]
    [InlineData(InstanceExpeditionPoe2.RulesetDataId, 0x337)]
    [InlineData(InstanceExpeditionPoe2.RulesetInputId, 0x338)]
    [InlineData(0x317, 0x345)]
    [InlineData(Poe2ClientMessages.CrossplaySettingId, 0x34a)]
    [InlineData(Poe2ClientMessages.ClientErrorId, 0x34c)]
    [InlineData(0x323, 0x351)]
    [InlineData(InstanceSkillsPoe2.WeaponRecordsId, 0x352)]
    [InlineData(0x36d, 0x39f)]
    public void A_message_has_the_id_of_1_0_1(ushort id, ushort wire)
    {
        Assert.Equal(wire, Poe2WireIds.Client101.ToWire(id));
        Assert.True(Poe2WireIds.Client101.TryFromWire(wire, out ushort back));
        Assert.Equal(id, back);
        Assert.Equal(Poe2WireIds.Client100.ToWire(id), Poe2WireIds.Client101.Wire100(wire));
    }

    /// <summary>The rows of GrantedEffectsPerLevel at the edges of what moves alike.</summary>
    [Theory]
    [InlineData(939, 939)]        // the dodge roll
    [InlineData(30521, 30521)]
    [InlineData(30522, 30562)]
    [InlineData(33632, 33672)]
    [InlineData(33633, 33675)]
    [InlineData(34856, 34900)]
    [InlineData(37843, 37889)]
    [InlineData(38898, 38945)]
    [InlineData(39001, 39049)]
    [InlineData(39492, 39541)]
    [InlineData(40164, 40213)]
    [InlineData(40165, 40215)]
    [InlineData(50024, 50074)]
    public void An_effects_level_has_the_row_of_1_0_1(uint row100, uint row101) =>
        Assert.Equal(row101, Poe2Build.EffectsPerLevelRow101(row100));

    [Theory]
    [InlineData(5, 5)]          // TakeHit
    [InlineData(112, 112)]
    [InlineData(113, 114)]
    [InlineData(165, 166)]      // TakeHitForward
    [InlineData(168, 169)]      // TakeHitRight
    [InlineData(250, 251)]      // HeavyStun
    [InlineData(284, 285)]      // ElectrocuteForward
    [InlineData(468, 469)]      // MirroredBladeEmerge
    [InlineData(470, 471)]      // MirroredBladeMinionSurplusDeath
    [InlineData(797, 798)]      // IntroZombieStab
    [InlineData(970, 971)]
    [InlineData(971, 973)]
    [InlineData(1375, 1377)]
    public void An_animation_has_the_row_of_1_0_1(int row100, int row101) => Assert.Equal(row101, Poe2Build.Animation101((ushort)row100));

    /// <summary>Rows sent as plain numbers: those of Animation moved, the others of the code did not.</summary>
    [Fact]
    public void The_animations_and_the_silent_reason_go_by_the_build()
    {
        if (!Poe2Build.Is100) return;
        int moved = Poe2Build.Is101 ? 1 : 0;
        Assert.Equal(250 + moved, StunPoe2.HeavyStunAnimation);
        Assert.Equal(284 + moved, InstanceSessionPoe2.ElectrocuteAnimation);
        Assert.Equal(797 + moved, World.Poe2WoundedMan.StabAnimation);
        Assert.Equal(Poe2Build.Is101 ? 743 : 739, InstanceProtocolPoe2.NoDisconnectReason);
        Assert.Equal(0x54, World.Poe2Screens.Kinds["ArchonOfCorruption"]);
    }

    /// <summary>Every client message the 1.0 catalogue frames is taken under 1.0.1's id for it, those 1.0 added too.</summary>
    [Fact]
    public void The_messages_of_the_1_0_catalogue_are_taken_under_their_new_ids()
    {
        if (!Poe2Build.Is100) return;
        foreach (var m in Poe2ClientLayouts.All100)
        {
            ushort wire = (ushort)(m.WireId < 0x331 ? m.WireId : m.WireId + 1);
            Assert.True(InstanceSessionPoe2.TryCodeId(Poe2WireIds.Client101, wire, out ushort id), $"{m.Name} 0x{wire:x}");
            Assert.Equal(m.Id, id);
        }
        Assert.False(InstanceSessionPoe2.TryCodeId(Poe2WireIds.Client101, 0x331, out _));
    }

    [Fact]
    public void The_added_message_has_no_number_in_the_code()
    {
        Assert.False(Poe2WireIds.Client101.TryFromWire(0x331, out _));
        Assert.Null(Poe2WireIds.Client101.Wire100(0x331));
        Assert.Equal((ushort)0x331, Poe2WireIds.Client100.Wire100(0x331));
        // 1.0's own additions stay without one: 0x387 is 0x388 now.
        Assert.False(Poe2WireIds.Client101.TryFromWire(0x388, out _));
        Assert.Equal((ushort)0x387, Poe2WireIds.Client101.Wire100(0x388));
    }
}
