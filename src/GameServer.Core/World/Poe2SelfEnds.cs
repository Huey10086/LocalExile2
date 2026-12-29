using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Which moves end the monster that uses them (PORTING-POE2.md, "Skills that end their user"). No stat, flag or skill type says it, and the
/// monsters' AI files are not in the client; what the client's data does show, in this order:
/// <list type="number">
/// <item>The move's clip has the event "die" or "delete" (animation-clips.json "events"). Of the monsters' clips only deaths, despawns and
/// self-detonations (and a miner's running cart) have one. It is gone at that event.</item>
/// <item>An area spell whose own clip, or that of a part it fires, is a death clip of the monster's ACT (the Volatile Scarab:
/// CGEVolatileScarabExplode plays death_01). It is gone at the hit. Inferred.</item>
/// <item>Its action class is SuicideExplosion (ActionTypes 79) and the clip does not carry its user off by a "warp" event (the Twilight
/// Order Scholar's lightning warp is of that class too). It is gone when the action ends. Inferred, by the class's name.</item>
/// <item>The Volatile Boar's explosion: its .ot takes the body away at the contact of that clip (<c>on_event_contact_for_charge_explode_end_01 =
/// HideMeshSegmentsBySubstring</c>). It is gone when the action ends, inferred: not at the hit, for one recorded on the official
/// server (2026-12-28, 1.0.1) was still alive 1.19 s after it began, 0.69 s after the contact, and died of a blow then.</item>
/// </list>
/// </summary>
public static class Poe2SelfEnds
{
    /// <summary>Env <c>Game_POE2_MOVES_END_USERS</c>, on unless "0".</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MOVES_END_USERS") != "0";

    public const string BoarExplosion = "GSExplodingPigExplode", SuicideClass = "suicide_explosion", AreaDamage = "is_area_damage", Commanded = "is_commandable_skill";

    /// <summary>The monster with the moves marked that end it. Not for a player's minion.</summary>
    public static Poe2Monster Of(Poe2AnimationClips clips, Poe2MonsterSkills.Entry? skills, Poe2Monster m)
    {
        if (!Enabled || skills is null || m.Kit is not { } kit || !clips.HasVariety(m.VarietyId)) return m;
        var moves = kit.Moves.Select(x => Mark(clips, skills, x)).ToList();
        if (moves.SequenceEqual(kit.Moves)) return m;
        // Ours: a monster whose everyday swing is its self-detonation (the Forsaken Miner's arm_self_detonate_01) sets off its explosion there,
        // the area spell round itself for which its ACT has no clip: on the client it would throw a grenade for it (Animation.dat's fallback).
        if (moves.FindIndex(x => x is { Generic: true, EndsIt: true }) is >= 0 and var swing
            && moves.FirstOrDefault(x => x is { Kind: MonsterMoveKind.Area, Spell: true, Geometry: not null, Animation: { } key } && clips.PlayedKey(skills.Id, key) != key) is { } burst)
        {
            moves[swing] = moves[swing] with { Bursts = burst };
            moves.Remove(burst);
        }
        // One with no attack of its own (the Vril Apparition) has no swing either: it would play the explosion for it, without end.
        return m with { Attack = moves.Any(x => x.Generic) ? m.Attack : null, Kit = kit with { Moves = moves } };
    }

    static MonsterMove Mark(Poe2AnimationClips clips, Poe2MonsterSkills.Entry skills, MonsterMove move)
    {
        if (move.EndsIt || skills.Skills.FirstOrDefault(s => s.Effect == move.Row && s.Id == move.Effect) is not { } skill || Has(skill, Commanded)) return move;
        string? key = KeyOf(skill);
        if (key is not null && clips.UserEndsAt(skills.Id, key) is { } share) return move with { EndsIt = true, EndsAtShare = share };
        if (skill.Spell is not null && Has(skill, AreaDamage) && (Deadly(skill) || (skill.Parts ?? []).Any(p => skills.Skills.FirstOrDefault(s => s.Id == p) is { } part && Deadly(part))))
            return move with { EndsIt = true, EndsAtHit = true };
        if (skill.Id == BoarExplosion) return move with { EndsIt = true };
        // Ours: it goes off round its user, not at the target from the spell's range, so its user comes as near as its radius.
        return skill.Active == SuicideClass && key is not null && !clips.HasEvent(skills.Id, key, "warp")
            ? move with { EndsIt = true, RoundItself = true, MaxCells = Math.Min(move.MaxCells, move.RadiusCells) } : move;

        string? KeyOf(Poe2MonsterSkills.Skill s) => s.Animation ?? clips.AskedKey(skills.Id, s.Effect);
        // (Not one that asks for the Death key itself: that is what its user does when it dies, GSIceGoblinDeath.)
        bool Deadly(Poe2MonsterSkills.Skill s) => KeyOf(s) is { } k && !k.StartsWith("Death", StringComparison.Ordinal) && clips.PlaysDeath(skills.Id, k);
    }

    static bool Has(Poe2MonsterSkills.Skill s, string flag) => s.Flags is { } f && f.Contains(flag, StringComparer.Ordinal);
}
