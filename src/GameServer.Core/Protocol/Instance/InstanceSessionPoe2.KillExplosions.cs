using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Enemies that explode when the player or one of its totems kills them: the passives' "Enemies you kill have a {0}% chance to Explode,
/// dealing a tenth of their maximum Life as Fire Damage", Kulemak's and a coin's "a quarter of their maximum Life as Chaos Damage", Zealous Inquisition's "100% of their maximum Life as Physical Damage". The client has names for these stats and no calculator that reads them, and no
/// skill that carries a radius. From the text: who kills, the chance, the share of the maximum life and the damage's type.
/// <para>Inferred: the reach is the 2 metres that the game's own text gives for the like explosion ("Minions explode on death, dealing
/// {0}% of their maximum Life as Physical Damage to enemies within 2 metres"); the damage is a hit that meets the enemy's resistances and that nothing of the
/// player's raises; one that an explosion kills is killed by the player, so a burning one may explode in turn, but not by an Empowered Attack.</para>
/// <para>As no code of the client reads the stats, it draws nothing by itself. MiscAnimated has an effect that is named for the Empowered
/// (once "Exerted") Attacks' explosion, ExertedAttackFireCorpseExplode, and the server places it as it does a released effect. Nothing
/// names one for the burning enemies' and the totems' explosions: those are not shown. Not seen in the real client.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>How far an explosion on a kill reaches, in metres.</summary>
    public const double KillExplosionMetres = 2;

    private const string ZealousInquisition = "witchhunter_chance_to_explode_enemies_for_100%_of_life_as_physical";

    /// <summary>MiscAnimated 10039 ExertedAttackFireCorpseExplode: its .ao and the length of the default clip.</summary>
    public const string EmpoweredExplosionAo = "Metadata/Effects/Spells/supports/arrow_rain/impact_fire.ao";
    private const double EmpoweredExplosionSeconds = 0.666;

    // The i-th monster was just killed by the player's `skill` (0: no hit of a skill's), or by `totem`.
    private void ExplodeOnKill(int i, Dictionary<string, int> stats, uint skill, Minion? totem, double now)
    {
        if (!Poe2PassiveStats.Enabled) return;
        void Explode(string chance, int percent, bool shown = false, Poe2SkillKinds.Element element = Poe2SkillKinds.Element.Fire)
        {
            if (S(stats, chance) is not (> 0 and var c) || !Roll(c)) return;
            Burst(percent, shown, element);
        }
        void Burst(int percent, bool shown, Poe2SkillKinds.Element element)
        {
            var at = MonsterCell(i, now);
            int damage = (int)Math.Round(SpellMaximumLife(i) * (double)percent / 100, MidpointRounding.AwayFromZero);
            // Once the blow is dealt out: the explosion may kill again.
            if (damage > 0) Schedule(now, t => [.. shown && ReleasedEffectObjects ? [EmpoweredExplosion(at, t)] : Array.Empty<byte[]>(), .. KillExplosion(at, damage, t, element)]);
        }
        if (totem is not null)
        {
            if (totem.TotemRadius > 0 && GemOf(totem.SkillId) is { } g && IsMelee(g.Gem)) Explode("enemies_killed_by_your_melee_totems_explode_for_25%_of_their_maximum_life_as_fire_chance_%", 25);
            if (MonsterCursed(i, now) && PresenceStat(totem, "allies_in_presence_have_explode_cursed_enemies_for_25%_life_as_chaos_on_kill_chance_%", now) is > 0 and var ofAllies && Roll(ofAllies))
                Burst(25, false, Poe2SkillKinds.Element.Chaos);
            return;
        }
        // "Chance is doubled against Undead and Demons".
        if (S(stats, ZealousInquisition) is > 0 and var zeal && Roll(zeal * (MonsterHasTag(i, Poe2MonsterTags.Undead) || MonsterHasTag(i, Poe2MonsterTags.Demon) ? 2 : 1)))
            Burst(100, false, Poe2SkillKinds.Element.Physical);
        if (EmpoweredHit(skill)) Explode("explode_enemies_for_10%_life_as_fire_on_kill_with_empowered_attacks_chance_%", 10, shown: true);
        if (HasBuff(MonsterId(i), "ignited", now)) Explode("explode_burning_enemies_for_10%_life_as_fire_on_kill_chance_%", 10);
        Explode("explode_enemies_for_25%_life_as_chaos_on_kill_chance_%", 25, element: Poe2SkillKinds.Element.Chaos);
        if (MonsterCursed(i, now)) Explode("explode_cursed_enemies_for_25%_life_as_chaos_on_kill_chance_%", 25, element: Poe2SkillKinds.Element.Chaos);
        if (MonsterOnBloodGround(i, now)) Explode("enemies_you_kill_affected_by_blood_ground_explode_for_10%_of_maximum_life_as_physical_damage_chance_%", 10, element: Poe2SkillKinds.Element.Physical);
    }

    private byte[] EmpoweredExplosion((int X, int Y) at, double now) => SpawnObject(ReleasedEffectType,
        new ServerObjectPoe2(ReleasedEffectType, at.X, at.Y, ["Positioned", "BaseEvents", "Animated"], Model: EmpoweredExplosionAo).Blob(), now, EmpoweredExplosionSeconds).Create;

    private IEnumerable<byte[]> KillExplosion((int X, int Y) at, int damage, double now, Poe2SkillKinds.Element element)
    {
        var sent = new List<byte[]>();
        double reach = KillExplosionMetres * AreaCells(10) + AreaSlack;
        for (int i = 0; i < _monsters.Count; i++)
        {
            int hit = i;
            if (!MonsterAlive(i) || !InArea(i, at, reach, now)) continue;
            Provoke(i);
            sent.AddRange(HitWith(element, null, () => DamageMonster(hit, damage, now)));
        }
        return sent;
    }
}
