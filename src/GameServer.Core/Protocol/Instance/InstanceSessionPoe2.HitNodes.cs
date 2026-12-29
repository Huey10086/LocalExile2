using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Passive nodes on the player's own hits and on hits it takes, which no calculator of the client reads: Lucky damage, Empowered Attacks,
/// the Thorns' leech and pierced armour, avoiding death, and what an ailment or an enemy's coming near sets off.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // The percent chance of a hit's damage of a type to be rolled twice (KeywordPopups Lucky): "chance for Damage with Hits to be Lucky",
    // the one of lightning, and all of it "against Heavy Stunned Enemies". One sum (inferred).
    private int LuckyChance(int i, bool lightning, double now)
    {
        if (!Poe2PassiveStats.Enabled) return 0;
        var s = PassiveStatBag();
        return S(s, "damage_with_hits_is_lucky_vs_heavy_stunned_enemies") != 0 && MonsterHeavyStunned(i, now) ? 100
            : S(s, "chance_for_extra_damage_roll_%") + (lightning ? S(s, "chance_for_extra_damage_roll_with_lightning_damage_%") : 0);
    }

    // The whole hit is one roll for an attack; the lightning's own luck takes its part to the better roll later (LuckyLightning).
    private int LuckyDamage(int i, int minimum, int maximum, double now)
    {
        int damage = _random.Next(minimum, Math.Max(minimum, maximum) + 1);
        return LuckyChance(i, lightning: false, now) is > 0 and var chance && Roll(chance) ? Math.Max(damage, _random.Next(minimum, Math.Max(minimum, maximum) + 1)) : damage;
    }

    private DamagePoe2 LuckyLightning(int i, DamagePoe2 of, int rolled, int minimum, int maximum, double now)
    {
        if (of.Lightning <= 0 || rolled <= 0 || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "chance_for_extra_damage_roll_with_lightning_damage_%") is not (> 0 and var chance) || !Roll(chance)) return of;
        int second = _random.Next(minimum, Math.Max(minimum, maximum) + 1);
        return second > rolled ? of with { Lightning = of.Lightning * second / rolled } : of;
    }

    /// <summary>Tests: a hit's damage of 0 to 1000 as its luck leaves it, an attack's whole or its lightning part.</summary>
    internal double LuckyRoll(int i, bool lightning, double now)
    {
        lock (_lock)
        {
            int rolled = LuckyDamage(i, 1, 1000, now);
            return lightning ? LuckyLightning(i, new DamagePoe2 { Lightning = rolled }, rolled, 1, 1000, now).Lightning : rolled;
        }
    }

    // Whether the hit now being given is an Empowered Attack's.
    private bool EmpoweredHit(uint skillId) => CountsEmpowered(skillId) && Poe2PassiveStats.Enabled;

    // Whether the last attack was Empowered and of this skill: by a warcry, or by what else makes a use Empowered (AttackUse.Empowered).
    private bool CountsEmpowered(uint skillId) => skillId != 0 && (_empoweredUse && _empoweredSkill == skillId || _countsEmpowered == skillId);
    private uint _countsEmpowered;

    // "{0}% chance to Avoid Death from Hits": the hit that would kill leaves one life (inferred: the text says no more).
    private int AvoidDeath(int toLife) =>
        toLife >= _playerLife && _playerLife > 0 && Poe2PassiveStats.Enabled && Roll(S(PassiveStatBag(), "chance_to_avoid_death_%")) ? _playerLife - 1 : toLife;

    // The player's own part of what may stun it: "Cannot be Light Stunned if you haven't been Hit Recently" (the hit itself is not one before
    // it), "... if you've been Stunned Recently".
    private bool NotLightStunned(double now)
    {
        if (!Poe2PassiveStats.Enabled) return false;
        var s = PassiveStatBag();
        return S(s, "cannot_be_light_stunned_if_have_not_been_hit_recently") != 0 && _hitsTaken.Within(RecentlySeconds, now) <= 1
            || S(s, "cannot_be_light_stunned_if_you_have_been_stunned_recently") != 0 && _stunsTaken.Within(RecentlySeconds, now) > 0;
    }

    // Whether the use is boosted; "Skills gain {0} Glory when you use a Boosted Skill".
    private bool Boosts(bool boosted, double now)
    {
        if (boosted && S(PassiveStatBag(), "active_skill_generates_X_glory_per_boosted_skill_use") is > 0 and var glory) AddGloryToAll(glory, now);
        return boosted;
    }

    // ---- its projectiles ----

    // "Projectiles have {0}% chance to Fork if you've dealt a Melee Hit in the past eight seconds" (virtual_projectile_chance_to_fork_%, 0x1427ca940).
    private int ForksAfterMelee(double now) => Poe2PassiveStats.Enabled && now - _meleeHitAt < 8 && Roll(S(PassiveStatBag(), "projectiles_fork_chance_%_if_youve_dealt_melee_hit_recently")) ? 1 : 0;

    // "Projectiles have a {0}% chance to Pierce enemies with Fully Broken Armour": beside the pierces they have.
    private bool PiercesBroken(ProjectileContinuationPoe2 state, int i, double now) => Poe2PassiveStats.Enabled && !state.CannotPierce && MonsterArmourFullyBroken(i, now)
        && Roll(S(PassiveStatBag(), "projectiles_pierce_enemies_with_fully_broken_armour"));

    // ---- ailments the player inflicts ----

    private readonly Dictionary<int, double> _ignitedAt = [], _frozenAt = [];
    private static int Within(Dictionary<int, double> at, double seconds, double now) => at.Values.Count(t => now - t < seconds);

    // "Shocking Hits have a {0}% chance to also Shock enemies in a 1.5 metre radius": with the same shock.
    private void SpreadShock(int i, double shock, double seconds, uint skillId, double now, List<byte[]> sent)
    {
        if (!Poe2PassiveStats.Enabled || !Roll(S(PassiveStatBag(), "shock_enemies_in_150cm_radius_on_shock_chance_%"))) return;
        var at = MonsterCell(i, now);
        for (int k = 0; k < _monsters.Count; k++)
            if (k != i && MonsterAlive(k) && InArea(k, at, AreaCells(15), now)) sent.AddRange(ShockWith(k, shock, seconds, skillId, now));
    }

    internal IEnumerable<byte[]> ShockWith(int i, double shock, double seconds, uint skillId, double now)
    {
        LayShock(i, shock, seconds, now, TwoShocks(null, now), skillId);
        return ShowShock(i, now, skillId);
    }

    // "{0}% chance on Consuming a Shock on an Enemy to reapply it": as it was, for its whole time.
    private IEnumerable<byte[]> ReapplyShock(int i, double shock, double seconds, double now) =>
        shock > 0 && seconds > 0 && MonsterTargetable(i, now) && Poe2PassiveStats.Enabled && Roll(S(PassiveStatBag(), "reapply_enemy_shock_on_consuming_enemy_shock_chance_%")) ? ShockWith(i, shock, seconds, 0, now) : [];

    // "Attack Hits Aggravate any Bleeding on targets which is older than {0} second".
    private void AggravateOld(int i, double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "aggravate_bleeding_older_than_ms_on_hit") is not (> 0 and var ms)) return;
        foreach (var d in _spellDots) if (d.Monster == i && d.Key == "bleeding" && now - d.Began > ms / 1000.0) d.Aggravated = true;
    }

    /// <summary>Whether a Bleeding on the i-th monster is Aggravated.</summary>
    internal bool MonsterBleedingAggravated(int i) { lock (_lock) return _spellDots.Any(d => d.Monster == i && d.Key == "bleeding" && d.Aggravated); }

    // ---- enemies that come near ----

    private HashSet<int> _wereInPresence = [];

    // "Unwithered enemies are Withered for {0} second when they enter your Presence".
    private IEnumerable<byte[]> PresenceEnteredTick(double now)
    {
        if (!Poe2PassiveStats.Enabled || S(PassiveStatBag(), "inflict_withered_for_x_seconds_on_unwithered_enemies_when_they_enter_your_presence") is not (> 0 and var seconds)) yield break;
        HashSet<int> near = [.. EnemiesInPresence(now)];
        foreach (int i in near.Where(i => !_wereInPresence.Contains(i) && MonsterWithered(i, now) == 0))
            foreach (var m in Wither(i, seconds, 0, now)) yield return m;
        _wereInPresence = near;
    }
}
