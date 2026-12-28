using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>How a player attack skill lands, picked from its gem's ActiveSkillTypes and hits (<see cref="AttacksPoe2.ShapeOf"/>).</summary>
public enum AttackShapePoe2
{
    /// <summary>A melee strike (MeleeSingleTarget: Boneshatter, Ice Strike, a weapon's Mace Strike): the target, or the first
    /// monster in reach towards the aim, plus the hit's area round it.</summary>
    Strike,
    /// <summary>A slam or another melee area (Slam: Earthquake, Sunder, Rolling Slam; Wind Blast): areas in front.</summary>
    Slam,
    /// <summary>Projectiles from the player (a hit with the projectile flag: Lightning Arrow, Spear Throw, Bow Shot ...).</summary>
    Projectile,
    /// <summary>Arrows falling on the aimed area (Rain: Rain of Arrows, Lightning Rod, Toxic Growth).</summary>
    Rain,
    /// <summary>A jump to the aimed cell, then a slam where the player lands (Jumping or Travel: Leap Slam, Molten Crash,
    /// Thunderous Leap, Vaulting Impact).</summary>
    Leap,
    /// <summary>A rush towards the aim, hitting where it ends (Travel and Channel: Shield Charge, Rampage).</summary>
    Charge,
    /// <summary>A hit where the player stands, then a jump back from the aim (Escape Shot; Disengage, whose reach is negative).</summary>
    Escape,
    /// <summary>A crossbow ammo gem (CrossbowAmmoSkill with a shot): loads bolts, then each use fires one (Fragmentation
    /// Rounds, Armour Piercing Rounds, Galvanic Shards, Explosive Shot).</summary>
    Ammo,
    /// <summary>A thrown trap (ThrowsTrap): the throw deals no damage (base_deal_no_damage); the trap on the ground sets off
    /// the skill's second effect (<see cref="TrapsPoe2"/>).</summary>
    Throw,
}

/// <summary>
/// Player attack skills (K2): the server's model of each attack gem from its data (gems.json: the hits' multipliers,
/// areas, projectiles, pierce, chains, stun, the attack speed multiplier, the weapon requirement, the skill types).
/// Damage is the main hand's (the skill's final stats, <see cref="AttackPoe2.Of"/>) times the hit's multiplier; the attack
/// time is the weapon's divided by the gem's attack speed. The shapes' geometry (jump, charge and escape distances,
/// projectile spread) is ours: the data has none of it.
/// </summary>
public static class AttacksPoe2
{
    /// <summary>The farthest a jump goes (cells, ours: Leap Slam has no distance in the data; a gem with attack_maximum_action_distance_+ goes by that).</summary>
    public const double LeapCells = 30;

    /// <summary>How far a charge rushes at most (cells, ours) and how fast (cells per second: three times the walk).</summary>
    public const double ChargeCells = 30, ChargeCellsPerSecond = 3 * DirectionWalk.DefaultSpeed;

    /// <summary>How far an escape jumps back when its clip's movement is not in the data (cells, ours).</summary>
    public const double EscapeCells = 12;

    /// <summary>The angle (degrees) between two projectiles of a volley, and the widest a volley spreads (ours).</summary>
    public const double SpreadDegrees = 8, MaxSpreadDegrees = 60;

    /// <summary>How far a projectile looks for the next monster when it chains (cells, ours).</summary>
    public const double ChainCells = 30;

    /// <summary>The attacks whose area is round the player, wherever they are aimed, by their descriptions: "Repeatedly hammer
    /// your Shield with your weapon causing damaging shockwaves in an area around you". Nightmare acts on the Shades alone (ours).</summary>
    public static readonly IReadOnlySet<string> AroundThePlayer = new HashSet<string>(StringComparer.Ordinal) { "ResonatingShieldPlayer", "NightmarePlayer", InstanceSessionPoe2.BladeConduit };

    /// <summary>The shape of a gem's attack at a level's combat values, or null for a gem that is not an attack (a spell,
    /// a buff, a minion) or has no hit the server can model (a herald, a persistent buff).</summary>
    public static AttackShapePoe2? ShapeOf(Poe2Gems.Gem gem, Poe2Gems.Combat? combat)
    {
        // A buff that is not a melee hit (Toxic Domain) or a persistent one (the heralds) is K3's; Staggering Palm (a
        // strike with a buff) is an attack.
        if (!gem.Is("Attack") || gem.Kind != Poe2Gems.SkillKind || gem.Is("Persistent") || gem.Is("Buff") && !gem.Is("Melee")) return null;
        if (gem.Is("CrossbowAmmoSkill")) return combat?.Shot is not null ? AttackShapePoe2.Ammo : null;
        if (gem.Is("ThrowsTrap")) return TrapsPoe2.Throws(gem.Effect.Id) ? AttackShapePoe2.Throw : null;
        var hit = combat?.Hits is { Count: > 0 } hits ? hits[0] : null;
        if (gem.Is("Rain")) return AttackShapePoe2.Rain;
        // A strike that dashes to its monster (Rake: "Movement", with 3 less reach) goes forwards.
        bool dashes = gem.Is("Strike") && !gem.Is("Jumping") && gem.Effect.Sets?.Any(s => s.Stats.ContainsKey("base_melee_dash_range")) == true;
        bool moves = !dashes && (gem.Is("Jumping") || gem.Is("Travel") || gem.Is("Movement")) && !ThrownWalking(gem);
        if (moves && (gem.Is("RangedAttack") && !gem.Is("Melee") || (combat?.AddedReach ?? 0) < 0)) return AttackShapePoe2.Escape;
        if (moves && gem.Is("Channel")) return AttackShapePoe2.Charge;
        if (moves && (gem.Is("Jumping") || gem.Is("Travel"))) return AttackShapePoe2.Leap;
        if (hit is { Flags: var f } && (f & Poe2Gems.HitFlags.Projectile) != 0) return AttackShapePoe2.Projectile;
        if (gem.Is("MeleeSingleTarget") || gem.Is("Strike"))   // the ActiveSkillType's name before 1.0, and on it
            return AttackShapePoe2.Strike;
        return AttackShapePoe2.Slam;
    }

    // Of type Travel, but a projectile that the player throws while walking on: Soaring Midnight, the only one of the kind in gems.json.
    private static bool ThrownWalking(Poe2Gems.Gem gem) =>
        gem.Effect.Sets is [var main, ..] && main.Flags.Contains("base_is_projectile") && main.Flags.Contains("can_perform_skill_while_moving");

    /// <summary>Whether the main hand (its WieldableClasses row, 0 unarmed) meets the gem's weapon requirement (gems.json
    /// "weapons"; any hand without one). The client greys such a skill itself (the record's source byte and the hand
    /// records, wave 26 follow-up); the server refuses its use too.</summary>
    public static bool WeaponAllows(Poe2Gems.Gem gem, int wieldable) =>
        gem.Weapons is not { Count: > 0 } weapons || weapons.Contains(wieldable);

    // The WieldableClasses rows of the weapons that take both hands (the client's table 0x14342f0d8), and those of weapons (0x14342f038).
    private static readonly HashSet<int> BothHanded = [6, 8, 9, 10, 15, 16, 18, 22, 26],
        Weapon = [1, 3, 4, 5, 6, 8, 9, 10, 14, 15, 16, 17, 18, 20, 22, 24, 25, 26];

    /// <summary>
    /// Whether the two hands together (WieldableClasses rows, 0 an empty one) meet what the skill's types ask of them, as the
    /// client's 0x14229c250 decides it: DualWieldOnly wants a fitting weapon in both hands (Gladiator's Prowess),
    /// RequiresBothHands either that or a two-handed weapon without a shield beside it (Cyclone: "Dual or Two Hand Swords"),
    /// NoDualWield not two fitting ones, RequiresOffHandNotWeapon no weapon in the off hand. Which weapon the main hand needs is
    /// <see cref="WeaponAllows"/>'s; the texts of the requirement rows (Dual Swords) are only shown.
    /// </summary>
    public static bool HandsAllow(Poe2Gems.Gem gem, int main, int off)
    {
        bool both = WeaponAllows(gem, main) && WeaponAllows(gem, off);
        if (gem.Is("DualWieldOnly") && !both || gem.Is("NoDualWield") && both) return false;
        if (gem.Is("RequiresOffHandNotWeapon") && Weapon.Contains(off)) return false;
        return !gem.Is("RequiresBothHands") || both || BothHanded.Contains(main) && (off == 0 || Weapon.Contains(off));
    }

    /// <summary>
    /// The attack's whole speed as the one hand_attack_speed_+% its skill record carries (<see
    /// cref="Poe2AttackTime"/>): the gem level's AttackSpeedMultiplier (−40: 60 % of the speed, Boneshatter) times the
    /// supports' increased and more attack speed (<see cref="Poe2Gems.Combat.ActionTimeMultiplier"/>, 1 / that product),
    /// to the nearest whole percent. 0 without either.
    /// </summary>
    public static int SpeedPercent(Poe2Gems.Combat? combat) =>
        combat is null ? 0 : Poe2AttackTime.SpeedPercent((1 + combat.AttackSpeed / 100.0) / combat.ActionTimeMultiplier);

    /// <summary>
    /// The attack's time (seconds) as the client asks its animation for it (<see cref="Poe2AttackTime.Seconds"/>): the
    /// hand's base attack duration <paramref name="baseMs"/> over the speed the record carries (<see cref="SpeedPercent"/>),
    /// the gem's added attack time with it. 1.0: that time is GrantedEffectsPerLevel's _23, which the client adds to the weapon's
    /// (additional_weapon_base_attack_time_ms, 0x14229f16b, in main_hand_total_base_attack_duration_ms 0x1427110c0) before the
    /// speed; until 0.5.5 it was total_attack_time_+_ms, added after the speed (vt+0x730).
    /// </summary>
    public static double AttackSeconds(int baseMs, Poe2Gems.Combat? combat) => Poe2Build.Is100
        ? Poe2AttackTime.Seconds(WithAddedTime(baseMs, combat), SpeedPercent(combat))
        : Poe2AttackTime.Seconds(baseMs, SpeedPercent(combat), combat?.AddedAttackMs ?? 0);

    /// <summary>A hand's total base attack duration in 1.0: its weapon's time (0: the client's own 1.0 s) and the gem's added.</summary>
    public static int WithAddedTime(int baseMs, Poe2Gems.Combat? combat) =>
        (baseMs == 0 ? (int)(Poe2AttackTime.MissingBaseSeconds * 1000) : baseMs) + (combat?.AddedAttackMs ?? 0);

    /// <summary>A hit's damage range: the weapon's times the hit's multiplier (1/10000 more or less).</summary>
    public static (int Minimum, int Maximum) Damage(AttackPoe2 attack, Poe2Gems.Hit hit)
    {
        double scale = Math.Max(0, 10_000 + hit.Multiplier) / 10_000.0;
        int min = (int)Math.Round(attack.MinimumDamage * scale, MidpointRounding.AwayFromZero);
        return (min, Math.Max(min, (int)Math.Round(attack.MaximumDamage * scale, MidpointRounding.AwayFromZero)));
    }

    /// <summary>The unit directions of a volley of <paramref name="count"/> projectiles fanned round the aim (relative),
    /// <see cref="SpreadDegrees"/> apart up to <see cref="MaxSpreadDegrees"/> in all; straight down without an aim.</summary>
    public static IReadOnlyList<(double X, double Y)> Volley((int X, int Y) aim, int count) =>
        ClientFan && ClientVolley(aim, count, new Poe2Projectiles.FanStats()) is { } client ? client : OwnVolley(aim, count);

    /// <summary>Whether an attack's volley fans as the client's does (<see cref="ClientVolley"/>); on with
    /// <see cref="Poe2SkillRecordStats.AdditionalCount"/> (env <c>Game_POE2_PROJECTILE_COUNT=0</c> keeps the earlier
    /// <see cref="SpreadDegrees"/> fan).</summary>
    public static bool ClientFan { get; set; } = Poe2SkillRecordStats.AdditionalCount;

    /// <summary>
    /// The unit directions of an attack's volley as the client fans it (<see cref="Poe2Projectiles.Fire"/> without a
    /// contact position, 30 units ahead of the cell centre, then <see cref="Poe2Projectiles.Fan"/>: the default width 60
    /// over |T − S|), from the attacker's cell towards <paramref name="aim"/> (relative). Null for an aim at the own cell
    /// (the client's random direction, not ported).
    /// </summary>
    public static IReadOnlyList<(double X, double Y)>? ClientVolley((int X, int Y) aim, int count, Poe2Projectiles.FanStats fan)
    {
        if (Poe2Projectiles.Facing((0, 0), aim) is not float facing
            || Poe2Projectiles.Fire((0, 0), aim, null, facing, new Poe2Projectiles.ReleaseStats(false, false, false)) is not { } release)
            return null;
        var points = Poe2Projectiles.Fan(release, Math.Max(1, count), fan);
        return [.. points.Select(p => { var u = (p - release.Spawn).Unit(); return ((double)u.X, (double)u.Y); })];
    }

    // The earlier fan (SpreadDegrees apart, at most MaxSpreadDegrees).
    private static IReadOnlyList<(double X, double Y)> OwnVolley((int X, int Y) aim, int count)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        double ux = length == 0 ? 0 : aim.X / length, uy = length == 0 ? 1 : aim.Y / length;
        count = Math.Max(1, count);
        double step = count == 1 ? 0 : Math.Min(SpreadDegrees, MaxSpreadDegrees / (count - 1)) * Math.PI / 180;
        var list = new List<(double, double)>(count);
        for (int k = 0; k < count; k++)
        {
            double a = (k - (count - 1) / 2.0) * step, c = Math.Cos(a), s = Math.Sin(a);
            list.Add((ux * c - uy * s, ux * s + uy * c));
        }
        return list;
    }

    /// <summary>Where a move of up to <paramref name="cells"/> from <paramref name="from"/> along <paramref name="direction"/>
    /// (relative; its length is the wanted distance) ends: the last walkable cell on the line (all are without a walk map).</summary>
    public static (int X, int Y) MoveEnd((int X, int Y) from, (double X, double Y) direction, double cells, Func<int, int, bool>? walkable)
    {
        double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        if (length == 0) return from;
        double reach = Math.Min(length, cells), ux = direction.X / length, uy = direction.Y / length;
        var end = from;
        for (double along = 0.5; along <= reach + 1e-9; along += 0.5)
        {
            var cell = ((int)Math.Round(from.X + ux * along), (int)Math.Round(from.Y + uy * along));
            if (walkable is not null && !walkable(cell.Item1, cell.Item2)) break;
            end = cell;
        }
        return end;
    }

    /// <summary>A hit's stun build-up before the physical and melee multipliers: its damage at the hit's stun multiplier
    /// (−100: none, Boneshatter's strike). The light and heavy stun rules are <see cref="StunPoe2"/>'s (wave 82).</summary>
    public static double StunBuildup(int damage, int stunPercent) => Math.Max(0, damage * (100.0 + stunPercent) / 100);
}
