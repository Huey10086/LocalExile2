# Concoctions, flask inventory and ascendancy bindings

## Throwing flasks

Brew Concoction chooses one of five Pathfinder skills in the 1.0.1 catalog.
The connected choice grants its attack directly. The main effect's
`flask_throw_base_charges_used` is the cost of one accepted use. The
[skill description](https://www.poe2wiki.net/wiki/Shattering_Concoction)
identifies the mana flask and the unarmed requirement. The local five
effects cost five charges each. Gear, cooldown and resource checks run
before payment. The equipped mana flask must cover the entire cost.
Throwing a flask starts no recovery. The cost applies once per action,
including held repeats, independent of the number of projectiles or
targets. An interruption after payment does not debit another throw.

The optional `FlaskCharges` value in a saved item distinguishes an empty
equipped flask from an older save. Older equipped flasks still enter at
their original base charge count. Other item fields and inventories are
unchanged. Whole charges travel with the item. Fractions remain session
state. Ordinary inventory changes include the flask balance. The last
change before transfer or logout goes through the ordered inventory queue,
so kills and repeated attacks need no database round trip per hit.
Town refill, healing wells and resurrection still use their usual rules.

## Portal scroll supply

With `Game_POE2_PORTAL_SCROLL_COST=1`, the Supplies tab appends a restocked
Portal Scroll when the local catalog includes it. This local option uses
the normal shop valuation, 25 gold per scroll in the 1.0.1 catalog. The
same vendor can sell another without a level change. The default stock,
equipment tabs, gamble tabs and natural drop pool are unchanged.

## Ascendancy links and Demon Form

An explicit [ascendancy link](poe2-trial-extensions.md#grants-and-bindings)
is stored separately from gems on the character. The server saves the
owner effect, equipped slot and linked effect. A new area requires the
same allocated grant and linked gem. A different skill in that slot
cannot be substituted. Refunding the grant or unlinking clears the
binding. Repeating the same link keeps the existing actor. The write
shares the inventory queue and the character session guard. Update Auth
and Gateway together. Older saves have no bindings. Native companion
socket interaction and appearance still need client evidence.

[Demon Form](https://poe2db.tw/us/Demon_Form) uses flat life loss.
The level one value is 48 life per minute per stack. Carrying sixtieths
between seconds avoids losing fractional points. At 12 ticks a capped
form consumes 60 life, and the uncapped form consumes 62. Reaching one
life or starting a basic attack ends the transformation and starts the
cooldown. The server checks do not certify the transformation animation.

## Companions near cover

A wall can separate a follower and owner even when they are only a few
cells apart. An idle companion or minion now searches around the obstacle
within a 512-node budget. A blocked follow attempt waits ten decision
intervals before retrying. The model still respects body clearance and
does not teleport through closed rooms. See the obstruction and recovery
cases in [MinionsPoe2Tests](../../tests/GameServer.Core.Tests/MinionsPoe2Tests.cs).

## Offline regression checks

Use a matching 1.0.1 stage for the actual passive choices and companions.
Synthetic fixtures check missing and insufficient charges, cooldowns,
held repeats, interruption, item snapshots and purchases. The Gateway
suite checks the write queue, area reload and stale session handling.

    dotnet test tests/GameServer.Core.Tests -c Release --filter "FullyQualifiedName~Ascendant|FullyQualifiedName~Throw|FullyQualifiedName~Holding_stops|FullyQualifiedName~ShopPoe2Tests|FullyQualifiedName~Flask"
    dotnet test tests/GameServer.Gateway.Tests -c Release --filter "FullyQualifiedName~Poe2InventorySavesTests"
