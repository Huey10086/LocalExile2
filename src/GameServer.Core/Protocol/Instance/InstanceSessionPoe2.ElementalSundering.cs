namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Elemental Sundering: "Plunge your Spear into the ground to emit a pulse that Consumes Freeze, Shock and Ignite on a number of nearby enemies,
/// Allies and Corpses. The pulse itself deals no damage, but each Ailment Consumed causes an explosion of the corresponding elemental
/// damage type." Its sets 1 to 3 are the explosions of a Freeze, an Ignite and a Shock; it consumes up to
/// elemental_sundering_number_of_explosion_allowed ailments.
/// <para>Inferred: the pulse takes the nearest enemies first, and all its ailments before any explosion strikes. Not here: allies and corpses, which
/// keep no ailment on the server.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ElementalSundering = "ElementalSunderingPlayer";
    private const int SunderCold = 1, SunderFire = 2, SunderLightning = 3;

    private IEnumerable<byte[]> Sunder(AttackUse use, (int X, int Y) centre, double now)
    {
        var sent = new List<byte[]>();
        var bursts = new List<(int Set, (int X, int Y) Cell, bool Unique)>();
        int left = use.Value(0, "elemental_sundering_number_of_explosion_allowed");
        double radius = SetRadius(use, 0);
        foreach (int i in Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && InArea(i, centre, radius + AreaSlack, now)).OrderBy(i => Distance(MonsterCell(i, now), centre)).ToList())
        {
            var cell = MonsterCell(i, now);
            bool unique = _monsters[i].Object.Rarity == MonsterRarity.Unique;
            void Take(bool has, InfusionPoe2 type, int set)
            {
                if (!has || left <= 0) return;
                sent.AddRange(ConsumeAilment(i, type, now));
                bursts.Add((set, cell, unique));
                left--;
            }
            Take(now < SpellAilmentOf(i).FrozenUntil, InfusionPoe2.Cold, SunderCold);
            Take(now < SpellAilmentOf(i).ShockUntil, InfusionPoe2.Lightning, SunderLightning);
            Take(_spellDots.Any(d => d.Monster == i && d.Key == "ignite" && now < d.Until), InfusionPoe2.Fire, SunderFire);
        }
        foreach (var (set, cell, unique) in bursts)
        {
            var burst = unique ? Weaker(use, 1 + use.Value(set, "elemental_sundering_damage_+%_final_if_created_from_unique") / 100.0) : use;
            sent.AddRange(AttackArea(burst, set, cell, SetRadius(use, set), now));
        }
        return sent;
    }
}
