namespace GameServer.Core.World;

/// <summary>
/// The client's per-object walk speed roll of a PoE2 monster (Steam build 26744644; PORTING-POE2.md, "The monster speed
/// roll"). Static work, checked against the client's own code under an emulator
/// (<c>scripts/re/poe2/speed_roll_vectors.py</c>):
/// <list type="bullet">
/// <item>The Actor's setup (0x141e4cbd7) seeds a TinyMT32 with init_by_array 0x1418994c0 over two words: the object id
/// (entity +0x88) and the u32 at the object type data's +8.</item>
/// <item>That word is the type's hash: the type data's base constructor 0x1426377a0 writes it with 0x142637730 (the
/// path narrowed to bytes, MurmurHash2 0x1421a5530) over the type's path, and the GameObjectRegister files the type
/// under the same hash of the same path (0x1426dea0e). So it is the type the 0x2f7 create message names
/// (<see cref="Protocol.Instance.InstanceEntities.ObjectTypeHash"/>; a monster's "&lt;variety Id&gt;@&lt;level&gt;").</item>
/// <item>When the actor data's range (+0xc8 / +0xcc, MonsterVarieties <c>_75</c> / <c>_76</c>, copied by 0x141da9640)
/// is not empty, 0x1404ff0d0 draws a uniform integer percent in it (<see cref="Poe2TinyMt.Range"/>); the actor's
/// +0x230 is then percent / 100 + 1 in single precision, and 0x141da1540 multiplies the Pathfinding speed (+0x550) by
/// it when the variety's byte +0x2d2 (<c>_84</c>) is set.</item>
/// </list>
/// The server walks its estimate at the same speed, so arrival, reach and contact agree with the client
/// (<c>Game_POE2_MONSTER_SPEED_ROLL=0</c>: no roll, as before).
/// </summary>
public static class Poe2MonsterSpeedRoll
{
    /// <summary>Whether the server rolls the walk speed (env <c>Game_POE2_MONSTER_SPEED_ROLL</c>; on unless "0").</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SPEED_ROLL") != "0";

    /// <summary>The percent the client draws for this object: 0 for an empty range (min == max: nothing is drawn,
    /// 0x141e4cbf3 keeps min, which is then 0 in every row).</summary>
    public static int Percent(uint objectId, uint typeHash, int min, int max)
    {
        if (min == max) return min;
        return new Poe2TinyMt(objectId, typeHash).Range(min, max);
    }

    /// <summary>The factor on the walk speed: percent / 100 + 1 (0x141e4cc0b, single precision).</summary>
    public static float Factor(int percent) => percent / 100f + 1f;

    /// <summary>The factor on a variety's walk for an object (1 when off, without a range or when the variety's walk
    /// flag is clear).</summary>
    public static double WalkFactor(uint objectId, uint typeHash, Poe2Monsters.Variety? variety) =>
        Enabled && variety is { SpeedRollWalk: true } v && v.SpeedRollMin != v.SpeedRollMax
            ? Factor(Percent(objectId, typeHash, v.SpeedRollMin, v.SpeedRollMax)) : 1.0;
}
