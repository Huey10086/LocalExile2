using GameServer.Core.World;

partial class Program
{
    /// <summary>Whether no pack stands in the Bloated Miller's room (env <c>Game_POE2_MILLER_ROOM_CLEAR=0</c> turns it off): in two recordings of
    /// the real game nothing stood between the checkpoint at its entrance and him, until he raised his Drowned. Other bosses' rooms are not known.</summary>
    internal static bool Poe2MillerRoomClear { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MILLER_ROOM_CLEAR") != "0";

    // Where no pack's centre may be, beside `also`: its members stand up to PackRadius to each side.
    internal static Func<int, int, bool>? Poe2PacksKeepOut(ServerLevelsPoe2.AreaData layout, Func<int, int, bool>? also)
    {
        if (Poe2MonsterPacks.QuietRooms && layout.QuietRooms.Where(r => r.NoRandomMonsters).ToList() is { Count: > 0 } quiet)
        {
            var before = also;
            also = (x, y) => quiet.Any(r => x >= r.X && y >= r.Y && x < r.X + r.Width && y < r.Y + r.Height) || before?.Invoke(x, y) == true;
        }
        if (!Poe2MillerRoomClear || layout.Points.FirstOrDefault(p => p.Name == "mapboss" && p.Room.Contains("/Act1/1_1/Rooms/", StringComparison.OrdinalIgnoreCase)) is not { Ground: { Width: > 0 } room })
            return also;
        const int edge = Poe2MonsterPacks.PackRadius + 3;     // (a crowded pack spreads a little more)
        return (x, y) => x >= room.X - edge && y >= room.Y - edge && x < room.X + room.Width + edge && y < room.Y + room.Height + edge || also?.Invoke(x, y) == true;
    }
}
