using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The Riverbank's wounded man (1.0, <see cref="Poe2QuestObjects.WoundedMan"/>): he sits against the rock of his own tile
/// (ZombieIntroFeature), a dead zombie attached to him; talked to, the zombie wakes and kills him while the player stabs
/// it. The values are his client files' (TutorialNPCZombie.ot, introsettlerpeasant01bloody.ao, Character.act); the order the
/// server sends them in is not shipped (his NPCTalk script only calls <c>StabSequence</c>).
/// </summary>
public static class Poe2WoundedMan
{
    /// <summary>InteractionAction interaction_forward_offset, with interaction_requires_exact_position (cells).</summary>
    public const double ForwardOffset = 8;

    /// <summary>His .ao's locator "player" (world units), where put_player_in_spot puts the player.</summary>
    public const double LocatorX = -0.453251, LocatorY = -82.1431;

    /// <summary>InterruptPlayer: <c>InterruptActionsForDuration( 6.0, IntroZombieStab )</c>.</summary>
    public const double HoldSeconds = 6.0;

    /// <summary>IntroZombieStab, Animation.datc64's row (1.0).</summary>
    public static ushort StabAnimation => Protocol.Poe2Build.Animation(797);

    /// <summary>His intro_01's event <c>spike_dropped</c>. Chosen for the weapon's fall: the data name no moment for the
    /// weapon itself, and this is the scene's only drop, 0.2 s before the player can move again.</summary>
    public const double WeaponDropSeconds = 5.8;

    /// <summary>A server-side name among the character's quest flags (as <see cref="Poe2QuestObjects.BenchToolsUsed"/>; no
    /// QuestFlags row): the starting weapon was held back for the scene and not picked up yet.</summary>
    public const string WeaponOwed = "FirstWeaponOwed";

    public static bool Is(ServerObjectPoe2 o) => string.Equals(o.TypePath, Poe2QuestObjects.WoundedMan, StringComparison.OrdinalIgnoreCase);

    /// <summary>His death was played: he is not targetable any more (disabled 1).</summary>
    public static bool IsDead(ServerObjectPoe2 o) => Is(o) && o.State("disabled") == 1;

    public static bool StartsScene(string? script) => script?.Contains("Call(StabSequence", StringComparison.Ordinal) == true;

    /// <summary>The cell the client walks to for his dialogue.</summary>
    public static (int X, int Y) InteractionCell(ServerObjectPoe2 man) => InFront(man, 0, -ForwardOffset);

    /// <summary>The cell of his locator "player".</summary>
    public static (int X, int Y) PlayerCell(ServerObjectPoe2 man) =>
        InFront(man, LocatorX / UnitsPerCell, LocatorY / UnitsPerCell);

    private const double UnitsPerCell = 250 / 23.0;

    // A model faces its -y. On seeds 1 to 50 this side of him is open ground and the other the rock.
    private static (int X, int Y) InFront(ServerObjectPoe2 man, double x, double y)
    {
        double sin = Math.Sin(man.Rotation), cos = Math.Cos(man.Rotation);
        return ((int)Math.Round(man.GridX + x * cos - y * sin), (int)Math.Round(man.GridY + x * sin + y * cos));
    }
}
