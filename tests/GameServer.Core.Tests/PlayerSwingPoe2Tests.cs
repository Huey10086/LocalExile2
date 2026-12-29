using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a player's melee swing covers, when a basic attack lands, and how a bow attack slows the walk, on
/// excerpts of the 1.0 data (build 27491293: player-clips.json, gems.json and item-types.json; the numbers are those
/// files').</summary>
public sealed class PlayerSwingPoe2Tests
{
    const uint Strike = Poe2StartingSkills.WeaponAttackId;
    const string Sword = "Metadata/Characters/Timelines/base_sword/base_sword.atl|attack_sword_unarmed_0";
    const string BowClip = "Metadata/Characters/Timelines/base_bow/attack.atl|attack_bow_03_additive";

    // The Wooden Club's stance, with the bands its 690 ms ask for, and the Crude Bow's for 833 ms.
    static readonly Poe2PlayerClips Clips = Poe2PlayerClips.Parse($$"""
    {
      "animations": {"Melee": [1, false], "MeleeAdditive": [489, true]},
      "effects": {"Melee1HMacePlayer": "Melee", "MeleeBowPlayer": "MeleeAdditive"},
      "stances": [["Claw",false,null],["Dagger",false,null],["Wand",false,null],["OneHandSword",false,null],["Bow",false,null]],
      "classes": {"Metadata/Characters/Str/StrFourb": "Str.act", "Metadata/Characters/Dex/DexFour": "Dex.act"},
      "characters": {"Str.act": {"OneHandSword": {"Melee": 0} }, "Dex.act": {"Bow": {"MeleeAdditive": 1} } },
      "chains": [
        [[{"clip": "{{Sword}}2a", "max_duration": 0.75, "min_duration": 0.6}], [{"clip": "{{Sword}}2b", "max_duration": 0.75, "min_duration": 0.6}]],
        [[{"clip": "{{BowClip}}", "max_duration": 1.1, "min_duration": 0.8}]]
      ],
      "clips": {
        "{{Sword}}2a": {"length": 750, "contact": [390], "lock": [[165, 541]], "patterns": [{"shape": "Cone", "direction": "Left", "rotation": 0.0,
          "angle": 1.9198600053787231, "length": 119.56500244140625, "width": 0.0, "xScale": 1.0, "offset": [0.0, 0.0], "localOffset": [0.0, 0.0], "keys": [[0.4645, 0.0], [0.5826, 1.0]]}]},
        "{{Sword}}2b": {"length": 750, "contact": [349], "lock": [[165, 541]], "patterns": [{"shape": "Cone", "direction": "Right", "rotation": 0.0,
          "angle": 1.9198600053787231, "length": 119.56500244140625, "width": 0.0, "xScale": 1.0, "offset": [0.0, 0.0], "localOffset": [0.0, 0.0], "keys": [[0.4448, 0.0], [0.4881, 1.0]]}]},
        "{{BowClip}}": {"length": 1000, "contact": [250], "lock": [[151, 613]]}
      }
    }
    """);

    static readonly Poe2Items.ItemType Club = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1",
        2062, "Wooden Club", 1886603766, 2, 3, 1, 52869, ["Base", "Mods", "Weapon", "Sockets"],
        ItemClass: 12, Stance: 3, Weapon: new(6, 10, 690, 13, 500), Attack: new(440, 400), Wieldable: 5, ClassName: "One Hand Mace");

    static readonly Poe2Items.ItemType Bow = new("Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1",
        2216, "Crude Bow", 111853806, 2, 4, 1, 46436, ["Base", "Mods", "Weapon", "Sockets"],
        ItemClass: 13, Stance: 4, Weapon: new(6, 9, 833, 120, 500), Attack: new(800, 760, Projectile: true),
        Wieldable: Poe2Items.BowWieldable, ClassName: "Bow");

    static Poe2Gems.Gem Basic(string id, int weapon, uint effects, uint sets, string[] types, Dictionary<string, int> stats, params string[] flags) => new("Metadata/Items/Gem/" + id,
        (int)effects, id, effects, 0, 0, 4, Poe2Gems.SkillKind, 1, 0, 0, 0,
        new(1, id, effects, id, id, Types: types, Sets: [new(id, flags, stats)]), [new(1, effects, [sets], new(0, 0, [weapon == Poe2Items.BowWieldable ? new(0, 0, 1, Flags: Poe2Gems.HitFlags.Projectile) : new(0, 0)]))], SkillTypes: types, Weapons: [weapon]);

    static readonly Poe2Gems Table = new([
        Basic("Melee1HMacePlayer", 5, 440, 400, ["Attack", "Hit", "Strike", "Melee", "Area", "AttackInPlace"], new() { ["melee_conditional_step_distance"] = 10 }),
        Basic("MeleeBowPlayer", Poe2Items.BowWieldable, 800, 760, ["Attack", "Hit", "RangedAttack", "Projectile", "UsableWhileMoving", "Bow"], new()
        {
            ["movement_speed_+%_final_while_performing_action"] = -70,
            ["movement_speed_acceleration_+%_per_second_while_performing_action"] = 160,
            ["movement_speed_while_performing_action_locked_duration_%"] = 50,
        }, "can_perform_skill_while_moving")], []);

    static InstanceSessionPoe2 InWorld(CharacterClass who, Poe2Items.ItemType weapon, params (int X, int Y)[] monsters) =>
        InWorld(true, who, weapon, monsters);

    static InstanceSessionPoe2 InWorld(bool records, CharacterClass who, Poe2Items.ItemType weapon, params (int X, int Y)[] monsters)
    {
        var row = Poe2Classes.Of(who);
        return InWorld(row, weapon, Poe2StartingSkills.For(row, weapon, gems: records ? Table : null), monsters);
    }

    static InstanceSessionPoe2 InWorld(Poe2Classes.Row row, Poe2Items.ItemType weapon, IReadOnlyList<GrantedSkillPoe2> skills, params (int X, int Y)[] monsters)
    {
        var player = new PlayerObjectPoe2(200, 200, 100, Mana: 48, ClassRow: row.Index, Skills: skills);
        var session = new InstanceSessionPoe2(player, weapon: weapon, random: new Random(1), gemTable: Table,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [weapon.Id] = weapon },
            monsters: [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(m.X, m.Y, 1000, MonsterObjectPoe2.BaseComponents)))]) { CombatRules = false, PlayerClips = Clips };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static byte[] UseAt(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    static readonly byte[] Release = Convert.FromHexString("01AC00");
    static readonly byte[] East = Convert.FromHexString("00630080B400000000");

    [Theory]
    [InlineData(203, 200, 2, 1)]    // the live case: 2.8 cells away, the cursor a cell beside it (bot lab, 2026-12-24)
    [InlineData(202, 202, 3, 0)]    // 45 degrees off the aim, within half of the cone's 110
    [InlineData(208, 200, 3, 0)]    // beyond the cursor, within the club's 13 + 2 cells
    public void A_strike_without_a_target_hits_what_its_swing_covers(int x, int y, int aimX, int aimY)
    {
        var session = InWorld(CharacterClass.Warrior, Club, (x, y));
        session.Handle(UseAt(Strike, aimX, aimY), 0);
        session.Handle(Release, 0.05);
        session.Tick(0.7);
        Assert.InRange(session.MonsterLife(0), 990, 994);
    }

    [Fact]
    public void A_strike_gem_without_a_target_hits_what_its_swing_covers()
    {
        var row = Poe2Classes.Of(CharacterClass.Warrior);
        int[] gems = [Poe2Gems.Encode(440, 1, 0)];
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.MainHandStats(row, Club), Poe2StartingSkills.WeaponSetOneSource);
        var player = new PlayerObjectPoe2(200, 200, 100, Mana: 48, ClassRow: row.Index,
            Skills: [.. Poe2StartingSkills.For(row, Club), .. InstanceGemsPoe2.Skills(Table, gems, hand)]);
        var session = new InstanceSessionPoe2(player, weapon: Club, random: new Random(1), gems: gems, gemTable: Table,
            itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Club.Id] = Club },
            monsters: [.. new[] { 206, 194 }.Select(x => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(x, 202, 1000, MonsterObjectPoe2.BaseComponents)))]) { CombatRules = false, PlayerClips = Clips };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Handle(UseAt(InstanceGemsPoe2.FirstGemSkillId, 3, 0), 0);
        session.Handle(Release, 0.05);
        session.Tick(0.7);
        Assert.InRange(session.MonsterLife(0), 990, 994);
        Assert.Equal(1000, session.MonsterLife(1));
    }

    [Theory]
    [InlineData(197, 200)]          // behind
    [InlineData(200, 204)]          // at a right angle to the aim
    [InlineData(218, 200)]          // out of reach
    public void A_strike_without_a_target_misses_what_its_swing_leaves_out(int x, int y)
    {
        var session = InWorld(CharacterClass.Warrior, Club, (x, y));
        session.Handle(UseAt(Strike, 3, 0), 0);
        session.Handle(Release, 0.05);
        session.Tick(0.7);
        Assert.Equal(1000, session.MonsterLife(0));
    }

    // The step is what the record of the hands' attack tells the client (Poe2StartingSkills.WeaponActionStats), Default Attack's (0x102) too: with
    // the data's 10 cells in the server alone the target died some 200 ms before the blow (lab, 2026-12-27).
    // The client's swing driver does not ask whom the action was used on: a click on a monster strikes the others in the swing too, each once.
    [Fact]
    public void The_weapons_own_strike_on_a_monster_hits_the_others_in_its_swing_once()
    {
        // The clicked one ahead; one beside it, one behind the player, one ahead but out of the club's 15 cells.
        var session = InWorld(CharacterClass.Warrior, Club, (206, 200), (206, 203), (190, 200), (230, 200));
        session.Handle(PresetWorldPoe2.UseOn(Strike, session.MonsterId(0), 206, 200), 1);
        session.Handle(Release, 1.02);
        int[] hits = new int[4], lives = [.. Enumerable.Range(0, 4).Select(session.MonsterLife)];
        for (double t = 1.02; t < 1.65; t += 0.01)
        {
            session.Tick(t);
            for (int k = 0; k < 4; k++)
                if (session.MonsterLife(k) != lives[k]) { hits[k]++; lives[k] = session.MonsterLife(k); }
        }
        Assert.Equal([1, 1, 0, 0], hits);
    }

    [Theory]
    [InlineData(Strike, true, 207, 210)]
    [InlineData(Poe2StartingSkills.PunchId, true, 207, 210)]
    [InlineData(Strike, false, 215, 218)]      // no step: only the hands' reach, from body to body
    [InlineData(Poe2StartingSkills.PunchId, false, 215, 218)]
    public void A_hand_s_own_attack_walks_up_as_far_as_its_record_says(uint skill, bool told, int from, int to)
    {
        var row = Poe2Classes.Of(CharacterClass.Warrior);
        var skills = Poe2StartingSkills.For(row, Club, gems: Table).Select(s => told ? s : s with { SkillStats = null }).ToArray();
        Assert.Equal(told, skills.First(s => s.Id == skill).SkillStats?.Contains((Poe2StartingSkills.StepStat, 10)) == true);
        var session = InWorld(row, Club, skills, (230, 200));
        session.Handle(UseAt(skill, 30, 0), 0);
        session.Handle(Release, 0.05);
        for (double t = 0.005; t < 0.45; t += 0.005) session.Tick(t);
        Assert.Equal(1000, session.MonsterLife(0));
        Assert.InRange(session.PlayerCellAt(0.45).X, from, to);
    }

    [Fact]
    public void The_weapons_own_attack_can_tell_the_client_its_step()
    {
        uint key = Poe2ActionStatReads100.Keys["melee_conditional_step_distance"];
        Assert.DoesNotContain(Poe2StartingSkills.WeaponAttackStats(Table, 440, false) ?? [], s => s.Key == key);
        Assert.Contains((key, 10), Poe2StartingSkills.WeaponAttackStats(Table, 440, true)!);
    }

    [Fact]
    public void A_swing_reaches_the_range_and_the_targets_size()
    {
        var (patterns, gap) = Clips.Swing(Poe2Classes.Of(CharacterClass.Warrior).ObjectType, "Melee1HMacePlayer", 3, null, 0.69);
        Assert.Null(gap);
        var cone = patterns!.Single();
        Assert.True(Poe2PlayerSwing.Covers(cone, (3, 0), (15, 0), 13, 0));
        Assert.False(Poe2PlayerSwing.Covers(cone, (3, 0), (16, 0), 13, 0));
        Assert.True(Poe2PlayerSwing.Covers(cone, (3, 0), (18, 0), 13, 3));
        Assert.True(Poe2PlayerSwing.Covers(cone, (3, 0), (10, 14), 13, 3));      // 54.5 degrees, the edge at 55
        Assert.False(Poe2PlayerSwing.Covers(cone, (3, 0), (10, 15), 13, 3));     // 56.3
        var both = cone with { Shape = "Hourglass" };
        Assert.True(Poe2PlayerSwing.Covers(both, (3, 0), (-10, 0), 13, 0));
        Assert.False(Poe2PlayerSwing.Covers(both, (3, 0), (0, 10), 13, 0));
        var spear = new Poe2AnimationClips.Pattern("Rectangle", "Forward", 0, 0, 202, 40, 1, [0, 0], [0, 0], []);
        Assert.True(Poe2PlayerSwing.Covers(spear, (3, 0), (14, 1), 13, 0));
        Assert.False(Poe2PlayerSwing.Covers(spear, (3, 0), (14, 6), 13, 0));
        Assert.Equal(202 / Poe2AnimationClock.UnitsPerCell, Poe2PlayerSwing.Range(spear with { Fixed = true }, 13));
    }

    [Fact]
    public void The_bows_own_shot_leaves_at_its_clips_contact()
    {
        // 250 ms of the 1000 ms clip played in 833 ms: 208 ms (before: two thirds of the action, 555 ms).
        var session = InWorld(CharacterClass.Ranger, Bow, (210, 200));
        session.Handle(UseAt(Strike, 20, 0), 0);
        session.Handle(Release, 0.02);
        session.Tick(0.2);
        Assert.Equal(1000, session.MonsterLife(0));
        // It flies from the first beat after that on, and meets on the next (InstanceSessionPoe2.ArrowsOnBeats, from the official server's recording).
        session.Tick(0.2 + InstanceSessionPoe2.FrameMs / 1000.0);
        Assert.Equal(1000, session.MonsterLife(0));
        session.Tick(0.2 + 2 * InstanceSessionPoe2.FrameMs / 1000.0);
        Assert.InRange(session.MonsterLife(0), 991, 994);
    }

    [Fact]
    public void A_bow_shot_slows_the_walk_as_the_client_does()
    {
        var session = InWorld(CharacterClass.Ranger, Bow);
        session.Handle(East, 0);
        session.Handle(UseAt(Strike, 20, 0), 0);
        session.Handle(Release, 0.02);
        // From 1 by 1.6 a second, 0.3 from the contact at 208.25 ms to half of the 833 ms, then back by 1.6 a second.
        double at = 0.20825, slow = at * (1 - 1.6 * at / 2), held = (0.4165 - at) * 0.3;
        Assert.Equal(200 + (int)(37 * slow), session.Walk.Cell(at).X);
        Assert.Equal(200 + (int)(37 * (slow + held)), session.Walk.Cell(0.4165).X);
        double back = 0.7 / 1.6 * 0.65;
        Assert.Equal(200 + (int)(37 * (slow + held + back + 1 - 0.4165 - 0.7 / 1.6)), session.Walk.Cell(1).X);
    }

    [Fact]
    public void The_skill_records_carry_what_the_client_slows_the_walk_by()
    {
        // Stats rows + 1 (build 27491293), as 0x141c10820, 0x141c21c50, 0x141c21d20 and 0x142214974 read them.
        (uint, int)[] pace = [(0x4616u, 1), (0x460fu, -70), (0x4651u, 160), (0x4d0du, 50)];
        var own = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Ranger), Bow, gems: Table).Single(s => s.Id == Strike);
        Assert.Equal(pace, own.RecordStats!.Where(s => pace.Any(p => p.Item1 == s.Key)));
        var gem = InstanceGemsPoe2.Skill(Table.Gems.Single(g => g.Name == "MeleeBowPlayer"), 1, 0)!;
        Assert.Equal(pace, gem.RecordStats!.Where(s => pace.Any(p => p.Item1 == s.Key)));
    }

    [Fact]
    public void A_record_without_the_stats_does_not_slow_the_walk()
    {
        var session = InWorld(false, CharacterClass.Ranger, Bow);
        session.Handle(East, 0);
        session.Handle(UseAt(Strike, 20, 0), 0);
        session.Handle(Release, 0.02);
        Assert.Equal(200 + (int)(37 * 0.4165), session.Walk.Cell(0.4165).X);
    }

    [Fact]
    public void The_pace_goes_down_stays_and_comes_back()
    {
        var pace = Poe2ActionPace.Action(null, 1, 1.8, 2, -70, 160, 90);
        Assert.Equal(1, pace.At(0.5));
        Assert.Equal(0.84, pace.At(1.1), 6);
        Assert.Equal(0.3, pace.At(1.5), 6);
        Assert.Equal(0.3, pace.At(1.9), 6);
        Assert.Equal(0.46, pace.At(2), 6);
        Assert.Equal(1, pace.At(3), 6);
        Assert.Equal(0.092, pace.Seconds(1, 1.1), 6);
        Assert.Equal(pace.Seconds(0, 3), pace.Seconds(0, 1.7) + pace.Seconds(1.7, 3), 6);
        // A shot on its heels starts from the share reached; an action cut short lets it go at once.
        var next = Poe2ActionPace.Action(pace, 2, 2.8, 3, -70, 160, 90);
        Assert.Equal(pace.Seconds(0, 2), next.Seconds(0, 2), 6);
        Assert.Equal(0.3, next.At(2.1), 6);
        Assert.Equal(0.46, pace.EndedAt(1.6, 160).At(1.7), 6);
    }
}
