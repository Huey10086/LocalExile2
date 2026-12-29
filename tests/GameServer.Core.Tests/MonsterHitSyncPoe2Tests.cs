using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A monster's melee hit on the player timed by the clip the client plays (InstanceSessionPoe2.AnimationClock.cs):
/// the plain melee of an attack effect without an Animation plays the Melee key, and a swing timed by its clip's contact
/// event sends its hit queued (0x1cd kind bit 0 clear, the swing's sequence) two server frames before that contact.</summary>
[Collection(SharedState.Name)]
public class MonsterHitSyncPoe2Tests : SharedState
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Prowler = 0x1001;

    // Excerpt of data/poe2/animation-clips.json (build 26744644): the Werewolf Prowler's Melee pool (attack_01 contact 697,
    // attack_02 contact 758) and its skills map, which names its OffMelee and Frenzy but not its plain melee (GrantedEffects
    // 1195 has no Animation).
    static readonly Poe2AnimationClips Clips = Poe2AnimationClips.Parse("""
    {"build":"26744644","animations":{"Melee":[1,false]},
     "rigs":{"Metadata/Monsters/Werewolves/WerewolfProwler.ao":{"amd":"x","clips":{
        "attack_01":{"length":1500,"events":{"contact":[697]},"trail":[631,729]},
        "attack_02":{"length":1500,"events":{"contact":[758]},"trail":[728,818]}}}},
     "varieties":{"Metadata/Monsters/Werewolves/WerewolfProwler1":{"aos":["Metadata/Monsters/Werewolves/WerewolfProwler.ao"],
        "skills":{"7055":"Frenzy","1196":"OffMelee"},"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"},{"clip":"attack_02"}]}}}}}
    """);

    // The player at (200, 200), the prowler at (204, 200), already in reach; its melee is GrantedEffects 1195. Its
    // contactMs (the averaged one the server used before) is 727.
    static InstanceSessionPoe2 InWorld(Poe2MonsterRarity.Rolled? rolled = null)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Werewolves/WerewolfProwler1", 600,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1500, MaximumAttackDistance: 12, MovementSpeed: 7, MaxAgroRange: 40,
            AttackEffect: 1195, ContactMs: 727);
        var attack = new Poe2Monsters.Attack(10, 10, 1500, 12, 21391, 26777) with { ContactMs = 727 };
        var monster = new Poe2Monster(variety.Id, 600, 4, new MonsterObjectPoe2(204, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [rolled is null ? monster : Poe2MonsterRarity.With(monster, rolled, visuals: false)], random: new Random(1))
        {
            AnimationClips = Clips,
        };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // The contact the client plays for the prowler's n-th swing: its Melee entry chosen by the swing's own sequence.
    static double ContactOf(int n) =>
        Clips.Swing("Metadata/Monsters/Werewolves/WerewolfProwler1", "Melee", InstanceSessionPoe2.ActionSequence(n), null,
            (-4, 0), (-4, 0), 1.5, melee: true).Timing!.ContactSeconds;

    static bool IsHit(byte[] m) => m[0] == 0x01 && m[1] == 0xcd;
    static bool IsLife(byte[] m) => m[0] == 0x01 && m[1] == 0xcf;

    [Fact]
    public void The_plain_melee_without_an_animation_is_timed_by_the_melee_clip_not_the_averaged_contact()
    {
        bool sync = InstanceSessionPoe2.MonsterHitSync;
        InstanceSessionPoe2.MonsterHitSync = false;
        try
        {
            var session = InWorld();
            session.Tick(0);                                     // the swing starts
            double contact = ContactOf(1);
            Assert.Contains(contact, new[] { 0.697, 0.758 });
            Assert.DoesNotContain(session.Tick(contact - 0.001), IsLife);
            Assert.Contains(session.Tick(contact), IsLife);      // at the clip's contact, not at 0.727
        }
        finally { InstanceSessionPoe2.MonsterHitSync = sync; }
    }

    /// <summary>A quick monster's clip is played faster by the client, once it is told the speed: contact and next swing.</summary>
    [Fact]
    public void A_monster_with_attack_speed_swings_its_clip_that_much_faster()
    {
        var quick = new Poe2MonsterRarity.Mod("MonsterIncreasedSpeed1", 1, "", true, 1, ["MonsterSpeed"],
            [("attack_and_cast_speed_+%", 30, 30)], [("default", 1)], false);
        var table = new Poe2MonsterRarity.Table(new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>> { [MonsterRarity.Magic] = [] },
            [quick], [], [], new Dictionary<string, IReadOnlyList<string>>());
        var rolled = Poe2MonsterRarity.Create(table, MonsterRarity.Magic, [new ItemMod(ModSection.Explicit, 1, [30])], []);
        Assert.Contains((Poe2AttackTime.MainHandAttackSpeedStat, 30), Poe2MonsterRarity.ClientStats(rolled, visuals: false));
        bool sync = InstanceSessionPoe2.MonsterHitSync;
        InstanceSessionPoe2.MonsterHitSync = false;
        try
        {
            var session = InWorld(rolled);
            session.Tick(0);
            double contact = ContactOf(1) / 1.3;
            Assert.DoesNotContain(session.Tick(contact - 0.001), IsLife);
            Assert.Contains(session.Tick(contact + 1e-6), IsLife);
            Assert.DoesNotContain(session.Tick(1.5 / 1.3 - 0.001), IsAction);
            Assert.Contains(session.Tick(1.5 / 1.3 + 0.001), IsAction);
        }
        finally { InstanceSessionPoe2.MonsterHitSync = sync; }
    }

    static bool IsAction(byte[] m) => m[0] == 0x01 && m[1] == 0xc8;

    [Fact]
    public void A_contact_timed_hit_goes_queued_two_frames_before_the_contact()
    {
        if (!Poe2AnimationClips.Enabled || !InstanceSessionPoe2.ActionSequences || !InstanceSessionPoe2.MonsterHitSync) return;
        var session = InWorld();
        session.Tick(0);
        double contact = ContactOf(1), lead = InstanceSessionPoe2.QueuedHitLeadSeconds;
        Assert.Equal(2 * InstanceSessionPoe2.FrameMs / 1000.0, lead);

        Assert.Empty(session.Tick(contact - lead - 0.001));
        var sent = session.Tick(contact - lead);

        // The action hit names the swing's own sequence with bit 0 clear (kind 0x10): the client holds it for its contact.
        var hit = sent.Single(IsHit);
        Assert.Equal(InstanceSkillsPoe2.ActionHit(Prowler, InstanceSessionPoe2.DefaultPlayerId, InstanceSkillsPoe2.MeleeHitFlags,
            InstanceSkillsPoe2.HitAngle(-4, 0), InstanceSessionPoe2.ActionSequence(1), applyNow: false), hit);
        Assert.Equal(0x10, hit[15]);
        // The damage is decided with the hit, but its life update waits for the strike (DeferredDamage): the 0x1cd
        // carries no amount and the client sets the pool when it reads the 0x1cf.
        Assert.Equal(48, session.PlayerLife);
        if (InstanceSessionPoe2.DeferredDamage)
        {
            double damageAt = contact - InstanceSessionPoe2.DeferredDamageLeadSeconds;
            Assert.DoesNotContain(sent, IsLife);
            Assert.DoesNotContain(session.Tick(damageAt - 0.001), IsLife);
            Assert.Contains(session.Tick(damageAt), m => IsLife(m) && m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 48)));
        }
        else Assert.Contains(sent, IsLife);
    }

    [Fact]
    public void The_queued_kind_clears_only_the_apply_now_bit()
    {
        byte Kind(byte[] m) => m[15];
        Assert.Equal(0x11, Kind(InstanceSkillsPoe2.ActionHit(1, 2, 0x4201, 0, 0x8001)));
        Assert.Equal(0x10, Kind(InstanceSkillsPoe2.ActionHit(1, 2, 0x4201, 0, 0x8001, applyNow: false)));
        Assert.Equal(0x30, Kind(InstanceSkillsPoe2.ActionHit(1, 2, 0x4201, 0, 0x8001, InstanceSkillsPoe2.FirstDetachedClone, applyNow: false)));
        Assert.Equal(0x01, Kind(InstanceSkillsPoe2.ActionHit(1, 2, 0x4201, 0, sequence: null)));
        Assert.Throws<ArgumentException>(() => InstanceSkillsPoe2.ActionHit(1, 2, 0x4201, 0, sequence: null, applyNow: false));
    }

    // Excerpt of data/poe2/animation-clips.json (build 26744644): the Rotten Wolf's only Melee clip, attack_02, a Forward
    // Rectangle (156.069 units long, 121.387 wide) swept over 0.2402..0.3855 of its 866 ms, no contact event.
    const string Wolf = "Metadata/Monsters/Wolves/RottenWolf1_";
    static readonly Poe2AnimationClips WolfClips = Poe2AnimationClips.Parse("""
    {"build":"26744644","animations":{"Melee":[1,false]},
     "rigs":{"Metadata/Monsters/Wolves/WolfZombie.ao":{"amd":"x","clips":{
        "attack_02":{"length":866,"patterns":[{"shape":"Rectangle","direction":"Forward","rotation":0.0,"angle":0.0,
          "length":156.06900024414062,"width":121.38700103759766,"xScale":1.0,"offset":[0.0,0.0],"localOffset":[0.0,0.0],
          "keys":[[0.2402230054140091,0.0],[0.3854750096797943,1.0]]}]}}}},
     "varieties":{"Metadata/Monsters/Wolves/RottenWolf1_":{"aos":["Metadata/Monsters/Wolves/WolfZombie.ao"],
        "skills":{"7048":"SpellBuffCold"},"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_02"}]}}}}}
    """);

    // The wolf (MonsterVarieties: ModelSizeMultiplier 90, ObjectSize 2, MaximumAttackDistance 9) 4 cells east of the player.
    static InstanceSessionPoe2 WolfInWorld()
    {
        var variety = new Poe2Monsters.Variety(Wolf, 384, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2250,
            MinimumAttackDistance: 6, MaximumAttackDistance: 9, MovementSpeed: 30, ObjectSize: 2, MaxAgroRange: 105,
            AttackEffect: 1195, ModelSizeMultiplier: 90);
        var attack = new Poe2Monsters.Attack(10, 10, 2250, 9, 21391, 26777);
        var monster = new Poe2Monster(variety.Id, 600, 4, new MonsterObjectPoe2(204, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1))
        {
            AnimationClips = WolfClips,
        };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // When the wolf's sweep reaches the player 4 cells west: the segment leaves the centre of the wolf's cell (+0.5 cell)
    // and the player's square (3 cells, its targeting size, round its cell) starts 1 cell west of the wolf's, so the tip
    // touches it after 1.5 cells of R = 156.069 / 10.87 × 0.9 (the actor scale; more than its size 2 + 3).
    static double WolfSweepSeconds()
    {
        double range = 156.06900024414062 / Poe2AnimationClock.UnitsPerCell * 0.9;
        // The server times the clip in whole ms (Poe2AnimationClips.SwingOn).
        return Math.Round(866 * (0.2402230054140091 + 1.5 / range * (0.3854750096797943 - 0.2402230054140091))) / 1000;
    }

    [Fact]
    public void A_forward_rectangle_sweep_times_the_rotten_wolf()
    {
        var reach = new Poe2AnimationClock.Reach(0.9, 2, Poe2ClientReach.Player);
        var facing = Poe2AnimationClock.SwingFacing((-4, 0), 9);
        Assert.Equal((-9.0, 0.0), facing);
        var (timing, gap) = WolfClips.Swing(Wolf, "Melee", InstanceSessionPoe2.ActionSequence(1), null, facing, (-4, 0), 2.25,
            melee: true, reach);
        Assert.True(timing is not null, gap);
        Assert.Equal(("attack_02", "sweep"), (timing!.Clip, timing.Source));
        Assert.Equal(WolfSweepSeconds(), timing.ContactSeconds, 9);
        // Out of its reach (R 12.9 cells and the player's 3) the sweep never touches the player.
        Assert.Null(WolfClips.Swing(Wolf, "Melee", 0x8001, null, (-30, 0), (-17, 0), 2.25, true, reach).Timing);
    }

    [Fact]
    public void A_swept_swing_goes_queued_two_frames_before_its_sweep_and_its_damage_at_the_strike()
    {
        if (!Poe2AnimationClips.Enabled || !InstanceSessionPoe2.ActionSequences || !InstanceSessionPoe2.MonsterHitSync) return;
        var session = WolfInWorld();
        session.Tick(0);                                         // the swing starts
        double strike = WolfSweepSeconds(), lead = InstanceSessionPoe2.QueuedHitLeadSeconds;
        Assert.DoesNotContain(session.Tick(strike - lead - 0.001), IsHit);
        var sent = session.Tick(strike - lead);
        // Queued with the swing's sequence: the client plays it when its own sweep takes the player (0x141a16550 →
        // 0x14197d6b0), however late it started the swing.
        var hit = sent.Single(IsHit);
        Assert.Equal(0x10, hit[15]);
        Assert.Equal(InstanceSessionPoe2.ActionSequence(1), (ushort)(hit[16] << 8 | hit[17]));
        if (!InstanceSessionPoe2.DeferredDamage) return;
        double damageAt = strike - InstanceSessionPoe2.DeferredDamageLeadSeconds;
        Assert.DoesNotContain(sent, IsLife);
        Assert.DoesNotContain(session.Tick(damageAt - 0.001), IsLife);
        Assert.Contains(session.Tick(damageAt), IsLife);
    }

    // Excerpt of data/poe2/animation-clips.json (build 27491293): the Fungal Zombie's attack_01, a cone of 142 degrees
    // swept Left round 27 degrees off its facing.
    const string Zombie = "Metadata/Monsters/FungusZombie/FungusZombieMedium";
    static readonly Poe2AnimationClips ZombieClips = Poe2AnimationClips.Parse("""
    {"build":"27491293","animations":{"Melee":[1,false]},
     "rigs":{"z.ao":{"amd":"x","clips":{
        "attack_01":{"length":1366,"patterns":[{"shape":"Cone","direction":"Left","rotation":-0.47123900055885315,
          "angle":2.478369951248169,"length":127.16799926757812,"width":0.0,"xScale":1.0,"offset":[0.0,0.0],"localOffset":[0.0,0.0],
          "keys":[[0.513966977596283,0.0],[0.6145250201225281,1.0]]}]}}}},
     "varieties":{"Metadata/Monsters/FungusZombie/FungusZombieMedium":{"aos":["z.ao"],"skills":{},"slowToIdle":false,"usesAnimationLength":true,
        "acts":{"Melee":{"pool":[{"clip":"attack_01"}]}}}}}
    """);

    // The zombie 6 cells east of the player, its swing at it started at 0.
    static InstanceSessionPoe2 ZombieSwings()
    {
        var variety = new Poe2Monsters.Variety(Zombie, 384, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1366,
            MaximumAttackDistance: 9, MovementSpeed: 10, ObjectSize: 3, MaxAgroRange: 105, AttackEffect: 1195);
        var monster = new Poe2Monster(variety.Id, 600, 4, new MonsterObjectPoe2(206, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(10, 10, 1366, 9, 21391, 26777));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1))
        {
            AnimationClips = ZombieClips,
        };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        return session;
    }

    // When the sweep that started towards the player's first cell passes over a cell so far from the zombie; null: never.
    static double? SweepOver(int dx, int dy) =>
        ZombieClips.Swing(Zombie, "Melee", InstanceSessionPoe2.ActionSequence(1), null, Poe2AnimationClock.SwingFacing((-6, 0), 9), (dx, dy),
            1.366, melee: true, new Poe2AnimationClock.Reach(1, 3, Poe2ClientReach.Player)).Timing?.ContactSeconds;

    // The frame the swing's hit came in, at 30 frames per second up to the clip's end, or null.
    static double? HitWithin(InstanceSessionPoe2 session, double from = 0)
    {
        for (int f = (int)Math.Ceiling(from * 30); f / 30.0 < 1.36; f++)
            if (session.Tick(f / 30.0).Any(IsHit)) return f / 30.0;
        return null;
    }

    // The client's rule (1.0.1, 0x141d67d50): a swing keeps the direction it began with, whatever its clip turns the body, unless its pattern has
    // defer_damage_prediction (1) and update_target_direction (2); then it is swept by the way the body faces as the pattern begins (0.70 s here).
    // The player goes from the zombie's west to its east at 0.1 s.
    [Theory]
    [InlineData(true, 3, "[[0,600,0,0]]", true)]
    [InlineData(true, 3, "[[0,600,400,0]]", true)]      // 180 degrees in 0.45 s
    [InlineData(true, 3, "[[0,600,30,0]]", false)]      // 18 of them
    [InlineData(true, 3, null, false)]                  // the clip does not turn it
    [InlineData(true, 1, "[[0,600,0,0]]", false)]       // only when it has moved since
    [InlineData(true, 2, "[[0,600,0,0]]", false)]
    [InlineData(true, 0, "[[0,600,0,0]]", false)]
    [InlineData(false, 3, "[[0,600,0,0]]", false)]
    public void A_swing_takes_the_bodys_direction_only_where_its_pattern_says_so(bool on, int anew, string? aims, bool struck)
    {
        if (!Poe2AnimationClips.Enabled) return;
        var clips = Poe2AnimationClips.Parse("""
        {"animations":{"Melee":[1,false]},
         "rigs":{"z.ao":{"amd":"x","clips":{"attack_01":{"length":1366,AIMS"patterns":[{"shape":"Cone","direction":"Left","rotation":-0.471239,"angle":2.47837,
           "length":127.168,"width":0.0,"xScale":1.0,"offset":[0.0,0.0],"localOffset":[0.0,0.0],"keys":[[0.513967,0.0],[0.614525,1.0]],"anew":ANEW}]}}}},
         "varieties":{"Metadata/Monsters/FungusZombie/FungusZombieMedium":{"aos":["z.ao"],"skills":{},"slowToIdle":false,"usesAnimationLength":true,
            "acts":{"Melee":{"pool":[{"clip":"attack_01"}]}}}}}
        """.Replace("AIMS", aims is null ? "" : $"\"aims\":{aims},").Replace("ANEW", $"{anew}"));
        var variety = new Poe2Monsters.Variety(Zombie, 384, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1366,
            MaximumAttackDistance: 9, MovementSpeed: 10, ObjectSize: 3, MaxAgroRange: 105, AttackEffect: 1195);
        var monster = new Poe2Monster(variety.Id, 600, 4, new MonsterObjectPoe2(206, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(100, 100, 1366, 9, 21391, 26777));
        bool before = InstanceSessionPoe2.ClipFaces;
        try
        {
            InstanceSessionPoe2.ClipFaces = on;
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1)) { AnimationClips = clips };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            session.Tick(0);
            for (double t = 0.02; t < 0.1; t += 0.02) session.Tick(t);
            session.Walk.Place(212, 200, 0.1);
            Assert.Equal(struck, Losses(session, 0.12).Length > 0);
        }
        finally { InstanceSessionPoe2.ClipFaces = before; }
    }

    // The same zombie with a combo of three of those cones, one after the other, the first two naming the first and the second
    // further stat set (80 % and 160 % of the hit, as Viper Napuatzi's small and large strike), the third none.
    static InstanceSessionPoe2 ComboSwings(string sets, string shares, uint life = 5000, bool sweepHits = true)
    {
        string Cone(string set, double from, double to) => FormattableString.Invariant($$"""
            {"shape":"Cone","direction":"Left","rotation":-0.471239,"angle":2.47837,"length":127.168,"width":0.0,"xScale":1.0,
             "offset":[0.0,0.0],"localOffset":[0.0,0.0],"keys":[[{{from}},0.0],[{{to}},1.0]]{{set}}}
            """);
        string[] named = sets.Split(',');
        string Set(int p) => (named[p][0] == '-' ? "" : ",\"set\":" + named[p][0]) + (named[p] is [_, 'x', var n] ? ",\"excludes\":" + n : "");
        var clips = Poe2AnimationClips.Parse("""
        {"animations":{"Melee":[1,false]},"strikeShares":{"Combo":{"effect":1195,"shares":SHARES}},
         "rigs":{"z.ao":{"amd":"x","clips":{"combo_01":{"length":1366,"patterns":[CONES]}}}},
         "varieties":{"Metadata/Monsters/FungusZombie/FungusZombieMedium":{"aos":["z.ao"],"skills":{},"slowToIdle":false,"usesAnimationLength":true,
            "acts":{"Melee":{"pool":[{"clip":"combo_01"}]}}}}}
        """.Replace("SHARES", shares).Replace("CONES", string.Join(",", Cone(Set(0), 0.2, 0.3), Cone(Set(1), 0.4, 0.5), Cone(Set(2), 0.6, 0.7))), sweepHits);
        var variety = new Poe2Monsters.Variety(Zombie, 384, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1366,
            MaximumAttackDistance: 9, MovementSpeed: 10, ObjectSize: 3, MaxAgroRange: 105, AttackEffect: 1195);
        var monster = new Poe2Monster(variety.Id, 600, 4, new MonsterObjectPoe2(206, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(100, 100, 1366, 9, 21391, 26777));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1)) { AnimationClips = clips };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        return session;
    }

    // What the player loses, loss by loss, in the first swing.
    static int[] Losses(InstanceSessionPoe2 session, double from = 0)
    {
        var losses = new List<int>();
        int life = session.PlayerLife;
        for (int f = (int)Math.Ceiling(from * 30); f / 30.0 < 1.36; f++)
        {
            session.Tick(f / 30.0);
            if (session.PlayerLife < life) losses.Add(life - session.PlayerLife);
            life = session.PlayerLife;
        }
        return [.. losses];
    }

    // By hand, a hit of 100 on a player without armour or resistances: 100 x 0.8 = 80, 100 x 1.6 = 160, and 100 for the strike
    // that names no set (the main one's 100 %). One without named sets, or with a share that is not known, hits once, whole.
    // A main share of 50 % is in the hit of 100 already: the 80 % set's strike is 80 / 50 of it, 160.
    // "x1": that sweep leaves out whom the one before it struck, "x2" whom the two before it did (previous_patterns_to_exclude_from).
    [Theory]
    [InlineData("1,2,-", "[10000,8000,16000]", new[] { 80, 160, 100 })]
    [InlineData("0,0,1", "[10000,8000,16000]", new[] { 100, 100, 80 })]
    [InlineData("-,-,-", "[10000,8000,16000]", new[] { 100 })]
    [InlineData("1,2,-", "[10000,8000,null]", new[] { 100 })]
    [InlineData("1,1,1", "[5000,8000]", new[] { 160, 160, 160 })]
    [InlineData("7,1,1", "[10000,8000]", new[] { 100, 80, 80 })]
    [InlineData("1,2x1,2", "[10000,8000,16000]", new[] { 80, 160 })]
    [InlineData("1,1,2x2", "[10000,8000,16000]", new[] { 80, 80 })]
    public void A_combos_strikes_each_deal_their_own_stat_sets_share(string sets, string shares, int[] losses)
    {
        if (!Poe2AnimationClips.Enabled) return;
        Assert.Equal(losses, Losses(ComboSwings(sets, shares)));
    }

    // With Game_POE2_MONSTER_SWEEP_HITS=0 a swing hits once with the whole hit, whatever the file says of its sweeps.
    [Fact]
    public void Without_the_switch_a_combo_hits_once_and_whole()
    {
        if (!Poe2AnimationClips.Enabled) return;
        Assert.Equal([100], Losses(ComboSwings("1,2,-", "[10000,8000,16000]", sweepHits: false)));
        if (Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SWEEP_HITS") != "0") Assert.True(Poe2AnimationClips.Empty.SweepHits);
    }

    // A file from before the shares were read would give one hit a swing without a word, the switch on or not.
    [Fact]
    public void The_game_data_has_the_shares_and_the_sweeps_that_leave_out()
    {
        if (!PresetWorldPoe2.Ready) return;
        var clips = TablesPoe2.Clips(PresetWorldPoe2.Table("animation-clips.json"));
        Assert.True(clips.ShareCount >= 50, "animation-clips.json has no strikeShares: make it again with scripts/re/poe2/animation_clips.py");
        Assert.Contains(clips.ClipOf("Metadata/Monsters/PlagueBringer/PlagueBringer.ao", "attack_02")!.Patterns!, p => p is { Set: 3, Excludes: 1 });
    }

    // One hit a sweep, less those that leave out whom one before struck: where the game itself says how often a player's attack hits,
    // its clips have as many. Shadow Extraction "hits twice", with two weapons one more (display_hits_X_additional_times 1); Charged
    // Slash's spin with two weapons two more; Tempest Flurry's third use "strikes three times"; Boneshatter "both weapons hit"; Shadow
    // Assault's attacks 1 and 3 and Haemorrhage's 1 and last hit with both. (Not so: Perforate's 2 and 3, one sweep for both weapons,
    // and Shadow Extraction's two fastest clips with an empty off hand, which have each sweep twice.)
    [Theory]
    [InlineData("shadow_extraction.atl|shadow_extraction_dagger_unarmed_01_moving", 2)]
    [InlineData("shadow_extraction.atl|shadow_extraction_dagger_dagger_01_moving", 3)]
    [InlineData("charged_slash.atl|charged_slash_readied_sword_unarmed_01", 3)]
    [InlineData("charged_slash.atl|charged_slash_readied_sword_sword_01", 5)]
    [InlineData("tempest_flurry.atl|tempest_flurry_staff_01c", 3)]
    [InlineData("boneshatter.atl|boneshatter_sword_unarmed_01", 1)]
    [InlineData("boneshatter.atl|boneshatter_sword_sword_01", 2)]
    [InlineData("shadow_assault.atl|shadow_assault_dagger_dagger_01a", 2)]
    [InlineData("shadow_assault.atl|shadow_assault_dagger_dagger_01b", 1)]
    [InlineData("shadow_assault.atl|shadow_assault_dagger_dagger_01c", 2)]
    [InlineData("sword_bloodloss_slash.atl|bloodloss_slash_sword_sword_01a", 2)]
    [InlineData("sword_bloodloss_slash.atl|bloodloss_slash_sword_sword_01b", 1)]
    [InlineData("sword_bloodloss_slash.atl|bloodloss_slash_sword_sword_01c", 2)]
    public void A_players_attack_has_as_many_sweeps_as_the_game_says_it_hits(string clip, int hits)
    {
        if (!PresetWorldPoe2.Ready) return;
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(PresetWorldPoe2.Table("player-clips.json")));
        var patterns = doc.RootElement.GetProperty("clips").EnumerateObject().Single(c => c.Name.EndsWith("/" + clip, StringComparison.Ordinal))
            .Value.GetProperty("patterns").EnumerateArray()
            .Select(p => new Poe2AnimationClips.Pattern(null, null, 0, 0, 0, 0, 1, [0, 0], [0, 0], [], Excludes: p.TryGetProperty("excludes", out var e) ? e.GetInt32() : 0));
        Assert.Equal(hits, Poe2PlayerSwing.Hits([.. patterns]).Length);
    }

    [Fact]
    public void A_player_who_leaves_a_combos_arc_is_struck_only_by_what_came_before()
    {
        if (!Poe2AnimationClips.Enabled) return;
        var session = ComboSwings("1,2,-", "[10000,8000,16000]");
        double first = 0;
        for (int f = 1; session.PlayerLife == 5000 && f < 40; f++) session.Tick(first = f / 30.0);
        Assert.Equal(4920, session.PlayerLife);
        session.Walk.Place(212, 200, first + 0.01);
        Assert.Empty(Losses(session, first + 0.02));
    }

    [Fact]
    public void A_swing_misses_a_player_who_got_behind_the_monster_before_its_sweep()
    {
        if (!Poe2AnimationClips.Enabled) return;
        var standing = ZombieSwings();
        Assert.NotNull(HitWithin(standing));

        // The facing is the swing's start's (1.0's 0x141d53a20), so the arc leaves the back open.
        Assert.Null(SweepOver(6, 0));
        var session = ZombieSwings();
        session.Walk.Place(212, 200, 0.3);
        Assert.Null(HitWithin(session, 0.3));
        Assert.Equal(58, session.PlayerLife);
        // The next swing turns to where the player is now.
        Assert.Contains(Enumerable.Range(41, 60), f => session.Tick(f / 30.0).Any(IsHit));
    }

    [Fact]
    public void A_sweep_strikes_the_player_where_the_player_is_when_it_passes()
    {
        if (!Poe2AnimationClips.Enabled || !InstanceSessionPoe2.ActionSequences || !InstanceSessionPoe2.MonsterHitSync) return;
        double front = SweepOver(-6, 0)!.Value;
        // Either side of the zombie, both inside the arc: the sweep comes to the one before the front, to the other after.
        var sides = new[] { 4, -4 }.Select(dy => (Dy: dy, At: SweepOver(-5, dy)!.Value)).OrderBy(s => s.At).ToArray();
        Assert.True(sides[0].At < front - 0.02 && sides[1].At > front + 0.02);
        foreach (var (dy, at) in sides)
        {
            var session = ZombieSwings();
            session.Walk.Place(201, 200 + dy, 0.3);
            double due = at - InstanceSessionPoe2.QueuedHitLeadSeconds;
            Assert.InRange(HitWithin(session, 0.3)!.Value, due, due + 1 / 30.0);
        }
    }

    [Fact]
    public void A_sweep_that_has_passed_a_place_does_not_strike_who_comes_there_after()
    {
        if (!Poe2AnimationClips.Enabled) return;
        var (dy, at) = new[] { 4, -4 }.Select(dy => (dy, SweepOver(-5, dy)!.Value)).MinBy(s => s.Value);
        var session = ZombieSwings();
        session.Walk.Place(212, 200, 0.3);                       // behind, while the sweep passes the side
        for (int f = 9; f / 30.0 < at + 0.01; f++) Assert.DoesNotContain(session.Tick(f / 30.0), IsHit);
        session.Walk.Place(201, 200 + dy, at + 0.01);
        Assert.Null(HitWithin(session, at + 0.01));
    }

    // Excerpts of data/poe2/animation-clips.json (build 27491293) of clips with two damage patterns: the Blood Carrier's
    // attack_02 (half a circle Left, then Right) and the Scarecrow Beast's attack_01 (an arc on its right side, then a cone
    // to its front); the varieties' numbers are monster-varieties.json's.
    const string Carrier = "Metadata/Monsters/BloodMonsters/BloodCarrier1", Scarecrow = "Metadata/Monsters/ScarecrowBeast/ScarecrowBeast";
    static readonly Poe2AnimationClips TwoSweepClips = Poe2AnimationClips.Parse("""
    {"build":"27491293","animations":{"Melee":[1,false]},
     "rigs":{"c.ao":{"amd":"x","clips":{"attack_02":{"length":1633,"patterns":[
        {"shape":"Circle","direction":"Left","rotation":0.0,"angle":3.1415927410125732,"length":102.8270034790039,"width":0.0,"xScale":0.8500000238418579,
          "offset":[0.0,0.0],"localOffset":[-4.0,0.0],"keys":[[0.2110091745853424,0.0],[0.2874617874622345,1.0]]},
        {"shape":"Circle","direction":"Right","rotation":0.0,"angle":3.1415927410125732,"length":102.8270034790039,"width":0.0,"xScale":0.8500000238418579,
          "offset":[0.0,0.0],"localOffset":[-4.0,0.0],"keys":[[0.5403899550437927,0.0],[0.6072423458099365,1.0]]}]}}},
      "s.ao":{"amd":"x","clips":{"attack_01":{"length":2000,"patterns":[
        {"shape":"Circle","direction":"Right","rotation":0.7679449319839478,"angle":2.8274335861206055,"length":179.1909942626953,"width":0.0,"xScale":0.8730000257492065,
          "offset":[-90.0,0.0],"localOffset":[6.0,0.0],"keys":[[0.2677600085735321,0.0],[0.33933934569358826,1.0]]},
        {"shape":"Cone","direction":"Left","rotation":0.0,"angle":1.6580629348754883,"length":191.82400512695312,"width":0.0,"xScale":1.0,
          "offset":[0.0,0.0],"localOffset":[0.0,0.0],"keys":[[0.6146789193153381,0.0],[0.6911314725875854,1.0]]}]}}}},
     "varieties":{
      "Metadata/Monsters/BloodMonsters/BloodCarrier1":{"aos":["c.ao"],"skills":{},"slowToIdle":false,"usesAnimationLength":true,"acts":{"Melee":{"pool":[{"clip":"attack_02"}]}}},
      "Metadata/Monsters/ScarecrowBeast/ScarecrowBeast":{"aos":["s.ao"],"skills":{},"slowToIdle":false,"usesAnimationLength":true,"acts":{"Melee":{"pool":[{"clip":"attack_01"}]}}}}}
    """);

    static (int Distance, int Size, int Scale, int AttackMs, double Lasts) NumbersOf(string id) =>
        id == Carrier ? (7, 2, 100, 1395, 1.633) : (18, 4, 130, 1995, 2.0);

    // The monster 6 cells east of the player, its swing at it started at 0.
    static InstanceSessionPoe2 TwoSweeps(string id)
    {
        var n = NumbersOf(id);
        var variety = new Poe2Monsters.Variety(id, 384, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: n.AttackMs,
            MaximumAttackDistance: n.Distance, MovementSpeed: 10, ObjectSize: n.Size, MaxAgroRange: 105, AttackEffect: 1195, ModelSizeMultiplier: n.Scale);
        var monster = new Poe2Monster(variety.Id, 600, 4, new MonsterObjectPoe2(206, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(10, 10, n.AttackMs, n.Distance, 21391, 26777));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1))
        {
            AnimationClips = TwoSweepClips,
        };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        return session;
    }

    // When each sweep passes over a cell so far from the monster (null: never).
    static IReadOnlyList<double?> SweepsOver(string id, int dx, int dy)
    {
        var n = NumbersOf(id);
        return TwoSweepClips.Swing(id, "Melee", InstanceSessionPoe2.ActionSequence(1), null, Poe2AnimationClock.SwingFacing((-6, 0), n.Distance), (dx, dy),
            n.AttackMs / 1000.0, melee: true, new Poe2AnimationClock.Reach(n.Scale / 100.0, n.Size, Poe2ClientReach.Player)).Timing?.SweepsSeconds ?? [null, null];
    }

    // The frames the swing's hits came in, at 30 per second, the player put at each place (from the monster) from its time on.
    static List<double> HitsOver(string id, params (double From, int Dx, int Dy)[] places)
    {
        var session = TwoSweeps(id);
        var hits = new List<double>();
        int next = 0;
        for (int f = 1; f / 30.0 < NumbersOf(id).Lasts - 0.01; f++)
        {
            for (; next < places.Length && f / 30.0 >= places[next].From; next++)
                session.Walk.Place(206 + places[next].Dx, 200 + places[next].Dy, f / 30.0);
            hits.AddRange(session.Tick(f / 30.0).Where(IsHit).Select(_ => f / 30.0));
        }
        return hits;
    }

    static void AssertStruckOnceAt(double sweep, List<double> hits)
    {
        double due = sweep - InstanceSessionPoe2.QueuedHitLeadSeconds;
        Assert.InRange(Assert.Single(hits), due - 1e-9, due + 1 / 30.0);
    }

    [Theory]
    [InlineData(Carrier, 6, 0)]          // behind it
    [InlineData(Scarecrow, 6, 0)]
    [InlineData(Carrier, -60, 0)]        // out of its reach
    [InlineData(Scarecrow, -60, 0)]
    public void The_second_sweep_strikes_a_player_the_first_one_missed(string id, int dx, int dy)
    {
        if (!Poe2AnimationClips.Enabled || !InstanceSessionPoe2.ActionSequences || !InstanceSessionPoe2.MonsterHitSync) return;
        var front = SweepsOver(id, -6, 0);
        double first = front[0]!.Value, second = front[1]!.Value;
        Assert.True(second > first + 0.3);
        if (dx > 0) Assert.All(SweepsOver(id, dx, dy), s => Assert.Null(s));
        AssertStruckOnceAt(first, HitsOver(id));                                                          // it stood there: once
        AssertStruckOnceAt(second, HitsOver(id, (0.05, dx, dy), ((first + second) / 2, -6, 0)));
        Assert.Empty(HitsOver(id, (0.05, dx, dy)));
        Assert.Empty(HitsOver(id, (0.05, dx, dy), (second + 0.05, -6, 0)));                               // both have passed
    }

    [Fact]
    public void Nothing_is_struck_between_two_sweeps()
    {
        if (!Poe2AnimationClips.Enabled || !InstanceSessionPoe2.ActionSequences || !InstanceSessionPoe2.MonsterHitSync) return;
        // Only the second sweep covers the first place; the first one has passed the second place when the player gets there.
        var side = SweepsOver(Scarecrow, -4, 4);
        var front = SweepsOver(Scarecrow, -6, 0);
        Assert.True(side[0] is null && side[1] > 0.96 + 0.1 && front[0] < 0.9);
        AssertStruckOnceAt(front[1]!.Value, HitsOver(Scarecrow, (0.05, -4, 4), (0.954, -6, 0)));
    }

    [Fact]
    public void The_client_plays_a_queued_hit_at_a_contact_event_or_at_a_melee_sweep()
    {
        Assert.True(InstanceSessionPoe2.ClientPlaysQueued("contact", meleeAction: false));
        Assert.True(InstanceSessionPoe2.ClientPlaysQueued("sweep", meleeAction: true));
        // Only the Melee class sweeps its patterns (its +0x418 swing driver); another action's pattern plays nothing.
        Assert.False(InstanceSessionPoe2.ClientPlaysQueued("sweep", meleeAction: false));
    }

    [Fact]
    public void A_deferred_life_update_takes_the_life_when_it_goes_out()
    {
        // A later hit may have taken more life meanwhile: the held 0x1cf goes out with the life of then, not of the
        // decision, and the other messages unchanged.
        var session = InWorld();
        var stun = new byte[] { 0x01, 0xfc, 1, 2, 3 };
        var sent = session.RefreshPlayerPools([InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 99), stun,
            InstanceCombatPoe2.LifeUpdate(Prowler, 7)]).ToList();
        Assert.Equal(InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, session.PlayerLife), sent[0]);
        Assert.Equal(stun, sent[1]);
        Assert.Equal(InstanceCombatPoe2.LifeUpdate(Prowler, 7), sent[2]);
    }

    [Theory]
    [InlineData(58, false)]
    [InlineData(58, true)]
    [InlineData(15, false)]
    [InlineData(15, true)]
    public void Overlapping_hits_of_two_attackers_never_give_life_back(uint life, bool swapped)
    {
        if (!Poe2AnimationClips.Enabled || !InstanceSessionPoe2.ActionSequences || !InstanceSessionPoe2.MonsterHitSync || !InstanceSessionPoe2.DeferredDamage) return;
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Werewolves/WerewolfProwler1", 600, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1500, MaximumAttackDistance: 12, MovementSpeed: 7, MaxAgroRange: 60, AttackEffect: 1195, ContactMs: 727);
        // Two at once strike in turns a quarter of a second apart; the second one's attack speed brings its contact back to the first one's.
        var quick = new Poe2MonsterRarity.Mod("Quick", 1, "", true, 1, ["MonsterSpeed"], [("attack_and_cast_speed_+%", 1, 100)], [("default", 1)], false);
        var table = new Poe2MonsterRarity.Table(new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>> { [MonsterRarity.Magic] = [] }, [quick], [], [], new Dictionary<string, IReadOnlyList<string>>());
        Poe2Monster Prowl(int x, int damage) => new(variety.Id, 600, 4, new MonsterObjectPoe2(x, 200, 20, MonsterObjectPoe2.BaseComponents), variety, null, new Poe2Monsters.Attack(damage, damage, 1500, 12, 21391, 26777) with { ContactMs = 727 });
        int overlapping = 0;
        string seen = "";
        for (int far = 50; far <= 66; far++)
        {
            Poe2Monster[] two = [Prowl(204, 10), Prowl(196, 7)];
            if (swapped) Array.Reverse(two);
            two[1] = Poe2MonsterRarity.With(two[1], Poe2MonsterRarity.Create(table, MonsterRarity.Magic, [new ItemMod(ModSection.Explicit, 1, [far])], []), visuals: false);
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: life, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: two, random: new Random(1)) { AnimationClips = Clips };
            session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
            var told = new List<(double At, int Life)>();
            var hits = new List<double>();
            for (int k = 0; k <= 140; k++)
            {
                double t = k * 0.01;
                foreach (var m in session.Tick(t))
                {
                    if (IsHit(m)) hits.Add(t);
                    if (IsLife(m) && Enumerable.Range(0, 59).FirstOrDefault(v => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, v)), -1) is >= 0 and var v) told.Add((t, v));
                }
            }
            Assert.Equal(2, hits.Count);
            Assert.NotEmpty(told);
            Assert.All(told.Zip(told.Skip(1)), p => Assert.True(p.Second.Life <= p.First.Life, string.Join(' ', told)));
            Assert.Equal(Math.Max(0, (int)life - 17), told[^1].Life);
            Assert.Equal(told[^1].Life, session.PlayerLife);
            if (far % 4 == 2) seen += $" {far}: {string.Join(',', hits)} / {string.Join(',', told)}";
            if (hits[1] > hits[0] && hits[1] <= told[0].At) overlapping++;
        }
        Assert.True(overlapping > 0, seen);
    }
}
