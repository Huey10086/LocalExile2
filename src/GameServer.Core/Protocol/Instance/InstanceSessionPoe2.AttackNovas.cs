using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The attacks of type Nova: Elemental Sundering (InstanceSessionPoe2.ElementalSundering.cs) and Blade Conduit, "calling down a surging Nova around you,
/// leaving behind Shocked Ground". Their middle is the player, with Astral Projection the target location (0x1427cb530, as the spells').
/// </summary>
/// <remarks>Inferred: with Astral Projection it goes as far as a spell may; the Shocked Ground is as large as the nova.</remarks>
public sealed partial class InstanceSessionPoe2
{
    internal const string BladeConduit = "BladeConduitPlayer";

    private static (int X, int Y) NovaMiddle(AttackUse use, (int X, int Y) at, (int X, int Y) aimed) =>
        use.Modifiers.Stat("nova_skills_cast_at_target_location") == 0 ? at : SpellClamp(at, (aimed.X - at.X, aimed.Y - at.Y), Poe2Spells.ActionRange);

    private void LeaveConduitGround(AttackUse use, (int X, int Y) middle, double contact) =>
        Schedule(contact, t => AddGround(new("ShockedGround", 0, (middle.X, middle.Y), SetRadius(use, 0),
            use.Value(0, "base_skill_effect_duration") / 1000.0 * GroundDuration(use.Modifiers), Hostile: false, Dot: [], Key: $"conduit:{use.SkillId}") { Grows = GroundGrowth(use.Modifiers, 0, 0) }, t), cancellable: true);
}
