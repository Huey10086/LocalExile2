using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class SpiritVesselPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is101;

    static Session Fight(bool worn = true)
    {
        Session.UntriedDefault = Session.UntriedFrom(null);
        MonsterObjectPoe2.AllowNoDataExtras = true;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var unique = ItemWorldPoe2.Uniques.ByName("Forgotten Warden")!;
        var mods = unique.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]));
        var body = ItemWorldPoe2.Item(ItemWorldPoe2.Types[unique.Base], mods, unique: true, word: unique.Word)
            with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
        static SavedGem Gem(string id, int slot) => new(PresetWorldPoe2.Gems.FindEffect(id)!.Hash, 10, slot);
        return ItemWorldPoe2.World(worn ? [body] : [], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (213, 200), (350, 200)),
            gems: [Gem("BearMaulPlayer", 0), Gem("LunarAssaultPlayer", 1), Gem("IceNovaPlayer", 2), Gem(Session.DevourEffect, 3)]);
    }

    static void Chat(Session s, string arg, double now) => Assert.NotEmpty(s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId)
        .U8(0).WStr("/vessel " + arg).U8(0).ToArray(), now));

    static Session.Minion? Ally(Session s, double now)
    {
        var v = WornStats.Call(s, "VesselAt", now);
        return (Session.Minion?)v?.GetType().GetProperty("Ally")!.GetValue(v);
    }

    [Fact]
    public void Copies_equipped_skill_slots_once_until_dismissed()
    {
        if (Off) return;
        var s = Fight();
        int before = s.MonsterLife(0);
        Chat(s, "1 2", 0.1);
        var m = Ally(s, 0.2);
        Assert.NotNull(m);
        Assert.Equal(1.4, m.SupportDamageMore, 3);
        Chat(s, "2", 0.3);
        Assert.Same(m, Ally(s, 0.4));
        for (double t = 0.5; t <= 5; t += 1 / 30.0) s.Tick(t);
        Assert.True(s.MonsterLife(0) < before);
        Assert.Equal(before, s.MonsterLife(1));
        Assert.Empty(s.MinionsOf(Session.ModSkillId(Poe2Equipment.BodyArmourRow)));
        Chat(s, "off", 5.1);
        Assert.Null(Ally(s, 5.2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recalling_a_wounded_vessel_with_other_skills_keeps_its_life(bool removeGem)
    {
        if (Off) return;
        var s = Fight();
        Chat(s, "1", 0.1);
        var m = Ally(s, 0.2)!;
        WornStats.Set(s, "_hitDeflected", true);
        WornStats.Call(s, "CompanionTakes", 100, 0.3);
        int left = m.MaximumLife - 15;
        Assert.Equal(left, m.Life);
        if (removeGem) s.LeaveSlot(0);
        else Chat(s, "off", 0.4);
        Assert.Null(Ally(s, 0.5));
        Chat(s, "off", 0.6);
        Chat(s, "3", 0.7); // A refused choice must not discard the remaining life.
        Assert.Null(Ally(s, 0.8));
        Chat(s, "2", 0.9);
        Assert.Equal(left, Ally(s, 1)!.Life);
    }

    [Fact]
    public void Dismissing_a_dead_vessel_keeps_the_revival_delay()
    {
        if (Off) return;
        var s = Fight();
        Chat(s, "1", 0.1);
        var m = Ally(s, 0.2)!;
        m.Life = 1;
        WornStats.Set(s, "_hitDeflected", true);
        WornStats.Call(s, "CompanionTakes", 100, 0.3);
        Assert.Equal(0, m.Life);
        Chat(s, "off", 0.4);
        Chat(s, "2", 0.5);
        Assert.Null(Ally(s, 0.6));
        Chat(s, "2", 30);
        Assert.Equal(m.MaximumLife, Ally(s, 30.1)!.Life);
    }

    [Fact]
    public void Requires_grant_and_distinct_valid_copies()
    {
        if (Off) return;
        var s = Fight(false);
        Chat(s, "1", 0.1);
        Assert.Null(Ally(s, 0.2));
        s = Fight();
        Chat(s, "1 1", 0.1);
        Chat(s, "1 3", 0.2);
        Chat(s, "4", 0.25); // Devour requires a corpse or a cullable enemy.
        Chat(s, "1 9", 0.3);
        Chat(s, "0", 0.4);
        Assert.Null(Ally(s, 0.5));
    }

    [Fact]
    public void Death_limits_the_damage_share_and_removing_a_gem_dismisses_the_revived_ally()
    {
        if (Off) return;
        var s = Fight();
        Chat(s, "1", 0.1);
        var m = Ally(s, 0.2);
        Assert.NotNull(m);
        WornStats.Set(s, "_hitDeflected", true);
        m.Life = 1;
        object[] args = [100, 0.3];
        typeof(Session).GetMethod("CompanionTakes", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.Invoke(s, args);
        Assert.Equal(99, (int)args[0]);
        Assert.Null(Ally(s, 0.31));
        Assert.Same(m, Ally(s, 30));
        Assert.Equal(m.MaximumLife, m.Life);
        s.LeaveSlot(0);
        Assert.Null(WornStats.Get(s, "_spiritVessel"));
    }

    [Fact]
    public void Deflected_share_stops_at_unequip()
    {
        if (Off) return;
        var s = Fight();
        Chat(s, "1", 0.1);
        var m = Ally(s, 0.2);
        Assert.NotNull(m);
        WornStats.Set(s, "_hitDeflected", true);
        var share = typeof(Session).GetMethod("CompanionTakes", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!;
        object[] args = [100, 0.3];
        share.Invoke(s, args);
        Assert.Equal(85, (int)args[0]);
        Assert.Equal(m.MaximumLife - 15, m.Life);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BodyArmourRow, 0.4);
        Assert.Null(Ally(s, 0.5));
        args = [100, 0.6];
        share.Invoke(s, args);
        Assert.Equal(100, (int)args[0]);
    }
}
