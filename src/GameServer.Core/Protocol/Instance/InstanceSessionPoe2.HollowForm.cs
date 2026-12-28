using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Hollow Form (ActiveSkills hollow_form, build 27491293): "Channel to create fleeting images of your astral self near the target location.
/// The images perform a Socketed Melee Attack once then vanish, targeting the closest enemy if possible. ... Consuming a Power Charge creates
/// additional images." The images attack 30 % slower for 15 % less damage (<c>SupportHollowFormPlayer</c>); each spends 80 % of the socketed
/// skill's cost; they come within 60 units of the player.
/// <para><b>The client</b> (ActionTypes MantraOfIllusions, class 0x141789390) draws an image from an object of the server's: a detached action of
/// the skill (0x1fb, read at 0x1417897d0: the object's id, raw) finds the object or waits for it, fades it in, and fades it out when its
/// attack ends or at the byte 0 of 0x30e (0x141789a80).</para>
/// The Power Charge goes on use (<c>SkillConsumesPowerChargesOnUse</c>; ConsumeSkillCharges). Inferred: a use is one attack time of the channel,
/// with its image at the end; so each takes one charge, while there are any. Where an image
/// stands is ours: beside the living enemy closest to the target location, the further ones on its other sides; with no enemy in reach at
/// the location itself, where it strikes the air.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string HollowFormEffect = "MetaHollowFormPlayer";

    /// <summary>ActionTypes "MantraOfIllusions".</summary>
    public const ushort HollowImageAction = 0x7238;

    // The client's fade: 0.6 s at most (0x141789ec2). The object goes after it.
    private const double ImageFadeSeconds = 0.6;

    // The images there are, with the clone of the client's action that draws each.
    private readonly List<(uint Id, (int X, int Y) Cell, double Until)> _hollowImages = [];
    private byte _hollowClone;

    /// <summary>The images of Hollow Form that have not vanished, and where they stand.</summary>
    public IReadOnlyList<(uint Id, (int X, int Y) Cell, double Until)> HollowImages { get { lock (_lock) return [.. _hollowImages]; } }

    // SupportHollowFormPlayer's ActiveSkillTypes, allowed and excluded.
    private static bool FitsHollowForm(Poe2Gems.Effect e) => e.Is("Melee") && e.Is("Attack") && !e.Is("HasUsageCondition") && !e.Is("Meta") && !e.Is("Triggered")
        && !e.Is("Persistent") && !e.Is("Channel") && !e.Is("UsedByProxy");

    // "You cannot gain Power Charges while using this Skill".
    private bool HollowFormKeepsPower => _channel is { Until: null } on && GemOf(on.Skill)?.Gem.Effect.Id == HollowFormEffect;

    private IEnumerable<byte[]> ChannelHollowForm(SkillCastPoe2 cast)
    {
        var sent = new List<byte[]>();
        if (!cast.Repeat)
        {
            (_spin, _hollowClone) = (cast, InstanceSkillsPoe2.FirstDetachedClone);
            sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target));
        }
        else if (_playerAction is { } action && action.SkillId == cast.SkillId && _paceOpen) _playerAction = action with { End = cast.Start + cast.Seconds };
        // The charge of this use was taken before the behaviour (ConsumeSkillCharges).
        int charges = ConsumedCharges(ChargeTypePoe2.Power);
        // The first one also when the button was only tapped (StopSpin).
        Schedule(cast.Start + cast.Seconds, t => cast.Repeat && _held?.SkillId != cast.SkillId ? [] : HollowForms(cast, charges, t), cancellable: true);
        return sent;
    }

    private List<byte[]> HollowForms(SkillCastPoe2 channel, int charges, double now)
    {
        if (_playerLife <= 0) return [];
        uint? inside = _socketedSkills.Keys.Where(id => (id & ~0xf00u) == channel.SkillId && SocketedGemOf(id)?.Gem.Effect is { } e && FitsHollowForm(e)).Order().Cast<uint?>().FirstOrDefault();
        if (inside is not uint id) return [];
        var stats = channel.Effect?.Sets?[0].Stats ?? new Dictionary<string, int>();
        double reach = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius"), GemModifiers(channel.SkillId).RadiusMultiplier);
        var player = Walk.Cell(now);
        var aim = _held is { } held && held.SkillId == channel.SkillId ? AimOfHold(held, player, now) : channel.AimCell;
        var place = Toward(player, (aim.X - player.X, aim.Y - player.Y), reach);
        int target = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && Distance(player, MonsterCell(i, now)) <= reach)
            .DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(place, MonsterCell(i, now)));
        var sent = new List<byte[]>();
        int count = 1 + (charges > 0 ? stats.GetValueOrDefault("mantra_of_illusions_bonus_illusions_when_consuming_power_charge") : 0);
        for (int k = 0; k < count; k++)
        {
            if (!SpendPools(id, out var paid, percent: stats.GetValueOrDefault("mantra_of_illusions_cloned_skill_mana_cost_%", 100))) break;
            sent.AddRange(paid);
            if (HollowImage(channel, id, target, player, place, k, now) is not { } image) break;
            sent.AddRange(image);
        }
        return sent;
    }

    private (int X, int Y) AimOfHold(HeldUse held, (int X, int Y) player, double now) =>
        held.Target is uint t && MonsterIndex(t) is int i ? MonsterCell(i, now) : (player.X + held.Aim.X, player.Y + held.Aim.Y);

    private List<byte[]>? HollowImage(SkillCastPoe2 channel, uint id, int target, (int X, int Y) player, (int X, int Y) place, int turn, double now)
    {
        if (!_socketedSkills.TryGetValue(id, out var record) || SocketedGemOf(id) is not { } inner
            || CastOf(record, inner.Gem.Effect.Id, 0, target < 0 ? null : MonsterId(target), (0, 0), now, repeat: false, null, origin: place) is not { Combat: { Hits: { Count: > 0 } hits } combat }
            || AttackPoe2.Of(record) is not { } weapon || AttacksPoe2.ShapeOf(inner.Gem, combat) is not { } shape || !AttacksPoe2.WeaponAllows(inner.Gem, WieldedClass())) return null;
        var aimed = target < 0 ? place : MonsterCell(target, now);
        if (target >= 0)
        {
            var (x, y) = (player.X - aimed.X, player.Y - aimed.Y);
            double angle = Math.Atan2(y, x) + turn * Math.Tau / 3, near = weapon.Range / UnitsPerCell;
            place = ((int)Math.Round(aimed.X + near * Math.Cos(angle)), (int)Math.Round(aimed.Y + near * Math.Sin(angle)));
        }
        var given = GemOf(channel.SkillId)?.Gem.MetaStats ?? new Dictionary<string, int>();
        uint image = _nextItemId++;
        ushort sequence = NextActionSequence(image);
        double seconds = PlayerAttackClock(id, weapon, combat, sequence).Seconds * 100 / (100 + given.GetValueOrDefault("mantra_of_illusions_triggered_skill_attack_speed_+%_final"));
        var use = Weaker(WithPlayerDamage(new AttackUse(id, inner.Gem, combat, weapon, GemModifiers(id), false), now) with { Sequence = sequence, Actor = image },
            1 + given.GetValueOrDefault("mantra_of_illusions_triggered_skill_damage_+%_final") / 100.0);
        if (target >= 0) StrikeFor(use, inner.Gem, combat, hits, weapon, shape, target, place, now, seconds);
        byte clone = _hollowClone++;
        _hollowImages.Add((image, place, now + seconds + ImageFadeSeconds));
        bool shown = Untried.Contains(HollowImagesShown);
        if (shown) Schedule(now + seconds, _ => [InstanceSkillsPoe2.DetachedActionEvent(PlayerId, HollowImageAction, channel.SkillId, channel.Sequence, clone, [0])]);
        Schedule(now + seconds + ImageFadeSeconds, _ => { _hollowImages.RemoveAll(i => i.Id == image); return [RemoveWorldObject(image)]; });
        var actor = _player with
        {
            Name = "Image", GridX = place.X, GridY = place.Y, Skills = [record], QuestFlags = null, LeagueQuestFlags = null, Life = Math.Max(1u, _player.Life),
        };
        return
        [
            InstanceProtocolPoe2.CreateObject(image, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob()), WeaponRecordsOf(image),
            .. shown ? [InstanceSkillsPoe2.DetachedAction(PlayerId, HollowImageAction, channel.SkillId, channel.Sequence, clone, BitConverter.GetBytes(image))] : Array.Empty<byte[]>(),
            InstanceSkillsPoe2.ActionStarted(image, place.X, place.Y, aimed.X, aimed.Y, id, MonsterActionFlags, target < 0 ? null : MonsterId(target), sequence),
        ];
    }
}
