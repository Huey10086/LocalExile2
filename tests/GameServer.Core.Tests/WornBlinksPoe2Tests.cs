using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Sand Blink of Sands of Silk and Shadowstep of Nightwalker take the dodge roll's place while the item is worn
/// (InstanceSessionPoe2.Blink.cs).</summary>
[Collection(SharedState.Name)]
public class WornBlinksPoe2Tests : SharedState
{
    const uint Blink = 0x481c, Sand = 0x55f2, Shadow = 0x6f19;

    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;

    static InstanceSessionPoe2 World(bool passiveRules, params SavedGem[] gems)
    {
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var s = ItemWorldPoe2.World([], CharacterClass.Mercenary, ItemWorldPoe2.Dummies(null, (300, 300)), gems, roll: 0.5);
        s.SetUpPassiveRules(PresetWorldPoe2.PassiveTree, passiveRules);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static List<byte[]> Ticks(InstanceSessionPoe2 s, double from, double to)
    {
        List<byte[]> sent = [];
        for (double t = from; t < to; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        return sent;
    }

    // What the client's stat is after these messages, null when none has it.
    static int? Told(IEnumerable<byte[]> sent, uint key) => sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId)
        .Select(GearSpiritPoe2Tests.StatsOf).Where(x => x.ContainsKey(Protocol.Poe2Build.Stat(key))).Select(x => (int?)x[Protocol.Poe2Build.Stat(key)]).LastOrDefault();

    static void Wear(InstanceSessionPoe2 s, string what, double at)
    {
        var worn = s.Arrange("wear", at, what).Result;
        Assert.True(worn.Ok, worn.Text);
    }

    [Theory]
    [InlineData("Sands of Silk", Sand, Shadow, true)]
    [InlineData("Sands of Silk", Sand, Shadow, false)]
    [InlineData("Nightwalker", Shadow, Sand, true)]
    [InlineData("Nightwalker", Shadow, Sand, false)]
    public void The_dodge_key_has_the_items_blink_while_it_is_worn(string item, uint own, uint other, bool passiveRules)
    {
        if (Off) return;
        var s = World(passiveRules);
        var before = Ticks(s, 0.1, 1);
        Assert.True(Told(before, Blink) is null or 0);
        Wear(s, "unique:" + item, 1);
        var on = Ticks(s, 1, 2);
        Assert.True(Told(on, Blink) > 0);
        Assert.True(Told(on, own) > 0);
        Assert.True(Told(on, other) is null or 0);
        Wear(s, "restore", 2);
        var off = Ticks(s, 2, 3);
        Assert.Equal((0, 0), (Told(off, Blink), Told(off, own)));
    }

    // The Blink gem goes on alone when the item goes: the client must not look for the item's skill any more.
    [Fact]
    public void The_gems_Blink_is_left_when_the_item_goes()
    {
        if (Off) return;
        var s = World(false, new SavedGem(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == "BlinkReservationPlayer").Hash, 1, 0));
        s.BonusSpirit = 1000;
        s.Handle(Convert.FromHexString($"006700{InstanceGemsPoe2.GemSkillId(0):X8}000000000000000007010101" + new string('0', 96)), 0.05);   // the gem panel's switch: on
        Ticks(s, 0.1, 1);
        Assert.NotEmpty(s.ActivePersistent);
        Wear(s, "unique:Nightwalker", 1);
        Assert.True(Told(Ticks(s, 1, 2), Shadow) > 0);
        Wear(s, "restore", 2);
        var off = Ticks(s, 2, 3);
        Assert.Equal(0, Told(off, Shadow));
        Assert.Equal(1, s.PlayerObject.Stats!.Where(x => x.Key == Protocol.Poe2Build.Stat(Blink)).Select(x => x.Value).SingleOrDefault());
    }

    [Theory]
    [InlineData("Sands of Silk", Poe2Equipment.BodyArmourRow, "BlinkSandPlayer")]
    [InlineData("Nightwalker", Poe2Equipment.BootsRow, "ShadowstepPlayer")]
    public void The_use_the_dodge_key_sends_puts_him_the_skills_way_ahead(string item, byte row, string effect)
    {
        if (Off) return;
        var s = World(true);
        Ticks(s, 0.1, 1);
        Wear(s, "unique:" + item, 1);
        Ticks(s, 1, 2);
        uint skill = InstanceSessionPoe2.ModSkillId(row);
        int way = s.PlayerSkills.Single(k => k.Id == skill).SkillStats!.Single(x => x.Key == Protocol.Poe2Build.Stat(0x481d)).Value;
        Assert.InRange(way, 35, 60);
        s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), 2);
        s.Handle(Convert.FromHexString("01AC00"), 2.02);
        s.Tick(2.05);
        Assert.InRange(s.PlayerCellAt(2.05).X, 200 + way - 1, 200 + way + 4);
        Assert.False(s.Rolling(2.05));
        Assert.NotNull(PresetWorldPoe2.Gems.Gems.SingleOrDefault(g => g.Effect.Id == effect));
    }
}
