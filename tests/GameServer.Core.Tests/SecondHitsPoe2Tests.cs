using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Every player skill used once on two living targets, near and far, each in a world of its own: every hit the server deals, by which part
/// of which skill, against what may cause it: the contact of the clip or the first projectile that left, and for a hit after a projectile the
/// flight to the target's edge. A part with a time of its own (fragments, an aftershock, an explosion, a chained hit) must not come before.
/// Game_POE2_SECOND_HITS names a file for the whole table. A skill that hits nobody here, or without a contact and a projectile, is written, not judged.</summary>
public class SecondHitsPoe2Tests(ITestOutputHelper output) : SkillSurveyKitPoe2
{
    const double Step = 0.005, Slack = 0.02, Edge = 9;   // cells: a body and the widest projectile

    sealed record Row(string Skill, string Effect, int Cells, string By, double Hit, double? Contact, double? Shot, double? Arrival, string Judged);

    static readonly Regex Shot = new(@"^lab-shot (\S+) actor (\d+) late (\S+) from ([^,]+),(\S+) way \S+ speed (\S+)$");
    static readonly Regex Blow = new(@"^lab-hit (\d+) by (\S*) actor (\d+) from \S+ at (-?\d+),(-?\d+) ");

    static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    static List<Row> Play(Poe2Gems.Gem gem, int cells)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), [new(gem.Hash, gem.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel), 0), .. Socketed(gem)],
            [Still(200 + cells, 200, Many), Still(204 + cells, 203, Many)], new Middle(0.5));
        s.PlayerClips = PresetWorldPoe2.Clips;
        if (WeaponFor(gem) is { Length: > 0 } weapon)
            s.Arrange("wear", 0.01, weapon.Contains("/Shields/") && BaseOf(5) is { } mace ? mace + " + " + weapon : weapon);
        s.Arrange("mana", 0.01, "on");
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        double t = 0.01;
        for (; t < 0.5; t += Frame) s.Tick(t);
        foreach (var charge in Enum.GetValues<ChargeTypePoe2>()) s.GainCharges(charge, 3, t);
        s.FillGlory(t);
        Fuel.Invoke(s, [1_000]);
        SkillsEastWorldPoe2.GiveCombo(s, skill, 20, t);
        List<(double At, Match Line)> shots = [], blows = [];
        double now = t;
        s.MonsterTrace = line =>
        {
            if (Shot.Match(line) is { Success: true } a) shots.Add((now - N(a.Groups[3].Value) / 1000, a));
            else if (Blow.Match(line) is { Success: true } b && b.Groups[3].Value == s.PlayerId.ToString(CultureInfo.InvariantCulture)) blows.Add((now, b));
        };
        double begun = t, release = t + (gem.Is("Channel") ? 1.2 : 0.05);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 200 + cells, 200), t);
        (double Start, double Seconds)? action = null;
        bool held = true;
        for (; t < begun + 6; t += Step)
        {
            now = t;
            if (held && t >= release) { s.Handle(Release, t); held = false; }
            if (s.LastPlayerAction is { } a && a.SkillId == skill && a.Start >= begun - 1e-6) action ??= (a.Start, a.Seconds);
            s.Tick(t);
        }
        if (action is not { } own) return [new(gem.Name, gem.Effect.Id, cells, "", 0, null, null, null, "no action")];
        double? contact = BlowTimesPoe2Tests.Contacts(s, gem.Effect.Id, own.Seconds) is { Length: > 0 } c ? own.Start + c[0] : null;
        double? shot = shots.Count > 0 ? shots.Min(x => x.At) : null;
        if (blows.Count == 0) return [new(gem.Name, gem.Effect.Id, cells, shots.Count > 0 ? shots[0].Line.Value : "", 0, contact - own.Start, shot - own.Start, null, $"no hit: {2L * Many - s.MonsterLife(0) - s.MonsterLife(1)} life lost otherwise")];
        return [.. blows.Select(b =>
        {
            (double X, double Y) at = (N(b.Line.Groups[4].Value), N(b.Line.Groups[5].Value));
            // The first moment any projectile that left could be at the target's edge.
            double? arrival = shots.Count == 0 ? null : shots.Min(x =>
            {
                double way = Math.Sqrt(Math.Pow(N(x.Line.Groups[4].Value) - at.X, 2) + Math.Pow(N(x.Line.Groups[5].Value) - at.Y, 2)) - Edge;
                return x.At + Math.Max(0, way) / Math.Max(1, N(x.Line.Groups[6].Value));
            });
            double? cause = shot is { } left && contact is { } touch ? Math.Min(left, touch) : shot ?? contact;
            string judged = cause is null ? "no cause known" : b.At < cause - Slack ? "BEFORE ITS CAUSE" : contact is null && arrival is { } there && b.At < there - Slack ? "BEFORE ITS ARRIVAL"
                : arrival is { } later && b.At < later - Slack ? "before the projectile" : "ok";
            return new Row(gem.Name, gem.Effect.Id, cells, b.Line.Groups[2].Value, b.At - own.Start, contact - own.Start, shot - own.Start, arrival - own.Start, judged);
        }).DistinctBy(r => (r.By, r.Judged))];
    }

    [Theory]
    [InParts(4)]
    [Trait("Speed", "Slow")]
    public void No_part_of_a_skill_hits_before_what_causes_it(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        string? file = Environment.GetEnvironmentVariable("Game_POE2_SECOND_HITS") is { Length: > 0 } named ? named : null;
        if (file is not null && part > 0) return;        // the first part writes the whole
        var cases = InPartsAttribute.Of(Player().SelectMany(g => new[] { 5, 30 }.Select(cells => (Gem: g, Cells: cells))), part, parts, whole: file is not null);
        var rows = new List<Row>[cases.Count];
        Parallel.For(0, cases.Count, i =>
        {
            try { rows[i] = Play(cases[i].Gem, cases[i].Cells); }
            catch (Exception e) { rows[i] = [new(cases[i].Gem.Name, cases[i].Gem.Effect.Id, cases[i].Cells, "", 0, null, null, null, "failed: " + e.GetType().Name + " " + e.Message)]; }
        });
        var all = rows.SelectMany(r => r).ToList();
        static string Ms(double? s) => s is { } x ? (x * 1000).ToString("0", CultureInfo.InvariantCulture) : "";
        var text = new StringBuilder("skill\teffect\tcells\tby\thit_ms\tcontact_ms\tshot_ms\tarrival_ms\tjudged\n");
        foreach (var r in all) text.Append($"{r.Skill}\t{r.Effect}\t{r.Cells}\t{r.By}\t{Ms(r.Hit)}\t{Ms(r.Contact)}\t{Ms(r.Shot)}\t{Ms(r.Arrival)}\t{r.Judged}\n");
        if (file is not null) File.WriteAllText(file, text.ToString());
        foreach (var g in all.GroupBy(r => r.Judged.Split(':')[0])) output.WriteLine($"{g.Count()} {g.Key}, {g.Select(r => r.Effect).Distinct().Count()} skills");
        double ok = all.Count(r => r.Judged == "ok");
        if ((file is not null ? [ok] : InPartsAttribute.Together(nameof(No_part_of_a_skill_hits_before_what_causes_it), part, parts, ok)) is { } together) Assert.True(together[0] > 100, "too few hits were measured");
        // Rending Dash cuts whom it passes, from its clip's dash_start on, before the contact (0x141c8b270; BlowTimesPoe2Tests).
        // Flicker Strike's action holds all its strikes, each a clip of its own: its first blow is measured in SkillsMonkStrikesPoe2Tests.
        // Stampede's footsteps strike by themselves while she runs, before the slam's contact (0x141e80f50); the slam itself stays judged.
        var early = all.Where(r => r.Effect is not ("RendingDashPlayer" or "FlickerStrikePlayer") && r is not { Effect: "StampedePlayer", By: "StampedePlayer" } && r.Judged.StartsWith("BEFORE", StringComparison.Ordinal)).Select(r => $"{r.Skill} at {r.Cells}: {r.By} at {Ms(r.Hit)}, contact {Ms(r.Contact)}, shot {Ms(r.Shot)}, arrival {Ms(r.Arrival)} {r.Judged}").ToList();
        Assert.True(early.Count == 0, $"{early.Count} early hits:\n{string.Join("\n", early)}");
    }
}
