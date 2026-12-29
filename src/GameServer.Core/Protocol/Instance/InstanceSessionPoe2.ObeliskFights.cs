using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The fight at each of the Red Vale's first two obelisks (PORTING-POE2.md, "The obelisks' fights"). A click makes it glow and calls fifteen soldiers;
/// it opens and gives its Runed Artifact once they are dead. Recorded twice on the official server (27 Dec 2026, 1.0.1).
/// <para>The daemon there (MonsterVarieties 438, RustKingQuestChestDaemon_) uses five skills at once, GeometryTriggerRustKingDaemonSummon1 to 5
/// (GeometryTrigger rows 346 to 350): the k-th raises k soldiers one after the other over its duration, each at a random place of its ring.
/// Those rows give every time recorded within 0.05 s, and every distance.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The first obelisks call soldiers (env <c>Game_POE2_OBELISK_FIGHTS</c>, on unless "0": they open at once).</summary>
    public static bool ObeliskFights { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OBELISK_FIGHTS") != "0";

    /// <summary>One call: how many soldiers, over how many seconds, and the ring they rise in (cells round the obelisk).</summary>
    internal readonly record struct ObeliskCall(int Soldiers, double Seconds, int Inner, int Outer);

    internal static readonly ObeliskCall[] ObeliskCalls = [new(1, 1, 25, 35), new(2, 1.5, 36, 45), new(3, 2.5, 46, 55), new(4, 3.5, 56, 65), new(5, 4, 66, 75)];

    /// <summary>The soldiers of one obelisk.</summary>
    public static int ObeliskSoldiers => ObeliskCalls.Sum(c => c.Soldiers);

    // The journal's "Investigate the Obelisks of Rust" came when she was this near to the first one (cells; 65 +- 3, recorded once).
    internal const double ObeliskSeenWithin = 65;

    // Recorded: from the daemon to the first five (1.02 s both times), and from the last death to the artifact (0.08 and 0.10 s).
    internal const double ObeliskCallsAfter = 1.02, ObeliskOpensAfter = 0.09;

    private sealed class ObeliskFight
    {
        public required int Object;
        public required List<int> Soldiers;
        public int Risen;
        public double? OpensAt;
    }

    private readonly List<ObeliskFight> _obeliskFights = [];

    internal bool ObeliskFightsAt(int i) => _obeliskFights.Any(f => f.Object == i);

    // The last one that nobody fights at waits for the others' fights: it calls the Rust King, who comes to no other.
    private bool ObeliskWaits(int i) => _obeliskFights.Count > 0
        && !Enumerable.Range(0, _objects.Length).Any(j => j != i && !ObeliskFightsAt(j) && _objects[j].TransitionState != 2 && string.Equals(_objects[j].TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase));

    // The click: null when nobody is kept back for this obelisk (it opens at once).
    private IEnumerable<byte[]>? StartObeliskFight(int i, int rune, double now)
    {
        if (!ObeliskFights) return null;
        var o = _objects[i];
        var soldiers = Enumerable.Range(0, _monsters.Count).Where(k => _monsters[k].ObeliskSoldier == (o.GridX, o.GridY) && _dormant[k]).ToList();
        return soldiers.Count == 0 ? null : Calls();

        IEnumerable<byte[]> Calls()
        {
            rune = Math.Min(rune + _obeliskFights.Count, Poe2QuestObjects.ObeliskFlags.Length - 1);      // (another's fight still goes on: its artifact is to come)
            var fight = new ObeliskFight { Object = i, Soldiers = soldiers };
            _obeliskFights.Add(fight);
            _objects[i] = Poe2QuestObjects.ObeliskGuarded(o);
            foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
            foreach (var m in SetQuestFlags([Poe2QuestObjects.ObeliskFlags[rune], Poe2QuestTriggers.RunesSeen, Poe2QuestTriggers.ObeliskFightActive])) yield return m;
            foreach (var call in ObeliskCalls)
                for (int n = 0; n < call.Soldiers; n++)
                    Schedule(now + ObeliskCallsAfter + n * call.Seconds / call.Soldiers, t => RaiseObeliskSoldier(fight, call, t));
        }
    }

    private IEnumerable<byte[]> RaiseObeliskSoldier(ObeliskFight fight, ObeliskCall call, double now)
    {
        if (fight.Risen >= fight.Soldiers.Count) yield break;
        int k = fight.Soldiers[fight.Risen++];
        var o = _objects[fight.Object];
        (int X, int Y) cell = (o.GridX, o.GridY);
        // (The row's own placement tries again too; how often is ours.)
        for (int attempt = 0; attempt < 40; attempt++)
        {
            double angle = _random.NextDouble() * Math.Tau, far = call.Inner + _random.NextDouble() * (call.Outer - call.Inner);
            var at = (X: o.GridX + (int)Math.Round(Math.Cos(angle) * far), Y: o.GridY + (int)Math.Round(Math.Sin(angle) * far));
            if (!WalkableCell(at.X, at.Y)) continue;
            cell = at;
            break;
        }
        foreach (var m in WakeDormant(k, StandingCell(k, cell, now), now)) yield return m;
    }

    private IEnumerable<byte[]> ObeliskFightTick(double now)
    {
        if (_playerLife > 0 && !_questFlags.Contains(Poe2QuestObjects.ObeliskFlags[0]))
            for (int i = 0; i < _objects.Length; i++)
                if (string.Equals(_objects[i].TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase)
                    && Distance(Walk.Cell(now), (_objects[i].GridX, _objects[i].GridY)) <= ObeliskSeenWithin)
                {
                    foreach (var m in SetQuestFlags([Poe2QuestObjects.ObeliskFlags[0]])) yield return m;
                    break;
                }
        for (int n = 0; n < _obeliskFights.Count; n++)
        {
            var fight = _obeliskFights[n];
            if (fight.OpensAt is null && fight.Risen == fight.Soldiers.Count && fight.Soldiers.All(MonsterDead)) fight.OpensAt = now + ObeliskOpensAfter;
            if (fight.OpensAt is not { } at || now < at) continue;
            _obeliskFights.RemoveAt(n--);
            if (Poe2QuestObjects.NextRune(HadQuestItem) is var rune and >= 0) foreach (var m in OpenObelisk(fight.Object, rune)) yield return m;
        }
    }
}
