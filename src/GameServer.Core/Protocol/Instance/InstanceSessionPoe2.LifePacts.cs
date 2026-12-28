using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Dark Pact and Abyssal Pact (action SkeletalChains, vtable 0x1438b6780, build 27491293; the skills of the Dark Staff and the Rotwood
/// Oar): a chain goes from the player to one of its minions, which loses a share of its life, and an area around it is hit for as much more.
/// <list type="bullet">
/// <item>Dark Pact: "Sacrifices 13% of Minion's life to deal that much Chaos damage"; "Uses your life if no Minion in range", then
/// "100% more damage with Hits if using your life".</item>
/// <item>Abyssal Pact: "Sacrifices {0}% of a damageable Minion's maximum life to deal that much Physical damage"; without one, nothing.</item>
/// </list>
/// <para>From the client: 0x30e's data (vtable +0x500, 0x1417113b0) is a byte 1 and the chain's target, which has to be there before the
/// contact (0x141711c80 draws to it), and a byte 0, the target and one byte more for the blast at it (0x1417115b0: the byte picks one of two
/// effects; what the second is for is not found, 0 is sent).</para>
/// <para>Inferred: the life is added to the spell's base damage, so everything that changes the damage changes it too; Dark Pact's share is
/// of the life the minion has, as its text has no "maximum"; the minion is the nearest to the aim within the secondary radius of it.
/// Sacrificing is no damage taken, a minion can die of it, the player cannot (KeywordPopups Sacrifice).</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static readonly string[] LifePacts = ["DarkPactPlayer", "AbyssalPactPlayer"];

    /// <summary>ActionTypes HASH16 of SkeletalChains, the pacts' action id in the client.</summary>
    public const ushort LifePactAction = 45814;

    private IEnumerable<byte[]> LifePactUse(SkillCastPoe2 cast)
    {
        if (SpellDefOf(cast) is not { Main: { } blast } def) return [];
        var (more, area) = SpellSupports(cast);
        var c = new SpellCast(cast, def, more * DrainedMore(cast.SkillId), area) { Way = WayOf(cast.SkillId) };
        byte[] Told(byte[] data) => InstanceSkillsPoe2.ActionData(PlayerId, LifePactAction, cast.SkillId, cast.Sequence, data);
        uint? chained = null;
        Schedule(cast.Start, t =>
        {
            chained = LifePactMinion(c, blast, t)?.Id ?? (blast.Has("skeletal_chains_no_minions_targets_self") ? PlayerId : null);
            return chained is uint to ? [Told(InstanceSkillsPoe2.LifePactChain(to))] : [];
        }, cancellable: true);
        Schedule(cast.Start + PlayerContact(def.EffectId, cast.SkillId, cast.Seconds, SpellRelease), t =>
        {
            if (_playerLife <= 0) return [];
            // The one the chain goes to; another if it has died since.
            var minion = ActiveMinions(t).FirstOrDefault(m => m.Id == chained) ?? LifePactMinion(c, blast, t);
            if (minion is null && !blast.Has("skeletal_chains_no_minions_targets_self")) return [];
            var sent = new List<byte[]> { Told(InstanceSkillsPoe2.LifePactBlast(minion?.Id ?? PlayerId)) };
            var at = minion is null ? Walk.Cell(t) : MinionCell(minion, t);
            int life;
            if (minion is not null)
            {
                life = blast.Stat("skeletal_chains_aoe_%_health_dealt_as_physical_damage") is > 0 and var share ? (int)((long)minion.Monster.Object.Life * share / 100)
                    : (int)((long)minion.Life * blast.Stat("skeletal_chains_aoe_%_health_dealt_as_chaos_damage") / 100);
                sent.AddRange(HurtMinion(minion, life, t));
            }
            else
            {
                life = Math.Max(0, Math.Min(_playerLife - 1, (int)((long)_playerLife * blast.Stat("skeletal_chains_aoe_%_health_dealt_as_chaos_damage") / 100)));
                _playerLife -= life;
                measure?.Emit("pool", t, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before = _playerLife + life,
                    after = _playerLife, maximum = _maximumLife, amount = life }, cast.SkillId);
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
            }
            var hit = blast with { Hit = [.. blast.Hit.Select(h => new SpellDamage(h.Type, h.Minimum + life, h.Maximum + life))] };
            var with = minion is null ? c with { More = c.More * (1 + blast.Stat("skeletal_chains_no_minions_damage_+%_final") / 100.0) } : c;
            sent.AddRange(SpellHitArea(with, hit, at, SpellRadius(blast.Radius, c), t));
            return sent;
        }, cancellable: true);
        return [];
    }

    private Minion? LifePactMinion(SpellCast c, SpellPayload blast, double now)
    {
        bool damageable = blast.Stat("skeletal_chains_aoe_%_health_dealt_as_physical_damage") > 0;
        var aim = SpellClamp(Walk.Cell(now), c.Aim, SpellActionRange(c.Def));
        double reach = SpellRadius(blast.SecondaryRadius, c);
        return ActiveMinions(now).Where(m => m is { DiesAt: null, Spike: null } && !(damageable && m.Untargetable) && Distance(MinionCell(m, now), aim) <= reach)
            .MinBy(m => Distance(MinionCell(m, now), aim));
    }
}
