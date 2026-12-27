using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private const string ParryEffect = "ParryPlayer";
    internal const uint ParryGemHash = 2996355574;
    private const double ParrySeconds = .3; // end_parry on the opening action

    // The implicit names an action even though this base has no ItemInherentSkills row.
    private Poe2Gems.Gem? BucklerParry =>
        OffHand is { Implicits: { } mods, Wieldable: > 0 } shield &&
        mods.Any(m => m.Id == "BucklerImplicitDisplayParry1") &&
        _gemTable.FindHash(ParryGemHash) is { Effect.Id: ParryEffect } gem &&
        AttacksPoe2.WeaponAllows(gem, shield.Wieldable.Value) ? gem : null;

    private GrantedSkillPoe2? BucklerGrant(InstanceGemsPoe2.Hand hand) =>
        BucklerParry is { } gem && InstanceGemsPoe2.Skill(gem, 1, 0, hand) is { } skill
            ? skill with { Id = Poe2StartingSkills.OffHandGrantedSkillId } : null;

    private bool ShieldRefused(Poe2Gems.Gem gem) =>
        OffHand is not { Wieldable: > 0 } shield || !AttacksPoe2.WeaponAllows(gem, shield.Wieldable.Value)
        || (gem.Effect.Id == ParryEffect && BucklerParry == null);

    // A tap releases the held cast immediately. Its opening action still lasts until
    // end_parry, a cancellation, or a change of equipment, whichever comes first.
    private double _parryStart = double.NegativeInfinity;

    private IEnumerable<byte[]> StartParry(SkillCastPoe2 cast)
    {
        _parryStart = cast.Start;
        return [];
    }

    private bool ParryWindow(double now) =>
        _playerLife > 0 && _playerAction is { SkillId: Poe2StartingSkills.OffHandGrantedSkillId } action &&
        now >= _parryStart && now < Math.Min(action.End, _parryStart + ParrySeconds) && BucklerParry != null;

    // Snapshot the off-hand defence at attack time. The local model uses the class's unarmed range as the
    // starting physical hit, then adds the level's shield damage before hit multipliers and supports.
    private (int Min, int Max)? ShieldHitBasis(Poe2Gems.Gem gem, Poe2Gems.Combat? combat)
    {
        if (gem.Effect.Sets is not [var first, ..]
            || !first.Flags.Contains("replace_off_hand_unarmed_attack_stats_with_shield_wieldable_type")
            || combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats is not { } stats
            || OffHand is not { } type || Equipment[Poe2Equipment.OffRow(_weaponSet)].Items.FirstOrDefault() is not { } worn)
            return null;
        var (armour, evasion, _) = Poe2ItemProperties.Defences(worn.Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash);
        int groups = armour / 15, combined = (armour + evasion) / 15;
        int min = Poe2StartingSkills.UnarmedMinimumDamage
            + groups * stats.GetValueOrDefault("off_hand_minimum_added_physical_damage_per_15_shield_armour")
            + combined * stats.GetValueOrDefault("off_hand_minimum_added_physical_damage_per_15_shield_armour_and_evasion_rating");
        int max = Poe2StartingSkills.UnarmedMaximumDamage(ClassRow)
            + groups * stats.GetValueOrDefault("off_hand_maximum_added_physical_damage_per_15_shield_armour")
            + combined * stats.GetValueOrDefault("off_hand_maximum_added_physical_damage_per_15_shield_armour_and_evasion_rating");
        return (min, max);
    }

    // A throwing hand can release the shield past a close enemy. Keep the actual release and check that enemy on
    // the way back. The return uses the same collision and wall tests and the original set of enemies already hit.
    private bool ReturnThrownShield(SkillProjectile shot, double distance, double now)
    {
        if (shot.Returning || shot.Lands || shot.Use is not { } use || !use.Gem.Is("ShieldSkill")
            || !use.OwnFlag(0, "projectiles_return") || !use.OwnFlag(0, "always_pierce")) return false;
        var player = Walk.Cell(now);
        double x = shot.X + shot.Ux * distance, y = shot.Y + shot.Uy * distance;
        double dx = player.X - x, dy = player.Y - y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-6) return false;
        (shot.X, shot.Y, shot.Ux, shot.Uy) = (x, y, dx / length, dy / length);
        (shot.Length, shot.Flown, shot.Release) = (length, 0, now);
        (shot.Returning, shot.Chained, shot.PierceLeft) = (true, false, Poe2Gems.PierceAll);
        return true;
    }
}
