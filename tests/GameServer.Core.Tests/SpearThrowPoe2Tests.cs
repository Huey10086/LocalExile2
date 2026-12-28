using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Spear Throw, the attack every spear gives by its display implicit SpearImplicitDisplaySpearThrow1.</summary>
public class SpearThrowPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Thrown = Poe2StartingSkills.WeaponGrantedSkillId;

    // BaseItemTypes row 2095 (item-types.json, build 27491293).
    static readonly Poe2Items.ItemType Spear = new("Metadata/Items/Weapons/OneHandWeapons/OneHandSpears/FourSpear1", 2095, "Hardwood Spear",
        4175731923, 1, 4, 1, 37282, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Weapon", "Quality", "Sockets"],
        ItemClass: 79, Stance: 10, Weapon: new(5, 9, 625, 15, 500), StartingClasses: [8], Attack: new(760, 720), Wieldable: 17, ClassName: "Spear",
        Implicits: [new("SpearImplicitDisplaySpearThrow1", 52433, [])]);

    // Its gem (gems.json, level 1).
    static readonly Poe2Gems Gems = new([new("Metadata/Items/Gem/SkillGemPlayerDefaultSpearThrow", 4428, "Spear Throw", 3360079839, 563, 564, 4,
        Poe2Gems.SkillKind, 1, 0, 0, 0,
        new(40, "SpearThrowPlayer", 2034129336, "player_ranged_spear", "Spear Throw", CastMs: 1000,
            Types: ["Attack", "Hit", "Projectile", "ProjectilesFromUser", "RangedAttack", "UsableWhileMoving", "Spear", "Area"], Weapon: 24,
            Sets: [new("SpearThrowPlayer", ["base_is_projectile", "projectile_uses_contact_position", "projectile_uses_contact_direction"],
                    new Dictionary<string, int> { ["main_hand_weapon_range_+"] = 105 }),
                new("SpearThrowFrenzyChargePlayer", ["is_area_damage"], new Dictionary<string, int> { ["active_skill_base_area_of_effect_radius"] = 20 })]),
        [new(1, 9130, [11778, 11818], new(0, 0, [new(2500, 0, 1, Flags: Poe2Gems.HitFlags.Projectile)], AttackSpeed: -30))],
        SkillTypes: ["Attack", "Hit", "Projectile", "ProjectilesFromUser", "RangedAttack", "UsableWhileMoving", "Spear", "Area"], Weapons: [17])], []);

    static readonly Poe2Classes.Row Huntress = Poe2Classes.Of(CharacterClass.Huntress);

    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType spear)
    {
        var sheet = Poe2CharacterStats.For(Huntress, 1);
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(240, 200, 1000, MonsterObjectPoe2.BaseComponents));
        var player = new PlayerObjectPoe2(200, 200, (uint)sheet.MaximumLife, ClassRow: Huntress.Index,
            Stats: [.. sheet.Stats, .. Poe2StartingSkills.MainHandStats(Huntress, spear)],
            Skills: Poe2StartingSkills.For(Huntress, spear), Visible: [Poe2Items.Visible(spear)]);
        var session = new InstanceSessionPoe2(player, monsters: [zombie], random: new Random(1), weapon: spear,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [spear.Id] = spear }, gemTable: Gems);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    [Fact]
    public void A_spear_gives_Spear_Throw_and_one_without_the_implicit_does_not()
    {
        var skill = InWorld(Spear).PlayerSkills.Single(s => s.Id == Thrown);
        Assert.Equal(9130u, skill.EffectsPerLevelRow);
        Assert.Equal(11778u, skill.StatSetsPerLevelRow);
        Assert.Equal([11818u], skill.AdditionalStatSetRows);
        Assert.Contains(InWorld(Spear).PlayerSkills, s => s.Id == Poe2StartingSkills.WeaponAttackId);   // the stab stays

        Assert.DoesNotContain(InWorld(Spear with { Implicits = null }).PlayerSkills, s => s.Id == Thrown);
    }

    [Fact]
    public void It_hits_a_monster_far_out_of_the_stabs_reach_once_with_the_spears_damage()
    {
        var session = InWorld(Spear);
        int life = session.MonsterLife(0);
        session.Handle(Convert.FromHexString("01A500" + Thrown.ToString("X8") + "0400FF00" + "00000028" + "00000000"), 0);   // at (240, 200)
        session.Handle([0x01, 0xac, 0x00], 0.01);
        for (double t = 0.02; t < 3; t += 0.02) session.Tick(t);

        // 125 % of 5 to 9; a critical hit has more, and the seed gives none.
        Assert.InRange(life - session.MonsterLife(0), 5, 12);
    }
}
