using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A weapon's "Causes {0}% increased Stun Buildup": more stun of its own hits, added to the player's increases (the
/// client's 0x1427e1e50: main_hand_hit_damage_stun_multiplier_+% + virtual_hit_damage_stun_multiplier_+%).</summary>
public class GearStunBuildupPoe2Tests
{
    const string Local = "local_hit_damage_stun_multiplier_+%", Own = "hit_damage_stun_multiplier_+%";
    static readonly Poe2ModTable Mods = WornStats.Mods(Local, Own);

    // The heavy stun one hit of 100 to 100 damage leaves on a zombie.
    static double Stun(params SavedItem[] worn)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, [.. MonsterObjectPoe2.BaseComponents]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(210, 200, 5000, MonsterObjectPoe2.BaseComponents), variety)],
            random: new Random(1), itemTypes: WornStats.Types, mods: Mods, items: worn, startingFlasks: false) { CombatRules = false };
        session.Handle(WornStats.AreaGenerated, 0);
        var hit = typeof(InstanceSessionPoe2).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(m => m.Name == "HitMonster" && m.GetParameters() is [_, { Name: "minimum" }, ..]);
        _ = ((IEnumerable<byte[]>)hit.Invoke(session, [0, 100, 100, 0, (200, 200), true, 0.5, null, 0, null])!).ToList();
        Assert.True(session.MonsterLife(0) < 5000);
        return session.MonsterStunShare(0);
    }

    [Fact]
    public void A_weapons_stun_buildup_counts_for_its_hits()
    {
        double plain = Stun(WornStats.SwordWith(Mods, (WornStats.Other, 40)));
        Assert.True(plain > 0);
        Assert.Equal(1.4, Stun(WornStats.SwordWith(Mods, (Local, 40))) / plain, 6);
        Assert.Equal(1.6, Stun(WornStats.SwordWith(Mods, (Local, 40)), WornStats.RingWith(Mods, (Own, 20))) / plain, 6);
        // On a ring it is no weapon's.
        Assert.Equal(1, Stun(WornStats.SwordWith(Mods, (WornStats.Other, 40)), WornStats.RingWith(Mods, (Local, 40))) / plain, 6);
    }

    // "increased Damage with Swords / Maces ...": of the weapon in the main hand (a sword here).
    [Fact]
    public void Damage_with_a_weapon_type_counts_with_that_weapon()
    {
        var mods = WornStats.Mods("sword_damage_+%", "mace_damage_+%");
        int Increase(params SavedItem[] worn)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100), random: new Random(1),
                itemTypes: WornStats.Types, mods: mods, items: worn, startingFlasks: false);
            var type = typeof(InstanceSessionPoe2).GetNestedType("AttackUse", System.Reflection.BindingFlags.NonPublic)!;
            var use = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            type.GetProperty("Gem")!.SetValue(use, new Poe2Gems.Gem("Test", 1, "Test", 1, 1, 1, 1, Poe2Gems.SkillKind, 1, 0, 0, 0, new Poe2Gems.Effect(1, "Test", 1, "test", "Test"), []));
            return (int)WornStats.Call(session, "ConditionalAttackIncrease", new Dictionary<string, int> { ["sword_damage_+%"] = 30, ["mace_damage_+%"] = 7 }, use, 1.0)!;
        }
        Assert.Equal(30, Increase(WornStats.SwordWith(mods, (WornStats.Other, 1))));
        Assert.Equal(0, Increase());
    }
}
