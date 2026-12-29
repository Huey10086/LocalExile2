using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Executioner's soldiers. Recorded on the official server, 28 Dec, 1.0.1, in ONE fight: they are not called by his taunt. At eleven shares of his life some
/// appear on the walls round the arena, on the places its room has for them (0.0 cells off, 49 of 49), hidden and unhurtable. Those with a shield leap in when they have
/// risen; those with two axes cheer there until his taunt's <c>summon</c>, at which all of them leap in together; those with a crossbow stay, shoot at
/// her when she is near, and leap in after his death. From where they land they are monsters like any other.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static readonly string[] BossPlaceTypes = ["Metadata/Monsters/GuillotineExecutioner/Objects/MeleeMercSpawner",
        "Metadata/Monsters/GuillotineExecutioner/Objects/RangedMercSpawner", "Metadata/Monsters/GuillotineExecutioner/Objects/ExecutionerBossTargetMarkerSerialized"];

    /// <summary>The places of a level that its bosses' fights use (<see cref="BossMarkers"/>). The client gets none of them (their .ot: server_only).</summary>
    public static IReadOnlyList<Poe2Areas.PlacedObject> BossPlaces(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        [.. objects.Where(o => IsBossMarker(o.Type) || BossPlaceTypes.Any(t => o.Type.StartsWith(t, StringComparison.Ordinal)))];

    internal enum BalconyKind { Shield, Axes, Crossbow }

    // Who stands on a wall: no decision of its own, no target, no damage.
    private readonly HashSet<int> _onBalconies = [];

    /// <summary>Whether the k-th monster waits on a wall of the arena (tests).</summary>
    public bool OnBalcony(int k) { lock (_lock) return _onBalconies.Contains(k); }

    private sealed class BalconyCrew
    {
        public readonly Dictionary<int, Waiting> Waits = [];
        public sealed class Waiting
        {
            public BalconyKind Kind;
            public (int X, int Y) Cell;
            public double FreeAt, TauntAt;
            public bool Called;
        }
    }

    /// <summary>Within how long after the share of life they appear: 48 of 49 came 0.03 to 0.52 s after it.</summary>
    private const double AppearFirst = 0.03, AppearLast = 0.52;

    // From taunt to taunt (all within a frame of it).
    private const double AxesTauntEvery = 3.70, CrossbowTauntEvery = 3.52;

    // The crossbow's shots began with her 75 to 108 cells away (10 of 10). Twice it cheered though she was 92 and 100 away; why is not known.
    private const double SnipeCells = 108;

    // How long after his death those on the walls come down (once: 4.98 s).
    private const double ComeDownAfter = 4.98;

    private const double CrewTick = 0.066;

    // What the client's hidden_monster buff and the hidden type's own stats are for the client (all eight go to 0 as they leap): base_cannot_be_damaged,
    // base_cannot_be_stunned, is_hidden_monster, cannot_be_stunned, ignored_by_enemy_target_selection, cannot_be_stunned_by_spells, ..._by_attacks, cannot_be_damaged.
    private static uint[] HiddenStats => [136, 715, InstanceCombatPoe2.IsHiddenMonster, 1175, 5959, 6818, 6819, 17885];

    /// <summary>Whether a helper comes with its hidden buff and loses it in the frame of its leap (env <c>Game_POE2_HELPERS_HIDDEN_BUFF=0</c> turns it off). Recorded on the official server
    /// (28 Dec 2026, 1.0.1): of every kind, those that leapt lost buff 2 between the stance and the stats, and none was given it by a message, so it is in the creation record. Which buff it is the recording does not
    /// say; <c>hidden_monster</c> is inferred: it carries the stats that go to 0 with it.</summary>
    public static bool HelpersHiddenBuff { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HELPERS_HIDDEN_BUFF") != "0";
    private const ushort HelperHiddenNumber = 2;
    private Poe2Buffs.Buff? HelperHidden => HelpersHiddenBuff ? Buffs.Find("hidden_monster") : null;

    internal IEnumerable<byte[]> BalconyHelpersCome(BossContextPoe2 b, IReadOnlyList<(BalconyKind Kind, string Variety, int Count)> who, double now)
    {
        foreach (var (kind, variety, count) in who)
            for (int n = 0; n < count; n++)
                b.Schedule(now + AppearFirst + _random.NextDouble() * (AppearLast - AppearFirst), t => b.Life > 0 ? AppearsOnBalcony(b, kind, variety, t) : []);
        return [];
    }

    private List<byte[]> AppearsOnBalcony(BossContextPoe2 b, BalconyKind kind, string variety, double now)
    {
        if (DormantOf(variety) is not [var k, ..]) return [];
        var crew = b.Keeps<BalconyCrew>();
        var places = b.Markers(kind == BalconyKind.Crossbow ? "/RangedMercSpawner" : "/MeleeMercSpawner", ArenaCells);
        var free = places.Where(p => crew.Waits.All(w => w.Value.Cell != p || !_onBalconies.Contains(w.Key))).ToList();
        // A room without those places: at his side, as before.
        if (free.Count == 0) return [.. b.Summon(variety, 1, b.Cell(now), 12, now)];
        var cell = free[_random.Next(free.Count)];
        var plain = CurrentObject(k);
        _addObjects[k] = plain with { ExtraStats = [.. plain.ExtraStats, .. HiddenStats.Select(s => (s, 1))], Buffs = HelperHidden is { } hidden ? [(HelperHiddenNumber, hidden)] : [] };
        var rising = BornActing(k, cell, BossBasicActionsPoe2.SkillId("Emerge"), ActingPoe2.EmergeRow, emergeDelay: 0);
        var sent = WakeDormant(k, cell, now, emerge: false, rising).ToList();
        _addObjects[k] = plain with { GridX = cell.X, GridY = cell.Y };
        NoteWoken(b.Index, k);
        _onBalconies.Add(k);
        _monsterStates[k].Aggro = false;
        double rises = EmergeSeconds(k);
        // What it does next comes in the frame in which the rise ends: 1.023 s after the creation, 48 of 48 (the 49th was called while it rose).
        if (LeapsWithinUpdate) rises = Math.Ceiling(rises * 1000 / FrameMs) * FrameMs / 1000;
        sent.AddRange(PlayBasicAction(k, "Emerge", now, rises).Where(m => rising is null || !IsActionStart(m)));
        var w = crew.Waits[k] = new() { Kind = kind, Cell = cell, FreeAt = now + rises, TauntAt = now + rises };
        Watch(now + rises);
        return sent;

        void Watch(double at) => b.Schedule(at, t =>
        {
            if (!_onBalconies.Contains(k) || !MonsterAlive(k)) return [];
            List<byte[]> did = [];
            if (t >= w.FreeAt - 1e-6) did = WaitingActs(b, k, w, t);
            if (_onBalconies.Contains(k)) Watch(t + CrewTick);
            return did;
        });
    }

    private const double ArenaCells = 250;

    /// <summary>Whether a helper's leap is told as recorded (env <c>Game_POE2_LEAPS_WITHIN_UPDATE=1</c>; off until our client has been seen with it): in the frame in which its rise
    /// ends, each message at its step of the helper's own update. Recorded on the official server (28 Dec 2026, 1.0.1), all 22 leaps ordered in that frame: phase 10, the order at step
    /// 0, stance and stats at 8, 0x1ca at 9. (Those he calls have his taunt as the cause; here they are told in the same way.)</summary>
    public static bool LeapsWithinUpdate { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LEAPS_WITHIN_UPDATE") == "1";
    private const byte OwnActionPhase = 10;

    private List<byte[]> WaitingActs(BossContextPoe2 b, int k, BalconyCrew.Waiting w, double now)
    {
        if (w.Kind == BalconyKind.Shield || w.Called) return LeapsIn(b, k, w, now);
        if (w.Kind == BalconyKind.Crossbow && b.Life > 0 && _playerLife > 0 && Distance(w.Cell, Walk.Cell(now)) <= SnipeCells) return Snipes(k, w, now);
        if (now < w.TauntAt - 1e-6 || KitSkillId(k, "EASInfectedMercArenaTaunt") is not { } taunt) return [];
        w.TauntAt = now + (w.Kind == BalconyKind.Axes ? AxesTauntEvery : CrossbowTauntEvery);
        w.FreeAt = now + (AnimationClips.KeyLengthMs(Stanced(k, "Taunt"), "Taunt") ?? 1500) / 1000.0;
        // (Aimed at itself, and it names itself.)
        return [InstanceSkillsPoe2.ActionStarted(MonsterId(k), w.Cell.X, w.Cell.Y, w.Cell.X, w.Cell.Y, taunt, MonsterActionFlags, MonsterId(k), NextActionSequence(MonsterId(k)))];
    }

    // His taunt's summon: whoever waits with axes leaps in this frame; one that still taunts when that is over. (One that was still rising with a shield left at once too, 3 of 3.)
    internal List<byte[]> BalconyCalled(BossContextPoe2 b, double now)
    {
        var sent = new List<byte[]>();
        foreach (var (k, w) in b.Keeps<BalconyCrew>().Waits)
        {
            if (w.Kind == BalconyKind.Crossbow || !_onBalconies.Contains(k) || !MonsterAlive(k)) continue;
            w.Called = true;
            if (w.Kind == BalconyKind.Shield || now >= w.FreeAt - 1e-6) sent.AddRange(LeapsIn(b, k, w, now));
        }
        return sent;
    }

    /// <summary>Whether one with two axes waits for his call.</summary>
    internal bool BalconyWaits(BossContextPoe2 b) => b.Keeps<BalconyCrew>().Waits.Any(w => w.Value.Kind == BalconyKind.Axes && !w.Value.Called && _onBalconies.Contains(w.Key) && MonsterAlive(w.Key));

    internal void BalconiesAfterDeath(BossContextPoe2 b, double now) => b.Schedule(now + ComeDownAfter, t =>
    {
        var sent = new List<byte[]>();
        foreach (var (k, w) in b.Keeps<BalconyCrew>().Waits)
        {
            if (!_onBalconies.Contains(k) || !MonsterAlive(k)) continue;
            sent.AddRange(SetMonsterState(k, "boss_dead", 1));
            w.Called = true;        // when its action is over
        }
        return sent;
    });

    // From the wall to one of the arena's places for it: the nearest or the next (all of the called ones within a cell of such a place, those that leap by
    // themselves 2 to 6 cells off), never nearer than the skill's least distance.
    private List<byte[]> LeapsIn(BossContextPoe2 b, int k, BalconyCrew.Waiting w, double now)
    {
        const double Least = 30;    // leap_slam_minimum_distance
        var ends = b.Markers("/ExecutionerBossTargetMarkerSerialized", ArenaCells).Where(p => Distance(p, w.Cell) >= Least).OrderBy(p => Distance(p, w.Cell)).Take(2).ToList();
        var to = ends.Count > 0 ? ends[_random.Next(ends.Count)] : BossToward(w.Cell, b.Spawn, Math.Min(45, Distance(w.Cell, b.Spawn)));
        if (w.Kind == BalconyKind.Shield && !w.Called)
            for (int n = 0; n < 8; n++)
            {
                double way = _random.NextDouble() * 2 * Math.PI, off = 2 + _random.NextDouble() * 4;
                (int X, int Y) near = ((int)Math.Round(to.X + Math.Cos(way) * off), (int)Math.Round(to.Y + Math.Sin(way) * off));
                if (WalkableCell(near.X, near.Y) && Distance(near, w.Cell) >= Least) { to = near; break; }
            }
        to = StandingCell(k, to, now);
        if (KitSkillId(k, "ExecutionerMinionLeapSlam") is not { } leap) return [];
        _onBalconies.Remove(k);
        ushort sequence = NextActionSequence(MonsterId(k));
        var sent = new List<byte[]> { InstanceSkillsPoe2.ActionStarted(MonsterId(k), w.Cell.X, w.Cell.Y, to.X, to.Y, leap, BeginsAfterStance ? (ushort)0 : MonsterActionFlags, null, sequence) };
        // Created unarmed (its type's own stance): with weapons in its hands from here on. Without it the client goes on with sword_unarmed clips.
        if (w.Kind != BalconyKind.Crossbow) sent.AddRange(TellStance(k, w.Kind == BalconyKind.Shield ? 5 : 4));
        if (HelperHidden is not null) sent.Add(InstanceBuffsPoe2.RemoveBuff(MonsterId(k), HelperHiddenNumber));
        sent.Add(InstanceCombatPoe2.StatsUpdate(MonsterId(k), [.. HiddenStats.Select(s => (s, 0))]));
        if (BeginsAfterStance) sent.Add(InstanceSkillsPoe2.ActionBegins(MonsterId(k)));
        // The order as its rise ends within its update, and only then the stance: a stance deletes an order that still waits (0x142232390).
        if (LeapsWithinUpdate)
            for (int n = 0; n < sent.Count; n++)
                InstanceSkillsPoe2.During(sent[n], MonsterId(k), OwnActionPhase, (ushort)(n == 0 ? 0 : n == sent.Count - 1 && BeginsAfterStance ? 9 : 8));
        string clips = Stanced(k, "Emerge2");
        double Event(string name, double otherwise) => AnimationClips.KeyEventMs(clips, "Emerge2", name) is [var ms, ..] ? ms / 1000.0 : otherwise;
        double leaves = Event("leave_ground", 0.266), lands = Event("hit_ground", 0.999), over = (AnimationClips.KeyLengthMs(clips, "Emerge2") ?? 1466) / 1000.0;
        var s = _monsterStates[k];
        (s.FreeAt, s.NextDecision, s.Aggro, s.SwingSequence) = (now + over, now + over, false, sequence);
        TurnsTo(k, to.X - w.Cell.X, to.Y - w.Cell.Y);
        Schedule(now + leaves, t => { if (MonsterAlive(k) && !_dormant[k]) s.Walk.Glide(to, t, now + lands); return []; });
        return sent;
    }

    // GTInfectedMercIncendiaryBolt: at the clip's second contact the bolt flies to where she is then and bursts there, and leaves burning ground
    // (seven shots: the burst after 0.23 to 0.56 s, 173 to 203 cells a second).
    private List<byte[]> Snipes(int k, BalconyCrew.Waiting w, double now)
    {
        const double BoltCellsPerSecond = 185, BurstCells = 11;
        if (KitSkillId(k, "GTInfectedMercIncendiaryBolt") is not { } shot || KitSkillId(k, "MPWInfectedMercIncendiaryBolt") is not { } bolt) return [];
        string clips = Stanced(k, "PowerShot");
        double fires = AnimationClips.KeyEventMs(clips, "PowerShot", "contact") is [.., var ms] ? ms / 1000.0 : 1.892;
        w.FreeAt = now + (AnimationClips.KeyLengthMs(clips, "PowerShot") ?? 2900) / 1000.0;
        var her = Walk.Cell(now);
        ushort sequence = NextActionSequence(MonsterId(k));
        _monsterStates[k].SwingSequence = sequence;
        var move = _monsters[k].Kit?.Moves.FirstOrDefault(m => m.Effect == "MPWInfectedMercIncendiaryBolt");
        Schedule(now + fires, t =>
        {
            if (!MonsterAlive(k) || !_onBalconies.Contains(k)) return [];
            var at = Walk.Cell(t);
            double bursts = t + Distance(w.Cell, at) / BoltCellsPerSecond;
            if (move is not null)
            {
                KitCircle(k, ImpactOf(move), at, BurstCells, (move.Damage.Min, Math.Max(move.Damage.Min, move.Damage.Max)), bursts, needsAlive: true);
                if (move.Ground is { } ground && GroundEffectsEnabled && BossGroundSpec(ground.AsBossSkill(), at, move.Damage, $"kit:{k}:{ground.Id}") is { } burning)
                    Schedule(bursts, g => MonsterAlive(k) ? AddGround(burning, g) : []);
            }
            Schedule(bursts, g => MonsterAlive(k) && KitSkillId(k, "GAInfectedMercIncendiaryBoltImpact") is { } burst ? [Part(burst, at)] : []);
            return [Part(bolt, at, InstanceSkillsPoe2.ProjectileHeight(125.78))];
        });
        return [InstanceSkillsPoe2.ActionStarted(MonsterId(k), w.Cell.X, w.Cell.Y, her.X, her.Y, shot, MonsterActionFlags, PlayerId, sequence)];

        byte[] Part(uint skill, (int X, int Y) at, int? height = null) =>
            InstanceSkillsPoe2.TriggeredAction(MonsterId(k), skill, NextActionSequence(MonsterId(k)), at.X, at.Y, TriggeredPartFlags, height: height);
    }

    private uint? KitSkillId(int k, string effect) => _monsters[k].Kit?.SkillIds.TryGetValue(effect, out uint id) == true ? id : null;
}
