using System.Globalization;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>When a player's flying attack strikes, with the Gateway's own wakes (a beat every 33 ms and the player's due work between two)
/// against the moment it touches the target. The client flies the projectile itself, by its row's ProjectileSpeed (Projectiles.datc64) times
/// 0.092 cells a second; a strike that waits for the next beat is not where the drawn arrow is.</summary>
[Collection(SharedState.Name)]
public sealed class ArrowArrivalPoe2Tests(ITestOutputHelper output) : IDisposable
{
    readonly bool _onBeats = InstanceSessionPoe2.ArrowsOnBeats;
    readonly bool _contactScale = InstanceSessionPoe2.ContactScale, _cells = InstanceSessionPoe2.ArrowCells, _ahead = InstanceSessionPoe2.ContactsAhead;
    public void Dispose() => (InstanceSessionPoe2.ArrowsOnBeats, InstanceSessionPoe2.ContactScale, InstanceSessionPoe2.ArrowCells, InstanceSessionPoe2.ContactsAhead)
        = (_onBeats, _contactScale, _cells, _ahead);

    const double Beat = InstanceSessionPoe2.FrameMs / 1000.0;
    const string Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1";
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static bool Ready => PresetWorldPoe2.Ready;

    static InstanceSessionPoe2 World(string skill, int away, Poe2Monsters.Variety? body = null)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill);
        Poe2Monster[] monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(200 + away, 200, 1_000_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal }) { Variety = body }];
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], 90, [new SavedGem(gem.Hash, 1, 0)], monsters);
        s.CombatRules = true;
        s.PlayerClips = PresetWorldPoe2.Clips;
        (s.CombatRandom, s.ChargeRandom) = (new Random(1), new Random(1));
        s.Arrange("wear", 0.01, Bow);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    // Aims that pass close beside a zombie (it is touched within 4 cells): the cells the client's stepper goes through (Poe2Projectiles.LineCells) come as near
    // as 4 (a miss) or 3.6 (a hit), while the rounded points of the straight way do the opposite.
    [Theory]
    [InlineData(33, 50, 5, false)]
    [InlineData(33, 60, -6, false)]
    [InlineData(39, 60, 5, true)]
    [InlineData(39, 60, -5, true)]
    public void An_arrow_strikes_only_what_the_cells_of_its_way_touch(int away, int x, int y, bool touches)
    {
        const string Skill = "LightningArrowPlayer";
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == Skill)) return;
        bool Strikes(bool cells)
        {
            InstanceSessionPoe2.ArrowCells = cells;
            var s = World(Skill, away, ItemWorldPoe2.ZombieBody);
            s.Tick(0.99);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), x, y), 1);
            s.Handle(LetGo, 1.01);
            for (double t = 1.02; t < 2.5; t += 0.01) s.Tick(t);
            return s.MonsterLife(0) < 1_000_000_000;
        }
        Assert.Equal(touches, Strikes(true));
        Assert.Equal(!touches, Strikes(false));
    }

    // Drawn in our client, 29 Dec, 1.0.1, two starts: the cell a Ranger's arrow is first in, from her own. Her class's contacts are scaled by 0.9.
    [Theory]
    [InlineData(-30, 0, -7, 0, false)]
    [InlineData(-30, 0, -6, 0)]
    [InlineData(30, 0, 6, 0)]
    [InlineData(0, 30, 0, 6)]
    [InlineData(0, -30, 0, -6)]
    [InlineData(-30, -6, -6, -1)]
    [InlineData(-30, -7, -6, -1)]
    [InlineData(-30, -9, -6, -2)]
    public void An_arrow_starts_where_her_class_holds_the_bow(int dx, int dy, int x, int y, bool scaled = true)
    {
        InstanceSessionPoe2.ContactScale = scaled;
        const string Skill = "LightningArrowPlayer";
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == Skill)) return;
        var s = World(Skill, 90);
        s.Tick(0.99);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), dx, dy), 1);
        for (double t = 1.01; t < 2.5 && s.LastRelease is null; t += 0.01) s.Tick(t);
        var cell = s.LastRelease!.Value.Release.SpawnCell;
        Assert.Equal((x, y), (cell.X - 200, cell.Y - 200));
    }

    /// <summary>The lab reads when a projectile left and when it struck from the server's trace, a spell's as an arrow's.</summary>
    [Theory]
    [InlineData("LightningArrowPlayer")]
    [InlineData("FireballPlayer")]
    [InlineData("FrostboltPlayer")]
    [InlineData("EssenceDrainPlayer")]
    public void The_trace_names_each_shot_and_its_hit(string skill)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        var s = World(skill, 30);
        List<string> trace = [];
        s.MonsterTrace = trace.Add;
        s.Tick(0.999);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), 1);
        s.Handle(LetGo, 1.0001);
        for (double t = 1; t < 4; t += 0.005) s.Tick(t);
        int shot = trace.FindIndex(l => l.StartsWith($"lab-shot {skill} actor {InstanceSessionPoe2.DefaultPlayerId} late ", StringComparison.Ordinal));
        int hit = trace.FindIndex(l => l.StartsWith($"lab-hit {s.MonsterId(0)} by {skill} actor {InstanceSessionPoe2.DefaultPlayerId} from ", StringComparison.Ordinal));
        Assert.True(shot >= 0 && hit > shot, string.Join("\n", trace));
    }

    // When the target loses life: by a tick every tenth of a millisecond (step null), or woken as the Gateway's frame loop is.
    static double? Strikes(string skill, int away, double phase, bool gateway)
    {
        var s = World(skill, away);
        uint id = InstanceGemsPoe2.GemSkillId(0);
        double at = 1, before = s.MonsterLife(0), beat = at + phase, ran = double.NegativeInfinity, t = at;
        s.Tick(at - 0.001);
        s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(0), 200 + away, 200), at);
        s.Handle(LetGo, at + 0.0001);
        while (t < at + 4)
        {
            if (!gateway) s.Tick(t += 0.0001);
            else if (s.PlayerDueAt(t) is { } due && due > ran && due < beat) { t = ran = Math.Max(t, due); s.DueTick(t); }
            else { t = ran = beat; beat += Beat; s.Tick(t); }
            if (s.MonsterLife(0) < before) return t;
        }
        return null;
    }

    [Theory]
    [InlineData("MeleeBowPlayer", 30)]
    [InlineData("LightningArrowPlayer", 30)]
    [InlineData("LightningArrowPlayer", 60)]
    [InlineData("IceShotPlayer", 30)]
    [InlineData("IceShotPlayer", 60)]
    [InlineData("ElectrocutingArrowPlayer", 30)]
    [InlineData("PoisonBurstArrowPlayer", 45)]
    public void An_arrow_strikes_when_it_touches_and_not_at_the_next_beat(string skill, int away)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        InstanceSessionPoe2.ArrowsOnBeats = false;
        double touch = Assert.NotNull(Strikes(skill, away, 0, gateway: false));
        var late = new List<double>();
        foreach (double phase in new[] { 0.001, 0.008, 0.015, 0.022, 0.029 })
            late.Add((Assert.NotNull(Strikes(skill, away, phase, gateway: true)) - touch) * 1000);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{skill} {away}: touches {(touch - 1) * 1000:0.0} ms after the use; by the Gateway's wakes {string.Join(", ", late.Select(l => l.ToString("+0.0;-0.0", CultureInfo.InvariantCulture)))} ms"));
        // Never before the touch (a tenth is this test's own tick), and at most one step of the flight after it: the server looks every half
        // cell, which the slowest of these arrows (ProjectileSpeed 3260) flies in 1.67 ms.
        Assert.All(late, l => Assert.InRange(l, -0.2, 0.5 / (3260 * 0.092) * 1000 + 0.1));
    }

    // Recorded on the official server, 28 Dec, 1.0.1: 633 hits came -7 to 26 ms after the drawn arrow's touch, which the client makes with a beat's frame.
    [Theory]
    [InlineData("LightningArrowPlayer", 19)]
    [InlineData("LightningArrowPlayer", 30)]
    [InlineData("IceShotPlayer", 45)]
    public void An_arrow_made_on_a_beat_strikes_on_the_beat_after_its_touch(string skill, int away)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        InstanceSessionPoe2.ArrowsOnBeats = true;
        double touch = Assert.NotNull(Strikes(skill, away, 0, gateway: false));
        var late = new List<double>();
        foreach (double phase in new[] { 0.001, 0.008, 0.015, 0.022, 0.029 })
        {
            double strikes = Assert.NotNull(Strikes(skill, away, phase, gateway: true)), beats = (strikes - 1 - phase) / Beat;
            Assert.Equal(Math.Round(beats), beats, 4);
            late.Add((strikes - touch) * 1000);
        }
        output.WriteLine(string.Join(", ", late.Select(l => l.ToString("0.0", CultureInfo.InvariantCulture))));
        // Up to one beat until it flies, up to one until its touch is seen.
        Assert.All(late, l => Assert.InRange(l, -0.2, 2 * Beat * 1000 + 0.2));
        Assert.Contains(late, l => l > 10);
    }

    // Seen in our client, 29 Dec, 1.0.1: a press that waited for the last attack to end goes out with a beat, into the frame that beat ends, so the client is a beat ahead with it
    // and makes the arrow that much sooner. From the start of the frame that takes the action in, the pressed one's and the waited one's take as long.
    // With the answers in the beat a pressed one goes into the frame under way too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_arrow_leaves_as_long_after_the_frame_its_action_goes_into_pressed_or_waited(bool inBeat)
    {
        const string Skill = "LightningArrowPlayer";
        if (!PresetWorldPoe2.Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == Skill)) return;
        InstanceSessionPoe2.ArrowsOnBeats = true;
        var s = World(Skill, 30);
        var clock = new Poe2FrameClock(0.991);
        s.FramesReach = () => clock.WorldEnd;
        List<double> shots = [], actions = [], begins = [];
        double t = 0.991, beat = 0.991 + Beat, ran = double.NegativeInfinity;
        s.MonsterTrace = l => { if (l.StartsWith($"lab-shot {Skill} ", StringComparison.Ordinal)) shots.Add(t); };
        void Note(IEnumerable<byte[]> sent, double begin) { if (sent.ToList().Any(m => m is [0x01, 0xc8 or 0xda, 0, 0, 0x10, 0, ..])) { actions.Add(t); begins.Add(begin); } }
        s.Tick(t);
        t = inBeat ? beat : 1.005;
        var use = PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200);
        var first = (inBeat ? s.AnswerInBeat(use, t) : s.Handle(use, t)).ToList();
        actions.Add(t);
        if (inBeat)
        {
            begins.Add(clock.WorldEnd);
            s.AnswerInBeat(LetGo, t);
            ran = t;
            s.Tick(t);
            clock.End(t);
            beat += Beat;
        }
        else
        {
            clock.Flush(t, first);
            begins.Add(clock.WorldEnd - 0.001);       // a frame of its own
            clock.Flush(t += 0.004, s.Handle(LetGo, t).ToList());
        }
        bool pressed = false;
        while (shots.Count < 2 && t < 6)
        {
            if (!pressed && t > 1.6)      // while the first attack still runs
            {
                pressed = true;
                clock.Flush(t, s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), t).ToList());
                clock.Flush(t, s.Handle(LetGo, t).ToList());
            }
            // The second action goes out with a beat, as the ones seen: its own due time is let pass.
            if (s.PlayerDueAt(t) is { } due && due > ran && due < beat && !(shots.Count == 1 && actions.Count == 1))
            {
                t = ran = Math.Max(t, due);
                var sent = s.DueTick(t).ToList();
                clock.Flush(t, sent);
                Note(sent, clock.WorldEnd - 0.001);
                continue;
            }
            t = ran = beat;
            beat += Beat;
            Note(s.Tick(t), clock.WorldEnd);         // the frame under way
            clock.End(t);
        }
        output.WriteLine($"actions {string.Join(", ", actions)}; shots {string.Join(", ", shots)}");
        Assert.Equal((2, 2), (shots.Count, actions.Count));
        Assert.InRange(shots[0] - begins[0] - (shots[1] - begins[1]), -0.0025, 0.0025);
    }

    // An action answered in the beat goes into the frame that beat ends, and the client plays that whole frame with it: a spell's release and a blow's hit come a beat
    // sooner after the start that went out than those of an action with a frame of its own, as an arrow's do.
    [Theory]
    [InlineData("LightningArrowPlayer", 30, Bow)]
    [InlineData("FireballPlayer", 26, null)]
    [InlineData("BoneshatterPlayer", 8, "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1")]
    public void A_spell_and_a_blow_answered_in_the_beat_come_as_much_sooner_as_the_client_is_ahead(string skill, int away, string? weapon)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        InstanceSessionPoe2.ArrowsOnBeats = true;
        double After(bool inBeat, bool ahead)
        {
            InstanceSessionPoe2.ContactsAhead = ahead;
            var s = World(skill, away);
            if (weapon is not null && weapon != Bow) s.Arrange("wear", 0.02, weapon);
            var clock = new Poe2FrameClock(0.991);
            s.FramesReach = () => clock.WorldEnd;
            const double start = 0.991 + Beat;
            double t = start, came = double.NaN;
            s.MonsterTrace = l => { if (double.IsNaN(came) && (l.StartsWith($"lab-shot {skill}", StringComparison.Ordinal) || l.StartsWith("lab-hit ", StringComparison.Ordinal))) came = t; };
            s.Tick(0.991);
            var use = PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 200 + away, 200);
            var sent = (inBeat ? s.AnswerInBeat(use, t) : s.Handle(use, t)).ToList();
            Assert.Contains(sent, m => m is [0x01, 0xc8, ..]);
            if (inBeat) s.AnswerInBeat(LetGo, t); else s.Handle(LetGo, t);
            for (int k = 1; k < 2500 && double.IsNaN(came); k++) { t = start + k / 1000.0; s.Tick(t); }
            output.WriteLine($"{skill} in the beat {inBeat} ahead {ahead}: {1000 * (came - start):0} ms");
            return came - start;
        }
        double own = After(false, true);
        Assert.InRange(own - After(true, true), Beat - 0.0025, Beat + 0.0025);
        if (weapon != Bow) Assert.InRange(own - After(true, false), -0.0015, 0.0015);      // before: a beat late
    }

    // Held, with the answers in the beat: the next action's time is up between two beats and it goes out with the second, so its start lies up to a beat before that. The
    // client plays both from the start of a frame: from the sending on, the second takes as long as the first (seen in our client, 29 Dec, 1.0.1: Fireball's contact drawn
    // 569 to 585 ms after every start that went out, pressed or held).
    [Theory]
    [InlineData("LightningArrowPlayer", 30, Bow)]
    [InlineData("FireballPlayer", 26, null)]
    [InlineData("BoneshatterPlayer", 8, "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1")]
    public void Held_in_the_beat_the_next_action_comes_as_long_after_its_start_as_the_first(string skill, int away, string? weapon)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        (InstanceSessionPoe2.ArrowsOnBeats, InstanceSessionPoe2.ContactsAhead) = (true, true);
        var s = World(skill, away);
        if (weapon is not null && weapon != Bow) s.Arrange("wear", 0.02, weapon);
        var clock = new Poe2FrameClock(0.991);
        s.FramesReach = () => clock.WorldEnd;
        double t = 0.991;
        List<double> starts = [], came = [];
        s.MonsterTrace = l =>
        {
            if (starts.Count > came.Count && (l.StartsWith($"lab-shot {skill}", StringComparison.Ordinal) || weapon is not null && weapon != Bow && l.StartsWith("lab-hit ", StringComparison.Ordinal))) came.Add(t);
        };
        s.Tick(t);
        for (int beat = 1; beat < 200 && came.Count < 4; beat++)
        {
            t = 0.991 + beat * Beat;
            List<byte[]> sent = beat == 1 ? [.. s.AnswerInBeat(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 200 + away, 200), t)] : [];
            sent.AddRange(s.Tick(t));
            if (sent.Any(m => m is [0x01, 0xc8 or 0xda, 0, 0, 0x10, 0, ..])) starts.Add(t);
            clock.End(t);
        }
        var took = came.Zip(starts, (c, b) => 1000 * (c - b)).ToList();
        output.WriteLine($"{skill}: {string.Join(", ", took.Select(x => $"{x:0}"))} ms");
        Assert.Equal(4, took.Count);
        Assert.All(took, x => Assert.InRange(x - took[0], -2.5, 2.5));
    }
}
