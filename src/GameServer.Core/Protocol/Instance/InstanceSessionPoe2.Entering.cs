namespace GameServer.Core.Protocol.Instance;

// The order of the messages on entering an area. Official server, 28 Dec, 1.0.1 (60 area changes): 0x24, the inventories (0xdf), the
// skill list (0x66), the tree (0x3a), gold (0x2db), waypoints (0x5a), the items (0xde), the player's object, the objects near her, and
// only then enter area (0x23), on whose end the client opens the area and its HUD attaches. The other objects follow.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Enter area (0x23) comes after what the player has and after the objects near her, as recorded.
    /// <c>Game_POE2_ENTER_AREA_LAST=0</c> sends it before the skills, gold, waypoints and all objects, as until 28 Dec 2026.</summary>
    public static bool EnterAreaLast { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ENTER_AREA_LAST") != "0";

    /// <summary>The objects within this many cells of the player are created before enter area. Recorded: of the objects before it the
    /// farthest were mostly 60 to 205 cells away, those that followed at once 137 to 420. Ours: the official server sends no
    /// farther ones until she comes near, this one sends them all after it.</summary>
    public const int EnterAreaReach = 200;

    private List<byte[]> EnterWorldInOrder()
    {
        bool Near(int x, int y) => Distance((x, y), (_player.GridX, _player.GridY)) <= EnterAreaReach;
        List<byte[]> sent =
        [
            .. TownSceneMessages(),
            InstanceProtocolPoe2.SetLocalPlayer(PlayerId),
            [.. InstanceInventoriesPoe2.PlayerDefaults.SelectMany(slot => InstanceInventoriesPoe2.AddInventory(InstanceInventoriesPoe2.InventoryId(slot.Row), slot)),
                .. StashInventories().SelectMany(m => m)],
            .. SkillBarMessages(),
            PassivesMessage(),
            GoldMessage(),
        ];
        if (_quests.Waypoints.Count > 0) sent.Add(WaypointsMessage());
        sent.AddRange([.. EquipmentMessages(), .. ItemMessages(), .. FlaskMessages(), .. GemMessages(), .. StashMessages()]);
        sent.Add(InstanceProtocolPoe2.CreateObject(PlayerId, InstanceEntities.ObjectTypeHash(_objectType), PlayerBlob()));
        // The creation blob has no quest flags: the objects made next find them set.
        if (_questFlags.Count > 0 && _quests.FlagCount > 0) sent.Add(InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags)));

        List<byte[]> far = [];
        List<byte[]> To(int x, int y) => Near(x, y) ? sent : far;
        // One a quest flag opens is created when the flag comes (SetQuestFlags); its id stays reserved.
        for (int i = 0; i < _exits.Count; i++)
            if (_exits[i].StandsClosed || _exits[i].Open(_questFlags, _openers)) To(_exits[i].GridX, _exits[i].GridY).Add(ExitCreated(i));
        if (MonsterTypesMessage() is { } types) sent.Add(types);
        for (int i = 0; i < _monsters.Count; i++)
            if (ShownOnEntering(i)) To(_monsters[i].Object.GridX, _monsters[i].Object.GridY).AddRange(MonsterCreated(i));
        // Before the objects made for them: the monster in an essence crystal (the crystal's data names it), an Expedition's rules (its detonator).
        sent.AddRange([.. PrisonerMessages(), .. ExpeditionRuleset()]);
        // A summoned ally (AppearFlag) only once the character has summoned it; its id stays reserved.
        for (int i = 0; i < _objects.Length; i++)
            if (_objects[i] is var o && o.Present(_questFlags))
                To(o.GridX, o.GridY).Add(InstanceProtocolPoe2.CreateObject(ServerObjectId(i), InstanceEntities.ObjectTypeHash(o.CreationPath), o.Blob()));

        sent.AddRange(
        [
            InstanceProtocolPoe2.EnterArea(StashTabs(), TradeStashTabs(), _talismanForms, PlayerId),
            .. FrameLengthTold(),
            // The Actor's weapon records again (0x324): the client resets them after the creation blob, which greys the weapon's own attack.
            .. EnterWeaponRecords(),
            .. far,
            .. ObjectLinkMessages(),
            .. PrisonerLinks(),
            .. ExpeditionState(),
            .. WoundedManMessages(),
            .. ChestMessages(),
            .. GroundItemMessages(),
            .. LiftExitMessages(),
            .. CheckpointMessages(),
            .. CosmeticMessages(),
            .. GuildEnterMessages(),
        ]);
        return sent;
    }
}
