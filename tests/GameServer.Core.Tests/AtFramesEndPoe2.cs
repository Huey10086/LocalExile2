using System.Buffers.Binary;

namespace GameServer.Core.Tests;

/// <summary>For tests that compare whole messages just after an object was made: what is said of it then is done at the end of the client's frame
/// (InstanceSessionPoe2.NewObjects.cs), and NewObjectsPoe2Tests looks at that. Everything else of the message stays as it is.</summary>
static class AtFramesEndPoe2
{
    /// <summary>The message as it is outside of that time: with cause 0 in place of 0xffffffff.</summary>
    public static byte[] Plain(byte[] m)
    {
        if (m.Length < 13 || BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(6)) != uint.MaxValue) return m;
        var plain = (byte[])m.Clone();
        plain.AsSpan(6, 7).Clear();
        return plain;
    }

    public static bool Same(byte[] a, byte[] b) => Plain(a).SequenceEqual(Plain(b));
}
