# Campaign arrivals and walk contacts

The campaign runs on the current level generator and its existing playable-seed search. The older seed-2 substitutions for Journey's End, the island layouts and the Nexus are unnecessary on the checked data. Keep the campaign override for the Domes, where a level can generate with a disconnected exit.

- Arriving through a gate keeps the priority of explicitly named entrances, ship landings and room points. Try other usable markers before looking beside the trigger. If that gate has no valid ground, try another gate from the same area.
- The [pathfinder](../../src/GameServer.Core/World/Poe2Pathfinder.cs) caps its search ellipse at 136 cells, twice the start-to-goal distance up to that cap. The [original cell test](../../PORTING-POE2.md#the-clients-monster-path-search-2026-12-03) records that limit on build 26744644. Retrying a missed short click once at the same cap is a server fallback. The retry has no live client verification on 1.0.1. It keeps the same body and terrain checks. Only a complete route to the requested cell may replace the original partial route.
- On straight, unsteered steps, choose the slide once per spatial step. Recheck unfinished steps against current terrain. Only actual travel updates the movement counter. A corrected point walk keeps its original waypoint, with one final paid leg to an adjacent open cell when a slide used its distance budget. Sprint turning and path steering keep their existing engines.

## Checks

Run the Core tests matching DirectionWalk, ClickMove and CampaignArrivalFallbackTests. On a private stage, run ActFiveRoutesTests and Audit_later_areas_and_rescue_destinations for seeds 1 and 2 with the areas below.

    G3_12,G3_town,G4_2_2,G4_3_2,G4_12,G4_13,G5_1,G5_13,G5_15,G6_2,G6_3,G6_4,G6_6_2

The direct walking audit cannot prove scripted boat travel. A disconnected ladder on a ship is distinct from an unusable spawn. Keep the missing reverse route from G5_13 to G5_12 visible in audit output. These checks do not demonstrate client prediction, frame pacing or a full playthrough.
