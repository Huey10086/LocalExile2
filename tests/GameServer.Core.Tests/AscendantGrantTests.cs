using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public partial class AscendantGrantTests
{
    const uint First = InstanceSessionPoe2.AscendantSkillBase;
    static readonly string[] Proof = ["HaveAscendancy", "AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4"];
    static byte[] Use(int row) => Convert.FromHexString($"01A500{First + row:X8}0400FF000000000300000000");

    static InstanceSessionPoe2 Enter(Poe2PassiveTree tree, Poe2Passives nodes, Poe2Gems gems,
        byte player, byte asc, int[] path, bool enabled = true, string[]? proof = null, uint life = 1000,
        Action<IReadOnlyList<int>>? bar = null, IEnumerable<int>? savedBar = null, Random? random = null)
    {
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(203, 200, 5000, MonsterObjectPoe2.BaseComponents));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: life, Mana: 500, EnergyShield: 200, ClassRow: player),
            monsters: [monster], minion: monster, random: random ?? new Random(5), passives: [Poe2Passives.EncodeAscendancy(asc), .. path],
            passiveNodes: nodes, questFlags: proof ?? Proof, gemTable: gems, gold: 100000, onSkillSlots: bar, skillSlots: savedBar)
            { AscendancySkillsOn = enabled, MinionOf = (id, level) => monster with { VarietyId = id, Level = level } };
        s.SetUpPassiveRules(tree, rules: true, ascendancy: true);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    [Fact]
    public void Only_an_earned_connected_in_class_grant_can_cast_and_refunding_removes_it()
    {
        var tree = new Poe2PassiveTree(new Dictionary<ushort, Poe2PassiveTree.Node>
        {
            [100] = new(100, [101], Ascendancy: 17, AscendancyStart: true),
            [101] = new(101, [100, 102], Ascendancy: 17),
            [102] = new(102, [101], Ascendancy: 17),
        }, new Dictionary<ushort, IReadOnlyList<int>>(), [new(17, "Sorceress2", "Chronomancer", 7, 2)],
            new Dictionary<string, int> { ["AscendancyPoints1"] = 2 });
        var nodes = new Poe2Passives(new Dictionary<ushort, Poe2Passives.Node>
        {
            [101] = new(101, "N1", "Small", []),
            [102] = new(102, "N2", "Time", [], GrantedSkill: 602)
        }, respecPrices: [10]);
        var snap = new Poe2Gems.Gem("TimeSnap", 900, "Time Snap", 123, 602, 37, 4, Poe2Gems.SkillKind, 1, 0, 0, 0,
            new(37, "TimeSnapPlayer", 123, "time_snap", "Time Snap", CastMs: 600, Types: ["Spell", "Cooldown", "AttackInPlace"]),
            [new(1, 101, [201], new(0, 0, [], 20, CooldownMs: 40000, Uses: 1))]);
        var gems = new Poe2Gems([snap], []);
        int[] saved = [101, 102];
        Assert.Equal(0, Enter(tree, nodes, gems, 7, 2, saved, enabled: false).ActiveAscendantGrants);
        Assert.Equal(0, Enter(tree, nodes, gems, 7, 2, saved, proof: ["HaveAscendancy"]).ActiveAscendantGrants);
        Assert.Equal(0, Enter(tree, nodes, gems, 1, 2, saved).ActiveAscendantGrants);
        Assert.Equal(0, Enter(tree, nodes, gems, 7, 2, [102]).ActiveAscendantGrants);
        int[] bar = [];
        var s = Enter(tree, nodes, gems, 7, 2, [101], bar: slots => bar = [.. slots]);
        Assert.Equal(0, s.ActiveAscendantGrants);
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.AllocateId:X4}00006600000000"), 0.1);
        Assert.Equal(1, s.ActiveAscendantGrants);
        s.Handle(Convert.FromHexString($"{InstanceProtocolPoe2.SetSkillSlotId:X4}0004{First + 602:X8}"), 0.2);
        Assert.NotEmpty(bar);
        s = Enter(tree, nodes, gems, 7, 2, saved, bar: slots => bar = [.. slots], savedBar: bar);
        s.Handle(Convert.FromHexString("00FE0001"), 0.3);
        Assert.Equal(1, s.WeaponSet);
        Assert.Single(s.PlayerSkills, skill => skill.Id == First + 602);
        int mana = s.PlayerMana;
        Assert.NotEmpty(s.Handle(Use(602), 1));
        Assert.Equal(mana - 20, s.PlayerMana);
        s.Tick(2);
        Assert.Equal(0, s.SkillUsesLeft(First + 602, 2));
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00006600"), 3);
        Assert.Equal(0, s.ActiveAscendantGrants);
        Assert.DoesNotContain(s.PlayerSkills, skill => skill.Id == First + 602);
        Assert.DoesNotContain(bar, savedSlot => (savedSlot & 0xffffff) == First + 602);
        Assert.Empty(s.Handle(Use(602), 4));
        Assert.Contains(Enter(tree, nodes, gems, 7, 2, saved).PlayerSkills, skill => skill.Id == First + 602);
    }

    sealed class LocalGrantFactAttribute : FactAttribute
    {
        public LocalGrantFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LE2_STAGE"))) Skip = "Requires a staged passive tree and skills.";
        }
    }

    static readonly Lazy<(Poe2PassiveTree Tree, Poe2Passives Nodes, Poe2Gems Gems)> Catalog = new(() =>
    {
        string root = Environment.GetEnvironmentVariable("LE2_STAGE")!;
        return (Poe2PassiveTree.Load(Path.Combine(root, Poe2PassiveTree.DefaultPath)),
            Poe2Passives.Load(Path.Combine(root, Poe2Passives.DefaultPath), Path.Combine(root, Poe2Passives.DefaultPricesPath)),
            Poe2Gems.Load(Path.Combine(root, Poe2Gems.DefaultPath)));
    });

    static InstanceSessionPoe2 Local(byte player, byte asc, params int[] path)
    {
        var c = Catalog.Value;
        return Enter(c.Tree, c.Nodes, c.Gems, player, asc, path);
    }

    [LocalGrantFact]
    public void Freeze_snap_and_second_freeze_have_separate_cooldowns_and_resistance()
    {
        var s = Local(7, 2, 1579, 3605, 32856, 58747);
        Assert.Equal(2, s.ActiveAscendantGrants);
        Assert.NotEmpty(s.Handle(Use(601), 1));
        s.Tick(2.5);
        Assert.True(s.TimeStopped(0, 2.5));
        Assert.False(s.IsMonsterFrozen(0, 2.5));
        Assert.Equal(0, s.SkillUsesLeft(First + 601, 2.5));
        Assert.NotEmpty(s.Handle(Use(602), 3));
        s.Tick(4.5);
        Assert.Equal(1, s.SkillUsesLeft(First + 601, 4.5));
        Assert.NotEmpty(s.Handle(Use(601), 5));
        s.Tick(6);
        Assert.True(s.TimeStopped(0, 6));
        Assert.False(s.TimeStopped(0, 7.8));
    }

    [LocalGrantFact]
    public void Rift_moves_back_to_a_recent_position()
    {
        var s = Local(7, 2, 18678, 28153, 63002, 26638);
        s.Tick(1);
        s.Walk.Place(215, 200, 1.5);
        Assert.NotEmpty(s.Handle(Use(599), 2));
        s.Tick(3);
        Assert.Equal((200, 200), s.Walk.Cell(3));
    }

    [LocalGrantFact]
    public void Agony_reapplies_only_the_recorded_hit_loss_once()
    {
        var s = Local(7, 2, 50219, 42035);
        Assert.NotEmpty(s.Handle(Use(621), 1));
        s.Tick(2.5);
        s.HitMonster(new SkillCastPoe2(1, "hit", new GrantedSkillPoe2(1, 0, 0), null, 1, null, null, [], null, 0,
            null, null, (200, 200), (3, 0), 3, 3, 0.1), 0, 400, 3);
        Assert.Equal(4600, s.MonsterLife(0));
        s.DamageMonsterQuietly(0, 100, 4).ToList();
        Assert.Equal(4500, s.MonsterLife(0));
        s.Tick(15);
        Assert.Equal(4400, s.MonsterLife(0));
        s.Tick(30);
        Assert.Equal(4400, s.MonsterLife(0));
    }

    [LocalGrantFact]
    public void Jade_stacks_stop_at_ten_and_convert_to_a_temporary_guard()
    {
        var s = Local(6, 2, 18585, 6127);
        s.Tick(1);
        s.Tick(13);
        Assert.Equal(10, s.JadeStacks);
        Assert.NotEmpty(s.Handle(Use(603), 14));
        s.Tick(15);
        Assert.Equal(0, s.JadeStacks);
        Assert.Equal(600, s.JadeGuard);
        s.Tick(20);
        Assert.Equal(0, s.JadeGuard);
    }

    [LocalGrantFact]
    public void Blood_barbs_costs_life_and_remnants_restore_life_only_once_in_range()
    {
        var s = Local(1, 2, 8415, 62388, 26282);
        Assert.Equal(2, s.ActiveAscendantGrants);
        Assert.NotEmpty(s.Handle(Use(183), 1));
        Assert.Equal(950, s.PlayerLife);
        s.Handle(Convert.FromHexString("01AC00"), 1.01);
        s.Tick(2);
        s.Tick(2.01);
        Assert.True(s.MonsterLife(0) < 5000);
        Assert.Equal(961, s.PlayerLife);
        Assert.Equal(0, s.RemnantsAvailable);
        s.Tick(2.1);
        Assert.Equal(961, s.PlayerLife);
    }

    [LocalGrantFact]
    public void Elemental_storm_requires_elemental_critical_damage_pays_once_and_stops_on_refund()
    {
        var s = Local(7, 1, 65413, 12882);
        Assert.Equal(1, s.ActiveAscendantGrants);
        void Hit(DamageType type, bool crit, double now) =>
            s.HitMonster(new SkillCastPoe2(1, "test", new GrantedSkillPoe2(1, 0, 0), null, 1, null, null, [], null, 0,
                null, null, (200, 200), (3, 0), now, now, 0.1), 0, 100, now, typedHit: DamagePoe2.Of(type, 100), critical: crit);
        Hit(DamageType.Physical, true, 1);
        Hit(DamageType.Fire, false, 1.1);
        Assert.Equal(500, s.PlayerMana);
        Hit(DamageType.Fire, true, 1.2);
        Hit(DamageType.Cold, true, 1.3);
        Assert.Equal(492, s.PlayerMana);
        int before = s.MonsterLife(0);
        s.Tick(1.5);
        Assert.InRange(before - s.MonsterLife(0), 2, 3);
        Assert.True(s.WalkSlowFactor(0, 1.5) < 1);
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{12882:X4}00"), 1.6);
        int after = s.MonsterLife(0);
        s.Tick(4);
        Assert.Equal(after, s.MonsterLife(0));
    }

    [LocalGrantFact]
    public void Meditation_recharges_beyond_the_normal_shield_cap()
    {
        var s = Local(10, 2, 27686, 12876);
        Assert.NotEmpty(s.Handle(Use(576), 1));
        s.Tick(1.9);
        s.Tick(2.9);
        s.Tick(3.9);
        Assert.InRange(s.PlayerEnergyShield, 201, 400);
        s.Handle(Convert.FromHexString("01AC00"), 4);
        int shield = s.PlayerEnergyShield;
        s.Tick(5);
        Assert.Equal(shield, s.PlayerEnergyShield);
    }

    [LocalGrantFact]
    public void Ward_and_hound_are_automatic_and_do_not_take_a_gem_slot()
    {
        var s = Local(9, 2, 61897, 38601);
        s.Tick(1);
        Assert.True(s.SorceryBarrier > 0);
        var h = Local(1, 1, 39470, 17754);
        h.Tick(1);
        Assert.Contains(First + 582, h.ActivePersistent);
        Assert.DoesNotContain(h.PlayerSkills, skill => skill.Id == First + 582);
    }
}
