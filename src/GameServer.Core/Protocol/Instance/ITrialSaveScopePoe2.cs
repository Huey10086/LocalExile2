namespace GameServer.Core.Protocol.Instance;

/// <summary>Collects the synchronous save callbacks of a campaign trial interaction in one character write.
/// A nested interaction shares its caller's write. The operation must finish its work before returning.</summary>
public interface ITrialSaveScopePoe2
{
    T SaveTrial<T>(Func<T> mutation);
}
