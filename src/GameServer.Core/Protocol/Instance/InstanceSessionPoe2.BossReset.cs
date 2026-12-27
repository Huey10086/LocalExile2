namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // An attempt number guards script callbacks. Shots that have already left,
    // damage over time and control effects live in independent session tables.
    // Reset only the actors in this encounter. An actor that is recreated must
    // never receive updates addressed to its old client object.
    private IEnumerable<byte[]> ClearAttemptEffects(int i, bool remainsVisible)
    {
        uint id = MonsterId(i);
        _monsterShots.RemoveAll(shot => shot.Monster == i);
        _spellDots.RemoveAll(dot => dot.Monster == i);
        _spellBombs.RemoveAll(bomb => bomb.Monster == i);
        // The next attempt reuses the same roster slot.
        _spellAilments.Remove(i);
        _debuffs.Remove(i);
        _freezeBars.Remove(i);
        _trackedHits.Remove(i);
        _electrocuteBars.Remove(i);
        if (_electrocutedUntil.Remove(i) && remainsVisible)
            yield return InstanceCombatPoe2.StatsUpdate(id, [(IsElectrocutedKey, 0)]);

        if (i < _monsterPoise.Length) _monsterPoise[i] = new();
        if (_heavyStunShown.Remove(id) && remainsVisible)
            yield return InstanceCombatPoe2.StatsUpdate(id, [(StunPoe2.IsHeavyStunnedKey, 0)]);
        if (!remainsVisible)
        {
            ForgetBuffs(id);
            yield break;
        }

        // Preserve permanent actor buffs. Finite instances have scheduled expiry
        // callbacks that check the instance identity before sending a removal.
        foreach (var key in _buffs.Where(pair => pair.Key.Object == id && double.IsFinite(pair.Value.Ends))
            .Select(pair => pair.Key).ToArray())
            foreach (var message in RemoveBuffNow(id, key.Row)) yield return message;
    }
}
