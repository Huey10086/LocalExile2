using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Act 1 bosses on the boss framework (PORTING-POE2.md, wave 76): the thirteen WorldAreas G1_* bosses and the
/// King in the Mists, with their phase forms and adds. The moves name each variety's own GrantedEffects (build
/// 26744644); cooldowns are the effects' GrantedEffectsPerLevel ones, damage the level's BaseMultiplier (the
/// framework's default) unless a move says otherwise. The phase thresholds, radii and telegraph times are not in the
/// client (the .ais files are not in the bundles): they come from the public guides (maxroll's Act 1 boss guide,
/// poe2wiki, poe2db) and are marked "ours" where no source gives a number.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    static partial void RegisterAct1Bosses(BossRegistryPoe2 registry)
    {
        foreach (var (keys, script) in Act1BossScripts.All) registry.Add(keys, script);
    }
}

/// <summary>The Act 1 boss scripts, by MonsterVarieties Id (the campaign row and its CampaignSTANDALONE copy).</summary>
public static partial class Act1BossScripts
{
    // ---- The Bloated Miller (G1_1, level 1): melee combos, the saw slam's line, three charges, Drowned risen. ----
    public const string Miller = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss";
    /// <summary>The Drowned the Miller raises (SSMMillerZombieHoardSpawn's alternate_minion 1046, a register of these).</summary>
    public const string MillerDrowned = "Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedUnarmedHighAggroRangeMiller";

    /// <summary>As recorded on the official server (BossesAct1.Miller.cs), or the script from the guides.</summary>
    public static BossScriptPoe2 MillerScript => MillerRecordedPoe2.Enabled ? MillerRecorded : MillerByGuides;

    internal static BossScriptPoe2 MillerByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 45, Seconds = 1.5 },
        // No arena: in the real game he chased a player across the bridge without his fight starting again (seen 2026-12-28).
        // GTSwollenMillerZombieSummon raises ten a use (GeometryTrigger 492: ten waves of one point).
        // Two calls of ten (recorded: ten each, four of four); with ten the first took all in open ground and the second never came. Of the other kinds as many as
        // a recorded first and second call can take together; the unarmed ones stand in for a kind the data has not.
        Adds = [(MillerDrowned, 20), .. MillerDrownedReserve],
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("SwollenMillerMeleeCombo2", weight: 4),
                    BossMovePoe2.Melee("SwollenMillerMeleeSlap", weight: 2),
                    BossMovePoe2.Melee("SwollenMillerMeleeBackhand", weight: 2),
                    MillerTrample(weight: 2),
                    // The saw slam: a long straight shockwave (melee_range_+ 45).
                    BossMovePoe2.Line("SwollenMillerSlam", lengthCells: 45, widthCells: 6, delaySeconds: 1.1, weight: 2, cooldown: 9),
                    .. MillerCharges,
                    MillerRaisesDrowned,
                ],
            },
            // The Enraged table charge (TCSwollenMillerChargeEnraged, cd 8 against 10): no source gives the threshold; ours 50 %.
            new BossPhasePoe2("enraged", EnterBelow: 0.5)
            {
                EnterBasicAction = "ChangeToStance2",
                Moves =
                [
                    BossMovePoe2.Melee("SwollenMillerMeleeCombo2", weight: 4),
                    BossMovePoe2.Melee("SwollenMillerMeleeSlap", weight: 2),
                    MillerTrample(weight: 2),
                    BossMovePoe2.Line("SwollenMillerSlam", lengthCells: 45, widthCells: 6, delaySeconds: 1.1, weight: 2, cooldown: 9),
                    BossMovePoe2.Line("TCSwollenMillerChargeEnraged", lengthCells: 50, widthCells: 7, delaySeconds: 1.0, weight: 2, cooldown: 8).Tune(min: 15) with { ChargeLine = true },
                    MillerRaisesDrowned,
                ],
            },
        ],
        KillFlags = ["MillerDefeated"],
    };

    /// <summary>
    /// The Drowned rising (GTSwollenMillerZombieSummon, GeometryTrigger 492 → SSMMillerZombieHoardSpawn, alternate_minion
    /// 1046, number_of_monsters_to_summon 1, its radius −99 %): ten waves over 2 s from get_angry_01's contact (928 ms),
    /// one Drowned each at a random turn (direction 7) round him, 25 to 70 cells out (inner 25 + the random walk × 45),
    /// the evenly growing angle (type 2) going round once; a point off the walk map is drawn again (the retrying
    /// placement, +0xda). Without the row: three round the player.
    /// </summary>
    // His ShieldCharges. As measured on a live client (Agents/docs/poe2-act1-bosses.md, "Live client"), without the skills'
    // own stats: a line's hit at 0.8 s, refused by a wall or a heavy stun; he stays where he is on the server. With
    // Game_POE2_SHIELD_CHARGE=1 the three body moves (the run from the action's start to the player's cell + 0 / 25 / 50
    // cells at MovementSpeed × 1.69): their skills deal no damage (base_deal_no_damage); "Charges a short distance before
    // swiping" (web:poe2wiki.net/wiki/The_Bloated_Miller): a melee follows. The ranges they are picked at are ours.
    static BossMovePoe2[] MillerCharges => BossBodyMovesPoe2.ShieldChargeStarts
        ? [MillerCharge("SwollenMillerChargeNear", min: 12), MillerCharge("SwollenMillerChargeMediumNear", min: 18), MillerCharge("SwollenMillerChargeFar", min: 25)]
        : [
            BossMovePoe2.Line("SwollenMillerChargeNear", lengthCells: 30, widthCells: 6, delaySeconds: 0.8, weight: 1, cooldown: 8).Tune(min: 12) with { ChargeLine = true },
            BossMovePoe2.Line("SwollenMillerChargeFar", lengthCells: 55, widthCells: 6, delaySeconds: 0.8, weight: 1, cooldown: 8).Tune(min: 25) with { ChargeLine = true },
        ];

    static BossMovePoe2 MillerCharge(string effect, double min) =>
        BossMovePoe2.Line(effect, lengthCells: 80, widthCells: 6, delaySeconds: 0, weight: 1, cooldown: 8).Tune(min: min).Body()
        with { FollowUp = BossMovePoe2.AnyMelee };

    static BossMovePoe2 MillerRaisesDrowned => BossMovePoe2.Summon("GTSwollenMillerZombieSummon", MillerDrowned, count: 3, cooldown: 12).Triggered();

    // ---- Beira of the Rotten Pack (G1_2, level 2): frost shards, spike fields; phase 2 at 80 % (maxroll). ----
    public const string Beira = "Metadata/Monsters/Hags/UrchinHagBoss";
    public const string BeiraWolf = "Metadata/Monsters/Wolves/RottenWolfHagSummonedDead";
    /// <summary>Her frost waves' daemon: GTCarrionCroneFrostWaves (GeometryTrigger 518) → MDCarrionCroneWave (move_daemon,
    /// SkillID 1038) → MoveDaemon row 38 → MonsterVarieties 94 (InvisibleFireMoveDaemonCarrionCroneWave.ot,
    /// MovementSpeed 12).</summary>
    public const string BeiraFrostWave = "Metadata/Monsters/InvisibleFire/MDCarrionCroneWave";

    // Her moves are the skills with an Animation (the clip the client plays): HagBossIceSpear (6967) has none, it is the
    // part HagBossIceSpearBarrage (6969, empty_action_spell, Animation SpellProjectileCold → ice_spear_combo_01 with its
    // on_IceSpearCombo.ao effect, Carrion_Crone.act) releases at each of its clip's five contacts; sent as a move, 6967
    // played no clip at all (live 2026-12-01: "she only lifted her arm"). The ice shards time from charged_cleave_01's
    // first contact (Puncture, 1210 ms), the expanding cone from ice_nova_01's (641 ms). She is created in stance2
    // (MonsterVarieties Stance; its ACT block is her pre-emerge Idle) and starts the fight with ChangeToStance1 (the
    // framework's intro, BossBase.ot introsequence): stance2 is no phase form, so phase 2 plays no stance change.
    /// <summary>As recorded on the official server (BossesAct1.Beira.cs), or the script from the guides.</summary>
    public static BossScriptPoe2 BeiraScript => BeiraRecordedPoe2.Enabled ? BeiraRecorded : BeiraByGuides;

    // "Be still!" (the .ot plays it on EGCarrionCroneCorpseDetonate: HagBossDetonateDead, 2 s fuse): large
    // circles that explode after the delay, dodged side to side. Where: "Small icicles will spawn from the
    // ground around her" (web:poe2wiki.net/wiki/Beira_of_the_Rotten_Pack, its "Creeping Frost"; before:
    // round the player, ours). Their creeping forward in a line afterwards is not built.
    static BossMovePoe2 BeiraCorpses => BossMovePoe2.Custom("EGCarrionCroneCorpseDetonate", (b, cast) => ScatterCircles(b, cast, b.Cell(cast.Start), count: 3,
        spreadCells: 14, radiusCells: 9, delaySeconds: 2.0, onTarget: false, damage: SpellDamage(b, 12.5)), weight: 1, cooldown: 10, maxCells: 40);

    internal static BossScriptPoe2 BeiraByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 1 },
        Arena = new BossArenaPoe2 { RadiusCells = 70, ResetAfterSeconds = 8 },
        // The wolves (six: five a use, GeometryTrigger 510's waves, and one more) and the frost waves' daemons (eight a use:
        // GeometryTrigger 518's waves, one per contact of ice_nova_01).
        Adds = [(BeiraWolf, 6), (BeiraFrostWave, 8)],
        // HagBoss.ot: on_state_intro_2 plays her aggro line (CarrionCroneAggroRandom); 1 is the lullaby before it.
        OnAggro = (b, now) => b.SetState("intro", 2),
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("MeleeAtAnimationSpeedUnique", weight: 2),
                    BeiraIceSpears(weight: 4),
                    BeiraIcicleCleave,
                    // "Rotten!": runes scattered round the player, spikes impale them; stand where they are fewest.
                    BeiraRunes("GTCarrionCroneIceSpikeFieldEnemyTargeted", around: BossAim.Target, count: 9, spreadCells: 16, cooldown: 10, weight: 2),
                ],
            },
            new BossPhasePoe2("two", EnterBelow: 0.8)
            {
                States = [("raising_wolves", 1)],
                Moves =
                [
                    BossMovePoe2.Melee("MeleeAtAnimationSpeedUnique", weight: 2),
                    BeiraIceSpears(weight: 3),
                    BeiraIcicleCleave,
                    BeiraRunes("GTCarrionCroneIceSpikeFieldEnemyTargeted", around: BossAim.Target, count: 9, spreadCells: 16, cooldown: 10, weight: 2),
                    // "Rotten!" over the whole arena (Rotting Chill): many small runes round her, with gaps.
                    BeiraRunes("GTCarrionCroneIceSpikeField", around: BossAim.Self, count: 18, spreadCells: 32, cooldown: 15, weight: 1),
                    // "Swell!" (Creeping Frost Nova): her frost waves' daemons (BeiraFrostWaves); without the data, a ring
                    // crawling outward after about 1 s of charge (a guide's numbers).
                    BossMovePoe2.Custom("GTCarrionCroneFrostWaves", BeiraFrostWaves, weight: 1, cooldown: 11, maxCells: 30),
                    BossMovePoe2.Cone("HagExpandingConeTest", rangeCells: 35, halfAngle: 30, delaySeconds: 0, weight: 1, cooldown: 8).Spell(2.5),
                    // "Feed!" (My Pets Hunger): GTCarrionCroneWolfSummon is GeometryTrigger 510 (SkillID 1166), whose
                    // GrantedEffect is SSMCarrionCroneRaiseWolves (alternate_minion 1051, number_of_monsters_to_summon 1): one
                    // wolf at each of raise_freeze_01's five contacts (400–800 ms, fired live 2026-12-01; the row's mode 3),
                    // at the row's points round her, each rising from the ground and revived by her revive wave (RaiseWolf,
                    // BeiraReviveWave). The burst deals no damage.
                    BeiraWolfSummon,
                    BeiraCorpses,
                ],
            },
        ],
    };

    /// <summary>
    /// Beira's Icicle Cleave: "Sweeps horizontally and sends many cold projectiles in a fan pattern"
    /// (web:poe2wiki.net/wiki/Beira_of_the_Rotten_Pack, fetched 2026-12-05). The fan is HagBossIceShard's volley (13
    /// shards over charged_cleave_01's contacts, 1210–1318 ms); the sweep is GAHagBossIcicleCleave, the one skill of hers
    /// whose shape is a sweep (GeometryAttack row 1522: an arc of 194° and radius 15, swept, BaseMultiplier −5000, half its
    /// damage turned cold), which no clip of hers names: the server starts it on the client (S→C 0x1f9) at the cleave's
    /// first contact and hits in its row's shape. Before 2026-12-05 the skill was not used.
    /// </summary>
    static BossMovePoe2 BeiraIcicleCleave
    {
        get
        {
            var shards = BossMovePoe2.Cone("HagBossIceShard", rangeCells: 40, halfAngle: 90, delaySeconds: 0, weight: 2, cooldown: 6.5).Spell(2.5);
            var volley = shards.Use!;
            return shards with
            {
                Use = (b, cast) =>
                {
                    var sent = volley(b, cast).ToList();
                    var sweep = b.SkillData("GAHagBossIcicleCleave");
                    if (!BossWebMovesPoe2.Enabled || sweep is null || cast.HitTimes is not [var contact, ..]) return sent;
                    double more = 1 + sweep.Multiplier / 10_000.0;
                    var hit = b.Hit;
                    var damage = (Math.Max(1, (int)Math.Round(hit.Min * more)), Math.Max(1, (int)Math.Round(hit.Max * more)));
                    b.Schedule(contact, t =>
                    {
                        if (!b.MonsterAlive(b.Index)) return [];
                        var target = b.PlayerCell(t);
                        b.HitGeometry(sweep, b.Cell(t), target, damage, t);
                        return [b.TriggeredPart("GAHagBossIcicleCleave", target)];
                    });
                    return sent;
                },
            };
        }
    }

    /// <summary>
    /// Beira's ice spears: the barrage's action (HagBossIceSpearBarrage, empty_action_spell, its stat set 6747 empty:
    /// nothing in the data fires a spear), and at each contact of ice_spear_combo_01 (502, 950, 1400, 1704, 2171 ms,
    /// re-facing her target at its "face" events between them) one HagBossIceSpear (6967: monster_projectile_spell, no
    /// Animation, flags projectile_uses_contact_position / _direction, so it is made to fire inside another skill's clip;
    /// on_IceSpearCombo.ao's muzzle flashes, fx/projectile_hit.pet, are at the same five times) started by the server
    /// as a triggered action of her own (S→C 0x1f9, <see cref="TriggeredShots"/>) at the player, and its server shot
    /// (HagBossIceSpear's hit: BaseEffectiveness 4.25) flying at her projectile's speed (CarrionCroneIceSpear, speed 0:
    /// the variety's own), named after that action.
    /// </summary>
    static BossMovePoe2 BeiraIceSpears(int weight) =>
        BossMovePoe2.Projectile("HagBossIceSpearBarrage", speedCells: 0, weight: weight).PerContact().TriggeredShots("HagBossIceSpear", 4.25);

    /// <summary>Whether a boss move whose clip releases a skill of its own at each contact (Beira's ice spears) starts that
    /// skill on the client as a triggered action (S→C 0x1f9) and names it on the shot's hit (env
    /// <c>Game_POE2_BOSS_TRIGGERED_SHOTS=0</c> turns it off: the shots stay the server's alone, as before).</summary>
    public static bool TriggeredShotActions { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_TRIGGERED_SHOTS") != "0";

    /// <summary>
    /// A move whose hits are a projectile skill <paramref name="part"/> the boss fires at each of its hit times (the
    /// clip's contacts with <see cref="PerContact"/>): at each, the part as a triggered action of the boss (S→C 0x1f9,
    /// flags <see cref="InstanceSessionPoe2.TriggeredPartFlags"/>: bit 0x10 makes the Actor handler 0x14215b000 skip its
    /// "can start" check, so the barrage's own action stays current; the start 0x141e5d780 then runs it at once, Actor
    /// +0x350 → action +0x3c8 0x141981970 → its event handler +0x200, and ends it) aimed at the player as its target
    /// object (flag 0x20), with a sequence of its own, and the server's shot at the player's cell, whose hit names that
    /// action's first detached clone (the 0x1f9 action is itself detached with index 1 at 0x14215b733; its projectiles'
    /// clone takes the counter's 2, <see cref="InstanceSkillsPoe2.FirstDetachedClone"/>). The spell damage is
    /// <paramref name="baseEffectiveness"/>'s (<see cref="SpellDamage(int, double, double, double, double, double?)"/>).
    /// With <see cref="TriggeredShotActions"/> off or the part not among the boss's skills: the server's shots alone.
    /// </summary>
    static BossMovePoe2 TriggeredShots(this BossMovePoe2 m, string part, double baseEffectiveness) => m with
    {
        Shape = BossShape.Nothing,
        Use = (b, cast) =>
        {
            var damage = SpellDamage(b, baseEffectiveness);
            if (!TriggeredShotActions || b.SkillData(part) is null) return SpellHits(b, cast, m, damage);
            foreach (double at in cast.HitTimes)
                b.Schedule(at, t =>
                {
                    if (!b.MonsterAlive(b.Index)) return [];
                    var target = b.PlayerCell(t);
                    var (message, sequence) = b.TriggeredAction(part, target, atPlayer: true);
                    b.Shoot(part, target, m.SpeedCells, m.WidthCells, m.RadiusCells, damage, t, sequence);
                    return [message];
                });
            return [];
        },
    };

    /// <summary>
    /// "Feed!": GTCarrionCroneWolfSummon with its GeometryTrigger row (510: five waves, mode 3, one per contact of
    /// raise_freeze_01; polar, from her, 30 to 80 cells out by the wave's share at random turns, retrying unreachable
    /// points) and its part SSMCarrionCroneRaiseWolves (one RottenWolfHagSummonedDead per point), each wolf rising
    /// (<see cref="RaiseWolf"/>); without the row, one wolf round the player at each contact. And her revive wave
    /// (<see cref="BeiraReviveWave"/>).
    /// </summary>
    internal static BossMovePoe2 BeiraWolfSummon => BossMovePoe2.Summon("GTCarrionCroneWolfSummon", BeiraWolf, count: 5, cooldown: 25).PerContact() with
    {
        Shape = BossShape.Nothing,
        OnSummoned = RaiseWolf,
        Use = (b, cast) =>
        {
            var sent = new List<byte[]>();
            if (TriggeredParts(b, cast, "GTCarrionCroneWolfSummon", 0, null, BeiraWolf, RaiseWolf) is { } parts) sent.AddRange(parts);
            else
                foreach (double at in cast.HitTimes.Take(5))
                    b.Schedule(at, t => b.MonsterAlive(b.Index) ? b.Summon(BeiraWolf, 1, cast.At, 8, t, (k, wt) => RaiseWolf(b, cast, k, wt)) : []);
            sent.AddRange(BeiraReviveWave(b, cast));
            return sent;
        },
    };

    /// <summary>The ExecuteGEAL skill her revive wave is: EGCarrionCroneRevive (5839, SkillID 1108 → ExecuteGEAL row 230,
    /// Id "1108": MiscAnimated 8331 CarrionCroneReviveWave, magic_wave.ao; MetadataIDs RottenWolfHagSummonedDead,
    /// ScriptCommand <c>triggerer.DoAction(ChangeToStance2);</c>, the wolves' revive).</summary>
    public const string BeiraReviveEffect = "EGCarrionCroneRevive";

    /// <summary>
    /// Her revive wave: at raise_freeze_01's <c>revive_wave</c> event (3634 ms) the client runs EGCarrionCroneRevive as a
    /// triggered action of hers (S→C 0x1f9 at her cell; its ExecuteGEAL row from the record's
    /// skill_behaviour_variation, <see cref="World.Poe2SkillRecordStats"/>), which plays the wave's art; the wolves'
    /// ChangeToStance2 that its ScriptCommand gives goes out from <see cref="RaiseWolf"/> at the same time. Which event
    /// starts it is read from the names (the event revive_wave, the GEAL's MiscAnimated CarrionCroneReviveWave and its
    /// command on the wolves): the AI file that ties them is server-side. Nothing without the event or the skill, or with
    /// <see cref="TriggeredPartActions"/> off.
    /// </summary>
    internal static IEnumerable<byte[]> BeiraReviveWave(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        string effect = cast.Move.Effect ?? cast.Move.Name;
        if (!TriggeredPartActions || b.SkillData(BeiraReviveEffect) is null || b.SkillEventSeconds(effect, "revive_wave") is not [var wave, ..])
            return [];
        b.Schedule(cast.Start + wave, t => b.MonsterAlive(b.Index) ? [b.TriggeredAction(BeiraReviveEffect, b.Cell(t), atPlayer: false).Message] : []);
        return [];
    }

    /// <summary>Whether a GeometryTrigger move whose part is a move_daemon skill creates and moves its daemons (env
    /// <c>Game_POE2_BOSS_DAEMONS=0</c> turns it off: the move falls back to the script's shape).</summary>
    public static bool Daemons { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_DAEMONS") != "0";

    /// <summary>"Swell!": the daemons (<see cref="TriggeredDaemons"/>), else the guide's crawling ring.</summary>
    static IEnumerable<byte[]> BeiraFrostWaves(BossContextPoe2 b, BossMoveCastPoe2 cast) =>
        TriggeredDaemons(b, cast, "GTCarrionCroneFrostWaves", bandCells: 3, everySeconds: 0.35, SpellDamage(b, 1.0))
        ?? CreepingNova(b, cast, chargeSeconds: 1.0, fromCells: 3, toCells: 30, cellsPerSecond: 9, bandCells: 3, everySeconds: 0.35,
            damage: SpellDamage(b, 1.0));

    /// <summary>
    /// A GeometryTrigger move whose part is a move_daemon skill (Beira's GTCarrionCroneFrostWaves: row 518, eight waves,
    /// mode 3, one per contact of ice_nova_01 at 641 … 1051 ms; polar, from her, 10 to 11 cells out at random turns): at
    /// each trigger point the server wakes one of the part's daemons (its MoveDaemon row's monster, <see
    /// cref="MoveDaemonData"/>: MDCarrionCroneWave, whose .ot attaches frostWave.ao on construction), held from any AI.
    /// At the clip's <c>move_daemons</c> event (2417 ms) each gets its shared state <c>move_daemon</c> 1 (the .ot's
    /// <c>on_state_move_daemon_1</c> loops the wave's art) and walks straight away from her (from the origin, her cell,
    /// through its point: a nova's wave) at its variety's speed (MovementSpeed 12 cells/s; the client walks it at its
    /// own); when her clip ends (ice_nova_01, 3733 ms) they are removed and kept back. Every <paramref name="everySeconds"/>
    /// while they move, a player within <paramref name="bandCells"/> of one takes <paramref name="damage"/> (the part's
    /// hit, GSCarrionCroneWaveDamageShape: its GeometryAttack row 10712 is not decoded, so the band and the rate are a
    /// guide's). Not derivable from the client: the clip's <c>speed_up</c> (2484 ms) and <c>speed_down</c> (3092 ms)
    /// change the daemons' speed by factors the server's daemon logic holds (MoveDaemon row 38's columns 1, 43, 100 are
    /// not read by the client), and how far a daemon goes after the clip: here they stop with it. Null without the rows
    /// or the events, without a daemon kept back (data/poe2/monster-varieties.json lacks the variety until
    /// monster_varieties.py runs on a bosses.json with "daemon"), or with <see cref="Daemons"/> off.
    /// </summary>
    public static IEnumerable<byte[]>? TriggeredDaemons(BossContextPoe2 b, BossMoveCastPoe2 cast, string effect, double bandCells,
        double everySeconds, (int Min, int Max) damage)
    {
        if (!Daemons || b.SkillData(effect)?.Trigger is not { Supported: true, HasPart: true } trigger
            || b.SkillData(trigger.Effect)?.Daemon is not { } daemon || b.DormantCount(daemon.Variety) == 0
            || b.SkillEventSeconds(effect, "contact") is not { Count: > 0 } contacts
            || b.SkillEventSeconds(effect, "move_daemons") is not [var moveAt, ..])
            return null;
        double start = cast.Start + moveAt, end = Math.Max(start, cast.Start + cast.Seconds);
        var woken = new List<(int K, (int X, int Y) Point)>();
        TriggerWaves(b, cast, trigger, contacts, (point, at) => b.Schedule(Math.Min(start, at), t =>
        {
            if (!b.MonsterAlive(b.Index) || b.WakeDaemon(daemon.Variety, point, t) is not { } d) return [];
            woken.Add((d.K, point));
            return d.Sent;
        }));
        b.Schedule(start, t =>
        {
            var sent = new List<byte[]>();
            foreach (var (k, point) in woken)
            {
                sent.AddRange(b.SetMonsterState(k, "move_daemon", 1));
                double dx = point.X - cast.From.X, dy = point.Y - cast.From.Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length == 0) continue;
                // Far enough that the walk outlasts the clip (the variety's speed is at most this many cells a second).
                double far = DaemonReachCells;
                sent.AddRange(b.WalkDaemon(k, ((int)Math.Round(point.X + dx / length * far), (int)Math.Round(point.Y + dy / length * far)), t));
            }
            return sent;
        });
        for (double at = start; at <= end + 1e-9; at += everySeconds)
            b.Schedule(at, t =>
            {
                if (!b.MonsterAlive(b.Index)) return [];
                var player = b.PlayerCell(t);
                foreach (var (k, _) in woken)
                {
                    if (!b.MonsterAlive(k)) continue;
                    var c = b.MonsterCell(k, t);
                    if (Dist(c, player) <= bandCells + InstanceSessionPoe2.AreaToPlayer) return b.HitCircle(c, bandCells, damage, t);
                }
                return [];
            });
        b.Schedule(end, t => [.. woken.SelectMany(w => b.ReleaseDaemon(w.K, t))]);
        return [];
    }

    /// <summary>How far ahead a daemon's walk is aimed (cells): beyond any arena, so it walks until it is removed.</summary>
    public const double DaemonReachCells = 200;

    /// <summary>The clip her wolves play for ChangeToStance2 in stance4 (Wolves/WolfZombie.act, <c>stance stance4 {
    /// ChangeToStance2 = "revive_01"; }</c>: a stance block animation-clips.json does not carry, the creation stance being
    /// stance5); its length comes from the rig (WolfZombie.ao revive_01, 3000 ms).</summary>
    public const string WolfReviveClip = "revive_01";

    /// <summary>
    /// One of Beira's wolves rising (the data's chain; the .ais that drives it is server-side): RottenWolfHagSummonedDead
    /// is created in its MonsterVarieties Stance "stance5" (WolfZombie.act: Idle underground_idle_01, buried), with
    /// WolfSummonedDead.ot's shared state <c>raising</c> 1 (its <c>on_or_create_state_raising_1</c> adds the corpse beam
    /// from her, wolf_corpseBeam.epk), and plays its ChangeToStance4 (stance5's raise_01, 2.5 s: it climbs out) at once.
    /// Her clip's <c>stop_beams</c> (raise_freeze_01, 2424 ms) ends the beam (<c>raising</c> 0, <c>on_state_raising_0</c>
    /// removes it); its <c>revive_wave</c> (3634 ms) revives it: ChangeToStance2 (stance4's revive_01, 3 s), into stance2
    /// (run_01, movement_speed 600). It fights after the revive. Which of these the server's AI sends on which event is
    /// inferred from the names and the order of the clip's events: the AI file is not in the client.
    /// </summary>
    internal static IEnumerable<byte[]> RaiseWolf(BossContextPoe2 b, BossMoveCastPoe2 cast, int k, double now)
    {
        var sent = new List<byte[]>();
        sent.AddRange(b.SetMonsterState(k, "raising", 1));
        double raise = b.KeySeconds(k, "ChangeToStance4") ?? InstanceSessionPoe2.BasicActionSeconds;
        sent.AddRange(b.BasicAction(k, "ChangeToStance4", now, raise));
        string effect = cast.Move.Effect ?? cast.Move.Name;
        // Without the clip's events (no animation data) the beam ends and the revive starts when the rise ends.
        double beamsEnd = b.SkillEventSeconds(effect, "stop_beams") is [var stop, ..] ? cast.Start + stop : now + raise;
        double reviveAt = Math.Max(now + raise, b.SkillEventSeconds(effect, "revive_wave") is [var wave, ..] ? cast.Start + wave : now + raise);
        double revive = b.ClipSeconds(k, WolfReviveClip) ?? InstanceSessionPoe2.BasicActionSeconds;
        b.MonsterBusy(k, reviveAt + revive);
        b.Schedule(Math.Max(now, beamsEnd), t => b.MonsterAlive(k) ? b.SetMonsterState(k, "raising", 0) : []);
        b.Schedule(reviveAt, t => b.MonsterAlive(k) ? b.BasicAction(k, "ChangeToStance2", t, revive) : []);
        return sent;
    }

    /// <summary>One hit per contact event of the move's clip (<see cref="BossMovePoe2.HitPerContact"/>).</summary>
    static BossMovePoe2 PerContact(this BossMovePoe2 m) => m with { HitPerContact = true };

    /// <summary>A move whose skill moves the boss (<see cref="BossMovePoe2.BodyMove"/>, <see cref="BossBodyMovesPoe2"/>).</summary>
    static BossMovePoe2 Body(this BossMovePoe2 m) => m with { BodyMove = true };

    /// <summary>
    /// Beira's "Rotten!" ice spikes. With the data (bosses.json "trigger" and "spawn", <see cref="TriggeredSpawns"/>):
    /// GTCarrionCroneIceSpikeField (GeometryTrigger 508: ten waves over 1 s from her, three to seven spikes each on a ring
    /// widening from 20 to 125 cells) and …EnemyTargeted (519: six waves over 1 s, one spike each, from the player's cell
    /// out to 45 cells) create a CarrionCroneIceSpike at each point, which hits at its clip's contact; the hit is
    /// GSCarrionCroneSpikeExplode's spell damage (BaseEffectiveness 4.5). Without the data: <paramref name="count"/>
    /// circles within <paramref name="spreadCells"/> of the player or of her, 2.7 s after the action (a guide's numbers).
    /// With the data's "geometry", each spike's hit is the explosion's GeometryAttack row (Id 10685, row 1649: a 10-cell
    /// circle round its target location, the spike's cell, expanding over 100 ms in 33 ms steps; Poe2GeometryAttack);
    /// without it, and without the data, the hit radius is our 4 cells.
    /// </summary>
    static BossMovePoe2 BeiraRunes(string effect, BossAim around, int count, double spreadCells, double cooldown, int weight) =>
        BossMovePoe2.Custom(effect, (b, cast) => TriggeredSpawns(b, cast, effect, radiusCells: 4, SpellDamage(b, 4.5), explosion: SpikeExplosion)
            ?? ScatterCircles(b, cast, around == BossAim.Self ? cast.From : b.PlayerCell(cast.Start),
            count, spreadCells, radiusCells: 4, delaySeconds: 2.7, onTarget: around == BossAim.Target, damage: SpellDamage(b, 4.5)), weight: weight, cooldown: cooldown, maxCells: 45);

    /// <summary>Whether a GeometryTrigger move whose part is a SpawnObject skill creates its objects (env
    /// <c>Game_POE2_SPAWNED_OBJECTS=0</c> turns them off: the move falls back to the script's circles).</summary>
    public static bool SpawnedObjects { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPAWNED_OBJECTS") != "0";

    /// <summary>
    /// A GeometryTrigger move whose part is a server-spawned SpawnObject skill, as the data and the client say
    /// (PORTING-POE2.md wave 76, "How Beira's skills reach the client"): the waves fire from the action's first contact
    /// event by the row's mode (<see cref="GeometryTriggerData.WaveSeconds"/>), each at the points
    /// <see cref="GeometryTriggerRun"/> places (those without a straight walkable way from the origin are
    /// skipped, the client's reachability test 0x141d1d070), plus the row's delay; at each the part is used: the server
    /// creates one of its MiscObjects types at the point (the placement reference 4 is the part's target location, the
    /// trigger point) with its orientation, which plays its .ao's default clip and is removed when that clip ends
    /// (ours: the type's StateMachine timer and its other clips are server-side), and the player within
    /// <paramref name="radiusCells"/> of it takes <paramref name="damage"/> at the clip's first contact. Null when the
    /// data lacks the rows, a row uses what <see cref="GeometryTriggerData.Supported"/> excludes, or the switch is off.
    /// </summary>
    const string IceSpikeType = "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceSpike";

    /// <summary>Beira's ice spikes in their three stages: the sign on the ground, the spike, its withering (env <c>Game_POE2_SPIKE_STAGES=0</c>: the spike at once,
    /// and no sign). The type (IceSpike.ot) shows the sign from the start of offering_start_01 to its contact and has a timer "thrust". Recorded on the official
    /// server (23 spikes): each is there for 5.1 s; the film has it come out of the ground 2.2 to 2.4 s after its sign and shrink in the last second. So the timer
    /// holds the clip for 2 s (ours, from those two), then come its 2 s and offering_end_01's 1 s. How the official server tells the client to go on was
    /// not recorded: <see cref="SpikeOneObject"/>.</summary>
    public static bool SpikeStages { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPIKE_STAGES") != "0";

    /// <summary>A spike is one object from its sign to its end (env <c>Game_POE2_SPIKE_ONE_OBJECT=0</c>: a new one for each stage). Recorded: 23 were there as one object for
    /// 5.0 to 5.3 s (27 Dec), and 18 were made with offering_start_01 standing still (row 3, speed 0) and got no message in their first 0.6 to 1.4 s, when her death took
    /// them (28 Dec). Inferred: the clip then gets its speed, for its own contact, 0.2 s in, takes the sign away (IceSpike.ot); and it is told offering_end_01.</summary>
    public static bool SpikeOneObject { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPIKE_ONE_OBJECT") != "0";
    public const double SpikeSignSeconds = 2.0, SpikeEndSeconds = 1.0;
    const int SpikeStartClip = 3, SpikeEndClip = 1;   // rig.ast: impale_01, offering_end_01, offering_idle_01, offering_start_01

    // One use of the spawn part at a point: the object (0x2f7, removed after its default clip), the hit at its contact and,
    // with a variety, one dormant monster of it woken there when the clip ends.
    // With `explosion` (a geometry skill of the boss's, the object's own hit), the hit is that skill's shape with the
    // object's cell as its caster and target location.
    internal static IEnumerable<byte[]> SpawnAt(BossContextPoe2 b, SpawnObjectData spawn, (int X, int Y) at, double radiusCells,
        (int Min, int Max)? damage, double now, string? variety = null, string? explosion = null)
    {
        var o = spawn.Objects[spawn.Objects.Length == 1 ? 0 : b.Random.Next(spawn.Objects.Length)];
        double hitAt = now + (o.ContactMs is [var ms, ..] ? ms / 1000.0 : 0) + (o.Type == IceSpikeType && SpikeStages ? SpikeSignSeconds : 0);
        if (damage is { } hit && (explosion is null || !b.HitGeometry(b.SkillData(explosion), at, at, hit, hitAt)))
            b.HitAs(explosion, () => { b.Schedule(hitAt, t => b.HitCircle(at, radiusCells, hit, t)); return []; });
        double length = o.ClipMs is int clipMs ? clipMs / 1000.0 : double.PositiveInfinity;
        if (variety is not null)
            b.Schedule(now + (double.IsInfinity(length) ? 0 : length), t => b.MonsterAlive(b.Index) ? b.Summon(variety, 1, at, 0, t) : []);
        if (o.Components is not { } components || !ServerObjectPoe2.CanSerialize(components)) return [];
        // Orientation 7: a random turn in [0, 2π) (0x141afb1d9); the other orientations are not built (0).
        float rotation = spawn.Orientation == 7 ? (float)(b.Random.NextDouble() * Math.Tau) : 0;
        var obj = new ServerObjectPoe2(o.Type, at.X, at.Y, components, Rotation: rotation, SharedStates: o.SharedStates)
        {
            SharedTimers = o.SharedTimers,
        };
        if (o.Type != IceSpikeType || !SpikeStages) return [b.CreateObject(o.Type, obj.Blob(), now, length)];
        if (SpikeOneObject)
        {
            var made = b.CreateOwnObject(o.Type, (obj with { Clip = (SpikeStartClip, 0, 0) }).Blob(), now, SpikeSignSeconds + length + SpikeEndSeconds);
            uint id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(made.AsSpan(2));
            b.Schedule(now + SpikeSignSeconds, _ => b.MonsterAlive(b.Index) ? [ChestObjectPoe2.ClipSpeed(id, 1)] : []);
            b.Schedule(now + SpikeSignSeconds + length, _ => b.MonsterAlive(b.Index) ? [ChestObjectPoe2.PlayClip(id, SpikeEndClip)] : []);
            return [made];
        }
        b.Schedule(now + SpikeSignSeconds, t => b.MonsterAlive(b.Index) ? [b.CreateOwnObject(o.Type, obj.Blob(), t, length)] : []);
        b.Schedule(now + SpikeSignSeconds + length, t => b.MonsterAlive(b.Index) ? [b.CreateOwnObject(o.Type, (obj with { Clip = (SpikeEndClip, 0, 1) }).Blob(), t, SpikeEndSeconds)] : []);
        return [b.CreateOwnObject(o.Type, (obj with { Clip = (SpikeStartClip, 0, 0) }).Blob(), now, SpikeSignSeconds)];
    }

    public static IEnumerable<byte[]>? TriggeredSpawns(BossContextPoe2 b, BossMoveCastPoe2 cast, string effect, double radiusCells,
        (int Min, int Max) damage, string? explosion = null) =>
        b.SkillData(effect)?.Trigger is { } trigger && b.SkillData(trigger.Effect)?.Spawn is { ServerSpawns: true }
            ? TriggeredParts(b, cast, effect, radiusCells, damage, explosion: explosion)
            : null;

    /// <summary>The explosion of Beira's ice spikes (GrantedEffects GSCarrionCroneSpikeExplode, SkillID 10685).</summary>
    const string SpikeExplosion = "GSCarrionCroneSpikeExplode";

    /// <summary>Whether a triggered part the client draws itself (a GeometryAttack, a GeometrySpell, a projectile or a
    /// mortar) is started on the client with S→C 0x1f9 at its trigger point (env
    /// <c>Game_POE2_BOSS_TRIGGERED_PARTS=0</c> turns the message off; the server's hits stay).</summary>
    public static bool TriggeredPartActions { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_TRIGGERED_PARTS") != "0";

    /// <summary>
    /// A GeometryTrigger move as the data and the client say (PORTING-POE2.md wave 76, "How Beira's skills reach the
    /// client"; docs/poe2-act1-bosses.md): the waves fire from the action's contact events by the row's mode
    /// (<see cref="GeometryTriggerData.WaveSeconds"/>, <see cref="GeometryTriggerData.WaveContact"/>), each at the points
    /// <see cref="GeometryTriggerRun"/> places (with a straight walkable way from the origin, the client's reachability
    /// test 0x141d1d070), plus the row's delay +0x83; at each point the server uses the part (row +0x04), by its kind:
    /// <list type="bullet">
    /// <item>a SpawnObject part the client refuses to spawn (+0x4d = 2): the server creates one of its MiscObjects types
    /// there (0x2f7; the placement reference 4 is the part's target location, the trigger point), which plays its .ao's
    /// default clip and is removed when it ends; the player within <paramref name="radiusCells"/> takes
    /// <paramref name="damage"/> at the clip's first contact; with <paramref name="variety"/> one dormant monster of it
    /// is woken there when the clip ends (the Brambleghast's TreeVolatileSpawner: what the spawner does is its
    /// server-side AI; the name and the script's summon are the evidence);</item>
    /// <item>a summon part (summon_specific_monsters_*: number_of_monsters_to_summon 1 at the point, the radius stat
    /// −99 %): one dormant monster of <paramref name="variety"/> woken at the point, handed to
    /// <paramref name="onSummoned"/> in place of its Emerge;</item>
    /// <item>any other part (geometry_attack / geometry_spell, a projectile or a mortar): the client runs it from S→C
    /// 0x1f9 (the triggered action, the part's Actor skill id, the point as its target location: its own art, decals
    /// and sounds), and the player within <paramref name="radiusCells"/> of the point takes <paramref name="damage"/>
    /// (a projectile or mortar part when its shell lands: the distance at the kit's mortar speed,
    /// <see cref="Poe2MonsterSkills.MortarCellsPerSecond"/>, ours).</item>
    /// </list>
    /// A geometry part hits in its GeometryAttack row's shape (<see cref="BossContextPoe2.HitGeometry"/>, with bosses.json
    /// written with "geometry"); otherwise the hit radius at a point is the script's. Null
    /// when the data lacks the rows, the row uses what <see cref="GeometryTriggerData.Supported"/> excludes, or a
    /// SpawnObject part with <see cref="SpawnedObjects"/> off: the move keeps the script's shape.
    /// </summary>
    public static IEnumerable<byte[]>? TriggeredParts(BossContextPoe2 b, BossMoveCastPoe2 cast, string effect, double radiusCells,
        (int Min, int Max)? damage, string? variety = null,
        Func<BossContextPoe2, BossMoveCastPoe2, int, double, IEnumerable<byte[]>>? onSummoned = null, string? explosion = null, bool again = false, Func<string?>? kinds = null)
    {
        if (b.SkillData(effect)?.Trigger is not { Supported: true, HasPart: true } trigger
            || b.SkillData(trigger.Effect) is not { } part)
            return null;
        Func<(int X, int Y), double, IEnumerable<byte[]>> use;
        if (part.Spawn is { } spawn)
        {
            if (!SpawnedObjects || !spawn.ServerSpawns || spawn.Objects.Length == 0) return null;
            use = (point, t) => SpawnAt(b, spawn, point, radiusCells, damage, t, variety, explosion);
        }
        else if (part.Active.StartsWith("summon", StringComparison.Ordinal))
        {
            if (variety is null) return null;
            use = (point, t) => b.Summon(kinds?.Invoke() is { } kind && b.DormantCount(kind) > 0 ? kind : RustKingSoldierOf(b, variety), 1, NearestWalkable(b, point), 0, t,
                onSummoned is null ? null : (k, wt) => onSummoned(b, cast, k, wt), again, part);
        }
        else
        {
            bool shell = part.Active.Contains("mortar", StringComparison.Ordinal) || part.Active.Contains("projectile", StringComparison.Ordinal);
            string partId = part.Id;
            use = (point, t) =>
            {
                if (damage is { } hit)
                {
                    double flight = shell ? Dist(b.Cell(t), point) / Poe2MonsterSkills.MortarCellsPerSecond : 0;
                    // A geometry part hits in the client's shape: the boss's action with the point as its target
                    // location (the 0x1f9's), placed as the client places it (Poe2GeometryAttack).
                    if (shell || !b.HitGeometry(part, b.Cell(t), point, hit, t))
                        b.HitAs(explosion ?? partId, () => { b.Schedule(t + flight, h => b.HitCircle(point, radiusCells, hit, h)); return []; });
                }
                return TriggeredPartActions ? [b.TriggeredPart(partId, point)] : [];
            };
        }
        // The action's contact events (the GeometryTrigger action's vtable +0x7b8 runs on them); without the clip's data,
        // the move's own hit time.
        var contacts = b.SkillEventSeconds(effect, "contact") is { Count: > 0 } c ? c : [cast.HitAt - cast.Start];
        TriggerWaves(b, cast, trigger, contacts, (point, at) => b.Schedule(at, t => b.MonsterAlive(b.Index) ? use(point, t) : []));
        return [];
    }

    // The points of a trigger's waves and when each goes off. The caster's facing: towards its target (the server does not track a boss's facing
    // apart from it). When its clip takes the aim along (BossMoveCastPoe2.AimFollows), a wave is placed at its contact by the aim it has then
    // (inferred: the client reads the action's target cell, and the contact's own event, when it places one).
    static void TriggerWaves(BossContextPoe2 b, BossMoveCastPoe2 cast, GeometryTriggerData trigger, IReadOnlyList<double> contacts, Action<(int X, int Y), double> each)
    {
        var run = new GeometryTriggerRun(trigger, cast.From, cast.At, (cast.At.X - cast.From.X, cast.At.Y - cast.From.Y), b.Random);
        for (int w = 0; w < trigger.Waves; w++)
        {
            int wave = w, contact = trigger.WaveContact(w);
            if (contact >= contacts.Count) break;
            double struck = cast.Start + contacts[contact], at = struck + trigger.WaveSeconds(w) + trigger.DelayMs / 1000.0;
            if (!cast.AimFollows)
            {
                Place();
                continue;
            }
            b.Schedule(struck, _ =>
            {
                run.Aim(cast.From, cast.AimNow, (cast.AimNow.X - cast.From.X, cast.AimNow.Y - cast.From.Y));
                Place();
                return [];
            });

            void Place()
            {
                foreach (var point in run.Wave(wave, q => b.StraightWay(run.Origin, q))) each(point, at);
            }
        }
    }

    /// <summary>A move whose trigger fires a shot of its own towards each of its row's points (Kabala's fifteen): sent as the part's triggered action, and
    /// flying on the server as her other shots do. Without the row the move's own shape.</summary>
    internal static BossMovePoe2 ShootsAtPoints(this BossMovePoe2 m) => m with
    {
        Shape = BossShape.Nothing,
        Use = (b, cast) =>
        {
            string effect = m.Effect ?? m.Name;
            if (b.SkillData(effect)?.Trigger is not { Supported: true, HasPart: true } trigger || b.SkillData(trigger.Effect) is not { } part)
                return SpellHits(b, cast, m, cast.Damage);
            var shot = BossMovePoe2.Projectile(part.Id);
            var contacts = b.SkillEventSeconds(effect, "contact") is { Count: > 0 } c ? c : [cast.HitAt - cast.Start];
            TriggerWaves(b, cast, trigger, contacts, (point, at) => b.Schedule(at, t =>
            {
                if (!b.MonsterAlive(b.Index)) return [];
                (byte[] Message, ushort Sequence)? shown = TriggeredPartActions ? b.TriggeredAction(part.Id, point, atPlayer: false) : null;
                b.Shoot(part.Id, point, shot.SpeedCells, shot.WidthCells, shot.RadiusCells, cast.Damage, t, shown?.Sequence);
                return shown is { } seen ? [seen.Message] : [];
            }));
            return [];
        },
    };

    /// <summary>The walkable cell nearest a trigger point (rings out to <see cref="SummonSearchCells"/>), else the point: a
    /// row that skips the client's reachability test (+0x92, the Rust King's ring at the arena's edge) can place a point
    /// in a wall, and a monster summoned there stands where it can walk (the server's own placement, not decoded).</summary>
    static (int X, int Y) NearestWalkable(BossContextPoe2 b, (int X, int Y) p)
    {
        if (b.Walkable(p.X, p.Y)) return p;
        for (int r = 1; r <= SummonSearchCells; r++)
            for (int dx = -r; dx <= r; dx++)
                foreach (int dy in Math.Abs(dx) == r ? Enumerable.Range(-r, 2 * r + 1) : [-r, r])
                    if (b.Walkable(p.X + dx, p.Y + dy)) return (p.X + dx, p.Y + dy);
        return p;
    }

    public const int SummonSearchCells = 10;

    static double Dist((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// A move whose points come from its GeometryTrigger row (<see cref="TriggeredParts"/>), and the script's shape,
    /// hit or summon when the row cannot be placed (no data, a row with what is not decoded, the switch off).
    /// <paramref name="radiusCells"/> is the hit radius at each point (ours); the hit there is the move's own
    /// (<see cref="BossMoveCastPoe2.Damage"/>) or, with <paramref name="spell"/>, the spell hit of that
    /// BaseEffectiveness (<see cref="SpellDamage(int, double, double, double, double, double?)"/>); a summon deals none.
    /// </summary>
    internal static BossMovePoe2 Triggered(this BossMovePoe2 m, double radiusCells = 0, double? spell = null, string? explosion = null,
        Func<BossContextPoe2, (int Min, int Max)?>? deals = null) => m with
    {
        Shape = BossShape.Nothing,
        Use = (b, cast) =>
        {
            string effect = m.Effect ?? m.Name;
            bool summon = m.Shape == BossShape.Summon;
            (int Min, int Max)? damage = spell is { } e ? SpellDamage(b, e) : deals?.Invoke(b);
            (int Min, int Max)? hit = summon ? null : damage ?? cast.Damage;
            if (TriggeredParts(b, cast, effect, radiusCells, hit, m.Variety, m.OnSummoned, explosion, again: m.WholeGroup, kinds: cast.Move.Kinds?.Invoke(b)) is { } sent) return sent;
            if (summon && m.Variety is { } v)
                return b.Summon(v, m.Count, cast.At, 8, cast.Start, m.OnSummoned is { } woken ? (k, t) => woken(b, cast, k, t) : null, m.WholeGroup, b.SkillData(effect));
            return m.Use is { } own ? own(b, cast) : SpellHits(b, cast, m, damage ?? cast.Damage);
        },
    };

    /// <summary>
    /// Circles scattered round <paramref name="centre"/> (uniform over the disc, the session's random), each hitting after
    /// <paramref name="delaySeconds"/> a player inside it; the first on the centre when <paramref name="onTarget"/>. Ours: the
    /// client draws the runes from the skill itself, and whether it places them where the server's are (a seed in the
    /// action?) is to see live; the gaps are what the guides describe.
    /// </summary>
    public static IEnumerable<byte[]> ScatterCircles(BossContextPoe2 b, BossMoveCastPoe2 cast, (int X, int Y) centre, int count,
        double spreadCells, double radiusCells, double delaySeconds, bool onTarget, (int Min, int Max)? damage = null)
    {
        double at = cast.Start + delaySeconds;
        for (int k = 0; k < count; k++)
        {
            var c = centre;
            if (k > 0 || !onTarget)
            {
                double r = spreadCells * Math.Sqrt(b.Random.NextDouble()), angle = b.Random.NextDouble() * 2 * Math.PI;
                c = ((int)Math.Round(centre.X + Math.Cos(angle) * r), (int)Math.Round(centre.Y + Math.Sin(angle) * r));
            }
            var circle = c;
            b.Schedule(at, t => b.HitCircle(circle, radiusCells, damage ?? cast.Damage, t));
        }
        return [];
    }

    /// <summary>
    /// A nova crawling outward from the boss's cell: after <paramref name="chargeSeconds"/> its front leaves
    /// <paramref name="fromCells"/> at <paramref name="cellsPerSecond"/> up to <paramref name="toCells"/>; every
    /// <paramref name="everySeconds"/> a player within <paramref name="bandCells"/> of the front takes a hit (several
    /// instances for one who stays in it, none for one inside or outside the ring).
    /// </summary>
    public static IEnumerable<byte[]> CreepingNova(BossContextPoe2 b, BossMoveCastPoe2 cast, double chargeSeconds, double fromCells,
        double toCells, double cellsPerSecond, double bandCells, double everySeconds, (int Min, int Max)? damage = null)
    {
        var centre = cast.From;
        double start = cast.Start + chargeSeconds, end = start + (toCells - fromCells) / cellsPerSecond;
        for (double at = start; at <= end + 1e-9; at += everySeconds)
        {
            double front = fromCells + (at - start) * cellsPerSecond;
            b.Schedule(at, t =>
            {
                var p = b.PlayerCell(t);
                double d = Math.Sqrt((double)(p.X - centre.X) * (p.X - centre.X) + (double)(p.Y - centre.Y) * (p.Y - centre.Y));
                return Math.Abs(d - front) <= bandCells ? b.HitCircle(centre, front + bandCells, damage ?? cast.Damage, t) : [];
            });
        }
        return [];
    }

    // ---- The Devourer (G1_3 Mud Burrow, level 3): head; the tail joins at 75 % (maxroll). ----
    public const string Devourer = "Metadata/Monsters/MudBurrower/MudBurrowerHeadBoss";
    public const string DevourerTail = "Metadata/Monsters/MudBurrower/MudBurrowerTailBoss_";
    public const string DevourerGrub = "Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeEmergeSummoned1_";

    /// <summary>As recorded on the official server (BossesAct1.Devourer.cs), or the script from the guides.</summary>
    public static BossScriptPoe2 DevourerScript => DevourerRecordedPoe2.Enabled ? DevourerRecorded : DevourerByGuides;

    internal static BossScriptPoe2 DevourerByGuides => new()
    {
        // boss.arm puts him at the arena's far edge: its middle (BossRoomMinimapIcon) is 76 cells away, its far side 137,
        // its entrance (the "telepad" point) 148. He waits invisible, so the fight starts by the middle of the arena, and
        // the whole arena is in it.
        Intro = new BossIntroPoe2 { TriggerCells = 85, Seconds = 1 },
        Immobile = true,   // MudBurrowerHeadBoss.ot: it moves by its burrows only
        Arena = new BossArenaPoe2 { RadiusCells = 155, ResetAfterSeconds = 8 },
        Adds = [(DevourerTail, 1), (DevourerGrub, 8)],
        Phases =
        [
            new BossPhasePoe2("head", EnterBelow: 1.0)
            {
                Moves = DevourerHeadMoves,
            },
            new BossPhasePoe2("tail", EnterBelow: 0.75)
            {
                UntargetableSeconds = 2,
                OnEnter = (b, now) => b.Summon(DevourerTail, 1, b.Cell(now), 25, now),
                Moves = DevourerHeadMoves,
            },
        ],
        KillFlags = ["MudBurrowerQuestDefeatedMudBurrower"],
    };

    static BossMovePoe2[] DevourerHeadMoves =>
    [
        BossMovePoe2.Melee("MeleeMudBurrowerBite", weight: 3),
        BossMovePoe2.Melee("MeleeMudBurrowerLeftCleave", weight: 2),
        BossMovePoe2.Melee("MeleeMudBurrowerRightCleave", weight: 2),
        BossMovePoe2.Projectile("MPAMudBurrowerBloodProj", weight: 3),
        // Submerge: dives and resurfaces (a ring on emerge, −50 %). As he dives he pushes her away: GAMudBurrowerDivePush, a strip 18 cells wide from him to
        // her that grows for 0.4 s, no damage, at the clip's dive_push (150 ms). That the event sets it off is inferred from the two names, and that it goes to her.
        BossMovePoe2.Circle("MudBurrowerBurrowSpam", radiusCells: 10, delaySeconds: 1.4, weight: 1, cooldown: 3, at: BossAim.Target)
            .Striking(besides: true, new BossPartPoe2("GAMudBurrowerDivePush", "dive_push") { Damage = _ => InstanceSessionPoe2.PlayerKnockback ? (0, 0) : null }),
        // Eruption: under the player, a big emerge slam (×3), insects. ActiveSkills teleport (ActionTypes Teleport, no
        // skill_behaviour_variation): Teleport = submerge_emerge_01 (4500 ms) puts him on the 0x1c8's target cell, the
        // player's at the cast ("NoRetarget"), at its first contact (1200 ms); the slam where he comes up.
        BossMovePoe2.Circle("MudBurrowerEpicBurrowNoRetarget", radiusCells: 16, delaySeconds: 2.2, weight: 1, cooldown: 14, at: BossAim.Target, damageMore: 3.0 /* MudBurrowerEpicBurrowTriggerGA */)
            .Tune(max: 155).Body(),   // from anywhere in the arena: he cannot walk
        // Toxic slam: the head turns green, then slams in front (×4, poison).
        BossMovePoe2.Cone("GAMudBurrowerHeadSlam", rangeCells: 25, halfAngle: 35, delaySeconds: 1.6, weight: 1, cooldown: 12).Tune(max: 30),
        // Poison barrage: GeometryTrigger row 355, a ball at each of the clip's fourteen contacts (2038 to 2614 ms), 10 to 70 cells out. The balls deal
        // nothing; what they burst into is GAMudBurrowerGoopSmallImpact's (inferred from the names): 8 cells, −65 %. Without the row the cone as before.
        (BossMovePoe2.Cone("MudBurrowerGoopGT", rangeCells: 45, halfAngle: 60, delaySeconds: 1.2, weight: 1, cooldown: 16) with { DamageMore = 0.35 })
            .Triggered(radiusCells: 8, explosion: "GAMudBurrowerGoopSmallImpact"),
    ];

    public static BossScriptPoe2 DevourerTailScript => DevourerRecordedPoe2.Enabled ? DevourerTailRecorded : DevourerTailByGuides;

    internal static BossScriptPoe2 DevourerTailByGuides => new()
    {
        ShowBar = false,
        Immobile = true,
        Adds = [(DevourerGrub, 4)],
        Phases =
        [
            new BossPhasePoe2("tail", EnterBelow: 1.0)
            {
                Moves =
                [
                    // The shapes are their GeometryAttack rows' (1015: 51 cells, 142°; 1013: 30 cells; 1029: 69 by 20), the
                    // times their clips' contacts (delaySeconds 0). The slams are centred on, or start at, attack_01's
                    // contact point (origin 3: MudBurrowerTail.ao, 323 units, 30 cells ahead), so the slam covers up to 60
                    // cells ahead and the far slam 30 to 99. The sweep starts within the variety's MaximumAttackDistance
                    // (46), the slams where their shape reaches.
                    BossMovePoe2.Cone("MudBurrowerTailSweepGA", rangeCells: 51, halfAngle: 71, delaySeconds: 0, weight: 3).Tune(max: 46),
                    BossMovePoe2.Cone("MudBurrowerTailSlamGA", rangeCells: 30, halfAngle: 180, delaySeconds: 0, weight: 2, cooldown: 12).Tune(max: 60),
                    BossMovePoe2.Line("MudBurrowerTailSlamFarGA", lengthCells: 69, widthCells: 10, delaySeconds: 0, weight: 1, cooldown: 12).Tune(min: 30, max: 99),
                    BossMovePoe2.Summon("SSMMudBurrowerGrubs", DevourerGrub, count: 4, cooldown: 12),
                ],
            },
        ],
    };

    // ---- The Brambleghast (G1_4 Grelwood, level 4). ----
    public const string Brambleghast = "Metadata/Monsters/CarnivorousPlantEater/OldForest/CarnivorousPlantEaterOldForest_";
    public const string ViciousVine = "Metadata/Monsters/CarnivorousPlantEater/OldForest/CarnivorousPlantEaterVineOldForest";
    public const string VolatileOrchard = "Metadata/Monsters/CarnivorousPlantEater/OldForest/CarnivorousPlantEaterTreeVolatile__";

    public static BossScriptPoe2 BrambleghastScript => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 1, StartStates = [("faded", 1)] },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        // GTCarnivorousPlantBossVolatileTrees plants six a use (wall_02's six contacts, GeometryTrigger 533's mode 3).
        Adds = [(ViciousVine, 6), (VolatileOrchard, 6)],
        OnAggro = (b, now) => b.SetState("faded", 0),
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("MeleeAtAnimationSpeedBoss", weight: 4),
                    // Vine Sunder: the ground ruptures in a line of vines. GeometryTrigger 530 (a line, shape 3, from his
                    // contact locator along his facing): five waves over 1.5 s from root_cascade_01's contact (921 ms), at
                    // 0, 21, 42, 64 and 85 cells (the wave's share × 106), each up to 3 cells to a side (the random angle
                    // value × the width 6); at each the client draws GAAzmeriCarnivorousPlantVineCascade (0x1f9) and it
                    // hits (BaseMultiplier 2500: × 1.25; the 6-cell radius is ours).
                    BossMovePoe2.Line("GTAzmeriCarnivorousPlantVineCascade", lengthCells: 40, widthCells: 6, delaySeconds: 1.3, weight: 2, cooldown: 16.5, damageMore: 1.25 /* GAAzmeriCarnivorousPlantVineCascade */)
                        .Triggered(radiusCells: 6),
                    BossMovePoe2.Projectile("CarnivorousPlantOrbProjectile", weight: 1, cooldown: 26.5).Spell(3.2),
                    BossMovePoe2.Summon("EASAzmeriCarnivorousPlantScreechVines", ViciousVine, count: 4, cooldown: 30),
                    // Volatile Slam: purple growths slam the ground (HammerVine ×4.2) — very high damage.
                    BossMovePoe2.Circle("EASCarnivorousPlantBossHammerSlam", radiusCells: 14, delaySeconds: 2.0, weight: 1, cooldown: 30, at: BossAim.Target, damageMore: 4.2),
                    // The volatile trees: GeometryTrigger 533 (round the player, a 260° arc 7 to 27 cells out, one point at
                    // each of wall_02's six contacts, retrying a point off the walk map) → SOCarnivorousPlantBossVolatileTrees
                    // (SpawnObject 74 → TreeVolatileSpawner, volatile_root.ao seed_drop_01, 4 s): the server creates the
                    // spawner, and a volatile tree stands up where its clip ends.
                    BossMovePoe2.Summon("GTCarnivorousPlantBossVolatileTrees", VolatileOrchard, count: 3, cooldown: 32.5).Triggered(),
                ],
            },
        ],
    };

    // ---- The Rust King (G1_5 Red Vale, level 5): emerges after the obelisks. ----
    public const string RustKing = World.Poe2QuestObjects.RustKing;
    public const string RustKingSoldier = "Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierOneHandSwordBoss";
    public const string RustKingShield = "Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldierOneHandSwordShieldBoss_";

    public static BossScriptPoe2 RustKingScript => RustKingRecordedPoe2.Enabled ? RustKingRecorded : RustKingByGuides;

    internal static BossScriptPoe2 RustKingByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 45, Seconds = 2, StartStates = [("pre_emerge_hidden", 1)] },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        // RustKingBossSummonSkeletonsGT raises seventeen a use (GeometryTrigger 357: one wave per contact, 17 waves).
        Adds = [(RustKingSoldier, 17), (RustKingShield, 4)],
        OnAggro = (b, now) => b.SetState("pre_emerge_hidden", 0),
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("RustKingMeleeClawSwipe", weight: 3),
                    BossMovePoe2.Melee("RustKingMeleeWeaponSlash", weight: 3),
                    // Shard whip: the combo reaching 20 cells.
                    BossMovePoe2.Line("RustKingMeleeCombo", lengthCells: 22, widthCells: 5, delaySeconds: 0.9, weight: 1, cooldown: 20).Tune(hits: 3, every: 0.5),
                    // Claw cascade: shards impale the ground in a line.
                    BossMovePoe2.Line("RustKingClawCascadeEAA", lengthCells: 40, widthCells: 5, delaySeconds: 1.1, weight: 2, cooldown: 10, damageMore: 1.4),
                    // Sword scatter / rain: swords around, then down.
                    BossMovePoe2.Circle("RustKingSwordRainEAA", radiusCells: 7, delaySeconds: 1.5, weight: 2, cooldown: 7, at: BossAim.Target, damageMore: 0.35).Tune(hits: 3, every: 0.4),
                    // Rust volley: a fan of piercing projectiles across the ground.
                    BossMovePoe2.Cone("RustKingHurricaneProjectile", rangeCells: 60, halfAngle: 25, delaySeconds: 1.2, weight: 1, cooldown: 15),
                    // GeometryTrigger 357 → RustKingBossSummonSkeleton (alternate_minion 1011, one at the point, radius
                    // −99 %): one soldier at each contact of sword_summon_01 (690 ms twice, then every 110 ms to 2360 ms:
                    // seventeen), evenly round the arena (the wave's share of 360°) 60 down to 55 cells from him.
                    BossMovePoe2.Summon("RustKingBossSummonSkeletonsGT", RustKingSoldier, count: 3, cooldown: 3 /* GEPL; was 20 */).Triggered(),
                ],
            },
        ],
        KillFlags = ["TreeOfSoulsRedValeBossSlain"],
    };

    // ---- The Rotten Druid (G1_6 Grim Tangle level 6; G1_10 Root Hollow level 15). ----
    public const string RottenDruid = "Metadata/Monsters/BeehiveBehemoth/FungusBehemoth";
    public const string RottenVine = "Metadata/Monsters/BeehiveBehemoth/FungusBehemothVine";

    internal static BossScriptPoe2 RottenDruidByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 1 },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        Adds = [(RottenVine, 6)],
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("MeleeAtAnimationSpeedUnique", weight: 3),
                    // Three mortars at the player's feet.
                    BossMovePoe2.Circle("MMSFungusBehemothProjectile", radiusCells: 6, delaySeconds: 1.3, weight: 3, at: BossAim.Target).Tune(min: 12, hits: 3, every: 0.2).Spell(4.75),
                    BossMovePoe2.Circle("EASFungusBehemothBarrage", radiusCells: 6, delaySeconds: 1.0, weight: 1, cooldown: 12, at: BossAim.Target).Tune(hits: 5, every: 0.3).Spell(4.75),
                    // Rock Smash: the boulder thrown (×3.5, unavoidable by dodge roll per the data, a dodge cue in game).
                    BossMovePoe2.Circle("GPSFungusBehemothTreeTrunk", radiusCells: 10, delaySeconds: 2.0, weight: 1, cooldown: 25, at: BossAim.Target, damageMore: 3.5),
                    // Fungal slam around himself.
                    BossMovePoe2.Circle("FungusBehemothWarpEnemiesToSwamp", radiusCells: 26, delaySeconds: 1.8, weight: 1, cooldown: 20, at: BossAim.Self),
                    BossMovePoe2.Summon("SSMFungusBehemothVine", RottenVine, count: 3, cooldown: 16),
                ],
            },
        ],
    };

    // ---- Lachlann of Endless Lament (G1_7 Cemetery, level 7). ----
    public const string Lachlann = "Metadata/Monsters/BitterGuy/BitterGuyBoss";
    public const string LachlannWife = "Metadata/Monsters/BitterGuy/BitterGuyWifeChasingDaemon";
    public const string LachlannSurge = "Metadata/Monsters/BitterGuy/BitterGuyWifeSurge";

    internal static BossScriptPoe2 LachlannByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 1.5 },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        Adds = [(LachlannWife, 2), (LachlannSurge, 3)],
        OnAggro = (b, now) => b.SetState("fight", 1),
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("BitterGuyMelee", weight: 4),
                    BossMovePoe2.Melee("BitterGuySweepMelee", weight: 2),
                    // Sword slam in front, then behind.
                    BossMovePoe2.Circle("BitterGuySlam", radiusCells: 12, delaySeconds: 1.0, weight: 2, cooldown: 7, at: BossAim.Ahead),
                    // Earthquake: the 60° cone of upturned earth, 3–5 waves.
                    BossMovePoe2.Cone("BitterGuyBrutusSlam", rangeCells: 50, halfAngle: 30, delaySeconds: 1.6, weight: 1, cooldown: 20),
                    // Spirit burrow: the ghost that chases the player.
                    BossMovePoe2.Summon("BitterGuySummonWife", LachlannWife, count: 1, cooldown: 30),
                    // The surge: she flies through the player's place once and is gone (Poe2MonsterSkills.OneAction), so he calls her again.
                    BossMovePoe2.Summon("BitterGuySummonSwarm", LachlannSurge, count: 1, cooldown: 20) with { WholeGroup = true },
                ],
            },
        ],
        KillFlags = ["BitterGuyDestroyed"],
    };

    // ---- Draven, the Eternal Praetor (G1_8, level 8); souls at 90 %. ----
    public const string Draven = "Metadata/Monsters/HusbandMonster/HusbandMonster";
    public const string DravenApparition = "Metadata/Monsters/HusbandMonster/HusbandMonsterApparition";
    public const string AsiniaApparition = "Metadata/Monsters/WifeMonster/WifeMonsterApparition_";

    internal static BossScriptPoe2 DravenByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 1.5 },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        Adds = [(AsiniaApparition, 1)],
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = DravenMoves(false) },
            // The souls come from 90 % on (a guide: poe-vault); what else he gains later: BossAttackStepsPoe2.
            new BossPhasePoe2("spirits", EnterBelow: 0.9)
            {
                States = [("spirits", 1)],
                Moves = DravenMoves(true),
            },
        ],
        KillFlags = ["BitterGuyHusbandDefeated"],
    };

    static BossMovePoe2[] DravenMoves(bool spirits) =>
    [
        BossMovePoe2.Melee("MeleeAtAnimationSpeedBoss", weight: 4),
        BossMovePoe2.Melee("HusbandMonsterComboAttack", weight: 1, cooldown: 9),
        // Soul-rending slash: the sweep firing projectiles.
        BossMovePoe2.Cone("HusbandMonsterCleave", rangeCells: 35, halfAngle: 45, delaySeconds: 0.9, weight: 2, cooldown: 7),
        // Perishing sunder: a spear that leaves a wall of fire, and a second one that drives it to the sides.
        BossMovePoe2.Custom(BlazingLance, FireWake, weight: 1, cooldown: 13.5, maxCells: 50).PerContact(),
        // The dash (dash_attack_to_target, ShadowDash = dash_slice_01: leave_ground 766, hit_ground 934 ms): 46 to 64 cells
        // (leap_slam_minimum_distance, skill_maximum_travel_distance), 11 short of the player (walk_emerge_extra_distance
        // −11); the hit along its course when it lands.
        BossMovePoe2.Line("DTTHusbandDash", lengthCells: 46, widthCells: 5, delaySeconds: 0.6, weight: 1, cooldown: 6).Tune(min: 20).Body(),
        .. spirits ? (BossMovePoe2[])[
            BossMovePoe2.Cone("HusbandMonsterCleaveEmpowered", rangeCells: 40, halfAngle: 55, delaySeconds: 1.0, weight: 2, cooldown: 9),
            BossMovePoe2.Summon("EASHusbandCallSpirits", AsiniaApparition, count: 1, cooldown: 25),
        ] : [],
    ];

    // ---- Asinia, the Praetor's Consort (G1_9, level 8); souls at 90 %. ----
    public const string Asinia = "Metadata/Monsters/WifeMonster/WifeMonster";
    public const string BoneWall = "Metadata/Monsters/WifeMonster/WifeMonsterBoneWall";

    internal static BossScriptPoe2 AsiniaByGuides => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 1.5 },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        Adds = [(DravenApparition, 1), (BoneWall, 38)],   // GeometryTrigger 511: 38 pieces a cage
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = AsiniaMoves(false) },
            // The souls come from 90 % on (a guide: poe-vault); what else he gains later: BossAttackStepsPoe2.
            new BossPhasePoe2("spirits", EnterBelow: 0.9)
            {
                States = [("spirits", 1)],
                Moves = AsiniaMoves(true),
            },
        ],
        KillFlags = ["BitterGuyWifeDefeated"],
    };

    /// <summary>How long a bone cage stands when nobody breaks it: ours, no data gives an end (WifeMonster/BoneWall.ot has none); it is gone before the next
    /// one, 20 s after it.</summary>
    public const double CageSeconds = 10;

    /// <summary>A piece of a bone cage: it blocks the way in the client (its .ot: Positioned blocking), can be broken, and does nothing itself.</summary>
    internal static IEnumerable<byte[]> StandWall(BossContextPoe2 b, BossMoveCastPoe2 cast, int k, double now) => StandWall(b, cast, k, now, CageSeconds);

    static IEnumerable<byte[]> StandWall(BossContextPoe2 b, BossMoveCastPoe2 cast, int k, double now, double stands)
    {
        double rise = b.KeySeconds(k, "Emerge") ?? InstanceSessionPoe2.BasicActionSeconds;
        b.MonsterBusy(k, now + stands + 1);
        b.Schedule(now + stands, t => b.KeepBack(k, t));
        return b.BasicAction(k, "Emerge", now, rise);
    }

    // A move whose trigger raises a cage of these pieces round the player, besides the hit it has (the storm in the cage).
    static BossMovePoe2 Caging(this BossMovePoe2 m, string wall)
    {
        var strikes = m.Use;
        return m with
        {
            Shape = BossShape.Nothing,
            Use = (b, cast) => [.. TriggeredParts(b, cast, m.Effect ?? m.Name, 0, null, wall, StandWall) ?? [],
                .. strikes is { } own ? own(b, cast) : SpellHits(b, cast, m, cast.Damage)],
        };
    }

    static BossMovePoe2[] AsiniaMoves(bool spirits) =>
    [
        BossMovePoe2.Melee("MeleeAtAnimationSpeedUnique", weight: 4),
        BossMovePoe2.Melee("WifeMonsterComboAttack", weight: 1, cooldown: 5),
        // At range: the cone of ground upheaval.
        BossMovePoe2.Cone("GSWifeMonsterBoneCone", rangeCells: 30, halfAngle: 22.5, delaySeconds: 1.0, weight: 2, cooldown: 10).Tune(min: 12).Spell(7.0),
        // Death runes: three quick circles under the player, the fourth later and larger.
        BossMovePoe2.Circle("EASWifeMonsterDelayedBlast", radiusCells: 8, delaySeconds: 1.2, weight: 1, cooldown: 16, at: BossAim.Target).Tune(hits: 3, every: 0.5).Spell(8.0) with { Shown = "GSWifeMonsterDelayedBlastLarge" },
        // Flicker strike: behind the player, slows 30 % for 5 s, slashes.
        BossMovePoe2.Melee("EASWifeMonsterBodySwap", weight: 1, cooldown: 8.5),
        // GeometryTrigger 507 → MMSWifeMonsterSpiritMortar: thirty mortars over 1.2 s from explode_01's first contact
        // (2500 ms), at random turns round her 6 to 72 cells out (exponent 1.25); the client fires each from 0x1f9.
        BossMovePoe2.Circle("GTWifeMonsterUnstableProj", radiusCells: 6, delaySeconds: 1.4, weight: 1, cooldown: 13, at: BossAim.Target).Tune(hits: 3, every: 0.3)
            .Triggered(radiusCells: 6),
        .. spirits ? (BossMovePoe2[])[
            // Bone storm: a wall round the player, then spears.
            BossMovePoe2.Circle("GTWifeMonsterBoneWall", radiusCells: 9, delaySeconds: 2.5, weight: 1, cooldown: 20, at: BossAim.Target).Spell(8.0).Caging(BoneWall),
            BossMovePoe2.Summon("EASWifeSummon90", DravenApparition, count: 1, cooldown: 25),
        ] : [],
    ];

    // ---- The Crowbell (G1_11 Hunting Grounds, level 10): rage at 85 %, the bell at 50 %. ----
    public const string Crowbell = "Metadata/Monsters/CrowBell/CrowBellBoss_";

    public static BossScriptPoe2 CrowbellScript => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 45, Seconds = 1.5, StartStates = [("hiddenz", 1)] },
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        OnAggro = (b, now) => b.SetState("hiddenz", 0),
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("CrowbellMeleeSwipe", weight: 3),
                    BossMovePoe2.Melee("CrowbellMeleeSlash", weight: 2),
                    BossMovePoe2.Melee("CrowbellMeleeCombo", weight: 1),
                    // Two slams at the events of groundslam_01 (0.803 and 1.267 s; recorded 2026-12-27 with the old 1.0 and 1.6 s: hits 0.2 and 0.3 s
                    // after the fists). Which part belongs to which event is inferred from the names.
                    BossMovePoe2.Circle("CrowbellDoubleSlamEAA", radiusCells: 12, delaySeconds: 0.803, weight: 2, cooldown: 7.5, at: BossAim.Ahead)
                        .Striking(false,
                            new BossPartPoe2("CrowbellDoubleSlamTriggerGA1", "geotrigger1") { Drawn = true },
                            new BossPartPoe2("CrowbellDoubleSlamTriggerGA2", "geotrigger2") { Drawn = true }),
                    // dash_to_target, LeapSlam = leapslam_01 (leave_ground 736, hit_ground 1306 ms), 7 cells short of the
                    // player (walk_emerge_extra_distance −7): the hit where he lands.
                    BossMovePoe2.Circle("DTTCrowbellLeapSlam", radiusCells: 12, delaySeconds: 1.367 /* the clip's "impact" */, weight: 1, cooldown: 5, at: BossAim.Target, damageMore: 1.5 /* GACrowbellLeapSlamImpact; 3.0 is the leap_slam's CrowbellLeapSlamTriggerGA */).Tune(min: 15).Body(),
                    BossMovePoe2.Line("CrowbellSlamWaveEAA", lengthCells: 35, widthCells: 5, delaySeconds: 1.0, weight: 1, cooldown: 7.5, damageMore: 1.3 /* CrowbellSlamWave */),
                ],
            },
            // He rages (a guide, poe-vault: from 85 % until he takes his bell). The client has it: CrowBell.act's stance2 "enrage, no bell" with its own swings,
            // slams and leap, entered with enrage_01 (ChangeToStance2, 2 s), the state "enrage" of CrowBell.ot, and skills of its own that hit harder ("deals
            // more damage"). Not made: his run to the next part of the arena at the same moment.
            new BossPhasePoe2("rage", EnterBelow: 0.85)
            {
                EnterBasicAction = "ChangeToStance2",
                States = [("enrage", 1)],
                Moves = 
                [
                    // The multipliers are the data's (BaseMultiplier 2500: 1.25; the leap's 13500: 2.35, its area half as wide again).
                    BossMovePoe2.Melee("CrowbellMeleeSwipeEnraged", weight: 3),
                    BossMovePoe2.Melee("CrowbellMeleeSlashEnraged", weight: 2),
                    BossMovePoe2.Melee("CrowbellMeleeComboEnraged", weight: 1),
                    // "Repeatedly hits the ground in front" (maxroll): five slams at the events of enraged_groundslam_01 (1.734, 2.216, 2.674, 3.121 and
                    // 3.6 s; the clip GroundSlam plays in stance2). It has no contact, so two hits came at 1.0 and 1.6 s, before the first slam was seen (recorded 2026-12-27).
                    BossMovePoe2.Circle("CrowbellDoubleSlamEAAEnraged", radiusCells: 12, delaySeconds: 1.734, weight: 2, cooldown: 15, at: BossAim.Ahead)
                        .Striking(false,
                            new BossPartPoe2("CrowbellDoubleSlamTriggerGA1Enraged", "geotrigger1") { Drawn = true },
                            new BossPartPoe2("CrowbellDoubleSlamTriggerGA2Enraged", "geotrigger2") { Drawn = true }),
                    BossMovePoe2.Circle("DTTCrowbellLeapSlamEnraged", radiusCells: 18, delaySeconds: 1.367 /* the clip's "impact" */, weight: 1, cooldown: 5, at: BossAim.Target, damageMore: 2.35 /* GACrowbellLeapSlamImpactEnraged */).Tune(min: 15).Body(),
                    BossMovePoe2.Line("CrowbellSlamWaveEAA", lengthCells: 35, widthCells: 5, delaySeconds: 1.0, weight: 1, cooldown: 7.5, damageMore: 1.3 /* CrowbellSlamWave */),
                ],
            },
            // The bell (50 % by the wiki, 45 % by poe-vault): CrowBell.act's stance3 ("no enrage, with bell"; ChangeToStance3 = grabbing_bell_01)
            // holds the bell's clips (OffMelee bell_attack_02, Flurry bell_combo_01, GroundSlam bell_attack_01, the bell
            // charge, GlacialHammer bell_ultimate_01); stance2 is the rage before it. with_bell 1 attaches the bell (CrowBell.ot).
            new BossPhasePoe2("bell", EnterBelow: 0.5)
            {
                EnterBasicAction = "ChangeToStance3",
                States = [("enrage", 0), ("with_bell", 1)],
                UntargetableSeconds = 2,
                Moves =
                [
                    BossMovePoe2.Melee("CrowbellMeleeBellSwipe", weight: 3),
                    BossMovePoe2.Melee("CrowbellMeleeBellCombo", weight: 1),
                    // Overhead sunder with the bell, in a line.
                    BossMovePoe2.Line("CrowbellBellSlamEAA", lengthCells: 30, widthCells: 6, delaySeconds: 1.1, weight: 2, cooldown: 6, damageMore: 1.8 /* TriggerGA1 1.5, GA2 2.1: their mean */).Tune(hits: 2, every: 0.5),
                    BossMovePoe2.Line("CrowbellBellCharge", lengthCells: 80, widthCells: 6, delaySeconds: 0, weight: 1, cooldown: 8, damageMore: 1.4 /* CrowbellBellChargeTriggerGA */).Tune(min: 15).Body(),
                    // Bell swing: twice around him, at the contacts of bell_ultimate_01 (1.602 and 2.601 s).
                    BossMovePoe2.Circle("CrowbellBellWhirlEAA", radiusCells: 16, delaySeconds: 1.602, weight: 1, cooldown: 14, at: BossAim.Self).Tune(hits: 2, every: 0.999),
                ],
            },
        ],
        KillFlags = ["EinharCrowbellSlain"],
    };

    /// <summary>The Crowbell where the level has his three arenas (InstanceSessionPoe2.CrowbellCourse.cs changes his phases, not these thresholds). Each
    /// weight is how often he used the attack in the 49 of two fights recorded on the official server (28 Dec, 1.0.1), each distance the farthest it began
    /// from; the parts and their times are his clips' events, which part is which event is recorded. He never leapt or charged there, though she
    /// stood up to 60 cells off, and brought SlamWave only in his rage. The cooldowns are the data's; no use in the recording came sooner.</summary>
    public static BossScriptPoe2 CrowbellArenaScript => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = InstanceSessionPoe2.CrowbellRisesCells, StartStates = [("hiddenz", 1)] },
        WalksToMoves = true, ByOrder = true,
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("CrowbellMeleeSlash", weight: 6),
                    BossMovePoe2.Melee("CrowbellMeleeSwipe", weight: 4),
                    BossMovePoe2.Melee("CrowbellMeleeCombo", weight: 2),
                    BossMovePoe2.Circle("CrowbellDoubleSlamEAA", radiusCells: 25, delaySeconds: 0.803, weight: 4, cooldown: 7.5, maxCells: 26)
                        .Striking(false, Part("CrowbellDoubleSlamTriggerGA1", "geotrigger1"), Part("CrowbellDoubleSlamTriggerGA2", "geotrigger2")),
                ],
            },
            new BossPhasePoe2("rage", EnterBelow: 0.85)
            {
                Moves =
                [
                    BossMovePoe2.Melee("CrowbellMeleeSwipeEnraged", weight: 7),
                    BossMovePoe2.Melee("CrowbellMeleeComboEnraged", weight: 4),
                    BossMovePoe2.Melee("CrowbellMeleeSlashEnraged", weight: 3),
                    BossMovePoe2.Circle("CrowbellSlamWaveEAA", radiusCells: 25, delaySeconds: 1.009, weight: 3, cooldown: 7.5, maxCells: 32)
                        .Striking(false, Part("CrowbellLeapSlamTriggerGA", "geotrigger")),
                    // Five blows, each with both parts.
                    BossMovePoe2.Circle("CrowbellDoubleSlamEAAEnraged", radiusCells: 15, delaySeconds: 1.734, weight: 2, cooldown: 15, maxCells: 39)
                        .Striking(false,
                            Part("CrowbellDoubleSlamTriggerGA2", "geotrigger1"), Part("CrowbellSlamWave", "geotrigger1"),
                            Part("CrowbellDoubleSlamTriggerGA2", "geotrigger2"), Part("CrowbellSlamWave", "geotrigger2")),
                ],
            },
            new BossPhasePoe2("bell", EnterBelow: 0.45)
            {
                Moves =
                [
                    BossMovePoe2.Melee("CrowbellMeleeBellSwipe", weight: 3),
                    BossMovePoe2.Melee("CrowbellMeleeBellCombo", weight: 4)
                        .Striking(true, Part("CrowbellBellSlamTriggerGA1", "geotrigger"), Part("CrowbellBellSlamTriggerGA2", "geotrigger")),
                    // The bell's one blow, 23.5 cells before him.
                    BossMovePoe2.Circle("CrowbellBellSlamEAA", radiusCells: 19, delaySeconds: 0.9, weight: 5, maxCells: 29)
                        .Striking(false, Part("CrowbellBellSlamTriggerGA1", "geotrigger"), Part("CrowbellBellSlamTriggerGA2", "geotrigger")),
                    BossMovePoe2.Circle("CrowbellBellWhirlEAA", radiusCells: 16, delaySeconds: 1.602, weight: 2, cooldown: 14, at: BossAim.Self).Tune(hits: 2, every: 0.999),
                ],
            },
        ],
        KillFlags = ["EinharCrowbellSlain"],
    };

    private static BossPartPoe2 Part(string effect, string at) => new(effect, at) { Drawn = true };

    // ---- The King in the Mists (G1_12 Freythorn, level 11): phase 2 at 25 % (maxroll) as the treant. ----
    public const string KingInTheMists = "Metadata/Monsters/VoodooKing/VoodooKingBoss2";
    public const string KingInTheMistsTreant = "Metadata/Monsters/VoodooKing/VoodooKingBoss3";
    public const string AfflictionTotem = "Metadata/Monsters/Totems/DarkEffigyTotemKingInTheMists";

    public static BossScriptPoe2 KingInTheMistsScript => new()
    {
        // VoodooKingBoss2.ot: emerge 0 hides him (DisableRendering), 1 shows him. He is created in stance2; his
        // ChangeToStance1 at the start of the fight is teleport_in_01.
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 2 },
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(AfflictionTotem, 3)],
        OnAggro = (b, now) => b.SetState("emerge", 1),
        NextVariety = KingInTheMistsTreant,
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Projectile("MPSVoodooKing2SpellProjectile", weight: 4).Spell(4.5),
                    // Thorngrip: the purple vine cone.
                    BossMovePoe2.Cone("GTVoodooKingVineCascade", rangeCells: 35, halfAngle: 25, delaySeconds: 1.2, weight: 2, cooldown: 10, damageMore: 0.75 /* GAVoodooKingVineCascadeSmall */) with { Shown = "GAVoodooKingVineCascadeSmall" },
                    BossMovePoe2.Circle("GAVoodooKingVineSlam", radiusCells: 14, delaySeconds: 1.3, weight: 1, cooldown: 15, at: BossAim.Self, maxCells: 20),
                    BossMovePoe2.Summon("EASVoodooKingSummonEffigy", AfflictionTotem, count: 1, cooldown: 25),
                    // VoodooKingTeleport (teleport_no_los, ActionTypes Teleport, cd 8 s; Teleport = teleport_01, contact
                    // 704 ms): the client puts him 15 cells from her (BossBodyMovesPoe2.TeleportCell). When he uses it is ours: she is within 20.
                    BossMovePoe2.Custom("VoodooKingTeleport", (b, cast) => [], weight: 1, cooldown: 8, maxCells: 20)
                        .Body(),
                ],
            },
            // At 25 % (maxroll) he turns into the treant (a full bar of its own): his EASVoodooKingBecomeATree (Boss2's
            // SpellAreaOfEffectChaos = morph_01, 10466 ms; his .ot plays TheKingInTheMists_TransformIntoTreantRandom on its
            // start) while the treant wakes with its Emerge, the same morph_01 (10466 ms) on VoodooKingBoss3.ao: the two
            // clips start together. His clip has one event, unhighlightable (4923 ms): there he goes (inferred), hidden by the
            // emerge 0 his .ot has. (bb_visible and bb_collidable of BossBase.ot do nothing for him: they need its
            // use_shared_skill_events, which his type does not set.)
            new BossPhasePoe2("transform", EnterBelow: 0.25)
            {
                UntargetableSeconds = 3,
                OnEnter = (b, now) => Transform(b, now, KingInTheMistsTreant, "EASVoodooKingBecomeATree",
                    atStart: [], atRemove: [("emerge", 0)], removeEvent: "unhighlightable"),
                Moves = [],
            },
        ],
    };

    public static BossScriptPoe2 KingInTheMistsTreantScript => new()
    {
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(AfflictionTotem, 3)],
        Phases =
        [
            new BossPhasePoe2("treant", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Projectile("MPSVoodooKing3SpellProjectile", weight: 4).Spell(3.05),
                    BossMovePoe2.Circle("GAVoodooKingVineSlam", radiusCells: 14, delaySeconds: 1.3, weight: 2, cooldown: 15, at: BossAim.Self, maxCells: 20),
                    // Explosive spore: a fast orb exploding after a delay.
                    BossMovePoe2.Circle("GPSVoodooKingBugBomb", radiusCells: 12, delaySeconds: 2.0, weight: 1, cooldown: 20, at: BossAim.Target).Spell(18.75),
                    BossMovePoe2.Summon("EASVoodooKingSummonDeathAuraEffigy", AfflictionTotem, count: 1, cooldown: 15),
                ],
            },
        ],
        KillFlags = ["CanopyQuestBossDefeated"],
    };

    /// <summary>
    /// A transformation into the fight's next variety while this one is alive (Count Geonor at 33 %, the King in the
    /// Mists at 25 %): its bar goes and <paramref name="atStart"/> is set; it plays its own transform action
    /// (<paramref name="effect"/>: the skill whose clip is the transformation, when it has it) and the next variety
    /// (pre-placed dormant from <see cref="BossScriptPoe2.NextVariety"/>) wakes at its cell at the same moment with its
    /// Emerge (a full bar of its own; busy for its Emerge clip, <see cref="InstanceSessionPoe2.EmergeSeconds"/>): the two
    /// clips share their name and timing (Geonor's transform_to_corrupted_wolf_01 <c>remove_me</c> at 3434 ms against
    /// the wolf's root move at 3433 ms). <paramref name="atRemove"/> (the states its .ot hides it with: Geonor's
    /// <c>removed</c>, which removes his collision and rendering) are set at the action clip's <paramref name="removeEvent"/> event
    /// (a <paramref name="basicAction"/>'s when the phase starts with one as the change), else at once, and then its object goes
    /// (<see cref="BossContextPoe2.Leave"/>), so the client aims at the next form; one without such states stays. The old form
    /// takes no damage and decides nothing from then on. The kill flag is the next variety's (G1_15BaronBossKilled is the Putrid Wolf's
    /// MonsterVarieties Questflag).
    /// </summary>
    public static IEnumerable<byte[]> Transform(BossContextPoe2 b, double now, string next, string? effect,
        (string State, int Value)[] atStart, (string State, int Value)[] atRemove, string removeEvent = RemoveEvent, string? basicAction = null)
    {
        // BossBase.ot hides the bar on disable_life_bar 1 and has no handler for boss_life_bar 0: with 0 alone the client
        // showed Geonor's bar beside the wolf's (live, build 27491293).
        var sent = new List<byte[]>([.. b.SetState("boss_life_bar", 0), .. b.SetState("disable_life_bar", 1)]);
        foreach (var (state, value) in atStart) sent.AddRange(b.SetState(state, value));
        if (effect is not null && b.SkillData(effect) is not null) sent.AddRange(b.Action(effect, b.Cell(now), now, TransformedSeconds));
        b.Untargetable(double.PositiveInfinity, now);   // for good (MeetsShots)
        b.Busy(now + TransformedSeconds);
        sent.AddRange(b.HandOver(now, next));
        var events = effect is not null ? b.SkillEventSeconds(effect, removeEvent) : basicAction is not null ? b.KeyEventSeconds(basicAction, removeEvent) : null;
        double? remove = events is [var r, ..] ? r : null;
        if (atRemove.Length == 0) return sent;
        if (remove is double at && at > 0) b.Schedule(now + at, Remove);
        else sent.AddRange(Remove(now));
        return sent;

        List<byte[]> Remove(double t) => [.. atRemove.SelectMany(s => b.SetState(s.State, s.Value)), .. b.Leave(t)];
    }

    /// <summary>The event of a transform clip at which the old form goes (BaronPhase2.ao transform_to_corrupted_wolf_01:
    /// <c>remove_me</c> 3434 ms).</summary>
    public const string RemoveEvent = "remove_me";

    /// <summary>How long a transformed form stays out of the fight: for good.</summary>
    public const double TransformedSeconds = 1e9;

    // ---- The Executioner (G1_13_2 Ogham Village, level 13). ----
    public const string Executioner = "Metadata/Monsters/GuillotineExecutioner/GuillotineExecutioner";
    public const string ExecutionerMinionAxe = "Metadata/Monsters/Mercenary/Infected/InfectedMercenaryAxeShieldExecutionerMinion";
    public const string ExecutionerMinionCrossbow = "Metadata/Monsters/Mercenary/Infected/InfectedMercenaryCrossbowExecutionerMinion";

    public const string ExecutionerMinionAxes = "Metadata/Monsters/Mercenary/Infected/InfectedMercenaryAxeAxeExecutionerMinion";

    /// <summary>As recorded on the official server (BossesAct1.Executioner.cs), or the script from the guides.</summary>
    public static BossScriptPoe2 ExecutionerScript => ExecutionerRecordedPoe2.Enabled ? ExecutionerRecorded : ExecutionerByGuides;

    internal static BossScriptPoe2 ExecutionerByGuides => new()
    {
        // BossBase.ot, Life on_death: with these at 1 the client deletes the arena's hide_teleports sector, and the gate to the Manor
        // shows. Sent unset (0) it did not, on two kills; set, the gate had its name and was clicked (live 2026-12-29).
        FixedStates = BossScriptPoe2.EndsArenaSector(),
        Intro = new BossIntroPoe2 { TriggerCells = 45, Seconds = 2 },
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(ExecutionerMinionAxe, 6), (ExecutionerMinionCrossbow, 4)],
        OnAggro = (b, now) => b.SetState("awakened", 1),
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = ExecutionerMoves(false) },
            // "I grow impatient!": no source gives the number; ours 50 %. GuillotineExecutioner.act has no two-handed stance:
            // its stance2 is the pre-emerge stance he is created in (emerge_idle_01, ChangeToStance1 = emerge_01) and stance3
            // the leap slam's end. EASExecutionerChangeTo2h (WeaponBuff = 1h_to_2h_taunt_01) is left out, as a leftover of a phase with two hands that
            // the fight no longer has (inferred): his ACT names none of the rig's 2h clips, so he would go on with one hand, and none for GAExecutioner2H
            // (WeaponAreaOfEffect); his phase line is on another clip (.ot on_1h_to_2h, which the ACT does not name either); and in the client the axe
            // hung 1 to 3 m beside him for as long as this clip ran (our client, 2026-12-27).
            new BossPhasePoe2("impatient", EnterBelow: 0.5)
            {
                EnterBasicAction = BossPhasePoe2.NoBasicAction,
                Moves = ExecutionerMoves(true),
            },
        ],
        KillFlags = ["ExecutionerSlain"],
    };

    static BossMovePoe2[] ExecutionerMoves(bool impatient) =>
    [
        BossMovePoe2.Melee("MAASExecutionerBoss", weight: 4),
        BossMovePoe2.Melee("MAASExecutionerBossShortRange", weight: 2),
        // Sunder: a line of ground in front. GAExecutionerSlam (+230 %): 55 × 20 cells from the axe's strike 25 ahead; the
        // axe's own impact covers the way there.
        BossMovePoe2.Line("MAASExecutionerBossTriggerSlam", lengthCells: 80, widthCells: 10, delaySeconds: 1.332, weight: 2, cooldown: 8, damageMore: 3.3).Tune(max: 60),
        // Execution sentence: the axe glows red, then a large explosion.
        BossMovePoe2.Circle("GAExecutionerMegaSlam", radiusCells: 22, delaySeconds: 2.968, weight: 1, cooldown: 12, at: BossAim.Ahead),
        // Guillotine: from the sky on the player. 1h_execute_01 has no contact: its "bonk" at 3.146 s; GAExecutionerGuillitineDrop's circle.
        BossMovePoe2.Circle("EASExecutionerGuillotineDrop", radiusCells: 30, delaySeconds: 3.146, weight: 1, cooldown: 20, at: BossAim.Target, damageMore: 4.5),
        // The leap: GAExecutionerSlamAxeImpact (+100 %, a circle of 20), once, as he comes down. That it is the leap's is inferred: by its
        // name, and his sister boss Valen's leap triggers the same pair (…LeapSlamAxe, …LeapSlamImpact).
        BossMovePoe2.Circle("EAAExecutionerLeapSlam", radiusCells: 20, delaySeconds: 2.378, weight: 1, cooldown: 8, at: BossAim.Target, damageMore: 2.0).Tune(min: 15),
        BossMovePoe2.Summon("EAAExecutionerSummonTaunt", ExecutionerMinionAxe, count: impatient ? 3 : 2, cooldown: 9),
        // Never ExecutionerChannelledSlam (supercharged_slam, action class ChannelledSlam): it CRASHES the client. The class's start
        // (0x1417b01a0) takes the "contact" event of the clip that ends the channel and reads its position without a null check
        // (0x1420fe9af). The skill has no Animation, so there is no such clip, whatever his ACT or stance (Poe2ActionStart.ReadsOneContact).
        // A leftover of the data (inferred: the client cannot play it): his charged slam is GAExecutionerMegaSlam (GroundSlam = 1h_charge_up_slam_01).
    ];

    // ---- Candlemass, the Living Rite (G1_15 Ogham Manor, level 15). ----
    public const string Candlemass = "Metadata/Monsters/Gargoyle/GargoyleBoss/ManorGargoyleBoss";

    public static BossScriptPoe2 CandlemassScript => new()
    {
        Intro = new BossIntroPoe2 { TriggerCells = 45, Seconds = 1.5 },
        Arena = new BossArenaPoe2 { RadiusCells = 75, ResetAfterSeconds = 8 },
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("MeleeAtAnimationSpeedFire", weight: 4),
                    BossMovePoe2.Cone("MAASManorGargoyleSweep", rangeCells: 25, halfAngle: 70, delaySeconds: 0.9, weight: 1, cooldown: 10),
                    // Flame slash: a fake-out, then the slash's fireball.
                    BossMovePoe2.Line("MAASManorGargoyleCleave", lengthCells: 35, widthCells: 6, delaySeconds: 1.4, weight: 1, cooldown: 10),
                    BossMovePoe2.Circle("DTTManorGargoyleLeapSlam", radiusCells: 14, delaySeconds: 1.2, weight: 1, cooldown: 13, at: BossAim.Target, damageMore: 2.5).Tune(min: 15) with { Shown = "GAManorGargoyleLeapImpact" },
                    // Flame breath tracking the player.
                    BossMovePoe2.Cone("EASManorGargoyleFlameBreath", rangeCells: 30, halfAngle: 20, delaySeconds: 0.8, weight: 1, cooldown: 16).Tune(hits: 6, every: 0.33).Spell(1.2),
                    // Candle mortar: volleys of fireballs from his back.
                    // GeometryTrigger 500 → MMSManorGargoyleCandleProjectile: at each of crouch_forward_01's twenty
                    // contacts four candles on a 140 × 100-cell rectangle centred on the player (a line along target −
                    // caster, centred by +0x87; the distance value's square root), each moved up to √15 cells (the
                    // jitter); the client fires each from 0x1f9 and it hits where it lands.
                    BossMovePoe2.Circle("GTManorGargoyleProjectileBarrage", radiusCells: 7, delaySeconds: 1.6, weight: 1, cooldown: 22.5, at: BossAim.Target).Tune(hits: 5, every: 0.5).Spell(5.0)
                        .Triggered(radiusCells: 7, spell: 5.0),
                ],
            },
        ],
    };

    // ---- Count Geonor (G1_15 Ogham Manor, level 15) → Geonor, the Putrid Wolf at 50 % (web:poe2wiki.net/wiki/Count_Geonor). ----
    public const string Geonor = "Metadata/Monsters/Baron/BaronBossHumanForm";
    public const string PutridWolf = "Metadata/Monsters/Baron/BaronBossCorruptedWolfForm";
    public const string GeonorMap = "Metadata/Monsters/Baron/BaronBossHumanFormMap";
    public const string PutridWolfMap = "Metadata/Monsters/Baron/BaronBossCorruptedWolfFormMap";
    public const string CourtWerewolf = "Metadata/Monsters/Baron/BaronWerewolfSummon";
    public const string TendrilProwler = "Metadata/Monsters/Baron/BaronWerewolfProwlerSummon";

    public static BossScriptPoe2 GeonorScript => new()
    {
        // His fight starts as every BossBase boss's: with BossBase.ot's starting effect CTS1BossFightStart (Actor
        // leveled_starting_effects; GrantedEffects 2735, bosses.json's "starting" skill after his 35 MonsterVarieties
        // effects, so it is in his Actor list). BaronHumanForm.ot's client Actor plays his intro line on it:
        // on_effect_start_CTS1BossFightStart = { QueueTextAudio( Count_NoNooseThisTime, …, 0, 0, 977, 400 );
        // PlayCharacterAudioEvent( IronCountRemoveHeadReply ); }. BossIntroStanceChange sends it only for a variety created
        // in stance n > 1 (MonsterVarieties Stance), and his Stance is "" (row 1542), so his script names it. His ACT does
        // have the pre-fight stance2 (Idle sit_idle_01, ChangeToStance1 = emerge_01, 7066 ms in Human_Phase2/rig.amd) and his
        // .ot tests GetStance() == 'stance2' "pre emerge"; what puts him in stance2 is not in the client files (BossBase's
        // introsequence is server-side), so he is created standing and emerge_01 is not played: the 3 s are ours.
        Intro = new BossIntroPoe2
        {
            TriggerCells = 45, Effect = InstanceSessionPoe2.IntroStanceEffect, Seconds = 3, StartStates = [("sitting", 1)],
        },
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(CourtWerewolf, 6), (TendrilProwler, 2)],
        NextVariety = PutridWolf,
        CheckpointStates = ["seen_intro", "seen_phase_change"],
        // BaronHumanForm.ot: "different pairs of dialogue have different timings, so need to have a state that is set at the
        // start of the fight to decide which pair to use": transform_dialogue_option 1 picks the A pair, else the B pair.
        // Which one GGG's server picks is not in the client: an even draw (ours).
        OnAggro = (b, now) => [.. b.SetState("sitting", 0), .. b.SetState("seen_intro", 1),
            .. b.SetState("transform_dialogue_option", 1 + b.Random.Next(2))],
        Phases =
        [
            // His human form plays only the keys of BaronHumanForm.act (Melee, ChargeStart/Charge/ChargeEnd,
            // SpellAreaOfEffectFire ice_stab_01, SpellAreaOfEffectCold ice_lacerate_01, SpellBuff*, SpellAreaOfEffectChaos).
            // His wolf-form skills (EASBaronWolfLeapMid Flurry, EAABaronWolfBloodTeleSlam Teleport, EAABaronWolfBloodBallDash
            // SpellAreaOfEffect, EASBaronWolfWerewolfSummon SummonMinion, the DTTBaronWolfBloodPortal DodgeLeft/Right) are
            // keys of BaronHumanFormWolf.act only, the form MonsterShapeShift Id 7 turns him into (BaronBossHumanForm →
            // BaronBossHumanFormWolf) through his `transform` skills (BaronBossShapeShiftToWolf / FromWolf, ActionTypes
            // Transform): sent in human form they play no clip of theirs. The shapeshift itself is not built (what the
            // Transform action needs is not decoded; docs/poe2-act1-bosses.md).
            new BossPhasePoe2("count", EnterBelow: 1.0)
            {
                Moves =
                [
                    BossMovePoe2.Melee("MeleeAtAnimationSpeedBoss", weight: 4),
                    // Impaling Charge: sword-first charge (TableCharge: its run is not decoded, a line hit; length, width
                    // and time ours). "If he misses, he will follow up with a Frost Cleave" (web:poe2wiki.net/wiki/
                    // Count_Geonor): MASBaronBossBackwardsChargeCleave, his melee Cleave whose damage turns 30 % cold.
                    BossMovePoe2.Line("TCBaronBossHumanImpale", lengthCells: 55, widthCells: 6, delaySeconds: 1.0, weight: 1, cooldown: 19).Tune(min: 15)
                        with { FollowUp = "MASBaronBossBackwardsChargeCleave", FollowUpOnMiss = true },
                    BossMovePoe2.Melee("MASBaronBossBackwardsChargeCleave", weight: 0),
                    // Frost strike: the stab and its ice projectiles.
                    BossMovePoe2.Line("GABaronHumanEpicThrust", lengthCells: 70, widthCells: 6, delaySeconds: 1.3, weight: 1, cooldown: 14),
                    // Avalanche: a cut to each side, then the overhead slam, at the events of ice_lacerate_01 (1.26, 1.65 and 3.60 s), each in
                    // its part's shape and with its share (70 %, 70 %, 400 %). Which part belongs to which event is inferred from the names. The cuts'
                    // ice (BaronBossIceLacerateLeft / Right) is the parts' own; the slam's is the clip's. The range is ours. Not built: the walls of
                    // ice (GTBaronHumanFrostWallL / R, whose rows name no part). He faces her until 0.76 s (the clip's end_face), and strikes that way.
                    BossMovePoe2.Cone("EAABaronHumanLacerateSlam", rangeCells: 45, halfAngle: 20, delaySeconds: 3.604, weight: 1, cooldown: 20, damageMore: 4.0)
                        .Striking(false,
                            new BossPartPoe2("GABaronHumanLacerateSlamLeft", "left_wall") { Drawn = true, Aimed = (0.762, null), Places = [new StrikePlace(0, -100, (80.805f, -300))] },
                            new BossPartPoe2("GABaronHumanLacerateSlamRight", "right_wall") { Drawn = true, Aimed = (0.762, null), Places = [new StrikePlace(0, -100, (-80.805f, -300))] },
                            new BossPartPoe2("GABaronHumanLacerateSlamSlam", "slam") { Aimed = (0.762, null), Places = [new StrikePlace(0, 0)] }),
                ],
            },
            // The Putrid Wolf at 50 % ("After being reduced to 50% life, Count Geonor transforms", web:poe2wiki.net/wiki/
            // Count_Geonor, fetched 2026-12-05; before: 33 %, a guide's): his EASBaronBossHumanTransformToCorruptWolf
            // (SpellAreaOfEffectChaos = transform_to_corrupted_wolf_01, 4000 ms: `transform` 1834 ms runs his .ot's
            // DetachAll and BaronBossShapeshiftSource, `remove_me` 3434 ms) while the wolf wakes with its Emerge (the same
            // clip on BaronPhase3.ao, 6800 ms). big_wolf_time 2 and 3 queue the dialogue pair (QueueTextAudio), then
            // seen_phase_change 1, a checkpoint state. On a retry the recording has no dialogue (poe2-boss-fights-web.md,
            // "Footage"): on_state_big_wolf_time_3 is silent while seen_phase_change is 1, but _2 always speaks, so only 3
            // is set then (inferred). `removed` 1 at remove_me hides him (RemoveCollidability, DisableRendering,
            // PauseAnimation).
            new BossPhasePoe2("transform", EnterBelow: 0.5)
            {
                UntargetableSeconds = 4,
                OnEnter = (b, now) => Transform(b, now, PutridWolf, "EASBaronBossHumanTransformToCorruptWolf",
                    atStart: b.Session.BossStateValue(b.Index, "seen_phase_change") == 1 ? [("big_wolf_time", 3)]
                        : [("big_wolf_time", 2), ("big_wolf_time", 3), ("seen_phase_change", 1)], atRemove: [("removed", 1)]),
                Moves = [],
            },
        ],
    };

    /// <summary>Count Geonor in the Iron Citadel (MapUberBoss_IronCitadel), who becomes <see cref="PutridWolfMap"/>:
    /// BaronHumanFormMap.ot preloads that variety. He fights as the campaign's Count, with his own basic attack
    /// (MAASBaronEndgameBasic). big_wolf_time stays 0 at the change: his .ot plays Count_PhaseChangeMap_Random with
    /// transform_to_corrupted_wolf_01 only then, and has no seen_* states. Not built: when he uses
    /// GTBaronMapCorruptedBeamIntermittent, his only new skill, is not in the client files.</summary>
    public static BossScriptPoe2 GeonorMapScript
    {
        get
        {
            var campaign = GeonorScript;
            return campaign with
            {
                NextVariety = PutridWolfMap,
                OnAggro = (b, now) => b.SetState("sitting", 0),
                Phases =
                [
                    campaign.Phases[0] with { Moves = [BossMovePoe2.Melee("MAASBaronEndgameBasic", weight: 4), .. campaign.Phases[0].Moves.Skip(1)] },
                    campaign.Phases[1] with
                    {
                        OnEnter = (b, now) => Transform(b, now, PutridWolfMap, "EASBaronBossHumanTransformToCorruptWolf",
                            atStart: [], atRemove: [("removed", 1)]),
                    },
                ],
            };
        }
    }

    public static BossScriptPoe2 PutridWolfScript => new()
    {
        // 1_15/Rooms/Unique/boss.arm lays the second kind over the arena; his .ot names none, and the Manor has a second boss.
        FixedStates = BossScriptPoe2.EndsArenaSector(2),
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(CourtWerewolf, 6), (TendrilProwler, 2)],
        Phases =
        [
            new BossPhasePoe2("wolf", EnterBelow: 1.0) { Moves = PutridWolfMoves(false) },
            // Blood Moonbeam at 25 %: "Used only once when reduced to 25% life ... beams will continue to fall in waves
            // periodically for the remainder of the fight", and the pale Moonbeam is "Used when above 25% life"
            // (web:poe2wiki.net/wiki/Count_Geonor). The red beams open the phase, then repeat on their cooldown; the
            // pale ones stop. (Before: 50 %, a guide's.)
            new BossPhasePoe2("blood moon", EnterBelow: 0.25)
            {
                States = [("moonlight", 1)], EnterEffect = "EASBaronCorruptWolfMoonbeamsRed", Moves = PutridWolfMoves(true),
            },
        ],
        KillFlags = ["IronCountKilled"],
    };

    /// <summary>
    /// The fog circle ("Darkness fog"): he howls and fades (howl_01, 6 s), says one of his four poems and dashes out of the fog after each of its six lines while
    /// wolves come, then leaps back in. A part of the fight by time, at no share of his life.
    /// <para>From the client: the clip's recite_poem (3.35 s) and fade_begin (4.6 s), the state faded, the poem's lines at 3, 7, 11, 15, 19 and 23 s and its end at
    /// 27 s (BaronCorruptWolfForm.ot, fog_poem_1), the cooldown of 80 s, the shape and damage of GABaronBossFogDash. From footage: nothing hurts him, 28 to 40 s
    /// long, first 16 to 26 s after his bar appears, 82 to 86 s from start to start. OURS: 20 s for the first, that a dash comes 3 s after its line begins and from
    /// where he faded (the client's charges run across the circle), which wolf comes when. Not made: the poem's voice (the server starts it in a way not known),
    /// the ring of cold fog and its damage.</para>
    /// </summary>
    const double PoemAt = 3.35, FadesAt = 4.6, PoemSeconds = 27, FirstLine = 3, LineSeconds = 4, DashAfterLine = 3;
    const int PoemLines = 6;
    public const string FogFade = "EASBaronBossHowlFogFade", FogLeap = "EASBaronBossHowlJumpIn", FogDash = "GABaronBossFogDash";

    static BossMovePoe2 FogCircle => BossMovePoe2.Custom(FogFade, (b, cast) =>
    {
        bool faded = false;
        double poem = cast.Start + PoemAt, ends = poem + PoemSeconds;
        b.Schedule(cast.Start + FadesAt, t =>
        {
            // (A change of phase may have cut the howl short.)
            if (cast.CutAt <= t || !b.MonsterAlive(b.Index)) return [];
            faded = true;
            b.Untargetable(ends - t, t);
            return b.SetState("faded", 1).ToList();
        });
        for (int n = 0; n < PoemLines; n++)
        {
            int line = n;
            b.Schedule(poem + FirstLine + LineSeconds * line, t => faded ? b.Summon(line % 2 == 0 ? CourtWerewolf : TendrilProwler, 1, b.PlayerCell(t), 20, t, again: true).ToList() : []);
            b.Schedule(poem + FirstLine + LineSeconds * line + DashAfterLine, t =>
            {
                if (!faded || b.SkillData(FogDash) is not { } dash) return [];
                double more = 1 + dash.Multiplier / 10000.0;
                b.HitGeometry(dash, b.Cell(t), b.PlayerCell(t), ((int)(b.Hit.Min * more), (int)(b.Hit.Max * more)), t);
                return [b.TriggeredPart(FogDash, b.PlayerCell(t))];
            });
        }
        b.Schedule(ends, t => faded ? b.SetState("faded", 0).ToList() : []);
        b.Busy(ends);
        return [];
    }, weight: 40, cooldown: 80) with { ActionSeconds = PoemAt + PoemSeconds, OwnClock = true, FirstAfterSeconds = 20, FollowUp = FogLeap };

    static BossMovePoe2[] PutridWolfMoves(bool bloodMoon) =>
    [
        FogCircle,
        BossMovePoe2.Custom(FogLeap, (_, _) => [], weight: 0),
        BossMovePoe2.Melee("MAASBaronBossSword", weight: 3),
        BossMovePoe2.Melee("MAASBaronBossMouth", weight: 2),
        BossMovePoe2.Melee("MAASBaronBossHand", weight: 2),
        // Counter attack: the 180° slash at a player behind him.
        BossMovePoe2.Cone("MAASBaronBoss180Slash", rangeCells: 25, halfAngle: 90, delaySeconds: 0.9, weight: 1),
        // The jump (dash_to_target, DodgeForward = attack_jump_01: leave_ground 1066, hit_ground 1499 ms, dash_slash
        // 1540 ms): at least 25 cells (leap_slam_minimum_distance), each leap 15 cells short of the player
        // (walk_emerge_extra_distance −15); the hit round where it lands, when it lands. Its slash
        // (GABaronBossCorruptWolfJumpSlash, row not decoded) reaches across that gap: the radius is the 15 cells (ours).
        BossMovePoe2.Circle("DTTBaronBossCorruptWolfJump", radiusCells: 15, delaySeconds: 1.0, weight: 1, cooldown: 9, at: BossAim.Target).Tune(min: 25).Body(),
        BossMovePoe2.Cone("GSBaronBossColdBreathChannel", rangeCells: 35, halfAngle: 22.5, delaySeconds: 0.9, weight: 1, cooldown: 13).Tune(hits: 5, every: 0.4).Spell(3.75),
        // Frozen upheaval: ice patches erupting round the planted sword.
        BossMovePoe2.Circle("GTBaronBossIcicles", radiusCells: 22, delaySeconds: 1.8, weight: 1, cooldown: 18, at: BossAim.Self, damageMore: 4.0),
        // Pale Moon Requiem: pillars of light on the player; above 25 % only (web:poe2wiki.net/wiki/Count_Geonor).
        .. bloodMoon ? (BossMovePoe2[])[] : [
            BossMovePoe2.Circle("EASBaronCorruptWolfMoonbeams", radiusCells: 6, delaySeconds: 1.5, weight: 1, cooldown: 25, at: BossAim.Target).Tune(hits: 5, every: 0.6).Spell(16, more: 0.8),
        ],
        BossMovePoe2.Circle("EAABaronCorruptWolfBloodTeleSlam", radiusCells: 14, delaySeconds: 1.8, weight: 1, cooldown: 22, at: BossAim.Target, damageMore: 3.0),
        .. bloodMoon ? (BossMovePoe2[])[
            BossMovePoe2.Circle("EASBaronCorruptWolfMoonbeamsRed", radiusCells: 6, delaySeconds: 1.5, weight: 1, cooldown: 25, at: BossAim.Target).Tune(hits: 5, every: 0.6).Spell(16, more: 0.8),
        ] : [],
    ];

    // ---- Monster spell damage (B3's formula, bosses/B3-late.md) -------------------------------------------------------

    /// <summary>The level base of a monster spell per point of its float stats: 3.885209 × (1 + 0.1 (L − 1)) × 1.0175^(L − 1),
    /// for the skills whose DamageIncrementalEffectiveness is 0.0175 and IncrementalEffectiveness 0.1 (every Act 1 boss spell here). B3 matched poe2db
    /// within 0.6 % (Yama L47, the Arbiter of Ash L68 / L74). No DamageMultiplier.</summary>
    public static double SpellBase(int level) => Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", 1, 0.0175), level);

    /// <summary>A spell's hit at the boss's level: the float stats (0.8 / 1.2 of the summed types for all of these) ×
    /// BaseEffectiveness × <see cref="SpellBase"/> × <paramref name="more"/> (an active_skill_damage_+%_final), then the
    /// unique rarity's −35 % (MonsterUnique, wave 66) and the bosses' damage scale (<see cref="Poe2Bosses.DamageScale"/>,
    /// env Game_POE2_BOSS_DAMAGE_SCALE; 1, the default, gives poe2db's numbers × 0.65: Beira's Ice Spear at level 2 is 14.78–22.18 there).</summary>
    public static (int Min, int Max) SpellDamage(int level, double baseEffectiveness, double more = 1, double minFloat = 0.8, double maxFloat = 1.2,
        double? scale = null)
    {
        double hit = baseEffectiveness * SpellBase(level) * more * UniqueDamage * (scale ?? Poe2Bosses.DamageScale);
        int min = Math.Max(1, (int)Math.Round(hit * minFloat));
        return (min, Math.Max(min, (int)Math.Round(hit * maxFloat)));
    }

    static (int Min, int Max) SpellDamage(BossContextPoe2 b, double baseEffectiveness, double more = 1) => SpellDamage(b.Level, baseEffectiveness, more);

    /// <summary>MonsterUnique's monster_rarity_damage_+%_final −35.</summary>
    public const double UniqueDamage = 0.65;

    /// <summary>
    /// A move whose hit is a spell's: the framework's shape is kept (circle, cone, line, shot, barrage) but resolved here
    /// with <see cref="SpellDamage(int, double, double, double, double)"/> instead of the boss's attack hit.
    /// </summary>
    static BossMovePoe2 Spell(this BossMovePoe2 m, double baseEffectiveness, double more = 1) => m with
    {
        Shape = BossShape.Nothing,
        Use = (b, cast) => SpellHits(b, cast, m, SpellDamage(b, baseEffectiveness, more)),
    };

    // A move with parts in a fight whose data has none of them: its own use, else its shape with the boss's hit.
    internal static IEnumerable<byte[]> AsBefore(BossContextPoe2 b, BossMoveCastPoe2 cast, BossMovePoe2 m) =>
        m.Use is { } own ? own(b, cast) : SpellHits(b, cast, m, cast.Damage);

    static IEnumerable<byte[]> SpellHits(BossContextPoe2 b, BossMoveCastPoe2 cast, BossMovePoe2 shape, (int Min, int Max) damage)
    {
        // A geometry skill hits in the client's shape (Poe2GeometryAttack) instead of the script's circle, cone or line.
        var geometry = shape.Shape is BossShape.Circle or BossShape.Cone or BossShape.Line && shape.Effect is { } effect ? b.SkillData(effect) : null;
        foreach (double at in cast.HitTimes)
        {
            if (geometry?.GeometryShape is not null && Poe2GeometryAttack.HitsEnabled)
            {
                b.Schedule(at, t =>
                {
                    b.HitGeometry(geometry, cast.From, cast.AimNow, damage, t, cast.Shot ? cast.Sequence : null, cast.ContactAt);
                    return [];
                });
                continue;
            }
            switch (shape.Shape)
            {
                case BossShape.Circle:
                    b.Schedule(at, t => b.HitCircle(cast.AimNow, shape.RadiusCells, damage, t));
                    break;
                case BossShape.Cone:
                    b.Schedule(at, t => b.HitCone(cast.From, (cast.AimNow.X - cast.From.X, cast.AimNow.Y - cast.From.Y), shape.RadiusCells, shape.AngleDegrees, damage, t,
                        cast.Shot ? cast.Sequence : null));
                    break;
                case BossShape.Line:
                    b.Schedule(at, t => b.HitLine(cast.From, Toward(cast.From, cast.AimNow, shape.RadiusCells), shape.WidthCells, damage, t));
                    break;
                case BossShape.Projectile:
                    b.Schedule(at, t => { b.Shoot(shape.Effect ?? shape.Name, cast.AimNow, shape.SpeedCells, shape.WidthCells, shape.RadiusCells, damage, t); return []; });
                    break;
            }
        }
        return [];
    }

    static (int X, int Y) Toward((int X, int Y) from, (int X, int Y) to, double cells)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
        return length == 0 ? from : ((int)Math.Round(from.X + dx / length * cells), (int)Math.Round(from.Y + dy / length * cells));
    }

    /// <summary>A move with a minimum or maximum range to its target (cells) or repeated hits (a barrage <paramref
    /// name="every"/> seconds apart), the fields the factories leave at their defaults.</summary>
    static BossMovePoe2 Tune(this BossMovePoe2 m, double? min = null, double? max = null, int? hits = null, double? every = null) => m with
    {
        MinCells = min ?? m.MinCells,
        MaxCells = max ?? m.MaxCells,
        Hits = hits ?? m.Hits,
        RepeatSeconds = every ?? m.RepeatSeconds,
    };

    /// <summary>
    /// The basic actions the bosses' .ot files declare (<c>basic_action = "…"</c>): stance changes and emerges the client
    /// plays as actions of their own, not GrantedEffects. A boss created in a stance of its own (MonsterVarieties Stance:
    /// Beira's stance2 is her pre-emerge Idle, Carrion_Crone.act) leaves it at the fight's start (the framework's intro) and
    /// returns to it on a reset; no phase changes into it. The Miller's enrage plays ChangeToStance2, the Executioner's 2h
    /// switch a stance, the Devourer and the Putrid Wolf their Emerge. Wave 89 plays them (<see cref="BossBasicActionsPoe2"/>, a phase's <c>EnterBasicAction</c>,
    /// on unless Game_POE2_BOSS_BASIC_ACTIONS=0); its table, from every boss's .ot, agrees with this one, which stays for the
    /// Devourer's tail (which it has not).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> BasicActions = new Dictionary<string, string[]>
    {
        [Miller] = ["ChangeToStance1", "ChangeToStance2"],
        [Beira] = ["ChangeToStance1", "ChangeToStance2"],
        // Her wolves' type, Wolves/WolfSummonedDead.ot (extends Wolf.ot: ChangeToStance1, ChangeToStance2).
        [BeiraWolf] = ["ChangeToStance1", "ChangeToStance2", "Emerge", "ChangeToStance4"],
        [Devourer] = ["Emerge3"],
        [DevourerTail] = ["Emerge", "Emerge2", "Emerge3"],
        [Crowbell] = ["ChangeToStance1", "ChangeToStance1Immediate", "ChangeToStance2", "ChangeToStance2Immediate", "ChangeToStance3",
            "ChangeToStance3Immediate", "ChangeToStance4", "ChangeToStance4Immediate", "FollowPath", "Emerge", "Emerge2"],
        [KingInTheMistsTreant] = ["Emerge"],
        [Executioner] = ["ChangeToStance1", "ChangeToStance2", "ChangeToStance3"],
        // InfectedMercenary.ot (1, 2) and InfectedMercenaryOneHandExecutionerMinion.ot.
        [ExecutionerMinionAxe] = ["ChangeToStance1", "ChangeToStance2", "ChangeToStance3", "ChangeToStance4", "ChangeToStance5", "Emerge", "Emerge2"],
        [ExecutionerMinionAxes] = ["ChangeToStance1", "ChangeToStance2", "ChangeToStance3", "ChangeToStance4", "ChangeToStance5", "Emerge", "Emerge2"],
        [Candlemass] = ["ChangeToStance3"],
        [PutridWolf] = ["Emerge"],
    };

    /// <summary>Every Act 1 script with the varieties it is registered under (the campaign row and its
    /// CampaignSTANDALONE copy, which share the effects).</summary>
    public static IEnumerable<(string[] Keys, BossScriptPoe2 Script)> All =>
    [
        ([Miller], MillerScript),
        ([Beira, "Metadata/Monsters/Hags/UrchinHagBossCampaignSTANDALONE"], BeiraScript),
        ([Devourer, "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossCampaignSTANDALONE_"], DevourerScript),
        ([DevourerTail], DevourerTailScript),
        ([Brambleghast, "Metadata/Monsters/CarnivorousPlantEater/OldForest/CarnivorousPlantEaterOldForestCampaignSTANDALONE"], BrambleghastScript),
        ([RustKing, "Metadata/Monsters/RustKing/TheRustKingBossCampaignSTANDALONE"], RustKingScript),
        ([RottenDruid, "Metadata/Monsters/BeehiveBehemoth/FungusBehemothCampaignSTANDALONE"], RottenDruidScript),
        ([Lachlann, "Metadata/Monsters/BitterGuy/BitterGuyBossCampaignSTANDALONE"], LachlannScript),
        ([Draven, "Metadata/Monsters/HusbandMonster/HusbandMonsterCampaignSTANDALONE"], DravenScript),
        ([Asinia, "Metadata/Monsters/WifeMonster/WifeMonsterCampaignSTANDALONE"], AsiniaScript),
        ([Crowbell], CrowbellScript),
        ([KingInTheMists], KingRecordedPoe2.Enabled ? KingRecorded : KingInTheMistsScript),
        ([KingInTheMistsTreant], KingRecordedPoe2.Enabled ? KingTreantRecorded : KingInTheMistsTreantScript),
        ([Executioner, "Metadata/Monsters/GuillotineExecutioner/GuillotineExecutionerCampaignSTANDALONE"], ExecutionerScript),
        ([Candlemass], CandlemassScript),
        ([Geonor], GeonorScript),
        ([PutridWolf], PutridWolfScript),
        ([GeonorMap], GeonorMapScript),
        ([PutridWolfMap], PutridWolfScript with { KillFlags = [] }),   // the same 27 skills; the flag is Act 1's
    ];
}
