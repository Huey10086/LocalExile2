using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public partial class AscendantGrantTests
{
    [LocalGrantFact]
    public void Mastered_darkness_requires_a_connected_node_and_refunding_it_recaps_an_active_form()
    {
        static InstanceSessionPoe2 Demon(params int[] path)
        {
            var s = Local(1, 1, [64379, 25239, .. path]);
            Assert.NotEmpty(s.Handle(Use(604), 1));
            s.Tick(2);
            s.Tick(14.1);
            return s;
        }

        var ordinary = Demon();
        var disconnected = Demon(61267);
        var mastered = Demon(63894, 61267);
        Assert.Equal(130, StrikeDamage(ordinary, DamageType.Fire, 14.2, spell: true));
        Assert.Equal(130, StrikeDamage(disconnected, DamageType.Fire, 14.2, spell: true));
        Assert.Equal(136, StrikeDamage(mastered, DamageType.Fire, 14.2, spell: true));
        // 48 flat life per minute at level one. The 12 ticks add up to 75 and 78 stacks respectively.
        Assert.Equal(940, ordinary.PlayerLife);
        Assert.Equal(938, mastered.PlayerLife);
        mastered.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{61267:X4}00"), 14.3);
        Assert.Equal(130, StrikeDamage(mastered, DamageType.Fire, 14.4, spell: true));
        Assert.NotEmpty(mastered.Handle(Use(604), 14.5));
        Assert.Equal(100, StrikeDamage(mastered, DamageType.Fire, 14.6, spell: true));
        Assert.Empty(mastered.Handle(Use(604), 15));
        Assert.NotEmpty(mastered.Handle(Use(604), 30));
    }

    [LocalGrantFact]
    public void Demon_drain_is_flat_preserves_fractions_and_stops_at_one_life()
    {
        var c = Catalog.Value;
        foreach (uint life in new uint[] { 9, 100, 1000 })
        {
            var s = Enter(c.Tree, c.Nodes, c.Gems, 1, 1, [64379, 25239], life: life);
            Assert.NotEmpty(s.Handle(Use(604), 1));
            s.Tick(2);
            s.Tick(4.1);
            Assert.Equal((int)life - 2, s.PlayerLife);
            s.Tick(6.1);
            Assert.Equal((int)life - 8, s.PlayerLife);
            if (life == 9)
            {
                Assert.Equal(100, StrikeDamage(s, DamageType.Fire, 6.2, spell: true));
                Assert.Empty(s.Handle(Use(604), 7));
            }
        }
    }

    [LocalGrantFact]
    public void An_accepted_basic_attack_ends_demon_form_but_a_missing_skill_does_not()
    {
        var s = Equipped(1, 1, [64379, 25239], 600);
        Assert.NotEmpty(s.Handle(Use(604), 1));
        s.Tick(2);
        s.Tick(4);
        Assert.Empty(s.Handle(Use(613), 4.1));
        Assert.True(StrikeDamage(s, DamageType.Fire, 4.2, spell: true) > 100);
        uint attack = s.PlayerSkills.Any(skill => skill.Id == Poe2StartingSkills.WeaponAttackId)
            ? Poe2StartingSkills.WeaponAttackId : Poe2StartingSkills.PunchId;
        Assert.NotEmpty(s.Handle(Convert.FromHexString($"01A500{attack:X8}0400FF000000000300000000"), 5));
        Assert.Equal(100, StrikeDamage(s, DamageType.Fire, 5.1, spell: true));
        Assert.True(s.CooldownEnds(First + 604) > 5);
    }

    // Every flame lands between the base pickup radius and the choice's 50% larger one.
    sealed class FlameRolls : Random
    {
        public override double NextDouble() => .4;
    }

    static InstanceSessionPoe2 Breach(params int[] path)
    {
        var c = Catalog.Value;
        var s = Enter(c.Tree, c.Nodes, c.Gems, 10, 3, [1347, 50098, .. path], random: new FlameRolls());
        Assert.Equal(1, s.ActiveAscendantGrants);
        s.Tick(1);
        return s;
    }

    [LocalGrantFact]
    public void Lucid_dreaming_grants_one_colour_and_one_effect_bonus_only_from_the_connected_choice()
    {
        int Damage(params int[] path)
        {
            var s = Breach(path);
            s.Tick(2.5);
            return StrikeDamage(s, DamageType.Physical, 2.6, 1000);
        }

        int power = Poe2Passives.Encode(52395, 664);
        Assert.Equal(1000, Damage());
        Assert.Equal(1000, Damage(power));
        Assert.Equal(1000, Damage(11771, Poe2Passives.Encode(52395, 61267)));
        Assert.Equal(1105, Damage(11771, power));
        Assert.Equal(1000, Damage(11771, Poe2Passives.Encode(52395, 26283)));
        Assert.Equal(1000, Damage(11771, Poe2Passives.Encode(52395, 56331)));
    }

    [LocalGrantFact]
    public void Blue_and_red_flames_leech_only_the_selected_pool_with_the_effect_modifier()
    {
        foreach (var (choice, pool, amount) in new (ushort, byte, int)[]
        {
            (26283, InstanceCombatPoe2.ManaPool, 150),
            (56331, InstanceCombatPoe2.LifePool, 300),
        })
        {
            var s = Breach(11771, Poe2Passives.Encode(52395, choice));
            s.CombatRules = true;
            var dir = Directory.CreateTempSubdirectory("flame-");
            try
            {
                using (var trace = new CombatMeasurementPoe2(dir.FullName, "test", "fixture", new { }))
                {
                    s.AttachMeasurement(trace);
                    s.Tick(2.5);
                    s.Tick(2.6);
                }
                var rows = File.ReadLines(Assert.Single(dir.GetFiles()).FullName)
                    .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
                    .Where(r => r.GetProperty("kind").GetString() == "leech_start");
                var data = Assert.Single(rows).GetProperty("data");
                Assert.Equal(pool, data.GetProperty("pool_id").GetByte());
                Assert.Equal(amount, data.GetProperty("amount").GetDouble());
            }
            finally { dir.Delete(true); }
        }
    }

    [LocalGrantFact]
    public void Refunding_an_active_form_ends_it_and_reallocating_does_not_skip_the_cooldown()
    {
        var s = Local(1, 1, 64379, 25239);
        Assert.NotEmpty(s.Handle(Use(604), 1));
        s.Tick(2);
        s.Tick(4.1);
        Assert.Equal(106, StrikeDamage(s, DamageType.Fire, 4.2, spell: true));
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{25239:X4}00"), 4.3);
        Assert.Equal(0, s.ActiveAscendantGrants);
        Assert.Equal(100, StrikeDamage(s, DamageType.Fire, 4.4, spell: true));
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.AllocateId:X4}00{25239:X4}00000000"), 4.5);
        Assert.Equal(1, s.ActiveAscendantGrants);
        Assert.Empty(s.Handle(Use(604), 5));
        Assert.NotEmpty(s.Handle(Use(604), 20));
        s.Tick(21.1);
        Assert.Equal(100, StrikeDamage(s, DamageType.Fire, 21.2, spell: true));
        s.Tick(22.1);
        Assert.Equal(103, StrikeDamage(s, DamageType.Fire, 22.2, spell: true));
    }

    [LocalGrantFact]
    public void Refunding_lucid_dreaming_removes_its_radius_and_bonus_without_deleting_the_grant()
    {
        var s = Breach(11771, Poe2Passives.Encode(52395, 664));
        s.Tick(2.5);
        Assert.Equal(1105, StrikeDamage(s, DamageType.Physical, 2.6, 1000));
        s.Handle(Convert.FromHexString($"{InstancePassivesPoe2.RefundId:X4}00{52395:X4}00"), 2.7);
        Assert.Equal(1, s.ActiveAscendantGrants);
        s.Tick(4);
        Assert.Equal(1070, StrikeDamage(s, DamageType.Physical, 4.1, 1000));
        s.Tick(10.6);
        Assert.Equal(1000, StrikeDamage(s, DamageType.Physical, 10.7, 1000));
    }
}
