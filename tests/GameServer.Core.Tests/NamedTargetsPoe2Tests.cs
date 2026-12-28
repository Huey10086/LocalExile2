using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Every shot that is begun is released (InstanceSessionPoe2.NamedTargets.cs): the Lightning Arrow Deadeye among monsters that die at
/// every moment before, at and after the server's answer, with Barrage, the mirage, turns, steps and slow ticks, against a client that
/// reads its messages in frames of its own.</summary>
[Collection(Name)]
public class NamedTargetsPoe2Tests : SharedState
{
    readonly ITestOutputHelper output;

    public NamedTargetsPoe2Tests(ITestOutputHelper output)
    {
        this.output = output;
        if (!ItemWorldPoe2.Ready) return;
        (InstanceSessionPoe2.UntriedDefault, Poe2ModSkills.Several) = (InstanceSessionPoe2.UntriedFrom(null), false);
        (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills, Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")));
    }

    static readonly Lazy<bool> Ready = new(() => ItemWorldPoe2.Ready && Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")).RollsOf("Morior Invictus").Count > 0);

    const int Foes = 30;

    sealed record Result(int Shots, int Mirages, int Unreleased, int MirageUnreleased, int TakenAway, int DeadAtOnce, double LongestWait, string How);

    // What the client does: it reads in its own frames what has come, and an action whose target is dead at the end of the frame that
    // begins it never comes to its contact.
    sealed class Client(uint player, Random dice)
    {
        readonly Queue<(double At, byte[] Message)> _coming = new();
        readonly HashSet<uint> _dead = [];
        double _frame;
        public int Begun, Unreleased, MirageBegun, MirageUnreleased;

        public void Send(double at, IEnumerable<byte[]> messages) { foreach (var m in messages) _coming.Enqueue((at, m)); }

        public void Until(double t)
        {
            for (; _frame <= t; _frame += 0.007 + dice.NextDouble() * 0.026)
            {
                List<(bool Own, uint Target)> begun = [];
                while (_coming.TryPeek(out var next) && next.At <= _frame)
                {
                    var m = _coming.Dequeue().Message;
                    if (m.Length < 19) continue;
                    ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
                    uint of = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
                    if (id == InstanceCombatPoe2.LifeUpdateId && (m[13] & 7) == InstanceCombatPoe2.LifePool && (m[13] & 0x80) != 0)
                    {
                        int at = 15;
                        if (InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int life) && life <= 0) _dead.Add(of);
                    }
                    else if (id == InstanceSkillsPoe2.ActionStartedId && (m[14] & 0x80) != 0 && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(15)) is var target && Monsters.Contains(target)
                        && !Monsters.Contains(of))
                        begun.Add((of == player, target));
                    else if (id == InstanceSkillsPoe2.ActionStartedId && of == player) Begun++;
                }
                foreach (var (own, target) in begun)
                {
                    if (own) { Begun++; if (_dead.Contains(target)) Unreleased++; }
                    else { MirageBegun++; if (_dead.Contains(target)) MirageUnreleased++; }
                }
            }
        }

        public HashSet<uint> Monsters = [];
    }

    static byte[] Step(int dx, int dy, (int X, int Y) at) => [0x00, (byte)InstanceMovementPoe2.DirectionMoveId, 0, .. InstanceMovementPoe2.DirectionMoveEcho(0, dx, dy, at.X, at.Y).Skip(13)];

    static object? Read(object of, string name) => of.GetType().GetField(name)?.GetValue(of);

    static Result Fight(int seed, double startSeen, int shots)
    {
        var dice = new Random(seed);
        var foes = Enumerable.Range(0, Foes).Select(i => SkillsWestWorldPoe2.Still(212 + i % 10 * 3, 185 + i / 10 * 6))
            .Select(m => m with { Object = m.Object with { Life = 2_000_000_000, Rarity = MonsterRarity.Normal }, LevelStats = new(82, 1000, 0, 0, 0, 0, 0) }).ToArray();
        var s = PresetWorldPoe2.Entered(PresetWorldPoe2.Named("lightning-arrow-mana"), 100, foes);
        s.PlayerClips = PresetWorldPoe2.Clips;
        (s.CombatRules, s.StunBar, s.GroundEffectsEnabled, s.StartSeenSeconds) = (true, true, true, startSeen);
        double clock = 0, longest = 0;
        s.SentAt = () => clock;
        for (double t = 0.05; t < 1; t += 0.05) { clock = t; s.Tick(t); }
        uint Skill(string effect) => (uint)WornStats.Call(s, "SocketedSkill", effect)!;
        uint arrow = Skill("LightningArrowPlayer"), barrage = Skill("BarragePlayer");
        var client = new Client(s.PlayerId, dice) { Monsters = [.. Enumerable.Range(0, Foes).Select(s.MonsterId)] };
        var alive = Enumerable.Repeat(true, Foes).ToArray();
        int taken = 0, atOnce = 0;      // a Barrage pressed before the shot leaves cuts it, by the client's own rule (InstanceSessionPoe2.ActionQueue.cs)
        string how = "", doing = "";
        HashSet<object> waiting = new(ReferenceEqualityComparer.Instance);
        // The server's work at this moment; it leaves when the work is done, which may take a while.
        double Work(double now, Func<double, IReadOnlyList<byte[]>> work)
        {
            now = Math.Max(now, clock);
            double takes = dice.Next(12) == 0 ? 0.02 + dice.NextDouble() * 0.15 : 0.001;
            clock = now + takes;
            var sent = work(now);
            if (sent.Count > 0) client.Send(clock, sent);
            longest = Math.Max(longest, ((System.Collections.ICollection)WornStats.Get(s, "_heldBack")!).Count > 0 ? (double)WornStats.Get(s, "_heldUntil")! - clock : 0);
            // Her arrows that wait for their release: one that is gone before its time was taken away.
            var there = ((System.Collections.IEnumerable)WornStats.Get(s, "_skillProjectiles")!).Cast<object>().Where(p => (bool)Read(p, "FromPlayer")!).ToHashSet(ReferenceEqualityComparer.Instance);
            if (waiting.Count(p => !there.Contains(p) && (double)Read(p, "Release")! > now) is > 0 and var gone && doing != "barrage") { taken += gone; how += $" {gone} by {doing} {waiting.Max(p => (double)Read(p, "Release")!) - now:0.000} s before;"; }
            waiting = [.. there.Where(p => (double)Read(p, "Release")! > now)];
            client.Until(clock);
            return clock;
        }
        void Kill(int i, double at) => s.Schedule(at, _ =>
        {
            if (!alive[i]) return [];
            alive[i] = false;
            WornStats.SetMonsterLife(s, i, 0);
            return [InstanceCombatPoe2.LifeUpdate(s.MonsterId(i), 0)];
        });
        double time = 1, use = 1;
        for (int shot = 0; shot < shots; use += 0.2 + dice.NextDouble() * 0.5)
        {
            for (; time < use; time += InstanceSessionPoe2.FrameMs / 1000.0)
            {
                while (s.PlayerDueAt(clock) is { } due && due < time && due > clock) { doing = "due"; Work(due, s.DueTick); }
                doing = "tick";
                time = Math.Max(time, Work(time, s.Tick));
                if (dice.Next(6) != 0) continue;
                var (dx, dy) = dice.Next(4) == 0 ? (0, 0) : ((int)(180 * Math.Cos(dice.Next(63) / 10.0)), (int)(180 * Math.Sin(dice.Next(63) / 10.0)));
                doing = $"step {dx},{dy}";
                time = Math.Max(time, Work(time, t => s.Handle(Step(dx, dy, s.Walk.Cell(t)), t)));
            }
            var near = Enumerable.Range(0, Foes).Where(i => alive[i]).ToList();
            if (near.Count == 0)
            {
                // All of them again.
                for (int i = 0; i < Foes; i++) { alive[i] = true; WornStats.SetMonsterLife(s, i, 2_000_000_000); }
                return Merge(new(client.Begun, client.MirageBegun, client.Unreleased, client.MirageUnreleased, taken, atOnce, longest, how), Fight(seed + 1000, startSeen, shots - shot));
            }
            int target = near[dice.Next(near.Count)];
            WornStats.Set(s, "_playerMana", 3000);
            var her = s.Walk.Cell(clock);
            doing = "barrage";
            if (dice.Next(7) == 0) Work(use, t => s.Handle(PresetWorldPoe2.UseAt(barrage, 10, 0), t));
            // Before the use, while it waits for the action in progress, with its answer, and until its contact.
            Kill(target, clock + (dice.Next(3) == 0 ? 0 : dice.NextDouble() * 0.6 - 0.05));
            if (dice.Next(4) == 0 && near.Count > 1) Kill(near.First(i => i != target), clock + dice.NextDouble() * 0.5);
            var foe = foes[target].Object;
            doing = "use";
            Work(use, t => s.Handle(PresetWorldPoe2.UseOn(arrow, s.MonsterId(target), foe.GridX - her.X, foe.GridY - her.Y), t));
            if (!alive[target]) atOnce++;
            doing = "release";
            if (dice.Next(3) != 0) Work(use + 0.02, t => s.Handle(SkillsWestWorldPoe2.Release, t));
            time = Math.Max(time, clock);
            shot++;
        }
        for (double end = time + 1; time < end; time += InstanceSessionPoe2.FrameMs / 1000.0) Work(time, s.Tick);
        return new(client.Begun, client.MirageBegun, client.Unreleased, client.MirageUnreleased, taken, atOnce, longest, how);
    }

    static Result Merge(Result a, Result b) => new(a.Shots + b.Shots, a.Mirages + b.Mirages, a.Unreleased + b.Unreleased, a.MirageUnreleased + b.MirageUnreleased, a.TakenAway + b.TakenAway,
        a.DeadAtOnce + b.DeadAtOnce, Math.Max(a.LongestWait, b.LongestWait), a.How + b.How);

    [Fact]
    public void No_shot_is_begun_and_not_released()
    {
        if (!Ready.Value) return;
        Result All(double startSeen) => Enumerable.Range(1, 4).Select(seed => Fight(seed, startSeen, 60)).Aggregate(Merge);
        var (before, now) = (All(0), All(0.035));
        output.WriteLine($"without the rule {before}");
        output.WriteLine($"with it {now}");
        Assert.True(before.Shots > 150 && now.Shots > 150, $"{before} {now}");
        Assert.True(before.Mirages > 20 && now.Mirages > 20, $"{before} {now}");
        Assert.True(before.Unreleased > 5, $"the fault is not met: {before}");
        Assert.Equal((0, 0, 0), (now.Unreleased, now.MirageUnreleased, now.TakenAway));
        Assert.InRange(now.LongestWait, 0.001, 0.036);
    }

    // Only messages wait: hits, deaths, experience and what falls are the same at every tick, and every message comes, in the same order.
    [Fact]
    public void The_wait_changes_nothing_but_when_the_messages_leave()
    {
        if (!Ready.Value) return;
        (List<string> States, List<string> Said, int Waits, int Killed) Play(double startSeen)
        {
            // Far and near, for one or more hits; each gives experience.
            var foes = Enumerable.Range(0, 120).Select(i => SkillsWestWorldPoe2.Still(206 + i * 37 % 60, 170 + i * 23 % 60))
                .Select((m, i) => m with { Level = 82, Object = m.Object with { Life = i % 3 == 0 ? 400_000u : 1u, Rarity = MonsterRarity.Normal }, LevelStats = new(82, 1000, 0, 100, 0, 0, 0) }).ToArray();
            var s = PresetWorldPoe2.Entered(PresetWorldPoe2.Named("lightning-arrow-mana"), 90, foes);
            s.PlayerClips = PresetWorldPoe2.Clips;
            (s.CombatRules, s.StunBar, s.GroundEffectsEnabled, s.StartSeenSeconds) = (true, true, true, startSeen);
            uint arrow = (uint)WornStats.Call(s, "SocketedSkill", "LightningArrowPlayer")!;
            var dice = new Random(5);
            List<string> states = [], said = [];
            int waits = 0;
            void Take(IReadOnlyList<byte[]> sent)
            {
                said.AddRange(sent.Select(Convert.ToHexString));
                if (((System.Collections.ICollection)WornStats.Get(s, "_heldBack")!).Count > 0) waits++;
                states.Add($"{s.Experience} {((System.Collections.ICollection)WornStats.Get(s, "_groundItems")!).Count} {string.Join(',', Enumerable.Range(0, foes.Length).Select(s.MonsterLife))}");
            }
            double next = 1;
            for (int frame = 5; frame < 2000; frame++)
            {
                double t = frame / 100.0;
                Take(s.Tick(t));
                if (t < next) continue;
                WornStats.Set(s, "_playerMana", 3000);
                if (Enumerable.Range(0, foes.Length).Where(i => s.MonsterLife(i) > 0).ToList() is not { Count: > 0 } alive) break;
                int target = alive[dice.Next(alive.Count)];
                var at = foes[target].Object;
                Take(s.Handle(PresetWorldPoe2.UseOn(arrow, s.MonsterId(target), at.GridX - 200, at.GridY - 200), t));
                // Every second target dies by the server's own way a moment after the answer (its hit, reward and loot), as by an arc of the shot before.
                if (dice.Next(2) == 0) s.Schedule(t + 0.01, now => s.MonsterLife(target) > 0 ? (IReadOnlyList<byte[]>)[.. (IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "DamageMonster", target, 2_000_000, now)!] : []);
                next = t + 0.5 + dice.NextDouble() * 0.2;
            }
            for (int frame = 2000; frame < 2020; frame++) Take(s.Tick(frame / 100.0));
            return (states, said, waits, Enumerable.Range(0, foes.Length).Count(i => s.MonsterLife(i) <= 0));
        }
        var (plain, held) = (Play(0), Play(0.035));
        output.WriteLine($"{held.Killed} killed, a wait at {held.Waits} moments, {held.Said.Count} messages, experience and items on the ground at last {string.Join(' ', held.States[^1].Split(' ')[..2])}");
        Assert.True(held.Killed > 20 && held.Waits > 0, $"{held.Killed} killed, {held.Waits} waits");
        Assert.NotEqual(held.States[0].Split(' ')[0], held.States[^1].Split(' ')[0]);      // there was experience
        Assert.Equal(plain.States, held.States);
        Assert.Equal(plain.Said, held.Said);
    }

    // The death waits behind the start and nothing is lost or overtakes.
    [Fact]
    public void A_target_that_dies_with_the_answer_dies_after_the_action_has_begun()
    {
        if (!Ready.Value) return;
        List<byte[]> Said(double startSeen, out List<int> counts)
        {
            var foe = SkillsWestWorldPoe2.Still(215, 200);
            var s = PresetWorldPoe2.Entered(PresetWorldPoe2.Named("lightning-arrow-mana"), 100, [foe with { Object = foe.Object with { Life = 1000 } }]);
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.StartSeenSeconds = startSeen;
            for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
            uint arrow = (uint)WornStats.Call(s, "SocketedSkill", "LightningArrowPlayer")!;
            List<byte[]> said = [.. s.Handle(PresetWorldPoe2.UseOn(arrow, s.MonsterId(0), 15, 0), 1)];
            var death = InstanceCombatPoe2.LifeUpdate(s.MonsterId(0), 0);
            s.Schedule(1.01, _ => { WornStats.SetMonsterLife(s, 0, 0); return [death]; });
            counts = [];
            foreach (double t in new[] { 1.01, 1.02, 1.03, 1.04 })
            {
                var sent = s.Tick(t);
                said.AddRange(sent);
                counts.Add(sent.Count(m => m.SequenceEqual(death)));
            }
            return said;
        }
        var plain = Said(0, out var at);
        var held = Said(0.035, out var later);
        Assert.Equal([1, 0, 0, 0], at);
        Assert.Equal([0, 0, 0, 1], later);
        Assert.Equal(plain.Select(Convert.ToHexString), held.Select(Convert.ToHexString));
    }
}
