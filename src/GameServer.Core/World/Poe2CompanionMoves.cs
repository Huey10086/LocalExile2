using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>What a companion's own skill does.</summary>
public enum CompanionMoveKind { Strike, Slam, Leap, Shape, Sweep, Roar, Howl, Whoop, Clones }

/// <summary>A clip's own times (ms) and its contact's place: the first contact, and when and how far (cells; 0: to where the skill's dash goes)
/// it moves the body.</summary>
public sealed record CompanionClip(int LengthMs, double ContactMs, StrikePlace At, double MovesFromMs = 0, double MovesToMs = 0, double Cells = 0);

/// <summary>
/// One of a companion's own skills besides its everyday attack and its Command (monster-skills.json). Its damage is the
/// companion's hit times 1 + BaseMultiplier / 10000. <paramref name="ReachCells"/> comes on top of its attack's reach.
/// </summary>
public sealed record CompanionMove(CompanionMoveKind Kind, uint SkillId, Poe2MonsterSkills.Skill Skill, double ReachCells, double RadiusCells,
    (int Min, int Max) Damage)
{
    /// <summary>The parts it hits with in place of a circle (the bear's leap, the manifested weapons' shapes), each with its own damage.</summary>
    public IReadOnlyList<(string Effect, GeometrySkill Shape, (int Min, int Max) Damage)> Parts { get; init; } = [];
    /// <summary>Its clip, where the clips file does not have it (the manifested weapons').</summary>
    public CompanionClip? Clip { get; init; }
    /// <summary>The skill of its part in the companion's own list (the sword's clones).</summary>
    public uint PartSkillId { get; init; }
    public double CooldownSeconds => Skill.CooldownMs / 1000.0;
    /// <summary>Used once, when the companion appears ("Hyenas whoop when they first appear").</summary>
    public bool OnAppearing => Skill.Id == Poe2CompanionMoves.FirstWhoop;
}

public static class Poe2CompanionMoves
{
    /// <summary>The wolf's howl: ExecuteGEAL row 326, radius 120, <c>triggerer.AddBuffTemplate( PrimalInspiration )</c>; BuffTemplates row 634:
    /// 20 % of damage gained as physical for 8 seconds.</summary>
    public const string PrimalInspiration = "EGPackleaderPrimalInspiration";
    public const int InspirationRadius = 120, InspirationPercent = 20;
    public const double InspirationSeconds = 8;

    /// <summary>The hyenas' whoops: ExecuteGEAL row 311, radius 40, <c>triggerer.HinderForDuration( this, 4, -15 )</c>.</summary>
    public const string FirstWhoop = "HyenaHinderWhoopMinion", LaterWhoop = "HyenaStandaloneWhoop";
    public const int WhoopRadius = 40, WhoopHinderPercent = 15;
    public const double WhoopSeconds = 4;

    // Manifest Weapon, "the Manifested Weapon gains an additional Attack depending on its weapon type": the type is in each skill's name
    // (WieldableClasses rows), and the client's ACT has each animation only in that weapon's stance (AnimatedWeaponPlayer.act: GroundSlam in
    // TwoHandMace alone, so a one-hand mace has none: without a clip the action would not end). The data has none for axes, claws and flails.
    // A sword's has no clip of its own: it is instant and sets clones (SwordClones).
    // The clips: the stances' timelines (AnimatedWeaponPlayerNew/Timelines/Mace_2h, Spear, Quarterstaff, Talisman.atl), which the clips file does
    // not follow; the talisman's is a view of its slam_01 (2000 ms) from 410 ms on.
    private static readonly (string Skill, int Wieldable, CompanionClip? Clip)[] WeaponAttacks =
    [
        ("GAAnimateWeaponMaceSlam", 10, new(2000, 1430.6, (0f, -76.1077f))),
        ("DTTAnimateWeaponSpearDashStab", 17, new(1000, 368.1, (9.1383f, -44.2686f), 347, 608.8)),
        (QuarterstaffSweep, 16, new(1466, 332.9, (-8.5368f, -33.8742f), 319.8, 953.6, 100 * CellsPerWorldUnit)),
        ("GAManifestWeaponTalismanRake", 26, new(1590, 958.5, (0f, -36.1109f))),
        ("GAManifestWeaponDaggerCorruptionStab", 1, new(1000, 368.1, (9.1383f, -44.2686f))),
        ("GTManifestWeaponSwordEchoSwipe1H", 3, null),
        ("GTManifestWeaponSwordEchoSwipe2H", 8, null),
    ];

    /// <summary>
    /// A clone's swing: the EffectDrivenEvent of AnimatedWeaponPlayerCloneSwing1H.ao and 2H.ao, 1.3 s into the clone's clip: a rectangle 54 cells
    /// long and 8 wide that grows for 0.2 s in steps of 33 ms (drawn by 0x141eab8f0, case 3; its band 0x141eac170). EffectDrivenSkill rows 175 and
    /// 176 stand the clone at the action's target, the trigger's point (+0x24: 4), and turn it from there (+0x6b: 4) to the target of what the
    /// weapon is at (+0x6f: 11), 0x141eaa1d0. The clip runs at its own speed: the action sets only its scale.
    /// </summary>
    public const double CloneSwingSeconds = 1.3;
    public static readonly GeometryAttackData CloneSwing = new(-1, 3, 2, 2, 4, 0, 54, 8, 0, false, false, false, ExpandMs: 200, StepMs: 33);

    private const double CellsPerWorldUnit = 0.092;
    // Its shape is its clip's (cone_01's damage_patterns: twice a full circle of 196 world units). That it hits once a use is inferred.
    private const string QuarterstaffSweep = "GAAnimateWeaponQuarterstaffSweep";
    private const double SweepCells = 196 * CellsPerWorldUnit;

    /// <summary>The monster with only the additional attack of the weapon it holds.</summary>
    public static Poe2Monster OfItsWeapon(Poe2Monster m) => m.Kit is not { } kit ? m : m with { Kit = kit with { CompanionMoves =
        [.. kit.CompanionMoves.Where(o => Array.Find(WeaponAttacks, w => w.Skill == o.Skill.Id) is not { Skill: not null } own || m.Object.Held?.MainWieldable == own.Wieldable)] } };

    /// <summary>The strikes, slams, leaps, roars and howls of a kit. Not here: what the server cannot tell the effect of, and the
    /// projectiles, spells, grounds and summons of tamed beasts.</summary>
    public static List<CompanionMove> Of(Poe2MonsterSkills.Entry e, Poe2Monster m)
    {
        var moves = new List<CompanionMove>();
        if (m.Variety is not { } v || m.Attack is not { } hit) return moves;
        for (int k = 0; k < e.Skills.Count; k++)
        {
            var s = e.Skills[k];
            var types = s.Types ?? [];
            if (s.Trigger is { Supported: true, EffectId: { } swing } && WeaponAttacks.Any(w => w.Skill == s.Id) && s.RowAt(m.Level) is not null
                && e.Skills.ToList().FindIndex(x => x.Id == swing) is >= 0 and var part)
            {
                var by = e.Skills[part];
                moves.Add(new(CompanionMoveKind.Clones, ActorSkillsPoe2.FirstSkillId + (uint)k, s, 0, 0, Poe2MonsterSkills.Scaled(hit, 1 + by.Multiplier / 10_000.0))
                {
                    Parts = [(by.Id, new GeometrySkill(by.Id, CloneSwing, 1, 0), Poe2MonsterSkills.Scaled(hit, 1 + by.Multiplier / 10_000.0))],
                    PartSkillId = ActorSkillsPoe2.FirstSkillId + (uint)part,
                });
                continue;
            }
            if (s.Role != "move" || s.Effect == v.AttackEffect || s.RowAt(m.Level) is null || s.Flags?.Contains("is_commandable_skill", StringComparer.Ordinal) == true) continue;
            (int, int) Hit(Poe2MonsterSkills.Skill of) => Poe2MonsterSkills.Scaled(hit, 1 + of.Multiplier / 10_000.0);
            bool attack = types.Contains("Attack") && !s.DealsNoDamage && s.Spell is null;
            double reach = Math.Max(0, s.Stat("attack_maximum_action_distance_+")), radius = s.Stat("active_skill_base_area_of_effect_radius") * InstanceSessionPoe2.CellsPerAreaUnit;
            CompanionMove? move = s.Id switch
            {
                PrimalInspiration => new(CompanionMoveKind.Howl, 0, s, 0, InspirationRadius * InstanceSessionPoe2.CellsPerAreaUnit, (0, 0)),
                FirstWhoop or LaterWhoop => new(CompanionMoveKind.Whoop, 0, s, 0, WhoopRadius * InstanceSessionPoe2.CellsPerAreaUnit, (0, 0)),
                _ => null,
            };
            if (move is null && types.Contains("Warcry") && s.Stat("warcry_intimidate_for_ms") > 0) move = new(CompanionMoveKind.Roar, 0, s, 0, radius, (0, 0));
            if (move is null && s.Active is "dash_to_target" or "dash_attack_to_target")
            {
                var parts = (s.Parts ?? []).Select(p => e.Skills.FirstOrDefault(x => x.Id == p)).Where(p => p is { Spell: null, DealsNoDamage: false } && p.GeometryShape is not null)
                    .Select(p => (p!.Id, p.GeometryShape!, Hit(p))).ToList();
                if (parts.Count > 0) move = new(CompanionMoveKind.Leap, 0, s, 0, radius, (0, 0)) { Parts = parts };
            }
            if (move is null && attack && s.Active == "geometry_attack" && WeaponAttacks.Any(w => w.Skill == s.Id) && s.GeometryShape is { } shape)
                move = new(CompanionMoveKind.Shape, 0, s, 0, 0, Hit(s)) { Parts = [(s.Id, shape, Hit(s))] };
            if (s.Id == QuarterstaffSweep) move = new(CompanionMoveKind.Sweep, 0, s, 0, SweepCells, Hit(s));
            if (move is null && attack && radius > 0 && s.Active.StartsWith("leap_slam", StringComparison.Ordinal)) move = new(CompanionMoveKind.Leap, 0, s, 0, radius, Hit(s));
            if (move is null && attack && radius > 0 && types.Contains("Slam")) move = new(CompanionMoveKind.Slam, 0, s, reach, radius, Hit(s));
            if (move is null && attack && s.Active == "melee" && !(s.FiresArrows && m.Object.Held is { Shoots: true })) move = new(CompanionMoveKind.Strike, 0, s, reach, 0, Hit(s));
            if (move is not null) moves.Add(move with { SkillId = ActorSkillsPoe2.FirstSkillId + (uint)k, Clip = Array.Find(WeaponAttacks, w => w.Skill == s.Id).Clip });
        }
        return moves;
    }
}
