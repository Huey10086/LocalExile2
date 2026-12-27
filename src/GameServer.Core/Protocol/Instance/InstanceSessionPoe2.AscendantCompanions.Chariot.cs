using GameServer.Core.World;
using Cell = (int X, int Y);
using Element = GameServer.Core.World.Poe2SkillKinds.Element;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // 1.0.1 Glorious Entrance (7040) does not require the Squire node.
    // A local single fixed charge substitutes for continuous steering. Use only
    // the existing walk trace, action and relocation packets. No mount object.
    private const string Chariot = "MountedChargePlayer";
    private int _chariotCentiGlory, _chariotSpeed;
    private double _gloryAt, _bannerUntil;
    private Cell _banner;
    private int ChariotSpeed => AscendancySkillsOn ? _chariotSpeed : 0;
    internal int ChariotGlory => _chariotCentiGlory / 100;
    internal int ChariotMovement => ChariotSpeed;

    private void GainChariotGlory(AscendantGrant grant, int hundredths) =>
        _chariotCentiGlory = Math.Clamp(_chariotCentiGlory + hundredths, 0, grant.Stat("active_skill_requires_X_glory") * 100);

    private void ChariotAttack(int monster)
    {
        if (Grant(Chariot) is not { } g) return;
        int gain = g.Stat("active_skill_generates_mp_%_glory_per_attack_hit");
        if ((_monsters[monster].Rolled?.Rarity ?? _monsters[monster].Object.Rarity) == MonsterRarity.Unique)
            gain = gain * (100 + g.Stat("glory_generated_from_unique_monsters_+%_final")) / 100;
        GainChariotGlory(g, gain);
    }

    private IEnumerable<byte[]> ChariotTick(double now)
    {
        if (Grant(Chariot) is not { } grant) yield break;
        if (_gloryAt == 0) _gloryAt = now + 2;
        if (now >= _gloryAt)
        {
            int periods = Math.Min(100, 1 + (int)((now - _gloryAt) / 2));
            _gloryAt = now + 2 - ((now - _gloryAt) % 2);
            int perPeriod = _passives.Keys.Where(id => !_passiveSets.ContainsKey(id) && _passiveTree.Find(id)?.Ascendancy == 20)
                .Sum(id => NodeStat(_passiveNodes.Find(id), "skill_glory_gain_per_2_seconds"));
            bool ready = ChariotGlory >= grant.Stat("active_skill_requires_X_glory");
            GainChariotGlory(grant, 100 * periods * perPeriod);
            if (!ready && ChariotGlory >= grant.Stat("active_skill_requires_X_glory"))
                yield return InstanceShopPoe2.ChatLine("Liberator's Chariot ready.");
        }
        if (_bannerUntil <= 0 && _chariotSpeed == 0) yield break;
        var aura = grant.Gem.Effect.Sets?.FirstOrDefault(s => s.Id == "MountedChargeBannerAuraPlayer")?.Stats;
        int bonus = now < _bannerUntil && aura is not null &&
            Distance(Walk.Cell(now), _banner) <= aura.GetValueOrDefault("active_skill_base_area_of_effect_radius")
            ? aura.GetValueOrDefault("mounted_charge_banner_base_movement_velocity_+%") : 0;
        if (now >= _bannerUntil) _bannerUntil = 0;
        foreach (var msg in BannerMovement(bonus, now)) yield return msg;
    }

    private IEnumerable<byte[]> BannerMovement(int bonus, double now)
    {
        if (bonus == _chariotSpeed) yield break;
        _chariotSpeed = bonus;
        RefreshWalkSpeed(now);
        foreach (var msg in InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, SprintStats(_sprinting))) yield return msg;
    }

    private void ResetChariot()
    {
        _chariotCentiGlory = 0;
        _gloryAt = _bannerUntil = 0;
    }

    private static int ChannelCost(AscendantGrant grant, double seconds) =>
        Math.Max(1, (int)Math.Ceiling(grant.Combat.ManaPerMinute * seconds / 60));

    private bool CanCharge(AscendantGrant grant) =>
        ChariotGlory >= grant.Stat("active_skill_requires_X_glory") &&
        _playerMana >= ChannelCost(grant, grant.Stat("base_minimum_channel_time_ms") / 1000d) &&
        (WornType(Poe2Equipment.MainRow(_weaponSet))?.Weapon is not null ||
            _player.Skills?.Any(s => s.Id == Poe2StartingSkills.PunchId && AttackPoe2.Of(s) is not null) == true);

    private IEnumerable<byte[]> StartChariot(AscendantGrant grant, SkillCastPoe2 cast, double now)
    {
        double windup = grant.Stat("base_minimum_channel_time_ms") / 1000d;
        if (!CanCharge(grant) || !SpendMana(grant.Id, ChannelCost(grant, windup), out var cost)) yield break;
        if (Grant("HonourboundBladeEmpowermentPlayer") is { } blade)
            Valour(blade, ChariotGlory / 10 * GrantValue(blade, "gain_X_valour_per_10_glory_consumed"));
        _chariotCentiGlory = 0;
        _companionReady[grant.Id] = now + windup;
        int epoch = _ascendantEpoch;
        Schedule(now + windup, t => epoch == _ascendantEpoch && Owns(grant) &&
            _playerLife > 0 && LeavingTo is null ? RideChariot(grant, cast.Direction, t) : []);
        foreach (var msg in cost) yield return msg;
    }

    private IEnumerable<byte[]> RideChariot(AscendantGrant grant, (double X, double Y) direction, double now)
    {
        var from = Walk.Cell(now);
        int distance = grant.Stat("shield_charge_extra_distance");
        Cell end = RollReach(from, direction, distance);
        int radius = grant.Stat("active_skill_base_area_of_effect_radius");
        int hit = CompanionWeaponDamage();
        int Roll(int set) => (int)Math.Round(hit * (1 + (grant.Combat.Sets?.FirstOrDefault(s => s.Set == set)?.Multiplier ?? 0) / 10000d));
        foreach (var msg in EndActionsForTeleport(now)) yield return msg;
        Walk.Place(end.X, end.Y, now);
        yield return InstanceMovementPoe2.Teleport(PlayerId, end.X, end.Y);
        _banner = end;
        _bannerUntil = now + grant.Stat("base_skill_effect_duration") / 1000d;
        foreach (var msg in ChariotTick(now)) yield return msg;
        double dx = end.X - from.X, dy = end.Y - from.Y;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAliveInWorld(i) || BossUntargetable(i, now)) continue;
            Cell pos = MonsterCell(i, now);
            double t = Math.Clamp(((pos.X - from.X) * dx + (pos.Y - from.Y) * dy) / Math.Max(1, dx * dx + dy * dy), 0, 1);
            Cell at = Along(from, end, t);
            if (hit <= 0 || Distance(pos, at) > radius || !ShotLineClear(at, pos)) continue;
            foreach (var msg in HitWith(Element.Physical, null, () => DamageMonster(i, Roll(0), now,
                stun: grant.Stat("active_skill_hit_damage_stun_multiplier_+%_final")))) yield return msg;
        }
        if (Length(from, end) < distance - 1)
            foreach (var msg in CompanionWeaponBlast(end, radius, Roll(1), Element.Physical, now)) yield return msg;
    }
}
