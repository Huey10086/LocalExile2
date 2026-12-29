# Weapon input across equipment changes

A weapon grant can keep the same actor skill id when a different weapon replaces its source. Remember the active item in each hand. Drop held or queued weapon input from the replaced hand before comparing outgoing skill records, including swaps between copies of the same base. A change confined to the inactive set keeps the active press. The existing hand compatibility and keystone rules still decide what can be worn.

The EquipmentPoe2Tests cursor cases exercise a wand with a sceptre in both sets. Clicking away from the first cell still uses one slot. A rejected second sceptre stays on the cursor, and the equipped pair and the spare survive an inventory round trip. Separate press tests exercise replacement and set switching. These server checks do not verify the in-game display.
