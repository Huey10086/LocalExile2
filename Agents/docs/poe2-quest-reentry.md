# Campaign quest drops and reward handover

The Red Vale restores opened obelisks in object order. Entering the area
also restores the missing Runed Artifact at each activated obelisk. The
character still has to pick it up and hand it to Renly. The same recovery
applies to the Lute Box and a saved open Blacksmith's Chest. Neither the
chest interaction nor ordinary chest loot runs a second time.

The drop checks the held and used flags, current inventory and existing
ground items. Smithing tools use a separate delivery flag in the dialogue.
Recovery requires the original source and matching quest and item rows.
It does not reconstruct a missing object or repair a stale held flag.

A reward option can have its own taken or held flag in its start list.
Keep those flags pending until successful delivery, even when the player
cancels a reward window or the inventory has no space. Other start flags
still mark the dialogue seen. A directly offered consumable cannot be
issued a second time while it is held. The existing use and hand-in
checks remain authoritative for permanent bonuses.

Run Act1QuestObjectsPoe2Tests, QuestItemsPoe2Tests and
QuestRewardWindowPoe2Tests. Re-entry tests cover a partial set of runes,
out-of-order clicks, pickup, saved inventory and completed hand-ins. Window
tests cover cancellation, reopening and stale picks. These are session
checks. Client visuals and uninterrupted play through each area need
separate verification.
