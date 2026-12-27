# Campaign room links and generation checks

These checks target the PoE2 1.0.1 campaign. They use generated terrain and simulated sessions. No client animation, network capture or complete campaign playthrough was verified.

## Routing

Use generated layouts with later acts, campaign exits and in-area transitions enabled. The ordinary later-area audit measures direct walking only. The room-link regression also follows stairs and one-way transfers. It assumes progression requirements have been satisfied. Separate session checks exercise refusals and saved flags.

| Area | Evidence and behavior |
| --- | --- |
| G2_3 | The existing lift connects the disconnected walk regions. |
| G3_12 | Two reciprocal graph pairs connect three floors. Six boss-room objects used to inherit the disabled town destination. The real entrance now stays first on both tested seeds. |
| G3_town | The two time portal rooms use graph labels and their own pads. Portal and lower-door use check quest flags. A successful forward crossing records the visit. |
| G4_13 | The expedition sub-area links the shore and Deserted Post. The inward link requires expedition progress, the shore return marker requires dungeon completion, and the visit itself grants no completion. |
| G5_1 | The graph explicitly disables the offshore entrance. Omit that phantom exit, retain the dock arrival and the gate to G5_town. |
| G6_2 to G6_4 | LeaveDream links require the corresponding boss kill. The underground rooms, waterfall and bridge use reciprocal graph labels. In Doryani's Dream the forced boss point is over the elevator. Use nearby open terrain within one tile. |

With later acts and quest travel enabled, the verified Kanu and Rhodri shore scripts can transfer to the generated G4_ship deck. The standalone layout has a ladder and a dinghy but uses the no-travel crew variant. A standard exit on the ladder pad returns to the island recorded on the inbound ticket. A fresh login without a valid island ticket falls back to Kingsmarch. This uses existing transfer messages. It does not simulate the voyage, complete a missing charter, or reproduce native rowing.

The tests do not establish how every character earns the Ziggurat, time portal or Plunder's Point prerequisites. They do not reproduce moving platforms or verify native visuals. Existing World panel travel remains separate.

## Reproduction

Follow the [private stage guide](poe2-1.0.md#run-the-clearfell-route) for the matching profile. Use a disposable stage. Run from the repository root.

~~~powershell
$env:Game_POE2_LATER_ACTS = '1'
$env:Game_POE2_QUEST_TRAVEL = '1'
$env:Game_POE2_CAMPAIGN_EXITS = '1'
$env:LE2_LATER_SEEDS = '1,2'
$env:LE2_LATER_AREAS = 'G2_10_2'
dotnet test tests/GameServer.Data.Tests -c Release
dotnet test tests/GameServer.Gateway.Tests -c Release --filter 'FullyQualifiedName~CampaignRoomLinksTests|FullyQualifiedName~Campaign_room_links|FullyQualifiedName~shore_crews|FullyQualifiedName~Walk_from_camp_to_Clearfell_and_back_against_local_bundles|FullyQualifiedName~Audit_later_areas_and_rescue_destinations' --logger 'console;verbosity=detailed'
~~~
