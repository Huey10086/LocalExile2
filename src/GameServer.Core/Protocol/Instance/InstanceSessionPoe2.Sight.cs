using System.Buffers.Binary;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters come and go with the player's distance. Recorded on the official server (28 Dec 2026, 1.0.1): when she crosses the edge of a tile, the client is
/// given what has come within <see cref="SightPoe2"/> (0x2f7) and then loses what has fallen out of it (0x2fa): 2258 of 2258 batches in this order. A monster
/// out of sight is frozen: of 3158 that came back alive none had moved, and the 47 hurt ones had the life they went with. Bodies come back as bodies.
/// <para>There is one place that knows what the client has, and every batch passes it (<see cref="InSight"/>): what is said about a monster that the client does
/// not have is not sent. What stays true of it (its stats, buffs, states, hands) is kept as last told and told again after its creation.</para>
/// <para>Ours, not recorded: only the area's own monsters take part. Those called or kept back at first (a boss's, a strongbox's, an essence's) stay, and so does
/// a boss from the start of his fight. An action in progress ends when its monster goes.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>On; Game_POE2_SIGHT_RANGE=0 creates every monster on entering and keeps it, as before. The default of each session's <see cref="SightRange"/>.</summary>
    public static bool SightRangeDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SIGHT_RANGE") != "0";

    /// <summary>This session's switch (<see cref="SightRangeDefault"/>). Off meanwhile: at the next tick all come back.</summary>
    public bool SightRange { get; set; } = SightRangeDefault;

    /// <summary>Whether a returning monster's buffs stand in its creation record as far as they can (<see cref="BuffInRecord"/>), as recorded, in place of the
    /// messages behind it. Game_POE2_SIGHT_BUFFS_IN_RECORD=1 turns it on: no client has loaded such a record yet, and one wrong byte shifts all of it.</summary>
    public static bool SightBuffsInRecord { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SIGHT_BUFFS_IN_RECORD") == "1";

    // None: never created here, or removed for good. Gone: a used up body she has left behind, which does not come back.
    private enum OnClient : byte { None, Has, Away, Gone }

    // What a monster's client object was last told, for its next creation.
    private sealed class Told
    {
        public readonly SortedDictionary<(byte List, uint Key), int> Stats = [];
        public readonly SortedDictionary<ushort, (byte[] Message, double At)> Buffs = [];
        public readonly Dictionary<ushort, byte[]> BuffData = [];
        public readonly SortedDictionary<byte, byte[]> Components = [];     // component index: its update without the index
        public readonly SortedDictionary<byte, byte[]> Pools = [];          // life, energy shield and so on
        public readonly List<byte[]> Tasks = [];                            // those that came with its creation
        public readonly List<byte[]> Variables = [];
        public byte[]? Hands, Stance;
        public bool Fresh;      // nothing but its creation's own messages has come yet
    }

    private OnClient[] _onClient = [];
    private readonly Dictionary<int, Told> _told = [];
    private (int X, int Y)? _sightTile;
    private bool _sightChanged;

    /// <summary>Whether the client has the i-th monster's object.</summary>
    public bool ClientHas(int i) { lock (_lock) return i < _onClient.Length && _onClient[i] == OnClient.Has; }

    /// <summary>Whether the i-th monster is out of the player's sight: in the world, frozen, unknown to the client.</summary>
    public bool OutOfSight(int i) { lock (_lock) return IsAway(i); }

    private bool IsAway(int i) => i < _onClient.Length && _onClient[i] == OnClient.Away;

    // Whether the i-th monster goes when she is far. Not one with a rider or an owner: the other one's object names it.
    private bool ComesAndGoes(int i)
    {
        if (!SightRange || _dormant[i] || _daemons.Contains(i)) return false;
        var m = _monsters[i];
        if (m.Dormant || m.EssencePrison is not null || m.Object is { Rider: not null } or { Owner: not null }) return false;
        return !_bosses.TryGetValue(i, out var b)
            || !b.Fighting && !b.Dead && !b.Away && b.Attempt == 0 && double.IsNaN(b.NoticedAt) && !_monsterStates[i].Aggro && _monsterLife[i] > 0
                && !m.VarietyId.Contains("CrowBell", StringComparison.OrdinalIgnoreCase);     // recorded: hers stays at any distance
    }

    private (int X, int Y) SightCell(int i, double now) => _monsterLife[i] <= 0 && !WaitingToEmerge(i) ? CorpseCell(i, now) : MonsterCell(i, now);

    private bool SeesMonster(int i, (int X, int Y) her, double now)
    {
        var at = SightCell(i, now);
        int lower = GroundHeight(her) is int hers && GroundHeight(at) is int its ? hers - its : 0;
        return SightPoe2.Sees(TileOf(at.X) - TileOf(her.X), TileOf(at.Y) - TileOf(her.Y), lower, _area?.Id);
    }

    private static int TileOf(int cell) => (int)Math.Floor(cell / (double)SightPoe2.TileCells);

    // What of a batch is for the client, and on the beat what comes into sight and what leaves it.
    private IReadOnlyList<byte[]> InSight(IReadOnlyList<byte[]> batch, bool entering = false)
    {
        batch = BehindTheirCreation(batch);
        if (_monsters.Count == 0) return batch;
        if (_onClient.Length < _monsters.Count) Array.Resize(ref _onClient, _monsters.Count);
        double now = observationTime;
        List<byte[]>? kept = null;
        for (int n = 0; n < batch.Count; n++)
        {
            bool passes = PassesSight(batch[n], now);
            if (passes) kept?.Add(batch[n]);
            else kept ??= [.. batch.Take(n)];
        }
        IReadOnlyList<byte[]> sent = kept ?? batch;
        if (entering || !_onBeat || !InWorld || LeavingTo is not null) return sent;
        var moved = SightTick(now);
        return moved.Count == 0 ? sent : [.. sent, .. BehindTheirCreation(moved)];
    }

    private bool PassesSight(byte[] m, double now)
    {
        if (m.Length < 13) return true;
        ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
        if (!NamesItsObject(id) || MonsterSlot(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))) is not int i || i >= _onClient.Length) return true;
        switch (id)
        {
            case InstanceProtocolPoe2.CreateObjectId:
                _told[i] = new Told { Fresh = true };
                _frozen.Remove(i);
                _onClient[i] = OnClient.Has;
                if (!ComesAndGoes(i) || SeesMonster(i, Walk.Cell(now), now)) return true;
                GoesAway(i, now);
                return false;
            case InstanceProtocolPoe2.RemoveObjectId:
                bool had = !Lacks(i);
                _onClient[i] = OnClient.None;
                _told.Remove(i);
                return had;
        }
        if (_told.TryGetValue(i, out var told)) Keep(told, id, m, now);
        return !Lacks(i);
    }

    // Whether the client is known not to have it. One whose creation did not pass here is no such: rather a word too many than a monster that stands dumb.
    private bool Lacks(int i) => _onClient[i] is OnClient.Away or OnClient.Gone;

    private static void Keep(Told told, ushort id, byte[] m, double now)
    {
        int at = 13;
        switch (id)
        {
            case InstanceCombatPoe2.StatsUpdateId:
                byte list = m[at++];
                if (!TryReadCompactUInt(m, ref at, out uint count)) return;
                for (uint k = 0; k < count; k++)
                {
                    if (!TryReadCompactUInt(m, ref at, out uint key) || !InstanceMovementPoe2.TryReadCompactInt(m, ref at, out int value)) return;
                    told.Stats[(list, key)] = value;
                }
                return;
            case InstanceBuffsPoe2.AddBuffId:
                told.Buffs[BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at))] = (m, now);
                return;
            case InstanceBuffsPoe2.RemoveBuffId:
                ushort instance = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at));
                told.Buffs.Remove(instance);
                told.BuffData.Remove(instance);
                return;
            case InstanceBuffsPoe2.BuffDataId:
                told.BuffData[BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at))] = m;
                return;
            case InstanceProgressionPoe2.ComponentUpdateId:
                if (TryReadCompactUInt(m, ref at, out uint length) && length > 0 && at < m.Length) told.Components[m[at]] = m[(at + 1)..];
                return;
            case InstanceCombatPoe2.LifeUpdateId:
                told.Pools[(byte)(m[at] & 7)] = m;
                return;
            case InstanceSkillsPoe2.WeaponRecordsId:
                told.Hands = m;
                return;
            case 0x1da:
                told.Stance = m;
                return;
            case 0x2fe:
                told.Variables.Add(m);
                return;
            case 0x2ff:
                if (told.Fresh) told.Tasks.Add(m);
                return;
            case InstanceMovementPoe2.DirectionMoveEchoId or InstanceSkillsPoe2.ActionStartedId:
                told.Fresh = false;
                return;
        }
    }

    /// <summary>Reads <see cref="InstanceProtocol.CompactUInt"/>'s encoding.</summary>
    internal static bool TryReadCompactUInt(ReadOnlySpan<byte> m, ref int at, out uint value)
    {
        value = 0;
        if (at >= m.Length) return false;
        byte b = m[at];
        int extra = b < 0x80 ? 0 : b < 0xc0 ? 1 : b < 0xe0 ? 2 : b < 0xf0 ? 3 : 4;
        if (at + 1 + extra > m.Length) return false;
        value = extra == 4 ? 0 : (uint)(b & (0x7f >> extra));
        for (int i = 1; i <= extra; i++) value = value << 8 | m[at + i];
        at += 1 + extra;
        return true;
    }

    // When she stands on another tile than before: first all that come, then all that go.
    private List<byte[]> SightTick(double now)
    {
        var her = Walk.Cell(now);
        (int X, int Y) tile = (TileOf(her.X), TileOf(her.Y));
        if (_sightTile == tile && _sightChanged == SightRange) return [];
        (_sightTile, _sightChanged) = (tile, SightRange);
        List<byte[]> come = [], go = [];
        for (int i = 0; i < _onClient.Length; i++)
        {
            if (_onClient[i] is OnClient.None or OnClient.Gone) continue;
            bool sees = !ComesAndGoes(i) || SeesMonster(i, her, now);
            if (_onClient[i] == OnClient.Away)
            {
                if (sees) come.AddRange(ComesBack(i, now));
            }
            else if (!sees)
            {
                go.AddRange(ModHelpersGo(i));       // they fire by themselves; it calls them again when it goes on after her
                go.Add(InstanceProtocolPoe2.RemoveObject(MonsterId(i)));
                GoesAway(i, now);
            }
        }
        come.AddRange(go);
        return come;
    }

    // It stands where it is: what it was doing is over.
    private void GoesAway(int i, double now)
    {
        var s = _monsterStates[i];
        // A body that something has used up is not laid down again.
        if (_monsterLife[i] <= 0 && !WaitingToEmerge(i) && _usedCorpses.Contains(i))
        {
            (_onClient[i], _) = (OnClient.Gone, _told.Remove(i));
            return;
        }
        _onClient[i] = OnClient.Away;
        var dots = _spellDots.Where(d => d.Monster == i).ToList();
        if (dots.Count > 0) _spellDots.RemoveAll(d => d.Monster == i);
        _frozen[i] = (now, dots);
        s.Walk.Stop(now);
        (s.Hit, s.Clock, s.Sweep, s.Follower, s.SwingTarget, s.Curse, s.HitQueued, s.Throw) = (null, null, null, null, null, null, false, false);
        (s.ClipMove, s.ClipMovedFrom, s.MovesIn, s.FarSince) = (null, null, null, double.NaN);
        (s.Chasing, s.Behind, s.LegAsked) = (default, null, double.NaN);      // the time away is no time in which its chase came no nearer (StandsBehind)
    }

    // A test's own kills and blows reach everybody.
    internal bool _beyondSight;

    // Since when each absent monster is away, and the damage over time on it, which waits with it.
    private readonly Dictionary<int, (double Since, List<SpellDot> Dots)> _frozen = [];
    // The ends of buffs that fell due meanwhile.
    private readonly List<(int Monster, Func<double, IEnumerable<byte[]>> Run)> _afterReturn = [];

    // Its time has stood still: everything that lasts goes on with what it had left. Recorded for one buff only (2.8 s long, given 4.7 s before the
    // monster came back with 1.6 s of it left); the hurt ones' life, the same to the point, says it of damage and healing. The chill's, the shock's and the freeze's
    // time are inferred from that.
    private void GoesOn(int i, Told told, double now)
    {
        if (!_frozen.Remove(i, out var ice)) return;
        double away = now - ice.Since;
        foreach (var d in ice.Dots) (d.From, d.Until, d.Began) = (d.From + away, d.Until + away, d.Began + away);
        _spellDots.AddRange(ice.Dots);
        if (ice.Dots.Count > 0)
        {
            SpellWakeTick(now);
            WakeDotDeath(now);
        }
        uint id = MonsterId(i);
        foreach (var (key, buff) in _buffs) if (key.Object == id) buff.Ends += away;
        foreach (ushort instance in told.Buffs.Keys.ToList())
        {
            var (message, at) = told.Buffs[instance];
            told.Buffs[instance] = (message, at + now - Math.Max(at, ice.Since));
        }
        if (_spellAilments.TryGetValue(i, out var a))
        {
            (a.ChillUntil, a.SecondChillUntil, a.FrozenUntil) = (a.ChillUntil + away, a.SecondChillUntil + away, a.FrozenUntil + away);
            (a.ShockUntil, a.BuildupAt) = (a.ShockUntil + away, a.BuildupAt + away);
            for (int k = 0; k < a.Shocks.Count; k++) a.Shocks[k] = a.Shocks[k] with { Until = a.Shocks[k].Until + away };
        }
        foreach (var due in _afterReturn.Where(w => w.Monster == i).ToList()) Schedule(now, due.Run);
        _afterReturn.RemoveAll(w => w.Monster == i);
    }

    private IEnumerable<byte[]> ComesBack(int i, double now)
    {
        _onClient[i] = OnClient.Has;
        uint id = MonsterId(i);
        var s = _monsterStates[i];
        var told = _told.GetValueOrDefault(i) ?? new Told();
        GoesOn(i, told, now);
        told.Fresh = false;
        bool body = _monsterLife[i] <= 0 && !WaitingToEmerge(i);
        var cell = SightCell(i, now);
        var o = CurrentObject(i) with { GridX = cell.X, GridY = cell.Y, Dead = body, Acting = null };
        if (_monsterLife[i] > 0)
        {
            double life = LifeAt(i, now);
            if (life < o.Life) o = o with { PresentLife = (uint)Math.Ceiling(life - 1e-6) };
            _lifeShown?.Remove(i);
            told.Pools.Remove(InstanceCombatPoe2.LifePool);
        }
        // Recorded: 3018 of 3130 that came back got no message in the next second, so all stood in the record.
        var inRecord = new HashSet<ushort>();
        if (!body) o = o with { StatsNow = told.Stats.Where(q => q.Key.List == 0).ToDictionary(q => q.Key.Key, q => q.Value) };
        if (!body && SightBuffsInRecord)
        {
            List<BuffInRecord> buffs = [.. told.Buffs.Where(b => !told.BuffData.ContainsKey(b.Key)).Select(b => TimeLeft(b.Value.Message, now - b.Value.At)).OfType<byte[]>()
                .Select(InRecord).OfType<BuffInRecord>()];
            inRecord.UnionWith(buffs.Select(b => b.Number));
            if (buffs.Count > 0) o = o with { Buffs = buffs };
        }
        if (s.Facing is double facing) o = o with { Rotation = (float)(facing + Math.PI / 2) };
        foreach (var (component, data) in told.Components)
        {
            if (component == o.ComponentIndex("Transitionable") && data.Length == 1) o = o with { TransitionState = data[0] };
            if (component == o.ComponentIndex("StateMachine")) o = o with { StateMachine = data };
        }
        yield return InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(_monsters[i].TypePath), BlobInStance(i, o));
        if (told.Hands is { } hands) yield return hands;
        if (body) yield break;
        s.NextDecision = Math.Max(now, s.NextDecision);
        // A weapon set's own lists have no place in the record.
        foreach (var list in told.Stats.Where(q => q.Key.List != 0).GroupBy(q => q.Key.List))
            yield return InstanceCombatPoe2.StatsUpdate(id, [.. list.Select(q => (q.Key.Key, q.Value))], list.Key);
        foreach (var (component, data) in told.Components)
            if (component != o.ComponentIndex("Transitionable") && component != o.ComponentIndex("StateMachine"))
                yield return InstanceProgressionPoe2.ComponentUpdate(id, component, data);
        foreach (var pool in told.Pools.Values) yield return pool;
        if (told.Stance is { } stance) yield return stance;
        foreach (var (instance, (message, at)) in told.Buffs)
        {
            if (inRecord.Contains(instance) || TimeLeft(message, now - at) is not { } buff) continue;
            yield return buff;
            if (told.BuffData.GetValueOrDefault(instance) is { } data) yield return data;
        }
        foreach (var m in told.Tasks.Concat(told.Variables)) yield return m;
    }

    // The buff as it is by now: its seconds less those that have passed. Null: it has run out.
    private static byte[]? TimeLeft(byte[] buff, double passed)
    {
        int flagsAt = 13 + 2 + 2 + 4 + 2 + 2;
        var flags = (InstanceBuffsPoe2.BuffFlags)BinaryPrimitives.ReadUInt16BigEndian(buff.AsSpan(flagsAt));
        if (!flags.HasFlag(InstanceBuffsPoe2.BuffFlags.Duration)) return buff;
        int at = flagsAt + 2;
        if (flags.HasFlag(InstanceBuffsPoe2.BuffFlags.AuraSource))
        {
            if (!TryReadCompactUInt(buff, ref at, out _)) return buff;
            at += 7;
        }
        float left = BinaryPrimitives.ReadSingleBigEndian(buff.AsSpan(at)) - (float)passed;
        if (left <= 0) return null;
        byte[] now = [.. buff];
        BinaryPrimitives.WriteSingleBigEndian(now.AsSpan(at), left);
        return now;
    }

    // What 0x1eb said (InstanceBuffsPoe2.AddBuff), as the creation record holds it: the client fills the same structure from both (1.0.1: 0x1420c9d80). Null: what
    // the record cannot carry.
    private BuffInRecord? InRecord(byte[] m)
    {
        ushort U16(int i) => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(i));
        uint U32(int i) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(i));
        if (Buffs.FindRow(U16(15)) is not { } row) return null;
        var flags = (InstanceBuffsPoe2.BuffFlags)U16(25);
        bool Has(InstanceBuffsPoe2.BuffFlags f) => (flags & f) != 0;
        if (Has(InstanceBuffsPoe2.BuffFlags.Display | InstanceBuffsPoe2.BuffFlags.Bit6 | InstanceBuffsPoe2.BuffFlags.Bit8)) return null;
        var b = new BuffInRecord(U16(13), row) { Source = U32(17), SourceSkill = U16(21), Before = U16(23) };
        int at = 27;
        if (Has(InstanceBuffsPoe2.BuffFlags.AuraSource))
        {
            if (!TryReadCompactUInt(m, ref at, out uint kind) || m[at + 4] != 0 || U16(at + 5) != 0) return null;
            b = b with { AuraKind = kind, AuraValue = U32(at) };
            at += 7;
        }
        if (Has(InstanceBuffsPoe2.BuffFlags.Duration)) { b = b with { Seconds = BinaryPrimitives.ReadSingleBigEndian(m.AsSpan(at)) }; at += 4; }
        if (Has(InstanceBuffsPoe2.BuffFlags.Rate)) { b = b with { Rate = BinaryPrimitives.ReadSingleBigEndian(m.AsSpan(at)) }; at += 4; }
        if (Has(InstanceBuffsPoe2.BuffFlags.Stacks)) { b = b with { Stacks = U16(at) }; at += 2; }
        if (Has(InstanceBuffsPoe2.BuffFlags.Skill))
        {
            if (m[at + 6] != 0) return null;
            b = b with { Action = U16(at), Skill = U32(at + 2) };
            at += 7;
        }
        if (Has(InstanceBuffsPoe2.BuffFlags.Visual)) { b = b with { Visual = U16(at) }; at += 2; }
        int list = at + 4 * row.Values;
        if (m.Length < list + 4 || m.Length != list + 4 + 4 * U32(list)) return null;
        uint[] Many(int from, int count) => [.. Enumerable.Range(0, count).Select(k => U32(from + 4 * k))];
        b = b with { Values = Many(at, row.Values), List = Many(list + 4, (int)U32(list)) };
        return b.Writable ? b : null;
    }

    // In the stance it stands in by now: one that has left the stance it is created in is made in the default one.
    private byte[] BlobInStance(int i, MonsterObjectPoe2 o) =>
        !WaitingToEmerge(i) && _stances.ContainsKey(_monsters[i]) ? WithStunStats(i, o).Blob() : CreationBlob(i, o);
}
