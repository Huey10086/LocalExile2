using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The fights of Draven and Asinia (the Husband of the Mausoleum, the Wife of the Tomb) as the one recording of the official server shows them (one fight
/// each, 50 and 45 s, 28 Dec 2026, build 1.0.1; Agents/docs/poe2-act1-bosses.md, "The Praetor and his consort as recorded"). Seen ONCE: what they choose is
/// those fights'; the moments inside a clip are the clip's own. <c>Game_POE2_PRAETORS_RECORDED=0</c>: the scripts from the guides, as before.
/// </summary>
public static class PraetorsRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PRAETORS_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    public static BossScriptPoe2 DravenScript => PraetorsRecordedPoe2.Enabled ? DravenRecorded : DravenByGuides;
    public static BossScriptPoe2 AsiniaScript => PraetorsRecordedPoe2.Enabled ? AsiniaRecorded : AsiniaByGuides;

    // BossBase.ot: he waits in stance2 and "does change to stance1 when a proximity trigger is triggered". The trigger is the medallion he stands on. Recorded, once
    // each: its shared state "activated" went to 1 0.04 s (Draven) and 0.15 s (Asinia) after she had come within 100 cells of him (at 101.6 it had not), and he rose
    // 3.76 and 3.36 s later: the "contact" of the clip open_01 of that medallion is at 3.75 and 3.35 s. He does not wait for her to be near.
    // The scene is the clip of his stance change, 9.97 and 10.27 s, in which nobody hurts him (BossIntroStanceChange).
    public const string DravensMedallion = "Metadata/Terrain/Doodads/Woods/GraveyardDungeons/BossMedallions/BossMedallion", AsiniasMedallion = DravensMedallion + "Tomb";
    static BossIntroPoe2 PraetorsScene(string medallion, double contact) => new() { TriggerCells = 100, WaitSeconds = contact, Medallion = medallion, Seconds = 1.5 };

    // Steps of a hundred between the weights: what is ready on a higher step is taken before anything below it (one time in a hundred not).
    const int BeforeAll = 100_000_000, BeforeMost = 1_000_000, BeforeRest = 10_000;

    // ---- The captured souls (InstanceSessionPoe2.CapturedSouls.cs) ----

    // The share of life the boss had when each rose, in the one fight each. What calls them is not known: no action of his came with one, and the time between two was
    // 0.3 to 7.2 s. By life they come as often and as late as recorded.
    static readonly double[] DravensSouls = [0.44, 0.39, 0.38, 0.27, 0.235, 0.18, 0.02], AsiniasSouls = [0.35, 0.08];

    // Which of the room's places: by chance (ours; Asinia's two rose on the same one).
    static IEnumerable<byte[]> SoulsRise(BossContextPoe2 b, double[] shares, double now)
    {
        var places = b.Markers("/SpiritSpawner", 150);
        if (places.Count == 0) return [];
        int risen = 0;
        IEnumerable<byte[]> Watch(double t)
        {
            if (!b.MonsterAlive(b.Index)) return [];
            var sent = new List<byte[]>();
            for (; risen < shares.Length && b.LifeFraction <= shares[risen]; risen++) sent.AddRange(b.Session.SoulRisesAt(b.Index, places[b.Random.Next(places.Count)], t));
            if (risen < shares.Length) b.Schedule(t + 0.1, Watch);
            return sent;
        }
        b.Schedule(now + 0.1, Watch);
        return [];
    }

    static Func<BossContextPoe2, double, IEnumerable<byte[]>> SoulsFall(Func<BossContextPoe2, double, IEnumerable<byte[]>>? before, double after) => (b, now) =>
    {
        b.Schedule(now + after, t => b.Session.SoulsFall(b.Index, t));
        return [.. before?.Invoke(b, now) ?? [], .. b.SetState("spirits", 0)];
    };

    // ---- Draven ----

    static BossScriptPoe2 DravenRecorded => DravenByGuides with
    {
        Intro = PraetorsScene(DravensMedallion, 3.75),
        // 130 is chosen, not recorded: he fought on with her 83.0 cells from his place at his first action. (The older 101 is counted from where he waits
        // before his scene and was not measured again.)
        Arena = new BossArenaPoe2 { RadiusCells = 130, ResetAfterSeconds = 8 },
        // Recorded: no pause between two actions (11 of 11); if none fits her distance he walks on.
        Rest = _ => 0,
        Phases = [new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = DravenRecordedMoves }],
        Adds = [.. DravenByGuides.Adds.Where(a => a.Variety != InstanceSessionPoe2.CapturedSoul), (InstanceSessionPoe2.CapturedSoul, DravensSouls.Length)],
        OnAggro = (b, now) => [.. DravenByGuides.OnAggro?.Invoke(b, now) ?? [], .. SoulsRise(b, DravensSouls, now)],
        OnDeath = SoulsFall(DravenByGuides.OnDeath, 2.7),
    };

    // By her distance, eleven of eleven: the blow at 12 cells, the combo at 21 to 26, the sweep at 35 to 59, the lance at 42 to 71 and only while the sweep was not ready.
    // (With none ready he walked, once from 35 cells to 12 for the blow: on his way he is given the blow every 0.2 s, and the combo once it is in reach.) Never in that fight, though they were ready: the dash and the empowered sweep; left out.
    static BossMovePoe2[] DravenRecordedMoves =>
    [
        BossMovePoe2.Melee("MeleeAtAnimationSpeedBoss", weight: 4),
        BossMovePoe2.Melee("HusbandMonsterComboAttack", weight: BeforeRest, cooldown: 9).Tune(min: 18, max: 27),
        BossMovePoe2.Melee("HusbandMonsterCleave", weight: BeforeRest, cooldown: 7).Tune(min: 34, max: 60).Throwing("MPSHusbandMonsterCleaveBalls", "proj", CleaveBalls, 7.5) with { StartsHere = true },
        BossMovePoe2.Custom(BlazingLance, FireWake, weight: 1, cooldown: 13.5, maxCells: 72).PerContact() with { MinCells = 40 },
        // Once in the fight, its next action after 90 %. The clip's "empower" (1.29 s) sends the wave.
        BossMovePoe2.Custom("EASHusbandCallSpirits", CallsHisWife, weight: BeforeAll, maxCells: 120) with { OncePerPhase = true },
    ];

    // The twelve balls of the sweep: one at each "proj" of the clip (1.35 to 1.50 s), from there the way it lies from him (the data's
    // projectile_uses_contact_position and _direction). Recorded: one of them reached her 45 cells off 0.45 s later.
    internal const double CleaveBallSpeed = 100;
    static readonly double[] CleaveBalls = [.. Enumerable.Range(0, 12).Select(n => 1.35 + n * 0.0136)];

    static BossMovePoe2 Throwing(this BossMovePoe2 m, string part, string at, IReadOnlyList<double> otherwise, double baseEffectiveness) => m with
    {
        Use = (b, cast) =>
        {
            var own = b.SkillEventSeconds(cast.Move.Effect!, at);
            var places = own is { Count: > 0 } ? b.SkillEventPlaces(cast.Move.Effect!, at) : null;
            var times = own is { Count: > 0 } ? own : otherwise;
            for (int n = 0; n < times.Count; n++)
            {
                var place = places is not null && n < places.Count ? places[n] : null;
                b.At(cast, times[n], t =>
                {
                    var from = b.Cell(t);
                    var to = place is { } spot ? BossPartsPoe2.OnBoss(b, from, cast.At, spot) : cast.At;
                    var aim = to == from ? cast.At : Toward(from, to, 60);
                    var (message, sequence) = b.TriggeredAction(part, aim, atPlayer: false);
                    b.HitAs(part, () => { b.Shoot(part, aim, CleaveBallSpeed, 2.5, 70, SpellDamage(b, baseEffectiveness), t, sequence); return []; });
                    return b.SkillData(part) is null || !TriggeredShotActions ? [] : [message];
                });
            }
            return m.Use?.Invoke(b, cast) ?? [];
        },
    };

    // Recorded: her ghost stood there 4.13 s after the call began and again 25.6 s later, 47 and about 52 cells from him; each time she raised three runes at
    // the player and a large one, and was gone. That she comes again and again while he lives is read from the two times.
    internal const double WifeComesAfter = 4.13, WifeComesAgain = 25.6, WifeStandsOff = 50;

    static IEnumerable<byte[]> CallsHisWife(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double wave = b.SkillEventSeconds(cast.Move.Effect!, "empower") is [var at, ..] ? at : 1.289;
        b.At(cast, wave, t => TriggeredPartActions && b.SkillData("GSHusbandPurge") is not null ? [b.TriggeredPart("GSHusbandPurge", b.Cell(t))] : []);
        b.Schedule(cast.Start + WifeComesAfter, t => WifeComes(b, t));
        return [];
    }

    // The clip of her ghost: runes at 4.40, 4.92 and 5.95 s after its action, the large one at 7.14; removed at 8.76. (GSWifeMonsterDelayedBlast's place among her skills: 0, the large one's 1, her action's 2.)
    static readonly double[] GhostRunes = [4.40, 4.92, 5.95];
    internal const double GhostRuneLarge = 7.14, WifeGhostStays = 8.76;

    static IEnumerable<byte[]> WifeComes(BossContextPoe2 b, double now)
    {
        if (!b.MonsterAlive(b.Index)) return [];
        b.Schedule(now + WifeComesAgain, t => WifeComes(b, t));
        if (b.WakeDaemon(AsiniaApparition, PlaceNear(b, b.Cell(now), WifeStandsOff), now) is not { } ghost) return [];
        double acts = now + 0.19;
        b.Schedule(acts, t => b.MonsterAlive(ghost.K) ? [b.Session.GhostActs(ghost.K, 2, b.PlayerCell(t), atPlayer: true, t)] : []);
        foreach (double at in GhostRunes) b.Schedule(acts + at, t => GhostRune(b, ghost.K, 0, "GSWifeMonsterDelayedBlast", 8.0, t));
        b.Schedule(acts + GhostRuneLarge, t => GhostRune(b, ghost.K, 1, "GSWifeMonsterDelayedBlastLarge", 25.0, t));
        b.Schedule(acts + WifeGhostStays, t => b.ReleaseDaemon(ghost.K, t));
        return ghost.Sent;
    }

    static IEnumerable<byte[]> GhostRune(BossContextPoe2 b, int ghost, uint skill, string effect, double baseEffectiveness, double now)
    {
        if (!b.MonsterAlive(ghost)) return [];
        var at = b.PlayerCell(now);
        Rune(b, effect, at, SpellDamage(b, baseEffectiveness), now);
        return [b.Session.GhostTriggers(ghost, skill, at, b.MonsterCell(ghost, now))];
    }

    // A rune at a place: its own shape (it grows for 1.55 s: recorded, the hit came 1.52 s after it), without the data a circle of that size at that time.
    static void Rune(BossContextPoe2 b, string effect, (int X, int Y) at, (int Min, int Max) damage, double now)
    {
        if (b.SkillData(effect) is { } own && b.HitGeometry(own, at, at, damage, now)) return;
        double radius = effect.EndsWith("Large", StringComparison.Ordinal) ? 35 : 24;
        b.HitCircleLater(effect, at, radius, damage, now + 1.55);     // (Draven's own list has no rune: his wife's ghost lays them)
    }

    // A walkable place so far from another, in no way chosen but by chance (ours); that other itself when there is none.
    static (int X, int Y) PlaceNear(BossContextPoe2 b, (int X, int Y) from, double cells)
    {
        for (double r = cells; r >= 8; r -= 8)
        {
            double turn = b.Random.NextDouble() * 2 * Math.PI;
            for (int k = 0; k < 24; k++)
            {
                (int X, int Y) at = ((int)Math.Round(from.X + r * Math.Cos(turn + k * Math.PI / 12)), (int)Math.Round(from.Y + r * Math.Sin(turn + k * Math.PI / 12)));
                if (b.Walkable(at.X, at.Y)) return at;
            }
        }
        return from;
    }

    // ---- Asinia ----

    static BossScriptPoe2 AsiniaRecorded => AsiniaByGuides with
    {
        Intro = PraetorsScene(AsiniasMedallion, 3.35),
        // 130 is chosen, not recorded: her recorded scene starts with the player within 100 cells of her medallion, and she fought on with the player
        // 73.8 cells from her place, so it must be above 100.
        Arena = new BossArenaPoe2 { RadiusCells = 130, ResetAfterSeconds = 8 },
        Rest = _ => 0,
        // Recorded: the runes were her first action.
        Opens = WifeRunes,
        Phases = [new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = AsiniaRecordedMoves }],
        Adds = [.. AsiniaByGuides.Adds.Where(a => a.Variety != InstanceSessionPoe2.CapturedSoul), (InstanceSessionPoe2.CapturedSoul, AsiniasSouls.Length)],
        OnAggro = (b, now) => [.. AsiniaByGuides.OnAggro?.Invoke(b, now) ?? [], .. SoulsRise(b, AsiniasSouls, now)],
        OnDeath = SoulsFall(AsiniaByGuides.OnDeath, 3.0),
    };

    const string WifeRunes = "EASWifeMonsterDelayedBlast", BodySwap = "EASWifeMonsterBodySwap";

    // Recorded, seven choices: runes (27 cells), combo (25, after a short walk), the call, swap (48), cage (35), swap (47), runes (62). That fits "what is ready, in the order
    // combo near her, swap far off, cage, runes", which is how the weights stand.
    // How little that rests on: the swap before the cage on one choice (48 cells, both ready), the cage before the runes on one (35 cells), the combo before the
    // cage on one (25 cells). Another recording may show that she draws lots. Never, though ready: her cone and the thirty mortars; left out.
    static BossMovePoe2[] AsiniaRecordedMoves =>
    [
        BossMovePoe2.Melee("MeleeAtAnimationSpeedUnique", weight: 4),
        BossMovePoe2.Melee("WifeMonsterComboAttack", weight: BeforeMost, cooldown: 5).Tune(max: 28),
        BossMovePoe2.Custom(BodySwap, SwapsPlaces, weight: BeforeMost, cooldown: 8.5, maxCells: 120) with { MinCells = 30, StartsHere = true },
        BossMovePoe2.Custom("GTWifeMonsterBoneWall", Cages, weight: BeforeRest, cooldown: 20, maxCells: 120),
        BossMovePoe2.Custom(WifeRunes, RaisesRunes, weight: 100, cooldown: 16, maxCells: 120),
        BossMovePoe2.Custom("EASWifeSummon90", CallsHerHusband, weight: BeforeAll, maxCells: 120) with { OncePerPhase = true },
    ];

    // Three runes where she stands at the clip's three contacts (0.45, 1.19, 1.88 s) and a large one at its "explode" (3.11). Recorded twice, within 0.04 s.
    static IEnumerable<byte[]> RaisesRunes(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        const string small = "GSWifeMonsterDelayedBlast", large = "GSWifeMonsterDelayedBlastLarge";
        foreach (double at in b.SkillEventSeconds(WifeRunes, "contact") is { Count: > 1 } own ? own : [0.448, 1.194, 1.876]) b.At(cast, at, t => Raise(small, 8.0, t));
        b.At(cast, b.SkillEventSeconds(WifeRunes, "explode") is [var last, ..] ? last : 3.106, t => Raise(large, 25.0, t));
        return [];

        IEnumerable<byte[]> Raise(string part, double baseEffectiveness, double t)
        {
            var her = b.PlayerCell(t);
            Rune(b, part, her, SpellDamage(b, baseEffectiveness), t);
            return TriggeredPartActions && b.SkillData(part) is not null ? [b.TriggeredPart(part, her, b.Cell(t))] : [];
        }
    }

    // She goes to where the player stood when she began (recorded twice: 4 and 4 cells beside it, 48 cells away), at the clip's leave_ground; at its contact (1.25 s)
    // GSWifeBossSlow, -30 % for 5 s within 40 cells, and 2.13 s after the start her blow. One who still stands there is not stood in: she stops short of her.
    internal const double SwapBlow = 2.13, SwapShort = 9;

    static IEnumerable<byte[]> SwapsPlaces(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        double goes = b.SkillEventSeconds(BodySwap, "leave_ground") is [var up, ..] ? up : 1.118, slows = b.SkillEventSeconds(BodySwap, "contact") is [var down, ..] ? down : 1.251;
        b.At(cast, goes, t =>
        {
            var (place, her) = (cast.At, b.PlayerCell(t));
            if (CellsBetween(place, her) < SwapShort) place = Toward(her, cast.From, SwapShort);
            return b.StandAt(NearestWalkable(b, place), t);
        });
        b.At(cast, slows, t =>
        {
            const string slow = "GSWifeBossSlow";
            var at = b.Cell(t);
            return [.. TriggeredPartActions && b.SkillData(slow) is not null ? new[] { b.TriggeredPart(slow, at) } : [],
                .. CellsBetween(at, b.PlayerCell(t)) <= 40 ? b.Session.HinderPlayer(t, 5) : []];
        });
        b.At(cast, SwapBlow, t => b.HitCircle(b.Cell(t), b.Session.BossReach(b.Index), cast.Damage, t));
        return [];
    }

    // The cage: 38 pieces round the player at the clip's contact (1.24 s), its "rain" (5.29 s) thirty spears in 1.3 s round where he was caged; recorded: the pieces are gone after 5.4 s.
    internal const double CageStands = 5.4;

    static IEnumerable<byte[]> Cages(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        const string cage = "GTWifeMonsterBoneWall", storm = "GTWifeMonsterBoneWallStorm", spear = "GSWifeMonsterBoneStorm";
        double closes = b.SkillEventSeconds(cage, "contact") is [var at, ..] ? at : 1.241, rains = b.SkillEventSeconds(cage, "rain") is [var falls, ..] ? falls : 5.286;
        var sent = TriggeredParts(b, cast, cage, 0, null, BoneWall, (own, c, k, t) => StandWall(own, c, k, t, CageStands)) ?? [];
        var centre = cast.At;
        b.At(cast, closes, t => { centre = cast.AimFollows ? cast.AimNow : cast.At; return []; });
        b.At(cast, rains, t =>
        {
            var damage = SpellDamage(b, 8.0);
            var skill = b.SkillData(spear);
            var goesOn = b.Session.StillActs(b.Index, cast.Start);
            var trigger = b.SkillData(storm)?.Trigger is { Supported: true } row ? row : null;
            var run = trigger is null ? null : new GeometryTriggerRun(trigger, centre, centre, (1, 0), b.Random);
            for (int w = 0; w < 30; w++)
            {
                double turn = b.Random.NextDouble() * 2 * Math.PI, out_ = 26 * Math.Pow(b.Random.NextDouble(), 1 / 1.25);
                IReadOnlyList<(int X, int Y)> points = run is not null ? [.. run.Wave(w, _ => true)] : [((int)Math.Round(centre.X + out_ * Math.Cos(turn)), (int)Math.Round(centre.Y + out_ * Math.Sin(turn)))];
                foreach (var point in points)
                    b.Schedule(t + w * 1.333 / 30, h =>
                    {
                        if (!goesOn(h)) return [];
                        if (skill is null || !b.HitGeometry(skill, point, point, damage, h)) b.HitCircleLater(spear, point, 9, damage, h + 0.642);
                        return TriggeredPartActions && skill is not null ? [b.TriggeredPart(spear, point)] : [];
                    });
            }
            return [];
        });
        return sent;
    }

    // Recorded once: his ghost is there 3.07 s after the call began, 87 cells from the player, walks to 31 of her (52 cells, 15 a second), makes one sweep of
    // 6.18 s whose balls leave at 4.85 s (one hit her, 43), and is gone 10.1 s after he came.
    internal const double HusbandComesAfter = 3.07, HusbandStays = 10.16, HusbandStandsOff = 85, HusbandNears = 31, HusbandBalls = 4.85, HusbandWalksAtMost = 3.48;

    static IEnumerable<byte[]> CallsHerHusband(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        b.Schedule(cast.Start + HusbandComesAfter, t =>
        {
            if (!b.MonsterAlive(b.Index) || b.WakeDaemon(DravenApparition, PlaceNear(b, b.PlayerCell(t), HusbandStandsOff), t) is not { } ghost) return [];
            b.Schedule(t + HusbandStays, h => b.ReleaseDaemon(ghost.K, h));
            b.Schedule(t + 0.19, h => HusbandNearsHer(b, ghost.K, t + HusbandWalksAtMost, h));
            return ghost.Sent;
        });
        return [];
    }

    static IEnumerable<byte[]> HusbandNearsHer(BossContextPoe2 b, int ghost, double latest, double now)
    {
        if (!b.MonsterAlive(ghost)) return [];
        var (at, her) = (b.MonsterCell(ghost, now), b.PlayerCell(now));
        if (CellsBetween(at, her) > HusbandNears && now < latest)
        {
            b.Schedule(now + 0.2, t => HusbandNearsHer(b, ghost, latest, t));
            return b.WalkDaemon(ghost, Toward(her, at, HusbandNears), now);
        }
        // (The balls: his first skill, the sweep his second. The ghost has twelve as he has; they go in a fan of his own sweep's width.)
        for (int n = 0; n < 12; n++)
        {
            double way = Math.Atan2(her.Y - at.Y, her.X - at.X) + (n - 5.5) / 11 * Math.PI / 2;
            b.Schedule(now + HusbandBalls + n * 0.015, t =>
            {
                if (!b.MonsterAlive(ghost)) return [];
                (int X, int Y) aim = ((int)Math.Round(at.X + 60 * Math.Cos(way)), (int)Math.Round(at.Y + 60 * Math.Sin(way)));
                b.HitAs("MPSHusbandMonsterCleaveBalls", () => { BallFrom(b, at, way, t, SpellDamage(b, 7.5)); return []; });
                return [b.Session.GhostTriggers(ghost, 0, aim, null)];
            });
        }
        return [.. b.Session.GhostStops(ghost, now), b.Session.GhostActs(ghost, 1, her, atPlayer: true, now)];
    }

    // A ball of the ghost on the server: every 0.05 s where it is, one hit.
    static void BallFrom(BossContextPoe2 b, (int X, int Y) from, double way, double now, (int Min, int Max) damage)
    {
        bool struck = false;
        for (double s = 0.05; s * CleaveBallSpeed <= 70; s += 0.05)
        {
            double far = s * CleaveBallSpeed;
            b.Schedule(now + s, t =>
            {
                if (struck) return [];
                List<byte[]> hit = [.. b.HitCircle(((int)Math.Round(from.X + far * Math.Cos(way)), (int)Math.Round(from.Y + far * Math.Sin(way))), 2.5, damage, t)];
                struck = hit.Count > 0;
                return hit;
            });
        }
    }
}

public sealed partial class InstanceSessionPoe2
{
    // A daemon with a body (a ghost of the Praetor's fight) starts one of its variety's skills, named by its place among them.
    internal byte[] GhostActs(int k, uint skill, (int X, int Y) aim, bool atPlayer, double now)
    {
        var at = MonsterCell(k, now);
        return InstanceSkillsPoe2.ActionStarted(MonsterId(k), at.X, at.Y, aim.X, aim.Y, ActorSkillsPoe2.FirstSkillId + skill, MonsterActionFlags, atPlayer ? PlayerId : null, NextActionSequence(MonsterId(k)));
    }

    internal byte[] GhostTriggers(int k, uint skill, (int X, int Y) at, (int X, int Y)? start) =>
        InstanceSkillsPoe2.TriggeredAction(MonsterId(k), ActorSkillsPoe2.FirstSkillId + skill, NextActionSequence(MonsterId(k)), at.X, at.Y, TriggeredPartFlags, start: start);

    // The same set off by an event of its clip, which the message names (0x1fa).
    internal byte[] GhostTriggersAt(int k, uint skill, ClipEventPoe2 on, (int X, int Y) at) => BossPartsPoe2.TellsEvent
        ? InstanceSkillsPoe2.TriggeredAtEvent(MonsterId(k), ActorSkillsPoe2.FirstSkillId + skill, NextActionSequence(MonsterId(k)), on, at.X, at.Y)
        : GhostTriggers(k, skill, at, null);

    internal IEnumerable<byte[]> GhostStops(int k, double now) =>
        _monsterStates[k].Walk.Stop(now) is { } stop ? [SendWalk(MonsterId(k), _monsterStates[k].Walk, stop, now)] : [];

    internal double BossReach(int i) => MonsterReach(i) + DodgeSlack;
}
