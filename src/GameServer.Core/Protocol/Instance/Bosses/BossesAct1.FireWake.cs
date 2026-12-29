using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// One piece of a Blazing Lance's wall as the client's FireWakeSpear action lays and moves it (0x141d39550, 0x141d39e90,
/// 0x141d3a340, 0x141d3a5e0): a box along the spear's line on either side of it, as deep as the skill's radius. Set off, both boxes
/// run outwards until they are as far as its secondary radius.
/// </summary>
public readonly record struct FireWakePiece((double X, double Y) Centre, (double X, double Y) Along)
{
    /// <summary>The world units of the spear's way a piece takes (0x141d39800's constants 170 and 85), and what a wall has of them:
    /// its counter starts at 120 (0x141d39275) and each takes 15 (0x141d39894).</summary>
    public const double UnitsLong = 170;
    public const int Most = 120 / 15;

    public const double HalfLongCells = UnitsLong / 2 / Poe2AnimationClock.UnitsPerCell;

    /// <summary>How far along the spear's way the k-th piece's middle is, in world units.</summary>
    public static double UnitsAt(int k) => UnitsLong / 2 + UnitsLong * k;

    /// <summary>Whether a player's cell is in the piece when its boxes' far sides are <paramref name="far"/> cells from the line and
    /// they are <paramref name="deep"/> cells deep.</summary>
    public bool Covers((double X, double Y) p, double far, double deep)
    {
        double dx = p.X - Centre.X, dy = p.Y - Centre.Y;
        double along = Math.Abs(dx * Along.X + dy * Along.Y), aside = Math.Abs(dx * Along.Y - dy * Along.X);
        return along <= HalfLongCells + InstanceSessionPoe2.AreaToPlayer && aside <= far + InstanceSessionPoe2.AreaToPlayer
            && aside >= far - deep - InstanceSessionPoe2.AreaToPlayer;
    }
}

public static partial class Act1BossScripts
{
    public const string BlazingLance = "HusbandMonsterBlazingLance";

    /// <summary>The Projectiles row of both spears: SkillArtVariations fire_wake_spear, variant 1001 (the skill's), 6000 units a second.</summary>
    public const string BlazingLanceSpear = "Metadata/Projectiles/HusbandInvisibleProj";
    public const double BlazingLanceSpearUnits = 6000;

    /// <summary>overhead_01's two contacts, for a server without animation-clips.json.</summary>
    static readonly double[] BlazingLanceContacts = [0.849, 2.703];

    /// <summary>The wall's ground kind, for tests and logs. The client draws the wall itself.</summary>
    public const string FireWakeGround = "FireWake";

    /// <summary>What standing in the wall costs a second: the skill's base_fire_damage_to_deal_per_minute (factor 3.0, BaseEffectiveness
    /// 8.65, 1.75 % a level; GrantedEffectStatSets 8755) as a monster's other damage over time (<see cref="Poe2MonsterSkills.DotOf"/>).</summary>
    public static double FireWakePerSecond(int level) =>
        3.0 * Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", 8.65, 0.0175), level) / Poe2BossesLate.DotDivisor * UniqueDamage * Poe2Bosses.DamageScale;

    /// <summary>
    /// Draven's Blazing Lance as the client's action plays it. At the clip's first contact a spear flies out and leaves a piece of
    /// wall each 170 units of its way, up to eight, which stand for the skill's 4 s. At the second contact another spear follows
    /// and sets off each piece it passes: it runs to both sides at fire_wake_spear_wall_speed, hits what it meets and is gone.
    /// The wall is one action with one list of whom it has hit, so it hits once. Inferred: standing in the wall burns by the
    /// skill's fire damage per minute (no other part of it has a use for that), and once however many pieces overlap.
    /// </summary>
    static IEnumerable<byte[]> FireWake(BossContextPoe2 b, BossMoveCastPoe2 cast)
    {
        var skill = b.SkillData(BlazingLance);
        double deep = InstanceSessionPoe2.AreaCells(skill?.Stat("active_skill_base_area_of_effect_radius", 8) ?? 8);
        double reach = InstanceSessionPoe2.AreaCells(skill?.Stat("active_skill_base_secondary_area_of_effect_radius", 50) ?? 50);
        double lasts = (skill?.Stat("base_skill_effect_duration", 4000) ?? 4000) / 1000.0;
        double speed = (skill?.Stat("fire_wake_spear_wall_speed", 1000) ?? 1000) / Poe2AnimationClock.UnitsPerCell;
        double first = cast.HitTimes.Count > 1 ? cast.HitTimes[0] : cast.Start + BlazingLanceContacts[0];
        // His clip turns him until it leaves his hand: it flies where he aims then.
        if (cast.AimFollows) b.Schedule(first, _ => { Fly(cast.AimNow); return []; });
        else Fly(cast.At);
        return [];

        void Fly((int X, int Y) aim)
        {
            double dx = aim.X - cast.From.X, dy = aim.Y - cast.From.Y, length = Math.Sqrt(dx * dx + dy * dy);
            (double X, double Y) way = length == 0 ? (0, 1) : (dx / length, dy / length);
            double scale = b.Monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1;
            var from = cast.ContactAt is { } contact ? Poe2GeometryAttack.ContactCell(cast.From, way, contact, scale) : cast.From;
            (int X, int Y) CellAt(double units) => ((int)Math.Round(from.X + way.X * units / Poe2AnimationClock.UnitsPerCell),
                (int)Math.Round(from.Y + way.Y * units / Poe2AnimationClock.UnitsPerCell));
            double second = cast.HitTimes.Count > 1 ? cast.HitTimes[1] : cast.Start + BlazingLanceContacts[1];
            double spearCells = BlazingLanceSpearUnits / Poe2AnimationClock.UnitsPerCell;
            double far = FireWakePiece.UnitsLong * FireWakePiece.Most / Poe2AnimationClock.UnitsPerCell;
            foreach (double at in new[] { first, second })
                b.Schedule(at, t =>
                {
                    if (b.Life > 0) b.Shoot(BlazingLanceSpear, CellAt(FireWakePiece.UnitsLong * FireWakePiece.Most), spearCells, 2.5, far, cast.Damage, t, cast.Sequence);
                    return [];
                });
            bool struck = false;
            for (int k = 0; k < FireWakePiece.Most; k++)
            {
                double units = FireWakePiece.UnitsAt(k), flight = units / BlazingLanceSpearUnits;
                var middle = CellAt(units);
                // A spear a wall stops leaves nothing behind it.
                if (!b.Session.ShotLineClear(from, middle)) break;
                var piece = new FireWakePiece((middle.X, middle.Y), way);
                string key = $"boss:{b.Index}:{FireWakeGround}:{k}";
                b.Schedule(first + flight, t => b.Life > 0 ? b.Session.AddGround(new GroundSpecPoe2(FireWakeGround, 0, piece.Centre, FireWakePiece.HalfLongCells, lasts,
                    Hostile: true, Dot: [(Poe2DamageType.Fire, FireWakePerSecond(b.Level))], Key: key, Limit: 1)
                    { Seen = false, Covers = p => b.Life > 0 && piece.Covers(p, deep, deep) }, t) : []);
                if (second - first >= lasts) continue;   // burnt out before the second spear comes
                double setOff = second + flight, runs = Math.Max(0, reach - deep) / speed;
                b.Schedule(setOff, t => b.Session.EndGrounds(key, t));
                for (double after = 0; ; after = Math.Min(runs, after + SweepStepSeconds))
                {
                    double side = deep + speed * after;
                    b.Schedule(setOff + after, t =>
                    {
                        if (struck || b.Life <= 0) return [];
                        return b.Session.BossHitPlayer(b.Index, p => struck = piece.Covers(p, side, deep), cast.Damage, t).ToList();
                    });
                    if (after >= runs) break;
                }
            }
        }
    }

    // How often a running wall is looked at: less than its own depth apart, so that it passes nobody by.
    const double SweepStepSeconds = 0.033;
}
