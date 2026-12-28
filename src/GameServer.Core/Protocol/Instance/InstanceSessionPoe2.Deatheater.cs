namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Deatheater: on entering Stealth with the supported skill the player consumes up to 15 corpses in 5 metres and recovers 1 % of the
/// maximum life and mana for each. Called as the player enters (InstanceSessionPoe2.StealthSupports.cs).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The nearest corpses go first (ours: the data has the number and the radius only).</summary>
    internal List<byte[]> DeatheaterOnStealth(uint skillId, double now)
    {
        if (skillId == 0 || _playerLife <= 0 || GemModifiers(skillId) is not { } m || m.Stat("support_deatheater_consume_up_to_X_corpses_on_entering_stealth") is not (> 0 and var most)) return [];
        var at = Walk.Cell(now);
        double radius = AreaCells(m.Stat("support_deatheater_corpse_search_radius"));
        var eaten = AllCorpses(now).Where(c => Distance(c.Cell, at) <= radius).OrderBy(c => Distance(c.Cell, at)).Take(most).ToList();
        var sent = eaten.SelectMany(c => ConsumeCorpse(c, skillId, now).ToList()).ToList();
        int Share(int maximum, string stat) => (int)((long)maximum * m.Stat(stat) * eaten.Count / 100);
        if (Share(_maximumLife, "support_deatheater_recover_%_maximum_life_per_corpse") is > 0 and var life && _playerLife < _maximumLife)
        {
            _playerLife = Math.Min(_maximumLife, _playerLife + life);
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        }
        if (Share(_maximumMana, "support_deatheater_recover_%_maximum_mana_per_corpse") is > 0 and var mana && _playerMana < _maximumMana)
        {
            _playerMana = Math.Min(_maximumMana, _playerMana + mana);
            sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool));
        }
        return sent;
    }
}
