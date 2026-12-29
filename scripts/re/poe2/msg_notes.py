"""Hand-decoded facts about the PoE2 instance messages, for msg_catalogue.py (Agents/docs/poe2-client-messages.md).

CS: C→S messages by **wire** id (the client's numbering; code ids are wire − 3 from wire 0x2f4 up). Keys:
- name: PascalCase name (the code's, where it has one);
- layout: the fields after the u16 id, in words, for the doc (a straight writer's own signature is used without it);
- frame: the framing layout for Poe2ClientLayouts (C#), only where the writer branches or loops (see Poe2ClientLayouts:
  `name:type` tokens, types u8 u16 u32 u64 i32 bN wstr wstr8 str str8 cu, groups n8(…) n16(…) nc(…), conditions on the
  last u8 read: ?&M(…) ?!&M(…) ?=V(…) ?nz(…)); "custom" when a handler of its own frames it;
- action: what sends it (UI, input, automatic), with addresses;
- answer: what the client expects back (an S→C id, or none and why);
- live: how many were seen in the logs (wave 87 / 108 counts);
- status: the server's handling, starting with Handled / Recorded / Ignored / Not handled.

SC: S→C messages by wire id: name, and what the server does (sent by …).
"""

CS = {
    0x016: dict(name='Chat', layout='u8 route, wstr line', live=369, status='Handled (/points, guild commands; other lines ignored)'),
    0x017: dict(name='ChatCommand', layout="u8 route, u8 command (Commands row + 1), wstr argument (at most 300 characters, 1000 for `0x36`); sent by the chat box's matcher `0x14211cc30` for a Commands row with SendsGenericCommandPacket, and by `0x14211e270`", status="Handled (wave 108): command 9 DestroyCursorItem (the town popup's Destroy, or `/destroy`) removes the cursor item; the other commands (/played, /age, /remaining, /deaths, /whois, /itemlevel …) are read and get no answer"),
    0x01c: dict(name='Heartbeat', layout='u8 route, u32 (changes every send)', live=173833, status='Answered at once (`Game_POE2_HEARTBEAT_ANSWER`, on; see "The heartbeat\'s answer") (every 100 ms; not catalogued: built outside the send helper)'),
    0x02a: dict(name='GridPickUp', layout='u8 route, u32 inventory, u32 item', live=172, status='Handled (wave 31)'),
    0x02b: dict(name='DropHeldItem', layout="u8 route (the click outside the panels `0x140171a00`; the gem warning's Drop `0x14019d020`)", live=9, status="Handled (wave 108): the cursor item onto the ground at the player's cell; refused in a town"),
    0x02c: dict(name='GridPlace', layout='u8 route, u32 inventory, u32 x, u32 y, u8, u8, u8', live=105, status='Handled (wave 31)'),
    0x038: dict(name='Place', layout='u8 route, u32 inventory, u32 x, u32 y, 4 × u8', status='Handled (wave 31)'),
    0x039: dict(name='PickUp', layout='u8 route, u32 inventory, u32 item, u32, 3 × u8', status='Handled (wave 31)'),
    0x03c: dict(name='AllocatePassive', layout='see InstancePassivesPoe2; byte 5 the weapon set (0 the main tree, 1 / 2 set I / II), byte 8 an override node (wave 101)', live=2, status='Handled (wave 28; the weapon set with `Game_POE2_PASSIVE_RULES=1`, wave 101)'),
    0x03e: dict(name='RefundPassive', layout='see InstancePassivesPoe2; the last byte is the override flag, no weapon set byte (wave 101)', status='Handled (wave 28)'),
    0x041: dict(name='AscendancyChoice', layout='u8 route, u8 the Ascendancy row (row pointer / 165; by the string "AscendancyChoiceResponse", class `0x14339fd58`); a row with a BaseAscendancy goes another way (`0x1421221a0`)', status='Framed at 4 bytes; handled with `Game_POE2_ASCENDANCY=1` (wave 101, not seen live)'),
    0x046: dict(name='AllocateAtlasPassive', layout="u8 route, u16 BE node, u16 BE chosen option or 0; the apply loop's mode 1, the Atlas tree, sent to the `[+0x1b0]` connection (route `+0x3a54`) (BUILD-07)", status='Read and logged (wave 101)'),
    0x047: dict(name='RefundAtlasPassive', layout='u8 route, u16 BE node; mode 1 as `0x46`, a refund (BUILD-07)', status='Read and logged (wave 101)'),
    0x048: dict(name='ResetAtlasPassives', layout="u8 route; on 1.0 (wire `0x4d`, `0x140b58400`) sent to the `[+0x1b0]` connection from the Atlas tab. Until BUILD-07 taken for the character's, `0x3f`", status='Read and logged (BUILD-07)'),
    0x05b: dict(name='WaypointTravel', layout='u8 route, u16 area, u32, u8', live=2, status='Handled (wave 27; from a town, any of its connections with Game_POE2_LATER_ACTS=1, wave 90)'),
    0x05c: dict(name='SetSkillSlot', layout='u8 route, u8 slot, u32 skill', live=13, status='Handled (wave 21)'),
    0x05f: dict(name='CutGem', layout="u8 route, u32 gem key, u32 the uncut gem's inventory (`1` main, `0x800`+ a stash tab), u32 item", live=1, status='Handled (wave 30; from a stash tab too: live `005F 00 900D0738 00000800 00000005`)'),
    0x060: dict(name='CutGemIntoSlot', layout='u8 route, 4 × u32, u8', live=2, status='Handled (wave 30)'),
    0x062: dict(name='InputMode', layout='u8 route, u8 mode, then u32, u32 for mode 2, or one u32 for mode 3', live=210, status='Ignored (wave 87: framed by mode)'),
    0x063: dict(name='DirectionMove', layout='u8 route, compact ints, u8', live=4941, status='Handled (wave 12)'),
    0x06c: dict(name='Resurrect', layout="u8 = the game object's `+0x181` (set before the click, not by the button), u8 0; the death panel `0x1403b42f0`'s button `+0x348` (wave 107)", live=16, status='Handled (wave 23)'),
    0x070: dict(name='UseItem', layout='u8 route, u32 inventory, u32 item', status='Handled (flasks wave 32, quest items wave 50)'),
    0x07a: dict(name='Salvage', layout="u8 route, u32 BE inventory (the grid's `+0x6f0`), u32 BE item; sent by a grid click while the Salvage Bench's cursor mode `0xd` is on (class `0x1434fb8a0`, writer `0x141f473a0`)", status='Framed at 11 bytes; handled (`Game_POE2_BENCHES`, on by default on 1.0; wave 106)'),
    0x08c: dict(name='UseFlaskSlot', layout='u8 route, u32 flask bar slot', live=15, status='Handled (build 26744644 flask keys)'),
    0x08f: dict(name='UseItemOn', layout='u8 route, 4 × u32', live=27, status='Handled (currency, waves 39, 72)'),
    0x099: dict(name='GridStackPickUp', layout="u8 route, u32 inventory, u32 item, u32 count, 3 × u8 (the grid's left click `0x140456dd0` sends it for any item with a Stack component, the count min(stack, the type's Stack maximum); the split window the count chosen)", status='Handled: takes the count, at most one stack of the item\'s size ("Special stash tabs", `Game_POE2_TAB_STACKS`)'),
    0x09a: dict(name='AreaGenerated', layout='u8 route, u32 tile hash, u32 doodad hash', live=143, status='Handled (enters the world)'),
    0x0a0: dict(name='MapDeviceTalk', layout='u8 route, u8, u32 device object (WorldScreen::RequestMapDeviceTalk lambda `0x140bf7310`; also `0x140bb1190`)', status='Not handled (wave 105: decoded statically, not framed)'),
    0x0a1: dict(name='ChooseTalk', layout='u8 route, u8 option', live=20, status='Handled (wave 27)'),
    0x0a4: dict(name='CloseTalk', layout='u8 route', live=21, status='Handled (wave 27)'),
    0x0a9: dict(name='Buy', layout='u8 route, u32 item, u32 inventory, u8 x, u8 y, u8, u8, compact uint', live=2, status="Handled (waves 41, 71); with the reward window open, assumed to be the pick of a choice (wave 102, PoE1's; not seen live)"),
    0x0aa: dict(name='ShopOther', layout='u8 route, 4 × u32, u8, u8', status='Handled (framed)'),
    0x0ad: dict(name='CtrlClickSell', layout='u8 route, u32 item, u8', live=3, status='Handled (wave 52); on a reward window choice, its pick (wave 102, assumed)'),
    0x0ae: dict(name='SellHeld', layout='u8 route', live=16, status='Handled (wave 44)'),
    0x0bc: dict(name='EnterUiState', layout='u8 route, u8, u8 (three builders: panels 0x140ae4264, 0x140b2660a, local player 0x142120490)', live=143, status='Ignored (sent on entering)'),
    0x0d0: dict(name='CreateTownPortal', layout='u8 route (the HUD\'s "Create a Portal to Town"; not sent while the player\'s `+0x8c08` is set or its stat `disable_player_portals` is not 0; input action 0x42 in `0x14016ff10`, the controller menu `0x140176950`)', live=5, status='Handled ("Town portal": the BasicTownPortal cast `0x1c8` skill `0x20009759`, the portal, S→C `0xb2`; `+0x8c08` is an input lock set by S→C `0x96`, not by the cast, so presses during the cast arrive and the server ignores them until its `lock_cancelling` ends, 2.21 s)'),
    0x0d2: dict(name='TradeAnswer', layout='u8 route, u32, u8', live=4, status='Handled (wave 44)'),
    0x0d3: dict(name='TradeOffer', layout='u8 route, u32, u32, u16, 4 × u8', status='Handled (wave 44)'),
    0x0d4: dict(name='TradeMove', layout='u8 route, u32, u32, u8, u8', status='Handled (wave 44)'),
    0x0d6: dict(name='TradeMoveAll', layout='u8 route, u32, u32, u8, u8', status='Handled (wave 44)'),
    0x0d7: dict(name='TradeAccept', layout='u8 route, ...', status='Handled (wave 44)'),
    0x0d8: dict(name='TradeUnaccept', layout='u8 route, u16', status='Handled (wave 44)'),
    0x0e7: dict(name='RequestStashTab', layout='u8 route, u8 kind, u16 tab', live=10, status='Handled (wave 47); a Map / Unique sub-stash record\'s is answered with S→C `0xe8` ("Special stash tabs")'),
    0x0ec: dict(name='StashTabOrder', layout='u8 route, u8 kind, u8 n, n × (u16 tab, u16 position)', live=38, status='Recorded (wave 87; per session, not saved)'),
    0x0ed: dict(name='RenameStashTab', layout='u8 route, u8 kind, u16 tab, wstr', live=8, status='Handled (wave 57)'),
    0x0ee: dict(name='ColourStashTab', layout='u8 route, u8 kind, u16 tab, u32 colour', status='Handled (wave 57)'),
    0x0f1: dict(name='MoveStashTab', layout='u8 route, u8 kind, u16 tab, u16 folder', live=13, status='Handled (stash folders)'),
    0x0f8: dict(name='AtlasTraverse', layout="u8 route, i32 x, i32 y (a node's Location; the Traverse button of its popup on the Atlas panel, 1.0 `0x140dc9dc0`)", status='Handled with `Game_POE2_ENDGAME=1`: refused with a chat line, nothing opened or spent (WORLD-10, not seen live)'),
    0x0fe: dict(name='SwapWeaponSet', layout='u8 route, u8 set', live=1, status='Handled'),
    0x101: dict(name='QuickDeposit', layout='see InstanceStashPoe2; its raw u64 is the Map page shown (sub-stash key)', live=7, status='Handled (wave 52; sub-stashes)'),
    0x102: dict(name='QuickDepositAffinity', layout='see InstanceStashPoe2', status='Handled (wave 52)'),
    0x106: dict(name='QuickWithdraw', layout='see InstanceStashPoe2', live=2, status='Handled (wave 52)'),
    0x107: dict(name='CtrlClickMapDevice', layout='u8 route, u32, 4 × u8, u32', status='Not handled (no map device)'),
    0x10a: dict(name='CtrlClickThreeToOne', layout='u8 route, u8 from-output, u8 from-main, u32 BE item (0,1 from the main inventory, 0,0 from the input, 1,0 from the output; class `0x1434fbb30`), with the Forgemaster\'s Bench open', status='Handled (poe2-crafting-systems.md)'),
    0x10b: dict(name='CtrlClickDivinationTrade', layout='u8 route, u32, u8, u8', status='Not handled'),
    0x137: dict(name='ChallengesPanel', layout='u8 route, u8', live=4, status='Ignored ("challenges_panel")'),
    0x13d: dict(name='ChatReady', layout='u8 route', live=78, status='Ignored (chat setup 0x141016430, on entering)'),
    0x140: dict(name='ShopPurchase', layout='u8 route, wstr, wstr, u32, u8', live=3, status='Handled (wave 56)'),
    0x143: dict(name='CaravanStop', layout='u8 route, u8 CaravanStops row (StopCaravanTown, from the World panel in the Act 2 caravan)', status='Handled when Game_POE2_LATER_ACTS=1 (wave 90; not seen live)'),
    0x144: dict(name='ShopBalanceRequest', layout='u8 route', live=7, status='Handled (wave 56)'),
    0x145: dict(name='ShopPackagePrices', layout='u8 route, wstr, wstr', status='Not handled (Steam checkout)'),
    0x14c: dict(name='JoinChatChannel', layout='u8 route, u16 channel (0xffff any), u8 kind (0 global, 1 trade), u8, u8', live=156, status='Ignored (wave 87)'),
    0x15b: dict(name='ShopPointPackages', layout='u8 route', live=20, status='Ignored (wave 87; Steam checkout)'),
    0x160: dict(name='GuildCreate', layout='u8 route, wstr', live=3, status='Handled when Game_POE2_GUILDS=1 (wave 60)'),
    0x161: dict(name='GuildInvite', layout='u8 route, wstr', status='Handled when Game_POE2_GUILDS=1'),
    0x162: dict(name='GuildAcceptInvite', layout='u8 route, u16', status='Handled when Game_POE2_GUILDS=1'),
    0x163: dict(name='GuildDeclineInvite', layout='u8 route, u16', status='Handled when Game_POE2_GUILDS=1'),
    0x165: dict(name='GuildRemoveMember', layout='u8 route, wstr', status='Handled when Game_POE2_GUILDS=1'),
    0x16d: dict(name='GuildSetStatus', layout='u8 route, wstr', status='Handled when Game_POE2_GUILDS=1'),
    0x16e: dict(name='GuildRename', layout='u8 route, wstr', status='Handled when Game_POE2_GUILDS=1'),
    0x16f: dict(name='Guild0x16f', layout='u8 route, wstr', status='Handled when Game_POE2_GUILDS=1'),
    0x173: dict(name='ExitToCharacterSelect', layout='u8 route ("FourLogOut")', live=1, status='Handled (wave 87: the connection is closed; Game_POE2_EXIT_TO_SELECT=0 turns it off)'),
    0x178: dict(name='TargetLock', layout='u8 route, u8 flags, [u32 object unless flags bit 0]', live=16, status='Ignored (wave 87)'),
    0x17a: dict(name='AreaAudioReady', layout='u8 route (act environment / vocal sounds loader)', live=143, status='Ignored (on entering)'),
    0x18d: dict(name='EndgamePinPath', layout='u8 route, a list of Atlas Locations (WorldMapEndgamePage::SelectEndGamePin, its multi-pin mode `+0x61f`)', status='Not handled (wave 105)'),
    0x1a5: dict(name='UseSkill', layout='u8 route, u32 skill, u16 flags, ... target or cell', live=1700, status='Handled (wave 21 on; the dodge roll `0x103` answered with its `0x1c8`, PORTING-POE2.md "Dodge roll"; the interact action `0x2000c266` on the healing well since "The healing well")'),
    0x1a6: dict(name='UseSkillAt', layout='u8 route, i32 x, i32 y (absolute cell), u32 skill; the input action `0x1401863a0` sends it instead of `0x1a5` when its byte `+0x211` has bit 0 (vtable `0x1434fb6c8`)', status='Handled (wave 84: framed at 15 bytes, taken as a re-aim of the held skill; not seen live)'),
    0x1a7: dict(name='UseSkillOnObject', layout='u8 route, u32 object, u32 skill (vtable `0x1434fb8a0`); the object branch of the same input action', status='Handled (wave 84: framed at 11 bytes, taken as a re-aim onto the object; not seen live)'),
    0x1a8: dict(name='Aim', layout='u8 route, i32 dx, i32 dy, u32 skill', live=3193, status="Handled (re-aim of a held use; the dodge roll's are ignored: its action's `+0x128` is a no-op)"),
    0x1a9: dict(name='AimAtCell', layout='u8 route, i32 x, i32 y, u32 skill (absolute cell)', status="Handled (framed by wave 87; wave 84's hold handler takes it as the relative 0x1a8)"),
    0x1aa: dict(name='AimAtObject', layout='u8 route, u32 object, u32 skill', live=19, status="Handled (framed by wave 87; wave 84's hold handler: the hold goes on at the monster, also through a heavy stun; with `Game_POE2_HELD_RETARGET=1` answered with S→C `0x1cb`, see below)"),
    0x1ac: dict(name='ReleaseHeld', layout='u8 route', live=1643, status='Handled'),
    0x1ad: dict(name='ReleaseSkillKey', layout='u8 route, u32 skill, u8', live=15, status="Handled (sprint, wave 43; a held skill's key, wave 84)"),
    0x1bb: dict(name='AsyncTradeSetPrice', layout='u8 route, u32 BE inventory, u32 BE item (bit 31: a note follows), wstr note (written always; writer `0x141f51ef0` jumps to `0x141d08330`)', status="Handled (wave 109: the price on a Merchant's tab item or the held item)"),
    0x1bc: dict(name='AsyncTradePriceAndMove', layout='u8 route, u8 (source inventory +0x144 = 0x61), u32 BE item, wstr note, u32 BE tab inventory, u8 x, u8 y (writer `0x141f521e0`)', status="Handled (wave 109: a main inventory item priced into a Merchant's tab)"),
    0x1ff: dict(name='PauseRequest', layout='u8 route, u8', live=153, status='Handled'),
    0x200: dict(name='FriendRequestAnswer', layout='u8 route, wstr account, u8, u8 ("FourSocialFriendAccept")', live=3, status='Ignored (wave 87)'),
    0x20b: dict(name='Shop0x20b', layout='u8 route, u32 (shop window 0x1408b2be0)', live=2, status='Ignored (wave 87)'),
    0x20d: dict(name='Shop0x20d', layout='u8 route, u32', live=2, status='Ignored (wave 87)'),
    0x211: dict(name='Shop0x211', layout='u8 route, u32', live=2, status='Ignored (wave 87)'),
    0x221: dict(name='LoadingDone', layout='u8 route', live=142, status='Handled (the loading screen is gone: HoldMonsters)'),
    0x225: dict(name='ShopListsRequest', layout='u8 route, u8', live=7, status='Handled (wave 56)'),
    0x22c: dict(name='PickCosmetic', layout='u8 route, u8, u32, u8', live=1, status='Handled (wave 56)'),
    0x23a: dict(name='MysteryBoxOpen', layout='u8 route, u32', live=1, status='Handled (wave 58)'),
    0x23d: dict(name='TutorialDone', layout='u8 route, u8 code', live=109, status='Handled'),
    0x2e6: dict(name='InputToggle', layout='u8 route, u8 on (input state +0x420)', live=16, status="Handled (the dodge roll's key: sent before the roll's `0x1a5` and after its `0x1ac`; its release ends the sprint's hold, `InstanceSessionPoe2.Sprint.cs`)"),
    0x2e8: dict(name='SprintContinuesWithMove', layout='u8 route, u8 on (option "sprint_continues_with_move_input")', live=143, status='Recorded (wave 87: a released dodge key keeps a sprint while walking)'),
    0x2f0: dict(name='EndgamePinSelectOther', layout="u8 route, i32 x, i32 y (an Atlas pin's Location; SelectEndGamePin mode `+0x621`, sent on another connection)", status='Not handled (wave 105)'),
    0x31f: dict(name='CrossplaySetting', layout='u8 route, u8 allowed (option "crossplay_disabled", negated)', status='Ignored (wave 87)'),
    0x321: dict(name='ClientErrorReport', layout='u8 route, u16 n, n ASCII ("Buffer Underflow")', live=5, status='Handled (wave 87: logged)'),
    0x354: dict(name='CheckpointListRequest', layout='u8 route', live=286, status='Handled: answered with the checkpoint list, S→C wire `0x355` (wave 86 follow-up)'),
    0x356: dict(name='CheckpointTravel', layout="u8 route, u8 the area map node's number (0 the waypoint, checkpoints 1 and up)", status='Handled: travel beside it (wave 86 follow-up, not seen live)'),
    0x358: dict(name='Leaving', layout='u8 route, u16 BE n, n bytes: u16 6 and the 0x360-byte client report (struct `0x1411ece60`; writer slot 1 `0x141f56400`); 871 bytes live', live=96, status='Handled (framed whole by wave 108; the report is not read)'),
    0x35a: dict(name='AreaReady', layout='u8 route', live=143, status='Ignored (on entering)'),
    0x35e: dict(name='EndgameBlockAction', layout='u8 route, u64 0, u8 index (WorldMapEndgamePage::CreateBlockUIElements lambda_10 `0x140bf9340`; 0x10 without a choice)', status='Not handled (wave 105)'),
    0x362: dict(name='ShopEventLog', layout="u8 route, u16 BE n, n event bytes (the shop's buttons append one byte each; event `0x28` sends; writer slot 1 `0x141f56bd0`)", live=3, status='Ignored (wave 108: framed; the builder waits for nothing)'),
    0x364: dict(name='AllocateGenesisPassive', layout="u8 route, u16 BE node, u16 BE chosen option or 0 (class `0x1434fc540`, as `0x46`; the apply loop's mode 2, the Genesis Tree, route `+0x181`)", status='Framed (wave 93), read and logged (wave 101)'),
    0x365: dict(name='RefundGenesisPassive', layout='u8 route, u16 BE node (class `0x1434fb5e8`, as `0x47`; mode 2, a refund)', status='Framed (wave 93), read and logged (wave 101)'),
    0x368: dict(name='EndgamePinSelect', layout="u8 route, i32 x, i32 y (an Atlas pin's Location; SelectEndGamePin mode `+0x620`)", status='Not handled (wave 105)'),
    0x371: dict(name='CloseUi', layout='u8 route, u8 the `0x98` kind of the window closed (`0x47` the Salvage Bench; writer `0x1415ecae0`)', status='Framed at 4 bytes; handled (`Game_POE2_BENCHES`, on by default on 1.0; wave 106; `CloseUiId` is code `0x36e`)'),
}

SC = {
}

# Framing layouts of the writers that branch, loop or call another serialiser, read from each writer by hand (wave 110;
# writer addresses in the catalogue). Types: u8 u16 u32 u64 (big-endian), bN N raw bytes, wstr (u16 BE n + n UTF-16
# units), wstr8 (u8 n + n units), str (u16 BE n + n bytes), str8 (u8 n + n bytes), cu (a compact int, 1-5 bytes by its
# first byte); n8(…) / n16(…) / nc(…) a count (u8, u16 BE, compact) then that many groups; ?=V(…) ?nz(…) ?&M(…) ?!&M(…)
# a group read only when the last u8 read at the same level equals V / is not 0 / has bits M / has none of them.
# "custom": a handler of its own frames it (Split's special cases). A `name:` before a type only documents it.
FRAMES = {
    0x016: 'custom',                                                         # Chat: InstanceShopPoe2.ChatLength
    0x017: 'route:u8 command:u8 argument:wstr',                              # 0x141f464a0
    0x01c: 'route:u8 u32',                                                   # the heartbeat, built outside the send helper (live)
    0x02a: 'route:u8 inventory:u32 item:u32 u8 u8 u8',                       # 0x141f57ee0 (the first u32 merges the stream's pending bits)
    0x035: 'route:u8 kind:u8 ?=0(u32 u32 u32) ?=1(u32 u32)',                 # 0x141f45330
    0x055: 'route:u8 u32 u32 u8 u8 u8',                                      # 0x141f57aa0, as 0x2a
    0x062: 'route:u8 mode:u8 ?=2(u32 u32) ?=3(u32)',                         # 0x141f48d70
    0x063: 'route:u8 dx:cu dy:cu x:cu y:cu flag:u8',                         # 0x141f48fa0, compact signed ints
    0x067: 'route:u8 u32 u8 b5 u8 ?nz(u8) u8 ?nz(u8) u8 u8 u8 u8 b24 b24',   # 0x141f48370
    0x09d: 'route:u8 account:wstr u8 u8',                                    # 0x141f4b310
    0x09f: 'route:u8 wstr wstr',                                             # 0x141f4b500
    0x0a9: 'route:u8 item:u32 inventory:u32 x:u8 y:u8 u8 flags:u8 count:cu',  # 0x141f4bba0 (flags: bit 0 +0x27, bit 1 +0x28)
    0x0ab: 'route:u8 u32 u32 u8 flags:u8 count:cu u8 u8',                    # 0x141f4be70
    0x0ec: 'route:u8 kind:u8 n8(tab:u16 position:u16)',                      # 0x141f4caf0
    0x0ed: 'route:u8 kind:u8 tab:u16 sub:u64 name:wstr',                     # 0x141f4cec0
    0x0f3: 'route:u8 u8 wstr n16(u16)',                                      # 0x141f4da10 → 0x141f5b990
    0x0f4: 'route:u8 u8 u16 n8(u8 u8)',                                      # 0x141f4dc60
    0x102: 'route:u8 item:u32 u8 u8 u8 n8(tab:u16 u8)',                      # 0x141f4e5c0
    0x103: 'route:u8 u8 u16 u32',                                            # 0x141f4ea20 → 0x141f5bd90
    0x135: 'route:u8 b32 u8 u8 wstr wstr',                                   # 0x141f4fe80
    0x146: 'route:u8 str str str str',                                       # 0x141f50860
    0x150: 'route:u8 str str str str',                                       # 0x141f50860
    0x154: 'route:u8 str str str str str',                                   # 0x141f50eb0
    0x15a: 'route:u8 str str str',                                           # 0x141f51270
    0x178: 'route:u8 flags:u8 ?!&1(object:u32)',                             # 0x141f51680
    0x18d: 'route:u8 nc(x:u32 y:u32)',                                       # 0x141f54280
    0x1a5: 'custom',                                                         # UseSkill: InstanceSkillsPoe2.ReadUseSkill (writer tail 0x141edc480)
    0x1bb: 'route:u8 inventory:u32 item:u32 note:wstr',                      # 0x141f51ef0
    0x1bc: 'route:u8 u8 item:u32 note:wstr tab:u32 x:u8 y:u8',               # 0x141f521e0
    0x213: 'route:u8 u32 nc(u8)',                                            # 0x1408700a0
    0x215: 'route:u8 u32 nc(u8) str',                                        # 0x1408a5670
    0x217: 'route:u8 u32 str',                                               # 0x1408a5870
    0x219: 'route:u8 u32 str u8',                                            # 0x1408a5a60
    0x21b: 'route:u8 u32 str u8',                                            # 0x1408a5a60
    0x21d: 'route:u8 u32 u64',                                               # 0x1408a5ed0
    0x23c: 'route:u8 u32 u32 u32 wstr8',                                     # 0x141f52df0 → 0x141f5d360
    0x240: 'route:u8 u32 u8',                                                # 0x141f53330 (an index or 0xff)
    0x244: 'route:u8 u16 u16 u8 n16(u32 u16 u16 u16 u8)',                    # 0x141f53620 → 0x141f5c320
    0x2a2: 'route:u8 u32 n16(u32)',                                          # 0x141f53e70 → 0x141f5b850
    0x2b6: 'route:u8 str str',                                               # 0x141f54030
    0x2c4: 'route:u8 n8(u8) n8(u8) u8 u8',                                   # 0x141f54770
    0x304: 'route:u8 u32 u16 str',                                           # 0x141f58610 → 0x141f5be80
    0x306: 'route:u8 n8(u32)',                                               # 0x141f55b40
    0x313: 'route:u8 u16 str',                                               # 0x141f58320 (not sent when its count is 0)
    0x321: 'route:u8 text:str',                                              # 0x141f558b0
    0x326: 'route:u8 u8 u8',                                                 # 0x141f56210 (an index or 0xff)
    0x358: 'route:u8 report:str',                                            # 0x141f56400
    0x35c: 'route:u8 u32 u32 u8 str8',                                       # 0x141f567b0
    0x362: 'route:u8 events:str',                                            # 0x141f56bd0
}

# Wave 110's decoding of the messages that had no name (by builder, strings, table rows; PORTING-POE2.md, wave 110).
# Merged into CS below; "answer" is what the client waits for ("none": no pending flag, it updates its own state).
IGN = 'Ignored (framed from the catalogue; no handler)'
MORE = {
    0x00e: dict(name='InstanceHello', layout='u64 digest, u32 time, u32 (connection +0x2108 → +0x50), u32 0, u8 (no route)', action='the instance connection `0x14212f1b0`, after 0x0f', answer='S→C 0x11 (the opening)', status='Handled by the Gateway\'s plaintext opening'),
    0x00f: dict(name='InstanceTicket', layout='u32 ticket (connection +0x2108 → +0x54; no route)', action='the instance connection `0x14212f1b0`, first message', answer='S→C 0x11', status='Handled by the Gateway\'s plaintext opening'),
    0x012: dict(name='ChatLinkItem', layout='u8 route, u32 a, u32 b, u8 index, u8', action='`0x1401cac50`: an item linked in a chat line (variant 0, through `0x14211c790`), before its 0x16', answer='none', status=IGN),
    0x013: dict(name='SetMtxPreference', layout='u8 route, u32 record (0 none)', action='the MTX panel `0x1406e9c80` (MTXTypeGameSpecific), `0x140942ca0`, `0x140942d10`', answer='none', status=IGN),
    0x014: dict(name='ChatLinkObject', layout='u8 route, u32 id, u8 index, u8', action='`0x1401cac50`, a chat line link of variant 1', answer='none', status=IGN),
    0x015: dict(name='ChatLinkOther', layout='u8 route, u32 id, u8 index', action='`0x1401cac50`, a chat line link of another variant', answer='none', status=IGN),
    0x01b: dict(name='Disconnecting', layout='u8 route, u8 (0 quit)', action='`0x14212edb0` / `0x14100c9b0` before closing the socket; `0x140f7f250` sends 1 without closing', answer='none', status=IGN + '; the socket closes'),
    0x026: dict(name='SkillOnObjectAlt', layout='u8 route, u32 object, u32 skill, u16 action sequence, u16 flags', action='slot 2 of vtable `0x1433ba318` (`0x1416fd930`), sets player +0x7662 like 0x1a6', answer='the action (as 0x1a5), not traced', status=IGN),
    0x027: dict(name='SkillAtCellAlt', layout='u8 route, u32 x, u32 y, u32 skill, u16, u16', action='as 0x26 without a target object', answer='as 0x1a6, not traced', status=IGN),
    0x02d: dict(name='PassiveTreeAction', layout='u8 route, u8 tree, u16 node, u64, u32, u32', action='`0x14211ebe0` from the tree UIs `0x140ce1680`, `0x140cfcfd0` (PassivesHighlight); meaning not settled', status=IGN),
    0x035: dict(name='GamepadSocketItem', layout='u8 route, u8 kind, kind 0: 3 × u32 (grid inventory, item, u32), kind 1: 2 × u32', action='the gamepad inventory `0x140449810` / `0x14044ead0`', status=IGN),
    0x03f: dict(name='RefundAllPassives', layout='u8 route', action="`0x142122130` (1.0: wire `0x44`, `0x1424f7f10`), the character tab's reset (BUILD-07, read from the client's code, not seen live)", status='Handled (wave 28, as `0x48`)'),
    0x040: dict(name='AscendancyChoiceBase', layout='u8 route, u8 Ascendancy row (pointer / 0x1a0)', action='`0x1421221a0` ("AscendancyChoiceResponse"): the BaseAscendancy branch of 0x41', answer='as 0x41', status=IGN),
    0x04b: dict(name='AtlasNodeSelect', layout='u8 route, u16 node', action='`0x140c4a350` / `0x140c4a410`, on the second connection', status=IGN),
    0x04c: dict(name='AtlasKeystone', layout='u8 route, u8', action='the Atlas keystones menu `0x140c36640` ("AtlasKeystonesMenuTitle"), `0x140c16150`, `0x140c38b20`', status=IGN),
    0x055: dict(name='GridItemAction', layout='u8 route, u32 inventory, u32 item (3 flag bits merged by the bit writer), u8, u8, u8', action='`0x14211ec70` from the grids `0x14047c650`, `0x140485950`, `0x1417aec60`; meaning not settled', status=IGN),
    0x058: dict(name='SkillUi58', layout='u8 route, u16', action='slot 2 of vtable `0x142fc03a8` (`0x140332320`)', status=IGN),
    0x059: dict(name='Cs059', layout='u8 route, u32, u32', action='`0x14026c870`; meaning not settled', status=IGN),
    0x05d: dict(name='ConsoleSkillBind', layout='u8 route, u8 slot', action='`0x1402e1be0` ("ConsoleSkillBind1")', answer='none', status=IGN),
    0x326: dict(name='ChooseTalismanForm', layout='u8 route, u8 weapon set, u8 CharacterShapeShiftBasicSkills row; wire `0x351` on 1.0.1 (`0x14250e620`), the bear, wolf and wyvern buttons of a weapon set', action='`0x1421247b0`', status="Handled (the talisman's basic attack; saved)"),
    0x05e: dict(name='GamepadTargetingSetting', layout='u8 route, u16', action='`0x142122b80`; kept at player +0x7b34', answer='none', status=IGN),
    0x061: dict(name='CutGemAlt', layout='u8 route, 5 × u32, u8, u8', action='`0x142122dd0` from the gem cutting `0x140a50190`, `0x140dd6570`', answer='as 0x5f', status=IGN),
    0x067: dict(name='SkillConfig', layout='u8 route, u32, u8, 5 bytes, u8 a, [u8 if a], u8 b, [u8 if b], 4 × u8, 24 bytes, 24 bytes', action='`0x1421225c0`–`0x1421229d0`, the skill menu ("SkillMenuReservationActivate" / "Deactivate"); the last three of the 4 × u8 switch a persistent skill per weapon set', status='The switch is handled (`SwitchPersistent`; [Spirit](poe2-gem-mechanics.md)), the rest ignored'),
    0x068: dict(name='RebindHud', layout='u8 route', action='`0x1402dfcd0` (the rebind HUD `0x1402f3e10`)', answer='none', status=IGN),
    0x071: dict(name='HideoutDecorPlace', layout='u8 route, u32 decoration key, u16 x, u16 y, u32 rotation (float bits), u8 variant, u8 flip', action='`0x140239ce0` ("FourHideoutDecorPlace")', answer='none (the doodad object)', status=IGN + '; no hideout is served'),
    0x072: dict(name='HideoutDecorPlaceFrom', layout='as 0x71, then u32 the object moved', action='`0x140239ce0`, `0x140237baa`, `0x140238a58`', status=IGN + '; no hideout is served'),
    0x074: dict(name='HideoutDecorUpdate', layout='u8 route, u32 object, u16 x, u16 y, u8 variant << 1 / flip, u32 rotation', action='rotate / alternate / move (`0x14023afb1`, `0x14023b159`)', status=IGN + '; no hideout is served'),
    0x075: dict(name='HideoutDecorSelect', layout='u8 route, u32 object, u8 (0 select, 1 release)', action='`0x140237c10` ("FourHideoutDecorSelect" / "Deselect")', status=IGN + '; no hideout is served'),
    0x076: dict(name='HideoutDecorRemove', layout='u8 route, u32 object', action='`0x14023a750`, `0x1402396e0` ("FourHideoutDecorDelete")', status=IGN + '; no hideout is served'),
    0x077: dict(name='MtxPanelSelect', layout='u8 route, u32 entry', action='the MTX panel `0x140920680` / `0x140920a10`', answer='none', status=IGN),
    0x078: dict(name='Cs078', layout='u8 route, u8', action='`0x1402261b0` (caller `0x140259770`), second connection', status=IGN),
    0x079: dict(name='Cs079', layout='u8 route, u8', action='`0x14017abd0`, slot 34 of the game UI vtable `0x142f90fb0`', status=IGN),
    0x07b: dict(name='KeyedCosmeticPick', layout='u8 route, u32 key, u8 MicrotransactionSlot, u32 record, u8 option', action='the keyed cosmetics panel (vtable `0x14316a5f0`, `0x140ea1a10`, `0x140ea2290`; PoE1\'s 0x1f9 with a key)', answer='none (S→C 0x86–0x8b fill its state)', status=IGN),
    0x07c: dict(name='KeyedCosmeticSkillPick', layout='u8 route, u32, u32, u8', action='`0x140ea2200` (the MTX panel at `0x14092162b`)', status=IGN),
    0x07d: dict(name='KeyedCosmetic7d', layout='u8 route, u32 key, u32', action='`0x140ea2320`', status=IGN),
    0x07e: dict(name='KeyedCosmetic7e', layout='u8 route, u32 key, u8, u8', action='`0x140ea1aa0`', status=IGN),
    0x07f: dict(name='KeyedCosmetic7f', layout='u8 route, u32 key, u32, u8', action='`0x140ea1b30`', status=IGN),
    0x080: dict(name='KeyedCosmetic80', layout='u8 route, u32 key, u32, u8', action='`0x140ea2520`, when the value changes', status=IGN),
    0x081: dict(name='KeyedCosmeticFlag', layout='u8 route, u32 key, u8', action='`0x140ea2050` (kept at the entry +0x5d9)', status=IGN),
    0x082: dict(name='KeyedCosmeticReset', layout='u8 route, u32 key', action='`0x140ea24a0`', status=IGN),
    0x083: dict(name='DisplayCasePlace', layout='u8 route, u32 display case, u32 cursor inventory, u32 item', action='the ItemDisplayCase panel `0x1405bb3c0` → `0x1405d8500`; Ctrl + click `0x142126230`', status=IGN + '; no hideout is served'),
    0x084: dict(name='DisplayCaseToggle', layout='u8 route, u32 case, u8', action='`0x1405d83e0` / `0x1405d8470`', status=IGN + '; no hideout is served'),
    0x085: dict(name='DisplayCaseDestroyItem', layout='u8 route, u32 case', action='the confirmation `0x1405bb7f0` ("Destroy")', status=IGN + '; no hideout is served'),
    0x08d: dict(name='UseFlaskSlotOnObject', layout='u8 route, u32 flask bar slot, u32 target', action='`0x14211f9c0` from the input `0x140184cc0`', answer='as 0x8c', status=IGN),
    0x08e: dict(name='UseFlaskSlotAt', layout='u8 route, u32 slot, i32 x, i32 y', action='`0x140184cc0` mode 4', answer='as 0x8c', status=IGN),
    0x090: dict(name='UseItemOnItemEx', layout='u8 route, u32 used item type (HASH32), u32 target inventory, u32 target, u8, u32 inventory, u16 x, u16 y', action='1.0: `0x1424f4ef0` from `0x140513b00` and `0x140bff270`, a use that names the currency by its type and cell', status='Handled (as 0x8f; not seen live)'),
    0x091: dict(name='UseItemOnItem6', layout='u8 route, 6 × u32', action='`0x14047e7e0` (quality `0x14047cb30`)', status=IGN),
    0x092: dict(name='UseItemOnObject', layout='u8 route, u32 inventory, u32 item (the cursor orb), u32 object', action='a world click with an orb on the cursor `0x14017b060` (chest, monolith, monster, ground item), gamepad `0x140449810`', answer='the box removed and created again (`0x2fa`, `0x2f7`), the item spent (`0xde`)', status='Handled for a strongbox (off with Game_POE2_STRONGBOXES=0), not seen live; other objects are refused'),
    0x093: dict(name='UseItemOnAtlasNode', layout='u8 route, u32 inventory, u32 item, u32, u32 (the node key)', action='the endgame map `0x140bb68e0`, gamepad `0x140450360`', status=IGN),
    0x095: dict(name='UseItemOnObjectCell', layout='u8 route, u32, u32 object, u32 inventory, u16 x, u16 y', action='`0x14017b060` with cursor flags +0x4b8 and +0x4e0', status=IGN),
    0x09d: dict(name='FriendRequestAnswer', layout='u8 route, wstr name, u8 list, u8 op: (0,0) request `0x142104630`, (0,1) remove `0x140a6d7e0`, (0,2) accept `0x140a6d6f0` ("FourSocialFriendAccept"), (1,0) ignore `0x140c15ef0`, (1,1) unignore `0x140c15fe0`; chat commands 23–25, 16–19', answer='none', status='Ignored (wave 87 had it as 0x200: the accept pair 00 02 read as an id)'),
    0x09f: dict(name='FriendNote', layout='u8 route, wstr friend, wstr note', action='FriendNoteEditor `0x140d4a5c0` on Enter', answer='none', status=IGN),
    0x0ab: dict(name='BuyQuantity', layout='u8 route, u32, u32, u8 count, u8 flags, compact u32, u8, u8', action='the vendor `0x14064f540` / `0x142123610`', answer='as 0xa9', status=IGN),
    0x0ac: dict(name='Cs0AC', layout='u8 route', action='`0x140df9390`', status=IGN),
    0x0b5: dict(name='PartyTeleport', layout='u8 route, wstr name', action='`0x14211ffa0` ("FourSocialPartyTeleportStart")', answer='an area change ("FourSocialPartyTeleportEnd" in `0x1421317e0`)', status=IGN + '; no party'),
    0x0b6: dict(name='PartyInvite', layout='u8 route, wstr name', action='`0x14211fe30` ("FourSocialPartySend"), command 22', answer='none', status=IGN + '; no party'),
    0x0b7: dict(name='PartyKick', layout='u8 route, wstr name', action='command 26 KickPartyMember, `0x140b26410`, `0x140c43330`', status=IGN + '; no party'),
    0x0b8: dict(name='PartyInviteAccept', layout='u8 route, u32 party', action='`0x140b23810`, `0x140c7aad0`, `0x1403320f0`, `0x140aed190`, `0x140b25530`', status=IGN + '; no party'),
    0x0b9: dict(name='PartyLeave', layout='u8 route, u32 party', action='`0x1421200d0` ("FourSocialPartyDecline")', status=IGN + '; no party'),
    0x0ba: dict(name='ServerSlashCommand', layout='u8 route, wstr the text after "/"', action='`0x14211e460`: a "/" line the local matcher does not take', answer='none', status=IGN),
    0x0bb: dict(name='SetPartyDescription', layout='u8 route, wstr, u8 chat language', action='`0x142124350`, command 27', answer='none', status=IGN),
    0x0c1: dict(name='SocialSelect', layout='u8 route, u32 entry', action='the social panel `0x140afe4e0` / `0x140afe5a0`', status=IGN),
    0x0cc: dict(name='SetChatLanguage', layout='u8 route, u8 language', action='`0x142124430` ("chat_language")', answer='none', status=IGN),
    0x0cf: dict(name='InstanceChooserAnswer', layout='u8 route, u8 choice', action='InstanceChooserWindow `0x140d76570` / `0x140d7ae80`', answer='the transfer to the instance chosen', status=IGN + '; the server sends no instance list'),
    0x0d1: dict(name='Cs0D1', layout='u8 route, u32', action='`0x140c85760` (sets a pending flag +0x390 first), `0x140de34a0`, `0x140de9e70` (trade window)', answer='not settled', status=IGN),
    0x0d5: dict(name='TradeMoveAlt', layout='u8 route, u32 item, u32 grid inventory, u8, u8', action='the trade grid `0x140479a60`, the other branch of 0xd6', answer='as 0xd6', status=IGN),
    0x0db: dict(name='TradeRequest', layout='u8 route, u32 player object', action='command 28 InitiateTrade', answer='none', status=IGN + '; no other player'),
    0x0ea: dict(name='SetStatus', layout='u8 route, wstr', action='command 21 SetStatus, the status box `0x140b0c340`', answer='none', status=IGN),
    0x0ef: dict(name='StashTabSetting', layout='u8 route, u8 kind, u16 tab, u64 sub-stash key, u8', action='`0x142103890` (caller `0x1402ab8e0`); the same override store as 0xed / 0xee', status=IGN),
    0x0f2: dict(name='StashTabFlag', layout='u8 route, u8 kind, u16 tab', action='`0x1402ac600`', status=IGN),
    0x0f3: dict(name='StashFolderCreate', layout='u8 route, u8, wstr, u16 n, n × u16', action='`0x142103110` (caller `0x140b341c0`); name not settled', status=IGN),
}
# Corrections of older rows (wave 110).
MORE.update({
    0x200: dict(name='AppStateByte', layout='u8 route, u8 the new value', action='the game application\'s vtable `0x1433ac188` slot 48 (`0x14164a8e0`) when a state byte changes (old ≠ new); which state is not settled', answer='none', status='Ignored (framed from the catalogue; wave 87 took it for the friend answer, which is 0x9d)'),
    0x0a0: dict(status=IGN + ' (wave 105: decoded statically; no map device is served)'),
    0x107: dict(status=IGN + ' (no map device is served)'),
    0x10a: dict(status='Handled (poe2-crafting-systems.md)'),
    0x10b: dict(status=IGN),
    0x145: dict(status=IGN + ' (Steam checkout)'),
    0x18d: dict(status=IGN + ' (wave 105)'),
    0x2f0: dict(status=IGN + ' (wave 105)'),
    0x35e: dict(status=IGN + ' (wave 105)'),
    0x368: dict(status=IGN + ' (wave 105)'),
    0x2e0: dict(name='SalesHistoryRequest', layout='u8 route', action='the Sales History panel\'s update `0x140c88eb0` once per session (stash manager +0x3eb0)', answer='S→C 0x2e1 with new = 0 (sets +0x3eb1, fills the list)', status='Handled (wave 110): the Sales History'),
    0x2e4: dict(name='WithdrawEarnings', layout='u8 route, u32 currency HASH32, u32 amount, u8, u8 (the grid point, likely the cell)', action='the Earnings page\'s lambda `0x140ce7570`', answer='none (the server sends 0x2e2 again)', status='Handled (wave 110, `Game_POE2_EARNINGS`): into the main inventory, 0x2e2'),
})
for _k, _v in MORE.items():
    CS.setdefault(_k, {}).update(_v)
