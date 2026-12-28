using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The warnings the client draws only because an invisible monster of the server's is there (build 27491293). No message of their own:
/// the monster's creation (S→C 0x2f7) with its owner and its shared state <c>epk</c>, whose .ot puts an effect pack on the owner.
/// <list type="bullet">
/// <item>Healing Nova (MonsterMods/HealingNova): MonsterModHealingNovaTelegraph while it charges up; its removal takes the pack off.</item>
/// <item>Burning, chilled and shocked ground on death (MonsterMods/GroundOnDeath/*DaemonParent): the build-up on the corpse. The ground
/// comes at its end, with the daemon's own nova (S→C 0x1f9: GSMonsterModBurningGroundNova and its two like), which strikes once in a circle of
/// 18 cells. How long the build-up lasts is inferred: the one second of the daemon's action, as the nova's charge-up. That the daemon
/// deals the hit is the data's; that it goes a second after its nova is ours.</item>
/// </list>
/// A boss's laser spots and other daemons are in InstanceSessionPoe2.DaemonPaths.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a rare monster's nova and grounds are announced (on unless <c>Game_POE2_MONSTER_WARNINGS=0</c>). Off, a ground lies at once where the monster died.</summary>
    public bool MonsterWarnings { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_WARNINGS") != "0";

    /// <summary>From a monster's death to its ground, when it is announced.</summary>
    public const double GroundWarningSeconds = 1;

    // The warners that announce a nova, by the monster's index. None is a monster of the session: no AI, no hit, nobody's target.
    private readonly Dictionary<int, uint> _novaWarners = [];

    // The warner of the i-th monster's modifier: created with it as its owner, its pack on.
    private (uint Id, MonsterObjectPoe2 Look, List<byte[]> Sent)? Warn(int i, string mod, double now)
    {
        if (!MonsterWarnings || !_monsters[i].Warners.TryGetValue(mod, out var type)) return null;
        var at = MonsterCell(i, now);
        var sent = new List<byte[]>();
        uint id = NewObjectId();
        if (_registeredTypes.Add((type.Row, type.Level))) sent.Add(InstanceProtocolPoe2.MonsterTypes([(type.Row, type.Level)]));
        var look = (type.Object with { GridX = at.X, GridY = at.Y, Team = _monsters[i].Object.Team, Owner = MonsterId(i) }).WithState("epk", 1);
        sent.Add(InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(type.TypePath), look.Blob()));
        return (id, look, sent);
    }

    private static byte[] EndWarning(uint id, MonsterObjectPoe2 look) =>
        InstanceProgressionPoe2.ComponentUpdate(id, (byte)look.ComponentIndex("StateMachine"), look.WithState("epk", 0).StateMachineData());

    // The build-up on the corpse, then the ground.
    private bool GroundAnnounced(int i, string mod, GroundSpecPoe2 ground, double now)
    {
        if (Warn(i, mod, now) is not var (id, look, sent)) return false;
        _stormMessages.AddRange(sent);
        var at = MonsterCell(i, now);
        Schedule(now + GroundWarningSeconds, t =>
        {
            var blow = _monsters[i].Warners[mod].Blow;
            if (blow is not null) Schedule(t + GroundWarningSeconds, _ => [InstanceProtocolPoe2.RemoveObject(id)]);
            return
            [
                // The pack is on the corpse, which another skill may have used up.
                .. _usedCorpses.Contains(i) ? [] : new[] { EndWarning(id, look) },
                .. blow is null ? [InstanceProtocolPoe2.RemoveObject(id)] : GroundBlow(i, id, blow, at, t), .. AddGround(ground, t),
            ];
        });
        return true;
    }

    // The daemon's nova over the place where the ground comes: the player is struck once, when it has come that far.
    private List<byte[]> GroundBlow(int i, uint daemon, Poe2ModHelper.StrikePart blow, (int X, int Y) at, double now)
    {
        bool done = false;
        if (blow.Shape.Place(at, at) is { } cast)
            foreach (var (seconds, band) in Poe2GeometryAttack.Steps(cast, 1))
                Schedule(now + seconds, t =>
                {
                    var p = Walk.Cell(t);
                    if (done || _playerLife <= 0 || !Poe2GeometryAttack.Contains(cast, p, Poe2ClientReach.Player.TargetingSize, band)) return [];
                    done = true;
                    return HitOnPlayer(InstanceSkillsPoe2.ActionHit(daemon, PlayerId, MonsterShotHitFlags, InstanceSkillsPoe2.HitAngle(p.X - at.X, p.Y - at.Y), sequence: null),
                        DamagePlayer(KitAttack(i, blow.Damage, effect: blow.Blast), t, i, avoidable: false));
                });
        return [InstanceSkillsPoe2.TriggeredAction(daemon, blow.BlastId, NextActionSequence(daemon), at.X, at.Y, TriggeredPartFlags)];
    }

    // The nova the rare casts without a helper (InstanceSessionPoe2.MonsterRecovery.cs).
    private IEnumerable<byte[]> WarnOfNova(int i, double now)
    {
        if (_novaWarners.ContainsKey(i) || Warn(i, Poe2MonsterModEffects.HealingNova, now) is not var (id, _, sent)) return [];
        _novaWarners[i] = id;
        return sent;
    }

    private IEnumerable<byte[]> NovaWarned(int i) => _novaWarners.Remove(i, out uint id) ? [InstanceProtocolPoe2.RemoveObject(id)] : [];
}
