using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ancestral Cry (build 27491293): "Perform a Warcry using Glory gained by Igniting enemies to turn you into an embodiment of Kaom. While
/// embodying Kaom, you Trigger Volcanic Steps while travelling, Melee Strikes and Slams you use are Ancestrally Boosted, and your Melee
/// Strikes Trigger Volcanic Eruption."
/// <list type="bullet">
/// <item>It lasts longer for each Endurance Charge it consumes, all there are (0x141e4e580, 0x1427335f1).</item>
/// <item>warcries_knock_back_enemies: "knocking back enemies in a smaller area", KnockbackUnits round the player where the cry's own radius is 40
/// (0x141d999e4 asks its action's +0x900 = 0x141d9ae00: 25 with the area's factor; the cry's own is +0x8f8 = 0x141d9ad60, the same way).</item>
/// <item>A step's shockwave for every ancestral_cry_triggers_shockwave_every_X_units_travelled; the eruption's projectiles land
/// skill_mortar_minimum_projectile_distance to skill_mortar_maximum_projectile_distance away, once in the skill's cooldown.</item>
/// <item>"Ancestrally Boosted Strikes summon two ancestral spirits that Echo the Strike" and "The Echo deals 50% less damage, but is
/// otherwise identical" (KeywordPopups AncestralBoost, Echo): each hit of the strike lands twice more at half its damage.</item>
/// <item>ancestral_cry_non_skill_physical_to_fire_convert_%: the player's physical damage is fire while it lasts.</item>
/// </list>
/// Inferred: the spirits strike the strike's own target (the skill's ancestral_cry_empowered_attacks_strike_X_additional_enemies has no
/// reader in the client and is taken as the count of the spirits); the eruption lands with the hit.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string AncestralCry = "AncestralCryPlayer", KaomStep = "AncestralCryShockwavePlayer", KaomEruption = "AncestralCryProjectilePlayer";
    private const double KaomEchoShare = 0.5, KnockbackUnits = 25;

    private sealed class KaomForm(uint skill, double until, double nextStep, double stepCells, int spirits, int converts)
    {
        public uint Skill { get; } = skill;
        public double Until = until;
        public double NextStep = nextStep;
        public double StepCells { get; } = stepCells;
        public int Spirits { get; } = spirits;
        public int Converts { get; } = converts;
        public double Ready = double.NegativeInfinity;
    }

    private KaomForm? _kaom;

    private bool EmbodiesKaom(double now) => _kaom is { } k && now < k.Until;

    /// <summary>Until when the player embodies Kaom, 0 when he does not.</summary>
    public double KaomUntil(double now) { lock (_lock) return EmbodiesKaom(now) ? _kaom!.Until : 0; }

    private List<byte[]> EmbodyKaom(uint skillId, Func<string, int> of, SkillModifiers m, ref double lasts, double now)
    {
        const string Longer = "ancestral_cry_duration_+%_final_per_removable_endurance_charge";
        List<byte[]> sent = [.. ConsumeCharges(ChargeTypePoe2.Endurance, MayTake(skillId, int.MaxValue), now, out int charges, m.Stat(KeepsCharges))];
        lasts *= m.DurationMultiplier * (1 + charges * (of(Longer) + m.Stat(Longer)) / 100.0);
        double step = AreaCells(of("ancestral_cry_triggers_shockwave_every_X_units_travelled"));
        _kaom = new(skillId, now + lasts, MovedBy(now) + step, step, of("ancestral_cry_empowered_attacks_strike_X_additional_enemies"), of("ancestral_cry_non_skill_physical_to_fire_convert_%"));
        ForgetCombatStats();
        return sent;
    }

    // It hits nobody, but only a hit's message tells the client of a push (0x1cd); it has no damage in it.
    private List<byte[]> CryPushes(SkillModifiers m, double now)
    {
        var (sent, from) = (new List<byte[]>(), Walk.Cell(now));
        if (S(CombatStatsLocked(now), "cannot_knockback") != 0) return sent;
        double radius = AreaCells(KnockbackUnits, m.RadiusMultiplier);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || !InArea(i, from, radius, now) || KnockbackOf(_ => 0, true, m, i, from) is not short push) continue;
            var to = MonsterCell(i, now);
            byte angle = InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y);
            sent.Add(InstanceSkillsPoe2.ActionHit(PlayerId, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, angle, sequence: null, knockback: push));
            PushMonster(i, angle, push, now);
        }
        return sent;
    }

    private void KaomConverts(Dictionary<string, int> t, double now)
    {
        if (!EmbodiesKaom(now)) return;
        const string id = "non_skill_base_physical_damage_%_to_convert_to_fire";
        t[id] = t.GetValueOrDefault(id) + _kaom!.Converts;
    }

    private List<byte[]> KaomTick(double now)
    {
        var sent = new List<byte[]>();
        if (_kaom is not { } k) return sent;
        if (now >= k.Until || _playerLife <= 0)
        {
            _kaom = null;
            ForgetCombatStats();
            return sent;
        }
        double moved = MovedBy(now);
        if (k.StepCells <= 0 || moved < k.NextStep || _gemTable.Triggered(KaomStep) is not { } step || TriggeredUse(k.Skill, step, now) is not { } use) return sent;
        for (; moved >= k.NextStep; k.NextStep += k.StepCells) sent.AddRange(AttackArea(use, 0, Walk.Cell(now), SetRadius(use, 0), now));
        return sent;
    }

    private IEnumerable<byte[]> KaomErupts(AttackUse use, int i, double now)
    {
        if (!EmbodiesKaom(now) || now < _kaom!.Ready || !use.Gem.Effect.Is("Melee") || !use.Gem.Effect.Is("Strike")
            || _gemTable.Triggered(KaomEruption) is not { } gem || TriggeredUse(_kaom.Skill, gem, now) is not { } erupts) return [];
        _kaom.Ready = now + (erupts.Combat?.CooldownMs ?? 0) / 1000.0;
        double least = erupts.Value(0, "skill_mortar_minimum_projectile_distance"), most = erupts.Value(0, "skill_mortar_maximum_projectile_distance");
        var (at, sent) = (MonsterCell(i, now), new List<byte[]>());
        for (int k = 0; k < erupts.Value(0, "base_number_of_projectiles") + erupts.Modifiers.Stat("number_of_additional_projectiles"); k++)
        {
            double turn = _random.NextDouble() * Math.Tau, far = AreaCells(least + _random.NextDouble() * (most - least));
            sent.AddRange(AttackArea(erupts, 0, (at.X + (int)Math.Round(far * Math.Cos(turn)), at.Y + (int)Math.Round(far * Math.Sin(turn))), SetRadius(erupts, 0), now));
        }
        return sent;
    }

    // The strike's hits, those from the first'th on, once more by each spirit.
    private void EchoStrike(AttackUse use, int first)
    {
        if (!use.Gem.Effect.Is("Melee") || use.Gem.Effect.Is(NoSpirits)) return;
        foreach (var hit in _skillHits.Skip(first).ToList())
            for (int n = 0; n < _kaom!.Spirits; n++)
                _skillHits.Add(hit with { Minimum = (int)(hit.Minimum * KaomEchoShare), Maximum = (int)(hit.Maximum * KaomEchoShare), Carry = null, Use = Weaker(hit.Use ?? use, KaomEchoShare) with { More = use.More * KaomEchoShare } });
    }
}
