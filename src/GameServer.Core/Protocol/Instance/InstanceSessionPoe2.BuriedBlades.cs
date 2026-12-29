using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Fissures and buried blades (build 27491293).
/// <para><b>Earthrend's fissure</b> (action 0x14c0, client class EngageBladeWall 0x143894260; buried_blade.geal): from the
/// player at the contact towards the aimed cell, which is moved out to plunging_blade_minimum_target_distance when nearer
/// (0x141fc50f0). It is as long as the skill's area radius in cells and goes on past the aim to that length (0x141fc5a5e:
/// what is left after the way to the aim, from segment_min cells up), a wall ends it. It opens in fissure_duration_ms and hits
/// what comes within fissure_width cells of its line or its head (0x141fc6b82, 0x141fc6d3e), each monster once. A blade is
/// triggered where it ends; from Ready Stance a row of them along it instead (the gem's text), every distance_per_blade world
/// units, the first after minimum_first_blade_distance.</para>
/// <para><b>Buried Blade</b> (the gem's second effect; class TriggeredBladePillar 0x143876318; triggered_blade_pillar.geal):
/// hits round it as it comes up, stands base_skill_effect_duration, at most maximum_number_of_blade_pillars_allowed of them
/// (the oldest goes, 0x141fbb1b0), and goes when the player is alive_distance_limit cells away. A hit that is a source of
/// chaining lightning charges it for base_secondary_skill_effect_duration: every blade_pillar_beam_frequency_ms it then fires
/// blade_pillar_number_of_beams_to_create beams at enemies near.</para>
/// <para>Its branches (surpassing_chance_%_for_fissures_to_branch) leave it as InstanceSessionPoe2.WarriorFissures.cs has them and leave no
/// blade (branched_blade_pillar_fissures_do_not_create_blades).</para>
/// Ours: the fissure runs straight and at an even speed (the client's segments bend a little); a blade of the row comes up as the fissure's head passes; each beam takes another of the
/// nearest enemies; which of the three models a blade has. Not here: coatings, moving a blade that would stand in another.
/// </summary>
public static class BuriedBladesPoe2
{
    public const double FissureSeconds = 0.5, FissureHalfWidth = 5, AliveDistance = 120, SpawnSeconds = 0.05, BeamHitSeconds = 0.033;

    /// <summary>minimum_first_blade_distance and distance_per_blade (world units).</summary>
    public const double FirstBladeUnits = 50, UnitsPerBlade = 115;

    /// <summary>min_ and max_delay_before_first_beam_ms.</summary>
    public const double FirstBeamEarliest = 0.05, FirstBeamLatest = 0.15;

    public const string Fissures = "EarthrendPlayer", Limit = "base_maximum_number_of_blade_pillars_allowed",
        Object = "Metadata/MiscellaneousObjects/BladeWall/PlungingBladeSegment";

    /// <summary>The Buried Blade of a gem's effect (GemEffects AdditionalGrantedEffects), null for one without.</summary>
    public static string? BladeOf(string effect) => effect switch
    {
        "EarthrendPlayer" or "BladePlungePlayer" => "TriggeredBladePillarPlayer",
        "RainOfSteelPlayer" => "TriggeredBladePillarPlayerHighLimit",
        _ => null,
    };

    /// <summary>Where a fissure ends: <paramref name="length"/> cells from <paramref name="from"/> through the aim, at the last
    /// walkable cell before a wall.</summary>
    public static (int X, int Y) FissureEnd((int X, int Y) from, (int X, int Y) aim, double length, Func<int, int, bool>? walkable)
    {
        double far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (far == 0) return from;
        var last = from;
        for (int k = 1; k <= (int)length; k++)
        {
            var cell = (X: (int)Math.Round(from.X + aim.X / far * k), Y: (int)Math.Round(from.Y + aim.Y / far * k));
            if (walkable?.Invoke(cell.X, cell.Y) == false) break;
            last = cell;
        }
        return last;
    }

    /// <summary>Whether the fissure from <paramref name="from"/> with its head at <paramref name="head"/> reaches a body of
    /// <paramref name="size"/> cells at <paramref name="at"/>.</summary>
    public static bool Reaches((int X, int Y) from, (double X, double Y) head, (int X, int Y) at, double size)
    {
        double dx = head.X - from.X, dy = head.Y - from.Y, along = dx * dx + dy * dy;
        double t = along == 0 ? 0 : Math.Clamp(((at.X - from.X) * dx + (at.Y - from.Y) * dy) / along, 0, 1);
        double ox = at.X - (from.X + dx * t), oy = at.Y - (from.Y + dy * t);
        double wide = FissureHalfWidth + size;
        return ox * ox + oy * oy <= wide * wide;
    }
}

public sealed partial class InstanceSessionPoe2
{
    private sealed class Fissure(AttackUse use, (int X, int Y) from, (int X, int Y) end, double start, bool row)
    {
        public readonly bool Row = row;     // blades along it (Ready Stance)
        public int Placed;
        public AttackUse Use => use;
        public (int X, int Y) From => from;
        public (int X, int Y) End => end;
        public double Start { get; set; } = start;
        public HashSet<int> Hit { get; init; } = [];
        public List<(double Share, double Angle)> Branches { get; init; } = [];
        public bool Branch { get; init; }
    }

    internal sealed class Blade(AttackUse use, (int X, int Y) cell, double until)
    {
        public AttackUse Use => use;
        public (int X, int Y) Cell => cell;
        public double Until { get; set; } = until;
        public double ChargedUntil = double.NegativeInfinity, NextBeams;
        public uint Object;
        public string Type = "";
        public (Minion M, SquireSkill K)? By;       // the Squire's (InstanceSessionPoe2.SquireBlades.cs)
    }

    private readonly List<Fissure> _fissures = [];
    internal readonly List<Blade> _blades = [];

    /// <summary>The buried blades, oldest first.</summary>
    public IReadOnlyList<(int X, int Y)> BuriedBlades { get { lock (_lock) return [.. _blades.Select(b => b.Cell)]; } }

    /// <summary>How many of them are charged.</summary>
    public int ChargedBlades(double now) { lock (_lock) return _blades.Count(b => now < b.ChargedUntil); }

    // The swing's contact: the fissure starts at the player.
    private void OpenFissure(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double at)
    {
        foreach (var way in FissureAims(use, aim)) OpenFissure(use, from, way, SkillModifiers.Radius(use.Own(1, "active_skill_base_area_of_effect_radius") ?? 0, use.Modifiers.RadiusMultiplier), at);
    }

    private void OpenFissure(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double length, double at)
    {
        bool row = use.Gem.Effect.Id == BuriedBladesPoe2.Fissures && InStance(observationTime);
        ScheduleAction(at, t => _fissures.Add(new(use, from, BuriedBladesPoe2.FissureEnd(from, aim, length, _walkable), t, row) { Branches = BranchesOf(use) }), cancellable: true);
    }

    /// <summary>How many fissures one use makes, as the client rolls it (0x141c24820, 0x141c248b0): base_number_of_fissures or one,
    /// the supports' own, and one for every whole 100 of the chance (skill_additional_fissure_chance_%, at most 100, and the
    /// surpassing chance), one more when the rest is over a roll of 0 to 99 of the action's sequence.</summary>
    internal static int FissureCount(Func<string, int> own, SkillModifiers m, uint sequence, uint caster)
    {
        int chance = Math.Min(100, own(Poe2PassiveStats.FissureChance) + m.Stat(Poe2PassiveStats.FissureChance)) + m.Stat(Poe2PassiveStats.SurpassingFissures);
        return Math.Max(1, own("base_number_of_fissures")) + own("base_number_of_additional_fissures") + m.Stat("base_number_of_additional_fissures")
            + Poe2ProjectileCount.Rolled(chance, sequence, caster, 0);
    }

    // Where each of them goes: the first to the aim, the others 30 degrees apart to either side in turn (all round, evenly, with
    // fissures_nova), each 1 to 10 cells further than the aim.
    private IEnumerable<(int X, int Y)> FissureAims(AttackUse use, (int X, int Y) aim)
    {
        yield return aim;
        double facing = Math.Atan2(aim.Y, aim.X), far = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        foreach (var (turn, further) in FissureTurns(use))
            yield return ((int)Math.Round(Math.Cos(facing + turn) * (far + further)), (int)Math.Round(Math.Sin(facing + turn) * (far + further)));
    }

    // The further fissures of a use: how far each is turned from the first (radians) and how many cells further it goes.
    private IEnumerable<(double Turn, double Further)> FissureTurns(AttackUse use)
    {
        int count = FissureCount(stat => use.Value(0, stat), use.Modifiers, use.Sequence, PlayerId);
        for (int i = 0; i < count - 1; i++)
        {
            double degrees = use.FlagsOf(0).Contains("fissures_nova") ? 360 / count * (i + 1) : 30 * (i / 2 + 1) * (i % 2 == 0 ? 1 : -1);
            yield return (degrees * Math.PI / 180, new Poe2TinyMt(use.Sequence, 0, PlayerId, (uint)i + 1, 0, 0, 0, 0).Range(1, 10));
        }
    }

    private IEnumerable<byte[]> BladeTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var f in _fissures.ToList())
        {
            double share = Math.Clamp((now - f.Start) / BuriedBladesPoe2.FissureSeconds, 0, 1);
            var head = (f.From.X + (f.End.X - f.From.X) * share, f.From.Y + (f.End.Y - f.From.Y) * share);
            int stun = f.Use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0;
            var (min, max) = f.Use.Damage(0);
            for (int i = 0; i < _monsters.Count; i++)
                if (_monsterLife[i] > 0 && !f.Hit.Contains(i) && BuriedBladesPoe2.Reaches(f.From, head, MonsterCell(i, now), MonsterBody(i).TargetingSize) && f.Hit.Add(i))
                    sent.AddRange(HitMonster(i, min, max, stun, f.From, melee: true, now, f.Use, 0));
            double whole = Distance(f.From, f.End);
            // A branch is as long as its fissure and runs as fast; what one of a use's lines hit, the others do not.
            foreach (var (part, angle) in f.Branches.Where(b => b.Share <= share).ToList())
            {
                f.Branches.Remove((part, angle));
                var (dx, dy) = (f.End.X - f.From.X, f.End.Y - f.From.Y);
                var origin = ((int)Math.Round(f.From.X + dx * part), (int)Math.Round(f.From.Y + dy * part));
                var way = ((int)Math.Round((dx * Math.Cos(angle) - dy * Math.Sin(angle)) * 100), (int)Math.Round((dx * Math.Sin(angle) + dy * Math.Cos(angle)) * 100));
                _fissures.Add(new(f.Use, origin, BuriedBladesPoe2.FissureEnd(origin, way, whole, _walkable), f.Start + part * BuriedBladesPoe2.FissureSeconds, false) { Hit = f.Hit, Branch = true });
            }
            for (double along; f.Row && (along = (BuriedBladesPoe2.FirstBladeUnits + BuriedBladesPoe2.UnitsPerBlade * f.Placed) / UnitsPerCell) <= whole * share; f.Placed++)
                sent.AddRange(TriggerBlade(f.Use.SkillId, f.Use.Gem.Effect.Id, ((int)Math.Round(f.From.X + (f.End.X - f.From.X) * along / whole),
                    (int)Math.Round(f.From.Y + (f.End.Y - f.From.Y) * along / whole)), now));
            if (share < 1) continue;
            _fissures.Remove(f);
            if (f.Row || f.Branch && f.Use.Has(0, "branched_blade_pillar_fissures_do_not_create_blades")) continue;
            sent.AddRange(TriggerBlade(f.Use.SkillId, f.Use.Gem.Effect.Id, f.End, now));
            sent.AddRange(PoolRoundBlade(f.Use, f.End, now));
            sent.AddRange(SandRoundBlade(f.Use, f.End, now));
        }
        var player = _blades.Count > 0 ? Walk.Cell(now) : default;
        foreach (var b in _blades.ToList())
        {
            if (now >= b.Until || Distance(player, b.Cell) > BuriedBladesPoe2.AliveDistance) { sent.AddRange(EndBlade(b)); continue; }
            if (double.IsNegativeInfinity(b.ChargedUntil)) continue;
            if (now >= b.ChargedUntil)
            {
                b.ChargedUntil = double.NegativeInfinity;
                sent.AddRange(ShowCharge(b, false));
            }
            else if (now >= b.NextBeams)
            {
                b.NextBeams += Math.Max(1, b.Use.Value(1, "blade_pillar_beam_frequency_ms")) / 1000.0;
                if (b.By is { } by) SquireBeams(b, by.M, by.K, now);
                else FireBeams(b.Use, 1, b.Cell, now);
            }
        }
        return sent;
    }

    // The blades in the player's presence.
    private int BladesInPresence(double now) => _blades.Count == 0 ? 0 : _blades.Count(b => Distance(b.Cell, Walk.Look(now)) <= PresenceCells());

    // Buried Blade of the skill comes up at the cell.
    private IEnumerable<byte[]> TriggerBlade(uint skillId, string effect, (int X, int Y) cell, double now)
    {
        return BuriedBladesPoe2.BladeOf(effect) is { } id ? RaiseBlade(skillId, id, cell, now) : [];
    }

    // The triggered Buried Blade of an effect's id: a gem's own, or Blade Eruption's.
    private IEnumerable<byte[]> RaiseBlade(uint skillId, string id, (int X, int Y) cell, double now)
    {
        if (SecondEffect(skillId, id) is not { } gem || TriggeredUse(skillId, gem, now, with: BoostedBlade) is not { } triggered || AncestralBlade(triggered, gem, now) is not { } use) return [];
        use = use with { ColdGain = QuenchCold(skillId) };
        return [.. QuenchGround(skillId, use.Modifiers, cell, now), .. RaiseBladeOf(use, skillId, gem, cell, now)];
    }

    private IEnumerable<byte[]> RaiseBladeOf(AttackUse use, uint skillId, Poe2Gems.Gem gem, (int X, int Y) cell, double now)
    {
        var sent = ShowTriggered(skillId, gem, cell).ToList();
        int limit = use.Value(0, BuriedBladesPoe2.Limit) + PassiveStatBag().GetValueOrDefault(BuriedBladesPoe2.Limit) + use.Modifiers.Stat(BuriedBladesPoe2.Limit);
        while (_blades.Count > 0 && _blades.Count >= Math.Max(1, limit)) sent.AddRange(EndBlade(_blades[0]));
        var blade = new Blade(use, cell, now + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier)
        {
            Type = BuriedBladesPoe2.Object + "ABC"[_random.Next(3)],
        };
        if (SkillObjectPoe2.Enabled)
        {
            (blade.Object, var create) = SpawnObject(blade.Type, new SkillObjectPoe2(blade.Type, cell.X, cell.Y).Blob(), now);
            sent.Add(create);
        }
        _blades.Add(blade);
        Schedule(now + BuriedBladesPoe2.SpawnSeconds, t => AttackArea(use, 0, cell, SetRadius(use, 0), t));
        return sent;
    }

    private IEnumerable<byte[]> EndBlade(Blade b)
    {
        _blades.Remove(b);
        return b.Object != 0 ? [RemoveWorldObject(b.Object)] : [];
    }

    /// <summary>Whether a swing at an enemy charges the blades it sweeps over (<c>Game_POE2_SWING_CHARGES=0</c>: only those at the hit's centre).</summary>
    public static bool SwingCharges { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SWING_CHARGES") != "0";

    // An area hit of the player's, or a swing: one that is a source of chaining lightning charges the blades in it.
    private IEnumerable<byte[]> ChargeBlades(AttackUse use, int set, (int X, int Y) centre, double radius, Func<(int X, int Y), bool>? swept, double now)
    {
        if (_blades.Count == 0 || !use.Has(set, LightningFlag) && !(now < _awe.Until && use.Gem.Effect.Is("Attack"))) return [];
        var sent = new List<byte[]>();
        foreach (var b in _blades.Where(b => b.Use != use && (Distance(b.Cell, centre) <= radius + BladeSize || swept?.Invoke(b.Cell) == true))) sent.AddRange(ChargeBlade(b, now));
        return sent;
    }

    // One of them holds the charge from now on; a charged one longer.
    internal List<byte[]> ChargeBlade(Blade b, double now)
    {
        var sent = new List<byte[]>();
        if (now >= b.ChargedUntil)
        {
            b.NextBeams = now + BuriedBladesPoe2.FirstBeamEarliest + _random.NextDouble() * (BuriedBladesPoe2.FirstBeamLatest - BuriedBladesPoe2.FirstBeamEarliest);
            sent.AddRange(ShowCharge(b, true));
        }
        b.ChargedUntil = now + b.Use.Value(0, "base_secondary_skill_effect_duration") / 1000.0 * b.Use.Modifiers.DurationMultiplier;
        return sent;
    }

    private const int BladeSize = 2;   // BladeWallBase.ot object_size

    private IEnumerable<byte[]> ShowCharge(Blade b, bool charged) => b.Object == 0 ? [] :
        [InstanceProgressionPoe2.ComponentUpdate(b.Object, (byte)SkillObjectPoe2.ComponentIndex(b.Type, "StateMachine"),
            new SkillObjectPoe2(b.Type, b.Cell.X, b.Cell.Y) { States = new Dictionary<string, int> { ["Charged"] = charged ? 1 : 0 } }.StateMachineData())];

    // The beams a charged blade at the cell fires, those of a stat set of the use.
    private void FireBeams(AttackUse use, int set, (int X, int Y) cell, double now)
    {
        double radius = SetRadius(use, set);
        var near = Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && InArea(i, cell, radius, now))
            .OrderBy(i => Distance(MonsterCell(i, now), cell)).Take(use.Value(set, "blade_pillar_number_of_beams_to_create")).ToList();
        if (near.Count > 0)
            Schedule(now + BuriedBladesPoe2.BeamHitSeconds, t =>
            {
                var (min, max) = use.Damage(set);
                return near.Where(i => _monsterLife[i] > 0).SelectMany(i => HitMonster(i, min, max, 0, cell, melee: false, t, use, set)).ToList();
            });
    }
}
