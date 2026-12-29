using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The actions of the skills without a behaviour (Unearth, Poe2SkillKinds, the ballistas) last as the 1.0 client
/// plays them, so the action queue holds and cuts them as it does a spell (InstanceSessionPoe2.ActionQueue.cs). Every effect
/// here plays one 1000 ms clip with its contact at 425 ms and its lock_cancelling window 300-700 ms, as Unearth's.</summary>
public sealed class SkillKindActionsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly uint Bolt = InstanceGemsPoe2.FirstGemSkillId, Tested = InstanceGemsPoe2.GemSkillId(1);
    const string Zombie = "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedZombie_";
    const string Skeleton = "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned";
    const double Frame = InstanceSessionPoe2.FrameMs / 1000.0;

    // GrantedEffects CastTime of build 27491293, the effect's type that decides its time, and whether it has a MinionType.
    static readonly Dictionary<string, (int CastMs, string? Type, bool Minion)> Effects = new()
    {
        ["UnearthPlayer"] = (950, "Spell", true), ["DetonateDeadPlayer"] = (800, "Spell", false), ["EnfeeblePlayer"] = (700, "Spell", false),
        ["RaiseZombiePlayer"] = (600, null, true), ["SnipersMarkPlayer"] = (500, null, false), ["BoneOfferingPlayer"] = (600, null, true),
        ["InfernalCryPlayer"] = (800, null, false), ["SiegeBallistaPlayer"] = (1000, "SummonsTotem", true),
        ["IzarosPrototypePlayer"] = (600, "SummonsTotem", true), ["AncestralWarriorTotemPlayer"] = (500, "SummonsTotem", true),
        ["SummonBeastPlayer"] = (1000, "Persistent", true), ["DeadRingerPlayer"] = (500, "Persistent", true),
    };

    static string Clips => $$"""
        {
          "animations": {"Cast": [299, true], "TestBolt": [300, true]},
          "effects": { {{string.Join(", ", Effects.Keys.Append("StancePlayer").Select(e => $"\"{e}\": \"Cast\""))}}, "TestBoltPlayer": "TestBolt" },
          "stances": [],
          "classes": {"Metadata/Characters/Int/IntFour": "IntFour.act"},
          "characters": {"IntFour.act": {"Unarmed": {"Cast": 0, "TestBolt": 0} } },
          "chains": [[[{"clip": "cast|01"}]]],
          "clips": {"cast|01": {"length": 1000, "contact": [425], "lock": [[300, 700]]} }
        }
        """;

    static Poe2Gems.Gem Gem(int row, string effect, int castMs, string[] types, bool minion, int mana) =>
        new($"Metadata/Items/Gem/{effect}", row, effect, (uint)row, row, row, 3, Poe2Gems.SkillKind, 1, 0, 0, 100,
            new Poe2Gems.Effect(row, effect, (uint)row, effect, effect, Minion: minion, CastMs: castMs, Types: types, Sets: [new(effect, [], new Dictionary<string, int>())]),
            [new(1, 1, [1], new Poe2Gems.Combat(0, 0, [], Mana: mana, MinionLevel: 2, MinionLimit: 8, DurationMs: 15000))]);

    static Poe2Monster Monster(string id, ushort row, int x, uint life) => new(id, row, 2,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents, Skills: [new(ActorSkillsPoe2.FirstSkillId, 21391, 26777)]),
        new Poe2Monsters.Variety(id, row, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 6, MovementSpeed: 30, MaxAgroRange: 40),
        null, new Poe2Monsters.Attack(1, 1, 1000, 6, 21391, 26777));

    // A Witch with a 1 s bolt whose releases are recorded, and the tested skill; a corpse lies 8 cells east of her.
    static (InstanceSessionPoe2 Session, List<double> Bolts) Caster(string effect, int castMs, string[] types, bool minion, int mana = 5, params Poe2Gems.Gem[] supports)
    {
        Poe2Gems.Gem[] gems = [Gem(901, "TestBoltPlayer", 1000, ["Spell", "Projectile"], false, 5), Gem(902, effect, castMs, types, minion, mana)];
        var table = new Poe2Gems([.. gems, .. supports], []);
        int[] slots = [Poe2Gems.Encode(901, 1, 0), Poe2Gems.Encode(902, 1, 1), .. supports.Select((g, k) => Poe2Gems.EncodeSupport(g.Row, 1, 1, k))];
        var session = new InstanceSessionPoe2(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000, Mana: 100, ClassRow: 1, Skills: [.. InstanceGemsPoe2.Skills(table, slots)]),
            monsters: [Monster("Metadata/Monsters/Corpse", 1736, 208, 0)], gems: slots, gemTable: table, random: new Random(1),
            minionAt: _ => Monster(Poe2Monsters.UnearthMinion, 1706, 0, 29))
        {
            PlayerClips = Poe2PlayerClips.Parse(Clips), QueuePlayerActions = true, BuffMessage = (_, _, _) => null,
            MinionOf = (variety, _) => Monster(variety, 1661, 0, 70),
            CostOverTime = false,       // its end would answer the use that waits
        };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        // An offering without a skeleton is refused: one stands beside her.
        if (effect == "BoneOfferingPlayer")
            WornStats.Call(session, "SpawnMinion", Monster(Skeleton, 1661, 0, 70), (204, 204), double.PositiveInfinity, 0u, 0, -InstanceSessionPoe2.ArrivalSeconds);
        var bolts = new List<double>();
        session.OverrideSkill("TestBoltPlayer", new SkillBehaviourPoe2((s, cast) =>
        {
            s.Schedule(cast.Start + 0.425, t => { bolts.Add(t); return []; }, cancellable: true);
            return [];
        }));
        return (session, bolts);
    }

    static (InstanceSessionPoe2 Session, List<double> Bolts) Caster(string effect, int mana = 5) =>
        Caster(effect, Effects[effect].CastMs, Effects[effect].Type is { } type ? [type] : [], Effects[effect].Minion, mana);

    static byte[] Press(uint skill, int x = 8) => Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + "00000000");

    static IEnumerable<uint> Starts(IEnumerable<byte[]> sent) => sent
        .Where(m => m[0] == 0x01 && m[1] == 0xc8 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == InstanceSessionPoe2.DefaultPlayerId)
        .Select(m => m.AsSpan().IndexOf(Convert.FromHexString(Bolt.ToString("X8"))) >= 0 ? Bolt : Tested);

    static List<(uint Skill, double At)> Run(InstanceSessionPoe2 s, double from, double to)
    {
        var starts = new List<(uint, double)>();
        for (double t = from; t <= to + 1e-9; t += Frame) starts.AddRange(Starts(s.Tick(t)).Select(k => (k, t)));
        return starts;
    }

    // Base time: 0x141d85970; a skill neither spell nor attack takes its CastTime (0x141d86980), 1 s in the 0.5.5 client. Placing
    // a totem takes 0.8 s whatever the CastTime (0x141c2c9af). An attack without a hand's time takes 1 s (0x141d85f76).
    static double Seconds(string effect) => Effects[effect] switch
    {
        (_, "SummonsTotem", _) => 0.8,
        (_, "Attack", _) => 1,
        (var ms, "Spell" or "SummonsTotem", _) => ms / 1000.0,
        (var ms, _, _) => ms / 1000.0,
    };

    [Theory]
    [InlineData("UnearthPlayer")]
    [InlineData("DetonateDeadPlayer")]
    [InlineData("EnfeeblePlayer")]
    [InlineData("RaiseZombiePlayer")]
    [InlineData("SnipersMarkPlayer")]
    [InlineData("BoneOfferingPlayer")]
    [InlineData("InfernalCryPlayer")]
    [InlineData("SiegeBallistaPlayer")]
    [InlineData("IzarosPrototypePlayer")]
    [InlineData("AncestralWarriorTotemPlayer")]
    [InlineData("SummonBeastPlayer")]
    [InlineData("DeadRingerPlayer")]
    public void Another_skill_late_in_the_cast_waits_for_its_end(string effect)
    {
        var (s, bolts) = Caster(effect);
        Waits(s, bolts, Seconds(effect));
    }

    static void Waits(InstanceSessionPoe2 s, List<double> bolts, double end)
    {
        Assert.Equal([Tested], Starts(s.Handle(Press(Tested), 0)));
        Assert.DoesNotContain(s.Handle(Press(Bolt), end - 0.1), m => m[1] != 0xcf);

        var start = Assert.Single(Run(s, end - 0.1 + Frame, end + 1));
        Assert.Equal(Bolt, start.Skill);
        Assert.InRange(start.At, end, end + Frame);
        Assert.Single(bolts);
    }

    // virtual_totem_placement_speed_+% 60: 0.8 s / 1.6.
    [Fact]
    public void Placement_speed_shortens_the_placing_of_a_ballista()
    {
        var support = new Poe2Gems.Gem("Metadata/Items/Gem/SupportFaster", 903, "Faster", 903, 903, 903, 1, Poe2Gems.SupportKind, 1, 100, 0, 0,
            new Poe2Gems.Effect(903, "SupportFaster", 903, null, null), [new(1, 903, [903], new Poe2Gems.Combat(0, 0, [new(0, 0)]))], GemType: 1)
            { SupportData = new(903, "Faster", "SupportFaster", 1, 1, ["SummonsTotem"], [], [], false, false,
                [new(1, 100, new Dictionary<string, int> { ["summon_totem_cast_speed_+%"] = 60 })]) };
        var (s, bolts) = Caster("SiegeBallistaPlayer", 1000, ["SummonsTotem"], true, 5, support);

        Waits(s, bolts, 0.8 / 1.6);
    }

    // Raise Spectre's animation is in no player ACT: its action's time is not known.
    [Fact]
    public void A_persistent_skill_without_a_clip_holds_nothing()
    {
        var (s, _) = Caster("SummonSpectrePlayer", 850, ["Persistent"], true);
        s.Handle(Press(Tested), 0);

        Assert.Equal([Bolt], Starts(s.Handle(Press(Bolt), 0.8)));
    }

    [Theory]
    [InlineData("UnearthPlayer")]
    [InlineData("RaiseZombiePlayer")]
    [InlineData("DetonateDeadPlayer")]
    public void A_cast_cut_before_its_contact_uses_no_corpse(string effect)
    {
        var (s, bolts) = Caster(effect);
        var removed = InstanceProtocolPoe2.RemoveObject(s.MonsterId(0));
        s.Handle(Press(Tested), 0);
        Assert.Equal([Bolt], Starts(s.Handle(Press(Bolt), 0.1)));

        var sent = new List<byte[]>();
        for (double t = 0.1 + Frame; t < 1.5; t += Frame) sent.AddRange(s.Tick(t));

        Assert.Empty(s.MinionIds);
        Assert.DoesNotContain(sent, m => m.AsSpan().SequenceEqual(removed));
        Assert.Single(bolts);
    }

    [Fact]
    public void Unearth_raises_at_its_clips_contact()
    {
        var (s, _) = Caster("UnearthPlayer");
        s.Handle(Press(Tested), 0);

        s.Tick(0.40);
        Assert.Empty(s.MinionIds);
        s.Tick(0.41);                       // 425 ms of the 1000 ms clip, asked to last 950 ms
        Assert.Single(s.MinionIds);
    }

    [Fact]
    public void The_same_skill_waits_and_a_newer_use_takes_its_place()
    {
        var (s, _) = Caster("UnearthPlayer");
        s.Handle(Press(Tested), 0);
        Assert.DoesNotContain(s.Handle(Press(Tested), 0.62), m => m[1] != 0xcf);
        Assert.Empty(s.Handle(Press(Bolt), 0.79));

        Assert.Equal([Bolt], Run(s, 0.79 + Frame, 1.8).Select(x => x.Skill));
    }

    [Theory]
    [InlineData("EnfeeblePlayer")]
    [InlineData("InfernalCryPlayer")]
    [InlineData("RaiseZombiePlayer")]
    public void A_use_refused_for_its_mana_cuts_nothing(string effect)
    {
        var (s, bolts) = Caster(effect, mana: 1000);
        s.Handle(Press(Bolt), 0);
        s.Handle(Convert.FromHexString("01AC00"), 0.02);         // a click: no hold that casts the bolt again
        Assert.Empty(Starts(s.Handle(Press(Tested), 0.1)));

        Run(s, 0.1 + Frame, 1);
        Assert.Equal([0.425], bolts);
    }

    // The client's test 0x142210250: ReadiedStance at 0x142210cbf, after the lock window's refusal at 0x142210a8e.
    [Theory]
    [InlineData("ReadiedStance", true)]
    [InlineData("EntersReadiedStance", false)]
    public void Another_skill_starts_at_once_over_a_readied_stance(string type, bool starts)
    {
        var (s, _) = Caster("StancePlayer", 1000, ["Spell", type], false);
        s.OverrideSkill("StancePlayer", new SkillBehaviourPoe2((_, _) => []));
        s.Handle(Press(Tested), 0);

        Assert.DoesNotContain(s.Handle(Press(Bolt), 0.5), m => m[1] != 0xcf);
        Assert.Equal(starts ? [Bolt] : [], Starts(s.Handle(Press(Bolt), 0.8)));
    }

    // ---- The key still down: the client sends the use again every 67 ms with options bit 4 (0x1401de159) ----

    static byte[] Held(uint skill, int x = 8) => Convert.FromHexString("01A500" + skill.ToString("X8") + "0000FF10" + x.ToString("X8") + "00000000");
    static readonly byte[] KeyUp = Convert.FromHexString("01AC00");

    // The key down from `from` to `up` with its repeats, then up; every start until `to`.
    static List<(uint Skill, double At)> KeyDown(InstanceSessionPoe2 s, uint skill, double from, double up, double to)
    {
        var starts = Starts(s.Handle(Press(skill), from)).Select(k => (k, from)).ToList();
        double next = from + 0.067;
        bool down = true;
        for (double t = from + Frame; t <= to; t += Frame)
        {
            if (down && t >= up) { down = false; starts.AddRange(Starts(s.Handle(KeyUp, t)).Select(k => (k, t))); }
            if (down && t >= next) { next = t + 0.067; starts.AddRange(Starts(s.Handle(Held(skill), t)).Select(k => (k, t))); }
            starts.AddRange(Starts(s.Tick(t)).Select(k => (k, t)));
        }
        return starts;
    }

    [Theory]
    [InlineData("DetonateDeadPlayer")]
    [InlineData("EnfeeblePlayer")]
    [InlineData("SnipersMarkPlayer")]
    [InlineData("BoneOfferingPlayer")]
    [InlineData("InfernalCryPlayer")]
    [InlineData("SiegeBallistaPlayer")]
    [InlineData("IzarosPrototypePlayer")]
    public void A_key_down_for_a_tenth_of_a_second_uses_the_skill_once(string effect)
    {
        var (s, _) = Caster(effect);
        Assert.Equal((Tested, 0d), Assert.Single(KeyDown(s, Tested, 0, 0.1, 4)));
    }

    // A cast that ends while the repeat still waits (0.4 s at most): the key is up, so it goes.
    [Fact]
    public void A_key_down_for_a_tenth_of_a_second_uses_a_short_cast_once()
    {
        var (s, _) = Caster("EnfeeblePlayer", 300, ["Spell"], false);
        Assert.Equal((Tested, 0d), Assert.Single(KeyDown(s, Tested, 0, 0.1, 4)));
    }

    [Theory]
    [InlineData("EnfeeblePlayer")]
    [InlineData("DetonateDeadPlayer")]
    public void A_key_held_on_uses_the_skill_again_at_each_end(string effect)
    {
        var (s, _) = Caster(effect);
        double seconds = Seconds(effect);
        var starts = KeyDown(s, Tested, 0, 2 * seconds + 0.2, 6);
        Assert.Equal(3, starts.Count);
        for (int k = 0; k < 3; k++) Assert.InRange(starts[k].At, k * seconds, k * (seconds + 2 * Frame) + 1e-6);
    }

    // Pressed late in the bolt's cast it waits; its repeat takes its place, and the key goes up before it starts: the press
    // still plays, once.
    [Fact]
    public void A_press_that_waits_is_not_lost_with_its_key_up()
    {
        var (s, bolts) = Caster("EnfeeblePlayer");
        s.Handle(Press(Bolt), 0);
        Run(s, Frame, 0.75);
        var start = Assert.Single(KeyDown(s, Tested, 0.78, 0.88, 4));
        Assert.Equal(Tested, start.Skill);
        Assert.InRange(start.At, 1, 1 + 2 * Frame);
        Assert.Single(bolts);
    }

    // ActiveSkillType InstantNoRepeatWhenHeld (Mana Tempest, Dark Tempest, Unbound Avatar, Emergency Reload).
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public void The_data_says_which_skill_a_held_key_does_not_use_again(bool marked, int uses)
    {
        // No skill of the game: one the server knows by name goes its own way (Nightmare needs its dagger).
        var (s, _) = Caster("TestHeldPlayer", 1000, marked ? ["Attack", InstanceHeldPoe2.NoRepeatWhenHeld] : ["Attack"], true);
        Assert.Equal(uses, KeyDown(s, Tested, 0, 2.2, 5).Count);
    }
}
