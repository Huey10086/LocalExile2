using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 bosses from Act 4 on (PORTING-POE2.md, wave 78): Acts 4 to 6, the Trial of the Sekhemas and
/// the Trial of Chaos, the map bosses and the pinnacle / league bosses, from data/poe2/bosses-late.json
/// (scripts/re/poe2/bosses_late.py). Socket-free: the numbers and the move list the session's boss framework plays.
/// </summary>
public static partial class Poe2BossesLate
{
    public const string DefaultPath = "data/poe2/bosses-late.json";

    /// <summary>GameConstants SkillDamageBaseEffectiveness: a monster spell's base at level 1.</summary>
    public const double SkillDamageBaseEffectiveness = 3.885209;

    /// <summary>What the base grows by per level, as a share of <see cref="SkillDamageBaseEffectiveness"/>, is the stat set's own
    /// IncrementalEffectiveness (<see cref="StatSet.Growth"/>). The data names it only where it is neither of these two: 0.1 with a
    /// DamageIncrementalEffectiveness and 0.055 without one. It gives 20,379 of the 20,424 finished numbers above level 1 in the
    /// game's GrantedEffectStatSetsPerLevel (BaseResolvedValues), and the 7 damages per minute recorded on the official server,
    /// 28 Dec, 1.0.1.</summary>
    public const double UsualGrowth = 0.1, UsualFlatGrowth = 0.055;

    /// <summary>Whether a stat set's own growth is read (Game_POE2_SPELL_GROWTH, on by default); off: only the two usual ones.</summary>
    public static bool OwnGrowth { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPELL_GROWTH") != "0";

    /// <summary>A damage over time's damage per minute per second of base: poe2db's per-second figures are the per-minute
    /// stat × the base / 3.6 (Yama's Soulrend 124.2 and eye blast 335.6).</summary>
    public const double DotDivisor = 3.6;

    /// <summary>The cast of a move whose clip the files do not give (GrantedEffects CastTime is 1000 for nearly all).</summary>
    public const int DefaultCastMs = 1000;

    /// <summary>The spell action distance before spell_maximum_action_distance_+% (as the monsters' shots, ours).</summary>
    public const int BaseSpellCells = Poe2Monsters.BaseShotCells;

    public sealed record Placement(string Area, string? Name, int Level, string Kind);

    public sealed record BossMod(string Id, Dictionary<string, int> Stats);

    /// <summary>One GrantedEffectStatSets entry of a skill: its effectiveness, its float damage (hit: [min, max] factor
    /// per type; dot: per minute per type), its shape stats, its more damage (GESSPL BaseMultiplier, 1/10000) and the
    /// varieties it summons.</summary>
    public sealed record StatSet(string Id, double BaseEffectiveness, double IncrementalEffectiveness,
        Dictionary<string, double[]>? Hit = null, Dictionary<string, double>? DotPerMinute = null,
        Dictionary<string, int>? Shape = null, int MoreDamagePermyriad = 0, string[]? Summons = null, double? Growth = null)
    {
        public int ShapeStat(string stat) => Shape is not null && Shape.TryGetValue(stat, out int v) ? v : 0;
    }

    /// <summary>A GrantedEffects entry of the boss: its ActiveSkills id, the clip its animation key plays, the clip's
    /// length and first gameplay event (ms), its cooldown and stored uses.</summary>
    public sealed record Skill(string Effect, int Row, [property: JsonPropertyName("skill")] string? ActiveSkill,
        string? Animation, string? Clip, int? ClipMs, int? HitMs, int CooldownMs, int Uses, StatSet[] Sets, SkillClip[]? Clips = null, int CooldownGroup = 0)
    {
        /// <summary>The clip its key plays in a stance (null: outside any), or null.</summary>
        public SkillClip? ClipIn(string? stance) => Clips?.FirstOrDefault(c => c.Stance == stance);
    }

    /// <summary>A clip a skill's key plays in one of the .act's stances: its length, its events (ms) and where on the model each is.</summary>
    public sealed record SkillClip(string Clip, int Ms, string? Stance = null, Dictionary<string, int[]>? Events = null,
        Dictionary<string, float[][]>? At = null);

    public sealed record Line(string Id, string Text);

    public sealed record LineGroup(string Move, Line[] Lines);

    public sealed record Boss(string Id, int Row, string Name, Placement[] Areas, int LifeMultiplier = 100,
        int DamageMultiplier = 100, int ExperienceMultiplier = 100, int AttackMs = 0, int[]? AttackDistance = null,
        int Size = 0, int Speed = 0, int Poise = 0, double Crit = 0, bool BossBar = false, int DamageSpread = 20,
        string[]? Resistances = null, string? QuestFlag = null, BossMod[]? Mods = null, string[]? SharedStates = null,
        int? DropDelayMs = null, Skill[]? Skills = null, LineGroup[]? Lines = null)
    {
        public int MaxAttackCells => AttackDistance is { Length: > 1 } d ? d[1] : 0;
    }

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The bosses by MonsterVarieties Id, or an empty table without the file.</summary>
    public static IReadOnlyDictionary<string, Boss> Load(string path = DefaultPath) =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : new Dictionary<string, Boss>();

    public static IReadOnlyDictionary<string, Boss> Parse(string json) =>
        (JsonSerializer.Deserialize<Boss[]>(json, JsonOptions) ?? []).ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);

    // ---- Numbers -------------------------------------------------------------------------------------------------

    /// <summary>The boss's life at a level before its rarity: DefaultMonsterStats life × LifeMultiplier (poe2db's
    /// figure: Yama L47 5526, the Arbiter L74 147,381). The session's unique rarity (MonsterUnique2, × 29) comes on top.</summary>
    public static long BaseLife(Boss b, Poe2Monsters.LevelStats level) => (long)Math.Round(level.Life * b.LifeMultiplier / 100.0);

    /// <summary>The boss's attack hit before its rarity (poe2db's "Damage": DefaultMonsterStats damage ×
    /// DamageMultiplier), spread ± DamageSpread.</summary>
    public static (int Min, int Max) AttackHit(Boss b, Poe2Monsters.LevelStats level, double more = 1)
    {
        double hit = level.Damage * b.DamageMultiplier / 100.0 * more, spread = b.DamageSpread / 100.0;
        int min = Math.Max(1, (int)Math.Round(hit * (1 - spread)));
        return (min, Math.Max(min, (int)Math.Round(hit * (1 + spread))));
    }

    /// <summary>A monster spell's base per point of float stat at a level: BaseEffectiveness × 3.885209 × (1 + growth × (L − 1))
    /// × (1 + incremental)^(L − 1) (see <see cref="UsualGrowth"/>). No DamageMultiplier.</summary>
    public static double SpellBase(StatSet s, int level)
    {
        int l = Math.Max(1, level) - 1;
        double growth = (OwnGrowth ? s.Growth : null) ?? (s.IncrementalEffectiveness > 0 ? UsualGrowth : UsualFlatGrowth);
        return s.BaseEffectiveness * SkillDamageBaseEffectiveness * (1 + growth * l) * Math.Pow(1 + s.IncrementalEffectiveness, l);
    }

    /// <summary>One damage type of a move at a level (before rarity and the server's damage scale).</summary>
    public sealed record Damage(string Type, double Min, double Max, double PerSecond);

    /// <summary>A stat set's spell hits and damage over time at a level.</summary>
    public static IReadOnlyList<Damage> SpellDamage(StatSet s, int level)
    {
        double basis = SpellBase(s, level), more = 1 + s.MoreDamagePermyriad / 10000.0;
        var types = (s.Hit?.Keys ?? Enumerable.Empty<string>()).Union(s.DotPerMinute?.Keys ?? Enumerable.Empty<string>());
        return [.. types.Select(t =>
        {
            double[]? hit = s.Hit is not null && s.Hit.TryGetValue(t, out var h) ? h : null;
            double dot = s.DotPerMinute is not null && s.DotPerMinute.TryGetValue(t, out var d) ? d : 0;
            return new Damage(t, hit is null ? 0 : hit[0] * basis * more, hit is null ? 0 : hit[^1] * basis * more,
                dot * basis / DotDivisor);
        })];
    }

    // ---- Moves ---------------------------------------------------------------------------------------------------

    public enum MoveKind { Melee, AreaAttack, AreaSpell, Projectile, Dodge, Summon, Stance, Action, Other }

    /// <summary>The kind of move a skill is, from its ActiveSkills id (and the summons its stat sets name).</summary>
    public static MoveKind KindOf(Skill s)
    {
        if (s.Sets.Any(x => x.Summons is { Length: > 0 })) return MoveKind.Summon;
        string a = s.ActiveSkill ?? "";
        bool Has(string part) => a.Contains(part, StringComparison.Ordinal);
        if (a is "melee" or "blade_flurry") return MoveKind.Melee;
        if (Has("dodge") || Has("dash") || Has("charge") || Has("teleport") || Has("warp") || a is "leap_slam"
            or "move_daemon" or "minotaur_burrow" or "walk_emerge" || s.Effect.StartsWith("DTT", StringComparison.Ordinal))
            return MoveKind.Dodge;
        if (Has("projectile") || Has("mortar") || Has("spark") || Has("ball_lightning") || Has("comet") || Has("glaive")
            || a is "monster_soulrend" or "fire_wake_spear" or "viper_napuatzi_lightning_spear") return MoveKind.Projectile;
        if (Has("summon")) return MoveKind.Summon;
        if (Has("stance") || a is "transform") return MoveKind.Stance;
        if (a.StartsWith("geometry_attack", StringComparison.Ordinal) || Has("slam") || a is "effect_driven_attack"
            or "execute_geal") return MoveKind.AreaAttack;
        if (a.StartsWith("geometry_", StringComparison.Ordinal) || Has("beam") || Has("laser") || Has("ground_effect")
            || Has("cone_waves") || Has("firestorm") || Has("detonate") || a is "effect_driven_spell" or "trigger_beam")
            return MoveKind.AreaSpell;
        if (a.StartsWith("empty_action", StringComparison.Ordinal) || a is "spawn_object" or "instant_spell") return MoveKind.Action;
        return MoveKind.Other;
    }

    /// <summary>A boss move at a level: when it lands (the telegraph: the clip's first gameplay event), how long the boss
    /// is busy (the clip), its range (cells), its area (cells; 0 = the default), its damage and adds.</summary>
    /// <param name="Selectable">The skill plays its own action (it has an animation key): the AI picks it. The others
    /// are hits the selectable moves trigger (no cooldown, no clip). An Act 5 boss's (and its map copy's) first skill, a melee,
    /// is its basic attack without a key too (it plays Melee), and so is its <c>table_charge</c> with a cooldown (ChargeStart, ChargeEnd); the same skill of the other late bosses stays unpicked (open).</param>
    /// <param name="AttackMore">For an attack: × the boss's attack hit (BaseMultiplier and active_skill_damage_+%_final).</param>
    public sealed record Move(Skill Skill, MoveKind Kind, bool Selectable, int CooldownMs, int TelegraphMs, int ActionMs,
        int MaxCells, double RadiusCells, double AttackMore, bool IsSpell, IReadOnlyList<string> Summons,
        LineGroup? Lines)
    {
        public string Effect => Skill.Effect;
    }

    /// <summary>The radius of an area skill before its +% (cells), when the stat set does not give one: ours.</summary>
    public const double DefaultRadiusCells = 10;

    public static IReadOnlyList<Move> Moves(Boss b)
    {
        var moves = new List<Move>();
        // (A map copy of an Act 5 boss is known by the skills LeftOut and Triggers name: Phanos has none in LeftOut.)
        bool act5 = PhasesOf(b) is [{ Change: not null }, ..] || b.Areas.Any(a => a.Kind == "act5")
            || b.Skills?.Any(s => LeftOut.Contains(s.Effect) || Triggers.ContainsKey(s.Effect)) == true;
        foreach (var s in b.Skills ?? [])
        {
            var kind = KindOf(s);
            var main = s.Sets.FirstOrDefault();
            int telegraph = s.HitMs is int h && h > 0 ? h : s.ClipMs is int c && c > 0 ? c / 2 : DefaultCastMs / 2;
            int action = Math.Max(telegraph, s.ClipMs is int c2 && c2 > 0 ? c2 : DefaultCastMs);
            int range = RangeCells(b, s, kind);
            // The area is that of the set that deals the damage (SpellAt).
            double radius = (DamageSet(s) ?? main) is { } struck ? RadiusOf(struck) : 0;
            double more = main is null ? 1 : (1 + main.MoreDamagePermyriad / 10000.0) *
                (1 + main.ShapeStat("active_skill_damage_+%_final") / 100.0);
            // (An attack whose only float damage is that of the ground it leaves deals its attack's hit: the Prisoner's
            // GAPrisonerBossGigaCleave, Thrax's GACyclopsBossThrowFireSlam.)
            bool spell = s.Sets.Any(x => x.Hit is not null || x.DotPerMinute is not null && kind is not (MoveKind.Melee or MoveKind.AreaAttack));
            bool own = s.Animation is not null ? !LeftOut.Contains(s.Effect) : act5 && (moves.Count == 0 && kind == MoveKind.Melee
                || s.ActiveSkill == "table_charge" && s.CooldownMs > 0);
            moves.Add(new Move(s, kind, own, s.CooldownMs, telegraph, action, range, radius, more,
                spell, [.. s.Sets.SelectMany(x => x.Summons ?? []).Distinct()], LinesFor(b, s)));
        }
        return moves;
    }

    /// <summary>A move's spell damage at a level (its first stat set with float damage).</summary>
    public static IReadOnlyList<Damage> SpellAt(Move m, int level) =>
        DamageSet(m.Skill) is { } s ? SpellDamage(s, level) : [];

    static StatSet? DamageSet(Skill s) => s.Sets.FirstOrDefault(x => x.Hit is not null || x.DotPerMinute is not null);

    static double RadiusOf(StatSet s)
    {
        int units = s.ShapeStat("active_skill_base_area_of_effect_radius");
        double r = units > 0 ? Protocol.Instance.InstanceSessionPoe2.AreaCells(units) : DefaultRadiusCells;
        return Math.Max(1, r * (1 + s.ShapeStat("active_skill_area_of_effect_radius_+%_final") / 100.0));
    }

    static int RangeCells(Boss b, Skill s, MoveKind kind)
    {
        var set = s.Sets.FirstOrDefault();
        int plus = set?.ShapeStat("attack_maximum_action_distance_+") ?? 0;
        int spellPercent = set?.ShapeStat("spell_maximum_action_distance_+%") ?? 0;
        return kind switch
        {
            // A move daemon's skill is a spell to the client (ActiveSkills' types; its class MoveDaemon has the common distance slot +0x278 = 0x141d812f0:
            // 120 cells x (100 + the skill's %) for a spell, the hand's distance for an attack), not a move of the boss's body.
            MoveKind.Dodge when s.ActiveSkill == "move_daemon" => Math.Max(1, (int)Math.Round(BaseSpellCells * (100 + spellPercent) / 100.0)),
            MoveKind.Melee or MoveKind.AreaAttack or MoveKind.Dodge => Math.Max(1, b.MaxAttackCells + plus),
            MoveKind.AreaSpell or MoveKind.Projectile or MoveKind.Summon or MoveKind.Action or MoveKind.Stance =>
                Math.Max(1, (int)Math.Round(BaseSpellCells * (100 + spellPercent) / 100.0)),
            _ => Math.Max(1, b.MaxAttackCells),
        };
    }

    // ---- Lines ---------------------------------------------------------------------------------------------------

    public enum LineEvent { Engage, Death, HeavyStun, PlayerKilled }

    static readonly string[] Ignored = ["boss", "skill", "standalone", "random", "the", "map"];

    /// <summary>The words of an id: its camel-case and underscore parts, lower case ("XeshtBoss_HandSlam" → xesht, boss,
    /// hand, slam).</summary>
    public static IReadOnlyList<string> Words(string id) =>
        [.. System.Text.RegularExpressions.Regex.Matches(id, "[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")
            .Select(m => m.Value.ToLowerInvariant())];

    /// <summary>The line group of a skill: the group whose move words (less the boss prefix shared by all its groups)
    /// appear most in the effect id, at least one; null when none does.</summary>
    public static LineGroup? LinesFor(Boss b, Skill s)
    {
        if (b.Lines is not { Length: > 0 } groups) return null;
        var prefix = CommonPrefix(groups);
        string effect = s.Effect.ToLowerInvariant();
        LineGroup? best = null; int bestScore = 0;
        foreach (var g in groups)
        {
            if (EventOf(g) is not null) continue;
            int score = Words(g.Move).Skip(prefix).Where(w => w.Length > 2 && !Ignored.Contains(w)).Count(effect.Contains);
            if (score > bestScore) (best, bestScore) = (g, score);
        }
        return best;
    }

    /// <summary>The line group of a fight event (death, engage, heavy stun, the player's death), or null.</summary>
    public static LineGroup? LinesFor(Boss b, LineEvent e) => b.Lines?.FirstOrDefault(g => EventOf(g) == e);

    static int CommonPrefix(LineGroup[] groups)
    {
        var words = groups.Select(g => Words(g.Move)).ToList();
        int n = 0;
        while (words.All(w => w.Count > n + 1) && words.All(w => w[n] == words[0][n])) n++;
        return n;
    }

    public static LineEvent? EventOf(LineGroup g)
    {
        string m = g.Move.ToLowerInvariant();
        if (m.Contains("playerdeath") || m.Contains("killsplayer") || m.Contains("playerkill")) return LineEvent.PlayerKilled;
        if (m.Contains("death") || m.Contains("defeat") || m.EndsWith("dies")) return LineEvent.Death;
        if (m.Contains("knockdown") || m.Contains("heavystun")) return LineEvent.HeavyStun;
        if (m.Contains("emerge") || m.Contains("approach") || m.Contains("intro")) return LineEvent.Engage;
        return null;
    }

    // ---- Phases --------------------------------------------------------------------------------------------------

    /// <summary>A phase of a fight: entered when life ≤ <paramref name="EnterBelow"/> × max; the moves whose effect id
    /// contains one of <paramref name="Unlocks"/> are held back until it, those matching <paramref name="Locks"/> stop in
    /// it. The thresholds and what changes are the guides' (poe-vault's Act 4, interlude, Zarokh, Trialmaster, Xesht and
    /// Arbiter guides): the .ais that holds them is not in the bundles. Each name was matched to the boss's
    /// GrantedEffects by its id. Where poe2wiki.net's boss page gives a number (fetched 2026-12-05 by
    /// scripts/re/poe2/web/boss_pages.py) it replaced the guide's and says so ("web:poe2wiki"); the table of sources is
    /// Agents/docs/poe2-boss-fights-web.md. An entry that ends in "$" is the end of an id ("BallThrow$": not
    /// ...BallThrowFire).</summary>
    public sealed record PhaseRule(string Name, double EnterBelow, string[] Unlocks, string[]? Locks = null,
        string? Note = null, bool Ballista = false, StageChange? Change = null, bool? Real = null,
        (string Action, double Seconds)[]? Parts = null, Partner? Partner = null);

    /// <summary>A phase that begins with the death of the fight's other boss (BossPhasePoe2.PartnerDies), and the seconds after which its life is full again.</summary>
    public sealed record Partner(string Variety, double? FullLifeAfter = null);

    static PhaseRule P(string name, double below, string[] unlocks, string[]? locks = null, string? note = null, bool ballista = false, bool? real = null) =>
        new(name, below, unlocks, locks, note, ballista, Real: real);

    /// <summary>What a boss does as a phase begins: its own skill for the change, the ACT key whose clip that plays, the shared
    /// states set at named events of the clip (at once when the data does not time it), and the event at which its life is full
    /// again (null: it is not), in which case it takes no damage for the clip.</summary>
    public sealed record StageChange(string Effect, string Key, (string State, int Value, string Event)[] States, string? LifeBackAt = null);

    /// <summary>The form a boss's fight goes on with (a MonsterVarieties row of its own, no boss of WorldAreas): the
    /// variety, the share of life at which it takes over (null: at the boss's death), the boss's own skill whose clip is
    /// the change, and the quest flags the change sets.</summary>
    public sealed record NextForm(string Variety, double? EnterBelow = null, string? Effect = null, params string[] Flags)
    {
        /// <summary>The basic action whose clip is the change, for a boss without a skill for it.</summary>
        public string? BasicAction { get; init; }

        /// <summary>The event of the clip at which the old form goes, and the states its .ot hides it with.</summary>
        public string LeavesAt { get; init; } = "invis1";
        public (string State, int Value)[] Leaves { get; init; } = [("invis", 1), ("collidable", 0)];
    }

    /// <summary>
    /// The fights of several forms, by MonsterVarieties Id. Tavakai: 50 % and 20 % are web:poe2wiki.net/wiki/
    /// Tavakai,_the_Chieftain's; the skills are the varieties' (KaruiCaptainBossPhase1ToPhase2 plays t1_t2_transform_01,
    /// the clip the Fallen's ChangeToStance1 plays too; Phase2ToPhase3 likewise t2_t3_transform_01); the flag is QuestStates
    /// row 541's ("Follow Tavakai"). The Beast's second form dies with the clip transform_01 (its ACT's Death), which is the
    /// third's ChangeToStance1 (TheBeastPhase3.act, stance2); only the third has am_final_boss_in_fight 1 and the kill flag.
    /// The map copies change where the campaign's do (inferred: their .ot preload the next copy, no source has the number),
    /// and none sets a flag: Tavakai's have the same skills. The King in the Mists' leaves (<c>hidden</c> 1 of his .ot) at the only
    /// event of his clip morph_01, <c>unhighlightable</c> (inferred), 25 % as in Freythorn. Doryani has no skill for it: his .ot's
    /// ChangeToStance3 plays transform_01, whose <c>attach_to_mech</c> ends at his mech, which rises with a transform_01 of the
    /// same 12.3 s.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, NextForm> NextForms = new Dictionary<string, NextForm>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss"] = new("Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_2", 0.50,
            "KaruiCaptainBossPhase1ToPhase2", "Act4KaruiCaptainPhase1To2Chase"),
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_2"] = new("Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3", 0.20,
            "KaruiCaptainBossPhase2ToPhase3"),
        ["Metadata/Monsters/TheBeast/Phase2/TheBeastPhase2_"] = new("Metadata/Monsters/TheBeast/Phase3/TheBeastPhase3"),
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_Map"] = new("Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_2Map", 0.50,
            "KaruiCaptainBossPhase1ToPhase2"),
        ["Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_2Map"] = new("Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3Map", 0.20,
            "KaruiCaptainBossPhase2ToPhase3"),
        ["Metadata/Monsters/VoodooKing/VoodooKingBoss2MAP"] = new("Metadata/Monsters/VoodooKing/VoodooKingBoss3MAP", 0.25,
            "EASVoodooKingBecomeATree") { LeavesAt = "unhighlightable", Leaves = [("hidden", 1)] },
        ["Metadata/Monsters/Doryani/DoryaniInThePast/DoryaniPastMap"] = new("Metadata/Monsters/DoryaniMechSuit/DoryaniMechMap", 0.50)
            { BasicAction = "ChangeToStance3", LeavesAt = "attach_to_mech", Leaves = [("no_collision", 1)] },
    };

    /// <summary>The bosses in whose arena the client hides a way of the area until their death (BossScriptPoe2.EndsArenaSector): Paulius
    /// (5_13 bossman_arena), the three dreams' (6_2 exit, 6_3 boss_01, 6_4 boss_entrance) and the Beast's first form (6_6_2 boss), whose .ot leaves
    /// am_final_boss_in_fight at BossBase's 1; the second form's sets it to 0.</summary>
    public static readonly IReadOnlySet<string> EndArenaSector = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/Monsters/EssiePaulius/EssiePaulius_Paulius", "Metadata/Monsters/Asala/AsalaDreamBoss", "Metadata/Monsters/Doryani/DoryaniDreamVersion/DreamDoryani",
        "Metadata/Monsters/KaruiJadePalaceBoss/TavakaiDreamBoss", "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1",
    };

    /// <summary>The forms whose end gives flask charges: "Fixed a bug where the final Act 6 Boss fight was not granting Flask Charges
    /// between phases" (web, patch notes of 1.0.0c). How many is not said: full flasks are ours.</summary>
    public static readonly IReadOnlySet<string> RefillsFlasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1", "Metadata/Monsters/TheBeast/Phase2/TheBeastPhase2_" };

    /// <summary>The guides' phases by the variety's last path part (the campaign variety; map copies keep theirs).</summary>
    public static readonly IReadOnlyDictionary<string, PhaseRule[]> Phases = new Dictionary<string, PhaseRule[]>(StringComparer.OrdinalIgnoreCase)
    {
        // Act 6: "Elemental Cocoon appears around halfway through" the second form (a guide; BeastCocoon.cs). Open: what the third form gains at 75 and 50 % (no
        // guide names the attacks).
        ["TheBeastPhase2_"] = [P("elemental cocoon", 0.50, ["ManifestCorruptionPhaseStart"])],
        // The two Sentinels of the Sekhemas (floor 2): "when one twin dies, the other heals after a 10-second delay" (maxroll, 1.0). The enrage skill is the
        // client's (its clip activate_stone_01), and so is the state: SentinelMaceBoss.ot takes phase 1 at a death for "both defeated". That "enraged" goes with it
        // is read from its name. Open: the statues' fire and ice (firestatuedaemon, coldstatuedaemon), how much stronger he hits (no source).
        ["SentinelMaceBoss__"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBoss", 10),
            Change = new("EAAMarakethSentinelMaceBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelUnarmedBoss__"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBoss", 10),
            Change = new("EAAMarakethSentinelUnarmedBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        // Sigbert of the Sullied Oath & Godwin of the Shattered Creed (Conquerors battlefield / Gothic duo, LEAGUE-07):
        // same pair of enrage skills and states as the two Sentinels of the Sekhemas.
        ["SentinelMaceBossGothic"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBossGothic", 10),
            Change = new("EAAMarakethSentinelMaceBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelMaceBossGothicCampaignSTANDALONE"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBossGothic", 10),
            Change = new("EAAMarakethSentinelMaceBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelMaceBossGothicSTANDALONE"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelUnarmedBossGothic", 10),
            Change = new("EAAMarakethSentinelMaceBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelUnarmedBossGothic"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBossGothic", 10),
            Change = new("EAAMarakethSentinelUnarmedBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelUnarmedBossGothicCampaignSTANDALONE"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBossGothic", 10),
            Change = new("EAAMarakethSentinelUnarmedBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelUnarmedBossGothicSTANDALONE"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/MarakethSanctumTrial/Boss/SentinelMaceBossGothic", 10),
            Change = new("EAAMarakethSentinelUnarmedBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelMaceConquerorsBossEndGame"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/Conquerors/Bosses/SentinelUnarmedConquerorsBossEndGame", 10),
            Change = new("EAAMarakethSentinelMaceBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        ["SentinelUnarmedConquerorsBossEndGame"] = [P("alone", 0, []) with { Partner = new("Metadata/Monsters/Conquerors/Bosses/SentinelMaceConquerorsBossEndGame", 10),
            Change = new("EAAMarakethSentinelUnarmedBossEnrage", "SpellAreaOfEffect", [("phase", 1, ""), ("enraged", 1, "")]) }],
        // Act 4
        // "Below 50% life: empowered by Sulphite and hasted" (maxroll). The client has the change (EASBlindBeastEnrage, enrage_01 of 6.8 s). How much faster no
        // source says, and what puts him into the ACT's stance3 with the enraged clips is not known: neither is made.
        ["ArenaBeastBoss"] = [P("raging combo", 0.75, ["FissureSlams", "Enrage"]),
            P("sulphite", 0.50, [], note: "open: his haste") with { Change = new("EASBlindBeastEnrage", "Taunt", []) }],
        ["GoblinGiantBoss"] = [P("sulphite", 0.80, ["EatSulphite", "SulphiteVomit", "SulphiteBurp"])],
        ["CaptainRothBoss"] = [P("spirit barrage", 0.80, ["SoulMortar"])],
        ["MutantBird2NOUltimatum"] = [P("blood spit", 0.80, ["MutantBirdSpit"]),
            P("plagueling", 0.75, ["SummonDog", "BirdStorm"], note: "the Plagueling returns to the boss at 50 %")],
        ["GreatWhiteOne"] = [P("tornado dive", 0.85, ["Sandnado"])],
        ["SirenBoss"] = [P("scream", 0.85, ["Screech", "WaterJet"]), P("water bubble", 0.70, ["GeyserChase"]),
            // Her intermission: into the water, the gaze (petrification_start_01, 7666 ms, loop, end) and out again, as SirenBoss.act's stances
            // 3 and 4 go on from one another; the lengths of the loop, its end and the last leap are ours. 65 % is a guide's (S1; others say 60 %).
            P("intermission 1", 0.65, [], note: "petrifying gaze; open: the minions, her way to the centre") with
                { Parts = [("ChangeToStance3", 0.5), ("ChangeToStance4", 7.666 + 4), ("ChangeToStance3", 2.5), ("CTS1BossFightStart", 2.5)] },
            // No second gaze: "One petrification phase only" (web, patch notes 0.5.2).
            P("intermission 2", 0.35, [], note: "open: clockwise drowning bubbles (a guide's)")],
        ["PrisonerBoss"] = [P("frost slam", 0.85, ["TripleIceSlam"]),
            P("spear", 0.50, ["Spear", "ChillDonut", "GigaCleave"], ["Unarmed", "IcePunch", "DoubleFistSlam", "IceGroundPound", "TripleIceSlam"],
                "regenerates from 50 % until a ballista hits him", ballista: true),
            // "he will become invulnerable again at 25% and 10% life, and must be quickly hit by a ballista"
            // (web:poe2wiki.net/wiki/The_Prisoner; before: 20 %, a guide's).
            P("blood tendrils", 0.25, ["BloodTendrils"], note: "a second ballista", ballista: true),
            P("third ballista", 0.10, [], note: "invulnerable again until a ballista hits him (web:poe2wiki)", ballista: true)],
        ["YamaBoss"] = [P("retreating bolts", 0.85, ["JumpBackwards", "JumpForwards"]),
            P("clones", 0.75, ["TotemPhase", "TotemRelocate"], note: "vanishes; chaos clones on the pillars", real: true),
            P("premonition", 0.65, ["Timestop", "TimeFreeze"], note: "time stops, four player clones, one explodes")],
        ["TwilightOrderOverlord"] = [P("earth eruption", 0.75, ["CircleMaze"]),
            P("boulders", 0.65, ["BoulderSummon", "LightningBarrage"]),
            // Pillar Wall Smash "when reduced to 50% health ... making the arena smaller" (web:poe2wiki.net/wiki/
            // Benedictus,_First_Herald_of_Utopia; before: 60 %, a guide's).
            P("shrunken arena", 0.50, ["LineMaze", "PillarLift"], real: true),
            P("lightning beam", 0.40, ["SnakeTeleport", "LightningDonut"])],
        ["TwilightOrderGuardBoss"] = [P("holy beam", 0.25, ["Skybeam", "TwinAxe"], note: "or when the three mages' buffs are up")],
        ["KaruiCaptainBoss"] = [P("hulking slam", 0.95, ["SpiritChieftainSlam"]),
            P("sunder", 0.80, ["JadeSunder", "UnhingedCombo"]),
            P("the fallen", 0.50, ["Phase1ToPhase2"], note: "second arena, the totem gods"),
            // "After reaching 20% life, Tavakai will become invulnerable ... He will then transform into Tavakai, the
            // Consumed" (web:poe2wiki.net/wiki/Tavakai,_the_Chieftain; before: 15 %, a guide's). The 50 % above matches.
            P("the consumed", 0.20, [], note: "a god's power with each dodge attack")],
        // Act 5: the client has each change (its skill, clip, states and the skills of either stage); no source gives the
        // life at which Nero, Ursea and Thrax change: 50 % is ours. Which skill belongs to which stage is read from its
        // name and from the ACT stance that has its clip (inferred).
        // "When the first health bar empties, Lumerius restores his life and rises into the air" (web:theclick.gg/
        // path-of-exile-2-lumerius); LumeriusBoss.ot heads the change "Phase 1 to Phase 2". That his look changes as his life
        // returns (transform_01's "recover") is ours.
        ["LumeriusBoss"] = [P("winged", 0, ["LumeriusBossP2"], ["BossBackSwing", "BossInwardsDonut", "BossDescryCannon", "BossHolyBolt",
            "BossDunkSlam", "BossAntiGrav", "BossCommand"], "open: the fire and lightning donuts, the strikes that go on for the rest of the fight")
            with { Change = new("CTS3LumeriusBossSwapToPhase2", "ChangeToStance3", [("second_phase_epk", 1, "recover")], "recover") }],
        ["TwilightOrderHighPriestBoss"] = [P("demon", 0.50, ["DemonProj", "DemonicFlameblast", "DemonSummon", "RuneDemonTeleport", "DemonLasers"],
            ["PriestHolyProj", "PriestRuneTeleport", "PriestLasers"], "open: the runes he draws power from, his demon clones")
            with { Change = new("EASTwilightOrderHighPriestGetDemonPowers", "SpellProjectileCold", [("demonform", 1, "contact")]) }],
        // Her ACT: the scissors outside any stance, the two blades in stance3, c_section_01 between them.
        ["MidwifeBoss"] = [P("two blades", 0.50, ["DualWield", "SummonBabies2", "SpeedComboTEMP"], ["ScissorCombo", "SummonBabies1"],
            "open: the babies (no summon in the data), her chases (ChangeToStance4, 5)")
            with { Change = new("CTS3MidwifeBoss", "ChangeToStance3", [("belly_epk", 1, "belly_epk"), ("gave_birth", 1, "give_birth")]) }],
        // "His weapon becomes engulfed in flames later in the encounter" (web:keengamer.com, the Act 5 walkthrough).
        ["CyclopsBoss_"] = [P("burning ball", 0.50, ["L180Fire", "L90Fire", "R210Fire", "BossMeleeFire", "FlameSmash", "ThrowFireSlam", "BallThrowFire"],
            ["MeleeL180$", "MeleeL90$", "MeleeR210$", "HulkSmash$", "ThrowSlam$", "BallThrow$",
                // His ACT's "fire variants": Cleave (BossMeleeFire) for Melee, MeleeLightning (BossMeleeFireDistance20) for GroundSlam.
                "MeleeAtAnimationSpeedUnique", "MASExtraAttackDistance20"])
            with { Change = new("EASCyclopsBossBallThrowFire", "SpellProjectileFire", [("onfire", 1, "flame")]) }],
        // Interludes
        ["EzomyteReaperBoss"] = [P("hide in the storm", 0.90, ["Teleport"]), P("chaos cyclone", 0.75, ["Cyclone"])],
        ["FrozenOneBoss"] = [P("bell smash", 0.90, ["BrittleBell"]), P("ice crash", 0.75, ["IcicleCrash"])],
        ["FaridunOlroth_"] = [P("Zarokh's gift", 0.75, ["Empower", "CloneSplit", "RepeatThrow"]),
            P("omnislash", 0.60, ["ManySidedStrike"])],
        ["ViperNapuatziAzmeri"] = [P("wisps", 0.50, ["CommandSoliders"])],
        ["IcyOwlBoss"] = [P("ice armour", 0.70, ["Blizzard"])],
        ["BlackJawLightning"] = [P("slam combo", 0.65, ["TripleSlam", "Leap", "SlamFire"]),
            P("lightning frenzy", 0.50, ["FireBreathSpin", "FireBreathLacerate"])],
        ["VaalBloodPriestessBoss_"] = [P("blood circle", 0.50, ["Enraged", "CloneStrike"])],
        ["DevourerBossDuoHead"] = [P("eruption", 0.75, ["EpicBurrow", "Goop"]), P("poison barrage", 0.30, ["SprayProj"])],
        // Trials
        ["SilentSpiresApparition"] = [P("temporal traps", 0.50, ["BeamPhaseStart"]),
            P("time trial 1", 0.60, ["TimeTrialStart"], note: "collect the hourglasses before the clock turns", real: true),
            P("time trial 2", 0.30, [], note: "as 60 %", real: true)],
        // Pinnacles
        // "At <50% health, The Arbiter will briefly become immune, teleporting to the centre of arena and changing his
        // hand sceptre into a sword" (web:poe2wiki.net/wiki/The_Arbiter_of_Ash; before: 55 %, a guide's).
        ["DemonClawBoss"] = [P("sword", 0.50, ["Slash", "JumpSlam", "Chasm", "MeleeSlamSeeds", "PulsingBall", "SeedInfusion", "OffscreenSlam"],
            ["BulletHell", "FlameSeedMultiSpawn"], "picks up his sword from the middle of the arena", real: true)],
        ["ItThatReturned"] = [P("arms", 0.60, ["SummonEshTul", "OpenPortals"], note: "arm slams and Tul and Esh together")],
    };

    /// <summary>The guides' phases of a boss, in order of threshold (empty when no guide gives any).</summary>
    public static IReadOnlyList<PhaseRule> PhasesOf(Boss b)
    {
        string tail = b.Id[(b.Id.LastIndexOf('/') + 1)..];
        // A map copy (YamaBossMAP_, IcyOwlBossMap) plays its campaign variety's fight.
        string campaign = System.Text.RegularExpressions.Regex.Replace(tail, "(MAP|Map)[0-9]*_*$", "");
        return Phases.TryGetValue(tail, out var p) || Phases.TryGetValue(campaign, out p) || Phases.TryGetValue(campaign + "_", out p)
            || Phases.TryGetValue(campaign.TrimEnd('_'), out p)     // KaruiCaptainBoss_Map
            ? [.. p.OrderByDescending(x => x.EnterBelow)] : [];
    }

    static bool Matches(string effect, string[]? parts) =>
        parts is not null && parts.Any(p => p.EndsWith('$') ? effect.EndsWith(p[..^1], StringComparison.OrdinalIgnoreCase)
            : effect.Contains(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a move is usable at a life fraction under these phases: not held back for a phase not reached yet,
    /// not locked by the deepest phase reached.</summary>
    public static bool Usable(Move m, IReadOnlyList<PhaseRule> phases, double lifeFraction)
    {
        var reached = phases.Where(p => lifeFraction <= p.EnterBelow).ToList();
        if (phases.Any(p => lifeFraction > p.EnterBelow && Matches(m.Effect, p.Unlocks))
            && !reached.Any(p => Matches(m.Effect, p.Unlocks))) return false;
        var current = reached.MinBy(p => p.EnterBelow);
        return current is null || !Matches(m.Effect, current.Locks);
    }

    // ---- The fight plan the session plays ------------------------------------------------------------------------

    /// <summary>A phase of the plan: its threshold and the moves the AI may pick in it.</summary>
    public sealed record PhasePlan(string Name, double EnterBelow, IReadOnlyList<Move> Moves, string? Note = null, bool Ballista = false,
        StageChange? Change = null, bool? Real = null, (string Action, double Seconds)[]? Parts = null, Partner? Partner = null);

    /// <summary>A boss's fight: its phases (the guides' thresholds; one phase without a guide), the adds its skills
    /// summon (one each per summon move: the counts are the .ais's), its rewards and its engage / death lines.</summary>
    public sealed record FightPlan(Boss Boss, IReadOnlyList<PhasePlan> Phases, IReadOnlyList<(string Variety, int Count)> Adds,
        Rewards Rewards, LineGroup? EngageLines, LineGroup? DeathLines);

    /// <summary>The moves the AI picks: those with their own action and a damage, a summon or a body move (dodges,
    /// stances and plain actions with a cooldown); the basic attack always. The triggered hits ride on them.</summary>
    public static bool Picked(Move m) => m.Selectable && m.Kind switch
    {
        MoveKind.Melee or MoveKind.AreaAttack or MoveKind.AreaSpell or MoveKind.Projectile or MoveKind.Summon => true,
        MoveKind.Dodge or MoveKind.Stance or MoveKind.Action => m.CooldownMs > 0,
        _ => false,
    };

    public static FightPlan Plan(Boss b)
    {
        var moves = Moves(b).Where(Picked).ToList();
        var rules = PhasesOf(b);
        var phases = new List<PhasePlan> { new("one", 1.0, [.. moves.Where(m => Usable(m, rules, 1.0))]) };
        foreach (var p in rules)
            phases.Add(new(p.Name, p.EnterBelow, [.. moves.Where(m => Usable(m, rules, p.EnterBelow))], p.Note, p.Ballista, p.Change, p.Real, p.Parts, p.Partner));
        var adds = moves.SelectMany(m => m.Summons).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count())).ToList();
        return new(b, phases, adds, RewardsOf(b), LinesFor(b, LineEvent.Engage), LinesFor(b, LineEvent.Death));
    }

    /// <summary>A move's damage as a multiple of the boss's attack hit at a level (the framework scales the boss's hit):
    /// a spell's average over the attack's average (spells do not use DamageMultiplier), an attack's more; 0 for a move
    /// with no damage.</summary>
    public static double DamageMore(Move m, Boss b, Poe2Monsters.LevelStats level)
    {
        double attack = level.Damage * b.DamageMultiplier / 100.0;
        if (m.IsSpell)
        {
            var hits = SpellAt(m, level.Level);
            double spell = hits.Sum(h => (h.Min + h.Max) / 2);
            return attack > 0 ? spell / attack : 0;
        }
        return m.Kind is MoveKind.Melee or MoveKind.AreaAttack or MoveKind.Projectile ? m.AttackMore : 0;
    }

    /// <summary>A spell move's hit as the session deals it: its damage at the level (summed over types), scaled like the
    /// boss's attack was (<paramref name="hit"/> is the boss's attack after its rarity and the server's damage scale,
    /// against DefaultMonsterStats damage × DamageMultiplier). Null for a move without spell damage or level stats.</summary>
    public static (int Min, int Max)? SpellHit(Move m, Boss b, Poe2Monsters.LevelStats? level, (int Min, int Max) hit)
    {
        if (!m.IsSpell || level is null) return null;
        var hits = SpellAt(m, level.Level);
        double min = hits.Sum(h => h.Min), max = hits.Sum(h => h.Max);
        if (max <= 0) return null;   // a damage over time only: the ground's ticks are not modelled (a Soulrend's: SpellDot)
        double scale = HitScale(b, level, hit);
        int lo = Math.Max(1, (int)Math.Round(min * scale));
        return (lo, Math.Max(lo, (int)Math.Round(max * scale)));
    }

    static double HitScale(Boss b, Poe2Monsters.LevelStats level, (int Min, int Max) hit) =>
        level.Damage * b.DamageMultiplier / 100.0 is > 0 and var attack ? (hit.Min + hit.Max) / 2.0 / attack : 1;

    /// <summary>What a Soulrend leaves on the player (its stat set has a damage over time and no hit), scaled as <see cref="SpellHit"/>; null for
    /// every other move.</summary>
    public static MonsterDot? SpellDot(Move m, Boss b, Poe2Monsters.LevelStats? level, (int Min, int Max) hit)
    {
        if (m.Skill.ActiveSkill != "monster_soulrend" || level is null || DamageSet(m.Skill) is not { Hit: null } set) return null;
        double seconds = set.ShapeStat("base_skill_effect_duration") / 1000.0;
        return seconds > 0 && SpellAt(m, level.Level).FirstOrDefault(d => d.PerSecond > 0) is { } dot
            ? new MonsterDot(dot.Type, dot.PerSecond * HitScale(b, level, hit), seconds) : null;
    }

    /// <summary>The triggered hit a selectable move without damage of its own fires: the boss's non-selectable move with
    /// damage whose id shares the most words with it (two at least, the boss prefix aside), or null.
    /// EASYamaTotemRelocate → GAYamaTotemRelocate. <see cref="Triggers"/> says it where the words mislead. A monster_dodge is
    /// a body move and fires none (Phanos's have only his name in common with his lacerates); nor does an action of which the data
    /// says that it strikes nobody (<see cref="StrikesNobody"/>) when it has only the boss's name in common with the best match.</summary>
    public static Move? TriggeredBy(Move m, IReadOnlyList<Move> all)
    {
        if (Triggers.TryGetValue(m.Effect, out var part))
        {
            if (part.Length == 0) return null;
            // (A variety of the boss may have the part under another id: Phanos's third, "...Sanctified". Then its words.)
            if (all.FirstOrDefault(t => t.Effect == part) is { } named) return named;
        }
        if (m.Skill.ActiveSkill == "monster_dodge") return null;
        var words = Words(m.Effect).Where(w => w.Length > 2 && !Ignored.Contains(w)).ToHashSet();
        Move? best = null; int bestScore = 1;
        foreach (var t in all)
        {
            if (t.Selectable || ReferenceEquals(t, m)) continue;
            if (!t.IsSpell && t.Kind is not (MoveKind.Melee or MoveKind.AreaAttack or MoveKind.Projectile)) continue;
            int score = Words(t.Effect).Count(words.Contains);
            if (score > bestScore) (best, bestScore) = (t, score);
        }
        return best is not null && StrikesNobody(m) && !SharesOwnWord(m, best, all) ? null : best;
    }

    // Skills whose clip's one event says what they do, and that is no blow: the hexes of the King in the Mists set a debuff ("debuff"), his
    // effigies are put down ("death_effigy"). Read from the .act's events (build 27491293).
    static readonly HashSet<string> PlacesOnly = new(StringComparer.Ordinal)
    {
        "EASVoodooKingHexNoMovementAllowed", "EASVoodooKingHexNoStandingAllowed", "EASVoodooKingSummonEffigy", "EASVoodooKingSummonDeathAuraEffigy",
    };

    // The events of a clip that only move, hide, show or turn the boss.
    static readonly System.Text.RegularExpressions.Regex MovesOnly = new(
        "^((un)?highlightable|temp(_start|_end)?|move_.*|rotate_.*|(hit|leave)_ground|(non_)?immune_invis|tele(_out)?|set_tele_target|reappear|return|warp_dash|portal_clone_.*|dash_(hide|reappear)|phase(in|out)|hide_buff_visuals)$");

    /// <summary>Whether the data says that an action strikes nobody: no stat set of it has damage, its class does nothing but play a clip
    /// (empty_action_...) or teleport, whose contact is the teleport itself, and no event of its clips could set off a blow. A contact, a shot's,
    /// a marker's or an unknown event leaves it open.</summary>
    public static bool StrikesNobody(Move m)
    {
        if (m.Skill.Sets.Any(s => s.Hit is not null || s.DotPerMinute is not null)) return false;
        if (PlacesOnly.Contains(m.Effect)) return true;
        string active = m.Skill.ActiveSkill ?? "";
        if (active.StartsWith("teleport", StringComparison.Ordinal)) return true;
        return active.StartsWith("empty_action", StringComparison.Ordinal) && m.Skill.Clips is { Length: > 0 } clips
            && clips.All(c => c.Events is null || c.Events.Keys.All(e => MovesOnly.IsMatch(e)));
    }

    /// <summary>Whether nothing but the boss's name links a move to the part whose hit it was given: no word of its own, no entry in <see cref="Triggers"/>.</summary>
    public static bool ByNameOnly(Move m, Move part, IReadOnlyList<Move> all) =>
        !ReferenceEquals(m, part) && !Triggers.ContainsKey(m.Effect) && !SharesOwnWord(m, part, all);

    // Whether two skills of a boss have a word in common beside his name: the words that more than half of his skills have.
    static bool SharesOwnWord(Move a, Move b, IReadOnlyList<Move> all)
    {
        var named = all.Count < 4 ? [] : all.SelectMany(m => Words(m.Effect).Distinct()).GroupBy(w => w).Where(g => g.Count() * 2 > all.Count).Select(g => g.Key).ToHashSet();
        var words = Words(a.Effect).Where(w => w.Length > 2 && !Ignored.Contains(w) && !named.Contains(w)).ToHashSet();
        return Words(b.Effect).Any(words.Contains);
    }

    /// <summary>Steps of a fight and the move each follows ("" for one that the fight itself starts): channelled skills with neither a cooldown nor
    /// an end in the data, so no attacks to pick at random. The King in the Mists did his ritual 11 times a minute so, and as the client speaks one
    /// of his lines (3.5 to 5.1 s) at every start of it and a new line stops the one before (0x1418cf470), he never finished one.
    /// Inferred, as his AI is not in the client: that the ritual comes after the effigy (its lines are TheKingInTheMists_ActivateEffigyRandom, its
    /// clip has teleport_to_ritual) and the vampire queen's dash through the blood waves after these (its id). The Prisoner's kneel is played by
    /// InstanceSessionPoe2.BallistaKneel. Doryani's constant lightning has a clip in stance4 of his .act alone, the floating mech's return
    /// (mech_return_start_01); the server does not serve that part of his fight.</summary>
    public static readonly IReadOnlyDictionary<string, string> Steps = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GSVoodooKingRitual"] = "EASVoodooKingSummonEffigy", ["GAVQCBloodWavesVampDash"] = "EASVQCBloodWaves", ["GSPrisonerKneel"] = "",
        ["GSDoryaniHumanBossConstantLightning"] = "",
    };

    /// <summary>The step that follows a move of the boss, or null.</summary>
    public static string? StepAfter(Boss b, Move m) => Steps.FirstOrDefault(s => s.Value == m.Effect && b.Skills?.Any(k => k.Effect == s.Key) == true).Key;

    /// <summary>How often the AI picks a move among the ready ones: the basic attack 4, the rest 2 (ours, as B2's), a step of the fight never.</summary>
    public static int Weight(Move m) => Steps.ContainsKey(m.Effect) ? 0 : m.Kind == MoveKind.Melee && m.CooldownMs == 0 ? 4 : 2;

    // ---- Rewards and tiers ---------------------------------------------------------------------------------------

    /// <summary>The sum of a stat over the boss's own mods (Special_Mods, Endgame_Mods).</summary>
    public static int ModStat(Boss b, string stat) => b.Mods?.Sum(m => m.Stats.TryGetValue(stat, out int v) ? v : 0) ?? 0;

    /// <summary>The boss tier its mods give (MonsterUniqueT2Boss / T3Boss: i_am_boss_of_tier), 0 without one.</summary>
    public static int Tier(Boss b) => b.Mods?.Select(m => m.Stats.TryGetValue("i_am_boss_of_tier", out int v) ? v : 0)
        .DefaultIfEmpty(0).Max() ?? 0;

    /// <summary>What the boss's own mods add to its drop and experience, beyond the unique rarity's (MonsterUnique3/4:
    /// +2400 % quantity, +1500 % rarity, applied by the session's rarity): item rarity and quantity %, experience %, the
    /// map key chance, a guaranteed rare, and the .ot's drop delay.</summary>
    public sealed record Rewards(int ItemRarityPercent, int ItemQuantityPercent, int ExperiencePercent, int MapKeyChance,
        bool GuaranteedRare, int DropDelayMs);

    public static Rewards RewardsOf(Boss b) => new(ModStat(b, "monster_dropped_item_rarity_+%"),
        ModStat(b, "monster_dropped_item_quantity_+%"), ModStat(b, "monster_slain_experience_+%"),
        ModStat(b, "monster_map_key_of_at_least_same_tier_as_current_map_drop_chance_%"),
        ModStat(b, "unique_monster_guarantee_one_rare") > 0, b.DropDelayMs ?? 0);

    /// <summary>Map boss scaling over its level (MonsterMapBossDifficulty BossLifePercentIncrease /
    /// BossDamagePercentIncrease): the client's rows are all 0 (stripped, like every *LifeScalingPerLevel table), so 0 here
    /// unless Game_POE2_MAP_BOSS_LIFE / Game_POE2_MAP_BOSS_DAMAGE (percent) set one.</summary>
    public static int MapBossLifePercent { get; set; } = EnvInt("Game_POE2_MAP_BOSS_LIFE");
    public static int MapBossDamagePercent { get; set; } = EnvInt("Game_POE2_MAP_BOSS_DAMAGE");

    static int EnvInt(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), out int v) ? v : 0;

    /// <summary>The kind of the placement in an area ("act4", "act5", "interlude", "trial", "map", "pinnacle"), null elsewhere.</summary>
    public static string? KindIn(Boss b, string area) =>
        b.Areas.FirstOrDefault(a => string.Equals(a.Area, area, StringComparison.OrdinalIgnoreCase))?.Kind;

    /// <summary>Life and damage more for a placement: the map boss scaling in maps, none elsewhere.</summary>
    public static (double Life, double Damage) PlacementMore(Boss b, string area) =>
        KindIn(b, area) == "map" ? (1 + MapBossLifePercent / 100.0, 1 + MapBossDamagePercent / 100.0) : (1, 1);

    /// <summary>A boss as it is placed in an area, with that placement's life and damage. Its skills hit by its attack's damage.</summary>
    public static Protocol.Instance.Poe2Monster Placed(Protocol.Instance.Poe2Monster m, Boss b, string area)
    {
        var (life, damage) = PlacementMore(b, area);
        Poe2Monsters.Attack? More(Poe2Monsters.Attack? a) => a is null ? null : a with
            { MinimumDamage = (int)Math.Max(0, Math.Round(a.MinimumDamage * damage)), MaximumDamage = (int)Math.Max(0, Math.Round(a.MaximumDamage * damage)) };
        return (life, damage) == (1, 1) ? m
            : m with { Object = m.Object with { Life = (uint)Math.Max(1, Math.Round(m.Object.Life * life)) }, Attack = More(m.Attack), Ranged = More(m.Ranged) };
    }
}
