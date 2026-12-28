using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A charm's "Also grants {0} Guard" (InstanceSessionPoe2.Guard.cs).</summary>
public class GearCharmGuardPoe2Tests
{
    static readonly Poe2ModTable Mods = WornStats.Mods("charm_gain_X_guard_for_duration");
    static readonly Poe2Items.ItemType Charm = new("Metadata/Items/Flasks/FourCharm1", 2641, "Thawing Charm", 2506860582, 1, 1, 12, 54965,
        ["Base", "Mods", "Flask"], Flask: new(3, 0, 0, 30, 40, 40, [new("utility_charm_freeze_immunity", [])]),
        Implicits: [new("CharmImplicitUseOnFreeze1", 26281, [new("local_flask_use_on_affected_by_freeze", 1, 1)])]);

    static InstanceSessionPoe2 Session(int guard)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100), random: new Random(1),
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Charm.Id] = Charm }, mods: Mods, startingFlasks: false,
            items: [new SavedItem(12, 2, 0, Charm.Hash, 1, Rarity: (byte)ItemRarity.Magic, Mods: [new SavedMod(Mods.Mods[0].Hash, [guard])])]) 
        { CharmTriggers = true, Buffs = new Poe2Buffs([new(InstanceSessionPoe2.GuardBuff, 2134, false, null, 0, false, [])]) };
        session.Handle(WornStats.AreaGenerated, 0);
        return session;
    }

    static int Hit(InstanceSessionPoe2 s, int damage, double now)
    {
        int before = s.PlayerLife;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777), now, -1, false);
        return before - s.PlayerLife;
    }

    [Fact]
    public void The_charms_guard_takes_hits_before_life_for_the_charms_time()
    {
        var s = Session(50);
        Assert.Equal(0, s.PlayerGuard(1));
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        Assert.Equal(50, s.PlayerGuard(1));
        Assert.Contains(InstanceSessionPoe2.GuardBuff, s.BuffsOn(s.PlayerId));
        Assert.Equal(0, Hit(s, 30, 1.5));
        Assert.Equal(20, s.PlayerGuard(1.5));
        Assert.Equal(10, Hit(s, 30, 2));
        Assert.Equal(0, s.PlayerGuard(2));
        Assert.DoesNotContain(InstanceSessionPoe2.GuardBuff, s.BuffsOn(s.PlayerId));

        var late = Session(50);
        late.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        Assert.Equal(0, late.PlayerGuard(4.1));                    // the charm's 3 s
        Assert.Equal(30, Hit(late, 30, 4.1));
    }

    [Fact]
    public void A_pause_takes_nothing_from_the_guards_time()
    {
        var s = Session(50);
        s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 1);
        PauseTimersPoe2Tests.Pause(s, 1.5, 61.5);
        Assert.Equal((50, 0), (s.PlayerGuard(s.GameTime(63.9)), s.PlayerGuard(s.GameTime(64.1))));      // until 4, a minute later
        Assert.Equal(0, Hit(s, 30, s.GameTime(62)));
    }

    [Fact]
    public void The_higher_guard_is_kept_and_at_most_twice_the_life()
    {
        var s = Session(50);
        WornStats.Call(s, "GainGuard", 100, 4.0, 0.0);
        WornStats.Call(s, "GainGuard", 50, 2.0, 2.0);             // 2 s left, half of 2 s more
        Assert.Equal((100, 0), (s.PlayerGuard(4.9), s.PlayerGuard(5.1)));
        WornStats.Call(s, "GainGuard", 9999, 4.0, 10.0);
        Assert.Equal(400, s.PlayerGuard(10));
    }

    // The client's DamageAbsorptionBuff reads the first value of the trailing list (0x14245c460) and ended on an empty one.
    [Fact]
    public void The_guards_buff_carries_its_amount_and_can_be_closed()
    {
        List<byte[]> Sent(bool open)
        {
            var s = Session(50);
            s.Buffs = new Poe2Buffs([new(InstanceSessionPoe2.GuardBuff, 2134, false, null, 0, false, [], "DamageAbsorptionBuff", 1)]);
            s.Untried = InstanceSessionPoe2.UntriedFrom(open ? "" : "-" + InstanceSessionPoe2.GuardBuff);
            var sent = ((IEnumerable<byte[]>)WornStats.Call(s, "GainGuard", 100, 4.0, 0.0)!).ToList();
            Assert.Equal(100, s.PlayerGuard(1));
            return sent;
        }
        Assert.Empty(Sent(false));
        var s = Session(50);
        Assert.Equal(InstanceBuffsPoe2.AddBuff(s.PlayerId, 1, 2134, s.PlayerId, 0, seconds: 4f, data: [100u]), Assert.Single(Sent(true)));
    }
}
