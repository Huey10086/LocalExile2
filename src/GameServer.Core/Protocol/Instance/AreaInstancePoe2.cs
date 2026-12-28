using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// S→C 0x1e on PoE2 (27491293: wire 0x23, class 0x143ac3260, read 0x1425041a0; 26744644's dispatcher, 0x1421220f0 case at 0x14212269f,
/// logs "Client-Safe Instance ID" and "Generating level"). The field names follow the PoE2 offsets.
/// B10 (u8, first), WorldMapSeed (u32, after League: 1.0 hands +0x24 and the area seed +0x20 to the generation, 0x142515fdd,
/// 0x1425071a2, which keeps them at the level's +0x4c8 / +0x4cc), a u16 +0x1e when flag +0x2d bit 3 is set, and two lists at the end (u8 count of
/// 8-byte items +0x100, vec16&lt;u16&gt; +0x118). The flag bytes (+0x2d..+0x2f) are written as 0, so every flag-gated part
/// (league stats on +0x2d bit 7, terrain and lists on +0x2e bits 0–3) stays off.
/// MiniQuestState (+0x29) is the MiniQuestStates row of the scene the area is entered in (1.0: 0x142509e37 puts it in the
/// area's +0x690, which the Act 2 caravan's view reads once, 0x141815240; upstream 0aa6609b1, seen on a live 1.0 client there).
/// </summary>
public sealed record AreaInstancePoe2(uint InstanceId, ushort AreaHash, uint Seed, byte Level, string Text = "",
    byte B10 = 0, byte B2a = 3, byte B2c = 0, byte B2b = 2, byte B30 = 0x23, byte MiniQuestState = 0, byte League = AreaInstancePoe2.NoLeague, uint WorldMapSeed = 0,
    ushort LeagueSiteCulture = 0)
{
    public const ushort Id = 0x1e;

    /// <summary>Whether an area's bodies push each other (env <c>Game_POE2_AREA_PUSHING</c>, on unless "0"): bit 7 of the flag byte +0x2f, which the client (1.0.1,
    /// 0x14251e2ad) keeps in the area (+0xdc) and asks before a mover shoves a body on (0x14210a2c0). No official 0x1e was read; that it is set there is
    /// inferred from what the official client showed (27 Dec 2026, 1.0.1): she stood and was shoved along by werewolves' lunges (6 and 11 cells) and an urchin's leap (11).</summary>
    public static bool Pushes { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_AREA_PUSHING") != "0";

    /// <summary>What the league byte says: a number no league has (the client's names, 0x143426cc0, end at 57), so the client leaves
    /// out every room object with a league; and "Standard".</summary>
    public const byte NoLeague = 0x3c, StandardLeague = 1;

    /// <summary>An area's league: Standard where the server creates objects of it (the Deserted Post in Plunder's Point, with its
    /// switch), as before anywhere else. The client (27491293) reads the byte at 0x1425042cf and keeps it as the level's league
    /// (0x142509bdd). A room's object whose type has a <c>league_category</c> counts only when it is this one (0x142448b43), and only
    /// one that counts puts its type into the client's register (0x1417cff30). Creating a type that is not there ends the client:
    /// "Unknown object type serialized by server".</summary>
    public static byte LeagueOf(string? area, bool desertedPost) =>
        desertedPost && area == World.Poe2DesertedPost.Area ? StandardLeague : NoLeague;

    /// <summary>The message for an instance of <paramref name="row"/>'s level. The client takes a Level other than 0 as the
    /// area's (1 to 100) and WorldAreas' AreaLevel for 0 (1.0: 0x1425188b0, 0x142518917-0x14251897d), so it must be the
    /// raised one (<see cref="World.Poe2Areas.Area.AtLevel"/>) for the client to show it.</summary>
    public static AreaInstancePoe2 For(uint instance, ushort area, uint seed, World.Poe2Areas.Area? row) =>
        LeagueOf(row?.Id, World.Poe2DesertedPost.Enabled) is not NoLeague and var own
            ? new(instance, area, seed, row?.Level ?? 0, League: own, WorldMapSeed: Poe2MapWorld.Seed)
            : new(instance, area, seed, row?.Level ?? 0, League: Poe2MapWorld.League ?? NoLeague, WorldMapSeed: Poe2MapWorld.Seed,
                LeagueSiteCulture: Poe2MapWorld.SiteOf(row?.Id).Culture);

    /// <summary>The area's own stats, 1.0.0's keys: the league's site, and the culture whose site it is (ContentCultures' number).
    /// Read at 0x142925a80 only with bit 7 of the first flag byte (0x1425047fa), kept at the level's +0x140, asked at 0x142451725
    /// and 0x1421a98b2.</summary>
    const uint AreaCulture = 0x5ffd, ConquerorsLeague = 0x7085;

    public byte[] Encode()
    {
        var w = Head();
        if (LeagueSiteCulture == 0) return w.ToArray();
        InstanceProtocol.CompactUInt(w, 2);
        w.U16((ushort)Poe2Build.Stat(AreaCulture)); InstanceProtocol.CompactInt(w, LeagueSiteCulture);
        w.U16((ushort)Poe2Build.Stat(ConquerorsLeague)); InstanceProtocol.CompactInt(w, 1);
        InstanceProtocol.CompactUInt(w, 0);   // the second list, +0x150
        return w.U8(0).ToArray();             // further lists, +0x170
    }

    LoginWriter Head() => new LoginWriter()
        .U16(Id).U8(B10).U32(InstanceId).U16(AreaHash).WStr(Text).U32(Seed)
        .U8(B2a).U8(B2c).U8(B2b).U8(B30).Bytes([(byte)(LeagueSiteCulture == 0 ? 0 : 0x80), 0, (byte)(Pushes ? 0x80 : 0)]).U8(Level).U8(MiniQuestState).U8(League).U32(WorldMapSeed)
        .U16(0)  // vec16<u32> +0x70
        .U16(0)  // vec16<u8> +0x88
        .U8(0)   // u8 list +0x58 (PoE1: achievement sets)
        .U16(0)  // vec16<u16> +0xe8
        .U8(0)   // u8 count of 8-byte items +0x100
        .U16(0);  // vec16<u16> +0x118
}