using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The wounded man's scene and the character's first weapon (<see cref="Poe2WoundedMan"/>). A character that would be given
/// its class's starting weapon while he is still alive in the area gets it from him instead: it falls at him during the
/// scene. <see cref="Poe2WoundedMan.WeaponOwed"/> remembers it until it is picked up, so that a player who leaves before
/// finds it again: on the ground by him, or, in any other area, worn or in the inventory.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private double _sceneUntil = double.NegativeInfinity, _weaponFalls = double.PositiveInfinity;
    private uint? _firstWeapon;

    // An owed weapon given at entry. The entry then saves the items, which ends the debt: left open until some later save,
    // a return to the wounded man took the weapon off the character again.
    private bool _owedWeaponGiven;

    // A scene holds the player, who can neither walk nor act: no damage meanwhile, as the client's buff for it says
    // (BuffDefinitions 6 grace_period, "You can't be damaged": base_cannot_be_damaged, base_deal_no_damage). No file says
    // that the official server puts it on in this scene, and the buff is invisible, so none is sent.
    internal bool InScene(double now) => now < _sceneUntil;

    private int WoundedManIndex => Array.FindIndex(_objects, Poe2WoundedMan.Is);

    // Whether the starting weapon is not given at entry because the wounded man has it. One owed from an earlier visit is
    // given here in an area without him. `items`: the saved ones, null for a character never saved.
    private bool FirstWeaponWaits(IEnumerable<SavedItem>? items)
    {
        if (_startingWeapon is not { } weapon) return false;
        int man = WoundedManIndex;
        bool held = items?.Any(i => i.TypeHash == weapon.Hash) == true;
        if (_questFlags.Contains(Poe2WoundedMan.WeaponOwed))
        {
            if (held)
            {
                WeaponNoLongerOwed();   // picked up, but the flag's own save was lost
                return false;
            }
            if (man >= 0) return true;
            if (items is not null)   // a character never saved gets it as its starting weapon
            {
                if ((_weapon1.Items.Count == 0 && CanWear(Poe2Items.Create(weapon), weapon, Weapon1Row)
                        ? _weapon1.Add(Poe2Items.Create(weapon), weapon.Width, weapon.Height, 1) : null) is { } worn)
                    _equipmentChanges.Add(worn);
                else if (_mainInventory.Add(Poe2Items.Create(weapon), weapon.Width, weapon.Height, 1) is { } carried)
                    _itemChanges.Add(carried);
                else return true;   // no room: still owed
            }
            _owedWeaponGiven = true;
            return false;
        }
        if (items is not null || man < 0 || Poe2WoundedMan.IsDead(_objects[man])) return false;
        _questFlags.Add(Poe2WoundedMan.WeaponOwed);
        _onQuestFlags?.Invoke([.. _questFlags]);
        return true;
    }

    private void WeaponNoLongerOwed()
    {
        _owedWeaponGiven = false;
        if (_questFlags.Remove(Poe2WoundedMan.WeaponOwed)) QuestFlagsChanged();
    }

    // His option's Call(StabSequence, triggerer). His own death plays from his states (SamuelZombieAttackSeen, in place);
    // here the player's part: put at his locator "player" and held in IntroZombieStab.
    private IEnumerable<byte[]> StabSequence(int npc)
    {
        if (npc < 0 || npc >= _objects.Length || !Poe2WoundedMan.Is(_objects[npc])) yield break;
        double now = observationTime;
        CancelAttack(now);
        CutPlayerAction(now);
        var (x, y) = Poe2WoundedMan.PlayerCell(_objects[npc]);
        if (_walkable?.Invoke(x, y) != false)
        {
            Walk.Place(x, y, now);
            yield return InstanceMovementPoe2.Teleport(PlayerId, x, y);
        }
        _sceneUntil = now + Poe2WoundedMan.HoldSeconds;
        HoldWalk(now);
        yield return StunPoe2.ActorAnimation(PlayerId, (float)Poe2WoundedMan.HoldSeconds, Poe2WoundedMan.StabAnimation);
        _weaponFalls = now + Poe2WoundedMan.WeaponDropSeconds;
        if (Poe2WoundedMan.Speaks) yield return InstanceNpcsPoe2.TextAudio(ServerObjectId(npc), Poe2WoundedMan.NpcRow, Poe2WoundedMan.StabLine);
        if (Poe2WoundedMan.Words && _quests.FlagRow(Poe2WoundedMan.DyingWords) is not null)
            DelayFlags([(Poe2WoundedMan.DyingWords, Poe2WoundedMan.DyingWordsSeconds)], now);
    }

    private IEnumerable<byte[]> WoundedManTick(double now)
    {
        if (now < _weaponFalls) return [];
        _weaponFalls = double.PositiveInfinity;
        IEnumerable<byte[]> words = Poe2WoundedMan.Speaks && WoundedManIndex is >= 0 and var man
            ? [InstanceNpcsPoe2.TextAudio(ServerObjectId(man), Poe2WoundedMan.NpcRow, Poe2WoundedMan.LastLine, Poe2WoundedMan.LastLineDelayMs)] : [];
        return [.. DropFirstWeapon(falls: true), .. words];
    }

    // On entry he is dead already and the weapon was left there.
    private IEnumerable<byte[]> WoundedManMessages() =>
        WoundedManIndex is >= 0 and var man && Poe2WoundedMan.IsDead(_objects[man]) ? DropFirstWeapon(falls: false) : [];

    private IEnumerable<byte[]> DropFirstWeapon(bool falls)
    {
        int man = WoundedManIndex;
        if (man < 0 || _firstWeapon is not null || _startingWeapon is not { } weapon || !_questFlags.Contains(Poe2WoundedMan.WeaponOwed)) yield break;
        var ground = new WorldItemObjectPoe2(_objects[man].GridX, _objects[man].GridY, Poe2Items.Create(weapon));
        uint id = _nextItemId++;
        (_groundItems[id], _firstWeapon) = (ground, id);
        foreach (var m in GroundItemMessage(id, ground, falls)) yield return m;
    }

    // Saved with the item (ItemTaken).
    private void FirstWeaponTaken(uint item)
    {
        if (item == _firstWeapon) WeaponNoLongerOwed();
    }
}
