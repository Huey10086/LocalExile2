using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blade Plunge (build 27491293, action 0x9c4f, client class PlungingBlade; plunging_blade.geal). A channel: at the clip's "plunge" the sword hits
/// the secondary radius round the player and base_number_of_fissures fissures open, each in its own share of the full turn
/// (fissures_nova, 0x141efbce0), the first where the player aims; one with a standing blade within fissure_seeking_range in
/// its share goes for the nearest. Each triggers Buried Blade at its end. When the channel ends every blade within the area radius and
/// its own size of the player (0x141efb750) explodes, within maximum_explode_delay; after one more attack time of channelling with more
/// damage in a larger area. A charged blade fires beams as it goes. It is let go by itself after base_maximum_channel_time.
/// Ours: the fissures are as long as the area radius in cells, as Earthrend's, also past a blade sought; the explosions'
/// delays. From Blood Stance it leaves Blood Ground
/// round its blades (InstanceSessionPoe2.BloodGround.cs) and its explosions make bleed; from Sand Stance a Sand Disk stands round each "for as long as
/// you hold the Skill" (ActiveSkills.json), and a charged blade's explosion has its share of lightning.
/// Inferred: the disk's set lasts 150 ms and hits every 150 ms, so a new one follows each until the key is let go, all with one wait for an enemy.
/// </summary>
public static class BladePlungePoe2
{
    public const string Effect = "BladePlungePlayer";
    public const double SeekRange = 60, MostExplodeSeconds = 0.2;
    public const int Explosion = 1, Beams = 2, BloodPool = 3, SandDisk = 4;

    /// <summary>When the sword goes into the ground, as a share of the first attack time: the event "plunge" of the first clip (619 of 750 ms, 481 of 583,
    /// 343 of 416, 275 of 333), which has no contact; the class strikes at its own event (0x141efae80 to 0x141ef9f80).</summary>
    public const double PlungeShare = 619 / 750.0;

    /// <summary>Where the fissures head: relative to the player.</summary>
    public static IReadOnlyList<(int X, int Y)> Ways((int X, int Y) aim, int count, IEnumerable<(int X, int Y)> blades)
    {
        double first = aim == (0, 0) ? 0 : Math.Atan2(aim.Y, aim.X), share = 2 * Math.PI / Math.Max(1, count);
        var near = blades.Where(b => b != (0, 0) && Math.Sqrt((double)b.X * b.X + (double)b.Y * b.Y) <= SeekRange).ToList();
        var ways = new List<(int X, int Y)>();
        for (int k = 0; k < count; k++)
        {
            double middle = first + share * k;
            var sought = near.Where(b => Math.Abs(Math.IEEERemainder(Math.Atan2(b.Y, b.X) - middle, 2 * Math.PI)) <= share / 2)
                .OrderBy(b => (long)b.X * b.X + (long)b.Y * b.Y).Take(1).ToList();
            ways.Add(sought.Count > 0 ? sought[0] : ((int)Math.Round(1000 * Math.Cos(middle)), (int)Math.Round(1000 * Math.Sin(middle))));
        }
        return ways;
    }
}

public sealed partial class InstanceSessionPoe2
{
    // The channel, from its first use to its end.
    private SkillCastPoe2? _plunge;
    private bool _plungeSandy;            // it was used from Sand Stance
    private Dictionary<int, double> _plungeDisks = [];

    /// <summary>What Blade Plunge's stances and a charge do to its blades: the Sand Disks, the bleeding, the lightning (Game_POE2_PLUNGE_COATINGS).</summary>
    public static bool PlungeCoatings { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PLUNGE_COATINGS") != "0";

    // The plunge's fissure ended in a blade: the disk round it, and the next when that is over.
    private IEnumerable<byte[]> SandRoundBlade(AttackUse use, (int X, int Y) cell, double now)
    {
        if (!PlungeCoatings || !_plungeSandy || _plunge is not { } plunge || use.Gem.Effect.Id != BladePlungePoe2.Effect) return [];
        double seconds = use.Value(BladePlungePoe2.SandDisk, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        if (seconds <= 0) return [];
        var again = _plungeDisks;
        return Raise(now);

        IEnumerable<byte[]> Raise(double t)
        {
            if (!ReferenceEquals(_plunge, plunge) || !_blades.Any(b => b.Cell == cell)) return [];
            Schedule(t + seconds, Raise);
            return MakeDisks(use, BladePlungePoe2.SandDisk, cell, 0, t, again);
        }
    }

    private static void RegisterBladePlunge(SkillRegistryPoe2 registry) =>
        registry.Add(BladePlungePoe2.Effect, new SkillBehaviourPoe2((s, cast) => s.Plunge(cast)) { Echo = false, Release = (s, cast) => s.EndPlunge(cast) });

    private IEnumerable<byte[]> Plunge(SkillCastPoe2 cast)
    {
        if (cast.Repeat)
        {
            int most = cast.Effect?.Sets is [var main, ..] ? main.Stats.GetValueOrDefault("base_maximum_channel_time_ms") : 0;
            if (_plunge is not { } on || most <= 0 || cast.Start < on.Start + most / 1000.0) return [];
            _held = null;
            return ReleaseRegistered(cast.Start);
        }
        if (cast.Gem is not { } gem || TriggeredUse(cast.SkillId, gem, cast.Now) is not { } use) return [];
        _plunge = cast;
        var aim = cast.AimCell;
        double contact = cast.Seconds * BladePlungePoe2.PlungeShare;
        Schedule(cast.Start + contact, t =>
        {
            var from = Walk.Cell(t);
            double radius = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
            foreach (var way in BladePlungePoe2.Ways((cast.Aim.X, cast.Aim.Y), Math.Max(1, use.Value(0, "base_number_of_fissures")) + use.Modifiers.Stat(FurtherFissures), _blades.Select(b => (b.Cell.X - from.X, b.Cell.Y - from.Y))))
                OpenFissure(use, from, way, SkillModifiers.Radius(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier), t);
            return [.. AttackArea(use, 0, from, radius, t)];
        }, cancellable: true);
        NoteClientAction(cast.SkillId, _attackFreeAt);
        var action = StartPlayerAction(cast.From.X, cast.From.Y, aim.X, aim.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target);
        _plungeBloody = _usedBlood && (!PlungeCoatings || BloodNotSand());
        _plungeSandy = _usedSand && SandNotBlood();
        _plungeDisks = [];
        return [action];
    }

    // Let go: the channel ends, at the earliest when its first attack time is over.
    private IEnumerable<byte[]> EndPlunge(SkillCastPoe2 cast)
    {
        if (_plunge is not { } first || first.SkillId != cast.SkillId) return [];
        _plunge = null;
        double end = first.Start + first.Seconds;
        if (cast.Now >= end) return FinishPlunge(first, cast.Now);
        Schedule(end, t => _plunge is null && _clientActionSkill == first.SkillId ? FinishPlunge(first, t) : [], cancellable: true);
        return [];
    }

    private List<byte[]> FinishPlunge(SkillCastPoe2 first, double now)
    {
        List<byte[]> sent = [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence), .. EndBloodGround(PlungePools, now)];
        if (first.Gem is not { } gem || TriggeredUse(first.SkillId, gem, now) is not { } use) return sent;
        bool full = now >= first.Start + 2 * first.Seconds - 1e-6;
        double more = full ? 1 + use.Value(BladePlungePoe2.Explosion, "plunging_blade_damage_+%_final_at_max_charge") / 100.0 : 1;
        var blast = more == 1 ? use : Weaker(use, more) with { More = use.More * more };
        if (PlungeCoatings && _plungeBloody && use.Has(BladePlungePoe2.Explosion, "plunging_blade_explosion_inflict_bleeding_on_hit_when_coated_in_blood")) blast = blast with { Bleeds = true };
        // A charged blade's: "Convert {0}% of Physical damage to Lightning damage".
        var charged = blast;
        if (PlungeCoatings && use.Value(BladePlungePoe2.Explosion, "plunging_blade_physical_damage_%_to_convert_to_lightning_when_blade_is_charged") is > 0 and var share
            && TriggeredUse(first.SkillId, gem, now, added: new Dictionary<string, int> { ["active_skill_base_physical_damage_%_to_convert_to_lightning"] = share }) is { } lit)
            charged = (more == 1 ? lit : Weaker(lit, more) with { More = lit.More * more }) with { Bleeds = blast.Bleeds };
        double radius = SetRadius(use, BladePlungePoe2.Explosion, full ? use.Value(BladePlungePoe2.Explosion, "plunging_blade_explosion_base_radius_+_at_max_charge") : 0);
        double reach = SkillModifiers.Radius(use.Value(0, "active_skill_base_area_of_effect_radius"), use.Modifiers.RadiusMultiplier) + BladeSize;
        var player = Walk.Cell(now);
        foreach (var blade in _blades.Where(b => Distance(player, b.Cell) <= reach).ToList())
            Schedule(now + _random.NextDouble() * BladePlungePoe2.MostExplodeSeconds, t =>
            {
                if (!_blades.Contains(blade)) return [];
                List<byte[]> blown = [.. EndBlade(blade), .. AttackArea(t < blade.ChargedUntil ? charged : blast, BladePlungePoe2.Explosion, blade.Cell, radius, t)];
                if (t < blade.ChargedUntil) FireBeams(use, BladePlungePoe2.Beams, blade.Cell, t);
                return blown;
            });
        return sent;
    }
}
