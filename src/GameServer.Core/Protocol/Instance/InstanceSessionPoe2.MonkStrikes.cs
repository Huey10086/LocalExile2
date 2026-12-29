using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Three of the Monk's strikes (gems.json, the skills' texts and the client's classes, build 27491293):
/// <list type="bullet">
/// <item>Shattering Palm: its strike coats the enemies within its radius in shards (buff shattering_palm_debuff). An enemy that
/// has then taken shattering_palm_debuff_damage_threshold damage shatters them: ShatteringPalmExplosionPlayer round it.</item>
/// <item>Whirling Assault: each of its clip's damage patterns is a strike of its own, which leaves out whom the patterns that it
/// names (previous_patterns_to_exclude_from) really struck (the swing driver 0x141d58a70, 0x141d54810).</item>
/// <item>Flicker Strike: a teleport to an enemy and a strike; every Power Charge it consumes gives
/// flicker_strike_additional_flickers_from_power_charges more (0x141fcf9ae), which are flicker_strike_repeat_attack_speed_+%_final
/// faster. The first teleport goes 65 cells far, the others 45 (flicker_strike.geal, read by 0x141fce430); a repeat goes to the
/// enemy struck least often (0x141fce890).</item>
/// </list>
/// Hand of Chayula: InstanceSessionPoe2.HandOfChayula.cs.
/// Inferred: the shards lie round the enemy struck, have no end (the data has none) and a new coat starts over; the whirl advances
/// as its clip's glide does (without that data evenly) and straight, and a pattern strikes at its end; among enemies struck as often the nearest is next.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ShatteringPalm = "ShatteringPalmPlayer", ShardExplosion = "ShatteringPalmExplosionPlayer", PalmShardBuff = "shattering_palm_debuff",
        WhirlingAssault = "WhirlingAssaultPlayer", FlickerStrike = "FlickerStrikePlayer";

    // What the strike of one of these has done when it has landed; the monsters it hit.
    private IEnumerable<byte[]> AfterMonkStrike(SkillHit hit, IReadOnlyList<int> struck, double now) => hit.Use?.Gem.Effect.Id switch
    {
        ShatteringPalm => CoatInShards(hit.Use, struck, now),
        _ => [],
    };

    // ---- Shattering Palm ----

    private readonly Dictionary<int, (AttackUse Use, int Left)> _palmShards = [];

    /// <summary>The damage the i-th monster has to take until its shards shatter, null without shards.</summary>
    public int? ShardsOn(int i) => _palmShards.TryGetValue(i, out var s) ? s.Left : null;

    private IEnumerable<byte[]> CoatInShards(AttackUse use, IReadOnlyList<int> struck, double now)
    {
        if (struck.Count == 0) yield break;
        var centre = MonsterCell(struck[0], now);
        double radius = SetRadius(use, 0) + AreaSlack;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !InArea(i, centre, radius, now)) continue;
            int threshold = use.Value(0, "shattering_palm_debuff_damage_threshold");
            _palmShards[i] = (use, threshold);
            foreach (var m in ApplyBuff(MonsterId(i), PalmShardBuff, double.PositiveInfinity, now, use.SkillId,
                data: ShardProgress(threshold, threshold))) yield return m;
        }
    }

    // The debuff's own text is "[0] * 100 / [1] %" (ShatteringPalmDebuff 0x141b02650; none when [1] is not above 0). That
    // [0] is the damage taken and not the damage left: inferred.
    private static uint[] ShardProgress(int threshold, int left) => [(uint)(threshold - left), (uint)threshold];

    // The monster lost life to damage (DamageMonster; a killing blow counts whole).
    private void CrackShards(int i, int damage, double now)
    {
        if (damage <= 0 || !_palmShards.TryGetValue(i, out var shards)) return;
        if (damage < shards.Left)
        {
            if (_monsterLife[i] <= 0) _palmShards.Remove(i);
            else
            {
                int left = shards.Left - damage, threshold = shards.Use.Value(0, "shattering_palm_debuff_damage_threshold");
                _palmShards[i] = shards with { Left = left };
                Schedule(now, _ => UpdateBuffData(MonsterId(i), PalmShardBuff, shards.Use.SkillId, ShardProgress(threshold, left)));
            }
            return;
        }
        _palmShards.Remove(i);
        var at = MonsterCell(i, now);
        Schedule(now, t => Shatter(shards.Use.SkillId, i, at, t));
    }

    private IEnumerable<byte[]> Shatter(uint skill, int i, (int X, int Y) at, double now)
    {
        foreach (var m in RemoveBuff(MonsterId(i), PalmShardBuff)) yield return m;
        if (_gemTable.Triggered(ShardExplosion) is not { } gem || TriggeredUse(skill, gem, now) is not { } use) yield break;
        foreach (var m in ShowTriggered(skill, gem, at)) yield return m;
        foreach (var m in AttackArea(use, 0, at, SetRadius(use, 0), now)) yield return m;
    }

    // ---- Whirling Assault ----

    /// <summary>How far the whirl takes the player: the move of its clips' root, 540 world units.</summary>
    public const double WhirlCells = 540 / UnitsPerCell;

    // Whether its clip's glide moves him (the real client's way on 2026-12-27 is that glide's); without the clip's data the whirl goes its cells evenly.
    private bool WhirlsByClip(double seconds) => ClipMoves && AllGlides
        && PlayerClips.Glides(ClassRow.ObjectType, WhirlingAssault, MainHand?.Stance, OffHand?.Stance, seconds).Length > 0;

    // Whom one pattern of a swing struck, and the lists of the patterns it leaves out.
    private sealed record PatternHits(HashSet<int> Struck, HashSet<int>[] Before);

    private bool AddWhirl(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double swing, double seconds)
    {
        var way = aim == (0, 0) ? (X: 0, Y: 1) : aim;
        var (patterns, gap) = PlayerClips.Swing(ClassRow.ObjectType, WhirlingAssault, MainHand?.Stance, OffHand?.Stance, seconds, null);
        if (patterns is not { Length: > 0 })
        {
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {WhirlingAssault} swing", gap ?? "no patterns");
            return false;
        }
        // His clip's glide then takes him along (GlideByClip), and each pattern strikes from where he is.
        bool glides = WhirlsByClip(seconds);
        var lists = patterns.Select(_ => new HashSet<int>()).ToArray();
        var (min, max) = use.Damage(0);
        int stun = use.Combat?.Hits is [var first, ..] ? first.Stun : 0;
        for (int k = 0; k < patterns.Length; k++)
        {
            double share = Math.Clamp(patterns[k].Keys[^1][0], 0, 1);
            var at = PlayerMoveEnd(from, way, WhirlCells * share);
            _skillHits.Add(new(swing + seconds * share, at, null, StrikeRadius + StrikeSlack, true, min, max, stun, glides ? null : at, 0, Use: use, Set: 0,
                Swing: new([patterns[k]], use.Weapon.Range, way)) { Strikes = glides ? stands => stands : null, Pattern = new(lists[k], lists[Math.Max(0, k - patterns[k].Excludes)..k]) });
        }
        if (glides) return true;
        var end = PlayerMoveEnd(from, way, WhirlCells);
        ScheduleAction(swing + seconds, t => CarryPlayer(use.Way, end, t), cancellable: true);
        return true;
    }

    // ---- Wind Blast ----

    // "{0}% more Damage to enemies within 1.5 metres of you, scaling down to no bonus at 4 metres or further" (its quality). The client
    // only knows that the hit depends on its target (0x1427ac191); that it falls evenly between the two is inferred.
    private double NearMore(AttackUse use, int set, int i, double now) =>
        use.Value(set, "wind_blast_damage_+%_final_from_distance") is not 0 and var most ? 1 + most / 100.0 * Math.Clamp((4 - MetresTo(i, now)) / 2.5, 0, 1) : 1;

    // ---- Wave of Frost ----

    /// <summary>The wave's angle to either side of the way the player faces, in radians, and how long it takes to its full
    /// radius (the client's 0x141f09090: two lines at 0.3927 and 0.3 s; its front moves evenly, 0x14178d845).</summary>
    public const double FrostWaveHalfAngle = Math.PI / 8, FrostWaveSeconds = 0.3;

    private bool AddFrostWave(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (!HitDebuffs || use.Gem.Effect.Id != "WaveOfFrostPlayer") return false;
        Schedule(contact, t => ReleaseFrostWave(use, from, aim, t), cancellable: true);
        return true;
    }

    private IEnumerable<byte[]> ReleaseFrostWave(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double now)
    {
        double reach = SetRadius(use, 0);
        // How far off the front gets to what stands at a cell; null for what the wave passes by.
        double? Gets((int X, int Y) cell, double size) =>
            InWedge(cell, size, from, aim, FrostWaveHalfAngle, reach) ? Math.Clamp(Distance(cell, from) - size, 0, reach) : null;
        var (min, max) = use.Damage(0);
        int stun = use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || Gets(MonsterCell(i, now), MonsterBody(i).TargetingSize) is not { } far) continue;
            int struck = i;
            Schedule(now + FrostWaveSeconds * far / reach, t => HitMonster(struck, min, max, stun, from, melee: true, t, use, 0).ToList());
        }
        return HitStanding(use, 0, min, max, from, (cell, size) => Gets(cell, size) is not null, projectile: false, now)
            .Concat(AttackFollowUps(use, from, null, aim, now));
    }

    // Whether what stands at a cell and is so large is within a wedge: so far to either side of the way (radians), to the reach.
    private static bool InWedge((int X, int Y) cell, double size, (int X, int Y) apex, (int X, int Y) way, double half, double reach)
    {
        double length = Math.Sqrt((double)way.X * way.X + (double)way.Y * way.Y);
        var (ux, uy) = length == 0 ? (0.0, 1.0) : (way.X / length, way.Y / length);
        var (sin, cos) = Math.SinCos(half);
        double dx = cell.X - apex.X, dy = cell.Y - apex.Y;
        return dx * dx + dy * dy <= (reach + size) * (reach + size) && Math.Abs(dx * uy - dy * ux) * cos - (dx * ux + dy * uy) * sin <= size;
    }

    // ---- Falling Thunder's cone ----

    private const string FallingThunder = "FallingThunderPlayer";

    /// <summary>Half of the angle of Falling Thunder's cone: 1.3963 radians in all (0x1417b9112; a share of the whole circle,
    /// 0x141d7a871).</summary>
    public const double ThunderHalfAngle = 80 * Math.PI / 180 / 2;

    // The cone begins where the staff comes down and its radius is the less by how far that is from the player (0x1417b8f7d). That
    // this is at the weapon's reach is inferred: the client takes a point of the animation.
    private static SkillHit ThunderCone(SkillHit slam, (int X, int Y) aim, double reach) =>
        slam with { Radius = Math.Max(0, slam.Radius - reach), Cone = (aim, ThunderHalfAngle) };

    // ---- Wind Blast's cone ----

    private const string WindBlast = "GaleStrikePlayer";

    /// <summary>Half of the angle of Wind Blast's cone: 0.5934 radians in all, from the player (shape kind 1 at the player's own
    /// cell, 0x141eb7d74); its length is the area radius ("Cone length is 6 metres"). The client's front runs along it within a part of
    /// the swing (0x141eb7cf1); here the whole cone is struck at the contact, and what is nearer than the front's start is in it too
    /// (inferred).</summary>
    public const double WindHalfAngle = 17 * Math.PI / 180;

    // ---- Flicker Strike ----

    /// <summary>first_teleport_range and teleport_range of flicker_strike.geal, in cells.</summary>
    public const int FirstFlickerCells = 65, FlickerCells = 45;

    private double _noPowerUntil = double.NegativeInfinity;      // cannot_gain_power_charges_during_skill

    private static double FlickerReach(SkillModifiers m, int cells) => cells * Math.Max(0, 100 + m.Stat("flicker_strike_teleport_range_+%")) / 100.0;

    // The enemy to flicker to from a cell: the one struck least often, then the nearest.
    private int? FlickerTarget((int X, int Y) from, double reach, IReadOnlyDictionary<int, int> struck, double now) =>
        Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, from, reach, now))
            .OrderBy(i => struck.GetValueOrDefault(i)).ThenBy(i => Distance(from, MonsterCell(i, now))).Select(i => (int?)i).FirstOrDefault();

    // Its first strike has a clip of its own, whose blow comes later in it (906 of 1500 ms) than those of the strikes its charges add: by those the
    // target died 158 ms before the blow (lab 2026-12-27). As he walks another one plays, with the same blow.
    private string FirstFlickerClip() =>
        PlayerClips.Has(ClassRow.ObjectType, FlickerStrike + "|first", MainHand?.Stance, OffHand?.Stance) ? FlickerStrike + "|first" : FlickerStrike;

    // The strikes its charges give, after the first one: how long they take.
    private double AddFlickers(AttackUse use, int? first, double start, double seconds, double share)
    {
        int more = use.PowerCharges * use.Value(0, "flicker_strike_additional_flickers_from_power_charges");
        double each = seconds / Math.Max(0.01, 1 + use.Value(0, "flicker_strike_repeat_attack_speed_+%_final") / 100.0), reach = FlickerReach(use.Modifiers, FlickerCells);
        var struck = new Dictionary<int, int>();
        if (first is int named) struck[named] = 1;
        var (min, max) = use.Damage(0);
        int stun = use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0;
        bool over = false;
        for (int k = 0; k < more; k++)
            ScheduleAction(start + k * each, t =>
            {
                if (over) return;
                var from = Walk.Cell(t);
                // Nobody left to go to: the client stands idle then (lab part blow16d), and the next skill waits for nothing.
                if (FlickerTarget(from, reach, struck, t) is not int next)
                {
                    over = true;
                    InterruptPlayerAction(t);
                    _noPowerUntil = Math.Min(_noPowerUntil, t);
                    return;
                }
                struck[next] = struck.GetValueOrDefault(next) + 1;
                var cell = MonsterCell(next, t);
                CarryPlayer(use.Way, DashEnd(from, cell, use), t);
                _skillHits.Add(new(t + each * share, cell, next, StrikeRadius + StrikeSlack, true, min, max, stun, null, reach, Use: use, Set: 0));
            }, cancellable: true);
        return more * each;
    }
}
