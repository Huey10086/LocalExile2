using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Session = GameServer.Core.Protocol.Instance.InstanceSessionPoe2;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class MistRavenPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is101;
    const string Effect = "SummonMistRavenPlayer";

    static Session Fight(bool worn = true, bool native = false, bool wolf = false)
    {
        Session.UntriedDefault = Session.UntriedFrom(native ? Effect : null);
        MonsterObjectPoe2.AllowNoDataExtras = true;
        Poe2ModSkills.Current = ItemWorldPoe2.ModSkills;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var unique = ItemWorldPoe2.Uniques.ByName("The Auspex")!;
        var mods = unique.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]));
        var body = ItemWorldPoe2.Item(ItemWorldPoe2.Types[unique.Base], mods, unique: true, word: unique.Word)
            with { ItemLevel = 90, InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
        var s = ItemWorldPoe2.World(worn ? [body] : [], CharacterClass.Witch, ItemWorldPoe2.Dummies(null, (213, 200), (220, 200), (350, 200)),
            gems: wolf ? [new SavedGem(PresetWorldPoe2.Gems.FindEffect("SummonAzmerianWolfPlayer")!.Hash, 1, 0)] : []);
        s.BonusSpirit = 1000;
        return s;
    }

    static void Chat(Session s, string arg, double now) => Assert.NotEmpty(s.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId)
        .U8(0).WStr("/raven " + arg).U8(0).ToArray(), now));

    static void Run(Session s, double start, double end)
    {
        for (double t = start; t <= end; t += 1 / 30.0) s.Tick(t);
    }

    [Fact]
    public void The_hidden_raven_attacks_and_culls_without_an_actor_and_stops_on_unequip()
    {
        if (Off) return;
        var s = Fight();
        uint id = Session.ModSkillId(Poe2Equipment.BodyArmourRow);
        var before = s.MonsterLife(0);
        Run(s, 0.1, 4);
        Assert.True(s.MonsterLife(0) < before);
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == id);
        Assert.Empty(s.MinionsOf(id));
        var life = (int[])typeof(Session).GetField("_monsterLife", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
        life[0] = before / 20;
        Run(s, 4.1, 8);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.True(s.Charges(ChargeTypePoe2.Frenzy, 8) > 0);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BodyArmourRow, 8.1);
        int second = s.MonsterLife(1);
        Run(s, 8.2, 12);
        Assert.Equal(second, s.MonsterLife(1));
    }

    [Fact]
    public void Raven_prioritises_a_visible_cull_without_extending_its_reach()
    {
        if (Off) return;
        var s = Fight();
        var life = (int[])typeof(Session).GetField("_monsterLife", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
        Assert.Equal(0, (int)WornStats.Call(s, "MistTarget", (200, 200), 30d, 0.1, true)!);
        life[1] /= 20;
        Assert.Equal(1, (int)WornStats.Call(s, "MistTarget", (200, 200), 30d, 0.1, true)!);
        Assert.Equal(0, (int)WornStats.Call(s, "MistTarget", (200, 200), 15d, 0.1, true)!);
        Assert.Equal(0, (int)WornStats.Call(s, "MistTarget", (200, 200), 30d, 0.1, false)!);
        life[0] /= 20;
        Assert.Equal(0, (int)WornStats.Call(s, "MistTarget", (200, 200), 30d, 0.1, true)!);
    }

    [Fact]
    public void Mirror_breaker_pays_once_obeys_the_dive_radius_and_keeps_its_cooldown()
    {
        if (Off) return;
        var s = Fight();
        s.Tick(0.1);
        int mana = s.PlayerMana, before = s.MonsterLife(0);
        Chat(s, "dive", 0.2);
        Assert.Equal(8, mana - s.PlayerMana);
        Chat(s, "dive", 0.21);
        Assert.Equal(8, mana - s.PlayerMana);
        Run(s, 0.22, 1.18);
        Assert.True(s.MonsterLife(0) < before);
        Assert.True(s.MonsterLife(1) < before);
        Assert.Equal(before, s.MonsterLife(2));
        Chat(s, "off", 1.2);
        Chat(s, "on", 1.3);
        mana = s.PlayerMana;
        Chat(s, "dive", 1.4);
        Assert.Equal(mana, s.PlayerMana);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void No_duplicate_or_free_dive_when_other_companion_takes_the_slot(bool worn, bool native, bool wolf)
    {
        if (Off) return;
        var s = Fight(worn, native, wolf);
        Run(s, 0.1, 2);
        if (wolf) Assert.NotEmpty(s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)));
        int mana = s.PlayerMana;
        Chat(s, "dive", 2.1);
        Assert.Equal(mana, s.PlayerMana);
        Assert.Null(WornStats.Call(s, "MistRavenOf", 2.1));
    }

    [Fact]
    public void A_dive_in_flight_is_cancelled_with_the_armour()
    {
        if (Off) return;
        var s = Fight();
        int before = s.MonsterLife(0);
        s.Tick(0.1);
        Chat(s, "dive", 0.2);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BodyArmourRow, 0.21);
        Run(s, 0.22, 3);
        Assert.Equal(before, s.MonsterLife(0));
        Assert.Equal(before, s.MonsterLife(1));
    }
}
