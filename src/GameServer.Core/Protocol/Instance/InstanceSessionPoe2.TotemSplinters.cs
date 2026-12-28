namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Splinter Totem (build 27491293): a totem that has carried out its action gives way to two smaller ones (0x141c2e1b0), each of which can
/// splinter again, as often as support_splinter_totem_X_times says in all. They are placed by the same action, so each has its whole life
/// and time. That the totem itself goes is inferred: "to splinter into smaller versions of itself", and one that stayed would splinter
/// again at each action.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Two totems, 5 to 25 cells from a place up to 15 cells towards the nearest enemy within 70 (0x141c2e404-0x141c2e535).</summary>
    public const int SplinterCount = 2, SplinterNear = 5, SplinterFar = 25, SplinterTowards = 15, SplinterSees = 70;

    private IEnumerable<byte[]> Splinter(int k, (int X, int Y) at, double now)
    {
        var m = _minions[k];
        var sent = Unsummon(k, now).ToList();
        var middle = at;
        int enemy = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && Distance(at, MonsterCell(i, now)) <= SplinterSees)
            .DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(at, MonsterCell(i, now)));
        if (enemy >= 0 && MonsterCell(enemy, now) is var c && Distance(at, c) is > 0 and var far)
        {
            double share = Math.Min(far, SplinterTowards) / far;
            middle = ((int)Math.Round(at.X + (c.X - at.X) * share), (int)Math.Round(at.Y + (c.Y - at.Y) * share));
        }
        for (int n = 0; n < SplinterCount; n++) sent.AddRange(PlaceTotem(m.SkillId, SplinterCell(middle), now, m.Splintered + 1));
        return sent;
    }

    private (int X, int Y) SplinterCell((int X, int Y) middle)
    {
        for (int tries = 0; tries < 20; tries++)
        {
            double angle = _random.NextDouble() * 2 * Math.PI, far = SplinterNear + _random.NextDouble() * (SplinterFar - SplinterNear);
            var cell = (X: (int)Math.Round(middle.X + far * Math.Cos(angle)), Y: (int)Math.Round(middle.Y + far * Math.Sin(angle)));
            if (_walkable?.Invoke(cell.X, cell.Y) != false) return cell;
        }
        return middle;
    }
}
