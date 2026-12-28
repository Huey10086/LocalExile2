using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Stats of items about the player's allies, corpses and curses (1.0, build 27491293). No calculator of the client has them but where
/// one is named, so each goes by its text and the keywords in it:
/// <list type="bullet">
/// <item><b>Sacred Flame</b>: "Allies in your Presence Gain {0}% of Damage as Extra Fire Damage", of the hit after its conversion as the
/// other gains; a totem's too, which is an ally.</item>
/// <item><b>Champion Cuirass</b>: "Grants {0}% of this item's Armour to Allies in your Presence", of the armour the item shows, beside
/// what other modifiers for allies give.</item>
/// <item><b>Charges</b>: "Share Charges with Allies in your Presence" (Lochtonial Caress): what the player gains, each of them gains too;
/// with a Conduit they gain it instead (KeywordPopups Conduit). They have the player's base maximum and time (inferred). "They do not
/// grant any inherent benefits" (KeywordPopups Charges) and no minion's skill consumes them: they are shown on the ally.</item>
/// <item><b>The Hollow Mask</b>: "Remnants you create affect Allies in your Presence as well as you when collected": a Life Remnant heals
/// them, to their maximum (inferred). The others give what no ally here has: mana, infusions, Darkness, stored life.</item>
/// <item><b>Regalia Longsword</b>: "Purifies on Killing Blow": KeywordPopups PurifyCorpse, a tenth of the maximum life as lightning.
/// Inferred: its reach, the 2 metres of the other explosions of items, and that the body stays.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- armour ----

    private const string ArmourForAllies = "local_%_of_item_armour_granted_to_allies_in_presence";

    private double ArmourGrantedTo(Minion m, double now)
    {
        double granted = ActiveRows.Sum(row => WeaponLocal(row, ArmourForAllies) is > 0 and var share ? WornDefences(row).Armour * share / 100.0 : 0);
        return granted > 0 && InPresence(m, now) ? Math.Floor(granted) : 0;
    }

    // ---- charges ----

    /// <summary>The charges of a type an ally has.</summary>
    public int AllyCharges(uint id, ChargeTypePoe2 type, double now) { lock (_lock) return FindMinion(id)?.Charges?.Count(type, now) ?? 0; }

    private List<byte[]> GiveAlliesCharges(ChargeTypePoe2 type, int amount, double now)
    {
        var sent = new List<byte[]>();
        foreach (var m in _minions.Where(m => m.Life > 0 && InPresence(m, now)))
        {
            m.Charges ??= new();
            if (m.Charges.Gain(type, amount, now, SkillChargesPoe2.BaseSeconds) is > 0 and var count)
                sent.AddRange(ApplyBuff(m.Id, SkillChargesPoe2.BuffId(type), m.Charges.Ends(type) - now, now, stacks: count));
        }
        return sent;
    }

    // ---- remnants ----

    private IEnumerable<byte[]> RemnantHealsAllies(int life, double now)
    {
        if (!Poe2PassiveStats.Enabled || life <= 0 || S(PassiveStatBag(), "remnants_affect_allies_in_presence") == 0) return [];
        return _minions.Where(m => InPresence(m, now)).Select(m => HealAlly(m, life)).OfType<byte[]>().ToList();
    }

    // ---- purified corpses ----

    /// <summary>How far a purified corpse's explosion reaches, in area units (inferred: 2 metres).</summary>
    public const int PurifiedExplosionUnits = 20;

    private const string PurifiedModel = "Metadata/Effects/Spells/item_base_types/Swords/Regalia/purified_explosion.ao";

    // An attack's hit killed the i-th monster.
    private void PurifyCorpse(AttackUse use, int i, double now)
    {
        byte row = use.OffHand ? Poe2Equipment.OffRow(_weaponSet) : Poe2Equipment.MainRow(_weaponSet);
        if (!Roll(WeaponLocal(row, "local_weapon_purifies_corpse_on_killing_blow_chance_%")) || !_usedCorpses.Add(i)) return;
        if (!MonsterHasTag(i, Poe2MonsterTags.Undead) && !MonsterHasTag(i, Poe2MonsterTags.Demon)) return;
        var centre = MonsterCell(i, now);
        double damage = SpellMaximumLife(i) / 10.0;
        Schedule(now, t =>
        {
            var sent = ShowEffect(PurifiedModel, centre, t).ToList();
            for (int k = 0; k < _monsters.Count; k++)
                if (MonsterAlive(k) && InArea(k, centre, AreaCells(PurifiedExplosionUnits), t))
                {
                    Provoke(k);
                    sent.AddRange(DamageMonster(k, WholeHit(CombatRules ? damage * RulesTaken(k, Poe2DamageType.Lightning, t, byPlayer: true) : damage), t, mitigated: true));
                }
            return sent;
        });
    }
}
