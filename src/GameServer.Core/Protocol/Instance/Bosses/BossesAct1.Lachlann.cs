using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Lachlann's fight as the one recording of the official server shows it (32 s, 28 Dec 2026, build 1.0.1; Agents/docs/poe2-act1-bosses.md, "Lachlann as
/// recorded"): five attacks one after the other whatever her distance, then only his two-blow sweep. Seen ONCE: the row is that fight's, the moments inside
/// a clip are the clip's. <c>Game_POE2_LACHLANN_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class LachlannRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LACHLANN_RECORDED") != "0";

    /// <summary>Whether his wife's ghost strikes as her clip does (circle_player_01: 33 contacts on a ring of 20 cells, then her slam) and she, the surge and the
    /// children are unique; <c>Game_POE2_LACHLANN_GHOST_CLIP=0</c>: a wound where she is each tenth of a second, no slam, all of them ordinary monsters.</summary>
    public static bool GhostClip { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LACHLANN_GHOST_CLIP") != "0";
}

public static partial class Act1BossScripts
{
    public static BossScriptPoe2 LachlannScript => LachlannRecordedPoe2.Enabled ? LachlannRecorded : LachlannByGuides;

    public const string LachlannGhost = "Metadata/Monsters/BitterGuy/BitterGuyWifeGhost";
    public const string LachlannChild1 = "Metadata/Monsters/BitterGuy/BitterGuyChild1Surge_", LachlannChild2 = "Metadata/Monsters/BitterGuy/BitterGuyChild2Surge";

    static BossScriptPoe2 LachlannRecorded => LachlannByGuides with
    {
        // Recorded: he talked while she stood before him and struck first when she was 25 cells away.
        Intro = new BossIntroPoe2 { TriggerCells = 30, Seconds = 1.5 },
        Arena = new BossArenaPoe2 { RadiusCells = 110, ResetAfterSeconds = 8 },
        Rest = _ => 0,
        Adds = [(LachlannGhost, 1), (LachlannWife, 1), (LachlannSurge, 1), (LachlannChild1, 1), (LachlannChild2, 1)],
        // Recorded: all four are of rarity 3 (the data's unique: 35 % less damage).
        UniqueAdds = LachlannRecordedPoe2.GhostClip ? [LachlannGhost, LachlannSurge, LachlannChild1, LachlannChild2] : [],
        Opens = "BitterGuySlamIntro",
        OpensThen = ["BitterGuySummonWife", "BitterGuySummonSwarm", "BitterGuyEmptyActionChildSummon", "BitterGuyBrutusSlam"],
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Moves =
                [
                    // Five of five after the opening, from 21 to 25 cells, though SlamIntro was ready each time and the surge twice.
                    BossMovePoe2.Melee("BitterGuySweepMelee", weight: 4),
                    // The opening's five are taken once each: their weight 0 leaves them out of every later choice.
                    BossMovePoe2.Circle("BitterGuySlamIntro", radiusCells: 16, delaySeconds: 1.04, weight: 0, cooldown: 7, at: BossAim.Ahead) with { Use = SlamsBehindToo, MaxCells = 120 },
                    BossMovePoe2.Custom("BitterGuySummonWife", CallsTheGhost, weight: 0, cooldown: 30, maxCells: 120),
                    BossMovePoe2.Custom("BitterGuySummonSwarm", CallsTheFamily, weight: 0, cooldown: 20, maxCells: 120),
                    BossMovePoe2.Custom("BitterGuyEmptyActionChildSummon", RaisesTheStorm, weight: 0, cooldown: 30, maxCells: 120),
                    BossMovePoe2.Cone("BitterGuyBrutusSlam", rangeCells: 50, halfAngle: 30, delaySeconds: 1.9, weight: 0, cooldown: 20) with { Use = SlamsBehindToo },
                ],
            },
        ],
    };

    // The blow behind him: BitterGuySlamBack at the clip's "slamback" (SlamIntro, 2.12 s) or "slam" (BrutusSlam, 1.90 s), a triggered part of its own.
    static IEnumerable<byte[]> SlamsBehindToo(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        const string back = "BitterGuySlamBack";
        string at = cast.Move.Effect == "BitterGuySlamIntro" ? "slamback" : "slam";
        double when = b.SkillEventSeconds(cast.Move.Effect!, at) is [var own, ..] ? own : at == "slamback" ? 2.116 : 1.903;
        var place = b.SkillEventPlaces(cast.Move.Effect!, at) is [{ } p, ..] ? (StrikePlace?)p : null;
        b.At(cast, when, t => StruckPart(b, back, place is { } spot ? BossPartsPoe2.OnBoss(b, b.Cell(t), cast.At, spot) : b.Cell(t), 18, cast.Damage, t));
        return [];
    }

    // A part of his that strikes a circle at a place, as the client draws it.
    static IEnumerable<byte[]> StruckPart(BossContextPoe2 b, string part, (int X, int Y) at, double radius, (int Min, int Max) damage, double now, double grows = 0)
    {
        if (b.SkillData(part) is not { } skill || !b.HitGeometry(skill, at, at, damage, now))
            b.HitCircleLater(part, at, radius, damage, now + grows);
        return TriggeredPartActions && b.SkillData(part) is not null ? [b.TriggeredPart(part, at)] : [];
    }

    // ---- His wife's ghost ----

    // Recorded once: there 0.90 s after the call began, 13 cells before him; stands 0.67 s, rushes at her (45 cells a second in the first half second), and
    // from 8 cells on (her variety's maximumAttackDistance; 8.2 recorded) her action begins; she keeps 8 off (7.7 to 9.7 for the 1.06 s the player was that near)
    // and follows at 14 a second until the clip's "stopmoving" (5.17 s), then at a fifth; gone 7.06 s after
    // the action's start. The official server places her thirty times a second (S>C 0x1dd), so does ours (each tenth, she went in jumps of five cells on the client, 29 Dec). The place she goes to is where the player is at that moment (31 of 31 orders of her daemon).
    internal const double GhostComes = 0.90, GhostStands = 0.67, GhostRush = 45, GhostHunts = 14, GhostSlows = 6.75, GhostSlow = 0.2, GhostStays = 8.62;
    // Her clip circle_player_01, seconds after her action: 33 contacts, each a wound (BitterGuyWifeDamage2) and cold ground at the contact's own place, 15 to 24 cells
    // from her (33 of 33 recorded cells are her cell + the clip's place x 0.092, not turned by her way), so that her middle is safe; at "groundimpact" her slam.
    internal const double GhostStops = 5.17, GhostSlams = 6.821, GhostActsFor = 7.06, GhostSlamGrows = 0.1;
    internal const double GhostNear = 10, GhostKeeps = 8, GhostTick = 0.1, GhostStep = 1 / 30.0;

    static IEnumerable<byte[]> CallsTheGhost(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double stomps = b.SkillEventSeconds(cast.Move.Effect!, "stomp") is [var s, ..] ? s : 0.868;
        b.At(cast, stomps, t => StruckPart(b, "BitterGuyStomp", b.Cell(t), 18, cast.Damage, t));
        b.At(cast, GhostComes, t =>
        {
            var from = NearestWalkable(b, Toward(b.Cell(t), cast.At, 14));
            if (b.WakeDaemon(LachlannGhost, from, t) is not { } ghost) return b.Summon(LachlannWife, 1, from, 0, t);   // a data folder without her
            var hunt = new GhostHunt { At = (from.X, from.Y), Since = t, Last = t + GhostStands, Ends = t + GhostStays, Slows = t + GhostSlows };
            b.Schedule(t + GhostStands, h => Hunts(b, ghost.K, hunt, h));
            return ghost.Sent;
        });
        return [];
    }

    sealed class GhostHunt
    {
        public (double X, double Y) At;
        public double Since, Last, Wounds, Ends, Slows;
        public bool Circles;
    }

    // Her next step, null when her time is over. Asked of the end itself, not of her age: (since + 8.62) - since can fall short of 8.62, and she then took her last
    // step without end (29 Dec, in our game: 315,000 messages in 40 s, his loot 30 s late).
    internal static double? GhostsNext(double ends, double now) => now >= ends ? null : Math.Min(now + GhostStep, ends);

    static IEnumerable<byte[]> Hunts(BossContextPoe2 b, int ghost, GhostHunt hunt, double now)
    {
        if (!b.MonsterAlive(ghost)) return [];
        if (GhostsNext(hunt.Ends, now) is not { } next) return b.ReleaseDaemon(ghost, now);
        b.Schedule(next, t => Hunts(b, ghost, hunt, t));
        var her = b.PlayerCell(now);
        double far = Math.Sqrt(Math.Pow(her.X - hunt.At.X, 2) + Math.Pow(her.Y - hunt.At.Y, 2));
        List<byte[]> sent = [];
        double keeps = LachlannRecordedPoe2.GhostClip ? GhostKeeps : 0;
        if (!hunt.Circles && far <= (keeps > 0 ? keeps + 0.01 : GhostNear))
        {
            hunt.Circles = true;
            sent.Add(b.Session.GhostActs(ghost, 0, her, atPlayer: true, now));
            if (LachlannRecordedPoe2.GhostClip) GhostStrikes(b, ghost, hunt, now);
        }
        double step = Math.Min(Math.Max(0, far - keeps), (now - hunt.Last) * (hunt.Circles ? GhostHunts * (now >= hunt.Slows ? GhostSlow : 1) : GhostRush));
        hunt.Last = now;
        if (step > 0) hunt.At = (hunt.At.X + (her.X - hunt.At.X) / far * step, hunt.At.Y + (her.Y - hunt.At.Y) / far * step);
        (int X, int Y) at = ((int)Math.Round(hunt.At.X), (int)Math.Round(hunt.At.Y));
        sent.Add(b.Session.StandBossAt(ghost, at, now));
        if (LachlannRecordedPoe2.GhostClip || !hunt.Circles || now < hunt.Wounds) return sent;
        hunt.Wounds = Math.Max(hunt.Wounds + GhostTick, now + GhostTick - GhostStep);
        sent.Add(b.Session.GhostTriggers(ghost, 1, at, null));
        sent.AddRange(b.HitAs("BitterGuyWifeDamage", () => b.HitCircle(at, 9, SpellDamage(b, 3.0), now)));
        ColdGround(b, at, now);
        return sent;
    }

    // What her action does, by the events of its clip (the recorded times without the data).
    static void GhostStrikes(BossContextPoe2 b, int ghost, GhostHunt hunt, double start)
    {
        var clips = b.Session.AnimationClips;
        double Event(string name, double otherwise) => clips.KeyEventMs(LachlannGhost, "Puncture", name) is [var ms, ..] ? ms / 1000.0 : otherwise;
        hunt.Slows = start + Event("stopmoving", GhostStops);
        hunt.Ends = start + GhostActsFor;
        (int X, int Y) Cell() => ((int)Math.Round(hunt.At.X), (int)Math.Round(hunt.At.Y));
        var contacts = clips.KeyEventMs(LachlannGhost, "Puncture", "contact") ?? [];
        var places = clips.KeyEventPlaces(LachlannGhost, "Puncture", "contact") ?? [];
        double told = start;
        for (int n = 0; n < contacts.Length && n < places.Count; n++)
        {
            if (places[n] is not { } place) continue;
            double at = start + contacts[n] / 1000.0;
            // Not turned: the ring keeps to the map's axes whatever her way.
            (int X, int Y) There() => Poe2GeometryAttack.ContactCell(Cell(), (0, -1), place);
            // The bot sees her sweep on to the next place from the last one, as a player does.
            told = at;
            var on = new ClipEventPoe2(2, contacts[n] / 1000f, ClipEventPoe2.Contact, (place.X, place.Y, 0));
            b.Schedule(at, t =>
            {
                if (!b.MonsterAlive(ghost)) return [];
                var there = There();
                ColdGround(b, there, t);
                return [b.Session.GhostTriggersAt(ghost, 1, on, Cell()), .. b.HitAs("BitterGuyWifeDamage2", () => b.HitCircle(there, 9, SpellDamage(b, 3.0), t))];
            });
        }
        // Her slam (BitterGuyWifeSlam: radius 20, +200 % of her own hit, 0.1 s to grow).
        double slams = start + Event("groundimpact", GhostSlams);
        b.Schedule(slams, t =>
        {
            if (!b.MonsterAlive(ghost)) return [];
            var at = Cell();
            ColdGround(b, at, t);
            b.Schedule(t + GhostSlamGrows, h => b.HitAs("BitterGuyWifeSlam", () => b.HitCircle(at, 20, GhostSlam(b.Session.MonsterAt(ghost)), h)));
            return [b.Session.GhostTriggersAt(ghost, 2, new ClipEventPoe2(2, (float)(slams - start), 0x9993), at)];
        });
    }

    internal static (int Min, int Max) GhostSlam(Poe2Monster ghost)
    {
        double more = 3 * Poe2Bosses.HitRescale;   // BaseMultiplier 20000
        return ghost.Attack is { } a ? (Math.Max(1, (int)Math.Round(a.MinimumDamage * more)), Math.Max(1, (int)Math.Round(a.MaximumDamage * more))) : (0, 0);
    }

    // CGEBitterGuyColdGroundDegen: 30 s, its cold over time from the data; grounds that would lie on one another are left out (the official server lays one each tenth of a second; ours counts each).
    static void ColdGround(BossContextPoe2 b, (int X, int Y) at, double now)
    {
        var laid = b.Keeps<ColdPlaces>().At;
        laid.RemoveAll(p => now - p.At >= 30);
        if (laid.Any(p => CellsBetween(p.Cell, at) < 5)) return;
        laid.Add((at, now));
        b.LeaveGround("CGEBitterGuyColdGroundDegen", at, now);
    }

    sealed class ColdPlaces { public readonly List<((int X, int Y) Cell, double At)> At = []; }

    // ---- The surge and the storm ----

    // Recorded once: his wife and the two children together 14 cells before him at the clip's contact (2.36 s), each through its one action and gone after 1.7 s.
    static IEnumerable<byte[]> CallsTheFamily(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double comes = b.SkillEventSeconds(cast.Move.Effect!, "contact") is [var c, ..] ? c : 2.361;
        b.At(cast, comes, t =>
        {
            var from = NearestWalkable(b, Toward(b.Cell(t), cast.AimNow, 14));
            List<byte[]> sent = [.. b.Summon(LachlannSurge, 1, from, 0, t)];
            foreach (var child in (string[])[LachlannChild1, LachlannChild2])
                if (b.WakeDaemon(child, from, t) is { } c)
                {
                    sent.AddRange(c.Sent);
                    b.Schedule(t + 0.05, h => b.MonsterAlive(c.K) ? [b.Session.GhostActs(c.K, 0, b.PlayerCell(h), atPlayer: true, h)] : []);
                    b.Schedule(t + 1.7, h => b.ReleaseDaemon(c.K, h));
                }
            return sent;
        });
        return [];
    }

    // Recorded once: at the clip's "ripples" (1.40 s) the storm rises where she stands, at 2.42 s it comes down there and leaves cold ground.
    internal const double StormFalls = 2.42;

    static IEnumerable<byte[]> RaisesTheStorm(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double rises = b.SkillEventSeconds(cast.Move.Effect!, "ripples") is [var r, ..] ? r : 1.40;
        var at = cast.At;
        b.At(cast, rises, t => StruckPart(b, "GSBitterGuyStormUp", at = b.PlayerCell(t), 15, SpellDamage(b, 2.5), t, 0.484));
        b.At(cast, StormFalls, t =>
        {
            ColdGround(b, at, t);
            return StruckPart(b, "GSBitterGuyStormDown", at, 15, SpellDamage(b, 15.3), t, 0.720);
        });
        return [];
    }
}
