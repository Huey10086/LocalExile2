namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The omens that act without a currency (CurrencyItems, action toggle_item; the crafting ones are Poe2Crafting's):
/// <list type="bullet">
/// <item>Omen of Resurgence: "fully recover your Life, Mana and Energy Shield when you reach Low Life";</item>
/// <item>Omen of Refreshment: "fully recover your flask and charm charges when you reach Low Life";</item>
/// <item>Omen of Amelioration: "prevent 75% of Experience loss when you die";</item>
/// <item>Omen of Gambling: "your next Gamble purchase will have a 50% chance of costing no Gold and not consuming this
/// Omen" (InstanceSessionPoe2.Shops.cs).</item>
/// </list>
/// Each is spent when it acts, one of its stack, and only then: Low Life is reached when the life falls to it, not while it
/// stays there, and a death without a loss of experience spends no Omen of Amelioration.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string OmenResurgence = "OmenOnLowLifeFullyHeal", OmenRefreshment = "OmenOnLowLifeRecoverCharges", OmenAmelioration = "OmenOnDeathPreventExpLoss",
        OmenGambling = "OmenGambleNoGoldCost";

    /// <summary>The share of a death's experience loss the Omen of Amelioration leaves ("prevent 75%").</summary>
    public const double AmeliorationLeaves = 0.25;

    private bool _lowLifeSeen;

    // One of an active omen's stack goes (null: none is active). The rest of the stack is inactive again (ours: no source says).
    private byte[]? SpendOmen(string id)
    {
        return ActiveOmenEntries().FirstOrDefault(o => o.Type.Id == id || o.Type.Id.EndsWith("/" + id, StringComparison.Ordinal)).Entry is { } omen ? SpendOmen(omen) : null;
    }

    private byte[]? SpendOmen(Poe2Inventory.Entry omen) => omen.Item.StackSize > 1
        ? _mainInventory.Replace(omen.Id, omen.Item with { StackSize = (ushort)(omen.Item.StackSize - 1), Active = false }) : _mainInventory.Take(omen.Id, 1);

    // Each tick of a living player (ChargeSourcesTick).
    private IEnumerable<byte[]> LowLifeOmensTick()
    {
        bool low = PlayerOnLowLife, reached = low && !_lowLifeSeen;
        _lowLifeSeen = low;
        if (!reached) yield break;
        bool spent = false;
        if (SpendOmen(OmenRefreshment) is { } refreshment)
        {
            spent = true;
            yield return refreshment;
            foreach (var change in RefillFlaskCharges()) yield return change;
            _flaskChargeFraction.Clear();
        }
        if (SpendOmen(OmenResurgence) is { } resurgence)
        {
            spent = true;
            yield return resurgence;
            _playerLife = _maximumLife;
            _lowLifeSeen = false;
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
            if (_playerMana < _maximumMana)
            {
                _playerMana = _maximumMana;
                yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
            }
            if (_playerEnergyShield < _maximumEnergyShield)
            {
                _playerEnergyShield = _maximumEnergyShield;
                yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
            }
        }
        if (spent) ItemsChanged();
    }
}
