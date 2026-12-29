using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The spells whose client action (1.0, build 27491293) does more than its shape in InstanceSessionPoe2.Spells.cs: Ember
/// Fusillade's hovering embers, Hexblast's detonated curses, Lightning Conduit's cone, Power Siphon's one target in
/// Culling range, and the jump back of Comet, Lightning Conduit, His Foul Emergence and Skyfall aimed close.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Ember Fusillade ----

    // The embers above the player, one group a skill. A cast adds its embers, takes the oldest away past the limit and
    // starts the duration again (the client's 0x141f5bb50); at its end they leave one after another (0x141f5b300).
    private sealed class SpellEmbers
    {
        public readonly List<SpellCast> Waiting = [];
        public int Cast;            // counts the casts: a launch planned before the last one does nothing
    }

    private readonly Dictionary<uint, SpellEmbers> _spellEmbers = [];

    /// <summary>The embers hovering above the player (tests).</summary>
    public int SpellEmbersHovering { get { lock (_lock) return _spellEmbers.Values.Sum(e => e.Waiting.Count); } }

    private static bool Hovers(SpellDef def) =>
        def.First.Stat("blazing_cluster_delay_between_projectiles_ms") > 0 && def.First.Stat("blazing_cluster_maximum_number_of_projectiles_allowed") > 0;

    private void SpellHover(SpellCast c, SpellPayload part, double now)
    {
        var first = c.Def.First;
        int limit = first.Stat("blazing_cluster_maximum_number_of_projectiles_allowed");
        if (!_spellEmbers.TryGetValue(c.SkillId, out var embers)) _spellEmbers[c.SkillId] = embers = new();
        for (int n = Math.Min(limit, SpellProjectileCount(c, part)); n > 0; n--) embers.Waiting.Add(c);
        if (embers.Waiting.Count > limit) embers.Waiting.RemoveRange(0, embers.Waiting.Count - limit);
        int cast = ++embers.Cast;
        Schedule(now + first.DurationMs / 1000.0, at =>
        {
            if (embers.Cast != cast) return [];
            _spellEmbers.Remove(c.SkillId);   // on their way: a cast from now on hovers on its own
            // As the first leaves, the client takes one Lightning Infusion for them all (0x141f5cad0).
            var sent = new List<byte[]>();
            var infused = ConsumeInfusions(c, at, sent);
            EmberLeaves(c, part, [.. embers.Waiting.Select(e => e with { Infused = infused })], 0, [], at);
            return sent;
        });
    }

    /// <summary>How far ahead of the player an ember without a target is aimed (cells; 0x143bd793c).</summary>
    public const int EmberAheadCells = 30;

    // The k-th ember leaves from where the player is, at the last cast's monster, else at the point 30 cells ahead of the
    // player (0x141f5b65e). When there is no such monster, or an ember of this fusillade has gone at it already, it takes
    // the nearest one that has none yet within blazing_cluster_subsequent_targeting_radius of there; when all have, the
    // round starts again with the nearest (0x141f3dcb0). A target further than 120 cells from the player is dropped
    // (0x141f5b39d). Each deals ember_fusillade_damage_+%_final_per_ember_fired more for every one before it.
    private void EmberLeaves(SpellCast last, SpellPayload part, List<SpellCast> embers, int k, HashSet<int> gone, double now)
    {
        if (k >= embers.Count) return;
        var first = last.Def.First;
        var from = Walk.Cell(now);
        int? target = last.Target is int t && MonsterAlive(t) && Distance(MonsterCell(t, now), from) <= Poe2Spells.ActionRange ? t : null;
        (double X, double Y) ahead = Walk.Walking ? Walk.Direction : (last.Cast.AimCell.X - from.X, last.Cast.AimCell.Y - from.Y);
        var at = target is int m ? MonsterCell(m, now) : SpellClamp(from, ((int)(ahead.X * 1000), (int)(ahead.Y * 1000)), EmberAheadCells);
        if (target is not int free || gone.Contains(free))
        {
            double within = first.Stat("blazing_cluster_subsequent_targeting_radius") + SpellSlack;
            target = SpellNearest(at, within, gone, now);
            if (target is null && gone.Count > 0 && (target = SpellNearest(at, within, [], now)) is not null) gone.Clear();
        }
        if (target is int found)
        {
            gone.Add(found);
            at = MonsterCell(found, now);
        }
        var c = embers[k];
        // Its quality is in the explosion's set and the beam's, over the first set's value and the same in both.
        c = c with { More = c.More * (1 + k * c.Def.Parts.Max(p => p.Stat("ember_fusillade_damage_+%_final_per_ember_fired")) / 100.0) };
        double speed = SpellProjectileSpeed(c), range = SpellProjectileRange(c.Def, part, speed);
        if (target is int lit) EmberBeam(c, lit, now + Distance(at, from) / speed);
        if (at == from)
        {
            if (target is int here) Schedule(now, x => SpellHit(c, part, here, (from.X, from.Y), x, projectile: true));
        }
        else if (ProjectileGeometry) SpellFlyCells(c, part, Poe2Projectiles.CentreOf(from), Poe2Projectiles.CentreOf(at), speed, range, now);
        else
        {
            double length = Distance(at, from);
            SpellFly(c, part, (from.X, from.Y), ((at.X - from.X) / length, (at.Y - from.Y) / length), speed, range, now);
        }
        ScheduleAction(now + first.Stat("blazing_cluster_delay_between_projectiles_ms") / 1000.0, x => EmberLeaves(last, part, embers, k + 1, gone, x));
    }

    // ---- Frostflame Nova ----

    // Until when the ice of a Frostflame Nova keeps a monster from being ignited.
    private readonly Dictionary<int, double> _frostflame = [];

    private const double FrostflameSeconds = 0.5;       // skill_specific_stat_description_mode: "Hits enemies every 0.5 seconds until affected Ignite expires"

    // "While the wave doesn't deal damage, the ice latches onto Ignited enemies, refreshing the duration of their active Ignite and rapidly
    // Freezing them but preventing them from being Ignited further until the Ignite expires." The freeze is stronger by the stat's share for
    // each percent of the target's ailment threshold the ignite deals a second. Ours: the first hit comes half a second after the wave,
    // and a second nova while the ice is there only refreshes.
    private IEnumerable<byte[]> SpellFrostflame(SpellCast c, SpellPayload cold, (int X, int Y) from, double radius, double now)
    {
        var sent = new List<byte[]>();
        foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, from, radius, now)).ToList())
        {
            var burning = IgnitesOf(i, now);
            if (burning.Count == 0) continue;
            foreach (var d in burning) d.Until = Math.Max(d.Until, now + d.Seconds);
            double until = burning.Max(d => d.Until);
            sent.AddRange(ApplyBuff(MonsterId(i), "ignited", until - now, now, c.SkillId));
            bool iced = _frostflame.GetValueOrDefault(i) > now;
            _frostflame[i] = until;
            if (!iced) Schedule(now + FrostflameSeconds, t => FrostflameHit(c, cold, i, t));
        }
        return sent;
    }

    private List<SpellDot> IgnitesOf(int i, double now) => _spellDots.Where(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite && now < d.Until).ToList();

    private IEnumerable<byte[]> FrostflameHit(SpellCast c, SpellPayload cold, int i, double now)
    {
        var burning = MonsterAlive(i) ? IgnitesOf(i, now) : [];
        if (burning.Count == 0) { _frostflame.Remove(i); return []; }
        const string Freeze = "active_skill_hit_damage_freeze_multiplier_+%_final";
        double percent = 100 * burning.Max(d => d.PerSecond) / MonsterAilmentThreshold(i);
        double more = 1 + percent * cold.Stat("active_skill_hit_damage_freeze_multiplier_+permyriad_final_per_1%_of_target_ailment_threshold_being_dealt_by_ignite_per_second") / 10000.0;
        var part = cold with { Stats = new Dictionary<string, int>(cold.Stats) { [Freeze] = (int)Math.Min(1_000_000, Math.Round((100 + cold.Stat(Freeze)) * more - 100)) } };
        var at = MonsterCell(i, now);
        Schedule(now + FrostflameSeconds, t => FrostflameHit(c, cold, i, t));
        return SpellHit(c, part, i, (at.X, at.Y), now);
    }

    // ---- Hexblast ----

    // Every cursed monster in the area (at most hexblast_maximum_number_of_explosions, nearest the aim first: ours) loses
    // its curse, which explodes round it with the secondary radius (0x1416f71d0); a curse half over deals and covers more
    // (0x141caad40, hexblast_*_while_curse_is_50%_expired). A monster without a curse has nothing to detonate.
    // One after the other (0x141cbaff0): each looks for its monster's curse when it explodes and hands it to the hit on that monster, so the
    // hit still finds the curse (Despair's resistance), and so do the hits on the cursed ones beside it. That it goes only after the hit on
    // its own monster is inferred from that order: the removal itself is the server's.
    private IEnumerable<byte[]> SpellHexblast(SpellCast c, SpellPayload part, (int X, int Y) at, double radius, double now)
    {
        var first = c.Def.First;
        var cursed = Enumerable.Range(0, _monsters.Count).Where(MonsterAlive)
            .Select(i => (I: i, Curse: DebuffsOn(i, now).Where(d => d.Kind == Poe2SkillKinds.Kind.Curse).MinBy(d => d.Until), Cell: MonsterCell(i, now)))
            .Where(x => x.Curse is not null && InArea(x.I, at, radius, now))
            .OrderBy(x => Distance(x.Cell, at)).Take(first.Stat("hexblast_maximum_number_of_explosions")).ToList();
        var sent = new List<byte[]>();
        foreach (var (i, curse, cell) in cursed)
        {
            bool late = curse!.HalfExpired(now);
            double more = late ? 1 + first.Stat("hexblast_damage_+%_final_while_curse_is_50%_expired") / 100.0 : 1;
            double area = late ? Math.Sqrt(1 + first.Stat("hexblast_area_of_effect_+%_final_while_curse_is_50%_expired") / 100.0) : 1;
            var blast = c with { More = c.More * more, Area = c.Area * area };
            sent.AddRange(SpellHitArea(blast, part, cell, SpellRadius(first.SecondaryRadius > 0 ? first.SecondaryRadius : first.Radius, blast), now));
            if (!_debuffs.TryGetValue(i, out var on) || !on.Remove(curse)) continue;
            sent.AddRange(HideBuff(MonsterId(i), curse.Buff, now));
            sent.AddRange(CurseRemoved(i, curse, now));
        }
        return sent;
    }

    // ---- Lightning Conduit ----

    /// <summary>Half the angle of Lightning Conduit's cone: the client keeps what is between the facing − 60° and + 60°
    /// (1.0472 rad, 0x141dd88d7-0x141dd89e5).</summary>
    public const double ConduitHalfAngle = 60;

    private const int ExtraBoltClone = 64;

    private List<byte[]> SpellConduit(SpellCast c, SpellPayload part, (int X, int Y) from, double radius, double now)
    {
        var aim = c.Aim != (0, 0) ? c.Aim : _actionFacing;   // aimed at the player's own cell: the way the player faces
        var sent = new List<byte[]>();
        var struck = MonstersInCone((from.X, from.Y), (aim.X, aim.Y), radius, ConduitHalfAngle, now).ToList();
        // "significantly more damage to Shocked enemies": 10 % more for each 5 % the shock adds to the damage taken; whole steps
        // of 5 are ours (the client has no reader of it). The shock stays: neither the text nor the skill's types take it.
        double Shock(int i) => ShockOf(SpellAilmentOf(i), now);
        IEnumerable<byte[]> Bolt(int i)
        {
            int more = c.Def.First.Stat("lightning_conduit_damage_+%_final_per_5%_increased_damage_taken_from_shock") * (int)Math.Floor(Shock(i) * 100 / 5 + 1e-6);
            return SpellHit(more == 0 ? c : c with { More = c.More * (1 + more / 100.0) }, part, i, (from.X, from.Y), now);
        }
        // "If there is a Shocked enemy in the target area, additional lightning bolts are distributed among the targets hit":
        // one each in turn, from the nearest on (the order is ours).
        int extra = struck.Any(i => Shock(i) > 0) ? c.Def.First.Stat("lightning_conduit_x_additional_strikes_if_consumed_a_shock") : 0;
        foreach (int i in struck) sent.AddRange(Bolt(i));
        for (int k = 0; k < extra && struck.Where(MonsterAlive).OrderBy(i => Distance(from, MonsterCell(i, now))).ToList() is { Count: > 0 } left; k++)
        {
            // The client's cast draws one bolt for each enemy; a further one is an action of its own (0x14170faf0). Its clone number, clear
            // of the cast's own, is ours.
            if (c.Cast.Effect is { Action: > 0 and var action })
                sent.Add(InstanceSkillsPoe2.DetachedAction(PlayerId, (ushort)action, c.SkillId, c.Cast.Sequence, (byte)(ExtraBoltClone + k % 128),
                    InstanceSkillsPoe2.TargetData(MonsterId(left[k % left.Count]))));
            sent.AddRange(Bolt(left[k % left.Count]));
        }
        return sent;
    }

    // ---- Power Siphon ----

    private bool InCullRange(int i) =>
        SkillModifiers.InCullRange((int)(_monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity), _monsterLife[i] / (double)SpellMaximumLife(i), CullThreshold(i, observationTime));

    // Power Siphon ("Can only target Enemies in Culling range", ActiveSkills row 91) strikes the action's target and no
    // other (the contact 0x1416d5200 reads the target object; without one it plays an effect at the ground).
    // "Enemies within Culling range will be ... instantly killed on Hit, granting a Power Charge": the text's one charge, no stat
    // has it (the gem's chance_to_gain_1_more_charge_% may add one).
    private IEnumerable<byte[]> SpellSiphon(SpellCast c, SpellPayload part, (int X, int Y) from, double now)
    {
        if (c.Target is not int t || !MonsterAlive(t) || !InCullRange(t)) return [];
        var sent = new List<byte[]>(SpellHit(c, part, t, (from.X, from.Y), now));
        var skill = SkillStatBag(c.SkillId);
        if (!MonsterAlive(t) && !CannotGenerate(skill, ChargeTypePoe2.Power))
            sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null, skill));
        return sent;
    }

    // ---- the jump back of a spell aimed close ----

    private sealed record Backflip((int X, int Y) From, (int X, int Y) To, double Start, double End, bool OfClip = false, (double X, double Y)[]? Track = null, bool Dash = false, bool Followed = false, bool Stops = false, Func<double, double>? Pace = null, bool Knocked = false);   // Pace: the share of the way after a share of the time; evenly without

    private const string BackflipDistanceStat = "range_backflip_conditional_distance";

    private Backflip? _backflip;

    /// <summary>The length (world units) of the jump back: the <c>move</c> event of the clips the client adds.</summary>
    public const double BackflipUnits = 200;

    // The clips of the animation a spell aimed close adds (Animation CometStationary lists Comet, and so on): the shortest
    // action each plays for, its length, and the start and end of its MoveEventType "move", position (0, 200, 0) in model
    // space, where -y is ahead (comet.atl, screaming_devastation.atl, verisium_comet.atl, lightning_conduit.atl; seconds).
    // Comet's shorter clips inherit the longest one's event as it is, so it runs past their end.
    internal static readonly (double Shortest, double Length, double From, double To)[] CometBackflips =
        [(2.1, 2.5, 1.40008, 2.24898), (1.7, 2.0, 1.40008, 2.24898), (1.5, 1.75, 1.40008, 2.24898), (0, 1.5, 1.40008, 2.24898)];
    internal static readonly (double Shortest, double Length, double From, double To)[] ConduitBackflips =
        [(2.1, 2.5, 1.40008, 2.24898), (1.7, 2.0, 0.90065, 1.76035), (1.5, 1.75, 0.66743, 1.50293), (0, 1.5, 0.43082, 1.25182)];

    /// <summary>Whether those clips move the player with these hands (ItemStances rows, null: empty). In Character.act's
    /// stances DaggerSceptre, DaggerSpiritShield, OneHandSwordSceptre, OneHandSwordSpiritShield, SceptreSpiritShield (it
    /// plays its parent's sword_focus clips), SpearSceptre, SpearSpiritShield and Trap they have no move event (they inherit
    /// the standing clip's events): the player stays. Rows: Dagger 1, OneHandSword 3 (also a two-handed sword 6 or mace 7
    /// beside an off hand), Spear 10, SpiritShield 11 (a focus), Sceptre 13, Trap 20.</summary>
    public static bool BackflipMoves(int? main, int? off) =>
        (main, off) is not ((1 or 3 or 6 or 7 or 10, 11 or 13) or (13, 11) or (20, null));

    /// <summary>
    /// "Targeting close to you will cause you to jump back as you cast": when the target cell is nearer than
    /// range_backflip_conditional_distance cells at the action's start (0x141d91010 for Comet and Skyfall's VerisiumComet,
    /// 0x141dd8470 for Lightning Conduit), the client plays a second animation over the cast, whose clip moves the
    /// player 200 units away from where he faces, the aim, but not out of an enemy he stands at (HeldByBodies). The server's walk follows, up to the first wall; no message (the client moves itself).
    /// </summary>
    private void SpellBackflip(string effectId, int close, (int X, int Y) aim, double start, double seconds)
    {
        double distance = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (close <= 0 || distance >= close || !BackflipMoves(MainHand?.Stance, OffHand?.Stance)) return;
        var clips = effectId switch
        {
            "CometPlayer" or "HisFoulEmergencePlayer" or "SkyfallPlayer" => CometBackflips,
            "LightningConduitPlayer" => ConduitBackflips,
            _ => null,
        };
        var facing = distance > 0 ? aim : _actionFacing;
        double length = Math.Sqrt((double)facing.X * facing.X + (double)facing.Y * facing.Y);
        if (clips is null || length == 0) return;
        var clip = clips.First(x => seconds >= x.Shortest);
        double scale = seconds / clip.Length, until = Math.Min(clip.To, clip.Length);
        double cells = BackflipUnits / UnitsPerCell * (until - clip.From) / (clip.To - clip.From);
        ScheduleAction(start + clip.From * scale, t =>
        {
            var from = Walk.Cell(t);
            var to = BackflipReach(from, (-facing.X / length, -facing.Y / length), cells);
            if (HeldByBodies(from, to, t)) return;
            _backflip = new(from, to, t, t + (until - clip.From) * scale);
        }, cancellable: true);
    }

    // Straight back up to the first wall, on the client's line over the cells (TraceRoll). The clips' move event says
    // "Everything", collision mode 0: its motion (0x1423323e0) ends at the last open cell of the line (0x142336950,
    // 0x142339130); only the mode LeapOver (3) searches a path (0x142335d40), so nothing slides along the wall as a roll
    // does. Ours: a line a wall shortens may have another slope, so the shorter one is traced too.
    private (int X, int Y) BackflipReach((int X, int Y) from, (double X, double Y) unit, double distance)
    {
        (int X, int Y) end = (from.X + (int)Math.Round(unit.X * distance), from.Y + (int)Math.Round(unit.Y * distance));
        while (true)
        {
            var reached = TraceRoll(from, end, out _);
            if (reached == end) return end;
            end = reached;
        }
    }

    // The walk estimate along the jump back (with RollTick, first thing in each message and frame); a roll, a death or the
    // jump's end ends it.
    private void BackflipTick(double now)
    {
        // While a dash or a leap moves her a silent client is no sign of anything (DirectionWalk.RecordsSilentAfter).
        if (_backflip is not null || _slamTravel is not null) Walk.RecordSeen(now);
        if (_backflip is not { } flip) return;
        if (_roll is not null || _playerLife <= 0)
        {
            _backflip = null;
            return;
        }
        if (flip.Followed)      // the client's own records lead (InstanceSessionPoe2.WalkRecords.cs) while they come: a released key ends them
        {
            if (now - Math.Max(_recordAt, _recordSeenAt) < DashRecordGap)
            {
                if (now >= flip.End) _backflip = null;
                return;
            }
            flip = _backflip = flip with { From = Walk.Cell(now), Start = Math.Min(now, flip.End), Followed = false, Track = null, Pace = null };
        }
        double t = flip.End <= flip.Start ? 1 : Math.Clamp((now - flip.Start) / (flip.End - flip.Start), 0, 1);
        if (flip.Pace is { } pace) t = pace(t);
        var (x, y) = flip.Track is { } track ? TrackCell(track, t)
            : ((int)Math.Round(flip.From.X + (flip.To.X - flip.From.X) * t), (int)Math.Round(flip.From.Y + (flip.To.Y - flip.From.Y) * t));
        if (flip.Stops && StopsBefore(Walk.Cell(now), (x, y), now) is { } before)   // Pounce, at a body in his way
        {
            Walk.SetCell(before.X, before.Y, now);
            (_backflip, _leapStopped) = (null, true);
            return;
        }
        Walk.SetCell(x, y, Math.Min(now, flip.End));
        if (now >= flip.End) _backflip = null;
    }
}
