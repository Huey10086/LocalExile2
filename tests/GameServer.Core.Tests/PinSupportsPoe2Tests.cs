using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Pinned monsters and the supports of pins with the real gem data (InstanceSessionPoe2.Pin.cs).</summary>
public class PinSupportsPoe2Tests
{
    sealed class Rolls(double value) : SteadyRandom(0)
    {
        public double Value = value;
        protected override double Sample() => Value;
        public override int Next(int maxValue) => maxValue / 2;
        public override int Next(int minValue, int maxValue) => minValue + (maxValue - minValue) / 2;
        public override double NextDouble() => Value;
    }

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static Poe2Gems.Gem Gem(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
    static uint Skill => InstanceGemsPoe2.GemSkillId(0);
    const uint Many = 100_000_000;

    static InstanceSessionPoe2 World(uint life, int armour, params string[] supports) => World(1, life, armour, supports);

    static InstanceSessionPoe2 World(uint life, int armour, SavedGem? second, params string[] supports) => World(1, life, armour, supports, second);

    // The slam with the supports in the first slot, the same slam alone (or another gem) in the second.
    static InstanceSessionPoe2 World(int supportLevel, uint life, int armour, string[] supports, SavedGem? second = null)
    {
        List<SavedGem> gems = [new(Gem("Leap Slam").Hash, 20, 0), second ?? new(Gem("Leap Slam").Hash, 20, 1),
            .. supports.Select((n, k) => new SavedGem(Gem(n).Hash, supportLevel, 0, k))];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [new Poe2Monster(
            "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60, new MonsterObjectPoe2(212, 200, life, MonsterObjectPoe2.BaseComponents))
            { LevelStats = new(60, 1000, 0, 0, 0, 0, armour) }], new Rolls(0.99));
        s.Arrange("wear", 0.01, PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t))
            .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id);
        s.Arrange("mana", 0.01, "on");
        s.CombatRules = true;
        s.Tick(0.1);
        return s;
    }

    // A slam at t; the time it landed and what it took.
    static (double At, int Damage) Slam(InstanceSessionPoe2 s, double t, byte slot = 0)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 12, 0), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
        int before = s.MonsterLife(0);
        for (double at = t + 0.01; at < t + 3; at += 0.005)
        {
            s.Tick(at);
            if (s.MonsterLife(0) != before) return (at, before - s.MonsterLife(0));
        }
        throw new InvalidOperationException("the slam hit nothing");
    }

    // A life one slam pins, without coming near to killing.
    static uint Pinnable => (uint)Slam(World(Many, 0), 1).Damage * 3;

    [Fact]
    public void Bone_Shrapnel_bars_pin_buildup_only_on_the_supported_hit()
    {
        if (!Ready || !Protocol.Poe2Build.Is101) return;
        var s = World(Many, 0, "Bone Shrapnel");
        s.BonusPlayerStats["base_physical_damage_can_pin"] = 1;
        Assert.True(Slam(s, 1).Damage > 0);
        Assert.Equal(0, s.MonsterPinShare(0));
        Assert.True(Slam(s, 4, slot: 1).Damage > 0);
        Assert.True(s.MonsterPinShare(0) > 0);
        SupportProof.Of("Bone Shrapnel", "cannot_pin");
    }

    [Fact]
    public void Pin_buildup_grows_by_the_players_increase()
    {
        if (!Ready) return;
        double Built(int value)
        {
            var s = World(Many, 0, "Pin");
            s.BonusPlayerStats["hit_damage_pin_multiplier_+%"] = value;
            Slam(s, 1);
            return s.MonsterPinShare(0);
        }
        Assert.True(Built(0) > 0);
        Assert.Equal(1.5, Built(50) / Built(0), 6);
    }

    [Fact]
    public void Pin_buildup_does_not_go_down_while_the_client_is_paused()
    {
        if (!Ready) return;
        double Built(double pause)
        {
            var s = World(Many, 0, "Pin");
            Slam(s, 1);
            if (pause > 0) HeldSkillsPoe2TestsLockout.Pause(s, true, 3);
            for (double t = 3; t < 3 + pause; t += 1 / 30.0) s.Tick(t);
            if (pause > 0) HeldSkillsPoe2TestsLockout.Pause(s, false, 3 + pause);
            Slam(s, 3 + pause);
            return s.MonsterPinShare(0);
        }
        Assert.Equal(Built(0), Built(20), 6);
    }

    // Its text: "when you Freeze, Electrocute or Pin an enemy".
    [Theory]
    [Trait("Confirms", "CombatFrenzyPlayer")]
    [InlineData(1, "Pin", 1)]
    [InlineData(20, "Pin", 1)]
    [InlineData(1, "Stun I", 0)]
    public void Combat_Frenzy_gives_a_frenzy_charge_for_a_pin(int level, string support, int charges)
    {
        if (!Ready) return;
        int Slammed(SavedGem? spirit)
        {
            var s = World(Pinnable, 0, spirit, support);
            for (double t = 0.1; t < 2; t += 1 / 30.0) s.Tick(t);
            double at = Slam(s, 2).At;
            Assert.Equal(support == "Pin", s.MonsterPinned(0, at));
            return s.Charges(ChargeTypePoe2.Frenzy, at);
        }
        Assert.Equal(charges, Slammed(new(Gem("Combat Frenzy").Hash, level, 1)));
        Assert.Equal(0, Slammed(null));
    }

    [Fact]
    public void Pin_turns_the_hits_stun_buildup_into_pin_buildup()
    {
        if (!Ready) return;
        var (plain, pin) = (World(Many, 0), World(Many, 0, "Pin"));
        Assert.Equal(Slam(plain, 1).Damage, Slam(pin, 1).Damage);
        Assert.True(plain.MonsterStunShare(0) > 0);
        Assert.Equal(0, plain.MonsterPinShare(0));
        Assert.Equal(0, pin.MonsterStunShare(0));
        // The slam is physical and melee: all its stun, times the bar's own scale.
        Assert.Equal(plain.MonsterStunShare(0) * Poe2AilmentConstants.PinDamageScale, pin.MonsterPinShare(0), 9);
        // Modifiers to stun buildup count for it.
        var stun = World(Many, 0, "Pin", "Stun I");
        Slam(stun, 1);
        Assert.Equal(pin.MonsterPinShare(0) * 1.5, stun.MonsterPinShare(0), 9);
        SupportProof.Of("Pin", "support_pin_physical_damage_can_pin", "support_pin_buildup_pin_instead_of_stun");
    }

    [Theory]
    [InlineData(new[] { "Pin" }, 3.0)]
    [InlineData(new[] { "Pin", "Pinned" }, 4.5)]
    [InlineData(new[] { "Pin III" }, 3.9)]
    public void A_pinned_monster_stays_for_the_pins_time(string[] supports, double seconds)
    {
        if (!Ready) return;
        // Pin III builds up 60 % less.
        var s = World(supports[0] == "Pin III" ? Pinnable / 3 * 2 : Pinnable, 0, supports);
        double at = Slam(s, 1).At;
        Assert.True(s.MonsterPinned(0, at));
        Assert.Contains("pinned", s.BuffsOn(s.MonsterId(0)));
        Assert.True(s.MonsterStunned(0, at + 0.29) && !s.MonsterHeavyStunned(0, at));
        var cell = s.MonsterCell(0, at);
        s.MonsterWalkOf(0).Go((cell.X + 40, cell.Y), at + 0.5);
        Assert.Equal(cell, s.MonsterCell(0, at + seconds - 0.05));
        Assert.True(s.MonsterPinned(0, at + seconds - 0.01));
        Assert.False(s.MonsterPinned(0, at + seconds + 0.01));
        s.MonsterWalkOf(0).Go((cell.X + 40, cell.Y), at + seconds + 0.01);
        Assert.NotEqual(cell, s.MonsterCell(0, at + seconds + 2));
        if (supports.Length > 1) SupportProof.Of("Pinned", "support_pinned_pin_duration_+%_final");
        if (supports[0] == "Pin III") SupportProof.Of("Pin III", "support_pin_pin_duration_+%_final");
    }

    [Fact]
    public void Pin_iii_builds_up_less()
    {
        if (!Ready) return;
        var (one, three) = (World(Many, 0, "Pin"), World(Many, 0, "Pin III"));
        Slam(one, 1); Slam(three, 1);
        Assert.Equal(one.MonsterPinShare(0) * 0.4, three.MonsterPinShare(0), 9);
        Assert.Equal(0, three.MonsterStunShare(0));
        SupportProof.Of("Pin III", "support_pin_pin_buildup_+%_final", "support_pin_physical_damage_can_pin", "support_pin_buildup_pin_instead_of_stun");
    }

    [Fact]
    public void Sitting_duck_raises_the_physical_damage_a_pinned_monster_takes()
    {
        if (!Ready) return;
        var (pin, duck) = (World(Pinnable, 0, "Pin"), World(Pinnable, 0, "Pin", "Sitting Duck"));
        var (first, same) = (Slam(pin, 1), Slam(duck, 1));
        Assert.Equal(first.Damage, same.Damage);        // not pinned yet
        double t = first.At + 0.6;
        var (without, with) = (Slam(pin, t), Slam(duck, t));
        Assert.True(duck.MonsterPinned(0, with.At));
        Assert.InRange(with.Damage, without.Damage * 1.2 - 1, without.Damage * 1.2 + 1);
        Assert.Equal(20, duck.MonsterPhysicalTaken(0, with.At));
        Assert.Equal(0, duck.MonsterPhysicalTaken(0, first.At + 3.1));
        SupportProof.Of("Sitting Duck", "pinned_enemies_have_physical_damage_taken_+%");
    }

    // The gem has a value of its own at each of its 40 levels: the first and the last.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(40, 5685)]
    public void Breaking_pin_breaks_the_armour_of_a_pinned_monster_with_every_hit(int level, int breaks)
    {
        const int Armour = 100_000;
        if (!Ready) return;
        uint life = (uint)Slam(World(Many, Armour), 1).Damage * 3;
        var (pin, s) = (World(life, Armour, "Pin"), World(level, life, Armour, ["Pin", "Breaking Pin"]));
        double at = Slam(s, 1).At;
        Slam(pin, 1);
        Assert.True(s.MonsterPinned(0, at));
        Assert.Equal(Armour, s.MonsterArmour(0, at));
        double t = at + 0.6;
        // Every hit, also that of a skill without the support; three times as much on a normal monster.
        double second = Slam(s, t, slot: 1).At;
        Slam(pin, t, slot: 1);
        Assert.True(pin.MonsterPinned(0, second) && s.MonsterPinned(0, second));
        Assert.Equal((Armour, Armour - 3 * breaks), (pin.MonsterArmour(0, second), s.MonsterArmour(0, second)));
        SupportProof.At("Breaking Pin", level, "pinned_enemies_take_X_armour_break_when_hit");
    }

    [Fact]
    public void Pin_ii_raises_the_chance_to_critically_hit_a_pinned_monster()
    {
        if (!Ready) return;
        bool Critical(string pin)
        {
            var s = World(Pinnable, 0, pin);
            double at = Slam(s, 1).At;
            Assert.True(s.MonsterPinned(0, at));
            double chance = s.PlayerAttackCriticalChance(Skill, at), raised = s.PlayerAttackCriticalChance(Skill, at, 30);
            Assert.True(chance > 0 && raised > chance);
            s.CombatRandom = new Rolls((chance + raised) / 2 / 100);
            Slam(s, at + 0.6);
            return s.LastAttackCritical;
        }
        Assert.Equal((false, true), (Critical("Pin"), Critical("Pin II")));
        SupportProof.Of("Pin II", "pinned_enemies_have_enemy_critical_strike_chance_+%_against_self", "support_pin_physical_damage_can_pin",
            "support_pin_buildup_pin_instead_of_stun");
    }

    [Fact]
    public void A_skill_without_a_pin_pins_nothing()
    {
        if (!Ready) return;
        var s = World(Pinnable, 0, "Pinned", "Sitting Duck");
        double at = Slam(s, 1).At;
        Assert.False(s.MonsterPinned(0, at));
        Assert.Equal(0, s.MonsterPinShare(0));
    }
}
