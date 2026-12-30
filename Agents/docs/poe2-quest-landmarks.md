# Quest chests in Acts 4 and 5

## Singing Caverns

The generated room in G4_3_2 places SirenCaveShellChest and nearby ambush markers.
Only this controller gets the Humming Pearl. The two minimap icons, egg room and
ordinary chests never grant it. The client extract for build 27643583 does not
supply a writable chest for this controller. The local server uses a Karui chest
at the controller and holds back Brine Maidens at the spawn markers. The visual,
guard composition and fallback placement are local choices. Without loaded guards
the chest still works. A map with guards waits for their deaths before dropping
the item. This does not attempt to reproduce the original animation or gold roll.

Rog in Kingsmarch takes the pearl and offers the existing rare amulet reward.
See the [Singing Caverns](https://www.poe2wiki.net/wiki/Singing_Caverns) and
[Humming Pearl](https://www.poe2wiki.net/wiki/Humming_Pearl) descriptions.
The item and reward flags come from the local quest and dialogue tables.

## The Cradle of the Nine and other landmarks

The Children's Library chest in G5_13 drops the Twilight Doctrine. The held flag
prevents a second copy. Only using it sets Act5CradleLibraryScrollUsed, the
completion condition in MapPins. No passive point is associated with that flag.
The Cistern's stolen art and the Blighted Crypt's rare sarcophagus set their
loot flags when opened. Neighbouring ordinary sarcophagi retain their own drops.

## Checks

Run QuestMarkersPoe2Tests and the Gateway SingingCavernsAndLibraryHaveTheirOwnRecoverableQuestChests
test with a matching private stage. CampaignChainPoe2Tests checks pickup, hand-in
and usage after allowing local transitions. Its route simulation explores several
branches and does not verify client visuals or play out combat.
