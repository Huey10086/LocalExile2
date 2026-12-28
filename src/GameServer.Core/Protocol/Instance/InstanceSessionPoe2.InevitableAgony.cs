using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Inevitable Agony, by the client's text of the skill: "Debuff all targets in an area, causing a portion of Damage they take from Hits to
/// be tracked by the Debuff. When the debuff's duration expires or can kill the target, the target loses life equal to that tracked damage
/// all at once." The portion is <c>curse_pain_synchronisation_base_recorded_damage_%_to_apply</c>, the time <c>base_skill_effect_duration</c>.
/// <para>A loss of life is no damage (KeywordPopups LifeLoss): it meets no defence, shield or shock and is not tracked again.</para>
/// <para>Inferred: the area lies where the skill was aimed; everybody's hits count, as the text names no one; a new cast renews the time and
/// keeps what was tracked. The object of the buff on the client reads a list we have not read, so the buff is kept here and not sent.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string InevitableAgony = "InevitableAgonyPlayer", AgonyBuff = "curse_pain_synchronisation";

    private readonly Dictionary<int, (double Until, int Percent, double Tracked)> _agonies = [];

    private IEnumerable<byte[]> CastAgony(SkillCastPoe2 cast)
    {
        if (cast.Gem is not { } gem) return [];
        Schedule(cast.Start + PlayerContact(InevitableAgony, cast.SkillId, cast.Seconds, SpellReleasePoint), now =>
        {
            if (_playerLife <= 0) return [];
            var own = SkillCooldownPoe2.SkillStats(gem, cast.Level);
            var modifiers = ModifiersOf(cast);
            double seconds = own.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier;
            double radius = AreaCells(own.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * modifiers.RadiusMultiplier;
            int percent = own.GetValueOrDefault("curse_pain_synchronisation_base_recorded_damage_%_to_apply");
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, cast.AimCell, radius + AreaSlack, now)) continue;
                Provoke(i);
                _agonies[i] = (now + seconds, percent, _agonies.GetValueOrDefault(i).Tracked);
                sent.AddRange(ApplyBuff(MonsterId(i), AgonyBuff, seconds, now, cast.SkillId, values: [percent]));
            }
            return sent;
        }, cancellable: true);
        return [];
    }

    // The i-th monster took a hit's damage.
    private IEnumerable<byte[]> TrackAgony(int i, int damage, double now)
    {
        if (!_agonies.TryGetValue(i, out var a) || now >= a.Until) return [];
        double tracked = a.Tracked + damage * a.Percent / 100.0;
        _agonies[i] = a with { Tracked = tracked };
        return _monsterLife[i] <= 0 || tracked >= _monsterLife[i] ? EndAgony(i, now) : [];
    }

    private IEnumerable<byte[]> EndAgony(int i, double now)
    {
        _agonies.Remove(i, out var a);
        int whole = (int)Math.Min(int.MaxValue, a.Tracked + 1e-9);
        var sent = RemoveBuff(MonsterId(i), AgonyBuff).ToList();
        if (whole > 0 && _monsterLife[i] > 0) sent.AddRange(DamageMonster(i, whole, now, hit: false, lifeLoss: true));
        return sent;
    }

    // The debuffs whose time is over, and those that can kill: damage over time or a loss of life may have taken the life below what a hit had tracked.
    private IEnumerable<byte[]> AgonyTick(double now) => _agonies.Count == 0 ? []
        : [.. _agonies.Where(a => now >= a.Value.Until || a.Value.Tracked >= _monsterLife[a.Key]).Select(a => a.Key).ToList().SelectMany(i => EndAgony(i, now))];

    // A reset (Resurrect at Checkpoint, a boss's fight that starts again): the debuff goes, and what it tracked is not lost.
    private IEnumerable<byte[]> ForgetAgony(int i) => _agonies.Remove(i) ? RemoveBuff(MonsterId(i), AgonyBuff) : [];
}
