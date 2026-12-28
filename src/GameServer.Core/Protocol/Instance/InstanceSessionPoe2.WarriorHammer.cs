using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Forge Hammer (build 27491293, the client's class ForgeHammer, vtable 0x14384a5e8): "Hurl a fiery hammer that Slams into the ground and
/// lodges there. While the hammer is lodged in the ground, reusing this Skill recalls the hammer and resets the Skill's cooldown.
/// Alternatively, using a Warcry near the lodged hammer causes it to shatter, releasing a number of Molten Fissures in a spiral."
/// <list type="bullet">
/// <item>It flies forge_hammer_hammer_speed cells a second both ways (0x141fd16a0, 0x141fd23e0) and is gone when the player is more than
/// 180 cells away (0x141fd1140).</item>
/// <item>Recalled at the speed of the further set 2 (supplementary_stat_container_attack_speed_+%_final).</item>
/// <item>Shattered: base_number_of_fissures (4 count as 5, 0x141fd37b0) of 45 cells, the k-th k / n of a turn from the way the player
/// faces (0x141fd36f0), at most forge_hammer_base_maximum_number_of_fissures of them at a time.</item>
/// <item>"Cooldown does not recover while the hammer is lodged": it starts anew when the hammer goes.</item>
/// </list>
/// Inferred: the recalled hammer hits the area round the player where it arrives (its set has the impact's radius and no other shape);
/// the way faced is the throw's; "near" is within the warcry's area; the fissures are straight, the client's turn a little.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ForgeHammer = "ForgeHammerPlayer";
    private const double HammerLostCells = 180, HammerFissureCells = 45;

    private sealed record LodgedHammer(AttackUse Use, (int X, int Y) At, (double X, double Y) Way, double Until);

    private LodgedHammer? _hammer;

    /// <summary>Whether the player's hammer is lodged in the ground.</summary>
    public bool HammerLodged(double now) { lock (_lock) return _hammer is { } h && now < h.Until; }

    private bool RecallsHammer(uint skillId, double now) => _hammer is { } h && h.Use.SkillId == skillId && now < h.Until;

    private bool AddForgeHammer(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits, (int X, int Y) from, (int X, int Y) aim, double contact, bool recall)
    {
        if (use.Gem.Effect.Id != ForgeHammer || !HitDebuffs) return false;
        double speed = Math.Max(1, use.Value(0, "forge_hammer_hammer_speed"));
        if (recall)
        {
            Schedule(contact, t =>
            {
                if (_hammer is not { } h || t >= h.Until) return [];
                _hammer = null;
                _skillCooldowns.Clear(use.SkillId);
                Schedule(t + Distance(h.At, Walk.Cell(t)) / speed, back =>
                {
                    var sent = new List<byte[]>();
                    if (_playerLife <= 0) return sent;
                    var (at, (min, max), radius) = (Walk.Cell(back), use.Damage(2), SetRadius(use, 2) + AreaSlack);
                    for (int i = 0; i < _monsters.Count; i++)
                        if (_monsterLife[i] > 0 && InArea(i, at, radius, back))
                            sent.AddRange(HitMonster(i, min, max, 0, at, melee: true, back, use, 2));
                    return sent;
                });
                return [];
            }, cancellable: true);
            return true;
        }
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        var centre = Toward(from, aim, MaximumAction(use));
        double lands = contact + Distance(from, centre) / speed;
        AddAreaHits(use, hits, use.Weapon, lands, centre, null, released: contact);
        Schedule(contact, _ =>
        {
            Schedule(lands, t =>
            {
                _hammer = new(use, centre, length == 0 ? (1, 0) : (aim.X / length, aim.Y / length), t + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier);
                return [];
            });
            return [];
        }, cancellable: true);
        return true;
    }

    private void HammerTick(double now)
    {
        if (_hammer is { } h && (now >= h.Until || Distance(h.At, Walk.Cell(now)) > HammerLostCells)) LoseHammer(h, now);
    }

    // It is gone other than by a recall: only now its cooldown recovers.
    private void LoseHammer(LodgedHammer hammer, double now)
    {
        _hammer = null;
        if (AttackCast(hammer.Use.SkillId, now) is { } cast) _skillCooldowns.Restart(cast.SkillId, CooldownOf(cast), now);
    }

    private void ShatterHammer((int X, int Y) from, double radius, double now)
    {
        if (_hammer is not { } h || now >= h.Until || Distance(h.At, from) > radius) return;
        LoseHammer(h, now);
        // number_of_additional_fissures is the client's sum (IsVirtual) of the base one, which Upheaval gives.
        int count = h.Use.Value(1, "base_number_of_fissures") + h.Use.Value(1, FurtherFissures) + h.Use.Modifiers.Stat(FurtherFissures);
        if (count == 4) count = 5;
        double facing = Math.Atan2(h.Way.Y, h.Way.X), until = now + h.Use.Value(1, "base_skill_effect_duration") / 1000.0 * h.Use.Modifiers.DurationMultiplier;
        int limit = StandingLimit(h.Use, h.Use.Value(0, "forge_hammer_base_maximum_number_of_fissures"));
        for (int k = 0; k < count; k++)
        {
            double angle = facing + 2 * Math.PI * k / count;
            var of = new FissureOf(h.Use, until) { Set = 1 };
            AddMolten(of, limit, now);
            _fissureRuns.Add(new(of, OpenLine(h.At.X, h.At.Y, Math.Cos(angle), Math.Sin(angle), HammerFissureCells), h.Use, [], now));
        }
    }
}
