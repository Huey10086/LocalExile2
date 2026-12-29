using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What bursts out of a fungal mushroom, by the client's data of its daemon: FungalMineExplodeBoss (the hit) and FungalMineCaustic (the ground).</summary>
public sealed record FungalBurstPoe2((int Min, int Max) Damage, double RadiusCells, double GroundSeconds, double ChaosPerSecond)
{
    /// <summary>The ground's radius: its skill names none. Recorded twice: its buff held her at 16.7 cells and had let her go at 22.4; its art's own radius is 185 (18.5 cells).</summary>
    public const double GroundCells = 18.5;

    /// <summary>By the daemon's skills at the area's level; null when the data lacks one of them.</summary>
    public static FungalBurstPoe2? Of(Poe2MonsterSkills.Entry? daemon, int level)
    {
        if (daemon?.Skills.FirstOrDefault(s => s.Id == "FungalMineExplodeBoss") is not { Spell: { } spell, Geometry: { } shape } blast
            || daemon.Skills.FirstOrDefault(s => s.Id == "FungalMineCaustic") is not { } caustic || Poe2MonsterSkills.DotOf(caustic, level) is not { } dot) return null;
        double share = Math.Max(0.1, 1 + blast.Stat("active_skill_area_of_effect_radius_+%_final") / 100.0);
        return new(Poe2MonsterSkills.SpellHit(spell, 0, level), shape.Radius * share, dot.Seconds, dot.PerSecond);
    }
}

/// <summary>
/// The fungal mushrooms of the Grim Tangle (FungalBurstSpawner) and the fourteen pits of the Rotten Druid's swamp (Agents/docs/poe2-act1-bosses.md, "The fungal
/// mushrooms"). Recorded on the official server, 28 Dec, 1.0.1: one bursts when she comes within some 14 cells, sets off its neighbours, and what comes out of it
/// (a daemon) strikes round itself and leaves a chaos ground. The pits went off with the druid's slam. None came back while she was there.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether they burst (env <c>Game_POE2_FUNGAL_BURSTS</c>, on unless "0").</summary>
    public static bool FungalBursts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FUNGAL_BURSTS") != "0";

    public const string FungalSpawner = "Metadata/Monsters/FungusZombie/FungalBurstMushrooms/FungalBurstSpawner", FungalPit = FungalSpawner + "FungusBehemothPit",
        FungalDaemon = "Metadata/Monsters/Daemon/FungalBurstDaemon";

    /// <summary>What bursts out of one here; null: the area has none.</summary>
    public FungalBurstPoe2? FungalBurst { get; init; }

    // Seven first ones burst with her 12.8 to 14.3 cells off.
    internal const double FungalNear = 14;
    // The links of a chain: 8.0 to 14.1 cells; 15.3 did not. After 0.33 s from one mushroom to the next, 0.16 to 0.36 (0.27 in the middle) from pit to pit.
    internal const double FungalChain = 14.5, FungalChainSeconds = 0.33, PitChainSeconds = 0.27;
    // After the burst: the daemon at 0.03 s, its blow triggered at 0.83 and felt 0.06 later, its ground at 0.93; it goes after 4.8. A pit is hidden 1.02 s after its burst.
    internal const double FungalDaemonComes = 0.03, FungalStrikes = 0.83, FungalFelt = 0.06, FungalGround = 0.93, FungalDaemonStays = 4.8, PitHides = 1.02;
    // The pits' clip in the recording: row 3 at half speed.
    private const int PitClip = 3;
    private const float PitClipSpeed = 0.5f;

    private readonly HashSet<int> _burst = [];

    private bool IsFungal(int i) => _objects[i].TypePath is FungalSpawner or FungalPit;

    private IEnumerable<byte[]> FungalTick(double now)
    {
        if (!FungalBursts || FungalBurst is null || _playerLife <= 0) return [];
        var her = Walk.Cell(now);
        // Only the mushrooms: she passed pits at 17.7 cells and more, never nearer, so whether nearness sets one off is not known.
        List<byte[]>? sent = null;
        for (int i = 0; i < _objects.Length; i++)
            if (_objects[i].TypePath == FungalSpawner && !_burst.Contains(i) && Distance((_objects[i].GridX, _objects[i].GridY), her) <= FungalNear) (sent ??= []).AddRange(Bursts(i, now));
        return sent ?? [];
    }

    /// <summary>The druid's slam sets off the pits. What lights the first ones is not known; those of the recording were the one nearest to her and the two within
    /// 15 cells of it, all in one frame, which is the rule here (ours). The others follow by the chain.</summary>
    internal IEnumerable<byte[]> PitsBurst(double now)
    {
        if (!FungalBursts || FungalBurst is null) return [];
        var her = Walk.Cell(now);
        int[] left = [.. Enumerable.Range(0, _objects.Length).Where(i => _objects[i].TypePath == FungalPit && !_burst.Contains(i))];
        if (left.Length == 0) return [];
        int first = left.MinBy(i => Distance((_objects[i].GridX, _objects[i].GridY), her));
        return [.. left.Where(i => ObjectsApart(first, i) <= 15).ToList().SelectMany(i => Bursts(i, now))];
    }

    private double ObjectsApart(int i, int j) => Distance((_objects[i].GridX, _objects[i].GridY), (_objects[j].GridX, _objects[j].GridY));

    private List<byte[]> Bursts(int i, double now)
    {
        if (FungalBurst is not { } burst || !_burst.Add(i)) return [];
        var sent = new List<byte[]>();
        bool pit = _objects[i].TypePath == FungalPit;
        (int X, int Y) at = (_objects[i].GridX, _objects[i].GridY);
        if (pit) sent.Add(ChestObjectPoe2.PlayClip(ServerObjectId(i), PitClip, PitClipSpeed));
        sent.AddRange(SetObjectState(i, "burst", 1));
        if (pit) Schedule(now + PitHides, _ => SetObjectState(i, "hidden", 1));
        for (int j = 0; j < _objects.Length; j++)
            if (IsFungal(j) && !_burst.Contains(j) && ObjectsApart(i, j) <= FungalChain)
            {
                int next = j;
                Schedule(now + (pit ? PitChainSeconds : FungalChainSeconds), t => Bursts(next, t));
            }
        Schedule(now + FungalDaemonComes, t =>
        {
            if (WakeDaemon(-1, FungalDaemon, at, t) is not { } daemon) return [];
            Schedule(now + FungalStrikes, _ => _dormant[daemon.K] ? [] : [GhostTriggers(daemon.K, 2, at, null)]);
            KitCircle(daemon.K, new KitImpact(ActorSkillsPoe2.FirstSkillId + 2, null, null, "FungalMineExplodeBoss"), at, burst.RadiusCells, burst.Damage, now + FungalStrikes + FungalFelt, needsAlive: false);
            Schedule(now + FungalGround, u =>
            {
                if (_dormant[daemon.K]) return [];
                var laid = new List<byte[]> { GhostTriggers(daemon.K, 0, at, null) };
                if (GroundEffectsEnabled)
                    laid.AddRange(AddGround(new GroundSpecPoe2("FungalArtillery", 0, (at.X, at.Y), FungalBurstPoe2.GroundCells, burst.GroundSeconds, Hostile: true,
                        Dot: [(Poe2DamageType.Chaos, burst.ChaosPerSecond)], Key: $"fungal:{i}") { Source = MonsterId(daemon.K) }, u));
                return laid;
            });
            Schedule(now + FungalDaemonStays, u => ReleaseDaemon(daemon.K, u));
            return daemon.Sent;
        });
        return sent;
    }
}
