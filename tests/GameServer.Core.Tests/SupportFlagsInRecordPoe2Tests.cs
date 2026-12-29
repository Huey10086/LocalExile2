using GameServer.Core.Protocol;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The client's action reads the record alone: a support's flag has to be in it, or in what the server works out for it.
public class SupportFlagsInRecordPoe2Tests : SkillSurveyKitPoe2
{
    private static int Told(string skill, string? support, uint key) =>
        Equipped(skill, support, [], Still(212, 200, Many)).PlayerSkills.First(k => k.Id == First).RecordStats!.Where(r => r.Key == key).Select(r => r.Value).SingleOrDefault();

    [Theory]
    [InlineData("Entangle", 0x56c6u)]          // number_of_entangle_roots_allowed
    [InlineData("Volcano", 0x56bfu)]           // volcano_number_of_geysers_allowed
    [InlineData("Thrashing Vines", 0x5dbau)]   // number_of_awakened_forests_allowed
    public void Overabundance_III_doubles_the_limit_the_record_tells(string skill, uint key)
    {
        if (!HitSupports) return;
        int alone = Told(skill, null, key);
        Assert.True(alone > 0);
        Assert.Equal(2 * alone, Told(skill, "Overabundance III", key));
    }

    // storm_skills_spawn_at_initiator_location: the client's storm starts where the server's does.
    [Theory]
    [InlineData("Firestorm")]
    [InlineData("Thunderstorm")]
    public void Advancing_Storm_tells_that_the_storm_starts_at_its_user(string skill)
    {
        if (!HitSupports) return;
        Assert.Equal((0, 1), (Told(skill, null, 0x5e7a), Told(skill, "Advancing Storm", 0x5e7a)));
    }

    // The client asks the record for the further uses before it looks for the buff that counts them (1.0.1: 0x141c2b4fc), and refuses the use without.
    [Theory]
    [InlineData("Hammer of the Gods")]
    [InlineData("Tempest Bell")]
    public void Delayed_Gratification_tells_its_further_use(string skill)
    {
        if (!HitSupports) return;
        Assert.Equal((0, 1), (Told(skill, null, 0x520b), Told(skill, "Delayed Gratification", 0x520b)));
        Assert.Equal(0x520bu, 0x520bu);
    }

    // What the client does by itself with it: walls in a circle or along a fissure (1.0.1: 0x141e2d8fe, 0x141da47c2; 0x141e2d778, 0x141da3f76), a grenade that
    // waits for a Detonator instead of going off at its fuse's end (0x141d51672), how far a trap goes, and that it walks (0x141ca31be, 0x141ca3f39).
    [Theory]
    [InlineData("Flame Wall", "Fortress I", 0x46ecu, 1)]
    [InlineData("Voltaic Barrier", "Fortress II", 0x46ecu, 1)]
    [InlineData("Flame Wall", "Ahn's Citadel", 0x595cu, 1)]
    [InlineData("Voltaic Barrier", "Ahn's Citadel", 0x595cu, 1)]
    [InlineData("Explosive Grenade", "Planned Fuse", 0x58a0u, 1)]
    [InlineData("Shrapnel Trap", "Skitterbots", 0x747du, 1)]
    [InlineData("Shrapnel Trap", "Skitterbots", 0x753bu, null)]
    public void What_the_action_does_by_a_supports_stat_is_told(string skill, string support, uint key, int? value)
    {
        if (!HitSupports) return;
        int due = value ?? GemNamed(support).Effect.Sets![0].Stats["throw_trap_target_distance_override"];
        Assert.True(due > 0);
        Assert.Equal((0, due), (Told(skill, null, key), Told(skill, support, key)));
    }

    // virtual_number_of_additional_traps_to_attempt_to_throw: the client's action throws one and as many more (1.0.1: 0x141ca3284).
    [Fact]
    public void Multitrap_tells_how_many_more_traps_are_thrown()
    {
        if (!HitSupports) return;
        int more = GemNamed("Multitrap").Effect.Sets![0].Stats["base_number_of_additional_traps_to_attempt_to_throw"];
        Assert.True(more > 0);
        Assert.Equal((0, more), (Told("Shrapnel Trap", null, 0x722e), Told("Shrapnel Trap", "Multitrap", 0x722e)));
    }

    // The action widens its area by its broken seals and its spent Combo, each times the stat (1.0.1: 0x141d8a35f, 0x141d8a32e).
    [Theory]
    [InlineData("Ice Nova", "Expand", "skill_area_of_effect_+%_per_broken_seal", 0x5e69u)]
    [InlineData("Boneshatter", "Vruun's Inevitability", "area_of_effect_+%_per_combo_stack", 0x66a3u)]
    public void The_area_for_what_a_use_spends_is_told(string skill, string support, string stat, uint key)
    {
        if (!HitSupports) return;
        int due = GemNamed(support).Effect.Sets![0].Stats[stat];
        Assert.True(due > 0);
        Assert.Equal((0, due), (Told(skill, null, key), Told(skill, support, key)));
    }

    // An offering of Danse Macabre's takes a second skeleton (1.0.1: 0x141dbe33c), and what Scattered Fragments' fragments fly by (0x141ed3bdf to 0x141ed3dca).
    [Theory]
    [InlineData("Pain Offering", "Danse Macabre", 0x4e72u, 1)]
    [InlineData("Bone Offering", "Danse Macabre", 0x4e72u, 1)]
    [InlineData("Ice Fragments", "Scattered Fragments", 0x5eaeu, 1)]
    [InlineData("Ice Fragments", "Scattered Fragments", 0x5eafu, 90)]
    [InlineData("Ice Fragments", "Scattered Fragments", 0x75f2u, 1)]
    public void Offerings_and_fragments_tell_what_their_support_changes(string skill, string support, uint key101, int value)
    {
        if (!HitSupports) return;
        int In(string? with) => Equipped(skill, with, [], Still(212, 200, Many)).PlayerSkills.First(k => k.Id == First).RecordStats!.Where(r => r.Key == key101).Select(r => r.Value).SingleOrDefault();
        Assert.Equal((0, value), (In(null), In(support)));
    }

    // What the client's action multiplies with a state it has already: Cadence's speed by its buff's stacks (1.0.1: 0x141d8fb90), Medved's Felling's by the Rage once the life for it
    // is there (0x141d90399, 0x141d97ecc), Volt's chains by its charge (0x141d8fce2, 0x141d03a28); a last strike boosted (0x141d95112) and a branch's smaller area (0x141d8a6ed).
    [Theory]
    [InlineData("Boneshatter", "Cadence", 0x5049u, 8)]
    [InlineData("Boneshatter", "Medved's Felling", 0x64f8u, 1)]
    [InlineData("Boneshatter", "Medved's Felling", 0x64f9u, 5)]
    [InlineData("Lightning Arrow", "Volt", 0x504fu, 40)]
    [InlineData("Lightning Arrow", "Volt", 0x6c1fu, 1)]
    [InlineData("Ice Strike", "Ancestral Crescendo", 0x5947u, 1)]
    [InlineData("Volcanic Fissure", "Branching Fissures I", 0x575fu, -35)]
    public void What_the_action_multiplies_with_a_state_is_told(string skill, string support, uint key, int value)
    {
        if (!HitSupports) return;
        Assert.Equal((0, value), (Told(skill, null, key), Told(skill, support, key)));
    }
}
