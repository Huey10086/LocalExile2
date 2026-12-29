using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's attacks timed and walked up to as the client does them (PORTING-POE2.md, "Hit timing from animation
/// data", "The player", *The attack duration* and *The player's melee reach*):
/// <list type="bullet">
/// <item>the time is the duration the client asks the swing's animation for (<see cref="Poe2AttackTime"/>): the base of
/// the hand the client picks (0x141a4ef50) over the speed the skill record carries
/// (<see cref="InstanceGemsPoe2.AttackTimeStats"/>), the gem's added time in the base (<see cref="AttacksPoe2.AttackSeconds"/>);</item>
/// <item>the walk-up to a monster ends where the client's range test first holds (<see cref="Poe2ClientReach.InRange"/>,
/// 0x141dd8ed0 → 0x141dd92e0, with the player's body 0/4/3 and the monster's ObjectSize), its maximum the Melee
/// action's +0x228 (<see cref="Poe2ClientReach.PlayerMeleeMaximumDistance"/>) and its step +0x258. Before, the server
/// stopped at the weapon range / 10.87 + <see cref="ReachSlack"/> (about 3 cells for a punch) where the client stopped at
/// 10 (live 2026-11-29: 9 Punch walk-ins on size-3 Rotting Guards stopped at d² 58–100, none past (8 − 1 + 3)²).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The player's melee walk-up and reach follow the client's range test (on; env
    /// Game_POE2_PLAYER_CLIENT_REACH=0 goes back to the weapon range in world units plus <see cref="ReachSlack"/>).</summary>
    public bool PlayerClientReach { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLAYER_CLIENT_REACH") != "0";

    /// <summary>Whether a skill that is neither an attack nor a spell takes its own time (<c>Game_POE2_OWN_USE_TIME=0</c>: the weapon's).</summary>
    public static bool OwnUseTime { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OWN_USE_TIME") != "0";

    /// <summary>The time of a player attack and the duration its clip parts ask for by the hand they name.</summary>
    internal sealed record AttackClock(double Seconds, Func<Poe2AttackTime.HandTag, double> ByHand);

    // Whether the off hand can use the skill: it holds a weapon (a shield or a focus has no weapon values) that the gem's
    // weapon requirement takes (the server's AttacksPoe2.WeaponAllows, not the client's 0x141e94880, which is not ported);
    // a basic attack takes a weapon in the off hand (every off-hand weapon is a one-handed melee weapon).
    private bool OffHandUsable(uint skillId) =>
        OffHandWeapon is { Weapon: not null } off && (GemAttackOf(skillId) is not { } g || AttacksPoe2.WeaponAllows(g.Gem, off.Wieldable ?? 0));

    // Whether the main hand's item can use the skill: an empty hand never does (0x141a4ed30: 0x77, no item); a refused
    // gem attack was refused before it got here.
    private bool MainHandUsable => MainHand?.Weapon is not null;

    /// <summary>
    /// The player attack's time as the client asks for it: the main hand's base (<paramref name="weapon"/>'s, from the
    /// record) or the off hand's by <see cref="Poe2AttackTime.UsesMainHand"/> with the action's sequence (the
    /// player's next one by default), at the gem's and its supports' speed.
    /// </summary>
    internal AttackClock PlayerAttackClock(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, ushort? action = null)
    {
        ushort sequence = action ?? UpcomingSequence(PlayerId);
        // A spell that nothing here plays goes the attacks' way (its echo, the time until the next action): it takes its cast's.
        if (GemOf(skillId)?.Gem.Effect is { } effect && effect.Is("Spell") && !effect.Is("Attack") && BaseCastMs(effect, combat) > 0)
        {
            double cast = ActionSeconds(effect, combat, null);
            return new(cast, _ => cast);
        }
        // Nor is one that is neither an attack nor a spell timed by the hand (0x141d86980): Blood Rage.
        if (OwnUseTime && GemOf(skillId)?.Gem.Effect is { CastMs: > 0 } other && !other.Is("Spell") && !other.Is("Attack") && CastSeconds(skillId, combat) is > 0 and var own)
            return new(own, _ => own);
        combat ??= PlainAttackSpeed(skillId) is var plain && (plain != 0 || PlayerActionSpeed is not 1)
            ? new Poe2Gems.Combat(0, 0, []) { ActionTimeMultiplier = 100.0 / (100 + plain) / PlayerActionSpeed } : null;
        bool main = MainHandUsable, off = OffHandUsable(skillId);
        int offMs = OffHandWeapon?.Weapon?.AttackMs ?? 0;   // 0: the client's own 1.0 s ("missing attack duration")
        double change = action is null ? FormChangeMs(skillId) / 1000.0 : 0;
        // "skill_minimum_use_time_ms" (the leaps): never quicker than that (0x142759f25; the client's other way to the time, 0x141d85903, asks for it too).
        double least = GemOf(skillId) is { } gemOf ? gemOf.Gem.Effect.Stat(combat, 0, "skill_minimum_use_time_ms") / 1000.0 : 0;
        double Of(Poe2AttackTime.HandTag tag) => change + Math.Max(least, AttacksPoe2.AttackSeconds(
            Poe2AttackTime.UsesMainHand(tag, main, off, sequence) ? weapon.AttackMs : offMs, combat) / ChargedSpeed(skillId) * ReadiedTime(skillId) * AmbushTime(skillId));
        return new(Of(Poe2AttackTime.HandTag.None), Of);
    }

    // How long a crossbow skill loads, by the client's calculators: the crossbow's own reload time (main_hand_base_reload_time
    // 0x4bd3, its local attack and reload speed in it) over main_hand_reload_speed_+% (0x142711c53: the increases of attack and
    // reload speed together, times the "more" of attack speed, of the skill's active_skill_reload_speed_+%_final and of the
    // supports 0x142711e30), rounded to nearest (0x142711b30). A weapon without a reload time (the first crossbow): the load effect's CastTime in its place (ours).
    private double ReloadSeconds(uint skillId, Poe2Gems.Gem gem, Poe2Gems.Shot shot)
    {
        int own = MainHand?.Weapon?.ReloadMs is > 0 and var weapon ? weapon : Math.Max(1, shot.LoadMs);
        var m = LoadingModifiers(skillId);
        int increased = m.AttackSpeedIncrease + m.ReloadSpeedIncrease + PlayerStatBag().GetValueOrDefault("reload_speed_+%");
        int skill = gem.Effect.Sets is [var main, ..] ? main.Stats.GetValueOrDefault("active_skill_reload_speed_+%_final") : 0;
        double speed = Math.Max(1, Math.Round((100 + increased) * Math.Max(0, m.AttackSpeedMore) * Math.Max(0, m.ReloadSpeedMore) * Math.Max(0, 1 + skill / 100.0), MidpointRounding.AwayFromZero));
        return Math.Round(own * 100 / speed, MidpointRounding.AwayFromZero) / 1000;
    }

    // The player's increased attack speed on an attack without a gem in a slot: the default one and the weapon's own.
    private int PlainAttackSpeed(uint skillId) => skillId is Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.PunchId
        ? Math.Max(-99, Poe2PassiveStats.SkillStats(SkillPlayerStats(), skillId == Poe2StartingSkills.WeaponAttackId && WeaponAttackGem is { } own ? own.Effect.Types : ["Attack"])
            .Where(s => s.Stat == "attack_speed_+%").Sum(s => s.Value))
        : 0;

    // What a gem's record has of its projectiles (InstanceGemsPoe2.Skill), for the bow's own attack. The count is always there,
    // so a change of the tree replaces every key.
    private IReadOnlyList<(uint Key, int Value)> WeaponProjectileStats()
    {
        // By the bow worn, not by the records: they are being made for it here.
        if (WeaponAttackGem is not { } own || !own.Effect.Is("Bow") || MainHand?.Attack is null) return [];
        var modifiers = SupportsPoe2.Modifiers(own, [], SkillPlayerStats());
        var stats = Poe2SkillRecordStats.PlayerProjectileStats(SkillCooldownPoe2.SkillStats(own, Poe2StartingSkills.PlainLevel(own, _level).GemLevel),
            own.Effect.Sets is [var set, ..] ? set.Flags : null, own.Effect.Types, modifiers.AdditionalProjectiles,
            Poe2ProjectileCount.ExtraChance(SkillPlayerStats(), bow: true));
        return stats.Count == 0 ? [] : [.. stats, .. InstanceGemsPoe2.ProjectileSpeedStats(modifiers), .. InstanceGemsPoe2.RolledStats(modifiers)];
    }

    // The same in its record, from which the client takes the speed of its clip. Among the skill's own stats: the first
    // record's hand stats are every gem's too.
    private GrantedSkillPoe2 WithPlainSpeed(GrantedSkillPoe2 skill)
    {
        if (skill.Id == Poe2StartingSkills.DodgeRollId) return WithRollStats(skill);
        // The spell a weapon grants (a wand's): the player's cast speed, on the server in its bolt's time.
        if (skill is { Id: Poe2StartingSkills.WeaponGrantedSkillId, Spell: { } bolt } && skill.Stats?.FirstOrDefault(s => s.Key == InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat).Value is > 0 and var ms)
        {
            int cast = Math.Max(-99, Poe2PassiveStats.SkillStats(SkillPlayerStats(), ["Spell"]).Where(s => s.Stat == "base_cast_speed_+%").Sum(s => s.Value));
            List<(uint, int)> own = [.. (skill.SkillStats ?? []).Where(s => s.Key != InstanceGemsPoe2.CombinedCastSpeedStat), .. cast == 0 ? [] : new[] { (InstanceGemsPoe2.CombinedCastSpeedStat, cast) }];
            return skill with { Spell = bolt with { AttackMs = (int)Math.Round(ms * 100.0 / (100 + cast), MidpointRounding.AwayFromZero) }, SkillStats = own.Count > 0 ? own : null };
        }
        if (skill.Id is not (Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.PunchId)) return skill;
        skill = WithAccuracy(skill);
        // A melee attack's is its gem's own (two maces' Mace Strike is 30 % faster) with the player's, as the fight has it.
        var strike = DefaultStrike(skill.Id);
        int speed = strike is null ? PlainAttackSpeed(skill.Id) : AttacksPoe2.SpeedPercent(GemCombat(skill.Id));
        uint[] keys = OffHandWeapon?.Weapon is null ? [Poe2AttackTime.MainHandAttackSpeedStat] : [Poe2AttackTime.MainHandAttackSpeedStat, Poe2AttackTime.OffHandAttackSpeedStat];
        var others = (skill.SkillStats ?? []).Where(s => s.Key != Poe2AttackTime.MainHandAttackSpeedStat && s.Key != Poe2AttackTime.OffHandAttackSpeedStat);
        // The bow's own attack fires the player's additional projectiles at the player's speed (AttackProjectileCount).
        if (skill.Id == Poe2StartingSkills.WeaponAttackId && WeaponProjectileStats() is { Count: > 0 } projectiles)
            others = [.. others.Where(s => projectiles.All(p => p.Key != s.Key) && s.Key != InstanceSessionPoe2.ProjectileSpeedStat), .. projectiles];
        List<(uint, int)> stats = [.. others, .. speed == 0 ? [] : keys.Select(k => (k, speed))];
        return WithPlainReach(skill with { SkillStats = stats.Count > 0 ? stats : null });
    }

    // The player's melee range on an attack without a gem, from the weapon's own each time, and what the weapon's attack has of its
    // own (a spear's with nothing in the off hand: 4, Poe2StartingSkills.WithOwnReach).
    private GrantedSkillPoe2 WithPlainReach(GrantedSkillPoe2 skill)
    {
        int more = Poe2SkillFlags.Melee.Contains(MainHandClass) ? SkillPlayerStats()?.GetValueOrDefault(Poe2PassiveStats.MeleeRange) ?? 0 : 0;
        if (skill.Id == Poe2StartingSkills.WeaponAttackId && DefaultStrike(skill.Id)?.Effect.Sets is [var set, ..]) more += set.Stats.GetValueOrDefault("melee_range_+");
        more += UnarmedRange;
        if (skill.Stats is not { } hand || hand.FirstOrDefault(s => s.Key == Poe2StartingSkills.MainHandBaseMaximumAttackDistance).Value is not (> 0 and var own)
            || hand.FirstOrDefault(s => s.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Value == own + more) return skill;
        return skill with
        {
            Stats = [.. hand.Select(s => s.Key == Poe2StartingSkills.MainHandMaximumAttackDistance ? (s.Key, own + more)
                : s.Key == Poe2AttackTime.OffHandMaximumAttackDistanceStat && OffHandWeapon?.Weapon is { } off ? (s.Key, off.Range + more) : s)],
        };
    }

    /// <summary>1.0 stat keys main_hand_accuracy_rating and virtual_accuracy_rating_+%_final_at_max_distance_scaled.</summary>
    public const uint MainHandAccuracyStat = 0x11b;
    public static uint AccuracyFalloffStat => 0x3d4fu;

    /// <summary>Whether the attacks' records carry the player's accuracy: on unless <c>Game_POE2_RECORD_ACCURACY=0</c>. The
    /// client rolls each attack projectile's hit itself (0x142315ac0) with the accuracy of the skill's record
    /// (0x142314e40). Without one it is 0 and the chance 5 %: its arrows flew through the monsters they should have
    /// struck, without impact, beams, chains or pierce (live 2026-12-25: 10 of 10 rolls missed).</summary>
    public static bool AccuracyInRecord { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RECORD_ACCURACY") != "0";

    private static bool HasHandStats(GrantedSkillPoe2 skill) => skill.Stats?.Any(s => s.Key == Poe2StartingSkills.MainHandBaseWeaponAttackDurationMs) == true;

    // The hand's accuracy in the hand's own stats, so every gem's attack takes it with them (InstanceGemsPoe2.HandOf).
    internal GrantedSkillPoe2 WithAccuracy(GrantedSkillPoe2 skill)
    {
        if (!AccuracyInRecord) return skill;
        // The time of the cached stats, which stay as they are: a record's writing must not decide when they are renewed.
        double at = double.IsFinite(_combatStatsAt) ? _combatStatsAt : 0;
        var kept = BorrowStats();
        int accuracy, falloff;
        try
        {
            accuracy = (int)Math.Round(PlayerAccuracy(at) * GemModifiers(skill.Id).AccuracyMore, MidpointRounding.AwayFromZero);
            falloff = OffenceCalc ? PlayerOffenceLocked(null, at)["virtual_accuracy_rating_+%_final_at_max_distance_scaled"]
                : CharacterOtOffence["accuracy_rating_+%_final_at_max_distance_scaled"];
        }
        finally { ReturnStats(kept); }
        falloff = AccuracyFalloff(falloff);
        return skill with
        {
            Stats = [.. (skill.Stats ?? []).Where(s => s.Key != MainHandAccuracyStat && s.Key != AccuracyFalloffStat),
                .. accuracy > 0 ? new[] { (MainHandAccuracyStat, accuracy) } : [], .. falloff != 0 ? new[] { (AccuracyFalloffStat, falloff) } : []],
        };
    }

    /// <summary>The Melee action's maximum distance for the player (cells): the hands' maximum attack distance plus the
    /// gem's attack_maximum_action_distance_+ (<see cref="Poe2ClientReach.PlayerMeleeMaximumDistance"/>; the area
    /// modifier is 100: the records carry no total_skill_area_of_effect_radius_+%_including_final).</summary>
    private int PlayerMeleeMaximum(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat)
    {
        int hands = Poe2AttackTime.Hands(MainHandUsable, OffHandUsable(skillId));
        int hand = Poe2ClientReach.HandMaximumDistance(hands, weapon.Range, OffHandWeapon?.Weapon?.Range ?? 0);
        return Poe2ClientReach.PlayerMeleeMaximumDistance(hand, combat?.AddedReach ?? 0);
    }

    // ActionTypes HASH16 of the player's attacks whose class has a maximum distance of its own (vtable +0x278), read in the client.
    private const ushort SpikeSlamAction = 46076, NewSunderAction = 24541, HammerOfTheGodsAction = 37514, ViridisWrathAction = 4434, EngageBladeWallAction = 5312;

    // Those that step from the hands' and the gem's own distance on, whatever their maximum (+0x288 is 0x141d812f0): SpikeSlam, VolcanicSlam,
    // BearFuryOfTheMountain, ForgeHammer, TriggeredFissure, MoltenCrash. Every other class steps from its maximum less the step on.
    private static readonly HashSet<ushort> StepsFromItsHands = [SpikeSlamAction, 24298, 62371, 59864, 35509, 19224];

    // VolcanicSlam, BearFuryOfTheMountain, ForgeHammer and TriggeredFissure: 80 as well (0x141fe8000).
    private static readonly HashSet<ushort> EightyCells = [SpikeSlamAction, 24298, 62371, 59864, 35509];

    // Falling Thunder and Earthquake (0x141fcd6f0, 0x141d812f0): the hands' and the gem's own, as Melee's. Furious Slam: its area's radius and the
    // gem's own (0x141f23260). Rolling Slam's is the same code (0x141e95a10), but its main stat set has no radius: that the client asks that set is
    // inferred from the real one, which at a place 61 cells away came 59 cells in two seconds, walk and roll together.
    private const ushort RollingSlamAction = 48694, FallingThunderAction = 33905, EarthquakeAction = 20811, BearSlamAction = 13944, WorldCutterAction = 52366;

    private const ushort StampedeAction = 4925, ElementalSunderingAction = 46324;

    // The slams whose maximum is read, so that one at the ground is walked into range first (0x1421fec50). Stampede's is the common one, a
    // totem's aside (0x141e81c10); Elemental Sundering's was seen: aimed 55 cells away the client walked to 13.9 with a spear of 15.
    private static bool WalksToTheGround(ushort action) => EightyCells.Contains(action) || action is StampedeAction or ElementalSunderingAction
        || action is NewSunderAction or HammerOfTheGodsAction or ViridisWrathAction or EngageBladeWallAction or FallingThunderAction or EarthquakeAction or BearSlamAction
        or RollingSlamAction;

    // Seen in the real client on 2026-12-27: at a place 44 cells away it begins where he stands and carries him back at once, though its distance is
    // the hands' and 19 cells and its action the same as Bloodied Blade's, which walks there. Why is not read.
    // Whirling Slash is none of them: its range is the common one, a target's size more (0x141d4efa0), and at a place 47 cells away it walked 8 cells first
    // (twice on 2026-12-27, the action beginning 0.22 and 0.24 s after the server's; an earlier film had been read otherwise).
    private static readonly HashSet<string> StartsWhereHeStands = ["ChannelledSandScourPlayer"];

    // These start where he stands also at an enemy out of their reach: the real client began each at once with one 45 cells away (2026-12-27), where
    // the server walked up to it first. Seen, not read: the distances of Wing Blast and Cross Slash are the common ones (0x141d812f0, 0x141d553e0),
    // and the type AttackInPlaceIsDefault, which Wave of Frost and Sand Scour have, is not on the other three.
    private static readonly HashSet<string> NeverWalksUp = ["WingBlastPlayer", "WolfCrossSlashPlayer", "DisengagePlayer", "WaveOfFrostPlayer", PerfectStrike];

    // Perfect Strike's class answers the client's question below (+0x50) with a byte of its own (0x141647ce0: +0x6ea, which its constructor sets, 0x141eef370),
    // so it needs no flag of the data: at an enemy 30 cells away the real client struck after 1841 ms as beside him, the server after 2742 (lab 2026-12-27).

    // Nor does any skill that can be used while moving: the client's queue starts such an action without asking the range (0x141c10700, vtable +0x48, asks
    // +0x50, 0x14197b260). Seen with Storm Wave, Glacial Cascade and Wind Blast at an enemy 30 cells away: contact as soon as beside him, where the
    // server walked up first and struck 360 ms late (lab 2026-12-27).
    private static bool NeverWalks(Poe2Gems.Effect effect) => NeverWalksUp.Contains(effect.Id)
        || effect.Sets is [var main, ..] && main.Flags.Contains("can_perform_skill_while_moving") && !main.Flags.Contains("cannot_perform_skills_while_moving");

    // The strikes that dash: their class's maximum is the dash and the gem's own distance, the hands' has no part in it (0x141f20bf0 with
    // 0x141f20ae0, the same code in all of them; Siphoning Strike's 0x14200fd70, Rending Dash's 0x1416a1ad0 is not read). Rake's second
    // dash is cut to 20 cells (0x14201e0e0), which is not made here.
    private static readonly HashSet<ushort> DashStrikes = [23892, 19, 53606, 4324, 58084, 62637, 2894, 16054, 58748, 53369, 29273, 12780, 56874, 57840, 14021, 65492,
        64744, 45527, 7261, 30263];

    /// <summary>The maximum distance (cells) the client's range test takes for a melee attack, its class's vtable +0x280: its longest distance
    /// (+0x278) less its step, which the test adds again where the way is open (<see cref="Poe2ClientReach.GroundInRange"/>). The longest is 80
    /// for Earthshatter (0x1415e3940), 120 for Earthrend (0x1415ddf90), 64 for Hammer of the Gods (0x1416c7830), for Sunder and Landslide ten cells
    /// for each step of the wave and the gem's own (0x141eeb540; its area modifier is taken as 100). Any other's is the hands', the gem's own and
    /// the step (0x141d812f0; the strikes' 0x141d553e0 with the area modifier, taken as 100), so the hands' and the gem's own remain. For the plain
    /// attacks of the weapons, too, though their class in the client's registry (0x141cf51c0) adds no step: not settled which of its classes they are.
    /// </summary>
    private int ActionMaximum(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat)
    {
        int melee = PlayerMeleeMaximum(skillId, weapon, combat);
        if (GemAttackOf(skillId) is not { } g) return melee;
        ushort action = g.Gem.Effect.Action;
        int? own = action switch
        {
            EngageBladeWallAction => 120,
            HammerOfTheGodsAction or ViridisWrathAction => 64,
            NewSunderAction when g.Gem.Effect.Sets is [var set, ..] && set.Stats.GetValueOrDefault("sunder_wave_max_steps") is > 0 and var steps => 10 * steps + (combat?.AddedReach ?? 0),
            _ => EightyCells.Contains(action) ? 80 : null,
        };
        if (action == RollingSlamAction && combat is not null) return combat.AddedReach;
        if (action == BearSlamAction && combat?.Hits is [var slam, ..]) return slam.Radius + combat.AddedReach;
        // Worldcutter reaches 17 cells further with each of its three stages. That the client counts all of them before the first is inferred from
        // the real one, which began it at a place 61 cells away without a step (2026-12-27).
        if (action == WorldCutterAction && g.Gem.Effect.Sets is [var cut, ..])
            return melee + cut.Stats.GetValueOrDefault("world_cutter_melee_range_+_per_stage") * cut.Stats.GetValueOrDefault("sword_slam_maximum_number_of_stages");
        return own is int cells ? cells - PlayerMeleeStep(skillId, combat) : melee;
    }

    // The same for one that dashes: a dash of 0 is no dash (a dagger's strike that does not Ambush), which leaves the hands' reach.
    private int DashingMaximum(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, int dash) =>
        dash > 0 && GemAttackOf(skillId) is { } g && DashStrikes.Contains(g.Gem.Effect.Action) ? dash + (combat?.AddedReach ?? 0) : ActionMaximum(skillId, weapon, combat) + dash;

    // How near to the target the step of a melee attack's clip is not made (0x14233451e: +0x288 less the step), the target's size apart.
    // (+0x288 is the longest distance, +0x278; the strikes that dash and StepsFromItsHands have there the hands' one.)
    private int StepsBeyond(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat) =>
        GemAttackOf(skillId) is { } g && StepsFromItsHands.Contains(g.Gem.Effect.Action) ? PlayerMeleeMaximum(skillId, weapon, combat) : ActionMaximum(skillId, weapon, combat);

    // Whether the client begins the strike of a standing player with its stepping animation (its slot +0xd0, 0x141c20aa0 on 27643583): the
    // distance less the target's size is more than the maximum less the step (+0x280, 0x1415e9610).
    private bool StepsWhileStanding(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, double distance, int? monster) =>
        !weapon.Projectile && PlayerMeleeStep(skillId, combat) is > 0 and var step
        && distance - (monster is int i ? MonsterBody(i).TargetingSize : 0) > ActionMaximum(skillId, weapon, combat) - step;

    // The gem's melee_conditional_step_distance (its main stat set's constant, else the level's), 0 without. The hands' own attacks' is what
    // their record tells the client.
    private int PlayerMeleeStep(uint skillId, Poe2Gems.Combat? combat)
    {
        const string stat = "melee_conditional_step_distance";
        if (GemAttackOf(skillId) is not { } g) return 0;
        int raw = skillId is Poe2StartingSkills.WeaponAttackId or Poe2StartingSkills.PunchId
            ? _player.Skills?.FirstOrDefault(s => s.Id == skillId)?.SkillStats?.FirstOrDefault(s => s.Key == Poe2StartingSkills.StepStat).Value ?? 0
            : combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault(stat) is > 0 and var c ? c
            : g.Gem.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault(stat) : 0;
        return Poe2ClientReach.MeleeStepDistance(raw, AttacksPoe2.SpeedPercent(combat));
    }

    /// <summary>
    /// The farthest (cells, centre to centre) the player swings at the i-th monster from without walking: the client's
    /// range test (<see cref="Poe2ClientReach.Reach"/>) with the player's body against the monster's, the Melee maximum
    /// and the step. Without <see cref="PlayerClientReach"/>, the weapon range in world units plus
    /// <see cref="ReachSlack"/>, as before.
    /// </summary>
    private double PlayerMeleeReach(uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, int monster)
    {
        if (!PlayerClientReach) return (weapon.Range + Math.Max(0, combat?.AddedReach ?? 0)) / UnitsPerCell + ReachSlack;
        return Poe2ClientReach.Reach(ActionMaximum(skillId, weapon, combat), Poe2ClientReach.Player, MonsterBody(monster),
            PlayerMeleeStep(skillId, combat));
    }

    // The walk-up to the i-th monster (PORTING-POE2.md, "The walk to a clicked object"): the client's own path until its
    // range test holds against the monster where it is by then on its present walk; an order it gets later is not
    // foreseen. Reaches: false when the way ends out of range (the client then never swings).
    private (GroundWay Way, bool Reaches) WalkUp((int X, int Y) from, int monster, uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, double now, int dash = 0)
    {
        int maximum = DashingMaximum(skillId, weapon, combat, dash), step = PlayerMeleeStep(skillId, combat);
        var body = MonsterBody(monster);
        double reach = PlayerClientReach ? Poe2ClientReach.Reach(maximum, Poe2ClientReach.Player, body, step) : PlayerMeleeReach(skillId, weapon, combat, monster) + dash;
        var way = WayInto(from, t => MonsterCellAhead(monster, now, t), (cell, target) => PlayerClientReach
            ? Poe2ClientReach.InRange(cell, target, 0, maximum, Poe2ClientReach.Player, body, lineBlockedAt: LineBlockedAt, step: step, wayBlockedAt: WayBlockedAt)
            : Distance(cell, target) <= reach, now);
        return (way, Distance(way.Stop, MonsterCellAhead(monster, now, way.Arrive)) <= reach);
    }

    // When the next way that ends out of reach may start (HeldHasNoWay).
    private double _noWayUntil;

    // Whether a held melee attack waits, its way ending out of reach of what it aims at (a wall, a body in a passage). The
    // client drops such an action at the way's end and plays nothing (GroundWay.Reaches), so it is over with the walk: sent
    // again each time, it went out every frame, each time for the skill's mana (lab 2026-12-26: 129 in 4 s, the staff attack
    // held at the ground behind a wall). Without a cell to walk nothing starts. Ours: one that only walks starts once per
    // attack time, for along a wall each cell of his own walk opens another one. A way into reach starts at once.
    private bool HeldHasNoWay(HeldUse held, AttackPoe2 weapon, double now)
    {
        if (weapon.Projectile || AttacksWhereItStands) return false;     // with WASD and a gamepad nothing walks into reach
        var from = Walk.Cell(now);
        int? monster = held.Target is uint id ? MonsterIndex(id) : null;
        int dash = 0;
        var combat = GemCombat(held.SkillId);
        if (GemAttackOf(held.SkillId) is { } g)
        {
            // Those that walk into reach first (BeginSkillAttack): a strike and a slam. A channel starts where he stands; Flicker
            // Strike looks for its own target.
            var shape = AttacksPoe2.ShapeOf(g.Gem, g.Combat);
            if (TimedSkills.Contains(g.Gem.Effect.Id) || g.Gem.Effect.Id == "FlickerStrikePlayer" || NeverWalks(g.Gem.Effect)) return false;
            if (shape != AttackShapePoe2.Strike &&
                !((shape == AttackShapePoe2.Slam || g.Gem.Effect.Id == StampedeEffect) && (monster is not null || PlayerClientReach && WalksToTheGround(g.Gem.Effect.Action)) && !AttacksPoe2.AroundThePlayer.Contains(g.Gem.Effect.Id))) return false;
            if (monster is null && StartsWhereHeStands.Contains(g.Gem.Effect.Id)) return false;
            if (shape == AttackShapePoe2.Strike) dash = StrikeDash(g.Gem, held.SkillId);
            combat = g.Combat;
        }
        else if (combat is not null && monster is null) return false;   // a gem's area round the player
        bool reaches, walks;
        if (monster is int enemy)
        {
            (var way, reaches) = WalkUp(from, enemy, held.SkillId, weapon, combat, now, dash);
            walks = way.Walks;
        }
        else
        {
            // An object of the player's own is struck as the ground it stands on; a dead target leaves the ground where it fell.
            (int X, int Y) aimed = (from.X + held.Aim.X, from.Y + held.Aim.Y);
            var at = held.Target is not uint thing ? aimed : StandingCell(thing) ?? (MonsterSlot(thing) is int slot ? MonsterCell(slot, now) : aimed);
            var way = GroundApproach(from, at, held.SkillId, weapon, combat, now);
            (reaches, walks) = (way.Reaches, way.Walks);
        }
        if (reaches) return false;
        if (!walks || now < _noWayUntil) return true;
        _noWayUntil = now + PlayerAttackClock(held.SkillId, weapon, combat).Seconds;
        return false;
    }

    // The range test of a melee attack on a breakable of the given size.
    private Func<(int X, int Y), bool> MeleeRangeOn(uint skillId, AttackPoe2 weapon, (int X, int Y) target, int objectSize)
    {
        if (!PlayerClientReach) return cell => Distance(cell, target) <= weapon.Range / UnitsPerCell + ReachSlack + objectSize;
        var combat = GemCombat(skillId);
        int maximum = ActionMaximum(skillId, weapon, combat), step = PlayerMeleeStep(skillId, combat);
        var body = Poe2ClientReach.Body.Monster(objectSize);
        return cell => Poe2ClientReach.InRange(cell, target, 0, maximum, Poe2ClientReach.Player, body, lineBlockedAt: LineBlockedAt, step: step, wayBlockedAt: WayBlockedAt);
    }

    // The walk-up to a cell attacked at the ground, by the range test an attack at a monster has: a strike that dashes starts from its dash's
    // range, though it then dashes to nobody, and each from its step's distance further out. Without the client's reach, the weapon range in
    // world units and a slack. more: what this use alone adds (Falling Thunder's with Power Charges).
    private GroundWay GroundApproach((int X, int Y) from, (int X, int Y) target, uint skillId, AttackPoe2 weapon, Poe2Gems.Combat? combat, double now, int more = 0)
    {
        int dash = GemAttackOf(skillId) is { } g && AttacksPoe2.ShapeOf(g.Gem, g.Combat) == AttackShapePoe2.Strike ? StrikeDash(g.Gem, skillId) : 0;
        int maximum = DashingMaximum(skillId, weapon, combat, dash) + more, step = PlayerMeleeStep(skillId, combat);
        double reach = (weapon.Range + Math.Max(0, combat?.AddedReach ?? 0)) / UnitsPerCell + ReachSlack;
        return WayInto(from, target, cell => PlayerClientReach
            ? Poe2ClientReach.GroundInRange(cell, target, maximum, LineBlockedAt, !WalkableCell(target.X, target.Y), step: step, wayBlockedAt: WayBlockedAt) : Distance(cell, target) <= reach, now);
    }
}
