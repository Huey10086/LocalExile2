using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>What a companion's own skill does.</summary>
public enum CompanionMoveKind { Strike, Slam, Leap, Roar, Howl, Whoop }

/// <summary>
/// One of a companion's own skills besides its everyday attack and its Command (monster-skills.json). Its damage is the
/// companion's hit times 1 + BaseMultiplier / 10000. <paramref name="ReachCells"/> comes on top of its attack's reach.
/// </summary>
public sealed record CompanionMove(CompanionMoveKind Kind, uint SkillId, Poe2MonsterSkills.Skill Skill, double ReachCells, double RadiusCells,
    (int Min, int Max) Damage)
{
    /// <summary>The parts it hits with in place of a circle (the bear's leap), each with its own damage.</summary>
    public IReadOnlyList<(string Effect, GeometrySkill Shape, (int Min, int Max) Damage)> Parts { get; init; } = [];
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
            if (move is null && s.Active == "dash_to_target")
            {
                var parts = (s.Parts ?? []).Select(p => e.Skills.FirstOrDefault(x => x.Id == p)).Where(p => p is { Spell: null, DealsNoDamage: false } && p.GeometryShape is not null)
                    .Select(p => (p!.Id, p.GeometryShape!, Hit(p))).ToList();
                if (parts.Count > 0) move = new(CompanionMoveKind.Leap, 0, s, 0, radius, (0, 0)) { Parts = parts };
            }
            if (move is null && attack && radius > 0 && s.Active.StartsWith("leap_slam", StringComparison.Ordinal)) move = new(CompanionMoveKind.Leap, 0, s, 0, radius, Hit(s));
            if (move is null && attack && radius > 0 && types.Contains("Slam")) move = new(CompanionMoveKind.Slam, 0, s, reach, radius, Hit(s));
            if (move is null && attack && s.Active == "melee" && !(s.FiresArrows && m.Object.Held is { Shoots: true })) move = new(CompanionMoveKind.Strike, 0, s, reach, 0, Hit(s));
            if (move is not null) moves.Add(move with { SkillId = ActorSkillsPoe2.FirstSkillId + (uint)k });
        }
        return moves;
    }
}
