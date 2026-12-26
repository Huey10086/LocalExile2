using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Keep the same roster across visits independently of optional experience penalties.
partial class Program
{
    static readonly Poe2InstanceMonsters Poe2InstanceMemory = new();

    internal static (IReadOnlyList<Poe2Monster> Monsters, Poe2InstanceMonsters.Visit? Visit) Poe2InstanceMonstersFor(string remote, string key,
        Func<IReadOnlyList<Poe2Monster>> roll)
    {
        var visit = Poe2InstanceMemory.Enter(key, roll);
        if (!visit.Rolled)
            Console.WriteLine($"[gateway] {remote} instance {key}: {visit.Monsters.Count} monsters left, {Poe2InstanceMemory.Killed(key)} killed before");
        return (visit.Monsters, visit);
    }

    /// <summary>The connection leaves the instance: the monsters it killed stay dead in it.</summary>
    internal static void Poe2LeaveInstance(Poe2InstanceMonsters.Visit? visit, InstanceSessionPoe2 session)
    {
        if (visit is null) return;
        Poe2InstanceMemory.Leave(visit, i => session.MonsterLife(i) <= 0
            && !session.IsDormant(i) && !session.IsWaitingToEmerge(i));
    }
}
