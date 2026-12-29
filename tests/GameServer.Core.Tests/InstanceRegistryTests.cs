using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class InstanceRegistryTests
{
    const ushort Town = 0x3f70, Clearfell = 0x9875;

    sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void A_town_has_one_instance_for_everyone()
    {
        var reg = new InstanceRegistry();
        var a = reg.Enter(Town, "A");
        var b = reg.Enter(Town, "B");
        var c = reg.EnterNew(Town, "C");
        Assert.Same(a, b);
        Assert.Same(a, c);
        Assert.Single(reg.List(Town));
        Assert.True(a.IsTown);
        Assert.Equal(1u, a.Seed);
    }

    [Theory]
    [InlineData(0, 1)] [InlineData(1, 1)] [InlineData(42, 42)]
    public void The_instances_are_numbered_from_the_first_one_asked_for(int first, int expected)
    {
        var reg = new InstanceRegistry { FirstId = (ulong)first };

        Assert.Equal((ulong)expected, reg.Enter(Town, "A").Id);
        Assert.Equal((ulong)expected + 1, reg.Enter(Clearfell, "A").Id);
    }

    [Theory]
    [InlineData(0x6a61)] [InlineData(0xf1ed)] [InlineData(0xd423)] [InlineData(0xf981)] [InlineData(0xa973)] [InlineData(0x196e)]
    public void The_later_acts_towns_and_the_endgame_hub_are_shared_towns_at_seed_1(int hash)
    {
        var reg = new InstanceRegistry { SeedFor = _ => 7 };

        var town = reg.Enter((ushort)hash, "A");

        Assert.Same(town, reg.Enter((ushort)hash, "B"));
        Assert.Equal((true, 1u), (town.IsTown, town.Seed));
    }

    [Fact]
    public void An_instance_keeps_the_quest_flags_it_was_made_with()
    {
        var flags = new List<string> { "Visited-G1_7" };
        var reg = new InstanceRegistry { QuestFlagsOf = who => who == "A" ? flags : null };
        const ushort tomb = 0x918a;

        var before = reg.Enter(tomb, "A");
        flags.Add("Visited-G1_9");

        Assert.Same(before, reg.Enter(tomb, "A"));
        Assert.Equal(["Visited-G1_7"], before.QuestFlags!);
        Assert.Equal(["Visited-G1_7", "Visited-G1_9"], reg.EnterNew(tomb, "A").QuestFlags!);
        Assert.Null(reg.Enter(Town, "A").QuestFlags);
    }

    [Fact]
    public void Non_town_areas_can_have_many_instances_and_a_plain_entry_returns_to_the_previous_one()
    {
        var reg = new InstanceRegistry { SeedFor = _ => 7 };
        var first = reg.Enter(Clearfell, "A");
        reg.Enter(Town, "A");                 // leaves the Clearfell instance (it stays alive, empty)
        var again = reg.Enter(Clearfell, "A");
        Assert.Same(first, again);
        var fresh = reg.EnterNew(Clearfell, "A");
        Assert.NotSame(first, fresh);
        Assert.Equal(2, reg.List(Clearfell).Count);
        Assert.Equal(7u, fresh.Seed);
        Assert.Same(first, reg.EnterExisting(first.Id, "B"));
        Assert.Contains("B", first.Players);
        Assert.Contains("A", fresh.Players);
    }

    [Fact]
    public void A_login_with_the_seed_left_gets_that_instance_or_a_new_one_of_the_same_seed()
    {
        var reg = new InstanceRegistry { SeedFor = _ => 7 };
        var left = reg.EnterNew(Clearfell, "A", seed: 42);
        Assert.Same(left, reg.Enter(Clearfell, "A", seed: 42));
        // After an Auth restart the instance is gone.
        Assert.Equal(42u, new InstanceRegistry { SeedFor = _ => 7 }.Enter(Clearfell, "A", seed: 42).Seed);
        Assert.Equal(43u, reg.Enter(Clearfell, "A", seed: 43).Seed);
        Assert.Equal(1u, reg.Enter(Town, "A", seed: 42).Seed);
    }

    [Fact]
    public void A_new_instance_can_be_given_its_seed_but_a_town_keeps_seed_1()
    {
        var reg = new InstanceRegistry { SeedFor = _ => 7 };
        Assert.Equal(3117172586u, reg.EnterNew(Clearfell, "A", seed: 3117172586).Seed);
        Assert.Equal(7u, reg.EnterNew(Clearfell, "A").Seed);
        Assert.Equal(1u, reg.EnterNew(Town, "A", seed: 42).Seed);
    }

    [Fact]
    public void A_seeded_tour_before_normal_login_cannot_replace_the_shared_town()
    {
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock);
        var capture = reg.EnterNew(Town, "Tour", seed: 42, allowTownSeed: true);
        Assert.True(capture.IsTown);
        Assert.Equal(42u, capture.Seed);
        Assert.Same(capture, reg.Get(capture.Id));
        Assert.Empty(reg.List(Town));
        Assert.Null(reg.EnterExisting(capture.Id, "Other"));

        var shared = reg.Enter(Town, "Other");
        Assert.Equal(1u, shared.Seed);
        Assert.Same(shared, Assert.Single(reg.List(Town)));
        Assert.Same(shared, reg.EnterNew(Town, "Tour", seed: 1, allowTownSeed: true));
        clock.Now += capture.Lifetime;
        Assert.Same(shared, reg.Enter(Town, "Visitor"));
        Assert.Null(reg.Get(capture.Id));
    }

    [Fact]
    public void An_empty_instance_expires_after_its_lifetime()
    {
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock) { Lifetime = TimeSpan.FromMinutes(6) };
        var coast = reg.Enter(Clearfell, "A");
        reg.Leave(coast.Id, "A");
        clock.Now += TimeSpan.FromMinutes(5);
        Assert.Single(reg.List(Clearfell));                       // still kept
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Empty(reg.List(Clearfell));                        // gone after 6 minutes
        Assert.Null(reg.EnterExisting(coast.Id, "A"));
        Assert.NotSame(coast, reg.Enter(Clearfell, "A"));         // a new one
    }

    /// <summary>ClientStrings row 785 (1.0): "Instances stay open for 8-15 minutes".</summary>
    [Fact]
    public void Each_instance_draws_a_lifetime_of_8_to_15_minutes_once_and_goes_by_it()
    {
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock);
        var made = Enumerable.Range(0, 200).Select(i => reg.EnterNew(Clearfell, $"P{i}")).ToList();
        var times = made.Select(i => i.Lifetime).ToList();
        Assert.All(times, t => Assert.InRange(t, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15)));
        Assert.True(times.Min() < TimeSpan.FromMinutes(9) && times.Max() > TimeSpan.FromMinutes(14), $"{times.Min()} to {times.Max()}");

        for (int i = 0; i < made.Count; i++) reg.Leave(made[i].Id, $"P{i}");
        foreach (int minute in new[] { 8, 10, 12, 15 })
        {
            clock.Now = new FakeClock().Now + TimeSpan.FromMinutes(minute);
            Assert.Equal(made.Where(m => m.Lifetime > TimeSpan.FromMinutes(minute)).Select(m => m.Id).Order(), reg.List(Clearfell).Select(m => m.Id).Order());
        }
        Assert.Equal(times, made.Select(i => i.Lifetime));
    }

    [Fact]
    public void A_connection_that_closes_after_its_player_went_on_does_not_start_the_expiry_again()
    {
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock) { Lifetime = TimeSpan.FromMinutes(8) };
        var coast = reg.Enter(Clearfell, "A");
        reg.Enter(Town, "A");
        clock.Now += TimeSpan.FromMinutes(3);
        reg.Leave(coast.Id, "A");
        Assert.Equal(TimeSpan.FromMinutes(5), reg.TimeLeft(coast));
    }

    [Fact]
    public void An_occupied_instance_never_expires()
    {
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock);
        var coast = reg.Enter(Clearfell, "A");
        clock.Now += TimeSpan.FromHours(1);
        Assert.Same(coast, reg.EnterExisting(coast.Id, "B"));
    }

    [Fact]
    public void Time_left_is_the_full_lifetime_while_occupied_then_counts_down()
    {
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock) { Lifetime = TimeSpan.FromMinutes(6) };
        var coast = reg.Enter(Clearfell, "A");
        clock.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(TimeSpan.FromMinutes(6), reg.TimeLeft(coast));
        reg.Leave(coast.Id, "A");
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(TimeSpan.FromMinutes(4), reg.TimeLeft(coast));
    }

    [Fact]
    public void A_restarted_gateway_empties_every_instance_and_starts_their_expiry()
    {
        // A Gateway that stopped mid-connection never sent "leave": its players stayed in their instances for good.
        var clock = new FakeClock();
        var reg = new InstanceRegistry(clock) { Lifetime = TimeSpan.FromMinutes(6) };
        var coast = reg.Enter(Clearfell, "A");
        var emptied = reg.Enter(Clearfell, "B");
        reg.Leave(emptied.Id, "B");
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(1, reg.LeaveAll());                      // only A was still inside
        Assert.Empty(coast.Players);
        Assert.Equal(TimeSpan.FromMinutes(6), reg.TimeLeft(coast));
        Assert.Equal(TimeSpan.FromMinutes(5), reg.TimeLeft(emptied)); // an empty one keeps its own expiry
        clock.Now += TimeSpan.FromMinutes(6);
        Assert.Empty(reg.List(Clearfell));
    }

    [Theory]
    [InlineData("Hardcore")]
    public void Towns_lists_and_explicit_entries_are_partitioned_by_full_league(string league)
    {
        var reg = new InstanceRegistry();
        var standard = reg.Enter(Town, "StandardPlayer", "Standard");
        var other = reg.Enter(Town, "OtherPlayer", league);
        Assert.NotSame(standard, other);
        Assert.Same(other, reg.Enter(Town, "ThirdPlayer", league.ToLowerInvariant()));
        Assert.Equal(other, Assert.Single(reg.List(Town, "OtherPlayer", league)));
        Assert.Null(reg.EnterExisting(standard.Id, "OtherPlayer", league));
        Assert.DoesNotContain("OtherPlayer", standard.Players);
        Assert.Contains("OtherPlayer", other.Players);
    }

    [Fact]
    public void A_character_changing_leagues_cannot_reuse_its_previous_instances()
    {
        var reg = new InstanceRegistry();
        var hardcore = reg.Enter(Clearfell, "Hero", "Hardcore");
        var normal = reg.Enter(Clearfell, "Hero", "Standard");
        Assert.NotSame(hardcore, normal);
        Assert.Empty(hardcore.Players);
        Assert.Null(reg.EnterExisting(hardcore.Id, "Hero", "Standard"));
        Assert.Same(normal, reg.Enter(Clearfell, "Hero", "Standard"));
    }

    [Theory]
    [InlineData(Clearfell)]
    public void Ssf_non_town_instances_are_private_even_between_characters_in_the_same_league(ushort area)
    {
        const string league = "SSF Standard";
        var reg = new InstanceRegistry();
        var a = reg.Enter(area, "A", league, solo: true);
        var b = reg.Enter(area, "B", league, solo: true);
        Assert.NotSame(a, b);
        Assert.Equal(a, Assert.Single(reg.List(area, "A", league, solo: true)));
        Assert.Null(reg.EnterExisting(a.Id, "B", league, solo: true));
        Assert.Null(reg.EnterExisting(a.Id, "B", league, solo: false));
        reg.Leave(a.Id, "A");
        Assert.Same(a, reg.Enter(area, "a", league, solo: true));
        Assert.Same(a, reg.EnterExisting(a.Id, "A", league, solo: true));
    }

    [Fact]
    public void Ssf_towns_can_be_shared_but_not_with_trade_characters()
    {
        var reg = new InstanceRegistry();
        var a = reg.Enter(Town, "A", "SSF Standard", solo: true);
        Assert.Same(a, reg.Enter(Town, "B", "SSF Standard", solo: true));
        Assert.NotSame(a, reg.Enter(Town, "C", "Standard"));
    }

    [Fact]
    public void Reusing_a_deleted_ssf_name_does_not_inherit_the_old_characters_instance()
    {
        var reg = new InstanceRegistry();
        const string league = "SSF Standard", firstId = "original-id", replacementId = "new-id";
        var old = reg.Enter(Clearfell, "ReusableName", league, solo: true, identity: firstId);
        reg.Leave(old.Id, "ReusableName");
        var replacement = reg.Enter(Clearfell, "ReusableName", league, solo: true, identity: replacementId);
        Assert.NotSame(old, replacement);
        Assert.Null(reg.EnterExisting(old.Id, "ReusableName", league, solo: true, identity: replacementId));
        Assert.Equal(replacement, Assert.Single(reg.List(Clearfell, "ReusableName", league, solo: true,
            identity: replacementId)));
    }

    // In a league played together the old instance stays open to all by the chooser, but a new character does not walk into
    // it: the Miller its namesake killed is dead there, and without him nobody leaves the Riverbank.
    [Fact]
    public void Reusing_a_deleted_name_does_not_lead_into_the_old_characters_instance()
    {
        var reg = new InstanceRegistry();
        const string league = "Standard", firstId = "original-id", replacementId = "new-id";
        var old = reg.Enter(Clearfell, "ReusableName", league, identity: firstId);
        reg.Arrive(old.Id, "ReusableName", firstId);
        reg.Leave(old.Id, "ReusableName");

        var replacement = reg.Enter(Clearfell, "ReusableName", league, identity: replacementId);
        Assert.NotSame(old, replacement);
        reg.Arrive(replacement.Id, "ReusableName", replacementId);
        reg.Leave(replacement.Id, "ReusableName");

        Assert.Same(old, reg.Enter(Clearfell, "NewName", league, identity: firstId));   // a rename keeps it
        Assert.Same(replacement, reg.Enter(Clearfell, "ReusableName", league, identity: replacementId));
    }

    [Fact]
    public void Areas_use_seed_1_or_Game_SEED_and_a_seed_per_instance_only_with_the_switch()
    {
        uint[] Seeds(string? fixedSeed, string? random)
        {
            var reg = new InstanceRegistry { SeedFor = InstanceRegistry.SeedRule(fixedSeed, random, new Random(5)) };
            Assert.Equal(1u, reg.Enter(Town, "A").Seed);
            return [.. Enumerable.Range(0, 4).Select(_ => reg.EnterNew(Clearfell, "A").Seed)];
        }
        Assert.Equal([1u, 1u, 1u, 1u], Seeds(null, null));
        Assert.Equal([1u, 1u, 1u, 1u], Seeds(null, "0"));
        Assert.Equal([2u, 2u, 2u, 2u], Seeds("2", "1"));
        var random = Seeds(null, "1");
        Assert.Equal(4, random.Distinct().Count());
        Assert.DoesNotContain(0u, random);
        // A login back asks for the seed left, also when that instance is gone.
        var back = new InstanceRegistry { SeedFor = InstanceRegistry.SeedRule(null, "1", new Random(5)) };
        Assert.Equal(random[0], back.Enter(Clearfell, "A", seed: random[0]).Seed);
    }

    [Fact]
    public void An_explicit_instance_must_match_the_requested_area_without_moving_the_character()
    {
        var reg = new InstanceRegistry();
        var town = reg.Enter(Town, "A");
        var coast = reg.Enter(Clearfell, "B");
        Assert.Null(reg.EnterExisting(coast.Id, "A", expectedArea: Town));
        Assert.Contains("A", town.Players);
        Assert.DoesNotContain("A", coast.Players);
    }

    [Fact]
    public void Party_membership_enforces_invite_accept_kick_leave_and_size_limit()
    {
        var parties = new Poe2PartyRegistry();
        Assert.Equal(6, parties.MaxSize);

        // Invite creates party with Alice as leader and Bob invited; second invite to same target is refused.
        var invited = parties.Invite("Alice", "Bob");
        Assert.True(invited.Ok);
        uint id = invited.Party!.Id;
        Assert.Equal("Alice", invited.Party.Leader);
        Assert.Equal(["Alice"], invited.Party.Members);
        Assert.Equal(["Bob"], invited.Party.Invites);
        Assert.Equal(Poe2PartyRegistry.PartyError.AlreadyInvited, parties.Invite("Alice", "bob").Error);

        // Accept joins once; a second accept of the same invite is refused both while in party and after leaving.
        var accepted = parties.Accept("Bob", id);
        Assert.True(accepted.Ok);
        Assert.Equal(["Alice", "Bob"], accepted.Party!.Members);
        Assert.Empty(accepted.Party.Invites);
        Assert.Equal(Poe2PartyRegistry.PartyError.AlreadyInParty, parties.Accept("Bob", id).Error);

        // No character is ever in two parties: Bob cannot accept a second party's invite while in Alice's party.
        var otherInvite = parties.Invite("Dave", "Bob");
        Assert.Equal(Poe2PartyRegistry.PartyError.AlreadyInParty, otherInvite.Error);
        var caraInvitedByAlice = parties.Invite("Alice", "Cara");
        var caraInvitedByDave = parties.Invite("Dave", "Cara");
        Assert.True(caraInvitedByAlice.Ok);
        Assert.True(caraInvitedByDave.Ok);
        Assert.True(parties.Accept("Cara", id).Ok);
        Assert.Equal(Poe2PartyRegistry.PartyError.AlreadyInParty, parties.Accept("Cara", caraInvitedByDave.Party!.Id).Error);
        Assert.Equal(id, parties.Of("Cara")!.Id);

        // Non-leader kick is refused; leader kick succeeds.
        Assert.Equal(Poe2PartyRegistry.PartyError.NotLeader, parties.Kick("Bob", "Cara").Error);
        Assert.Equal(["Alice", "Bob", "Cara"], parties.Of("Alice")!.Members);
        var kicked = parties.Kick("Alice", "Cara");
        Assert.True(kicked.Ok);
        Assert.Null(parties.Of("Cara"));
        Assert.Equal(Poe2PartyRegistry.PartyError.InviteNotFound, parties.Accept("Cara", id).Error);

        // Size limit (6): fill up to 6, 7th invite is refused.
        foreach (string name in new[] { "P3", "P4", "P5", "P6" })
        {
            Assert.True(parties.Invite("Alice", name).Ok);
            Assert.True(parties.Accept(name, id).Ok);
        }
        Assert.Equal(6, parties.Of("Alice")!.Members.Count);
        Assert.Equal(Poe2PartyRegistry.PartyError.PartyFull, parties.Invite("Alice", "P7").Error);

        // Leader leaving promotes the next member (Bob) and removes Alice.
        var leaderLeft = parties.Leave("Alice");
        Assert.True(leaderLeft.Ok);
        Assert.Null(parties.Of("Alice"));
        Assert.Equal("Bob", leaderLeft.Party!.Leader);
        Assert.Equal(Poe2PartyRegistry.PartyError.NotInParty, parties.Kick("Alice", "P3").Error);

        // Remaining members leave; last member leaving disbands the party cleanly.
        foreach (string name in new[] { "Bob", "P3", "P4", "P5" })
            Assert.True(parties.Leave(name).Ok);
        var lastLeft = parties.Leave("P6");
        Assert.True(lastLeft.Ok);
        Assert.Null(lastLeft.Party);
        Assert.Null(parties.Of("P6"));
        Assert.Equal(Poe2PartyRegistry.PartyError.NotInParty, parties.Leave("P6").Error);
    }
}
