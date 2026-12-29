using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Monsters' hits that push the player (InstanceSessionPoe2.PlayerPushes.cs, Game_POE2_PLAYER_KNOCKBACK).</summary>
[Collection(SharedState.Name)]
public sealed class PlayerPushesPoe2Tests : SharedState, IDisposable
{
    readonly bool _before = InstanceSessionPoe2.PlayerKnockback;
    void IDisposable.Dispose() { InstanceSessionPoe2.PlayerKnockback = _before; Dispose(); }

    const double Strikes = 1;

    // The one monster stands ten cells west of her.
    static InstanceSessionPoe2 InWorld(Func<int, int, bool>? open = null)
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Test", 1736, [.. MonsterObjectPoe2.BaseComponents],
            AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 1);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000, ClassRow: Poe2Classes.Of(CharacterClass.Warrior).Index,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: open ?? ((_, _) => true), random: new Random(1),
            monsters: [new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(190, 200, 20, MonsterObjectPoe2.BaseComponents), variety, null,
                new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777))]);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Tick(Strikes);
        return s;
    }

    // Its hit with this skill, not to be evaded or blocked: the action hit as the client gets it.
    static byte[] Hit(InstanceSessionPoe2 s, string? skill, double? strikeAt = null)
    {
        var plain = InstanceSkillsPoe2.ActionHit(s.MonsterId(0), s.PlayerId, InstanceSkillsPoe2.MeleeHitFlags, InstanceSkillsPoe2.HitAngle(10, 0), sequence: null);
        // Not by WornStats.Call: that would deal it at once, and the hit has to find it still to be dealt, as in play.
        var damage = typeof(InstanceSessionPoe2).GetMethod("DamagePlayer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(s, [new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777) { Effect = skill }, Strikes, 0, false, strikeAt])!;
        var sent = (List<byte[]>)WornStats.Call(s, "HitOnPlayer", plain, damage)!;
        Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Hit, s.LastDefence);
        return sent[0];
    }

    static bool Pushes(byte[] hit) => (hit[StunPoe2.ActionHitFlagsAt] & InstanceSkillsPoe2.KnockbackFlag >> 8) != 0;

    static (int, int) After(InstanceSessionPoe2 s, double seconds)
    {
        for (double t = Strikes; t < Strikes + seconds; t += 1 / 60.0) s.Tick(t);
        s.Tick(Strikes + seconds);
        return s.Walk.Cell(Strikes + seconds);
    }

    [Theory]
    [InlineData("HusbandMonsterCleave", 4, 0)]          // 4 cells × 22 / (14 + 3²) for the player's pushiness 30
    [InlineData("MudBurrowerTailSweepGA", 11, 200)]
    [InlineData("GASkeletonSnakeBossHeadSlam", 27, 600)]
    public void A_skill_that_knocks_back_pushes_her_away_from_it(string skill, int cells, int percent)
    {
        InstanceSessionPoe2.PlayerKnockback = true;
        var s = InWorld();
        var hit = Hit(s, skill);
        Assert.True(Pushes(hit));
        // As the hits of the player's own skills carry it.
        Assert.Equal(InstanceSkillsPoe2.ActionHit(s.MonsterId(0), s.PlayerId, InstanceSkillsPoe2.MeleeHitFlags, InstanceSkillsPoe2.HitAngle(10, 0), sequence: null, knockback: (short)percent), hit);
        Assert.Equal((200 + cells, 200), After(s, 0.2));
        Assert.Equal((200 + cells, 200), After(s, 1));
    }

    [Fact]
    public void It_is_on_its_way_for_a_tenth_of_a_second_and_begins_at_the_strike()
    {
        InstanceSessionPoe2.PlayerKnockback = true;
        var s = InWorld();
        Assert.True(Pushes(Hit(s, "GASkeletonSnakeBossHeadSlam", Strikes + 0.5)));
        Assert.Equal((200, 200), After(s, 0.45));
        s.Tick(Strikes + 0.5);
        s.Tick(Strikes + 0.5 + Poe2Knockback.Seconds / 2);
        Assert.InRange(s.Walk.Cell(Strikes + 0.5 + Poe2Knockback.Seconds / 2).X, 210, 217);
        s.Tick(Strikes + 0.62);
        Assert.Equal((227, 200), s.Walk.Cell(Strikes + 0.62));
    }

    [Fact]
    public void Off_or_with_another_skill_she_stays()
    {
        InstanceSessionPoe2.PlayerKnockback = false;
        var s = InWorld();
        Assert.False(Pushes(Hit(s, "GASkeletonSnakeBossHeadSlam")));
        InstanceSessionPoe2.PlayerKnockback = true;
        Assert.False(Pushes(Hit(s, null)));
        Assert.False(Pushes(Hit(s, "MeleeAtAnimationSpeed")));
        Assert.Equal((200, 200), After(s, 0.5));
    }

    // The Devourer dives: at 150 ms a strip grows from him to her for 0.4 s, and pushes her away without damage. Needs data/poe2.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_devourers_dive_pushes_her_away_and_hurts_nobody(bool pushes)
    {
        InstanceSessionPoe2.PlayerKnockback = pushes;
        string root = AppContext.BaseDirectory;
        while (root.Length > 3 && !File.Exists(Path.Combine(root, "data", "poe2", "bosses.json"))) root = Path.GetDirectoryName(root)!;
        string Data(string name) => Path.Combine(root, "data", "poe2", name);
        if (!File.Exists(Data("animation-clips.json")) || !File.Exists(Data("monster-varieties.json"))) return;
        var kind = Poe2Monsters.Load(Data("monster-varieties.json"))[Act1BossScripts.Devourer];
        var table = Poe2Bosses.Load(Data("bosses.json"));
        var attack = new Poe2Monsters.Attack(100, 100, 1500, 20, 1, 1);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000, ClassRow: Poe2Classes.Of(CharacterClass.Warrior).Index,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: (_, _) => true, random: new Random(1),
            monsters: [new Poe2Monster(kind.Id, 1, 3, new MonsterObjectPoe2(180, 200, 100_000, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead"]), kind, null, attack)])
            { BossTable = table, AnimationClips = Poe2AnimationClips.Load(Data("animation-clips.json")) };
        var dive = Act1BossScripts.DevourerScript.Phases[0].Moves.First(m => m.Effect == "MudBurrowerBurrowSpam");
        s.OverrideBoss(Act1BossScripts.Devourer, new BossScriptPoe2 { Immobile = true, Phases = [new BossPhasePoe2("one") { Moves = [dive with { CooldownSeconds = 1000 }] }] });
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        double t = 0;
        for (; t < 10 && !s.Tick(t).Any(m => m[0] == 0x01 && m[1] == 0xc8); t += 0.01) { }
        Assert.InRange(t, 0, 9.9);
        double start = t;
        var hits = new List<(double At, byte[] Hit)>();
        for (t += 0.01; t < start + 1.2; t += 0.01)     // (what he does as he comes up is at 1.4 s)
            hits.AddRange(s.Tick(t).Where(m => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceSkillsPoe2.ActionHitId).Select(m => (t - start, m)));
        Assert.Equal(1000, s.PlayerLife);
        if (!pushes)
        {
            Assert.Empty(hits);
            Assert.Equal((200, 200), s.Walk.Cell(t));
            return;
        }
        var (at, hit) = Assert.Single(hits);
        Assert.True(Pushes(hit));
        Assert.InRange(at, 0.15, 0.6);
        var (dx, dy) = Poe2Knockback.Offset(InstanceSkillsPoe2.HitAngle(20, 0), 20, Poe2Shove.PlayerPushiness);
        Assert.Equal((200 + dx, 200 + dy), s.Walk.Cell(t));
    }

    [Fact]
    public void A_wall_ends_it()
    {
        InstanceSessionPoe2.PlayerKnockback = true;
        var s = InWorld((x, _) => x < 209);
        Assert.True(Pushes(Hit(s, "GASkeletonSnakeBossHeadSlam")));
        Assert.Equal((208, 200), After(s, 0.5));
    }

    [Fact]
    public void A_light_stun_comes_after_the_distance_in_the_message()
    {
        var hit = InstanceSkillsPoe2.ActionHit(7, 9, InstanceSkillsPoe2.MeleeHitFlags, 64, sequence: 5);
        var both = StunPoe2.WithLightStun(InstanceSkillsPoe2.WithKnockback(hit, -75), 350);
        Assert.Equal([0xff, 0xb5, 0x01, 0x5e], both[^4..]);
        Assert.Equal(hit.Length + 4, both.Length);
    }
}
