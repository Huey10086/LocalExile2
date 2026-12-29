namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Where in the client's frame a projectile's hit is played: while the client moves the very projectile that struck, not at the frame's start.
/// <para>The object header has three fields behind the object id: the object being updated (u32), its component (u8) and a step (u16). The client's lockstep
/// (1.0.1: 0x14252e190, 0x14253517f, 0x14252dcf0) plays the messages with 0 before its objects; one that names an object while it updates that object; what is
/// left after the last of them. The queue keeps its order, so one whose projectile is gone is only played later in the same frame.</para>
/// <para>Recorded on the official server, 28 Dec, 1.0.1: 1690 hits named a projectile the client had made itself (1687 of them were in its memory), and
/// everything a hit brought (life, stats, buffs, the light stun, the next action) named it too, behind the hit; no message with 0 stood behind one of them.
/// With 0 the life fell 34 ms before the arrow's last drawn place, there 16.5 ms after it.</para>
/// </summary>
public static class HitPlacesPoe2
{
    /// <summary>Whether a projectile's hit and what it brings are played with the projectile (env <c>Game_POE2_HIT_PLACES</c>, on unless "0").</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HIT_PLACES") != "0";

    private const int ObjectAt = 2, UpdatingAt = 6, ComponentAt = 10, StepAt = 11, HeaderLength = 13;

    // The steps most often recorded there for the hit and for what follows it.
    private const ushort HitStep = 3, AfterStep = 7;

    // A monster's life at 0 behind its hit: a step the client's count does not reach, so that the hit is played whole first. The count goes up at each
    // sync point of the client's code (1.0.1: 0x14252dd70), which plays at once what waits for that step, and a hit passes several before it writes its
    // angle (0x14222aebb): at step 7 the death was played inside the hit, without an angle, and 47 of 48 bodies fell by the plain Death (seen in the
    // client, 29 Dec). What is left as the projectile's component ends is played there, still in the same frame. (The official steps are 7 to 25, by what the hit did on the way.)
    private const ushort DeathStep = 0xffff;

    /// <summary>
    /// The number the client gives a projectile it makes itself (1.0.1: 0x141c23ad0, 0x1421b10e0): rounds of MurmurHash2 over the action's sequence, its caster,
    /// the clone of the action it was cast with, the clone that owns the projectile and how many the action made before. It foretold 1611 of the 1690
    /// recorded; the others are of actions that go on firing. (One that is taken already gets the next free number: not followed.)
    /// </summary>
    public static uint ProjectileId(ushort sequence, uint caster, byte projectileClone, uint madeBefore, byte actionClone = 0)
    {
        const uint m = 0x5bd1e995;
        static uint K(uint x) { x *= m; return (x ^ x >> 24) * m; }
        uint a = K(sequence) ^ 0x22c1780b;
        foreach (uint part in (ReadOnlySpan<uint>)[caster, actionClone, projectileClone, madeBefore]) a = K(part) ^ a * m;
        a *= 0x6dc79cad;
        a ^= a >> 13;
        a *= m;
        return 0x8000_0000 | (a ^ a >> 15) & 0x3fff_ffff;
    }

    /// <summary>A hit (0x1cd) of the projectile of that clone, played with it; without a clone as it is.</summary>
    internal static byte[] Placed(byte[] hit, ushort sequence, uint caster, byte? clone)
    {
        if (!Enabled || clone is not >= InstanceSkillsPoe2.FirstDetachedClone) return hit;
        return InstanceSessionPoe2.InFrame(hit, ProjectileId(sequence, caster, clone.Value, clone.Value - (uint)InstanceSkillsPoe2.FirstDetachedClone), 0, HitStep);
    }

    private static bool HasHeader(byte[] m) => m.Length >= HeaderLength && (m[0] << 8 | m[1]) is InstanceSkillsPoe2.ActionHitId or InstanceSkillsPoe2.ActionStartedId
        or InstanceCombatPoe2.LifeUpdateId or InstanceCombatPoe2.StatsUpdateId or InstanceBuffsPoe2.AddBuffId or InstanceBuffsPoe2.RemoveBuffId or StunPoe2.ActorAnimationId;

    private static uint U32(byte[] m, int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at));

    /// <summary>Whether a message has its place in the frame.</summary>
    internal static bool IsPlaced(byte[] m) => HasHeader(m) && U32(m, UpdatingAt) != 0;

    /// <summary>What a placed hit brings its target goes with it, and what concerns others comes first: behind a placed message the client would play it
    /// only after its objects. Between the messages of one object nothing changes places.</summary>
    internal static IReadOnlyList<byte[]> WithTheirHits(IReadOnlyList<byte[]> batch, uint player = 0)
    {
        if (!Enabled || !batch.Any(IsPlaced)) return batch;
        var places = new Dictionary<uint, uint>();       // target → the projectile whose hit it took last
        List<byte[]> first = [], placed = [];
        foreach (var message in batch)
        {
            if (!HasHeader(message)) { (placed.Count == 0 ? first : placed).Add(message); continue; }
            uint updating = U32(message, UpdatingAt);
            if (InstanceSkillsPoe2.PlayedNowOn(message) is { } target)
            {
                if (updating != 0) places[target] = updating;
                // A hit of another kind on the same target stays behind the one before it.
                else if (places.TryGetValue(target, out uint with)) { placed.Add(InstanceSessionPoe2.InFrame(message, with, 0, AfterStep)); continue; }
                (updating != 0 ? placed : first).Add(message);
            }
            else if (updating != 0) placed.Add(message);
            else if (places.TryGetValue(U32(message, ObjectAt), out uint by))
                placed.Add(InstanceSessionPoe2.InFrame(message, by, 0,
                    InstanceSessionPoe2.DeathsBySide && InstanceCombatPoe2.IsDeath(message, out uint dead) && dead != player ? DeathStep : AfterStep));
            else first.Add(message);
        }
        return [.. first, .. placed];
    }
}
