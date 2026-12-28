using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Core.Accounts;

namespace GameServer.Core.Tests;

/// <summary>After a change of stance a monster's clips, their lengths and their events are those its ACT has for that stance
/// (Poe2AnimationClips.InStance, InstanceSessionPoe2.Stances.cs). Recorded 2026-12-27 (our client): the Crowbell with his bell
/// played bell_combo_01 for 4 s, the server reckoned with the 2.5 s of attack_combo_01.</summary>
[Collection(SharedState.Name)]
public class StanceClipsPoe2Tests
{
    const string Boss = "Metadata/Monsters/Test/Ringer";

    static Poe2AnimationClips Clips(string acts = ""","stanceActs":{"stance1":{"Idle":null},"stance3":{"Melee":{"pool":[{"clip":"bell"}]},"Slam":{"pool":[{"clip":"smash"}]},"Taunt":null,"ChangeToStance1":{"pool":[{"clip":"away"}]}}}""") =>
        Poe2AnimationClips.Parse("""
        {"animations":{"Melee":[1,false]},"fallbacks":{},"gaps":[],"rigs":{"b.ao":{"amd":"b.amd","clips":{
          "swing":{"length":1000,"events":{"contact":[400]}},"wave":{"length":700},"rest":{"length":500},"rise":{"length":3000},
          "bell":{"length":4000,"events":{"contact":[1800]}},
          "smash":{"length":4000,"events":{"geotrigger":[900,1500]},"at":{"geotrigger":[[0,-255.5],null]}},"away":{"length":1200}}}},
         "varieties":{"
        """.TrimEnd() + Boss + """
        ":{"aos":["b.ao"],"skills":{},"stance":"stance2","slowToIdle":false,"usesAnimationLength":true,"acts":{"Melee":{"pool":[{"clip":"swing"}]},
          "Taunt":{"pool":[{"clip":"wave"}]},"Idle":{"pool":[{"clip":"rest"}]},"ChangeToStance1":{"pool":[{"clip":"rise"}]}}
        """.TrimEnd() + acts + "}}}");

    [Fact]
    public void A_stance_plays_its_own_clips_and_the_others_as_before()
    {
        var clips = Clips();
        string bell = clips.InStance(Boss, "stance3");
        Assert.Equal((1000, 4000), (clips.KeyLengthMs(Boss, "Melee"), clips.KeyLengthMs(bell, "Melee")));
        Assert.Equal([1800], clips.KeyEventMs(bell, "Melee", "contact")!);
        Assert.Equal(1.8, clips.Swing(bell, "Melee", 0, null, (0, 1), (0, 5), 1, melee: true).Timing!.ContactSeconds, 3);
        Assert.Equal(["smash"], clips.ClipNames(bell, "Slam"));          // one it adds
        Assert.Null(clips.KeyLengthMs(bell, "Taunt"));                   // one it has not
        Assert.Equal(500, clips.KeyLengthMs(bell, "Idle"));              // one it shares
        Assert.Null(clips.KeyLengthMs(clips.InStance(Boss, "stance1"), "Idle"));
        Assert.Equal([new StrikePlace(0, -255.5f), null], clips.KeyEventPlaces(bell, "Slam", "geotrigger")!);
        Assert.Equal((Boss, bell), (Poe2AnimationClips.WithoutStance(bell), clips.InStance(Boss.ToLowerInvariant(), "stance3").Replace(Boss.ToLowerInvariant(), Boss)));
    }

    [Theory]
    [InlineData(null)]          // none yet
    [InlineData("stance2")]     // the one it is created in
    [InlineData("stance7")]     // one that plays nothing otherwise
    public void Without_another_stance_it_is_the_variety_itself(string? stance) => Assert.Equal(Boss, Clips().InStance(Boss, stance));

    [Fact]
    public void A_file_from_before_the_stances_is_read_as_before() => Assert.Equal((Boss, 1000), (Clips("").InStance(Boss, "stance3"), Clips("").KeyLengthMs(Clips("").InStance(Boss, "stance3"), "Melee")));

    static InstanceSessionPoe2 Session()
    {
        var v = new Poe2Monsters.Variety(Boss, 1, MonsterObjectPoe2.BaseComponents);
        return new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [new Poe2Monster(Boss, 1, 5, new MonsterObjectPoe2(215, 200, 1000, v.Components), v)]) { AnimationClips = Clips() };
    }

    [Fact]
    public void A_monster_s_times_follow_its_changes()
    {
        var s = Session();
        int? Length(string key) => s.AnimationClips.KeyLengthMs(s.Stanced(0, key), key);
        Assert.Equal((null, 1000, 3000), (s.StanceOf(0), Length("Melee"), Length("ChangeToStance1")));
        s.NoteStance(0, "ChangeToStance1");
        Assert.Equal(3000, Length("ChangeToStance1"));       // the clip of the change that runs is of the stance it leaves
        s.NoteStance(0, "change_to_stance3");
        s.NoteStance(0, "melee");                            // no change
        Assert.Equal(("stance3", 4000, 1200), (s.StanceOf(0), Length("Melee"), Length("ChangeToStance1")));
        s.NoteStance(0, "ChangeToStance1Immediate");
        Assert.Equal((1000, 1200), (Length("Melee"), Length("ChangeToStance1")));
    }

    [Fact]
    public void Switched_off_the_times_stay_those_of_the_creation()
    {
        bool before = InstanceSessionPoe2.StanceClips;
        try
        {
            InstanceSessionPoe2.StanceClips = false;
            var s = Session();
            s.NoteStance(0, "ChangeToStance3");
            Assert.Equal(Boss, s.Stanced(0, "Melee"));
        }
        finally { InstanceSessionPoe2.StanceClips = before; }
    }

    [Fact]
    public void The_Crowbell_with_his_bell_plays_the_bell_s_clips()
    {
        if (!File.Exists(PresetWorldPoe2.Table("animation-clips.json"))) return;
        const string crow = "Metadata/Monsters/CrowBell/CrowBellBoss_";
        var clips = Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json"));
        if (clips.VarietyOf(crow)?.StanceActs is null) return;       // an older file
        string bell = clips.InStance(crow, "stance3");
        Assert.Equal((2500, 4000), (clips.KeyLengthMs(crow, "Flurry"), clips.KeyLengthMs(bell, "Flurry")));
        Assert.Equal([1804], clips.KeyEventMs(bell, "Flurry", "geotrigger")!);
        Assert.Equal([827], clips.KeyEventMs(bell, "OffMelee", "contact")!);
        Assert.Equal([900], clips.KeyEventMs(bell, "GroundSlam", "geotrigger")!);
        Assert.InRange(Assert.Single(clips.KeyEventPlaces(bell, "GroundSlam", "geotrigger")!)!.Value.Y, -256, -255);
    }

    /// <summary>A monster created in a stance is sent with no weapon state (-1). With 0 the client drops every attack it is told, without a word
    /// (seen in the 1.0.1 client, 2026-12-28).</summary>
    [Fact]
    public void A_creation_stance_comes_with_no_weapon_state()
    {
        var plain = new MonsterObjectPoe2(200, 200, 33, MonsterObjectPoe2.BaseComponents);
        byte[] without = plain.Blob(), with = (plain with { Stance = 2 }).Blob();
        int flags = Enumerable.Range(0, without.Length).First(k => with[k] != without[k]);
        // The flags' bit 4; 13 bytes on, the stance, -1 and the state's two timers. Nothing else differs.
        Assert.Equal((0, 4), (without[flags], with[flags]));
        Assert.Equal(new byte[] { 2, 0xff, 0, 0, 0, 0, 0, 0, 0, 0 }, with[(flags + 14)..(flags + 24)]);
        Assert.Equal(without[(flags + 1)..], with[(flags + 1)..(flags + 14)].Concat(with[(flags + 24)..]).ToArray());
    }
}
