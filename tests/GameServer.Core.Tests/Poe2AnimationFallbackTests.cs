using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// The ACT keys a variety lacks (PORTING-POE2.md, "Animation keys the ACT lacks"): the client's ACT lookup 0x141e63680
/// plays the asked row's Animation.dat fallback (+0xa) instead, recursively, and nothing when the chain ends;
/// Poe2AnimationClips.PlayedKey mirrors it. Clips excerpted from data/poe2/animation-clips.json (Steam build 26744644,
/// scripts/re/poe2/animation_clips.py).
/// </summary>
public class Poe2AnimationFallbackTests
{
    // MeleeUrchin1 asks MeleeCombo (GrantedEffects 1204's Animation; its ACT has only Melee); MonkeyChiefJungle's Melee is a
    // statement `then` chain of three clips with their own contacts; GraveSkeletonCasterFire's ACT has SpellProjectileFire.
    const string Json = """
    {"build":"26744644",
     "animations":{"Melee":[1,false],"MeleeCombo":[749,false],"SpellProjectile":[31,false],"SpellAreaOfEffect":[33,false],
       "SpellProjectileFire":[35,false],"SpellAreaOfEffectFire":[43,false],"Frenzy":[79,false],"OffFrenzy":[80,false],"Throw":[56,false]},
     "fallbacks":{"MeleeCombo":"Melee","MeleeFire":"Melee","OffFrenzy":"Frenzy","SpellProjectile":"SpellAreaOfEffect",
       "SpellProjectileFire":"SpellProjectile","SpellAreaOfEffectFire":"SpellProjectileFire","OffMelee":"Melee"},
     "rigs":{
      "Metadata/Monsters/Urchins/UrchinSlingOveralls.ao":{"amd":"x","clips":{
        "melee_attack_01":{"length":1166,"events":{"contact":[400]}},
        "spellcast_01":{"length":1500,"events":{"contact":[700]}}}},
      "Metadata/Monsters/BloodChieftain/Jungle/JungleChieftain.ao":{"amd":"x","clips":{
        "attack_01":{"length":1333,"events":{"contact":[665]}},
        "attack_02":{"length":1266,"events":{"contact":[629]}},
        "attack_03":{"length":1233,"events":{"contact":[701]}},
        "taunt_01":{"length":1166},
        "throw_monkey_01":{"length":1866,"events":{"contact":[533]}}}},
      "Metadata/Monsters/Frog/Frog.ao":{"amd":"x","clips":{
        "attack1":{"length":1000,"events":{"contact":[500]}},
        "attack2":{"length":1000,"events":{"contact":[500]}}}}},
     "varieties":{
      "Metadata/Monsters/Urchins/MeleeUrchin1":{"aos":["Metadata/Monsters/Urchins/UrchinSlingOveralls.ao"],"slowToIdle":false,
        "usesAnimationLength":true,"skills":{"1204":"MeleeCombo"},
        "acts":{"Melee":{"pool":[{"clip":"melee_attack_01"}]},"SpellAreaOfEffect":{"pool":[{"clip":"spellcast_01"}]}}},
      "Metadata/Monsters/BloodChieftain/MonkeyChiefJungle":{"aos":["Metadata/Monsters/BloodChieftain/Jungle/JungleChieftain.ao"],
        "slowToIdle":false,"usesAnimationLength":true,"skills":{"1195":"Melee","5892":"Throw"},
        "acts":{"Melee":{"pool":[{"clip":"attack_01"}],"then":[[{"clip":"attack_02"}],[{"clip":"attack_03"}]]},
          "Frenzy":{"pool":[{"clip":"taunt_01"}]},"Throw":{"pool":[{"clip":"throw_monkey_01"}]}}},
      "Metadata/Monsters/Frog/Frog1":{"aos":["Metadata/Monsters/Frog/Frog.ao"],"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack1"}],"then":[[{"clip":"attack2"}]]}}}}}
    """;

    static readonly Poe2AnimationClips Clips = Poe2AnimationClips.Parse(Json);
    const string Urchin = "Metadata/Monsters/Urchins/MeleeUrchin1", Chief = "Metadata/Monsters/BloodChieftain/MonkeyChiefJungle",
        Frog = "Metadata/Monsters/Frog/Frog1";

    static (Poe2AnimationClips.SwingTiming? Timing, string? Gap) Swing(string variety, string key, bool melee = true) =>
        Clips.Swing(variety, key, 0x8001, null, (0, 6), (0, 6), 1, melee);

    [Fact]
    public void A_key_the_act_lacks_plays_its_animation_dat_fallback()
    {
        if (!Poe2AnimationClips.FallbacksEnabled) return;
        // Live (poe2-hit-timing.js on PlayAnimation 0x141e66040): MeleeUrchin1's MeleeCombo played row 1, Melee.
        Assert.Equal("Melee", Clips.PlayedKey(Urchin, "MeleeCombo"));
        var (t, gap) = Swing(Urchin, "MeleeCombo");
        Assert.True(t is not null, gap);
        Assert.Equal(("melee_attack_01", 0.4, 1.166), (t!.Clip, t.ContactSeconds, t.DurationSeconds));
        Assert.Equal(1.166, Clips.ActionSeconds(Urchin, "MeleeCombo", 0x8001, null, 1)!.Value, 6);
    }

    [Fact]
    public void The_fallback_chain_is_followed_until_the_act_has_a_key()
    {
        if (!Poe2AnimationClips.FallbacksEnabled) return;
        // SpellAreaOfEffectFire -> SpellProjectileFire -> SpellProjectile -> SpellAreaOfEffect (Animation.dat +0xa).
        Assert.Equal("SpellAreaOfEffect", Clips.PlayedKey(Urchin, "SpellAreaOfEffectFire"));
        var (t, gap) = Swing(Urchin, "SpellAreaOfEffectFire", melee: false);
        Assert.True(t is not null, gap);
        Assert.Equal(0.7, t!.ContactSeconds, 6);
        // A key the ACT has is played as is.
        Assert.Equal("Melee", Clips.PlayedKey(Urchin, "Melee"));
        Assert.Equal("Frenzy", Clips.PlayedKey(Chief, "OffFrenzy"));
    }

    [Fact]
    public void A_chain_that_ends_without_a_key_of_the_act_plays_nothing()
    {
        // OffMelee -> Melee, which the Frog has; but Frenzy has no fallback and the urchin's ACT lacks it.
        Assert.Null(Clips.PlayedKey(Urchin, "Frenzy"));
        var (t, gap) = Swing(Urchin, "Frenzy", melee: false);
        Assert.Null(t);
        Assert.Contains("no ACT key Frenzy", gap);
        Assert.Null(Clips.PlayedKey("Metadata/Monsters/Unknown", "Melee"));
    }

    [Fact]
    public void An_older_file_without_fallbacks_keeps_the_gap()
    {
        var old = Poe2AnimationClips.Parse(Json.Replace("\"fallbacks\"", "\"unused\""));
        Assert.Null(old.PlayedKey(Urchin, "MeleeCombo"));
        Assert.Contains("no ACT key MeleeCombo", old.Swing(Urchin, "MeleeCombo", 0x8001, null, (0, 6), (0, 6), 1, true).Gap);
    }

    [Fact]
    public void A_then_chain_is_timed_only_when_its_parts_agree()
    {
        if (Poe2AnimationClips.ThenFirstPart || !Poe2AnimationClips.ThenPartsMustAgree) return;
        // The Jungle Chieftain's three parts hit at 665, 629 and 701 ms: which one a swing plays is not known.
        var (t, gap) = Swing(Chief, "Melee");
        Assert.Null(t);
        Assert.Contains("'then' chain", gap);
        Assert.Null(Clips.ActionSeconds(Chief, "Melee", 0x8001, null, 1));
        // Frog.act's `Melee = "attack1"; then "attack2";` with both parts alike is timed.
        var (frog, frogGap) = Swing(Frog, "Melee");
        Assert.True(frog is not null, frogGap);
        Assert.Equal((0.5, 1.0), (frog!.ContactSeconds, frog.DurationSeconds));
        Assert.Equal(1.0, Clips.ActionSeconds(Frog, "Melee", 0x8001, null, 1)!.Value, 6);
    }

    [Fact]
    public void A_then_chain_is_timed_by_its_first_part()
    {
        if (!Poe2AnimationClips.ThenFirstPart) return;
        // The key itself is the head of the chain: the Jungle Chieftain's first part, which hits at 665 ms.
        var (t, gap) = Swing(Chief, "Melee");
        Assert.True(t is not null, gap);
        Assert.Equal(0.665, t!.ContactSeconds, 6);
        Assert.NotNull(Clips.ActionSeconds(Chief, "Melee", 0x8001, null, 1));
    }

    [Fact]
    public void A_later_part_of_a_then_chain_is_a_key_of_its_own()
    {
        if (!Poe2AnimationClips.ThenFirstPart || !Poe2AnimationClips.ThenNextPart) return;
        Assert.Equal(3, Clips.ChainParts(Chief, "Melee"));
        Assert.Equal((1, 1, 1), (Clips.ChainParts(Chief, "Throw"), Clips.ChainParts(Urchin, "MeleeCombo"), Clips.ChainParts("Metadata/Monsters/Unknown", "Melee")));
        foreach (var (part, clip, contact, length) in new[] { (0, "attack_01", 0.665, 1.333), (1, "attack_02", 0.629, 1.266), (2, "attack_03", 0.701, 1.233) })
        {
            string key = Clips.ChainKey(Chief, "Melee", part);
            var (t, gap) = Swing(Chief, key);
            Assert.True(t is not null, gap);
            Assert.Equal((clip, contact, length), (t!.Clip, Math.Round(t.ContactSeconds, 6), Math.Round(t.DurationSeconds, 6)));
            Assert.Equal(length, Clips.ActionSeconds(Chief, key, 0x8001, null, 1)!.Value, 6);
            Assert.Equal((int)Math.Round(length * 1000), Clips.KeyLengthMs(Chief, key));
        }
        Assert.Equal("Melee", Clips.ChainKey(Chief, "Melee", 3));
        Assert.Equal("Throw", Clips.ChainKey(Chief, "Throw", 1));
    }

    [Fact]
    public void A_ranged_effect_without_an_animation_plays_its_class_default()
    {
        // animation_clips.py writes MonsterProjectileWeapon's default (vtable +0x720 0x141bfae90: Throw) for
        // TriggeredMonkeyBomb (5892), which names no Animation.
        Assert.Equal("Throw", Clips.KeyOf(Chief, 5892));
        var (t, gap) = Swing(Chief, "Throw", melee: false);
        Assert.True(t is not null, gap);
        Assert.Equal(0.533, t!.ContactSeconds, 6);
    }

    [Fact]
    public void One_missing_key_plays_each_actors_own_fallback_in_any_order()
    {
        if (!Poe2AnimationClips.FallbacksEnabled || !Poe2AnimationClips.ThenFirstPart) return;
        (string, double, double) Alone(string actor)
        {
            var t = Poe2AnimationClips.Parse(Json).Swing(actor, "MeleeCombo", 0x8001, null, (0, 6), (0, 6), 1, true).Timing!;
            return (t.Clip, t.ContactSeconds, t.DurationSeconds);
        }
        string[] actors = [Urchin, Chief, Frog];
        var alone = actors.ToDictionary(a => a, Alone);
        Assert.Equal(3, alone.Values.Distinct().Count());
        var shared = Poe2AnimationClips.Parse(Json);
        foreach (string actor in new[] { Urchin, Chief, Urchin, Frog, Chief, Chief, Urchin, Frog })
        {
            var (t, gap) = shared.Swing(actor, "MeleeCombo", 0x8001, null, (0, 6), (0, 6), 1, true);
            Assert.True(t is not null, gap);
            Assert.Equal(alone[actor], (t!.Clip, t.ContactSeconds, t.DurationSeconds));
        }
    }

    [Fact]
    public void A_silent_part_of_a_chain_has_no_contact_and_takes_none_from_the_others()
    {
        if (!Poe2AnimationClips.ThenFirstPart || !Poe2AnimationClips.ThenNextPart) return;
        double?[] Contacts(params string[] silent)
        {
            string json = Json;
            foreach (string part in silent) json = System.Text.RegularExpressions.Regex.Replace(json, "(\"" + part + "\":\\{\"length\":\\d+),\"events\":\\{[^}]*\\}", "$1");
            var clips = Poe2AnimationClips.Parse(json);
            return [.. Enumerable.Range(0, 3).Select(n =>
            {
                var (t, gap) = clips.Swing(Chief, clips.ChainKey(Chief, "Melee", n), 0x8001, null, (0, 6), (0, 6), 1, true);
                Assert.Equal(t is null, gap is not null);
                if (t is null) Assert.Contains("has no contact event", gap);
                else Assert.Equal("contact", t.Source);
                return t?.ContactSeconds;
            })];
        }
        Assert.Equal([0.665, 0.629, 0.701], Contacts());
        Assert.Equal([null, 0.629, 0.701], Contacts("attack_01"));     // the windup is silent, the strike after it keeps its own time
        Assert.Equal([0.665, null, 0.701], Contacts("attack_02"));
        Assert.Equal([null, null, 0.701], Contacts("attack_01", "attack_02"));
    }
}
