using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Skills that weapon bases grant (InstanceSessionPoe2.BaseSkills.cs), each used through the worn base.</summary>
public class BaseSkillsPoe2Tests
{
    static bool Off => !ItemWorldPoe2.Ready;
    const uint Own = Poe2StartingSkills.WeaponGrantedSkillId;

    // C→S 0x1a5: the dodge roll towards the east.
    static readonly byte[] RollEast = Convert.FromHexString("01A500" + Poe2StartingSkills.DodgeRollId.ToString("X8") + "0400FF00" + 10.ToString("X8") + 0.ToString("X8"));

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 60.0) s.Tick(t); }

    // The worn base at the item level that gives its skill this level, and pools that can take what it gives, without any regeneration.
    static InstanceSessionPoe2 With(string name, int level, params (int X, int Y)[] monsters)
    {
        var type = ItemWorldPoe2.Base(name);
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, [ItemWorldPoe2.With(("base_maximum_life", 20_000)), ItemWorldPoe2.With(("base_maximum_mana", 20_000))]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row), ItemLevel = (byte)ItemLevelFor(level) }],
            CharacterClass.Witch, ItemWorldPoe2.Dummies(null, monsters), roll: 0.5);
        Assert.Equal(level, s.WeaponSkillLevel);
        s.BonusPlayerStats["no_inherent_mana_regeneration"] = 1;
        WornStats.Call(s, "ForgetCombatStats");
        WornStats.Call(s, "BuiltUpChanged", 0.0);
        foreach (var pool in new[] { "Life", "Mana" }) WornStats.Set(s, "_player" + pool, 1);
        return s;
    }

    // The first item level of the skill level (Poe2Gems.RegularRequiredLevel: 0, 3, 6, 10 ... 64 for 15, 90 for 20).
    static int ItemLevelFor(int level) => Math.Max(1, Poe2Gems.RegularRequiredLevel[level - 1]);

    static void Use(InstanceSessionPoe2 s, double at, int x)
    {
        s.Handle(PresetWorldPoe2.UseOn(Own, s.MonsterId(0), x, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.02);
    }

    [Theory]
    [Trait("Confirms", "ManaDrainPlayer")]
    [InlineData(1, 30)]
    [InlineData(20, 408)]
    public void Mana_drain_leeches_its_amount_slowly_and_hinders(int level, int amount)
    {
        if (Off) return;
        (double Leech, int[] Gained, double Speed) Of(bool use, params (string, int)[] stats)
        {
            var s = With("Attuned Wand", level, (215, 200));
            foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
            WornStats.Call(s, "ForgetCombatStats");
            if (use) Use(s, 1, 215);
            double leech = 0, speed = 1, begun = 0;
            var gained = new int[2];
            for (double t = 1.03; t < 8; t += 1 / 60.0)
            {
                s.Tick(t);
                leech = Math.Max(leech, s.LeechLeft.Mana);
                if (begun == 0 && (leech > 0 || !use && t > 1.5)) begun = t;
                speed = Math.Min(speed, s.MonsterHindered(0, t));
                if (begun > 0 && t <= begun + 1) gained[0] = s.PlayerMana;
                if (begun > 0 && t <= begun + 4) gained[1] = s.PlayerMana;
            }
            Assert.Equal(1, s.MonsterHindered(0, 8));     // the Hinder's 4 seconds are over
            return (leech, gained, speed);
        }
        var (with, without) = (Of(true), Of(false));
        Assert.Equal(amount, with.Leech, 0.1);
        Assert.Equal(0, without.Leech);
        Assert.Equal((0.7, 1.0), (with.Speed, without.Speed));
        Assert.InRange(with.Gained[1] - without.Gained[1], amount - 3 - amount / 50, amount + 3 + amount / 50);
        Assert.InRange(with.Gained[0] - without.Gained[0], amount * 0.3 - 3 - amount / 50, amount * 0.3 + 3 + amount / 50);   // 70% less rate
        Assert.Equal(amount * 1.5, Of(true, ("base_mana_leech_amount_+%", 50)).Leech, 0.1);
        Assert.Equal(0, Of(true, ("base_cannot_leech_mana", 1)).Leech);
    }

    // Stages come 0.518, 1.38, 2.38 and 3.38 seconds in; a channel lasts 1.5 seconds at least, and ends itself 0.337 after the fourth stage.
    [Theory]
    [Trait("Confirms", "CrushingEarthPlayer")]
    [InlineData(4, 23, 35)]
    [InlineData(20, 391, 586)]
    public void Crushing_earth_grows_with_its_stages(int level, int least, int most)
    {
        if (Off) return;
        (int[] Lost, double At, double Stun) Of(double held, bool roll = false)
        {
            var s = With("Druidic Staff", level, (260, 200), (215, 200), (290, 200));   // 30 cells: between the two radii with a body of 3 cells and without one
            s.Handle(PresetWorldPoe2.UseOn(Own, s.MonsterId(0), 260, 200), 1);
            double at = 0, stun = 0;
            bool let = false;
            for (double t = 1 + 1 / 60.0; t < 8; t += 1 / 60.0)
            {
                if (!let && t >= 1 + held) { let = true; s.Handle(roll ? RollEast : Convert.FromHexString("01AC00"), t); }
                s.Tick(t);
                if (at == 0 && s.MonsterLife(0) < 100_000_000) (at, stun) = (t - 1, s.MonsterStunShare(0));
            }
            return ([.. Enumerable.Range(0, 3).Select(i => 100_000_000 - s.MonsterLife(i))], at, stun);
        }
        var (tap, three, whole) = (Of(0.1), Of(3), Of(7));
        double one = (least + most) / 2.0;
        Assert.InRange(tap.Lost[0], one * 2.6 - 3, one * 2.6 + 3);         // two stages of 80% more
        Assert.InRange(three.Lost[0], one * 3.4 - 4, one * 3.4 + 4);
        Assert.InRange(whole.Lost[0], one * 4.2 - 5, one * 4.2 + 5);
        Assert.All(new[] { tap, three, whole }, w => Assert.Equal(0, w.Lost[1]));      // it flies over what stands between
        Assert.Equal((0, whole.Lost[0]), (tap.Lost[2], whole.Lost[2]));      // 26 and 32 units of radius
        Assert.InRange(whole.Stun / whole.Lost[0] / (tap.Stun / tap.Lost[0]), 1.8 / 1.4 * 0.99, 1.8 / 1.4 * 1.01);   // 20% more stun buildup a stage
        Assert.Equal([0, 0, 0], Of(2, roll: true).Lost);      // the roll ends it without a boulder
        double flight = 60 * 250 / 23.0 / 3000;
        Assert.InRange(tap.At, 1.974 + flight - 0.001, 1.974 + flight + 0.04);
        Assert.InRange(three.At, 3.474 + flight - 0.001, 3.474 + flight + 0.04);
        Assert.InRange(whole.At, 3.38 + 0.337 + 0.474 + flight - 0.01, 3.38 + 0.337 + 0.474 + flight + 0.04);
    }

    [Theory]
    [Trait("Confirms", "FeastOfFleshPlayer")]
    [InlineData(15, 154)]
    [InlineData(20, 211)]
    public void Feast_of_flesh_restores_for_each_corpse_near(int level, int each)
    {
        if (Off) return;
        (int Life, int Mana, int Eaten) Of(int corpses, bool far = false)
        {
            var s = With("Ravenous Staff", level, [.. Enumerable.Range(0, 7).Select(k => (far ? 280 : 203 + k, 200))]);
            var life = (IList<int>)East.Field(s, "_monsterLife")!;
            for (int k = 0; k < corpses; k++) life[k] = 0;
            Run(s, 0.5, 1);
            Use(s, 1, 203);
            Run(s, 1.03, 6.5);
            return (s.PlayerLife - 1, s.PlayerMana, ((HashSet<int>)East.Field(s, "_usedCorpses")!).Count);
        }
        var none = Of(0);
        Assert.Equal((0, 0), (none.Life, none.Eaten));
        foreach (int corpses in new[] { 1, 3, 7 })
        {
            var got = Of(corpses);
            int eaten = Math.Min(corpses, 5);
            Assert.Equal(eaten, got.Eaten);
            Assert.InRange(got.Life, eaten * each * 0.98 - 2, eaten * each * 1.02 + 2);
            Assert.InRange(got.Mana - none.Mana, eaten * each * 0.98 - 3, eaten * each * 1.02 + 3);
        }
        Assert.Equal((0, 0), (Of(3, far: true).Life, Of(3, far: true).Eaten));
    }

    // Its damage and its Withered (4 seconds each) by the level.
    [Theory]
    [Trait("Confirms", "WeaponGrantedChaosboltPlayer")]
    [InlineData(1, 5, 9, 1)]
    [InlineData(9, 0, 0, 1)]
    [InlineData(10, 0, 0, 2)]
    [InlineData(18, 0, 0, 2)]
    [InlineData(19, 0, 0, 3)]
    [InlineData(20, 200, 371, 3)]
    public void Chaos_bolt_withers(int level, int least, int most, int withers)
    {
        if (Off) return;
        var s = With("Withered Wand", level, (215, 200));
        Use(s, 1, 215);
        double hit = 0, over = 0;
        int seen = 0;
        for (double t = 1.03; t < 8; t += 1 / 60.0)
        {
            s.Tick(t);
            if (hit == 0 && s.MonsterLife(0) < 100_000_000) hit = t;
            seen = Math.Max(seen, s.MonsterWithered(0, t));
            if (hit > 0 && over == 0 && s.MonsterWithered(0, t) == 0) over = t;
        }
        Assert.Equal(withers, seen);
        Assert.InRange(over - hit, 3.98, 4.04);
        if (most > 0) Assert.InRange(100_000_000 - s.MonsterLife(0), least, most);
    }
}
