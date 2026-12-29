using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The tormented spirit of the Hunting Grounds (Delwyn's hunt; Agents/docs/poe2-tormented-spirits.md). Recorded once on the official
/// server, 28 Dec, 1.0.1: the Spirit of the Stag waits beside Delwyn; his talk sets DelwynHuntBegins, and it flees from pack to pack while she
/// follows. Monsters near its way are touched (faster, more resistant); each touched one killed before it enters a monster adds its kind's
/// experience multiplier to its power, which is the rarity its host's drops gain (a hundredth of a percent each). Then it enters a rare monster, which fights
/// on with a spectral stag's lightning beside it. Delwyn runs behind her (InstanceSessionPoe2.DelwynFollows.cs). Not built: the hunt that fails
/// (TormentNPCChaseFailed; not seen), spirits of the other beasts and spirits in other areas (none in the recording).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the spirit is there (env <c>Game_POE2_TORMENTED_SPIRIT</c>, on unless "0").</summary>
    public static bool TormentedSpirits { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TORMENTED_SPIRIT") != "0";

    /// <summary>Where the area places the waiting spirit; null: none.</summary>
    public (int X, int Y)? SpiritPlace { get; init; }

    public const string SpiritWaits = "Metadata/MiscellaneousObjects/Torment/TormentedSpiritPlacedGrelwood",
        SpiritFlees = "Metadata/Monsters/TormentedSpirits/TormentedSpiritoftheStagVividIntro",
        SpiritHelper = "Metadata/Monsters/TormentedSpirits/TormentedSpiritoftheStagVividPossesedDaemon",
        SpiritStag = "Metadata/Monsters/TormentedSpirits/Stag/SpiritStag",
        HuntBegins = "DelwynHuntBegins", HuntSucceeds = "TormentNPCChaseSucceeded";
    public static readonly string[] HuntDone = ["HuntedMonsterDefeated", "DelwynHuntedMonsterDefeatedTemp", "DelwynFirstSuccessHeard"];

    // Recorded, seconds after the flag: the waiting one changes (0.67), the fleeing one is there (1.56), its action (+0.19), it runs (3.77); the waiting one goes (3.54).
    public const double SpiritStirs = 0.67, SpiritAppears = 1.56, SpiritActs = 1.75, SpiritWaitingGoes = 3.54, SpiritRuns = 3.77;
    // Five of the six times it stopped she was 52 to 68 cells behind (once 47), and it went on when she had come within 58, 41, 39, 13, 43 and 52.
    public const int SpiritStopsBeyond = 53, SpiritGoesWithin = 43;
    // It touched 42 of the 44 told monsters at 42 to 86 cells, 25 of them at 43 to 53; those farther off came in groups with nearer ones.
    public const int SpiritTouches = 50;
    // It ran for 51 s and entered a rare monster 40 cells off; that one is hidden for 2.78 s, the spirit gone after 1.99, its helper there then.
    public const double SpiritSeconds = 50, SpiritEntered = 1.99, HostHidden = 2.78;
    public const int SpiritEntersWithin = 40;
    // The helper: 0.82 s after it came its first action, its parts at 0.42 and 1.45 s, the stag 0.02 s after that, its slam at once. Every 10.1 to 11.9 s (its data: 10 s).
    public const double StagFirst = 0.82, StagBeam = 0.42, StagComes = 1.45, StagEvery = 10.1, StagStrikesAfter = 1.86, StagStays = 4.03;

    /// <summary>Whether the spirit makes for one rare monster from the start and the stags stand where the recorded ones did (env <c>Game_POE2_SPIRIT_WAY</c>, on unless
    /// "0": from pack to pack until its time is up, the stags 45 cells from her).</summary>
    public static bool SpiritWay { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPIRIT_WAY") != "0";

    /// <summary>Whether the fleeing spirit glows angrier the longer it waits for her (env <c>Game_POE2_SPIRIT_ANGER</c>, on unless "0"). Its .ot drives the glow with its
    /// variable "burst". Recorded on the official server, 28 Dec, 1.0.1, one hunt: the variable in every server frame while it flees, 1402 times, from 0 up by 0.0025
    /// a frame (528 times) while it waits, down by 0.033 (37) when she comes, at most 0.63
    /// (it never waited longer than 8.4 s; that it ends at 1 is ours).</summary>
    public static bool SpiritAnger { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPIRIT_ANGER") != "0";

    internal const double AngerFrame = 1 / 30.0, AngerRises = 0.0025, AngerFalls = 0.033;
    private double _spiritAnger, _angerAt;

    // One message for each server frame that has passed, one at least 1/30 s after the other.
    private IEnumerable<byte[]> SpiritGrowsAngry(double now)
    {
        if (!SpiritAnger || _spirit < 0) return [];
        if (_angerAt <= 0) _angerAt = now - AngerFrame;
        int frames = (int)((now - _angerAt) / AngerFrame + 1e-6);
        if (frames <= 0) return [];
        _angerAt += frames * AngerFrame;
        _spiritAnger = Math.Clamp(_spiritAnger + frames * (_spiritStands ? AngerRises : -AngerFalls), 0, 1);
        return [InstanceGealPoe2.SetValues(MonsterId(_spirit), ("burst", InstanceGealPoe2.Value.Number((float)_spiritAnger)))];
    }

    // Recorded once: it ran one way, past packs 20 to 60 cells beside it, to the rare monster it entered, which stood 685 cells from where it had waited.
    internal const double SpiritPreyCells = 685;
    // Recorded once, the four stags in their order: cells from her, and degrees from the direction in which its host stood from her (the way the grid's angles grow).
    internal static readonly (double Cells, double Degrees)[] StagPlaces = [(41.4, -32.5), (9.0, -153), (44.5, 19.5), (47.9, 124.5)];

    private int _spiritPrey = -1, _stags;

    // The rare monster it makes for: the one whose distance from its start is nearest to the recorded one's; one that died meanwhile gives way to the nearest to it.
    private int? SpiritPrey((int X, int Y) at, double now)
    {
        if (!SpiritWay) return null;
        if (_spiritPrey >= 0 && SpiritMayTake(_spiritPrey)) return _spiritPrey;
        double from = _spiritPrey < 0 ? SpiritPreyCells : 0, least = double.PositiveInfinity;
        int? best = null;
        for (int i = 0; i < _monsters.Count; i++)
            if (SpiritMayTake(i) && _monsters[i].Object.Rarity == MonsterRarity.Rare && Math.Abs(Distance(MonsterCell(i, now), at) - from) is var off && off < least) (best, least) = (i, off);
        if (best is { } prey) (_spiritPrey, _spiritWay) = (prey, []);
        return best;
    }

    private enum SpiritStage { Waiting, Rising, Fleeing, Entering, Inside, Over }

    private SpiritStage _spiritStage;
    private int _spirit = -1, _spiritHost = -1, _spiritPower;
    private double _spiritSince, _spiritDecides;
    private bool _spiritStands, _spiritDue;
    private List<(int X, int Y)> _spiritWay = [];
    private readonly HashSet<int> _spiritTouched = [];

    /// <summary>What the spirit has gathered: the sum of the experience multipliers of the touched monsters killed before it entered one.</summary>
    public int SpiritPower { get { lock (_lock) return _spiritPower; } }

    /// <summary>The monster it entered, null before.</summary>
    public int? SpiritHost { get { lock (_lock) return _spiritHost < 0 ? null : _spiritHost; } }

    internal IReadOnlyCollection<int> SpiritTouched => _spiritTouched;
    public int SpiritMonster => _spirit;

    // Recorded: a touched monster has 20 % more of all skill speeds and of walking, the host 20 and 30; both 30 % of all elemental resistances.
    // The tenth and the fifth of its damage as extra lightning are the mods' (SpiritOfTheStagTouched, ...Possessed).
    private int SpiritStat(int i, string stat)
    {
        bool host = i == _spiritHost && _spiritStage is SpiritStage.Inside;
        if (!host && !_spiritTouched.Contains(i)) return 0;
        return stat switch
        {
            "attack_and_cast_speed_+%" => 20,
            "base_movement_velocity_+%" => host ? 30 : 20,
            "base_resist_all_elements_%" => 30,
            "non_skill_base_all_damage_%_to_gain_as_lightning" => host ? 20 : 10,
            _ => 0,
        };
    }

    // The host is untouchable while the spirit enters it (hidden_monster: cannot be damaged, cannot be stunned, no target).
    private bool SpiritHides(int i) => i == _spiritHost && observationTime < _hostHiddenUntil;

    private double _hostHiddenUntil = double.NegativeInfinity;

    private IEnumerable<byte[]> SpiritTick(double now)
    {
        if (!TormentedSpirits || SpiritPlace is not { } place || _spiritStage is SpiritStage.Over or SpiritStage.Rising or SpiritStage.Entering or SpiritStage.Inside) return [];
        if (_spiritStage == SpiritStage.Fleeing) return [.. SpiritGrowsAngry(now), .. now < _spiritDecides ? [] : SpiritFleeing(now)];
        if (_questFlags.Contains(HuntDone[0])) { _spiritStage = SpiritStage.Over; return RemoveWaitingSpirit(); }
        // (A hunt begun in an earlier visit begins again when she comes near: ours.)
        return !_questFlags.Contains(HuntBegins) || Distance(Walk.Cell(now), place) > 90 ? [] : SpiritRises(place, now);
    }

    private IEnumerable<byte[]> RemoveWaitingSpirit() => ObjectOf(SpiritWaits) is >= 0 and var o && !_objects[o].AwaitsSummon ? [InstanceProtocolPoe2.RemoveObject(ServerObjectId(o))] : [];

    private IEnumerable<byte[]> SpiritRises((int X, int Y) place, double now)
    {
        (_spiritStage, _spiritSince) = (SpiritStage.Rising, now);
        Schedule(now + SpiritStirs, _ => [.. SetObjectState(ObjectOf(SpiritWaits), "fade", 1), .. SetObjectState(ObjectOf(SpiritWaits), "wisp", 1)]);
        Schedule(now + SpiritStirs + 0.03, _ => SetObjectState(ObjectOf(SpiritWaits), "fade", 2));
        Schedule(now + SpiritAppears, t =>
        {
            if (WakeDaemon(-1, SpiritFlees, place, t) is not { } made) { _spiritStage = SpiritStage.Over; return []; }
            _spirit = made.K;
            return made.Sent;
        });
        Schedule(now + SpiritActs, t => _spirit < 0 ? [] : [.. WakeBasicAction(_spirit, t), .. SetObjectState(ObjectOf(Poe2ClientFunctions.Delwyn), "chase_state", 1), .. DelwynSetsOut(t)]);
        Schedule(now + SpiritWaitingGoes, _ => RemoveWaitingSpirit());
        Schedule(now + SpiritRuns, t =>
        {
            if (_spirit < 0) return [];
            (_spiritStage, _spiritSince, _spiritDecides) = (SpiritStage.Fleeing, t, t);
            return [];
        });
        return [];
    }

    private IEnumerable<byte[]> SpiritFleeing(double now)
    {
        _spiritDecides = now + 0.2;
        var sent = new List<byte[]>();
        var (at, her) = (MonsterCell(_spirit, now), Walk.Cell(now));
        for (int i = 0; i < _monsters.Count; i++)
            if (SpiritMayTake(i) && !_spiritTouched.Contains(i) && Distance(MonsterCell(i, now), at) <= SpiritTouches)
            {
                _spiritTouched.Add(i);
                _resistancesMoved.Add(i);
                sent.AddRange(TellMonsterSpeed(i, now));
                sent.AddRange(ShowResistances(i, now));
            }
        var prey = SpiritPrey(at, now);
        if (prey is { } chosen ? Distance(MonsterCell(chosen, now), at) <= SpiritEntersWithin : now - _spiritSince >= SpiritSeconds)
            if ((prey ?? SpiritGoal(at, now, SpiritEntersWithin)) is { } near) return [.. sent, .. SpiritEnters(near, now)];
        // It waits for her.
        double behind = Distance(at, her);
        if (_spiritStands ? behind > SpiritGoesWithin : behind > SpiritStopsBeyond)
        {
            if (!_spiritStands) sent.AddRange(GhostStops(_spirit, now));
            _spiritStands = true;
            return sent;
        }
        _spiritStands = false;
        // Once its time is up it makes for a rare one, whatever lies untouched on the way (recorded: 51 s of flight; seen in a rehearsal: it ran on for minutes).
        bool due = prey is null && now - _spiritSince >= SpiritSeconds;
        if (due && !_spiritDue) (_spiritDue, _spiritWay) = (true, []);
        if (_spiritWay.Count == 0)
        {
            // With no rare monster in the area, or without SpiritWay, from pack to pack: the nearest monster it has not touched yet that is not beside it, then the
            // nearest rare one (ours).
            (int X, int Y)? nearestRare = SpiritGoal(at, now, int.MaxValue) is { } rare ? MonsterCell(rare, now) : null;
            var goal = prey is { } one ? MonsterCell(one, now) : due ? nearestRare ?? NextPack(at, now) : NextPack(at, now) ?? nearestRare;
            if (goal is not { } to) return now - _spiritSince >= SpiritSeconds + 60 ? [.. sent, .. SpiritLeaves(now)] : sent;
            _spiritWay = _walkable is { } open ? GridPath.Route(open, at, to, 6, prey is null ? 60_000 : 1_000_000) : [to];
        }
        // Its legs are some twelve cells long, as recorded.
        while (_spiritWay.Count > 0 && Distance(_spiritWay[0], at) < 10) _spiritWay.RemoveAt(0);
        if (_spiritWay.Count > 0)
        {
            int n = _spiritWay.FindIndex(c => Distance(c, at) >= 12);
            sent.AddRange(WalkDaemon(_spirit, _spiritWay[n < 0 ? _spiritWay.Count - 1 : n], now));
        }
        return sent;
    }

    // One it can touch or enter: alive in the world, an enemy, no boss, no helper.
    private bool SpiritMayTake(int i) => i != _spirit && !_dormant[i] && MonsterAlive(i) && !_daemons.Contains(i) && !_bosses.ContainsKey(i)
        && _monsters[i] is { Variety: not null, Object.Held: null } m && m.Object.Team == 1;

    private (int X, int Y)? NextPack((int X, int Y) at, double now)
    {
        (int X, int Y)? best = null;
        double least = double.PositiveInfinity;
        for (int i = 0; i < _monsters.Count; i++)
            if (SpiritMayTake(i) && !_spiritTouched.Contains(i) && Distance(MonsterCell(i, now), at) is var far && far < least) (best, least) = (MonsterCell(i, now), far);
        return best;
    }

    // The rare monster nearest to it. An area can be without a rare one, or she has killed them all: then a magic one, else a plain one, so that the hunt always ends
    // (ours; the recorded host was a rare one).
    private int? SpiritGoal((int X, int Y) at, double now, int within)
    {
        var host = MonsterRarity.Normal;
        for (int i = 0; i < _monsters.Count; i++)
            if (SpiritMayTake(i) && MonsterRarityOf(i) is var rarity && rarity <= MonsterRarity.Rare && rarity > host) host = rarity;
        int? best = null;
        double least = within;
        for (int i = 0; i < _monsters.Count; i++)
            if (SpiritMayTake(i) && MonsterRarityOf(i) == host && Distance(MonsterCell(i, now), at) is var far && far <= least) (best, least) = (i, far);
        return best;
    }

    private IEnumerable<byte[]> SpiritLeaves(double now)
    {
        _spiritStage = SpiritStage.Over;
        return ReleaseDaemon(_spirit, now);
    }

    private IEnumerable<byte[]> SpiritEnters(int host, double now)
    {
        (_spiritStage, _spiritHost, _hostHiddenUntil) = (SpiritStage.Entering, host, now + HostHidden);
        BossBusy(host, now + HostHidden);
        var sent = new List<byte[]>(GhostStops(_spirit, now)) { GhostActs(_spirit, 0, MonsterCell(host, now), atPlayer: false, now) };
        sent.AddRange(GhostStops(host, now));
        sent.AddRange(ApplyBuff(MonsterId(host), "hidden_monster", HostHidden, now, sourceId: MonsterId(host)));
        sent.AddRange(SetQuestFlags([HuntSucceeds]));
        Schedule(now + SpiritEntered, t =>
        {
            var own = new List<byte[]>(ReleaseDaemon(_spirit, t));
            if (!MonsterAlive(host)) { _spiritStage = SpiritStage.Over; return own; }
            _spiritStage = SpiritStage.Inside;
            own.AddRange(ApplyBuff(MonsterId(host), "tormented_spirit_power", double.PositiveInfinity, t, values: [_spiritPower, _spiritPower], sourceId: MonsterId(host)));
            own.AddRange(TellMonsterSpeed(host, t));
            own.AddRange(ShowResistances(host, t));
            if (ObjectOf(Poe2ClientFunctions.Delwyn) is >= 0 and var him) own.Add(DelwynSays(him, LinePrey));
            own.AddRange(SetObjectState(ObjectOf(Poe2ClientFunctions.Delwyn), "chase_state", 3));
            if (WakeDaemon(-1, SpiritHelper, MonsterCell(host, t), t) is { } helper)
            {
                own.AddRange(helper.Sent);
                Schedule(t + HelperStep, u => HelperStands(helper.K, host, u));
                Schedule(t + StagFirst, u => HelperCalls(helper.K, host, u));
            }
            return own;
        });
        return sent;
    }

    // Recorded: from its first frame to the host's death the helper was set on the host's cell in every frame (S->C 0x1dd, 1030 times in 34 s), also while the host stood still.
    private const double HelperStep = 1 / 30.0;

    private IEnumerable<byte[]> HelperStands(int helper, int host, double now)
    {
        if (_dormant[helper] || !MonsterAlive(host)) return [];
        Schedule(now + HelperStep, t => HelperStands(helper, host, t));
        return [StandBossAt(helper, MonsterCell(host, now), now)];
    }

    // The helper calls a stag every ten seconds.
    private IEnumerable<byte[]> HelperCalls(int helper, int host, double now)
    {
        if (_dormant[helper] || !MonsterAlive(host)) return ReleaseDaemon(helper, now);
        var sent = new List<byte[]>();
        sent.Add(GhostActs(helper, 0, Walk.Cell(now), atPlayer: true, now));
        Schedule(now + StagBeam, t => _dormant[helper] ? [] : [GhostTriggers(helper, 1, Walk.Cell(t), null)]);
        Schedule(now + StagComes, t => _dormant[helper] ? [] : StagComesFor(helper, t));
        Schedule(now + StagEvery, t => HelperCalls(helper, host, t));
        return sent;
    }

    // Where the next stag stands: as the recorded ones did, or on the nearest open cell to a side of it that far from her.
    private (int X, int Y) StagPlace((int X, int Y) her, (int X, int Y) host)
    {
        if (!SpiritWay) return KiteCellAt(her, host, 45) ?? host;
        var (cells, degrees) = StagPlaces[_stags++ % StagPlaces.Length];
        double way = Math.Atan2(host.Y - her.Y, host.X - her.X) + degrees * Math.PI / 180;
        return KiteCellAt(her, ((int)Math.Round(her.X + 100 * Math.Cos(way)), (int)Math.Round(her.Y + 100 * Math.Sin(way))), cells) ?? host;
    }

    // Recorded four times: the stag stood 9, 41, 45 and 48 cells from her and struck towards her.
    private IEnumerable<byte[]> StagComesFor(int helper, double now)
    {
        var her = Walk.Cell(now);
        var place = StagPlace(her, MonsterCell(helper, now));
        if (WakeDaemon(-1, SpiritStag, place, now) is not { } stag) return [];
        var sent = new List<byte[]> { GhostTriggers(helper, 2, place, null) };
        sent.AddRange(stag.Sent);
        sent.Add(GhostActs(stag.K, 3, her, atPlayer: true, now));
        double facing = Math.Atan2(her.Y - place.Y, her.X - place.X);
        // GTSpiritOfTheStagSlam and ...Slam2 (GeometryTrigger 635, 636): eight waves in 1.2 s, 10 to 70 cells out, 25 degrees to either side.
        // Each of the two parts is told once, at the clip's contact, at the stag's own cell (S->C 0x1fa; recorded on the official server, 28 Dec, 1.0.1, four stags of four).
        Schedule(now + StagStrikesAfter, t => _dormant[stag.K] ? [] : [StagPart(stag.K, 0, place), StagPart(stag.K, 1, place)]);
        const int waves = 8;
        for (int wave = 0; wave < waves; wave++)
        {
            double far = 10 + 60.0 * wave / (waves - 1), at = now + StagStrikesAfter + 1.2 * wave / waves;
            foreach (int side in (int[])[25, -25])
            {
                double turn = facing + side * Math.PI / 180;
                (int X, int Y) strike = ((int)Math.Round(place.X + far * Math.Cos(turn)), (int)Math.Round(place.Y + far * Math.Sin(turn)));
                Schedule(at, t => _dormant[stag.K] ? [] : [GhostTriggers(stag.K, 2, strike, null)]);
                // GSSpiritOfTheStagLightningStrike: 10 cells, base effectiveness 3.75, a spell of lightning alone.
                KitCircle(stag.K, new KitImpact(ActorSkillsPoe2.FirstSkillId + 2, StrikeLightning, null, "GSSpiritOfTheStagLightningStrike"), strike, 10, StagDamage(stag.K), at, needsAlive: false);
            }
        }
        Schedule(now + StagStays, t => ReleaseDaemon(stag.K, t));
        return sent;
    }

    // attack_01's contact: 1.85 s, 83.7 units before it (SpiritStag.ao and its rig; the recorded message has the same numbers).
    private static readonly ClipEventPoe2 StagContact = new(0, 1.85f, ClipEventPoe2.Contact, (0, -83.704704f, 0));

    private byte[] StagPart(int k, uint skill, (int X, int Y) at) => BossPartsPoe2.TellsEvent
        ? InstanceSkillsPoe2.TriggeredAtEvent(MonsterId(k), ActorSkillsPoe2.FirstSkillId + skill, NextActionSequence(MonsterId(k)), StagContact, at.X, at.Y)
        : GhostTriggers(k, skill, at, null);

    private static readonly Poe2HitTypes.Hit StrikeLightning = new(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Lightning] = 100 }, new Dictionary<string, int>());

    // The spell's row: 0.5 to 1.5 of its effectiveness (recorded: 29 and 15 at level 10). SpellDamage's own 35 % less is a unique's, which the stag is not.
    private (int Min, int Max) StagDamage(int k) => Act1BossScripts.SpellDamage(_monsters[k].Level, 3.75, more: 1 / Act1BossScripts.UniqueDamage, minFloat: 0.5, maxFloat: 1.5);

    // A kill while it flees (its power), and its host's.
    private void SpiritKill(int i, double now)
    {
        if (_spiritStage is SpiritStage.Fleeing && _spiritTouched.Contains(i))
        {
            _spiritPower += _monsters[i].Variety?.ExperienceMultiplier ?? 100;
            Schedule(now, t => ApplyBuff(PlayerId, "spirit_boost_tracker_buff", double.PositiveInfinity, t, values: [_spiritPower]));
        }
        if (i != _spiritHost) return;
        _spiritStage = SpiritStage.Over;
        Schedule(now, _ => [.. SetQuestFlags(HuntDone), .. SetObjectState(ObjectOf(Poe2ClientFunctions.Delwyn), "chase_state", 4), .. RemoveBuff(PlayerId, "spirit_boost_tracker_buff")]);
    }

    // Its host's drops: tormented_spirit_power's from_league_item_rarity_+%_permyriad.
    private int SpiritRarity(int i) => i == _spiritHost ? _spiritPower / 100 : 0;
}
