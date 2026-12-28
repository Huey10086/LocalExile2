using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The player's states the client reads as stats and works out for nobody (InstanceSessionPoe2.PlayerStateStats.cs).</summary>
[Collection(SharedState.Name)]
public class PlayerStateStatsPoe2Tests : SharedState
{
    // Stats rows + 1, build 27491293 (1.0.0); Client and the other readers turn them into the profile's (Poe2Build.Stat).
    const uint RemovableEndurance = 0x1f00, RemovableFrenzy = 0x1f01, RemovablePower = 0x1f02, CannotShapeshift = 0x5d2f, NoShapeshiftAfterReverting = 0x5d2e,
        InStealth = 0x6d6e, CanBeInStealth = 0x7083, UsedFromStealth = 0x6d70, Undetectable = 0x6d7a,
        LifeForChildsCost = 0x6eba, NextSpellFree = 0x754c, NoTalismanNeeded = 0x6f23,
        CannotBlock = 0x2adf, Immobilised = 0x4554, HeavyStunStays = 0x564c, HeavyStunStaysInSprint = 0x69b6, SlamsBoosted = 0x4756, StrikesBoosted = 0x5101;

    static bool Off => !PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100;

    static InstanceSessionPoe2 World(IReadOnlyDictionary<string, int>? made = null, CharacterClass @class = CharacterClass.Mercenary, params string[] gems) =>
        PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, @class, [.. gems.Select((id, i) => new SavedGem(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == id).Hash, 1, (byte)i))], [], made: made);

    static List<byte[]> Ticks(InstanceSessionPoe2 s, double from, double to)
    {
        List<byte[]> sent = [];
        for (double t = from; t < to; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        return sent;
    }

    // The client's stats after these messages, on top of what it had.
    sealed class Client(InstanceSessionPoe2 s)
    {
        readonly Dictionary<uint, int> _has = (s.PlayerObject.Stats ?? []).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Last().Value);

        public int this[uint key100] => _has.GetValueOrDefault(Protocol.Poe2Build.Stat(key100));

        public Client Gets(IEnumerable<byte[]> sent)
        {
            foreach (var m in sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId))
                foreach (var (key, value) in GearSpiritPoe2Tests.StatsOf(m)) _has[key] = value;
            return this;
        }
    }

    // The client with the player object alone: what the session has said since is said again.
    static Client Entering(InstanceSessionPoe2 s)
    {
        ((Dictionary<uint, int>)WornStats.Get(s, "_statesTold")!).Clear();
        return new(s);
    }

    static IEnumerable<byte[]> SheetAgain(InstanceSessionPoe2 s) => ((IEnumerable<byte[]>)WornStats.Call(s, "SheetUpdate", s.PlayerObject.Stats)!).ToList();

    [Theory]
    [InlineData(ChargeTypePoe2.Endurance, RemovableEndurance)]
    [InlineData(ChargeTypePoe2.Frenzy, RemovableFrenzy)]
    [InlineData(ChargeTypePoe2.Power, RemovablePower)]
    public void The_client_knows_the_charges_it_can_spend_through_gains_losses_and_their_end(ChargeTypePoe2 type, uint key)
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal(0, c[key]);
        c.Gets(s.GainCharges(type, 2, 1)).Gets(s.Tick(1.02));
        Assert.Equal(2, c[key]);
        c.Gets(s.GainCharges(type, 5, 2)).Gets(s.Tick(2.02));      // to the maximum
        Assert.Equal((3, 3), (c[key], s.Charges(type, 2.02)));
        c.Gets(((IEnumerable<byte[]>)WornStats.Call(s, "LoseCharges", type, 1, 3.0)!).ToList()).Gets(s.Tick(3.02));
        Assert.Equal(2, c[key]);
        c.Gets(Ticks(s, 3.1, 2 + SkillChargesPoe2.BaseSeconds - 0.1));
        Assert.Equal(2, c[key]);
        c.Gets(Ticks(s, 2 + SkillChargesPoe2.BaseSeconds, 2 + SkillChargesPoe2.BaseSeconds + 0.1));   // the timer, which the client's buff has too
        Assert.Equal((0, 0), (c[key], s.Charges(type, 2.1 + SkillChargesPoe2.BaseSeconds)));
        c.Gets(s.GainCharges(type, 1, 20)).Gets(s.Tick(20.02));
        Assert.Equal(1, c[key]);
        WornStats.Call(s, "OnPlayerDeath");
        c.Gets(s.Tick(20.1));
        Assert.Equal(0, c[key]);
    }

    [Fact]
    public void A_skills_use_takes_the_charge_in_the_same_answer_or_the_next_frame()
    {
        if (Off) return;
        var s = World(null, CharacterClass.Witch, "RaiseZombiePlayer");
        var c = new Client(s).Gets(Ticks(s, 0.1, 0.5)).Gets(s.GainCharges(ChargeTypePoe2.Power, 2, 0.5)).Gets(s.Tick(0.52));
        Assert.Equal(2, c[RemovablePower]);
        c.Gets(s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 15, 0), 1));      // no corpse is near
        Assert.Equal((1, 1), (c[RemovablePower], s.Charges(ChargeTypePoe2.Power, 1)));
    }

    [Fact]
    public void Charges_that_cannot_go_are_none_to_spend()
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1)).Gets(s.GainCharges(ChargeTypePoe2.Frenzy, 3, 1)).Gets(s.Tick(1.02));
        Assert.Equal(3, c[RemovableFrenzy]);
        s.BonusPlayerStats["minimum_frenzy_charges"] = 1;
        Assert.Equal(2, c.Gets(s.Tick(1.04))[RemovableFrenzy]);
        s.BonusPlayerStats["minimum_frenzy_charges"] = 5;
        Assert.Equal(0, c.Gets(s.Tick(1.06))[RemovableFrenzy]);
        s.BonusPlayerStats.Remove("minimum_frenzy_charges");
        s.BonusPlayerStats["cannot_consume_power_frenzy_endurance_charges"] = 1;
        Assert.Equal(0, c.Gets(s.Tick(1.08))[RemovableFrenzy]);
        s.BonusPlayerStats.Remove("cannot_consume_power_frenzy_endurance_charges");
        Assert.Equal(3, c.Gets(s.Tick(1.1))[RemovableFrenzy]);
    }

    // The player object and every update of the sheet carry the sum of the items and passives under the same key.
    [Fact]
    public void The_sheets_sum_under_the_same_name_never_takes_the_states_place()
    {
        if (Off) return;
        var s = World(new Dictionary<string, int> { ["current_removable_power_charges"] = 7 });
        var c = Entering(s);
        Assert.Equal(7, c[RemovablePower]);
        Assert.Equal(0, c.Gets(Ticks(s, 0.1, 1))[RemovablePower]);
        Assert.Equal(0, c.Gets(SheetAgain(s))[RemovablePower]);
        c.Gets(s.GainCharges(ChargeTypePoe2.Power, 2, 1)).Gets(s.Tick(1.02));
        Assert.Equal(2, c[RemovablePower]);
        Assert.Equal(2, c.Gets(SheetAgain(s))[RemovablePower]);
        InstanceSessionPoe2.PlayerStateStats = false;
        Assert.Equal(7, c.Gets(s.Tick(1.04))[RemovablePower]);      // as without the states
        Assert.Equal(7, c.Gets(SheetAgain(s))[RemovablePower]);
    }

    [Fact]
    public void The_switch_takes_all_states_back_at_once()
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1)).Gets(s.GainCharges(ChargeTypePoe2.Power, 3, 1)).Gets(s.GainCharges(ChargeTypePoe2.Endurance, 1, 1)).Gets(s.Tick(1.02));
        Assert.Equal((3, 1), (c[RemovablePower], c[RemovableEndurance]));
        InstanceSessionPoe2.PlayerStateStats = false;
        c.Gets(s.Tick(1.04));
        Assert.Equal((0, 0), (c[RemovablePower], c[RemovableEndurance]));
        Assert.DoesNotContain(s.Tick(1.06), m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId);
        InstanceSessionPoe2.PlayerStateStats = true;
        c.Gets(s.Tick(1.08));
        Assert.Equal((3, 1), (c[RemovablePower], c[RemovableEndurance]));
    }

    [Fact]
    public void The_client_is_told_that_no_animals_form_can_be_taken()
    {
        if (Off) return;
        var s = World(null, CharacterClass.Druid, "BearMaulPlayer");
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal((0, 0), (c[CannotShapeshift], c[NoShapeshiftAfterReverting]));
        s.BonusPlayerStats["cannot_shapeshift"] = 1;
        s.BonusPlayerStats["cannot_shapeshift_for_x_seconds_after_reverting"] = 4;
        c.Gets(s.Tick(1.02)).Gets(SheetAgain(s));
        Assert.Equal((1, 4), (c[CannotShapeshift], c[NoShapeshiftAfterReverting]));
        s.BonusPlayerStats.Remove("cannot_shapeshift");
        s.BonusPlayerStats.Remove("cannot_shapeshift_for_x_seconds_after_reverting");
        c.Gets(s.Tick(1.04));
        Assert.Equal((0, 0), (c[CannotShapeshift], c[NoShapeshiftAfterReverting]));
    }

    // Given by a passive it is in the sheet's list as well: the player enters with it, and it stays one value.
    [Fact]
    public void A_passives_cannot_shapeshift_and_the_state_are_one()
    {
        if (Off) return;
        var s = World(new Dictionary<string, int> { ["cannot_shapeshift"] = 1 });
        var c = Entering(s);
        Assert.Equal(1, c[CannotShapeshift]);
        Assert.Equal(1, c.Gets(Ticks(s, 0.1, 1))[CannotShapeshift]);
        Assert.Equal(1, c.Gets(SheetAgain(s))[CannotShapeshift]);
    }

    [Fact]
    public void After_turning_human_the_animals_form_waits_for_the_seconds()
    {
        if (Off) return;
        var s = SkillsWestWorldPoe2.Fight("BearMaulPlayer", 1, [SkillsWestWorldPoe2.Still(212, 200)], CharacterClass.Druid, null, "VolcanoPlayer");
        s.BonusPlayerStats["cannot_shapeshift_for_x_seconds_after_reverting"] = 4;
        SkillsWestWorldPoe2.Use(s, 1, 3, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
        SkillsWestWorldPoe2.Use(s, 3, 5, 40, hold: 0.6, slot: 1);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        SkillsWestWorldPoe2.Use(s, 5, 7, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Human, s.Form);
        SkillsWestWorldPoe2.Use(s, 8, 10, 12, target: 0);
        Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
    }

    // The clock of a session may begin below nothing (the arrival): no state may hold because its end was never set.
    [Fact]
    public void Before_the_clocks_beginning_the_client_is_told_nothing()
    {
        if (Off) return;
        Assert.DoesNotContain(Ticks(World(), -3, 0.1), m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceCombatPoe2.StatsUpdateId
            && GearSpiritPoe2Tests.StatsOf(m).Any(x => new[] { Undetectable, Immobilised, SlamsBoosted }.Any(k => x.Key == Protocol.Poe2Build.Stat(k))));
    }

    [Fact]
    public void The_client_knows_when_the_player_is_in_Stealth_and_when_not()
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal((0, 0, 0, 0), Stealth(c));
        c.Gets([.. s.EnterStealth(1, 3), .. s.Tick(1.02)]);
        Assert.Equal((1, 1, 1, 0), Stealth(c));
        Assert.Equal((1, 1, 1, 0), Stealth(c.Gets(SheetAgain(s))));
        c.Gets(Ticks(s, 1.1, 4.1));      // its time is over
        Assert.Equal((0, 1, 0, 0), Stealth(c));
        c.Gets([.. s.EnterStealth(5), .. s.Tick(5.02)]);
        Assert.Equal((1, 1, 1, 0), Stealth(c));
        c.Gets([.. s.BreakStealth(6), .. s.Tick(6.02)]);
        Assert.Equal((0, 1, 0, 0), Stealth(c));
    }

    [Fact]
    public void Skills_that_count_as_used_from_Stealth_and_the_undetectable_are_told_without_it()
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        s.BonusPlayerStats["base_skills_count_as_used_from_stealth"] = 1;
        Assert.Equal((0, 0, 1, 0), Stealth(c.Gets(s.Tick(1.02))));
        s.BonusPlayerStats.Remove("base_skills_count_as_used_from_stealth");
        s.BonusPlayerStats["stealth_undetectable"] = 1;
        Assert.Equal((0, 0, 0, 1), Stealth(c.Gets(s.Tick(1.04))));
        s.BonusPlayerStats.Remove("stealth_undetectable");
        WornStats.Set(s, "_undetectedUntil", 2.0);      // a sacrificed Shade's second
        Assert.Equal((0, 0, 0, 1), Stealth(c.Gets(s.Tick(1.06))));
        Assert.Equal((0, 0, 0, 0), Stealth(c.Gets(s.Tick(2.01))));
    }

    static (int In, int Can, int From, int Undetectable) Stealth(Client c) => (c[InStealth], c[CanBeInStealth], c[UsedFromStealth], c[Undetectable]);

    [Fact]
    public void Blood_Magic_pays_a_childs_costs_with_life_for_the_client_too()
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal(0, c[LifeForChildsCost]);
        s.BonusPlayerStats[Poe2PassiveStats.BloodMagic] = 1;
        Assert.Equal(1, c.Gets(s.Tick(1.02))[LifeForChildsCost]);
        s.BonusPlayerStats.Remove(Poe2PassiveStats.BloodMagic);
        Assert.Equal(0, c.Gets(s.Tick(1.04))[LifeForChildsCost]);
    }

    [Fact]
    public void One_spell_in_seven_seconds_costs_nothing_and_the_client_knows_which()
    {
        if (Off) return;
        var s = World(null, CharacterClass.Sorceress, "FireballPlayer");
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        // What a cast at that time takes from the mana, which comes back until the next.
        int Cast(double t)
        {
            int before = s.PlayerMana;
            c.Gets(s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), t));
            int cost = before - s.PlayerMana;
            c.Gets(s.Handle(Convert.FromHexString("01AC00"), t + 0.02));
            return cost;
        }
        int full = Cast(1);
        Assert.True(full > 0);
        c.Gets(Ticks(s, 1.1, 3));
        s.BonusPlayerStats["next_spell_you_cast_yourself_ignores_upfront_skill_costs_every_x_ms"] = 7000;
        Assert.Equal(1, c.Gets(s.Tick(3.02))[NextSpellFree]);
        Assert.Equal((0, 0), (Cast(3.1), c[NextSpellFree]));
        c.Gets(Ticks(s, 3.2, 6));
        Assert.Equal((full, 0), (Cast(6), c[NextSpellFree]));
        c.Gets(Ticks(s, 6.1, 10));
        Assert.Equal(0, c[NextSpellFree]);
        c.Gets(Ticks(s, 10, 10.2));
        Assert.Equal(1, c[NextSpellFree]);
        Assert.Equal(0, Cast(10.2));
    }

    [Fact]
    public void An_infusion_inhibitors_skill_says_so_in_its_record()
    {
        if (Off) return;
        Poe2Gems.Gem Named(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect);
        int[] Kept(params string[] supports)
        {
            var stats = InstanceGemsPoe2.Skill(Named("FireballPlayer"), 1, 0, supports: [.. supports.Select(x => (Named(x), 1))])!.SkillStats!;
            return [.. new uint[] { 0x5606, 0x5607, 0x5608, 0x5609 }.Select(k => stats.Any(x => x.Key == Protocol.Poe2Build.Stat(k) && x.Value != 0) ? 1 : 0)];
        }
        Assert.Equal([0, 0, 0, 0], Kept());
        Assert.Equal([1, 0, 0, 0], Kept("SupportFireInhibitionPlayer"));
        Assert.Equal([1, 1, 1, 1], Kept("SupportInfusionInhibitionPlayer"));
    }

    [Theory]
    [InlineData("One Hand Mace", 1)]
    [InlineData("Wand", 0)]
    public void Feral_needs_no_talisman_with_a_martial_melee_weapon(string weapon, int expected)
    {
        if (Off || !ItemWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Druid, [], [], items: [ItemWorldPoe2.Item(ItemWorldPoe2.Plain(weapon)) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }]);
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal(0, c[NoTalismanNeeded]);
        s.BonusPlayerStats[Poe2Equipment.Feral] = 1;
        Assert.Equal(expected, c.Gets(s.Tick(1.02))[NoTalismanNeeded]);
    }

    [Fact]
    public void The_client_knows_when_the_player_is_held_fast_and_cannot_block()
    {
        if (Off) return;
        var s = World();
        (int, int) Now(Client c) => (c[CannotBlock], c[Immobilised]);
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal((0, 0), Now(c));
        var stunned = (Dictionary<uint, double>)WornStats.Get(s, "_heavyStunShown")!;
        stunned[s.PlayerId] = 2;      // as StunPlayer leaves it
        Assert.Equal((1, 1), Now(c.Gets(s.Tick(1.02))));
        Assert.Equal((0, 0), Now(c.Gets(Ticks(s, 1.98, 2.1))));
        c.Gets((List<byte[]>)WornStats.Call(s, "FreezePlayer", 3.0)!).Gets(s.Tick(3.02));
        Assert.Equal((0, 1), Now(c));
        Assert.Equal((0, 0), Now(c.Gets(Ticks(s, 3.1, 3.1 + 20))));
        s.BonusPlayerStats["cannot_block"] = 1;
        Assert.Equal((1, 0), Now(c.Gets(s.Tick(24))));
    }

    [Fact]
    public void The_heavy_stun_bar_stays_with_Refutation()
    {
        if (Off) return;
        var s = World();
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        WornStats.Set(s, "_refutation", (2.0, 0, 0.0, 0u));
        Assert.Equal((1, 0), (c.Gets(s.Tick(1.02))[HeavyStunStays], c[HeavyStunStaysInSprint]));
        Assert.Equal(0, c.Gets(Ticks(s, 1.9, 2.1))[HeavyStunStays]);
        s.BonusPlayerStats["do_not_decay_heavy_stun_while_sprinting"] = 1;
        Assert.Equal((0, 1), (c.Gets(s.Tick(2.2))[HeavyStunStays], c[HeavyStunStaysInSprint]));
    }

    [Fact]
    public void The_client_boosts_the_slams_and_strikes_the_server_will()
    {
        if (Off) return;
        var s = World();
        (int, int) Now(Client c) => (c[SlamsBoosted], c[StrikesBoosted]);
        var c = new Client(s).Gets(Ticks(s, 0.1, 1));
        Assert.Equal((0, 0), Now(c));
        WornStats.Set(s, "_nextBoostedUntil", 2.0);
        Assert.Equal((1, 0), Now(c.Gets(s.Tick(1.02))));
        Assert.Equal((0, 0), Now(c.Gets(s.Tick(2.02))));
        WornStats.Set(s, "_advantage", (2, 4.0, 10.0));
        Assert.Equal((1, 1), Now(c.Gets(s.Tick(2.1))));
        WornStats.Set(s, "_advantage", (0, 4.0, 10.0));      // both are used up
        Assert.Equal((0, 0), Now(c.Gets(s.Tick(2.2))));
    }
}
