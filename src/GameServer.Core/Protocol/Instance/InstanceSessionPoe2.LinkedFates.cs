using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Whispers of the Damned, a warcry (action DarkWhispersCry). The gem's own texts (whispers_of_the_damned.csd): "Links
/// enemies' fates for {0} second duration", "Chaos damage taken by a linked target causes other linked targets to lose Life
/// equal to {0}% of damage taken" (<c>dark_whispers_cry_share_%_damage</c>), "{0}% less life loss per linked target, up to
/// {1}%" and "Empowered Attacks Gain {0}% of damage as extra Chaos damage"
/// (<c>dark_whispers_cry_gain_all_damage_%_as_chaos</c>).
/// <list type="bullet">
/// <item>The loss is of life, not damage: it meets no defence, shock or empowerment, stuns nothing and is not shared on.</item>
/// <item>Our reading: every living linked target counts for the "less", the one struck too; the damage taken is the life it
/// took (no overkill); chaos damage over time is shared by the same percent, as the texts name no other (the client has
/// <c>dark_whispers_cry_share_%_damage_over_time</c>, which the gem does not carry).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string LinkedFateBuff = "shadow_dark_whispers";

    private sealed class LinkedFate(double until, int share, int perTarget, int atLeast)
    {
        public readonly Dictionary<int, double> Owed = [];      // monster -> the part of a point it has still to lose
        public double Until = until;
        public double Share(int linked) => share / 100.0 * (1 + Math.Max(atLeast, perTarget * linked) / 100.0);
    }

    private readonly Dictionary<int, LinkedFate> _linkedFates = [];

    // What the attacks a warcry empowers gain of their damage as extra chaos (percent).
    private int _empowerChaos;

    // The chaos share of the damage DamageMonster is given next, where its caller knows it; else the hit's elements tell.
    private double? _chaosShare;

    /// <summary>Whether the i-th monster's fate is linked to others'.</summary>
    public bool MonsterLinked(int i, double now) => _linkedFates.TryGetValue(i, out var link) && now < link.Until;

    private IEnumerable<byte[]> LinkFates(IReadOnlyList<int> monsters, Poe2Gems.Gem gem, Poe2Gems.Combat c, double now)
    {
        if (gem.Effect.Sets?[0].Stats is not { } stats || !stats.TryGetValue("dark_whispers_cry_share_%_damage", out int share)) yield break;
        double seconds = c.Stat("base_skill_effect_duration", 0) / 1000.0;
        if (share <= 0 || seconds <= 0) yield break;
        var link = new LinkedFate(now + seconds, share, stats.GetValueOrDefault("dark_whispers_cry_damage_shared_per_affected_target_+%_final"),
            stats.GetValueOrDefault("dark_whispers_cry_damage_shared_per_affected_target_+%_final_min"));
        foreach (int i in monsters)
        {
            _linkedFates[i] = link;
            foreach (var m in ShowBuff(MonsterId(i), LinkedFateBuff, seconds, now)) yield return m;
        }
    }

    // The i-th monster took `chaos` chaos damage: the others linked to it lose their part.
    private IEnumerable<byte[]> ShareFate(int i, double chaos, double now)
    {
        if (chaos <= 0 || !MonsterLinked(i, now)) yield break;
        var link = _linkedFates[i];
        // The one struck is linked still, though the damage may have killed it.
        var others = _linkedFates.Where(l => l.Key != i && ReferenceEquals(l.Value, link) && MonsterAlive(l.Key)).Select(l => l.Key).ToList();
        double part = chaos * link.Share(others.Count + 1);
        foreach (int other in others)
        {
            if (!MonsterAlive(other)) continue;
            double owed = link.Owed.GetValueOrDefault(other) + part;
            int whole = (int)(owed + 1e-9);
            link.Owed[other] = owed - whole;
            if (whole > 0) foreach (var m in DamageMonster(other, whole, now, hit: false, lifeLoss: true)) yield return m;
        }
    }

    // DamageMonster with the chaos part of its damage known, and the physical one (what of it stuns more and pins) and the cold one (what of it builds no stun) when given. The hit's messages are made at once, so that nothing else meets it.
    private List<byte[]> WithChaosShare(double chaos, double whole, Func<IEnumerable<byte[]>> damage, double? physical = null, double? cold = null)
    {
        var before = (_hitPhysicalShare, _hitColdShare);
        if (cold is { } chill) _hitColdShare = whole > 0 ? Math.Clamp(chill / whole, 0, 1) : 0;
        if (physical is { } part) _hitPhysicalShare = whole > 0 ? Math.Clamp(part / whole, 0, 1) : 0;
        _chaosShare = whole > 0 ? Math.Clamp(chaos / whole, 0, 1) : 0;
        try { return damage().ToList(); }
        finally { _chaosShare = null; (_hitPhysicalShare, _hitColdShare) = before; }
    }

    // The chaos share of the damage given now: as told, else by the elements of the hit, each type alike (as MonsterTakenMore).
    private double TakeChaosShare(int i, double now)
    {
        double? told = _chaosShare;
        _chaosShare = null;
        if (!MonsterLinked(i, now) && ShieldOf(i) <= 0) return 0;
        return told ?? Poe2MonsterModEffects.Types(_hitSourceSet ? _hitElements : _playerHitElements).Average(t => t == Poe2DamageType.Chaos ? 1.0 : 0);
    }

    // What the hit of an empowered attack without a gem gains as fire and chaos, before the monster's defences (AttackUse.FireGain
    // and ChaosGain with one).
    private DamagePoe2 EmpoweredGain(uint skillId, double damage) => _empoweredUse && !_hitSourceSet && skillId == _empoweredSkill
        ? new DamagePoe2(0, damage * _empowerFire / 100, 0, 0, damage * _empowerChaos / 100) : default;
}
