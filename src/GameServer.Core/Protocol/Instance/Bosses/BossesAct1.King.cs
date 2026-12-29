using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The King in the Mists' fight as one recording of the official server shows it (ONE fight of 76 s, 28 Dec 2026, build 1.0.1; PORTING-POE2.md, "The King in
/// the Mists as recorded"). The order of his moves is that fight's; that it is always the same is not known.
/// <c>Game_POE2_KING_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class KingRecordedPoe2
{
    /// <summary>Whether the bomb, the effigy and the hex of the King come when his clip reaches them, a slow or freeze in the middle of it counted (env
    /// <c>Game_POE2_KING_PARTS_SLOWED</c>, on unless "0": at the speed he had when he began). Our client, 29 Dec, 1.0.1: chilled from 1.85 s on, the bomb's clip ran at
    /// 0.74 and the ball left at 3.85 s, while the server had it land at 3.26.</summary>
    public static bool PartsFollowSlow { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_KING_PARTS_SLOWED") != "0";

    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_KING_RECORDED") != "0";

    /// <summary>The altar he comes to and which his blood and his swarms go out from.</summary>
    public const string BossAltar = "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyBossRitualAltar";
    /// <summary>MiscBeams VoodooKingRitualBloodBeam's hash.</summary>
    public const uint BloodBeam = 1169483850;
}

public static partial class Act1BossScripts
{
    /// <summary>His real effigy ("Affliction Totem"); <see cref="AfflictionTotem"/> is another monster.</summary>
    public const string KingEffigy = "Metadata/Monsters/VoodooKing/VoodooKingDeathEffigy";

    const string KingShot = "MPSVoodooKing2SpellProjectile", KingCascade = "GTVoodooKingVineCascade", KingSlam = "GAVoodooKingVineSlam",
        KingSummon = "EASVoodooKingSummonEffigy", KingHex = "EASVoodooKingHexNoMovementAllowed", KingChange = "EASVoodooKingBecomeATree",
        TreeShot = "MPSVoodooKing3SpellProjectile", TreeBomb = "GPSVoodooKingBugBomb", KingBlood = "CGEVoodooKing2CorrptedBloodDegen",
        CascadeSmall = "GAVoodooKingVineCascadeSmall", CascadeBig = "GAVoodooKingVineCascadeBig";

    // Farther than he ever used one: the shots' own reach (120 cells x 0.6). The cascade was begun from up to 63.
    const double KingFar = 72;
    // The change: his morph_01, 10466 ms; the tree acts 0.03 s after he is gone (10.458 and 10.490 s, once).
    const double KingLeavesAfter = 10.458, TreeActsAfter = 10.49;
    // teleport_in_01, his start clip.
    const double StartClip = 0.633;

    static BossScriptPoe2 KingRecorded => new()
    {
        // 0.65 s from his creation to his first move. Officially CTS1BossFightStart runs from his creation without a message of its own; ours sends it as an action.
        // His .ot draws him only with emerge 1; officially it is 1 in the first state message, 0.02 s after his creation.
        Intro = new BossIntroPoe2 { TriggerCells = 50, Seconds = 0.65, StartStates = [("emerge", 1)] },
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(KingEffigy, 3)],
        // His life bar, first_aggro, light, the stance and the tapering buff come as the start clip ends (recorded once, 0.65 s after his creation; the buff so in
        // all four starts recorded with this skill). Not why our client showed no start clip (2 of 2, 29 Dec): Fungus and Husband got buff and bar at once and played theirs.
        BarAfterSeconds = StartClip,
        NextVariety = KingInTheMistsTreant,
        Rest = _ => 0,
        WalksToMoves = true,
        OnAggro = (b, now) =>
        {
            KingBloodRuns(b, now + 4.356, 5.0);
            b.Schedule(now + 0.22, t => b.Session.BuffOn(b.Index, "ritual_blank_buff", double.PositiveInfinity, t));
            b.Schedule(now + StartClip, _ => [.. b.TellStance(1), .. b.SetState("light", 1)]);
            return [];
        },
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0)
            {
                Order = [KingCascade, KingShot, KingShot, KingSlam, KingShot, KingShot, KingSummon, KingHex, KingCascade, KingShot, KingShot, KingShot, KingShot,
                    KingShot, KingShot, KingShot, KingCascade, KingShot, KingShot, KingShot, KingShot, KingShot, KingSlam],
                Moves =
                [
                    KingShoots(KingShot, 4.5),
                    BossMovePoe2.Custom(KingCascade, CascadeRuns, weight: 2, cooldown: 10, maxCells: KingFar),
                    KingSlams,
                    BossMovePoe2.Custom(KingSummon, EffigyRises, cooldown: 25, maxCells: KingFar),
                    BossMovePoe2.Custom(KingHex, HexLands, cooldown: 25, maxCells: KingFar),
                ],
            },
            // 892 of 3567 life: untouchable at once, the action he is in runs out, then he turns.
            new BossPhasePoe2("transform", EnterBelow: 0.25)
            {
                EnterEffect = KingChange,
                EnterSeconds = 10.466,
                OnReached = (b, now) =>
                {
                    b.Untargetable(double.PositiveInfinity, now);
                    b.Schedule(now + 0.19, t => b.Session.BuffOff(b.Index, "ritual_blank_buff"));
                    return b.Session.BuffOn(b.Index, "hidden_monster", double.PositiveInfinity, now);
                },
                OnEnter = KingTurns,
                Moves = [],
            },
        ],
    };

    static BossScriptPoe2 KingTreantRecorded => new()
    {
        Arena = new BossArenaPoe2 { RadiusCells = 80, ResetAfterSeconds = 8 },
        Adds = [(KingEffigy, 3)],
        FirstMoveAfter = 0.074,     // from his first buff to the slam, once
        Rest = _ => 0,
        WalksToMoves = true,
        OnAggro = (b, now) =>
        {
            KingBloodRuns(b, now + 2.932, 6.0);
            SwarmsRun(b, now + 2.437);
            b.Schedule(now + 0.03, t => b.Session.BuffOn(b.Index, "ritual_blank_buff", double.PositiveInfinity, t));
            return b.SetState("light", 1);
        },
        Phases =
        [
            new BossPhasePoe2("treant", EnterBelow: 1.0)
            {
                Order = [KingSlam, TreeBomb, KingSummon, KingHex, TreeShot, TreeShot, KingSlam, TreeShot, TreeShot],
                Moves =
                [
                    // The tree walks (18 cells a second), as he does not. Recorded on the official server, 28 Dec, 1.0.1: from 36 cells to 28 before a slam (the other began at 27),
                    // and once from 67 to 36 before a shot; it began none of its five shots from farther.
                    KingShoots(TreeShot, 3.05) with { HitPerContact = true, WalksWithin = 36 },
                    KingSlams with { MaxCells = 28, WalksWithin = 28 },
                    BossMovePoe2.Custom(TreeBomb, BombFalls, cooldown: 20, maxCells: KingFar),
                    // The same skill as before, not SummonDeathAuraEffigy.
                    BossMovePoe2.Custom(KingSummon, EffigyRises, cooldown: 25, maxCells: KingFar),
                    BossMovePoe2.Custom(KingHex, HexLands, cooldown: 25, maxCells: KingFar),
                ],
            },
        ],
        KillFlags = ["CanopyQuestBossDefeated"],
    };

    // His own projectile (Projectiles/VoodooKingSpellProj, 800 units a second; the tree's three, one at each contact).
    static BossMovePoe2 KingShoots(string effect, double effectiveness) =>
        BossMovePoe2.Projectile(effect, rangeCells: KingFar, speedCells: 0, weight: 4).Spell(effectiveness);

    // From 24 and 25 cells: his hand's 15 and the skill's 10. Its shape is the data's (40 units round the contact, over 0.35 s).
    static BossMovePoe2 KingSlams => BossMovePoe2.Circle(KingSlam, radiusCells: 14, delaySeconds: 1.3, cooldown: 15, at: BossAim.Self, maxCells: 25);

    static IEnumerable<byte[]> KingTurns(BossContextPoe2 b, double now)
    {
        b.Busy(now + TransformedSeconds);
        b.Untargetable(double.PositiveInfinity, now);
        b.Schedule(now + KingLeavesAfter, b.Leave);
        // The tree is there from this very moment, hidden_monster on it, and grows (its Emerge, morph_01) until he has gone. Officially its creation carries
        // that clip; ours sends it as an action. Without it our client showed the grown tree standing still for those ten seconds (29 Dec).
        return b.HandOver(now, KingInTheMistsTreant, (k, t) =>
        {
            b.MonsterBusy(k, t + TreeActsAfter);
            b.Session.MakeUntargetable(k, TreeActsAfter, t);
            return b.Session.BuffOn(k, "hidden_monster", TreeActsAfter, t);
        }, emerge: true);
    }

    static double Pace(BossContextPoe2 b, double now) => Math.Max(0.01, b.Session.MonsterActionSpeed(b.Index, now));

    static double EventAt(BossContextPoe2 b, BossMoveCastPoe2 cast, string name, double otherwise) =>
        cast.Start + (b.SkillEventSeconds(cast.Move.Effect!, name) is [var s, ..] ? s : otherwise) / Pace(b, cast.Start);

    // One part: its message and, for a shape, its strike, which names the part (its sequence, clone 1).
    static byte[] Part(BossContextPoe2 b, string effect, (int X, int Y) at, double now, (int X, int Y)? start = null, bool block = false, uint? target = null,
        (int Min, int Max)? damage = null)
    {
        ushort sequence = b.Session.NextPartSequence(b.Index);
        if (damage is { } hit) b.HitAs(effect, () => { b.HitGeometry(b.SkillData(effect), start ?? at, at, hit, now, sequence, clone: 1); return []; });
        return b.Session.RecordedPart(b.Index, effect, at, sequence, start, target, block || start is not null);
    }

    // The trigger's 30 waves in 1.2 s over 70 cells, recorded as far as the 24th cell in all three casts: a small burst at waves 0, 3, 6 and 9, the big one at 10.
    // They run along his own heading from where his clip strikes, wherever she is, and each strikes for itself.
    static IEnumerable<byte[]> CascadeRuns(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        b.Schedule(cast.HitAt, t =>
        {
            if (!b.MonsterAlive(b.Index)) return [];
            var (from, to, facing) = b.Session.HitsFrom(b.Index, cast);
            var way = facing ?? (to.X - from.X, to.Y - from.Y);
            double length = Math.Sqrt(way.X * way.X + way.Y * way.Y);
            if (length == 0) (way, length) = ((0, 1), 1);
            var ahead = ((int)Math.Round(from.X + way.X / length * 100), (int)Math.Round(from.Y + way.Y / length * 100));
            var start = b.SkillEventPlaces(KingCascade, "contact") is [{ } spot, ..] ? BossPartsPoe2.OnBoss(b, from, ahead, spot) : from;
            var sent = new List<byte[]>();
            foreach (int wave in (int[])[0, 3, 6, 9, 10])
            {
                bool big = wave == 10;
                string effect = big ? CascadeBig : CascadeSmall;
                double far = wave * 70 / 30.0;
                (int X, int Y) at = ((int)Math.Round(start.X + way.X / length * far), (int)Math.Round(start.Y + way.Y / length * far));
                if (!b.StraightWay(start, at)) break;
                var damage = big ? cast.Damage : ((int)Math.Round(cast.Damage.Min * 0.75), (int)Math.Round(cast.Damage.Max * 0.75));
                if (wave == 0) sent.Add(Part(b, effect, at, t, start, damage: damage));
                else b.Schedule(t + wave * 0.04, w => b.MonsterAlive(b.Index) ? [Part(b, effect, at, w, start, damage: damage)] : []);
            }
            return sent;
        });
        return [];
    }

    // 13.9 and 18.6 cells from him (two cases), to no side of his or hers that both share.
    static IEnumerable<byte[]> EffigyRises(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        AtEvent(b, cast, "death_effigy", 2.684, t =>
        {
            if (!b.MonsterAlive(b.Index)) return [];
            var at = Around(b, b.Cell(t), 14, 19);
            return b.Summon(KingEffigy, 1, at, 0, t, onWoken: (_, _) => [], again: true);
        });
        return [];
    }

    static IEnumerable<byte[]> HexLands(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        AtEvent(b, cast, "debuff", 0.963, t => b.MonsterAlive(b.Index) ? b.Session.MarkForPunishment(b.Index, SpellDamage(b, 5), t) : []);
        return [];
    }

    // An event of his clip, wherever a slow or a freeze that comes in the middle of it puts it: the clip's own time runs on at his action speed.
    static void AtEvent(BossContextPoe2 b, BossMoveCastPoe2 cast, string name, double otherwise, Func<double, IEnumerable<byte[]>> then)
    {
        if (!KingRecordedPoe2.PartsFollowSlow) { b.Schedule(EventAt(b, cast, name, otherwise), then); return; }
        double left = b.SkillEventSeconds(cast.Move.Effect!, name) is [var s, ..] ? s : otherwise, last = cast.Start;
        Next(cast.Start);

        void Next(double now)
        {
            double pace = b.Session.IsMonsterFrozen(b.Index, now) || b.Session.IsTimeStopped(b.Index, now) ? 0 : Pace(b, now);
            double due = pace > 0 ? left / pace : double.PositiveInfinity;
            if (due <= PaceEverySeconds) { b.Schedule(now + due, then); return; }
            b.Schedule(now + PaceEverySeconds, t =>
            {
                if (!b.MonsterAlive(b.Index)) return [];
                (left, last) = (Math.Max(0, left - (t - last) * pace), t);
                Next(t);
                return [];
            });
        }
    }

    const double PaceEverySeconds = 0.05;   // ours: how often his speed is looked at

    // The bomb's flight. At the clip's contact the ball hangs at the clip's contact point, ahead of him towards the order's target and no farther than it (31.9 cells
    // at his size; the real client 29 Dec: 32.0 with her 53 away, the official recording 28 Dec: 8 with her 9 away). At update_ball_target (3.109 s) it takes the
    // cell she stands on then, and from move_all_stationary (3.217 s) it flies there. Fitted to the two flights known (43.4 cells in about 1.5 s officially, 20.2
    // in 1.08 s on our client): 36.8 cells a second (400 units) in space from 34.7 cells up.
    const double BombCellsPerSecond = 36.8, BombHeightCells = 34.7;

    internal static double BombFlight(double cells) => Math.Sqrt(cells * cells + BombHeightCells * BombHeightCells) / BombCellsPerSecond;

    static (int X, int Y) BombHangs(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        if (b.SkillEventPlaces(cast.Move.Effect!, "contact") is not [{ } spot, ..]) return cast.At;
        var ahead = BossPartsPoe2.OnBoss(b, cast.From, cast.At, spot);
        return Far(cast.From, ahead) < Far(cast.From, cast.At) ? ahead : cast.At;
    }

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // It bursts where it lands and leaves five pods round it.
    static IEnumerable<byte[]> BombFalls(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double contact = EventAt(b, cast, "contact", 1.069);
        var at = cast.At;
        AtEvent(b, cast, "update_ball_target", 3.109, t => { at = b.PlayerCell(t); return []; });
        AtEvent(b, cast, "move_all_stationary", 3.217, t =>
        {
            if (!b.MonsterAlive(b.Index) || cast.CutAt <= contact) return [];
            var to = at;
            b.Schedule(t + BombFlight(Far(BombHangs(b, cast), to)), p => Lands(to, p));
            return [];
        });
        return [];

        IEnumerable<byte[]> Lands((int X, int Y) at, double t)
        {
            if (!b.MonsterAlive(b.Index)) return [];
            var sent = new List<byte[]> { Part(b, "GSVoodooKingBugBombImpact", at, t, damage: SpellDamage(b, 18.75)), Part(b, "GTVoodooKingSpores", at, t) };
            if (b.SkillData("GTVoodooKingSpores")?.Trigger is not { } trigger) return sent;
            var run = new GeometryTriggerRun(trigger, at, at, (0, 1), b.Random);
            for (int w = 0; w < trigger.Waves; w++)
            {
                int wave = w;
                b.Schedule(t + trigger.DelayMs / 1000.0 + trigger.WaveSeconds(w), p =>
                    b.MonsterAlive(b.Index) ? run.Wave(wave, q => b.StraightWay(run.Origin, q)).ToList().SelectMany(cell => PodGrows(b, cell, p)).ToList() : []);
            }
            return sent;
        }
    }

    // A pod: idle 1.03 s after it is made, burst after 13.35 to 14.2 s (five cases), gone 0.5 s later.
    static IEnumerable<byte[]> PodGrows(BossContextPoe2 b, (int X, int Y) at, double now)
    {
        var shown = Part(b, "SOVoodooKingExplodingPod", at, now);
        if (b.SkillData("SOVoodooKingExplodingPod")?.Spawn is not { Objects: [var pod, ..] } || pod.Components is not { } components || !ServerObjectPoe2.CanSerialize(components)) return [shown];
        var (id, create) = b.StandProp(new ServerObjectPoe2(pod.Type, at.X, at.Y, components, Rotation: (float)(b.Random.NextDouble() * Math.Tau), SharedStates: [0, 0])
            { StateDefaults = [("explode", 0), ("idle_state", 0)] }, now);
        b.Schedule(now + 1.03, t => b.PropState(id, "idle_state", 1));
        double bursts = now + 13.35 + b.Random.NextDouble() * 0.85;
        b.Schedule(bursts, t => b.PropState(id, "explode", 1));
        b.Schedule(bursts + 0.03, t => b.MonsterAlive(b.Index) ? [Part(b, "GSVoodooKingSporeExplode", at, t, block: true, target: id, damage: SpellDamage(b, 5))] : []);
        b.Schedule(bursts + 0.5, t => b.PropGone(id) is { } gone ? [gone] : []);
        return [shown, create];
    }

    static (int X, int Y) KingAltar(BossContextPoe2 b) => b.Session.NearestObject(KingRecordedPoe2.BossAltar, b.Spawn) is { } altar ? (altar.X, altar.Y) : b.Spawn;

    // A walkable cell so many cells from another one, at any angle.
    static (int X, int Y) Around(BossContextPoe2 b, (int X, int Y) centre, double least, double most)
    {
        for (int tries = 0; tries < 60; tries++)
        {
            double angle = b.Random.NextDouble() * Math.Tau, far = least + b.Random.NextDouble() * (most - least);
            (int X, int Y) at = ((int)Math.Round(centre.X + Math.Cos(angle) * far), (int)Math.Round(centre.Y + Math.Sin(angle) * far));
            if (b.Walkable(at.X, at.Y)) return at;
        }
        return centre;
    }

    // A pool of blood every so often, whatever he does: 14 of 14 in time, 54 to 85 cells from the altar at every angle, near neither him nor her; 0.5 s before it
    // a beam from the altar for 1.02 s. The pool: 27 cells (four of her crossings, 26.9 to 29.3), its buffs from him, 33 a second at level 11.
    static void KingBloodRuns(BossContextPoe2 b, double first, double every)
    {
        b.Schedule(first - 0.5, Beam);

        IEnumerable<byte[]> Beam(double t)
        {
            if (!b.MonsterAlive(b.Index)) return [];
            b.Schedule(t + every, Beam);
            var from = KingAltar(b);
            var at = Around(b, from, 54, 85);
            b.Schedule(t + 0.5, p =>
            {
                if (!b.MonsterAlive(b.Index)) return [];
                var pool = new GroundSpecPoe2("Blood", 1003, (at.X, at.Y), 27, 15.4, Hostile: true, PerSecond: OverTime(b, 20), Key: $"boss:{b.Index}:blood", Limit: 8)
                    { Source = b.Id, Beside = "on_blood_ground" };
                return [Part(b, KingBlood, at, p), .. b.Session.AddGround(pool, p)];
            });
            var altar = b.Session.NearestObject(KingRecordedPoe2.BossAltar, b.Spawn);
            return [b.CreateObject(ServerBeamPoe2.TypePath, new ServerBeamPoe2(KingRecordedPoe2.BloodBeam, from, at, altar?.Id, "aux_shrine_up", -250).Blob(), t, 1.02)];
        }
    }

    /// <summary>A monster spell's damage over time a second: base_…_damage_to_deal_per_minute × its base, a sixtieth, the unique's share.</summary>
    static double OverTime(BossContextPoe2 b, double effectiveness) => effectiveness * SpellBase(b.Level) * 1000 / 3600 * UniqueDamage;

    // Every 7 s (3 of 3) six Soulrends, 60 degrees apart, from about 18 cells beside the altar. They fly straight on, some 19 cells a second after 1.17 s
    // (fitted to the one that passed over her), and hold their debuff on her within 15.6 cells (20 less 22 %).
    static void SwarmsRun(BossContextPoe2 b, double first)
    {
        b.Schedule(first, Swarm);

        IEnumerable<byte[]> Swarm(double t)
        {
            if (!b.MonsterAlive(b.Index)) return [];
            b.Schedule(t + 7, Swarm);
            var altar = KingAltar(b);
            double angle = b.Random.NextDouble() * Math.Tau;
            (int X, int Y) At(double far) => ((int)Math.Round(altar.X + Math.Cos(angle) * far), (int)Math.Round(altar.Y + Math.Sin(angle) * far));
            var start = At(18);
            var ends = new double[6];
            Array.Fill(ends, double.PositiveInfinity);
            // (How far they fly is ours: 120 cells, or to a wall.)
            for (double after = 1.17; after < 1.17 + 120 / 19.0; after += 0.1)
            {
                double far = (after - 1.17) * 19;
                b.Schedule(t + after, p =>
                {
                    if (!b.MonsterAlive(b.Index)) return [];
                    var her = b.PlayerCell(p);
                    bool meets = false;
                    for (int n = 0; n < 6; n++)
                    {
                        if (far > ends[n]) continue;
                        double way = angle + n * Math.PI / 3, x = start.X + Math.Cos(way) * far, y = start.Y + Math.Sin(way) * far;
                        if (!b.Walkable((int)Math.Round(x), (int)Math.Round(y))) { ends[n] = far; continue; }
                        meets |= Math.Sqrt((x - her.X) * (x - her.X) + (y - her.Y) * (y - her.Y)) <= 15.6;
                    }
                    return meets ? b.Session.SoulrendOnPlayer(OverTime(b, 12.5) * 1.0625, p) : [];
                });
            }
            return [Part(b, "GTVoodooKingSwarmPulse", b.Cell(t), t, altar), Part(b, "VoodooKingBugRendSingle", At(54), t, start)];
        }
    }
}
