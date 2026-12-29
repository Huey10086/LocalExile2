namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The captured souls of the Mausoleum and the Tomb (HusbandWifeSpirits; Agents/docs/poe2-act1-bosses.md). Recorded on the official server, 28 Dec, 1.0.1, nine of
/// them in two fights: each rises on one of the room's SpiritSpawner places and walks at the boss; one that comes to 20 cells of him is consumed, which adds one to
/// his shared state "spirits" (his glow); the rest die some three seconds after him. They never turn against the player.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string CapturedSoul = "Metadata/Monsters/SummonedPhantasm/HusbandWifeSpirits", SoulPlace = "Metadata/Terrain/Gallows/Act1/1_8/Objects/SpiritSpawner";

    // Its rise 1.2 s; consumed from 20.6 cells (both times), gone 0.66 s after.
    internal const double SoulRises = 1.2, SoulConsumedWithin = 20.6, SoulConsumedAfter = 0.66;

    // Soul to its boss.
    private readonly Dictionary<int, int> _capturedSouls = [];

    internal IReadOnlyCollection<int> Souls => _capturedSouls.Keys;

    internal IEnumerable<byte[]> SoulRisesAt(int boss, (int X, int Y) at, double now)
    {
        if (DormantOf(CapturedSoul) is not [var k, ..]) return [];
        _capturedSouls[k] = boss;
        var sent = WakeDormant(k, at, now).ToList();
        NoteWoken(boss, k);
        var s = _monsterStates[k];
        (s.Aggro, s.NextDecision, s.FreeAt) = (false, now + SoulRises, now + SoulRises);
        return sent;
    }

    // Its decision, in the place of a monster's own: to the boss, then into him.
    private IEnumerable<byte[]> SoulDecides(int k, int boss, double now)
    {
        var s = _monsterStates[k];
        s.NextDecision = now + 0.2;
        if (now < s.FreeAt || !MonsterAlive(boss) || _dormant[boss]) return [];
        var (at, his) = (MonsterCell(k, now), MonsterCell(boss, now));
        if (Distance(at, his) > SoulConsumedWithin)
        {
            s.Walk.Speed = Math.Max(1, _monsters[k].Variety?.MovementSpeed ?? 7) * MonsterSpeedScale * s.SpeedRoll * MonsterMoveSpeed(k, now);
            return s.Walk.Go(his, now, MonsterCorrectionSeconds) is { } step ? [SendWalk(MonsterId(k), s.Walk, step, now)] : [];
        }
        (s.NextDecision, s.FreeAt) = (double.PositiveInfinity, double.PositiveInfinity);
        var sent = new List<byte[]>(GhostStops(k, now))
        {
            InstanceSkillsPoe2.ActionStarted(MonsterId(k), at.X, at.Y, his.X, his.Y, ActorSkillsPoe2.FirstSkillId, MonsterActionFlags, MonsterId(boss), NextActionSequence(MonsterId(k))),
        };
        int attempt = BossAttempt(boss);
        Schedule(now + SoulConsumedAfter, t =>
        {
            if (!MonsterAlive(k) || BossAttempt(boss) != attempt) return [];
            _capturedSouls.Remove(k);
            _daemons.Add(k);
            List<byte[]> gone = [.. ReleaseDaemon(k, t)];
            if (MonsterAlive(boss) && _bosses.TryGetValue(boss, out var b)) gone.AddRange(SetBossState(boss, "spirits", (b.Object.State("spirits") ?? 0) + 1));
            return gone;
        });
        return sent;
    }

    // Those left when he has died: they fall with him.
    internal IEnumerable<byte[]> SoulsFall(int boss, double now)
    {
        var sent = new List<byte[]>();
        foreach (int k in _capturedSouls.Where(s => s.Value == boss).Select(s => s.Key).ToList())
        {
            _capturedSouls.Remove(k);
            if (!_dormant[k] && MonsterAlive(k)) sent.AddRange(DamageMonster(k, _monsterLife[k], now, mitigated: true, pastShield: true, kill: true));
        }
        return sent;
    }
}
