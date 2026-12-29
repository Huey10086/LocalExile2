using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The own hit of the skills that go neither the attacks' nor the spells' way: Seismic Cry's and Arctic Howl's, and Detonate Dead's
/// explosion. Its damage is the gem's base damage by the client's calculators, as a spell's (<see cref="OffenceSpellDamage"/>): the
/// player's increases ("Warcries deal {0}% increased Damage", spell and elemental damage ...), the supports' and the critical hit.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Its roll against the i-th monster, by type, before the monster's mitigation; the plain base damage without the calculators.
    private IReadOnlyList<(Poe2DamageType Type, int Amount)> KindRoll(uint skillId, Poe2Gems.Combat c, Poe2DamageType type, int i, double now)
    {
        if (!OffenceCalc || GemOf(skillId) is not { } gem || RecordOf(skillId) is not { } record
            || c.Sets?.FirstOrDefault(s => s.Set == 0) is not { Damage.Count: > 0 })
            return [(type, RollDamage(type, c.BaseMinimum, c.BaseMaximum))];
        var cast = CastOf(record, gem.Gem.Effect.Id, 0, null, (0, 0), now, repeat: false, null);
        var offence = PlayerOffenceLocked(cast, now);
        bool area = gem.Gem.Effect.Flag(0, "is_area_damage");
        var rolled = SpellSupported(ModifiersOf(cast), [.. SpellDamageOf(offence).Select(d => (d.Type, RollDamage(d.Type, d.Minimum, d.Maximum)))], i, skillId, calculated: true, area);
        double critical = SpellCriticalFactor(cast, offence, i, now);
        if (LuckySpellCritical())
        {
            var again = SpellSupported(ModifiersOf(cast), [.. SpellDamageOf(offence).Select(d => (d.Type, _random.Next(d.Minimum, d.Maximum + 1)))], i, skillId, calculated: true, area);
            rolled = [.. rolled.Select((r, k) => (r.Type, k < again.Count && again[k].Type == r.Type ? Math.Max(r.Amount, again[k].Amount) : r.Amount))];
        }
        return critical == 1 ? rolled : [.. rolled.Select(r => (r.Type, (int)Math.Round(r.Amount * critical, MidpointRounding.AwayFromZero)))];
    }

    private static Poe2SkillKinds.Element ElementsOf(IEnumerable<(Poe2DamageType Type, int Amount)> rolled, Poe2SkillKinds.Element otherwise)
    {
        var elements = rolled.Where(r => r.Amount > 0).Aggregate(default(Poe2SkillKinds.Element), (e, r) => e | ElementOf(r.Type));
        return elements == default ? otherwise : elements;
    }
}
