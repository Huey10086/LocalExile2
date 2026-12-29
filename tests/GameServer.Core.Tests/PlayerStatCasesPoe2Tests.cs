using System.Globalization;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every case of Data/player-stat-cases.tsv: the stat changes the probe by the amount its text and the client's
/// calculators say while its condition holds, and by nothing while it does not.</summary>
public class PlayerStatCasesPoe2Tests
{
    public sealed record Case(string Stat, int Value, string Probe, string Scene, string Without, string Amount);

    static readonly string File = Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "player-stat-cases.tsv");

    static IEnumerable<Case> Cases() => System.IO.File.ReadLines(File).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t'))
        .Select(f => new Case(f[0], int.Parse(f[1], CultureInfo.InvariantCulture), f[2], f[3], f[4], f[5]))
        .Where(c => Only is null || System.Text.RegularExpressions.Regex.IsMatch(c.Stat, Only));

    // Game_POE2_STAT_CASES: a regular expression for the stats to measure, while one of them is worked on.
    static readonly string? Only = Environment.GetEnvironmentVariable("Game_POE2_STAT_CASES");

    static double Of(Case c) => double.Parse(c.Amount[(c.Amount.LastIndexOf(' ') + 1)..], CultureInfo.InvariantCulture);

    static double[] Gear(Case c)
    {
        var (probe, of) = c.Amount[(c.Amount.IndexOf(' ') + 1)..].Split('/') is [var a, var b] ? (a, double.Parse(b, CultureInfo.InvariantCulture)) : (c.Amount[(c.Amount.IndexOf(' ') + 1)..], 1);
        double In(PlayerStatBenchPoe2.Scene s) => PlayerStatBenchPoe2.Probes[probe.Replace('_', ' ')](s, null);
        return [In(PlayerStatBenchPoe2.Scenes[c.Scene]) - In(PlayerStatBenchPoe2.Plain), of];
    }

    static double Expected(Case c, double plain) => (c.Amount.Split(' ') is [var kind, _] ? kind : c.Amount) switch
    {
        "add" => plain + c.Value,
        "increased" => plain * (1 + c.Value / 100.0),
        "faster" => plain / (1 + c.Value / 100.0),
        // Once per 25 Dexterity, as the client's calculator has it (its text says 20), at most 12.
        "by_dexterity" => plain / (1 + Math.Min(12, (int)(PlayerStatBenchPoe2.Probes["dexterity"](PlayerStatBenchPoe2.Scenes[c.Scene], null) / 25) * c.Value) / 100.0),
        "less" => plain * (1 - c.Value / 100.0),
        "of" => plain + Of(c) * c.Value / 100,
        "fasterby" => plain / (1 + Of(c) * c.Value / 100),
        "increasedby" => plain * (1 + Of(c) * c.Value / 100),
        "worn" => plain + (plain - PlayerStatBenchPoe2.Measure(c.Probe, PlayerStatBenchPoe2.Scenes[c.Without], c.Stat, 0).Without) * c.Value / 100,
        // Five of the eight seconds of the share of what the hit took (the types' own resistances in it), in whole points.
        "recouped" => plain + (int)(PlayerStatBenchPoe2.Probes[c.Probe[..c.Probe.IndexOf(' ')] + " damage taken"](PlayerStatBenchPoe2.Plain, null) * c.Value / 100 * 5 / 8),
        "permyriad" => c.Value / 100.0,
        "unresisted" => plain / (1 - Of(c) / 100),
        "evasion" => plain + PlayerStatBenchPoe2.Probes["evasion"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100,
        "ofarmour" => plain + PlayerStatBenchPoe2.Probes["armour"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100,
        "each" => plain + Of(c) * c.Value,
        // Added to the weapon, of which its own attack deals this much at the character's level.
        "struck" => plain + Of(c) * c.Value * PlainAttackPoe2.Share("Melee1HMacePlayer", 100),
        "life_share" => plain + PlayerStatBenchPoe2.Probes["life"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100,
        "to" => Of(c), "permyriad_gear" => plain + Gear(c)[0] * c.Value / 10_000,
        "increasedbyone" => plain * (1 + Of(c) / 100),
        "thousandths" => plain + c.Value / 1000.0, "defends" => plain * c.Value / 100,
        "flask_life" => plain + PlayerStatBenchPoe2.Probes["life from a flask"](PlayerStatBenchPoe2.Plain, null) * c.Value / 100, "flask_mana" => plain + PlayerStatBenchPoe2.Probes["mana from a flask"](PlayerStatBenchPoe2.Plain, new Dictionary<string, int> { ["no_inherent_mana_regeneration"] = 1 }) * c.Value / 100,
        "half_cost" => plain + PlayerStatBenchPoe2.Probes["mana paid for a fireball"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100,
        "of_evasion" => plain + PlayerStatBenchPoe2.Probes["evasion"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100, "of_shield" => PlayerStatBenchPoe2.Probes["energy shield"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100,
        // By what the scene's own gear adds to a probe: "gear armour/8" is the value for every whole 8 of its armour.
        "gear" => plain + c.Value * Math.Floor(Gear(c)[0] / Gear(c)[1]), "gear%" => plain + c.Value * Gear(c)[0] / 100, "by_gear" => plain + Math.Floor(Gear(c)[0] / c.Value),
        "strength_asked" => plain + (int)(PlayerStatBenchPoe2.StrengthAsked(PlayerStatBenchPoe2.Scenes[c.Scene]) * c.Value / 100.0),
        "per_five_lowest" => plain * (1 + (int)(new[] { "strength", "dexterity", "intelligence" }.Min(a => PlayerStatBenchPoe2.Probes[a](PlayerStatBenchPoe2.Scenes[c.Scene], null)) / 5) * c.Value / 100.0),
        "per_four_dexterity" => plain + (int)(PlayerStatBenchPoe2.Probes["dexterity"](PlayerStatBenchPoe2.Scenes[c.Scene], null) / 4) * c.Value,
        // A bear's armour: 30 % of it apply to the elements by the form itself.
        "bear_armour" => plain * (Of(c) * 0.3 + 10 * 1000) / (Of(c) * (0.3 + c.Value / 100.0) + 10 * 1000),
        // This armour counts twice against the hit of 1,300.
        "armour_twice" => Of(c) is var a ? plain * (1 - 2 * a / (2 * a + 10 * 1300)) / (1 - a / (a + 10 * 1300)) : 0,
        "armour" => plain * (1 - Of(c) * c.Value / 100 / (Of(c) * c.Value / 100 + 10 * 1000)),
        "per_mana" => plain * (1 + (int)(PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Scenes[c.Scene]).Sheet.MaximumMana / Of(c)) * c.Value / 100.0),
        "per_strength" => plain * (1 + (int)(PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Scenes[c.Scene]).Sheet.Strength / Of(c)) * c.Value / 100.0),
        // The 75s in the sum of the shield's armour and evasion.
        "per_75_of_the_shield" => plain * (1 + PlayerStatBenchPoe2.ShieldDefences(PlayerStatBenchPoe2.Scenes[c.Scene]) / 75 * c.Value / 100.0),
        // What takes a penalty away: as in the scene without it.
        "as_without" => PlayerStatBenchPoe2.Measure(c.Probe, PlayerStatBenchPoe2.Scenes[c.Without], c.Stat, 0).Without,
        "add_intelligence" => plain + PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Scenes[c.Scene]).Sheet.Intelligence,
        "add_strength" => plain + PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Scenes[c.Scene]).Sheet.Strength,
        "per_ten_intelligence" => plain * (1 + PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Scenes[c.Scene]).Sheet.Intelligence / 10 * c.Value / 100.0),
        // Enfeeble's radius at the bench's gem level 20 is 31 units, x 1.41 (the root of 2, cut to whole percent) = 43.71, cut to 43; a unit is
        // a cell. The targets, of no size, stand at 0, 1, 2 ... cells from the curse: 44 of them.
        "enfeeble_radius" => Math.Floor(Math.Floor(31 * Math.Floor(100 * Math.Sqrt(1 + c.Value / 100.0) + 1e-9) / 100)) + 1,
        "area" when AreaSkills.ContainsKey(c.Probe) => plain + Gained(c.Probe, c.Value),
        "area" => plain * Math.Sqrt(1 + c.Value / 100.0),
        "area2" => plain * Math.Sqrt(1 + 2 * c.Value / 100.0),
        "life per second" => plain + PlayerStatBenchPoe2.Probes["life"](PlayerStatBenchPoe2.Plain, null) * c.Value / 100,
        // What the rate alone gives in the scene without its state.
        "of_without" => plain + PlayerStatBenchPoe2.Probes[c.Probe](PlayerStatBenchPoe2.Scenes[c.Without], null) * c.Value / 100,
        "mana_per_minute" => plain + PlayerStatBenchPoe2.Probes["mana"](PlayerStatBenchPoe2.Scenes[c.Scene] with { Stats = new Dictionary<string, int> { ["base_maximum_mana"] = 10_000 } }, null) * c.Value / 100 / 60,
        // Of a hit of 1000, what did not reach the player, five of its eight seconds.
        "prevented" => plain + (1000 - PlayerStatBenchPoe2.Probes["physical damage taken"](PlayerStatBenchPoe2.Scenes[c.Scene], null)) * c.Value / 100 * 5 / 8,
        // The base evasion under the armour's increases: half as much again; twice for the body armour's own part.
        "of_evasion_by_half" => plain + PlayerStatBenchPoe2.Probes["evasion"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100 * 1.5,
        "of_evasion_body_twice" => plain + (2 * PlayerStatBenchPoe2.Probes["evasion"](PlayerStatBenchPoe2.Scenes[c.Scene], null) - PlayerStatBenchPoe2.Probes["evasion"](PlayerStatBenchPoe2.Plain, null)) * c.Value / 100,
        // What the boots alone add, by the scene without the totem and the one without the boots.
        "of_boots" => plain + (PlayerStatBenchPoe2.Probes["armour"](PlayerStatBenchPoe2.Scenes[c.Without], null) - PlayerStatBenchPoe2.Probes["armour"](PlayerStatBenchPoe2.Scenes["with a mace"], null)) * c.Value / 100,
        // As the stat it adds to does, by twice the value.
        "like_attack_area2" => PlayerStatBenchPoe2.Measure(c.Probe, PlayerStatBenchPoe2.Scenes[c.Scene], "attack_area_of_effect_+%", 2 * c.Value).With,
        "mana_share" => plain + PlayerStatBenchPoe2.Probes["mana"](PlayerStatBenchPoe2.Scenes[c.Scene] with { Stats = new Dictionary<string, int> { ["base_maximum_mana"] = 5000 } }, null) * c.Value / 100,
        // The bench's bow at forty cells against 2,000 evasion.
        "accuracy_at_forty_cells" => Math.Round(100 * Poe2OffenceCalc.HitChance(Poe2OffenceCalc.AccuracyAtDistance((int)PlayerStatBenchPoe2.Probes["accuracy"](PlayerStatBenchPoe2.Scenes[c.Scene], null),
            Poe2OffenceCalc.DistanceScaled(-90, 0, c.Value), PlayerStatBenchPoe2.ArrowWay(PlayerStatBenchPoe2.Scenes[c.Scene])), 2000)),
        // Both sides of an area together; the targets have no size.
        "area_both_sides" => 2 * Math.Floor(plain / 2 * Math.Sqrt(1 + c.Value / 100.0)),
        // Twenty Rage give 20 % more attack damage, with five blades that much more of it.
        "rage_by_five_blades" => plain / 1.2 * (1 + (int)(20 * (1 + 5 * c.Value / 100.0)) / 100.0),
        // Beside Spell Echo's own 40 %.
        "echo_area" => plain * Math.Sqrt(1 + c.Value / 140.0),
        // For each whole 2 % of the scene's block chance.
        "per_two_block" => plain * (1 + (int)(PlayerStatBenchPoe2.Probes["block"](PlayerStatBenchPoe2.Scenes[c.Scene], null) / 2) * c.Value / 100.0),
        "per_block" => plain * (1 + PlayerStatBenchPoe2.Probes["block"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100),
        // Ten seconds of a rate per minute of a totem's life.
        "of_totem" => plain + PlayerStatBenchPoe2.Probes["totem life"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100 / 6,
        "recouped_here" => plain + PlayerStatBenchPoe2.Probes["physical damage taken"](PlayerStatBenchPoe2.Scenes[c.Scene], null) * c.Value / 100 * 5 / 8,
        "life per minute" => plain + PlayerStatBenchPoe2.Probes["life"](PlayerStatBenchPoe2.Plain, null) * c.Value / 100 / 60,
        _ => throw new ArgumentException(c.Amount),
    };

    // The skills whose reach these probes measure, in cells; their gem is level 20 (PlayerStatBenchPoe2.Enter).
    static readonly IReadOnlyDictionary<string, string> AreaSkills = new Dictionary<string, string>
        { ["nova reach"] = "IceNovaPlayer", ["slam reach"] = "EarthquakePlayer", ["grenade reach"] = "ExplosiveGrenadePlayer", ["curse reach"] = "EnfeeblePlayer" };

    // The client cuts an area's radius twice (poe2-offence-calc.md): the factor to a whole percent, the integer square root (0x142738790,
    // 0x141c0f0b0), and the radius to a whole unit (0x142738930). A few percent more area can so give nothing.
    static int CutRadius(string probe, int area)
    {
        var gem = PlayerStatBenchPoe2.GemOf(AreaSkills[probe]);
        int radius = gem.Effect.Stat(gem.At(20)!.Combat, 0, "active_skill_base_area_of_effect_radius"), percent = 0;
        while ((percent + 1) * (percent + 1) <= 100 * (100 + area)) percent++;
        return radius * percent / 100;
    }

    static double Gained(string probe, int area) => InstanceSessionPoe2.AreaCells(CutRadius(probe, area) - CutRadius(probe, 0));

    // Whole numbers are rounded once, a gain over a second at both its ends; a time is seen at the next frame,
    // the end of a damage over time at its next half second.
    // A critical hit doubles the rounding of what it doubles.
    static readonly string[] ActionTimes = ["attack seconds", "mace seconds", "bow seconds", "spell seconds", "spark seconds", "ice nova seconds", "lightning arrow seconds", "flameblast seconds", "warcry seconds"];
    // An increase that goes by the target is the share between two ranges with whole ends, at the place of the roll: half a point of the one times the
    // increase, half a point of the other, and the hit is rounded down once.
    static double ByTheTarget(int increased) => 0.5 * (1 + increased / 100.0) + 0.5 + 1;

    // Each type of a hit is rounded down, with the stat and without it: under a point for each type or hit, times what the stat makes of it.
    static double? RoundedDown(Case c) => (c.Probe, c.Stat) switch
    {
        ("fire spell critical hit", "critical_strikes_ignore_positive_elemental_resistances") => 3.35,     // the ball and its burst, x 1 / 0.6
        ("attack hit", "empowered_attack_damage_+%") => 4.01,                                              // physical, and Infernal Cry's fire, x 2
        ("grenade hit", "grenade_skill_damage_+%") => 4.01,                                                // physical and fire, x 2
        ("a hot grenade's fire", _) => 1.51,                                                               // x 1.5
        ("flameblast hit", _) => 3.76,                                                                     // one point, x 1.5, and x 2.5 of its stages
        ("the projectile after a parry", _) => 3.01,                                                       // two types, x 1.5
        ("bear hit", _) when c.Stat.Contains("to_gain_as") => 2.01,                                        // the one it has and the one it gains
        // 296 to 362, with the 30 % 385 to 470: 450.68, so 450. And 3139 to 3148, with the 50 % 4709.56, so 4709.
        ("attack hit", "damage_+%_for_4_seconds_when_you_kill_a_bleeding_enemy") or ("the second one an arrow goes through", "projectile_damage_+%_per_pierced_enemy") => ByTheTarget(c.Value),
        ("attack hit", "rage_effect_+%_per_blade_pillar_in_presence") => 1.67,                             // x 1.4 / 1.2, and half a point
        ("cold of a hit that a resisting enemy takes", _) => 0.11,                                         // read to a tenth
        _ => null,
    };
    // A weapon's own small hit is a whole number between two whole ends. With a stat that makes it k times as much the ends are k times as far
    // apart, but not the one step more the roll has: under k + 1 points between k times the one roll and the other.
    static double OfTheRoll(Case c, double plain, double expected) => c.Probe is "attack hit" or "bow hit" && plain is > 0 and < 100 && expected > plain ? expected / plain + 1 : 0;

    static double Slack(Case c) => RoundedDown(c) is { } rounded ? rounded : c.Probe is "hit of a trap armed five seconds" or "critical hit of a trap armed five seconds" or "hit of a trap armed forty seconds" ? 1.01   /* a small hit doubled: its rounding too */ : c.Probe is "fire spell critical chance" ? 0.011 : c.Probe is "ward" or "ailment threshold" ? 1.01 : c.Amount is "enfeeble_radius" ? 0 : c.Probe is "seconds of a light stun" ? 0.0021 : c.Probe is "the bell's hit after four Combo" or "lightning arrow hit after a rare one's heavy stun" ? 1.01 : c.Probe is "what Enfeeble gains with time" ? 1.8   /* half of one of its 29 percent */ : c.Probe is "seconds Combo lasts" ? 0.011 : c.Probe is "shield charge hit" ? 1.51   /* a small hit, whole numbers of each hand's part */ : c.Scene is "stunned just now" && c.Probe is "life in a second, bare" ? 10   /* the state ends a frame early */ : c.Probe.StartsWith("times stunned by") || c.Probe is "life left by a deadly hit" or "armour met by a hit" ? 0.021 : c.Probe is "mark use seconds" ? 0.051 : c.Probe is "slam reach" ? 1.01 : c.Amount.StartsWith("like_") ? 1e-6 : c.Probe is "melee reach" or "shock from a critical hit" or "a minion's walk after a critical hit" ? 1e-6 : c.Probe is "a bolt's flight" ? 0.0045 : c.Probe is "life on killing one hit before" or "Herald of Ice's burst" ? 0.51 : c.Probe is "life after a warcry" or "mana after a warcry" or "life from a banner" or "mana from a banner" ? 1.01 : c.Probe is "life a totem gets back in ten seconds" ? 13   /* looked at four times a second */ : c.Scene is "hit an enemy critically" && c.Probe.EndsWith(" hit") ? 2.01 : c.Probe is "minion attack seconds" or "totem attack seconds" ? 0.021 : c.Probe is "shield delay" ? 0.07 : c.Probe is "ignite seconds" or "poison seconds" or "bleeding seconds" ? 0.3 : ActionTimes.Contains(c.Probe) ? 0.0011 : c.Probe.EndsWith("seconds") ? 0.11 : c.Probe.EndsWith(" reach") ? 1.5 : c.Probe is "enfeebled" or "despaired" or "slowed by a curse" ? 0.00501 : c.Probe is "minion damage" or "totem damage" or "cold bow hit" ? 10
        : c.Probe is "a minion's return" or "seconds a caltrop lies" or "thirty Rage hold" or "warcry lasts" or "charm lasts" or "seconds of Parried" or "frost bomb cooldown" or "curse delay" or "fireball's flight" ? 0.07 : c.Probe.Contains("in a second") ? 1.01 : c.Probe is "fire spell hit" or "heavy attack hit" ? 2.01   // the projectile's hit and its explosion's, each rounded
        : c.Probe is "how far a totem goes" or "a hot grenade's fire" or "fire resistance of a charm" ? 0.51 : c.Probe is "nova reach after a kill" ? 1.5 : c.Probe is "Guard's seconds" or "Onslaught's seconds" or "life for a charge" or "mana for a charge" or "evasion lost to Blind" ? 0.1 : c.Probe.StartsWith("seconds of ") || c.Probe.StartsWith("Archon ") || c.Probe.EndsWith(" on you, seconds") ? 0.11 : c.Probe is "life" or "minion life" or "totem life" or "mana" or "energy shield" or "accuracy" or "deflection" or "strength" or "dexterity" or "intelligence" or "fireball cost" or "volcano cost" || c.Probe.EndsWith(" hit") || c.Probe.EndsWith("taken") || c.Probe.Contains("on a kill")
            || c.Probe.Contains(" from a flask") || c.Probe.Contains(" flask in all") || c.Probe is "mana from a life flask" or "Guard from a life flask" or "life from a life flask at once" or "life paid for a fireball" or "mana paid for a fireball" || c.Amount.StartsWith("gear%") || c.Probe.Contains(" back in ") ? 1.01 : 1e-6;

    [Theory]
    [InParts(8)]
    [Trait("Speed", "Slow")]
    public void Each_stat_does_what_its_text_says(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready) return;
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        var alone = new PlayerStatBenchPoe2.Alone();
        Parallel.ForEach(InPartsAttribute.Of(Cases(), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 4 }, c =>
        {
            try
            {
                var (plain, with) = PlayerStatBenchPoe2.Measure(c.Probe, PlayerStatBenchPoe2.Scenes[c.Scene], c.Stat, c.Value, alone);
                double expected = Expected(c, plain);
                double slack = Math.Max(Slack(c), OfTheRoll(c, plain, expected));
                // A tolerance of half the effect lets half the amount pass.
                if (2 * slack >= Math.Abs(expected - plain)) wrong.Add($"{c.Stat} {c.Value}: {c.Probe} in '{c.Scene}' expected {expected} from {plain}: too little for a tolerance of {slack}");
                if (!(Math.Abs(with - expected) <= slack) || with == plain) wrong.Add($"{c.Stat} {c.Value}: {c.Probe} in '{c.Scene}' {plain} -> {with}, expected {expected}");
                if (c.Without == "-") return;
                var (off, still) = PlayerStatBenchPoe2.Measure(c.Probe, PlayerStatBenchPoe2.Scenes[c.Without], c.Stat, c.Value, alone);
                if (!still.Equals(off)) wrong.Add($"{c.Stat} {c.Value}: {c.Probe} in '{c.Without}' {off} -> {still}, expected no change");
            }
            catch (Exception e) { wrong.Add($"{c.Stat}: {c.Probe} in '{c.Scene}': {e.GetBaseException().Message} {e.GetBaseException().StackTrace?.Split('\n')[0].Trim()}"); }
        });
        Assert.True(wrong.IsEmpty, string.Join("\n", wrong.Order()));
    }

    // A chance and a share of whole charges, which one use at the node's own value cannot show: Earthbreaker is counted over all rolls
    // (AscendancySlamsPoe2Tests), the charm nodes over forty kills (AscendancyBodiesPoe2Tests).
    static readonly string[] OfTheirOwn = ["aftershocks", "charm charges from a unique kill"];

    // The client cuts a radius to a whole unit (area to the nearest percent 0x142738670, its root to a whole percent 0x142738790, the
    // radius 0x142738930), which hides a node's few percent on most radii. So a node is measured on a skill whose area is less by the
    // same stat: by the percent, from 0 to 80, at which the node's own are the most whole units. Those units are what is expected.
    static readonly Dictionary<string, string> ReachOf = new() { ["nova reach"] = "IceNovaPlayer", ["curse reach"] = "EnfeeblePlayer", ["wide slam reach"] = "HammerOfTheGodsPlayer", ["grenade reach"] = "ExplosiveGrenadePlayer" };

    static int Units(double radius, int areaPercent) => (int)((float)radius * ((int)(MathF.Sqrt((100 + areaPercent) / 100f) * 100f) / 100f));

    static (int Less, double Cells) AreaBase(Case c)
    {
        // War Banner's 41 units and one a level, at 20.
        double radius = c.Probe is "banner reach" ? 61 : ((IReadOnlyDictionary<string, int>)WornStats.Call(PlayerStatBenchPoe2.World(PlayerStatBenchPoe2.Plain, null, ReachOf[c.Probe]), "SkillStatBag", InstanceGemsPoe2.GemSkillId(0))!)["active_skill_base_area_of_effect_radius"];
        int Gain(int less) => Units(radius, c.Value - less) - Units(radius, -less);
        int best = Enumerable.Range(0, 81).MaxBy(Gain);
        Assert.True(Gain(best) >= 2, $"{c.Stat} {c.Value}: {Gain(best)} units of {radius} at most");   // more than the slack of a reach
        return (best, InstanceSessionPoe2.AreaCells(Gain(best)));
    }

    /// <summary>The ascendancy nodes that are such stats alone, each allocated: every case of its stats with the node's own
    /// value. scripts/re/poe2/keystone_ledger.py marks the same nodes, those whose every stat has a case.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Each_plain_ascendancy_node_does_what_its_text_says()
    {
        if (!PresetWorldPoe2.Ready) return;
        var cases = Cases().ToLookup(c => c.Stat);
        var nodes = Enumerable.Range(Poe2Passives.FirstGraphId, ushort.MaxValue - Poe2Passives.FirstGraphId).Select(id => PresetWorldPoe2.Passives.Find((ushort)id))
            .OfType<Poe2Passives.Node>().Where(n => n.Id.StartsWith("Ascendancy", StringComparison.Ordinal) && n.GrantedGem is null && n.Stats.Count > 0
                && n.Stats.All(s => cases.Contains(s.Id))).ToList();
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        // A chance that the item cases show at 100 % is counted over all rolls at the node's own ("another ... charge").
        Parallel.ForEach(nodes.SelectMany(n => n.Stats.SelectMany(s => cases[s.Id].Where(c => !c.Probe.EndsWith(" charges from one", StringComparison.Ordinal) && !OfTheirOwn.Contains(c.Probe)).Select(c => (Node: n, Case: c with { Value = s.Value })))),
            new ParallelOptions { MaxDegreeOfParallelism = 4 }, x =>
        {
            var (n, c) = x;
            try
            {
                if (c.Probe is "slam reach") c = c with { Probe = "wide slam reach" };
                if (c.Amount is "enfeeble_radius") c = c with { Amount = "area" };
                bool reach = c.Amount == "area" && (ReachOf.ContainsKey(c.Probe) || c.Probe is "banner reach");
                var area = reach ? AreaBase(c) : default;
                double Of(string scene, bool with)
                {
                    var set = PlayerStatBenchPoe2.Scenes[scene] with { Nodes = with ? [n.GraphId] : null };
                    if (area.Less > 0) set = set with { Stats = new Dictionary<string, int>(set.Stats ?? new Dictionary<string, int>()) { [c.Stat] = (set.Stats?.GetValueOrDefault(c.Stat) ?? 0) - area.Less } };
                    // A bare bow's hit of 6 is too small to show a node's few percent.
                    if (c.Probe is "bow hit" && set.Stats is null)
                        set = set with { Stats = new Dictionary<string, int> { ["attack_minimum_added_physical_damage"] = 10_000, ["attack_maximum_added_physical_damage"] = 10_000 } };
                    return PlayerStatBenchPoe2.ProbeOf(c.Probe)(set, null);
                }
                // Whole numbers a case's round value hides: half a point, for the armour broken by a hit one of the hit's and one of its own.
                double slack = Math.Max(Slack(c), c.Probe switch { "block" or "Spirit reserved" or "bow hit" or "the enemy's critical bonus" => 0.5, "armour broken" => 2, _ => 0 });
                double plain = Of(c.Scene, false), with = Of(c.Scene, true), expected = reach ? plain + area.Cells : Expected(c, plain);
                if (!(Math.Abs(with - expected) <= Math.Max(slack, OfTheRoll(c, plain, expected))) || with == plain) wrong.Add($"{n.GraphId} {n.Name}, {c.Stat} {c.Value}: {c.Probe} in '{c.Scene}' {plain} -> {with}, expected {expected}");
                if (c.Without != "-" && !Of(c.Without, true).Equals(Of(c.Without, false))) wrong.Add($"{n.GraphId} {n.Name}, {c.Stat}: {c.Probe} changes in '{c.Without}'");
            }
            catch (Exception e) { wrong.Add($"{n.GraphId} {n.Name}, {c.Stat}: {c.Probe} in '{c.Scene}': {e.Message} {e.StackTrace?.Split('\n')[0].Trim()}"); }
        });
        Assert.True(wrong.IsEmpty, $"{wrong.Count} wrong:\n" + string.Join("\n", wrong.Order()));
        Assert.True(nodes.Count >= 150, $"{nodes.Count} nodes");
    }
}
