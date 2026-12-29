using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>active_skill_requires_X_..._charges (InstanceSessionPoe2.ChargeNeeds.cs): a use with fewer charges starts nothing.</summary>
public class ChargeNeedsPoe2Tests
{
    const ChargeTypePoe2 Frenzy = ChargeTypePoe2.Frenzy, Power = ChargeTypePoe2.Power, Endurance = ChargeTypePoe2.Endurance;

    // Whether a use on a monster in reach is answered with an action (0x1c8).
    static bool Starts(string effect, bool last, params (ChargeTypePoe2 Type, int Count)[] held)
    {
        var s = Fight(effect, last ? Last(Gem(effect)) : 1, [Still(203, 200)]);
        foreach (var (type, count) in held) s.GainCharges(type, count, 3.9);
        return Use(s, 4, 4.5, 3, target: 0).Any(m => m.Message is [0x01, 0xc8, ..]);
    }

    // Everything else such a use asks for, so that only the refusal can stop it: charges, and Mantra of Destruction's eight Combo.
    static void Fill(InstanceSessionPoe2 s)
    {
        s.GainCharges(Frenzy, 3, 3.9);
        s.SetPools(ward: 10_000);
        foreach (var skill in s.PlayerSkills) SkillsEastWorldPoe2.GiveCombo(s, skill.Id, 8, 3.9);
    }

    [Theory]
    [InlineData("EvisceratePlayer", Frenzy, Power)]
    [InlineData("SlicingWindsPlayer", Frenzy, Endurance)]
    [InlineData("WindSerpentsFuryPlayer", Frenzy, Power)]
    [InlineData("ChargedStaffPlayer", Power, Frenzy)]
    public void A_skill_that_needs_a_charge_starts_only_with_one_of_its_type(string effect, ChargeTypePoe2 needed, ChargeTypePoe2 other)
    {
        if (!Ready) return;
        foreach (bool last in new[] { false, true })
        {
            Assert.False(Starts(effect, last));
            Assert.False(Starts(effect, last, (other, 1)));
            Assert.True(Starts(effect, last, (needed, 1)));
        }
    }

    [Fact]
    public void Spell_Totem_counts_power_and_endurance_charges_together()
    {
        if (!Ready) return;
        const string totem = "SummonMetaTotemSpellTotemPlayer";
        Assert.False(Starts(totem, false, (Power, 1), (Endurance, 1)));
        Assert.False(Starts(totem, false, (Frenzy, 3)));
        Assert.True(Starts(totem, false, (Power, 1), (Endurance, 2)));
    }

    [Theory]
    [InlineData("SummonMetaTotemSpellTotemPlayer", true)]
    [InlineData("AncestralWarriorTotemPlayer", true)]
    [InlineData("ChargedStaffPlayer", false)]
    public void Ancestral_Bond_lifts_the_need_of_totems_alone(string effect, bool lifted)
    {
        if (!Ready) return;
        var s = Fight(effect, 1, [Still(203, 200)]);
        uint id = Slot();
        Assert.Equal(true, WornStats.Call(s, "ChargesRefused", id, 4.0));
        s.BonusPlayerStats["keystone_ancestral_bond"] = 1;
        Assert.Equal(!lifted, WornStats.Call(s, "ChargesRefused", id, 4.0));
    }

    // It once ended the client: refused until the lab has cast it, whatever charges there are.
    [Fact]
    public void Echoing_Strikes_is_refused_even_with_a_charge()
    {
        if (!Ready) return;
        var s = Fight("EchoingStrikesPlayer", 1, [Still(203, 200)]);
        (s.RefusesClientEnders, s.Untried) = (true, InstanceSessionPoe2.UntriedFrom(""));
        Fill(s);
        Assert.DoesNotContain(Use(s, 4, 4.5, 3, target: 0), m => m.Message is [0x01, 0xc8, ..]);
        Assert.False(Starts("EchoingStrikesPlayer", false));
        Assert.True(Starts("EchoingStrikesPlayer", true, (Frenzy, 3)));
    }

    // Game_POE2_UNTRIED opens single skills for the lab; those that hung the client only by their own name, not with "all".
    [Theory]
    [InlineData("BarragePlayer", "", true)]      // seen in the real client: no name needed
    [InlineData("TriskelionCascadePlayer", "TriskelionCascadePlayer", true)]
    [InlineData("TriskelionCascadePlayer", " unleashplayer , triskelioncascadeplayer", true)]
    [InlineData("TriskelionCascadePlayer", "UnleashPlayer", false)]
    [InlineData("TriskelionCascadePlayer", "", false)]
    [InlineData("UnleashPlayer", "all", true)]
    [InlineData("MantraOfDestructionPlayer", "all", true)]
    [InlineData("TriskelionCascadePlayer", "all", true)]
    [InlineData("PrimalBountyPlayer", "all", true)]
    [InlineData("EchoingStrikesPlayer", "all", true)]
    [InlineData("EchoingStrikesPlayer", "UnleashPlayer", false)]
    [InlineData("ClusterGrenadePlayer", "all", false)]
    [InlineData("ClusterGrenadePlayer", "MeleeGrenadeLauncherPlayer", false)]
    [InlineData("ClusterGrenadePlayer", "ClusterGrenadePlayer", true)]
    [InlineData("MeleeGrenadeLauncherPlayer", "all", false)]
    [InlineData("MeleeGrenadeLauncherPlayer", "all,MeleeGrenadeLauncherPlayer", true)]
    public void The_switch_opens_single_untried_skills(string effect, string value, bool starts)
    {
        if (!Ready) return;
        var s = Fight(effect, 1, [Still(203, 200)]);
        (s.RefusesClientEnders, s.Untried) = (true, InstanceSessionPoe2.UntriedFrom(value));
        Fill(s);
        Assert.Equal(starts, Use(s, 4, 4.5, 3, target: 0).Any(m => m.Message is [0x01, 0xc8, ..]));
    }

    // Without the filled sets the small grenades start new ones without end: then no name opens them.
    [Fact]
    public void A_skill_that_hung_the_client_opens_only_with_its_further_sets_filled()
    {
        var named = InstanceSessionPoe2.UntriedFrom("ClusterGrenadePlayer,MeleeGrenadeLauncherPlayer");
        foreach (string effect in InstanceSessionPoe2.HangsTheClient)
        {
            Assert.True(InstanceSessionPoe2.HangRefused(effect, named, setsFilled: false));
            Assert.False(InstanceSessionPoe2.HangRefused(effect, named, setsFilled: true));
            Assert.True(InstanceSessionPoe2.HangRefused(effect, InstanceSessionPoe2.UntriedFrom("all"), setsFilled: true));
        }
    }

    // They hang or end the real client; refused until their record is right. (The other tests switch the refusal off.)
    [Theory]
    [InlineData("ClusterGrenadePlayer")]
    [InlineData("MeleeGrenadeLauncherPlayer")]
    [InlineData("UnleashPlayer")]
    [InlineData("MantraOfDestructionPlayer")]
    [InlineData("TriskelionCascadePlayer")]
    [InlineData("PrimalBountyPlayer")]
    public void A_skill_that_hangs_or_ends_the_client_is_refused(string effect)
    {
        if (!Ready) return;
        foreach (bool last in new[] { false, true })
        {
            var s = Fight(effect, last ? Last(Gem(effect)) : 1, [Still(203, 200)]);
            s.RefusesClientEnders = true;
            Fill(s);
            Assert.DoesNotContain(Use(s, 4, 4.5, 3, target: 0), m => m.Message is [0x01, 0xc8, ..]);
        }
        Assert.True(new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 100)).RefusesClientEnders);   // on unless a test says otherwise
    }

    // A weapon's own skill is no gem and has the refusal all the same, whatever it is used on.
    [Theory]
    [InlineData("monster")]
    [InlineData("chest")]
    [InlineData("ground")]
    public void An_untried_skill_that_a_weapon_grants_is_refused(string on)
    {
        if (!Ready) return;
        const uint granted = Poe2StartingSkills.WeaponGrantedSkillId;
        const string roaringStaff = "Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff10";
        Assert.Equal("UnleashPlayer", PresetWorldPoe2.Items[roaringStaff].Grants?.Id);
        bool Starts(bool refuses, string opened)
        {
            var row = GameServer.Core.Accounts.Poe2Classes.Of(GameServer.Core.Accounts.CharacterClass.Sorceress);
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 1000, Mana: 1000, ClassRow: row.Index, Skills: Poe2StartingSkills.For(row, null)),
                objectType: row.ObjectType, monsters: [Still(203, 200)], random: new Random(1), itemTypes: PresetWorldPoe2.Items, gemTable: PresetWorldPoe2.Gems,
                chests: [new("Metadata/Chests/Chest1", 205, 200, ["Positioned", "Chest"])])
            { RefusesClientEnders = refuses, Untried = InstanceSessionPoe2.UntriedFrom(opened) };
            s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            s.Arrange("wear", 0.01, roaringStaff);
            Assert.Contains(s.PlayerSkills, k => k.Id == granted);
            return s.Handle(on switch
            {
                "monster" => PresetWorldPoe2.UseOn(granted, s.MonsterId(0), 203, 200),
                "chest" => PresetWorldPoe2.UseOn(granted, s.ChestId(0), 205, 200),
                _ => PresetWorldPoe2.UseAt(granted, 3, 0),
            }, 4).Any(m => m is [0x01, 0xc8, ..]);
        }
        Assert.False(Starts(true, ""));
        Assert.False(Starts(true, "BarragePlayer"));
        // Opened, each of them starts: it is the refusal that stops them.
        Assert.True(Starts(true, "UnleashPlayer"));
        Assert.True(Starts(false, ""));
    }

    // By the data: of the listed skills only Unleash comes from an item base. A new one must be looked at.
    [Fact]
    public void Of_the_untried_skills_the_item_bases_grant_only_Unleash()
    {
        if (!Ready) return;
        Assert.Equal([("Metadata/Items/Weapons/TwoHandWeapons/Staves/FourStaff10", "UnleashPlayer")],
            PresetWorldPoe2.Items.Values.Where(t => t.Grants is { } g && (InstanceSessionPoe2.UntriedSkills.Contains(g.Id) || InstanceSessionPoe2.HangsTheClient.Contains(g.Id)))
                .Select(t => (t.Id, t.Grants!.Id)));
    }
}
