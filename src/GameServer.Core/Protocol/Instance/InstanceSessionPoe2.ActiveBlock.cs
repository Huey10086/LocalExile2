using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blocking with a raised shield or a parry (build 27491293): "you will Block incoming Hits regardless of your regular Chance to Block"
/// (KeywordPopups ActiveBlocking).
/// <para>Which hits: the client's 0x142315bb0. The attacker stands within half of base_block_angle_degrees (210 in the player's
/// Character.ot) and 0.1 radian of the way the player faces, unless can_block_from_all_directions; and not farther than
/// (base_maximum_active_block_distance_for_non_projectiles + maximum_active_block_distance_+) x (1 + active_block_maximum_distance_+%)
/// (0x1427f3240) past both bodies, or past the attacker's own reach where that is longer. No such distance (Raise Shield), or
/// infinite_active_block_distance: any.</para>
/// <para>Raise Shield by its text: hits it blocks do not light stun, the player does not evade, and the chance to evade is instead one
/// to avoid the heavy stun's build-up of a blocked hit; Parry has the last one too.</para>
/// <para><b>Magma Barrier</b>: increased Block chance, and every base_cooldown_modifiable_repeat_interval_ms the shield is imbued; the
/// next block with it raised triggers Magma Spray (igneous_shield_explosion_angle_degrees before the player) and gives an Endurance
/// Charge. <b>Arcane Parry</b>: the same for a parry, which then reaches farther and triggers Arcane Wave; it applies Parried to all it
/// hits, and the main hand's physical attack damage leeches mana for the wave's base_skill_effect_duration.</para>
/// Inferred: a shot is always near enough (it is the shot that arrives, not the shooter), its side is the shooter's; the imbuing starts
/// anew after each use; Magma Spray goes the way the player faces, Arcane Wave round the player. Raise Shield's bash: InstanceSessionPoe2.WarriorShields.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>base_block_angle_degrees of Metadata/Characters/Character.ot.</summary>
    internal const double PlayerBlockAngle = 210;

    private const string MagmaBarrier = "MagmaBarrierPlayer", ArcaneParry = "ArcaneParryPlayer", ArcaneImbuement = "arcane_parry_buff",
        ManaFromMainHand = "mana_leech_from_physical_main_hand_attack_damage_permyriad";

    private double _activeBlockAt = double.NegativeInfinity;

    private bool RaiseShieldHeld => _block is { Effect.Id: "ShieldBlockPlayer" };

    // Whether the player's shield is up: Raise Shield held or in its shortest time, or the action of Shield Charge or Resonating Shield
    // (skill type ActiveBlock) with the client's window open (Actor +0x2a1 bit 0x40, StunPoe2.WindowOf).
    internal bool ShieldUp(double now) => HitDebuffs && !PlayerStunBlocks(now) && (RaisedShield || !Parrying && _bait is null && HeavyStunWindowOpen(now));

    // A blocking channel that is not Parry's.
    private bool RaisedShield => _block is { Effect: { } effect } && effect.Is("ActiveBlock") && !Parrying;

    // The way of the last attack that blocks while it lasts.
    private (int X, int Y) _shieldAim;

    // Whether the player's raised shield or parry blocks this hit of the monster's.
    private bool ActivelyBlocks(int monster, Poe2Monsters.Attack attack, double now)
    {
        if (!HitDebuffs || monster < 0 || !(Parrying || ShieldUp(now)) || PlayerStunBlocks(now)) return false;
        var s = CombatStatsLocked(now);
        if (CannotBlock(s)) return false;
        var (player, from) = (Walk.Cell(now), MonsterCell(monster, now));
        var way = (X: from.X - player.X, Y: from.Y - player.Y);
        var aim = _block?.Aim ?? _shieldAim;
        var effect = _block?.Effect ?? (_heavyStunWindow is { } window ? GemOf(window.SkillId)?.Gem.Effect : null);
        if (!InBubble && S(s, "can_block_from_all_directions") == 0 && way != (0, 0) && aim != (0, 0)
            && Math.Abs(Math.IEEERemainder(Math.Atan2(way.Y, way.X) - Math.Atan2(aim.Y, aim.X), 2 * Math.PI)) > PlayerBlockAngle * Math.PI / 360 + 0.1) return false;
        int most = effect?.Sets?[0].Stats.GetValueOrDefault("base_maximum_active_block_distance_for_non_projectiles") ?? 0;
        if (attack.Projectile is not null || most == 0 || S(s, "infinite_active_block_distance") != 0) return true;
        double far = (most + S(s, "maximum_active_block_distance_+")) * (1 + S(s, "active_block_maximum_distance_+%") / 100.0);
        var (theirs, own) = (MonsterBody(monster), Poe2ClientReach.Player);
        return Distance(player, from) <= theirs.ObjectSize + far + Math.Max(Math.Max(own.ObjectSize, own.SecondarySize), attack.Reach);
    }

    // The hit would have been evaded: with the shield raised or parrying it builds up no heavy stun instead.
    private bool EvadesBuildup(int monster, double now)
    {
        int accuracy = MonsterAccuracy(monster, now);
        return accuracy > 0 && !_playerEvasion.Hits(LandsWithLuck(MonsterHitChance(accuracy, PlayerEvasion(now), CombatStatsLocked(now))), now, CombatRandom);
    }

    // ---- Magma Barrier, Arcane Parry ----

    private readonly Dictionary<string, double> _imbuedAt = [];   // when each is or was fully imbued
    private double _arcaneUntil = double.NegativeInfinity;

    /// <summary>Whether the shield (Magma Barrier) or the parry (Arcane Parry) is fully imbued.</summary>
    public bool Imbued(string effect, double now) { lock (_lock) return IsImbued(effect, now); }

    private bool IsImbued(string effect, double now) => _imbuedAt.TryGetValue(effect, out double at) && now >= at;

    private IEnumerable<byte[]> ImbueTick(double now)
    {
        var sent = BubbleStats(now).Concat(ManaRemnantStats(now)).ToList();
        foreach (string effect in new[] { MagmaBarrier, ArcaneParry })
        {
            if (_playerLife <= 0 || StatsWhileOn(effect) is not { } stats)
            {
                _imbuedAt.Remove(effect);
                sent.AddRange(GiveSpiritStats(effect, now));
                continue;
            }
            _imbuedAt.TryAdd(effect, now + RepeatSeconds(stats));
            sent.AddRange(effect == MagmaBarrier
                ? GiveSpiritStats(effect, now, ("block_chance_+%", 0x9c9u, stats.GetValueOrDefault("skill_igneous_shield_grants_block_chance_+%")))
                : IsImbued(effect, now) ? GiveSpiritStats(effect, now, ("maximum_active_block_distance_+", 0x6d11u, stats.GetValueOrDefault("skill_grants_maximum_active_block_distance_+")))
                : GiveSpiritStats(effect, now));
        }
        if (_arcaneUntil > double.NegativeInfinity && now >= _arcaneUntil)
        {
            _arcaneUntil = double.NegativeInfinity;
            sent.AddRange(GiveSpiritStats(ArcaneImbuement, now));
        }
        return sent;
    }

    // A hit was blocked with the shield raised, or parried.
    private IEnumerable<byte[]> AfterActiveBlock(double now)
    {
        _activeBlockAt = now;
        if (RaisedShield) _shieldBlockedAt = now;      // the bash that may follow (InstanceSessionPoe2.WarriorShields.cs)
        if (!Parrying && !RaiseShieldHeld) return [];
        string effect = RaiseShieldHeld ? MagmaBarrier : ArcaneParry;
        if (!IsImbued(effect, now) || StatsWhileOn(effect) is not { } stats || SocketedSkill(effect) is not uint skill) return [];
        if (SecondEffect(skill, effect == MagmaBarrier ? "MagmaSprayPlayer" : "ArcaneParryExplosionPlayer") is not { } gem || TriggeredUse(skill, gem, now) is not { } use) return [];
        _imbuedAt[effect] = now + RepeatSeconds(stats);
        var (from, aim) = (Walk.Cell(now), _block!.Aim);
        double radius = SetRadius(use, 0);
        var sent = ShowTriggered(skill, gem, (from.X + aim.X, from.Y + aim.Y)).ToList();
        if (effect == ArcaneParry)
        {
            Schedule(now, t => AttackArea(use, 0, from, radius, t));
            double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
            const string Leech = "skill_grants_mana_leech_from_physical_main_hand_attack_damage_permyriad";
            int leech = use.Value(0, Leech) + stats.GetValueOrDefault(Leech);   // the explosion's, and the gem's own from its quality
            _arcaneUntil = now + seconds;
            sent.AddRange(ApplyBuff(PlayerId, ArcaneImbuement, seconds, now, skill, values: [leech]));
            sent.AddRange(GiveSpiritStats(ArcaneImbuement, now, (ManaFromMainHand, 0x6e1au, leech)));
            return sent;
        }
        if (stats.GetValueOrDefault("igneous_shield_gain_endurance_charge_on_block") != 0) sent.AddRange(GainChargesWithStats(ChargeTypePoe2.Endurance, 1, now, null, SkillStatBag(skill)));
        double half = use.Value(0, "igneous_shield_explosion_angle_degrees") / 2.0;
        var (min, max) = use.Damage(0);
        Schedule(now, t => [.. MonstersInCone((from.X, from.Y), (aim.X, aim.Y), radius, half, t).SelectMany(i => HitMonster(i, min, max, 0, from, melee: false, t, use, 0))]);
        return sent;
    }
}
