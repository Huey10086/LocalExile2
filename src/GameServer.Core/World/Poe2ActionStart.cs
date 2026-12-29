using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Which skills a monster may start as an action of their own (PORTING-POE2.md, "Actions the client can play"): only those
/// the client finds an animation for in the actor's ACT. The action's start asks for the skill's GrantedEffects Animation,
/// else for its action class's row (animation-clips.json "skills" and "asks"); the ACT lookup (build 27491293:
/// 0x142226580) follows Animation.dat's fallbacks and logs "PeekCombo failed" when neither the actor's stance nor its top
/// level has one. The action then has no clip and so no end: the monster walks on the spot under every later action (live
/// 2026-12-26: Siro for 87 s after GAWhirlingBladeTickDamage). A projectile skill with
/// distribute_projectiles_over_contact_points ends the client: its start 0x141cf3aa0 reads the contacts of the clip that
/// is not there (0x141cf3da2, clip index -1 of a null pointer; twice after Siro's MPWGemlingBossPorcupineSkyFall).
/// </summary>
public static class Poe2ActionStart
{
    /// <summary>Env <c>Game_POE2_ACTIONS_NEED_ANIMATION</c>, on unless "0".</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ACTIONS_NEED_ANIMATION") != "0";

    /// <summary>The stance argument for "whatever stance the actor is in".</summary>
    public const string AnyStance = "*";

    /// <summary>
    /// Whether the skill is only a part of another one: its GrantedEffects row names no Animation and its action class has
    /// none of its own for it either (monster_skills.py's rule for the regular monsters' "part"). The client's class
    /// defaults (GroundSlam for a GeometryAttack) then stand for no move of this monster.
    /// </summary>
    public static bool IsPart(string active, string? animation) => animation is null && (active is
        "geometry_attack" or "geometry_spell" or "geometry_projectiles_attack" or "geometry_projectiles_spell"
        or "geometry_spell_channelled" or "monster_cast_ground_effect_location" or "effect_driven_attack" or "effect_driven_spell"
        or "trigger_beam" or "summon_specific_monsters_on_target" or "summon_specific_monsters_in_front"
        || active.StartsWith("empty_action_", StringComparison.Ordinal));

    /// <summary>Why the client could not play the skill as an action of a variety in a stance (null: the ACT's top level,
    /// <see cref="AnyStance"/>: any), or null when it can, or when the clips do not know the variety or the skill.</summary>
    public static string? Refusal(Poe2AnimationClips clips, string varietyId, int effect, string? animation, string? stance)
    {
        if (!Enabled || clips.VarietyOf(varietyId) is not { } v || (animation ?? clips.AskedKey(varietyId, effect)) is not { } key) return null;
        return clips.Finds(v, key, stance) ? null : $"no {key} in the ACT ({(stance is null ? "stance default" : stance == AnyStance ? "any stance" : stance)})";
    }

    /// <summary>The flag whose projectile action reads the contacts of its clip at the start: without a clip the client ends.</summary>
    public const string ReadsContacts = "distribute_projectiles_over_contact_points";

    /// <summary>Why the client does not start a table_charge skill, or null: its number (skill_behaviour_variation) has no
    /// TableCharge row. Siro's TCGemlingBossBloodHuntEmpowered, 57, the only one of the monsters' without: received and never
    /// begun in 11 of 11 recorded uses, 16 to 84 cells from the player, two of them with nothing else to do for 3.6 s.</summary>
    public static string? NoCharge(Poe2AnimationClips clips, string active, int number) =>
        active == "table_charge" && clips.TableCharges.Count > 0 && !clips.TableCharges.ContainsKey(number.ToString(System.Globalization.CultureInfo.InvariantCulture))
            ? $"no TableCharge row {number}" : null;

    /// <summary>
    /// The ActiveSkills whose action class takes the clip's first "contact" event and reads its time or its place without asking
    /// whether there is one (build 27491293: every call of the event lookup 0x14207dc40 for "contact", 0x9b8d, whose result is used
    /// untested): without a clip, or with one that has no contact, the client ends. True: it is the clip that ends the channel
    /// (Animation.dat AnimationEnd of the skill's Animation), and it is read as the action starts. ChannelledSlam: its start
    /// 0x1417b01a0 asks 0x141d797e0 for that row; a skill without an Animation gets row 0, Idle, which has none, so no clip, and
    /// 0x1420fe9af reads the place of the event that is not there (the Executioner's ExecutionerChannelledSlam, 2026-12-27).
    /// The others read the clip they play: at the start flame_dash (0x141729310), frost_blades (0x14179c410), bind_spectre
    /// (0x1415e5790) and mtx_coin_flip (0x141fb5bd0), the rest later in the action (slots +0x910, +0x948, +0x9a8, +0x200).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, bool> ReadsOneContact = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        ["supercharged_slam"] = true,
        ["flame_dash"] = false, ["frost_blades"] = false, ["bind_spectre"] = false, ["mtx_coin_flip"] = false,
        ["shattering_palm"] = false, ["staggering_palm"] = false, ["skyfall"] = false, ["comet"] = false, ["his_foul_emergence"] = false,
        ["freezing_salvo"] = false, ["magnetic_salvo"] = false, ["frost_darts"] = false, ["rolling_magma"] = false, ["combo_knife_throw"] = false,
        ["dark_effigy_projectile"] = false, ["flame_effigy_projectile"] = false, ["bonestorm"] = false, ["freezing_pulse"] = false,
        ["breach_bone_mortar"] = false, ["mortar_with_ground_effects"] = false, ["fire_mortar_monster"] = false, ["oshabi_orb_projectile"] = false,
    };

    /// <summary>Why the client would end on the skill for want of a contact (<see cref="ReadsOneContact"/>), or null. A clip that is not
    /// known is no reason; a skill whose animation is not known is one, also of a variety the clips do not know.</summary>
    public static string? NoContact(Poe2AnimationClips clips, string varietyId, string? active, int effect, string? animation)
    {
        if (!Enabled || active is null || !ReadsOneContact.TryGetValue(active, out bool ends)) return null;
        if ((ends ? animation : animation ?? clips.AskedKey(varietyId, effect)) is not { } key) return $"{active} reads the contact of its clip and the skill has no Animation";
        if (ends) key += "End";
        if (clips.VarietyOf(varietyId) is not { } v) return null;
        if (!clips.Finds(v, key, AnyStance)) return $"{active} reads the contact of {key}, which the ACT does not have";
        return clips.Lacks(varietyId, key, "contact") is { } clip ? $"{active} reads the contact of {key}, and {clip} has none" : null;
    }

    // A skill the client would end on when its clip is missing is not started either when the clip is not known.
    static string? Refusal(Poe2AnimationClips clips, string varietyId, Poe2Bosses.Skill s, string? stance) =>
        NoContact(clips, varietyId, s.Active, s.Effect, s.Animation) ?? (Enabled ? NoCharge(clips, s.Active, s.SkillId) : null) ?? Refusal(clips, varietyId, s.Effect, s.Animation, stance) ?? (Enabled && s.Flags?.Contains(ReadsContacts, StringComparer.Ordinal) == true
            && s.Animation is null && clips.AskedKey(varietyId, s.Effect) is null ? $"its animation is not known and it has {ReadsContacts}" : null);

    /// <summary>
    /// The stance a boss is in during its n-th phase: its creation stance where nothing of the fight's start leads out of it, else the default one (before
    /// its creation told the client the stance every refusal of the real client
    /// names "stance: default", also for varieties with a MonsterVarieties Stance; the client reads that column where it
    /// transforms an object into another variety, 0x142370530), then what the phases' basic actions change it to. <see cref="AnyStance"/> when a
    /// skill of the script changes it, whose time the script alone knows.
    /// </summary>
    public static string? StanceIn(Poe2AnimationClips clips, Poe2Bosses.Boss data, BossScriptPoe2 script, int phase)
    {
        bool Changes(string? effect) => effect is not null && data.Skills.Any(s => s.Id == effect
            && s.Active.StartsWith("change_to_stance", StringComparison.Ordinal) && s.Active != "change_to_stance1");
        if (script.Phases.Any(p => Changes(p.EnterEffect) || p.Moves.Any(m => Changes(m.Effect)))) return AnyStance;
        var variety = clips.VarietyOf(data.Id);
        string? created = variety?.Stance, now = InstanceSessionPoe2.CreationStanceTold && variety?.StanceNumber is not null && !variety.Acts.ContainsKey("ChangeToStance1")
            && data.SkillId(InstanceSessionPoe2.IntroStanceEffect) is null && BossBasicActionsPoe2.ForIntro(data.Id, created) is null ? created : null;
        for (int k = 0; k <= phase && k < script.Phases.Count; k++)
            if (BossBasicActionsPoe2.ForPhase(data.Id, script.Phases[k], created) is { } action
                && action.StartsWith("ChangeToStance", StringComparison.Ordinal))
                now = action["ChangeToStance".Length..].Replace("Immediate", "") is var n && n == "1" ? null : "stance" + n;
        return now;
    }

    /// <summary>A boss's script without the moves the client cannot play, and what fell out (the move's phase, its effect,
    /// why).</summary>
    public static (BossScriptPoe2 Script, IReadOnlyList<(string Phase, string Effect, string Why)> Dropped) Of(
        Poe2AnimationClips clips, Poe2Bosses.Boss? data, BossScriptPoe2 script)
    {
        if (!Enabled || data is null) return (script, []);
        bool known = clips.HasVariety(data.Id);
        var dropped = new List<(string, string, string)>();
        var phases = new List<BossPhasePoe2>();
        for (int n = 0; n < script.Phases.Count; n++)
        {
            var phase = script.Phases[n];
            string? stance = StanceIn(clips, data, script, n);
            // (What the stance plays otherwise: a key it deletes, another clip without a contact.)
            string id = stance is null or AnyStance || !InstanceSessionPoe2.StanceClips ? data.Id : clips.InStance(data.Id, stance);
            var kept = new List<BossMovePoe2>();
            foreach (var move in phase.Moves)
            {
                // (A move without a known effect starts the boss's first skill.)
                var skill = data.Skills.FirstOrDefault(s => s.Id == move.Effect) ?? data.Skills.FirstOrDefault();
                string? told = move.InStance is { } own && InstanceSessionPoe2.StanceMessages ? own : null;
                if (skill is not null && (known ? Refusal(clips, told is null || !InstanceSessionPoe2.StanceClips ? id : clips.InStance(data.Id, told), skill, told ?? stance)
                    : NoContact(clips, id, skill.Active, skill.Effect, skill.Animation)) is { } why) dropped.Add((phase.Name, skill.Id, why));
                else kept.Add(move);
            }
            phases.Add(kept.Count == phase.Moves.Count ? phase : phase with { Moves = kept });
        }
        return dropped.Count == 0 ? (script, []) : (script with { Phases = phases }, dropped);
    }

    /// <summary>A regular monster (in the default stance, <see cref="StanceIn"/>) without the moves, the swing and the shot the client
    /// cannot play, and what fell out.</summary>
    public static (Poe2Monster Monster, IReadOnlyList<(string Effect, string Why)> Dropped) Of(Poe2AnimationClips clips, Poe2Monster m)
    {
        if (!Enabled || m.Variety is not { } v) return (m, []);
        // A manifested weapon is in the stance of the weapon it copies, which is not known here (InstanceSessionPoe2.ManifestWeapon.cs).
        string? stance = v.Id == Poe2SkillKinds.ManifestedWeapon ? AnyStance : null;
        var dropped = new List<(string, string)>();
        if (m.Kit is { } kit)
        {
            var kept = new List<MonsterMove>();
            foreach (var move in kit.Moves)
                if (move.Row > 0 && (NoContact(clips, v.Id, move.Active, move.Row, move.Animation) ?? Refusal(clips, v.Id, move.Row, move.Animation, stance)) is { } why) dropped.Add((move.Effect, why));
                else kept.Add(move);
            if (kept.Count < kit.Moves.Count)
                m = m with
                {
                    Kit = kit with
                    {
                        Moves = kept, KeepsDistance = kit.KeepsDistance && kept.Any(x => x.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar),
                        RangeCells = kept.Where(x => x.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar).Select(x => x.MaxCells).DefaultIfEmpty(0).Max(),
                    },
                };
        }
        if (m.Attack is not null && Refusal(clips, v.Id, v.AttackEffect, null, stance) is { } swing)
        {
            m = m with { NoSwing = true };
            if (dropped.All(d => d.Item2 != swing)) dropped.Add(($"the swing ({v.AttackEffect})", swing));
        }
        if (m.Ranged is not null && v.Ranged is { } shot && Refusal(clips, v.Id, shot.Effect, null, stance) is { } thrown)
        {
            m = m with { Ranged = null };
            dropped.Add(($"the shot ({shot.Effect})", thrown));
        }
        return (m, dropped);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Seen = new();

    /// <summary>Says once per variety what fell out.</summary>
    public static void Note(string varietyId, IEnumerable<string> dropped)
    {
        string all = string.Join("; ", dropped);
        if (all.Length > 0 && Seen.TryAdd(varietyId, 0)) Poe2AnimationClips.Log?.Invoke($"[poe2] not started, the client has no animation: {varietyId}: {all}");
    }
}
