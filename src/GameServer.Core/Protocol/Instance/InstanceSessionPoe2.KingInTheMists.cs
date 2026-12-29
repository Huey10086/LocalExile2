using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What the King in the Mists' fight needs of the session (Bosses/BossesAct1.King.cs): his parts as the official server sends them, the hex that
/// imprisons her, the beam from the altar. Recorded on the official server, 28 Dec, 1.0.1.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>As the source of <see cref="ApplyBuff"/>: the message names nobody (0).</summary>
    internal const uint NobodysBuff = uint.MaxValue;

    private double _playerImprisonedUntil = double.NegativeInfinity;

    /// <summary>immobilised_by_elder_% and maximum_channel_time_ms, which with virtual_action_speed_+% hold her in the client while she is imprisoned.</summary>
    public static uint ImprisonedStat => 6774u;
    public static uint NoChannelStat => 17603u;
    /// <summary>Told as 1 while the mark is on her (its name is not looked up here).</summary>
    public const uint PunishmentMarkStat = 452;

    public const string PunishmentMark = "voodoo_king_punishment_moving";
    public const double PunishmentMarkSeconds = 4, PunishmentLooksAfter = 3, ImprisonedSeconds = 3;

    /// <summary>Whether the player is imprisoned (tests).</summary>
    public bool PlayerImprisoned(double now) { lock (_lock) return now < _playerImprisonedUntil; }

    // The hex lands: the mark for 4 s. Both recorded ones struck her 3.07 and 3.01 s later, walking; that one who stands still from the third second on is
    // spared follows from the skill's name (HexNoMovementAllowed) and was not recorded.
    internal IEnumerable<byte[]> MarkForPunishment(int king, (int Min, int Max) damage, double now)
    {
        if (_playerLife <= 0) return [];
        uint source = MonsterId(king);
        int attempt = BossAttempt(king);
        bool over = false;
        for (double after = PunishmentLooksAfter; after < PunishmentMarkSeconds; after += 0.033) Schedule(now + after, Look);
        Schedule(now + PunishmentMarkSeconds, t => over ? [] : End(t));
        return [.. ApplyBuff(PlayerId, PunishmentMark, PunishmentMarkSeconds, now, sourceId: source),
            .. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(PunishmentMarkStat, 1)])];

        IEnumerable<byte[]> Look(double t)
        {
            if (over) return [];
            if (_playerLife <= 0 || !MonsterAlive(king) || !BossAttemptLive(king, attempt)) return End(t);
            if (!(Walk.Walking && t >= Walk.PausedUntil) && !Rolling(t)) return [];   // her own steps; what shoves her does not count (ours)
            over = true;
            ushort sequence = NextActionSequence(source);
            var sent = new List<byte[]> { RecordedPart(king, "VoodooKingPunishment", Walk.Cell(t), sequence, target: PlayerId, block: false) };
            sent.AddRange(WithBossHit("VoodooKingPunishment", () => BossHitPlayer(king, _ => true, damage, t, sequence, skill: "VoodooKingPunishment", clone: 1)));
            if (_playerLife <= 0) { sent.AddRange(End(t)); return sent; }
            _playerImprisonedUntil = t + ImprisonedSeconds;
            InterruptActions(t);
            HoldWalk(t);
            sent.AddRange(ApplyBuff(PlayerId, PunishmentMark, ImprisonedSeconds, t, sourceId: source, inPlace: true));
            Schedule(_playerImprisonedUntil, free => [.. End(free), .. MaimPlayer(free, source)]);
            return sent;
        }

        IEnumerable<byte[]> End(double t)
        {
            over = true;
            return [.. RemoveBuff(PlayerId, PunishmentMark), .. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(PunishmentMarkStat, 0)])];
        }
    }

    // A boss's part with the official server's flags: 0x81, with a block of two zero bytes (0x200), its start (0x2000) and its target (0x20).
    internal byte[] RecordedPart(int i, string effect, (int X, int Y) at, ushort sequence, (int X, int Y)? start = null, uint? target = null, bool block = true) =>
        InstanceSkillsPoe2.TriggeredAction(MonsterId(i), BossSkillId(i, effect), sequence, at.X, at.Y, 0x81, target, start: start, block: block);

    internal ushort NextPartSequence(int i) => NextActionSequence(MonsterId(i));

    internal IEnumerable<byte[]> BuffOn(int i, string buff, double seconds, double now, uint source = NobodysBuff) => ApplyBuff(MonsterId(i), buff, seconds, now, sourceId: source);
    internal IEnumerable<byte[]> BuffOff(int i, string buff) => RemoveBuff(MonsterId(i), buff);

    internal IEnumerable<byte[]> SoulrendOnPlayer(double perSecond, double now) => _playerLife <= 0 ? [] : ShotDotOnPlayer(new MonsterDot("physical", perSecond, 1), now);

    /// <summary>The nearest object of a type, or null.</summary>
    internal (uint Id, int X, int Y)? NearestObject(string type, (int X, int Y) to)
    {
        (uint, int, int)? best = null;
        double least = double.PositiveInfinity;
        for (int k = 0; k < _objects.Length; k++)
            if (string.Equals(_objects[k].TypePath, type, StringComparison.OrdinalIgnoreCase) && Distance((_objects[k].GridX, _objects[k].GridY), to) is var far && far < least)
                (best, least) = ((ServerObjectId(k), _objects[k].GridX, _objects[k].GridY), far);
        return best;
    }
}

/// <summary>A beam the server puts in the world (ServerBeamEffect.ot: BaseEvents, Positioned, Animated, LimitedLifespan, Beam). Beam's data as the 1.0.1
/// client reads it: the MiscBeams row's hash, three flag bytes, the start (point, height, object with its bone), the end (point).
/// NOT compared byte for byte: of the official one only the length (79 bytes) is recorded.</summary>
public sealed record ServerBeamPoe2(uint Beam, (int X, int Y) From, (int X, int Y) To, uint? FromObject = null, string? Bone = null, float Height = 0)
{
    public const string TypePath = "Metadata/Effects/ServerBeamEffect";
    private const float WorldPerCell = 250f / 23;

    public byte[] Blob()
    {
        var w = new BlobWriter();
        w.U8(0x02).U8(0);
        PositionedPoe2.Write(w, From.X, From.Y, 0, null, null);
        w.U8(0);        // Animated: no model of its own
        bool named = FromObject is not null && Bone is not null;
        w.U32(Beam).U8((byte)(0x04 | 0x08 | (FromObject is null ? 0 : 0x10) | (named ? 0x40 : 0) | 0x80)).U8(0).U8(0);
        w.F32(From.X * WorldPerCell).F32(From.Y * WorldPerCell).F32(Height);
        if (FromObject is uint id)
        {
            w.U32(id);
            if (named) { w.U32((uint)Bone!.Length); foreach (char c in Bone) w.U8((byte)c); }
            else w.I32(-3);
        }
        w.F32(To.X * WorldPerCell).F32(To.Y * WorldPerCell);
        w.U8(0);        // tasks
        return w.ToArray();
    }
}
