using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The fall of a player hit while sprinting (PORTING-POE2.md, "Hit while sprinting"; build 1.0.1). The game's own text
/// (KeywordPopups "Sprint"): "If you are Hit while Sprinting you will be Heavily Stunned, causing you to fall over."
/// <list type="bullet">
/// <item><b>Which hits.</b> Every hit, whatever its damage (the buff sprint_heavy_stunnable grants all_hits_stun_you), one
/// the energy shield takes whole too. Not damage over time, which is no hit, nor an evaded or blocked hit.</item>
/// <item><b>When.</b> Not in the sprint's first moments (minimum_sprint_period grants must_sprint, which takes
/// all_hits_stun_you back; Character.ot dodge_roll_sprint_minimum_time_ms = 100), and still shortly after its end
/// (sprint_end_stun_linger_duration_ms = 200). That these two buffs last just as long is read from the stats' names.</item>
/// <item><b>What the client plays.</b> The player's heavy stun (<see cref="CarryPlayerStun"/>): the monster's 0x1cd with a
/// full heavy stun byte. The client drops it on a player unless all_hits_stun_you is 1 (0x142228ad0), then plays
/// HeavyStunForward, whose clip is the fall itself (Character.act: knockdown_running_*_01 of base_sprint.atl), for the
/// player's base_heavy_stun_duration_ms, 3 s. No action starts until then, the dodge roll neither.</item>
/// <item><b>At once.</b> A melee hit goes out before its swing's contact and waits for it on the client. One that comes after
/// the contact waits for the clip's end, when the player may be immune again, and the client walked on through 13 of the 14
/// falls recorded live on 2026-12-26. So this one is played when it arrives (<see cref="InstanceSkillsPoe2.PlayedNow"/>).</item>
/// </list>
/// It needs no switch: Game_POE2_STUN turns on the stuns by a hit's size, whose heavy one falls the same way (FallDown). When a
/// hit fells the player is <see cref="SprintStunnable"/> (InstanceSessionPoe2.Sprint.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // What keeps a sprinting player on its feet beside SprintStunnable. `hitBefore`: the last hit before this one ("if you've been
    // Hit Recently").
    private bool KeepsFeetWhenHit(Dictionary<string, int> stats, double hitBefore, double now) =>
        PlayerHeavyStunnableOverride == false || PlayerAilmentImmune(PlayerAilmentPoe2.Stun, now)
        || S(stats, "cannot_be_heavy_stunned") != 0 || S(stats, SprintStunImmuneStat) != 0
        || S(stats, "cannot_be_heavy_stunned_while_sprinting_if_hit_recently") != 0 && now - hitBefore < RecentlySeconds;

    // A monster's hit that landed on the player at `now` (DamageCarryingStun): the fall, put on the hit's 0x1cd as a heavy
    // stun, with what else the client is told. Empty when the player stays up, or lies there already by the hit's own size.
    private List<byte[]> SprintFall(double hitBefore, double now)
    {
        if (_playerLife <= 0 || _playerHitStun == StunPoe2.Outcome.Heavy || !SprintStunnable(now)) return [];
        var stats = CombatStatsLocked(now);
        if (KeepsFeetWhenHit(stats, hitBefore, now)) return [];
        // A full bar whatever the damage (none while the player already lies there).
        double threshold = Math.Max(1, PlayerStunThreshold(now) * HeavyThresholdInAction(now));
        double share = S(stats, Poe2PassiveStats.UnwaveringStance) != 0 ? UnwaveringSprintBuildup : 1;
        if (_playerPoise.Hit(threshold, threshold, MonsterRarity.Normal, 0, StunRandom.NextDouble, now, canLightStun: false,
            heavySeconds: StunPoe2.PlayerHeavyStunSeconds / StunRecovery(now), fills: share) != StunPoe2.Outcome.Heavy) return [];
        // The hit may have stunned lightly by its size already: one hit is one stun taken.
        bool counted = _playerHitStun != StunPoe2.Outcome.None;
        (_playerHitStun, _allHitsStunShown) = (StunPoe2.Outcome.Heavy, true);   // CarryPlayerStun tells the client
        // A sprinting player falls ahead, also shortly after the sprint.
        return [.. FallDown(FallOf(-1, now) is { } fall ? (fall.Facing, true) : null, counted, now)];
    }

    // A resurrected player is not stunned any more; its stats go off in the next frame.
    private void LiftPlayerStun(double now)
    {
        if (!_playerPoise.Stunned(now)) return;
        _playerPoise.StunnedUntil = now;
        Walk.PauseUntil(now);
        if (_heavyStunShown.ContainsKey(PlayerId)) _heavyStunShown[PlayerId] = now;
    }
}
