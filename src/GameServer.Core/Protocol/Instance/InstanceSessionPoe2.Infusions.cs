using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The infusions, in the order of their stats (current_cold_infusion_stacks and on).</summary>
public enum InfusionPoe2 { Cold, Fire, Lightning, Chaos, Verisium }

/// <summary>The rules of infusions as the 1.0 client's calculators have them (build 27491293).</summary>
public static class InfusionsPoe2
{
    /// <summary>GameConstants BaseMaximumInfusionCount, BaseInfusionDurationMs and InfusionRemnantBaseDuration (rows 134,
    /// 135 and 104).</summary>
    public const int BaseMaximum = 3, BaseDurationMs = 20000, RemnantMs = 12000;

    public static readonly IReadOnlyList<InfusionPoe2> All = Enum.GetValues<InfusionPoe2>();

    public static string Word(InfusionPoe2 type) => type.ToString().ToLowerInvariant();
    public static string BuffId(InfusionPoe2 type) => Word(type) + "_infusion";

    /// <summary>The stat key of base_current_{type}_infusion_stacks, which the server sends: the client works out from it
    /// whether a skill consumes one (active_skill_consumes_{type}_infusion, 0x14278d7f0) and plays the infused form.</summary>
    public static uint CurrentStat(InfusionPoe2 type) => type == InfusionPoe2.Verisium ? 0x65cdu : 0x50d9u + (uint)type;

    /// <summary>The most of a type (virtual_maximum_fire_infusion_stacks 0x14278cff0). A Verisium one has the largest of the
    /// elements' (KeywordPopups VerisiumInfusion).</summary>
    public static int Maximum(InfusionPoe2 type, Func<string, int> stat) => type == InfusionPoe2.Verisium
        ? new[] { InfusionPoe2.Cold, InfusionPoe2.Fire, InfusionPoe2.Lightning }.Max(t => Maximum(t, stat))
        : Math.Max(0, BaseMaximum + stat($"maximum_{Word(type)}_infusion_stacks") + stat("additional_maximum_infusion_stacks"));

    /// <summary>How long they last (virtual_fire_infusion_duration_ms 0x14278d120); without end with {type}_infusion_do_not_expire.</summary>
    public static double Seconds(InfusionPoe2 type, Func<string, int> stat) => stat($"{Word(type)}_infusion_do_not_expire") != 0 ? double.PositiveInfinity
        : (int)(BaseDurationMs * (Math.Max(0, 100 + stat($"{Word(type)}_infusion_duration_+%") + stat("infusion_duration_+%")) / 100f) + 0.5f) / 1000.0;
}

/// <summary>
/// Infusions and Remnants (KeywordPopups ElementalInfusion, Remnant, VerisiumInfusion).
/// <para>A remnant lies where a skill leaves it for 12 s and is collected by walking over it. An infusion lasts 20 s; at most
/// 3 of each. A skill takes one of each type it can consume (<c>active_skill_consumes_a_{type}_infusion</c>), a Verisium one
/// where the element's is missing (the client's 0x141ce0070), none with <c>cannot_consume_infusions</c>.</para>
/// <para>Ours: a type's infusions share one time, which a gain starts again (the buff's MergeMode is 4, as the charges');
/// a remnant is collected within the player's body of 4 cells (<see cref="Poe2ClientReach"/>) times
/// remnant_pickup_range_+%, as the server's own distance is not in the client, and where a living monster stands on it from that
/// monster's edge (no body gets nearer: one of a boss that keeps its place could never be had); one that "can be collected from any
/// distance" is taken as soon as it lies there; a skill consumes when it leaves the hand.
/// The client draws remnants as globes of a task on the player, without a time or a distance of its own
/// (InstanceSessionPoe2.RemnantsShown.cs; behind a switch).</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How near the player collects a remnant (cells; the player's body, ours).</summary>
    public const double RemnantPickupCells = 4;

    internal sealed record Remnant((int X, int Y) Cell, double Delay, double Until, bool Anywhere, Func<double, IEnumerable<byte[]>> Collect, int RangePercent = 0, double Again = 0,
        int Id = 0, RemnantLookPoe2 Look = default, uint By = 0, Func<bool>? Wanted = null);   // By: the gem of the Demon Magus whose spell left it

    internal readonly List<Remnant> _remnants = [];
    internal readonly int[] _infusions = new int[5];
    private readonly double[] _infusionEnds = new double[5];
    private double _remnantAt = double.NegativeInfinity;     // the last one collected
    private double _infusionConsumedAt = double.NegativeInfinity;

    /// <summary>The infusions of a type the player holds.</summary>
    public int Infusions(InfusionPoe2 type) { lock (_lock) return _infusions[(int)type]; }

    /// <summary>The remnants that lie about (tests).</summary>
    public IReadOnlyList<(int X, int Y)> Remnants { get { lock (_lock) return [.. _remnants.Select(r => r.Cell)]; } }

    /// <summary>The player consumed an infusion in the past 4 seconds.</summary>
    internal bool InfusionConsumedRecently(double now) => now - _infusionConsumedAt < RecentlySeconds;

    /// <summary>Leaves a remnant of a skill at a cell: <paramref name="collect"/> is what collecting it does, <paramref name="look"/>
    /// what the client draws (without one it draws nothing). The skill's and the player's chances for another are rolled here.
    /// <paramref name="wanted"/>: while it says no the remnant stays where it is.
    /// <paramref name="allies"/>: what it does to those in the Presence with Selfless Remnants, if a minion can have it.</summary>
    internal void LeaveRemnant((int X, int Y) cell, double seconds, uint skillId, double now, Func<double, IEnumerable<byte[]>> collect, bool anywhere = false, int chance = 0,
        Func<double, IEnumerable<byte[]>>? allies = null, RemnantLookPoe2 look = default, Func<bool>? wanted = null)
    {
        if (MagusWith(skillId) is not null)
        {
            LeaveMagusRemnant(cell, seconds, skillId, now, collect, anywhere, chance);
            return;
        }
        var skill = SkillStatBag(skillId);
        // Selfless Remnants: "Remnants from Supported Skills affect Allies in your Presence instead of you when collected".
        if (skill.GetValueOrDefault("remnants_affect_allies_in_presence_instead") != 0) (collect, wanted) = (allies ?? (_ => []), null);
        int Both(string id) => PassiveStatBag().GetValueOrDefault(id) + skill.GetValueOrDefault(id);
        if (skill.GetValueOrDefault("support_lineage_remnants_grant_cdr_buff_on_collection") != 0)
        {
            var gives = collect;
            collect = t => [.. gives(t), .. KhatalsRejuvenation(skillId, t)];
        }
        int count = 1 + Chances(chance + Both("chance_%_to_create_additional_remnant"));
        // "Effects of Remnants generated by Supported Skills occur {0} seconds after being collected".
        double delay = Both("remnant_delay_X_ms") / 1000.0;
        // Storm's Recollection, "Remnants you create reappear once, {0} seconds after being collected".
        double again = PassiveStatBag().GetValueOrDefault("remnants_you_create_reappear_X_ms_after_being_collected") / 1000.0;
        // "{0}% chance when you spawn a Remnant for it to be a Power Charge Remnant instead", each remnant by its own roll.
        int charged = BagStat("created_remnants_have_%_chance_to_be_power_charge_remnants");
        for (int i = 0; i < count; i++)
        {
            bool charge = charged > 0 && Roll(charged);
            _remnants.Add(new(cell, delay, now + seconds, anywhere, charge ? at => GainCharges(ChargeTypePoe2.Power, 1, at) : collect, skill.GetValueOrDefault("remnant_pickup_range_+%"), again,
                ++_lastRemnant, charge ? default : look, Wanted: charge ? null : wanted));   // what the client draws for one of a Power Charge was not looked for
        }
    }

    // What a remnant of the skill gives, with its increased effect: the client scales the mana and life of a globe so (0x14281f910,
    // to the nearest whole), but has nothing of the kind for an infusion.
    private int RemnantGain(int amount, uint skillId) =>
        (int)Math.Floor(amount * Math.Max(0, 100 + PassiveStatBag().GetValueOrDefault("remnant_effect_+%") + SkillStatBag(skillId).GetValueOrDefault("remnant_effect_+%")) / 100.0 + 0.5);

    private IEnumerable<byte[]> TakeRemnant(Remnant r, double now)
    {
        _remnants.Remove(r);
        _collectedRemnants.Add(r.Id);
        if (r.Delay <= 0) return Collected(r, now);
        Schedule(now + r.Delay, t => _playerLife > 0 ? Collected(r, t) : []);
        return [];
    }

    // What a collected remnant gives, twice with the chance for it.
    private IEnumerable<byte[]> Collected(Remnant r, double now)
    {
        _remnantAt = now;
        // Ours: the one that reappears lies as long as an infusion's remnant does.
        if (r.Again > 0) Schedule(now + r.Again, t => { _remnants.Add(r with { Again = 0, Id = ++_lastRemnant, Until = t + InfusionsPoe2.RemnantMs / 1000.0 }); return []; });
        var sent = r.Collect(now).ToList();
        if (Roll(PassiveStatBag().GetValueOrDefault("created_remnants_have_%_chance_to_duplicate_pick_up_results"))) sent.AddRange(r.Collect(now));
        return sent;
    }

    // A chance over 100 % is that many for certain and the rest rolled.
    private int Chances(int percent) => Math.Max(0, percent) / 100 + (Roll(Math.Max(0, percent) % 100) ? 1 : 0);

    /// <summary>Leaves an infusion remnant (InfusionRemnantBaseDuration).</summary>
    internal void LeaveInfusion(InfusionPoe2 type, (int X, int Y) cell, uint skillId, double now)
    {
        // "Create ... instead of ..." is the player's, not his companion's.
        var stats = MagusWith(skillId) is null ? PassiveStatBag() : new();
        if (stats.GetValueOrDefault("create_chaos_infusion_instead_of_fire") != 0 && type == InfusionPoe2.Fire) type = InfusionPoe2.Chaos;
        // KeywordPopups ElementalEquilibrium: lightning instead of fire, cold instead of lightning, fire instead of cold.
        else if (stats.GetValueOrDefault("keystone_elemental_equilibrium") != 0)
            type = type switch { InfusionPoe2.Fire => InfusionPoe2.Lightning, InfusionPoe2.Lightning => InfusionPoe2.Cold, InfusionPoe2.Cold => InfusionPoe2.Fire, _ => type };
        var skill = SkillStatBag(skillId);
        for (int n = 1 + Chances(skill.GetValueOrDefault("chance_%_to_spawn_another_infusion_remnant")); n > 0; n--)
            LeaveRemnant(cell, InfusionsPoe2.RemnantMs / 1000.0, skillId, now, at => PickUpInfusion(type, at),
                anywhere: skill.GetValueOrDefault("infusions_have_infinite_pickup_range") != 0, look: RemnantLookPoe2.Of(type),
                // At the maximum it can be taken later, and the buff's time runs on (web: patch notes 1.0.0c).
                wanted: () => _infusions[(int)type] < InfusionsPoe2.Maximum(type, id => PassiveStatBag().GetValueOrDefault(id)));
    }

    // Refracted Infusion, "{0}% chance when collecting an Elemental Infusion to gain another different Elemental Infusion".
    private IEnumerable<byte[]> PickUpInfusion(InfusionPoe2 type, double now)
    {
        InfusionPoe2[] elements = [InfusionPoe2.Cold, InfusionPoe2.Fire, InfusionPoe2.Lightning];
        var sent = GainInfusion(type, 1, now);
        if (!elements.Contains(type) || !Roll(PassiveStatBag().GetValueOrDefault("chance_%_for_extra_infusion_on_infused_remnant_pickup"))) return sent;
        var others = elements.Where(e => e != type).ToArray();
        return [.. sent, .. GainInfusion(others[_random.Next(others.Length)], 1, now)];
    }

    /// <summary>Gives the player infusions.</summary>
    private readonly double[] _infusionAt = [.. Enumerable.Repeat(double.NegativeInfinity, 5)];   // when the last of each was collected

    internal IEnumerable<byte[]> GainInfusion(InfusionPoe2 type, int amount, double now)
    {
        if (amount <= 0 || _playerLife <= 0) return [];
        int Stat(string id) => PassiveStatBag().GetValueOrDefault(id);
        amount += Chances(Stat("additional_infusion_gain_chance_%"));
        int maximum = InfusionsPoe2.Maximum(type, Stat);
        if (maximum == 0) return [];
        double seconds = BuffSeconds(InfusionsPoe2.BuffId(type), InfusionsPoe2.Seconds(type, Stat));
        _infusionEnds[(int)type] = now + seconds;
        _infusionAt[(int)type] = now;
        return [.. BoostFireSpells(type, now), .. SetInfusions(type, Math.Min(maximum, _infusions[(int)type] + amount)),
            .. ApplyBuff(PlayerId, InfusionsPoe2.BuffId(type), seconds, now, stacks: _infusions[(int)type], real: true)];
    }

    private IEnumerable<byte[]> SetInfusions(InfusionPoe2 type, int count)
    {
        if (_infusions[(int)type] == count) return [];
        _infusions[(int)type] = count;
        ForgetCombatStats();
        return InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(InfusionsPoe2.CurrentStat(type), count)]);
    }

    // The infusions a cast takes, one of each type its skill can consume; the types it was infused with.
    private IReadOnlySet<InfusionPoe2> ConsumeInfusions(SpellCast c, double now, List<byte[]> sent)
    {
        var taken = new HashSet<InfusionPoe2>();
        if (c.Cast.Caster is not null) return taken;           // a companion's spell does not take the player's
        foreach (var type in Consumable(c.Def, c.SkillId))
        {
            var from = _infusions[(int)type] > 0 ? type : InfusionPoe2.Verisium;
            if (_infusions[(int)from] == 0) continue;
            taken.Add(type);
            _infusionConsumedAt = now;
            var stats = PassiveStatBag();
            if (stats.GetValueOrDefault("gain_a_power_charge_when_you_consume_an_elemental_infusion") != 0)
                sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Power, 1, now, null));
            // The two chances are one sum (0x14282c910).
            if (Roll(stats.GetValueOrDefault("chance_to_not_consume_infusion_%")
                + (now - _archonLostAt < 6 ? stats.GetValueOrDefault("chance_to_not_consume_infusion_%_if_lost_archon_in_past_6_seconds") : 0))) continue;
            sent.AddRange(SetInfusions(from, _infusions[(int)from] - 1));
            sent.AddRange(_infusions[(int)from] > 0
                ? ApplyBuff(PlayerId, InfusionsPoe2.BuffId(from), _infusionEnds[(int)from] - now, now, stacks: _infusions[(int)from], real: true)
                : RemoveBuff(PlayerId, InfusionsPoe2.BuffId(from)));
        }
        if (taken.Count > 0) ForgetCombatStats();
        return taken;
    }

    private IEnumerable<InfusionPoe2> Consumable(SpellDef def, uint skillId)
    {
        var skill = SkillStatBag(skillId);
        if (skill.GetValueOrDefault("cannot_consume_infusions") != 0) yield break;
        foreach (var type in InfusionsPoe2.All)
            // Spark has no flag: its infused set names the type.
            if ((def.First.Has($"active_skill_consumes_a_{InfusionsPoe2.Word(type)}_infusion") || Poe2Spells.IsSpark(def.EffectId) && type == InfusionPoe2.Cold)
                && skill.GetValueOrDefault($"cannot_consume_{InfusionsPoe2.Word(type)}_infusions") == 0) yield return type;
    }

    private bool WouldInfuse(SpellDef def, uint skillId, InfusionPoe2 type) =>
        (_infusions[(int)type] > 0 || _infusions[(int)InfusionPoe2.Verisium] > 0) && Consumable(def, skillId).Contains(type);

    // Every frame: remnants collected and gone, infusions run out.
    private IEnumerable<byte[]> InfusionTick(double now)
    {
        var sent = WarpTick(now).ToList();
        sent.AddRange(MonstersBreakIceWall(now));
        if (_remnants.Count > 0)
        {
            int range = 100 + PassiveStatBag().GetValueOrDefault("remnant_pickup_range_+%");
            var player = Walk.Cell(now);
            foreach (var r in _remnants.ToList())
            {
                if (now >= r.Until) { _remnants.Remove(r); continue; }
                if (r.By != 0) { sent.AddRange(MagusCollects(r, now)); continue; }
                if (_playerLife <= 0 || !r.Anywhere && Distance(player, r.Cell) is var off && off > RemnantPickupCells * Math.Max(0, range + r.RangePercent) / 100.0 + BodyOver(r.Cell, off, now)
                    || r.Wanted?.Invoke() == false) continue;
                sent.AddRange(TakeRemnant(r, now));
            }
        }
        sent.AddRange(ShowRemnants());
        foreach (var type in InfusionsPoe2.All)
            if (_infusions[(int)type] > 0 && now >= _infusionEnds[(int)type]) sent.AddRange(SetInfusions(type, 0));
        return sent;
    }

    // How far the largest living monster that stands on the cell reaches from it, with a cell for the two bodies' whole cells. Asked
    // only where a player that far off could touch one.
    private double BodyOver((int X, int Y) cell, double off, double now)
    {
        const int Largest = 20;
        double over = 0;
        if (off <= RemnantPickupCells + Largest)
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && MonsterBody(i).Size is > 0 and var size && size + 1 > over && Distance(MonsterCell(i, now), cell) <= size) over = size + 1;
        return over;
    }

    // Death, and another area: nothing is kept (the buffs' CancelOnDeath).
    private void ClearInfusions()
    {
        _remnants.Clear();
        _bloodRemnants.Clear();
        _warpMarks.Clear();
        Array.Clear(_infusions);
        ForgetCombatStats();
    }

    // ---- Rip ----

    private const string BloodRemnantBuff = "rip_support", BloodRemnantChance = "create_life_remnant_on_melee_kill_bleeding_enemy_%";

    private readonly List<(double Ends, int Percent)> _bloodRemnants = [];
    private int _bloodRemnantsShown;

    // "Supported Skills have {0}% chance to create a Blood Remnant when dealing a killing blow to a Bleeding Enemy", "within a {0}
    // metre radius of the slain Enemy": somewhere in that circle (inferred).
    private void LeaveBloodRemnant(AttackUse use, int i, double now)
    {
        var m = use.Modifiers;
        if (!Roll(m.Stat(BloodRemnantChance))) return;
        double radius = AreaCells(m.Stat("rip_support_life_remnant_creation_radius")), angle = _random.NextDouble() * 2 * Math.PI, off = radius * Math.Sqrt(_random.NextDouble());
        var at = MonsterCell(i, now);
        (int X, int Y) cell = (at.X + (int)Math.Round(off * Math.Cos(angle)), at.Y + (int)Math.Round(off * Math.Sin(angle)));
        if (_walkable is { } open && !open(cell.X, cell.Y)) cell = at;
        int percent = RemnantGain(m.Stat("rip_support_life_regeneration_rate_+%"), use.SkillId);
        double seconds = m.Stat("rip_support_buff_base_duration") / 1000.0 * m.DurationMultiplier;
        LeaveRemnant(cell, m.Stat("base_remnant_duration_ms") / 1000.0 * m.DurationMultiplier, use.SkillId, now, t =>
        {
            // The row's BuffLimit is 10 and its MergeMode 1: each has its own time, the oldest goes past ten.
            if (_bloodRemnants.Count == 10) _bloodRemnants.RemoveAt(0);
            _bloodRemnants.Add((t + seconds, percent));
            _bloodRemnantsShown = -1;
            return BloodRemnantTick(t);
        });
    }

    private IEnumerable<byte[]> BloodRemnantTick(double now)
    {
        if (_playerLife <= 0) _bloodRemnants.Clear();
        else _bloodRemnants.RemoveAll(b => now >= b.Ends);
        if (_bloodRemnants.Count == _bloodRemnantsShown) return [];
        _bloodRemnantsShown = _bloodRemnants.Count;
        if (_bloodRemnants.Count == 0) return [.. RemoveBuff(PlayerId, BloodRemnantBuff), .. GiveSpiritStats(BloodRemnantBuff, now)];
        // "up to a maximum of 100%"
        int given = Math.Min(100, _bloodRemnants.Sum(b => b.Percent));
        return [.. ApplyBuff(PlayerId, BloodRemnantBuff, _bloodRemnants.Max(b => b.Ends) - now, now, stacks: _bloodRemnants.Count, real: true),
            .. GiveSpiritStats(BloodRemnantBuff, now, ("life_regeneration_rate_+%", 0x919u, given))];
    }

    // ---- what the skills do with one ----

    private static SpellPayload? PartOf(SpellCast c, string id) => c.Def.Parts.FirstOrDefault(p => p.Id == id);

    // The cast with what its infusions make of it. A further stat set takes the main one's stats but those in its
    // IgnoredStats (GrantedEffectStatSets), so Comet's 34 stands for the main 28.
    private SpellCast Infuse(SpellCast c, double now)
    {
        if (c.Def.EffectId == "FireballPlayer") return c;      // its explosion consumes (FireballRing)
        if (Hovers(c.Def)) return c;                           // the fusillade does as it leaves (SpellHover)
        if (IsChannel(c.Def) && c.Infused is not null) return c;
        var sent = new List<byte[]>();
        var with = ConsumeInfusions(c, now, sent);
        _stormMessages.AddRange(sent);
        c = c with { Infused = with };
        if (c.Def.EffectId == "ArcPlayer" && with.Contains(InfusionPoe2.Lightning))
            c = c with { More = c.More * (1 + c.Def.First.Stat("arc_damage_+%_final_from_infusion_consumption") / 100.0) };
        return c;
    }

    // Fireball: "The explosion Consumes a Fire Infusion if possible to launch a ring of smaller firebolts." The ring's set
    // adds -60 to the range of 120. Ours: the firebolts do not explode, and do not strike what the ball struck.
    private void FireballRing(SpellCast c, SpellPayload part, (int X, int Y) stop, ProjectileContinuationPoe2 state, double at)
    {
        if (c.Def.Secondary is not { } ring || part == ring || c.Def.EffectId != "FireballPlayer") return;
        int[] struck = [.. state.Struck];
        var volley = new VolleyHitsPoe2();
        Schedule(at, now =>
        {
            var sent = new List<byte[]>();
            if (!ConsumeInfusions(c, now, sent).Contains(InfusionPoe2.Fire)) return sent;
            double range = ring.Stat("projectile_maximum_range_override") * CellsPerRadiusUnit;
            double speed = SpellProjectileSpeed(c);
            FlyTogether(() =>
            {
                for (int k = 0; k < ring.Projectiles; k++)
                {
                    double a = Math.Tau * k / ring.Projectiles;
                    var own = SpellContinuation(c, ring).Join(volley);
                    own.Struck.UnionWith(struck);
                    SpellFlyFrom(c, ring, stop, (Math.Cos(a), Math.Sin(a)), speed, range, now, own);
                }
            });
            return sent;
        });
    }

    // How far a Ball Lightning is t seconds after its start: the client's speed is base x (1 + t x acceleration / 100)
    // (0x141f59ac8-0x141f59aec), -25 for an infused one, which so stands still after 4 s.
    private static double BallAlong(double speed, double slowing, double t) => speed * (t + slowing * t * t / 2);

    // An infused Ball Lightning: ignited ground every ball_lightning_infused_burning_ground_interval_ms along its way and
    // the explosion of its second set where it stops. Ours: it stops at its range when it reaches that before it stands still.
    private void BallLightningInfused(SpellCast c, FlyingBall ball, ProjectileContinuationPoe2 flight, (double X, double Y) origin, (double X, double Y) dir, double speed, double range, double slowing, double now)
    {
        double ends = slowing < 0 ? -1 / slowing : range / speed;
        if (slowing < 0 && BallAlong(speed, slowing, ends) > range) ends = (Math.Sqrt(1 + 2 * slowing * range / speed) - 1) / slowing;
        (double X, double Y) At(double t) => (origin.X + dir.X * BallAlong(speed, slowing, t), origin.Y + dir.Y * BallAlong(speed, slowing, t));
        if (PartOf(c, "BallLightningIgnitedGround") is { } ground && c.Def.First.Stat("ball_lightning_infused_burning_ground_interval_ms") is > 0 and var ms)
        {
            double radius = SpellRadius(ground.Stat("active_skill_base_tertiary_area_of_effect_radius"), c);
            for (double t = ms / 1000.0; t <= ends; t += ms / 1000.0)
            {
                var spec = new GroundSpecPoe2("IgnitedGround", 0, At(t), radius, ground.DurationMs / 1000.0 * GroundLonger(ModifiersOf(c.Cast)), Hostile: false, Dot: [], Key: $"spell:{c.SkillId}", Limit: int.MaxValue)
                    { Stand = IgnitedGroundOf(c, ground), Grows = GroundGrowth(ModifiersOf(c.Cast), 0, 0) };
                Schedule(now + t, at => ball.Destroyed ? [] : AddGround(spec, at));
            }
        }
        if (PartOf(c, "BallLightningInfusedExplosionPlayer") is { } blast)
        {
            var stop = At(ends);
            double radius = SpellRadius(blast.Stat("active_skill_base_secondary_area_of_effect_radius"), c);
            Schedule(now + ends, at => ball.Destroyed ? [] : [.. EndBall(ball, ((int)Math.Round(stop.X), (int)Math.Round(stop.Y))),
                .. WithFlameWall(c, flight, flight.Trail.Count, () => SpellHitArea(c, blast, ((int)Math.Round(stop.X), (int)Math.Round(stop.Y)), radius, at, projectile: true))]);
        }
    }

    // Ignited ground of the player's: "repeatedly inflicts Flammability on enemies as long as they are standing on it,
    // Igniting them when it reaches 50%" (KeywordPopups IgnitedGround), by the fire damage of the ground's own stat set. Ours:
    // how often (each tick of the grounds; no data names it), and the middle of the damage instead of a roll.
    private Func<int, double, IEnumerable<byte[]>> IgnitedGroundOf(SpellCast c, SpellPayload part) => (i, now) =>
    {
        double fire = (OffenceSpellDamage(c.Cast, part, now) ?? part.Hit).Where(h => h.Type == Poe2DamageType.Fire).Sum(h => (h.Minimum + h.Maximum) / 2.0) * c.More;
        return fire <= 0 ? [] : ApplyHitAilments(c.SkillId, s => SpellStat(part, s), f => f == OnIgnitedGround || SpellFlag(part, f), ModifiersOf(c.Cast), i,
            [(Poe2DamageType.Fire, Math.Max(1, (int)Math.Round(fire)))], now, attack: false);
    };

    // Ember Fusillade: "cause the entire Fusillade to create beams that Chain to enemies". Ours: a beam starts at the
    // monster the ember struck and chains from there.
    private void EmberBeam(SpellCast c, int monster, double now)
    {
        if (c.Infused?.Contains(InfusionPoe2.Lightning) != true || PartOf(c, "EmberFusilladeBeamPlayer") is not { } beam) return;
        Schedule(now, at =>
        {
            var from = MonsterCell(monster, at);
            return SpellNearest(from, DefaultChainCells, [monster], at, line: true) is int first ? SpellChain(c, beam, from, first, Math.Max(0, SpellChains(c, beam.Chains) - 1), at) : [];
        });
    }

    // ---- Snap ----

    // The ailment Snap can consume, by the text's order: frozen, shocked, ignited.
    private InfusionPoe2? SnapAilment(int i, double now) => FrozenForSkills(i, now) ? InfusionPoe2.Cold
        : MonsterShockFactor(i, now) > 1 ? InfusionPoe2.Lightning
        : MonsterIgnited(i, now) ? InfusionPoe2.Fire : null;

    private IEnumerable<byte[]> ConsumeAilment(int i, InfusionPoe2 type, double now)
    {
        var a = SpellAilmentOf(i);
        switch (type)
        {
            case InfusionPoe2.Cold:
                return ConsumeFreeze(i, now);
            case InfusionPoe2.Lightning:
                a.ShockUntil = now;
                _consumedUntil[(i, "shocked")] = now + ConsumeImmunitySeconds;
                return HideBuff(MonsterId(i), "shocked", now).Concat(ScavengeShards(now));
            default:
                _spellDots.RemoveAll(d => d.Monster == i && d.Key is "ignite" or ChaosIgnite);
                EndFlammability(i);
                _consumedUntil[(i, "ignited")] = now + ConsumeImmunitySeconds;
                return [.. HideBuff(MonsterId(i), "ignited", now), .. ScavengeShards(now), .. ConquerorsOnConsumedIgnite(i, now)];
        }
    }

    /// <summary>Snap: consumes the ailment of the monster aimed at (or the nearest to the aim that has one), blasts round it
    /// with that element's set and leaves its infusion; each other monster within the blast with the same ailment has a blast of
    /// its own snap_proliferation_base_delay_ms and up to snap_proliferation_delay_range_ms later, "but those blasts cannot
    /// spread further" (snap_maximum_proliferation_depth 2: the first and these). Ours: those keep their ailment.
    /// <para>"Can also be cast on a Frostbolt to create a larger cold blast", as the client does it (0x141dd6ab0): before it looks for an
    /// enemy it takes the Frostbolt in flight nearest the aim, up to SnapBoltReach cells from it and with a clear line; the bolt is used up,
    /// and the cold set's blast comes there with the skill's secondary radius after the spreading's delay (0x141dd74b0), and spreads
    /// once to the frozen in it. Ours: it leaves no infusion, for no enemy's ailment was consumed.</para></summary>
    private IEnumerable<byte[]> SpellSnap(SpellCast c, (int X, int Y) at, double radius, double now)
    {
        if (SnapBolt(at, now) is { } bolt)
        {
            var place = bolt.At(now);
            bolt.End = now;
            bolt.Consumed = true;
            var first0 = c.Def.First;
            double wide = SpellRadius(first0.Stat("active_skill_base_secondary_area_of_effect_radius"), c);
            Schedule(SnapDelay(first0, now), x =>
            {
                SnapSpread(c, first0, InfusionPoe2.Cold, [], place, wide, radius, 2, x);
                return SpellHitArea(c, first0, place, wide, x);
            });
            return [];
        }
        var healthy = Enumerable.Range(0, _monsters.Count).Where(i => SnapAilment(i, now) is null).ToHashSet();
        int? target = c.Target is int t && MonsterAlive(t) && !healthy.Contains(t) ? t : SpellNearest(at, 10, healthy, now);
        if (target is not int first || SnapAilment(first, now) is not { } type) return [];
        var part = PartOf(c, $"Snap{type}Player") ?? c.Def.First;
        var cell = MonsterCell(first, now);
        SnapSpread(c, part, type, [first], cell, radius, radius, 2, now);
        var sent = ConsumeAilment(first, type, now).ToList();
        sent.AddRange(SpellHitArea(c, part, cell, radius, now));
        LeaveInfusion(type, cell, c.SkillId, now);
        return sent;
    }

    private double SnapDelay(SpellPayload p, double now) =>
        now + (p.Stat("snap_proliferation_base_delay_ms") + _random.Next(p.Stat("snap_proliferation_delay_range_ms") + 1)) / 1000.0;

    // The blasts of the others with the ailment within `reach` of a blast, each of `radius`.
    private void SnapSpread(SpellCast c, SpellPayload part, InfusionPoe2 type, HashSet<int> blasted, (int X, int Y) from, double reach, double radius, int depth, double now)
    {
        if (depth > c.Def.First.Stat("snap_maximum_proliferation_depth")) return;
        foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => !blasted.Contains(i) && MonsterAlive(i) && SnapAilment(i, now) == type
            && InArea(i, from, reach, now)).ToList())
        {
            blasted.Add(i);
            Schedule(SnapDelay(c.Def.First, now), x =>
            {
                var here = MonsterCell(i, x);
                SnapSpread(c, part, type, blasted, here, radius, radius, depth + 1, x);
                return SpellHitArea(c, part, here, radius, x);
            });
        }
    }

    /// <summary>How far from the aim Snap takes a Frostbolt, in cells (0x141dd6b35: 576, squared).</summary>
    public const int SnapBoltReach = 24;

    private FlyingBolt? SnapBolt((int X, int Y) aim, double now)
    {
        _frostbolts.RemoveAll(b => now >= b.End);
        var from = Walk.Cell(now);
        return _frostbolts.Where(b => b.Active(now) && Distance(b.At(now), aim) <= SnapBoltReach && LineBlockedAt(from, b.At(now)) is null)
            .OrderBy(b => Distance(b.At(now), aim)).FirstOrDefault();
    }

    // ---- Ball Lightnings in flight ----

    private sealed class FlyingBall(Func<double, (int X, int Y)> at, double end)
    {
        // How long the session's clock stood during its flight.
        public double Shift { get; set; }
        public (int X, int Y) At(double t) => at(t - Shift);
        public double End => end + Shift;
        public bool Destroyed { get; set; }
        public SkillCastPoe2? Cast { get; set; }
        // Which of the cast's balls it is.
        public int Index { get; set; }
    }

    // An event of a cast's detached action, the k-th of those it made.
    private List<byte[]> ActionEvent(SpellCast c, int k, byte[] data) => ActionEvent(c.Cast, k, data);

    private List<byte[]> ActionEvent(SkillCastPoe2 cast, int k, byte[] data) => cast.Effect is not { Action: > 0 and var action } ? []
        : [InstanceSkillsPoe2.DetachedActionEvent(PlayerId, (ushort)action, cast.SkillId, cast.Sequence, (byte)(InstanceSkillsPoe2.FirstDetachedClone + k), data)];

    // The client's ball ends there, an infused one with its explosion (0x14176dba0). That the balls of one cast are its detached
    // actions in the order they fly is inferred.
    private List<byte[]> EndBall(FlyingBall ball, (int X, int Y) cell) =>
        ball.Cast is { } cast ? ActionEvent(cast, ball.Index, InstanceSkillsPoe2.BallEndData(cell.X, cell.Y)) : [];

    private readonly List<FlyingBall> _balls = [];

    /// <summary>Where the player's Ball Lightnings are now (tests).</summary>
    internal IReadOnlyList<(int X, int Y)> BallLightnings(double now) { lock (_lock) return [.. _balls.Where(b => now < b.End && !b.Destroyed).Select(b => b.At(now))]; }

    private FlyingBall? BallAt((int X, int Y) aim, double now)
    {
        _balls.RemoveAll(b => now >= b.End || b.Destroyed);
        return _balls.OrderBy(b => Distance(b.At(now), aim)).FirstOrDefault(b => Distance(b.At(now), aim) <= WarpReach);
    }

    // ---- Lightning Warp ----

    // How far from the aim a target of Lightning Warp is looked for (ours).
    private const double WarpReach = 15;

    private sealed record WarpMark(int Monster, SpellCast Cast, double Radius, double Until);

    private readonly List<WarpMark> _warpMarks = [];

    /// <summary>Lightning Warp: a target in culling range is destroyed and explodes, leaving shocked ground and a lightning
    /// infusion; another carries the debuff for base_skill_effect_duration and does the same when it falls that low. The player is put
    /// where it stood, by the message of the game's own teleports: the client's action (LightningWarpPreemptive, vtable 0x1436addb0) has no
    /// methods of its own, so the move is the server's; that the debuff's warp moves the player too is the buff's text.
    /// <para>"Can also be used on Ball Lightning Projectiles": the ball is destroyed and the explosion comes where it was, with the
    /// infusion and without shocked ground ("If targeting an enemy"). Ours: with no enemy clicked, the nearer to the aim of a ball and
    /// an enemy; an infused ball destroyed so has no explosion of its own.</para></summary>
    private IEnumerable<byte[]> SpellWarpAt(SpellCast c, (int X, int Y) at, double radius, double now)
    {
        int? clicked = c.Target is int t && MonsterAlive(t) ? t : null, monster = clicked ?? SpellNearest(at, WarpReach, [], now);
        if (clicked is null && BallAt(at, now) is { } ball && (monster is not int near || Distance(ball.At(now), at) < Distance(MonsterCell(near, now), at)))
        {
            ball.Destroyed = true;
            return [.. EndBall(ball, ball.At(now)), .. WarpTo(ball.At(now), c, radius, ground: false, now)];
        }
        if (monster is not int m) return [];
        Provoke(m);
        if (InCullRange(m)) return Warp(m, c, radius, now);
        double seconds = c.Def.First.DurationMs / 1000.0;
        _warpMarks.RemoveAll(w => w.Monster == m);
        _warpMarks.Add(new(m, c, radius, now + seconds));
        return ApplyBuff(MonsterId(m), "lightning_warp_target", seconds, now, c.SkillId);
    }

    private IEnumerable<byte[]> Warp(int m, SpellCast c, double radius, double now)
    {
        var cell = MonsterCell(m, now);
        var sent = new List<byte[]>();
        if (MonsterAlive(m)) sent.AddRange(DamageMonster(m, _monsterLife[m], now, mitigated: true, pastShield: true, kill: true));
        sent.AddRange(WarpTo(cell, c, radius, ground: true, now));
        return sent;
    }

    // The explosion where the target was, what it leaves, and the player's coming out there.
    private IEnumerable<byte[]> WarpTo((int X, int Y) cell, SpellCast c, double radius, bool ground, double now)
    {
        var sent = new List<byte[]>();
        sent.AddRange(SpellHitArea(c, c.Def.Main!, cell, radius, now));
        if (ground) SpellLeavesGround(c, Walk.Cell(now), cell, now, landed: true);
        LeaveInfusion(InfusionPoe2.Lightning, cell, c.SkillId, now);
        // Whether a companion's own warp moves it is not known; it does not move the player.
        if (c.Cast.Caster is null && _playerLife > 0 && _playerWalkable?.Invoke(cell.X, cell.Y) != false)
        {
            _approach = null;
            SetDown(cell, now);
            sent.Add(InstanceMovementPoe2.Teleport(PlayerId, cell.X, cell.Y));
        }
        return sent;
    }

    private IEnumerable<byte[]> WarpTick(double now)
    {
        if (_warpMarks.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var w in _warpMarks.ToList())
        {
            if (now >= w.Until || !MonsterAlive(w.Monster)) { _warpMarks.Remove(w); continue; }
            if (!InCullRange(w.Monster)) continue;
            _warpMarks.Remove(w);
            sent.AddRange(Warp(w.Monster, w.Cast, w.Radius, now));
        }
        return sent;
    }
}
