using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The skill gem a shield carries in its Mods component (PORTING-POE2.md, "Raise Shield"). The client's skill panel
/// (SkillGemPanel, 0x140bfae10 on 1.0.1) does not list the Actor's skills: for each worn item it makes a row per skill gem
/// nested in the item's Mods, so without one Raise Shield has no row. The shield's display implicit says which shields
/// grant it. The gem is written with the item and not kept in it: every shield has it, saved ones too.
/// </summary>
internal static class Poe2Shields
{
    // ShieldImplicitDisplayRaiseShield1 (Mods HASH16), and Metadata/Items/Gem/SkillGemShieldBlock with its art.
    internal const ushort RaiseShieldImplicitHash = 50721;
    private const ushort RaiseShieldVisualIdentity = 44893;

    // BucklerImplicitDisplayParry1, and Metadata/Items/Gem/SkillGemParry.
    internal const ushort ParryImplicitHash = 26869;
    internal const uint ParryGemHash = 2996355574;

    /// <summary>The type hash of the blocking skill's gem that a shield's implicits grant, null without one.</summary>
    internal static uint? BlockingGemOf(IEnumerable<ushort> implicits)
    {
        foreach (ushort hash in implicits)
        {
            if (hash == RaiseShieldImplicitHash) return InstanceSessionPoe2.RaiseShieldGemHash;
            if (hash == ParryImplicitHash) return ParryGemHash;
        }
        return null;
    }

    /// <summary>The nested Raise Shield gem of a shield that grants it, else null. Level 1 (experience 0) and no support
    /// sockets: what is sent while the server gives no granted skill an item (<see cref="Poe2GrantedSkillItems"/>, which has both).</summary>
    internal static Item? RaiseShieldGem(Item item)
    {
        foreach (var mod in item.Mods)
            if (mod.Section == ModSection.Implicit && mod.Hash == RaiseShieldImplicitHash)
                return new Item(InstanceSessionPoe2.RaiseShieldGemHash, ["Base", "SkillGem", "Quality", "Sockets"], RaiseShieldVisualIdentity);
        return null;
    }
}
