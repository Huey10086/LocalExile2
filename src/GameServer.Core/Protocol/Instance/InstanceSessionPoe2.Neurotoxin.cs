using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Neurotoxin on monsters (KeywordPopups Neurotoxin; GameConstants rows 214 to 222, build 27491293): chaos damage that may inflict it
/// adds 1 % for every 5 % of the target's ailment threshold dealt; at 100 % the target is paralysed, that is immobilised and unable to
/// act, for 5 seconds and takes 20 % increased chaos damage. 8 seconds without any lose all of it, and 12 seconds after the paralysis
/// it is immune. One that is immobilised already keeps its 100 % until it gains more afterwards.
/// Inferred: whole percents, a hit's least 1 (MinNeurotoxinPercentAppliedPerHit); a hit gives a unique at most 20.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const int NeurotoxinShare = 5, NeurotoxinMostOnUnique = 20, ParalysisChaosTaken = 20;
    public const double NeurotoxinSeconds = 8, ParalysisSeconds = 5, NeurotoxinImmunitySeconds = 12;
    private const string NeurotoxinBuff = "neurotoxin", ParalysedBuff = "paralysed", NeurotoxinImmunityBuff = "neurotoxin_immunity";

    private sealed class Neurotoxin
    {
        public int Percent;
        public double Last = double.NegativeInfinity, ParalysedUntil = double.NegativeInfinity;
        public double ImmuneUntil => ParalysedUntil + NeurotoxinImmunitySeconds;
    }

    private readonly Dictionary<int, Neurotoxin> _neurotoxin = [];

    /// <summary>The Neurotoxin on the i-th monster, in percent.</summary>
    public int MonsterNeurotoxin(int i, double now) { lock (_lock) return _neurotoxin.TryGetValue(i, out var n) && now < n.Last + NeurotoxinSeconds ? n.Percent : 0; }

    /// <summary>Whether Neurotoxin holds the i-th monster.</summary>
    public bool MonsterParalysed(int i, double now) { lock (_lock) return _neurotoxin.TryGetValue(i, out var n) && now < n.ParalysedUntil; }

    // The increased chaos damage joins the one sum of the "increased damage taken", by which DamageMonster multiplies.
    private double ParalysedTaken(int i, double now) => MonsterParalysed(i, now) ? 1 + ParalysisChaosTaken / 100.0 / MonsterDamageTaken(i, now) : 1;

    private IEnumerable<byte[]> GainNeurotoxin(int i, double chaos, double now)
    {
        if (chaos <= 0 || !MonsterAlive(i)) return [];
        if (!_neurotoxin.TryGetValue(i, out var n)) _neurotoxin[i] = n = new();
        if (now < n.ImmuneUntil) return [];
        if (now >= n.Last + NeurotoxinSeconds) n.Percent = 0;
        int gain = Math.Max(1, (int)(chaos / MonsterAilmentThreshold(i) * 100 / NeurotoxinShare));
        if (_monsters[i].Object.Rarity == MonsterRarity.Unique) gain = Math.Min(gain, NeurotoxinMostOnUnique);
        (n.Percent, n.Last) = (Math.Min(100, n.Percent + gain), now);
        if (n.Percent < 100 || MonsterImmobilised(i, now)) return ApplyBuff(MonsterId(i), NeurotoxinBuff, NeurotoxinSeconds, now, stacks: n.Percent);
        (n.Percent, n.ParalysedUntil) = (0, now + ParalysisSeconds);
        var sent = new List<byte[]>([.. RemoveBuff(MonsterId(i), NeurotoxinBuff), .. ApplyBuff(MonsterId(i), ParalysedBuff, ParalysisSeconds, now)]);
        if (i < _monsterStates.Length)
        {
            var s = _monsterStates[i];
            (s.Hit, s.Curse) = (null, null);
            s.FreeAt = Math.Max(s.FreeAt, n.ParalysedUntil);
            s.NextDecision = Math.Max(s.NextDecision, n.ParalysedUntil);
            if (s.Walk.Stop(now) is { } stop) sent.Add(SendWalk(MonsterId(i), s.Walk, stop, now));
        }
        sent.AddRange(SkillsOnImmobilising(i, now));
        Schedule(n.ParalysedUntil, t => MonsterAlive(i) ? ApplyBuff(MonsterId(i), NeurotoxinImmunityBuff, NeurotoxinImmunitySeconds, t) : []);
        return sent;
    }

    private IEnumerable<byte[]> NeurotoxinTick(double now)
    {
        foreach (int gone in _neurotoxin.Keys.Where(i => !MonsterAlive(i)).ToList()) _neurotoxin.Remove(gone);
        return [];
    }
}
